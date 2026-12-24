using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaysaPad;

// Only decoder workers touch the filesystem. The two WASAPI outputs can play
// independent cursors over the same immutable interleaved float buffer.
internal sealed record AudioClip(float[] Samples, int Count);

internal static class ClipCache
{
    private const int MaxSamples = 300 * 48000 * 2;
    private const int Budget = 64 * 1024 * 1024 / sizeof(float);
    private sealed record Item(long Size, long Stamp, AudioClip Clip)
    {
        public long LastUse;
    }

    private static readonly Dictionary<string, Item> Items = new(StringComparer.OrdinalIgnoreCase);
    private static long clock;

    public static double Validate(string path)
    {
        try
        {
            using var file = new AudioFileReader(path);
            var seconds = Check(file);
            if (file.Read(new float[2048], 0, 2048) <= 0) throw new InvalidDataException();
            return seconds;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidDataException(Strings.Get("NoReadableAudio"), ex);
        }
    }

    private static double Check(AudioFileReader source)
    {
        double seconds = source.TotalTime.TotalSeconds;
        if (!double.IsFinite(seconds) || seconds <= 0) throw new InvalidDataException();
        if (seconds > 300.0) throw new InvalidOperationException(Strings.Get("ClipTooLong"));
        if (source.WaveFormat.Channels is not (1 or 2))
            throw new InvalidOperationException(Strings.Get("UseMonoStereo"));
        return seconds;
    }

    public static AudioClip Get(string path, Func<bool>? cancelled = null)
    {
        var file = new FileInfo(path);
        long size = file.Length;
        long stamp = file.LastWriteTimeUtc.Ticks;
        lock (Items)
        {
            if (Items.TryGetValue(file.FullName, out var entry) && entry.Size == size && entry.Stamp == stamp)
            {
                entry.LastUse = ++clock;
                return entry.Clip;
            }
        }
        using var source = new AudioFileReader(file.FullName);
        double seconds = Check(source);
        ISampleProvider stream = source;
        if (source.WaveFormat.Channels == 1) stream = stream.ToStereo();
        if (stream.WaveFormat.SampleRate != 48000) stream = new WdlResamplingSampleProvider(stream, 48000);
        const int chunk = 16384;
        var samples = new float[Math.Min((int)Math.Ceiling(seconds * 96000) + chunk, MaxSamples + chunk)];
        int offset = 0;
        while (true)
        {
            if (cancelled?.Invoke() == true) throw new OperationCanceledException();
            if (samples.Length == offset) Array.Resize(ref samples, Math.Min(MaxSamples + chunk, samples.Length * 2));
            int read = stream.Read(samples, offset, Math.Min(samples.Length - offset, chunk));
            if (read <= 0) break;
            offset += read;
            if (offset > MaxSamples + 2) throw new InvalidDataException(Strings.Get("AudioTooLong"));
        }
        if (offset < 2) throw new InvalidDataException(Strings.Get("EmptyAudio"));
        var result = new AudioClip(samples, offset & ~1);
        if (samples.Length > Budget) return result;
        lock (Items)
        {
            Items[file.FullName] = new Item(size, stamp, result) { LastUse = ++clock };
            while (Items.Values.Sum(i => i.Clip.Samples.Length) > Budget)
                Items.Remove(Items.MinBy(pair => pair.Value.LastUse).Key);
        }
        return result;
    }
}
