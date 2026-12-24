using System.Windows;
using System.Windows.Media;

namespace MaysaPad;

// The cable names stay fixed as the arrow shows the direction of the signal.
internal sealed class TourFlow : FrameworkElement
{
    static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(255,128,70));
    static readonly Pen Line = new(Accent,1.5) { StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round };
    static readonly Pen Track = new(new SolidColorBrush(Color.FromRgb(93,92,96)),1.5);
    double amount;
    internal double Amount { set {amount=value; InvalidateVisual();} }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth<12) return;
        double end=ActualWidth-2, y=ActualHeight/2;
        var start=new Point(2,y);
        var tip=new Point(end,y);
        var current=new Point(2+(end-2)*amount,y);
        dc.DrawLine(Track,start,tip);
        dc.DrawLine(Line,start,current);
        dc.DrawEllipse(Accent,null,start,2,2);
        if (amount<.96) dc.DrawEllipse(Accent,null,current,2.9,2.9);
        var pen=amount>.90?Line:Track;
        dc.DrawLine(pen,tip,new Point(end-5,y-4));
        dc.DrawLine(pen,tip,new Point(end-5,y+4));
    }
}

internal sealed class TourProgress : FrameworkElement
{
    double amount;
    internal double Amount
    {
        set
        {
            value=Math.Clamp(value,0,TourView.LastStep);
            if (amount == value) return;
            amount = value;
            InvalidateVisual();
        }
    }
    static readonly Brush Empty = new SolidColorBrush(Color.FromRgb(76, 76, 80));
    static readonly Brush Filled = new SolidColorBrush(Color.FromRgb(255, 128, 70));
    protected override void OnRender(DrawingContext dc)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Snap(double v)=> Math.Round(v*dpi)/dpi;
        var pitch=(ActualWidth+4)/TourView.LastStep;
        var height=Snap(3);
        for (int i=0;i<TourView.LastStep;i++)
        {
            var x=Snap(pitch*i);
            var width=Snap(pitch*(i+1)-4)-x;
            if (width <= 0) continue;
            var segment=new Rect(x,Snap((ActualHeight-height)/2),width,height);
            dc.DrawRoundedRectangle(Empty,null,segment,height/2,height/2);
            segment.Width=Snap(width*Math.Clamp(amount-i,0,1));
            if (segment.Width>0) dc.DrawRoundedRectangle(Filled,null,segment,height/2,height/2);
        }
    }
}

// Decorative ink, fully static after the short welcome transition.
internal sealed class TourSignature : FrameworkElement
{
    double phase;
    internal double Phase
    {
        set
        {
            if (phase==value) return;
            phase=value;
            InvalidateVisual();
        }
    }
    static readonly int[] Profile = [9,15,22,13,9,7,11,8,6,4,3,5,9,15,11,6,4,6,3,2,4,6,4,2,2,3,2,1,1,1,1];
    static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(255,111,51));
    protected override void OnRender(DrawingContext dc)
    {
        double cx=ActualWidth/2, cy=ActualHeight/2;
        double spacing=Math.Min(5, (cx-37)/Profile.Length);
        for (int i=0;i<Profile.Length && spacing>2;i++)
        {
            var p=(double)i/Profile.Length;
            var t=Math.Clamp((phase-.55*p)/.45,0,1);
            var h=1+(Profile[i]-1)*(1-Math.Pow(1-t,3)+.25*Math.Sin(Math.PI*t));
            dc.PushOpacity(t*(.9-.71*p));
            var x=37+i*spacing;
            dc.DrawRoundedRectangle(Ink,null,new Rect(cx+x-1,cy-h,2,2*h),1,1);
            dc.DrawRoundedRectangle(Ink,null,new Rect(cx-x-1,cy-h,2,2*h),1,1);
            dc.Pop();
        }
    }
}
