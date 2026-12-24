using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MaysaPad;

internal readonly record struct TourPage(string Title, string Text, string? Action = null,
    string? Shortcut = null, bool ShowCable = false);

public partial class MainWindow
{
    readonly string tourMarker;
    SettingsWindow? tourDevices;
    EditWindow? tourEdit;
    AudioSnapshot? tourSnapshot;
    int tourSession;
    Task<AudioSnapshot>? deviceRead;
    long lastQuery;
    Task<AudioSnapshot> ScanDevices(bool fresh=false)
    {
        if (deviceRead == null || deviceRead.IsCompleted && (fresh || Environment.TickCount64-lastQuery>4000))
        {
            lastQuery=Environment.TickCount64;
            deviceRead=Task.Run(AudioSnapshot.Read);
        }
        return deviceRead;
    }
    SettingsWindow? parkedSettings;
    Clip? tourSample, beforeTourSelection, beforeTourWave;
    string? deferredNotice;
    Key? tourKey;
    long tourExitedAt;
    bool beforeFavorites;
    IInputElement? beforeTourFocus;
    bool Touring => Guide?.Visibility == Visibility.Visible;

    // A held Enter must not press the setting's replay button after the tour
    // has closed. A fresh press is valid even if Windows missed the release.
    internal bool HeldTourKey(Key key,bool repeat)
    {
        if (tourKey==key && repeat) return true;
        tourKey=null;
        return false;
    }

    // Only the user-facing launch path arms the tour. Diagnostics, tests and
    // secondary-instance activation do not consume someone's first visit.
    internal void OfferTour()
    {
        if (!File.Exists(tourMarker)) Loaded += Welcome;
        void Welcome(object sender, RoutedEventArgs e)
        {
            Loaded -= Welcome;
            if (!File.Exists(tourMarker)) StartTour();
        }
    }

    internal void StartTour(SettingsWindow? fromSettings = null)
    {
        if (busy && fromSettings!=null) { Notify(Strings.Get("TourAfterImport")); return; }
        if (Touring || closed || !IsLoaded || busy || askingToClose || DragTarget.IsVisible ||
            (fromSettings == null ? Overlay : Drawer.Child != fromSettings || !DrawerLayer.IsHitTestVisible)) return;
        parkedSettings = fromSettings;
        beforeTourFocus = Keyboard.FocusedElement;
        beforeTourSelection = selectionAnchor;
        beforeTourWave = lastVisible;
        beforeFavorites = fav;
        if (audio.Playing) StopClips();
        if (fromSettings==null && Toast.IsVisible) deferredNotice=Info.Text;
        ClearToast();
        HideProbe();
        if (fromSettings != null)
        {
            fromSettings.CloseDeviceMenu();
            // Keep the actual editable sheet alive, including unsaved changes.
            DrawerLayer.Visibility = Visibility.Collapsed;
        }
        Guide.Visibility = Visibility.Visible;
        Surface.IsHitTestVisible = false;
        KeyboardNavigation.SetTabNavigation(Surface, KeyboardNavigationMode.None);
        UpdateOverlay();
        tourSnapshot=fromSettings?.Devices;
        ++tourSession;
        if (tourSnapshot==null) ReadTourDevices(tourSession);
        Guide.Begin(this);
    }

    async void ReadTourDevices(int session)
    {
        var snapshot=await ScanDevices();
        if (closed || !Touring || session!=tourSession) return;
        tourSnapshot=snapshot;
        if (!Guide.Busy) WarmTourPage(Guide.Step);
    }

    SettingsWindow TourSettings() => tourDevices ??= new SettingsWindow(settings.Copy(),
        tourPreview:true,snapshot:tourSnapshot,pending:tourSnapshot==null);

    // Resolve styles, templates and scroll geometry while the page is still.
    internal void WarmTourPage(int step)
    {
        int session=tourSession;
        Dispatcher.BeginInvoke(() =>
        {
            if (session!=tourSession || !Touring || closed || Guide.Busy || Guide.Step!=step) return;
            if (tourDevices?.Scanning==true && tourSnapshot!=null)
            {
                tourDevices.UseDevices(tourSnapshot);
                if (step is 2 or 3) Guide.DevicesReady();
            }
            if (step is 0 or 1 or 4 || (step is 6 or 7 or 8 or 10 && selected!=null))
            {
                UserControl sheet = step<=4 ? TourSettings() :
                    (tourEdit ??= new EditWindow(selected!.Copy(),tourPreview:true));
                if (TourDrawer.Child==sheet && TourDrawer.Visibility==Visibility.Hidden) return;
                TourDrawer.Visibility=Visibility.Hidden;
                TourDrawer.Child=sheet;
                if (sheet is EditWindow editor) editor.EditScroll.ScrollToEnd();
            }
        }, DispatcherPriority.ApplicationIdle);
    }

