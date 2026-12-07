# Generates AppIcon-256.png, AppIcon.ico (16, 20, 24, 32, 40, 48, 64, 128, 256),
# logo-light.png (64x64) and logo-dark.png (64x64) for LLMFit for Windows.
# Uses built-in .NET System.Drawing only (no downloads or external packages).

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$IconDir   = Join-Path (Split-Path -Parent $ScriptDir) 'assets\icon'

if (-not (Test-Path -LiteralPath $IconDir)) {
    New-Item -ItemType Directory -Path $IconDir -Force | Out-Null
}

function New-Color {
    param(
        [int]$A,
        [int]$R,
        [int]$G,
        [int]$B
    )
    return [System.Drawing.Color]::FromArgb($A, $R, $G, $B)
}

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = [Math]::Min($Radius, [Math]::Min($Width / 2.0, $Height / 2.0))
    $d = [float]($r * 2.0)

    if ($d -le 0.01) {
        $path.AddRectangle([System.Drawing.RectangleF]::new($X, $Y, $Width, $Height))
        return $path
    }

    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Configure-Graphics {
    param([System.Drawing.Graphics]$Graphics)
    $Graphics.SmoothingMode      = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $Graphics.PixelOffsetMode    = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $Graphics.InterpolationMode  = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $Graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $Graphics.CompositingMode    = [System.Drawing.Drawing2D.CompositingMode]::SourceOver
}

