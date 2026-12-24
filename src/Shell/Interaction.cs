using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace MaysaPad;
public partial class MainWindow
{
    Clip? menuClip;
    Action? confirmed;
    bool Overlay=> Touring || askingToClose || RawLayer.Visibility==Visibility.Visible || DrawerLayer.Visibility==Visibility.Visible ||
        MenuLayer.Visibility==Visibility.Visible || ConfirmLayer.Visibility==Visibility.Visible;
    IInputElement? lastFocus;
    int sheetVersion;
    static bool Motion=>SystemParameters.ClientAreaAnimation;

    static void Animate(Animatable target,DependencyProperty property,double from,double to,int ms)
    {
        if(!Motion || from==to)return;
        target.BeginAnimation(property,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){
            FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
    }
    static void Fade(UIElement target,double from,double to,int ms,Action? finished=null)
    {
        target.BeginAnimation(OpacityProperty,null);
        if(!Motion){finished?.Invoke();return;}
        var a=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){FillBehavior=FillBehavior.Stop};
        if(finished!=null)a.Completed+=(_,_)=>finished();
        target.BeginAnimation(OpacityProperty,a);
    }
    static void Rise(UIElement target,double offset,int ms)
    {
        if(!Motion)return;
        var move=new TranslateTransform();target.RenderTransform=move;
        Animate(move,TranslateTransform.YProperty,offset,0,ms);
        Fade(target,.38,1,ms);
    }
    static void Pulse(UIElement target)
    {
        if(!Motion)return;
        target.RenderTransformOrigin=new Point(.5,.5);
        var scale=new ScaleTransform();target.RenderTransform=scale;
        Animate(scale,ScaleTransform.ScaleXProperty,.955,1,150);
        Animate(scale,ScaleTransform.ScaleYProperty,.95,1,150);
    }
    void UpdateOverlay()
    {
        if(Overlay)HideProbe();
        Deck.IsHitTestVisible=!Overlay;
        KeyboardNavigation.SetTabNavigation(Deck,Overlay?KeyboardNavigationMode.None:KeyboardNavigationMode.Continue);
        PrefsButton.IsEnabled=Touring || !Overlay;
        RefreshStatus();BindReport();
    }
    void FocusBack()
    {
        if(lastFocus is UIElement {IsVisible:true,IsEnabled:true} el)el.Focus();
        else Rows.Focus();
        lastFocus=null;
    }
    void OpenMenu(Clip c,Point pt,FrameworkElement? anchor=null)
    {
        if(Overlay)return;
        lastFocus=Keyboard.FocusedElement;
        ClearToast();
        menuClip=c;
        if(Rows.ItemContainerGenerator.ContainerFromItem(c) is ListBoxItem item)item.Tag="Menu";
        MenuTitle.Text=c.Name;
        StarText.Text=c.Favorite?Strings.Get("RemoveFavorite"):Strings.Get("MenuFavorite");
        MenuTitle.ToolTip=c.Name;
        MenuLayer.Visibility=Visibility.Visible;
        Flyout.Measure(new Size(double.PositiveInfinity,450));
        double w=Flyout.DesiredSize.Width,h=Flyout.DesiredSize.Height;
        bool left=pt.X+w>Deck.ActualWidth-10, up=pt.Y+h>Deck.ActualHeight-12;
        double x=left?pt.X-w:pt.X,y=up?pt.Y-h:pt.Y;
        // The ellipsis owns a whole target. Open clear of its row. A right click
        // elsewhere on the row still opens at the actual pointer.
        if(anchor!=null) {
            var bounds=anchor.TransformToAncestor(Deck).TransformBounds(new Rect(anchor.RenderSize));
            x=bounds.Right-w+(anchor is Button ? 7:0);
            left=true;
            up=bounds.Bottom+h+20>Deck.ActualHeight;
            double gap=anchor is Button ? 13:5;
            y=up?bounds.Top-h-gap:bounds.Bottom+gap;
        }
        Canvas.SetLeft(Flyout,Math.Clamp(Math.Round(x),10,Math.Max(10,Deck.ActualWidth-w-10)));
        Canvas.SetTop(Flyout,Math.Clamp(Math.Round(y),8,Math.Max(8,Deck.ActualHeight-h-8)));
        Flyout.RenderTransformOrigin=new(left?1:0,up?1:0);
        var zoom=new ScaleTransform();Flyout.RenderTransform=zoom;
        Animate(zoom,ScaleTransform.ScaleXProperty,.94,1,165);
        Animate(zoom,ScaleTransform.ScaleYProperty,.94,1,165);
        Fade(Flyout,.1,1,122);
        int idx=0;
        foreach(Button button in MenuItems.Children.OfType<Button>())Rise(button,up?4:-4,125+14*idx++);
        UpdateOverlay();
        Flyout.Focus();
    }
    void CloseMenu(bool focus=true)
    {
        if(MenuLayer.Visibility!=Visibility.Visible)return;
        if(menuClip!=null && Rows.ItemContainerGenerator.ContainerFromItem(menuClip) is ListBoxItem item)
            item.ClearValue(TagProperty);
        MenuLayer.Visibility=Visibility.Collapsed;menuClip=null;UpdateOverlay();
        if(focus)FocusBack();
    }
    void OutsideMenu(object s,MouseButtonEventArgs e)
    {
        if(!Flyout.IsMouseOver){CloseMenu();e.Handled=true;}
    }
    void RightRow(object s,MouseButtonEventArgs e){e.Handled=true;OpenMenu(Row(s),e.GetPosition(Deck));}
    void MenuClick(object s,RoutedEventArgs e)
    {
        var b=(Button)s;
        OpenMenu(Row(s),b.TranslatePoint(new Point(),Deck),b);
    }
    void MenuActionClick(object s,RoutedEventArgs e)
    {
        var c=menuClip;
        if(c==null)return;
        CloseMenu();
        switch(((Button)s).Tag)
        {
            case "edit":Edit(c,false);break;
            case "assign":Edit(c,true);break;
            case "fav":SetFavorite(c);break;
            case "remove":Ask(Strings.Get("RemoveClipTitle"),Strings.Get("RemoveClipHint"),Strings.Get("Remove"),()=>RemoveClip(c),c.Name);break;
        }
    }
    void RemoveClip(Clip c)
    {
        if(previewing==c||sending==c)StopClips();
        try{library.Remove(c);}catch{Notify(Strings.Get("RemoveClipFailed"),true);return;}
        dirty.Remove(c);clips.Remove(c);RefreshRows();BindReport();
    }
    void Ask(string title,string message,string verb,Action yes,string? clipName=null)
    {
        lastFocus=Keyboard.FocusedElement;
        ClearToast();
        ConfirmTitle.Text=title; ConfirmMessage.Text=message;
        ConfirmName.Text=clipName??"";
        ConfirmName.ToolTip=clipName;
        ConfirmName.Visibility=clipName!=null?Visibility.Visible:Visibility.Collapsed;
        ConfirmAction.Background=clipName!=null?Color("#FF8D77"):(Brush)FindResource("AccentOrange");
        ConfirmAction.Content=verb;
        confirmed=yes;
        ConfirmLayer.Visibility=Visibility.Visible;
        UpdateOverlay();Fade(ConfirmLayer,0,1,140);CancelAction.Focus();
    }
    void ConfirmClick(object s,RoutedEventArgs e)
    {
        var act=confirmed;confirmed=null;ConfirmLayer.Visibility=Visibility.Collapsed;
        UpdateOverlay();FocusBack();
        if(s==ConfirmAction)act?.Invoke();
    }
    void ShowSheet(UserControl content)
    {
        ClearToast();lastFocus=Keyboard.FocusedElement;
        sheetVersion++;
        Drawer.Child=content;
        DrawerLayer.Visibility=Visibility.Visible;
        DrawerLayer.IsHitTestVisible=true;
        var slide=new TranslateTransform();Drawer.RenderTransform=slide;
        Animate(slide,TranslateTransform.XProperty,74,0,230);
        Fade(DrawerLayer,0,1,160);
        UpdateOverlay();
    }
    void CloseSheet()
    {
        if(!DrawerLayer.IsHitTestVisible)return;
        int token=++sheetVersion;
        DrawerLayer.IsHitTestVisible=false;
        if(Drawer.Child is EditWindow)audio.StopPreview();
        var slide=new TranslateTransform(54,0);Drawer.RenderTransform=slide;
        Animate(slide,TranslateTransform.XProperty,0,54,150);
        Fade(DrawerLayer,DrawerLayer.Opacity,0,140,()=>{
            if(token!=sheetVersion||closed)return;
            Drawer.Child=null; DrawerLayer.Visibility=Visibility.Collapsed;
            UpdateOverlay();FocusBack();
        });
    }
    void DismissSheet(object sender,MouseButtonEventArgs e)=>CloseSheet();
    void AssignClick(object s,RoutedEventArgs e)=>Edit(Row(s),true);
    void Edit(Clip c,bool focusKey)
    {
        if(Overlay)return;
        Flush();var copy=c.Copy();
        var panel=new EditWindow(copy,focusKey);
        ConnectTextMenu(panel.ClipName);
        panel.Cancelled+=CloseSheet;
        panel.Preview+=vol=>Play(c,true,vol);
        panel.StopPreview+=()=>{audio.StopPreview();Tick();};
        panel.PreviewGain+=level=>{if(previewing==c)audio.SetLiveVolume(true,level);};
        panel.Accepted+=()=>{
            if(!DrawerLayer.IsHitTestVisible)return;
            var old=c.Hotkey;
            c.Hotkey=copy.Hotkey;
            if(old!=copy.Hotkey && Bind(true) is string error){c.Hotkey=old;BindReport();panel.ShowError(error);return;}
            try{library.Save(copy);}
            catch {c.Hotkey=old;BindReport();panel.ShowError(Strings.Get("SaveClipFailed"));return;}
            c.Name=copy.Name;c.Volume=copy.Volume;UpdateGain(c);
            RefreshRows(c);Warm();CloseSheet();
        };
        ShowSheet(panel);
    }
    void SettingsClick(object s,RoutedEventArgs e)
    {
        if(Overlay)return;
        if(!audio.Running || settings.DirectMode){Configure();return;}
        Ask(Strings.Get("AudioSettings"),Strings.Get("StopBeforeSettings"),Strings.Get("StopAndOpen"),()=>{Kill();Configure();});
    }
    void Configure()
    {
        CancelPreparation();
        var copy=settings.Copy();
        var scan=routing!=null?ScanDevices(fresh:true):null;
        var panel=new SettingsWindow(copy,pending:scan!=null);
        panel.Cancelled+=CloseSheet;
        panel.ReplayRequested+=()=>StartTour(panel);
        panel.Accepted+=()=>{
            if(!DrawerLayer.IsHitTestVisible)return;
            ApplySettings(copy,panel);
        };
        ShowSheet(panel);
        if(scan!=null) _=BindSheet(scan,panel);
    }
    async Task BindSheet(Task<AudioSnapshot> scan,SettingsWindow sheet)
    {
        var devices=await scan;
        if(!closed && Drawer.Child==sheet && sheet.Scanning) sheet.UseDevices(devices);
    }
    void OnKey(object sender,KeyEventArgs e)
    {
        if (HeldTourKey(e.Key,e.IsRepeat)) {e.Handled=true; return;}
        if(Touring){
            Guide.HandleKey(e);
            if (e.Handled && e.Key is Key.Space or Key.Enter or Key.Escape or Key.Left or Key.Right)
                tourKey=e.Key;
            return;
        }
        if(RawLayer.Visibility==Visibility.Visible)
        {
            if(e.Key==Key.Escape)
            {
                var open=new[]{RawCodec,RawRate,RawChannels}.FirstOrDefault(item=>item.IsDropDownOpen);
                if(open!=null)open.IsDropDownOpen=false;
                else rawChoice?.TrySetResult(null);
                e.Handled=true;
            }
            return;
        }
        if(e.Key==Key.Escape){
            e.Handled=true;
            if(ConfirmLayer.Visibility==Visibility.Visible)ConfirmClick(CancelAction,e);
            else if(Drawer.Child is SettingsWindow settingsPane && settingsPane.CloseDeviceMenu())return;
            else if(DrawerLayer.Visibility==Visibility.Visible)CloseSheet();
            else if(MenuLayer.Visibility==Visibility.Visible)CloseMenu();
            else if(Search.IsKeyboardFocusWithin){Search.Clear();FocusResult();}
            else {HideProbe();ClearToast();StopClips();}
            return;
        }
        if(MenuLayer.Visibility==Visibility.Visible){
            if(e.Key is Key.Home or Key.End){
                var choices=MenuItems.Children.OfType<Button>();
                (e.Key==Key.Home?choices.First():choices.Last()).Focus();e.Handled=true;
            }
            if(e.Key is Key.Up or Key.Down){
                var items=MenuItems.Children.OfType<Button>().ToList();
                int i=items.FindIndex(b=>b.IsKeyboardFocused);
                if(i<0 && e.Key==Key.Up)i=0;
                items[(i+(e.Key==Key.Up?-1:1)+items.Count)%items.Count].Focus();e.Handled=true;
            }
            if(e.Key==Key.F2 && menuClip is Clip item){CloseMenu();Edit(item,false);e.Handled=true;}
            return;
        }
        if(Overlay)return;
        if(e.Key==Key.F && e.ReadModifiers()==ModifierKeys.Control){Search.Focus();Search.SelectAll();e.Handled=true;return;}
        if(Search.IsKeyboardFocusWithin && e.Key is Key.Down or Key.Enter && e.ReadModifiers()==ModifierKeys.None){
            if(Rows.SelectedItem!=null)FocusResult();
            e.Handled=true;return;
        }
        if(Keyboard.FocusedElement is TextBox || selected==null)return;
        if(e.Key==Key.Space && e.ReadModifiers()==ModifierKeys.None &&
           (Keyboard.FocusedElement is ListBoxItem || Rows.IsKeyboardFocused)){
            if(!e.IsRepeat) {
                if(previewing==selected){audio.StopPreview();Tick();}
                else Play(selected,true);
            }
            e.Handled=true;
            return;
        }
        if(e.Key==Key.F2 && e.ReadModifiers()==ModifierKeys.None){Edit(selected,false);e.Handled=true;}
        if(e.Key==Key.Apps || (e.Key==Key.F10&&e.ReadModifiers()==ModifierKeys.Shift)){
            Rows.ScrollIntoView(selected);Rows.UpdateLayout();
            if(Rows.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem row)OpenMenu(selected,row.TranslatePoint(new Point(row.ActualWidth-40,28),Deck),row);
            e.Handled=true;
        }
    }
}
