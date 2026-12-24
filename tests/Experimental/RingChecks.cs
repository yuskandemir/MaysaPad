using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaysaPad;

internal static partial class Verification
{
    private sealed class FixedStereo(float[] source) : ISampleProvider
    {
        private int offset;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
        public int Read(float[] buffer, int start, int count)
        {
            int n = Math.Min(count,source.Length - offset);
            source.AsSpan(offset,n).CopyTo(buffer.AsSpan(start));
            offset += n;
            return n;
        }
    }

    // The periodic tone test cannot spot a skipped or repeated whole period.
    // Read a nonperiodic stereo signal directly from the sender's ring in
    // unequal chunks and compare every sample to a contiguous reference.
    private static void TestRingFidelity(Action<string> log)
    {
        const int capacity = 4080;
        int[] blocks = [441, 960, 48, 880, 479, 480, 1, 137, 240, 1024, 413, 239, 481];
        int[] sizes = [1, 7, 143, 144, 145, 1536, 4079, 4080, 4081, 4440, 4441, 4442,
            8160, 8161, 12345, 48000, 146773, 480000];
        string prefix = @"Local\MaysaPad.Fidelity." + Guid.NewGuid().ToString("N") + ".";
        using var section = MemoryMappedFile.CreateNew(prefix + "0", 32768);
        using var view = section.CreateViewAccessor();
        void Pulse() => view.Write(16,Stopwatch.GetTimestamp());
        view.Write(0,0x3541594D);
        view.Write(4,2);
        view.Write(12,2);
        view.Write(48,1L);
        view.Write(100,blocks.Max());
        long token = 200;
        var random = new Random(53);
        foreach (var rate in new[] {48000,44100})
        {
            view.Write(8,rate);
            double peakError = 0;
            int count = 0, wraps = 0;
            foreach (var size in sizes)
            {
                var input = new float[size*2];
                var faded = new float[size*2];
                for (int i = 0; i < size; ++i)
                {
                    float gain = Math.Min(144,Math.Min(i,size-i)) / 144f;
                    for (int c = 0; c < 2; ++c)
                    {
                        input[2*i+c] = random.NextSingle() - .5f;
                        faded[2*i+c] = input[2*i+c] * gain;
                    }
                }
                var frames = Math.Max(1,(int)Math.Round((long)size*rate/48000d,MidpointRounding.AwayFromZero));
                float[] expected = faded;
                if (rate != 48000)
                {
                    var reference = new WdlResamplingSampleProvider(new FixedStereo(faded),rate);
                    expected = new float[frames*2];
                    // WDL can write beyond the valid count at a half-frame
                    // boundary. Only the returned samples belong to the clip.
                    int valid = reference.Read(expected,0,expected.Length);
                    Assert(valid >= expected.Length-2 && valid%2 == 0, "resampler duration");
                    expected.AsSpan(valid).Clear();
                }
                Pulse();
                using var ring = DirectRing.Open(prefix,0,true) ?? throw new IOException("test ring");
                Assert(ring.Prepare(++token,new AudioClip(input,input.Length)) &&
                    ring.Begin(Stopwatch.GetTimestamp(),1), "begin known signal");
                Assert(view.ReadInt64(80) == frames && view.ReadInt64(64) == token, "published length");
                view.Write(24,token);
                var actual = new float[expected.Length];
                int read = 0, block = 0;
                while (read < frames)
                {
                    int n = Math.Min(frames-read,blocks[block++ % blocks.Length]);
                    Assert(view.ReadInt64(88) >= read+n && view.ReadInt64(88) <= read+capacity, "ring occupancy");
                    int offset = read % capacity;
                    int first = Math.Min(n,capacity-offset);
                    Assert(view.ReadArray(128+8L*offset,actual,read*2,first*2) == first*2, "read first span");
                    if (n > first)
                    {
                        ++wraps;
                        Assert(view.ReadArray(128,actual,(read+first)*2,(n-first)*2) == (n-first)*2, "read wrap");
                    }
                    read += n;
                    view.Write(32,(long)read);
                    Pulse();
                    Assert(ring.Pump(1) && ring.Complete == (read == frames), "frame acknowledgement");
                }
                for (int i=0; i<actual.Length; ++i)
                {
                    double delta = Math.Abs(actual[i] - expected[i]);
                    if (!double.IsFinite(delta) || delta > (rate == 48000 ? 0 : .00001))
                        throw new Exception($"sample mismatch at {rate}, size {size}, index {i}, delta {delta:G6}");
                    peakError = Math.Max(peakError,delta);
                }
                count += actual.Length;
            }
            Assert(view.ReadInt64(64) == 0 && wraps > 100, "ring release and coverage");
            log($"PASS {rate} Hz irregular stereo ring. {sizes.Length} lengths, {count} samples, {wraps} split reads, peak error {peakError:G6}");
        }
    }
}
