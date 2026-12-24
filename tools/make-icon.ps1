# Desenha o icone do MonitorHub (monitor ultrawide com um sol) e grava o arquivo .ico.
# Uso: powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
param([string]$Preview = '')

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$target = Join-Path $PSScriptRoot '..\src\MonitorHub.App\Assets\MonitorHub.ico'

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [single][Math]::Max(0.1, 2 * $r)
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Fill-Rounded($g, $brush, [single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $path = New-RoundedPath $x $y $w $h $r
    $g.FillPath($brush, $path)
    $path.Dispose()
}

function New-IconBitmap([int]$s) {
    $bitmap = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'

    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $screen = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 16, 34, 74))
    $sun = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 201, 61))
    $area = New-Object System.Drawing.RectangleF(0, 0, $s, $s)
    $blue = New-Object System.Drawing.Drawing2D.LinearGradientBrush($area,
        [System.Drawing.Color]::FromArgb(255, 76, 157, 255), [System.Drawing.Color]::FromArgb(255, 30, 79, 191), 60.0)

    Fill-Rounded $g $blue 0 0 $s $s ($s * 0.22)

    if ($s -le 24) {
        # Tamanhos pequenos: formas maiores, alinhadas aos pixels.
        $left = [Math]::Round($s * 0.07)
        $top = [Math]::Round($s * 0.19)
        $width = $s - 2 * $left
        $height = [Math]::Round($s * 0.52)
        $border = [Math]::Max(1, [Math]::Round($s / 16))
        Fill-Rounded $g $white $left $top $width $height ($s * 0.08)
        $g.FillRectangle($screen, [single]($left + $border), [single]($top + $border),
            [single]($width - 2 * $border), [single]($height - 2 * $border))
        $dot = $s * 0.32
        $g.FillEllipse($sun, [single](($s - $dot) / 2), [single]($top + ($height - $dot) / 2), [single]$dot, [single]$dot)
        $base = [Math]::Round($s * 0.44)
        $g.FillRectangle($white, [single](($s - $base) / 2), [single]($top + $height + $border),
            [single]$base, [single]$border)
    }
    else {
        Fill-Rounded $g $white ($s * 0.09) ($s * 0.22) ($s * 0.82) ($s * 0.47) ($s * 0.06)
        Fill-Rounded $g $screen ($s * 0.125) ($s * 0.255) ($s * 0.75) ($s * 0.40) ($s * 0.03)
        # Duas divisorias: as areas 25 / 50 / 25.
        $line = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(150, 120, 180, 255))
        foreach ($x in 0.2975, 0.6850) {
            $g.FillRectangle($line, [single]($s * $x), [single]($s * 0.255), [single]($s * 0.0175), [single]($s * 0.40))
        }
        $line.Dispose()

        $cx = $s * 0.5
        $cy = $s * 0.455
        $core = $s * 0.072
        $g.FillEllipse($sun, [single]($cx - $core), [single]($cy - $core), [single](2 * $core), [single](2 * $core))
        $pen = New-Object System.Drawing.Pen($sun.Color, [single]($s * 0.028))
        $pen.StartCap = 'Round'
        $pen.EndCap = 'Round'
        for ($i = 0; $i -lt 8; $i++) {
            $angle = $i * [Math]::PI / 4
            $g.DrawLine($pen,
                [single]($cx + [Math]::Cos($angle) * $s * 0.108), [single]($cy + [Math]::Sin($angle) * $s * 0.108),
                [single]($cx + [Math]::Cos($angle) * $s * 0.142), [single]($cy + [Math]::Sin($angle) * $s * 0.142))
        }
        $pen.Dispose()

        $g.FillRectangle($white, [single]($s * 0.455), [single]($s * 0.69), [single]($s * 0.09), [single]($s * 0.085))
        Fill-Rounded $g $white ($s * 0.32) ($s * 0.76) ($s * 0.36) ($s * 0.055) ($s * 0.025)
    }

    $white.Dispose(); $screen.Dispose(); $sun.Dispose(); $blue.Dispose(); $g.Dispose()
    return $bitmap
}

# Imagem sem compressao (formato classico dos icones), aceita por qualquer parte do Windows.
function Get-DibBytes($bitmap) {
    $s = $bitmap.Width
    $stream = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter($stream)
    $maskRow = [Math]::Floor(($s + 31) / 32) * 4
    $writer.Write([int]40); $writer.Write([int]$s); $writer.Write([int](2 * $s))
    $writer.Write([int16]1); $writer.Write([int16]32); $writer.Write([int]0)
    $writer.Write([int]($s * $s * 4 + $maskRow * $s))
    1..4 | ForEach-Object { $writer.Write([int]0) }
    for ($y = $s - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $s; $x++) { $writer.Write([int]$bitmap.GetPixel($x, $y).ToArgb()) }
    }
    $writer.Write((New-Object byte[] ($maskRow * $s)))
    $writer.Flush()
    return , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($size in $sizes) {
    $bitmap = New-IconBitmap $size
    if ($size -ge 256) {
        $png = New-Object System.IO.MemoryStream
        $bitmap.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
        $bytes = $png.ToArray()
    }
    else { $bytes = Get-DibBytes $bitmap }
    $bitmap.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = [byte[]]$bytes }
}

New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
$file = New-Object System.IO.MemoryStream
$out = New-Object System.IO.BinaryWriter($file)
$out.Write([int16]0); $out.Write([int16]1); $out.Write([int16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $edge = [byte]($image.Size % 256)
    $out.Write($edge); $out.Write($edge); $out.Write([byte]0); $out.Write([byte]0)
    $out.Write([int16]1); $out.Write([int16]32); $out.Write([int]$image.Bytes.Length); $out.Write([int]$offset)
    $offset += $image.Bytes.Length
}
foreach ($image in $images) { $out.Write($image.Bytes) }
$out.Flush()
[System.IO.File]::WriteAllBytes([System.IO.Path]::GetFullPath($target), $file.ToArray())
Write-Host "Icone gravado: $([System.IO.Path]::GetFullPath($target))"

if ($Preview) {
    # Folha de conferencia: os tamanhos lado a lado, em fundo escuro e claro.
    $sheet = New-Object System.Drawing.Bitmap(620, 600)
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.Clear([System.Drawing.Color]::FromArgb(255, 32, 32, 36))
    $g.FillRectangle([System.Drawing.Brushes]::WhiteSmoke, 0, 300, 620, 300)
    foreach ($row in 0, 300) {
        $x = 16
        foreach ($size in 256, 128, 64, 48, 32, 24, 16) {
            $bitmap = New-IconBitmap $size
            $g.DrawImageUnscaled($bitmap, $x, $row + 22)
            $x += $size + 12
            $bitmap.Dispose()
        }
    }
    $g.Dispose()
    $sheet.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
}
