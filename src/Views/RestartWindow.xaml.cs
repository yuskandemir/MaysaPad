using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MaysaPad;

// The installer owns the decision to restart. This window can only report that
// ten uninterrupted seconds elapsed while the user could see and cancel it.
public partial class RestartWindow : Window
{
    public bool ElapsedSafely { get; private set; }
    internal int SetupResult => ElapsedSafely ? 73 : unavailable ? 2 : 0;
#if DEBUG
    // Offscreen WPF verification only. This property is absent from Release.
    internal bool SimulatedForeground { get; init; }
#endif
    readonly RestartCountdown countdown = new();
    readonly DispatcherTimer timer = new(DispatcherPriority.Background);
    readonly Stopwatch elapsed = new();
    HwndSource? source;
    nint handle;
    bool registered, closing, dismissalQueued, finalCheck, approved, unavailable;
    int lastSecond = -1;
    bool? lastMotion;

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(nint window, uint flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(nint window);

    public RestartWindow()
    {
        InitializeComponent();
        var ticks = new StreamGeometry();
        using (var g = ticks.Open())
        {
            for (int i = 0; i < 10; i++)
            {
                double angle = i * Math.Tau / 10;
                Point At(double radius) => new(52 + Math.Sin(angle) * radius, 52 - Math.Cos(angle) * radius);
                g.BeginFigure(At(39), false, false);
                g.LineTo(At(42), true, false);
            }
        }
        ticks.Freeze();
        Marks.Data = ticks;
        Paint(RestartCountdown.Duration, SystemParameters.ClientAreaAnimation);
        timer.Interval = TimeSpan.FromMilliseconds(25);
        timer.Tick += Tick;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Cancel(); };
        IsKeyboardFocusWithinChanged += (_, _) => {
            if (countdown.Started && !IsKeyboardFocusWithin) Cancel();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        handle = new WindowInteropHelper(this).Handle;
        source = HwndSource.FromHwnd(handle);
        source?.AddHook(Observe);
#if DEBUG
        if (SimulatedForeground) return;
#endif
        // Notify only for this interactive session. Fail closed if Windows
        // cannot tell us when the user locks or disconnects the session.
        registered = source != null && WTSRegisterSessionNotification(handle, 0);
        if (!registered) { unavailable=true; Cancel(); }
    }

    nint Observe(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (Interrupts(message, wParam)) Cancel();
        return 0; // Never consume Windows messages.
    }

    internal static bool Interrupts(int message, nint parameter) => message switch {
        0x02B1 => true, // WM_WTSSESSION_CHANGE, including lock, unlock and disconnect
        0x0218 => parameter is 4 or 6 or 7 or 18, // WM_POWERBROADCAST suspend/resume
        0x0011 or 0x0016 => true, // Windows is ending the session
        0x0100 or 0x0101 or 0x0104 or 0x0105 => true, // key & system key down/up
        0x0319 => true, // WM_APPCOMMAND, e.g. a media key
        _ => false
    };

    bool CanCancelNow()
    {
#if DEBUG
        if (SimulatedForeground) return IsVisible && WindowState==WindowState.Normal;
#endif
        if (!registered || !IsVisible || !IsActive || !IsKeyboardFocusWithin ||
            WindowState != WindowState.Normal || GetForegroundWindow() != handle) return false;

        // A partially off-screen prompt is not an opportunity to opt out.
        var screen = System.Windows.Forms.Screen.FromHandle(handle).Bounds;
        var a = Panel.PointToScreen(new Point());
        var b = Panel.PointToScreen(new Point(Panel.ActualWidth, Panel.ActualHeight));
        return Panel.ActualWidth > 0 && Panel.ActualHeight > 0 &&
               a.X >= screen.Left && a.Y >= screen.Top && b.X <= screen.Right && b.Y <= screen.Bottom;
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (closing || countdown.Started || countdown.Cancelled) return;
        if (IsActive) CancelButton.Focus();
        if (!CanCancelNow()) { unavailable=true; Cancel(); return; }
        countdown.Start();
        elapsed.Start();
        timer.Start();
    }

    void Tick(object? sender, EventArgs e)
    {
        if (!CanCancelNow() || !countdown.Advance(elapsed.Elapsed)) { Cancel(); return; }
        if (countdown.Ready)
        {
            timer.Stop();
            // Input outranks ContextIdle. Let a key or a button press already
            // in the queue win, then recheck visibility, ownership and time.
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => {
                if (closing || countdown.Cancelled) return;
                if (!CanCancelNow() || !countdown.Advance(elapsed.Elapsed)) { Cancel(); return; }
                finalCheck = true;
                Close();
            }));
            return;
        }
        Paint(countdown.Remaining, SystemParameters.ClientAreaAnimation);
    }

    internal void Paint(TimeSpan remaining, bool motion)
    {
        int second = Math.Clamp((int)Math.Ceiling(remaining.TotalSeconds), 1, 10);
        if (!motion && lastMotion == false && second == lastSecond) return;
        if (second != lastSecond)
        {
            Seconds.Text = second.ToString(CultureInfo.InvariantCulture);
            TimeUnit.Text = Strings.Get(second == 1 ? "Second" : "Seconds");
            lastSecond = second;
        }
        lastMotion = motion;
        double fraction = Math.Clamp((motion ? remaining.TotalSeconds : second)
                                     / RestartCountdown.Duration.TotalSeconds, 0, .99999);
        double angle = fraction * Math.Tau;
        Head.X = 48 * Math.Sin(angle);
        Head.Y = -48 * Math.Cos(angle);
        Arc.IsLargeArc = fraction > .5;
        Arc.Point = new Point(52 + Head.X, 52 + Head.Y);
    }

    void Cancel()
    {
        if (closing || dismissalQueued) return;
        dismissalQueued = true;
        countdown.Cancel();
        timer.Stop();
        // Deactivation can arrive while WPF itself is entering a window
        // transition. Latch cancellation immediately and close after it.
        Dispatcher.BeginInvoke(DispatcherPriority.Normal,
            new Action(() => { if (!closing) Close(); }));
    }

    void CancelClick(object sender, RoutedEventArgs e) => Cancel();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        Cancel();
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        e.Handled = true;
        Cancel();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        Cancel();
        base.OnDeactivated(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        if (WindowState != WindowState.Normal) Cancel();
        base.OnStateChanged(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        timer.Stop();
        base.OnClosing(e);
        closing = !e.Cancel;
        approved = closing && finalCheck && countdown.Ready && CanCancelNow() &&
                   countdown.Advance(elapsed.Elapsed);
        if (!approved) countdown.Cancel();
    }

    protected override void OnClosed(EventArgs e)
    {
        closing = true;
        timer.Stop();
        timer.Tick -= Tick;
        elapsed.Stop();
        if (registered) WTSUnRegisterSessionNotification(handle);
        if (source is { IsDisposed: false }) source.RemoveHook(Observe);
        ElapsedSafely = approved && countdown.Ready;
        base.OnClosed(e);
    }
}

internal sealed class RestartCountdown
{
    internal static readonly TimeSpan Duration = TimeSpan.FromSeconds(10);
    static readonly TimeSpan MaximumGap = TimeSpan.FromMilliseconds(750);
    TimeSpan previous;
    internal bool Started { get; private set; }
    internal bool Cancelled { get; private set; }
    internal TimeSpan Remaining { get; private set; } = Duration;
    internal bool Ready => Started && !Cancelled && Remaining == TimeSpan.Zero;

    internal void Start()
    {
        if (!Cancelled) Started = true;
    }

    internal void Cancel() => Cancelled = true;

    internal bool Advance(TimeSpan elapsed)
    {
        if (!Started || Cancelled) return false;
        if (elapsed < previous || elapsed - previous > MaximumGap)
        {
            Cancel();
            return false;
        }
        previous = elapsed;
        Remaining = elapsed >= Duration ? TimeSpan.Zero : Duration - elapsed;
        return true;
    }
}
