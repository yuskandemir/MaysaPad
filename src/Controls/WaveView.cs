using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MaysaPad;

public sealed class WaveView : FrameworkElement
{
    private static readonly DependencyProperty SignalOpacityProperty = DependencyProperty.Register(
        "SignalOpacity", typeof(double), typeof(WaveView),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SourcePathProperty = DependencyProperty.Register(
        nameof(SourcePath), typeof(string), typeof(WaveView),
        new PropertyMetadata(null, (o, _) => ((WaveView)o).ChangeSource()));
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(bool), typeof(WaveView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, InvalidateGeometry));
    public static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(
        nameof(Highlight), typeof(bool), typeof(WaveView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(WaveView),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SecondsProperty = DependencyProperty.Register(
        nameof(Seconds), typeof(double), typeof(WaveView),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, InvalidateGeometry));
    public string? SourcePath { get => (string?)GetValue(SourcePathProperty); set => SetValue(SourcePathProperty, value); }
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }
    public bool Highlight { get => (bool)GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public double Seconds { get => (double)GetValue(SecondsProperty); set => SetValue(SecondsProperty, value); }

    private static readonly Brush Peak = Ink(132, 138, 136);
    private static readonly Brush Body = Ink(215, 218, 211);
    private static readonly Brush PlayedPeak = Ink(172, 76, 37);
    private static readonly Brush Orange = Ink(255, 106, 42);
    private static readonly Brush Marker = Ink(255, 121, 64);
    private static readonly Brush Edge = Ink(15, 16, 16, 158);
    private static readonly Brush Mini = Ink(147, 150, 146);
    private static readonly Brush ScaleText = Ink(163, 166, 163);
    private static readonly Brush GridInk = Ink(42, 43, 44);
    private static readonly Brush TickInk = Ink(93, 94, 94);
    private static readonly Brush Zero = Ink(69, 71, 71);
    private static readonly Typeface Mono = new("Consolas");
    internal void RefreshLanguage()
    {
        grid = null;
        InvalidateVisual();
    }
    private static Brush Ink(byte r, byte g, byte b, byte a = 255)
    {
        var color = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        color.Freeze();
        return color;
    }

    private CancellationTokenSource? pending;
    private WaveEnvelope? envelope;
    private DrawingGroup? grid;
    private StreamGeometry? peak, rms, pointer;
    private double inset, graphWidth, halfCursor;
    private Size drawnSize;
    private double scale;
    private double graphHeight;

    public WaveView()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => LoadIfVisible();
        Unloaded += (_, _) => Cancel();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) LoadIfVisible();
            else Cancel();
        };
    }

    private static void InvalidateGeometry(DependencyObject o, DependencyPropertyChangedEventArgs args)
        => ((WaveView)o).grid = null;

    private void Cancel()
    {
        pending?.Cancel();
        pending = null;
    }

    private void ChangeSource()
    {
        Cancel();
        envelope = SourcePath == TourIllustration ? Illustration() : null;
        grid = null;
        InvalidateVisual();
        LoadIfVisible();
    }

    // A visual placeholder only. No audio or file is created for an empty library.
    internal const string TourIllustration = "tour://example";
    private static WaveEnvelope Illustration()
    {
        int[] heights = [1,6,36,24,19,12,10,8,5,3,2,1,3,16,46,33,28,19,15,13,9,6,4,3,2,2,
                         4,11,17,12,10,7,3,2,1,1,5,39,31,27,20,14,9,8,5,3,2,2,1,1,1,1];
        return new(heights.Select(n=>new WaveBin(-n/50f,n/50f,n*n/5200f,1)).ToArray(),.92f,2.40);
    }

    private async void LoadIfVisible()
    {
        if (!IsLoaded || !IsVisible || envelope != null || pending != null ||
            string.IsNullOrEmpty(SourcePath)) return;
        using var request = new CancellationTokenSource();
        pending = request;
        try
        {
            var data = await WaveCache.ReadAsync(SourcePath, Compact, request.Token);
            // The same ListBoxItem may have been recycled for a different clip.
            if (pending != request || request.IsCancellationRequested) return;
            envelope = data;
            grid = null;
            InvalidateVisual();
            // Keep the time scale and cursor steady while the new envelope appears.
            if (!Compact && SystemParameters.ClientAreaAnimation)
                BeginAnimation(SignalOpacityProperty, new DoubleAnimation(.34, 1, TimeSpan.FromMilliseconds(135))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                });
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            // A missing or unsupported clip has no synthetic waveform. Playback
            // reports the actual decoder error when requested by the user.
        }
        finally
        {
            if (pending == request) pending = null;
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    // Use the renderer's snapped endpoints for mouse and keyboard audition.
    internal double FractionAt(double x) => graphWidth>0 ? Math.Clamp((x-inset)/graphWidth,0,1) : 0;
    internal double XAt(double fraction) => inset + Snap(graphWidth*Math.Clamp(fraction,0,1));
    internal double PlotHeight => graphHeight;

    protected override void OnRender(DrawingContext dc)
    {
        double w = RenderSize.Width, h = RenderSize.Height;
        if (w < 2 || h < 2) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (grid == null || drawnSize != RenderSize || dpi != scale)
        {
            drawnSize = RenderSize;
            scale = dpi;
            graphHeight = !Compact && h >= 43 ? Snap(h - 20) : h;
            inset = Compact || w < 22 ? 0 : Snap(5);
            graphWidth = w - 2 * inset;
            grid = DrawScale();
            peak = rms = pointer = null;
            if (envelope != null) BuildWave(envelope);
        }

        dc.DrawDrawing(grid);
        if (peak == null) return;
        if (Compact)
        {
            dc.DrawGeometry(Highlight ? Orange : Mini, null, peak);
            return;
        }

        // The two regions meet exactly at the moving cursor. A second pass
        // over the same pixels would mix the unplayed color into thin peaks.
        double fraction = double.IsFinite(Progress) ? Math.Clamp(Progress, 0, 1) : 0;
        double head = inset + Math.Min(graphWidth, Snap(graphWidth * fraction));
        double opacity = (double)GetValue(SignalOpacityProperty);
        if (opacity < 1) dc.PushOpacity(opacity);
        if (fraction < 1)
        {
            dc.PushClip(new RectangleGeometry(new Rect(head, 0, w - head, graphHeight)));
            dc.DrawGeometry(Peak, null, peak);
            dc.DrawGeometry(Body, null, rms);
            dc.Pop();
        }
        if (fraction > 0)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, head, graphHeight)));
            dc.DrawGeometry(PlayedPeak, null, peak);
            dc.DrawGeometry(Orange, null, rms);
            dc.Pop();
        }
        if (opacity < 1) dc.Pop();
        if (pointer != null)
        {
            dc.PushTransform(new TranslateTransform(head, 0));
            double edge = halfCursor + 1 / scale;
            dc.DrawRectangle(Edge, null, new Rect(-edge, Snap(5), 2 * edge, graphHeight - Snap(5)));
            dc.DrawGeometry(Marker, null, pointer);
            dc.Pop();
        }
    }

    private double Snap(double value) => Math.Round(value * scale) / scale;

    private DrawingGroup DrawScale()
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            if (!Compact)
            {
                if (graphHeight > 50)
                    foreach (double k in new[] { .25, .75 })
                        dc.DrawRectangle(GridInk, null, new Rect(inset, Snap(k * graphHeight), graphWidth, 1 / scale));
                double duration = Seconds > 0 && double.IsFinite(Seconds) ? Seconds : envelope?.Duration ?? 0;
                if (duration > 0) DrawTicks(dc, duration);
            }
            dc.DrawRectangle(Zero, null, new Rect(inset, Snap(graphHeight / 2), graphWidth, 1 / scale));
        }
        drawing.Freeze();
        return drawing;
    }

    // Work in real seconds and switch to multiples of a minute on longer
    // material. At a typical panel width the major ticks sit about 96 DIPs apart.
    private static double MajorStep(double width, double length)
    {
        if (length is <= 0 or > 300 || !double.IsFinite(length)) return 0;
        double ideal = length / Math.Clamp(width / 96, 1, 28);
        double unit = ideal < 1 ? Math.Pow(10, Math.Floor(Math.Log10(ideal))) : 1;
        // Select the nearest interval by ratio, including subsecond powers of ten.
        ReadOnlySpan<double> choices = [1, 2, 2.5, 5, 10, 15, 20, 30, 60, 120, 150, 300];
        double ratio = ideal / unit;
        for (int i = 1; i < choices.Length; i++)
            if (ratio * ratio < choices[i] * choices[i - 1]) return unit * choices[i - 1];
        return unit * choices[^1];
    }

    private void DrawTicks(DrawingContext dc, double duration)
    {
        double step = MajorStep(graphWidth, duration);
        if (!(step > 0) || !double.IsFinite(step)) return;
        void Mark(double left, bool major)
        {
            double tick = Math.Min(Snap(major ? 6 : 3), graphHeight);
            dc.DrawRectangle(TickInk, null, new Rect(left, graphHeight - tick, 1 / scale, tick));
        }
        int parts = step is 15 or 30 or 60 or 120 ? 6 : 5;
        for (int i = 0; i * step < duration * parts; i++)
        {
            double x = Snap(graphWidth * (i * step / parts) / duration);
            if (x >= graphWidth - 10) break;
            bool major = i % parts == 0;
            if (major) dc.DrawRectangle(GridInk, null, new Rect(inset + x, 0, 1 / scale, graphHeight));
            Mark(inset + x, major);
        }
        Mark(inset + graphWidth - 1 / scale, true);
        if (graphHeight == drawnSize.Height) return;
        foreach (var label in Labels(drawnSize.Width, inset, scale, duration))
            dc.DrawText(label.Text, new Point(label.Left, graphHeight + Snap(4)));
    }

    internal static IEnumerable<(double Left, FormattedText Text)> Labels(double width, double margin, double dpi, double duration)
    {
        double track = width - 2 * margin;
        double step = MajorStep(track, duration);
        if (!(step > 0) || !double.IsFinite(step)) yield break;
        int digits = 0;
        while (digits < 8 && Math.Abs(step - Math.Round(step, digits)) > 1e-10) digits++;
        if (digits == 1) digits = 2;
        FormattedText Format(double seconds, bool last)
        {
            string value;
            if (duration >= 60)
            {
                var time = TimeSpan.FromSeconds(seconds);
                value = time.ToString((last && time.Milliseconds >= 10) || digits > 0 ? Strings.TimeFormat : @"m\:ss", Strings.Culture);
            }
            else if (last && digits <= 2)
            {
                var time = TimeSpan.FromSeconds(seconds);
                value = time.ToString(time.Milliseconds >= 10 || digits > 0 ? Strings.SecondsFormat : "%s", Strings.Culture);
            }
            else value = seconds.ToString("F" + digits, Strings.Culture);
            return new FormattedText(value, Strings.Culture, FlowDirection.LeftToRight, Mono, 12, ScaleText, dpi);
        }

        var endpoint = Format(duration, true);
        double right = Math.Floor((width - endpoint.Width) * dpi) / dpi;
        if (right < 0) yield break;
        double next = 0;
        for (int i = 0; i * step < duration; i++)
        {
            var text = Format(i * step, false);
            double x = margin + track * i * step / duration;
            double left = Math.Max(0, Math.Round((x - text.Width / 2) * dpi) / dpi);
            if (left + text.Width + 14 > right) break;
            if (left < next) continue;
            yield return (left, text);
            next = left + text.Width + 14;
        }
        yield return (right, endpoint);
    }

    private void BuildWave(WaveEnvelope data)
    {
        // Each visible column includes every sample in its interval. The inner
        // contour is the RMS level clipped to the two measured extrema.
        int count = Math.Clamp((int)Math.Ceiling(graphWidth), 1, data.Bins.Length);
        var columns = new WaveBin[count];
        for (int i = 0; i < count; i++)
        {
            int start = i * data.Bins.Length / count;
            int end = (i + 1) * data.Bins.Length / count;
            var column = data.Bins[start];
            for (int j = start + 1; j < end; j++) column = column.Merge(data.Bins[j]);
            columns[i] = column;
        }

        double mid = graphHeight / 2;
        // Normalize the display only. Actual playback and recording levels are untouched.
        double gain = mid * .90 / Math.Max(data.Peak, .1f);
        double pitch = graphWidth / count;
        StreamGeometry Contour(bool inner)
        {
            var path = new StreamGeometry();
            using (var pen = path.Open())
            {
                pen.BeginFigure(new Point(inset, mid), true, true);
                for (int i = 0; i < count; i++)
                {
                    var c = columns[i];
                    double upper = Math.Max(0, c.Max);
                    if (inner) upper = Math.Min(upper, c.Rms);
                    pen.LineTo(new Point(inset + (i + .5) * pitch, mid - upper * gain), false, false);
                }
                pen.LineTo(new Point(inset + graphWidth, mid), false, false);
                for (int i = count - 1; i >= 0; i--)
                {
                    var c = columns[i];
                    double lower = Math.Min(0, c.Min);
                    if (inner) lower = Math.Max(lower, -c.Rms);
                    pen.LineTo(new Point(inset + (i + .5) * pitch, mid - lower * gain), false, false);
                }
            }
            path.Freeze();
            return path;
        }

        peak = Contour(false);
        if (Compact) return;
        rms = Contour(true);
        if (inset == 0 || graphHeight < 7) return;
        pointer = new StreamGeometry();
        halfCursor = Snap(.9);
        using (var pen = pointer.Open())
        {
            pen.BeginFigure(new Point(-inset, 0), true, true);
            pen.LineTo(new Point(inset, 0), false, false);
            pen.LineTo(new Point(inset, Snap(2)), false, false);
            pen.LineTo(new Point(halfCursor, Snap(6)), false, false);
            pen.LineTo(new Point(halfCursor, graphHeight), false, false);
            pen.LineTo(new Point(-halfCursor, graphHeight), false, false);
            pen.LineTo(new Point(-halfCursor, Snap(6)), false, false);
            pen.LineTo(new Point(-inset, Snap(2)), false, false);
        }
        pointer.Freeze();
    }
}
