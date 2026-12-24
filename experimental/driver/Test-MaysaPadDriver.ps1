#Requires -Version 5.1
<#
.SYNOPSIS
Read-only host and catalog inspection. Does not open a microphone or load an APO.
.PARAMETER RequireSigned
Fails if either package is missing, unsigned, or lacks verified catalog members.
Even a valid catalog cannot establish PETrust or protected runtime activation.
#>
[CmdletBinding()]
param([string] $PackageDirectory, [switch] $RequireSigned)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MaysaPadDriver.psm1') -Force
$hardware = Get-MaysaPadHost
$package = Get-MaysaPadPackage $PackageDirectory
$blocks = @(
    if ($hardware.HostStatus -ne 'NeedsLabValidation') { $hardware.HostStatus }
    if (-not $package.SignedMembersVerified) { 'CatalogsNotVerified' }
    'PETrustNotVerified'
    'ProtectedAudioUntested'
)
[pscustomobject]@{
    Hardware = $hardware
    Package = $package
    Blockers = $blocks
    Installable = $false
}
if ($RequireSigned -and -not $package.SignedMembersVerified) {
    throw "Package rejected. APO $($package.Component), extension $($package.Extension)."
}