function Draw-AppIconHighRes {
    param([int]$CanvasSize)

    $bmp = New-Object System.Drawing.Bitmap($CanvasSize, $CanvasSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    Configure-Graphics $g
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]($CanvasSize / 256.0)

    # Outer Windows 11 rounded-square tile
    $tileX = [float](12.0 * $s)
    $tileY = [float](12.0 * $s)
    $tileW = [float](232.0 * $s)
    $tileH = [float](232.0 * $s)
    $tileR = [float](52.0 * $s)

    $tilePath = New-RoundedRectPath -X $tileX -Y $tileY -Width $tileW -Height $tileH -Radius $tileR
    $tileBgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new([float](128.0 * $s), [float]($tileY - 2.0 * $s)),
        [System.Drawing.PointF]::new([float](128.0 * $s), [float]($tileY + $tileH + 2.0 * $s)),
        (New-Color 255 45 54 70),
        (New-Color 255 20 25 34)
    )
    $tileBgBrush.WrapMode = [System.Drawing.Drawing2D.WrapMode]::TileFlipXY
    $tileBlend = New-Object System.Drawing.Drawing2D.ColorBlend(3)
    $tileBlend.Positions = [float[]]@(0.0, 0.48, 1.0)
    $tileBlend.Colors    = [System.Drawing.Color[]]@(
        (New-Color 255 45 54 70),
        (New-Color 255 29 36 48),
        (New-Color 255 20 25 34)
    )
    $tileBgBrush.InterpolationColors = $tileBlend
    $g.FillPath($tileBgBrush, $tilePath)
    $tileBgBrush.Dispose()

    # Tile specular neutral border
    $borderInset = [float](1.25 * $s)
    $borderPath = New-RoundedRectPath `
        -X ([float]($tileX + $borderInset)) `
        -Y ([float]($tileY + $borderInset)) `
        -Width ([float]($tileW - 2.0 * $borderInset)) `
        -Height ([float]($tileH - 2.0 * $borderInset)) `
        -Radius ([float]($tileR - $borderInset))
    $borderBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new([float](128.0 * $s), $tileY),
        [System.Drawing.PointF]::new([float](128.0 * $s), [float]($tileY + $tileH)),
        (New-Color 255 77 91 114),
        (New-Color 255 39 48 63)
    )
    $borderPen = New-Object System.Drawing.Pen($borderBrush, [float](2.5 * $s))
    $g.DrawPath($borderPen, $borderPath)
    $borderPen.Dispose()
    $borderBrush.Dispose()
    $borderPath.Dispose()
    $tilePath.Dispose()

    # Capacity gauge geometry
    $cx = [float](128.0 * $s)
    $cy = [float](134.0 * $s)
    $r  = [float](68.0 * $s)
    $sw = [float](22.0 * $s)
    $arcRect = [System.Drawing.RectangleF]::new([float]($cx - $r), [float]($cy - $r), [float](2.0 * $r), [float](2.0 * $r))

    # Neutral track arc (260 degree sweep, 140 deg to 40 deg)
    $trackPen = New-Object System.Drawing.Pen((New-Color 255 51 62 80), $sw)
    $trackPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $trackPen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($trackPen, $arcRect, 140.0, 260.0)
    $trackPen.Dispose()

    # Active fit level arc (205 degree sweep, ~79% fit)
    # Span gradient strictly beyond the full stroke bounds so GDI+ never tiles inside the arc.
    $arcBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new([float](40.0 * $s), [float](204.0 * $s)),
        [System.Drawing.PointF]::new([float](216.0 * $s), [float](56.0 * $s)),
        (New-Color 255 0 104 186),
        (New-Color 255 76 194 255)
    )
    $arcBrush.WrapMode = [System.Drawing.Drawing2D.WrapMode]::TileFlipXY
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend(3)
    $blend.Positions = [float[]]@(0.0, 0.5, 1.0)
    $blend.Colors    = [System.Drawing.Color[]]@(
        (New-Color 255 0 104 186),
        (New-Color 255 14 136 229),
        (New-Color 255 76 194 255)
    )
    $arcBrush.InterpolationColors = $blend

    $activePen = New-Object System.Drawing.Pen($arcBrush, $sw)
    $activePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $activePen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($activePen, $arcRect, 140.0, 205.0)
    $activePen.Dispose()
    $arcBrush.Dispose()

    # Calibrated indicator point at active arc tip (345 deg)
    $tipX = [float](193.68 * $s)
    $tipY = [float](116.40 * $s)
    $tipR = [float](4.8 * $s)
    $tipBrush = New-Object System.Drawing.SolidBrush((New-Color 255 248 250 252))
    $g.FillEllipse($tipBrush, [float]($tipX - $tipR), [float]($tipY - $tipR), [float](2.0 * $tipR), [float](2.0 * $tipR))
    $tipBrush.Dispose()

    # Soft layered drop shadow for center fitted block
    $coreX = [float](101.0 * $s)
    $coreY = [float](107.0 * $s)
    $coreW = [float](54.0 * $s)
    $coreH = [float](54.0 * $s)
    $coreR = [float](14.0 * $s)

    for ($i = 5; $i -ge 1; $i--) {
        $spread = [float]($i * 1.4 * $s)
        $offsetY = [float]((3.5 + $i * 0.7) * $s)
        $alpha = [int]([Math]::Round(24.0 / $i))
        $shPath = New-RoundedRectPath `
            -X ([float]($coreX - $spread * 0.5)) `
            -Y ([float]($coreY + $offsetY - $spread * 0.5)) `
            -Width ([float]($coreW + $spread)) `
            -Height ([float]($coreH + $spread)) `
            -Radius ([float]($coreR + $spread * 0.4))
        $shBrush = New-Object System.Drawing.SolidBrush((New-Color $alpha 7 10 15))
        $g.FillPath($shBrush, $shPath)
        $shBrush.Dispose()
        $shPath.Dispose()
    }

    # Centered fitted core block
    $corePath = New-RoundedRectPath -X $coreX -Y $coreY -Width $coreW -Height $coreH -Radius $coreR
    $coreBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new([float](128.0 * $s), $coreY),
        [System.Drawing.PointF]::new([float](128.0 * $s), [float]($coreY + $coreH)),
        (New-Color 255 248 250 252),
        (New-Color 255 207 217 230)
    )
    $g.FillPath($coreBrush, $corePath)
    $coreBrush.Dispose()
    $corePath.Dispose()

    # Crisp inner edge highlight on core block
    $innerInset = [float](1.0 * $s)
    $coreRimPath = New-RoundedRectPath `
        -X ([float]($coreX + $innerInset)) `
        -Y ([float]($coreY + $innerInset)) `
        -Width ([float]($coreW - 2.0 * $innerInset)) `
        -Height ([float]($coreH - 2.0 * $innerInset)) `
        -Radius ([float]($coreR - $innerInset))
    $coreRimPen = New-Object System.Drawing.Pen((New-Color 128 255 255 255), [float](1.5 * $s))
    $g.DrawPath($coreRimPen, $coreRimPath)
    $coreRimPen.Dispose()
    $coreRimPath.Dispose()

    $g.Dispose()
    return $bmp
}

function Resize-Bitmap {
    param(
        [System.Drawing.Bitmap]$Source,
        [int]$TargetSize
    )
    $dst = New-Object System.Drawing.Bitmap($TargetSize, $TargetSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    Configure-Graphics $g
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($Source, 0, 0, $TargetSize, $TargetSize)
    $g.Dispose()
    return $dst
}

function Draw-AppIconSmall {
    param([int]$Size)

    # Hand-tuned geometry for small Windows taskbar sizes (16, 20, 24, 32)
    # Supersampled 4x with pixel-snapped proportions for crisp readability on light and dark taskbars.
    $scale = 4
    $w = $Size * $scale
    $bmp = New-Object System.Drawing.Bitmap($w, $w, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    Configure-Graphics $g
    $g.Clear([System.Drawing.Color]::Transparent)

    switch ($Size) {
        16 {
            $margin = 0.75; $radius = 3.4; $borderW = 1.0
            $cx = 8.0; $cy = 8.35; $r = 4.35; $sw = 2.05
            $coreSize = 3.8; $coreR = 1.1; $drawTip = $false
        }
        20 {
            $margin = 1.0; $radius = 4.2; $borderW = 1.0
            $cx = 10.0; $cy = 10.45; $r = 5.45; $sw = 2.45
            $coreSize = 4.8; $coreR = 1.3; $drawTip = $false
        }
        24 {
            $margin = 1.0; $radius = 5.0; $borderW = 1.0
            $cx = 12.0; $cy = 12.55; $r = 6.6; $sw = 2.75
            $coreSize = 5.6; $coreR = 1.5; $drawTip = $false
        }
        32 {
            $margin = 1.5; $radius = 6.6; $borderW = 1.0
            $cx = 16.0; $cy = 16.75; $r = 8.65; $sw = 3.25
            $coreSize = 7.2; $coreR = 1.9; $drawTip = $false
        }
        default {
            throw "Unexpected small icon size: $Size"
        }
    }

    $tileX = [float]($margin * $scale)
    $tileY = [float]($margin * $scale)
    $tileW = [float](($Size - 2.0 * $margin) * $scale)
    $tileH = $tileW
    $tileR = [float]($radius * $scale)

    $tilePath = New-RoundedRectPath -X $tileX -Y $tileY -Width $tileW -Height $tileH -Radius $tileR
    $tileBg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new([float]($w * 0.5), $tileY),
        [System.Drawing.PointF]::new([float]($w * 0.5), [float]($tileY + $tileH)),
        (New-Color 255 37 45 58),
        (New-Color 255 20 25 34)
    )
    $g.FillPath($tileBg, $tilePath)
    $tileBg.Dispose()

    # Crisp rim so the tile separates cleanly from both dark and light taskbars
    $inset = [float](0.5 * $borderW * $scale)
    $rimPath = New-RoundedRectPath `
        -X ([float]($tileX + $inset)) `
        -Y ([float]($tileY + $inset)) `
        -Width ([float]($tileW - 2.0 * $inset)) `
        -Height ([float]($tileH - 2.0 * $inset)) `
        -Radius ([float]($tileR - $inset))
    $rimBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new([float]($w * 0.5), $tileY),
        [System.Drawing.PointF]::new([float]($w * 0.5), [float]($tileY + $tileH)),
        (New-Color 255 82 96 120),
        (New-Color 255 44 54 70)
    )
    $rimPen = New-Object System.Drawing.Pen($rimBrush, [float]($borderW * $scale))
    $g.DrawPath($rimPen, $rimPath)
    $rimPen.Dispose()
    $rimBrush.Dispose()
    $rimPath.Dispose()
    $tilePath.Dispose()

    # Capacity gauge arc
    $scx = [float]($cx * $scale)
    $scy = [float]($cy * $scale)
    $sr  = [float]($r * $scale)
    $ssw = [float]($sw * $scale)
    $arcRect = [System.Drawing.RectangleF]::new([float]($scx - $sr), [float]($scy - $sr), [float](2.0 * $sr), [float](2.0 * $sr))

    $trackPen = New-Object System.Drawing.Pen((New-Color 255 58 70 90), $ssw)
    $trackPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $trackPen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($trackPen, $arcRect, 140.0, 260.0)
    $trackPen.Dispose()

    $gradSpan = [float]($sr + $ssw)
    $arcBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new([float]($scx - $gradSpan), [float]($scy + $gradSpan)),
        [System.Drawing.PointF]::new([float]($scx + $gradSpan), [float]($scy - $gradSpan)),
        (New-Color 255 0 112 200),
        (New-Color 255 86 200 255)
    )
    $arcBrush.WrapMode = [System.Drawing.Drawing2D.WrapMode]::TileFlipXY
    $activePen = New-Object System.Drawing.Pen($arcBrush, $ssw)
    $activePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $activePen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($activePen, $arcRect, 140.0, 205.0)
    $activePen.Dispose()
    $arcBrush.Dispose()

    # Crisp centered core block
    $cs = [float]($coreSize * $scale)
    $cr = [float]($coreR * $scale)
    $corePath = New-RoundedRectPath `
        -X ([float]($scx - $cs * 0.5)) `
        -Y ([float]($scy - $cs * 0.5)) `
        -Width $cs `
        -Height $cs `
        -Radius $cr
    $coreBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new($scx, [float]($scy - $cs * 0.5)),
        [System.Drawing.PointF]::new($scx, [float]($scy + $cs * 0.5)),
        (New-Color 255 250 252 255),
        (New-Color 255 218 228 240)
    )
    $g.FillPath($coreBrush, $corePath)
    $coreBrush.Dispose()
    $corePath.Dispose()

    $g.Dispose()

    $finalBmp = Resize-Bitmap -Source $bmp -TargetSize $Size
    $bmp.Dispose()
    return $finalBmp
}

function Draw-HeaderLogo {
    param(
        [ValidateSet('light', 'dark')]
        [string]$Theme,
        [int]$Size = 64
    )

    # Render at 4x supersampling on transparent background
    $w = $Size * 4
    $bmp = New-Object System.Drawing.Bitmap($w, $w, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    Configure-Graphics $g
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]($w / 64.0)

    if ($Theme -eq 'light') {
        # For light side-menu header (e.g. Windows 11 light Mica)
        $trackColor    = New-Color 255 182 194 209  # #B6C2D1
        $arcStart      = New-Color 255 0 98 178     # #0062B2
        $arcMid        = New-Color 255 0 120 212    # #0078D4
        $arcEnd        = New-Color 255 34 152 238   # #2298EE
        $tipColor      = New-Color 255 255 255 255  # #FFFFFF
        $coreTop       = New-Color 255 30 41 59     # #1E293B
        $coreBottom    = New-Color 255 51 65 85     # #334155
        $coreRimColor  = New-Color 56 255 255 255
    } else {
        # For dark side-menu header (e.g. Windows 11 dark Mica)
        $trackColor    = New-Color 255 58 70 89     # #3A4659
        $arcStart      = New-Color 255 12 128 218   # #0C80DA
        $arcMid        = New-Color 255 36 160 242   # #24A0F2
        $arcEnd        = New-Color 255 90 204 255   # #5ACCFF
        $tipColor      = New-Color 255 248 250 252  # #F8FAFC
        $coreTop       = New-Color 255 248 250 252  # #F8FAFC
        $coreBottom    = New-Color 255 203 213 225  # #CBD5E1
        $coreRimColor  = New-Color 120 255 255 255
    }

    $cx = [float](32.0 * $s)
    $cy = [float](34.0 * $s)
    $r  = [float](22.5 * $s)
    $sw = [float](7.4 * $s)
    $arcRect = [System.Drawing.RectangleF]::new([float]($cx - $r), [float]($cy - $r), [float](2.0 * $r), [float](2.0 * $r))

    # Track arc
    $trackPen = New-Object System.Drawing.Pen($trackColor, $sw)
    $trackPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $trackPen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($trackPen, $arcRect, 140.0, 260.0)
    $trackPen.Dispose()

    # Active arc (span gradient beyond full stroke bounds so GDI+ never tiles inside the arc)
    $logoSpan = [float]($r + $sw)
    $arcBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new([float]($cx - $logoSpan), [float]($cy + $logoSpan)),
        [System.Drawing.PointF]::new([float]($cx + $logoSpan), [float]($cy - $logoSpan)),
        $arcStart,
        $arcEnd
    )
    $arcBrush.WrapMode = [System.Drawing.Drawing2D.WrapMode]::TileFlipXY
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend(3)
    $blend.Positions = [float[]]@(0.0, 0.5, 1.0)
    $blend.Colors    = [System.Drawing.Color[]]@($arcStart, $arcMid, $arcEnd)
    $arcBrush.InterpolationColors = $blend

    $activePen = New-Object System.Drawing.Pen($arcBrush, $sw)
    $activePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $activePen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($activePen, $arcRect, 140.0, 205.0)
    $activePen.Dispose()
    $arcBrush.Dispose()

    # Calibrated tip indicator dot at 345 deg
    $rad = -15.0 * [Math]::PI / 180.0
    $tipX = [float]($cx + $r * [Math]::Cos($rad))
    $tipY = [float]($cy + $r * [Math]::Sin($rad))
    $tipR = [float](1.65 * $s)
    $tipBrush = New-Object System.Drawing.SolidBrush($tipColor)
    $g.FillEllipse($tipBrush, [float]($tipX - $tipR), [float]($tipY - $tipR), [float](2.0 * $tipR), [float](2.0 * $tipR))
    $tipBrush.Dispose()

    # Centered fitted core block
    $cs = [float](18.0 * $s)
    $cr = [float](4.6 * $s)
    $coreX = [float]($cx - $cs * 0.5)
    $coreY = [float]($cy - $cs * 0.5)

    $corePath = New-RoundedRectPath -X $coreX -Y $coreY -Width $cs -Height $cs -Radius $cr
    $coreBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new($cx, $coreY),
        [System.Drawing.PointF]::new($cx, [float]($coreY + $cs)),
        $coreTop,
        $coreBottom
    )
    $g.FillPath($coreBrush, $corePath)
    $coreBrush.Dispose()
    $corePath.Dispose()

    $rimInset = [float](0.4 * $s)
    $rimPath = New-RoundedRectPath `
        -X ([float]($coreX + $rimInset)) `
        -Y ([float]($coreY + $rimInset)) `
        -Width ([float]($cs - 2.0 * $rimInset)) `
        -Height ([float]($cs - 2.0 * $rimInset)) `
        -Radius ([float]($cr - $rimInset))
    $rimPen = New-Object System.Drawing.Pen($coreRimColor, [float](0.6 * $s))
    $g.DrawPath($rimPen, $rimPath)
    $rimPen.Dispose()
    $rimPath.Dispose()

    $g.Dispose()

    $finalBmp = Resize-Bitmap -Source $bmp -TargetSize $Size
    $bmp.Dispose()
    return $finalBmp
}

