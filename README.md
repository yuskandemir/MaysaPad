<h1 align="center"><img src="src/Assets/Logo.png" width="42" alt="" align="absmiddle"> MaysaPad</h1>

<p align="center">A Windows soundboard for games, calls and recordings.</p>

<p align="center">
  <a href="https://github.com/yuskandemir/MaysaPad/releases/download/v1.0.0/MaysaPad-Setup-1.0.0-win-x64.exe"><strong>Download for Windows x64</strong></a><br>
  <a href="https://github.com/yuskandemir/MaysaPad/releases/download/v1.0.0/MaysaPad-1.0.0-win-x64.zip">Portable&nbsp;ZIP</a>
  ·
  <a href="https://github.com/yuskandemir/MaysaPad/releases/tag/v1.0.0#quick-tour" title="Watch the two-minute setup guide and download the 4K video">Setup&nbsp;&amp;&nbsp;tour&nbsp;(2&nbsp;min)</a>
  ·
  <a href="https://github.com/yuskandemir/MaysaPad/releases/tag/v1.0.0">Release&nbsp;notes</a>
</p>

[![MaysaPad sending the Countdown clip, with a waveform, microphone and mix meters, and example F6 to F8 hotkeys](docs/images/main.png)](https://github.com/yuskandemir/MaysaPad/releases/tag/v1.0.0#quick-tour)

**Preview** lets you hear a clip privately. **Send** mixes it with your voice. Your game or recorder hears both through one microphone input.

## Try it in Sound Recorder

You’ll need a 64-bit PC running Windows 10 (version 2004 or later) or Windows 11. Save your work before installing. A fresh VB-CABLE installation can start a **10-second restart countdown**. Press any key or click **Cancel** to restart later.

1. **Run the installer.** Keep **VB-CABLE** selected to send clips. For private previews, the app works without the driver.
2. **Pick a clip.** Try Countdown or drag in an audio file. Click anywhere on the waveform to listen from that point and adjust the volume.
3. **Click Start mixing.** In Sound Recorder, use the default microphone or select **CABLE Output**. Start recording, say a few words and click **Send**.
4. **Stop recording**, click **Stop mixing** and play back the recording. You should hear both your voice and the clip.

**Stop mixing** restores the Windows inputs the app changed. Your physical microphone may be audible again immediately. Use the game’s mute control or your microphone’s mute switch for privacy.

[Check the audio path](docs/Routing.md) · [Read the user guide](docs/UserGuide.txt) · [Verify a download](SECURITY.md)

## Play without leaving your game

Open the clip’s three-dot menu, choose **Assign hotkey**, press a key such as <kbd>F6</kbd> and click **Save**. Clip hotkeys work while mixing. Each new clip starts at the beginning and replaces the one playing.

| Action | Default shortcut |
| --- | --- |
| Search clips | <kbd>Ctrl</kbd> + <kbd>F</kbd> |
| Start or stop a private preview | <kbd>Space</kbd> |
| Edit the selected clip | <kbd>F2</kbd> |
| Stop the clip and keep talking | <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>S</kbd> |
| Stop mixing and restore the previous input | <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>X</kbd> |

Click empty space to leave search and keep the current filter. While you type in MaysaPad or edit a clip, clip hotkeys pause temporarily.

<details>
<summary>See the clip editor</summary>

![Edit clip with name, volume, waveform preview and the Send hotkey field](docs/images/clip-editor.png)

</details>

## Files, language and privacy

- **Media** — Add WAV, MP3, FLAC, M4A, Opus, Ogg, WMA, AIFF, raw PCM and other supported local files. For videos, MaysaPad takes the first audio track. The limits are 128 MB per file and five minutes per clip.
- **Language** — MaysaPad starts in English on every Windows display language. To use Turkish, open **Settings** with the gear icon, select **Turkish** at the top and click **Save**. Your choice persists across launches.
- **Data** — Your library and settings stay in `%LOCALAPPDATA%\MaysaPad`. Quit the app before backing up that folder. MaysaPad processes your microphone locally and does not record it to disk. Any app listening to the virtual cable can receive the mix.
- **Portable use** — The ZIP shares the installed app’s library. For sending, install the standard VB-CABLE driver separately. Preview works without the driver.

For upgrades, quit MaysaPad from the system tray and run the installer in the existing folder. The app and installer are unsigned. Windows may ask for confirmation. The driver can request administrator permission.

## Build from source

MaysaPad uses .NET 10, WPF, WASAPI and SQLite. From the repository root in 64-bit PowerShell 7 on Windows, run the following with the [.NET SDK specified in global.json](global.json).

```powershell
.\build.ps1 -Fetch -VerifyCI
.\Build-Setup.ps1 -Fetch -SkipBuild -Verify
```

[Build instructions](docs/Build.md) · [Code map](src/README.md) · [Tests](tests/README.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md)

The [experimental direct microphone extension](experimental/README.md) is a separate development project. The Windows installer uses VB-CABLE for mixing.

## License

MaysaPad is [MIT licensed](LICENSE). [VB-CABLE](https://www.vb-cable.com/) is donationware by VB-Audio Software. [Donations and license purchases are welcome](https://vb-audio.com/Services/licensing.htm). The included [FFmpeg](https://ffmpeg.org/) decoder runs as a separate process under LGPLv3 or later. The [companion archive](https://github.com/yuskandemir/MaysaPad/releases/download/v1.0.0/MaysaPad-1.0.0-ffmpeg.zip) contains its matching source and build recipe. See [third-party notices](THIRD_PARTY.md).

---

**A note from the maintainer**

I developed MaysaPad with [ChatGPT by OpenAI](https://chatgpt.com/). GPT-6.3 Astra was the only AI model I used. I worked in Persistent mode at standard speed, occasionally switching to 1.5×.
