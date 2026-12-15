# Draws the mp4Edit icon and saves it as mp4Edit.ico (and a 256 px PNG for viewing).
# Same family as the JpgResizer icon: blue rounded square, white "MP4", two yellow arrows pointing in.
# Here the "MP4" sits in the middle frame of a film strip with sprocket holes.
#
# Run from this folder:  powershell -ExecutionPolicy Bypass -File make-icon.ps1
# Each size is drawn separately. Below 48 px the text and some sprocket holes are left out, because they
# would only be a blur at that size.

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Add-Arrow($g, $brush, [float]$tipX, [float]$cy, [int]$dir, [bool]$bold) {
    # dir = +1 points right, -1 points left. Drawn in the 256-unit grid. Bold arrows are for the tiny sizes.
    if ($bold) { $shaftLen = 36; $shaftH = 30; $headLen = 46; $headH = 72 }
    else { $shaftLen = 42; $shaftH = 16; $headLen = 30; $headH = 44 }
    $baseX = $tipX - $dir * $headLen
    $shaftEnd = $baseX - $dir * $shaftLen
    $sx = [Math]::Min($shaftEnd, $baseX)
    $g.FillRectangle($brush, [float]$sx, [float]($cy - $shaftH / 2), [float]$shaftLen + 1, [float]$shaftH)
    $pts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF($baseX, ($cy - $headH / 2))),
        (New-Object System.Drawing.PointF($tipX, $cy)),
        (New-Object System.Drawing.PointF($baseX, ($cy + $headH / 2))))
    $g.FillPolygon($brush, $pts)
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($size / 256.0, $size / 256.0)

    $detailed = $size -ge 48
    $tiny = $size -le 24

    # Background: blue rounded square, lighter at the top (as the JPG icon).
    $bg = New-RoundedRect 8 8 240 240 44
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 8)), (New-Object System.Drawing.PointF(0, 248)),
        [System.Drawing.Color]::FromArgb(0x33, 0x7F, 0xE8), [System.Drawing.Color]::FromArgb(0x17, 0x4C, 0xB4))
    $g.FillPath($bgBrush, $bg)

    # Film strip across the upper part.
    $stripX = 22; $stripY = 30; $stripW = 212; $stripH = 150
    if ($tiny) { $stripY = 24; $stripH = 136 }   # leave more room for the bold arrows
    $strip = New-RoundedRect $stripX $stripY $stripW $stripH 10
    $g.FillPath((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(0x1C, 0x1C, 0x1F))), $strip)

    # Sprocket holes along the top and bottom edges.
    $holeBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(0xE4, 0xE8, 0xEE))
    if ($detailed) { $holes = 8; $holeW = 14; $holeH = 15 }
    elseif ($tiny) { $holes = 3; $holeW = 36; $holeH = 22 }
    else { $holes = 4; $holeW = 24; $holeH = 20 }
    $edge = if ($detailed) { 9 } else { 8 }
    $pitch = ($stripW - 2 * $edge) / $holes
    for ($i = 0; $i -lt $holes; $i++) {
        $hx = $stripX + $edge + $i * $pitch + ($pitch - $holeW) / 2
        foreach ($hy in ($stripY + $edge), ($stripY + $stripH - $edge - $holeH)) {
            $hole = New-RoundedRect $hx $hy $holeW $holeH 3
            $g.FillPath($holeBrush, $hole)
        }
    }

    # Frames: a whole one in the middle, part of one either side.
    $frameY = $stripY + $edge + $holeH + 8
    $frameH = $stripH - 2 * ($edge + $holeH + 8)
    $midX = 68; $midW = 120
    $sideBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(0x2A, 0x62, 0xC0))
    $g.FillPath($sideBrush, (New-RoundedRect ($stripX + 6) $frameY ($midX - $stripX - 16) $frameH 4))
    $g.FillPath($sideBrush, (New-RoundedRect ($midX + $midW + 10) $frameY ($stripX + $stripW - 6 - ($midX + $midW + 10)) $frameH 4))
    $midBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, $frameY)), (New-Object System.Drawing.PointF(0, ($frameY + $frameH))),
        [System.Drawing.Color]::FromArgb(0x4F, 0x9C, 0xF5), [System.Drawing.Color]::FromArgb(0x2B, 0x72, 0xDC))
    $g.FillPath($midBrush, (New-RoundedRect $midX $frameY $midW $frameH 5))

    if ($detailed) {
        $font = New-Object System.Drawing.Font('Segoe UI', 46, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $fmt = New-Object System.Drawing.StringFormat
        $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
        $rect = New-Object System.Drawing.RectangleF($midX, ($frameY + 2), $midW, $frameH)
        $g.DrawString('MP4', $font, [System.Drawing.Brushes]::White, $rect, $fmt)
    }

    # Two yellow arrows pointing in, below the strip.
    $yellow = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(0xFF, 0xC8, 0x2E))
    if ($tiny) {
        Add-Arrow $g $yellow 120 204 1 $true
        Add-Arrow $g $yellow 136 204 -1 $true
    } else {
        Add-Arrow $g $yellow 118 212 1 $false
        Add-Arrow $g $yellow 138 212 -1 $false
    }

    $g.Dispose()
    return $bmp
}

# Write an .ico holding every size as a PNG (supported since Windows Vista).
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256) { $bmp.Save((Join-Path $here 'mp4Edit-256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    $pngs += , $ms.ToArray()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($out)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path (Split-Path -Parent $here) 'mp4Edit.ico'), $out.ToArray())
"Wrote mp4Edit.ico with sizes: $($sizes -join ', ')"
