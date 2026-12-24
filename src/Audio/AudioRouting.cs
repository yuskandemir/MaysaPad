using NAudio.CoreAudioApi;
using System.Text.Json;

namespace MaysaPad;

// This class owns no input stream. Production uses it only during an
// installer hand-off, or while the normal singleton window owns routing.
internal sealed class AudioRouting(string root, IAudioPolicy policy)
{
    static readonly Role[] Roles = [Role.Console, Role.Multimedia, Role.Communications];
    readonly string staging = Path.Combine(root,"audio-before-setup.json");
    readonly string installed = Path.Combine(root,"audio-after-setup.json");
    readonly string session = Path.Combine(root,"audio-session.json");

    sealed record Previous(bool Capture, Role Role, string Id);
    sealed record Backup(DateTime CreatedUtc, string? Cable, List<Previous> Devices,
        string? PendingCaptureMedia=null, string? PendingPlaybackMedia=null)
    {
        // A handoff can span a later reboot. If Windows assigns the cable
        // again, restore the newer physical choice the user made meanwhile.
        internal Backup RememberChoice(bool capture, Role role, string id)
        {
            int index=Devices.FindIndex(d => d.Capture==capture && d.Role==role);
            if (index<0 || AudioSnapshot.Same(id,Devices[index].Id)) return this;
            var choices=Devices.ToList();
            choices[index]=choices[index] with { Id=id };
            return this with { Devices=choices };
        }
    }

