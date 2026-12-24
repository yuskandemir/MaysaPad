using NAudio.CoreAudioApi;
namespace MaysaPad;
internal static partial class Verification
{
    static void PostInstallRecoveryChecks(string root)
    {
        int count=0, failures=0;
        foreach (var blocked in new[] {"both","capture","render"})
        foreach (var scenario in new[] {
            "normal","newer","unplug","rewrite","unplug-rewrite","before-override","later-override",
            "before-and-later-override","partial","before-afterboot","later-afterboot","partial-finish",
            "pending-missing-reselect"
        })
        {
            var f = new AudioFixture { GroupMedia=true };
            f.Outputs.Add(new AudioDevice("monitor","HDMI",false,false));
            f.Capture[Role.Multimedia]="other"; f.Render[Role.Multimedia]="earpiece";
            var ctrl=new AudioRouting(root,f);
            AudioRouting Fresh()=>new AudioRouting(root,f);
            void Check(bool ok,string why){
               if(ok)return;
               failures++;
               Report($"{blocked}/{scenario}: {why}: actual={f.Capture[Role.Multimedia]}/{f.Render[Role.Multimedia]}");
            }
            Assert(ctrl.PrepareInstall(f.Snapshot()),"staging");
            f.TakeOver();
            string mic="other", speaker="earpiece";
            if(scenario.Contains("before")){f.Capture[Role.Multimedia]=mic="headset"; f.Render[Role.Multimedia]=speaker="monitor";}
            f.Reject=(id,role)=>role==Role.Multimedia&&(blocked=="both" || ((blocked=="capture")== (f.Find(true,id)!=null)));
            Check(!ctrl.FinishInstall(),"initial refusal");
            f.Reject=null;
            if(scenario.Contains("rewrite"))f.TakeOver();
            if(scenario=="newer" || scenario.Contains("later")){
                f.Capture[Role.Multimedia]=mic=scenario.Contains("before")?"other":"headset";
                f.Render[Role.Multimedia]=speaker=scenario.Contains("before")?"earpiece":"monitor";
            }
            if(scenario.Contains("unplug")){
                 var a=f.Find(true,mic)!; var b=f.Find(false,speaker)!;
                 f.Inputs.Remove(a);f.Outputs.Remove(b);
                 Check(!Fresh().RecoverInstall(true),"missing devices must not erase recovery");
                 f.Inputs.Add(a);f.Outputs.Add(b);
            }
            if(scenario=="partial" && blocked=="both"){
                f.Reject=(id,role)=>role==Role.Multimedia&&f.Find(true,id)!=null;
                Check(!Fresh().RecoverInstall(true),"partial retry blocked");
                f.Reject=null;
                f.Render[Role.Multimedia]=speaker="monitor";
            }
            if(scenario.Contains("afterboot")){
                Check(Fresh().RecoverInstall(false),"before real reboot");
                f.TakeOver();
            }
            if(scenario=="partial-finish" && blocked=="both"){
                f.Reject=(id,r)=>r==Role.Multimedia && f.Find(true,id)!=null;
                Check(!Fresh().RecoverInstall(false),"partial apply");
                f.Reject=null;
                f.Render[Role.Multimedia]=speaker="speakers";
            }
            if(scenario=="pending-missing-reselect" && blocked=="both"){
                var a=f.Find(true,mic)!;
                f.Inputs.Remove(a);
                Check(!Fresh().RecoverInstall(false),"pending original missing");
                f.Capture[Role.Multimedia]=mic="headset";
                f.Inputs.Add(a);
            }
            Check(Fresh().RecoverInstall(true),"final recovery return");
            Check(f.Capture[Role.Multimedia]==mic&&f.Render[Role.Multimedia]==speaker,"wanted "+mic+"/"+speaker);
            Check(!File.Exists(Path.Combine(root,"audio-after-setup.json")),"stale install file");
            count++;
        }
        Assert(failures==0 && count==39, $"Post-install cases {count}, failed checks {failures}");
        Report($"PASS {count} post-install recovery cases across recording and playback");
    }
}
