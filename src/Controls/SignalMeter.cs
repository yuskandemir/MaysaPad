using System.Windows;
using System.Windows.Media;
namespace MaysaPad;

// 24 segments at 2 dB per segment. Input comes from the audio mixer's peak detector.
// No animation loop runs while stopped. A short held peak makes transients readable.
public sealed class SignalMeter : FrameworkElement
{
    const int Segments=24;
    static readonly Brush Unlit=Ink(69,69,71),Signal=Ink(204,206,201),
        Strong=Ink(255,146,83),Limit=Ink(255,102,66),Hold=Ink(249,243,231);
    static Brush Ink(byte r, byte g, byte b)
    {
        var brush=new SolidColorBrush(Color.FromRgb(r,g,b));
        brush.Freeze();return brush;
    }
    int lit,peak;
    long lastHeld;
    internal static int Count(double amplitude)
    {
        if(!double.IsFinite(amplitude) || amplitude<=0)return 0;
        double dB=20*Math.Log10(Math.Min(1,amplitude));
        return Math.Clamp((int)Math.Ceiling((48+dB)*.5),0,Segments);
    }
    internal void Read(double amplitude,bool reset=false)
    {
        int bars=reset?0:Count(amplitude);
        int mark=peak;
        if(reset || bars>=peak || Environment.TickCount64-lastHeld>=420){
            mark=bars;
            lastHeld=Environment.TickCount64;
        }
        if(bars==lit && mark==peak)return;
        lit=bars;peak=mark;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        var dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
        double unit=ActualWidth/Segments;
        double gap=Math.Max(1,Math.Round(1.5*dpi))/dpi;
        for(int i=0;i<Segments;i++) {
            double x=Math.Round(unit*i*dpi)/dpi;
            double w=Math.Round(unit*(i+1)*dpi)/dpi-gap-x;
            Brush color=i<lit ? (i>=22 ? Limit : i>=18 ? Strong : Signal) : i==peak-1 ? Hold : Unlit;
            if(w>0)dc.DrawRectangle(color,null,new Rect(x,0,w,ActualHeight));
        }
    }
}
