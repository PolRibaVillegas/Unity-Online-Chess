<#
.SYNOPSIS
Draws the eye that stands for the viewers of a match. Run it again after changing its shape.
.DESCRIPTION
The shape is in a 100 x 100 square with y downwards. It is white, and the client gives it its color.
#>
param(
    [string] $Out = (Join-Path $PSScriptRoot '..\..\client\Assets\Resources\Sprites\Icons'),
    # Width and height of the image, in pixels.
    [int] $Size = 128
)

$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
# System.Drawing does not know PowerShell's current folder, so it needs a full path.
$Out = (Resolve-Path $Out).Path
Add-Type -AssemblyName System.Drawing

function Add-Circle($graphics, $brush, $x, $y, $radius) {
    $graphics.FillEllipse($brush, [single]($x - $radius), [single]($y - $radius), [single](2 * $radius), [single](2 * $radius))
}

$big = New-Object System.Drawing.Bitmap 1024, 1024
$graphics = [System.Drawing.Graphics]::FromImage($big)
$graphics.SmoothingMode = 'AntiAlias'
$graphics.ScaleTransform(10.24, 10.24)
$white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
$clear = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::Transparent)

# The outline: two curves that meet in the corners of the eye.
$eye = New-Object System.Drawing.Drawing2D.GraphicsPath
$eye.AddBezier(2, 50, 24, 12, 76, 12, 98, 50)
$eye.AddBezier(98, 50, 76, 88, 24, 88, 2, 50)
$eye.CloseFigure()
$graphics.FillPath($white, $eye)

# A ring that lets the background show through, the pupil, and a small light in it.
$graphics.CompositingMode = 'SourceCopy'
Add-Circle $graphics $clear 50 50 22
Add-Circle $graphics $white 50 50 14
Add-Circle $graphics $clear 55 45 4.5
$graphics.Dispose()

$small = New-Object System.Drawing.Bitmap $Size, $Size
$graphics = [System.Drawing.Graphics]::FromImage($small)
$graphics.InterpolationMode = 'HighQualityBicubic'
$graphics.PixelOffsetMode = 'HighQuality'
$graphics.DrawImage($big, 0, 0, $Size, $Size)
$graphics.Dispose()
$small.Save("$Out\eye.png")
$small.Dispose()
$big.Dispose()
