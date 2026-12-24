using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
namespace MaysaPad;

internal static partial class Verification
{
    static IEnumerable<T> Children<T>(DependencyObject parent) where T: DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T t)yield return t;
            foreach(var nested in Children<T>(child))yield return nested;
        }
    }
    static void Assert(bool yes,string test){if(!yes)throw new Exception(test);}
    static void Capture(Window window,string name)
    {
        window.UpdateLayout();
        Render((FrameworkElement)window.Content,name,window.Background);
    }
    public static async void Run(Application app,bool ci=false)
    {
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        app.DispatcherUnhandledException+=(_,ev)=>{
            Report(ev.Exception.ToString());
            ev.Handled=true;
            app.Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException+=(_,ev)=>Report(ev.ExceptionObject.ToString()??"Unhandled error");
        string root=Directory.CreateTempSubdirectory("MaysaPadCheck").FullName;
        try {
            AudioChecks.Run();WaveChecks.Run();
            File.WriteAllText("result.txt","Mixer and routing OK\n");
            await LanguageChecks(root);
            await FormatChecks(root);
            if(!ci && Environment.GetEnvironmentVariable("MP_FORMAT_ONLY")=="1"){app.Shutdown(0);return;}
            if(!ci) await DirectUiChecks(root);
            await AutomaticAudioChecks(Path.Combine(root,"AudioDefaults"));
            CheckRoleMatrix(Path.Combine(root,"RoleMatrix"));
            CheckRoleRetries(Path.Combine(root,"RoleRetries"));
            PostInstallRecoveryChecks(Path.Combine(root,"PostInstall"));
            await CableLoadChecks(Path.Combine(root,"Load"));
            TestCableClocks(Report);
            if(ci) {
                // Hosted Windows agents may have no interactive sound device.
                // Exercise the real WPF visual tree in an isolated window and
                // leave system hotkey registration and playback to desktop QA.
                var view=TourWindow(Path.Combine(root,"SearchCI"),false);
                await Settle(550);
                await SearchChecks(view);
                view.Close();
                Report("PASS CI mixer, formats, routing, search and focus");
                app.Shutdown(0);
                return;
            }
            await RestartChecks();
            await TourChecks(Path.Combine(root,"TourChecks"));
            using(var db=new Library(root)){
                var clips=db.Load();
                Assert(clips.Count==3,"First launch");
                var first=clips[0];
                first.Favorite=true; first.Volume=.47f;first.Hotkey="Ctrl+Alt+F7"; db.Save(first);
                Assert((await db.PrepareAsync(db.PathOf(first))).File==first.File,"Duplicate");
                Assert(db.Load()[0].Hotkey==first.Hotkey,"Save shortcut");
                var settings=db.ReadSettings();
                settings.MicGain=.6f;db.Save(settings);
                Assert(db.ReadSettings().MicGain==.6f,"Save settings");
                var source=Path.Combine(root,"library.wav");
                File.Copy(db.PathOf(first),source);
                db.Remove(first);
                Assert(File.Exists(source) && !File.Exists(db.PathOf(first)),"Delete");
                var restored=await db.PrepareAsync(source); restored.Name=first.Name; db.Save(restored);
                File.WriteAllText(source,"corrupt");
                Assert(AudioEngine.Duration(db.PathOf(first))>0,"Independent copy");
            }
            var main=new MainWindow(root,true){ShowInTaskbar=false,ShowActivated=false,Left=-12000,Top=-12000,WindowStartupLocation=WindowStartupLocation.Manual};
            main.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert(main.Rows.Items.Count==3,"Items");
            await Task.Delay(550);
            Capture(main,"main");
            await SearchChecks(main);
            await ProbeChecks(main);
            await ShellChecks(main);
            Assert(!Children<TextBlock>(main).Any(t=>t.Text.Contains("Mixing off")),"No duplicated offline status");
            static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            static Button ActionButton(DependencyObject root,string hint)=>Children<Button>(root).First(b=>b.ToolTip?.ToString()==hint||b.Content?.ToString()==hint);
            Click(ActionButton(main.Rows,"Clip menu"));await Task.Delay(290);
            Assert(main.MenuLayer.IsVisible,"Clip actions");Capture(main,"menu");
            Click(main.EditAction);await Task.Delay(320);
            Assert(main.Drawer.Child is EditWindow,"Editor"); Capture(main,"edit");
            await EditorChecks(main);
            Click(ActionButton(main.Drawer,"Cancel"));await Task.Delay(240);
            Click(main.PrefsButton);await Task.Delay(360);
            Assert(main.Drawer.Child is SettingsWindow,"Preferences");
            Capture(main,"settings");
            await DeviceChecks(main);
            var pane=(SettingsWindow)main.Drawer.Child;
            pane.KeyTab.IsChecked=true;await Task.Delay(245);Capture(main,"shortcuts");
            Click(ActionButton(main.Drawer,"Cancel"));await Task.Delay(250);
            main.Gain.Value=0;
            Click(main.PreviewButton);await Task.Delay(650);
            Capture(main,"preview");Click(main.StopButton);
            Assert(!main.StopButton.IsEnabled,"Stop returns to idle");
            main.Width=main.MinWidth;
            main.Height=main.MinHeight;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(330);Capture(main,"minimum");
            var volume=main.Gain;
            volume.SetCurrentValue(Slider.ValueProperty,.37d);
            var clip=(Clip)main.Rows.Items[0];
            Assert(Math.Abs(clip.Volume-.37)<.001,"Changing slider");
            var fav=Children<Button>(main.Rows).First(x=>x.ToolTip?.ToString()?.StartsWith("Add to favorites")==true);
            fav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(clip.Favorite,"Favorite");
            main.Favorites.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(main.Rows.Items.Count==1,"Filter favorites");
            main.AllClips.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            main.Search.Text="NOTIFICATION".ToLower(new System.Globalization.CultureInfo("tr-TR"));
            Assert(main.Rows.Items.Count==1,"Search");
            main.Search.Clear();
            Click(main.PrefsButton);await Task.Delay(360);
            Capture(main,"small-settings");Click(ActionButton(main.Drawer,"Cancel"));await Task.Delay(200);
            Assert(!main.DrawerLayer.IsVisible,"Dismissed panel");
            Click(ActionButton(main.Rows,"Assign hotkey"));await Task.Delay(310);
            var editor=(EditWindow)main.Drawer.Child;
            editor.ClipName.Text="Countdown • long clip title with Unicode characters "+new string('\u00fc',92);
            Click(ActionButton(editor,"Save"));await Task.Delay(300);
            Assert(clip.Name.Length>100,"Editor save");
            Capture(main,"long");
            await MenuChecks(main);
            main.Search.Text="missing1234567";
            Assert(main.Rows.Items.Count==0 && !main.SendButton.IsEnabled,"Empty");
            main.Search.Clear();
            if (Environment.GetEnvironmentVariable("MP_LAYOUT_ONLY")!="1") using(var keys=new Shortcuts(new WindowInteropHelper(main).Handle)){
                var s=new Settings{StopKey="",PanicKey="Ctrl+Alt+F21"};
                var error=keys.Apply(s,[],()=>{},()=>{},_=>{},false);
                Assert(error==null,"Register "+System.Runtime.InteropServices.Marshal.GetLastWin32Error()+" "+error);
                s.StopKey=s.PanicKey;
                Assert(keys.Apply(s,[],()=>{},()=>{},_=>{},false)!=null,"Detect conflict");
            }
            main.Close();
            await EmptyChecks(root);
            using(var db=new Library(root))
            {
                var saved=db.Load().First();
                Assert(saved.Favorite && Math.Abs(saved.Volume-.37)<.001,"Persisted favorite and gain");
                var prefs=db.ReadSettings();prefs.MinimizeToTray=false;db.Save(prefs);
                // Exercise a long list without generating a thousand audio files.
                for(int i=0;i<997;i++)db.Save(new Clip{Name="Clip "+i,File=i.ToString("X64")+".wav",Seconds=4.1});
            }
            var withTray=new MainWindow(root){ShowInTaskbar=false,ShowActivated=false,Left=-12000,Top=-12000,WindowStartupLocation=WindowStartupLocation.Manual};
            withTray.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert(withTray.Rows.Items.Count==1000,"1000 items");
            var realized=Children<ListBoxItem>(withTray.Rows).Count();
            Assert(realized>0 && realized<60,"Recycling");
            var last=withTray.Rows.Items[^1];
            withTray.Rows.ScrollIntoView(last);
            await Task.Delay(260);
            Assert(withTray.Rows.ItemContainerGenerator.ContainerFromItem(last) is ListBoxItem,"Recycled rows at end");
            var scroll=Children<System.Windows.Controls.Primitives.ScrollBar>(withTray.Rows).First(x=>x.Orientation==Orientation.Vertical);
            var thumb=Children<System.Windows.Controls.Primitives.Thumb>(scroll).First();
            var handle=(Border)thumb.Template.FindName("Pill",thumb);
            Report($"Large library handle {handle.ActualWidth} by {handle.ActualHeight} DIP");
            Assert(handle.ActualHeight>=18,"Visible scrollbar handle");
            withTray.Rows.SelectedItem=last;
            await Task.Delay(235);
            Capture(withTray,"large-library");
            withTray.Search.Text="Clip 974";
            Assert(withTray.Rows.Items.Count==1 && withTray.ClipTitle.Text=="Clip 974","1000 items filtered");
            withTray.Search.Clear();
            await Task.Delay(240);
            Assert(withTray.Rows.SelectedItem==last && withTray.ClipTitle.Text==((Clip)last).Name,"Restore selection across virtualized pages");
            File.AppendAllText("result.txt",$"Wave checks, editor, search, no idle text OK. Realized {realized} of 1000 rows.\n");
            withTray.Close();
            File.AppendAllText("result.txt","Library and panels OK. Windows hotkeys "+(Environment.GetEnvironmentVariable("MP_LAYOUT_ONLY")=="1"?"skipped (layout)":"OK")+"\n");
            using var engine=new AudioEngine();
            var outputs=AudioEngine.Devices(false);
            File.AppendAllText("result.txt",$"Outputs={outputs.Count} Cables={outputs.Count(a=>a.IsCable)}\n");
            if(outputs.Any(d=>d.IsDefault && !d.IsCable)){
                using var lib=new Library(root);
                var example=lib.Load().First(c=>c.Seconds>1.5 && File.Exists(lib.PathOf(c)));
                engine.Play(lib.PathOf(example),0,true,null);
                await Task.Delay(450);
                Assert(engine.Position>0 && engine.Playing && !engine.Running,"Silent preview");
                engine.StopClips();
                Assert(!engine.Playing,"Stop");
                File.AppendAllText("result.txt","WASAPI zero-gain preview OK\n");
            }
            app.Shutdown(0);
        } catch(Exception ex) {
            File.AppendAllText("result.txt",ex.ToString());
            foreach(var w in app.Windows.Cast<Window>().ToArray())w.Close();
            app.Shutdown(1);
        } finally {
            if(Path.GetDirectoryName(root)==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) && Path.GetFileName(root).StartsWith("MaysaPadCheck"))
                Directory.Delete(root,true);
        }
    }
}
