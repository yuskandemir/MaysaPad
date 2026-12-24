#Requires -Version 5.1
# Only offline staging, fixtures, and a read-only inventory of the host.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ApoDll,
    [string] $ScratchDirectory = (Join-Path $PSScriptRoot '..\..\.tooling\qa5\driver'),
    [string] $WdkPackage = (Join-Path $PSScriptRoot '..\..\.tooling\qa5\driver\microsoft.windows.wdk.x64.10.0.26100.6584.nupkg')
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MaysaPadDriver.psm1') -Force
$build = Join-Path $PSScriptRoot 'New-MaysaPadDriver.ps1'
$check = Join-Path $PSScriptRoot 'Test-MaysaPadDriver.ps1'
$undo = Join-Path $PSScriptRoot 'Undo-MaysaPadDriver.ps1'
$work = Join-Path (Get-Item -LiteralPath $ScratchDirectory).FullName ('checks-' + [Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $work)
$passed = [Collections.Generic.List[string]]::new()
function Assert-Condition([bool] $Value, [string] $TestName) {
    if (-not $Value) { throw "Check failed ($TestName)." }
    $passed.Add($TestName)
}
function Assert-Rejected([scriptblock] $Test, [string] $Expected, [string] $Name) {
    try { $null = & $Test } catch {
        if (-not $_.Exception.Message.Contains($Expected)) { throw }
        $passed.Add($Name)
        return
    }
    throw "Operation unexpectedly succeeded ($Name)."
}
$before = & $undo
Assert-Condition ($before.Action -eq 'Inventory' -and -not $before.Changed) 'ReadOnlyInventory'
$noPackage = & $check
Assert-Condition (-not $noPackage.Package.SignedMembersVerified -and -not $noPackage.Installable) 'EmptyPackageRejected'
Assert-Condition (($noPackage | ConvertTo-Json -Depth 8).ToUpperInvariant() -cnotmatch 'VID_|PID_|SWD\\|USB\\|CABLE INPUT|CABLE OUTPUT|\\USERS\\') 'HostReportPrivacy'
Assert-Rejected { & $check -RequireSigned } 'Package rejected' 'MissingPackageGuard'

$pins = @(& (Get-Module MaysaPadDriver) {
    Test-MaysaPadRenderAssociation '{DFF21CE1-F70F-11D0-B917-00A0C9223196}'
    Test-MaysaPadRenderAssociation '{DFF21CE2-F70F-11D0-B917-00A0C9223196}'
    Test-MaysaPadRenderAssociation '{DFF21BE1-F70F-11D0-B917-00A0C9223196}'
    Test-MaysaPadRenderAssociation '{00000000-0000-0000-0000-000000000000}'
    Test-MaysaPadRenderAssociation ''
})
Assert-Condition ($pins.Count -eq 5 -and $pins[0] -and $pins[1]) 'InboxRenderCoexistence'
Assert-Condition (-not ($pins[2] -or $pins[3] -or $pins[4])) 'InboxCaptureWildcardUnknownBlocked'

$fixture = Join-Path $work 'Fixtures'
[void](New-Item -ItemType Directory -Path $fixture)
$micInf = Join-Path $PSScriptRoot 'MaysaPadMic.inf'
$apoInf = Join-Path $PSScriptRoot 'MaysaPadApo.inf'
$extText = [IO.File]::ReadAllText($micInf)
$apoText = [IO.File]::ReadAllText($apoInf)
$clsid = '{673266D4-15B4-4172-9EF8-0571C19B26AF}'
Assert-Condition ($extText.Contains($clsid) -and $apoText.Contains($clsid)) 'SharedClsid'
Assert-Condition ($extText.Contains('USB\VID_0D8C&PID_0012&REV_0100&MI_00') -and
    $extText.Contains('AddInterface = %KSCATEGORY_AUDIO%,"GLOBAL"') -and
    $extText.Contains('{DFF21BE1-F70F-11D0-B917-00A0C9223196}')) 'RevisionSpecificMicOnly'
$writes = @($extText -split '\r?\n' | Where-Object { $_.StartsWith('HKR,') })
Assert-Condition ($writes.Count -eq 3 -and @($writes | Where-Object { -not $_.StartsWith('HKR,"FX\0"') }).Count -eq 0 -and
    $writes[2].EndsWith('%DefaultMode%,%CommunicationsMode%')) 'NoMfxOrRenderChanges'
Assert-Condition ($apoText.Contains('PETrust = true') -and $apoText.Contains('MicFiles = 13') -and
    $apoText.Contains('SWC\VEN_MAYS&CID_MAYSAPADMIC') -and $extText.Contains('ComponentIDs = VEN_MAYS&CID_MAYSAPADMIC')) 'IsolatedComponent'
[IO.File]::Copy($micInf, (Join-Path $fixture 'oem20.inf'))
[IO.File]::Copy($apoInf, (Join-Path $fixture 'oem10.inf'))
[IO.File]::Copy($micInf, (Join-Path $fixture 'oemOther.inf'))
[IO.File]::Copy($apoInf, (Join-Path $fixture 'wdma_usb.inf'))
$changed = Join-Path $fixture 'oem30.inf'
[IO.File]::WriteAllText($changed, $extText.Replace('PID_0012','PID_0013'), [Text.Encoding]::ASCII)
Assert-Condition ((Get-Item -LiteralPath $changed).Length -eq (Get-Item -LiteralPath $micInf).Length) 'EqualLengthFixture'
$owned = @(& (Get-Module MaysaPadDriver) { param($Root) Find-MaysaPadPackages $Root } $fixture)
Assert-Condition ($owned.Count -eq 2 -and $owned[0].PublishedName -eq 'oem20.inf' -and
    $owned[1].PublishedName -eq 'oem10.inf') 'RollbackExactIdentityExtensionFirst'

$pkg = Join-Path $work 'Unsigned'
$staged = & $build -ApoDll $ApoDll -OutputDirectory $pkg -WdkPackage $WdkPackage
Assert-Condition ($staged.InfVerif -eq 'Passed (/w, /h)' -and $staged.Inf2Cat -eq 'Passed (10_GE_X64)') 'WdkPoliciesAndCatalogs'
Assert-Condition ($staged.ApiValidator -eq 'Passed (x64 strict)') 'UniversalDDIs'
Assert-Condition ($staged.DllSha256 -eq (Get-MaysaPadHash $ApoDll)) 'StagedDllUnchanged'
Assert-Condition (-not $staged.Installable -and $staged.PackageStatus -eq 'Unsigned') 'BuildIsNotInstallation'
$report = & $check -PackageDirectory $pkg
Assert-Condition ($report.Package.Component -eq 'Unsigned' -and $report.Package.Extension -eq 'Unsigned') 'BothCatalogsUnsigned'
Assert-Condition (-not $report.Installable -and -not $report.Package.SignedMembersVerified) 'UnsignedRejected'
Assert-Condition ($report.Package.PETrust -eq 'Unverified' -and $report.Blockers -contains 'PETrustNotVerified') 'UnverifiedPETrustBlocked'
Assert-Condition ($report.Package.ProtectedAudioRuntime -eq 'Untested' -and $report.Blockers -contains 'ProtectedAudioUntested') 'NoRuntimeAssumed'
Assert-Rejected { & $check -PackageDirectory $pkg -RequireSigned } 'Package rejected' 'UnsignedGuard'
Assert-Rejected { & $build -ApoDll $ApoDll -OutputDirectory $pkg -WdkPackage $WdkPackage } 'Cannot overwrite' 'NoOverwrite'
$blocked = Join-Path $work 'Blocked'
Assert-Rejected { & $build -ApoDll $ApoDll -OutputDirectory $blocked -WdkPackage $micInf } 'SHA-512' 'WdkIdentity'
Assert-Condition (-not (Test-Path -LiteralPath $blocked)) 'NoOutputForUnknownTools'

$testPkg = Join-Path $work 'Invalid'
Copy-Item -LiteralPath $pkg -Destination $testPkg -Recurse
$badInf = Join-Path $testPkg 'Extension\MaysaPadMic.inf'
[IO.File]::Copy($changed, $badInf, $true)
Assert-Condition ((Get-MaysaPadPackage $testPkg).Extension -eq 'InvalidInf') 'TamperedInfRejected'
$badDll = Join-Path $testPkg 'Component\MaysaPadApo.dll'
[IO.File]::WriteAllText($badDll, 'invalid')
Assert-Condition ((Get-MaysaPadPackage $testPkg).Component -eq 'InvalidBinary') 'InvalidImageRejected'
[IO.File]::WriteAllText((Join-Path $testPkg 'Component\extra.txt'), 'unexpected')
Assert-Condition ((Get-MaysaPadPackage $testPkg).Component -eq 'InvalidLayout') 'ExtraFileRejected'
$after = & $undo
Assert-Condition (($before | ConvertTo-Json -Depth 5) -ceq ($after | ConvertTo-Json -Depth 5)) 'PublishedInventoryUnchanged'
[pscustomobject]@{
    Passed = $passed.Count
    Tests = $passed.ToArray()
    StagingDirectory = $pkg
    DllSha256 = $staged.DllSha256
    Host = $report.Hardware
    Package = $report.Package
    Blockers = $report.Blockers
    Installable = $report.Installable
}
