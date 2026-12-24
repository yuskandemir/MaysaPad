namespace MaysaPad;

internal static partial class Verification
{
    // Independent USB capture and virtual render clocks. Advance two minutes
    // per case without sleeping or opening a sound device. The nonzero
    // ramp encodes each input position, making both gaps and jumps visible.
    private static void TestCableClocks(Action<string> log)
    {
        const int seconds = 120;
        const float voice = .125f, scale = 8388608f;
        double maxBacklog = 0;
        int cases = 0, bad = 0;
        foreach (int frames in new[] {240,480,960})
        foreach (int capture in new[] {0,240,480,960})
        foreach (int ppm in new[] {-500,-100,0,100,500})
        {
            var queue = new MicQueue();
            float[] packet = new float[Math.Max(capture,frames) + 2];
            float[] output = new float[2*frames];
            int phase = 0, missing = 0, first = -1, ready = 0;
            int written = 0;
            double previous = -1;
            void Push(int length)
            {
                for (int n = 0; n < length; n++)
                    packet[n] = voice + written++ / scale;
                queue.Push(packet.AsSpan(0,length));
            }
            for (int i = 0; i < seconds*48000/frames; ++i)
            {
                phase += ppm * frames;
                int count = frames + phase / 1000000;
                phase %= 1000000;
                if (capture == 0) Push(count);
                else
                {
                    ready += count;
                    while (ready >= capture)
                    {
                        Push(capture);
                        ready -= capture;
                    }
                }
                output.AsSpan().Clear();
                queue.MixInto(output,1);
                if (first < 0 && output[0] > 0) first=i;
                if (first < 0) continue;
                if (output.AsSpan().Contains(0f))
                    for (int j=0; j<output.Length; j+=2)
                        if (output[j] == 0 || output[j+1] == 0) ++missing;
                if (missing != 0) continue;
                double start = (output[0] - voice) * scale;
                double end = (output[^2] - voice) * scale;
                if (previous >= 0)
                    Assert(Math.Abs(start-previous-1) < 1, "queue jumped between blocks");
                Assert(Math.Abs(end-start+1-frames) <= frames * .002 + .51, "queue rate");
                previous = end;
                maxBacklog = Math.Max(maxBacklog,written-end-1);
            }
            Assert(first >= 0 && first*frames <= 1920, "unbounded preroll");
            if (missing > 0) log($"Clock {capture}->{frames} frames at {ppm} ppm, missing {missing}");
            bad += missing;
            ++cases;
        }
        Assert(bad == 0, $"microphone clock dropouts {bad}");
        Assert(maxBacklog <= 2880, "growing microphone latency");
        // A mute, a flush or a full queue must discard stale speech.
        foreach (string interruption in new[] {"mute","flush","overflow"})
        {
            var q = new MicQueue();
            var output = new float[2*960];
            float[] input = new float[960];
            Array.Fill(input, .25f);
            for (int i=0; i<3; ++i) q.Push(input);
            q.MixInto(output, 1);
            Assert(!output.AsSpan().ContainsAnyExcept(.25f), "before " + interruption);
            if (interruption == "flush") q.Flush();
            if (interruption == "overflow")
                for (int i=0; i<10; ++i) q.Push(input);
            output.AsSpan().Clear();
            q.MixInto(output, interruption == "mute" ? 0 : 1);
            Assert(!output.AsSpan().ContainsAnyExcept(0f), "during " + interruption);
            Array.Fill(input, .375f);
            q.Push(input);
            q.Push(input);
            q.MixInto(output, 1);
            Assert(!output.AsSpan().ContainsAnyExcept(.375f), "stale voice after " + interruption);
        }
        log("PASS no old speech after queue mute, flush and overflow");
        log($"PASS VB-CABLE mic queue, {cases} accelerated cases at 5/10/20 ms and -500 to +500 ppm. {cases*seconds/60} simulated minutes, no gaps or jumps after startup, max remaining queue {maxBacklog/48:F2} ms");
    }
}
