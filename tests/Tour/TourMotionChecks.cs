using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace MaysaPad;

internal static partial class Verification
{
    // --verify-motion is a Debug-only diagnostic. Use an optimized Debug build
    // for before/after comparisons. All input goes to this temporary test window.
    internal static async void RunMotion(Application app)
    {
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        var root=Directory.CreateTempSubdirectory("MaysaPadMotion-");
        File.WriteAllText("result.txt","WPF motion trace\n");
        try
        {
            await ProfileTour(root.FullName);
            foreach(Window w in app.Windows.Cast<Window>().ToArray())w.Close();
            Report("PASS motion");
            app.Shutdown(0);
        }
        catch(Exception ex){Report(ex.ToString());app.Shutdown(1);}
        finally
        {
            if(root.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
               root.Name.StartsWith("MaysaPadMotion-",StringComparison.Ordinal)) root.Delete(true);
        }
    }

    static async Task ProfileTour(string root)
    {
        static double Median(double[] data,double rank=.5)=>data.Length==0?0:
            data.Order().ElementAt(Math.Clamp((int)Math.Ceiling(rank*data.Length)-1,0,data.Length-1));
        int cycles=int.TryParse(Environment.GetEnvironmentVariable("MP_LOOPS"),out var n)?Math.Clamp(n,1,10):2;
        var w=TourWindow(root,false);
        if(int.TryParse(Environment.GetEnvironmentVariable("MP_VIEW_WIDTH"),out var width))
        {
            w.Width=Math.Clamp(width,740,2560);
            w.Height=Math.Max(470,Math.Round(width*.59));
            w.UpdateLayout();
        }
        var g=w.Guide;
        g.TestMotion=true;
        await Settle(450);
        Report($"WPF Tier {RenderCapability.Tier>>16}, size {w.RenderSize}, DPI {VisualTreeHelper.GetDpi(w).PixelsPerInchX}, loops {cycles}");
        using var csv=new StreamWriter("motion.csv");
        using var frames=new StreamWriter("frames.csv");
        csv.WriteLine("pass,step,clickMs,firstMs,frames,duplicates,p50,p95,max,over25,over33,allocKB,gc0,elapsedMs");
        frames.WriteLine("pass,step,ms,renderMs,allocKB");
        for (int cycle=1;cycle<=cycles;cycle++)
        {
            for (int step=0;step<=10;step++)
            {
                var samples=new List<(double ms,double video,double kb)>(384);
                int duplicates=0;
                long memory=GC.GetAllocatedBytesForCurrentThread();
                int gc=GC.CollectionCount(0);
                var timer=new Stopwatch();
                void Sample(object? sender,EventArgs e)
                {
                    var t=((RenderingEventArgs)e).RenderingTime.TotalMilliseconds;
                    if (samples.Count!=0 && samples[^1].video==t){duplicates++;return;}
                    samples.Add((timer.Elapsed.TotalMilliseconds,t,(GC.GetAllocatedBytesForCurrentThread()-memory)/1024d));
                }
                CompositionTarget.Rendering+=Sample;
                timer.Start();
                if(step==0)w.StartTour();else Press(g.Next);
                var click=timer.Elapsed.TotalMilliseconds;
                while(g.Busy && timer.ElapsedMilliseconds<2400) await Task.Delay(15);
                CompositionTarget.Rendering-=Sample;
                timer.Stop();
                double kb=(GC.GetAllocatedBytesForCurrentThread()-memory)/1024d;
                int gen0=GC.CollectionCount(0)-gc;
                Assert(step==g.Step && !g.Busy && w.SilentTour,"Step did not settle "+step);
                var intervals=samples.Zip(samples.Skip(1),(a,b)=>b.ms-a.ms).ToArray();
                double first=samples.Count>0?samples[0].ms:0;
                var line=FormattableString.Invariant($"{cycle},{step},{click:F2},{first:F2},{samples.Count},{duplicates},{Median(intervals):F2},{Median(intervals,.95):F2},{Median(intervals,1):F2},{intervals.Count(v=>v>25)},{intervals.Count(v=>v>33.34)},{kb:F1},{gen0},{timer.Elapsed.TotalMilliseconds:F2}");
                csv.WriteLine(line);
                foreach(var sample in samples)
                    frames.WriteLine(FormattableString.Invariant($"{cycle},{step},{sample.ms:F3},{sample.video:F3},{sample.kb:F1}"));
                Report(line);
                await Task.Delay(step==0?450:190);
            }
            Press(g.Next);
            await Task.Delay(470);
            Assert(!g.IsVisible && !g.Busy && w.SilentTour,"Tour exit");
        }
        w.Close();
    }
}
