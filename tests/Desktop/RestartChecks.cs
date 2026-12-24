using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace MaysaPad;

internal static partial class Verification
{
    // No command or OS action is involved. The active-window success path is
    // exercised on the same monotonic countdown, never by stealing focus.
    internal static async Task RestartChecks()
    {
        static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);
        var counter = new RestartCountdown();
        Assert(!counter.Advance(Ms(10000)) && !counter.Ready &&
               counter.Remaining == Ms(10000), "Restart cannot start before rendering");
        counter.Start();
        for (int i = 0; i < 10000; i += 25)
            Assert(counter.Advance(Ms(i)) && !counter.Ready && counter.Remaining == Ms(10000-i),
                "Restart must not round up elapsed time");
        Assert(counter.Advance(Ms(9999)) && !counter.Ready, "Last millisecond still cancellable");
        Assert(counter.Advance(Ms(10000)) && counter.Ready, "Ten seconds elapsed");
        counter.Cancel();
        counter.Start();
        Assert(!counter.Ready && !counter.Advance(Ms(10001)), "Queued input wins before close");
        foreach (int gap in new[] {-1, 751, 10000, 60000})
        {
            var slow = new RestartCountdown();
            slow.Start();
            for (int i = 0; i <= 9500; i += 250) slow.Advance(Ms(i));
            Assert(!slow.Advance(Ms(9500+gap)) && slow.Cancelled, "Unsafe clock change "+gap);
            slow.Start();
            Assert(!slow.Ready && !slow.Advance(Ms(10000)), "A cancelled clock cannot rearm");
        }
        var cancelled = new RestartCountdown();
        cancelled.Cancel();
        cancelled.Start();
        Assert(!cancelled.Started && !cancelled.Ready, "Cancelled before first render");
        foreach (int code in new[] { 3, 4, 6, 7, 8 })
            Assert(RestartWindow.Interrupts(0x02B1, code), "Session lock/disconnect "+code);
        foreach (int code in new[] { 4, 6, 7, 18 })
            Assert(RestartWindow.Interrupts(0x0218, code), "Suspend/resume "+code);
        foreach (int message in new[] { 0x100, 0x101, 0x104, 0x105, 0x319, 0x11, 0x16 })
            Assert(RestartWindow.Interrupts(message, 0), "Windows key/end session "+message);
        Assert(!RestartWindow.Interrupts(0x0218, 10) && !RestartWindow.Interrupts(0x0F, 0),
            "Routine power changes and painting are not cancellation requests");

        static RestartWindow Open(bool simulate=false)
        {
            var window = new RestartWindow {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -13000, Top = -13000,
                Topmost = false, ShowActivated = false, ShowInTaskbar = false,
                SimulatedForeground=simulate
            };
            window.Show();
            window.UpdateLayout();
            Assert(!window.ElapsedSafely, "Restart must decline by default");
            return window;
        }
        static async Task Declined(RestartWindow window, string action, int expected=0)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            // ContentRendered is posted only after presentation of the first frame.
            for (int i = 0; i < 40 && window.IsVisible; i++) await Task.Delay(25);
            Assert(!window.IsVisible && !window.ElapsedSafely && window.SetupResult==expected, "Restart should cancel on "+action);
        }

        var preview = Open();
        Assert(preview.Heading.ActualHeight < 40 && preview.Dial.ActualWidth == 104 &&
            preview.CancelButton.ActualWidth >= 100 && preview.CancelButton.ActualHeight >= 36,
            "Restart prompt geometry "+preview.Heading.RenderSize);
        Assert(preview.Seconds.Text == "10" && preview.Explanation.Text.Contains("save"),
            "Restart initial count and save warning");
        Capture(preview,"restart-10");
        preview.Paint(Ms(5000), true);
        Assert(preview.Seconds.Text == "5" && Math.Abs(preview.Arc.Point.Y-100) < .01,
            "Halfway on the dial");
        Capture(preview,"restart-05");
        preview.Paint(Ms(4999), false);
        Point still = preview.Arc.Point;
        preview.Paint(Ms(4030), false);
        Assert(preview.Arc.Point == still, "Reduced motion keeps dial steady between seconds");
        preview.Paint(Ms(4030), true);
        Assert(preview.Arc.Point != still, "Smooth movement interpolates between seconds");
        preview.Paint(Ms(750), true);
        Assert(preview.Seconds.Text == "1", "Remaining seconds round up");
        Capture(preview,"restart-01");
        Press(preview.CancelButton);
        await Declined(preview,"cancel button");

        foreach (var key in new[] { Key.Escape, Key.Enter, Key.A, Key.Space, Key.F11, Key.Tab, Key.LeftCtrl })
        {
            var window = Open();
            KeyDown(window.CancelButton,key);
            await Declined(window,"preview key "+key);
        }
        var up = Open();
        var release = new TestKeyEvent(up.CancelButton, Key.RightShift) {RoutedEvent=Keyboard.PreviewKeyUpEvent};
        up.CancelButton.RaiseEvent(release);
        Assert(release.Handled, "Released key also cancels");
        await Declined(up,"key release");
        var cross = Open();
        Press(cross.CloseButton);
        await Declined(cross,"X");
        var external = Open();
        external.Close();
        await Declined(external,"window close");
        var hidden = Open();
        hidden.Hide();
        await Declined(hidden,"hidden window");
        var minimized = Open();
        minimized.WindowState = WindowState.Minimized;
        await Declined(minimized,"minimization");
        await Declined(Open(),"inactive first presentation",2);

        // Exercise the real WPF tick, queued-input decision and close event.
        // Neither of these offscreen windows takes focus. No OS action exists.
        var completed=Open(true);
        var late=Open(true);
        int closeCount=0,exit=-1;
        completed.Closed+=(_,_)=>{closeCount++;exit=completed.SetupResult;};
        var realtime = new RestartCountdown();
        realtime.Start();
        var stopwatch = Stopwatch.StartNew();
        while (!realtime.Ready)
        {
            await Task.Delay(45);
            var now = stopwatch.Elapsed;
            if (now.TotalSeconds>=9.3 && late.IsVisible)
                KeyDown(late.CancelButton,Key.Space);
            Assert(realtime.Advance(now), "Unexpected interruption in timing check at "+now);
            Assert(realtime.Ready == (now >= TimeSpan.FromSeconds(10)), "Monotonic ten-second threshold");
        }
        for (int i=0;i<60 && completed.IsVisible;i++) await Task.Delay(30);
        Assert(completed.ElapsedSafely && exit==73 && closeCount==1,"Exactly one completed WPF decision");
        await Declined(late,"last second key");
        Report($"Restart window OK · {stopwatch.ElapsedMilliseconds} ms · 3 renders, real ticks with simulated focus, final second cancel, key, close, lock and stall checks. No restart requested.");
    }
}
