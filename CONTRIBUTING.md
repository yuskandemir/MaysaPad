# Contributing

Bug reports and pull requests in English or Turkish are welcome. Use the [code map](src/README.md) to find the component and its regression checks.

Start with the [installer guide](setup/README.md) or [test matrix](tests/README.md).

## Reproduce a problem

Include your Windows version, MaysaPad version, installation type and the shortest sequence that reproduces the issue. For routing problems, describe which default input you expected before, during and after transmission. Redact personal paths and device identifiers. Please keep microphone recordings and production library files private.

## Change the interface

Keep user-facing strings in [English](src/Localization/Strings.resx) and [Turkish](src/Localization/Strings.tr.resx) under the same key. Preserve format arguments and accessibility labels. Store stable identifiers for device selections and commands. Check a live switch, a fresh launch and the minimum window size in both languages.

## Test a change

1. Follow [the build instructions](docs/Build.md) from a clean checkout. [MaysaPad.slnx](MaysaPad.slnx) opens both projects after the first build.
2. Add a regression test for the behavior you changed. Use temporary libraries and simulated audio policy fixtures. Keep microphone access and device writes out of automated tests.
3. Run `.\build.ps1 -VerifyCI`. For interactive changes also run `.\build.ps1 -Verify` on a Windows desktop. For setup changes run `.\Build-Setup.ps1 -Fetch -SkipBuild -Verify` after rebuilding the app.
4. Describe what changed, how you checked it and any checks that still need a specific device or Windows session. Include a redacted screenshot for visible UI changes.

Please keep generated executables, dependency caches, user databases, signing material and actual recordings outside the repository. If a change adds a dependency, document its license and update the relevant lock file.
