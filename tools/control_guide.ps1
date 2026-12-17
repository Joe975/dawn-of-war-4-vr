# Rebuild the embedded dashboard atlas with Windows PowerShell. No game assets.
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$bitmap = [Drawing.Bitmap]::new(1280,1712)
$g = [Drawing.Graphics]::FromImage($bitmap)
$g.TextRenderingHint = 'AntiAliasGridFit'
$g.SmoothingMode = 'AntiAlias'
function Get-Ink($hex) { [Drawing.ColorTranslator]::FromHtml("#$hex") }
function Paint-Block($color,$x,$y,$w,$h,$end=$null) {
    $rect = [Drawing.Rectangle]::new($x,$y,$w,$h)
    $brush = if ($end) {
        [Drawing.Drawing2D.LinearGradientBrush]::new($rect,(Get-Ink $color),(Get-Ink $end),90.0)
    } else { [Drawing.SolidBrush]::new((Get-Ink $color)) }
    try { $g.FillRectangle($brush,$rect) } finally { $brush.Dispose() }
}
function Paint-Label($label,$x,$y,$w,$h,$px,$color,$face='Cambria',$align='Center') {
    $font = [Drawing.Font]::new($face,$px,'Bold','Pixel')
    $brush = [Drawing.SolidBrush]::new((Get-Ink $color))
    $format = [Drawing.StringFormat]::new()
    $format.Alignment = $align
    $format.LineAlignment = 'Center'
    $format.FormatFlags = 'NoWrap'
    try {
        if ($g.MeasureString($label,$font).Width -gt $w) { throw "Text overflows its cell: $label" }
        $g.DrawString($label,$font,$brush,[Drawing.RectangleF]::new($x,$y,$w,$h),$format)
    } finally { $font.Dispose(); $brush.Dispose(); $format.Dispose() }
}
function Paint-Diamond($x,$y,$r,$color) {
    $state = $g.Save()
    try {
        $g.TranslateTransform($x,$y)
        $g.RotateTransform(45)
        Paint-Block $color (-$r) (-$r) (2*$r) (2*$r)
    } finally { $g.Restore($state) }
}
function Paint-Plate($x,$y,$w,$h,$lit=$false) {
    $rim = if ($lit) { 'FFE19A' } else { 'BD9C62' }
    Paint-Block '0A0909' $x $y $w $h
    Paint-Block $rim ($x+2) ($y+2) ($w-4) ($h-4) '64513A'
    Paint-Block '332B21' ($x+6) ($y+6) ($w-12) ($h-12) 'BF9858'
    Paint-Block '0E0E10' ($x+9) ($y+9) ($w-18) ($h-18)
    $top = if ($lit) { '684B25' } else { '37363A' }
    Paint-Block $top ($x+12) ($y+12) ($w-24) ($h-24) '141417'
    $etch = [Drawing.Drawing2D.HatchBrush]::new('LightUpwardDiagonal',
        [Drawing.Color]::FromArgb(18,0,0,0),[Drawing.Color]::Transparent)
    try { $g.FillRectangle($etch,($x+12),($y+12),($w-24),($h-24)) }
    finally { $etch.Dispose() }
    foreach ($u in ($x+10),($x+$w-10)) {
        foreach ($v in ($y+10),($y+$h-10)) {
            Paint-Diamond $u $v 7 '30271E'
            Paint-Diamond $u $v 4 $rim
        }
    }
}
# Opposed, stepped brass vanes around a central inlay.
function Paint-Crest($x,$y,$span,$color) {
    foreach ($s in -1,1) {
        $state = $g.Save()
        $g.TranslateTransform($x,$y)
        $g.ScaleTransform($s,1)
        foreach ($i in 0..2) {
            $length = [int](($span-15)*(1-.23*$i))
            Paint-Block $color 15 (-14+11*$i) $length 7 '875D2E'
        }
        $g.Restore($state)
    }
    Paint-Diamond $x $y 17 '171516'
    Paint-Diamond $x $y 14 $color
    Paint-Diamond $x $y 10 '433526'
    Paint-Diamond $x $y 6 'FFF0B3'
}
try {
    Paint-Plate 0 0 1280 960
    # Continuous brass rule also locates the card in stereo captures.
    Paint-Block 'E1BD76' 0 0 1280 7
    Paint-Block '282526' 16 16 1248 92 '111113'
    Paint-Label 'VR CONTROLS' 300 12 680 96 68 'FFE0A0'
    Paint-Crest 186 61 126 'E7C785'
    Paint-Crest 1094 61 126 'E7C785'
    $rows = @(
        @('Trigger','Click, select or drag a box'),
        @('A / X','Right-click or drag over enemies'),
        @('Other A / X + trigger','Add to selection'),
        @('Other A / X + A / X','Queue an order'),
        @('Tap B / Y','Close, deselect or open menu'),
        @('Hold B / Y','Recenter and reset scale'),
        @('Left stick','Move or strafe'),
        @('Right stick','Turn or lift. Click to pause'),
        @('Grip','Move world or grab a tab'),
        @('Both grips','Scale and rotate'),
        @('Groups 1 - 5','Tap to recall, hold to save')
    )
    for ($i=0; $i -lt $rows.Count; $i++) {
        $y = 110+70*$i
        $tone = if ($i % 2) { '19191C' } else { '252528' }
        Paint-Block $tone 16 $y 1248 70
        if ($i -in 0,4,6,10) { Paint-Block '917449' 16 $y 1248 2 }
        Paint-Block '63543C' 490 $y 2 70
        Paint-Diamond 491 ($y+35) 6 'CEAD6C'
        Paint-Label $rows[$i][0] 38 $y 446 70 42 'F2CB80' 'Cambria' 'Near'
        Paint-Label $rows[$i][1] 517 $y 741 70 40 'F4F1E9' 'Segoe UI' 'Near'
    }
    Paint-Block '967A4D' 16 880 1248 2
    Paint-Label 'Pull the trigger here to close' 160 880 960 67 38 'EACE96'
    foreach ($i in 0..3) {
        $x = 320*$i
        Paint-Plate $x 960 320 80
        $size = if ($i) { 47 } else { 35 }
        Paint-Label (@('VR CONTROLS','ARMY','BASE','ALERT')[$i]) $x 960 320 80 $size 'FFE4AB'
        if ($i) {
            Paint-Diamond ($x+38) 1000 8 'C5A365'
            Paint-Diamond ($x+282) 1000 8 'C5A365'
        }
    }
    foreach ($i in 0..4) {
        $x = 256*$i
        Paint-Plate $x 1040 256 256
        Paint-Label ([string]($i+1)) $x 1040 256 256 165 'E8DDC5'
        Paint-Crest ($x+128) 1247 60 'C6A769'
        # Occupied slot reserves the right side for a live portrait.
        Paint-Plate $x 1296 256 256 $true
        Paint-Label ([string]($i+1)) ($x+10) 1296 84 234 84 'FFE7AE'
        Paint-Block 'CCA368' ($x+91) 1340 146 150
        Paint-Block '151518' ($x+94) 1343 140 144
    }
    foreach ($i in 0..3) {
        $x = 320*$i
        $lit = ($i % 2) -eq 1
        $color = if ($lit) { 'FFF2AA' } else { 'CFB27C' }
        Paint-Plate $x 1552 320 80 $lit
        if ($i -lt 2) { Paint-Crest ($x+160) 1592 120 $color }
        else {
            foreach ($v in 1573,1588,1603) { Paint-Block $color ($x+49) $v 222 8 }
        }
    }
    foreach ($i in 0..3) {
        $x = 320*$i
        Paint-Plate $x 1632 320 80 ($i -gt 0)
        $size = if ($i -eq 1) { 30 } else { 39 }
        Paint-Label (@('RESET UI','HOLD TO RESET','RESETTING','UI RESET')[$i]) $x 1632 320 80 $size 'FFE4AB'
    }
    $bitmap.Save((Join-Path $PSScriptRoot '..\src\XrStereo\ControlGuide.png'), [Drawing.Imaging.ImageFormat]::Png)
    if ($Preview) {
        # Show the empty bar and the two grip states without blank portrait cutouts.
        $sheet = [Drawing.Bitmap]::new(1280,1376)
        $draw = [Drawing.Graphics]::FromImage($sheet)
        try {
            $draw.DrawImageUnscaled($bitmap,0,0)
            $draw.DrawImage($bitmap,[Drawing.Rectangle]::new(0,1296,1280,80),0,1552,1280,80,'Pixel')
            $sheet.Save($Preview,[Drawing.Imaging.ImageFormat]::Png)
        } finally { $draw.Dispose(); $sheet.Dispose() }
    }
} finally { $g.Dispose(); $bitmap.Dispose() }
