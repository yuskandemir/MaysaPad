using System.Windows;
using System.Windows.Media;
namespace MaysaPad;

// The slider handle center travels between x=7 and width-7. Draw the scale on
// that exact interval so the 100% reference stays under the handle at any DPI.
public sealed class GainScale : FrameworkElement
{
    static readonly Brush Line=Create(126,126,129);
    static readonly Brush Major=Create(178,177,175);
    static readonly Brush Unity=Create(255,141,86);
    static Brush Create(byte r,byte g,byte b)
    {
        var ink=new SolidColorBrush(Color.FromRgb(r,g,b));
        ink.Freeze();return ink;
    }
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi,newDpi);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        if(ActualWidth<=14)return;
        var scale=VisualTreeHelper.GetDpi(this);
        double width=Math.Max(1,Math.Round(scale.DpiScaleX))/scale.DpiScaleX;
        for(int i=0;i<=15;i++) {
            double x=7+(ActualWidth-14)*i/15d;
            x=Math.Round((x-width/2)*scale.DpiScaleX)/scale.DpiScaleX;
            double height=Math.Round((i%5==0?5:2.5)*scale.DpiScaleY)/scale.DpiScaleY;
            dc.DrawRectangle(i==10?Unity:i%5==0?Major:Line,null,new Rect(x,0,width,height));
        }
    }
}
