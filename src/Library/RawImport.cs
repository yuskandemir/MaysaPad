using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MaysaPad;

public partial class MainWindow
{
    long rawBytes;
    TaskCompletionSource<RawAudio?>? rawChoice;
    RawAudio? RawSelection()
    {
        if(RawCodec.SelectedItem is not RawEncoding codec || RawRate.SelectedIndex<0 || RawChannels.SelectedIndex<0)
            return null;
        return new RawAudio(codec,RawAudio.Rates[RawRate.SelectedIndex],RawAudio.ChannelCounts[RawChannels.SelectedIndex]);
    }

    async Task<RawAudio?> ChooseRaw(string file,RawOptionsNeeded request,bool batch,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var prior=Keyboard.FocusedElement;
        var choice=new TaskCompletionSource<RawAudio?>(TaskCreationOptions.RunContinuationsAsynchronously);
        rawChoice=choice;
        using var cancel=token.Register(()=>choice.TrySetCanceled(token));
        try
        {
            ClearToast();
            rawBytes=request.Size;
            RawName.Text=Path.GetFileName(file);
            RawName.ToolTip=RawName.Text;
            RawSkip.Content=batch?Strings.Get("Skip"):Strings.Get("Cancel");
            RawCodec.ItemsSource=RawAudio.Encodings;
            RawRate.ItemsSource=RawAudio.Rates.Select(hz=>hz.ToString("#,0",Strings.Culture)+" Hz").ToArray();
            RawChannels.ItemsSource=RawAudio.ChannelLabels;
            RawCodec.SelectedItem=request.Suggested;
            RawRate.SelectedIndex=Array.IndexOf(RawAudio.Rates,request.Suggested.Id is "alaw" or "mulaw"?8000:48000);
            RawChannels.SelectedIndex=0;
            UpdateRawTime();
            RawLayer.Visibility=Visibility.Visible;
            UpdateOverlay();
            Fade(RawLayer,0,1,120);
            Rise(RawPanel,6,140);
            RawCodec.Focus();
            return await choice.Task;
        }
        finally
        {
            rawChoice=null;
            RawLayer.Visibility=Visibility.Collapsed;
            UpdateOverlay();
            if(prior is UIElement {IsEnabled:true,IsVisible:true} active)active.Focus();
            else AddButton.Focus();
        }
    }

    void RawChanged(object s,SelectionChangedEventArgs e)=>UpdateRawTime();

    void UpdateRawTime()
    {
        var selection=RawSelection();
        if(selection==null)return;
        string? error=selection.Problem(rawBytes);
        RawAccept.IsEnabled=error==null;
        RawLength.Foreground=error==null?Color("#C3C3BF"):Color("#FFAC88");
        RawLength.Text=error??Strings.Get("EstimatedDuration")+TimeSpan.FromSeconds(selection.Duration(rawBytes)).ToString(Strings.TimeFormat);
    }

    void RawDone(object s,RoutedEventArgs e)=>rawChoice?.TrySetResult(s==RawAccept?RawSelection():null);
}
