<#
.SYNOPSIS
Draws the 12 piece images of the client. Run it again after changing a shape or a color.
.DESCRIPTION
Shapes are in a 100 x 100 square with y downwards. Each piece is a flat silhouette on a shared base.
A new piece type needs an entry in $pieces with the PieceType id as its name.
#>
param(
    [string] $Out = (Join-Path $PSScriptRoot '..\..\client\Assets\Resources\Sprites\Pieces'),
    # Width and height of each image, in pixels.
    [int] $Size = 256
)

$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
# System.Drawing does not know PowerShell's current folder, so it needs a full path.
$Out = (Resolve-Path $Out).Path
Add-Type -AssemblyName System.Drawing
function Col($h){ [System.Drawing.ColorTranslator]::FromHtml($h) }
function Path { New-Object System.Drawing.Drawing2D.GraphicsPath }
function Pts([single[]]$c){ $a=@(); for($i=0;$i -lt $c.Count;$i+=2){$a+=New-Object System.Drawing.PointF $c[$i],$c[$i+1]}; ,[System.Drawing.PointF[]]$a }
function Ball($x,$y,$r){ $p=Path; $p.AddEllipse([single]($x-$r),[single]($y-$r),[single](2*$r),[single](2*$r)); ,$p }
function Round($x,$y,$w,$h,$r){ $p=Path; $d=2*$r; $p.AddArc([single]$x,[single]$y,[single]$d,[single]$d,180,90); $p.AddArc([single]($x+$w-$d),[single]$y,[single]$d,[single]$d,270,90); $p.AddArc([single]($x+$w-$d),[single]($y+$h-$d),[single]$d,[single]$d,0,90); $p.AddArc([single]$x,[single]($y+$h-$d),[single]$d,[single]$d,90,90); $p.CloseFigure(); ,$p }
function Poly($c){ $p=Path; $p.AddPolygon((Pts $c)); ,$p }
function Curve($c){ $p=Path; $p.AddBeziers((Pts $c)); $p.CloseFigure(); ,$p }
# The body all pieces share: half as wide as $h at the top, and as wide as the base below.
function Body($t,$h){ $l=50-$h; $r=50+$h; $m=$t+(76-$t)*0.5; Curve @($l,$t, $l,$m, 36,68, 26,76, 40,76, 60,76, 74,76, 64,68, $r,$m, $r,$t, 54,$t, 46,$t, $l,$t) }
$base=Round 22 75 56 12 5
# Shapes, then cuts: lines (x1,y1,x2,y2,width) and holes (x,y,radius) that let the square show through.
$pieces=[ordered]@{
 pawn  =@{s=@((Ball 50 30 15),(Body 40 8)); cut=@(); hole=@()}
 rook  =@{s=@((Poly @(27,15,39,15,39,23,45,23,45,15,55,15,55,23,61,23,61,15,73,15,73,34,65,40,35,40,27,34)),(Body 40 13)); cut=@(,@(33,45,67,45,3)); hole=@()}
 knight=@{s=@(,(Curve @(28,77, 30,62, 49,58, 48,45, 43,50, 37,49, 33,54, 28,59, 19,54, 20,46, 22,38, 30,33, 33,24, 34,19, 35,14, 38,8, 42,10, 45,13, 48,17, 70,19, 79,46, 73,77, 60,77, 45,77, 28,77))); cut=@(); hole=@(,@(41,29,3))}
 bishop=@{s=@((Ball 50 13 6),(Curve @(50,15, 60,23, 71,35, 67,46, 65,53, 58,56, 50,56, 42,56, 35,53, 33,46, 29,35, 40,23, 50,15)),(Body 52 10)); cut=@(@(51,40,61,25,3.4),@(34,59,66,59,3)); hole=@()}
 queen =@{s=@((Poly @(18,28,35,47,34,19,44.5,43,50,15,55.5,43,66,19,65,47,82,28,69,62,31,62)),(Ball 18 27 5.2),(Ball 34 17 5.2),(Ball 50 13 5.2),(Ball 66 17 5.2),(Ball 82 27 5.2),(Body 58 17)); cut=@(,@(28,63,72,63,3)); hole=@()}
 king  =@{s=@((Round 46 6 8 28 1.5),(Round 39 11.5 22 8 1.5),(Curve @(50,34, 56,22, 86,23, 82,42, 80,52, 71,55, 69,62, 58,62, 42,62, 31,62, 29,55, 20,52, 18,42, 14,23, 44,22, 50,34)),(Body 58 17)); cut=@(,@(28,63,72,63,3)); hole=@()}
}
foreach($side in @(@('white','#FFC552'),@('black','#1C100A'))){ foreach($n in $pieces.Keys){
 $big=New-Object System.Drawing.Bitmap 1024,1024; $g=[System.Drawing.Graphics]::FromImage($big); $g.SmoothingMode='AntiAlias'; $g.ScaleTransform(10.24,10.24)
 # Enlarged and centered, to use the space of the square.
 $g.TranslateTransform(50,50); $g.ScaleTransform(1.1,1.1); $g.TranslateTransform(-50,-46.5)
 $b=New-Object System.Drawing.SolidBrush (Col $side[1])
 foreach($s in $pieces[$n].s){$g.FillPath($b,$s)}; $g.FillPath($b,$base)
 $g.CompositingMode='SourceCopy'
 foreach($c in $pieces[$n].cut){ $p=New-Object System.Drawing.Pen ([System.Drawing.Color]::Transparent),([single]$c[4]); $g.DrawLine($p,[single]$c[0],[single]$c[1],[single]$c[2],[single]$c[3]) }
 foreach($h in $pieces[$n].hole){ $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::Transparent)),(Ball $h[0] $h[1] $h[2])) }
 $g.Dispose()
 $small=New-Object System.Drawing.Bitmap $Size,$Size; $g=[System.Drawing.Graphics]::FromImage($small); $g.InterpolationMode='HighQualityBicubic'; $g.PixelOffsetMode='HighQuality'; $g.DrawImage($big,0,0,$Size,$Size); $g.Dispose()
 $small.Save("$Out\$($side[0])-$n.png"); $small.Dispose(); $big.Dispose() }}
