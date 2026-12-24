using System.Collections.Concurrent;
using System.Diagnostics;

namespace MaysaPad;

internal static partial class Verification
{
    private static void LongClipDirect(string folder, Action<string> log)
    {
        const int duration = 300;
        var path = Tone(folder,"five minutes",duration);
        Assert(AudioEngine.Duration(path) == duration, "five minute limit");
        var id = Guid.NewGuid();
        using var a = new Receiver(id,48000,2,"default",5);
        using var b = new Receiver(id,48000,1,"default",10);
        using var c = new Receiver(id,44100,2,"comm",20);
        using var engine = new AudioEngine();
        var errors = new ConcurrentQueue<string>();
        engine.Error += errors.Enqueue;
        var route = engine.StartLaboratory(id);
        var start = Stopwatch.GetTimestamp();
        engine.Play(path,1,false,null);
        a.Until(x => x.Mixing,5000);
        b.Until(x => x.Mixing);
        c.Until(x => x.Mixing);
        var latest = Math.Max(a.Stats().First,Math.Max(b.Stats().First,c.Stats().First));
        log($"Uncached 300 s WAV. Last of three readers began in {Stopwatch.GetElapsedTime(start,latest).TotalMilliseconds:F2} ms");
        for (int i=1; i<=10; ++i)
        {
            if (SpinWait.SpinUntil(() => !engine.SendActive,TimeSpan.FromSeconds(30))) break;
            log($"Elapsed {Stopwatch.GetElapsedTime(start).TotalSeconds:F2} s, cursor {engine.SendPosition:F2} s, blocks {a.Stats().Changed}/{b.Stats().Changed}/{c.Stats().Changed}");
        }
        WaitIdle(engine,5000);
        if (route.TestFault != null) log(route.TestFault);
        Assert(errors.IsEmpty && route.TestFault == null, "five minute playback interrupted");
        void CheckDuration(Receiver host,int ms)
        {
            var result = host.Until(x => !x.Mixing);
            double elapsed = Stopwatch.GetElapsedTime(result.First,result.EndedAt).TotalSeconds;
            log($"{ms} ms reader, blocks {result.Changed}, starts {result.Starts}, errors {result.Errors}, duration {elapsed:F3} s, level {result.Clip:F5}");
            Assert(result.Starts == 1 && result.Ends == 1 && result.Errors == 0 &&
                result.Changed == duration * 1000 / ms && result.Clip is > .19 and < .21 &&
                Math.Abs(elapsed-duration) < .2, "long clip " + ms);
        }
        CheckDuration(a,5);
        CheckDuration(b,10);
        CheckDuration(c,20);
        log("PASS one full-length clip in three simultaneous hosts at 5, 10 and 20 ms");
    }

    private static void StressDirect(string folder, Action<string> log)
    {
        var samples = Tone(folder, "trial", 2);
        var clip = ClipCache.Get(samples);
        var id = Guid.NewGuid();
        var errors = new ConcurrentQueue<string>();
        using var engine = new AudioEngine();
        engine.Error += errors.Enqueue;
        engine.StartLaboratory(id);
        // Removing the only reader invalidates the send. A new stream must
        // never get any samples until the next explicit request.
        for (int i = 0; i < 12; ++i)
        {
            using (var receiver = new Receiver(id, i%2==0 ? 48000 : 44100, i%2 + 1))
            {
                var before = receiver.Until(s => s.Blocks >= 4);
                Assert(before.Changed == 0, "reconnected receiver got old samples");
                engine.Play(samples,.4f,false,null);
                receiver.Until(s => s.Mixing);
            }
            WaitIdle(engine);
            Assert(SpinWait.SpinUntil(() => !errors.IsEmpty, 2000) && errors.TryDequeue(out var problem)
                && problem.Contains("closed"), "no notification on disappearing stream");
        }
        log("PASS 12 live receiver removals and restarts. No stale samples on reattach");
        engine.Stop();

        using var a = new Receiver(id);
        using var b = new Receiver(id,44100,2,"comm");
        using var process = Process.GetCurrentProcess();
        var level = new ClipLevel(.25f);
        int interruptions = 0;
        void Notify(DirectProgress _,string message) => Interlocked.Increment(ref interruptions);
        (int handles,int threads,long managed) Snapshot()
        {
            Thread.Sleep(350);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            process.Refresh();
            return (process.HandleCount,process.Threads.Count,GC.GetTotalMemory(false));
        }
        void Cycle(int sessions,int plays)
        {
            for (int i = 0; i < sessions; i++)
            {
                using var sender = DirectSender.Laboratory(id, Notify);
                for (int j = 0; j < plays; j++)
                {
                    var cursor = sender.Reserve();
                    sender.Start(cursor,clip,level);
                    sender.Stop();
                    Assert(cursor.Done,"stopped generation still active");
                }
                Thread.Sleep(2);
            }
        }
        Cycle(10, 5);
        var baseline = Snapshot();
        for (int batch = 1; batch <= 5; batch++)
        {
            Cycle(40,25);
            var stats = Snapshot();
            log($"plays={batch*1000} sessions={batch*40} processHandles={stats.handles} threads={stats.threads} managedBytes={stats.managed}");
        }
        var final = Snapshot();
        log($"Process handles {baseline.handles} -> {final.handles}, threads {baseline.threads} -> {final.threads}, live managed bytes {baseline.managed} -> {final.managed}");
        Assert(final.handles <= baseline.handles + 12 && final.threads <= baseline.threads + 5, "handle retention");
        Assert(final.managed <= baseline.managed + 2*1024*1024, "unbounded managed retention");
        Assert(interruptions == 0 && errors.IsEmpty,"unexpected interruption");
        a.Control("clear"); b.Control("clear");
        Thread.Sleep(120);
        Assert(a.Stats().Changed + b.Stats().Changed == 0,"residual after stop");
        engine.StartLaboratory(id);
        engine.Play(samples,1,false,null);
        var first = a.Until(s => s.Changed >= 5);
        var second = b.Until(s => s.Changed >= 5);
        Assert(first.Peak > .18 && second.Peak > .18,"post-stress audio");
        engine.Stop();
        a.Until(s => !s.Mixing);
        b.Until(s => !s.Mixing);
        log("PASS 5000 immediate start/stop pairs, 200 sender sessions and post-stress transmission");
    }
}
