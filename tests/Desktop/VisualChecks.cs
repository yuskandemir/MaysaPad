using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Threading;

namespace MaysaPad;

// A synthetic key has its own modifiers. Desktop keys must not alter it.
internal sealed class TestKeyEvent(UIElement target, Key key, ModifierKeys chord = ModifierKeys.None)
    : KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), 0, key)
{
    internal ModifierKeys Chord { get; } = chord;
}

// Run the exact controls used by the app. No user library, global keyboard input or
// microphone is required. Screenshots stay in the verifier's working directory.
internal static partial class Verification
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint GetWindowDpiAwarenessContext(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool AreDpiAwarenessContextsEqual(nint first,nint second);
    static void Report(string message)=>File.AppendAllText("result.txt",message+"\n");
    static Task Settle(int ms=195)=>Task.Delay(ms);
    static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void KeyDown(UIElement target,Key key,ModifierKeys chord=ModifierKeys.None)
    {
        var ev=new TestKeyEvent(target,key,chord){
            RoutedEvent=Keyboard.PreviewKeyDownEvent};
        target.RaiseEvent(ev);
        Assert(ev.Handled,$"Unhandled key {key}. Test focus={target.IsKeyboardFocusWithin}, modifiers={chord}");
    }
    static Button FindAction(DependencyObject root,string label)=>Children<Button>(root).First(b=>
        b.ToolTip?.ToString()==label||b.Content?.ToString()==label);
    static void Render(FrameworkElement view,string name,Brush background)
    {
        view.UpdateLayout();
        var dpi=VisualTreeHelper.GetDpi(view);
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth*dpi.DpiScaleX),
            (int)Math.Ceiling(view.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
        var underlay=new DrawingVisual();
        using(var g=underlay.RenderOpen())g.DrawRectangle(background,null,new Rect(view.RenderSize));
        bitmap.Render(underlay);
        if(view.Parent==null || view is Border { Name:"Frame" }) bitmap.Render(view);
        else {
            var brush=new VisualBrush(view){Stretch=Stretch.Fill};
            var layer=new DrawingVisual();
            using(var g=layer.RenderOpen())g.DrawRectangle(brush,null,new Rect(view.RenderSize));
            bitmap.Render(layer);
        }
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(name+".png");png.Save(file);
    }
    static void CheckLayout(MainWindow w)
    {
        Assert(w.SearchBox.TranslatePoint(new Point(),w.Surface).X>
            w.Favorites.TranslatePoint(new Point(w.Favorites.ActualWidth,0),w.Surface).X+15,"Toolbar space");
        Assert(w.AddButton.TranslatePoint(new Point(w.AddButton.ActualWidth,0),w.Surface).X<=w.Surface.ActualWidth-14,"Toolbar edge");
        Assert(w.GainValue.TranslatePoint(new Point(w.GainValue.ActualWidth,0),w.Surface).X<=w.Surface.ActualWidth-14,"Gain fits");
        Assert(w.StopButton.TranslatePoint(new Point(w.StopButton.ActualWidth,0),w.Surface).X<
            w.GainPanel.TranslatePoint(new Point(),w.Surface).X-25,"Transport gap");
        Assert(Math.Abs(w.SearchBox.ActualHeight-w.AddButton.ActualHeight)<=1,"Control alignment");
    }
    static async Task SearchChecks(MainWindow w)
    {
        var hwnd=new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if(OperatingSystem.IsWindowsVersionAtLeast(10,0,15063))
            Assert(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(hwnd),-4),"PerMonitorV2 native window");
        var query=w.Search;
        Assert(w.SearchHint.IsVisible && !w.ClearQuery.IsVisible,"Idle prompt");
        Render(w.SearchBox,"search-idle",w.Background);
        CheckLayout(w);
        Press(w.Favorites);await Settle();
        Assert(w.EmptyState.IsVisible && !w.SendButton.IsEnabled,"No favorites");
        Capture(w,"favorites-empty");
        Press(w.AllClips);await Settle();
        var previous=w.Rows.Items[1];
        w.Rows.SelectedItem=previous;
        query.Focus();
        await Settle(235);
        var row=(ListBoxItem)w.Rows.ItemContainerGenerator.ContainerFromItem(previous);
        Assert(((Border)row.Template.FindName("RowBg",row)).Opacity>.98,"Selection tint remains after animation");
        Report($"Search keyboard={query.IsKeyboardFocusWithin}, focus={query.IsFocused}, hint={w.SearchHint.Visibility}");
        Capture(w,"search-focus");
        Render(w.SearchBox,"search-focus-field",w.Background);
        Assert(query.IsKeyboardFocusWithin,"Search owns the caret");
        Assert(query.Text.Length==0&&!w.SearchHint.IsVisible&&!w.ClearQuery.IsVisible,"No prompt on an empty focused field");
        await SearchBackgroundChecks(w);
        var initialRect=query.GetRectFromCharacterIndex(0);
        query.Text="COUN";
        query.CaretIndex=4;
        await Settle();
        Assert(w.Rows.Items.Count==1 && w.ClearQuery.IsVisible && !w.SearchHint.IsVisible,"Uppercase search");
        Capture(w,"search-typed");
        Render(w.SearchBox,"search-typed-field",w.Background);
        query.SelectAll();
        var textMenu=query.ContextMenu;
        textMenu.PlacementTarget=query;
        textMenu.Placement=PlacementMode.Relative;
        textMenu.IsOpen=true;
        await Settle(180);
        Render(textMenu,"text-menu",w.Background);
        Assert(textMenu.Items.OfType<MenuItem>().Any(m=>m.Header.ToString()=="Copy" && m.IsEnabled),"Active text selection commands");
        textMenu.IsOpen=false;
        query.Focus();
        query.Text="NOT\u0130F\u0130CAT\u0130ON";
        Assert(w.Rows.Items.Count==1,"Dotted capital I in a search for an English name");
        query.Text="a long search string with accented letters and a second word";
        query.CaretIndex=query.Text.Length;
        await Settle();
        Capture(w,"search-empty");
        Report($"No matches: focus={query.IsKeyboardFocusWithin}, hiddenPrompt={!w.SearchHint.IsVisible}, empty={w.EmptyState.IsVisible}");
        Assert(query.IsKeyboardFocusWithin,"Keep typing after the last match disappears");
        Assert(!w.SendButton.IsEnabled && w.EmptyState.IsVisible,"No hidden send on missing results");
        var missing=query.Text;
        ClickBackground(w.Empty);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(!query.IsFocused && !w.ClipShortcutsSuspended && w.EmptyState.IsVisible && query.Text==missing,
            "Leave a search with no results without clearing it");
        Assert(query.TranslatePoint(new Point(query.ActualWidth,0),w.SearchBox).X<
            w.ClearQuery.TranslatePoint(new Point(),w.SearchBox).X,"Clear button outside text");
        Press(w.ClearQuery);
        await Settle();
        Assert(query.IsKeyboardFocusWithin && !w.SearchHint.IsVisible && !w.ClearQuery.IsVisible,"Clear retains empty focus");
        Assert(w.Rows.SelectedItem==previous,"Restore pre-filter selection");
        Assert(Math.Abs(query.GetRectFromCharacterIndex(0).X-initialRect.X)<1,"Caret restored after scrolling");
        KeyDown(query,Key.Escape);
        await Settle(50);
        Assert(!query.IsKeyboardFocusWithin && w.SearchHint.IsVisible,"Escape restores prompt");
        KeyDown(w.Rows,Key.F,ModifierKeys.Control);
        query.Text="notification";
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(query.IsKeyboardFocusWithin,"Ctrl+F focuses search");
        var modified=new TestKeyEvent(query,Key.Down,ModifierKeys.Shift) { RoutedEvent=Keyboard.PreviewKeyDownEvent };
        query.RaiseEvent(modified);
        Assert(query.IsKeyboardFocusWithin,"Shift+Down must not move to results");
        KeyDown(query,Key.Down);
        Assert(w.Rows.IsKeyboardFocusWithin && !w.SearchHint.IsVisible && !w.StopButton.IsEnabled,"Enter results silently");
        query.Clear();
        w.Rows.SelectedIndex=0;
        w.AllClips.Focus();
        await Settle();
        await ScaleChecks(w);
        Assert(SignalMeter.Count(0)==0 && SignalMeter.Count(1)==24 && SignalMeter.Count(double.NaN)==0,"Signal mapping");
        w.ShowRouting(true,false);
        w.InputLevel.Read(.18);w.OutputLevel.Read(.78);
        await Settle();
        Capture(w,"routing-simulation");
        w.ShowRouting(true,true);
        await Settle();
        Capture(w,"muted-simulation");
        w.ShowRouting(false,false);
        for(int i=0;i<6;i++){
            Press(i%2==0?w.Favorites:w.AllClips);
            await Settle(23);
        }
        await Settle(235);
        Assert(w.Rows.Items.Count==3 && w.Rows.SelectedIndex==0 && Math.Abs(w.Indicator.RenderTransform.Value.OffsetX-6)<1.1,"Fast tab switches");
        Assert(w.ShowDrop(["Short effect.flac","Laughter.opus","Notification.m4a"]),"Valid drag");
        await Settle(); Capture(w,"drop");
        Assert(w.ShowDrop(["no-extension"]),"Unknown formats are inspected by content");
        Assert(!w.ShowDrop([Environment.CurrentDirectory]),"Folder drag");
        Capture(w,"drop-rejected");
        w.DragTarget.Visibility=Visibility.Collapsed;
        Report("PASS PerMonitorV2, fast tab switches and both file-drop states");
        Report("PASS Meter and routing layouts (synthetic readings, no devices opened)");
        Report("PASS Ctrl+F, Shift+Down, plain Down, search focus, caret, prompt, Turkish/ASCII, scrolling, selection, empty favorites, Escape and result navigation");
    }
    static async Task ScaleChecks(MainWindow w)
    {
        var original=VisualTreeHelper.GetDpi(w);
        var first=(Clip)w.Rows.Items[0];
        var second=(Clip)w.Rows.Items[1];
        first.Hotkey="Ctrl+Shift+F6";
        second.Hotkey="Ctrl+Alt+Shift+MediaPreviousTrack";
        var third=(Clip)w.Rows.Items[2];
        third.Hotkey="Ctrl+Alt+Shift+F21";
        try {
            foreach(double scale in new[]{1d,1.25,1.5,1.75,2d}) {
                VisualTreeHelper.SetRootDpi(w,new DpiScale(scale,scale));
                w.InvalidateMeasure();
                w.UpdateLayout();
                await Settle(100);
                string suffix=(scale*100).ToString("0");
                var dpi=VisualTreeHelper.GetDpi(w.Search);
                Assert(Math.Abs(dpi.DpiScaleX-scale)<.01,"Applied WPF DPI "+suffix);
                CheckLayout(w);
                var visibleKey=Children<TextBlock>(w.Rows).First(x=>x.Text==first.KeyText);
                var longKey=Children<TextBlock>(w.Rows).First(x=>x.Text==second.KeyLines);
                Assert(visibleKey.TextTrimming==TextTrimming.None && visibleKey.ActualWidth>=53 && visibleKey.ActualWidth<=96,"Full key cap "+suffix);
                Assert(longKey.Text.Contains("\n") && longKey.ActualWidth<=102 && longKey.ActualHeight>=28,"Long key fitting "+suffix);
                var fullKey=Children<TextBlock>(w.Rows).First(x=>x.Text==third.KeyText);
                var corners = fullKey.TransformToAncestor(w.Rows).TransformBounds(new Rect(fullKey.RenderSize));
                Assert(!third.LongKey && fullKey.ActualHeight < 20 && corners.Width <= 110 &&
                    corners.Height >= 13 && !longKey.Text.EndsWith("+"),"Function key on one line "+suffix);
                Assert(second.KeyLines.Replace("\n","") == second.KeyText && second.KeyLines.EndsWith("Shift+Previous"),
                    "Balanced media shortcut "+suffix);
                Capture(w,"layout-"+suffix);
                Render(w.Power,"power-"+suffix,w.Background);
                var start=w.SearchHint.TranslatePoint(new Point(),w.SearchBox);
                w.Search.Focus();
                await Settle(60);
                var rect=w.Search.GetRectFromCharacterIndex(0);
                var caret=w.Search.TranslatePoint(rect.TopLeft,w.SearchBox);
                Report($"Scale {suffix}%  caret={caret.X:0.0} hint={start.X:0.0}  visible={w.SearchHint.IsVisible}");
                Assert(w.Search.IsKeyboardFocusWithin&&!w.SearchHint.IsVisible,"No hint overlap "+suffix);
                Assert(caret.X>=31 && caret.X<=40 && Math.Abs(caret.X-start.X)<=2,"Horizontal alignment "+suffix);
                Assert(caret.Y>2 && caret.Y+rect.Height<w.SearchBox.ActualHeight-1,"Vertical alignment "+suffix);
                Render(w.SearchBox,"focus-"+suffix,w.Background);
                w.Search.Text="Level";
                w.Search.CaretIndex=6;
                await Settle(55);
                Render(w.SearchBox,"value-"+suffix,w.Background);
                w.Search.Clear();
                ClickBackground(w.DisplayBody);
                await Settle(60);
                Assert(!w.Search.IsFocused && !w.ClipShortcutsSuspended && w.SearchHint.IsVisible,
                    "Background click restores the empty prompt at "+suffix+"%");
            }
        }
        finally {
            first.Hotkey="";second.Hotkey="";third.Hotkey="";
            VisualTreeHelper.SetRootDpi(w,original);
            w.InvalidateMeasure();w.UpdateLayout();
        }
    }
    static async Task ShellChecks(MainWindow w)
    {
        foreach(bool toTray in new[]{true,false}){
            var prompt=new ExitDialog(toTray) {
                ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Top=-12000,Left=-12000
            };
            prompt.Show();
            await Settle(125);
            Capture(prompt,toTray?"hide-dialog":"exit-dialog");
            Assert(prompt.Choice==ExitChoice.Cancel && prompt.Continue.IsVisible==toTray,"Close decisions");
            Assert(prompt.Finish.TranslatePoint(new Point(prompt.Finish.ActualWidth,0),prompt).X<=prompt.ActualWidth-24,"Actions fit");
            prompt.Close();
        }
        using(var menu=w.CreateTrayMenu()){
            menu.PerformLayout();
            menu.Size=menu.GetPreferredSize(System.Drawing.Size.Empty);
            menu.CreateControl();
            foreach(bool live in new[]{false,true}){
                menu.Items[1].Enabled=menu.Items[2].Enabled=live;
                var size=menu.Size;
                Assert(size.Width>125 && size.Height>88,"Tray bounds");
                using var image=new System.Drawing.Bitmap(size.Width,size.Height);
                menu.DrawToBitmap(image,new System.Drawing.Rectangle(System.Drawing.Point.Empty,size));
                // The gap between icon and text must remain empty, including
                // when WinForms changes its native ToolStrip item padding.
                double dpi=menu.DeviceDpi/96d;
                foreach(System.Windows.Forms.ToolStripItem item in menu.Items) {
                    var bounds=item.Bounds;
                    int x=bounds.Left+(int)(31*dpi);
                    for(int y=bounds.Top+3;y<bounds.Bottom-3;y++)
                        Assert(image.GetPixel(x,y).R<70,"Tray text crosses icon column");
                }
                image.Save(live?"tray-active.png":"tray-idle.png",System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        Report("PASS Tray menu and both active close prompts");
    }
    static async Task ProbeChecks(MainWindow w)
    {
        float[] signal=Enumerable.Repeat(.5f,96000).ToArray();
        var cursor=new ClipCursor(new AudioClip(signal,signal.Length),new ClipLevel(1),.5);
        Assert(Math.Abs(cursor.Seconds-.5)<.0001,"Exact offset");
        float[] mix=new float[480];
        cursor.Mix(mix,false);
        Assert(mix[0]==0 && mix[1]==0 && mix[300]==.5 && Math.Abs(cursor.Seconds-.505)<.0001,"Attack starts at chosen frame");
        using(var check=new AudioEngine()){
            try {
                check.Play("unused",0,false,null,.5);
                throw new InvalidOperationException("An offset was accepted on a send");
            }catch(ArgumentOutOfRangeException){}
        }
        var old=w.Gain.Value;
        w.Gain.Value=0;
        foreach(double at in new[]{0d,.23,.75,1d}){
            w.ShowProbe(at);
            await Settle(100);
            var x=Canvas.GetLeft(w.ProbeLabel);
            Assert(w.ProbeOverlay.IsVisible&&x>=0&&x+w.ProbeLabel.ActualWidth<=w.Scope.ActualWidth+.5,"Time label inside graph");
            Assert(Math.Abs(at-w.Scope.FractionAt(w.Scope.XAt(at)))<.002,"Time coordinate");
        }
        w.Gain.Value=old;
        w.ShowProbe(.54);await Settle(125);
        Capture(w,"probe");
        w.HideProbe();
        w.Gain.Value=0;
        if(AudioEngine.Devices(false).Any(d=>d.IsDefault&&!d.IsCable)){
            w.AuditionAt(.48);
            await Settle(270);
            Assert(w.StopButton.IsEnabled && w.Scope.Progress>.48,"Silent preview from selected time");
            Capture(w,"audition");
            Press(w.StopButton);
            Assert(w.Scope.Progress==0,"Rewind");
        }
        w.Gain.Value=old;
        Report("PASS Waveform probe, bounds, stereo seek attack and strict local routing");
    }
    static async Task DeviceChecks(MainWindow w)
    {
        var p=(SettingsWindow)w.Drawer.Child;
        if(p.Cable.IsEnabled){
            p.Cable.Focus();
            p.Cable.IsDropDownOpen=true;
            await Settle(200);
            var menu=(Popup)p.Cable.Template.FindName("PART_Popup",p.Cable);
            Assert(menu.IsOpen && menu.Child!=null,"Device popup");
            Render((FrameworkElement)menu.Child!,"device-dropdown",w.Background);
            KeyDown(p.Cable,Key.Escape);
            Assert(!p.Cable.IsDropDownOpen && w.DrawerLayer.IsVisible,"Close combo before panel");
        }
        p.DirectChoice.IsChecked=true;
        await Settle(160);
        Assert(p.DirectInfo.IsVisible && p.DirectStatus.Text.Length>0 && !p.Cable.IsVisible,
            "Direct device diagnosis visible");
        var device = AudioEngine.Devices(true).FirstOrDefault(d => !d.IsCable && d.Name==p.Mic.SelectedItem?.ToString());
        if (device != null)
        {
            var reason = AudioEngine.DirectIssue(device.Id);
            Assert(p.SaveButton.IsEnabled == (reason == null) && (reason==null || p.DirectStatus.Text==reason),
                "Direct mode must track plugin status, including the active device");
            Report(reason == null ? "PASS registered capture candidate" : "PASS blocked current capture. "+reason);
        }
        Capture(w,"direct-device");
        p.CableChoice.IsChecked=true;
        await Settle(110);
        Assert(p.Cable.IsVisible && p.SaveButton.IsEnabled,"Cable remains selectable");
        Assert(Shortcuts.Reserved("Ctrl+F") && Shortcuts.Reserved("F2") && Shortcuts.Reserved("Shift+F10") && !Shortcuts.Reserved("Alt+F5"),"Local chord isolation");
        p.KeyTab.IsChecked=true;
        await Settle();
        foreach(var field in new[] {p.StopShortcut,p.PanicShortcut}) {
            field.Focus();
            Assert(field.IsKeyboardFocused,"Shortcut recorder active");
            ClickBackground(p.PanicLabel);
            Assert(!field.IsFocused && w.Drawer.IsKeyboardFocused && w.ClipShortcutsSuspended,
                "Leave shortcut recorder inside preferences without resuming clips");
        }
        p.AudioTab.IsChecked=true;
        Report("PASS Device selector, Escape layering, reserved shortcuts");
    }
    static async Task EditorChecks(MainWindow w)
    {
        var e=(EditWindow)w.Drawer.Child;
        var name=e.ClipName.Text;
        e.ClipName.Focus();
        RouteMouse(e.ClipName,Mouse.PreviewMouseDownEvent);
        Assert(e.ClipName.IsKeyboardFocused,"Editor text click stays editable");
        ClickBackground(e.NameRow);
        Assert(w.Drawer.IsKeyboardFocused && !e.ClipName.IsFocused && e.ClipName.Text==name &&
            w.ClipShortcutsSuspended,"Clicking editor background only ends typing");
        Assert(w.Drawer.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
            w.Drawer.IsKeyboardFocusWithin,"Tab stays in the editor");
        e.ClipName.Text=" ";
        Press(FindAction(e,"Save"));
        await Settle(50);
        Assert(e.ErrorNotice.IsVisible && e.ClipName.IsKeyboardFocusWithin,"Empty name validation");
        Capture(w,"name-error");
        e.ClipName.Text=name;
        Assert(!e.ErrorNotice.IsVisible,"Error clears");
        e.Shortcut.Focus();
        await Settle(100);
        Capture(w,"assign");
        KeyDown(e.Shortcut,Key.F2);
        Assert(e.ErrorNotice.IsVisible,"Refuse F2 chord");
        KeyDown(e.Shortcut,Key.F8,ModifierKeys.Control);
        Assert(!e.ErrorNotice.IsVisible && System.Windows.Automation.AutomationProperties.GetHelpText(e.Shortcut)=="Ctrl + F8","Explicit Ctrl chord");
        KeyDown(e.Shortcut,Key.F8);
        Assert(e.ClearKey.IsVisible&&!e.ErrorNotice.IsVisible,"Capture F8");
        ClickBackground(e.ShortcutRow);
        Assert(!e.Shortcut.IsFocused && w.Drawer.IsKeyboardFocused && e.ClearKey.IsVisible,
            "Clicking outside a shortcut field ends recording without clearing the chord");
        Press(e.ClearKey);
        Assert(!e.ClearKey.IsVisible && e.Shortcut.IsKeyboardFocused,"Clear assignment");
        e.Level.Value=0;
        Press(e.ListenButton);
        await Settle(530);
        Capture(w,"editor-preview");
        if(w.StopButton.IsEnabled) {
            Assert(e.ListenLabel.Text=="Stop","Editor playback label");
            Press(e.ListenButton);
            Assert(!w.StopButton.IsEnabled && e.ListenLabel.Text=="Preview","Editor preview stopped");
        }
        Report("PASS Editor preview controls, error correction and key field");
    }
    static async Task MenuChecks(MainWindow w)
    {
        Press(FindAction(w.Rows,"Clip menu"));
        await Settle();
        Assert(w.MenuLayer.IsVisible,"Small menu");
        KeyDown(w.Flyout,Key.Down);
        Assert(w.EditAction.IsKeyboardFocused,"Menu arrow navigation");
        Capture(w,"menu-key");
        Press(FindAction(w.Flyout,"Remove"));
        await Settle();
        Capture(w,"remove");
        Assert(w.ConfirmTitle.Text.EndsWith("?") && w.ConfirmName.Text.Length>100 && w.CancelAction.IsKeyboardFocused,"Long removal name and safe cancel");
        KeyDown(w.CancelAction,Key.Escape);
        Assert(!w.ConfirmLayer.IsVisible && w.Rows.Items.Count==3,"Cancelled deletion");
        Press(w.SendButton);
        await Settle();
        Assert(w.Toast.IsVisible && !w.StopButton.IsEnabled,"Sending while off is guarded");
        Capture(w,"send-warning");
        Report("PASS Context menu arrows, long name, cancel removes nothing, offline send guarded");
    }
    static async Task EmptyChecks(string root)
    {
        var scratch=Path.Combine(root,"EmptyCheck");
        using (var empty=new Library(scratch))foreach(var c in empty.Load())empty.Remove(c);
        var w=new MainWindow(scratch,true){ShowInTaskbar=false,ShowActivated=false,Left=-12000,Top=-12000,WindowStartupLocation=WindowStartupLocation.Manual};
        w.Show();
        await Settle();
        Capture(w,"empty");
        Assert(w.LibraryIllustration.IsVisible && !w.Display.IsVisible && !w.SendButton.IsEnabled,"Empty collection");
        w.Close();
        Report("PASS Empty library");
    }
}
