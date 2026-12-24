using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
namespace MaysaPad;

internal static class KeyInput
{
    internal static ModifierKeys ReadModifiers(this KeyEventArgs e)
    {
#if DEBUG
        if (e is TestKeyEvent synthetic) return synthetic.Chord;
#endif
        return e.KeyboardDevice.Modifiers;
    }
}

internal sealed partial class Shortcuts : IDisposable
{
    [DllImport("user32.dll", SetLastError=true)] static extern bool RegisterHotKey(nint hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd,int id);
    readonly HwndSource source;
    readonly Dictionary<int,Action> map=[];
    int next;
    internal string? PanicIssue { get; private set; }
    internal string? StopIssue { get; private set; }
    internal string? ControlIssue => PanicIssue ?? StopIssue;
    public Shortcuts(nint hwnd) { source=HwndSource.FromHwnd(hwnd)!; source.AddHook(Hook); }
    nint Hook(nint hwnd,int msg,nint w,nint l,ref bool handled)
    {
        if (msg==0x312 && map.TryGetValue((int)w,out var callback))
        {
            handled=true;
            source.Dispatcher.BeginInvoke(()=>{if(map.TryGetValue((int)w,out var current) && current==callback)callback();});
        }
        return 0;
    }
    // Avoid sending audio when the user means to edit, open the menu or search.
    internal static bool Reserved(string chord) =>
        chord is "Ctrl+F" or "F2" or "Shift+F10" or "Apps";
    internal static string Label(string key)
    {
        if (key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1])) return key[1..];
        return key switch
        {
            "Space" => Strings.Get("SpaceKey"), "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→",
            "Next" or "PageDown" => "PgDn", "Prior" or "PageUp" => "PgUp",
            "Capital" => "Caps Lock", "Snapshot" => "PrtSc", "Scroll" => "Scroll Lock",
            "OemPlus" => "+", "OemMinus" => "-", "OemComma" => ",", "OemPeriod" => ".",
            "VolumeMute" => Strings.Get("VolumeMute"), "VolumeUp" => Strings.Get("VolumeUp"), "VolumeDown" => Strings.Get("VolumeDown"),
            "MediaPlayPause" => Strings.Get("PlayPause"), "MediaStop" => Strings.Get("Stop"),
            "MediaNextTrack" => Strings.Get("NextTrack"), "MediaPreviousTrack" => Strings.Get("PreviousTrack"),
            _ => key
        };
    }
    public void Clear()
    {
        foreach(var id in map.Keys) UnregisterHotKey(source.Handle,id);
        map.Clear();
        PanicIssue=StopIssue=null;
    }
    public string? Apply(Settings s,IEnumerable<Clip> clips, Action kill, Action stop, Action<Clip> play,bool pause)
    {
        Clear();
        HashSet<string> seen=new(StringComparer.OrdinalIgnoreCase);
        string? Bind(string shortcut,Action act,bool skip=false)
        {
            if(string.IsNullOrWhiteSpace(shortcut))return null;
            if(Reserved(shortcut))return shortcut+Strings.Get("ReservedKey");
            if(!seen.Add(shortcut))return shortcut+Strings.Get("DuplicateKey");
            if(skip) return null;
            string[] parts=shortcut.Split('+');
            uint mods=0x4000;
            if(parts.Contains("Ctrl")) mods|=2;
            if(parts.Contains("Shift")) mods|=4;
            if(parts.Contains("Alt")) mods|=1;
            if(++next>=0xbfff)next=1;
            if(!Enum.TryParse<Key>(parts.Last(),out var key) || key is Key.None or Key.F12 ||
                !RegisterHotKey(source.Handle,next,mods,(uint)KeyInterop.VirtualKeyFromKey(key)))
                return shortcut+Strings.Get("BlockedKey");
            map.Add(next,act);
            return null;
        }
        // Keep either working stop action, but never arm clip shortcuts if a
        // configured control failed. An intentionally empty control is valid.
        PanicIssue=Bind(s.PanicKey,kill);
        StopIssue=Bind(s.StopKey,stop);
        if(ControlIssue!=null)return ControlIssue;
        string? error=null;
        foreach(var c in clips)
        {
            var issue=Bind(c.Hotkey,()=>play(c),pause);
            error??=issue;
        }
        return error;
    }
    public void Dispose() {Clear();source.RemoveHook(Hook);}
}
