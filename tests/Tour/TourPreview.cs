using System.Windows;
using System.Windows.Media;

namespace MaysaPad;

public partial class MainWindow
{
    internal bool TourUsesSampleDevices => tourSnapshot != null && deviceRead?.IsCompletedSuccessfully == true &&
        ReferenceEquals(tourSnapshot,deviceRead.Result) && tourSnapshot.Inputs[0].Id=="usb" && tourSnapshot.Outputs[0].Id=="hp";

    // Supply device names before the first frame, including the animated
    // opening of the panel. Never include the host's device list in a demo.
    internal void UseDemoDevices()
    {
        if (!testing) throw new InvalidOperationException("A demo needs an isolated window.");
        deviceRead = Task.FromResult(new AudioSnapshot {
            Inputs = [new("usb", "Microphone (USB Audio Device)", false, true),
                      new("in", "CABLE Output (VB-Audio)", true, false)],
            Outputs = [new("hp", "Speakers (USB Audio Device)", false, true),
                       new("out", "CABLE Input (VB-Audio)", true, false)]
        });
        lastQuery = Environment.TickCount64;
    }
}

// Optional deterministic screenshot sequence from the live WPF controls. Debug only.
// No screen capture: it cannot include a user's desktop, clips or microphone.
internal static partial class Verification
{
    // Display-mode glyphs are hinted for desktop DPI. Reformat them for
    // the export resolution, including at fractional display scales.
    static void PrepareForExport(Window window,double scale)
    {
        TextOptions.SetTextFormattingMode(window,TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(window,TextRenderingMode.Grayscale);
        TextOptions.SetTextHintingMode(window,TextHintingMode.Fixed);
        VisualTreeHelper.SetRootDpi(window,new DpiScale(scale,scale));
    }

    // Render the normal library with example assignments and a static meter.
    // No sender, device or global keyboard hook is created for the illustration.
    static async Task RenderLibraryDemo(string root)
    {
        var w=TourWindow(Path.Combine(root,"Demo"),false);
        try
        {
            PrepareForExport(w,2);
            w.InvalidateMeasure();
            w.UpdateLayout();
            await Settle(550);
            var clips=w.Rows.Items.Cast<Clip>().ToArray();
            clips[0].Favorite=true;
            for (int i=0;i<clips.Length;i++) clips[i].Hotkey="F"+(6+i);
            w.ShowRouting(true,false);
            w.InputLevel.Read(.12);
            w.OutputLevel.Read(.66);
            await Settle(300);
            w.Scope.Progress=1.13/clips[0].Seconds;
            w.Clock.Text=TimeSpan.FromSeconds(1.13).ToString(Strings.TimeFormat);
            w.PlayingIcon.Visibility=Visibility.Visible;
            w.PlayingIcon.Data=(Geometry)w.FindResource("ISend");
            w.Playing.Text=Strings.Get("Sending");
            w.StopButton.IsEnabled=true;
            w.UpdateLayout();
            Assert(w.SilentTour && w.PowerText.Text=="Stop mixing","Simulated device state only");
            Capture(w,"library-demo");
        }
        finally { w.Close(); }
    }

    static async Task RenderStills(string root)
    {
        await RenderLibraryDemo(root);
        var w=TourWindow(Path.Combine(root,"Panels"),false);
        try
        {
            PrepareForExport(w,2);
            w.InvalidateMeasure();
            w.UpdateLayout();
            await Settle(450);
            Press(FindAction(w.Rows,Strings.Get("ClipMenu")));
            await Settle(260);
            Press(w.EditAction);
            await Settle(340);
            Assert(w.Drawer.Child is EditWindow,"Clip editor opened");
            Capture(w,"clip-editor");
            Press(FindAction(w.Drawer,Strings.Get("Cancel")));
            await Settle(260);
            Press(w.PrefsButton);
            await Settle(380);
            var pane=(SettingsWindow)w.Drawer.Child;
            pane.TourDeviceCase("normal");
            w.UpdateLayout();
            Assert(w.SilentTour && pane.SaveButton.IsEnabled &&
                pane.Mic.SelectedItem?.ToString()=="Microphone (USB Audio Device)" &&
                pane.MonitorDevice.SelectedItem?.ToString()=="Speakers (USB Audio Device)",
                "Only English sample devices may appear in stills");
            Capture(w,"audio-devices");
            pane.KeyTab.IsChecked=true;
            await Settle(300);
            Capture(w,"automatic-audio");
        }
        finally { w.Close(); }
    }

    static async Task RenderTour(string root)
    {
        await RenderLibraryDemo(root);
        const int fps=60;
        var w=TourWindow(root,false);
        var guide=w.Guide;
        guide.TestMotion=true;
        // Lay out the live vector controls at native UHD resolution. Changing
        // the DPI also remeasures glyphs, strokes and waveform samples.
        const double scale = 3.75;
        w.Width=1024;
        w.Height=576;
        await Settle(150);
        PrepareForExport(w,scale);
        w.InvalidateMeasure();
        w.UpdateLayout();
        await Settle(550);
        var rootView=(FrameworkElement)w.Content;
        var dpi=VisualTreeHelper.GetDpi(rootView);
        Report($"Tour render {rootView.ActualWidth} x {rootView.ActualHeight} at {dpi.DpiScaleX*100}%");
        Assert(Math.Abs(rootView.ActualWidth*dpi.DpiScaleX-3840)<.01 &&
            Math.Abs(rootView.ActualHeight*dpi.DpiScaleY-2160)<.01,"Native 4K composition");
        int count=0;
        string directory=Directory.CreateDirectory("frames").FullName;
        string FrameName(int i)=>Path.Combine(directory,i.ToString("D5"));
        void Snap() => Capture(w,FrameName(count++));
        void Hold(double seconds)
        {
            string file=FrameName(count-1)+".png";
            for(int i=1;i<(int)Math.Round(seconds*fps);i++)
                File.Copy(file,FrameName(count++)+".png",true);
        }
        void Transition()
        {
            int frames=(int)Math.Round(guide.TransitionMilliseconds*fps/1000);
            for(int i=0;i<frames;i++) {guide.Sample((double)i/frames); Snap();}
            guide.CompleteFrame();
        }
        Snap();
        Hold(.65);
        w.UseDemoDevices();
        w.StartTour();
        Assert(w.TourUsesSampleDevices,"Only sample devices may appear in the exported tour");
        for(int step=0;step<=TourView.LastStep;step++)
        {
            if(step>0)Press(guide.Next);
            Report($"Step {step} at frame {count}");
            Transition();
            await Settle(step==9?280:105);
            TourLayout(w,step,"Video");
            if(step is 3 or 6 or 7 or 8)
            {
                int frames=(int)Math.Round(fps*(step==6?.98:.62));
                for(int i=0;i<frames;i++) {guide.SampleDetail((double)i/frames);Snap();}
            }
            guide.SampleDetail(1);
            Snap();
            Hold(step switch {0=>3.10, 3=>4.40, 5=>3.70, 6=>3.90, 9=>4.50, 10=>4.60, _=>4.35});
        }
        Press(guide.Next);
        Transition();
        Snap(); Hold(1.10);
        Report($"Rendered {count} frames at {fps} fps");
        w.Close();
    }
}
