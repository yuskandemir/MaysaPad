using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace MaysaPad;

internal sealed partial class Shortcuts
{
    // Invoke the same UI dispatcher path as WM_HOTKEY in this window only.
    // No synthetic input, foreground activation or messages to other apps.
    internal bool ReplayRegistered(int index)
    {
        if (map.Count <= index) return false;
        bool accepted = false;
        Hook(source.Handle, 0x0312, map.Keys.ElementAt(index), 0, ref accepted);
        return accepted;
    }

    // Reserve only a chord already owned by this test. Normal IDs stay below
    // 0xbfff, so Clear can never remove the deliberate conflicting registration.
    internal int RegisteredCount => map.Count;
    internal bool HoldTestChord(bool panic)
    {
        Clear();
        var key = panic ? Key.F23 : Key.F22;
        return RegisterHotKey(source.Handle, 0xbfff, 0x4007, (uint)KeyInterop.VirtualKeyFromKey(key));
    }
    internal bool ReleaseTestChord() => UnregisterHotKey(source.Handle, 0xbfff);
}

public partial class MainWindow
{
    internal void RebindTestControls(bool blank = false)
    {
        if (!testing || keys == null) throw new InvalidOperationException();
        settings.StopKey = blank ? "" : "Ctrl+Alt+Shift+F22";
        settings.PanicKey = blank ? "" : "Ctrl+Alt+Shift+F23";
        BindReport();
    }

    internal (AudioMixer monitor, Shortcuts shortcuts) AttachTestStream(Guid id)
    {
        if (!testing || keys != null || audio.Running) throw new InvalidOperationException();
        var recording = new AudioMixer(true);
        settings.DirectMode = true;
        settings.Monitor = false;
        settings.MonitorId = "MaysaPad.Offline.Monitor";
        // Do not take the user's usual shortcuts during this check.
        settings.StopKey = "Ctrl+Alt+Shift+F22";
        settings.PanicKey = "Ctrl+Alt+Shift+F23";
        selected!.Hotkey = "Ctrl+Alt+Shift+F21";
        AudioEngine.Warm(library.PathOf(selected));
        audio.StartLaboratory(id, recording);
        keys = new Shortcuts(new WindowInteropHelper(this).Handle);
        RefreshStatus();
        Tick();
        if (Bind() is string error) throw new InvalidOperationException(error);
        return (recording, keys);
    }
}

internal static partial class Verification
{
    private static async Task ControlConflictChecks(MainWindow w, Shortcuts keys, Receiver host)
    {
        static string Tip(System.Windows.Controls.Button button) => button.ToolTip?.ToString() ?? "";
        foreach (bool panic in new[] { true, false })
        {
            host.Control("clear");
            // A message queued before re-registration must never start a clip.
            Assert(keys.ReplayRegistered(2), "queue stale callback");
            Assert(keys.HoldTestChord(panic), "reserve temporary test control chord");
            try
            {
                w.RebindTestControls();
                await Settle(70);
                var failed = panic ? w.Power : w.StopButton;
                var working = panic ? w.StopButton : w.Power;
                var held = panic ? "F23" : "F22";
                Assert(keys.RegisteredCount == 1 && !keys.ReplayRegistered(1) && host.Stats().Changed == 0,
                    "control failure must suppress all clip callbacks");
                Assert(keys.ControlIssue?.Contains(held) == true && Tip(failed).Contains("unavailable") &&
                    !Tip(failed).Contains(held) && Tip(working).Contains(panic ? "F22" : "F23") &&
                    Tip(w.PauseButton).Contains("Retry"), "show only registered control chords");
                Press(w.PauseButton);
                Assert(keys.RegisteredCount == 1 && keys.ControlIssue != null, "blocked retry cannot arm clips");
                if (panic)
                {
                    Press(w.SendButton);
                    await Task.Run(() => host.Until(s => s.Mixing));
                    Assert(keys.ReplayRegistered(0), "remaining stop chord absent");
                    await Task.Run(() => host.Until(s => !s.Mixing));
                }
            }
            finally { Assert(keys.ReleaseTestChord(), "release temporary test chord"); }
            Press(w.PauseButton);
            Assert(keys.ControlIssue == null && keys.RegisteredCount == 3 &&
                Tip(w.Power).Contains("F23") && Tip(w.StopButton).Contains("F22") &&
                Tip(w.PauseButton).Contains("Pause"), "retry must recover shortcuts and hints");
        }
        Press(w.PauseButton);
        Assert(keys.RegisteredCount == 2 && keys.ControlIssue == null, "manual pause leaves stop controls");
        Press(w.PauseButton);
        w.RebindTestControls(blank: true);
        Assert(keys.RegisteredCount == 1 && keys.ControlIssue == null && !Tip(w.Power).Contains("F23")
            && !Tip(w.StopButton).Contains("F22"), "intentionally empty controls are allowed");
        w.RebindTestControls();
        Assert(keys.RegisteredCount == 3, "restore temporary control shortcuts");
    }

