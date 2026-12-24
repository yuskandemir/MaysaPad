using System.Windows.Media.Animation;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Microsoft.Win32;

namespace MaysaPad;

public partial class MainWindow : Window
{
    readonly Library library;
    readonly AudioEngine audio = new();
    readonly List<Clip> clips;
    Settings settings;
    readonly DispatcherTimer timer = new(){Interval=TimeSpan.FromMilliseconds(16)};
    readonly DispatcherTimer saveTimer = new(){Interval=TimeSpan.FromMilliseconds(400)};
    readonly HashSet<Clip> dirty=[];
    Shortcuts? keys;
    Forms.NotifyIcon? tray;
    System.Drawing.Icon? trayIcon,liveIcon,mutedIcon;
    bool fav, paused, quitting, busy, closed, notified;
    Clip? previewing, sending;
    readonly bool testing;
    static Brush Color(string value)=> (Brush)new BrushConverter().ConvertFromString(value)!;
    public MainWindow(string root, bool test=false)
    {
        testing=test;
        tourMarker=Path.Combine(root,"tour-v1.seen");
        library=new Library(root);
        settings=library.ReadSettings();
        Strings.Apply(settings.Language);
        InitializeComponent();
        Language=Strings.Language;
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        clips=library.Load();
        foreach(var c in clips)
        {
            Strings.RefreshClip(c);
            c.WavePath=library.PathOf(c);
        }
        RefreshRows();
        audio.Error+=s=>Dispatcher.BeginInvoke(()=>{
            if (closed) return;
            Notify(s,true);
            if (!RouteReady) { keys?.Clear(); RestoreAudio(); }
            RefreshStatus();Tick();
        });
        timer.Tick+=(_,_)=>Tick();
        saveTimer.Tick+=(_,_)=>Flush();
        SourceInitialized+=(_,_)=>{
            if (!testing) {
                InitTray();
                keys=new Shortcuts(new WindowInteropHelper(this).Handle);
            }

            BindReport();

            Warm();
        };
        StateChanged+=(_,_)=>{
            if (WindowState==WindowState.Minimized) CancelPreparation();
            Frame.Margin=WindowState==WindowState.Maximized?new Thickness(8):new Thickness(0);
            MaxIcon.Data=(Geometry)FindResource(WindowState==WindowState.Maximized?"IRestore":"IMax");
        };
        RefreshStatus();
        Loaded+=(_,_)=>{ SetTabs();Fit(); };
        Loaded+=OnStartupLoaded;
        PreviewKeyUp+=(_,e)=>{if (tourKey==e.Key) {tourKey=null;e.Handled=true;}};
        PreviewMouseDown+=(_,e)=>{
            if (!Touring && tourExitedAt>0 && e.ClickCount>1 &&
                Environment.TickCount64-tourExitedAt<Forms.SystemInformation.DoubleClickTime) e.Handled=true;
            else ReleaseInputOnBackground(e);
        };
        IsVisibleChanged+=(_,_)=>{ if(IsVisible)Tick();else ClockMode(); };
        SizeChanged+=(_,_)=>{ Fit(); HideProbe(); CloseMenu(false); };
        Deactivated+=(_,_)=>CloseMenu(false);
        ConnectTextMenu(Search);
        Search.GotKeyboardFocus+=(_,_)=>BindReport();
        Search.LostKeyboardFocus+=(_,_)=>Dispatcher.BeginInvoke(()=>{if(!closed)BindReport();});
        StateChanged+=(_,_)=>Tick();
        toastTimer.Tick+=(_,_)=>ClearToast();
        Tick();
    }
    void Warm()
    {
        var paths=clips.Where(c=>c.Hotkey!="" && c.Seconds<30).Take(20).Select(library.PathOf).ToArray();
        _=Task.Run(()=>{foreach(var p in paths)AudioEngine.Warm(p);});
    }
    // Apply only after a successful settings write. Keep the search, selection
    // and clip identities intact, including any names chosen by the user.
    void ApplyLanguage()
    {
        Strings.Apply(settings.Language);
        Language = Strings.Language;
        // A closed ContextMenu lives outside the visual tree. Recreate its
        // unshared resource so even the first right-click uses the new locale.
        Search.ContextMenu = (ContextMenu)FindResource("TextActions");
        ConnectTextMenu(Search);
        foreach (var clip in clips) Strings.RefreshClip(clip);
        Scope.RefreshLanguage();
        previousClock = null;
        priorLocal = priorSend = priorSelection = null;
        if (tray != null)
        {
            var oldMenu = tray.ContextMenuStrip;
            tray.ContextMenuStrip = CreateTrayMenu();
            oldMenu?.Dispose();
        }
        if (!busy)
        {
            AddButton.ToolTip = Strings.Get("AddClips");
            System.Windows.Automation.AutomationProperties.SetName(AddButton, Strings.Get("AddClips"));
        }
        RefreshRows();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (!closed) SetTabs(); }));
    }

    void InitTray()
    {
        using var stream=Application.GetResourceStream(new Uri("Assets/MaysaPad.ico",UriKind.Relative))!.Stream;
        trayIcon=new System.Drawing.Icon(stream,32,32);
        liveIcon=TrayTheme.MakeLive(trayIcon,false);
        mutedIcon=TrayTheme.MakeLive(trayIcon,true);
        tray=new Forms.NotifyIcon {Icon=trayIcon,Visible=true,Text="MaysaPad"};
        tray.ContextMenuStrip=CreateTrayMenu();
        tray.DoubleClick+=(_,_)=>Reveal();
        RefreshStatus();
    }
    internal Forms.ContextMenuStrip CreateTrayMenu()
    {
        var menu=new Forms.ContextMenuStrip{
            ShowImageMargin=false, Renderer=new TrayTheme(), Padding=new Forms.Padding(5), Font=new System.Drawing.Font("Segoe UI",10f)
        };
        menu.Items.Add(Strings.Get("ShowApp"),null,(_,_)=>Reveal());
        menu.Items.Add(Strings.Get("StopClip"),null,(_,_)=>StopClips());
        menu.Items.Add(StopAction,null,(_,_)=>Kill()).Tag=true;
        menu.Items.Add(Strings.Get("QuitApp"),null,(_,_)=>{quitting=true;Close();});
        double scale=menu.DeviceDpi/96d;
        int Dpi(int n)=>(int)Math.Round(n*scale);
        menu.MinimumSize=new System.Drawing.Size(Dpi(201),0);
        for(int i=0;i<menu.Items.Count;i++){
            var item=menu.Items[i];
            item.Name="Action"+i;
            item.Padding=new Forms.Padding(0,Dpi(7),0,Dpi(7));
            if(i==3)item.Margin=new Forms.Padding(0,Dpi(8),0,0);
        }
        menu.Opening+=(_,_)=>{
            menu.Items[1].Enabled=audio.Playing;
            menu.Items[2].Text=StopAction;
            menu.Items[2].Enabled=RouteReady;
        };
        return menu;
    }
    internal void Reveal(){ if (closed) return; Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate(); }

    readonly DispatcherTimer toastTimer=new(){Interval=TimeSpan.FromSeconds(3.8)};
    bool changing,loading;
    Clip? selected;
    void Fit()
    {
        bool empty=clips.Count==0 && tourSample==null;
        double h=ActualHeight>0?ActualHeight:Height, w=ActualWidth>0?ActualWidth:Width;
        DisplayHeight.Height=new GridLength(empty?0:Math.Clamp(h<598?h-398:200+(h-598)*.22,128,286));
        TransportHeight.Height=new GridLength(empty?0:h<530?60:68);
        SearchBox.Width=Math.Clamp(w*.222,194,282);
        Levels.MaxWidth=150;
        GainPanel.Width=w<800?128:w<940?152:166;
        Levels.Margin=new Thickness(0,0,w<800?16:26,0);
    }
    void Notify(string text,bool warn=false)
    {
        if(!IsVisible && !testing){tray?.ShowBalloonTip(2800,"MaysaPad",text,Forms.ToolTipIcon.Info);return;}
        Info.Text=text;
        Info.Foreground=Color(warn?"#FFC198":"#F4F3EF");
        Toast.Visibility=Visibility.Visible;
        Rise(Toast,8,140);
        toastTimer.Stop();toastTimer.Start();
    }
    void ClearToast(){toastTimer.Stop();Toast.Visibility=Visibility.Collapsed;}
    void HideBanner(object s,RoutedEventArgs e)=>ClearToast();
    void RefreshRows(Clip? prefer=null)
    {
        if(Rows==null)return;
        var term=Search.Text.Trim();
        var shown=clips.Where(c=>(!fav||c.Favorite) && Match(c.Name,term)).ToList();
        loading=true;
        Rows.ItemsSource=shown;
        var old=prefer??selectionAnchor??selected;
        Rows.SelectedItem=old!=null&&shown.Contains(old)?old:shown.FirstOrDefault();
        loading=false;
        var pick=Rows.SelectedItem as Clip;
        if(prefer!=null && shown.Contains(prefer))selectionAnchor=prefer;
        if(selectionAnchor==null || !clips.Contains(selectionAnchor))selectionAnchor=pick;
        if(pick!=null && IsLoaded)Rows.ScrollIntoView(pick);
        SetEmptyView(shown.Count==0,term.Length>0);
        Present(pick);
    }
    void SetTabs()
    {
        AllClips.Foreground=(Brush)FindResource(fav?"Sub":"Fg"); Favorites.Foreground=(Brush)FindResource(fav?"Fg":"Sub");
        var t=fav?Favorites:AllClips;
        var dest=t.TransformToVisual(TabGroup).Transform(new Point()).X+6;
        double previous=Indicator.RenderTransform.Value.OffsetX;
        var move=new TranslateTransform(dest,0);
        Indicator.RenderTransform=move;
        var old=Indicator.Width;
        var width=Math.Max(12,t.ActualWidth-12);
        Indicator.Width=width;
        if(IsLoaded && previous!=dest) {
            Animate(move,TranslateTransform.XProperty,previous,dest,180);
            if(Motion && old>0)Indicator.BeginAnimation(WidthProperty,new DoubleAnimation(old,width,TimeSpan.FromMilliseconds(170)){
                FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
        }
    }
    void TabClick(object s,RoutedEventArgs e)
    {
        if(fav==(s==Favorites))return;
        fav=s==Favorites;
        SetTabs();RefreshRows();Rise(Rows,5,140);
    }
    void FilterChanged(object s,TextChangedEventArgs e)=>RefreshRows();
    void PickRow(object s,SelectionChangedEventArgs e)
    {
        if(!loading && Rows?.SelectedItem is Clip clip){selectionAnchor=clip;Present(clip);}
    }
    void Present(Clip? clip)
    {
        bool different=selected!=clip;
        selected=clip;
        if(different)HideProbe();
        if(clip!=null || lastVisible==null || !clips.Contains(lastVisible))lastVisible=clip??clips.FirstOrDefault();
        // Keep the last waveform visible while filtering. Actions require a visible selection.
        DisplayBody.Opacity=clip==null ? .50 : 1;
        ClipTitle.Text=lastVisible?.Name??"";
        ClipTitle.ToolTip=lastVisible?.Name;
        LengthText.Text=lastVisible==null?"":"/ "+lastVisible.ExactLength;
        Scope.SourcePath=lastVisible?.WavePath;
        Scope.Seconds=lastVisible?.Seconds??0;
        PreviewButton.IsEnabled=SendButton.IsEnabled=Gain.IsEnabled=clip!=null;
        changing=true;
        Gain.Value=lastVisible?.Volume??0;
        changing=false;
        GainValue.Text=lastVisible?.VolumeText??"";
        GainValue.Opacity=clip==null ? .45 : 1;
        if(different && clip!=null && IsLoaded)Rise(ClipTitle,3,125);
        Tick();
    }
    static Clip Row(object s)=>(Clip)((FrameworkElement)s).DataContext;
    void ToggleFav(object s,RoutedEventArgs e)
    {
        if(Touring)return;
        var c=Row(s);
        SetFavorite(c);
        Dispatcher.BeginInvoke(()=>{
            if(!closed && Rows.ItemContainerGenerator.ContainerFromItem(c) is ListBoxItem item &&
               FindChild<Button>(item) is Button star)Pulse(star);
        },DispatcherPriority.Loaded);
    }
    static T? FindChild<T>(DependencyObject parent,string? name=null) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T t && (name==null || child is FrameworkElement element && element.Name==name))return t;
            if(FindChild<T>(child,name) is T nested)return nested;
        }
        return null;
    }
    void SetFavorite(Clip c)
    {
        c.Favorite=!c.Favorite;
        Save(c);
        if(fav && !c.Favorite)RefreshRows();
    }
    bool acceptsDrop;
    internal bool ShowDrop(string[] files)
    {
        // The extension is only a hint for the picker. Contents are examined after the drop.
        var regular=files.Where(f=>!Directory.Exists(f)).ToArray();
        int count=regular.Length;
        bool ok=count>0;
        DropIcon.Data=(Geometry)FindResource(ok?"IUpload":"IClose");
        DropTitle.Text=ok?(count==1?Strings.Get("ReleaseToImport"):Strings.Format("ReleaseToImportMany", count)):Strings.Get("NoFolders");
        DropSubtitle.Text=!ok?Strings.Get("ChooseFilesInFolder"):
            count<files.Length?Strings.Get("SkipFolders"):count==1?Path.GetFileName(regular[0]):
            string.Join("   ·   ",regular.Take(3).Select(f=>Path.GetFileName(f)))+(count>3?"   …":"");
        DragTarget.BorderBrush=DropIcon.Stroke=Color(ok?"#FF8856":"#F5A18A");
        if(DragTarget.Visibility!=Visibility.Visible){
            DragTarget.Visibility=Visibility.Visible;
            Fade(DragTarget,0,1,115);
            Rise(DropCopy,6,140);
        }
        return acceptsDrop=ok;
    }
    void LeaveFiles(object s,DragEventArgs e)=>DragTarget.Visibility=Visibility.Collapsed;
    void OverFiles(object s,DragEventArgs e)
    {
        if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
        if(!Overlay && !busy && DragTarget.Visibility!=Visibility.Visible && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            ShowDrop(files);
        e.Effects=!Overlay && !busy && DragTarget.IsVisible && acceptsDrop?DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    async void DropFiles(object s,DragEventArgs e)
    {
        DragTarget.Visibility=Visibility.Collapsed;
        if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
        e.Handled=true;
        if(!Overlay && !busy && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length>0)
            await ImportAsync(files.Where(p=>!Directory.Exists(p)).ToArray());
    }

    // The Windows picker has a separate catch-all for extensionless or mislabeled files.
    internal const string AudioFiles=
        "*.wav;*.wave;*.mp3;*.m4a;*.m4b;*.m4r;*.aac;*.adts;*.flac;*.ogg;*.oga;*.opus;*.weba;*.wma;"+
        "*.aif;*.aiff;*.aifc;*.alac;*.amr;*.awb;*.3ga;*.ac3;*.eac3;*.ec3;*.dts;*.dtshd;*.truehd;*.thd;*.mlp;"+
        "*.mka;*.ape;*.wv;*.w64;*.rf64;*.bwf;*.caf;*.au;*.snd;*.tta;*.mpa;*.mpga;*.mp1;*.mp2;*.mpc;*.mpp;"+
        "*.spx;*.speex;*.voc;*.ra;*.rm;*.asf;*.gsm;*.dss;*.dsf;*.dff;*.tak;*.shn;*.qoa;*.oma;*.aa3;*.atrac;"+
        "*.sbc;*.mod;*.xm;*.s3m;*.it;*.mptm;*.mtm;*.669;*.vgm;*.vgz;*.nsf;*.spc;*.adx;*.hca;*.brstm;*.fsb;"+
        "*.xwma;*.vag;*.sox;*.ircam;*.sph;*.ilbc;*.vqf;*.loas;*.latm;*.rso;*.amrwb;*.ogx;*.ogm;*.binka";
    internal const string VideoFiles=
        "*.mp4;*.webm;*.mkv;*.mov;*.avi;*.mpg;*.mpeg;*.m4v;*.3gp;*.3g2;*.ts;*.mts;*.m2ts;*.wmv;*.flv;*.vob;*.mxf;*.f4v;*.ogv";
    internal static string PickerFilter =>
        Strings.Get("AudioVideoFilter")+AudioFiles+";"+VideoFiles+";"+RawAudio.FileFilter+Strings.Get("AudioFilter")+AudioFiles+
        ";"+RawAudio.FileFilter+Strings.Get("VideoFilter")+VideoFiles+Strings.Get("RawFilter")+RawAudio.FileFilter+Strings.Get("AllFilesFilter");

    CancellationTokenSource? importing;
    bool exitAfterImport;
    async void AddClick(object s,RoutedEventArgs e)
    {
        if(Touring)return;
        if(busy)
        {
            if(s==AddButton && AddActive.IsVisible) importing?.Cancel();
            return;
        }
        var choose=new OpenFileDialog{Multiselect=true,Title=Strings.Get("AddClips"),Filter=PickerFilter,
            AddExtension=false,CheckFileExists=true,CheckPathExists=true};
        if(choose.ShowDialog(this)==true)await ImportAsync(choose.FileNames);
    }
    void ShowImport(int index,int total)
    {
        AddNormal.Visibility=Visibility.Hidden;
        AddActive.Visibility=Visibility.Visible;
        AddProgress.Text=total==1?Strings.Get("CancelImport"):total<100?$"{index} / {total}":Strings.Percent(100L*(index-1)/total);
        string label=total==1?Strings.Get("CancelAdding"):Strings.Format("CancelAddingMany", index, total);
        AddButton.ToolTip=label;
        System.Windows.Automation.AutomationProperties.SetName(AddButton,label);
        AddButton.IsEnabled=true;
    }
    internal async Task ImportAsync(string[] files)
    {
        if(Touring || busy || files.Length==0)return;
        using var source=new CancellationTokenSource();
        importing=source;
        busy=true; AddButton.IsEnabled=false;
        int added=0, duplicates=0, invalid=0, skipped=0, index=0;
        string error="";
        var delay=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(350)};
        delay.Tick+=(_,_)=>{delay.Stop();if(busy && importing==source)ShowImport(index,files.Length);};
        delay.Start();
        try
        {
            foreach(string path in files)
            {
                if(source.IsCancellationRequested)break;
                index++;
                if(AddActive.Visibility==Visibility.Visible)ShowImport(index,files.Length);
                try {
                    Clip c;
                    try { c=await Task.Run(()=>library.PrepareAsync(path,source.Token),source.Token); }
                    catch(RawOptionsNeeded request)
                    {
                        var raw=await ChooseRaw(path,request,files.Length>1,source.Token);
                        if(raw==null){ skipped++;continue; }
                        c=await Task.Run(()=>library.PrepareAsync(path,source.Token,raw),source.Token);
                    }
                    if(clips.Exists(x=>x.File==c.File)) {duplicates++;continue;}
                    c.WavePath=library.PathOf(c);library.Save(c);
                    clips.Insert(0,c);added++;
                }catch(OperationCanceledException) when(source.IsCancellationRequested){
                    break;
                }catch(Exception ex){
                    invalid++;
                    var name=Path.GetFileName(path);
                    if(name.Length>48)name=name[..34]+"…"+name[^12..];
                    var reason=ex is InvalidDataException or InvalidOperationException?ex.Message:Strings.Get("CheckFileAccess");
                    error=files.Length==1?reason:reason.StartsWith(Strings.Get("ReadFailed"))?Strings.Format("ReadFileFailed", name):Strings.Format("AddFileFailed", name, reason);
                }
            }
        }
        finally
        {
            delay.Stop();
            busy=false; importing=null;
            AddNormal.Visibility=Visibility.Visible;
            AddActive.Visibility=Visibility.Collapsed;
            AddButton.ToolTip=Strings.Get("AddClips");
            System.Windows.Automation.AutomationProperties.SetName(AddButton,Strings.Get("AddClips"));
            AddButton.IsEnabled=true;
        }
        if(exitAfterImport){Close();return;}
        if(fav && added>0){fav=false;SetTabs();}
        if(added>0)Search.Clear();
        RefreshRows(added>0?clips[0]:null);
        if(added>0)Rows.ScrollIntoView(clips[0]);
        var summary=new List<string>();
        if(added>0)summary.Add(added==1?Strings.Get("ClipAdded"):Strings.Format("ClipsAdded", added));
        if(duplicates>0)summary.Add(duplicates==1?Strings.Get("ClipAlreadyInLibrary"):Strings.Format("Duplicates", duplicates));
        if(skipped>0 && files.Length>1)summary.Add(skipped==1?Strings.Get("SingleSkipped"):Strings.Format("Skipped", skipped));
        if(invalid==1)summary.Add(error);
        else if(invalid>1)summary.Add(Strings.Format("FailedImports", invalid));
        if(source.IsCancellationRequested)summary.Add(Strings.Get("ImportCanceled"));
        if(summary.Count>0)Notify(string.Join(" ",summary),invalid>0);
    }

    void Save(Clip c)
    {
        try {library.Save(c);}
        catch {Notify(Strings.Get("SaveFailed"),true);}
    }
    void Flush(){saveTimer.Stop();foreach(var c in dirty)Save(c);dirty.Clear();}

    void VolumeChanged(object s,RoutedPropertyChangedEventArgs<double> e)
    {
        if(Touring || changing || selected is not Clip c)return;
        c.Volume=(float)e.NewValue;
        GainValue.Text=c.VolumeText;
        UpdateGain(c);
        dirty.Add(c);saveTimer.Stop();saveTimer.Start();
    }
    void UpdateGain(Clip c)
    {
        if(c==previewing)audio.SetLiveVolume(true,c.Volume);
        if(c==sending)audio.SetLiveVolume(false,c.Volume);
    }
    string? Bind(bool forceAll=false)
    {
        // Leave system-wide keys available to other programs when offline.
        if(!forceAll && !RouteReady) {keys?.Clear();ShowShortcutHints(false);return null;}
        var error=keys?.Apply(settings,clips,Kill,StopClips,c=>{
            if(!ClipShortcutsSuspended && RouteReady && clips.Contains(c))Play(c,false);
        },!forceAll && ClipShortcutsSuspended);
        if(!forceAll)ShowShortcutHints(RouteReady);
        return error;
    }
    static string ControlWarning(string issue)=>Strings.Get("HotkeysPausedReason")+issue;
    void BindReport()
    {
        var previous=keys?.ControlIssue;
        if(Bind() is string error){
            if(previous!=error)Notify(keys?.ControlIssue==null?error:ControlWarning(error),true);
        } else if(previous!=null && Info.Text==ControlWarning(previous))ClearToast();
    }

    void PauseClick(object s,RoutedEventArgs e)
    {
        // Retrying a failed registration must not invert the manual pause.
        if(keys?.ControlIssue==null)paused=!paused;
        if(Bind() is string error)Notify(keys?.ControlIssue==null?error:ControlWarning(error),true);
        else Notify(paused?Strings.Get("HotkeysPaused"):Strings.Get("HotkeysEnabled"));
    }
    void MuteClick(object s,RoutedEventArgs e){if(!Touring && !settings.DirectMode){audio.Muted=!audio.Muted;RefreshStatus();}}
    void StopClick(object s,RoutedEventArgs e)=>StopClips();
    void StopClips(){audio.StopClips();previewing=sending=null;Tick();}
    void Kill()
    {
        CancelPreparation();
        audio.Stop();previewing=sending=null;ClearToast();
        RestoreAudio();
        if(settings.DirectMode) SetDirectLock(true);
        RefreshStatus();Tick();BindReport();
    }
    async void PowerClick(object s,RoutedEventArgs e)
    {
        if(Touring)return;
        if(audio.Running){Kill();return;}
        if(Overlay)return;
        if(settings.DirectMode){EnableDirect();BindReport();return;}
        await StartTransmission();
    }
    void PreviewPicked(object s,RoutedEventArgs e){if(selected!=null)Play(selected,true);}
    void SendPicked(object s,RoutedEventArgs e){if(selected!=null)Play(selected,false);}
    void Listen(object s,RoutedEventArgs e)=>Play(Row(s),true);
    void Send(object s,RoutedEventArgs e)=>Play(Row(s),false);
    void Play(Clip clip,bool preview,float? overrideVolume=null,double previewStart=0)
    {
        if(Touring)return;
        if(!preview && !RouteReady){Notify(SendUnavailable,true);Pulse(Power);return;}
        try {
            audio.Play(library.PathOf(clip),overrideVolume??clip.Volume,preview,preview||settings.Monitor?settings.MonitorId:null,previewStart);
            if(preview)previewing=clip;
            else {sending=clip;previewing=null;}
            if(Rows.Items.Contains(clip) && Rows.SelectedItem!=clip){Rows.SelectedItem=clip;Rows.ScrollIntoView(clip);}
            if(!preview)Pulse(SendButton);else Pulse(PreviewButton);
            Tick();
        }catch(Exception ex){Notify(ex.Message,true);}
    }
    void RefreshStatus()
    {
        var on=RouteReady;
        ShowRouting(on,audio.Muted);
        if(tray!=null){
            tray.Text=settings.DirectMode
                ? on?Strings.Get("TrayDirect"):settings.DirectLocked?Strings.Get("TrayLocked"):Strings.Get("TrayDirectMissing")
                : on?(audio.Muted?Strings.Get("TrayClipsOnly"):Strings.Get("TrayVoice")):"MaysaPad";
            tray.Icon=on?(audio.Muted && !settings.DirectMode?mutedIcon:liveIcon):trayIcon;
        }
        Power.IsEnabled=on||!Overlay||Touring;
        ClockMode();
    }
    internal void ShowRouting(bool on,bool muted)
    {
        UpdateActions(on);
        bool direct=settings.DirectMode;
        Mute.Visibility=direct?Visibility.Collapsed:Visibility.Visible;
        MicIcon.Data=(Geometry)FindResource(muted?"IMute":"IMic");
        MicLabel.Text=muted?Strings.Get("Muted"):Strings.Get("Microphone");
        Mute.Foreground=Color(muted?"#FF996E":on?"#F4F3ED":"#C0C0BE");
        if(direct) ShowDirectPower(on);
        else {
            PowerIcon.Data=(Geometry)FindResource("IPower");
            PowerText.Text=on?StopAction:preparingAudio?Strings.Get("CancelImport"):Strings.Get("StartMix");
            Power.Background=on?Color("#FF692E"):Color("#39393B");
            Power.Foreground=Color(on?"#221711":"#F3F3EF");
            if(!on)Power.ToolTip=preparingAudio?Strings.Get("CancelMix"):
                settings.AutomaticAudio ? Strings.Get("StartMixAutomatic") :
                Strings.Get("StartMixManual");
        }
        System.Windows.Automation.AutomationProperties.SetName(Power,PowerText.Text);
        ShowShortcutHints(on);
        Mute.ToolTip=muted?Strings.Get("Unmute"):Strings.Get("Mute");
        System.Windows.Automation.AutomationProperties.SetName(Mute,(string)Mute.ToolTip);
        bool meter=on && !direct;
        if(meter && Levels.Visibility!=Visibility.Visible)Rise(Levels,3,140);
        Levels.Visibility=meter?Visibility.Visible:Visibility.Collapsed;
        if(!meter || muted)InputLevel.Read(0,true);
        if(!meter)OutputLevel.Read(0,true);
    }
    void ShowShortcutHints(bool on)
    {
        static string Hint(string key,string? issue)=>issue!=null?Strings.Get("KeyUnavailable")
            :string.IsNullOrWhiteSpace(key)?"":"  "+key;
        if(on)Power.ToolTip=StopAction+Hint(settings.PanicKey,keys?.PanicIssue)
            +(settings.DirectMode?Strings.Get("StopClipsHint"):
                settings.AutomaticAudio?Strings.Get("RestoreMicHint"):"");
        StopButton.ToolTip=on?Strings.Get("StopClips")+Hint(settings.StopKey,keys?.StopIssue):Strings.Get("StopPreview");
        ToolTipService.SetShowOnDisabled(StopButton,on && keys?.StopIssue!=null);
        var issue=on?keys?.ControlIssue:null;
        if(PauseButton.Content is StackPanel bar && bar.Children[0] is System.Windows.Shapes.Path glyph)
            glyph.Data=(Geometry)FindResource(issue!=null?"IRefresh":"IKeyboard");
        PauseButton.Foreground=Color(paused || issue!=null?"#FF8B55":"#B6B6B6");
        PauseButton.ToolTip=issue!=null?Strings.Get("RetryHotkeys")+issue
            :paused?Strings.Get("ResumeHotkeys"):Strings.Get("PauseHotkeys");
        System.Windows.Automation.AutomationProperties.SetName(PauseButton,(string)PauseButton.ToolTip);
    }
    void ClockMode()
    {
        bool needed=!closed && IsVisible && WindowState!=WindowState.Minimized && ((!settings.DirectMode && audio.Running) || audio.Playing);
        if(needed!=timer.IsEnabled)timer.IsEnabled=needed;
    }
    string? previousClock;
    Clip? priorLocal,priorSend,priorSelection;
    void Tick()
    {
        if(!audio.PreviewActive)previewing=null;
        if(!audio.SendActive)sending=null;
        if(Drawer?.Child is EditWindow editor)
            editor.SyncPreview(previewing!=null && previewing.File==editor.File,audio.PreviewPosition);
        bool local=previewing!=null, remote=sending!=null;
        if(priorLocal!=previewing || priorSend!=sending || priorSelection!=selected || !IsLoaded){
            var active=local||remote;
            PlayingIcon.Visibility=active?Visibility.Visible:Visibility.Collapsed;
            PlayingIcon.Data=(Geometry)FindResource(local?"IHeadphones":"ISend");
            string label=local?(selected==previewing?Strings.Get("Previewing"):Strings.Get("PreviewPrefix")+previewing!.Name):"";
            if(remote)label+=(local?"   /   ":"")+(selected==sending && !local?Strings.Get("Sending"):Strings.Get("SendPrefix")+sending!.Name);
            Playing.Text=label;
            Playing.ToolTip=label;
            StopButton.IsEnabled=active;
            priorLocal=previewing;priorSend=sending;priorSelection=selected;
        }
        if(!remote&&!local)StopButton.IsEnabled=false;
        double pos=lastVisible==null?0:previewing==lastVisible?audio.PreviewPosition:sending==lastVisible?audio.SendPosition:0;
        var clock=lastVisible==null?"":TimeSpan.FromSeconds(pos).ToString(Strings.TimeFormat);
        if(clock!=previousClock){Clock.Text=clock;previousClock=clock;}
        Scope.Progress=lastVisible is {Seconds:>0}?Math.Clamp(pos/lastVisible.Seconds,0,1):0;
        if(!settings.DirectMode && audio.Running) {
            InputLevel.Read(audio.MicPeak,audio.Muted);
            OutputLevel.Read(audio.OutputPeak);
        }
        ClockMode();
    }

    void TitleDrag(object s,MouseButtonEventArgs e){
        if(e.ClickCount==2) MaxClick(s,e);
        else if(e.LeftButton==MouseButtonState.Pressed) DragMove();
    }
    void MinClick(object s,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void MaxClick(object s,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void CloseClick(object s,RoutedEventArgs e)=>Close();
    bool askingToClose;
    protected override void OnClosing(CancelEventArgs e)
    {
        CancelPreparation();
        bool toTray=!testing && !quitting && settings.MinimizeToTray && tray!=null;
        if(askingToClose){e.Cancel=true;return;}
        if(!testing && audio.Running && !settings.DirectMode){
            askingToClose=true;
            ExitChoice choice;
            try {
                BindReport();
                var dialog=new ExitDialog(toTray,settings.AutomaticAudio);
                if(IsVisible && WindowState!=WindowState.Minimized)dialog.Owner=this;
                else dialog.WindowStartupLocation=WindowStartupLocation.CenterScreen;
                dialog.ShowDialog();
                choice=dialog.Choice;
            }finally{askingToClose=false;BindReport();}
            if(choice==ExitChoice.Cancel){quitting=false;e.Cancel=true;return;}
            if(choice==ExitChoice.Stop)Kill();
        }
        if(toTray && tray!=null){
            e.Cancel=true;
            if(!notified || (audio.Running && !settings.DirectMode)){
                string action=audio.Running && !settings.DirectMode?Strings.Get("StillSending"):Strings.Get("RunningInTray");
                tray.ShowBalloonTip(4000,"MaysaPad",action+Strings.Get("TrayExitHint"),Forms.ToolTipIcon.Info);
            }
            notified=true;
            Hide();return;
        }
        if(busy){
            e.Cancel=true; exitAfterImport=true; quitting=true;
            if(audio.Running){audio.Stop();RestoreAudio();keys?.Clear();}
            importing?.Cancel();
            return;
        }
        closed=true;
        Guide.Shutdown();
        timer.Stop();toastTimer.Stop();Flush();keys?.Dispose();audio.Dispose();RestoreAudio();library.Dispose();
        if(tray!=null){tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Dispose();}
        liveIcon?.Dispose();mutedIcon?.Dispose();trayIcon?.Dispose();
        base.OnClosing(e);
    }
}
