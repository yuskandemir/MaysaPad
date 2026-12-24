using NAudio.Wave;

namespace MaysaPad;

public static class WaveChecks
{
    public static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Waveform test • " + reason);
        }
        foreach (double dpi in new[] { 1d, 1.25, 1.5, 2 })
        foreach (double width in new[] { 56d, 140, 220, 660, 941, 1540, 3600 })
        foreach (double seconds in new[] { 1 / 48000d, .0142, .1, .32, 1.01, 2.33, 8, 9.999, 59.999, 60, 62.75, 123.45, 299.999, 300 })
        {
            double right = -14;
            foreach (var label in WaveView.Labels(width, 5, dpi, seconds))
            {
                Check(label.Left >= right + 14 - .001, "ruler labels must not overlap");
                right = label.Left + label.Text.Width;
                Check(right <= width + .001 && label.Text.Height < 16, "ruler bounds");
            }
            if (width >= 140) Check(right > width - 1.01, "last label right aligned");
        }
        var path = Path.Combine(Path.GetTempPath(), "mp-wave-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            using (var output = new WaveFileWriter(path, new WaveFormat(48000, 16, 2)))
            {
                for (int i = 0; i < 48000; i++)
                {
                    float sample = i switch { 16000 => .8f, 47999 => .3f, _ => 0 };
                    output.WriteSample(sample);
                    output.WriteSample(-sample);
                }
            }
            var full = WaveCache.ReadAsync(path, false, default);
            var mini = WaveCache.ReadAsync(path, true, default);
            var wave = full.GetAwaiter().GetResult();
            Check(ReferenceEquals(wave, mini.GetAwaiter().GetResult()), "shared cache");
            Check(wave.Duration == 1 && wave.Bins.Length is > 4000 and <= 8192, "duration and envelope");
            Check(wave.Bins[0] is { Min: 0, Max: 0, Rms: 0, Samples: > 0 } && Math.Abs(wave.Peak - .8f) < .001, "silence and peak");
            Check(wave.Bins.Count(x => x.Min < -.79f && x.Max > .79f) == 1, "stereo extrema");
            Check(wave.Bins[^1].Max > .29f, "last sample preserved");
            var whole = wave.Bins.Aggregate((a, b) => a.Merge(b));
            Check(whole.Samples == 96000 && Math.Abs(whole.Rms - Math.Sqrt((.8 * .8 + .3 * .3) / 48000)) < .000001,
                "out of phase stereo energy and final partial column");
            try
            {
                WaveCache.ReadAsync(path, true, new CancellationToken(true)).GetAwaiter().GetResult();
                Check(false, "cancel");
            }
            catch (OperationCanceledException) { }
            using (var output = new WaveFileWriter(path, new WaveFormat(44100, 16, 1)))
                output.WriteSample(.5f);
            var tiny = WaveCache.ReadAsync(path, false, default).GetAwaiter().GetResult();
            Check(tiny.Bins.Length == 1 && tiny.Peak > .49f && tiny.Peak < .51f, "short file and cache invalidation");
            Check(tiny.Bins[0].Samples == 1 && Math.Abs(tiny.Bins[0].Rms - tiny.Peak) < .000001, "single mono sample");
        }
        finally { File.Delete(path); }
    }
}
