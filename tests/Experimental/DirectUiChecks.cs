using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Text.Json;

namespace MaysaPad;

internal static partial class Verification
{
    // Only enumerate devices. Never open a capture session or send a sample.
    static async Task DirectUiChecks(string parent)
    {
        var folder = Directory.CreateDirectory(Path.Combine(parent, "Microphone selection")).FullName;
        var old = JsonSerializer.Deserialize<Settings>("""{"MicId":"test-device-missing","CableId":"test-cable-missing","MicGain":0.61,"Monitor":false}""")!;
        Assert(!old.DirectMode && !old.DirectLocked, "0.4 settings must keep cable routing");
        using (var db = new Library(folder)) db.Save(old);

        MainWindow Open() => new MainWindow(folder, true) {
            ShowInTaskbar = false, ShowActivated = false, Left = -14000, Top = -14000,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        var w = Open();
        try
        {
            w.Show();
            await Settle();
            Press(w.PrefsButton);
            await Settle(300);
            var panel = (SettingsWindow)w.Drawer.Child;
            Assert(panel.CableChoice.IsChecked == true && panel.Cable.IsVisible && panel.Gain.IsVisible &&
                panel.SaveButton.IsEnabled && !panel.DirectInfo.IsVisible, "Cable defaults");
            panel.DirectChoice.IsChecked = true;
            await Settle();
            Assert(!panel.Cable.IsVisible && !panel.Gain.IsVisible && !panel.CableLink.IsVisible &&
                panel.DirectStatus.IsVisible && !string.IsNullOrWhiteSpace(panel.DirectStatus.Text) &&
                !panel.SaveButton.IsEnabled, "Disconnected microphone cannot enable direct mode");
            Assert(panel.PanicLabel.Text == "Lock clips" &&
                AutomationProperties.GetName(panel.PanicShortcut) == panel.PanicLabel.Text, "Direct shortcut label");
            Press(panel.SaveButton);
            await Settle();
            Assert(w.Drawer.Child == panel && !panel.SaveButton.IsEnabled, "Save validates even when invoked from automation");
            Capture(w,"direct-missing-device-test");
            panel.KeyTab.IsChecked = true;
            await Settle();
            Assert(panel.RouteReminder.IsVisible && panel.PanicLabel.IsVisible && !panel.SaveButton.IsEnabled,
                "Disabled Save is explained even on the shortcut tab");
            panel.AudioTab.IsChecked = true;
            await Settle();
            var originalDpi = VisualTreeHelper.GetDpi(w);
            using (var scales = new StreamWriter("scales.txt",false))
            foreach (var compact in new[] {false, true})
            {
                if (compact) { w.Width = w.MinWidth; w.Height = w.MinHeight; }
                foreach (var scale in new[] {1d, 1.25, 1.5, 1.75, 2d})
                {
                    VisualTreeHelper.SetRootDpi(w, new DpiScale(scale, scale));
                    w.InvalidateMeasure();
                    w.UpdateLayout();
                    await Settle(60);
                    string size = compact ? "small" : "regular";
                    string code = size + "-" + (scale*100).ToString("0");
                    Assert(panel.RouteBar.ActualWidth > 310 && panel.DirectChoice.ActualWidth > 150 &&
                        panel.DirectStatus.ActualHeight > 14 && panel.SaveButton.IsVisible &&
                        panel.DirectChoice.TranslatePoint(new Point(panel.DirectChoice.ActualWidth,0),panel).X < panel.ActualWidth &&
                        panel.SaveButton.TranslatePoint(new Point(0,panel.SaveButton.ActualHeight),panel).Y <= panel.ActualHeight,
                        "Direct panel at " + code);
                    scales.WriteLine($"Direct {code} scroll={panel.BodyScroll.ScrollableHeight:F1} status={panel.DirectStatus.ActualHeight:F1}");
                    panel.CableChoice.IsChecked = true;
                    await Settle(80);
                    Assert(panel.Cable.IsVisible && panel.Gain.IsVisible && panel.SaveButton.IsEnabled &&
                        !panel.DirectStatus.IsVisible && panel.Cable.ActualWidth > 200 &&
                        panel.Cable.TranslatePoint(new Point(panel.Cable.ActualWidth,0),panel).X < panel.ActualWidth,
                        "Cable panel at " + code);
                    scales.WriteLine($"Cable {code} scroll={panel.BodyScroll.ScrollableHeight:F1} body={panel.BodyScroll.ActualHeight:F1} infoHeight={panel.CableInfo.ActualHeight:F1}");
                    panel.DirectChoice.IsChecked = true;
                    await Settle(80);
                }
            }
            VisualTreeHelper.SetRootDpi(w, originalDpi);
            w.InvalidateMeasure();
            w.UpdateLayout();
            panel.CableChoice.IsChecked = true;
            await Settle();
            Assert(panel.PanicLabel.Text == "Stop mixing" && panel.Cable.IsVisible &&
                panel.SaveButton.IsEnabled && !panel.DirectStatus.IsVisible, "Restore cable controls");
            Press(FindAction(panel,"Cancel"));
            await Settle(250);
            Assert(w.PowerText.Text == "Start mixing" && w.Mute.IsVisible, "Cancel preserves the current mode");
        }
        finally { w.Close(); }

        using (var db = new Library(folder))
        {
            var s = db.ReadSettings();
            Assert(!s.DirectMode && s.CableId == old.CableId && s.MicId == old.MicId &&
                !s.Monitor && s.MicGain == old.MicGain, "Previewing a mode leaves saved settings unchanged");
            s.DirectMode = true;
            db.Save(s);
        }
        w = Open();
        try
        {
            w.Show();
            await Settle();
            Assert(!w.Mute.IsVisible && !w.Levels.IsVisible && w.PowerText.Text == "Retry", "Never fall back to cable");
            Press(w.SendButton);
            Assert(w.Info.Text.Contains("Direct") && !w.Info.Text.Contains("Start mixing"), "Unavailable direct guidance");
            w.ShowRouting(true, false); // Visual state only. No audio stream is started.
            Assert(w.PowerText.Text == "Lock clips" && !w.Mute.IsVisible && !w.Levels.IsVisible &&
                w.Power.ToolTip?.ToString()?.Contains("Ctrl+Shift+X") == true, "Ready direct controls");
            using var menu = w.CreateTrayMenu();
            Assert(menu.Items[2].Text == "Lock clips", "Tray shortcut action");
            menu.Items[2].PerformClick();
            Assert(w.PowerText.Text == "Unlock", "Clip lock");
        }
        finally { w.Close(); }

        w = Open();
        try
        {
            w.Show();
            await Settle();
            Assert(w.PowerText.Text == "Unlock" && !w.Mute.IsVisible && w.PreviewButton.IsEnabled,
                "Clip lock persists and local preview stays available");
            Capture(w,"direct-locked-test");
            Press(w.SendButton);
            Assert(w.Info.Text.Contains("Unlock") && !w.StopButton.IsEnabled, "No send through clip lock");
            Press(w.PrefsButton);
            await Settle(300);
            var panel = (SettingsWindow)w.Drawer.Child;
            Assert(panel.DirectChoice.IsChecked == true, "Direct selection survives a missing microphone");
            panel.CableChoice.IsChecked = true;
            Press(panel.SaveButton);
            await Settle(250);
            Assert(!w.DrawerLayer.IsVisible && w.Mute.IsVisible && w.PowerText.Text == "Start mixing",
                "Explicit return to cable stays off until the user starts it");
        }
        finally { w.Close(); }

        using (var db = new Library(folder))
        {
            var s = db.ReadSettings();
            Assert(!s.DirectMode && s.DirectLocked && s.CableId == old.CableId &&
                !s.Monitor && s.MicGain == old.MicGain && db.Load().Count == 3, "Persisted cable and library preserved");
        }
        Report("PASS Direct UI · 0.4 migration, disconnected mic, 100–200% scale, mode guard, tray, clip lock, restart and explicit cable return");
    }
}
