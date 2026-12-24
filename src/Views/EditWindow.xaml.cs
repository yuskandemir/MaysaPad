using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MaysaPad;

public partial class EditWindow : UserControl
{
    private readonly Clip _clip;
    private readonly ShortcutField _shortcut;
    private readonly string _details;
    private bool _listening, _compact;
    public event Action? Accepted;
    public event Action? Cancelled;
    public event Action<float>? Preview;
    internal event Action? StopPreview;
    internal event Action<float>? PreviewGain;
    internal string File => _clip.File;

    internal EditWindow(Clip copy, bool focusHotkey = false, bool tourPreview = false)
    {
        InitializeComponent();
        _clip = copy;
        ClipName.TextChanged += (_, _) =>
        {
            int length = ClipName.Text.Length;
            NameCount.Visibility = length >= ClipName.MaxLength - 30 ? Visibility.Visible : Visibility.Hidden;
            NameCount.Text = $"{length} / {ClipName.MaxLength}";
            ShowError("");
        };
        ClipName.Text = copy.Name;
        ClipName.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Return || args.ReadModifiers() != ModifierKeys.None) return;
            args.Handled = true;
            Save(ClipName, args);
        };
        Level.Value = Math.Round(copy.Volume * 100);
        Level.ValueChanged += (_, _) =>
        {
            if (_listening) PreviewGain?.Invoke((float)(Level.Value / 100));
        };
        PreviewWave.SourcePath = copy.WavePath;
        PreviewWave.Seconds = copy.Seconds;
        _details = (copy.Format.Length == 0 ? "" : copy.Format + "   ·   ") + Time(copy.Seconds);
        Details.Text = _details;
        SizeChanged += (_, _) => FitEditor();
        ClipName.GotKeyboardFocus += (_, _) => EditScroll.ScrollToTop();
        Shortcut.GotKeyboardFocus += (_, _) => EditScroll.ScrollToEnd();
        _shortcut = new ShortcutField(Shortcut, ClearKey, copy.Hotkey, ShowError);
        if (tourPreview) return;
        Loaded += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            if (focusHotkey) Shortcut.Focus();
            else
            {
                ClipName.Focus();
                ClipName.SelectAll();
                ClipName.BringIntoView();
            }
        }, DispatcherPriority.Input);
    }

    private static string Time(double seconds) => TimeSpan.FromSeconds(seconds).ToString(Strings.TimeFormat);

    // Short windows keep transport, waveform and duration on a single line.
    private void FitEditor()
    {
        bool small = ActualHeight < 535;
        if (small == _compact) return;
        _compact = small;
        NameRow.Margin = small ? new Thickness(0, 3, 0, 4) : new Thickness(0, 11, 0, 7);
        LevelRow.Margin = small ? new Thickness(0, 10, 0, 0) : new Thickness(0, 20, 0, 5);
        PreviewFrame.Margin = new Thickness(0, small ? 5 : 11, 0, 0);
        PreviewFrame.Padding = new Thickness(small ? 8 : 11);
        Grid.SetRow(PreviewWave, small ? 1 : 0);
        Grid.SetColumn(PreviewWave, small ? 1 : 0);
        Grid.SetColumnSpan(PreviewWave, small ? 1 : 3);
        PreviewWave.Margin = small ? new Thickness(11, 0, 11, 0) : new Thickness(0, 1, 0, 10);
        PreviewWave.Height = small ? 30 : 62;
        Details.ToolTip = small ? _details : null;
        if (!_listening) Details.Text = small ? Time(_clip.Seconds) : _details;
        ShortcutRow.Margin = small ? new Thickness(0, 10, 0, 4) : new Thickness(0, 21, 0, 7);
        ShortcutHelp.Margin = small ? new Thickness(0, 5, 0, 5) : new Thickness(0, 8, 0, 10);
    }

    internal void SyncPreview(bool active, double seconds)
    {
        if (_listening != active)
        {
            _listening = active;
            ListenLabel.Text = active ? Strings.Get("Stop") : Strings.Get("Preview");
            AutomationProperties.SetName(ListenButton, active ? Strings.Get("StopListening") : Strings.Get("PreviewClip"));
            ListenIcon.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            StopIcon.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (!active)
            {
                PreviewWave.Progress = 0;
                Details.Text = _compact ? Time(_clip.Seconds) : _details;
            }
        }
        if (!active) return;
        PreviewWave.Progress = _clip.Seconds > 0 ? Math.Clamp(seconds / _clip.Seconds, 0, 1) : 0;
        string clock = Time(Math.Min(seconds, _clip.Seconds));
        Details.Text = _compact ? clock : clock + " / " + Time(_clip.Seconds);
    }

    public void ShowError(string text)
    {
        ErrorNotice.Text = text;
        ErrorNotice.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PlayPreview(object sender, RoutedEventArgs e)
    {
        if (_listening) StopPreview?.Invoke();
        else Preview?.Invoke((float)(Level.Value / 100));
    }

    private void Cancel(object sender, RoutedEventArgs e) => Cancelled?.Invoke();

    private void Save(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ClipName.Text))
        {
            ShowError(Strings.Get("EnterName"));
            ClipName.Focus();
            EditScroll.ScrollToTop();
            return;
        }
        _clip.Name = ClipName.Text.Trim();
        _clip.Hotkey = _shortcut.Value;
        _clip.Volume = (float)(Level.Value / 100);
        Accepted?.Invoke();
    }
}