function Convert-BitmapToPngBytes {
    param([System.Drawing.Bitmap]$Bitmap)
    $ms = New-Object System.IO.MemoryStream
    $Bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    $ms.Dispose()
    return ,$bytes
}

function Convert-BitmapToIcoDibBytes {
    param([System.Drawing.Bitmap]$Bitmap)

    $w = $Bitmap.Width
    $h = $Bitmap.Height

    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $bmpData = $Bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $srcBytes = New-Object byte[] ($bmpData.Stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($bmpData.Scan0, $srcBytes, 0, $srcBytes.Length)
    $Bitmap.UnlockBits($bmpData)

    $xorSize = $w * $h * 4
    $andStride = [int]([Math]::Ceiling($w / 32.0) * 4)
    $andSize = $andStride * $h

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)

    # BITMAPINFOHEADER (40 bytes)
    $bw.Write([uint32]40)                 # biSize
    $bw.Write([int32]$w)                  # biWidth
    $bw.Write([int32]($h * 2))            # biHeight (XOR + AND)
    $bw.Write([uint16]1)                  # biPlanes
    $bw.Write([uint16]32)                 # biBitCount
    $bw.Write([uint32]0)                  # biCompression (BI_RGB)
    $bw.Write([uint32]($xorSize + $andSize))
    $bw.Write([int32]0)                   # biXPelsPerMeter
    $bw.Write([int32]0)                   # biYPelsPerMeter
    $bw.Write([uint32]0)                  # biClrUsed
    $bw.Write([uint32]0)                  # biClrImportant

    # XOR mask: bottom-up 32bpp BGRA
    $andMask = New-Object byte[] $andSize
    for ($y = $h - 1; $y -ge 0; $y--) {
        $srcRowOffset = $y * $bmpData.Stride
        $andRowOffset = ($h - 1 - $y) * $andStride
        for ($x = 0; $x -lt $w; $x++) {
            $idx = $srcRowOffset + $x * 4
            $b = $srcBytes[$idx]
            $g = $srcBytes[$idx + 1]
            $r = $srcBytes[$idx + 2]
            $a = $srcBytes[$idx + 3]

            $bw.Write([byte]$b)
            $bw.Write([byte]$g)
            $bw.Write([byte]$r)
            $bw.Write([byte]$a)

            if ($a -eq 0) {
                $byteIndex = $andRowOffset + [int]([Math]::Floor($x / 8))
                $bitIndex = 7 - ($x % 8)
                $andMask[$byteIndex] = [byte]($andMask[$byteIndex] -bor (1 -shl $bitIndex))
            }
        }
    }

    # AND mask: bottom-up 1bpp, 4-byte padded rows
    $bw.Write($andMask)
    $bw.Flush()

    $result = $ms.ToArray()
    $bw.Dispose()
    $ms.Dispose()
    return ,$result
}

