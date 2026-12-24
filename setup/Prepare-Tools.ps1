#Requires -Version 7.0
# Downloads pinned inputs only when -Fetch is explicitly requested. The compiler
# is unpacked in portable mode. No audio driver or application is installed.
[CmdletBinding()]
param([switch]$Fetch,[switch]$SkipApp,[string]$Compiler)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$root=(Get-Item -LiteralPath "$PSScriptRoot\..").FullName
$cache=Join-Path $root '.tooling'
$work=Join-Path $cache 'setup'
[IO.Directory]::CreateDirectory($work) | Out-Null
function Confirm-SetupFile([string]$Path,[string]$Expected,[string]$Url){
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)){
        if (!$Fetch -or !$Url){ throw "Missing file $Path. See setup/README.md." }
        [IO.Directory]::CreateDirectory((Split-Path $Path -Parent)) | Out-Null
        $part=$Path+'.'+[guid]::NewGuid().ToString('N')+'.part'
        try {
            Write-Host "Downloading $Url"
            $ProgressPreference='SilentlyContinue'
            Invoke-WebRequest -Uri $Url -Headers @{Accept='application/octet-stream'} -MaximumRedirection 8 -TimeoutSec 600 -OutFile $part
            if ((Get-FileHash -LiteralPath $part).Hash -ne $Expected){ throw "Download SHA-256 mismatch. $Url" }
            [IO.File]::Copy($part,$Path,$false)
        } finally {
            if(Test-Path -LiteralPath $part){ Remove-Item -LiteralPath $part }
        }
    }
    if ((Get-FileHash -LiteralPath $Path).Hash -ne $Expected){throw "Unexpected SHA-256. $Path"}
}
if (!$SkipApp) { & "$root\codecpack\PrepareCodec.ps1" -Fetch:$Fetch }
$driver=Join-Path $root 'dist\Driver\VBCABLE_Driver_Pack46.zip'
Confirm-SetupFile $driver 'BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90' 'https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip'
$zip=[IO.Compression.ZipFile]::OpenRead($driver)
try {
    foreach ($name in 'readme.txt','vbMmeCable64_win10.inf','vbaudio_cable64_win10.cat','VBCABLE_Setup_x64.exe'){
        if (!($zip.Entries | Where-Object { $_.FullName -eq $name })){throw "Missing driver file $name"}
    }
    $vendor=($zip.Entries | Where-Object {$_.FullName -eq 'VBCABLE_Setup_x64.exe'}).Open()
    try {
        if ((Get-FileHash -InputStream $vendor).Hash -ne '734C35DFA6D98F48782A451633CEB471166EC70D60482FD89A1123D0EE3C4F41'){
            throw 'Unexpected VB-Audio installer'
        }
    } finally { $vendor.Dispose() }
} finally { $zip.Dispose() }
if (!$Compiler){
    $dest=Join-Path $work 'Inno'
    $Compiler=Join-Path $dest 'ISCC.exe'
    if (!(Test-Path -LiteralPath $Compiler)){
        $inno=Join-Path $work 'innosetup-7.1.1-x64.exe'
        Confirm-SetupFile $inno '8A5A6711C3766A6E5FB74F280BA0E3551E719CE94538D901FDBD1F8F9920B3F0' 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe'
        $sig=Get-AuthenticodeSignature -LiteralPath $inno
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'CN=Pyrsys B\.V\.') {throw 'Could not verify the Inno Setup signature.'}
        $flags='/PORTABLE=1 /CURRENTUSER /VERYSILENT /NORESTART /SUPPRESSMSGBOXES /NOCANCEL /NOICONS /DIR="'+$dest+'" /LOG="'+$work+'\tool-setup.log"'
        $p=Start-Process -FilePath $inno -ArgumentList $flags -WorkingDirectory $work -WindowStyle Hidden -PassThru -Wait
        if ($p.ExitCode -ne 0) {throw "Inno Setup extraction failed with exit code $($p.ExitCode)"}
    }
}
$Compiler=(Get-Item -LiteralPath $Compiler).FullName
Confirm-SetupFile $Compiler 'E0F9F1DC32032650C6629F6DEE41EB6D20BA140E4E3C07C25D8A24F9BA781644' ''
Confirm-SetupFile (Join-Path (Split-Path $Compiler -Parent) 'ISCmplr.dll') '7BF5943088E20AB95863A640D99C0234CF98E57850AF82CDB465589F994D87DE' ''
$Compiler
