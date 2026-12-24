#Requires -Version 7.0
# Produces the Windows installer. Only -Verify starts a separate, isolated QA
# wizard. The production installer is never launched by this build.
[CmdletBinding()]
param([switch]$Fetch,[switch]$Verify,[switch]$SkipBuild,[string]$Compiler)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) {throw 'Use Windows x64 and 64-bit PowerShell 7.'}
$root=$PSScriptRoot
$dist=Join-Path $root 'dist'
$stage=Join-Path $root '.tooling\setup'
$release=([xml](Get-Content -LiteralPath "$PSScriptRoot\src\MaysaPad.csproj" -Raw)).Project.PropertyGroup.Version
$package=Join-Path $dist "MaysaPad-$release"
$script=Join-Path $PSScriptRoot 'setup\MaysaPad.iss'
$iscc=& "$PSScriptRoot\setup\Prepare-Tools.ps1" -Fetch:$Fetch -SkipApp:$SkipBuild -Compiler $Compiler
if (!$SkipBuild){ & "$PSScriptRoot\build.ps1" }
$exe=Get-Item -LiteralPath "$package\MaysaPad.exe"
if ($exe.VersionInfo.FileVersion.Trim() -ne "$release.0"){throw 'The app and installer versions differ.'}
if ((Get-FileHash "$package\UserGuide.txt").Hash -ne (Get-FileHash "$PSScriptRoot\docs\UserGuide.txt").Hash) {throw 'Build without -SkipBuild to refresh the guide.'}
$expected=@('UserGuide.txt','MaysaPad.exe')
foreach ($dir in @("$root\licenses")){
    foreach ($file in (Get-ChildItem -LiteralPath $dir -File -Filter '*.txt')){$expected+=('licenses\'+$file.Name)}
}
$actual=Get-ChildItem -LiteralPath $package -Recurse -File -Force|ForEach-Object { [IO.Path]::GetRelativePath($package,$_.FullName) }
if (Compare-Object -ReferenceObject ($expected | Select-Object -Unique) -DifferenceObject $actual){throw 'Unexpected app package contents.'}
& "$PSScriptRoot\setup\Draw-Sidebar.ps1" -Destination "$stage\Panel.png"
function Invoke-MaysaPadCompiler([switch]$TestBuild) {
    $flags=@('/Q')
    if($TestBuild){ $flags+='/DTestBuild=1' }
    & $iscc @flags $script
    if ($LASTEXITCODE -ne 0){throw "Inno Setup compiler failed with exit code $LASTEXITCODE"}
}
if ($Verify){
    # A small independent process validates the hidden invocation. It is
    # embedded in the QA build only. The real driver must never run in QA.
    $csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (!(Test-Path -LiteralPath $csc)){ throw 'Installer verification needs the Windows .NET Framework x64 C# compiler.' }
    & $csc /nologo /target:winexe /platform:x64 /optimize+ "/out:$stage\CableProbe.exe" "$PSScriptRoot\setup\CableProbe.cs"
    if ($LASTEXITCODE -ne 0){ throw 'The driver test probe failed to compile.' }
    Invoke-MaysaPadCompiler -TestBuild
    & "$PSScriptRoot\setup\Test-Setup.ps1"
    $report=Get-Content -LiteralPath "$stage\results.json" -Raw | ConvertFrom-Json
    if(!$report.TestBuild -or $report.Version -ne $release -or
       $report.WizardSourceSha256 -ne (Get-FileHash -LiteralPath $script).Hash -or
       $report.ApplicationSha256 -ne (Get-FileHash -LiteralPath $exe.FullName).Hash -or $report.Scenarios.Count -ne 28 -or
       $report.ActualDriverInstall -or $report.ActualRestart -or $report.WindowsAudioChanges -or $report.RealUserShortcuts) {
        throw 'The installer and verification report do not match.'
    }
}
Invoke-MaysaPadCompiler
$output=Get-Item -LiteralPath "$dist\MaysaPad-Setup-$release-win-x64.exe"
if($output.VersionInfo.FileDescription.Trim() -ne 'MaysaPad Setup' -or $output.VersionInfo.FileVersion.Trim() -ne "$release.0"){
    throw 'Could not verify the production installer.'
}
$sha=(Get-FileHash -LiteralPath $output.FullName).Hash
"$sha  $($output.Name)"|Set-Content -LiteralPath ($output.FullName+'.sha256') -Encoding ascii
Write-Host $output.FullName
Write-Host "SHA-256 $sha"
