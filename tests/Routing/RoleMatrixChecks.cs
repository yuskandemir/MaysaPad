using NAudio.CoreAudioApi;
namespace MaysaPad;
internal static partial class Verification
{
    // Four possible endpoints for each role give 4³ assignments per policy.
    // Run the same matrix with independent roles and with grouped media writes.
    static void CheckRoleMatrix(string root)
    {
        int sessions=0, recoveries=0, installs=0, prepares=0, blocked=0;
        var roles=new[] {Role.Console,Role.Multimedia,Role.Communications};
        var s=new Settings{MicId="headset",CableId="cable-in",MonitorId="speakers"};
        string[] mics=["desk","headset","other","cable-out"];
        string[] renders=["speakers","earpiece","cable-in","surround"];
        foreach(bool grouped in new[]{false,true})
        for(int perm=0;perm<64;perm++)
        {
           AudioFixture Create(bool render=false) {
               var dev = new AudioFixture{GroupMedia=grouped};
               for(int r=0;r<3;r++) (render?dev.Render:dev.Capture)[roles[r]]=(render?renders:mics)[(perm>>(r*2))&3];
               return dev;
           }
           void Same(Dictionary<Role,string> actual,Dictionary<Role,string> expected,string label)
           {
               foreach(var role in roles)
                   Assert(actual[role]==expected[role],$"{label}: grouped {grouped} perm {perm} role {role} actual={actual[role]} expected={expected[role]}");
           }
           foreach(int manual in new[]{-1,0,1,2})
           {
               var f=Create();
               var original=new Dictionary<Role,string>(f.Capture);
               var ctrl=new AudioRouting(root,f);
               Assert(ctrl.Activate(s,f.Snapshot()),"activate");
               Assert(f.Capture.Values.All(v=>v=="cable-out"),"cable default");
               if(manual>=0)f.Capture[roles[manual]]=original[roles[manual]]="other";
               Assert(new AudioRouting(root,f).Startup(),"recover");
               Same(f.Capture,original,"restore");
               Assert(!File.Exists(Path.Combine(root,"audio-session.json")),"leftover transaction");
               sessions++;
           }
           foreach(var role in roles)
           {
               var f=Create();
               var original=new Dictionary<Role,string>(f.Capture);
               var ctrl=new AudioRouting(root,f);
               f.Reject=(id,r)=>id=="cable-out" && r==role;
               var ok=ctrl.Activate(s,f.Snapshot());
               f.Reject=null;
               if(ok) Assert(ctrl.RestoreSession(),"already selected");
               Same(f.Capture,original,"reject activate");
               blocked++;
           }
           foreach(var mic in mics[..3])
           {
               var f=Create();
               var original=new Dictionary<Role,string>(f.Capture);
               var ctrl=new AudioRouting(root,f);
               Assert(ctrl.Activate(s,f.Snapshot()),"activation for unplug");
               var missing=f.Find(true,mic)!; f.Inputs.Remove(missing);
               bool stopped=ctrl.RestoreSession();
               Assert(stopped==!original.ContainsValue(mic),"status disconnect");
               f.Inputs.Add(missing);
               Assert(new AudioRouting(root,f).Startup(),"recover replug");
               Same(f.Capture,original,"replug");
               recoveries++;
           }
           {
               var f=Create(true);
               var expected=f.Render.ToDictionary(p=>p.Key,p=>p.Value is "cable-in" or "surround"?"speakers":p.Value);
               var ctrl=new AudioRouting(root,f);
               Assert(ctrl.PreparePlayback(s,f.Snapshot()),"prepare");
               Same(f.Render,expected,"prepare"); prepares++;
           }
           {
               var f=Create();
               var original=new Dictionary<Role,string>(f.Capture);
               var ctrl=new AudioRouting(root,f);
               Assert(ctrl.PrepareInstall(f.Snapshot()),"preinstall");
               f.TakeOver();
               Assert(ctrl.FinishInstall(),"finish");
               Assert(ctrl.RecoverInstall(true),"recover install");
               Same(f.Capture,original,"install"); installs++;
           }
        }
        Report($"PASS {sessions} activation and stop/crash combinations, {recoveries} unplug recoveries, {installs} installs, {prepares} playback checks, {blocked} rejected or redundant role requests");
        // A user can postpone the restart and change devices in the meantime.
        // Track the latest known physical choice independently for every role.
        foreach (var grouped in new[]{false,true})
        foreach (var role in roles)
        {
            var fixture=new AudioFixture { GroupMedia=grouped };
            fixture.Outputs.Add(new AudioDevice("new-speaker","Speaker",false,false));
            AudioRouting Controller() => new(root,fixture);
            var initial=Controller();
            Assert(initial.PrepareInstall(fixture.Snapshot()),"Snapshot before deferred reboot");
            fixture.TakeOver();
            Assert(initial.FinishInstall(),"Initial restoration");
            fixture.Capture[role]="other";
            fixture.Render[role]="new-speaker";
            Assert(Controller().RecoverInstall(false),"Read choices before deferred reboot");
            fixture.TakeOver();
            Assert(Controller().RecoverInstall(true),"Recover after deferred reboot");
            Assert(fixture.Capture[role]=="other" && fixture.Render[role]=="new-speaker",
                $"Preserve newer physical choices for {role} with grouped={grouped}");
        }
        Report("PASS deferred restart preserves newer devices in every recording and playback role");
    }

    static void CheckRoleRetries(string root)
    {
       var s = new Settings{MicId="desk",CableId="cable-in",MonitorId="speakers"};
       var roles=new[]{Role.Console,Role.Multimedia,Role.Communications};
       string[] options=["desk","other","headset","cable-out"];
       int pass=0;
       foreach(var grouped in new[]{false,true})
       foreach(var reject in roles)
       foreach(var initial in options)
       foreach(var manual in new[]{"none","other"})
       {
            var f=new AudioFixture { GroupMedia=grouped };
            f.Capture[Role.Multimedia]=initial;
            var orig=new Dictionary<Role,string>(f.Capture);
            var route=new AudioRouting(root,f);
            Assert(route.Activate(s,f.Snapshot()),"activate");
            if(manual!="none")orig[Role.Multimedia]=f.Capture[Role.Multimedia]=manual;
            f.Reject=(_,role)=>role==reject;
            var stopped=route.RestoreSession();
            f.Reject=null;
            Assert(new AudioRouting(root,f).Startup(),"recover");
            Assert(roles.All(role=>f.Capture[role]==orig[role]),
                $"Recovery mismatch with grouped={grouped}, denied={reject}, media={initial}, manual={manual}, stopped={stopped}");
            pass++;
       }
       Assert(pass==48,"All role retry cases executed");
       Report($"PASS {pass} grouped and independent role retry cases");
    }
}