function Write-IcoFile {
    param(
        [string]$OutputPath,
        [System.Collections.Generic.List[object]]$Frames
    )

    $count = $Frames.Count
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)

    # ICONDIR header (6 bytes)
    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]$count)

    # ICONDIRENTRY table (16 bytes per frame)
    $offset = [uint32](6 + 16 * $count)
    foreach ($frame in $Frames) {
        $dimByte = if ($frame.Size -ge 256) { [byte]0 } else { [byte]$frame.Size }
        $bw.Write($dimByte)
        $bw.Write($dimByte)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([uint16]1)
        $bw.Write([uint16]32)
        $bw.Write([uint32]$frame.Bytes.Length)
        $bw.Write([uint32]$offset)
        $offset = [uint32]($offset + $frame.Bytes.Length)
    }

    foreach ($frame in $Frames) {
        [byte[]]$payload = $frame.Bytes
        $bw.Write($payload, 0, $payload.Length)
    }

    $bw.Flush()
    [System.IO.File]::WriteAllBytes($OutputPath, $ms.ToArray())
    $bw.Dispose()
    $ms.Dispose()
}

# 1. Render master 1024x1024 high-res icon for crisp supersampled downscaling
$master1024 = Draw-AppIconHighRes -CanvasSize 1024

# 2. Save AppIcon-256.png
$bmp256 = Resize-Bitmap -Source $master1024 -TargetSize 256
$appIcon256Path = Join-Path $IconDir 'AppIcon-256.png'
$bmp256.Save($appIcon256Path, [System.Drawing.Imaging.ImageFormat]::Png)

