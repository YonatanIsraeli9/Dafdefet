param([Parameter(Mandatory = $true)][string]$Path)
Add-Type -AssemblyName System.Drawing
$bitmap = [Drawing.Bitmap]::new(48, 48)
$canvas = [Drawing.Graphics]::FromImage($bitmap)
$track = [Drawing.Drawing2D.GraphicsPath]::new()
$fill = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(113, 64, 168))
$leaf = [Drawing.Pen]::new([Drawing.Color]::FromArgb(252, 246, 255), 2.8)
$leaf.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
try {
    $canvas.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $canvas.Clear([Drawing.Color]::Transparent)
    foreach ($arc in @(@(2, 2, 180), @(31, 2, 270), @(31, 31, 0), @(2, 31, 90))) {
        $track.AddArc($arc[0], $arc[1], 15, 15, $arc[2], 90)
    }
    $track.CloseFigure()
    $canvas.FillPath($fill, $track)
    $outline = [Drawing.PointF[]]@(
        [Drawing.PointF]::new(24, 15), [Drawing.PointF]::new(19, 12),
        [Drawing.PointF]::new(11, 12), [Drawing.PointF]::new(11, 32),
        [Drawing.PointF]::new(19, 32), [Drawing.PointF]::new(24, 36),
        [Drawing.PointF]::new(29, 32), [Drawing.PointF]::new(37, 32),
        [Drawing.PointF]::new(37, 12), [Drawing.PointF]::new(29, 12),
        [Drawing.PointF]::new(24, 15), [Drawing.PointF]::new(24, 36)
    )
    $canvas.DrawLines($leaf, $outline)
    $output = [IO.File]::Create($Path)
    try {
        $writer = [IO.BinaryWriter]::new($output)
        try {
            # ICO uses a 32-bit bottom-up bitmap followed by a 1-bit transparency mask.
            $width = 48
            $height = 48
            $maskSize = $height * 8
            $size = 40 + 4 * $width * $height + $maskSize
            $writer.Write([uint16]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]1)
            $writer.Write([byte]$width)
            $writer.Write([byte]$height)
            $writer.Write([uint16]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([uint32]$size)
            $writer.Write([uint32]22)
            $writer.Write([uint32]40)
            $writer.Write([int]$width)
            $writer.Write([int]($height * 2))
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([byte[]]::new(24))
            for ($y = $height - 1; $y -ge 0; $y--) {
                for ($x = 0; $x -lt $width; $x++) {
                    $pixel = $bitmap.GetPixel($x, $y)
                    $writer.Write($pixel.B)
                    $writer.Write($pixel.G)
                    $writer.Write($pixel.R)
                    $writer.Write($pixel.A)
                }
            }
            for ($y = $height - 1; $y -ge 0; $y--) {
                $line = [byte[]]::new(8)
                for ($x = 0; $x -lt $width; $x++) {
                    if ($bitmap.GetPixel($x, $y).A -eq 0) {
                        $index = $x -shr 3
                        $line[$index] = $line[$index] -bor (128 -shr ($x -band 7))
                    }
                }
                $writer.Write($line)
            }
        }
        finally { $writer.Dispose() }
    }
    finally { $output.Dispose() }
}
finally {
    $leaf.Dispose()
    $fill.Dispose()
    $track.Dispose()
    $canvas.Dispose()
    $bitmap.Dispose()
}
