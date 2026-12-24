using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace MaysaPad;

internal static partial class Verification
{
    // Deterministic signals stay inside the disposable verifier directory. No
    // internet, external media library, or input/recording device is involved.
    static async Task Encode(string exe, string path, int frequency, string options,
                             double length=.72, string? customInput=null)
    {
        var start=new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true };
        start.Environment.Remove("FFREPORT");
        string input=customInput??FormattableString.Invariant($"-f lavfi -i sine=frequency={frequency}:sample_rate=44100:duration={length}");
        foreach(string arg in ("-hide_banner -nostdin -v error -filter_threads 1 "+input+" "+options).Split(' ',StringSplitOptions.RemoveEmptyEntries))
            start.ArgumentList.Add(arg);
        start.ArgumentList.Add(path);
        using var p=Process.Start(start)!;
        var error=p.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await p.WaitForExitAsync(timeout.Token); }
        finally { if(!p.HasExited)p.Kill(); }
        var why=await error;
        Assert(p.ExitCode==0,"Create "+Path.GetFileName(path)+" "+why);
    }

    static async Task Reject(Library store,string path,string what,string? match=null)
    {
        try { await store.PrepareAsync(path); }
        catch(Exception ex) when(ex is InvalidDataException or InvalidOperationException) {
            if(match!=null) Assert(ex.Message.Contains(match),"Reason for "+what+": "+ex.Message);
            return;
        }
        throw new Exception("Unexpected acceptance: "+what);
    }

    static async Task FormatChecks(string parent)
    {
        await CheckImportCleanup(parent);
        var root=Directory.CreateDirectory(Path.Combine(parent,"Import #1")).FullName;
        var inputs=Directory.CreateDirectory(Path.Combine(root,"Samples % & \u0130\u015f")).FullName;
        string Sample(string name)=>Path.Combine(inputs,name);
        string sounds=Path.Combine(root,"Sounds");
        using var decoder=new MediaDecoder(root);
        string exe=await Task.Run(()=>decoder.Executable());
        (string name,string expected,string args)[] fixtures=[
            ("Intro.wav","WAV","-c:a pcm_s16le"),
            ("Mixer.mp3","MP3","-c:a libmp3lame -q:a 3"),
            ("Wave.flac","FLAC","-c:a flac -sample_fmt s32 -ar 96000 -ac 2"),
            ("Piano.m4a","M4A","-c:a aac"),
            ("Key.aac","AAC","-c:a aac -f adts"),
            ("Lossless.m4a","M4A","-c:a alac"),
            ("Laughter.OPUS","OPUS","-c:a libopus"),
            ("Applause.ogg","OGG","-c:a libvorbis"),
            ("Turn.oga","FLAC","-c:a flac -f ogg"),
            ("Recording.wma","WMA","-c:a wmav2"),
            ("Drums.aiff","AIFF","-c:a pcm_s16be"),
            ("Triangle.caf","CAF","-c:a pcm_s24le"),
            ("Archive.au","AU","-c:a pcm_s16be"),
            ("Radio.amr","AMR","-ar 8000 -ac 1 -c:a libopencore_amrnb -b:a 12.2k"),
            ("Opening.wv","WavPack","-c:a wavpack"),
            ("Entrance.tta","TTA","-c:a tta"),
            ("Waterfall.mp2","MP2","-c:a mp2"),
            ("Bass.ac3","AC3","-c:a ac3 -ar 48000"),
            ("Stage.eac3","EAC3","-c:a eac3 -ar 48000"),
            ("Surprise.dts","DTS","-c:a dca -strict -2 -ar 48000 -ac 2"),
            ("Loop.w64","W64","-c:a pcm_s16le"),
            ("Hall 5.1.wav","WAV","-ar 48000 -ac 6 -c:a pcm_f32le"),
            ("High resolution.wav","WAV","-ar 192000 -ac 2 -c:a pcm_f64le"),
            ("Call.wav","WAV","-ar 8000 -c:a pcm_mulaw"),
            ("Announcement.wav","WAV","-c:a adpcm_ima_wav"),
            ("Wind.webm","WebM","-c:a libopus"),
            ("Game.mka","MKA","-c:a flac -f matroska"),
            ("Slide.mkv","MKV","-c:a libvorbis -f matroska"),
            ("Echo.m4r","M4R","-c:a aac -f ipod"),
            ("Message.weba","WebM","-c:a libopus -f webm"),
            ("Phone.3gp","3GP","-c:a aac -f 3gp"),
            ("Speech.3ga","3GA","-ar 8000 -ac 1 -c:a libopencore_amrnb -b:a 12.2k -f 3gp"),
            ("Chapter.m4b","M4B","-c:a aac -f ipod"),
            ("Camera.mov","MOV","-c:a pcm_s24le -f mov"),
            ("Digital.avi","AVI","-c:a pcm_s16le -f avi"),
            ("Radio.asf","WMA","-c:a wmav1 -f asf"),
            ("Recording.mts","MPEGTS","-c:a aac -f mpegts"),
            ("In game.aifc","AIFF","-c:a pcm_s16le -f aiff"),
            ("Effect.voc","VOC","-c:a pcm_u8 -ar 8000"),
            ("Sound.adx","ADX","-c:a adpcm_adx -f adx"),
            ("Short.sbc","SBC","-ar 48000 -ac 2 -c:a sbc"),
            ("Listen.mlp","MLP","-ar 48000 -ac 2 -c:a mlp -strict -2 -f mlp"),
            ("Mirror.thd","TRUEHD","-ar 48000 -ac 2 -c:a truehd -strict -2 -f truehd")
        ];
        string video=Sample("Clip.mp4");
        string noAudio=Sample("Silent.mp4");
        string text=Sample("broken.mp3");
        string disguise=Sample("wrong.wav");
        string unknown=Sample("envelope.file");
        string noExt=Sample("no-extension");
        string longClip=Sample("long.flac");
        int passed=0;
        var problems=new List<string>();
        using(var store=new Library(root))
        {
            for(int i=0;i<fixtures.Length;i++)
            {
                var (name,expected,args)=fixtures[i];
                string path=Sample(name);
                try
                {
                    await Encode(exe,path,410+i*21,args+" -af afade=t=out:st=0.25:d=0.45");
                    byte[] original=SHA256.HashData(File.ReadAllBytes(path));
                    var c=await store.PrepareAsync(path);
                    var kept=store.PathOf(c);
                    Assert(c.Format==expected,$"Expected {expected}, saw {c.Format}");
                    Assert(c.Seconds>.55 && c.Seconds<1,"Duration "+c.Seconds);
                    Assert(c.Name==Path.GetFileNameWithoutExtension(path),"Source name");
                    Assert(SHA256.HashData(File.ReadAllBytes(path)).SequenceEqual(original),"Original touched");
                    var audio=ClipCache.Get(kept);
                    Assert(audio.Count>48000 && audio.Samples.All(float.IsFinite),"Decoded samples");
                    using(var wave=new NAudio.Wave.WaveFileReader(kept))
                    {
                        if(name=="Lossless.m4a" || name=="Drums.aiff")
                        {
                            Assert(wave.WaveFormat.Channels==1 && Math.Abs(audio.Samples.Max()-.125)<.001,"Mono level");
                            Assert(Enumerable.Range(0,1024).All(j=>audio.Samples[j*2]==audio.Samples[j*2+1]),"Mono pan");
                        }
                        if(name=="Hall 5.1.wav")Assert(wave.WaveFormat.Channels==2,"5.1 downmix");
                    }
                    var envelope=await WaveCache.ReadAsync(kept,false,CancellationToken.None);
                    Assert(envelope.Peak>.012 && Math.Abs(c.Seconds-envelope.Duration)<.01,"Waveform");
                    var local=new AudioMixer(true); var send=new AudioMixer(false);
                    local.Select(new ClipCursor(audio,new ClipLevel(1)),true);
                    send.Select(new ClipCursor(audio,new ClipLevel(1)),false);
                    byte[] l=new byte[48000], r=new byte[48000];
                    local.Read(l,0,l.Length); send.Read(r,0,r.Length);
                    Assert(local.OutputPeak>.005 && send.OutputPeak>.005 && l.SequenceEqual(r),"Local + send PCM");
                    Assert(new FileInfo(kept).Length>0 && c.File[..64]==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(kept))),"Stored hash");
                    store.Save(c);
                    passed++;
                    Report($"PASS {name}   {c.Format}   {c.Seconds:F3} s   peak={envelope.Peak:F3}");
                }
                catch(Exception ex)
                {
                    problems.Add(name);
                    Report("FAIL "+name+" "+ex.GetBaseException().Message);
                }
            }
            Assert(problems.Count==0,"Format check failed: "+string.Join(", ",problems));
            foreach(var raw in RawAudio.Encodings)
            {
                var path=Sample("codec."+raw.Id);
                await Encode(exe,path,540,$"-ar 16000 -ac 1 -c:a pcm_{raw.Id} -f {raw.Id}",.25);
                var item=await store.PrepareAsync(path,default,new RawAudio(raw,16000,1));
                Assert(item.Format==raw.Format && Math.Abs(item.Seconds-.25)<.001 &&
                    ClipCache.Get(store.PathOf(item)).Samples.Max()>.09,"Raw format "+raw.Id);
            }
            Report($"PASS {RawAudio.Encodings.Length} raw PCM / G.711 encodings with explicit parameters");
            foreach(var (suffix,encoder) in new[]{("mp3","libmp3lame"),("flac","flac"),("ogg","libvorbis"),("opus","libopus")})
            {
                var path=Sample("click."+suffix);
                await Encode(exe,path,1900,"-c:a "+encoder,.032);
                var tiny=await store.PrepareAsync(path);
                var pcm=ClipCache.Get(store.PathOf(tiny));
                Assert(tiny.Seconds is >.01 and <.12 && pcm.Samples.Max()>.02,"Short "+suffix);
            }
            Report("PASS 32 ms MP3, FLAC, OGG and Opus effects");
            var stereo=Sample("Pan.flac");
            await Encode(exe,stereo,0,"-c:a flac",customInput:"-f lavfi -i aevalsrc=0.4*sin(440*2*PI*t)|0.05*sin(220*2*PI*t):d=0.32:s=48000");
            var sides=ClipCache.Get(store.PathOf(await store.PrepareAsync(stereo)));
            var left=sides.Samples.Where((_,i)=>i%2==0).Max();
            var right=sides.Samples.Where((_,i)=>i%2!=0).Max();
            Assert(Math.Abs(left-.4)<.002 && Math.Abs(right-.05)<.002,"Stereo channels swapped");
            Report("PASS independent left and right channel amplitudes");
            var flac=Sample("Wave.flac");
            var first=await store.PrepareAsync(flac);
            File.Copy(flac,disguise);
            File.Copy(flac,unknown);
            File.Copy(flac,noExt);
            foreach(var alternative in new[]{disguise,unknown,noExt})
            {
                File.SetAttributes(alternative,FileAttributes.ReadOnly);
                try{
                    var decoded=await store.PrepareAsync(alternative);
                    Assert(decoded.File==first.File && decoded.Format=="FLAC","Content vs extension: "+alternative);
                }finally{File.SetAttributes(alternative,FileAttributes.Normal);}
            }
            Assert(!Directory.EnumerateFiles(sounds,".import-*").Any(),"Staging left behind");
            Report("PASS FLAC with missing, misleading or unknown extension, read-only sources and duplicate hashes");
            string renamed=Sample("Copy.abc");
            File.Copy(Sample("Intro.wav"),renamed);
            Assert((await store.PrepareAsync(renamed)).File==store.Load().Single(x=>x.Name=="Intro").File,
                "Uncompressed WAV should keep its original key when renamed");
            await Encode(exe,video,0,"-map 0:v:0 -map 1:a:0 -map 2:a:0 -c:v mpeg4 -c:a aac",
                customInput:"-f lavfi -i color=c=black:s=96x64:d=0.9 -f lavfi -i sine=f=490:d=0.8 -f lavfi -i sine=f=1300:d=0.8");
            var movie=await store.PrepareAsync(video);
            var clip=ClipCache.Get(store.PathOf(movie));
            int crossings=0;
            for(int k=9600;k<57600;k+=2)if(clip.Samples[k]<0 && clip.Samples[k+2]>=0)crossings++;
            Assert(movie.Format=="MP4" && crossings is >237 and <254,"First audio stream " + crossings);
            store.Save(movie);
            Report("PASS MP4 with picture + two audio tracks, extracted first 490 Hz track");
            await Encode(exe,noAudio,0,"-c:v mpeg4",customInput:"-f lavfi -i color=c=black:s=96x64:d=0.2");
            await Reject(store,noAudio,"no audio","no audio track");
            File.WriteAllText(text,"This file has no audio.");
            await Reject(store,text,"renamed text");
            var playlist=Sample("list.m3u8");
            File.WriteAllText(playlist,"#EXTM3U\n#EXT-X-TARGETDURATION:5\n#EXTINF:1,\nIntro.wav\n#EXT-X-ENDLIST\n");
            await Reject(store,playlist,"playlist");
            var blank=Sample("empty.flac");
            File.WriteAllBytes(blank,[]);
            await Reject(store,blank,"empty","empty");
            await Encode(exe,longClip,590,"-ar 8000 -c:a flac",302);
            await Reject(store,longClip,"too long","five minutes");
            var oversized=Sample("large.mp3");
            using(var file=File.Create(oversized))file.SetLength(128L*1024*1024+1);
            await Reject(store,oversized,"too large","128 MB");
            File.Delete(oversized);
            using var stop=new CancellationTokenSource();
            stop.Cancel();
            try { await store.PrepareAsync(flac,stop.Token);throw new Exception("Cancellation failed"); }
            catch(OperationCanceledException) { }
            Assert(!Directory.EnumerateFiles(sounds,".import-*").Any(),"Temporary files on import error");
            Report("PASS silent video, fake audio, playlist, empty, too long, too large and canceled input rejected cleanly");
        }
        using(var reopened=new Library(root)){
            var saved=reopened.Load();
            Assert(saved.Count==passed+4,"Persistent clip count "+saved.Count);
            Assert(saved.Any(c=>c.Name=="Laughter" && c.Format=="OPUS"),"Original format persisted");
        }
        await LegacyImport(parent,Sample("Mixer.mp3"));
        await CheckImportView(root,exe,Sample("Piano.m4a"),text);
        Report($"PASS {passed} encoded audio cases plus multi-track MP4. Mixer signal, waveform, persistence and user interface verified.");
    }

    static async Task LegacyImport(string parent,string mp3)
    {
        var root=Directory.CreateDirectory(Path.Combine(parent,"Previous version")).FullName;
        var saved=new Clip{File=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(mp3)))+".mp3",
            Name="Existing clip",Favorite=true,Hotkey="Ctrl+Alt+F7",Volume=.38f};
        using(var db=new Library(root))
        {
            var path=db.PathOf(saved);
            File.Copy(mp3,path);
            saved.Seconds=AudioEngine.Duration(path);
            db.Save(saved);
        }
        using(var reopened=new Library(root))
        {
            var duplicate=await reopened.PrepareAsync(mp3);
            string alt=Path.Combine(root,"old.audio");
            File.Copy(mp3,alt);
            Assert((await reopened.PrepareAsync(alt)).File==saved.File,"Renamed MP3 changed legacy identity");
            var existing=reopened.Load().Single(x=>x.File==duplicate.File);
            Assert(existing.File==saved.File && existing.Favorite && existing.Name==saved.Name &&
                existing.Volume==saved.Volume && existing.Hotkey==saved.Hotkey && existing.Format=="MP3","Legacy MP3 key");
            Assert(ClipCache.Get(reopened.PathOf(existing)).Count>0,"Legacy MP3 playback");
            Assert(!Directory.Exists(Path.Combine(root,"Tools")),"Unnecessary unpack while playing old clips");
        }
        Report("PASS previous MP3 library, source key, favorite, volume, shortcut and playback preserved without unpacking");
    }

    static async Task CheckImportView(string root,string exe,string existing,string bad)
    {
        string sample=Path.Combine(root,"Last hit.flac");
        await Encode(exe,sample,0,"-c:a flac",customInput:
            "-f lavfi -i aevalsrc=0.25*(sin(2*PI*550*t)+0.45*sin(2*PI*553*t))*exp(-12*mod(t\\,0.46))*exp(-0.7*t):s=48000:d=1.82");
        var window=new MainWindow(root,true){ShowInTaskbar=false,ShowActivated=false,Left=-12000,Top=-12000,
            WindowStartupLocation=WindowStartupLocation.Manual};
        window.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        int before=window.Rows.Items.Count;
        await window.ImportAsync([existing,bad,sample]);
        await Settle(350);
        Assert(window.Rows.Items.Count==before+1 && window.Rows.SelectedItem is Clip { Name:"Last hit",Format:"FLAC" },"Mixed batch accepted valid file");
        Assert(window.Info.Text.Contains("broken.mp3") && window.Info.Text.Contains("already"),"Batch error text");
        CheckLayout(window);Capture(window,"import-batch");
        Press(FindAction(window.Toast,"Close"));
        await Settle();
        Capture(window,"formats");
        Press(FindAction(window.Rows,"Clip menu"));
        await Settle(235);
        Press(window.EditAction);
        await Settle(380);
        Assert(window.Drawer.Child is EditWindow pane && pane.Details.Text.StartsWith("FLAC"),"Editor retains FLAC format");
        Capture(window,"format-editor");
        Press(FindAction(window.Drawer,"Cancel"));
        await Settle(280);
        window.Width=window.MinWidth;
        window.Height=window.MinHeight;
        await Settle();
        await CheckBatchCancellation(window, root, existing);
        await CheckRaw(window,root,exe);
        Report("PASS mixed file picker workflow, duplicate, error, selection, label, progress and live cancellation");
    }

    static async Task CheckBatchCancellation(MainWindow window, string root, string existing)
    {
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("MP_IMPORT_CANCEL_ROUNDS"), out int requested)
            ? Math.Clamp(requested, 1, 100) : 1;
        var batch = Enumerable.Repeat(existing, 64).ToArray();
        string sounds = Path.Combine(root, "Sounds");
        string[] Files() => Directory.GetFiles(sounds).Order(StringComparer.Ordinal).ToArray();
        byte[] SourceHash() => SHA256.HashData(File.ReadAllBytes(existing));
        var before = Files();
        var fingerprint = SourceHash();
        int count = window.Rows.Items.Count;
        for (int round = 0; round < rounds; round++)
        {
            var job = window.ImportAsync(batch);
            // Vary the cancellation point during the decoder's lifetime.
            await Settle(round == 0 ? 470 : 415 + (round * 17) % 91);
            Assert(window.AddActive.IsVisible && !job.IsCompleted, "Nonblocking import");
            if (round == 0)
            {
                CheckLayout(window);
                Capture(window, "import-progress");
            }
            Press(window.AddButton);
            await job;
            await Settle();
            Assert(window.Info.Text.Contains("canceled") && !window.Info.Text.Contains("Couldn’t add")
                && window.AddNormal.IsVisible, $"Cancel import without a file error, round {round+1}");
            Assert(!Directory.EnumerateFiles(sounds, ".import-*").Any(), $"Residual snapshot, round {round+1}");
            Assert(window.Rows.Items.Count == count && Files().SequenceEqual(before)
                && SourceHash().SequenceEqual(fingerprint), $"Source or library changed, round {round+1}");
            if (round + 1 < rounds)
            {
                Press(FindAction(window.Toast, "Close"));
                await Settle(80);
            }
            if ((round + 1) % 10 == 0) Report($"Import cancellations verified {round+1}/{rounds}");
        }
        Report($"PASS {rounds} live batch cancellations, original and library preserved, no residual imports");
    }

    static async Task CheckRaw(MainWindow window,string root,string exe)
    {
        string path=Path.Combine(root,"Line recording.pcm");
        await Encode(exe,path,620,"-ac 1 -ar 16000 -c:a pcm_s16le -f s16le",1.25);
        async Task WaitForOptions(Task import)
        {
            for(int i=0;i<100 && !window.RawLayer.IsVisible && !import.IsCompleted;i++)await Settle(30);
            await Settle(180);
            Assert(window.RawLayer.IsVisible && !import.IsCompleted,"Raw format prompt");
        }
        int before=window.Rows.Items.Count;
        var add=window.ImportAsync([path]);
        await WaitForOptions(add);
        window.RawRate.SelectedIndex=Array.IndexOf(RawAudio.Rates,16000);
        Assert(window.RawLength.Text.Contains("0:01.25"),"Computed raw length "+window.RawLength.Text);
        Capture(window,"raw-format");
        Press(window.RawAccept);
        await add;
        await Settle();
        Assert(window.Rows.Items.Count==before+1 && window.Rows.SelectedItem is Clip {Format:"PCM 16"} clip &&
            Math.Abs(clip.Seconds-1.25)<.002 && ClipCache.Get(clip.WavePath!).Samples.Max()>.03,"PCM import "+window.Info.Text);
        var cancel=window.ImportAsync([path]);
        await WaitForOptions(cancel);
        KeyDown(window,Key.Escape);
        await cancel;
        Assert(window.Rows.Items.Count==before+1 && !window.RawLayer.IsVisible,"Raw cancel");
        var closing=window.ImportAsync([path]);
        await WaitForOptions(closing);
        window.Close();
        await closing;
        Assert(!window.IsLoaded && !Directory.EnumerateFiles(Path.Combine(root,"Sounds"),".import-*").Any(),"Clean exit during input selection");
        Report("PASS manual raw PCM settings, calculated length, playback data, Escape and close during import");
    }
}
