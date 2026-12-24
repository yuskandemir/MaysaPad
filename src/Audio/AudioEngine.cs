using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace MaysaPad;

public record AudioDevice(string Id, string Name, bool IsCable, bool IsDefault)
{
    public override string ToString() => Name;
}

public sealed class AudioEngine : IDisposable
{
    public event Action<string>? Error;
    private readonly object gate = new();
    private volatile AudioMixer? mix;
    private volatile DirectSender? direct;
    private AudioMixer? headphones;
    private WasapiCapture? capture;
    private WasapiOut? cable, monitor;
    private string? monitorId;
    private readonly List<MMDevice> endpoints = new();
    private MMDevice? monitorEndpoint;
    private Timer? idleTimer;
    private MMDeviceEnumerator? listener;
    private RouteWatch? watch;
    private volatile bool muted;
    private volatile float micGain = 1;
    private bool disposed;
    private volatile ClipLevel level = new(1);
    private sealed class Request(ClipLevel volume, double previewStart)
    {
        public ClipLevel Volume { get; } = volume;
        public double PreviewStart { get; } = previewStart;
        public volatile ClipCursor? Cursor;
        public volatile DirectProgress? Direct;
        public double Seconds => Direct?.Seconds ?? Cursor?.Seconds ?? PreviewStart;
    }
    private volatile Request? sent, previewing;
    private static readonly SemaphoreSlim Decoder = new(2);
    public bool DirectActive => direct != null;
    public bool Running => mix != null || DirectActive;
    public bool Muted
    {
        get => muted;
        set
        {
            muted = value;
            if (mix is { } active)
            {
                active.Muted = value;
                active.Microphone!.Flush();
            }
        }
    }
    private static float SafeLevel(float value) => float.IsFinite(value) ? Math.Clamp(value, 0, 1.5f) : 0;
    public float MicGain
    {
        get => micGain;
        set
        {
            micGain = SafeLevel(value);
            if (mix is { } active) active.Gain = micGain;
        }
    }
    public float ClipGain { get => level.Value; set => level.Value = SafeLevel(value); }
    public float MicPeak => mix?.MicPeak ?? 0;
    public float OutputPeak => mix?.OutputPeak ?? 0;
    private static bool Active(Request? request) => request != null && request.Cursor?.Done != true && request.Direct?.Done != true;
    public bool Playing => Active(previewing) || Active(sent);
    public bool PreviewActive => Active(previewing);
    public bool SendActive => Active(sent);
    public double PreviewPosition => previewing is { } req ? req.Cursor?.Seconds ?? req.PreviewStart : 0;
    public double SendPosition => sent?.Seconds ?? 0;
    public void SetLiveVolume(bool preview, float value)
    {
        if ((preview ? previewing : sent) is { } req) req.Volume.Value = SafeLevel(value);
    }
    public double Position => (Active(previewing) ? previewing : sent)?.Seconds ?? 0;