    internal void EndTour()
    {
        if (closed) return;
        ++tourSession;
        tourSnapshot=null;
        HideProbe();
        TourDrawer.Visibility = Visibility.Collapsed;
        TourDrawer.Child = null;
        tourDevices = null;
        tourEdit = null;
        if (tourSample != null)
        {
            tourSample = null;
            selectionAnchor = beforeTourSelection;
            lastVisible = beforeTourWave;
            fav = beforeFavorites;
            RefreshRows();
            SetTabs();
        }
        if (parkedSettings != null) DrawerLayer.Visibility = Visibility.Visible;
        Guide.Visibility = Visibility.Collapsed;
        tourExitedAt=Environment.TickCount64;
        Surface.IsHitTestVisible = true;
        KeyboardNavigation.SetTabNavigation(Surface, KeyboardNavigationMode.Continue);
        UpdateOverlay();
        if (parkedSettings != null) parkedSettings.ReplayTour.Focus();
        else if (beforeTourFocus is UIElement {IsVisible:true, IsEnabled:true} focus) focus.Focus();
        else if (selected != null) Rows.Focus();
        else AddButton.Focus();
        beforeTourFocus = null;
        beforeTourSelection = beforeTourWave = null;
        if (deferredNotice is string notice) {deferredNotice=null; Notify(notice,true);}
        parkedSettings = null;
        try
        {
            if (!File.Exists(tourMarker)) File.WriteAllText(tourMarker, "1");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify(Strings.Get("TourPreferenceFailed"), true);
        }
    }

    internal void TourProbe(double? fraction)
    {
        if (fraction==null) {HideProbe();return;}
        if (Touring && selected!=null && Scope.PlotHeight>0 && double.IsFinite(fraction.Value))
            DrawProbe(fraction.Value,selected);
    }

    void ShowExample()
    {
        // Don't add the illustration to clips, the database, or the key map.
        if (selected != null) return;
        tourSample = new Clip {Name=Strings.Get("SampleClip"), WavePath=WaveView.TourIllustration, Seconds=2.4};
        fav = false;
        SetTabs();
        loading = true;
        Rows.ItemsSource = new[] {tourSample};
        Rows.SelectedItem = tourSample;
        loading = false;
        EmptyState.Visibility = Visibility.Collapsed;
        Display.Visibility = Transport.Visibility = Rows.Visibility = Visibility.Visible;
        Fit();
        Present(tourSample);
    }

    internal TourPage PrepareTourPage(int step)
    {
        if (step >= 5 && selected == null) ShowExample();
        if (step is 2 or 3)
        {
            var panel=TourSettings();
            // Buffered presses can skip an idle slot between two sheets.
            if (panel.Scanning && tourSnapshot!=null) panel.UseDevices(tourSnapshot);
        }
        if (step == 9) tourEdit ??= new EditWindow(selected!.Copy(), tourPreview:true);
        bool direct = settings.DirectMode;
        bool missing = tourDevices?.CableMissing == true;
        bool ready = tourDevices?.CableReady == true;
        bool standard = tourDevices?.StandardCable == true;
        bool setup = settings.MicId == null || settings.CableId == null;
        return step switch {
            0 => new(Strings.Get("TourWelcome"), Strings.Get("TourWelcomeBody")),
            1 when direct => new(Strings.Get("TourDirectTitle"), Strings.Get("TourDirectBody")),
            1 when settings.AutomaticAudio => new(Strings.Get("TourMixTitle"), Strings.Get("TourMixAuto")),
            1 when setup => new(Strings.Get("TourMixTitle"), Strings.Get("TourMixFirst")),
            1 => new(Strings.Get("TourMixTitle"), Strings.Get("TourMixManual")),
            2 when direct => new(Strings.Get("TourPickMic"), Strings.Get("TourDirectDevices")),
            2 when missing => new(Strings.Get("TourPickDevices"), Strings.Get("TourNoCable")),
            2 when settings.AutomaticAudio => new(Strings.Get("TourDevices"), Strings.Get("TourAutoDevices")),
            2 => new(Strings.Get("TourPickDevices"), Strings.Get("TourChooseDevices") +
                (standard || !ready ? Strings.Get("TourSaveInput") : Strings.Get("TourOtherInput"))),
            3 when direct => new(Strings.Get("TourGameMic"), Strings.Get("TourDirectGame")),
            3 when missing => new(Strings.Get("TourInstallCable"), Strings.Get("TourInstallBody")),
            3 when tourDevices?.Scanning==true => new(Strings.Get("TourWhichMic"), Strings.Get("TourScanning")),
            3 when !ready => new(Strings.Get("TourCheckOutput"), Strings.Get("TourFixOutput")),
            3 when !standard => new(Strings.Get("TourWhichMic"), Strings.Get("TourOtherOutput")),
            3 when settings.AutomaticAudio => new(Strings.Get("TourWhichMic"), Strings.Get("TourGameAuto"), ShowCable:true),
            3 => new(Strings.Get("TourWhichMic"), Strings.Get("TourGameManual"), ShowCable:true),
            4 => new(Strings.Get("TourImport"), Strings.Get("TourImportBody")),
            5 => new(Strings.Get("TourLibrary"), Strings.Get("TourLibraryBody")),
            6 => new(Strings.Get("TourPreview"), Strings.Get("TourPreviewBody")),
            7 when direct => new(Strings.Get("TourSend"), Strings.Get("TourSendDirect")),
            7 => new(Strings.Get("TourSend"), Strings.Get("TourSendBody"),
                Strings.Get("StopClip"), settings.StopKey),
            8 when direct => new(Strings.Get("LockClips"), Strings.Get("TourLockBody"), StopAction,settings.PanicKey),
            8 when settings.AutomaticAudio => new(Strings.Get("Mute"), Strings.Get("TourMuteAuto"), StopAction,settings.PanicKey),
            8 => new(Strings.Get("TourMute"), Strings.Get("TourMuteManual"), StopAction,settings.PanicKey),
            9 => new(Strings.Get("TourHotkey"), Strings.Get("TourHotkeyBody")+
                (direct ? Strings.Get("TourHotkeyDirect") : Strings.Get("TourHotkeyActive"))),
            10 when !settings.MinimizeToTray => new(Strings.Get("TourQuit"), Strings.Get("TourQuitBody")),
            10 when direct => new(Strings.Get("TourTray"), Strings.Get("TourTrayBody")),
            10 => new(Strings.Get("TourBackground"), Strings.Get("TourBackgroundBody")),
            _ => throw new ArgumentOutOfRangeException(nameof(step))
        };
    }

