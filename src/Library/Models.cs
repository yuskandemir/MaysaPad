using System.ComponentModel;
namespace MaysaPad;

public sealed class Settings
{
    public string Language { get; set; } = "en";
    public string? MicId {get;set;}
    public string? MonitorId {get;set;}
    public string? CableId {get;set;}
    public bool DirectMode {get;set;}
    public bool DirectLocked {get;set;}
    public float MicGain {get;set;} = 1;
    public bool Monitor {get;set;} = true;
    public bool AutomaticAudio {get;set;} = true;
    public bool MinimizeToTray {get;set;} = true;
    public string StopKey {get;set;} = "Ctrl+Shift+S";
    public string PanicKey {get;set;} = "Ctrl+Shift+X";
    public Settings Copy() => (Settings)MemberwiseClone();
}

public sealed class Clip : INotifyPropertyChanged
{
    public string File {get;set;} = "";
    // Stored media can be PCM even when the user picked a different format.
    public string? SourceFormat {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public string Format => SourceFormat ?? Path.GetExtension(File).TrimStart('.').ToUpperInvariant();
    string name="",hotkey="";
    public string Name
    {
        get=>name;
        set {
            if(name==value)return;
            name=value;
            PropertyChanged?.Invoke(this,new(nameof(Name)));
        }
    }
    public string Hotkey
    {
        get=>hotkey;
        set {
            if(hotkey==value)return;
            hotkey=value;
            PropertyChanged?.Invoke(this,new(nameof(Hotkey)));
            PropertyChanged?.Invoke(this,new(nameof(KeyText)));
            PropertyChanged?.Invoke(this,new(nameof(KeyLines)));
            PropertyChanged?.Invoke(this,new(nameof(LongKey)));
        }
    }
    bool favorite;
    public bool Favorite
    {
        get => favorite;
        set {
            if (favorite == value) return;
            favorite = value;
            PropertyChanged?.Invoke(this,new(nameof(Favorite)));
            PropertyChanged?.Invoke(this,new(nameof(FavoriteAction)));
        }
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public string FavoriteAction => Favorite ? Strings.Get("RemoveFavorite") : Strings.Get("AddFavorite");
    public double Seconds {get;set;}
    public string Duration => TimeSpan.FromSeconds(Seconds).ToString(@"m\:ss");
    [System.Text.Json.Serialization.JsonIgnore] public string? WavePath {get;set;}
    [System.Text.Json.Serialization.JsonIgnore] public string ExactLength => TimeSpan.FromSeconds(Seconds).ToString(Strings.TimeFormat);
    public string KeyText => string.Join("+",Hotkey.Split('+').Select(Shortcuts.Label));
    [System.Text.Json.Serialization.JsonIgnore] public bool LongKey => KeyText.Length > 18 && Hotkey.Contains('+');
    [System.Text.Json.Serialization.JsonIgnore] public string KeyLines {
        get {
            string text = KeyText;
            if (!LongKey) return text;
            // Keep the final key intact, including labels such as "Vol +".
            // Prefer a balanced break between complete modifier names.
            var tokens = Hotkey.Split('+').Select(Shortcuts.Label).ToArray();
            int split = tokens[0].Length + 1, end = split;
            for (int i = 1; i < tokens.Length - 1; i++)
            {
                end += tokens[i].Length + 1;
                if (Math.Abs(2*end - text.Length) < Math.Abs(2*split - text.Length)) split = end;
            }
            return text.Insert(split,"\n");
        }
    }
    public string VolumeText => Strings.Percent(100 * Volume);
    float volume = .8f;
    public float Volume {get => volume; set {
        if (volume == value) return;
        volume = value;
        PropertyChanged?.Invoke(this,new(nameof(VolumeText)));
    }}
    internal void RefreshLanguage()
    {
        foreach (string property in new[]{ nameof(FavoriteAction), nameof(KeyText), nameof(KeyLines),
            nameof(LongKey), nameof(ExactLength), nameof(VolumeText) })
            PropertyChanged?.Invoke(this, new(property));
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    public Clip Copy() { var c=(Clip)MemberwiseClone(); c.PropertyChanged=null; return c; }
}
