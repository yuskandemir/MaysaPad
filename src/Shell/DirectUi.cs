using System.Windows.Media;

namespace MaysaPad;

public partial class MainWindow
{
    // An engine on the other route is never a substitute for the user's choice.
    bool RouteReady => audio.Running && (settings.DirectMode
        ? audio.DirectActive && !settings.DirectLocked : !audio.DirectActive);

    string StopAction => settings.DirectMode ? Strings.Get("LockClips") : Strings.Get("StopMix");

    string SendUnavailable => !settings.DirectMode
        ? Strings.Get("StartMixToSend")
        : settings.DirectLocked ? Strings.Get("UnlockToSend")
        : Strings.Get("DirectNotReady");

    void ShowDirectPower(bool ready)
    {
        bool locked = settings.DirectLocked;
        PowerIcon.Data = (Geometry)FindResource(ready ? "IClipLock" : locked ? "IClipUnlock" : "IRefresh");
        PowerText.Text = ready ? StopAction : locked ? Strings.Get("Unlock") : Strings.Get("Retry");
        Power.Background = Color("#39393B");
        Power.Foreground = Color(locked ? "#FF996E" : "#F3F3EF");
        if (!ready) Power.ToolTip = locked ? Strings.Get("EnableSending")
            : Strings.Get("RecheckMic");
    }

    void SetDirectLock(bool locked)
    {
        if (settings.DirectLocked == locked) return;
        settings.DirectLocked = locked;
        try { library.Save(settings); }
        catch { Notify(Strings.Get("LockNotSaved"), true); }
    }

    void StartDirect(Settings route)
    {
        if (string.IsNullOrWhiteSpace(route.MicId)) throw new InvalidOperationException(Strings.Get("ChooseMicSettings"));
        if (testing) throw new InvalidOperationException(Strings.Get("CheckNoDevices"));
        if (AudioEngine.DirectIssue(route.MicId) is string issue) throw new InvalidOperationException(issue);
        audio.StartDirect(route.MicId, route.MonitorId);
        if (!audio.DirectActive) throw new InvalidOperationException(Strings.Get("MicCheckFailed"));
    }

    void OnStartupLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        Loaded -= OnStartupLoaded;
        if (testing || !settings.DirectMode || settings.DirectLocked || audio.Running) return;
        EnableDirect();
        BindReport();
    }

    void EnableDirect()
    {
        try
        {
            StartDirect(settings);
            ClearToast();
            SetDirectLock(false);
        }
        catch (Exception ex)
        {
            audio.Stop();
            Notify(ex.Message, true);
        }
        RefreshStatus();
        Tick();
    }

    void ApplySettings(Settings next, SettingsWindow panel)
    {
        // The panic shortcut and tray are live while the sheet is open.
        var previous = settings;
        next.DirectLocked = previous.DirectLocked;
        bool wasActive = previous.DirectMode && RouteReady;
        bool keepSession = wasActive && next.DirectMode &&
            previous.MicId == next.MicId && previous.MonitorId == next.MonitorId;
        settings = next;
        if ((previous.StopKey != next.StopKey || previous.PanicKey != next.PanicKey) && Bind(true) is string error)
        {
            settings = previous;
            BindReport();
            panel.ShowError(error);
            return;
        }

        bool saving = false;
        try
        {
            if (!keepSession)
            {
                audio.Stop();
                if (next.DirectMode && !next.DirectLocked) StartDirect(next);
            }
            saving = true;
            library.Save(next);
        }
        catch (Exception ex)
        {
            settings = previous;
            string message = saving ? Strings.Get("SettingsSaveFailed") : ex.Message;
            if (!keepSession)
            {
                audio.Stop();
                if (wasActive)
                {
                    try { StartDirect(previous); }
                    catch { audio.Stop(); message += Strings.Get("ReconnectFailed"); }
                }
            }
            RefreshStatus();
            Tick();
            BindReport();
            panel.ShowError(message);
            return;
        }
        if (previous.Language != next.Language) ApplyLanguage();
        RefreshStatus();
        Tick();
        BindReport();
        CloseSheet();
    }
}