    internal sealed class RouteWatch(string input, string target, Action<bool> lost,
        IReadOnlySet<string>? playbackTargets=null, string? receiver=null) : IMMNotificationClient
    {
        public void OnDeviceAdded(string id) { }
        public void OnPropertyValueChanged(string id, PropertyKey key) { }
        public void OnDeviceRemoved(string id)
        {
            if (AudioSnapshot.Same(id,input) || AudioSnapshot.Same(id,target) || AudioSnapshot.Same(id,receiver))
                lost(false);
        }
        public void OnDeviceStateChanged(string id, DeviceState state)
        {
            if (state != DeviceState.Active) OnDeviceRemoved(id);
        }
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id)
        {
            if (flow == DataFlow.Render && playbackTargets?.Contains(id)==true) lost(true);
        }
    }

    public static double Duration(string path) => ClipCache.Validate(path);
    public static void Warm(string path)
    {
        if (!Decoder.Wait(0)) return;
        try { ClipCache.Get(path); }
        catch (Exception) { /* Preloading is optional. Actual playback reports errors. */ }
        finally { Decoder.Release(); }
    }

    internal static bool IsCableName(string name) =>
        name.Contains("VB-Audio Virtual Cable", StringComparison.OrdinalIgnoreCase)
        || name.Contains("VB-Audio Cable", StringComparison.OrdinalIgnoreCase)
        || name.Contains("VB-Audio Point", StringComparison.OrdinalIgnoreCase)
        || name.Contains("VB-Cable", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("CABLE ", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("CABLE-", StringComparison.OrdinalIgnoreCase);

    public static List<AudioDevice> Devices(bool capture) => Devices(capture, null);

    internal static List<AudioDevice> Devices(bool capture, Dictionary<Role, string>? selected)
    {
        var result = new List<AudioDevice>();
        using var devices = new MMDeviceEnumerator();
        var flow = capture ? DataFlow.Capture : DataFlow.Render;
        var defaults = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
        {
            try
            {
                using var endpoint = devices.GetDefaultAudioEndpoint(flow, role);
                defaults.Add(endpoint.ID);
                if (selected != null) selected[role] = endpoint.ID;
            }
            catch (COMException) { }
        }
        foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (device)
            {
                try
                {
                    string name = device.FriendlyName, id = device.ID;
                    bool isCable = IsCableName(name) || IsCableName(device.DeviceFriendlyName);
                    result.Add(new AudioDevice(id, name, isCable, defaults.Contains(id)));
                }
                catch (COMException) { /* Device vanished while enumerating. */ }
            }
        }
        return result;
    }

    internal static void ValidateRoute(AudioDevice? input, AudioDevice? target, AudioDevice? local)
    {
        if (input == null || input.IsCable)
            throw new InvalidOperationException(Strings.Get("SelectPhysicalMic"));
        if (target == null || !target.IsCable)
            throw new InvalidOperationException(Strings.Get("SelectCableInput"));
        if (target.IsDefault)
            throw new InvalidOperationException(Strings.Get("AvoidDesktopAudio"));
        if (local?.IsCable == true || local?.Id == target.Id)
            throw new InvalidOperationException(Strings.Get("SelectRealOutput"));
    }

    public void Start(string micId, string cableId, string? monitorId) => Start(micId,cableId,monitorId,null);

    // The stereo and 16-channel render endpoints feed the same standard
    // recording endpoint. Guard both even if automatic switching is disabled.
    internal static HashSet<string> PlaybackTargets(AudioDevice? target, IEnumerable<AudioDevice> outputs)
    {
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (target==null) return ids;
        ids.Add(target.Id);
        if (AudioSnapshot.DriverEndpoint(target,false))
            foreach (var device in outputs)
                if (AudioSnapshot.DriverEndpoint(device,false)) ids.Add(device.Id);
        return ids;
    }

    static bool IsPlaybackDefault(IReadOnlySet<string> playbackTargets)
    {
        using var check = new MMDeviceEnumerator();
        foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
        {
            using var current = check.GetDefaultAudioEndpoint(DataFlow.Render,role);
            if (playbackTargets.Contains(current.ID)) return true;
        }
        return false;
    }

    internal void Start(string micId, string cableId, string? monitorId, AudioSnapshot? snapshot)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Stop();
            snapshot ??= new AudioSnapshot { Inputs=Devices(true), Outputs=Devices(false) };
            var input = snapshot.Inputs.FirstOrDefault(d => AudioSnapshot.Same(d.Id,micId));
            var target = snapshot.Outputs.FirstOrDefault(d => AudioSnapshot.Same(d.Id,cableId));
            var playbackTargets=PlaybackTargets(target,snapshot.Outputs);
            if (target != null) target = target with { IsDefault = IsPlaybackDefault(playbackTargets) };
            var receiver = target!=null && AudioSnapshot.DriverEndpoint(target,false)
                ? snapshot.Stereo(true)?.Id : null;
            var local = snapshot.Outputs.FirstOrDefault(d => AudioSnapshot.Same(d.Id,monitorId));
            ValidateRoute(input, target, local);
            try
            {
                using var devices = new MMDeviceEnumerator();
                var mic = devices.GetDevice(micId);
                endpoints.Add(mic);
                var destination = devices.GetDevice(cableId);
                endpoints.Add(destination);
                var bus = new AudioMixer(false) { Muted = muted, Gain = micGain };
                capture = new WasapiCapture(mic, true, 20);
                capture.WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);
                capture.DataAvailable += (_, args) =>
                {
                    if (!bus.Closed && !bus.Muted)
                        bus.Microphone!.Push(MemoryMarshal.Cast<byte, float>(args.Buffer.AsSpan(0, args.BytesRecorded)));
                };
                capture.RecordingStopped += (sender, _) => Lost(sender);
                cable = new WasapiOut(destination, AudioClientShareMode.Shared, true, 20);
                cable.PlaybackStopped += (sender, _) => Lost(sender);
                cable.Init(bus);
                listener = new MMDeviceEnumerator();
                watch = new RouteWatch(micId, cableId, changedDefault =>
                {
                    // COM notifications must never synchronously unregister themselves.
                    bus.Closed = true;
                    _ = Task.Run(() =>
                    {
                        lock (gate)
                        {
                            if (mix != bus) return;
                            Stop();
                        }
                        Error?.Invoke(changedDefault
                            ? Strings.Get("WindowsOnCable")
                            : Strings.Get("DeviceUnplugged"));
                    });
                }, playbackTargets, receiver);
                listener.RegisterEndpointNotificationCallback(watch);
                if (bus.Closed || IsPlaybackDefault(playbackTargets))
                    throw new InvalidOperationException(Strings.Get("OutputChanged"));
                mix = bus;
                capture.StartRecording();
                cable.Play();
            }
            catch (Exception ex)
            {
                Stop();
                throw new InvalidOperationException(Strings.Get("StartMixFailed"), ex);
            }
        }
    }

    public static string? DirectIssue(string? micId) => DirectSender.Issue(micId);

    private void DirectInterrupted(DirectProgress request, string message)
    {
        lock (gate)
        {
            if (sent?.Direct != request) return;
            sent = null;
            headphones?.Select(null, false);
        }
        Error?.Invoke(message);
    }

    public void StartDirect(string micId, string? monitorId)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Stop();
            if (DirectIssue(micId) is string problem) throw new InvalidOperationException(problem);
            if (monitorId != null && Devices(false).FirstOrDefault(d => d.Id == monitorId)?.IsCable == true)
                throw new InvalidOperationException(Strings.Get("SelectRealOutput"));
            try
            {
                var route = direct = DirectSender.Connect(micId, DirectInterrupted);
                listener = new MMDeviceEnumerator();
                watch = new RouteWatch(micId, string.Empty, changed =>
                {
                    _ = Task.Run(() =>
                    {
                        lock (gate)
                        {
                            if (direct != route) return;
                            Stop();
                        }
                        Error?.Invoke(Strings.Get("MicUnplugged"));
                    });
                });
                listener.RegisterEndpointNotificationCallback(watch);
            }
            catch (Exception ex)
            {
                Stop();
                throw new InvalidOperationException(ex is DirectError ? ex.Message
                    : Strings.Get("MicCheckFailed"), ex);
            }
        }
    }

