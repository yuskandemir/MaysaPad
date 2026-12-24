using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace MaysaPad;

public static class AudioChecks
{
    private static void Require(bool condition, string test)
    {
        if (!condition) throw new Exception("Audio test failed • " + test);
    }

    private static void MustFail(Action action, string test)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        catch (InvalidDataException) { return; }
        throw new Exception("Operation accepted unexpectedly • " + test);
    }

    public static void Run()
    {
        var mic = new AudioDevice("mic", "USB", false, true);
        var speaker = new AudioDevice("out", "USB", false, true);
        var cable = new AudioDevice("cable", "CABLE Input (VB-Audio Virtual Cable)", true, false);
        Require(AudioEngine.IsCableName(cable.Name), "cable detection");
        Require(!AudioEngine.IsCableName(speaker.Name), "physical device detection");
        AudioEngine.ValidateRoute(mic, cable, speaker);
        MustFail(() => AudioEngine.ValidateRoute(cable, cable, speaker), "microphone loop");
        MustFail(() => AudioEngine.ValidateRoute(mic, speaker, speaker), "wrong target");
        MustFail(() => AudioEngine.ValidateRoute(mic, cable, cable), "preview loop");
        MustFail(() => AudioEngine.ValidateRoute(mic, cable with { IsDefault = true }, speaker), "desktop audio leak");
        using (var app = new AudioEngine())
        {
            Require(!app.Running && !app.Playing, "starts off");
            MustFail(() => app.Play("clip.wav", 1, false, null), "sending without permission");
            app.Stop();
            app.Stop();
        }

        var bus = new AudioMixer(false);
        var local = new AudioMixer(true);
        var samples = Enumerable.Repeat(0.3f, 9600).ToArray();
        var clip = new AudioClip(samples, samples.Length);
        var level = new ClipLevel(1);
        var active = new ClipCursor(clip, level);
        byte[] buffer = new byte[960 * sizeof(float)];
        var output = MemoryMarshal.Cast<byte, float>(buffer.AsSpan());
        MustFail(() => bus.Select(active, true), "preview cannot enter the virtual cable");
        local.Select(new ClipCursor(clip, level), true);
        local.Read(buffer, 0, buffer.Length);
        Require(Math.Abs(output[500] - .3f) < .0001f, "headphone preview");
        bus.Read(buffer, 0, buffer.Length);
        Require(!output.ContainsAnyExcept(0f), "silent cable");
        bus.Microphone!.Push(Enumerable.Repeat(.2f, 1920).ToArray());
        bus.Select(active, false);
        bus.Read(buffer, 0, buffer.Length);
        Require(Math.Abs(output[500] - .5f) < .0001f && output[500] == output[501], "microphone plus clip");
        Require(active.Seconds == .01 && bus.OutputPeak > .49f, "duration and level");
        bus.Muted = true;
        level.Value = .5f;
        bus.Read(buffer, 0, buffer.Length);
        Require(Math.Abs(output[500] - .15f) < .0001f, "mute mic and set clip level");
        bus.Muted = false;
        bus.Microphone.Push(Enumerable.Repeat(.9f, 1920).ToArray());
        bus.Read(buffer, 0, buffer.Length);
        Require(output[500] > .9f && output[500] < 1, "peak limiter");
        bus.Select(null, false);
        bus.Read(buffer, 0, buffer.Length);
        Require(output[500] > .8f && output[500] < .9f, "clip stopped with microphone still active");
        bus.Closed = true;
        bus.Read(buffer, 0, buffer.Length);
        Require(!output.ContainsAnyExcept(0f), "emergency stop");

        // Simulate a +104 ppm capture clock skew for two minutes.
        var clock = new MicQueue();
        var packet = Enumerable.Repeat(.2f, 481).ToArray();
        clock.Push(packet);
        for (int i = 0; i < 12000; i++)
        {
            output.Clear();
            clock.Push(packet.AsSpan(0, i % 20 == 0 ? 481 : 480));
            clock.MixInto(output, 1);
            Require(!output.Contains(0f), "clock drift compensation");
        }

        string path = Path.Combine(Path.GetTempPath(), "maysapad-test-" + Guid.NewGuid() + ".wav");
        try
        {
            using (var file = new WaveFileWriter(path, new WaveFormat(44100, 16, 1)))
                for (int i = 0; i < 4410; i++) file.WriteSample((float)Math.Sin(2 * Math.PI * 440 * i / 44100) * .25f);
            Require(Math.Abs(AudioEngine.Duration(path) - .1) < .0001, "WAV duration");
            var audio = ClipCache.Get(path);
            Require(Math.Abs(audio.Count - 9600) < 10 && audio.Samples.Max() > .2f, "44.1 kHz mono conversion");
            Require(ReferenceEquals(audio, ClipCache.Get(path)), "clip cache");
            File.WriteAllText(path, "corrupt");
            MustFail(() => AudioEngine.Duration(path), "corrupt WAV");
        }
        finally { File.Delete(path); }
    }
}
