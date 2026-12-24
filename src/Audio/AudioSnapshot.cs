using NAudio.CoreAudioApi;

namespace MaysaPad;

// Only IDs, friendly names and role assignments cross the worker/UI boundary.
// A missing role is not the same thing as a default selected for another role.
internal sealed class AudioSnapshot
{
    internal List<AudioDevice> Inputs { get; init; } = [];
    internal List<AudioDevice> Outputs { get; init; } = [];
    internal Dictionary<Role,string> Recording { get; init; } = [];
    internal Dictionary<Role,string> Playback { get; init; } = [];
    internal bool Failed { get; init; }
    internal static AudioSnapshot Read()
    {
        bool failed = false;
        List<AudioDevice> Scan(bool capture, Dictionary<Role,string> selected)
        {
            try { return AudioEngine.Devices(capture, selected); }
            catch (Exception) { failed = true; selected.Clear(); return []; }
        }
        Dictionary<Role,string> recording = [], playback = [];
        return new AudioSnapshot {
            Inputs = Scan(true, recording), Outputs = Scan(false, playback),
            Recording = recording, Playback = playback, Failed = failed
        };
    }

    internal static bool Same(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && string.Equals(a,b,StringComparison.OrdinalIgnoreCase);

    // Don't pair a different VB cable, Point or multichannel endpoint with
    // the standard stereo driver. Ambiguous pairs need an explicit choice.
    internal static bool Standard(AudioDevice d, bool capture)
    {
        var prefix = capture ? "CABLE Output" : "CABLE Input";
        return d.IsCable && (d.Name.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
            d.Name.StartsWith(prefix+" (", StringComparison.OrdinalIgnoreCase));
    }
    internal static bool DriverEndpoint(AudioDevice d, bool capture) =>
        Standard(d,capture) || (!capture && d.IsCable &&
            (d.Name.Equals("CABLE In 16ch",StringComparison.OrdinalIgnoreCase) ||
             d.Name.StartsWith("CABLE In 16ch (",StringComparison.OrdinalIgnoreCase)));
    internal AudioDevice? Stereo(bool capture) =>
        Only((capture ? Inputs : Outputs).Where(d => Standard(d,capture)));

    static AudioDevice? Only(IEnumerable<AudioDevice> choices)
    {
        using var it = choices.GetEnumerator();
        if (!it.MoveNext()) return null;
        var first = it.Current;
        return it.MoveNext() ? null : first;
    }

    internal AudioDevice? Physical(bool capture, string? saved = null)
    {
        var choices = (capture ? Inputs : Outputs).Where(d => !d.IsCable).ToArray();
        AudioDevice? ById(string? id) => choices.FirstOrDefault(d => Same(d.Id,id));
        if (!string.IsNullOrEmpty(saved)) return ById(saved);
        var roles = capture ? Recording : Playback;
        Role[] order = capture ? [Role.Communications,Role.Console,Role.Multimedia] :
            [Role.Multimedia,Role.Console,Role.Communications];
        foreach (var role in order)
            if (roles.TryGetValue(role,out var id) && ById(id) is { } match) return match;
        return Only(choices.Where(d => d.IsDefault)) ?? Only(choices);
    }

    internal bool Fill(Settings s)
    {
        if (!s.AutomaticAudio || s.DirectMode || Failed) return false;
        var before = (s.MicId,s.CableId,s.MonitorId);
        s.MicId ??= Physical(true)?.Id;
        s.CableId ??= Stereo(false)?.Id;
        s.MonitorId ??= Physical(false)?.Id;
        return before != (s.MicId,s.CableId,s.MonitorId);
    }
}
