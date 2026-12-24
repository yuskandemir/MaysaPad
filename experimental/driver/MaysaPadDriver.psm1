#Requires -Version 5.1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Byte identity includes the DriverVer. A future release must supply its own
# manifest. Neither user-provided paths nor vendor names authorize deletion.
$PackageInfs = [ordered]@{
    Extension = @{ Name = 'MaysaPadMic.inf'; Hash = 'A0E5F32714BBD248903513CCCA5B9230A199B6E749C805C8266CCE51F4FC063B' }
    Component = @{ Name = 'MaysaPadApo.inf'; Hash = 'ADBA4BF3A6FBDC3A011FE924E056B0F49EA1062C73B139D333E7A71558E95E1B' }
}

function Get-MaysaPadHash([string] $Path) {
    $file = Get-Item -LiteralPath $Path -Force
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected file type. Links are not supported.'
    }
    (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}

function Assert-MaysaPadInf([string] $Path, [ValidateSet('Extension','Component')][string] $Kind) {
    if ((Get-MaysaPadHash $Path) -ne $PackageInfs[$Kind].Hash) {
        throw "The INF does not match the approved 0.5 template ($Kind)."
    }
}

function Assert-MaysaPadBinary([string] $Path) {
    # Inspect the image without LoadLibrary, regsvr32 or invoking the APO.
    $file = Get-Item -LiteralPath $Path -Force
    if ($file.Name -ne 'MaysaPadApo.dll' -or $file.Length -lt 512 -or $file.Length -gt 32MB -or
        ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected APO file.' }
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $offset = [BitConverter]::ToInt32($bytes, 0x3c)
    if ([BitConverter]::ToUInt16($bytes, 0) -ne 0x5A4D -or
        $offset -lt 64 -or $offset -gt ($bytes.Length - 264) -or
        [BitConverter]::ToUInt32($bytes, $offset) -ne 0x4550 -or
        [BitConverter]::ToUInt16($bytes, $offset + 4) -ne 0x8664 -or
        -not ([BitConverter]::ToUInt16($bytes, $offset + 22) -band 0x2000) -or
        [BitConverter]::ToUInt16($bytes, $offset + 24) -ne 0x20B) {
        throw 'Expected a native Windows x64 DLL.'
    }
    $symbols = [Text.Encoding]::ASCII.GetString($bytes)
    if (-not $symbols.Contains('DllGetClassObject' + [char]0) -or
        -not $symbols.Contains('DllCanUnloadNow' + [char]0)) {
        throw 'Required COM exports were not found.'
    }
}

function Test-MaysaPadRenderAssociation([string] $Node) {
    # The four inbox render pin categories in the targeted wdma_usb.inf.
    $Node -in @(
        '{DFF21CE1-F70F-11D0-B917-00A0C9223196}'
        '{DFF21CE2-F70F-11D0-B917-00A0C9223196}'
        '{DFF21CE4-F70F-11D0-B917-00A0C9223196}'
        '{DFF21CE6-F70F-11D0-B917-00A0C9223196}'
    )
}

function Get-MaysaPadHost {
    # Endpoint IDs and instance IDs are used only as local lookup keys. Neither
    # is written to logs or returned in the report.
    $hardware = 'USB\VID_0D8C&PID_0012&REV_0100&MI_00'
    $node = '{DFF21BE1-F70F-11D0-B917-00A0C9223196}'
    $ksAudio = '{6994ad04-93ef-11d0-a3cc-00a0c9223196}'
    $ksCapture = '{65e8773d-8f56-11d0-a3b9-00a0c9223196}'
    $report = [ordered]@{
        WindowsBuild = [Environment]::OSVersion.Version.Build
        SupportedHost = $false
        Matches = 0
        KnownUsbInstances = 0
        InboxFxCompatible = $false
        Driver = $null
        DriverVersion = $null
        MicrophonePin = $false
        AudioGlobal = $false
        CaptureGlobal = $false
        VoiceClarityReference = $false
        FxStoreFree = $false
        Enhancements = 'Unknown'
        HardwareApplicable = $false
        HostStatus = 'UnsupportedWindows'
    }
    $win = [Microsoft.Win32.Registry]::LocalMachine
    $system = 'SYSTEM\CurrentControlSet'
    $audio = 'SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture'
    $handles = [Collections.Generic.List[Microsoft.Win32.RegistryKey]]::new()
    function Open-ReadKey([string] $Path) {
        $key = $win.OpenSubKey($Path, $false)
        if ($null -ne $key) { $handles.Add($key) }
        return $key
    }
    try {
        $envKey = Open-ReadKey "$system\Control\Session Manager\Environment"
        $report.SupportedHost = [Environment]::Is64BitProcess -and $report.WindowsBuild -ge 26100 -and
            $envKey.GetValue('PROCESSOR_ARCHITECTURE') -eq 'AMD64'
        if (-not $report.SupportedHost) { return [pscustomobject]$report }
        $endpoints = Open-ReadKey $audio
        $matchesFound = @(
            foreach ($id in $endpoints.GetSubKeyNames()) {
                $endpoint = Open-ReadKey "$audio\$id"
                if ($endpoint.GetValue('DeviceState') -ne 1) { continue }
                $properties = Open-ReadKey "$audio\$id\Properties"
                if ($null -ne $properties -and $properties.GetValue('{80f111c3-b103-42e1-afb6-db7a6fa8be1f},0') -eq $hardware) {
                    [pscustomobject]@{ Key = $id; Props = $properties }
                }
            }
        )
        $report.Matches = $matchesFound.Count
        if ($report.Matches -ne 1) {
            $report.HostStatus = if ($report.Matches) { 'AmbiguousDevice' } else { 'MicrophoneNotFound' }
            return [pscustomobject]$report
        }
        $props = $matchesFound[0].Props
        $instance = [string]$props.GetValue('{b3f8fa53-0004-438e-9003-51a46e139bfc},2')
        if (-not $instance.StartsWith('{1}.USB\VID_0D8C&PID_0012&MI_00\', [StringComparison]::OrdinalIgnoreCase)) {
            $report.HostStatus = 'UnexpectedInstance'
            return [pscustomobject]$report
        }
        $instance = $instance.Substring(4)
        $device = Open-ReadKey "$system\Enum\$instance"
        $driver = Open-ReadKey "$system\Control\Class\$($device.GetValue('Driver'))"
        if ($device.GetValue('HardwareID') -notcontains $hardware -or $device.GetValue('Service') -ne 'usbaudio' -or
            $device.GetValue('ClassGuid') -ne '{4d36e96c-e325-11ce-bfc1-08002be10318}' -or
            $driver.GetValue('InfPath') -ne 'wdma_usb.inf' -or $driver.GetValue('InfSection') -ne 'USBAudio' -or
            $driver.GetValue('ProviderName') -ne 'Microsoft' -or
            $props.GetValue('{a8b865dd-2e3d-4094-ad97-e593a70c75d6},5') -ne 'wdma_usb.inf' -or
            $props.GetValue('{a8b865dd-2e3d-4094-ad97-e593a70c75d6},6') -ne 'USBAudio') {
            $report.HostStatus = 'UnexpectedBaseDriver'
            return [pscustomobject]$report
        }
        # The extension is PnP model scoped. A second known instance, even if
        # currently disabled, needs separate validation before any deployment.
        $usbPath = "$system\Enum\USB\VID_0D8C&PID_0012&MI_00"
        $devices = Open-ReadKey $usbPath
        foreach ($instanceKey in $devices.GetSubKeyNames()) {
            $known = Open-ReadKey "$usbPath\$instanceKey"
            if ($known.GetValue('HardwareID') -contains $hardware) { $report.KnownUsbInstances++ }
        }
        if ($report.KnownUsbInstances -ne 1) {
            $report.HostStatus = 'AmbiguousDevice'
            return [pscustomobject]$report
        }
        $report.Driver = 'wdma_usb.inf'
        $report.DriverVersion = $driver.GetValue('DriverVersion')
        $report.MicrophonePin = $props.GetValue('{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},8') -eq $node -and
            $props.GetValue('{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},0') -eq 4
        $fxFree = $true
        $safeInbox = $true
        foreach ($ks in @($ksAudio, $ksCapture)) {
            $path = "$system\Control\DeviceClasses\$ks\##?#$($instance.Replace('\','#'))#$ks\#GLOBAL\Device Parameters"
            $classKey = Open-ReadKey $path
            if ($null -eq $classKey) { $fxFree = $false; continue }
            if ($ks -eq $ksAudio) { $report.AudioGlobal = $true } else { $report.CaptureGlobal = $true }
            if ($classKey.GetSubKeyNames() -contains 'FX') { $fxFree = $false }
            # A third-party FX association takes precedence over MSFX. Check
            # both legacy and Windows 11 context-scoped pin associations.
            $inbox = Open-ReadKey "$path\MSFX"
            if ($null -ne $inbox) {
                foreach ($slot in $inbox.GetSubKeyNames()) {
                    $key = Open-ReadKey "$path\MSFX\$slot"
                    $association = '{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},0'
                    $nodes = @(
                        $key.GetValue($association)
                        foreach ($context in $key.GetSubKeyNames()) {
                            $contextKey = Open-ReadKey "$path\MSFX\$slot\$context"
                            $contextKey.GetValue($association)
                        }
                    )
                    $found = $false
                    foreach ($pin in $nodes) {
                        if ($null -eq $pin) { continue }
                        $found = $true
                        if (-not (Test-MaysaPadRenderAssociation $pin)) { $safeInbox = $false }
                    }
                    if (-not $found) { $safeInbox = $false }
                }
            }
        }
        $fx = Open-ReadKey "$audio\$($matchesFound[0].Key)\FxProperties"
        if ($null -ne $fx) {
            $ref = [string]$fx.GetValue('{9e6136e0-57ab-4949-b57a-3627be142855},100')
            $report.VoiceClarityReference = $ref.IndexOf('VocaEffectPack', [StringComparison]::OrdinalIgnoreCase) -ge 0
            $disabled = $fx.GetValue('{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5')
            if ($null -ne $disabled) {
                if ($disabled -eq 1) { $report.Enhancements = 'Disabled' }
                elseif ($disabled -eq 0) { $report.Enhancements = 'NotDisabled' }
            }
            foreach ($pid in 5,13) {
                if ($null -ne $fx.GetValue("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},$pid")) { $fxFree = $false }
            }
        }
        $report.FxStoreFree = $fxFree
        $report.InboxFxCompatible = $safeInbox
        $report.HardwareApplicable = $report.MicrophonePin -and $report.AudioGlobal -and $report.CaptureGlobal -and $fxFree -and $safeInbox
        $report.HostStatus = if (-not $report.MicrophonePin) { 'WrongPin' }
            elseif (-not ($report.AudioGlobal -and $report.CaptureGlobal)) { 'MissingKsInterface' }
            elseif (-not $safeInbox) { 'ExistingInboxCaptureFx' }
            elseif (-not $fxFree) { 'ExistingFx' }
            elseif ($report.Enhancements -eq 'Disabled') { 'EnhancementsDisabled' }
            elseif ($report.Enhancements -ne 'NotDisabled') { 'EnhancementsUnknown' }
            else { 'NeedsLabValidation' }
    } catch {
        $report.HostStatus = 'RegistryInspectionFailed'
        $report.HardwareApplicable = $false
    } finally {
        foreach ($handle in $handles) { $handle.Dispose() }
    }
    [pscustomobject]$report
}

function Test-MaysaPadLayout([string] $Directory, [string[]] $Files, [switch] $Directories) {
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) { return $false }
    $root = Get-Item -LiteralPath $Directory -Force
    if ($root.Attributes -band [IO.FileAttributes]::ReparsePoint) { return $false }
    $entries = @(Get-ChildItem -LiteralPath $Directory -Force)
    if ($entries.Count -ne $Files.Count) { return $false }
    foreach ($entry in $entries) {
        if ($Files -notcontains $entry.Name -or $entry.PSIsContainer -ne [bool]$Directories -or
            ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) { return $false }
    }
    return $true
}

function Get-MaysaPadCatalogStatus([string] $Directory, [ValidateSet('Extension','Component')][string] $Kind) {
    $name = [IO.Path]::GetFileNameWithoutExtension($PackageInfs[$Kind].Name)
    $members = @("$name.inf")
    if ($Kind -eq 'Component') { $members += 'MaysaPadApo.dll' }
    $expected = $members + "$name.cat"
    if (-not (Test-MaysaPadLayout $Directory $expected)) { return 'InvalidLayout' }
    try {
        Assert-MaysaPadInf (Join-Path $Directory "$name.inf") $Kind
    } catch { return 'InvalidInf' }
    if ($Kind -eq 'Component') {
        try { Assert-MaysaPadBinary (Join-Path $Directory 'MaysaPadApo.dll') }
        catch { return 'InvalidBinary' }
    }
    $cat = Join-Path $Directory "$name.cat"
    $signature = Get-AuthenticodeSignature -LiteralPath $cat
    if ($signature.Status -eq 'NotSigned') { return 'Unsigned' }
    if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate) { return 'UntrustedCatalog' }
    $signer = $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
    if ($signer -ne 'Microsoft Windows Hardware Compatibility Publisher') { return 'UnexpectedPublisher' }

    # Do not launch tools from the package or PATH. A Windows driver policy
    # check must cover every member against this exact catalog, even the INF.
    $kits = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
    $tool = Join-Path $kits 'Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe'
    if (-not (Test-Path -LiteralPath $tool -PathType Leaf)) { return 'SignToolMissing' }
    $trusted = Get-AuthenticodeSignature -LiteralPath $tool
    if ($trusted.Status -ne 'Valid' -or
        $trusted.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) -ne 'Microsoft Corporation') {
        return 'SignToolUntrusted'
    }
    foreach ($member in $members) {
        $null = & $tool verify /q /kp /c $cat (Join-Path $Directory $member) 2>&1
        if ($LASTEXITCODE -ne 0) { return 'MemberVerificationFailed' }
    }
    return 'MicrosoftCatalogVerified'
}

