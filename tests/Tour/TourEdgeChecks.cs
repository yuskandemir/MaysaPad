using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MaysaPad;

public partial class SettingsWindow
{
    internal void TourDeviceCase(string scenario)
    {
        List<AudioDevice> inputs=[new("usb","Microphone (USB Audio Device)",false,true)];
        List<AudioDevice> outputs=[new("hp","Speakers (USB Audio Device)",false,true)];
        if (scenario!="missing")
        {
            inputs.Add(new("in","CABLE Output (VB-Audio Virtual Cable)",true,false));
            outputs.Add(new("out",scenario=="other"?"CABLE-A Input":"CABLE Input (VB-Audio Virtual Cable)",
                true,scenario=="default"));
        }
        BindDevices(inputs,outputs,scenario=="failed","usb",scenario=="unplugged"?"absent":"out","hp");
    }
}

public partial class MainWindow
{
    internal bool SilentTour => !audio.Playing && !audio.Running;
    internal bool ArmSilentPreview()
    {
        if (selected==null || !AudioEngine.Devices(false).Any(d=>d.IsDefault && !d.IsCable)) return false;
        Play(selected,true,0);
        return audio.Playing;
    }
}

internal static partial class Verification
{
    static async Task TourEdgeChecks(string root)
    {
        var directory=Path.Combine(root,"Cases");
        using(var db=new Library(directory))
        {
            var settings=db.ReadSettings();
            settings.MinimizeToTray=false;
            settings.MicId="fixture-mic";
            settings.CableId="fixture-cable";
            settings.StopKey="Ctrl+Alt+Shift+MediaPreviousTrack";
            settings.PanicKey="";
            db.Save(settings);
        }
        var w=TourWindow(directory,false);
        await Settle(225);
        var g=w.Guide;
        g.TestMotion=false;
        w.StartTour();
        KeyDown(g.Next,Key.Right);
        TourLayout(w,1,"Configured");
        Assert(g.Body.Text.Contains("virtual cable"),"Configured route instructions");
        Capture(w,"tour-configured");
        Press(g.Next);
        var devices=(SettingsWindow)w.TourDrawer.Child;
        foreach(string scenario in new[]{"missing","unplugged","failed","default","other","normal"})
        {
            devices.TourDeviceCase(scenario);
            w.UpdateLayout();
            Press(g.Next);
            TourLayout(w,3,scenario);
            Assert(g.Connection.IsVisible==(scenario=="normal"),"Only standard cable diagram "+scenario);
            Assert(g.Heading.Text==(scenario switch {
                "missing"=>"Install the virtual cable",
                "normal" or "other"=>"Choose your in-game mic",
                _=>"Check your virtual output"
            }),"Cable instruction "+scenario);
            if(scenario=="missing" || scenario=="default") Capture(w,"tour-"+scenario);
            Press(g.Back);
        }
        Report("PASS standard / alternate / missing / unplugged / failed scan / unsafe default fixtures");
        for(int i=3;i<=10;i++)
        {
            Press(g.Next);
            TourLayout(w,i,"Before resize");
            w.Width=i%2==0?740:850;w.Height=i%2==0?470:539;
            w.UpdateLayout();
            await Settle(52);
            TourLayout(w,i,"Resized");
            Assert(g.FocusBounds==w.TourTarget(i),$"Anchored after resize {i} got {g.FocusBounds} expected {w.TourTarget(i)}");
            if (i==7)
            {
                Assert(g.Keys.IsVisible && g.Caps.Children.OfType<Border>().Count()==4,"Customized stop shortcut");
                Capture(w,"tour-long-keys");
            }
            if(i==8)Assert(!g.Keys.IsVisible,"Removed shortcut");
            if(i==10)Assert(g.Heading.Text=="Quit the app","Opt out of tray");
        }
        KeyDown(g.Next,Key.Enter);
        Assert(!g.IsVisible && w.HeldTourKey(Key.Enter,true) && !w.HeldTourKey(Key.Enter,false),"Held Enter versus fresh press");
        w.StartTour();
        KeyDown(g.Next,Key.Escape);
        Assert(w.HeldTourKey(Key.Escape,true) && !w.HeldTourKey(Key.Escape,false),"Held Escape");
        Report("PASS resize while reading, shortcut replacements, cleared shortcut, held Enter and Esc, tray disabled");
        w.StartTour();
        for(int n=1;n<=6;n++)Press(g.Next);
        Assert(w.ProbeOverlay.IsVisible && !w.StopButton.IsEnabled && w.SilentTour,"A time probe, no playback");
        w.TourProbe(1);
        Assert(Canvas.GetLeft(w.ProbeLabel)+w.ProbeLabel.ActualWidth<=w.Scope.ActualWidth+1,"Probe fits at end");
        w.TourProbe(0);
        Assert(Canvas.GetLeft(w.ProbeLabel)>=0,"Probe fits at start");
        KeyDown(g.Next,Key.Right);
        Assert(!w.ProbeOverlay.IsVisible,"Probe removed");
        Press(w.PreviewButton);Press(w.SendButton);Press(w.Power);
        Assert(w.SilentTour && !w.Toast.IsVisible && !w.DrawerLayer.IsVisible,"Playback and power cannot invoke during tour");
        KeyDown(g.Next,Key.Escape);
        Report("PASS timeline demo, transport and power guards without a capture session");
        g.TestMotion=true;
        w.StartTour();
        g.CompleteFrame();
        Press(g.Next);
        await Settle(720);
        TourLayout(w,1,"Real clock");
        Press(g.Next);
        g.Sample(.25);
        w.Width=1050;
        w.Height=601;
        w.UpdateLayout();
        await Settle(1050);
        TourLayout(w,2,"Live resize");
        Assert(g.FocusBounds==w.TourTarget(2),"Resizing while sheet is opening");
        Press(g.Next);
        w.Hide();
        Assert(!g.Busy,"No animation retained when hidden");
        w.Show();
        await Settle(120);
        TourLayout(w,3,"Reopen");
        g.TestMotion=false;
        Press(g.Skip);
        Assert(w.TourDrawer.Child==null && !w.TourDrawer.IsVisible && !g.IsVisible,"Preview panel discarded");
        Report("PASS real clock, resize during animation, hide / show, rendering cleanup");
        w.Close();

        directory=Path.Combine(root,"Direct");
        using(var db=new Library(directory))
        {
            var settings=db.ReadSettings();
            settings.DirectMode=settings.DirectLocked=true;
            db.Save(settings);
        }
        w=TourWindow(directory,false);
        w.Width=740;w.Height=470;
        g=w.Guide;
        g.TestMotion=false;
        await Settle(120);
        w.StartTour();
        for(int i=1;i<=10;i++)
        {
            Press(g.Next);
            TourLayout(w,i,"Direct");
            Assert(!g.Body.Text.Contains("CABLE\u00A0Output"),"Alternate route guidance");
            Assert(w.SilentTour,"No audio in direct-mode test");
        }
        Press(g.Next);
        w.Close();
        Report("PASS locked direct mode uses route-specific controls without opening an audio endpoint");

        var interrupted=Path.Combine(root,"Interrupted");
        w=TourWindow(interrupted);
        g=w.Guide;
        g.CompleteFrame();
        Press(g.Next);
        w.Close();
        Assert(!File.Exists(Path.Combine(interrupted,"tour-v1.seen")) && !g.Busy,"Closing never counts as Finish");
        w=TourWindow(interrupted);
        Assert(w.Guide.IsVisible,"Unfinished tour returns");
        w.Guide.TestMotion=false;
        Press(w.Guide.Skip);
        w.Close();
        w=TourWindow(interrupted);
        Assert(!w.Guide.IsVisible,"Skip persists");
        if (Environment.GetEnvironmentVariable("MP_TOUR_SILENT_PREVIEW")=="1" &&
            AudioEngine.Devices(false).Any(a=>a.IsDefault && !a.IsCable))
        {
            Assert(w.ArmSilentPreview(),"Begin zero-volume preview");
            w.Guide.TestMotion=false;
            w.StartTour();
            Assert(w.SilentTour && !w.StopButton.IsEnabled,"Tour stops pre-existing preview");
            Press(w.Guide.Skip);
            Report("PASS previously playing preview stops (zero gain, no microphone)");
        }
        w.Close();
        Report("PASS app close, fresh opening, skip and marker persistence");
    }
}
