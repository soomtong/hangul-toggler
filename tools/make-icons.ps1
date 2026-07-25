# 애플리케이션/트레이 아이콘(.ico)을 생성한다.
# System.Drawing 이 필요하므로 Windows PowerShell 5.1 로 실행할 것:
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\make-icons.ps1
#
# 한글 리터럴은 인코딩 사고를 피하려고 코드포인트로 적는다. (U+D55C = HAN)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$OutDir = Join-Path $PSScriptRoot '..\src\HangulToggler.App\Assets'
$OutDir = [System.IO.Path]::GetFullPath($OutDir)
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$Glyph = [string][char]0xD55C

function Get-GlyphFamily {
    foreach ($name in @('Malgun Gothic', 'Gulim', 'Batang', 'Segoe UI')) {
        try { return (New-Object System.Drawing.FontFamily($name)) } catch { }
    }
    return [System.Drawing.FontFamily]::GenericSansSerif
}

$Family = Get-GlyphFamily

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap {
    param(
        [int]$Size,
        [string]$TopColor,
        [string]$BottomColor,
        [int]$GlyphAlpha,
        [double]$Inset
    )

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # 배경: 둥근 사각형 + 세로 그라디언트
    $pad = [float]([Math]::Max(0.0, $Size * 0.02))
    $box = [float]($Size - $pad * 2)
    $radius = [float]($Size * 0.22)
    $bg = New-RoundedPath $pad $pad $box $box $radius

    $rect = New-Object System.Drawing.RectangleF(0, 0, $Size, $Size)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.ColorTranslator]::FromHtml($TopColor),
        [System.Drawing.ColorTranslator]::FromHtml($BottomColor),
        [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
    $g.FillPath($brush, $bg)

    # 글자: 벡터 경로로 만들어 안쪽 사각형에 딱 맞게 스케일한다.
    $fmt = [System.Drawing.StringFormat]::GenericTypographic
    $glyphPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glyphPath.AddString(
        $Glyph, $Family, [int][System.Drawing.FontStyle]::Bold, 200.0,
        (New-Object System.Drawing.PointF(0, 0)), $fmt)

    $b = $glyphPath.GetBounds()
    if ($b.Width -gt 0 -and $b.Height -gt 0) {
        $inner = [float]($Size * (1.0 - $Inset * 2))
        $scale = [float]([Math]::Min($inner / $b.Width, $inner / $b.Height))

        $m = New-Object System.Drawing.Drawing2D.Matrix
        $m.Translate(
            [float](($Size - $b.Width * $scale) / 2.0 - $b.X * $scale),
            [float](($Size - $b.Height * $scale) / 2.0 - $b.Y * $scale))
        $m.Scale($scale, $scale, [System.Drawing.Drawing2D.MatrixOrder]::Prepend)
        $glyphPath.Transform($m)

        $ink = New-Object System.Drawing.SolidBrush(
            [System.Drawing.Color]::FromArgb($GlyphAlpha, 255, 255, 255))
        $g.FillPath($ink, $glyphPath)
        $ink.Dispose()
        $m.Dispose()
    }

    $glyphPath.Dispose()
    $brush.Dispose()
    $bg.Dispose()
    $g.Dispose()

    return $bmp
}

