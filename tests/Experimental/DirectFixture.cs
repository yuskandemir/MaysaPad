using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace MaysaPad;

internal static partial class Verification
{
    // Export two passes of the app's stock countdown. Only the second pass
    // also contains the short "Level up" clip. No recording is involved.
    private static async Task Fixture(string root, Action<string> log)
    {
        float[] mic, clip;
        using (var db = new Library(Path.Combine(root, "Example")))
        {
            var sounds = db.Load();
            var baseClip = ClipCache.Get(db.PathOf(sounds.Single(x => x.Name == "Countdown")));
            var addition = ClipCache.Get(db.PathOf(sounds.Single(x => x.Name == "Level up")));
            var stereo = new float[addition.Count];
            new ClipCursor(addition, new ClipLevel(.65f)).Mix(stereo, false);
            mic = new float[baseClip.Count / 2];
            clip = new float[stereo.Length / 2];
            for (int i = 0; i < mic.Length; ++i) mic[i] = baseClip.Samples[2*i];
            for (int i = 0; i < clip.Length; ++i) clip[i] = stereo[2*i];
        }
        const int offset = 20160;
        var start = new ProcessStartInfo(Path.GetFullPath("MaysaPadLab.exe"), "--fixture") {
            UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
        };
        using var process = Process.Start(start) ?? throw new IOException();
        var result = new byte[2 * mic.Length * sizeof(float)];
        try
        {
            using (var writer = new BinaryWriter(process.StandardInput.BaseStream))
            {
                writer.Write(mic.Length); writer.Write(clip.Length); writer.Write(offset);
                writer.Write(MemoryMarshal.AsBytes(mic.AsSpan()));
                writer.Write(MemoryMarshal.AsBytes(clip.AsSpan()));
            }
            await process.StandardOutput.BaseStream.ReadExactlyAsync(result).AsTask().WaitAsync(TimeSpan.FromSeconds(8));
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert(process.ExitCode == 0, "fixture " + await process.StandardError.ReadToEndAsync());
        }
        finally { if (!process.HasExited) process.Kill(); }
        var actual = MemoryMarshal.Cast<byte, float>(result.AsSpan()).ToArray();
        Assert(actual.AsSpan(0,mic.Length).SequenceEqual(mic), "dry pass must be bit-identical");
        double max = 0;
        for (int i = 0; i < mic.Length; ++i)
        {
            float expected = mic[i] + (i >= offset && i-offset < clip.Length ? clip[i-offset] : 0f);
            max = Math.Max(max, Math.Abs(actual[mic.Length + i] - expected));
        }
        Assert(max <= .000001, $"fixture error {max}");
        using (var file = new WaveFileWriter("Mix.wav",new WaveFormat(48000,16,1)))
        {
            file.WriteSamples(actual, 0, mic.Length);
            file.WriteSamples(new float[20160], 0, 20160);
            file.WriteSamples(actual,mic.Length,mic.Length);
        }
        log($"PASS A/B example via DLL. {mic.Length} dry and {mic.Length} mixed samples, 13 callback sizes, max absolute error {max:G4}");
    }
}
