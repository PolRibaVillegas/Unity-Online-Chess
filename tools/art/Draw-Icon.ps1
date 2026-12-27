<#
.SYNOPSIS
Draws the icon of the game: a dark board cell in the shape of a hexagon, with a black rook.
.EXAMPLE
.\tools\art\Draw-Icon.ps1 -Edge '#FFC552'
#>
param(
    [string] $Out = (Join-Path $PSScriptRoot '..\..\client\Assets\Icon\GameIcon.png'),
    # The color of a border around the cell. Empty for none.
    [string] $Edge = ''
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$folder = Split-Path $Out
New-Item -ItemType Directory -Force $folder | Out-Null
# System.Drawing does not know PowerShell's current folder, so it needs a full path.
$Out = Join-Path (Resolve-Path $folder).Path (Split-Path $Out -Leaf)

# A corner at the top and rounded corners, which come from the thick outline.
function Add-Hexagon($graphics, [single] $radius, [string] $color) {
    $round = 80
    $points = foreach ($i in 0..5) {
        $angle = [Math]::PI / 3 * $i + [Math]::PI / 6
        $corner = $radius - $round * 0.577
        New-Object System.Drawing.PointF ([single](512 + $corner * [Math]::Cos($angle))), ([single](512 + $corner * [Math]::Sin($angle)))
    }
    $fill = [System.Drawing.ColorTranslator]::FromHtml($color)
    $pen = New-Object System.Drawing.Pen $fill, $round
    $pen.LineJoin = 'Round'
    $graphics.DrawPolygon($pen, [System.Drawing.PointF[]] $points)
    $graphics.FillPolygon((New-Object System.Drawing.SolidBrush $fill), [System.Drawing.PointF[]] $points)
}

# The same rook as on the board, but larger.
$pieces = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid())
& (Join-Path $PSScriptRoot 'Draw-Pieces.ps1') -Out $pieces -Size 1024
$rook = [System.Drawing.Image]::FromFile("$pieces\black-rook.png")

$big = New-Object System.Drawing.Bitmap 1024, 1024
$graphics = [System.Drawing.Graphics]::FromImage($big)
$graphics.SmoothingMode = 'AntiAlias'
$graphics.InterpolationMode = 'HighQualityBicubic'
$graphics.PixelOffsetMode = 'HighQuality'

$cell = 508
$size = 760
if ($Edge) {
    Add-Hexagon $graphics 508 $Edge
    $cell = 446
    $size = 690
}
# The dark square of the board, as in Theme.cs.
Add-Hexagon $graphics $cell '#7D4E27'
# The rook is lower than the middle of its image, because all pieces share one base line.
$top = 512 - $size * 0.55
$graphics.DrawImage($rook, [single](512 - $size / 2), [single] $top, [single] $size, [single] $size)
$graphics.Dispose()
$rook.Dispose()
Remove-Item $pieces -Recurse

$icon = New-Object System.Drawing.Bitmap 512, 512
$graphics = [System.Drawing.Graphics]::FromImage($icon)
$graphics.InterpolationMode = 'HighQualityBicubic'
$graphics.PixelOffsetMode = 'HighQuality'
$graphics.DrawImage($big, 0, 0, 512, 512)
$graphics.Dispose()
$icon.Save($Out)
