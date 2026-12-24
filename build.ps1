#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Fetch,[switch]$Verify,[switch]$VerifyCI)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if(!$IsWindows -or ![Environment]::Is64BitProcess){throw 'Use PowerShell 7 x64 on Windows.'}
if($Verify -and $VerifyCI){throw 'Choose either -Verify or -VerifyCI.'}
$root=$PSScriptRoot
$release=([xml](Get-Content -LiteralPath "$PSScriptRoot\src\MaysaPad.csproj" -Raw)).Project.PropertyGroup.Version
$target=Join-Path $root "dist\MaysaPad-$release"
$cache=Join-Path $root '.tooling'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
Push-Location -LiteralPath $PSScriptRoot
try {
    & "$PSScriptRoot\codecpack\PrepareCodec.ps1" -Fetch:$Fetch
    $dotnet='dotnet'
    if (Test-Path -LiteralPath "$cache\dotnet\dotnet.exe") {
        $dotnet="$cache\dotnet\dotnet.exe"
        $env:DOTNET_CLI_HOME=$cache
        $env:NUGET_PACKAGES="$cache\packages"
    }
    & $dotnet restore src/MaysaPad.csproj -r win-x64 --locked-mode
    if ($LASTEXITCODE) {throw 'Restore failed'}
    if ($Verify -or $VerifyCI) {
        & $dotnet build src/MaysaPad.csproj -c Debug --no-restore --disable-build-servers -p:UseSharedCompilation=false
        if ($LASTEXITCODE) {throw 'Debug build failed'}
        $mode=if($VerifyCI){'--verify-ci'}else{'--verify'}
        $folder=if($VerifyCI){'ci'}else{'desktop'}
        $qa=Join-Path $cache $folder
        [IO.Directory]::CreateDirectory($qa)|Out-Null
        $app="$PSScriptRoot\src\bin\Debug\net10.0-windows\win-x64\MaysaPad.exe"
        $p=Start-Process -FilePath $app -ArgumentList $mode -WorkingDirectory $qa -WindowStyle Hidden -Wait -PassThru
        $result=Get-Content -LiteralPath "$qa\result.txt" -Encoding utf8 -Raw
        Write-Host $result
        if ($p.ExitCode -or $result -notmatch 'PASS Search background clicks' -or
            $result -notmatch 'PASS import cleanup under temporary' -or
            $result -notmatch 'no residual imports' -or
            $result -notmatch 'PASS English default' -or
            $result -notmatch 'PASS Turkish search' -or
            ($VerifyCI -and $result -notmatch 'PASS CI mixer') -or
            ($Verify -and $result -notmatch 'Library and panels OK')) {throw "Verification failed ($mode)"}
    }
    & $dotnet publish src/MaysaPad.csproj -c Release -o $target --no-restore --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE) {throw 'Publish failed'}
    if ($Verify -or $VerifyCI) {
        foreach ($check in '--check-startup','--check-language','--check-import') {
            $package=Start-Process -FilePath "$target\MaysaPad.exe" -ArgumentList $check -WindowStyle Hidden -PassThru
            if (-not $package.WaitForExit(45000)) {throw "$check did not finish"}
            if ($package.ExitCode) {throw "Packaged $check failed $($package.ExitCode)"}
        }
        Write-Host 'Release startup, English and Turkish resources, first-launch tour, packaged decoder and local playback data OK'
    }
    [IO.Directory]::CreateDirectory("$target\licenses")|Out-Null
    foreach($folder in @("$root\licenses")){
        Copy-Item -Path "$folder\*.txt" -Destination "$target\licenses" -Force
    }
    Copy-Item -LiteralPath "$PSScriptRoot\docs\UserGuide.txt" -Destination "$target\UserGuide.txt" -Force
    Write-Host "$target\MaysaPad.exe"
} finally {Pop-Location}
