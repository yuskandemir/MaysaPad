using System.Windows;
using System.Windows.Media;

namespace MaysaPad;

// The overlay has one retained drawing. Its geometry and brushes are reused
// between frames. No layout invalidations, timers or per-frame visual tree.
internal sealed class TourSpotlight : FrameworkElement
{
    readonly VisualBrush lens = new()
    {
        AutoLayoutContent = false,
        ViewboxUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
        AlignmentX = AlignmentX.Left,
        AlignmentY = AlignmentY.Top
    };
    static readonly Color Accent = Color.FromRgb(255,128,66);
    readonly RectangleGeometry screen = new(), hole = new(), magnified = new();
    readonly GeometryGroup veil = new() { FillRule = FillRule.EvenOdd };
    readonly SolidColorBrush shadeBrush = new(Colors.Black), inside = new(Colors.Black);
    readonly Ring[] rings = [new(),new(),new(),new(),new()];
    Rect target = Rect.Empty;
    double radius, zoom = 1, focus, pulse, shade;
    bool settled;

    sealed class Ring
    {
        internal readonly RectangleGeometry Geometry = new();
        readonly SolidColorBrush brush = new(Accent);
        internal readonly Pen Line;
        internal Ring() => Line = new Pen(brush,1);
        internal void Show(Rect box,double r,double gap,double width,double strength,Color color)
        {
            if (strength<=0) { Hide(); return; }
            double offset=gap+width/2;
            SetBox(Geometry,Rect.Inflate(box,offset,offset),r+offset);
            if (brush.Color!=color) brush.Color=color;
            if (brush.Opacity!=strength) brush.Opacity=strength;
            if (Line.Thickness!=width) Line.Thickness=width;
        }
        internal void Hide()
        {
            if (!Geometry.Rect.IsEmpty) Geometry.Rect=Rect.Empty;
        }
    }

    public TourSpotlight()
    {
        IsHitTestVisible = false;
        Focusable = false;
        ClipToBounds = true;
        SnapsToDevicePixels = false;
        veil.Children.Add(screen);
        veil.Children.Add(hole);
    }

    internal void SetFrame(FrameworkElement? source, Rect target, double radius, double zoom,
                           double focus, double pulse, double shade, bool settled=false)
    {
        if (target.IsEmpty || zoom<=1 || focus<=0) source=null;
        if (ReferenceEquals(source,lens.Visual) && this.target==target && this.radius==radius &&
            this.zoom==zoom && this.focus==focus && this.pulse==pulse && this.shade==shade &&
            this.settled==settled) return;
        if (!ReferenceEquals(source,lens.Visual))
            lens.Visual = source!=this && source?.IsAncestorOf(this)==false ? source : null;
        this.target=target;
        this.radius=radius;
        this.zoom=zoom;
        this.focus=Math.Clamp(focus,0,1);
        this.pulse=Math.Clamp(pulse,0,1);
        this.shade=Math.Clamp(shade,0,1);
        this.settled=settled;
        UpdateGeometry();
    }

    internal void Clear() => SetFrame(null,Rect.Empty,0,1,0,0,0);

    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi,newDpi);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        UpdateGeometry();
        dc.DrawGeometry(shadeBrush,null,veil);
        dc.DrawGeometry(Brushes.Black,null,magnified);
        dc.DrawGeometry(lens,null,magnified);
        dc.DrawGeometry(inside,null,hole);
        foreach (var ring in rings) dc.DrawGeometry(null,ring.Line,ring.Geometry);
    }

    static void SetBox(RectangleGeometry geometry,Rect box,double radius)
    {
        if (geometry.Rect!=box) geometry.Rect=box;
        if (geometry.RadiusX!=radius) geometry.RadiusX=geometry.RadiusY=radius;
    }

    void UpdateGeometry()
    {
        var area=new Rect(RenderSize);
        if (screen.Rect!=area) screen.Rect=area;
        if (shadeBrush.Opacity!=shade) shadeBrush.Opacity=shade;
        var dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool contrast=SystemParameters.HighContrast;
        double line=Math.Max(1,Math.Round(dpi))/dpi*(contrast?2:1);
        var bounds=Rect.Inflate(area,-line,-line);
        var sample=Rect.Intersect(target,bounds);
        if (focus<=0 || sample.IsEmpty || sample.Width<2 || sample.Height<2)
        {
            if (!hole.Rect.IsEmpty) hole.Rect=Rect.Empty;
            if (!magnified.Rect.IsEmpty) magnified.Rect=Rect.Empty;
            foreach (var ring in rings) ring.Hide();
            return;
        }

        double scale=lens.Visual==null ? 1 :
            Math.Min(zoom,Math.Min(bounds.Width/sample.Width,bounds.Height/sample.Height));
        double w=sample.Width*scale, h=sample.Height*scale;
        double x=Math.Clamp(sample.X-(w-sample.Width)/2,bounds.Left,Math.Max(bounds.Left,bounds.Right-w));
        double y=Math.Clamp(sample.Y-(h-sample.Height)/2,bounds.Top,Math.Max(bounds.Top,bounds.Bottom-h));
        // Preserve fractional travel at high refresh rates. Only the final
        // resting frame should align both edges to the physical pixel grid.
        double Snap(double value)=>settled?Math.Round(value*dpi)/dpi:value;
        var box=new Rect(new Point(Snap(x),Snap(y)),new Point(Snap(x+w),Snap(y+h)));
        double r=Math.Clamp(radius*scale,0,Math.Min(box.Width,box.Height)/2);
        SetBox(hole,box,r);
        if (scale>1)
        {
            if (lens.Viewbox!=sample) lens.Viewbox=sample;
            SetBox(magnified,box,r);
        }
        else if (!magnified.Rect.IsEmpty) magnified.Rect=Rect.Empty;
        var dim=shade*(1-focus);
        if (inside.Opacity!=dim) inside.Opacity=dim;

        if (contrast)
        {
            rings[0].Show(box,r,0,line,focus,SystemColors.HighlightColor);
            rings[1].Show(box,r,line,1/dpi,focus,SystemColors.HighlightTextColor);
            for(int i=2;i<rings.Length;i++) rings[i].Hide();
            return;
        }
        rings[0].Show(box,r,line+3,3,.033*focus,Accent);
        rings[1].Show(box,r,line+1,2,.075*focus,Accent);
        rings[2].Show(box,r,line,1,.16*focus,Accent);
        rings[3].Show(box,r,line+1+(1-pulse)*8,line,.55*pulse*focus,Accent);
        rings[4].Show(box,r,0,line,.98*focus,Accent);
    }
}
