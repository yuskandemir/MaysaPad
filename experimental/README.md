# Experimental microphone extension

The shipping application uses VB-CABLE. This directory contains an offline lab for a possible Windows audio processing object (APO) and **unsigned, hardware-specific driver templates**. It is excluded from the regular setup and portable packages.

- [Native component and test host](native/README.md)
- [Mixer verification](native/core/README.md)
- [Driver packaging checks and constraints](driver/README.md)

From the repository root, run the [normal build](../docs/Build.md) first. With Visual Studio 2022 C++ build tools and Windows SDK 26100 available, `.\experimental\Test-Direct.ps1 -Stress` builds the experimental host and exercises in-memory receivers. The optional `-LongClip` check lasts five minutes. `-CheckPackage` requires a separate WDK package. All generated files remain under `.tooling`.

These tests do not install an extension on the physical microphone. Use **VB-CABLE** for normal playback and transmission.