# 3. Build multi-size AppIcon.ico (16, 20, 24, 32, 40, 48, 64, 128, 256)
$icoSizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$frames = New-Object 'System.Collections.Generic.List[object]'

foreach ($sz in $icoSizes) {
    if ($sz -le 32) {
        $frameBmp = Draw-AppIconSmall -Size $sz
    } elseif ($sz -eq 256) {
        $frameBmp = $bmp256
    } else {
        $frameBmp = Resize-Bitmap -Source $master1024 -TargetSize $sz
    }

    # Standard Windows ICO convention: uncompressed 32bpp DIB for <= 128, PNG for 256
    if ($sz -eq 256) {
        $payload = Convert-BitmapToPngBytes -Bitmap $frameBmp
    } else {
        $payload = Convert-BitmapToIcoDibBytes -Bitmap $frameBmp
    }

    $frames.Add([PSCustomObject]@{
        Size  = $sz
        Bytes = $payload
    })

    if ($sz -ne 256) {
        $frameBmp.Dispose()
    }
}

$icoPath = Join-Path $IconDir 'AppIcon.ico'
Write-IcoFile -OutputPath $icoPath -Frames $frames

$bmp256.Dispose()
$master1024.Dispose()

# 4. Save logo-light.png and logo-dark.png (64x64 transparent background)
$logoLight = Draw-HeaderLogo -Theme 'light' -Size 64
$logoLightPath = Join-Path $IconDir 'logo-light.png'
$logoLight.Save($logoLightPath, [System.Drawing.Imaging.ImageFormat]::Png)
$logoLight.Dispose()

$logoDark = Draw-HeaderLogo -Theme 'dark' -Size 64
$logoDarkPath = Join-Path $IconDir 'logo-dark.png'
$logoDark.Save($logoDarkPath, [System.Drawing.Imaging.ImageFormat]::Png)
$logoDark.Dispose()

Write-Output "Generated icon assets in $IconDir"
Get-ChildItem -LiteralPath $IconDir | Select-Object Name, Length
