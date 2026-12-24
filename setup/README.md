# Windows installer

[Download 1.0.0](https://github.com/yuskandemir/MaysaPad/releases/tag/v1.0.0) · [User guide](../docs/UserGuide.txt) · [Build instructions](../docs/Build.md)

MaysaPad supports x64 PCs running Windows 10 version 2004 or later, or Windows 11. Setup installs the app for the current account under `%LOCALAPPDATA%\Programs\MaysaPad`, adds a Start menu entry and offers a desktop shortcut. The library and preferences live under `%LOCALAPPDATA%\MaysaPad`.

## Install or upgrade

1. Save your work. Quit any running copy using **Quit MaysaPad** in the system tray. If you recently removed VB-CABLE, restart Windows before reinstalling the driver.
2. Open `MaysaPad-Setup-1.0.0-win-x64.exe`. Keep the existing installation folder when updating. Select **Next**.
3. For sending, keep **Install the VB-CABLE driver** selected if offered. Read the driver information and choose **Install**. Windows may request administrator permission. If you decline, the app can still preview clips.
4. A verified new driver install can start a **10-second restart countdown**. Press any key, click **Cancel** or close the countdown to defer. [Restart Windows](https://vb-audio.com/Cable/) before using the new driver. An existing driver is left alone.
5. Open MaysaPad from Start. Use the [Sound Recorder check](../docs/Routing.md) to verify both speech and clips.

The installer uses the existing MaysaPad application ID. When updating 0.5.5, setup retires the two older guide and dependency files only if their contents exactly match the old release. The new equivalents are `UserGuide.txt` and `licenses\Dependencies.txt`.

## Device recovery and restarts

Setup takes a snapshot of recording and playback roles before starting the driver. If the virtual cable replaces an active device, the helper attempts to restore the previous device. The app checks again on the next launch. It starts the microphone only when you start mixing.

The countdown requires a visible advance notice, a driver exit code of 0 or 3010, a confirmed service and successful audio preference checks. Setup defers the restart if saving or restoring device choices fails. Restart Windows manually and confirm that your microphone and speakers are selected under **Settings → System → Sound**.

The countdown runs in its own window. Losing focus, locking the session, sleeping, a long pause in the interface or a helper failure cancels automatic restart. Only the interactive installer can request a restart after the countdown finishes. It checks the service again and calls [Windows shutdown](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/shutdown) with `/r /t 0` and no force flag. Save open files before using setup.

| [Setup switch](https://jrsoftware.org/inno-setup/documentation/topic_setupcmdline.htm) | Effect |
| --- | --- |
| `/NORESTART` | Disables the restart countdown. Restart Windows manually after a new driver install. |
| `/SILENT` or `/VERYSILENT` | Installs just the app. Skips driver installation and the countdown. |

## Removal

Quit the app. Select **MaysaPad → Uninstall** in Windows Installed apps. Your library, settings and the shared VB-CABLE driver stay in place. To remove the driver too, first switch other apps to a physical microphone. Use VB-Audio’s separate uninstaller and restart Windows.

## Build and verify

Run this command from the repository root in 64-bit PowerShell 7 with the pinned .NET 10 SDK.

```powershell
.\Build-Setup.ps1 -Fetch -Verify
```

The output is `dist\MaysaPad-Setup-1.0.0-win-x64.exe` with a SHA-256 sidecar. The app folder is `dist\MaysaPad-1.0.0`. To rebuild this version, use tag `v1.0.0`.

- `-Fetch` lets [Prepare-Tools.ps1](Prepare-Tools.ps1) and [PrepareCodec.ps1](../codecpack/PrepareCodec.ps1) retrieve missing tools. The scripts compare pinned SHA-256 values. Inno Setup 7.1.1 x64 is verified and extracted to `.tooling\setup\Inno`. To reuse that version, supply `-Compiler` with the full path to `ISCC.exe`. NuGet may need separate network access.
- `-Verify` compiles a [test installer](MaysaPad.iss) with a separate ID. The [suite](Test-Setup.ps1) checks 28 cases, including installation, repair, removal, declined elevation, snapshot failures, countdown cancellation and restart decisions. A [test probe](CableProbe.cs) replaces the driver and checks the arguments, hidden launch and working directory. Windows shortcuts are redirected. No driver installation, audio policy change or restart request is compiled into this test path. See `.tooling\setup\results.json`.
- `-SkipBuild` reuses the current published application. Run the separate [application checks](../tests/README.md) before using this option.
- The original standard driver archive belongs at `dist\Driver\VBCABLE_Driver_Pack46.zip`. If the pinned FFmpeg build expires, place `MaysaPad-1.0.0-ffmpeg.zip` in the source root. See the [recorded versions and hashes](../licenses/FFmpeg.txt).

## Distribution

[VB-CABLE](https://www.vb-cable.com/) is donationware from VB-Audio Software. [Donations and license purchases are welcome](https://vb-audio.com/Services/licensing.htm). Setup embeds the original standard archive. When selected in the interactive wizard, the vendor executable runs with `-i -h` after verification. Setup waits for the result and checks the service. Review the [vendor notice](VB-CABLE.txt) and [third-party terms](../THIRD_PARTY.md) before distributing your build.

The MaysaPad executable and installer are unsigned. The experimental extension, hardware-specific driver templates and QA binaries are excluded. Test real driver installation and restart behavior separately from the isolated suite.
