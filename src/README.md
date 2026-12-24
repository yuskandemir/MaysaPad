# Inside MaysaPad

[Build from source](../docs/Build.md) · [Test guide](../tests/README.md) · [Windows audio routing](../docs/Routing.md)

Start with [App.xaml.cs](App.xaml.cs) for startup and [MainWindow.xaml](MainWindow.xaml) for the main screen. The [window code](MainWindow.xaml.cs) owns the library, playback engine and UI lifetime. Several files in the folders below implement the same partial `MainWindow` class.

## Find a change

| Area | Start here | Check it with |
| --- | --- | --- |
| File import and persistence | [Library](Library/Library.cs), [decoder](Audio/MediaDecoder.cs), [raw audio](Library/RawImport.cs) | [Formats](../tests/Audio/FormatChecks.cs), [cleanup](../tests/Audio/ImportCleanupChecks.cs) |
| Search, selection and hotkeys | [Library view](Library/LibraryView.cs), [shortcuts](Shell/Shortcuts.cs) | [Focus](../tests/Desktop/FocusChecks.cs) |
| Preview and waveform | [Audition](Shell/Audition.cs), [waveform](Controls/WaveView.cs), [peak cache](Library/WaveCache.cs) | [Waveform tests](../tests/Desktop/WaveChecks.cs) |
| Microphone and clip mixing | [Audio engine](Audio/AudioEngine.cs), [mixer](Audio/AudioMixer.cs), [clip cache](Audio/AudioClips.cs) | [Mixer](../tests/Audio/AudioChecks.cs), [buffer continuity](../tests/Audio/CableClocks.cs) |
| Windows device selection | [Activation](Shell/AutomaticAudio.cs), [device snapshot](Audio/AudioSnapshot.cs), [session recovery](Audio/AudioRouting.cs) | [Device roles](../tests/Routing/RoleMatrixChecks.cs), [installation recovery](../tests/Routing/PostInstallRecoveryChecks.cs) |
| Views and theme | [Views](Views), [controls](Controls), [theme](Theme.xaml), [icons](Assets/Icons.xaml) | [Visual checks](../tests/Desktop/VisualChecks.cs) |
| Language and accessibility | [Resources](Localization), [switching](Localization/Strings.cs), [selector](Views/SettingsWindow.xaml) | [Language checks](../tests/Desktop/LanguageChecks.cs) |
| First-run tour | [Steps](Tour/Tour.cs), [positioning](Tour/TourPlacement.cs), [spotlight](Tour/TourSpotlight.cs), [view](Tour/TourView.xaml) | [Tour suite](../tests/Tour) |
| Restart countdown | [Window](Views/RestartWindow.xaml), [countdown logic](Views/RestartWindow.xaml.cs), [installer](../setup/MaysaPad.iss) | [Countdown](../tests/Desktop/RestartChecks.cs), [isolated installer](../setup/Test-Setup.ps1) |

## Follow a clip

1. **Import.** `MainWindow.ImportAsync` collects local files. `Library.PrepareAsync` snapshots each one and checks the library for an existing clip. A compatible PCM WAV can pass through directly. Other inputs use a separate FFmpeg process. The importer cleans up its own snapshots on success, failure and cancellation.
2. **Store.** [Models](Library/Models.cs) describe clip settings. SQLite stores metadata and preferences in `MaysaPad.db`. Audio files live in `Sounds` under the same user directory. The library key comes from the file contents, so the display name can change without moving the audio.
3. **Listen.** A waveform click seeks the local preview. **Send** starts the sent clip from the beginning. The audio callback consumes prepared samples. Decoding, file reads and database work stay outside the mixer callback.
4. **Transmit.** `StartTransmission` checks device availability and opens the audio route. Automatic mode then asks Windows to change the recording roles using [WindowsAudioPolicy](Audio/WindowsAudioPolicy.cs). [Routing](Audio/AudioRouting.cs) tracks the choices to restore when the session ends.

The [decoder project](../codecpack/MaysaPad.CodecPack.csproj) packages the external executable. The [experimental driver and test host](../experimental/README.md) have their own build path outside the installer.
