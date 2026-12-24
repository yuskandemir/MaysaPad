using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MaysaPad;

public partial class TourView : UserControl
{
    internal const int LastStep=10;
    MainWindow? owner;
    TourPage page;
    int previous,shown;
    Rect origin=Rect.Empty,entry=Rect.Empty;
    double duration;
    bool opening,leaving,changingPanel,subscribed;
    TimeSpan lastFrame, firstFrame;
    int queuedDirection;
    double phase;
    readonly DispatcherTimer fallback=new(DispatcherPriority.Background);
    internal int Step { get; private set; }
    internal bool Busy => subscribed;
#if DEBUG
    internal bool? TestMotion {get;set;}
    internal double TransitionMilliseconds => duration;
    internal void Sample(double fraction)=>Frame(fraction);
    internal void SampleDetail(double fraction)
    {
        BeginAnimation(DetailProperty,null);
        DrawDetail(fraction);
    }
    internal void CompleteFrame() {if (Busy) Settle();}
    internal bool Motion => TestMotion ?? (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
#else
    internal bool Motion => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
#endif
    static bool HasSheet(int n)=>n is 2 or 3 or 9;

    public TourView()
    {
        InitializeComponent();
        SizeChanged+=(_,_)=>RefreshPlacement();
        // WPF sometimes resolves fallback glyphs or inline wrapping one layout
        // pass after Measure. Anchor to the rendered text, including at high DPI.
        Callout.SizeChanged+=(_,e)=>{
            if (owner!=null && shown==Step && Math.Abs(CardBounds.Height-e.NewSize.Height)>1)
                Reflow();
        };
        IsVisibleChanged+=(_,_)=>{if (!IsVisible && Busy) Settle();};
        fallback.Tick+=(_,_)=>Settle();
        PreviewMouseMove+=(_,e)=>{
            if (owner == null || Busy || Step!=6) return;
            var point=e.GetPosition(owner.Scope);
            if (!new Rect(owner.Scope.RenderSize).Contains(point)) {Cursor=null;return;}
            BeginAnimation(DetailProperty,null);
            Cursor=Cursors.Cross;
            owner.TourProbe(owner.Scope.FractionAt(point.X));
        };
    }

    internal void Begin(MainWindow window)
    {
        owner=window;
        queuedDirection=0;
        Step=previous=shown=0;
        opening=true;
        changingPanel=leaving=false;
        origin=entry=Rect.Empty;
        page=owner.PrepareTourPage(0);
        UpdateLayout();
        SetText();
        LayoutUpdated+=CheckAnchor;
        Animate(520);
        Next.Focus();
    }

    void NextClick(object sender,RoutedEventArgs e)=>Move(1);
    void BackClick(object sender,RoutedEventArgs e)=>Move(-1);
    void SkipClick(object sender,RoutedEventArgs e)=>Exit();

    internal void HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.F4) return;
        if (e.Key == Key.Tab && (e.ReadModifiers() & ~ModifierKeys.Shift) == 0) return;
        e.Handled=true;
        if (e.IsRepeat || leaving) return;
        if (e.Key==Key.Escape) {Exit();return;}
        if (e.ReadModifiers()!=ModifierKeys.None) return;
        if (e.Key==Key.Left) Move(-1);
        else if (e.Key==Key.Right) Move(1);
        else if (e.Key is Key.Enter or Key.Space)
        {
            if (Skip.IsKeyboardFocusWithin) Exit();
            else if (Back.IsKeyboardFocusWithin) Move(-1);
            else Move(1);
        }
    }

    void Move(int direction)
    {
        if (owner == null || leaving || Step+direction<0) return;
        if (Busy)
        {
            if (!opening)
            {
                // Never snap the pointer or panel to the end just to accept
                // another press. Coalesce early repeats and buffer one intent.
                if (phase>=.72) queuedDirection=direction;
                return;
            }
            Settle();
        }
        if (Step+direction>LastStep) {Exit();return;}
        ClearDetail();
        previous=Step;
        Step+=direction;
        origin=FocusBounds;
        page=owner.PrepareTourPage(Step);
        changingPanel=HasSheet(Step)!=HasSheet(previous);
        entry=changingPanel && HasSheet(Step) && Motion?owner.TourEntry(Step):Rect.Empty;
        if (HasSheet(Step)) owner.SetTourPanel(Step);
        FocusBounds=owner.TourTarget(Step);
        Animate(!entry.IsEmpty?745:changingPanel?480:410);
    }

    void Exit()
    {
        if (owner == null || leaving) return;
        queuedDirection=0;
        if (Busy) Settle();
        ClearDetail();
        leaving=true;
        Animate(185);
    }

    void SetText()
    {
        if (owner == null) return;
        shown=Step;
        var intro=Step==0;
        Brand.Visibility=intro?Visibility.Visible:Visibility.Collapsed;
        Heading.Text=page.Title;
        Body.Inlines.Clear();
        var parts=page.Text.Split('*');
        for(int i=0;i<parts.Length;i++)
        {
            var span=new Run((i&1)==0 ? parts[i] : parts[i].Replace(' ','\u00A0'));
            if ((i & 1)!=0) {span.FontWeight=FontWeights.SemiBold;span.Foreground=Foreground;}
            Body.Inlines.Add(span);
        }
        Connection.Visibility=page.ShowCable?Visibility.Visible:Visibility.Collapsed;
        Flow.Amount=Motion?0:1;
        Command.Text=page.Action??"";
        Caps.Children.Clear();
        bool shortcut=!string.IsNullOrWhiteSpace(page.Shortcut);
        Keys.Visibility=shortcut?Visibility.Visible:Visibility.Collapsed;
        if (shortcut)
            ShortcutField.FillCaps(Caps,page.Shortcut!.Split('+',StringSplitOptions.RemoveEmptyEntries).Select(Shortcuts.Label));
        Heading.TextAlignment=Body.TextAlignment=intro?TextAlignment.Center:TextAlignment.Left;
        Current.Text=Step.ToString("00");
        NextText.Text=intro?Strings.Get("GetStarted"):Step==LastStep?Strings.Get("Finish"):Strings.Get("Next");
        Forward.Visibility=Step==LastStep?Visibility.Collapsed:Visibility.Visible;
        Back.Visibility=intro?Visibility.Collapsed:Visibility.Visible;
        Skip.Visibility=Step==LastStep?Visibility.Collapsed:Visibility.Visible;
        AutomationProperties.SetName(Next, NextText.Text);
        string description=$"{Step} / {LastStep}. {page.Title}. {string.Concat(parts)}";
        if (shortcut) description+=$" {page.Action}, {page.Shortcut}.";
        AutomationProperties.SetName(this,description);
        AutomationProperties.SetHelpText(Next,description);
        if (intro || !Back.IsKeyboardFocusWithin) Next.Focus();
        Reflow();
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal void DevicesReady()
    {
        if (owner==null || Busy || leaving || Step is not (2 or 3)) return;
        page=owner.PrepareTourPage(Step);
        SetText();
        Flow.Amount=1;
        Frame(1);
    }

    // A single time base keeps the lens, sheet, progress, pointer and copy in
    // sync, even if rendering stalls. No animations run while reading a page.
    void Animate(double milliseconds)
    {
        duration=milliseconds;
        if (!Motion) {Settle();return;}
        lastFrame=TimeSpan.MinValue;
        subscribed=true;
        CompositionTarget.Rendering+=OnFrame;
        fallback.Interval=TimeSpan.FromMilliseconds(duration+170);
        fallback.Start();
        Frame(0);
    }

    void OnFrame(object? sender,EventArgs e)
    {
        var now=((RenderingEventArgs)e).RenderingTime;
        if (now<=lastFrame) return;
        if (lastFrame==TimeSpan.MinValue) firstFrame=now;
        lastFrame=now;
        // WPF can issue consecutive callbacks only microseconds apart after
        // idle. Interpolate at their presentation times, not the callback time.
        var p=(now-firstFrame).TotalMilliseconds/duration;
        if (p>=1 || !Motion) Settle();
        else Frame(p);
    }

    void StopAnimation()
    {
        if (subscribed) CompositionTarget.Rendering-=OnFrame;
        subscribed=false;
        fallback.Stop();
    }

    void Settle()
    {
        StopAnimation();
        if (owner == null) return;
        if (leaving)
        {
            var host=owner;
            Shutdown();
            host.EndTour();
            return;
        }
        Frame(1);
        if (changingPanel && !HasSheet(Step)) owner.SetTourPanel(Step);
        opening=changingPanel=false;
        previous=Step;
        origin=FocusBounds;
        entry=Rect.Empty;
        var direction=queuedDirection;
        queuedDirection=0;
        if (direction!=0 && IsVisible) { Move(direction); return; }
        owner.WarmTourPage(Step);
        if (page.ShowCable || Step==6 || Keys.IsVisible)
        {
            DrawDetail(Motion?0:1);
            if (Motion) BeginAnimation(DetailProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(Step==6?980:620)){
                FillBehavior=FillBehavior.Stop
            });
        }
    }

    static readonly DependencyProperty DetailProperty=DependencyProperty.Register("Detail",
        typeof(double),typeof(TourView),new PropertyMetadata(1d,(o,e)=>((TourView)o).DrawDetail((double)e.NewValue)));

    // These cues are visual only. They never drive a transport, an input
    // device, a shortcut registration, or a change to the user's settings.
    void DrawDetail(double t)
    {
        if (owner==null || leaving) return;
        if (page.ShowCable) Flow.Amount=Smooth(t);
        if (Step==6) owner.TourProbe(.12+.31*Smooth(t));
        if (Keys.IsVisible)
        {
            int n=0,count=Caps.Children.OfType<Border>().Count();
            foreach(var cap in Caps.Children.OfType<Border>())
            {
                double p=Unit((t-n++*.52/Math.Max(1,count-1))/.48);
                double press=Math.Sin(Math.PI*p);
                if (cap.RenderTransform is not TranslateTransform offset)
                    cap.RenderTransform=offset=new TranslateTransform();
                offset.Y=1.5*press;
                cap.Opacity=1-.24*press;
            }
        }
    }

    void ClearDetail()
    {
        BeginAnimation(DetailProperty,null);
        if (Step==6) owner?.TourProbe(null);
        Cursor=null;
    }

    internal void Shutdown()
    {
        queuedDirection=0;
        StopAnimation();
        LayoutUpdated-=CheckAnchor;
        ClearDetail();
        Light.Clear();
        owner=null;
    }

    // The settings and edit sheets can reflow inside a fixed-size window
    // after their own SizeChanged handlers. Re-anchor once that pass completes.
    void CheckAnchor(object? sender,EventArgs e)
    {
        if (owner==null || Step==0 || Busy || shown!=Step || leaving || !IsVisible) return;
        if (FocusBounds!=owner.TourTarget(Step)) RefreshPlacement();
    }

    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi,newDpi);
        if (owner!=null) Dispatcher.BeginInvoke(RefreshPlacement,DispatcherPriority.Loaded);
    }

    void RefreshPlacement()
    {
        if (owner==null || leaving) return;
        if (!entry.IsEmpty) entry=owner.TourEntry(Step);
        Reflow();
        if (!Busy)
        {
            Frame(1);
            if (Step==6) DrawDetail((double)GetValue(DetailProperty));
        }
    }

    static double Unit(double value)=>Math.Clamp(value,0,1);
    static double Out(double t)=>1-Math.Pow(1-Unit(t),3);
    static double Smooth(double t) { t=Unit(t);return t*t*(3-2*t); }
    static double Mix(double a,double b,double f)=>a+(b-a)*f;
    static Rect Travel(Rect a,Rect b,double t)
    {
        if (b.IsEmpty) return a;
        if (a.IsEmpty || t>=1) return b;
        // Retract a wide highlight before crossing the screen. The aperture
        // follows the centres and grows into its final shape on approach.
        var weight=1-.28*4*t*(1-t);
        var w=Mix(a.Width,b.Width,t)*weight;
        var h=Mix(a.Height,b.Height,t)*weight;
        return new Rect(Mix(a.Left+a.Width/2,b.Left+b.Width/2,t)-w/2,
                        Mix(a.Top+a.Height/2,b.Top+b.Height/2,t)-h/2,w,h);
    }

    void Frame(double t)
    {
        phase=t;
        if (owner == null) return;
        if (leaving)
        {
            Callout.IsHitTestVisible=false;
            double fade=1-Smooth(t);
            Light.SetFrame(owner.Surface,FocusBounds,8,Mix(1,Zoom(Step),fade),fade,0,(Step==0?.74:.655)*fade);
            Callout.Opacity=fade;
            CardShift.Y=5*t;
            if (HasSheet(Step)) Panel(fade);
            return;
        }
        bool viaButton=!entry.IsEmpty;
        if (viaButton && t<.42)
        {
            Panel(0);
            var fly=Smooth((t-.085)/.195);
            var arrived=Unit((t-.28)/.14);
            double zoom=1+(Zoom(previous)-1)*(1-Smooth(t/.085))+.16*Smooth(arrived);
            double bright=1-.68*4*fly*(1-fly);
            Light.SetFrame(owner.Surface,Travel(origin,entry,fly),8,zoom,bright,
                Math.Sin(Math.PI*arrived),.655);
            Callout.Opacity=1-Smooth(t/.13);
            Callout.IsHitTestVisible=false;
            CardShift.Y=-5*(1-Callout.Opacity);
            return;
        }
        if (viaButton) t=Unit((t-.42)/.58);
        if (changingPanel) Panel(HasSheet(Step)?Out((t-.10)/.52):1-Smooth(t/.44));
        if (Step!=shown && (t>=.215 || viaButton)) SetText();

        var move=Smooth((t-.185)/.525);
        var target=Travel(viaButton?entry:origin,FocusBounds,move);
        var moving=previous!=Step;
        double focus=Step==0 ? 1-Smooth(t/.42) : previous==0 ? Smooth((t-.14)/.45)
            : moving ? 1-.68*4*move*(1-move) : 1;
        // Sample only a stationary control. In transit the native surface is
        // visible through an aperture; no live magnification of a moving tree.
        var departure=(viaButton?1.16:Zoom(previous))-1;
        double settle=Smooth((t-.71)/.29);
        double scale=!moving ? Zoom(Step) : 1+departure*(1-Smooth(t/.185))+(Zoom(Step)-1)*settle;
        var pulse=moving && Step!=0 ? Smooth((t-.66)/.07)*(1-settle) : 0;
        double shade=opening ? .74*Out(t/.72) : Mix(previous==0?.74:.655,Step==0?.74:.655,move);
        Light.SetFrame(owner.Surface,target,8,scale,focus,pulse,shade,settled:t>=1);

        bool old=shown!=Step;
        double appear=opening ? Out((t-.08)/.83) : old ? 1-Smooth(t/.205) : Out((t-.36)/.64);
        Callout.Opacity=appear;
        Callout.IsHitTestVisible=appear>.75;
        var size=1-(1-appear)*(Step==0?.051:.021);
        CardScale.ScaleX=CardScale.ScaleY=size;
        var shift=(1-appear)*(old?-6:12);
        CardShift.X=side switch {Side.Left=>shift,Side.Right=>-shift,_=>0};
        CardShift.Y=side switch {Side.Above=>shift,Side.Below=>-shift,Side.Center=>shift,_=>0};
        Track.Amount=Mix(previous,Step,Smooth((t-.35)/.64));
        if (shown==0)
        {
            var reveal=opening?t:old?1:Unit((t-.32)/.68);
            Signature.Phase=reveal;
            LogoScale.ScaleX=LogoScale.ScaleY=.85+.15*Out(reveal*1.6);
        }
    }

    void Panel(double amount)
    {
        if (owner == null) return;
        owner.TourDrawer.Opacity=amount;
        owner.TourSlide.X=(1-amount)*62;
    }
}
