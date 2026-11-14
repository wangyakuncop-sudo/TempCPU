param(
    [string]$OutputPath = "SystemMonitoring\Resources\system-monitor.ico",
    [string]$PreviewPath = ""
)

Add-Type -AssemblyName System.Drawing

function New-RoundedPath {
    param([float]$X, [float]$Y, [float]$Width, [float]$Height, [float]$Radius)
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $diameter = $Radius * 2
    $path.AddArc($X, $Y, $diameter, $diameter, 180, 90)
    $path.AddArc($X + $Width - $diameter, $Y, $diameter, $diameter, 270, 90)
    $path.AddArc($X + $Width - $diameter, $Y + $Height - $diameter, $diameter, $diameter, 0, 90)
    $path.AddArc($X, $Y + $Height - $diameter, $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    return $path
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$images = [System.Collections.Generic.List[byte[]]]::new()

foreach ($size in $sizes) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.Clear([System.Drawing.Color]::Transparent)

    $scale = $size / 256.0
    $outer = New-RoundedPath (10 * $scale) (10 * $scale) (236 * $scale) (236 * $scale) (48 * $scale)
    $graphics.FillPath([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 12, 21, 27)), $outer)
    $graphics.DrawPath([System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(255, 0, 212, 224), [Math]::Max(1, 8 * $scale)), $outer)

    $trackColor = [System.Drawing.Color]::FromArgb(90, 210, 225, 230)
    $colors = @(
        [System.Drawing.ColorTranslator]::FromHtml('#22C55E'),
        [System.Drawing.ColorTranslator]::FromHtml('#F59E0B'),
        [System.Drawing.ColorTranslator]::FromHtml('#EF4444')
    )
    $fills = @(0.46, 0.69, 0.88)
    $ys = @(66, 118, 170)
    for ($index = 0; $index -lt 3; $index++) {
        $track = New-RoundedPath (42 * $scale) ($ys[$index] * $scale) (172 * $scale) (20 * $scale) (10 * $scale)
        $fill = New-RoundedPath (42 * $scale) ($ys[$index] * $scale) ((172 * $fills[$index]) * $scale) (20 * $scale) (10 * $scale)
        $graphics.FillPath([System.Drawing.SolidBrush]::new($trackColor), $track)
        $graphics.FillPath([System.Drawing.SolidBrush]::new($colors[$index]), $fill)
        $track.Dispose()
        $fill.Dispose()
    }

    $outer.Dispose()
    $graphics.Dispose()
    $stream = [System.IO.MemoryStream]::new()
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256 -and -not [string]::IsNullOrWhiteSpace($PreviewPath)) {
        $fullPreviewPath = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $PreviewPath))
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($fullPreviewPath)) | Out-Null
        $bitmap.Save($fullPreviewPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $images.Add($stream.ToArray())
    $stream.Dispose()
    $bitmap.Dispose()
}

$fullOutputPath = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $OutputPath))
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($fullOutputPath)) | Out-Null
$file = [System.IO.File]::Create($fullOutputPath)
$writer = [System.IO.BinaryWriter]::new($file)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$images.Count)

$offset = 6 + (16 * $images.Count)
for ($index = 0; $index -lt $images.Count; $index++) {
    $size = $sizes[$index]
    $writer.Write([byte]($(if ($size -eq 256) { 0 } else { $size })))
    $writer.Write([byte]($(if ($size -eq 256) { 0 } else { $size })))
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$index].Length)
    $writer.Write([uint32]$offset)
    $offset += $images[$index].Length
}

foreach ($image in $images) {
    $writer.Write($image)
}

$writer.Dispose()
$file.Dispose()
Write-Output $fullOutputPath
