using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using NAudio.Wave;

namespace MaysaPad;

internal static partial class Verification
{
    private readonly record struct Stats(long Blocks, long Changed, long Starts, long First, long Last, long Ends,
        long Errors, long Samples, long EndedAt, bool Mixing, double Voice, double Clip, double Peak)
    {
        internal static Stats Read(string line)
        {
            string[] p = line.Split(' ');
            Assert(p.Length == 14 && p[0] == "STAT", "Bad lab response " + line);
            long N(int i) => long.Parse(p[i], CultureInfo.InvariantCulture);
            double D(int i) => double.Parse(p[i], CultureInfo.InvariantCulture);
            return new(N(1), N(2), N(3), N(4), N(5), N(6), N(7), N(8), N(9), N(10) == 1, D(11), D(12), D(13));
        }
    }

    private sealed class Receiver : IDisposable
    {
        private readonly Process process;
        private string Line() => process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5))
            .GetAwaiter().GetResult() ?? throw new IOException(process.StandardError.ReadToEnd());
        internal Receiver(Guid endpoint, int rate = 48000, int channels = 1, string mode = "default", int periodMs = 10)
        {
            var path = Path.GetFullPath("MaysaPadLab.exe");
            var start = new ProcessStartInfo(path) {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "--listen", endpoint.ToString("B"), rate.ToString(), channels.ToString(), mode, periodMs.ToString() }
            };
            process = Process.Start(start) ?? throw new IOException(path);
            try { Assert(Line() == "READY", "Lab startup failed."); }
            catch { Dispose(); throw; }
        }
        internal void Control(string command)
        {
            process.StandardInput.WriteLine(command);
            Assert(Line() == "OK", "Control " + command);
        }
        internal Stats Stats()
        {
            process.StandardInput.WriteLine("stats");
            return Verification.Stats.Read(Line());
        }
        internal Stats Until(Func<Stats, bool> predicate, int timeout = 3000)
        {
            long start = Stopwatch.GetTimestamp();
            Stats state;
            do
            {
                state = Stats();
                if (predicate(state)) return state;
                Thread.Sleep(2);
            } while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < timeout);
            throw new TimeoutException("No matching snapshot. " + state);
        }
        public void Dispose()
        {
            try
            {
                if (!process.HasExited) process.StandardInput.WriteLine("quit");
                if (!process.WaitForExit(3000)) { process.Kill(); process.WaitForExit(); }
            }
            finally { process.Dispose(); }
        }
    }

    private static string Tone(string folder, string name, double seconds)
    {
        var path = Path.Combine(folder, name + ".wav");
        int frames = (int)Math.Round(seconds * 48000);
        using var file = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
        float[] samples = new float[9600];
        for (int f = 0; f < 4800; ++f)
            samples[f * 2] = samples[f * 2 + 1] = (float)(.2 * Math.Sin(2 * Math.PI * f * 1000 / 48000));
        for (int i = 0; i < frames; i += 4800)
            file.WriteSamples(samples, 0, Math.Min(frames - i, 4800) * 2);
        return path;
    }

    private static void WaitIdle(AudioEngine engine, int timeout = 2000)
        => Assert(SpinWait.SpinUntil(() => !engine.SendActive, timeout), "sender remained active");
    private static void ShouldFail(Action action, string label)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Expected refusal " + label);
    }

    private static void TestDirect(string folder, Action<string> log)
    {
        var shortClip = Tone(folder, "short", .032);
        var longClip = Tone(folder, "sample", 2.12);
        var medium = Tone(folder, "loop", .3);
        TestCableClocks(log);
        TestTransportGuards(log);
        TestRingFidelity(log);
        TestCableAndSwitch(medium, log);
        TestResetGuard(log);
        var errors = new ConcurrentQueue<string>();
        var id = Guid.NewGuid();
        using var engine = new AudioEngine();
        engine.Error += errors.Enqueue;
        Assert(!engine.Running && !engine.DirectActive, "cold state");
        ShouldFail(() => engine.StartDirect("missing-mic", null), "no mic");
        var sender = engine.StartLaboratory(id);
        Assert(engine.Running && engine.DirectActive, "direct mode");
        ShouldFail(() => engine.Play(shortClip, 1, false, null), "no listener");
        Assert(!engine.SendActive, "deferred send");
        using var raw = new Receiver(id, 48000, 1, "raw");
        using var other = new Receiver(Guid.NewGuid());
        ShouldFail(() => engine.Play(shortClip, 1, false, null), "RAW or different endpoint");
        using var first = new Receiver(id);
        using var second = new Receiver(id, 44100, 2, "comm");
        Thread.Sleep(40);
        Assert(first.Stats().Changed == 0 && second.Stats().Changed == 0, "late join");
        log("PASS cold state, no queue, unrelated endpoint and RAW refused");

        long started = Stopwatch.GetTimestamp();
        engine.Play(shortClip, 1, false, null);
        var a = first.Until(s => s.Ends == 1);
        var b = second.Until(s => s.Ends == 1);
        WaitIdle(engine);
        Assert(a.Starts == 1 && b.Starts == 1 && a.Changed == 4 && b.Changed == 4
            && a.Errors + b.Errors == 0 && a.Peak > .19 && b.Peak > .18, "32 ms samples " + a + " / " + b);
        log($"PASS first 32 ms, 48k mono and 44.1k stereo. Cold start {Stopwatch.GetElapsedTime(started, a.First).TotalMilliseconds:F2} ms");
        first.Control("clear"); second.Control("clear");
        engine.Play(longClip, 1, false, null);
        first.Until(s => s.Changed > 10);
        using (var late = new Receiver(id))
        {
            a = first.Until(s => s.Ends == 1);
            b = second.Until(s => s.Ends == 1);
            WaitIdle(engine);
            Assert(late.Stats().Changed == 0, "late stream replay");
        }
        Assert(a.Starts == 1 && b.Starts == 1 && a.Changed == 212 && b.Changed == 212 &&
            a.Errors + b.Errors == 0 && a.Voice is > .098 and < .102 && b.Voice is > .098 and < .102
            && a.Clip is > .195 and < .205 && b.Clip is > .19 and < .21, "duration or tone " + a + " / " + b);
        log($"PASS 2.12 s two independent readers 212 + 212 blocks. 300 Hz mic {a.Voice:F5} / {b.Voice:F5}. 1000 Hz clip {a.Clip:F5} / {b.Clip:F5}. No late join");

        first.Control("clear"); second.Control("clear");
        first.Control("silent");
        engine.Play(medium, 1, false, null);
        a = first.Until(s => s.Ends == 1);
        WaitIdle(engine);
        Assert(a.Changed == 30 && Math.Abs(a.Voice) < .001 && a.Clip > .19, "silent mic");
        first.Control("voice");
        log("PASS silent voice buffer becomes valid while a clip is present");
        var starts = new List<double>();
        var stops = new List<double>();
        for (int i = 0; i < 100; ++i)
        {
            first.Control("clear"); second.Control("clear");
            started = Stopwatch.GetTimestamp();
            engine.Play(medium, 1, false, null);
            a = first.Until(s => s.Mixing);
            b = second.Until(s => s.Mixing);
            starts.Add(Stopwatch.GetElapsedTime(started, Math.Max(a.First,b.First)).TotalMilliseconds);
            var stop = Stopwatch.GetTimestamp();
            engine.StopClips();
            a = first.Until(s => !s.Mixing);
            b = second.Until(s => !s.Mixing);
            stops.Add(Stopwatch.GetElapsedTime(stop, Math.Max(a.EndedAt, b.EndedAt)).TotalMilliseconds);
            Assert(a.Starts == 1 && b.Starts == 1 && a.Errors + b.Errors == 0 && !engine.SendActive, "repeat");
        }
        starts.Sort(); stops.Sort();
        log($"100 sends to two hosts. Start ms median {starts[49]:F2}, p95 {starts[94]:F2}, max {starts[^1]:F2}. Stop p95 {stops[94]:F2}, max {stops[^1]:F2}");
        Assert(starts[94] <= 50 && stops[^1] <= 50 && starts[0] >= 0 && stops[0] >= 0, "latency budget");
        Assert(errors.IsEmpty, "unexpected error " + string.Join(", ",errors));

        // Destroy our own isolated sender without disposing it, leaving both native hosts alive.
        first.Control("clear"); second.Control("clear");
        using (var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) {
            CreateNoWindow = true, UseShellExecute = false,
            ArgumentList = { "--direct-child", id.ToString("B") }
        })!)
        {
            try
            {
                first.Until(s => s.Changed >= 3);
                second.Until(s => s.Mixing);
                var crash = Stopwatch.GetTimestamp();
                child.Kill();
                child.WaitForExit();
                a = first.Until(s => !s.Mixing);
                b = second.Until(s => !s.Mixing);
                double expiry = Stopwatch.GetElapsedTime(crash, Math.Max(a.EndedAt, b.EndedAt)).TotalMilliseconds;
                Assert(expiry is > 0 and <= 250, "crash time " + expiry);
                log($"PASS forced local sender exit, both streams silent again in {expiry:F2} ms");
            }
            finally { if (!child.HasExited) child.Kill(); }
        }

        first.Control("clear"); second.Control("clear");
        sender.SimulatedMute = true;
        ShouldFail(() => engine.Play(medium, 1, false, null), "mute");
        sender.SimulatedMute = false;
        engine.Play(longClip, 1, false, null);
        first.Until(s => s.Mixing);
        second.Until(s => s.Mixing);
        long muteAt = Stopwatch.GetTimestamp();
        sender.SimulatedMute = true;
        WaitIdle(engine);
        a = first.Until(s => !s.Mixing);
        b = second.Until(s => !s.Mixing);
        var cut = Stopwatch.GetElapsedTime(muteAt, Math.Max(a.EndedAt,b.EndedAt)).TotalMilliseconds;
        Assert(cut is >= 0 and <= 50 && a.EndedAt >= muteAt && b.EndedAt >= muteAt, "mute cutoff " + cut);
        log($"PASS both readers stopped after a simulated mute notification within {cut:F2} ms");
        sender.SimulatedMute = false;
        Assert(SpinWait.SpinUntil(() => !errors.IsEmpty, 1000) && errors.TryDequeue(out var muted)
            && muted.Contains("muted"), "mute not detected");
        first.Control("clear");
        engine.Play(longClip, 1, false, null);
        first.Until(s => s.Mixing);
        sender.Interrupt("test lock");
        first.Until(s => !s.Mixing);
        Assert(errors.TryDequeue(out var stopped) && stopped == "test lock" && !engine.SendActive, "lock");
        first.Control("clear"); second.Control("clear");
        engine.Play(longClip, 1, false, null);
        first.Until(s => s.Mixing); second.Until(s => s.Mixing);
        second.Control("pause");
        WaitIdle(engine);
        a = first.Until(s => !s.Mixing);
        b = second.Stats();
        second.Control("resume");
        Thread.Sleep(100);
        Assert(first.Stats().Changed == a.Changed && second.Stats().Changed == b.Changed, "reconnected replay");
        Assert(SpinWait.SpinUntil(() => !errors.IsEmpty, 1000) && errors.TryDequeue(out _), "stale reader");
        log("PASS mute before and during play, lock, suspended reader, resume without replay");

        first.Control("clear"); second.Control("clear");
        engine.Play(longClip, .2f, false, null);
        a = first.Until(s => s.Changed >= 5);
        Assert(a.Peak is > .038 and < .042 && engine.SendPosition > 0, "gain / position");
        engine.SetLiveVolume(false, 1);
        first.Until(s => s.Peak > .18);
        engine.SetLiveVolume(false, 0);
        first.Until(s => !s.Mixing);
        engine.StopClips();
        for (int i = 0; i < 100; ++i) engine.Play(medium, .4f, false, null);
        engine.StopClips();
        Thread.Sleep(50);
        first.Control("clear"); second.Control("clear");
        Thread.Sleep(150);
        Assert(first.Stats().Changed + second.Stats().Changed == 0 && errors.IsEmpty, "stale decode");
        Assert(raw.Stats().Changed == 0 && other.Stats().Changed == 0, "wrong target");
        engine.Stop();
        Assert(!engine.Running && !engine.Playing && !engine.DirectActive, "shutdown");
        log("PASS gain, cursor, 100 rapid replacements, no decoder replay, no leakage, clean shutdown");
    }

    private static void Soak(string folder, Action<string> log)
    {
        var path = Tone(folder, "continuous", 60);
        AudioEngine.Warm(path);
        var id = Guid.NewGuid();
        using var a = new Receiver(id);
        using var b = new Receiver(id, 44100, 2, "comm");
        using var engine = new AudioEngine();
        var errors = new ConcurrentQueue<string>();
        engine.Error += errors.Enqueue;
        var sender = engine.StartLaboratory(id);
        long start = Stopwatch.GetTimestamp();
        for (var i = 1; i <= 30; ++i)
        {
            a.Control("clear"); b.Control("clear");
            engine.Play(path, 1, false, null);
            WaitIdle(engine, 70000);
            var left = a.Until(x => !x.Mixing);
            var right = b.Until(x => !x.Mixing);
            log($"minute={i} elapsed={Stopwatch.GetElapsedTime(start).TotalSeconds:F2}s blocks={left.Changed}/{right.Changed} starts={left.Starts}/{right.Starts} errors={left.Errors + right.Errors + errors.Count} voice={left.Voice:F5} clip={right.Clip:F5} maxFeed={sender.MaxFeedMs:F2}ms");
            if (sender.TestFault != null) log("Transport " + sender.TestFault);
            Assert(sender.TestFault == null && errors.IsEmpty && left.Errors + right.Errors == 0 && left.Changed == 6000 && right.Changed == 6000
                && left.Starts == 1 && right.Starts == 1 && left.Voice > .098 && right.Clip > .19, "soak discontinuity");
        }
        log("PASS 30 minutes at wall-clock speed in two offline hosts.");
    }

    internal static async void DirectRun(Application app, string[] args)
    {
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (args[0] == "--direct-child")
        {
            try
            {
                // The parent terminates this process mid-send. No sound device or file is opened.
                using var sender = DirectSender.Laboratory(Guid.Parse(args[1]), (_,_) => { });
                var level = new ClipLevel(1);
                var samples = new float[48000 * 2 * 4];
                Array.Fill(samples,.15f);
                sender.Start(sender.Reserve(), new AudioClip(samples,samples.Length),level);
                await Task.Delay(5000);
                app.Shutdown(0);
            }
            catch { app.Shutdown(1); }
            return;
        }
        bool soak = args[0] == "--soak-direct";
        bool stress = !soak && args.Length == 2 && args[1] == "--stress";
        bool longClip = !soak && args.Length == 2 && args[1] == "--long-clip";
        string file = soak ? "soak.txt" : stress ? "stress.txt" : longClip ? "long-clip.txt" : "direct.txt";
        File.WriteAllText(file, "Offline only. Windows APO DLL in user processes. Synthetic signals, no device capture.\n");
        void Log(string line) => File.AppendAllText(file, line + "\n");
        var folder = Directory.CreateTempSubdirectory("MaysaPad-Lab-");
        int result = 0;
        try
        {
            await Task.Run(() => {
                if (soak) Soak(folder.FullName, Log);
                else if (stress) StressDirect(folder.FullName,Log);
                else if (longClip) LongClipDirect(folder.FullName,Log);
                else TestDirect(folder.FullName, Log);
            });
            if (!soak && !stress && !longClip)
            {
                await Fixture(folder.FullName, Log);
                await DirectButtonChecks(folder.FullName, Log);
            }
            Log("PASS");
        }
        catch (Exception e) { Log("FAIL " + e); result = 1; }
        finally
        {
            if (folder.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath())
                && folder.Name.StartsWith("MaysaPad-Lab-",StringComparison.Ordinal)) folder.Delete(true);
        }
        app.Shutdown(result);
    }
}
