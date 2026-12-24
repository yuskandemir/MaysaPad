using System;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.Wave;

namespace MaysaPad;

// One WASAPI capture producer, one cable consumer. Mono 48 kHz. Moving the
// read rate slightly prevents unbounded drift between independent device clocks.
internal sealed class MicQueue
{
    private const int Size = 8192;
    private const int Preroll = 960;
    private readonly float[] samples = new float[Size];
    private long write, read;
    private int packetFrames;
    private bool primed;
    private double phase, step = 1;
    private volatile bool discard;

    public void Push(ReadOnlySpan<float> src)
    {
        long w = write;
        if (w - Volatile.Read(ref read) + src.Length > Size)
        {
            discard = true;
            return;
        }
        if (src.Length != 0) Volatile.Write(ref packetFrames, Math.Min(Preroll, src.Length));
        foreach (float sample in src)
            samples[(int)w++ & (Size - 1)] = float.IsFinite(sample) ? sample : 0;
        Volatile.Write(ref write, w);
    }

    public void Flush() => discard = true;

    public void MixInto(Span<float> stereo, float gain)
    {
        long w = Volatile.Read(ref write), r = read;
        if (discard || gain == 0)
        {
            discard = primed = false;
            phase = 0;
            step = 1;
            Volatile.Write(ref read, w);
            return;
        }
        // Interpolation needs a following sample even at the end of a
        // 20 ms render quantum. Keep enough headroom for a slower USB clock.
        int frames = stereo.Length / 2;
        // The next capture packet can move across a render boundary as
        // clocks drift. Reserve one packet and a small correction margin.
        int combined = frames + Volatile.Read(ref packetFrames);
        if (!primed && w - r < Math.Max(Preroll, combined)) return;
        primed = true;
        int target = Math.Clamp(combined + 360, 1200, 3840);
        if (w - r > 4800)
        {
            r = w - target;
            phase = 0;
            step = 1;
        }
        double ratio = 1 + Math.Clamp((w - r - target) / 600000.0, -0.002, 0.002);
        step += (ratio - step) * 0.02;
        for (int i = 0; i < stereo.Length; i += 2)
        {
            if (w - r < 2)
            {
                primed = false;
                phase = 0;
                step = 1;
                break;
            }
            float a = samples[(int)r & (Size - 1)];
            float b = samples[(int)(r + 1) & (Size - 1)];
            float mono = (a + (float)phase * (b - a)) * gain;
            stereo[i] = stereo[i + 1] = mono;
            phase += step;
            int consumed = (int)phase;
            r += consumed;
            phase -= consumed;
        }
        Volatile.Write(ref read, r);
    }
}

internal sealed class ClipLevel(float value)
{
    public volatile float Value = value;
}

internal sealed class ClipCursor
{
    private const int FadeFrames = 144;
    private readonly int origin;
    private readonly AudioClip clip;
    private readonly ClipLevel level;
    private volatile int offset;

    public ClipCursor(AudioClip clip, ClipLevel level, double startSeconds = 0)
    {
        this.clip=clip;
        this.level=level;
        // Offset is always a whole stereo frame. Apply the original 3 ms attack
        // from this point too, even if a user picked a peak in the waveform.
        origin=offset=2*(int)Math.Clamp(Math.Floor(startSeconds*48000),0,clip.Count/2);
    }
    public bool Done => offset >= clip.Count;
    public double Seconds => offset / 96000.0;

    public void Mix(Span<float> stereo, bool retiring)
    {
        int at = offset;
        int limit = Math.Min(stereo.Length, clip.Count - at);
        if (retiring) limit = Math.Min(limit, 2 * FadeFrames);
        float volume = level.Value;
        for (int i = 0; i < limit; i += 2)
        {
            int edge = Math.Min((at + i - origin) / 2, (clip.Count - at - i) / 2);
            if (retiring) edge = Math.Min(edge, (limit - i) / 2);
            float scale = volume * Math.Min(edge, FadeFrames) / FadeFrames;
            stereo[i] += clip.Samples[at + i] * scale;
            stereo[i + 1] += clip.Samples[at + i + 1] * scale;
        }
        offset = at + limit;
    }
}

// The monitor has no microphone input. The cable has no preview slot.
internal sealed class AudioMixer(bool monitor) : IWaveProvider
{
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    public MicQueue? Microphone { get; } = monitor ? null : new MicQueue();
    public volatile float Gain = 1;
    public volatile bool Muted;
    public volatile bool Closed;
    public volatile float MicPeak, OutputPeak;
    private ClipCursor? current, previous, local, localPrevious;
    public bool Idle => Volatile.Read(ref current) == null && Volatile.Read(ref local) == null;

    public void Select(ClipCursor? cursor, bool preview)
    {
        if (preview && !monitor) throw new InvalidOperationException(Strings.Get("PreventCablePreview"));
        if (preview) Volatile.Write(ref local, cursor);
        else Volatile.Write(ref current, cursor);
    }

    private static void Render(Span<float> output, ref ClipCursor? slot, ref ClipCursor? last)
    {
        var source = Volatile.Read(ref slot);
        if (source != last) last?.Mix(output, true);
        source?.Mix(output, false);
        if (source?.Done == true)
        {
            Interlocked.CompareExchange(ref slot, null, source);
            source = null;
        }
        last = source;
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        var output = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count));
        output.Clear();
        if (Closed) return count;
        if (Microphone != null)
        {
            Microphone.MixInto(output, Muted ? 0 : Gain);
            float mic = 0;
            for (int i = 0; i < output.Length; i += 2) mic = Math.Max(mic, Math.Abs(output[i]));
            MicPeak = Muted ? 0 : Math.Min(1, Math.Max(mic, MicPeak * .88f));
        }
        Render(output, ref current, ref previous);
        if (monitor) Render(output, ref local, ref localPrevious);
        float peak = 0;
        foreach (ref float sample in output)
        {
            float value = float.IsFinite(sample) ? Math.Abs(sample) : 0;
            // Continuous soft knee starting at -1.41 dBFS.
            if (value > .85f) value = 1 - .0225f / (value - .70f);
            sample = MathF.CopySign(value, sample);
            peak = Math.Max(peak, value);
        }
        OutputPeak = Math.Max(peak, OutputPeak * .88f);
        return count;
    }
}
