# Windows microphone component prototype

This lab prepares **unsigned** catalogs for offline validation. The Windows installer excludes them. Loading on a physical microphone remains unverified.

## Scope

- [MaysaPadMic.inf](MaysaPadMic.inf) targets only `USB\VID_0D8C&PID_0012&REV_0100&MI_00`. An extension INF matches the model, so a second device of the same model could be affected. Preflight stops when it sees multiple known instances. The hardware ID contains no serial number.
- The reference `wdma_usb.inf` uses `GLOBAL` in `USBAudio.Interfaces`. Following the [Microsoft extension sample](https://github.com/microsoft/Windows-driver-samples/blob/main/audio/sysvad/TabletAudioSample/ComponentizedAudioSampleExtension.inx), the prototype uses `KSCATEGORY_AUDIO` with a microphone pin association and checks the capture interface separately. It does not automatically target other drivers or layouts.
- `FX\0` specifies the microphone association, the SFX class and the Default and Communications modes. Existing values are preserved. Preflight rejects competing associations and occupied effect registrations. See [Microsoft’s APO guidance](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/implementing-audio-processing-objects) for effect selection.
- [MaysaPadApo.inf](MaysaPadApo.inf) declares a separate `AudioProcessingObject` component with ID `SWC\VEN_MAYS&CID_MAYSAPADMIC`. The DLL stays in the driver store. The `HKR` registration declares one input, one output, version 1.0 and flags `0xF`. See the [component registration sample](https://github.com/microsoft/Windows-driver-samples/blob/main/audio/sysvad/TabletAudioSample/ComponentizedApoSample.inx).
- The class ID is `{673266D4-15B4-4172-9EF8-0571C19B26AF}`. Keep [extension ID](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/using-an-extension-inf-file) `{3638DD51-5B92-429E-AA67-3BC92D563516}` stable when updating this extension.

The prototype retains its own 0.5 package identity. Its INF hashes and matching rules are independent of the MaysaPad desktop version.

## Inspect and stage

In 64-bit PowerShell 7 at the repository root, these commands inspect the host and inventory without changing any devices. Neither requires the WDK.

```powershell
.\experimental\driver\Test-MaysaPadDriver.ps1 | ConvertTo-Json -Depth 6
.\experimental\driver\Undo-MaysaPadDriver.ps1
```

Build the [offline component](../native/README.md) first. Staging uses a local copy of [Microsoft.Windows.WDK.x64 10.0.26100.6584](https://www.nuget.org/packages/Microsoft.Windows.WDK.x64/10.0.26100.6584). Use `dotnet nuget verify --all` to check the package signatures. The scripts check a pinned SHA-512 digest and extract the necessary tools to a temporary directory without installing the WDK. Supply `-WdkPackage` when using another location.

```powershell
$dll = '.\.tooling\qa5\native\MaysaPadApo.dll'
$report = .\experimental\driver\Test-MaysaPadDriverPipeline.ps1 -ApoDll $dll
$report | ConvertTo-Json -Depth 6
$package = $report.StagingDirectory
.\experimental\driver\Test-MaysaPadDriver.ps1 -PackageDirectory $package | ConvertTo-Json -Depth 6
```

Each run creates `.tooling\qa5\driver\checks-…\Unsigned`. The `Component` folder holds a DLL, INF and CAT. The `Extension` folder holds an INF and CAT. The suite checks unexpected WDK inputs, altered INFs, invalid DLLs, extra files, existing destinations and rejection of unsigned packages.

To generate the staging files separately, choose a new output path.

```powershell
$destination = Join-Path '.\.tooling\qa5\driver' ('Unsigned-' + [guid]::NewGuid().ToString('N'))
.\experimental\driver\New-MaysaPadDriver.ps1 -ApoDll $dll -OutputDirectory $destination
```

The DLL checks the API set with `IsApiSetImplemented` and delay-loads `wtsapi32.dll`. Every build runs `ApiValidator` with the WDK’s x64 `UniversalDDIs.xml` and `-StrictCompliance:true`. `-ApiExtractorExePath` points to the directory containing `aitstatic.exe` from the same verified package. The build has no API exclusion list. See [Windows driver validation](https://learn.microsoft.com/en-us/windows-hardware/drivers/develop/validating-windows-drivers).

## Signing and hardware validation

`Test-MaysaPadDriver.ps1 -PackageDirectory $package -RequireSigned` must reject unsigned input. It checks for Microsoft Windows Hardware Compatibility Publisher catalogs and verifies file membership using Windows SDK SignTool `verify /kp /c`. The successful path still needs a signed candidate.

[PETrust](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/inf-signatureattributes-section) requests additional signing attributes. Review the applicable hardware certification tests and [Microsoft signing options](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings). Catalog trust alone cannot demonstrate that a protected audio engine will load a DLL. This prototype returns `Installable = false` and never installs itself.

A future signed candidate requires a separate test system. Verify actual loading in the protected audio engine, default and communications capture, raw capture, Voice Clarity, the speaker on the same USB device and recovery after removal.

## Inventory and rollback

[Undo-MaysaPadDriver.ps1](Undo-MaysaPadDriver.ps1) defaults to inventory only. Live removal requires an explicit `-Apply` switch and administrator rights. It matches Windows `oem<number>.inf` entries against fixed hashes for this prototype. It never accepts a published name as input. The extension comes first, followed by the software component. The script rechecks each identity immediately before the operation, verifies removal and stops on an unexpected result or pending restart. It never forces removal, restarts Windows or edits the registry directly. Changed INFs require new ownership records.
