using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MaysaPad;

internal static partial class Verification
{
    internal static async void RunTour(Application app)
    {
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        File.WriteAllText("result.txt","MaysaPad · Quick tour\n");
        app.DispatcherUnhandledException+=(_,ev)=>{
            Report(ev.Exception.ToString());
            ev.Handled=true;
            app.Shutdown(1);
        };
        var scratch=Directory.CreateTempSubdirectory("MaysaPadTour-");
        try
        {
            if (Environment.GetEnvironmentVariable("MP_LANGUAGE_ONLY")=="1")
                await LanguageChecks(scratch.FullName);
            else if(Environment.GetEnvironmentVariable("MP_ROUTE_ONLY")=="1")
                await AutomaticAudioChecks(scratch.FullName);
            else if(Environment.GetEnvironmentVariable("MP_RESTART_ONLY")=="1")
                await RestartChecks();
            else if(Environment.GetEnvironmentVariable("MP_TOUR_RENDER")=="stills")
                await RenderStills(scratch.FullName);
            else if(Environment.GetEnvironmentVariable("MP_TOUR_RENDER")=="1")
                await RenderTour(scratch.FullName);
            else await TourChecks(scratch.FullName);
            Report("PASS tour");
            app.Shutdown(0);
        }
        catch(Exception error)
        {
            Report(error.ToString());
            app.Shutdown(1);
        }
        finally
        {
            foreach(Window window in app.Windows.Cast<Window>().ToArray()) window.Close();
            if(scratch.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                scratch.Name.StartsWith("MaysaPadTour-",StringComparison.Ordinal)) scratch.Delete(true);
        }
    }

    static MainWindow TourWindow(string root,bool auto = true)
    {
        var w=new MainWindow(root,true) {
            ShowInTaskbar=false,ShowActivated=false,Left=-12000,Top=-12000,
            WindowStartupLocation=WindowStartupLocation.Manual
        };
        if (auto) w.OfferTour();
        w.Show();
        return w;
    }

    static void TourLayout(MainWindow w, int step, string id)
    {
        w.UpdateLayout();
        var g=w.Guide;
        var card=g.CardBounds;
        var lens=g.Aperture;
        var label=$"{id} #{step:D2} {g.Heading.Text} | {g.RenderSize} | {card} | {lens}";
        Assert(g.Step==step && g.IsVisible && !g.Busy && g.Callout.Opacity==1,"Step "+label);
        Assert(new Rect(g.RenderSize).Contains(card),"Offscreen "+label);
        Assert(!card.IntersectsWith(lens),"Card covers lens "+label);
        Assert(g.Next.IsVisible && (step==0 || g.Back.IsVisible),"Navigation "+label);
        Assert(g.NextText.Text==(step==0?"Get started":step==10?"Finish":"Next"),"Action "+label);
        Assert(g.Body.ActualHeight>24 && g.Body.ActualHeight<145,"Explanation "+label);
        Assert(Math.Abs(g.Callout.ActualHeight-card.Height)<2,$"Card bounds {g.Callout.RenderSize} desired {g.Callout.DesiredSize} "+label);
        Assert(!w.Surface.IsHitTestVisible && !w.Deck.IsHitTestVisible,"Surface must be isolated "+label);
        if(step>0)
        {
            Assert(!lens.IsEmpty && lens.Width>28 && lens.Height>=30,"Lost target "+label);
            var hit=w.InputHitTest(g.TranslatePoint(new Point(lens.X+lens.Width/2,lens.Y+lens.Height/2),w));
            Assert(hit is DependencyObject obj && (g==obj || g.IsAncestorOf(obj)), "Spotlight click-through "+label);
        }
        Assert(w.TourDrawer.IsVisible==(step is 2 or 3 or 9),"Sheet visibility "+label);
        if(step is 2 or 3) Assert(w.TourDrawer.Child is SettingsWindow,"Route sheet "+label);
        if(step==9) Assert(w.TourDrawer.Child is EditWindow,"Editor "+label);
        foreach(var b in new[]{g.Back,g.Skip,g.Next}.Where(x=>x.IsVisible))
        {
            var br=b.TransformToAncestor(g).TransformBounds(new Rect(b.RenderSize));
            Assert(card.Contains(br), "Button placement "+label);
            var hit=w.InputHitTest(b.TranslatePoint(new Point(b.ActualWidth/2,b.ActualHeight/2),w));
            Assert(hit is DependencyObject el && (el==b || b.IsAncestorOf(el)),"Unreachable "+label);
        }
        if(g.Skip.IsVisible && g.Back.IsVisible)
            Assert(g.Skip.TranslatePoint(new Point(g.Skip.ActualWidth,0),g).X+2 < g.Back.TranslatePoint(new Point(),g).X,
                "Buttons overlap "+label);
    }

