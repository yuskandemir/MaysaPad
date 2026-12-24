#Requires -Version 5.1
<#
.SYNOPSIS
Inventories only this release's published INFs. Defaults to a read-only preview.
.DESCRIPTION
-Apply requests removal of exact 0.5 INF matches from the real Windows INF store.
It never accepts an OEM name, input file, device ID, or an alternate store path.
The microphone extension is withdrawn before its software component. No forced
removal, automatic restart, registry cleanup or general audio device removal.
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact='High')]
param([switch] $Apply)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MaysaPadDriver.psm1') -Force
if (-not [Environment]::Is64BitProcess) { throw '64-bit PowerShell is required.' }
$found = @(Get-MaysaPadOwnedPackages)
if (-not $Apply -or $found.Count -eq 0) {
    return [pscustomobject]@{ Action = 'Inventory'; Found = $found.Count; Packages = $found; Changed = $false }
}
foreach ($kind in 'Extension','Component') {
    if (@($found | Where-Object { $_.Kind -eq $kind }).Count -gt 1) {
        throw 'Multiple published names for one component. No packages were removed.'
    }
}
if (-not $PSCmdlet.ShouldProcess(($found.PublishedName -join ', '), 'Remove the MaysaPad 0.5 driver packages')) { return }
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Removal requires administrator privileges.'
}
$pnp = Join-Path ([Environment]::SystemDirectory) 'pnputil.exe'
$signature = Get-AuthenticodeSignature -LiteralPath $pnp
if ($signature.Status -ne 'Valid' -or
    $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) -ne 'Microsoft Windows') {
    throw 'Could not verify Windows PnPUtil.'
}
$infDir = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::Windows)) 'INF'
foreach ($entry in $found) {
    $name = $entry.PublishedName
    if ($name.ToLowerInvariant() -cnotmatch '^oem[0-9]+\.inf$') { throw 'Invalid OEM name.' }
    $published = Join-Path $infDir $name
    Assert-MaysaPadInf $published $entry.Kind
    $null = & $pnp /delete-driver $name /uninstall 2>&1
    $result = $LASTEXITCODE
    if ($result -eq 3010) {
        [pscustomobject]@{ Action = 'RestartPending'; Package = $name; Code = $result; VerifiedAbsent = $false }
        return
    }
    if ($result -ne 0) { throw "Removal failed ($name, PnPUtil $result). No other packages were touched." }
    $gone = -not (Test-Path -LiteralPath $published)
    [pscustomobject]@{ Action = 'Remove'; Package = $name; Code = $result; VerifiedAbsent = $gone }
    if (-not $gone) { throw 'Could not verify OEM package removal. Stopping.' }
}
if (@(Get-MaysaPadOwnedPackages).Count) {
    throw 'A MaysaPad 0.5 package is still present. Check the inventory again.'
}