# 32bpp BGRA DIB 엔트리(BITMAPINFOHEADER + XOR + AND 마스크)를 만든다.
# System.Drawing.Icon 은 PNG 압축 엔트리를 제대로 못 다루므로 256px 만 PNG 로 둔다.
function Get-DibBytes([System.Drawing.Bitmap]$Img) {
    $w = $Img.Width
    $h = $Img.Height
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $data = $Img.LockBits($rect,
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

    $stride = $data.Stride
    $buf = New-Object byte[] ($stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $buf, 0, $buf.Length)
    $Img.UnlockBits($data)

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    try {
        # BITMAPINFOHEADER — 높이는 XOR+AND 를 합친 값이라 두 배로 적는다.
        $bw.Write([uint32]40)
        $bw.Write([int32]$w)
        $bw.Write([int32]($h * 2))
        $bw.Write([uint16]1)
        $bw.Write([uint16]32)
        $bw.Write([uint32]0)                  # BI_RGB
        $bw.Write([uint32]($w * $h * 4))
        $bw.Write([int32]0)
        $bw.Write([int32]0)
        $bw.Write([uint32]0)
        $bw.Write([uint32]0)

        # XOR 이미지는 아래에서 위로 저장한다.
        for ($y = $h - 1; $y -ge 0; $y--) {
            $bw.Write($buf, $y * $stride, $w * 4)
        }

        # AND 마스크는 32bpp 에서 쓰이지 않으므로 0 으로 채운다. 행은 4바이트 정렬.
        $maskStride = [int]([Math]::Floor(($w + 31) / 32) * 4)
        $bw.Write((New-Object byte[] ($maskStride * $h)), 0, $maskStride * $h)

        $bw.Flush()
        return , $ms.ToArray()
    }
    finally {
        $bw.Dispose()
        $ms.Dispose()
    }
}

function Save-Ico {
    param([string]$Path, [System.Drawing.Bitmap[]]$Images)

    $pngs = @()
    foreach ($img in $Images) {
        if ($img.Width -ge 256) {
            $ms = New-Object System.IO.MemoryStream
            $img.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            $pngs += , $ms.ToArray()
            $ms.Dispose()
        }
        else {
            $pngs += , (Get-DibBytes $img)
        }
    }

    $fs = [System.IO.File]::Create($Path)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        $bw.Write([uint16]0)                 # reserved
        $bw.Write([uint16]1)                 # type = icon
        $bw.Write([uint16]$Images.Count)

        $offset = 6 + 16 * $Images.Count
        for ($i = 0; $i -lt $Images.Count; $i++) {
            $side = $Images[$i].Width
            $bw.Write([byte]($(if ($side -ge 256) { 0 } else { $side })))
            $bw.Write([byte]($(if ($side -ge 256) { 0 } else { $side })))
            $bw.Write([byte]0)               # palette
            $bw.Write([byte]0)               # reserved
            $bw.Write([uint16]1)             # color planes
            $bw.Write([uint16]32)            # bits per pixel
            $bw.Write([uint32]$pngs[$i].Length)
            $bw.Write([uint32]$offset)
            $offset += $pngs[$i].Length
        }

        foreach ($png in $pngs) { $bw.Write($png) }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }

    Write-Host ("  {0}  ({1} sizes)" -f (Split-Path -Leaf $Path), $Images.Count)
}

function Build-IconFile {
    param(
        [string]$FileName,
        [int[]]$Sizes,
        [string]$TopColor,
        [string]$BottomColor,
        [int]$GlyphAlpha,
        [double]$Inset
    )

    $images = @()
    foreach ($s in $Sizes) {
        $images += New-IconBitmap -Size $s -TopColor $TopColor -BottomColor $BottomColor `
            -GlyphAlpha $GlyphAlpha -Inset $Inset
    }

    Save-Ico -Path (Join-Path $OutDir $FileName) -Images $images
    foreach ($img in $images) { $img.Dispose() }
}

Write-Host "Writing icons to $OutDir"

# 앱 아이콘: 여백을 조금 두어 바탕화면/시작 메뉴에서 단정하게 보이도록.
Build-IconFile -FileName 'app.ico' -Sizes @(16, 20, 24, 32, 40, 48, 64, 128, 256) `
    -TopColor '#4F8DF7' -BottomColor '#1B3FA0' -GlyphAlpha 255 -Inset 0.16

# 트레이(활성): 16px 에서 읽혀야 하므로 글자를 최대한 크게.
Build-IconFile -FileName 'tray-active.ico' -Sizes @(16, 20, 24, 32, 40, 48, 64) `
    -TopColor '#4F8DF7' -BottomColor '#1B3FA0' -GlyphAlpha 255 -Inset 0.10

# 트레이(일시정지): 회색조 + 흐린 글자.
Build-IconFile -FileName 'tray-paused.ico' -Sizes @(16, 20, 24, 32, 40, 48, 64) `
    -TopColor '#9AA3AF' -BottomColor '#4B5563' -GlyphAlpha 150 -Inset 0.10

Write-Host 'Done.'