    static bool Write(string path, Backup backup)
    {
        var temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(backup));
            File.Move(temp,path,true);
            return true;
        }
        catch (Exception) { return false; }
        finally { Delete(temp); }
    }

    static bool Delete(string path)
    {
        try { File.Delete(path); return true; }
        catch (DirectoryNotFoundException) { return true; } // First install has no data directory yet.
        catch (Exception) { return false; }
    }

    static Backup? Read(string path, TimeSpan age)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is <=0 or >32768) return null;
            var data = JsonSerializer.Deserialize<Backup>(File.ReadAllBytes(path));
            if (data?.Devices is not { Count: >0 and <=6 } entries ||
                entries.Any(e => e==null || !Roles.Contains(e.Role) || string.IsNullOrWhiteSpace(e.Id)) ||
                entries.Select(e => (e.Capture,e.Role)).Distinct().Count() != entries.Count ||
                (data.PendingCaptureMedia!=null && (string.IsNullOrWhiteSpace(data.PendingCaptureMedia) ||
                    !entries.Any(e => e.Capture && e.Role==Role.Console))) ||
                (data.PendingPlaybackMedia!=null && (string.IsNullOrWhiteSpace(data.PendingPlaybackMedia) ||
                    data.Cable!=null || !entries.Any(e => !e.Capture && e.Role==Role.Console))) ||
                data.CreatedUtc.Kind != DateTimeKind.Utc || data.CreatedUtc>DateTime.UtcNow.AddMinutes(2) ||
                DateTime.UtcNow - data.CreatedUtc > age) return null;
            return data;
        }
        catch (Exception) { return null; }
    }

    // Capture only the endpoints that were actually in use before installing
    // VB-CABLE. No recording, device names or library data enter this file.
    internal bool PrepareInstall(AudioSnapshot devices)
    {
        if (!Delete(staging) || devices.Failed) return false;
        List<Previous> before = [];
        foreach (bool capture in new[] {true,false})
        foreach (var role in Roles)
        {
            var endpoints = capture ? devices.Inputs : devices.Outputs;
            var selected = capture ? devices.Recording : devices.Playback;
            if (selected.TryGetValue(role,out var id) && endpoints.Any(x => AudioSnapshot.Same(id,x.Id) && !x.IsCable))
                before.Add(new Previous(capture,role,id));
        }
        return before.Count>0 && Write(staging,new Backup(DateTime.UtcNow,null,before));
    }

    internal bool DiscardInstall() => Delete(staging);

    internal bool FinishInstall()
    {
        var before = Read(staging,TimeSpan.FromHours(3));
        if (before==null || before.Cable!=null || !Write(installed,before)) return false;
        Delete(staging);
        // Some driver versions update roles now, others after Windows boots.
        return Restore(before);
    }

    internal bool RecoverInstall(bool afterBoot)
    {
        if (!File.Exists(installed)) return true;
        var before = Read(installed,TimeSpan.FromDays(7));
        if (before==null || before.Cable!=null) { Delete(installed); return false; }
        bool ok=Restore(before);
        if (ok && afterBoot) Delete(installed);
        return ok;
    }

    internal bool Startup()
    {
        var installedAt = Read(installed,TimeSpan.FromDays(7))?.CreatedUtc;
        bool afterBoot = installedAt.HasValue &&
            DateTime.UtcNow-TimeSpan.FromMilliseconds(Environment.TickCount64)>installedAt.Value;
        bool recovered = RestoreSession();
        return RecoverInstall(afterBoot) && recovered;
    }

    bool SetIfUnchanged(bool capture, Role role, string expected, string target)
    {
        var current=policy.Read(capture,role);
        if (AudioSnapshot.Same(current,target)) return true;
        if (!AudioSnapshot.Same(current,expected)) return false;
        return policy.Select(target,role) && AudioSnapshot.Same(policy.Read(capture,role),target);
    }

    Dictionary<Role,string?> Defaults(bool capture) =>
        Roles.ToDictionary(role => role, role => policy.Read(capture,role));

    // Some Windows configurations apply a Console write to Multimedia too.
    // Keep the pre-write selection even if it wasn't in the recovery journal
    // (a pre-existing cable or a manual change while transmitting).
    bool ApplyDefaults(bool capture, Dictionary<Role,string?> before, Dictionary<Role,string> targets,
        bool preserveMedia=true)
    {
        bool ok=true;
        foreach (var role in Roles)
        {
            if (!targets.TryGetValue(role,out var target)) continue;
            if (before[role] is not { } expected || !SetIfUnchanged(capture,role,expected,target))
            {
                ok=false;
                continue;
            }
            if (role==Role.Console && before[Role.Multimedia] is { } media &&
                !AudioSnapshot.Same(media,target) && AudioSnapshot.Same(policy.Read(capture,Role.Multimedia),target))
            {
                if (preserveMedia) targets.TryAdd(Role.Multimedia,media);
                before[Role.Multimedia]=target;
            }
        }
        // A later write can affect a sibling role, so verify the whole set.
        return ok && targets.All(pair => AudioSnapshot.Same(policy.Read(capture,pair.Key),pair.Value));
    }

    bool Restore(Backup backup)
    {
        bool restored = true;
        var next=backup;
        foreach (var group in backup.Devices.GroupBy(device => device.Capture))
        {
            bool capture=group.Key;
            var before=Defaults(capture);
            var media=before[Role.Multimedia];
            var console=group.FirstOrDefault(d => d.Role==Role.Console)?.Id;
            var pending=capture ? backup.PendingCaptureMedia : backup.PendingPlaybackMedia;
            var desiredMedia=pending ?? media;
            var entries=group.ToList();
            // A previous grouped write may have displaced a selection made
            // after the snapshot, or a role absent from the original journal.
            if (pending!=null)
            {
                entries.RemoveAll(d => d.Role==Role.Multimedia);
                entries.Add(new Previous(capture,Role.Multimedia,pending));
            }
            var targets=new Dictionary<Role,string>();
            foreach (var old in entries)
            {
                var current=before[old.Role];
                if (string.IsNullOrEmpty(current)) { restored=false; continue; }
                bool isMedia=old.Role==Role.Multimedia;
                if (AudioSnapshot.Same(current,old.Id))
                {
                    if (isMedia) pending=null;
                    continue;
                }
                var active=policy.Find(capture,current);
                if (active==null) { restored=false; continue; }
                // Retry only while our exact grouped side effect is present
                // or the driver took over again during reboot. A newer
                // physical selection belongs to the user.
                bool grouped=isMedia && pending!=null && AudioSnapshot.Same(current,console);
                bool driver=backup.Cable==null ? AudioSnapshot.DriverEndpoint(active,capture)
                    : active.IsCable && AudioSnapshot.Same(current,backup.Cable);
                if (!grouped && !driver)
                {
                    if (backup.Cable==null && !active.IsCable)
                        next=next.RememberChoice(capture,old.Role,current);
                    if (!isMedia) continue;
                    pending=null;
                    desiredMedia=current;
                    continue;
                }
                if (isMedia) desiredMedia=old.Id;
                if (policy.Find(capture,old.Id) is not { } target ||
                    (target.IsCable && !AudioSnapshot.Same(old.Id,backup.Cable)))
                {
                    restored=false;
                    continue;
                }
                targets.Add(old.Role,old.Id);
            }
            // Never reselect a cable as the Windows playback device while
            // the original local output is temporarily unplugged.
            bool preserveMedia=capture || AudioSnapshot.Same(desiredMedia,media);
            if (!ApplyDefaults(capture,before,targets,preserveMedia)) restored=false;
            if (pending!=null || before[Role.Multimedia]!=media)
            {
                var actual=policy.Read(capture,Role.Multimedia);
                if (AudioSnapshot.Same(actual,pending)) pending=null;
                else if (desiredMedia!=null && !AudioSnapshot.Same(actual,desiredMedia) &&
                    AudioSnapshot.Same(actual,console)) pending=desiredMedia;
            }
            next=capture ? next with { PendingCaptureMedia=pending } : next with { PendingPlaybackMedia=pending };
        }
        // Persist both directions together so a successful retry on one
        // side cannot erase a still-disconnected endpoint on the other.
        return (next==backup || Write(backup.Cable==null ? installed : session,next)) && restored;
    }

    internal bool RestoreSession()
    {
        if (!File.Exists(session)) return true;
        var backup = Read(session,TimeSpan.FromDays(30));
        if (backup==null || string.IsNullOrWhiteSpace(backup.Cable) || backup.Devices.Any(e => !e.Capture))
        {
            Delete(session);
            return false;
        }
        return Restore(backup) && Delete(session);
    }

    // Keep Windows sounds out of the outgoing cable. Only replace a default
    // pointing to the selected cable and only by a known, active local output.
    internal bool PreparePlayback(Settings settings, AudioSnapshot snapshot)
    {
        if (!settings.AutomaticAudio || settings.DirectMode) return true;
        var target=snapshot.Stereo(false);
        if (snapshot.Failed || target==null || !AudioSnapshot.Same(target.Id,settings.CableId)) return true;
        var before=Defaults(false);
        var targets=new Dictionary<Role,string>();
        foreach (var role in Roles)
        {
            var current=before[role];
            if (current==null) return false;
            var playing=snapshot.Outputs.FirstOrDefault(x => AudioSnapshot.Same(x.Id,current));
            if (playing==null || !AudioSnapshot.DriverEndpoint(playing,false)) continue;
            var local=snapshot.Physical(false,settings.MonitorId);
            if (local==null || policy.Find(false,local.Id) is not { IsCable:false }) return false;
            targets.Add(role,local.Id);
        }
        return ApplyDefaults(false,before,targets);
    }

    // Call only after WASAPI has started, and only for the verified pair.
    // The journal is durable before the very first switch. Record all
    // roles first, since Windows can group console and multimedia changes.
    internal bool Activate(Settings settings, AudioSnapshot snapshot)
    {
        if (!settings.AutomaticAudio || settings.DirectMode) return true;
        if (snapshot.Failed || snapshot.Stereo(true) is not { } cable ||
            !AudioSnapshot.Same(snapshot.Stereo(false)?.Id,settings.CableId) ||
            policy.Find(true,cable.Id) is not { } actual || !AudioSnapshot.Standard(actual,true) ||
            !RestoreSession()) return false;
        var changes = new List<Previous>();
        foreach (var role in Roles)
        {
            var id = policy.Read(true,role);
            if (AudioSnapshot.Same(id,cable.Id)) continue;
            if (id==null || policy.Find(true,id) is not { IsCable:false }) return false;
            changes.Add(new Previous(true,role,id));
        }
        if (changes.Count==0) return true;
        var saved = new Backup(DateTime.UtcNow,cable.Id,changes);
        if (!Write(session,saved)) return false;
        foreach (var entry in changes)
        {
            if (SetIfUnchanged(entry.Capture,entry.Role,entry.Id,cable.Id)) continue;
            RestoreSession();
            return false;
        }
        if (Roles.All(role => AudioSnapshot.Same(policy.Read(true,role),cable.Id))) return true;
        RestoreSession();
        return false;
    }
}
