using System.Windows;

namespace MaysaPad;

public partial class MainWindow
{
    AudioRouting? routing;
    long activation;
    bool preparingAudio;

    // Only the ordinary singleton launch opts into system changes. Preview,
    // diagnostics, setup countdown and test windows never arm this path.
    internal void EnableAutomaticAudio(AudioRouting controller)
    {
        routing=controller;
        if (!controller.Startup()) Loaded+=ReportRecovery;
        if (settings.AutomaticAudio && !settings.DirectMode)
            _=SelectDevices(settings,ScanDevices());

        void ReportRecovery(object sender,RoutedEventArgs e)
        {
            Loaded-=ReportRecovery;
            Notify(Strings.Get("RestoreMissing"),true);
        }
    }

    async Task SelectDevices(Settings original,Task<AudioSnapshot> read)
    {
        var result=await read;
        if (closed || settings!=original || audio.Running || preparingAudio) return;
        result.Fill(original);
    }

    void RestoreAudio()
    {
        if (routing?.RestoreSession()==false && !closed)
            Notify(Strings.Get("RestoreFailed"),true);
    }

    void CancelPreparation()
    {
        if (!preparingAudio) return;
        ++activation;
        preparingAudio=false;
        if (!closed) RefreshStatus();
    }

    internal void SessionEnding()
    {
        quitting=true;
        CancelPreparation();
        if (!settings.DirectMode && audio.Running) audio.Stop();
        RestoreAudio();
    }

    async Task StartTransmission()
    {
        if (preparingAudio) { CancelPreparation(); return; }
        if (routing==null)
        {
            if (settings.MicId==null || settings.CableId==null) Configure();
            return;
        }
        var attempt=++activation;
        var original=settings;
        try
        {
            preparingAudio=true;
            RefreshStatus();
            // A second press or closing/minimising during a slow device scan
            // cancels this request before an input stream can be opened.
            var devices=await ScanDevices(fresh:true);
            if (closed || attempt!=activation || settings!=original || Overlay ||
                WindowState==WindowState.Minimized || !IsVisible || Touring || audio.Running) return;
            devices.Fill(original);
            if (devices.Failed || original.MicId==null || original.CableId==null ||
                devices.Physical(true,original.MicId)==null ||
                !devices.Outputs.Any(d=>d.IsCable && AudioSnapshot.Same(d.Id,original.CableId)))
            {
                Configure();
                return;
            }
            if (testing) return; // No verification window opens a microphone.
            if (!routing.PreparePlayback(original,devices))
            {
                Notify(Strings.Get("SelectSafePlayback"),true);
                return;
            }
            audio.MicGain=original.MicGain;
            audio.Start(original.MicId,original.CableId,original.MonitorId,devices);
            ClearToast();
            if (audio.Running && !routing.Activate(original,devices))
                Notify(Strings.Get("ManualRouteRequired"),true);
            if (!audio.Running) RestoreAudio();
        }
        catch (Exception ex)
        {
            audio.Stop();
            RestoreAudio();
            Notify(ex.Message,true);
        }
        finally
        {
            if (!closed && attempt==activation)
            {
                preparingAudio=false;
                RefreshStatus();BindReport();Tick();
            }
        }
    }
}
