using System.Collections;
using System.Globalization;
using System.Resources;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace MaysaPad.Localization;

// One explicit application culture, independent of the Windows display language.
// Never use translated labels as database keys, hotkeys or device identifiers.
internal static class Strings
{
    static readonly ResourceManager Catalog = new("MaysaPad.Localization.Strings", typeof(Strings).Assembly);
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
    static CultureInfo active = English;
    static ResourceDictionary? labels;

    public static CultureInfo Culture => active;
    public static string Code => active.TwoLetterISOLanguageName;
    public static bool IsTurkish => active == Turkish;
    public static string TimeFormat => IsTurkish ? @"m\:ss\,ff" : @"m\:ss\.ff";
    public static string SecondsFormat => IsTurkish ? @"s\,ff" : @"s\.ff";
    public static XmlLanguage Language => XmlLanguage.GetLanguage(active.Name);
    public static string Percent(double value) => IsTurkish ? $"%{Math.Round(value)}" : $"{Math.Round(value)}%";
    public static string Get(string key) => Read(key, active);
    public static string Format(string key, params object[] args) => string.Format(active, Get(key), args);
    static string Read(string key, CultureInfo culture) =>
        Catalog.GetString(key, culture) ?? throw new MissingManifestResourceException(key);

    internal static ResourceSet Entries(bool turkish) =>
        Catalog.GetResourceSet(turkish ? CultureInfo.GetCultureInfo("tr") : CultureInfo.InvariantCulture, true, false)
        ?? throw new MissingManifestResourceException("Missing MaysaPad language resources.");

    public static void Apply(string? code)
    {
        var culture = code == "tr" ? Turkish : English;
        if (labels != null && culture == active) return;
        var app = Application.Current;
        app.Dispatcher.VerifyAccess();
        var next = new ResourceDictionary { ["App.Language"] = XmlLanguage.GetLanguage(culture.Name) };
        foreach (DictionaryEntry entry in Entries(false))
        {
            string key = (string)entry.Key;
            next["Ui." + key] = Read(key, culture);
        }
        active = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        var dictionaries = app.Resources.MergedDictionaries;
        if (labels == null) dictionaries.Add(next);
        else dictionaries[dictionaries.IndexOf(labels)] = next;
        labels = next;
    }

    // A legacy library stores the three factory labels as text. Require both
    // the bundled media identity and an original title before translating one.
    public static void RefreshClip(Clip clip)
    {
        var key = clip.File switch
        {
            "345812FEBC572F059FE5CFF30A31C9FD7DA578F0378273206CC02BAB776BA14B.wav" => "Notification",
            "48505FBB0B475968AB6041F6B559FABDE2601C9117C0DC528188AB3B64B5BC2B.wav" => "LevelUp",
            "92FAED8160B88E705994C3ADA84D9D5BB612AEBC4533148DBFB2CBE194675B2A.wav" => "Countdown",
            _ => null
        };
        if (key != null && (clip.Name == Read(key, English) || clip.Name == Read(key, Turkish)))
            clip.Name = Get(key);
        clip.RefreshLanguage();
    }
}

public sealed class PercentageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double level ? Strings.Percent(level) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
