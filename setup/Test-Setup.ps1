#Requires -Version 7.0
# The QA build disables actual Windows shortcuts, uninstall registration,
# automatic app launch and the driver. Only that build is used by this script.
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$root=(Get-Item -LiteralPath "$PSScriptRoot\..").FullName
$qa=Join-Path $root '.tooling\setup'
$wizard=Join-Path $qa 'MaysaPad-Setup-Test.exe'
$release=([xml](Get-Content -LiteralPath "$PSScriptRoot\..\src\MaysaPad.csproj" -Raw)).Project.PropertyGroup.Version
$version=(Get-Item -LiteralPath $wizard).VersionInfo
if ($version.FileDescription.Trim() -ne 'MaysaPad QA' -or $version.FileVersion.Trim() -ne "$release.0") {
    throw 'The test script cannot run a production installer.'
}
$source=Join-Path $root "dist\MaysaPad-$release"
$files=@{}
foreach($file in Get-ChildItem -LiteralPath $source -File -Recurse){
    $files[[IO.Path]::GetRelativePath($source,$file.FullName)]=(Get-FileHash -LiteralPath $file.FullName).Hash
}
$files['licenses\VB-CABLE.txt']=(Get-FileHash -LiteralPath "$PSScriptRoot\VB-CABLE.txt").Hash
$qaRoot=Join-Path $qa ('Setup checks '+[guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($qaRoot) | Out-Null
$testKey='Software\Microsoft\Windows\CurrentVersion\Uninstall\{F695BF50-C6A3-4673-8794-0627B6910D61}_is1'
function Confirm-NoRegistration {
    try {
        $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($testKey,$false)
        if ($null -ne $key){ $key.Dispose(); throw 'Unexpected QA registration' }
        return 'Absent'
    } catch [System.Security.SecurityException],[System.UnauthorizedAccessException] {
        return 'Unavailable'
    }
}
$registryStatus=Confirm-NoRegistration
$cases=[Collections.Generic.List[object]]::new()
function Invoke-CheckedProcess([string]$Executable,[string]$Arguments,[string]$Folder){
    # The uninstaller finishes in a child after its original process exits.
    $processOptions=@{}
    if ((Split-Path $Executable -Leaf) -eq 'unins000.exe') { $processOptions.Wait=$true }
    $p=Start-Process -FilePath $Executable -ArgumentList $Arguments -WindowStyle Hidden -WorkingDirectory $Folder -PassThru @processOptions
    try {
        if (!$p.WaitForExit(120000)){ throw "Time limit exceeded for $Executable" }
        if ($p.ExitCode -ne 0){ throw "Exit code $($p.ExitCode) for $Executable" }
    } finally { $p.Dispose() }
}
function Confirm-Shortcut([string]$Path,[string]$Destination){
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)){ throw "Missing shortcut $Path" }
    $reader=New-Object -ComObject WScript.Shell
    try {
        $lnk=$reader.CreateShortcut($Path)
        try{
            if($lnk.TargetPath -ne $Destination -or $lnk.WorkingDirectory -ne (Split-Path $Destination -Parent) -or $lnk.Arguments){
                throw "Invalid shortcut $Path"
            }
        } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($lnk) }
    } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($reader) }
}
function Test-Scenario([string]$Name,[int]$State,[string]$Tasks,[bool]$Desktop,[bool]$VerifyArchive,[switch]$Upgrade,
    [string]$Simulation='ok',[string]$Expected='installed',[switch]$SimulateSilent,
    [int]$CountdownCode=73,[switch]$BlockRestart,[switch]$MissingNotice,[switch]$LostBeforeRestart,
    [int]$PrepareCode=0,[int]$FinishCode=0){
    $box=Join-Path $qaRoot $Name
    $target=Join-Path $box 'MaysaPad'
    $app=Join-Path $target 'MaysaPad.exe'
    $control=Join-Path $target 'User file.txt'
    $check=[guid]::NewGuid().ToString('N')
    $uninstaller=Join-Path $target 'unins000.exe'
    [IO.Directory]::CreateDirectory($box) | Out-Null
    $baseFlags='/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
    $count=if($Upgrade){2}else{1}
    $countdowns=0
    $restarts=0
    try {
        for ($pass=1; $pass -le $count; $pass++) {
            $log=Join-Path $box "install-$pass.log"
            $actualState=if($pass -gt 1){1}else{$State}
            $expectDriver=$VerifyArchive -and $pass -eq 1
            $options=$baseFlags+' /TESTCABLE='+$actualState+' /TESTRESULT='+$Simulation+' /DIR="'+$target+'" /LOG="'+$log+'"'
            $options+=' /TESTEXIT='+$CountdownCode
            $options+=' /TESTPREPARE='+$PrepareCode+' /TESTFINISH='+$FinishCode
            if($BlockRestart){$options+=' /TESTNORESTART=1'}
            if($MissingNotice){$options+=' /TESTNOTICE=0'}
            if($LostBeforeRestart){$options+=' /TESTLOST=1'}
            if($SimulateSilent){$options+=' /TESTSILENT=1'}
            if ($Tasks){$options+=' /TASKS="'+$Tasks+'"'}
            Invoke-CheckedProcess $wizard $options $box
            $data=[IO.File]::ReadAllText($log)
            if (!$data.Contains('TEST_CABLE_STATE='+$actualState) -or $data.Contains('TEST_VERIFIED_VENDOR_ARCHIVE') -ne $expectDriver){
                throw "Driver selection check failed for $Name in $log"
            }
            if (!$expectDriver -and $data.Contains('Extracting archive ')) {throw "Unexpected driver extraction in $Name"}
            $observed=[regex]::Matches($data,'TEST_HIDDEN_INSTALL_CALL_OK').Count
            if ($observed -ne [int]$expectDriver){
                $detail=($data -split '\r?\n' | Where-Object {$_ -match 'probe failed|VB-CABLE setup could not finish'} | Select-Object -Last 1)
                throw "Unexpected hidden call count $observed for $Name. $detail"
            }
            $confirmed=$expectDriver -and $Expected -eq 'installed'
            $prepared=$expectDriver -and $PrepareCode -eq 0
            $finish=$prepared -and $Expected -in 'installed','restart-check'
            $audioOK=$finish -and $FinishCode -eq 0
            $expectCountdown=$confirmed -and $audioOK -and !$SimulateSilent -and !$BlockRestart -and !$MissingNotice
            $expectRequest=$expectCountdown -and $CountdownCode -eq 73 -and !$LostBeforeRestart
            $expectedEvents=@{
                'TEST_INTERACTIVE_GUARD'=1
                'TEST_SETUP_HELPER=--prepare-audio'=[int]$expectDriver
                'TEST_SETUP_HELPER=--finish-audio'=[int]$finish
                'TEST_SETUP_HELPER=--discard-setup-audio'=[int]($prepared -and !$finish)
                'VB-CABLE manual restart required after audio check'=[int]($confirmed -and !$audioOK)
                'TEST_SETUP_HELPER=--setup-countdown'=[int]$expectCountdown
                'TEST_RESTART_REQUEST'=[int]$expectRequest
                'TEST_RESTART_DEFERRED'=[int]($expectCountdown -and $CountdownCode -ne 0 -and !$expectRequest)
                'VB-CABLE countdown cancelled'=[int]($expectCountdown -and $CountdownCode -eq 0)
            }
            foreach($event in $expectedEvents.Keys){
                $hits=[regex]::Matches($data,[regex]::Escape($event)).Count
                if($hits -ne $expectedEvents[$event]){throw "Unexpected $event count $hits for $Name pass $pass in $log"}
            }
            if($expectDriver){
                $ordered=@('TEST_VERIFIED_VENDOR_ARCHIVE','TEST_SETUP_HELPER=--prepare-audio','TEST_HIDDEN_INSTALL_CALL_OK','VB-CABLE result=')
                if($finish){$ordered+='TEST_SETUP_HELPER=--finish-audio'}
                elseif($prepared){$ordered+='TEST_SETUP_HELPER=--discard-setup-audio'}
                if($expectCountdown){$ordered+='TEST_SETUP_HELPER=--setup-countdown'}
                if($expectRequest){$ordered+='TEST_RESTART_REQUEST'}
                $last=-1
                foreach($event in $ordered){
                    $at=$data.IndexOf($event,[StringComparison]::Ordinal)
                    if($at -le $last){throw "Wrong setup operation order for $Name at $event"}
                    $last=$at
                }
            }
            $countdowns+=[int]$expectCountdown
            $restarts+=[int]$expectRequest
            if($expectDriver) {
                if(!$data.Contains('VB-CABLE result='+$Expected+' ')){throw "Incorrect driver result $Name"}
                $launch=if ($Expected -in 'installed','restart-check'){'TEST_APP_DEFERRED'}else{'TEST_APP_ALLOWED'}
                if(!$data.Contains($launch)){throw "Incorrect application launch after $Name"}
            } elseif ($data.Contains('VB-CABLE result=')){throw "Driver call not expected for $Name"}
            $registryStatus=Confirm-NoRegistration
            foreach($relative in $files.Keys){
                if ((Get-FileHash -LiteralPath (Join-Path $target $relative)).Hash -ne $files[$relative]){throw "Package mismatch $relative"}
            }
            $entries=@(Get-ChildItem -LiteralPath $target -File -Recurse)
            if (@($entries | Where-Object { $_.Extension -in @('.zip','.inf','.cat','.sys') -or $_.Name -like '*Setup*.exe'}).Count) {
                throw "Driver files left in application folder for $Name"
            }
            if (!((Test-Path -LiteralPath $uninstaller) -and (Test-Path -LiteralPath "$target\unins000.dat")) -or
                @($entries | Where-Object {$_.Name -match '^unins\d+\.exe$'}).Count -ne 1) { throw 'Missing or duplicate uninstaller' }
            Confirm-Shortcut "$target\Test Start Menu\MaysaPad.lnk" $app
            if ($Desktop){ Confirm-Shortcut "$target\Test Desktop\MaysaPad.lnk" $app }
            elseif (Test-Path "$target\Test Desktop\MaysaPad.lnk") { throw 'Desktop shortcut deselection ignored' }
            if ($pass -eq 1){ [IO.File]::WriteAllText($control,$check) }
            if ([IO.File]::ReadAllText($control) -ne $check){throw 'Unexpected change to unrelated content'}
            if ($pass -lt $count) {
                # Simulate a missing guide and a damaged application. The
                # second pass must restore both while preserving user data.
                Remove-Item -LiteralPath "$target\UserGuide.txt"
                [IO.File]::WriteAllText($app,'Simulated incomplete update')
            }
        }
        if ($Upgrade) {
            Invoke-CheckedProcess $app '--check-startup' $target
            Invoke-CheckedProcess $app '--check-language' $target
        }
        Invoke-CheckedProcess $app '--check-import' $target
    } finally {
        if ((Test-Path -LiteralPath $uninstaller) -and (Test-Path -LiteralPath "$target\Test Start Menu\MaysaPad.lnk")) {
            Invoke-CheckedProcess $uninstaller ($baseFlags+' /LOG="'+$box+'\remove.log"') $box
        }
    }
    if ([IO.File]::ReadAllText($control) -ne $check) {throw 'Uninstall removed unrelated file'}
    $left=@(Get-ChildItem -LiteralPath $target -Recurse -File -Force)
    if ($left.Count -ne 1 -or $left[0].FullName -ne $control){ throw "Uninstall leftovers in $target" }
    Remove-Item -LiteralPath $control
    if (!(Get-ChildItem -LiteralPath $target -Force)) { [IO.Directory]::Delete($target,$false) }
    $cases.Add([ordered]@{Case=$Name; SimulatedDriverState=$State; InstallRuns=$count; VerifiedVendorArchive=$VerifyArchive;
        HiddenCallVerified=$VerifyArchive; SimulatedResult=$(if($VerifyArchive){$Expected}else{'skipped'})
        PrepareCode=$(if($VerifyArchive){$PrepareCode}); FinishCode=$(if($VerifyArchive -and $PrepareCode -eq 0 -and $Expected -in 'installed','restart-check'){$FinishCode})
        SimulatedCountdowns=$countdowns; SimulatedRestarts=$restarts
        DesktopShortcut=$Desktop; StartShortcut=$true; ContentFiles=$files.Count; IsolatedFLAC='OK'; PreservedUnrelatedFile=$true; Uninstall='OK'})
    Write-Host "PASS $Name"
}
Test-Scenario 'New install and repair' 0 '' $true $true -Upgrade
Test-Scenario 'App only' 0 '!cable,!desktopicon' $false $false
Test-Scenario 'Installed driver' 1 'cable,desktopicon' $true $false
Test-Scenario 'Restart pending after removal' 2 'cable,!desktopicon' $false $false
Test-Scenario 'Previous driver files' 3 'cable,!desktopicon' $false $true
Test-Scenario 'Driver and Start menu' 0 'cable,!desktopicon' $false $true
Test-Scenario 'Elevation declined' 0 'cable,!desktopicon' $false $true -Simulation cancel -Expected cancelled
Test-Scenario 'Launch error' 0 'cable,!desktopicon' $false $true -Simulation launch -Expected launch-error
Test-Scenario 'Driver error code' 0 'cable,!desktopicon' $false $true -Simulation error -Expected not-confirmed
Test-Scenario 'Service missing' 3 'cable,!desktopicon' $false $true -Simulation unverified -Expected not-confirmed
Test-Scenario 'Restart return code' 0 'cable,!desktopicon' $false $true -Simulation restart -Expected restart-check
Test-Scenario 'Unattended app install' 0 'cable,!desktopicon' $false $false -SimulateSilent
Test-Scenario '3010 with active service' 0 'cable' $false $true -Simulation verified3010
Test-Scenario 'Error after partial install' 0 'cable' $false $true -Simulation partial -Expected restart-check
Test-Scenario 'Service being removed' 0 'cable' $false $true -Simulation removing -Expected restart-check
Test-Scenario 'Cancel countdown' 0 'cable' $false $true -CountdownCode 0
Test-Scenario 'Failed to start countdown' 0 'cable' $false $true -CountdownCode -1
Test-Scenario 'Unexpected countdown result' 0 'cable' $false $true -CountdownCode 1
Test-Scenario 'Restart blocked' 0 'cable' $false $true -BlockRestart
Test-Scenario 'No advance notice' 0 'cable' $false $true -MissingNotice
Test-Scenario 'Window lost focus' 0 'cable' $false $true -CountdownCode 2
Test-Scenario 'Driver lost during countdown' 0 'cable' $false $true -LostBeforeRestart
Test-Scenario 'Audio snapshot failed' 0 'cable' $false $true -PrepareCode 1
Test-Scenario 'Audio helper failed to start' 0 'cable' $false $true -PrepareCode -1
Test-Scenario 'Audio restore failed' 0 'cable' $false $true -FinishCode 1
Test-Scenario '3010 and restore launch failed' 0 'cable' $false $true -Simulation verified3010 -FinishCode -1
Test-Scenario 'Busy helper and cancellation' 0 'cable' $false $true -PrepareCode 2 -Simulation cancel -Expected cancelled
Test-Scenario 'Repair with installed driver' 1 'desktopicon' $true $false -Upgrade
$report=[ordered]@{
    Version=$release; TestBuild=$true; ActualDriverInstall=$false; ActualRestart=$false; WindowsAudioChanges=$false
    RealUserShortcuts=$false; QARegistration=(Confirm-NoRegistration)
    ProbeSha256=(Get-FileHash "$PSScriptRoot\CableProbe.cs").Hash
    ApplicationSha256=$files['MaysaPad.exe']; WizardSourceSha256=(Get-FileHash "$PSScriptRoot\MaysaPad.iss").Hash
    Scenarios=$cases.ToArray()
}
$report|ConvertTo-Json -Depth 5|Set-Content -LiteralPath "$qa\results.json" -Encoding utf8
Write-Host "Isolated test logs $qaRoot"
