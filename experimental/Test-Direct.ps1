#Requires -Version 7.0
<#
.SYNOPSIS
Build and verify the offline microphone path. No device opens or installation.
.DESCRIPTION
Use an ordinary x64 interactive Windows session. The lab creates user-scoped
memory mappings and briefly registers Ctrl+Alt+Shift with F21, F22 and F23.
-Soak adds a 30 minute wall-clock test with two independent receivers.
-Stress adds 5000 immediate triggers and 12 receiver restarts.
-LongClip plays a five minute WAV with three different callback periods.
-CheckPackage verifies unsigned staging with an already downloaded WDK package.
#>
[CmdletBinding()]
param([switch]$Soak, [switch]$LongClip, [switch]$Stress, [switch]$CheckPackage, [switch]$SkipBuild,
      [string]$WdkPackage = "$PSScriptRoot\..\.tooling\qa5\driver\microsoft.windows.wdk.x64.10.0.26100.6584.nupkg")
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitProcess -or ![Environment]::UserInteractive) {
    throw 'Use 64-bit PowerShell in an interactive Windows session.'
}
$root = Split-Path -LiteralPath $PSScriptRoot
$lab = Join-Path $root '.tooling\qa5\native'
$exe = Join-Path $root 'src\bin\Debug\net10.0-windows\win-x64\MaysaPad.exe'
$hostPath = Join-Path $lab 'MaysaPadLab.exe'
$dll = Join-Path $lab 'MaysaPadApo.dll'
$project = Join-Path $root 'src\MaysaPad.csproj'
if (!$SkipBuild) {
    & "$root\codecpack\PrepareCodec.ps1"
    $dotnet = 'dotnet'
    if (Test-Path -LiteralPath "$root\.tooling\dotnet\dotnet.exe") {
        $dotnet = "$root\.tooling\dotnet\dotnet.exe"
        $env:DOTNET_CLI_HOME = "$root\.tooling"
        $env:NUGET_PACKAGES = "$root\.tooling\packages"
    }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    & $dotnet restore $project -r win-x64 --locked-mode
    if ($LASTEXITCODE) { throw 'Restore failed' }
    & $dotnet build $project -c Debug --no-restore --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw 'Debug build failed' }
    & "$PSScriptRoot\native\build.ps1"
}
foreach ($path in $hostPath, $dll, $exe) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing test binary $path" }
}
& $hostPath --check | Tee-Object -FilePath "$lab\native.txt"
if ($LASTEXITCODE) { throw 'Native checks failed' }
function Invoke-MaysaPadOfflineCheck([string] $Argument, [string] $FileName) {
    $log = Join-Path $lab $FileName
    [IO.File]::WriteAllText($log, '')
    $check = Start-Process -FilePath $exe -ArgumentList $Argument -WorkingDirectory $lab -WindowStyle Hidden -Wait -PassThru
    $results = Get-Content -LiteralPath $log -Encoding utf8
    $results
    if ($check.ExitCode -or !$results -or $results[-1] -ne 'PASS') {
        throw "MaysaPad test failed $Argument"
    }
}
Invoke-MaysaPadOfflineCheck '--verify-direct' 'direct.txt'
if ($CheckPackage) {
    $scratch = Join-Path $root '.tooling\qa5\driver'
    if (!(Test-Path -LiteralPath $scratch)) { New-Item -ItemType Directory -Path $scratch | Out-Null }
    $report = & "$PSScriptRoot\driver\Test-MaysaPadDriverPipeline.ps1" -ApoDll $dll -WdkPackage $WdkPackage
    $report | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath "$scratch\verified.json" -Encoding utf8
    $report | Select-Object Passed, DllSha256, Blockers, Installable
}
if ($Stress) { Invoke-MaysaPadOfflineCheck '--verify-direct --stress' 'stress.txt' }
if ($LongClip) { Invoke-MaysaPadOfflineCheck '--verify-direct --long-clip' 'long-clip.txt' }
if ($Soak) { Invoke-MaysaPadOfflineCheck '--soak-direct' 'soak.txt' }
