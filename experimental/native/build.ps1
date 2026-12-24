[CmdletBinding()]
param([switch]$ApoOnly, [switch]$HostOnly, [switch]$Asan, [string]$OutputDirectory = "$PSScriptRoot\..\..\.tooling\qa5\native")
$ErrorActionPreference = 'Stop'
if ($Asan) {
    if ($ApoOnly -or $HostOnly -or $PSBoundParameters.ContainsKey('OutputDirectory')) {
        throw 'The instrumented build uses a separate output and always tests both components.'
    }
    $OutputDirectory = "$PSScriptRoot\..\..\.tooling\qa5\native-asan"
}
if ($ApoOnly -and $HostOnly) { throw "Choose one target, or omit both switches." }
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$visualStudio = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$visualStudio) { throw 'Install the Visual Studio C++ x64 tools and Windows SDK 26100.' }
& "$visualStudio\Common7\Tools\Launch-VsDevShell.ps1" -SkipAutomaticLocation -Arch amd64 -HostArch amd64 | Out-Null
if (!(Test-Path -LiteralPath $OutputDirectory)) { New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null }
Push-Location -LiteralPath $OutputDirectory
try {
    $common = @('/nologo','/std:c++20','/MT','/O2','/W4','/WX','/utf-8','/EHsc','/guard:cf','/DUNICODE','/D_UNICODE',
        '/DNOMINMAX','/D_WIN32_WINNT=0x0A00','/permissive-','/Zc:__cplusplus','/sdl')
    $libs = @('/DYNAMICBASE','/NXCOMPAT','/GUARD:CF','/CETCOMPAT','/OPT:REF','/OPT:ICF','/Brepro',
        'AudioMediaTypeCRT.lib','ksuser.lib','uuid.lib','Ole32.lib')
    if ($Asan) {
        $common = @($common | Where-Object { $_ -ne '/MT' }) + @('/MD','/Zi','/fsanitize=address')
        $libs += '/INCREMENTAL:NO'
    }
    if (!$HostOnly) {
        & rc.exe /nologo /fo MaysaPadApo.res "$PSScriptRoot\Version.rc"
        if ($LASTEXITCODE) { throw 'APO version resource build failed.' }
        & cl.exe @common /LD MaysaPadApo.res "$PSScriptRoot\Microphone.cpp" /Fe:MaysaPadApo.dll /link /MANIFEST:NO /NODEFAULTLIB:atls.lib "/DEF:$PSScriptRoot\MaysaPadApo.def" @libs AudioBaseProcessingObject.lib Advapi32.lib Wtsapi32.lib OneCore.lib delayimp.lib /DELAYLOAD:wtsapi32.dll
        if ($LASTEXITCODE) { throw 'MaysaPadApo build failed.' }
    }
    if (!$ApoOnly) {
        & rc.exe /nologo /d MAYSA_LAB /i "$PSScriptRoot\..\..\src\Assets" /fo MaysaPadLab.res "$PSScriptRoot\Version.rc"
        if ($LASTEXITCODE) { throw 'Lab version resource build failed.' }
        & cl.exe @common MaysaPadLab.res "$PSScriptRoot\LabHost.cpp" /Fe:MaysaPadLab.exe /link /NODEFAULTLIB:atls.lib @libs Propsys.lib
        if ($LASTEXITCODE) { throw 'Lab host build failed.' }
    }
    if ($Asan) {
        & .\MaysaPadLab.exe --check | Tee-Object -FilePath 'asan.txt'
        if ($LASTEXITCODE) { throw 'AddressSanitizer integration test failed' }
        'PASS AddressSanitizer DLL and host' | Tee-Object -FilePath 'asan.txt' -Append
    }
} finally { Pop-Location }
