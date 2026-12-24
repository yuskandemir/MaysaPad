# Build and verify MaysaPad

[Overview](../README.md) · [Windows installer](../setup/README.md) · [Windows audio routing](Routing.md)

Use an x64 Windows desktop with 64-bit PowerShell 7 and the .NET 10 SDK. The tested SDK is 10.0.405. [global.json](../global.json) allows newer patches in the same SDK feature band. Keep the project in a writable directory. All paths below start at the repository root.

## Open the solution

Run `.\build.ps1 -Fetch` once to prepare the decoder, restore the locked dependencies and publish the app. Then open [MaysaPad.slnx](../MaysaPad.slnx) in an IDE with .NET 10 support. The solution contains the WPF application and its decoder project. Select Debug to include the [test sources](../tests/README.md).

To reproduce a released package, check out the corresponding tag, such as `v1.0.0`. See the [changelog](../CHANGELOG.md) for differences between versions.

## Build and test both packages

The following pair of commands also works directly in a fresh checkout.

```powershell
.\build.ps1 -Fetch -VerifyCI
.\Build-Setup.ps1 -Fetch -SkipBuild -Verify
```

The first command restores the locked NuGet dependencies, checks the audio and UI paths, builds a self-contained app, then runs three hidden checks with disposable libraries to verify English startup, saved Turkish settings and import. The second command checks the existing output, exercises the test installer and builds the normal installer. It never launches the production installer.

To make a fresh installer without the optional test pass, run `.\Build-Setup.ps1 -Fetch`. The standalone `-Verify` option on the setup script runs **installer tests only**. Use `.\build.ps1 -Verify` separately for the complete interactive Windows test suite.

| Output | Purpose |
| --- | --- |
| `dist\MaysaPad-1.0.0\MaysaPad.exe` | Portable application. Keep the guide and license directory beside it. |
| `dist\MaysaPad-Setup-1.0.0-win-x64.exe` | Per-user installer with the optional VB-CABLE driver |
| `dist\MaysaPad-Setup-1.0.0-win-x64.exe.sha256` | SHA-256 of the installer |
| `.tooling\ci\result.txt` | Hardware-independent audio and search checks |
| `.tooling\desktop\result.txt` | Full desktop checks when `-Verify` was used |
| `.tooling\setup\results.json` | Test installer decisions and file verification |

## Inputs and rebuilds

- [PrepareCodec.ps1](../codecpack/PrepareCodec.ps1) checks the Windows FFmpeg archive and the extracted executable. A date-stamped upstream build can expire. In that case put `MaysaPad-1.0.0-ffmpeg.zip` from the matching release in the repository root before building. With `-Fetch`, source ZIPs and Git checkouts can also try the MaysaPad v1.0.0 release. The archive contains the decoder, source and build recipe.
- [Prepare-Tools.ps1](../setup/Prepare-Tools.ps1) fetches the standard VB-CABLE archive and Inno Setup 7.1.1 for Windows x64. It checks the original archive, installer and compiler files. The compiler is unpacked into `.tooling\setup`. The build never installs an audio driver.
- `-Fetch` permits downloads for these external tools. NuGet may separately require network access on the first restore. Rebuilds can use the checked local files. Never replace a failed hash check with a new value without reviewing the upstream artifact and its notices.
- The released program runs the included decoder as a separate local process. Neither the SDK nor an internet connection is required to run it.

## What the tests cover

`.\build.ps1 -VerifyCI` checks both language catalogs, upgrades from older preferences, live language changes, the mixer, import limits, channel mapping, corrupt files, first audio stream selection, simulated Windows role transitions, recovery after unsuccessful device writes, cable clock drift, queue flushing and the real WPF search controls. A two-hour audio-buffer test runs faster than wall time. This measures data continuity. It cannot establish microphone latency.

`.\build.ps1 -Verify` adds the desktop checks. Run in an interactive Windows session with Ctrl+Alt+F21 available. This pass uses temporary data, exercises the guide and keyboard navigation at five DPI scales, briefly registers a hotkey, and plays a zero-gain preview when an output is present. It does not open the microphone.

[The test installer](../setup/Test-Setup.ps1) uses a separate application identifier, redirected shortcuts, simulated driver status, a dummy executable and a simulated restart decision. Verification includes file hashes, repeat installs, an unrelated file in the install directory and uninstall. The production driver and Windows restart command never execute in this mode.

The [Windows workflow](../.github/workflows/windows.yml) invokes both package checks. It only needs read access to the repository. Publishing a release is a separate step.

## Source layout

| Path | Contents |
| --- | --- |
| [src](../src/README.md) | WPF application, library, views, tray and tour. The code map links features to tests. |
| [src/Audio](../src/Audio) | WASAPI streams, import, mixing and automatic device selection |
| [codecpack](../codecpack) | On-demand decoder resource |
| [tests](../tests/README.md) | Debug-only test groups, commands and expected output |
| [setup](../setup) | Inno Setup, VB-CABLE integration and setup checks |
| [experimental](../experimental/README.md) | Optional C++ lab and unsigned driver prototype |

Before distributing your own build, check the [third-party notices](../THIRD_PARTY.md), test on a separate Windows installation, and document your signing status.
