using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaysaPad;

// One capture stream, one bounded ring. Only this small class sees raw pointers.
// See native/Protocol.h. A page is held from Play until stop or acknowledgement.
internal sealed unsafe class DirectRing : IDisposable
{
    internal const int Slots = 4;
    private const int Capacity = 4080, Stereo = 128, Bytes = Stereo + Capacity * 2 * sizeof(float);
    private const int Pulse = 16, Ack = 24, Consumed = 32, Online = 48, Expired = 56;
    private const int Command = 64, WrittenAt = 72, Total = 80, Published = 88, Gain = 96;
    private const int MaxBlock = 100, Epoch = 104, ReservedEpoch = 112, StartedAt = 120;
    private const int TimeoutMs = 180;

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern uint GetSecurityInfo(SafeMemoryMappedFileHandle handle, int type, uint info,
        out IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl, out IntPtr descriptor);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr block);

    private static bool Trusted(MemoryMappedFile mapping, bool lab)
    {
        if (GetSecurityInfo(mapping.SafeMemoryMappedFileHandle, 6, 1, out var owner,
                0, 0, 0, out var descriptor) != 0) return false;
        try
        {
            if (owner == 0) return false;
            var sid = new SecurityIdentifier(owner);
#if DEBUG
            if (lab)
            {
                using var account = WindowsIdentity.GetCurrent();
                return sid == account.User || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid);
            }
#endif
            return !lab && (sid.IsWellKnown(WellKnownSidType.LocalServiceSid)
                || sid.IsWellKnown(WellKnownSidType.LocalSystemSid));
        }
        finally { LocalFree(descriptor); }
    }

    internal static DirectRing? Open(string prefix, int slot, bool lab)
    {
        DirectRing? ring = null;
        try
        {
            using var file = MemoryMappedFile.OpenExisting(prefix + slot,
                MemoryMappedFileRights.ReadWrite | MemoryMappedFileRights.ReadPermissions);
            if (!Trusted(file, lab)) return null;
            ring = new DirectRing(file);
            if (ring.Valid && ring.Alive(100)) return ring;
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException
                                    or ArgumentException or System.Security.SecurityException)
        { /* The active endpoint may have fewer than four streams. */ }
        ring?.Dispose();
        return null;
    }

    private readonly MemoryMappedViewAccessor view;
    private byte* ptr;
    private readonly float[] staging = new float[Capacity * 2];
    private ISampleProvider? reader;
    private readonly long epoch;
    private long token, published, length, startedAt;
    internal readonly double MaxSkew;
    internal bool Current => Alive(100);
    internal readonly int Rate;
    internal double Seconds { get; private set; }
    internal bool Complete { get; private set; }
    private DirectRing(MemoryMappedFile file)
    {
        view = file.CreateViewAccessor(0, Bytes, MemoryMappedFileAccess.ReadWrite);
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        ptr += view.PointerOffset;
        Rate = GetInt(8);
        epoch = Get(Epoch);
        MaxSkew = Rate > 0 ? Math.Clamp(2.0 * GetInt(MaxBlock) / Rate + .020, .065, .180) : .065;
    }
    private int GetInt(int at) => Volatile.Read(ref *(int*)(ptr + at));
    private long Get(int at) => Volatile.Read(ref *(long*)(ptr + at));
    private void Put(int at, long value) => Volatile.Write(ref *(long*)(ptr + at), value);
    private bool Valid => GetInt(0) == 0x3541594D && GetInt(4) == 2 && GetInt(MaxBlock) is >= 1 and <= Capacity
        && Rate is 44100 or 48000 && GetInt(12) is 1 or 2;
    private bool Alive(int timeout = TimeoutMs)
    {
        var stamp = Get(Pulse);
        // Sample our clock *after* the peer's pulse. The writer can be
        // descheduled between streams, so an earlier timestamp may appear
        // to be in the past even when both clocks are perfectly aligned.
        long now = Stopwatch.GetTimestamp();
        return Get(Online) == 1 && Get(Epoch) == epoch && stamp > 0 && stamp <= now
            && now - stamp <= Stopwatch.Frequency * timeout / 1000;
    }

    // Apply the existing three millisecond envelope at the clip's original 48 kHz.
    // Resampling and decoding stay out of the Windows audio callback.
    private sealed class Source(AudioClip clip) : ISampleProvider
    {
        private readonly ClipCursor cursor = new(clip, new ClipLevel(1));
        private int remaining = clip.Count;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(remaining, count & ~1);
            if (n <= 0) return 0;
            var samples = buffer.AsSpan(offset, n);
            samples.Clear();
            cursor.Mix(samples, false);
            remaining -= n;
            return n;
        }
    }

    internal bool Prepare(long generation, AudioClip clip)
    {
        if (!Alive(100)) return false;
        // Invalidate an interrupted writer before touching its sample area.
        Interlocked.Exchange(ref *(long*)(ptr + Command), 0);
        token = generation;
        length = Math.Max(1, ((long)clip.Count / 2 * Rate + 24000) / 48000);
        Put(ReservedEpoch, epoch);
        Put(Total, length);
        Put(Published, 0);
        reader = new Source(clip);
        if (Rate != 48000) reader = new WdlResamplingSampleProvider(reader, Rate);
        Fill(0);
        return true;
    }

    private void Fill(long position)
    {
        int frames = (int)(Math.Min(length, position + Capacity) - published);
        if (frames <= 0) return;
        var n = frames * 2;
        int samples = reader!.Read(staging, 0, n);
        if (samples < n) Array.Clear(staging, samples, n - samples);
        int start = (int)(published % Capacity);
        var dest = new Span<float>(ptr + Stereo, Capacity * 2);
        int first = Math.Min(n, (Capacity - start) * 2);
        staging.AsSpan(0, first).CopyTo(dest[(start * 2)..]);
        if (first < n) staging.AsSpan(first, n - first).CopyTo(dest);
        published += frames;
        Put(Published, published);
    }
    private void Refresh(long now, float level)
    {
        Volatile.Write(ref *(float*)(ptr + Gain), level);
        Put(WrittenAt, now);
    }
    internal bool Begin(long stamp, float level)
    {
        if (!Alive(100)) return false;
        startedAt = stamp;
        Put(StartedAt, stamp);
        Refresh(stamp, level);
        return Interlocked.CompareExchange(ref *(long*)(ptr + Command), token, 0) == 0 && epoch == Get(Epoch);
    }
    internal bool Pump(float level)
    {
        if (Get(Command) != token || Get(Expired) == token || !Alive()) return false;
        if (Get(Ack) == token)
        {
            long position = Get(Consumed);
            if (position < 0 || position > published) return false;
            Seconds = (double)position / Rate;
            if (position == length) { Complete = true; return true; }
            Fill(position);
        }
        else if (Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds >= 120) return false;
        Refresh(Stopwatch.GetTimestamp(), level);
        return true;
    }
#if DEBUG
    internal string Snapshot()
    {
        long pulse = Get(Pulse), now = Stopwatch.GetTimestamp();
        return $"rate={Rate} online={Get(Online)} expired={Get(Expired)==token} ack={Get(Ack)==token} ready={published-Get(Consumed)} age={Stopwatch.GetElapsedTime(pulse,now).TotalMilliseconds:F1}ms";
    }
#endif
    public void Dispose()
    {
        if (ptr == null) return;
        if (token != 0) Interlocked.CompareExchange(ref *(long*)(ptr + Command), 0, token);
        view.SafeMemoryMappedViewHandle.ReleasePointer();
        ptr = null;
        view.Dispose();
        reader = null;
    }
}
