using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;
namespace MaysaPad;
internal static partial class Verification
{
    // Run the mixer without opening capture or playback devices. Time advances
    // by one audio buffer per iteration, independently of the wall clock.
    static async Task CableLoadChecks(string root)
    {
        Directory.CreateDirectory(root);
        using var decoder=new MediaDecoder(root);
        string source=Path.Combine(root,"probe.flac");
        using (var probe=typeof(App).Assembly.GetManifestResourceStream("MaysaPad.Probe.flac")!)
        using (var stream=File.Create(source)) probe.CopyTo(stream);
        var input=Path.Combine(root,"probe.wav");
        await decoder.DecodeAsync(source,input,CancellationToken.None);
        var audio=ClipCache.Get(input);
        Assert(audio.Count==23040,"probe count");
        float[] voice=new float[audio.Count/2];
        for(int i=0;i<voice.Length;++i) voice[i]=audio.Samples[2*i];
        var recorder=new byte[480*2*sizeof(float)];
        var headphones=new byte[recorder.Length];
        using var engine=new AudioEngine();
        var errors=new ConcurrentQueue<string>();
        engine.Error+=errors.Enqueue;
        const string monitor="MaysaPad.Offline.Monitor";
        var local=new AudioMixer(true);
        var cable=engine.StartCableLaboratory(local);
        engine.Play(input,.8f,true,monitor);
        Assert(SpinWait.SpinUntil(()=>!local.Idle,3000),"preview ready");
        float localLevel=0;
        var previewDeadline=Stopwatch.StartNew();
        while(!local.Idle)
        {
            Assert(previewDeadline.Elapsed.TotalSeconds<5,"preview drained");
            cable.Read(recorder,0,recorder.Length); local.Read(headphones,0,headphones.Length);
            Assert(!recorder.AsSpan().ContainsAnyExcept((byte)0),"preview in outgoing bus");
            localLevel=Math.Max(localLevel,local.OutputPeak);
        }
        Assert(localLevel>.001,"no preview signal");
        var delays=new List<double>(); var elapsed=Stopwatch.GetTimestamp();
        int restarts=0;
        using var p=Process.GetCurrentProcess();
        long before=GC.GetTotalMemory(true);int handles=p.HandleCount;
        const int count=1000;
        for(int i=0;i<count;i++)
        {
            if(i%10==0) {
                engine.Stop(); Assert(!engine.Running && !engine.Playing && local.Closed && cable.Closed,"stop");
                cable.Read(recorder,0,recorder.Length); local.Read(headphones,0,headphones.Length);
                Assert(!recorder.AsSpan().ContainsAnyExcept((byte)0) && !headphones.AsSpan().ContainsAnyExcept((byte)0),"stale audio");
                local=new AudioMixer(true);
                cable=engine.StartCableLaboratory(local);restarts++;
            }
            var start=Stopwatch.GetTimestamp();
            engine.Play(input,.5f,false,monitor);
            while(cable.Idle || local.Idle){Thread.Yield();Assert(Stopwatch.GetElapsedTime(start).TotalSeconds<3,"play threshold");}
            delays.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            cable.Microphone!.Push(voice.AsSpan(0,480));
            float peak=0, residual=0;
            for(int n=0;n<24;n++)
            {
                cable.Microphone.Push(voice.AsSpan(n*480,480));
                cable.Read(recorder,0,recorder.Length); local.Read(headphones,0,headphones.Length);
                peak=Math.Max(peak,cable.OutputPeak);
                for(int j=0;j<960;j++){
                    var a=MemoryMarshal.Cast<byte,float>(recorder)[j];
                    var b=MemoryMarshal.Cast<byte,float>(headphones)[j];
                    residual=Math.Max(residual,Math.Abs(a-b));
                }
            }
            Assert(peak>0.001 && residual>0.001 && !engine.Playing,"mix and finish");
            engine.Muted=true;
            cable.Read(recorder,0,recorder.Length);
            Assert(!recorder.AsSpan().ContainsAnyExcept((byte)0),"mute");
            engine.Muted=false; cable.Read(recorder,0,recorder.Length);
            engine.StopClips();
            Assert(!engine.Playing && !engine.PreviewActive && engine.Running,"clear clips");
        }
        engine.Stop(); Assert(errors.Count==0,"lab errors");
        var total=Stopwatch.GetElapsedTime(elapsed);
        delays.Sort(); p.Refresh(); long after=GC.GetTotalMemory(true);
        Report($"PASS {count} complete voice+clip, mute and stop cycles, {restarts} route restarts, elapsed {total.TotalMilliseconds:F0} ms, median cached queue {delays[count/2]:F3} ms, p95 {delays[95*count/100]:F3} ms. Process handles {handles}->{p.HandleCount}, live heap {before}->{after}");
        cable=engine.StartCableLaboratory(new AudioMixer(true));
        int blocks=0, windows=0;
        float maxMic=0;
        elapsed=Stopwatch.GetTimestamp();
        const int hours=2;
        for(int i=0;i<360000*hours;i++)
        {
            cable.Microphone!.Push(voice.AsSpan(i%24*480,480));
            cable.Read(recorder,0,recorder.Length);
            maxMic=Math.Max(maxMic,cable.MicPeak);
            Assert(float.IsFinite(cable.OutputPeak) && cable.OutputPeak<=1,"bad level");
            if(i%100==99) {Assert(maxMic>0.001,"silent input window");windows++;maxMic=0;}
            blocks++;
        }
        engine.Stop();
        Report($"PASS {hours} accelerated hours on a single route, {blocks} × 10 ms blocks, {windows} one-second windows with signal, elapsed {Stopwatch.GetElapsedTime(elapsed).TotalSeconds:F2} s.");
    }
}
