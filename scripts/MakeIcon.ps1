$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$target = Join-Path $PSScriptRoot "..\src\IronLock.App\Assets"
[void][System.IO.Directory]::CreateDirectory($target)
$visual = New-Object Windows.Media.DrawingVisual
$d = $visual.RenderOpen()
$b = [Windows.Media.LinearGradientBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#8254FF'),[Windows.Media.ColorConverter]::ConvertFromString('#269FFD'),45)
$d.DrawRoundedRectangle($b,$null,[Windows.Rect]::new(5,5,246,246),58,58)
$d.DrawGeometry($null,[Windows.Media.Pen]::new([Windows.Media.Brushes]::White,19),[Windows.Media.Geometry]::Parse('M85,112 L85,89 A43,43 0 0 1 171,89 L171,112'))
$d.DrawRoundedRectangle([Windows.Media.Brushes]::White,$null,[Windows.Rect]::new(55,100,146,111),23,23)
$d.DrawGeometry($b,$null,[Windows.Media.Geometry]::Parse('M140,110 L96,161 123,161 113,202 160,146 132,146 Z'))
$d.Close()
$sizes = 16,24,32,48,64,128,256
$stream = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($stream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Count)
$offset = 6 + 16*$sizes.Count
$images = @()
foreach ($size in $sizes) {
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96*$size/256,96*$size/256,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $mem = [System.IO.MemoryStream]::new()
    $png.Save($mem)
    $writer.Write([byte]($size%256))
    $writer.Write([byte]($size%256))
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$mem.Length)
    $writer.Write([uint32]$offset)
    $images += ,$mem.ToArray()
    $offset += $mem.Length
    $mem.Dispose()
}
foreach ($data in $images) { $writer.Write([byte[]]$data) }
[System.IO.File]::WriteAllBytes((Join-Path $target "ironlock.ico"),$stream.ToArray())
$writer.Dispose()
$stream.Dispose()
