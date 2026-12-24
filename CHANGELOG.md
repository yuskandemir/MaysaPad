# Changelog

## 1.0.0 · 2026-12-24

### Language and accessibility

- Start in English regardless of the Windows display language. Choose Turkish from the top of Settings and save to switch immediately. The choice survives a restart.
- Translate the quick tour, shortcuts, screen reader labels, menus, alerts, device guidance, time displays and built-in clip names. Keep custom names, favorites and saved hotkeys during upgrades.
- Refresh the search context menu on a language change, including the first right-click after switching.

### Setup and documentation

- Use English throughout the installer, uninstaller, user guide and repository. Preserve the installation ID and existing library when upgrading.
- Include a new [4K English tour](docs/MaysaPad-Tour.mp4), [audio setup guide](docs/Routing.md) and screenshots from the Windows app.
- Verify a first launch under Turkish regional settings, both language resources in the packaged app, legacy preferences and the translated tour.

## 0.5.5 · 2026-12-24

- Close a race when cancelling an import on Windows. A temporary file can stay locked briefly while the decoder exits. The importer now retries that file and cleans up its companion independently.
- Check that cancellation preserves the original file and library. Add repeatable tests for temporary locks, persistent errors and interruptions during a batch import.
- Group the application and tests by feature. Add a Visual Studio solution, a [source guide](src/README.md), a [test guide](tests/README.md) and [audio troubleshooting](docs/Routing.md).
- Keep the two main build commands at the repository root. The decoder preparation script now lives in `codecpack`, and the offline microphone lab runs from `experimental`.

## 0.5.4 · 2026-12-24

### Search and shortcuts

- Clicking an empty part of the toolbar or list now releases the search caret and focus border. A typed query, its filtered results and the selected clip stay in place.
- Clip hotkeys resume when transmission is active, unless paused manually. Text selection, right-click editing and the clear button keep their own behavior.
- Clicking the background of the clip editor or shortcut settings releases text and shortcut capture.

### Windows audio and setup

- Restore recording and playback roles independently on systems where Windows changes console and multimedia together.
- Remember newer physical device selections seen before a deferred reboot. Retry interrupted restoration without choosing a different device just because it has the same display name.
- Stop sending when Windows routes desktop sound to the standard stereo or 16-channel cable input, or when the receiving endpoint disappears.
- Defer automatic restart if saving or restoring audio choices fails. Keep the same installation ID for upgrades.

### Building and testing

- Add a Windows CI pass, independent device-role tests, buffer continuity checks, keyboard focus regressions and 28 isolated installer scenarios.
- Pin the FFmpeg build and support a matching companion archive for rebuilds after upstream rotations.

## 0.5.3 · 2026-12-24

- Added automatic switching of Windows recording devices during transmission.
- Added a cancellable restart countdown after a new driver installation.
- Reduced delays when opening the device and shortcut steps in the guided tour.