function Get-MaysaPadPackage([string] $Directory) {
    $result = [ordered]@{
        Component = 'NotProvided'
        Extension = 'NotProvided'
        SignedMembersVerified = $false
        PETrust = 'Unverified'
        ProtectedAudioRuntime = 'Untested'
    }
    if (-not $Directory) { return [pscustomobject]$result }
    try {
        if (-not (Test-MaysaPadLayout $Directory @('Component','Extension') -Directories)) {
            $result.Component = $result.Extension = 'InvalidLayout'
        } else {
            foreach ($kind in 'Component','Extension') {
                $result[$kind] = Get-MaysaPadCatalogStatus (Join-Path $Directory $kind) $kind
            }
            $result.SignedMembersVerified = $result.Component -eq 'MicrosoftCatalogVerified' -and
                $result.Extension -eq 'MicrosoftCatalogVerified'
        }
    } catch {
        $result.Component = $result.Extension = 'InspectionFailed'
        $result.SignedMembersVerified = $false
    }
    [pscustomobject]$result
}

function Get-MaysaPadOwnedPackages {
    [CmdletBinding()]
    param()
    $infDir = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::Windows)) 'INF'
    Find-MaysaPadPackages $infDir
}

function Find-MaysaPadPackages([string] $Directory) {
    # A private helper allows read-only fixture tests without providing any
    # override for the real Windows INF store to the rollback entry point.
    $files = @(Get-ChildItem -LiteralPath $Directory -Filter 'oem*.inf' -File -Force | Where-Object {
        $_.Name.ToLowerInvariant() -cmatch '^oem[0-9]+\.inf$' -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
    })
    foreach ($kind in $PackageInfs.Keys) {
        $manifest = $PackageInfs[$kind]
        $source = Join-Path $PSScriptRoot $manifest.Name
        Assert-MaysaPadInf $source $kind
        $length = (Get-Item -LiteralPath $source).Length
        foreach ($file in $files) {
            if ($file.Length -eq $length -and (Get-MaysaPadHash $file.FullName) -eq $manifest.Hash) {
                [pscustomobject]@{ Kind = $kind; PublishedName = $file.Name; InfSha256 = $manifest.Hash }
            }
        }
    }
}

Export-ModuleMember -Function Get-MaysaPadHost,Get-MaysaPadPackage,Get-MaysaPadOwnedPackages,Assert-MaysaPadInf,Assert-MaysaPadBinary,Get-MaysaPadHash
