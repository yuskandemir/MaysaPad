using System.Windows;

namespace MaysaPad;
public partial class App : Application
{
    Mutex? single;
    EventWaitHandle? wake;
    EventWaitHandle? current;
    RegisteredWaitHandle? listener,currentListener;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Strings.Apply("en");
#if DEBUG
        if (e.Args.FirstOrDefault()=="--verify-motion") { Verification.RunMotion(this); return; }
        if (e.Args.FirstOrDefault()=="--verify-tour") { Verification.RunTour(this); return; }
        if (e.Args.FirstOrDefault() is "--verify-direct" or "--soak-direct" or "--direct-child")
        { Verification.DirectRun(this, e.Args); return; }
        if (e.Args.FirstOrDefault()=="--verify") { Verification.Run(this); return; }
        if (e.Args is ["--verify-ci"]) { Verification.Run(this,ci:true); return; }
#endif
        try
        {
            // This helper can only return a result. Only the interactive
            // installer knows whether a driver was successfully installed.
            if(e.Args is ["--setup-countdown"])
            {
                ShutdownMode=ShutdownMode.OnExplicitShutdown;
                var prompt=new RestartWindow();
                prompt.Closed+=(_,_)=>Shutdown(prompt.SetupResult);
                prompt.Show();
                return;
            }
            if(e.Args.Length==1 && e.Args[0] is "--check-startup" or "--check-import" or "--check-language")
            {
                // Load the packaged resources in isolation without touching the user's library.
                var folder=Directory.CreateTempSubdirectory("MaysaPad-Startup-");
                bool localized=e.Args[0]=="--check-language";
                if (localized)
                {
                    using var db=new Library(folder.FullName);
                    var prefs=db.ReadSettings();
                    prefs.Language="tr";
                    db.Save(prefs);
                }
                var check=new MainWindow(folder.FullName,true){
                    WindowStartupLocation=WindowStartupLocation.Manual,Left=-14000,Top=-14000,
                    ShowInTaskbar=false,ShowActivated=false
                };
                if(e.Args[0]=="--check-startup") check.OfferTour();
                check.ContentRendered+=async (_,_)=>{
                    var valid=check.Rows.Items.Count==3 && check.Scope.SourcePath!=null &&
                        Strings.Code==(localized?"tr":"en") &&
                        check.PowerText.Text==(localized?Strings.Entries(true).GetString("StartMix"):"Start mixing") &&
                        check.ClipTitle.Text==(localized?Strings.Entries(true).GetString("Countdown"):"Countdown") &&
                        check.Guide.IsVisible==(e.Args[0]=="--check-startup") &&
                        !AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetName().Name=="MaysaPad.CodecPack");
                    check.Close();
                    if(e.Args[0]=="--check-import")
                    {
                        try
                        {
                            // Exercise the real embedded CLI under a fresh application root.
                            // An unknown extension must be recognized by its audio stream.
                            using var db=new Library(folder.FullName);
                            var sample=Path.Combine(folder.FullName,"clip.dat");
                            using(var probe=typeof(App).Assembly.GetManifestResourceStream("MaysaPad.Probe.flac")!)
                            using(var target=File.Create(sample)) probe.CopyTo(target);
                            var clip=await Task.Run(()=>db.PrepareAsync(sample));
                            var path=db.PathOf(clip);
                            var peaks=await WaveCache.ReadAsync(path,false,CancellationToken.None);
                            valid &= clip.Format=="FLAC" && Math.Abs(clip.Seconds-.24)<.001 &&
                                Math.Abs(peaks.Peak-.125)<.001 && ClipCache.Get(path).Count==23040;
                        }
                        catch { valid=false; }
                    }
                    try
                    {
                        if(folder.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                           folder.Name.StartsWith("MaysaPad-Startup-",StringComparison.Ordinal))
                            folder.Delete(true);
                    }
                    catch { valid=false; }
                    Shutdown(valid?0:1);
                };
                ShutdownMode=ShutdownMode.OnExplicitShutdown;
                check.Show();
                return;
            }
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MaysaPad");
            if (e.Args is ["--prepare-audio" or "--finish-audio" or "--discard-setup-audio"])
            {
                // Run as the installing desktop user. No tray, microphone,
                // clip database, welcome marker or secondary-instance wakeup.
                ShutdownMode=ShutdownMode.OnExplicitShutdown;
                using var guard = new Mutex(true, @"Local\MaysaPad_App_01",out bool owner);
                if (!owner) { Shutdown(2); return; }
                var routing=new AudioRouting(path,new WindowsAudioPolicy());
                bool ok=e.Args[0] switch {
                    "--prepare-audio" => routing.PrepareInstall(AudioSnapshot.Read()),
                    "--finish-audio" => routing.FinishInstall(),
                    _ => routing.DiscardInstall()
                };
                Shutdown(ok?0:1);
                return;
            }
            // Both versions use the same database. Keep the shared instance gate.
            while(true)
            {
                single = new Mutex(true, @"Local\MaysaPad_App_01",out bool first);
                if(first)break;
                single.Dispose();
                if(EventWaitHandle.TryOpenExisting(@"Local\MaysaPad_Show_05",out var running))
                {
                    using(running)running.Set();
                    Shutdown();return;
                }
                var choice=System.Windows.Forms.MessageBox.Show(
                    Strings.Get("CloseOlderVersion"),
                    "MaysaPad 1.0.0",System.Windows.Forms.MessageBoxButtons.RetryCancel,
                    System.Windows.Forms.MessageBoxIcon.Information);
                if(choice!=System.Windows.Forms.DialogResult.Retry){Shutdown();return;}
            }
            current = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\MaysaPad_Show_05");
            wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MaysaPad_Show_01");
            var window=new MainWindow(path);
            window.EnableAutomaticAudio(new AudioRouting(path,new WindowsAudioPolicy()));
            SessionEnding+=(_,_)=>window.SessionEnding();
            window.OfferTour();
            MainWindow=window;
            listener=ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>Dispatcher.BeginInvoke(window.Reveal),null,-1,false);
            currentListener=ThreadPool.RegisterWaitForSingleObject(current,(_,_)=>Dispatcher.BeginInvoke(window.Reveal),null,-1,false);
            window.Show();
        }
        catch(Exception ex)
        {
            MessageBox.Show(Strings.Get("StartupFailed")+ex.GetBaseException().Message,"MaysaPad",MessageBoxButton.OK,MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        currentListener?.Unregister(null);
        current?.Dispose();wake?.Dispose(); single?.Dispose();
        base.OnExit(e);
    }
}
