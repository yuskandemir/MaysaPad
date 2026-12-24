using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MaysaPad;

public partial class MainWindow
{
    private double probeFraction;
    private bool probeFromKeyboard;
    private Clip? dragClip;

    internal void ShowProbe(double fraction)
    {
        if(Overlay || selected==null || Scope.PlotHeight<1 || !double.IsFinite(fraction))return;
        DrawProbe(fraction,selected);
    }
    void DrawProbe(double fraction,Clip selected)
    {
        probeFraction=Math.Clamp(fraction,0,1);
        double x=Scope.XAt(probeFraction);
        ProbeTime.Text=TimeSpan.FromSeconds(probeFraction * selected.Seconds).ToString(Strings.TimeFormat);
        ProbeLabel.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double width=ProbeLabel.DesiredSize.Width;
        double offset=x+width+12<=Scope.ActualWidth ? x+8 : x-width-8;
        Canvas.SetLeft(ProbeLabel,Math.Clamp(offset,0,Math.Max(0,Scope.ActualWidth-width)));
        Canvas.SetLeft(ProbeLine,x);
        ProbeLine.Height=Scope.PlotHeight;
        if(ProbeOverlay.Visibility!=Visibility.Visible) {
            ProbeOverlay.Visibility=Visibility.Visible;
            if(!Touring) Fade(ProbeOverlay,0,1,85);
        }
    }
    internal void HideProbe()
    {
        if(ProbeOverlay==null)return;
        dragClip=null;
        if(AuditionArea.IsMouseCaptured)AuditionArea.ReleaseMouseCapture();
        probeFromKeyboard=false;
        ProbeOverlay.Visibility=Visibility.Collapsed;
    }
    void PointerProbe(object s,MouseEventArgs e)
    {
        probeFromKeyboard=false;
        ShowProbe(Scope.FractionAt(e.GetPosition(Scope).X));
    }
    void LeaveProbe(object s,MouseEventArgs e)
    {
        if(!AuditionArea.IsMouseCaptured && !probeFromKeyboard)HideProbe();
    }
    void GrabProbe(object s,MouseButtonEventArgs e)
    {
        if(selected==null||Overlay)return;
        AuditionArea.Focus();
        if(AuditionArea.CaptureMouse())dragClip=selected;
        PointerProbe(s,e);e.Handled=true;
    }
    void ReleaseProbe(object s,MouseButtonEventArgs e)
    {
        if(!AuditionArea.IsMouseCaptured)return;
        var item=dragClip;
        var point=e.GetPosition(Scope);
        PointerProbe(s,e);
        var progress=probeFraction;
        HideProbe();
        if(item!=null && item==selected && new Rect(Scope.RenderSize).Contains(point))AuditionAt(progress);
        e.Handled=true;
    }
    internal void AuditionAt(double fraction)
    {
        if(Overlay || selected==null || !double.IsFinite(fraction))return;
        double start=Math.Clamp(fraction*selected.Seconds,0,Math.Max(0,selected.Seconds-.05));
        Play(selected,true,previewStart:start);
    }
    void FocusProbe(object s,KeyboardFocusChangedEventArgs e)
    {
        if(Mouse.LeftButton==MouseButtonState.Pressed)return;
        probeFromKeyboard=true;
        ShowProbe(Scope.Progress);
    }
    void BlurProbe(object s,KeyboardFocusChangedEventArgs e)=>HideProbe();
    void KeyProbe(object s,KeyEventArgs e)
    {
        if(selected==null || Overlay || e.ReadModifiers()!=ModifierKeys.None)return;
        if(e.Key is Key.Space or Key.Enter){
            if(!e.IsRepeat){
                if(e.Key==Key.Space && previewing==selected){audio.StopPreview();Tick();}
                else AuditionAt(ProbeOverlay.IsVisible?probeFraction:0);
            }
            e.Handled=true;
            return;
        }
        if(e.Key is not(Key.Home or Key.End or Key.Left or Key.Right))return;
        double step=selected.Seconds>0 ? Math.Clamp(0.1/selected.Seconds,.01,.1) : .01;
        if(!ProbeOverlay.IsVisible)probeFraction=Scope.Progress;
        probeFromKeyboard=true;
        ShowProbe(e.Key switch {Key.Home=>0,Key.End=>1,Key.Left=>probeFraction-step,_=>probeFraction+step});
        e.Handled=true;
    }
}
