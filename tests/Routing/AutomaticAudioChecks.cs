using NAudio.CoreAudioApi;
using System.Windows;

namespace MaysaPad;

public partial class MainWindow
{
    internal bool IsPreparing => preparingAudio;
    internal void QueueSlowScan(AudioRouting controller,Task<AudioSnapshot> scan)
    {
        if (!testing) throw new InvalidOperationException();
        deviceRead=scan;
        lastQuery=Environment.TickCount64;
        EnableAutomaticAudio(controller);
    }
}

internal static partial class Verification
{
    sealed class AudioFixture : IAudioPolicy
    {
        internal readonly Dictionary<Role,string> Capture = new() {
            [Role.Console]="desk", [Role.Multimedia]="desk", [Role.Communications]="headset" };
        internal readonly Dictionary<Role,string> Render = new() {
            [Role.Console]="speakers", [Role.Multimedia]="speakers", [Role.Communications]="earpiece" };
        internal readonly List<AudioDevice> Inputs = [
            new("desk","Mikrofon",false,true),new("headset","Mikrofon",false,true),
            new("other","Mikrofon",false,false),new("cable-out","CABLE Output (VB-Audio Virtual Cable)",true,false)];
        internal readonly List<AudioDevice> Outputs = [
            new("earpiece","Headphones",false,true),new("speakers","Speakers",false,true),
            new("surround","CABLE In 16ch (VB-Audio Virtual Cable)",true,false),
            new("cable-in","CABLE Input (VB-Audio Virtual Cable)",true,false)];
        internal readonly List<(string id,Role role)> Writes = [];
        internal Func<string,Role,bool>? Reject;
        internal bool IgnoreWrites;
        internal bool GroupMedia;
        internal AudioSnapshot Snapshot(bool failed=false) => new(){
            Inputs=[..Inputs],Outputs=[..Outputs],Recording=new(Capture),Playback=new(Render),Failed=failed };
        internal void TakeOver()
        {
            foreach(var r in new[]{Role.Console,Role.Multimedia,Role.Communications})
            {
                Render[r]="cable-in";
                Capture[r]="cable-out";
            }
        }
        public string? Read(bool capture,Role role) => (capture?Capture:Render).GetValueOrDefault(role);
        public AudioDevice? Find(bool capture,string id) => (capture?Inputs:Outputs).Find(d=>d.Id==id);
        public bool Select(string id, Role role)
        {
            Writes.Add((id,role));
            if (Reject?.Invoke(id,role)==true) return false;
            if (IgnoreWrites) return true;
            var map=Find(true,id)!=null?Capture:Render;
            map[role]=id;
            if (GroupMedia && role==Role.Console) map[Role.Multimedia]=id;
            return true;
        }
    }

    static void GroupedInstallRetryChecks(string root)
    {
        foreach (var scenario in new[]{"both","manual","reboot","unplug","partial"})
        {
            var f=new AudioFixture { GroupMedia=true };
            f.Outputs.Add(new("monitor","Monitor",false,false));
            f.Capture[Role.Multimedia]="other";
            f.Render[Role.Multimedia]="earpiece";
            AudioRouting Route()=>new(root,f);
            Assert(Route().PrepareInstall(f.Snapshot()),"Grouped setup snapshot");
            f.TakeOver();
            f.Reject=(_,role)=>role==Role.Multimedia;
            Assert(!Route().FinishInstall() && f.Capture[Role.Multimedia]=="desk" &&
                f.Render[Role.Multimedia]=="speakers","Grouped writes need independent corrections");
            f.Reject=null;
            string mic="other", speaker="earpiece";
            if (scenario=="manual")
            {
                f.Capture[Role.Multimedia]=mic="headset";
                f.Render[Role.Multimedia]=speaker="monitor";
                f.Writes.Clear();
                Assert(Route().RecoverInstall(false) && f.Writes.Count==0,"Keep newer choices before reboot");
                f.TakeOver();
            }
            if (scenario=="reboot") f.TakeOver();
            if (scenario=="unplug")
            {
                var missingMic=f.Find(true,mic)!;
                var missingOutput=f.Find(false,speaker)!;
                f.Inputs.Remove(missingMic);
                f.Outputs.Remove(missingOutput);
                f.Writes.Clear();
                Assert(!Route().RecoverInstall(true) && f.Writes.Count==0,"No same-name substitutes while pending");
                f.TakeOver();
                Assert(!Route().RecoverInstall(true) && !f.Writes.Any(w => w.id=="cable-in"),
                    "Never move Windows playback back onto the cable during recovery");
                f.Inputs.Add(missingMic);
                f.Outputs.Add(missingOutput);
            }
            if (scenario=="partial")
            {
                f.Reject=(id,role)=>role==Role.Multimedia && id==mic;
                Assert(!Route().RecoverInstall(true) && f.Render[Role.Multimedia]==speaker,
                    "Restore playback independently of a blocked microphone");
                f.Reject=null;
                f.Render[Role.Multimedia]=speaker="speakers";
            }
            Assert(Route().RecoverInstall(true) && f.Capture[Role.Multimedia]==mic &&
                f.Render[Role.Multimedia]==speaker && !File.Exists(Path.Combine(root,"audio-after-setup.json")),
                "Retry grouped installation roles "+scenario);
        }
        Report("PASS independent grouped input and output retries, reboot, unplug and later manual choices");
    }