#if DEBUG
    internal AudioMixer StartCableLaboratory(AudioMixer testOutput)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Stop();
            headphones = testOutput;
            monitorId = "MaysaPad.Offline.Monitor";
            return mix = new AudioMixer(false) { Muted = muted, Gain = micGain };
        }
    }

    internal DirectSender StartLaboratory(Guid id, AudioMixer? testOutput = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Stop();
            if (testOutput != null)
            {
                headphones = testOutput;
                monitorId = "MaysaPad.Offline.Monitor";
            }
            return direct = DirectSender.Laboratory(id, DirectInterrupted);
        }
    }
#endif

    private void EnsureMonitor(string? id)
    {
        if (headphones != null && id != null && id == monitorId) return;
        var outputs = Devices(false);
        var local = id != null ? outputs.Find(d => d.Id == id)
            : outputs.Find(d => d.IsDefault && !d.IsCable);
        if (local == null || local.IsCable)
            throw new InvalidOperationException(Strings.Get("SelectActiveOutput"));
        if (monitor != null && monitorId == local.Id) return;
        previewing = null;
        CloseMonitor();
        try
        {
            using var devices = new MMDeviceEnumerator();
            monitorEndpoint = devices.GetDevice(local.Id);
            monitor = new WasapiOut(monitorEndpoint, AudioClientShareMode.Shared, true, 20);
            monitor.PlaybackStopped += (sender, _) => Lost(sender);
            headphones = new AudioMixer(true);
            monitor.Init(headphones);
            monitor.Play();
            monitorId = local.Id;
            // Do not keep an idle playback endpoint awake indefinitely after a preview.
            idleTimer = new Timer(_ =>
            {
                lock (gate)
                {
                    if (!Playing && headphones?.Idle == true) CloseMonitor();
                }
            }, null, 5000, 5000);
        }
        catch (Exception ex)
        {
            CloseMonitor();
            throw new InvalidOperationException(Strings.Get("PreviewOutputFailed"), ex);
        }
    }

    public void Play(string path, float volume, bool preview, string? monitorId, double previewStart=0)
    {
        if (!double.IsFinite(previewStart) || previewStart<0 || (!preview && previewStart!=0))
            throw new ArgumentOutOfRangeException(nameof(previewStart));
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!preview && !Running) throw new InvalidOperationException(Strings.Get("StartMixFirst"));
            if (preview || monitorId != null) EnsureMonitor(monitorId);
            var request = new Request(level = new ClipLevel(SafeLevel(volume)),previewStart);
            if (preview) previewing = request;
            else
            {
                if (direct is { } route)
                {
                    sent = null;
                    headphones?.Select(null, false);
                    request.Direct = route.Reserve();
                }
                sent = request;
                previewing = null;
                headphones?.Select(null, true);
            }
            _ = Task.Run(() => LoadAsync(request, path, preview, monitorId));
        }
    }

    private async Task LoadAsync(Request request, string path, bool preview, string? hear)
    {
        bool Cancelled() => (preview ? previewing : sent) != request;
        try
        {
            await Decoder.WaitAsync().ConfigureAwait(false);
            AudioClip clip;
            try
            {
                if (Cancelled()) return;
                clip = ClipCache.Get(path, Cancelled);
            }
            finally { Decoder.Release(); }
            lock (gate)
            {
                if (Cancelled()) return;
                if (preview)
                {
                    request.Cursor = new ClipCursor(clip, request.Volume, request.PreviewStart);
                    headphones!.Select(request.Cursor, true);
                }
                else
                {
                    if (request.Direct is { } transfer)
                        direct!.Start(transfer, clip, request.Volume);
                    else
                    {
                        request.Cursor = new ClipCursor(clip, request.Volume);
                        mix!.Select(request.Cursor, false);
                    }
                    headphones?.Select(hear != null && monitorId == hear ? new ClipCursor(clip, request.Volume) : null, false);
                }
            }
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                if (Cancelled()) return;
                if (preview)
                {
                    previewing = null;
                    headphones?.Select(null, true);
                }
                else
                {
                    sent = null;
                    direct?.Stop();
                    mix?.Select(null, false);
                    headphones?.Select(null, false);
                }
            }
            Error?.Invoke(ex is DirectError ? ex.Message : Strings.Get("OpenAudioFailed"));
        }
    }

    private void Lost(object? sender)
    {
        if (sender == null) return;
        // Never join a WASAPI worker from its own stop callback.
        _ = Task.Run(() =>
        {
            string message;
            lock (gate)
            {
                if (sender == monitor)
                {
                    previewing = null;
                    CloseMonitor();
                    message = Strings.Get("HeadphonesLost");
                }
                else if (sender == cable || sender == capture)
                {
                    Stop();
                    message = Strings.Get("AudioDeviceLost");
                }
                else return;
            }
            Error?.Invoke(message);
        });
    }

    public void StopPreview()
    {
        lock(gate)
        {
            previewing=null;
            headphones?.Select(null,true);
        }
    }

    public void StopClips()
    {
        lock (gate)
        {
            previewing = sent = null;
            direct?.Stop();
            mix?.Select(null, false);
            headphones?.Select(null, false);
            headphones?.Select(null, true);
        }
    }

    private static void Release(IDisposable? resource)
    {
        try { resource?.Dispose(); }
        catch (COMException) { /* Endpoint has already been disconnected. */ }
    }

    private void CloseMonitor()
    {
        idleTimer?.Dispose();
        idleTimer = null;
        if (headphones != null) headphones.Closed = true;
        monitorId = null;
        headphones = null;
        var local = monitor;
        monitor = null;
        Release(local);
        Release(monitorEndpoint);
        monitorEndpoint = null;
    }

    public void Stop()
    {
        lock (gate)
        {
            if (mix != null) mix.Closed = true;
            mix = null;
            StopClips();
            var oldDirect = direct;
            direct = null;
            Release(oldDirect);
            var oldMic = capture;
            capture = null;
            var oldCable = cable;
            cable = null;
            oldMic?.StopRecording();
            Release(oldCable);
            Release(oldMic);
            if (listener != null && watch != null)
            {
                try { listener.UnregisterEndpointNotificationCallback(watch); }
                catch (COMException) { }
            }
            Release(listener);
            listener = null;
            watch = null;
            CloseMonitor();
            foreach (var device in endpoints) Release(device);
            endpoints.Clear();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Stop();
        }
    }
}
