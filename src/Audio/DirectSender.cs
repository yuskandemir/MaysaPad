using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace MaysaPad;

internal sealed class DirectError(string message) : InvalidOperationException(message);
internal sealed class DirectProgress
{
    private long frames;
    internal double Seconds => Interlocked.Read(ref frames) / 48000.0;
    internal volatile bool Done, Muted;
    internal void Set(double seconds) => Interlocked.Exchange(ref frames, (long)Math.Round(seconds * 48000));
}

// No microphone capture or device selection happens here. Read only the chosen
// endpoint's identity and mute state. Prepared and running sends both own a
// snapshot of the already active streams. No late join and no deferred replay.
internal sealed class DirectSender : IDisposable
{
    private static string Missing => Strings.Get("ExtensionMissing");
    private static string Unverified => Strings.Get("MicCheckFailed");
    private static string NoStream => Strings.Get("NoDirectStream");
    private static string Lost => Strings.Get("DirectStreamLost");
    private static readonly Guid Plugin = new("673266D4-15B4-4172-9EF8-0571C19B26AF");
    private static long generation = Stopwatch.GetTimestamp();
    private readonly object sync = new();
    private readonly Action<DirectProgress, string> interrupted;
    private readonly List<DirectRing> streams = new(DirectRing.Slots);
    private readonly string prefix;
    private readonly int session;
    private readonly bool lab;
    private readonly MMDevice? endpoint;
    private readonly AutoResetEvent wake = new(false);
    private volatile DirectProgress? progress;
    private AudioEndpointVolume? observed;
    private ClipLevel? volume;
    private long checkedAt, pumpedAt, reservedAt;
    private bool disposed;
    private volatile bool suspended, locked;
#if DEBUG
    private volatile bool testMute;
    internal bool SimulatedMute
    {
        get => testMute;
        set { testMute = value; if (value) MarkMuted(); }
    }
    internal string? TestFault;
    internal double MaxFeedMs;
#endif

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    internal static string? Issue(string? id)
    {
        if (string.IsNullOrEmpty(id)) return Strings.Get("SelectPhysicalMic");
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var mic = devices.GetDevice(id);
            return Inspect(mic, out _);
        }
        catch { return Unverified; }
    }

    private static string? Inspect(MMDevice mic, out Guid endpointId)
    {
        endpointId = default;
        if (mic.State != DeviceState.Active || mic.DataFlow != DataFlow.Capture ||
            AudioEngine.IsCableName(mic.FriendlyName) || AudioEngine.IsCableName(mic.DeviceFriendlyName))
            return Strings.Get("SelectPhysicalMic");
        if (!Guid.TryParse(mic.Properties[PropertyKeys.PKEY_AudioEndpoint_GUID]?.Value as string, out endpointId)
            || endpointId == Guid.Empty) return Unverified;
        // Discovery hint only. A registered CLSID never authorizes a transfer.
        using var fx = Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\" + endpointId.ToString("B") + @"\FxProperties");
        if (fx == null) return Missing;
        bool Matches(object? value) => value switch {
            string key => Guid.TryParse(key, out var parsed) && parsed == Plugin,
            string[] keys => keys.Any(k => Matches(k)),
            _ => false
        };
        const string sfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},";
        if (!Matches(fx.GetValue(sfx + "5")) && !Matches(fx.GetValue(sfx + "13"))) return Missing;
        if (fx.GetValue("{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5") is int disabled && disabled != 0)
            return Strings.Get("EnhancementsDisabled");
        return null;
    }

    internal static DirectSender Connect(string id, Action<DirectProgress, string> error)
    {
        using var devices = new MMDeviceEnumerator();
        var mic = devices.GetDevice(id);
        try
        {
            if (Inspect(mic, out var guid) is string issue) throw new DirectError(issue);
            return new DirectSender(guid, mic, error);
        }
        catch { mic.Dispose(); throw; }
    }
