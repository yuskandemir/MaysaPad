#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
# Render the setup panel at 4x, using the app's existing mark and the
# four pulses in its countdown waveform. No external image is required.
$canvas=[Drawing.Bitmap]::new(656,1256)
$paint=[Drawing.Graphics]::FromImage($canvas)
$mark=[Drawing.Image]::FromFile((Resolve-Path -LiteralPath "$PSScriptRoot\..\src\Assets\Logo.png").Path)
$grid=[Drawing.Pen]::new([Drawing.Color]::FromArgb(48,48,49),2)
$ink=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(154,157,153))
$orange=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,103,37))
$cursor=[Drawing.Pen]::new($orange.Color,4)
try {
    $paint.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $paint.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $paint.Clear([Drawing.Color]::FromArgb(24,24,25))
    $paint.DrawImage($mark, [Drawing.Rectangle]::new(176,205,304,304))
    for($x=56; $x -lt 656; $x+=64){$paint.DrawLine($grid,$x,680,$x,1096)}
    foreach ($y in @(784,888,992)){$paint.DrawLine($grid,0,$y,656,$y)}
    for ($i=0; $i -lt 656; $i+=4) {
        $p=(($i+72)%160)/160.0
        $envelope=[Math]::Max(0.012,([Math]::Exp(-3.5*$p)-.03))
        $level=$envelope*(.67+.27*[Math]::Abs([Math]::Sin(3.14159265*$p*15))+.06*[Math]::Sin(.36*$i))
        $bar=[int][Math]::Max(2,158*$level)
        $paint.FillRectangle($(if($i -lt 302){$orange}else{$ink}),$i,(888-$bar),3,2*$bar)
    }
    $paint.DrawLine($cursor,302,686,302,1096)
    $paint.FillPolygon($orange,[Drawing.Point[]]@([Drawing.Point]::new(281,672),[Drawing.Point]::new(323,672),[Drawing.Point]::new(302,698)))
    $canvas.Save($Destination,[Drawing.Imaging.ImageFormat]::Png)
    $header=[Drawing.Bitmap]::new(512,512)
    $icon=[Drawing.Graphics]::FromImage($header)
    try {
        $icon.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $icon.DrawImage($mark,[Drawing.Rectangle]::new(90,90,332,332))
        $header.Save([IO.Path]::Combine((Split-Path $Destination -Parent),'Header.png'),[Drawing.Imaging.ImageFormat]::Png)
    } finally { $icon.Dispose(); $header.Dispose() }
} finally {
    foreach ($resource in $cursor,$orange,$ink,$grid,$mark,$paint,$canvas){ $resource.Dispose() }
}
