# Dessine wonder.ico : un oeil dont l'iris suit les couleurs de la temperature (vert, orange, rouge).
Add-Type -AssemblyName System.Drawing
function New-Frame([int]$size) {
    $s = 1024
    $b = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'
    $r = 230; $card = New-Object Drawing.Drawing2D.GraphicsPath
    $card.AddArc(0, 0, 2*$r, 2*$r, 180, 90); $card.AddArc($s-2*$r-1, 0, 2*$r, 2*$r, 270, 90)
    $card.AddArc($s-2*$r-1, $s-2*$r-1, 2*$r, 2*$r, 0, 90); $card.AddArc(0, $s-2*$r-1, 2*$r, 2*$r, 90, 90); $card.CloseFigure()
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush ([Drawing.Point]::new(0,0)), ([Drawing.Point]::new(0,$s)), ([Drawing.Color]::FromArgb(46,52,82)), ([Drawing.Color]::FromArgb(12,13,24))
    $g.FillPath($bg, $card)

    # L'amande blanche de l'oeil
    $eye = New-Object Drawing.Drawing2D.GraphicsPath
    $eye.AddBezier(90, 512, 290, 190, 734, 190, 934, 512); $eye.AddBezier(934, 512, 734, 834, 290, 834, 90, 512); $eye.CloseFigure()
    $g.FillPath([Drawing.Brushes]::White, $eye)
    $g.SetClip($eye)

    # L'iris : degrade tournant vert > orange > rouge > vert
    $stops = @(@(80,230,120), @(255,170,40), @(255,60,50), @(80,230,120))
    for ($a = 0; $a -lt 360; $a++) {
        $k = $a / 120.0; $i = [int][math]::Floor($k); $f = $k - $i
        $c = 0..2 | ForEach-Object { [int]($stops[$i][$_] + ($stops[$i+1][$_] - $stops[$i][$_]) * $f) }
        $br = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb($c[0], $c[1], $c[2]))
        $g.FillPie($br, 272, 272, 480, 480, $a + 150, 2); $br.Dispose()
    }
    $pupil = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(12,13,24))
    $g.FillEllipse($pupil, 372, 372, 280, 280)
    # L'eclat "wonder" : etoile a quatre branches
    $star = New-Object Drawing.Drawing2D.GraphicsPath
    $star.AddBezier(512, 402, 522, 490, 534, 502, 622, 512); $star.AddBezier(622, 512, 534, 522, 522, 534, 512, 622)
    $star.AddBezier(512, 622, 502, 534, 490, 522, 402, 512); $star.AddBezier(402, 512, 490, 502, 502, 490, 512, 402)
    $g.FillPath([Drawing.Brushes]::White, $star); $g.Dispose()

    $o = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($o); $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $g.DrawImage($b, 0, 0, $size, $size); $g.Dispose(); $b.Dispose()
    $ms = New-Object IO.MemoryStream; $o.Save($ms, 'Png'); $o.Dispose()
    , $ms.ToArray()
}
$sizes = 256, 64, 48, 32, 24, 20, 16
$png = @{}; foreach ($z in $sizes) { $png[$z] = New-Frame $z }
$w = New-Object IO.BinaryWriter ([IO.File]::Create("$PSScriptRoot\wonder.ico"))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
foreach ($z in $sizes) {
    $w.Write([byte]($z % 256)); $w.Write([byte]($z % 256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$png[$z].Length); $w.Write([uint32]$off); $off += $png[$z].Length
}
foreach ($z in $sizes) { $w.Write([byte[]]$png[$z]) }
$w.Close()
