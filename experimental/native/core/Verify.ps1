param([switch]$Asan)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..\..')).Path
$outDir = Join-Path $root '.tooling\qa5\core'
$src = Join-Path $PSScriptRoot 'tests\MixCoreTests.cpp'
$null = New-Item -ItemType Directory -Path $outDir -Force

if ($env:VSCMD_ARG_TGT_ARCH -ne 'x64' -or !(Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $install = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$install) { throw 'MSVC x64 Build Tools not found.' }
    & (Join-Path $install 'Common7\Tools\Launch-VsDevShell.ps1') -SkipAutomaticLocation -Arch amd64 -HostArch amd64 | Out-Null
}

Push-Location -LiteralPath $outDir
try {
    $flags = @('/nologo', '/std:c++20', '/W4', '/WX', '/permissive-', '/utf-8', '/O2', '/EHsc', '/fp:precise')
    & cl.exe @flags /MT /sdl /guard:cf /Zc:__cplusplus /c /DMAYSA_CORE_AUDIT /FoCoreAudit.obj $src
    if ($LASTEXITCODE) { throw 'MixCore object build failed.' }
    $symbols = & dumpbin.exe /nologo /symbols CoreAudit.obj
    if ($LASTEXITCODE) { throw 'MixCore symbol audit failed.' }
    $symbols | Set-Content -LiteralPath 'symbols.txt' -Encoding utf8
    $sections = @{}
    $methodCount = 0
    foreach ($line in $symbols) {
        if ($line -match '\b(SECT[\dA-F]+)\b.+\|\s+RT_CODE\s*$') { $sections[$Matches[1]] = $true }
        if ($line -match '\bUNDEF\b' -and $line.Split('|')[-1].Trim() -ne '_fltused') {
            throw "Review new real-time dependency $line"
        }
    }
    foreach ($line in $symbols) {
        if ($line -match '\b(SECT[\dA-F]+)\b.+\(\)\s+External\s+\|\s+(\?\w+@MixCore@maysa@@|ExerciseCore)') {
            if (!$sections[$Matches[1]]) { throw "DSP function outside RT_CODE section $line" }
            ++$methodCount
        }
    }
    if (!$methodCount) { throw 'No isolated DSP methods found in object.' }
    Write-Output "PASS $methodCount functions in RT_CODE and no external calls in optimized DSP object"

    & cl.exe @flags /MT /FoMixCoreTests.obj /FeMixCoreTests.exe $src
    if ($LASTEXITCODE) { throw 'MixCore test build failed.' }
    & .\MixCoreTests.exe | Tee-Object -FilePath 'result.txt'
    if ($LASTEXITCODE) { throw 'MixCore tests failed.' }

    if ($Asan) {
        & cl.exe @flags /MD /Zi /fsanitize=address /FdAsanCompile.pdb /FoAsan.obj /FeAsan.exe $src /link /INCREMENTAL:NO
        if ($LASTEXITCODE) { throw 'MixCore AddressSanitizer build failed.' }
        & .\Asan.exe --quick | Tee-Object -FilePath 'asan.txt'
        if ($LASTEXITCODE) { throw 'MixCore AddressSanitizer tests failed.' }
    }
}
finally {
    Pop-Location
}
