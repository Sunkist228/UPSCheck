param([string]$Destination = (Join-Path $PSScriptRoot 'bin\UPSCheck.ico'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 16,24,32,48,64,128,256
$images = [System.Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) {
    $bmp = [System.Drawing.Bitmap]::new($size,$size)
    $graphics = [System.Drawing.Graphics]::FromImage($bmp)
    $shape = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $blue = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(40,85,217))
    $buffer = [System.IO.MemoryStream]::new()
    try {
        $graphics.SmoothingMode = 'AntiAlias'
        $graphics.ScaleTransform($size / 36.0, $size / 36.0)
        $shape.AddArc(0,0,20,20,180,90)
        $shape.AddArc(16,0,20,20,270,90)
        $shape.AddArc(16,16,20,20,0,90)
        $shape.AddArc(0,16,20,20,90,90)
        $shape.CloseFigure()
        $graphics.FillPath($blue,$shape)
        [System.Drawing.PointF[]]$bolt = @(
            [System.Drawing.PointF]::new(18,6)
            [System.Drawing.PointF]::new(8,21)
            [System.Drawing.PointF]::new(16,21)
            [System.Drawing.PointF]::new(14,31)
            [System.Drawing.PointF]::new(28,15)
            [System.Drawing.PointF]::new(19,15)
            [System.Drawing.PointF]::new(23,6)
        )
        $graphics.FillPolygon([System.Drawing.Brushes]::White,$bolt)
        $bmp.Save($buffer,[System.Drawing.Imaging.ImageFormat]::Png)
        $images.Add($buffer.ToArray())
    } finally {
        $blue.Dispose()
        $shape.Dispose()
        $graphics.Dispose()
        $bmp.Dispose()
        $buffer.Dispose()
    }
}
$writer = [System.IO.BinaryWriter]::new([System.IO.File]::Create($Destination))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Length)
    $offset = 6 + 16 * $sizes.Length
    for ($i=0; $i -lt $images.Count; $i++) {
        $writer.Write([byte]($sizes[$i] % 256))
        $writer.Write([byte]($sizes[$i] % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$images[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($data in $images) { $writer.Write($data) }
} finally { $writer.Dispose() }