#if DEBUG
    internal static DirectSender Laboratory(Guid id, Action<DirectProgress, string> error)
        => new(id, null, error);
#endif
    private DirectSender(Guid id, MMDevice? device, Action<DirectProgress, string> error)
    {
        using var process = Process.GetCurrentProcess();
        session = process.SessionId;
        endpoint = device;
        interrupted = error;
        lab = device == null;
        string space = @"Global\MaysaPad.Mic.V2.";
#if DEBUG
        if (lab) space = @"Local\MaysaPad.Lab.V2.";
#endif
        prefix = space + session + "." + id.ToString("B").ToUpperInvariant() + ".";
        try
        {
            if (!lab)
            {
                observed = endpoint!.AudioEndpointVolume;
                observed.OnVolumeNotification += VolumeChanged;
                SystemEvents.SessionSwitch += SessionChanged;
                SystemEvents.PowerModeChanged += PowerChanged;
            }
            // Never share the feed deadline with long-running decoders or UI
            // tasks queued to the .NET worker pool. Wait indefinitely when idle.
            new Thread(Feed) { Name = "MaysaPad Direct", IsBackground = true,
                Priority = ThreadPriority.AboveNormal }.Start();
        }
        catch { Unsubscribe(); wake.Dispose(); throw; }
    }

    private void Feed()
    {
        int delay = Timeout.Infinite;
        try
        {
            for (;;)
            {
                wake.WaitOne(delay);
                Pump();
                lock (sync)
                {
                    if (disposed) return;
                    delay = progress == null ? Timeout.Infinite : 5;
                }
            }
        }
        finally { wake.Dispose(); }
    }

    // Latch the notification against the exact request, even if the user
    // quickly unmutes while the file is still being decoded. Never wait
    // on the sender or make another COM call from the volume callback.
    private void VolumeChanged(AudioVolumeNotificationData data)
    {
        if (data.Muted || data.MasterVolume <= 0) MarkMuted();
    }
    private void MarkMuted()
    {
        if (progress is not { } current) return;
        current.Muted = true;
        try { wake.Set(); }
        catch (ObjectDisposedException) { /* The stream was just detached. */ }
    }
    private void Unsubscribe()
    {
        if (lab) return;
        if (observed != null) observed.OnVolumeNotification -= VolumeChanged;
        observed = null;
        SystemEvents.SessionSwitch -= SessionChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
    }
    private void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect
            or SessionSwitchReason.SessionLogon) locked = false;
        else { locked = true; Interrupt(Strings.Get("SessionChanged")); }
    }
    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) suspended = false;
        if (e.Mode == PowerModes.Suspend)
        {
            suspended = true;
            Interrupt(Strings.Get("SleepStopped"));
        }
    }

    private string? Blocked()
    {
        if (locked || suspended) return Strings.Get("SessionLocked");
#if DEBUG
        if (lab) return SimulatedMute ? Strings.Get("MicMuted") : null;
#endif
        try
        {
            if (WTSGetActiveConsoleSessionId() != session) return Strings.Get("ActiveSessionChanged");
            if (endpoint?.State != DeviceState.Active) return Strings.Get("MicRemoved");
            if (endpoint.AudioEndpointVolume.Mute || endpoint.AudioEndpointVolume.MasterVolumeLevelScalar <= 0)
                return Strings.Get("MicMuted");
            return null;
        }
        catch { return Unverified; }
    }

    internal DirectProgress Reserve()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            StopCore();
            try
            {
                var reservation = progress = new DirectProgress();
                if (Blocked() is string problem) throw new DirectError(problem);
                for (int i = 0; i < DirectRing.Slots; ++i)
                    if (DirectRing.Open(prefix, i, lab) is { } ring) streams.Add(ring);
                if (streams.Count == 0) throw new DirectError(NoStream);
                reservedAt = checkedAt = pumpedAt = Stopwatch.GetTimestamp();
                if (reservation.Muted) throw new DirectError(Strings.Get("MicMuted"));
                wake.Set();
                return reservation;
            }
            catch { StopCore(); throw; }
        }
    }

    internal void Start(DirectProgress request, AudioClip clip, ClipLevel level)
    {
        lock (sync)
        {
            if (request != progress || request.Done) throw new DirectError(Lost);
            try
            {
                if (request.Muted) throw new DirectError(Strings.Get("MicMuted"));
                if (Blocked() is string problem) throw new DirectError(problem);
                if (Stopwatch.GetElapsedTime(reservedAt).TotalSeconds >= 3) throw new DirectError(Lost);
                long token = Interlocked.Increment(ref generation);
                foreach (var ring in streams)
                    if (!ring.Prepare(token, clip)) throw new DirectError(Lost);
                if (request.Muted) throw new DirectError(Strings.Get("MicMuted"));
                volume = level;
                checkedAt = pumpedAt = Stopwatch.GetTimestamp();
                foreach (var ring in streams)
                    if (!ring.Begin(pumpedAt, volume.Value)) throw new DirectError(Lost);
                wake.Set();
            }
            catch { StopCore(); throw; }
        }
    }

    private void Pump()
    {
        DirectProgress? failed = null;
        string? issue = null;
        lock (sync)
        {
            if (progress is not { } active) return;
            try
            {
                long now = Stopwatch.GetTimestamp();
                double gap = Stopwatch.GetElapsedTime(pumpedAt, now).TotalMilliseconds;
#if DEBUG
                MaxFeedMs = Math.Max(MaxFeedMs, gap);
#endif
                if (active.Muted) issue = Strings.Get("MicMuted");
                else if (gap > 160) issue = Lost;
                else if (Stopwatch.GetElapsedTime(checkedAt, now).TotalMilliseconds >= 25)
                {
                    issue = Blocked();
                    checkedAt = now;
                }
                if (volume == null)
                {
                    if (Stopwatch.GetElapsedTime(reservedAt, now).TotalSeconds >= 3) issue = Lost;
                    foreach (var ring in streams)
                        if (!ring.Current) { issue = Lost; break; }
                    if (issue == null) { pumpedAt = now; return; }
                }
                else
                {
                    bool finished = true;
                    double latest = 0, earliest = double.PositiveInfinity, limit = .065;
                    foreach (var ring in streams)
                    {
                        if (issue != null) break;
                        if (!ring.Complete && !ring.Pump(volume.Value)) { issue = Lost; break; }
                        finished &= ring.Complete;
                        latest = Math.Max(latest, ring.Seconds);
                        earliest = Math.Min(earliest, ring.Seconds);
                        limit = Math.Max(limit, ring.MaxSkew);
                    }
                    if (latest - earliest > limit) issue = Lost;
                    if (issue == null)
                    {
                        pumpedAt = now;
                        active.Set(latest);
                        if (finished) StopCore();
                        return;
                    }
                }
            }
            catch { issue = Lost; }
#if DEBUG
            TestFault = $"{issue} last gap {Stopwatch.GetElapsedTime(pumpedAt).TotalMilliseconds:F1} ms "
                + string.Join("; ", streams.Select(ring => ring.Snapshot()));
#endif
            failed = progress;
            StopCore();
        }
        if (failed != null) interrupted(failed, issue);
    }

    internal void Interrupt(string reason)
    {
        DirectProgress? request;
        lock (sync) { request = progress; StopCore(); }
        if (request != null) interrupted(request, reason);
    }
    internal void Stop() { lock (sync) StopCore(); }
    private void StopCore()
    {
        foreach (var ring in streams) ring.Dispose();
        streams.Clear();
        if (progress != null) progress.Done = true;
        progress = null;
        volume = null;
    }
    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            StopCore();
            disposed = true;
            wake.Set();
        }
        Unsubscribe();
        endpoint?.Dispose();
    }
}