    internal void SetTourPanel(int step)
    {
        TourSlide.X = 0;
        UserControl? sheet = step switch { 2 or 3 => tourDevices, 9 => tourEdit, _ => null };
        if (sheet==null) { TourDrawer.Visibility=Visibility.Hidden; return; }
        bool prepared=TourDrawer.Child==sheet && sheet.IsArrangeValid && sheet.ActualWidth>0;
        if (TourDrawer.Child!=sheet) TourDrawer.Child=sheet;
        TourDrawer.Visibility=Visibility.Visible;
        if (!prepared)
        {
            if (step == 9) tourEdit!.EditScroll.ScrollToEnd();
            Surface.UpdateLayout();
        }
    }

    // Briefly visit the button that opens a sheet. Only a realized, visible
    // row is eligible. Never scroll a user's library to manufacture a target.
    internal Rect TourEntry(int step)
    {
        FrameworkElement? item=null;
        if (step==2) item=PrefsButton;
        if (step==9 && selected!=null &&
            Rows.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem row &&
            FindChild<Button>(row,"ClipMenu") is Button menu)
        {
            var inside=menu.TransformToAncestor(Rows).TransformBounds(new Rect(menu.RenderSize));
            if (new Rect(Rows.RenderSize).Contains(inside)) item=menu;
        }
        if (item==null || !item.IsVisible || item.ActualWidth<20) return Rect.Empty;
        return Rect.Inflate(item.TransformToAncestor(Surface).TransformBounds(new Rect(item.RenderSize)),4,4);
    }

    internal Rect TourTarget(int step)
    {
        if (step == 0) return Rect.Empty;
        Rect Area(params FrameworkElement[] items)
        {
            Rect result = Rect.Empty;
            foreach (var item in items)
            {
                Rect r = item.TransformToAncestor(Surface).TransformBounds(new Rect(item.RenderSize));
                if (TourDrawer.IsAncestorOf(item)) r.Offset(-TourSlide.X, 0);
                result.Union(r);
            }
            return result;
        }
        Rect deviceArea(SettingsWindow p)
        {
            var bounds = step == 2 ? Area(p.MicLabel,p.Mic,p.MonitorDevice,p.MonitorDeviceLabel)
                : settings.DirectMode ? Area(p.RouteBar, p.Mic, p.DirectInfo) : Area(p.CableRow,p.CableInfo);
            return Rect.Intersect(bounds, Area(p.BodyScroll));
        }
        Rect area = step switch {
            1 => Area(Power),
            2 or 3 => deviceArea(tourDevices!),
            4 => Area(AddButton),
            5 => Area(TabGroup, SearchBox, AddButton),
            6 => Area(Scope, PreviewButton, GainValue),
            7 => Area(SendButton, StopButton),
            8 => settings.DirectMode ? Area(Power) : Area(Mute),
            9 => Rect.Intersect(Area(tourEdit!.ShortcutRow, tourEdit.Shortcut), Area(tourEdit.EditScroll)),
            10 => Area(WindowClose),
            _ => Rect.Empty
        };
        if (step == 5)
            area.Height = Math.Max(area.Height, Area(Rows).Top + Math.Min(54,Rows.ActualHeight) - area.Y);
        if (!area.IsEmpty) area.Inflate(step == 10 ? 3 : 5, step == 1 || step == 8 ? 4 : 5);
        return Rect.Intersect(area, Rect.Inflate(new Rect(Surface.RenderSize),-5,-5));
    }
}