    static async Task TourChecks(string root)
    {
        var libraryPath=Path.Combine(root,"Welcome");
        var marker=Path.Combine(libraryPath,"tour-v1.seen");
        var first=TourWindow(libraryPath);
        await Settle(850);
        var g=first.Guide;
        Assert(!File.Exists(marker) && g.IsVisible,"First run without acknowledgment");
        Capture(first,"tour-00");
        TourLayout(first,0,"First");
        g.TestMotion=true;
        for(int n=1;n<=10;n++)
        {
            Press(g.Next);
            for (int frame=0;frame<=10;frame++)
            {
                g.Sample(frame/10d);
                first.UpdateLayout();
                Assert(double.IsFinite(g.CardShift.X) && double.IsFinite(g.CardShift.Y) && g.CardScale.ScaleX>0,"Finite animation");
                if(n==1 && frame==5) Capture(first,"tour-half");
                if(n is 2 or 9 && frame==3)
                {
                    Assert(!first.TourEntry(n).IsEmpty, "Panel trigger visible "+n);
                    Capture(first,$"tour-entry-{n}");
                }
            }
            g.CompleteFrame();
            await Settle(170);
            g.SampleDetail(1);
            Capture(first,"tour-"+n.ToString("00"));
            TourLayout(first,n,"Base");
            Report($"  {g.Current.Text} {g.Heading.Text}   {g.CardBounds}   {g.Aperture}");
        }
        Assert(!File.Exists(marker),"Seen marker before Finish");
        Press(g.Next);
        await Settle(420);
        Assert(!g.IsVisible && first.Surface.IsHitTestVisible && File.Exists(marker),"Finish and save");
        first.Close();

        var w=TourWindow(libraryPath);
        await Settle(210);
        g=w.Guide;
        Assert(!g.IsVisible && w.Rows.Items.Count==3,"No automatic replay");
        Press(w.PrefsButton);
        await Settle(260);
        var original=(SettingsWindow)w.Drawer.Child;
        var modified=original.Gain.Value=32;
        Capture(w,"tour-replay");
        g.TestMotion=false;
        Press(original.ReplayTour);
        TourLayout(w,0,"Replay");
        KeyDown(g.Next,Key.Right);
        KeyDown(g.Next,Key.Right);
        TourLayout(w,2,"Replay");
        Assert(w.TourDrawer.Child!=original,"Uncommitted settings isolated");
        KeyDown(g.Next,Key.Left);
        KeyDown(g.Next,Key.Escape);
        Assert(!g.IsVisible && w.Drawer.Child==original && original.Gain.Value==modified && w.DrawerLayer.IsVisible,
            "Restore unsaved preferences");
        Press(FindAction(original,"Cancel"));
        await Settle(230);
        Report("PASS first launch, animated transitions, completion, replay, unsaved preferences and Esc");
        var originalDpi=VisualTreeHelper.GetDpi(w);
        int layouts=0;
        foreach(var size in new[]{new Size(740,470),new Size(1020,598),new Size(1348,780)})
        {
            w.Width=size.Width;w.Height=size.Height;
            w.UpdateLayout();
            await Settle(75);
            foreach(var scale in new[]{1,1.25,1.5,1.75,2d})
            {
                VisualTreeHelper.SetRootDpi(w,new DpiScale(scale,scale));
                w.InvalidateMeasure();
                w.UpdateLayout();
                await Settle(60);
                string id=$"{(int)size.Width}-{(int)(100*scale)}";
                Assert(Math.Abs(VisualTreeHelper.GetDpi(w).DpiScaleX-scale)<.01,"DPI "+id);
                w.StartTour();
                for(int n=0;n<=10;n++)
                {
                    if(n>0) Press(g.Next);
                    w.UpdateLayout();
                    if(size.Width==740 && (scale==1 || scale==1.75) ||
                        size.Width==1348 && scale==1 && n is 1 or 2 or 5 or 6 or 9)
                    {
                        if(n==9) await Settle(210);
                        Capture(w,$"tour-{id}-{n:D2}");
                    }
                    TourLayout(w,n,id);
                    layouts++;
                }
                for(int n=9;n>=0;n--)
                {
                    Press(g.Back);
                    TourLayout(w,n,id+" reverse");
                    layouts++;
                }
                Press(g.Skip);
                Assert(!g.IsVisible && w.Surface.IsHitTestVisible,"End "+id);
            }
        }
        Report($"PASS {layouts} forward and reverse layouts at 740×470, 1020×598, 1348×780 and 100/125/150/175/200% WPF scale");

        VisualTreeHelper.SetRootDpi(w,originalDpi);
        w.Width=1020;w.Height=598;
        w.UpdateLayout();
        await Settle(85);
        var selection=w.Rows.SelectedItem;
        w.Search.Text="no matches";
        Assert(w.Rows.SelectedItem==null,"Fixture has no search results");
        w.StartTour();
        for(int n=1;n<=9;n++) KeyDown(g.Next,Key.Right);
        TourLayout(w,9,"Search");
        KeyDown(g.Next,Key.Escape);
        Assert(w.Search.Text=="no matches" && w.Rows.SelectedItem==null,"Restore filter");
        w.Search.Clear();
        Assert(w.Rows.SelectedItem==selection,"Preserved selection");
        Press(w.Favorites);
        w.StartTour();
        for(int n=0;n<7;n++)Press(g.Next);
        Press(g.Skip);
        Assert(!w.Rows.IsVisible && w.EmptyState.IsVisible,"Restore empty favorites");
        Press(w.AllClips);
        g.TestMotion=true;
        w.StartTour();
        g.CompleteFrame();
        for (int n=0;n<24;n++) Press(g.Next);
        Assert(g.Step==1 && g.Busy,"Repeated input coalesced");
        g.Sample(.83);
        for (int n=0;n<20;n++) Press(g.Next);
        Assert(g.Step==1 && g.Busy,"Late repeated input never snaps to next page");
        g.CompleteFrame();
        Assert(g.Step==2 && g.Busy,"One buffered press starts at completion");
        g.Sample(.91);
        Press(g.Back);
        Assert(g.Step==2 && g.Busy,"Back also waits for the sheet animation");
        g.CompleteFrame();
        Assert(g.Step==1 && g.Busy,"Buffered back resolves exactly once");
        g.Sample(.88);
        Press(g.Next);
        KeyDown(g.Next,Key.F,ModifierKeys.Control);
        KeyDown(g.Next,Key.F2);
        KeyDown(g.Next,Key.Space);
        Assert(!w.Search.IsKeyboardFocusWithin && !w.DrawerLayer.IsVisible && !w.StopButton.IsEnabled,"No keys leak");
        KeyDown(g.Next,Key.Escape);
        g.CompleteFrame();
        Assert(!g.IsVisible && !g.Busy && w.Surface.IsHitTestVisible,"Interrupted transition");
        Report("PASS buffered next / back, burst coalescing and skip while a request is queued");
        w.Close();
        Report("PASS filtered views, empty favorites, keyboard, repeated clicks, mid-animation exit");
        var emptyPath=Path.Combine(root,"Empty");
        using (var db=new Library(emptyPath)) foreach (var clip in db.Load()) db.Remove(clip);
        w=TourWindow(emptyPath);
        g=w.Guide;
        g.TestMotion=false;
        g.CompleteFrame();
        for(int n=0;n<=10;n++)
        {
            if(n>0) Press(g.Next);
            TourLayout(w,n,"Empty");
            if(n==6)Capture(w,"tour-example");
        }
        Press(g.Next);
        Assert(w.Rows.Items.Count==0 && !w.Display.IsVisible && w.LibraryIllustration.IsVisible,"Remove example");
        w.Close();
        using (var db=new Library(emptyPath)) Assert(db.Load().Count==0,"Example not persisted");
        Report("PASS empty library, temporary illustration and removal from view without writing a clip");
        await TourEdgeChecks(root);
    }
}
