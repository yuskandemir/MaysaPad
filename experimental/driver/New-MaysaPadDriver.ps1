#Requires -Version 5.1
<#
.SYNOPSIS
Creates two unsigned Windows 11 AMD64 staging directories. Never installs a driver.
.DESCRIPTION
Uses the pinned Microsoft.Windows.WDK.x64 package locally. Only InfVerif,
ApiValidator, Inf2Cat and dependencies are extracted. No downloads.
The output directory must not exist. A failed build is not a release artifact.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ApoDll,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $WdkPackage = (Join-Path $PSScriptRoot '..\..\.tooling\qa5\driver\microsoft.windows.wdk.x64.10.0.26100.6584.nupkg')
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MaysaPadDriver.psm1') -Force
if (-not [Environment]::Is64BitProcess) { throw '64-bit PowerShell is required.' }
$source = (Get-Item -LiteralPath $ApoDll).FullName
Assert-MaysaPadBinary $source
$componentInf = Join-Path $PSScriptRoot 'MaysaPadApo.inf'
$extensionInf = Join-Path $PSScriptRoot 'MaysaPadMic.inf'
Assert-MaysaPadInf $componentInf Component
Assert-MaysaPadInf $extensionInf Extension
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if ($destination.Contains(';')) { throw 'ApiValidator does not accept a semicolon in the output path.' }
if (Test-Path -LiteralPath $destination) { throw 'Cannot overwrite an existing folder. Choose a new output path.' }

# SHA-512 of the Microsoft-signed 10.0.26100.6584 package, verified with
# dotnet nuget verify --all and the NuGet repository SHA-512 metadata.
$expected = '8E175D6819E1303AADDC656BDF64554ED691D0A1E66438D8D09093327D74390A64E3E01285708AF50034F6F05ACE9F278B5323BBCE2A3394865DF21F9F2389FA'
$toolFiles = @(
    'c/tools//10.0.26100.0/x64/infverif.exe'
    'c/bin/10.0.26100.0/x64/apivalidator.exe'
    'c/bin/10.0.26100.0/x64/microsoft.kits.drivers.apivalidator.dll'
    'c/bin/10.0.26100.0/x64/Microsoft.Kits.Logger.dll'
    'c/build/10.0.26100.0/universalDDIs/x64/UniversalDDIs.xml'
    'c/bin/10.0.26100.0/x86/aitstatic.exe'
    'c/bin/10.0.26100.0/x86/Inf2Cat.exe'
    'c/bin/10.0.26100.0/x86/WindowsProtectedFiles.xml'
    'c/bin/10.0.26100.0/x86/Microsoft.UniversalStore.HardwareWorkflow.Cabinets.dll'
    'c/bin/10.0.26100.0/x86/Microsoft.UniversalStore.HardwareWorkflow.Catalogs.dll'
    'c/bin/10.0.26100.0/x86/Microsoft.UniversalStore.HardwareWorkflow.InfReader.dll'
    'c/bin/10.0.26100.0/x86/Microsoft.UniversalStore.HardwareWorkflow.SubmissionBuilder.dll'
)
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stream = [IO.File]::OpenRead((Get-Item -LiteralPath $WdkPackage).FullName)
$zip = $null
$toolDir = $null
$extracted = [Collections.Generic.List[string]]::new()
try {
    if ((Get-FileHash -InputStream $stream -Algorithm SHA512).Hash -ne $expected) {
        throw 'WDK source SHA-512 mismatch.'
    }
    $stream.Position = 0
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
    [void](New-Item -ItemType Directory -Path $destination)
    $toolDir = Join-Path $destination ('wdk-' + [Guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory -Path $toolDir)
    foreach ($name in $toolFiles) {
        $path = Join-Path $toolDir ([IO.Path]::GetFileName($name))
        [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($name), $path)
        $extracted.Add($path)
    }

    $component = Join-Path $destination 'Component'
    $extension = Join-Path $destination 'Extension'
    [void](New-Item -ItemType Directory -Path $component)
    [void](New-Item -ItemType Directory -Path $extension)
    [IO.File]::Copy($extensionInf, (Join-Path $extension 'MaysaPadMic.inf'))
    [IO.File]::Copy($componentInf, (Join-Path $component 'MaysaPadApo.inf'))
    $targetDll = Join-Path $component 'MaysaPadApo.dll'
    [IO.File]::Copy($source, $targetDll)
    Assert-MaysaPadBinary $targetDll
    $api = Join-Path $toolDir 'apivalidator.exe'
    $ddi = Join-Path $toolDir 'UniversalDDIs.xml'
    Push-Location -LiteralPath $toolDir
    try {
        $log = & $api "-DriverPackagePath:$component" "-SupportedApiXmlFiles:$ddi" "-ApiExtractorExePath:$toolDir" '-StrictCompliance:true' 2>&1
        if ($LASTEXITCODE -ne 0) { throw "ApiValidator x64 (strict) failed. See $log" }
        Write-Verbose ($log -join [Environment]::NewLine)
    } finally { Pop-Location }
    foreach ($kind in 'Component', 'Extension') {
        $dir = Join-Path $destination $kind
        $name = if ($kind -eq 'Extension') { 'MaysaPadMic' } else { 'MaysaPadApo' }
        $inf = Join-Path $dir "$name.inf"
        Assert-MaysaPadInf $inf $kind
        foreach ($policy in '/w', '/h') {
            $log = & (Join-Path $toolDir 'infverif.exe') $policy $inf 2>&1
            if ($LASTEXITCODE -ne 0) { throw "InfVerif $policy ($kind) failed. See $log" }
            if ($log) { Write-Verbose ($log -join [Environment]::NewLine) }
        }
        $log = & (Join-Path $toolDir 'Inf2Cat.exe') "/driver:$dir" '/os:10_GE_X64' '/uselocaltime' 2>&1
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $dir "$name.cat") -PathType Leaf)) {
            throw "Inf2Cat ($kind) failed. See $log"
        }
        Write-Verbose ($log -join [Environment]::NewLine)
    }
    [pscustomobject]@{
        Directory = $destination
        InfVerif = 'Passed (/w, /h)'
        ApiValidator = 'Passed (x64 strict)'
        Inf2Cat = 'Passed (10_GE_X64)'
        DllSha256 = Get-MaysaPadHash $targetDll
        PackageStatus = 'Unsigned'
        Installable = $false
    }
} finally {
    if ($null -ne $zip) { $zip.Dispose() }
    $stream.Dispose()
    # Delete only explicitly extracted temporary files. No recursive cleanup.
    foreach ($path in $extracted) { [IO.File]::Delete($path) }
    if ($null -ne $toolDir -and [IO.Directory]::Exists($toolDir)) { [IO.Directory]::Delete($toolDir, $false) }
}
