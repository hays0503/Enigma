# Builds Models/walzenkasten-m3-plate.png, the M3 inscription ("WALZENKASTEN M3 /
# I-VIII . M 18311") that replaces the M4 text inside the brass plate of the shared
# Walzenkasten atlas (Enigma_M4_Rotors_Albedo, 2048x2048) when the desk carries an M3.
#
#   powershell -File Tools\build_walzenkasten_m3_plate.ps1 -Atlas <dumped albedo png>
#
# The atlas is dumped from the running game (Texture is not readable in the bundle).
# Plate interior, top-origin pixels: x 1693..2018, y 1544..1683. Must match
# PlateX/PlateTop/PlateWidth/PlateHeight in Source/Funkraum/FunkraumControls.cs.
param([Parameter(Mandatory)][string]$Atlas)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$x0 = 1693; $y0 = 1544; $w = 326; $h = 140
$src = [Drawing.Bitmap]::new($Atlas)
if ($src.Width -ne 2048 -or $src.Height -ne 2048) { throw "unexpected atlas size $($src.Width)x$($src.Height)" }
$out = [Drawing.Bitmap]::new($w, $h, [Drawing.Imaging.PixelFormat]::Format32bppArgb)

# Brushed brass runs horizontally, so whole rows can be reused. Rows without ink:
# 1545..1578 above the title and 1646..1683 below the second line.
function Clean([int]$y) {
    if ($y -lt 1576 -or $y -gt 1683) { return $y }
    if ($y -ge 1646) { return $y }
    return 1646 + (($y - 1576) % 38)
}
for ($j = 0; $j -lt $h; $j++) {
    $sy = Clean ($y0 + $j)
    for ($i = 0; $i -lt $w; $i++) { $out.SetPixel($i, $j, $src.GetPixel($x0 + $i, $sy)) }
}
$src.Dispose()

$g = [Drawing.Graphics]::FromImage($out)
$g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
$g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
$ink = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255, 22, 16, 9))
$fmt = [Drawing.StringFormat]::GenericTypographic
$fmt.Alignment = [Drawing.StringAlignment]::Center

function Draw([string]$text, [string]$family, [Drawing.FontStyle]$style, [float]$capPx, [float]$capTop, [float]$tracking, [float]$fitWidth = 0) {
    # Cap height of Bahnschrift is ~0.70 em.
    $font = [Drawing.Font]::new($family, $capPx / 0.70, $style, [Drawing.GraphicsUnit]::Pixel)
    # Bahnschrift's variable outlines overlap; Alternate fill would punch holes in them.
    $path = [Drawing.Drawing2D.GraphicsPath]::new([Drawing.Drawing2D.FillMode]::Winding)
    $em = $font.Size
    $ascent = $em * $font.FontFamily.GetCellAscent($style) / $font.FontFamily.GetEmHeight($style)
    $capOffset = $ascent - $capPx
    # Lay out glyph by glyph to apply letter spacing like the original engraving.
    # GenericTypographic measures a lone space as zero; use the font's word gap instead.
    $widths = @(); foreach ($ch in $text.ToCharArray()) { $widths += $(if ($ch -eq ' ') { $em * 0.26 } else { $g.MeasureString([string]$ch, $font, 1000, $fmt).Width }) }
    $sum = ($widths | Measure-Object -Sum).Sum
    if ($fitWidth -gt 0) { $tracking = ($fitWidth - $sum) / ($text.Length - 1) }
    $total = $sum + $tracking * ($text.Length - 1)
    $x = 163 - $total / 2
    $k = 0
    foreach ($ch in $text.ToCharArray()) {
        $path.AddString([string]$ch, $font.FontFamily, [int]$style, $em, [Drawing.PointF]::new($x + $widths[$k] / 2, $capTop - $capOffset), $fmt)
        $x += $widths[$k] + $tracking; $k++
    }
    $g.FillPath($ink, $path)
    $path.Dispose(); $font.Dispose()
}
# Original: title caps 1580..1598 (19 px), second line caps 1629..1639 (11 px).
# Same condensed DIN look and the same 213 px title width as the M4 engraving.
Draw 'WALZENKASTEN  M3' 'Bahnschrift SemiBold SemiConden' ([Drawing.FontStyle]::Regular) 19 (1580 - $y0) 0 213
# The M3 box holds only the five spare wheels (no Beta/Gamma, no thin UKW).
Draw ([string]::Concat('I', [char]0x2013, 'VIII ', [char]0x00B7, ' M 18311')) 'Bahnschrift SemiBold SemiConden' ([Drawing.FontStyle]::Regular) 11 (1629 - $y0) 0.4
$g.Dispose()
$dest = Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) 'Models\walzenkasten-m3-plate.png'
$out.Save($dest, [Drawing.Imaging.ImageFormat]::Png)
$out.Dispose()
$dest

