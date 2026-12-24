using NAudio.Wave;

namespace MaysaPad;

// A bin holds the extrema across both channels. A stereo pair with reversed
// polarity therefore still has a visible waveform.
internal readonly record struct WaveBin(float Min, float Max, float SumSquares, int Samples)
{
    public double Rms => Samples == 0 ? 0 : Math.Sqrt(SumSquares / (double)Samples);
    public WaveBin Merge(WaveBin next) => new(Math.Min(Min, next.Min), Math.Max(Max, next.Max),
        SumSquares + next.SumSquares, Samples + next.Samples);
}
internal sealed record WaveEnvelope(WaveBin[] Bins, float Peak, double Duration);

internal static class WaveCache
{
    // The library stores immutable clips by SHA-256 in the full file name.
    // Keep at most 16 MiB of peak and RMS data in memory. Nothing is written
    // next to the user's audio and old formats cannot persist.
    private const int MaxBins = 8192;
    private const int MaxEntries = 256;
    private const int BinBudget = 16 * 1024 * 1024 / 16; // Four 32-bit values per bin.
    private static int cachedBins;
    private sealed record Entry(long Size, long Modified, WaveEnvelope Envelope)
    {
        public long LastUse;
    }

    private static long sequence;
    private static readonly Dictionary<string, Entry> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim MiniQueue = new(1);
    private static readonly SemaphoreSlim MainQueue = new(1);
    private static readonly SemaphoreSlim[] Stripes =
        Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1)).ToArray();

    public static async Task<WaveEnvelope> ReadAsync(string path, bool mini, CancellationToken token)
    {
        // A highlighted clip doesn't wait behind all the thumbnails in a list.
        // Deduplicate simultaneous main + thumbnail reads, including during scroll.
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException();
        var stripe = Stripes[StringComparer.OrdinalIgnoreCase.GetHashCode(path) & (Stripes.Length - 1)];
        var queue = mini ? MiniQueue : MainQueue;
        await queue.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await stripe.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => Read(path, token), token).ConfigureAwait(false);
            }
            finally { stripe.Release(); }
        }
        finally { queue.Release(); }
    }

    private static WaveEnvelope Read(string path, CancellationToken token)
    {
        var file = new FileInfo(path);
        long size = file.Length, modified = file.LastWriteTimeUtc.Ticks;
        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var entry) && entry.Size == size && entry.Modified == modified)
            {
                entry.LastUse = ++sequence;
                return entry.Envelope;
            }
        }
        using var reader = new AudioFileReader(path);
        var format = reader.WaveFormat;
        int channels = format.Channels;
        if (channels is not (1 or 2) || format.SampleRate <= 0 || reader.TotalTime.TotalSeconds > 300)
            throw new InvalidDataException();
        long frames = 0, stride = Math.Max(1, reader.Length / format.BlockAlign / (MaxBins / 2));
        var bins = new WaveBin[MaxBins];
        var buffer = new float[16384];
        int occupied = 0;
        float peak = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = reader.Read(buffer, 0, buffer.Length);
            if (count == 0) break;
            if (count % channels != 0 || frames + count / channels > 300L * format.SampleRate)
                throw new InvalidDataException();
            for (int offset = 0; offset < count;)
            {
                int bin = (int)(frames / stride);
                // VBR duration metadata can be approximate. Coarsen rather than
                // discarding the tail or storing unbounded PCM in memory.
                if (bin == MaxBins)
                {
                    for (int j = 0; j < MaxBins / 2; j++)
                    {
                        bins[j] = bins[2 * j].Merge(bins[2 * j + 1]);
                    }
                    stride *= 2;
                    occupied = bin = MaxBins / 2;
                }
                int take = (int)Math.Min(stride - frames % stride, (count - offset) / channels);
                int end = offset + take * channels;
                var range = bin < occupied ? bins[bin] : new WaveBin(1, -1, 0, 0);
                float low = range.Min, high = range.Max;
                double energy = range.SumSquares;
                while (offset < end)
                {
                    float sample = buffer[offset++];
                    sample = float.IsFinite(sample) ? Math.Clamp(sample, -1, 1) : 0;
                    energy += sample * sample;
                    low = Math.Min(low, sample);
                    high = Math.Max(high, sample);
                }
                bins[bin] = new(low, high, (float)energy, range.Samples + take * channels);
                peak = Math.Max(peak, Math.Max(-low, high));
                occupied = bin + 1;
                frames += take;
            }
        }
        token.ThrowIfCancellationRequested();
        if (occupied == 0) throw new InvalidDataException();
        Array.Resize(ref bins, occupied);
        var result = new WaveEnvelope(bins, peak, frames / (double)format.SampleRate);
        lock (Cache)
        {
            if (Cache.Remove(path, out var old)) cachedBins -= old.Envelope.Bins.Length;
            Cache[path] = new Entry(size, modified, result) { LastUse = ++sequence };
            cachedBins += bins.Length;
            while (Cache.Count > MaxEntries || cachedBins > BinBudget)
            {
                var victim = Cache.MinBy(e => e.Value.LastUse);
                cachedBins -= victim.Value.Envelope.Bins.Length;
                Cache.Remove(victim.Key);
            }
        }
        return result;
    }
}
