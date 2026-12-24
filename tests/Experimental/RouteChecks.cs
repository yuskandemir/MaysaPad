using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace MaysaPad;

internal static partial class Verification
{
    private static void TestTransportGuards(Action<string> log)
    {
        // A valid packet shape in an ordinary user-owned mapping is insufficient
        // for the service route. No real endpoint is involved.
        var prefix = @"Local\MaysaPad.Test." + Guid.NewGuid().ToString("N") + ".";
        using var section = MemoryMappedFile.CreateNew(prefix + "0", 32768);
        using var view = section.CreateViewAccessor();
        void Pulse() => view.Write(16, Stopwatch.GetTimestamp());
        void Denied(string reason, bool lab = true)
        {
            using var mapped = DirectRing.Open(prefix,0,lab);
            Assert(mapped == null,"Invalid receiver " + reason);
        }
        view.Write(48,1L);
        Pulse();
        Denied("empty header");
        view.Write(0,0x3541594D);
        view.Write(4,2);
        view.Write(100,480);
        view.Write(8,48000);
        view.Write(12,1);
        Denied("ordinary owner in service namespace", false);
        view.Write(4,1);
        Denied("legacy layout");
        view.Write(4,2);
        view.Write(100,0);
        Denied("empty block");
        view.Write(100,4081);
        Denied("excessive block");
        view.Write(100,480);
        view.Write(8,32000);
        Denied("unsupported capture rate");
        view.Write(8,44100);
        view.Write(12,8);
        Denied("unsupported capture layout");
        view.Write(12,2);
        view.Write(16,Stopwatch.GetTimestamp() - Stopwatch.Frequency);
        Denied("stale");
        view.Write(16,long.MaxValue);
        Denied("future");
        view.Write(48,0L);
        Pulse();
        Denied("offline");
        view.Write(48,1L);
        Pulse();
        using var ok = DirectRing.Open(prefix,0,true);
        Assert(ok?.Rate == 44100, "matching lab header");
        Assert(ok!.Prepare(123, new AudioClip(new float[9600],9600)), "prepare");
        Assert(ok.Begin(Stopwatch.GetTimestamp(), 1), "publish");
        Thread.Sleep(135);
        Pulse();
        Assert(ok.Current && !ok.Pump(1), "missing acknowledgement despite live heartbeat");
        view.Write(104,1L);
        Pulse();
        Assert(!ok.Current, "reservation after reset");
        log("PASS legacy layout, block bounds, 120 ms acknowledgement timeout and changed epoch");
        using var shortSection = MemoryMappedFile.CreateNew(prefix + "1", 4096);
        using var tooSmall = DirectRing.Open(prefix,1,true);
        Assert(tooSmall == null,"truncated view");
        log("PASS service owner required. Empty, truncated, stale, future, offline and incompatible receivers refused");
    }

    private static void TestResetGuard(Action<string> log)
    {
        var id = Guid.NewGuid();
        using var host = new Receiver(id);
        using var sender = DirectSender.Laboratory(id, (_,_) => { });
        var level = new ClipLevel(1);
        var samples = new float[48000 * 2];
        Array.Fill(samples, .15f);
        var clip = new AudioClip(samples,samples.Length);

        // A new heartbeat after Reset must not revive a send pending decode.
        var pending = sender.Reserve();
        var before = host.Stats().Blocks;
        host.Control("reset");
        host.Until(s => s.Blocks >= before + 4);
        ShouldFail(() => sender.Start(pending,clip,level), "reset during decode");
        Assert(pending.Done && host.Stats().Changed == 0, "pending reset replay");
        pending = sender.Reserve();
        sender.SimulatedMute = true;
        sender.SimulatedMute = false;
        ShouldFail(() => sender.Start(pending,clip,level), "brief mute during decode");
        Assert(pending.Done && host.Stats().Changed == 0, "pending mute replay");

        // With only one reader, a short stall cannot be detected by comparing
        // playheads. It must be rejected against the common start timestamp.
        var active = sender.Reserve();
        sender.Start(active,clip,level);
        host.Until(s => s.Changed >= 4);
        host.Control("pause");
        var paused = host.Stats();
        Thread.Sleep(115);
        host.Control("resume");
        var resumed = host.Until(s => s.Blocks >= paused.Blocks + 5);
        Assert(!resumed.Mixing && resumed.Changed == paused.Changed && active.Done, "short stall replay");
        host.Control("clear");
        active = sender.Reserve();
        sender.Start(active,clip,level);
        host.Until(s => s.Changed >= 3);
        host.Control("reset");
        Assert(SpinWait.SpinUntil(() => active.Done, 500), "active reset not delivered");
        host.Until(s => !s.Mixing);
        var stopped = host.Stats();
        var later = host.Until(s => s.Blocks >= stopped.Blocks + 5);
        Assert(stopped.Changed == later.Changed && later.Starts == 1, "active reset replay");
        host.Control("clear");
        var fresh = sender.Reserve();
        sender.Start(fresh,clip,level);
        var played = host.Until(s => s.Ends == 1);
        Assert(played.Changed == 100 && played.Starts == 1 && played.Errors == 0, "fresh send after reset");
        log("PASS reset and brief mute during decode, 115 ms reader stall, reset while playing and fresh explicit send");
    }

