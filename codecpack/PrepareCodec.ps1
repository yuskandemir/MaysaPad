#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Fetch)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$root=Split-Path -LiteralPath $PSScriptRoot
$cache=Join-Path $root '.tooling'
$dir=Join-Path $cache 'ffmpeg81'
$exe=Join-Path $dir 'ffmpeg.exe'
$expected='83198913F5044A395D981170AB47FE3300357BE0FA7595A7BE22CBC276F6C174'
$bundle='MaysaPad-1.0.0-ffmpeg.zip'
$bundleHash='4A0CD7E8C063C563BF66C3CE2DE6703E6B8B2D98F905A32C04CFD7B9FE4B40C4'
$build='ffmpeg-n8.1.4-43-gfc652537fd-win64-lgpl-8.1'
$upstreamHash='9669430B586A37F44E5F112645F287A01CE668E64B8C20DAEB0B64FCBCAD1BCB'
$archive=Join-Path $cache 'ffmpeg81-win-x64.zip'
# The old rolling archive has a different directory name, but contains
# the exact same CLI. Never accept an unreviewed update.
$known=@{
    $bundleHash='bin/ffmpeg.exe'
    $upstreamHash="$build/bin/ffmpeg.exe"
    '4FF974AAB76246254029103C84624620285F2CA58741202392DA0C54BF9DB958'='ffmpeg-n8.1-latest-win64-lgpl-8.1/bin/ffmpeg.exe'
}
function Get-CodecArchive {
    foreach($candidate in "$root\$bundle","$cache\$bundle","$root\dist\$bundle",$archive){
        if(Test-Path -LiteralPath $candidate -PathType Leaf){return $candidate}
    }
    if(!$Fetch){throw "Missing codec. Use -Fetch or place $bundle in the repository root."}
    $ProgressPreference='SilentlyContinue'
    $urls=[ordered]@{"https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-12-23-12-40/$build.zip"=$upstreamHash}
    # A tagged upstream nightly can expire. The published companion archive
    # contains the same executable and its corresponding source and build recipe.
    # Source ZIPs have no Git remote. Try the project's verified release there too.
    $urls["https://github.com/yuskandemir/MaysaPad/releases/download/v1.0.0/$bundle"]=$bundleHash
    $repo=$env:GITHUB_REPOSITORY
    if(!$repo -and (Test-Path -LiteralPath "$root\.git") -and (Get-Command git -ErrorAction SilentlyContinue)){
        $remote=& git -C $root remote get-url origin 2>$null
        if($LASTEXITCODE -eq 0 -and $remote -match '^(?:https://github\.com/|git@github\.com:)([a-z0-9-]+/[a-z0-9._-]+?)(?:\.git)?/?$'){$repo=$Matches[1]}
    }
    if($repo -match '^[a-z0-9-]+/[a-z0-9._-]+$'){
        $urls["https://github.com/$repo/releases/download/v1.0.0/$bundle"]=$bundleHash
    }
    foreach($url in $urls.Keys){
        $tmp=$archive+'.'+[guid]::NewGuid().ToString('N')+'.part'
        try {
            Write-Host "GET $url"
            try { Invoke-WebRequest -Uri $url -OutFile $tmp -TimeoutSec 480 -MaximumRedirection 8 }
            catch { Write-Warning $_.Exception.Message; continue }
            if((Get-FileHash -LiteralPath $tmp).Hash -ne $urls[$url]){throw "Unexpected archive from $url"}
            [IO.File]::Move($tmp,$archive)
            return $archive
        } finally { if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)} }
    }
    throw "Cannot download the pinned FFmpeg build. Copy $bundle from the v1.0.0 release to the project root and retry."
}
[IO.Directory]::CreateDirectory($dir)|Out-Null
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) {
    $source=Get-CodecArchive
    $hash=(Get-FileHash -LiteralPath $source).Hash
    if (!$known.ContainsKey($hash)) {throw 'Unexpected FFmpeg archive'}
    $zip=[IO.Compression.ZipFile]::OpenRead($source)
    $tmp=$exe+'.'+[guid]::NewGuid().ToString('N')+'.part'
    try {
        $entry=$zip.GetEntry($known[$hash])
        if(!$entry -or $entry.Length -ne 133768192){throw 'Unexpected FFmpeg payload'}
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$tmp)
        if((Get-FileHash -LiteralPath $tmp).Hash -ne $expected){throw 'Unexpected FFmpeg executable'}
        [IO.File]::Move($tmp,$exe)
    } finally {
        $zip.Dispose()
        if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)}
    }
}
if ((Get-FileHash -LiteralPath $exe).Hash -ne $expected) {throw 'Unexpected FFmpeg executable'}
$gz="$exe.gz"
function Test-CompressedCodec {
    if(![IO.File]::Exists($gz)){return $false}
    $file=[IO.File]::OpenRead($gz)
    try {
        $reader=[IO.Compression.GZipStream]::new($file,[IO.Compression.CompressionMode]::Decompress)
        try { return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($reader)) -eq $expected }
        catch [IO.InvalidDataException] {return $false}
        finally { $reader.Dispose() }
    } finally { $file.Dispose() }
}
if (!(Test-CompressedCodec)) {
    $tmp=$gz+'.'+[guid]::NewGuid().ToString('N')+'.part'
    try {
        $file=[IO.File]::OpenRead($exe)
        try {
            $stream=[IO.File]::Create($tmp)
            try {
                $compress=[IO.Compression.GZipStream]::new($stream,[IO.Compression.CompressionLevel]::Optimal)
                try { $file.CopyTo($compress) } finally { $compress.Dispose() }
            } finally { $stream.Dispose() }
        } finally { $file.Dispose() }
        [IO.File]::Move($tmp,$gz,$true)
        if(!(Test-CompressedCodec)){throw 'Embedded FFmpeg validation failed'}
    } finally {if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)}}
}