    private static async Task DirectButtonChecks(string root, Action<string> log)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "Interface")).FullName;
        Guid id = Guid.NewGuid();
        using var host = new Receiver(id);
        var w = new MainWindow(folder, true) {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -15000, Top = -15000, ShowActivated = false, ShowInTaskbar = false
        };
        try
        {
            w.Show();
            await Settle(450);
            var (monitor, shortcuts) = w.AttachTestStream(id);
            Assert(w.SendButton.IsEnabled && w.PowerText.Text == "Lock clips" &&
                !w.Mute.IsVisible && !w.Levels.IsVisible, "direct controls");
            var memory = new byte[480 * 2 * 4];
            Press(w.PreviewButton);
            for (int i = 0; i < 40; ++i)
            {
                await Task.Delay(6);
                monitor.Read(memory, 0, memory.Length);
                if (monitor.OutputPeak > .01f) break;
            }
            Assert(monitor.OutputPeak > .01f && host.Stats().Changed == 0, "local preview leak");
            Press(w.StopButton);
            monitor.Read(memory, 0, memory.Length);
            log("PASS nonzero local preview reached the memory output only");
            Press(w.SendButton);
            await Task.Run(() => host.Until(s => s.Mixing));
            await Settle(130);
            Assert(w.StopButton.IsEnabled && w.PlayingIcon.IsVisible, "send state");
            Capture(w,"direct-active-test");
            Press(w.StopButton);
            await Task.Run(() => host.Until(s => !s.Mixing));
            Assert(!w.StopButton.IsEnabled, "stop state");
            log("PASS real WPF Send and Stop against synthetic capture");
            await ControlConflictChecks(w, shortcuts, host);
            log("PASS temporary panic and stop registration conflicts, blocked clips, retry, pause and blank controls");

            var starts = new List<double>();
            var stops = new List<double>();
            for (int i = 0; i < 100; i++)
            {
                host.Control("clear");
                long start = Stopwatch.GetTimestamp();
                Assert(shortcuts.ReplayRegistered(2), "clip chord is not bound");
                var result = await Task.Run(() => host.Until(s => s.Mixing));
                starts.Add(Stopwatch.GetElapsedTime(start, result.First).TotalMilliseconds);
                long stop = Stopwatch.GetTimestamp();
                Assert(shortcuts.ReplayRegistered(1), "stop chord is not bound");
                result = await Task.Run(() => host.Until(s => !s.Mixing));
                stops.Add(Stopwatch.GetElapsedTime(stop, result.EndedAt).TotalMilliseconds);
                Assert(result.Starts == 1 && result.Errors == 0, "UI duplicate");
            }
            starts.Sort(); stops.Sort();
            log($"100 WPF registered shortcut callbacks (simulated delivery). Start ms median {starts[49]:F2}, p95 {starts[94]:F2}, max {starts[^1]:F2}. Stop p95 {stops[94]:F2}, max {stops[^1]:F2}");
            Assert(starts[94] <= 50 && stops[^1] <= 50 && starts[0] >= 0 && stops[0] >= 0, "UI latency");
            host.Control("clear");
            Press(w.PrefsButton);
            await Settle(240);
            Assert(!shortcuts.ReplayRegistered(2), "clip shortcut still bound in preferences");
            Press(FindAction(w.Drawer, "Cancel"));
            await Settle(250);
            Assert(shortcuts.ReplayRegistered(2), "clip shortcut not restored");
            await Task.Run(() => host.Until(s => s.Mixing));
            Assert(shortcuts.ReplayRegistered(0), "lock chord");
            await Task.Run(() => host.Until(s => !s.Mixing));
            Assert(w.PowerText.Text == "Unlock" && !shortcuts.ReplayRegistered(2), "locked shortcut");
            host.Control("clear");
            Press(w.SendButton);
            await Settle(120);
            Assert(host.Stats().Changed == 0 && w.Info.Text.Contains("Unlock"), "locked send");
        }
        finally { w.Close(); }
        using var db = new Library(folder);
        var saved = db.ReadSettings();
        Assert(saved.DirectLocked && saved.DirectMode, "panic persists");
        log("PASS preferences suspend and restore shortcuts, panic cancels, locks and survives close");
    }
}