    private static void TestCableAndSwitch(string path, Action<string> log)
    {
        const string output = "MaysaPad.Offline.Monitor";
        using var engine = new AudioEngine();
        var monitor = new AudioMixer(true);
        var cable = engine.StartCableLaboratory(monitor);
        Assert(engine.Running && !engine.DirectActive, "cable only");
        var samples = new byte[480 * 2 * 4];
        float Render(AudioMixer mixer)
        {
            mixer.Read(samples,0,samples.Length);
            return MemoryMarshal.Cast<byte,float>(samples)[2 * 156];
        }
        // The known clip reaches its positive peak at frame 156. The 3 ms
        // attack has finished. A constant input stands in for the microphone.
        float[] voice = Enumerable.Repeat(.125f, 1920).ToArray();
        engine.Play(path, .5f, true, output);
        Assert(SpinWait.SpinUntil(() => !monitor.Idle,1500), "preview load");
        cable.Microphone!.Push(voice);
        Assert(Math.Abs(Render(cable) - .125f) < .001 && Math.Abs(Render(monitor) - .1f) < .001,
            "preview on physical monitor only");
        engine.StopPreview();
        Render(monitor);
        engine.Play(path,.5f,false,output);
        Assert(SpinWait.SpinUntil(() => !cable.Idle && !monitor.Idle,1500),"load both buses");
        Assert(Math.Abs(Render(cable) - .225f) < .001 && Math.Abs(Render(monitor) - .1f) < .001,
            "voice plus clip, local no sidetone");
        engine.Muted = true;
        engine.SetLiveVolume(false,1);
        Assert(Math.Abs(Render(cable) - .2f) < .001, "muted voice, live gain");
        engine.StopClips();
        Render(cable);
        Assert(Render(cable) == 0 && !engine.Playing && engine.Running, "stop clip only");
        engine.Muted = false;
        var id = Guid.NewGuid();
        using var host = new Receiver(id);
        var directMonitor = new AudioMixer(true);
        engine.StartLaboratory(id,directMonitor);
        Assert(engine.DirectActive && cable.Closed && monitor.Closed && Render(cable) == 0, "detach prior route");
        engine.Play(path, .5f, false, output);
        host.Until(s => s.Mixing);
        Assert(Math.Abs(Render(directMonitor) - .1f) < .001 && Render(cable) == 0, "direct with monitor");
        var other = engine.StartCableLaboratory(new AudioMixer(true));
        host.Until(s => !s.Mixing);
        Assert(engine.Running && !engine.DirectActive && directMonitor.Closed && !engine.Playing
            && Render(other) == 0, "no double routing after switch");
        engine.Stop();
        Assert(other.Closed && !engine.Running, "cable full stop");
        log("PASS AudioEngine routing with virtual test buffers. Preview, voice, mute, monitor, live volume, cable to direct and back");
    }
}
