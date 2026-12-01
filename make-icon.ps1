# Generates app.ico (16..256 px) for PeripheralBatteryCharge.exe: a battery glyph on a rounded blue tile.
# Draws with the system "Segoe Fluent Icons" font (falls back to "Segoe MDL2 Assets"); writes only app.ico next to this script.
param(
    [ValidateSet('mouse', 'battery')] [string]$Kind = 'battery',
    [string]$Out = (Join-Path $PSScriptRoot 'app.ico'),
    [string]$PreviewPng                  # optional: also save a 256 px PNG preview
)
Add-Type -AssemblyName System.Drawing

$out = $Out
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$glyph = if ($Kind -eq 'mouse') { [string][char]0xE962 } else { [string][char]0xE856 }  # mouse / battery ~60%
$rotate = $Kind -eq 'battery'           # battery glyph is horizontal: stand it upright
$tile  = [System.Drawing.Color]::FromArgb(255, 0, 120, 212)   # Windows blue
$fg    = [System.Drawing.Color]::White

function New-Font([float]$px) {
    foreach ($n in 'Segoe Fluent Icons', 'Segoe MDL2 Assets') {
        $f = New-Object System.Drawing.Font($n, $px, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
        if ($f.Name -eq $n) { return $f }
        $f.Dispose()
    }
    throw 'No icon font found'
}

$fill = 0.62        # visible glyph height / tile size
$fontFrac = 0.6     # font size used for the measuring pass (relative to tile)

# Measuring pass: draw the glyph once at 512 px exactly like below, find its visible pixel box,
# and derive the offset from center (DX/DY) and the scale that makes it fill $fill of the tile.
function Measure-Glyph {
    $S = 512
    $bmp = New-Object System.Drawing.Bitmap($S, $S, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.TextRenderingHint = 'AntiAliasGridFit'; $g.Clear([System.Drawing.Color]::Transparent)
    $font = New-Font ($fontFrac * $S)
    $sf = New-Object System.Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $g.TranslateTransform($S / 2, $S / 2); if ($rotate) { $g.RotateTransform(-90) }
    $g.DrawString($glyph, $font, [System.Drawing.Brushes]::White, ([System.Drawing.RectangleF]::new(-$S, -$S, 2 * $S, 2 * $S)), $sf)
    $g.Dispose(); $font.Dispose()

    $rect = New-Object System.Drawing.Rectangle(0, 0, $S, $S)
    $data = $bmp.LockBits($rect, 'ReadOnly', [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = New-Object byte[] ($data.Stride * $S)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $bmp.UnlockBits($data); $bmp.Dispose()
    $minX = $S; $minY = $S; $maxX = -1; $maxY = -1
    for ($y = 0; $y -lt $S; $y++) {
        $row = $y * $data.Stride
        for ($x = 0; $x -lt $S; $x++) {
            if ($bytes[$row + $x * 4 + 3] -gt 40) {
                if ($x -lt $minX) { $minX = $x }; if ($x -gt $maxX) { $maxX = $x }
                if ($y -lt $minY) { $minY = $y }; if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    $h = [Math]::Max($maxX - $minX, $maxY - $minY) + 1
    $scale = $fill * $S / $h
    [pscustomobject]@{ Size = $S; Scale = $scale; DX = ($minX + $maxX) / 2 - $S / 2; DY = ($minY + $maxY) / 2 - $S / 2 }
}
$probe = Measure-Glyph

$pngs = foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.Clear([System.Drawing.Color]::Transparent)

    # rounded tile
    $r = [Math]::Max(2, $s * 0.22); $d = $r * 2; $w = $s - 1
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($w - $d, 0, $d, $d, 270, 90)
    $path.AddArc($w - $d, $w - $d, $d, $d, 0, 90); $path.AddArc(0, $w - $d, $d, $d, 90, 90); $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush($tile)), $path)

    # glyph: scaled so its visible part takes $fill of the tile, and centered by its real pixel bounds
    $k = $s / $probe.Size
    $font = New-Font ($fontFrac * $s * $probe.Scale)
    $sf = New-Object System.Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $g.TranslateTransform($s / 2 - $probe.DX * $k * $probe.Scale, $s / 2 - $probe.DY * $k * $probe.Scale)
    if ($rotate) { $g.RotateTransform(-90) }
    $g.DrawString($glyph, $font, (New-Object System.Drawing.SolidBrush($fg)), ([System.Drawing.RectangleF]::new(-$s, -$s, 2 * $s, 2 * $s)), $sf)
    $g.Dispose(); $font.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($PreviewPng -and $s -eq 256) { $bmp.Save($PreviewPng, [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , $ms.ToArray()
}

# ICO container with PNG-compressed images (supported since Windows Vista)
$fs = [System.IO.File]::Create($out); $bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
"written $out"
