using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MaysaPad;

public partial class SettingsWindow : UserControl
{
    private readonly Settings _settings;
    private bool _compact, _guideCable, _showCableLink, _scanning;
    private readonly ShortcutField _stop;
    private readonly ShortcutField _panic;
    public event Action? Accepted;
    public event Action? Cancelled;
    internal event Action? ReplayRequested;
    internal bool CableMissing => _showCableLink;
    internal bool CableReady => _guideCable && Cable.SelectedItem is Choice { IsDisconnected:false };
    internal bool StandardCable => Cable.SelectedItem is Choice c &&
        c.Label.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase);

    internal AudioSnapshot? Devices { get; private set; }
    internal bool Scanning => _scanning;
    internal SettingsWindow(Settings copy, bool tourPreview=false, AudioSnapshot? snapshot=null, bool pending=false)
    {
        InitializeComponent();
        _settings = copy;
        LanguageChoice.SelectedValue = copy.Language == "tr" ? "tr" : "en";
        Gain.Value = Math.Round(copy.MicGain * 100);
        LocalMonitor.IsChecked = copy.Monitor;
        Tray.IsChecked = copy.MinimizeToTray;
        AutoAudio.IsChecked = copy.AutomaticAudio;
        AutoAudio.Click += (_,_) => GuideCable();
        _stop = new ShortcutField(StopShortcut, StopClear, copy.StopKey, ShowError);
        _panic = new ShortcutField(PanicShortcut, PanicClear, copy.PanicKey, ShowError);
        Cable.SelectionChanged += (_, _) => GuideCable();
        DirectChoice.IsChecked = copy.DirectMode;
        CableChoice.IsChecked = !copy.DirectMode;
        CableChoice.Checked += (_, _) => RouteChanged();
        DirectChoice.Checked += (_, _) => RouteChanged();
        Mic.SelectionChanged += (_, _) => { if (!_scanning && IsDirect) RouteChanged(); };
        if (pending)
        {
            _scanning = true;
            Populate(Mic, [], null, Strings.Get("FindingMic"));
            Populate(Cable, [], null, Strings.Get("FindingCable"));
            Populate(MonitorDevice, [], null, Strings.Get("FindingPlayback"));
            CableInfo.Text = Strings.Get("ReadingDevices");
            UpdateRoute();
        }
        else UseDevices(snapshot ?? AudioSnapshot.Read());
        SizeChanged += (_, _) => FitSettings();
        Loaded += (_, _) =>
        {
            MoveIndicator(false);
            if (!tourPreview) (AudioTab.IsChecked == true ? AudioTab : KeyTab).Focus();
        };
        if (!tourPreview) ReplayTour.Click+=(_,_)=>ReplayRequested?.Invoke();
    }

    public void ShowError(string text)
    {
        ErrorNotice.Text = text;
        ErrorNotice.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private sealed record Choice(string? Id, string Label, bool IsDisconnected = false)
    {
        public override string ToString() => Label;
    }
    private static string? SelectedId(ComboBox box) => (box.SelectedItem as Choice)?.Id;
    private bool IsDirect => DirectChoice.IsChecked == true;

    private void RouteChanged()
    {
        ShowError("");
        UpdateRoute();
    }

    private string? DirectIssue()
    {
        if (Mic.SelectedItem is not Choice { Id: not null, IsDisconnected: false } selected)
            return Strings.Get("SelectConnectedMic");
        try { return AudioEngine.DirectIssue(selected.Id); }
        catch { return Strings.Get("MicCheckFailed"); }
    }

    private void UpdateRoute()
    {
        bool direct = IsDirect;
        GainRow.Visibility = CableRow.Visibility = CableInfo.Visibility = direct ? Visibility.Collapsed : Visibility.Visible;
        CableLink.Visibility = !direct && _showCableLink ? Visibility.Visible : Visibility.Collapsed;
        DirectInfo.Visibility = direct ? Visibility.Visible : Visibility.Collapsed;
        PanicLabel.Text = direct ? Strings.Get("LockClips") : Strings.Get("StopMix");
        System.Windows.Automation.AutomationProperties.SetName(PanicShortcut, PanicLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(PanicClear, direct
            ? Strings.Get("RemoveLockKey") : Strings.Get("RemoveStopMixKey"));
        var issue = direct ? DirectIssue() : null;
        SaveButton.IsEnabled = issue == null && !_scanning;
        SaveButton.ToolTip = issue;
        RouteReminder.Visibility = issue == null ? Visibility.Collapsed : Visibility.Visible;
        DirectStatus.Foreground = issue == null ? (Brush)FindResource("Sub") : new SolidColorBrush(Color.FromRgb(0xFF, 0xB1, 0x8A));
        DirectStatus.Text = issue ?? Strings.Get("SelectMicInGame");
        DirectKeys.Visibility = issue == null ? Visibility.Visible : Visibility.Collapsed;
        DirectKeys.Text = string.IsNullOrWhiteSpace(_panic.Value)
            ? Strings.Get("NoMuteOnLock")
            : Strings.Format("LockKeyHint", _panic.Value);
    }

    private static void Populate(ComboBox box, IEnumerable<AudioDevice> devices, string? saved, string empty)
    {
        var choices = devices.Select(d => new Choice(d.Id, d.Name)).ToList();
        var selected = choices.Find(d => d.Id == saved);
        if (selected == null && !string.IsNullOrEmpty(saved))
        {
            // Do not replace an unplugged input with an unrelated device.
            selected = new Choice(saved, Strings.Get("Disconnected"), true);
            choices.Insert(0, selected);
        }
        if (choices.Count == 0) choices.Add(new Choice(null, empty));
        box.ItemsSource = choices;
        box.SelectedItem = selected ?? choices[0];
        box.IsEnabled = choices[0].Id != null;
    }

    internal void UseDevices(AudioSnapshot snapshot)
    {
        Devices = snapshot;
        var defaults = _settings.Copy();
        snapshot.Fill(defaults);
        BindDevices(snapshot.Inputs, snapshot.Outputs, snapshot.Failed,
            defaults.MicId, defaults.CableId, defaults.MonitorId);
    }

    private void BindDevices(List<AudioDevice> inputs, List<AudioDevice> outputs, bool failed,
        string? mic, string? cable, string? monitor)
    {
        var cables = outputs.Where(d => d.IsCable)
            .OrderByDescending(d => d.Name.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase))
            .ThenBy(d => d.Name.Contains("16ch", StringComparison.OrdinalIgnoreCase)).ToList();
        _scanning = true;
        Populate(Mic, inputs.Where(d => !d.IsCable).OrderByDescending(d => d.IsDefault), mic, Strings.Get("MicMissing"));
        Populate(Cable, cables, cable, Strings.Get("CableMissing"));
        Populate(MonitorDevice, outputs.Where(d => !d.IsCable).OrderByDescending(d => d.IsDefault), monitor, Strings.Get("PlaybackMissing"));

        bool installed = inputs.Any(d => d.IsCable) && cables.Count > 0;
        bool unsafeDefault = cables.Any(d => d.IsDefault);
        _guideCable = installed && !failed && !unsafeDefault;
        _scanning = false;
        _showCableLink = !installed && !failed;
        UpdateRoute();
        if (_guideCable)
        {
            GuideCable();
            return;
        }
        CableInfo.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB1, 0x8A));
        CableInfo.Text = failed
            ? Strings.Get("DeviceReadFailed")
            : !installed
                ? Strings.Get("CableInstallHint")
                : Strings.Get("DesktopAudioRisk");
    }

    private void GuideCable()
    {
        if (!_guideCable) return;
        bool missing = Cable.SelectedItem is Choice { IsDisconnected: true };
        CableInfo.Foreground = missing ? new SolidColorBrush(Color.FromRgb(0xFF, 0xB1, 0x8A)) : (Brush)FindResource("Sub");
        if (missing) CableInfo.Text = Strings.Get("ChooseConnectedCable");
        else if (Cable.SelectedItem is Choice c && c.Label.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase))
            CableInfo.Text = AutoAudio.IsChecked == true
                ? Strings.Get("KeepGameDefault")
                : Strings.Get("ChooseCableEnds");
        else CableInfo.Text = Strings.Get("ChooseOtherOutput");
    }

    // Keep each device beside its label when the taller, stacked layout would scroll.
    private void FitSettings()
    {
        bool small = ActualHeight < 540;
        if (_compact == small) return;
        _compact = small;
        // Leave room for the full English "Virtual output" caption, including
        // fractional DPI rounding and a visible gap before the dropdown.
        const double compactWidth = 98;
        foreach (var label in new[] { MicLabel, CableLabel, MonitorDeviceLabel })
        {
            DockPanel.SetDock(label, small ? Dock.Left : Dock.Top);
            label.Width = small ? compactWidth : double.NaN;
            label.Margin = new Thickness(0, 0, 0, small ? 0 : 6);
        }
        foreach (var box in new[] { LanguageChoice, Mic, Cable, MonitorDevice }) box.MinHeight = small ? 34 : 36;
        MonitorDeviceLabel.Text = small ? Strings.Get("Playback") : Strings.Get("Headphones");
        AudioPage.Margin = small ? new Thickness(0, 4, 0, 0) : new Thickness(0, 10, 0, 3);
        RouteBar.Height = small ? 32 : 36;
        RouteBar.Margin = new Thickness(0, 0, 0, small ? 5 : 10);
        GainRow.Margin = new Thickness(0, small ? 0 : 4, 0, 0);
        GainLabel.Width = small ? compactWidth - GainLabel.Margin.Right : double.NaN;
        foreach (var box in new[] { Mic, Cable, MonitorDevice })
        {
            if (small) box.Padding = new Thickness(10, 6, 30, 6);
            else box.ClearValue(PaddingProperty);
        }
        CableRow.Margin = new Thickness(0, small ? 3 : 8, 0, 0);
        CableInfo.Margin = new Thickness(0, small ? 2 : 4, 0, 0);
        CableDivide.Margin = new Thickness(0, small ? 4 : 8, 0, small ? 4 : 8);
        LocalMonitor.Margin = new Thickness(0, small ? 3 : 6, 0, 0);
        foreach (Button link in SystemLinks.Children)
        {
            link.MinHeight = small ? 24 : 28;
            link.Padding = new Thickness(5, small ? 3 : 6, 5, small ? 3 : 6);
        }
        KeysPage.Margin = small ? new Thickness(0, 9, 0, 6) : new Thickness(0, 18, 0, 8);
        PanicLabel.Margin = small ? new Thickness(0, 13, 0, 6) : new Thickness(0, 19, 0, 7);
        KeysDivide.Margin = small ? new Thickness(0, 8, 0, 13) : new Thickness(0, 12, 0, 18);
    }

    private void PlaceIndicator(object sender, SizeChangedEventArgs e) => MoveIndicator(false);

    private void MoveIndicator(bool animate)
    {
        var tab = AudioTab.IsChecked == true ? AudioTab : KeyTab;
        if (tab.ActualWidth <= 0) return;
        double x = tab.TranslatePoint(new Point(0, 0), TabStrip).X;
        double start = IndicatorOffset.X;
        double width = Indicator.ActualWidth;
        IndicatorOffset.BeginAnimation(TranslateTransform.XProperty, null);
        Indicator.BeginAnimation(WidthProperty, null);
        IndicatorOffset.X = x;
        Indicator.Width = tab.ActualWidth;
        if (!animate || !SystemParameters.ClientAreaAnimation || width < 1) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(175));
        IndicatorOffset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(start, x, duration)
            { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        Indicator.BeginAnimation(WidthProperty, new DoubleAnimation(width, tab.ActualWidth, duration)
            { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    internal bool CloseDeviceMenu()
    {
        foreach (var box in new[] { LanguageChoice, Mic, Cable, MonitorDevice })
        {
            if (!box.IsDropDownOpen) continue;
            box.IsDropDownOpen = false;
            box.Focus();
            return true;
        }
        return false;
    }

    private void ChangeTab(object sender, RoutedEventArgs e)
    {
        if (AudioPage == null || KeysPage == null) return;
        bool audio = ReferenceEquals(sender, AudioTab);
        var active = audio ? AudioPage : KeysPage;
        var hidden = audio ? KeysPage : AudioPage;
        hidden.Visibility = Visibility.Collapsed;
        active.Visibility = Visibility.Visible;
        RefreshButton.Visibility = AudioPage.Visibility;
        if (audio && IsDirect) UpdateRoute();
        MoveIndicator(true);
        if (TabStrip.IsKeyboardFocusWithin) (audio ? AudioTab : KeyTab).Focus();
        BodyScroll.ScrollToTop();
        if (SystemParameters.ClientAreaAnimation)
        {
            var duration = new Duration(TimeSpan.FromMilliseconds(145));
            var motion = new TranslateTransform();
            active.RenderTransform = motion;
            motion.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(audio ? -8 : 8, 0, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
            active.BeginAnimation(OpacityProperty, new DoubleAnimation(.4, 1, duration) { FillBehavior = FillBehavior.Stop });
        }
    }

    private async void RefreshDevices(object sender, RoutedEventArgs e)
    {
        if (_scanning) return;
        ShowError("");
        _scanning = true;
        SaveButton.IsEnabled = false;
        var scan = Task.Run(AudioSnapshot.Read);
        Spin();
        var devices = await scan;
        Devices = devices;
        BindDevices(devices.Inputs, devices.Outputs, devices.Failed, SelectedId(Mic), SelectedId(Cable), SelectedId(MonitorDevice));
    }

    void Spin()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        RefreshSpin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(415))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    private void OpenLink(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string target }) return;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception) { ShowError(Strings.Get("OpenLinkFailed") + target); }
    }

    private void Cancel(object sender, RoutedEventArgs e) => Cancelled?.Invoke();

    private void Save(object sender, RoutedEventArgs e)
    {
        if (_scanning) return;
        // A microphone can disappear between opening the sheet and pressing Save.
        if (IsDirect)
        {
            UpdateRoute();
            if (!SaveButton.IsEnabled) { AudioTab.IsChecked = true; return; }
        }
        if (_stop.Value.Length > 0 && _stop.Value == _panic.Value)
        {
            KeyTab.IsChecked = true;
            ShowError(IsDirect ? Strings.Get("SeparateStopLock") : Strings.Get("SeparateStopMix"));
            PanicShortcut.Focus();
            return;
        }
        _settings.Language = LanguageChoice.SelectedValue as string == "tr" ? "tr" : "en";
        _settings.DirectMode = IsDirect;
        _settings.MicId = SelectedId(Mic);
        if (!IsDirect) _settings.CableId = SelectedId(Cable);
        _settings.MonitorId = SelectedId(MonitorDevice);
        if (!IsDirect) _settings.MicGain = (float)(Gain.Value / 100);
        _settings.Monitor = LocalMonitor.IsChecked == true;
        _settings.AutomaticAudio = AutoAudio.IsChecked == true;
        _settings.MinimizeToTray = Tray.IsChecked == true;
        _settings.StopKey = _stop.Value;
        _settings.PanicKey = _panic.Value;
        Accepted?.Invoke();
    }
}