// Shortcut fields record chords. An editable text caret would imply that the user could type a name here.
internal sealed class ShortcutField
{
    private readonly Button _field, _clear;
    private readonly StackPanel _keys = new() { Orientation = Orientation.Horizontal };
    private readonly Action<string> _showError;
    private static readonly Brush Cap = Frozen(47, 47, 49);
    private static readonly Brush CapLine = Frozen(74, 74, 77);
    private bool _pending;
    public string Value { get; private set; }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    internal ShortcutField(Button field, Button clear, string value, Action<string> showError)
    {
        _field = field;
        _clear = clear;
        _showError = showError;
        Value = value;
        field.MinHeight = 41;
        field.FocusVisualStyle = null; // The recorder always draws its own focus border while it listens.
        field.HorizontalContentAlignment = HorizontalAlignment.Left;
        field.BorderThickness = new Thickness(1);
        field.Padding = new Thickness(12, 5, 40, 5);
        field.SetResourceReference(Control.BackgroundProperty, "Field");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new System.Windows.Shapes.Path
        {
            Style = (Style)field.FindResource("Glyph"),
            Data = (Geometry)field.FindResource("IKeyboard"),
            Width = 17, Height = 15, Margin = new Thickness(0, 0, 11, 0)
        });
        row.Children.Add(_keys);
        field.Content = row;
        field.PreviewKeyDown += Capture;
        field.PreviewKeyUp += Release;
        field.GotKeyboardFocus += (_, _) => Render();
        field.LostKeyboardFocus += (_, _) => Render();
        field.Click += (_, _) => field.Focus();
        clear.Click += (_, _) => Clear();
        Render();
    }

    private void Render(string? pending = null)
    {
        _pending = pending != null;
        bool focused = _field.IsKeyboardFocused;
        _field.SetResourceReference(Control.BorderBrushProperty, focused ? "AccentOrange" : "Edge");
        _field.SetResourceReference(Control.ForegroundProperty, focused ? "AccentOrange" : "Sub");
        _clear.Visibility = Value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _keys.Children.Clear();

        string[] parts = (pending ?? Value).Split('+', StringSplitOptions.RemoveEmptyEntries);
        var labels = parts.Select(Shortcuts.Label).ToArray();
        if (labels.Length == 0)
        {
            _keys.Children.Add(new TextBlock {
                Text = focused ? Strings.Get("PressKeys") : Strings.Get("AssignHotkey"),
                Foreground = (Brush)_field.FindResource(focused ? "Fg" : "Sub"),
                VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Normal
            });
        }
        else FillCaps(_keys,labels);
        var help = labels.Length == 0 ? Strings.Get("AssignHotkey") : string.Join(" + ", labels);
        _field.ToolTip = !_pending && labels.Any(label => label.Length > 10) ? help : null;
        AutomationProperties.SetHelpText(_field, help);
    }

    internal static void FillCaps(Panel host, IEnumerable<string> labels)
    {
        foreach (var label in labels)
        {
            if (host.Children.Count != 0)
                host.Children.Add(new TextBlock {
                    Text = "+", Margin = new Thickness(5, 0, 5, 0), FontSize = 12,
                    Foreground = (Brush)host.FindResource("Sub"), VerticalAlignment = VerticalAlignment.Center
                });
            host.Children.Add(new Border {
                Background = Cap, BorderBrush = CapLine, BorderThickness = new Thickness(1, 1, 1, 2),
                CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock {
                    Text = label, Foreground = (Brush)host.FindResource("Fg"),
                    FontSize = 12, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
                    // Avoid pixel-rounding ellipses on short keys at fractional DPI.
                    TextTrimming = label.Length > 10 ? TextTrimming.CharacterEllipsis : TextTrimming.None,
                    MinWidth = label switch { "Ctrl" => 23, "Alt" => 17, "Shift" => 29, _ => 9 },
                    MaxWidth = 82
                }
            });
        }
    }



    private void Clear()
    {
        Value = "";
        _field.Focus();
        Render();
        _showError("");
    }

    private static string Modifiers(ModifierKeys mods) =>
        ((mods & ModifierKeys.Control) != 0 ? "Ctrl+" : "")
        + ((mods & ModifierKeys.Alt) != 0 ? "Alt+" : "")
        + ((mods & ModifierKeys.Shift) != 0 ? "Shift+" : "");

    private void Release(object sender, KeyEventArgs e)
    {
        if (!_pending) return;
        string prefix = Modifiers(e.ReadModifiers());
        Render(prefix.Length == 0 ? null : prefix);
    }

    private void Capture(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = e.ReadModifiers();
        if (key is Key.Tab or Key.Escape or Key.Return || (key == Key.F4 && mods == ModifierKeys.Alt)) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift)
        {
            Render(Modifiers(mods));
            return;
        }
        if (key is Key.LWin or Key.RWin) return;
        if (key is Key.Delete or Key.Back) { Clear(); return; }
        if ((mods & ModifierKeys.Windows) != 0 || key == Key.F12 || KeyInterop.VirtualKeyFromKey(key) == 0)
        {
            _showError(Strings.Get("InvalidHotkey"));
            return;
        }
        if (mods == ModifierKeys.None && key is not (>= Key.F1 and <= Key.F24))
        {
            _showError(Strings.Get("UseModifiers"));
            return;
        }
        string chord = Modifiers(mods) + key;
        if (Shortcuts.Reserved(chord))
        {
            _showError(Strings.Get("ReservedHotkey"));
            return;
        }
        Value = chord;
        Render();
        _showError("");
    }
}
