# Testing MaysaPad

[Build prerequisites](../docs/Build.md) · [Code map](../src/README.md) · [Contributing](../CONTRIBUTING.md)

Run these commands from the repository root in 64-bit PowerShell 7 on Windows. The first command prepares the decoder and builds the application. The other checks can reuse those files.

| What to test | Command | Results |
| --- | --- | --- |
| Imports, mixing, language preferences, simulated device roles and WPF search | `.\build.ps1 -Fetch -VerifyCI` | `.tooling\ci\result.txt` |
| Full desktop UI, tour, shortcuts and silent preview | `.\build.ps1 -Verify` | `.tooling\desktop\result.txt` and screenshots |
| Install, repair, rollback decisions and removal | `.\Build-Setup.ps1 -Fetch -SkipBuild -Verify` | `.tooling\setup\results.json` |
| Optional offline microphone extension | `.\experimental\Test-Direct.ps1 -Stress` | `.tooling\qa5\native` |

The [Windows workflow](../.github/workflows/windows.yml) runs the first and third rows. Run the desktop pass in an interactive Windows session with **Ctrl + Alt + F21** available. Its WASAPI preview uses zero gain. The [experimental checks](../experimental/README.md) also require a C++ toolchain.

## What runs where

[Verification.cs](Verification.cs) is the entry point. The application project includes these tests only in Debug builds. The published application has separate startup, language and import checks that use a disposable library.

- [Audio](Audio) exercises real file decoding, import limits, cancellation, temporary file locks, mixing and queue continuity. The long buffer check processes two hours of data faster than wall time.
- [Routing](Routing) uses simulated Windows role changes for disconnects, denied writes, crash recovery and deferred restarts. The host comparison reads the current devices without switching them.
- [Desktop](Desktop) covers search focus, keyboard behavior, waveforms, layout and the restart countdown. The test never requests a Windows restart.
- [Tour](Tour) checks forward and backward navigation, queued clicks, resizing, scaling and exit during a transition.
- [Experimental](Experimental) exercises the in-memory bridge for the optional microphone lab. The regular installer excludes the lab and driver prototypes.

The [setup suite](../setup/Test-Setup.ps1) uses an isolated test build with simulated driver decisions and redirected shortcuts. It checks the installed files, imports a FLAC and removes the test copy. The production installer is compiled separately and never launched by that suite.

## Language regression checks

[LanguageChecks.cs](Desktop/LanguageChecks.cs) compares the two catalogs, checks formatting parameters and opens the live WPF settings panel. It starts with a Turkish thread culture, cancels one change, saves Turkish, reopens the window and saves English. It also checks a legacy database without a language key and verifies that custom clip names, favorites and hotkeys survive.

To run just those checks after a Debug build, set `MP_LANGUAGE_ONLY=1` and run the Debug executable with `--verify-tour` from an empty temporary directory. The result and screenshots are written there. Clear the environment variable after the check.

[TourPreview.cs](Tour/TourPreview.cs) can render the demo by setting `MP_TOUR_RENDER=1` instead and using the same command. It produces a library illustration with example hotkeys, simulated level readings and a silent 3840 × 2160 PNG sequence at 60 frames per second. It renders the WPF controls in an isolated window using sample device labels. The export uses grayscale text antialiasing and measures glyphs at the output resolution. Use `MP_TOUR_RENDER=stills` to capture the library, clip editor and both Settings tabs at 200% without generating video frames.

## Repeat the import cancellation check

By default [FormatChecks.cs](Audio/FormatChecks.cs) cancels one active batch. Run this in a fresh PowerShell session to vary the timing across 100 batches.

```powershell
$env:MP_IMPORT_CANCEL_ROUNDS = '100'
try {
    .\build.ps1 -Fetch -VerifyCI
} finally {
    Remove-Item Env:MP_IMPORT_CANCEL_ROUNDS
}
```

Each round compares the original file hash, the clip count and the sound directory contents. [ImportCleanupChecks.cs](Audio/ImportCleanupChecks.cs) also holds each temporary file open and verifies that a blocked file does not prevent cleanup of the other file.

## Reproduce a search focus issue

| Editing | Click outside with an empty query | Click outside with a filter |
| --- | --- | --- |
| ![Caret and active border](../docs/images/search-focus-field.png) | ![Idle search prompt](../docs/images/search-after-click.png) | ![Filter retained without a caret](../docs/images/search-filter-unfocused.png) |

Press <kbd>Ctrl</kbd> + <kbd>F</kbd>, type a filter and click the gap below the results. Check that the caret disappears, the filter and selection remain, and manually paused shortcuts stay paused. [FocusChecks.cs](Desktop/FocusChecks.cs) covers both keyboard and logical focus.

## When a test fails

Read the last failing check in the corresponding log. Include the command, application version and relevant error in a report. Remove machine-specific paths, device identifiers and library contents before sharing. For a live signal check, use the [local recorder walkthrough](../docs/Routing.md) with headphones.
