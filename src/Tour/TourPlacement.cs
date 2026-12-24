using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MaysaPad;

public partial class TourView
{
    enum Side { Center, Above, Below, Left, Right }
    Side side;
    internal Rect CardBounds { get; private set; }
    internal Rect FocusBounds { get; private set; }
    internal Rect Aperture => Enlarged(FocusBounds, Zoom(Step));
    static double Zoom(int page) => page switch {
        1 or 4 or 8 => 1.105, 7 => 1.075, 10 => 1.13,
        2 => 1.022, 3 or 9 => 1.04, _ => 1
    };

    static Rect Enlarged(Rect box,double scale)
    {
        if (box.IsEmpty) return box;
        return Rect.Inflate(box,box.Width*(scale-1)/2,box.Height*(scale-1)/2);
    }

    void Reflow()
    {
        if (owner == null || ActualWidth < 100 || ActualHeight < 100 || leaving) return;
        FocusBounds = owner.TourTarget(Step);
        if (shown != Step) return; // Old text still leaving. Re-measure on swap.
        var target=Aperture;
        double w=ActualWidth,h=ActualHeight;
        bool narrow=w<850 || h<540;
        bool intro=Step==0;
        bool panel=HasSheet(Step);
        double gap=narrow?18:22;
        double edge=narrow?12:18;
        double width=intro ? 396 : Step is 5 or 6 ? 402 : 360;
        if (panel) width=Math.Min(width,w-owner.TourDrawer.ActualWidth-edge-gap);
        width=Math.Min(w-edge*2,Math.Max(290,Math.Floor(width)));
        Callout.Width=width;
        bool compact=!intro && narrow;
        Paper.Padding=intro ? new Thickness(25,20,25,22) :
            compact ? new Thickness(16,13,16,13) : new Thickness(21,17,21,17);
        Heading.FontSize=intro?24:compact?19:20;
        Heading.LineHeight=intro?31:compact?24:27;
        Body.LineHeight=compact?20:21;
        Body.Margin=new Thickness(0,compact?5:7,0,0);
        Meter.Margin=new Thickness(0,0,0,compact?6:10);
        Footer.Margin=new Thickness(0,compact?12:19,0,0);
        Callout.Measure(new Size(width,double.PositiveInfinity));
        double height=Callout.DesiredSize.Height;
        double left=(w-width)/2, top=(h-height)/2;
        side=Side.Center;
        if (!target.IsEmpty)
        {
            double cx=target.X+target.Width/2, cy=target.Y+target.Height/2;
            left=cx-width/2; top=cy-height/2;
            var preferred=Step switch {
                2 or 3 or 9 => Side.Left, 4 or 5=>Side.Above, 7=>Side.Right, _=>Side.Below
            };
            bool Fits(Side d) => d switch {
                Side.Above => target.Top-height-gap>=edge,
                Side.Below => h-target.Bottom-height-gap>=edge,
                Side.Left => target.Left-width-gap>=edge,
                Side.Right => w-target.Right-width-gap>=edge,
                _ => false
            };
            side=Fits(preferred)?preferred:
                new[] { Side.Below,Side.Above,Side.Left,Side.Right }.FirstOrDefault(Fits,preferred);
            switch(side)
            {
                case Side.Above: top=target.Top-gap-height;break;
                case Side.Below: top=target.Bottom+gap;break;
                case Side.Left: left=target.Left-gap-width;break;
                case Side.Right: left=target.Right+gap;break;
            }
        }
        left=Math.Clamp(left,edge,Math.Max(edge,w-width-edge));
        top=Math.Clamp(top,edge,Math.Max(edge,h-height-edge));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Snap(double n) => Math.Round(n*dpi)/dpi;
        CardBounds=new Rect(Snap(left),Snap(top),width,height);
        Canvas.SetLeft(Callout,CardBounds.X);
        Canvas.SetTop(Callout,CardBounds.Y);
        Pointer.Data=Notch(target);
    }

    Geometry? Notch(Rect target)
    {
        if (target.IsEmpty || side==Side.Center) return null;
        double w=CardBounds.Width, h=CardBounds.Height;
        double x=Math.Clamp(target.X+target.Width/2-CardBounds.X,23,w-23);
        double y=Math.Clamp(target.Y+target.Height/2-CardBounds.Y,23,h-23);
        var tip=new StreamGeometry();
        using (var g=tip.Open())
        {
            // The open base covers the panel's one-pixel stroke.
            (Point start, Point end, Point point)=side switch {
                Side.Above => (new Point(x-9,h-1),new Point(x+9,h-1),new Point(x,h+7)),
                Side.Below => (new Point(x-9,1),new Point(x+9,1),new Point(x,-7)),
                Side.Left => (new Point(w-1,y-9),new Point(w-1,y+9),new Point(w+7,y)),
                _ => (new Point(1,y-9),new Point(1,y+9),new Point(-7,y))
            };
            g.BeginFigure(start,true,false);
            g.LineTo(point,true,false);
            g.LineTo(end,true,false);
        }
        tip.Freeze();
        return tip;
    }
}
