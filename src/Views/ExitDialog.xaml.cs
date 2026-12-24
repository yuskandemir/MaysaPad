using System.Windows;
namespace MaysaPad;

internal enum ExitChoice { Cancel, KeepRunning, Stop }

public partial class ExitDialog : Window
{
    internal ExitChoice Choice { get; private set; }
    internal ExitDialog(bool toTray, bool automatic=false)
    {
        InitializeComponent();
        Question.Text=toTray ? Strings.Get("KeepMixTitle") : Strings.Get("QuitTitle");
        Explanation.Text=toTray
            ? Strings.Get("KeepMixBody")
            : automatic ? Strings.Get("QuitMixAuto")
            : Strings.Get("QuitMixManual");
        Continue.Visibility=toTray?Visibility.Visible:Visibility.Collapsed;
        Finish.Content=toTray?Strings.Get("StopAndMinimize"):Strings.Get("QuitApp");
        Loaded+=(_,_)=>CancelChoice.Focus();
    }
    private void Choose(object sender,RoutedEventArgs args)
    {
        Choice=sender==Continue ? ExitChoice.KeepRunning : ExitChoice.Stop;
        DialogResult=true;
    }
}