    static async Task AutomaticAudioChecks(string root)
    {
        static void Original(AudioFixture f,string label)
        {
            Assert(f.Capture[Role.Console]=="desk" && f.Capture[Role.Multimedia]=="desk" &&
                f.Capture[Role.Communications]=="headset",label+" capture");
            Assert(f.Render[Role.Console]=="speakers" && f.Render[Role.Multimedia]=="speakers" &&
                f.Render[Role.Communications]=="earpiece",label+" playback");
        }
        static Settings Pick(AudioFixture f)
        {
            var s=new Settings();
            Assert(f.Snapshot().Fill(s) && s.MicId=="headset" && s.CableId=="cable-in" && s.MonitorId=="speakers",
                "Prefer communications mic, multimedia speaker, stereo cable");
            Assert(!f.Snapshot().Fill(s),"Idempotent choice");
            return s;
        }
        var f=new AudioFixture();
        var s=Pick(f);
        AudioRouting Route()=>new(root,f);
        var control=Route();
        Assert(!f.Snapshot().Fill(new Settings{ AutomaticAudio=false }), "Manual choices untouched");
        Assert(!f.Snapshot().Fill(new Settings{ DirectMode=true }), "Direct microphone excluded");
        Assert(!f.Snapshot(true).Fill(new Settings()), "Failed scan is not a device list");
        var pinned = new Settings { MicId="removed",MonitorId="earpiece",CableId="other-cable" };
        Assert(!f.Snapshot().Fill(pinned) && pinned.MicId=="removed" && pinned.MonitorId=="earpiece" &&
            pinned.CableId=="other-cable","Keep selections including disconnected mic");
        var ambiguous=f.Snapshot();
        ambiguous.Recording.Clear();
        ambiguous.Outputs.Add(new("clone","CABLE Input (Other)",true,false));
        var cautious=new Settings();
        ambiguous.Fill(cautious);
        Assert(cautious.MicId==null && cautious.CableId==null,"Ambiguous endpoint IDs cannot be guessed");
        Assert(!control.Activate(s,ambiguous) && f.Writes.Count==0,"Do not switch an ambiguous pair");
        Assert(!control.Activate(pinned,f.Snapshot()) && f.Writes.Count==0,"Do not switch an alternate cable");
        var silent=s.Copy(); silent.Monitor=false;
        Assert(!f.Snapshot().Fill(silent) && !silent.Monitor,"Automatic device selection respects monitoring off");
        Report("PASS automatic selection / pinned IDs / absent mic / ambiguous cables / manual and direct modes");

        var otherCable=new AudioDevice("alt","CABLE-A Input (VB-Audio Cable A)",true,false);
        var outputs=new List<AudioDevice>(f.Outputs) { otherCable };
        foreach (var id in new[]{"cable-in","surround"})
        {
            var targets=AudioEngine.PlaybackTargets(f.Find(false,id),outputs);
            Assert(targets.SetEquals(["cable-in","surround"]),"Both VB-CABLE playback endpoints are guarded");
            var changes=new List<bool>();
            var watch=new AudioEngine.RouteWatch("headset",id,changes.Add,targets,"cable-out");
            watch.OnDefaultDeviceChanged(DataFlow.Capture,Role.Console,"cable-out");
            watch.OnDefaultDeviceChanged(DataFlow.Render,Role.Multimedia,"alt");
            watch.OnDefaultDeviceChanged(DataFlow.Render,Role.Communications,"earpiece");
            watch.OnDeviceRemoved("other");
            Assert(changes.Count==0,"Unrelated changes must not stop transmission");
            watch.OnDefaultDeviceChanged(DataFlow.Render,Role.Communications,"CABLE-IN");
            watch.OnDefaultDeviceChanged(DataFlow.Render,Role.Multimedia,"surround");
            watch.OnDeviceStateChanged("CABLE-OUT",DeviceState.Disabled);
            watch.OnDeviceRemoved("HEADSET");
            watch.OnDeviceRemoved(id);
            Assert(changes.SequenceEqual([true,true,false,false,false]),"Stop when playback changes or a route endpoint is lost");
        }
        Assert(AudioEngine.PlaybackTargets(otherCable,outputs).SetEquals(["alt"]),"Unrelated cable stays independent");
        Report("PASS 16-channel desktop audio guard, receiver disable and endpoint removal notifications");

        var freshRoot=Path.Combine(root,"NeverOpened");
        Assert(!Directory.Exists(freshRoot),"No data before initial install");
        var fresh=new AudioRouting(freshRoot,f);
        Assert(fresh.PrepareInstall(f.Snapshot()) && Directory.Exists(freshRoot),"Fresh install without prior app data");
        Assert(fresh.DiscardInstall(),"Remove fresh staged snapshot");
        Assert(control.PrepareInstall(f.Snapshot()),"Pre-install snapshot");
        f.TakeOver();
        f.Render[Role.Console]="surround";
        Assert(control.FinishInstall(),"Driver changed all six roles");
        Original(f,"Immediate repair");
        f.TakeOver();
        Assert(Route().RecoverInstall(true),"Driver rewrote roles during restart");
        Original(f,"Post-restart repair");
        int count=f.Writes.Count;
        Assert(Route().RecoverInstall(true) && f.Writes.Count==count,"Post-boot repair consumed once");
        Assert(control.PrepareInstall(f.Snapshot()),"Capture for cancelled install");
        Assert(control.DiscardInstall() && !control.FinishInstall() && f.Writes.Count==count,"Cancelled setup has no effect");
        Assert(control.PrepareInstall(f.Snapshot()),"Setup with external changes");
        f.TakeOver();
        f.Capture[Role.Communications]="other";
        f.Render[Role.Console]="earpiece";
        Assert(control.FinishInstall() && control.RecoverInstall(true),"Selective recovery");
        Assert(f.Capture[Role.Communications]=="other" && f.Render[Role.Console]=="earpiece",
            "Respect external choices during setup");
        Report("PASS before / after installation, restart, 16ch playback, cancel and manual changes");

        f=new AudioFixture();
        control=Route();
        Assert(control.PreparePlayback(s,f.Snapshot()) && f.Writes.Count==0,"Correct playback is untouched");
        f.Render[Role.Communications]="cable-in";
        var snapshot=f.Snapshot();
        Assert(!control.PreparePlayback(new Settings {CableId="cable-in",MonitorId="unplugged"},snapshot) &&
            f.Writes.Count==0, "Unsafe desktop route without local output");
        Assert(control.PreparePlayback(s,snapshot) && f.Render[Role.Communications]=="speakers" &&
            f.Writes.Count==1 && f.Writes.Single().id=="speakers", "Repair only hijacked playback");
        s.AutomaticAudio=false;
        Assert(control.Activate(s,f.Snapshot()) && f.Writes.Count==1,"Opt-out does not switch a recording device");
        s.AutomaticAudio=true;

        f=new AudioFixture();
        control=Route();
        Assert(control.Activate(s,f.Snapshot()) && f.Capture.Values.All(id=>id=="cable-out") &&
            f.Writes.Count==3 && f.Writes.All(w=>w.id=="cable-out"),"Cable active without changing playback");
        Assert(control.RestoreSession() && f.Writes.Count==6,"Stop restores exactly the changed roles");
        Original(f,"Ordinary stop");
        Assert(control.RestoreSession() && f.Writes.Count==6,"Repeated stop is a no-op");
        f.Capture[Role.Console]="cable-out";
        Assert(control.Activate(s,f.Snapshot()) && f.Writes.Count==8,"If already routed keep original assignment");
        f.Capture[Role.Multimedia]="other";
        Assert(Route().Startup() && f.Writes.Count==9 && f.Capture[Role.Console]=="cable-out" &&
            f.Capture[Role.Multimedia]=="other" && f.Capture[Role.Communications]=="headset",
            "Recovery after abrupt exit keeps pre-existing cable and later manual change");
        Report("PASS playback safety / opt-out / stop / crash recovery / prior cable / user override");

        foreach(var fail in new[]{Role.Console, Role.Multimedia, Role.Communications})
        {
            f=new AudioFixture();
            f.Reject=(id,r)=>r==fail && id=="cable-out";
            control=Route();
            Assert(!control.Activate(s,f.Snapshot()),"Partial switch rolls back "+fail);
            Original(f,"Partial switch "+fail);
        }
        f=new AudioFixture{ IgnoreWrites=true };
        Assert(!Route().Activate(s,f.Snapshot()),"Reported success must be read back");
        Original(f,"False success");
        f=new AudioFixture{ GroupMedia=true };
        control=Route();
        Assert(control.Activate(s,f.Snapshot()) && f.Writes.Count==2,"Grouped Windows roles");
        Assert(control.RestoreSession(),"Grouped roles restore");
        Original(f,"Grouped roles");
        foreach (var initialMedia in new[] {"other","cable-out","desk"})
        {
            f=new AudioFixture { GroupMedia=true };
            f.Capture[Role.Multimedia]=initialMedia;
            control=Route();
            Assert(control.Activate(s,f.Snapshot()),"Activate grouped capture "+initialMedia);
            // The last case simulates a user changing the media role after
            // the initial handoff and then relaunching after a crash.
            if (initialMedia=="desk") f.Capture[Role.Multimedia]="other";
            Assert(Route().Startup(),"Recover grouped capture "+initialMedia);
            Assert(f.Capture[Role.Console]=="desk" && f.Capture[Role.Communications]=="headset" &&
                f.Capture[Role.Multimedia]==(initialMedia=="desk"?"other":initialMedia),
                "Preserve independent media role "+initialMedia);
        }
        f=new AudioFixture { GroupMedia=true };
        f.Render[Role.Console]="surround";
        f.Render[Role.Multimedia]="earpiece";
        Assert(Route().PreparePlayback(s,f.Snapshot()) && f.Render[Role.Console]=="speakers" &&
            f.Render[Role.Multimedia]=="earpiece","Preserve independent playback role when repairing desktop");
        f=new AudioFixture { GroupMedia=true };
        f.Capture[Role.Multimedia]="other";
        f.Render[Role.Multimedia]="earpiece";
        control=Route();
        Assert(control.PrepareInstall(f.Snapshot()),"Backup grouped defaults before installation");
        f.TakeOver();
        Assert(control.FinishInstall() && f.Capture[Role.Multimedia]=="other" && f.Render[Role.Multimedia]=="earpiece",
            "Restore grouped capture and render after installation");
        Assert(control.RecoverInstall(true),"Clear grouped installation handoff");
        GroupedInstallRetryChecks(root);
        f=new AudioFixture();
        control=Route();
        Assert(control.Activate(s,f.Snapshot()),"Activate before cable rename");
        int captureIndex=f.Inputs.FindIndex(device=>device.Id=="cable-out");
        f.Inputs[captureIndex]=f.Inputs[captureIndex] with { Name="Studio (VB-Audio Virtual Cable)" };
        Assert(control.RestoreSession(),"Cable rename keeps endpoint identity");
        Original(f,"Renamed cable");
        Report("PASS grouped playback and capture, manual overrides, pre-existing cable, setup and renamed cable");
        foreach (var desired in new[]{"other","cable-out"})
        foreach (var changeAfterStop in new[]{false,true})
        {
            f=new AudioFixture { GroupMedia=true };
            if (desired=="cable-out") f.Capture[Role.Multimedia]=desired;
            control=Route();
            Assert(control.Activate(s,f.Snapshot()),"Prepare grouped restoration retry");
            f.Capture[Role.Multimedia]=desired;
            f.Reject=(_,role)=>role==Role.Multimedia;
            Assert(!control.RestoreSession() && f.Capture[Role.Multimedia]=="desk",
                "A failed correction of grouped media is reported");
            f.Reject=null;
            if (changeAfterStop) f.Capture[Role.Multimedia]="headset";
            Assert(Route().Startup() && f.Capture[Role.Multimedia]==(changeAfterStop?"headset":desired) &&
                !File.Exists(Path.Combine(root,"audio-session.json")),
                "Retry grouped correction only if the user has not changed their selection");
        }
        Report("PASS grouped microphone retry after policy refusal and a later manual override");
        f=new AudioFixture { GroupMedia=true };
        f.Capture[Role.Multimedia]="other";
        control=Route();
        Assert(control.Activate(s,f.Snapshot()),"Prepare missing microphone retry");
        f.Reject=(_,role)=>role==Role.Multimedia;
        Assert(!control.RestoreSession(),"Blocked multimedia microphone restore");
        f.Reject=null;
        var missingMedia=f.Find(true,"other")!;
        f.Inputs.Remove(missingMedia);
        f.Writes.Clear();
        Assert(!Route().Startup() && f.Writes.Count==0,"Wait for exact missing multimedia microphone");
        f.Inputs.Add(missingMedia);
        Assert(Route().Startup() && f.Capture[Role.Multimedia]=="other","Restore reconnected multimedia microphone");
        f=new AudioFixture();
        control=Route();
        Assert(control.Activate(s,f.Snapshot()),"Unplug fixture");
        var lost=f.Find(true,"headset")!;
        f.Inputs.Remove(lost);
        Assert(!control.RestoreSession() && f.Capture[Role.Communications]=="cable-out",
            "No substitution with a same-named device");
        f.Inputs.Add(lost);
        Assert(Route().Startup(),"Original microphone reappears");
        Original(f,"Recovery after replug");
        f=new AudioFixture();
        control=Route();
        Assert(control.Activate(s,f.Snapshot()),"Temporary policy refusal");
        f.Reject=(id,r)=>r==Role.Console && id=="desk";
        Assert(!control.RestoreSession(),"Failed restore preserves recovery file");
        f.Reject=null;
        Assert(Route().Startup(),"Retry incomplete restoration");
        Original(f,"After retry");
        File.WriteAllText(Path.Combine(root,"audio-session.json"),"invalid");
        f.Writes.Clear();
        Assert(!Route().Startup() && f.Writes.Count==0,"Corrupt recovery state cannot write a device");
        var blocked=Path.Combine(root,"blocked-root");
        File.WriteAllText(blocked,"test");
        Assert(!new AudioRouting(blocked,f).Activate(s,f.Snapshot()) && f.Writes.Count==0,
            "Unwritable recovery file prevents selection");
        Report("PASS per-role rollback, ignored writes, grouped roles, device removal, retry and corrupted state");

        var ui=Path.Combine(root,"DeviceUI");
        var w=TourWindow(ui,false);
        await Settle(160);
        Press(w.PrefsButton);
        await Settle(290);
        var panel=(SettingsWindow)w.Drawer.Child;
        Assert(panel.AutoAudio.IsChecked==true,"Automatic audio enabled by default");
        panel.KeyTab.IsChecked=true;
        await Settle(200);
        Capture(w,"automatic-audio");
        panel.AutoAudio.IsChecked=false;
        Press(panel.SaveButton);
        await Settle(270);
        w.Close();
        using(var db=new Library(ui)) Assert(!db.ReadSettings().AutomaticAudio,"Opt out persisted");
        Report("PASS automatic audio preference and persistence");
        foreach(var action in new[]{"second press","minimize","close","settings"})
        {
            var pending=new TaskCompletionSource<AudioSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slow=TourWindow(Path.Combine(root,"Slow-"+action),false);
            var device=new AudioFixture();
            slow.QueueSlowScan(new AudioRouting(root,device),pending.Task);
            Press(slow.Power);
            Assert(slow.IsPreparing && slow.PowerText.Text=="Cancel","Show cancel while preparing");
            if (action=="second press") Press(slow.Power);
            if (action=="minimize") slow.WindowState=WindowState.Minimized;
            if (action=="settings") Press(slow.PrefsButton);
            if (action=="close") slow.Close();
            pending.SetResult(device.Snapshot());
            await Settle(100);
            Assert(!slow.IsPreparing && slow.SilentTour && device.Writes.Count==0,"Cancel slow scan on "+action);
            if (action!="close") slow.Close();
        }
        Report("PASS cancel pending input on second press / minimize / close / open settings");
        // Verify that the real COM object exposes the required IID, never
        // invoke the setter on the host. A restricted desktop can lack it.
        var live=AudioSnapshot.Read();
        var reader=new WindowsAudioPolicy();
        int checkedRoles=0;
        foreach(var pair in live.Recording)
            if(AudioSnapshot.Same(reader.Read(true,pair.Key),pair.Value)) checkedRoles++;
        foreach(var pair in live.Playback)
            if(AudioSnapshot.Same(reader.Read(false,pair.Key),pair.Value)) checkedRoles++;
        Report($"READ ONLY host · role matches {checkedRoles}/6 · COM interface {WindowsAudioPolicy.Available()} · device writes 0");
    }
}
