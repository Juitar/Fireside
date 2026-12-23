# Render the same Fireside mark as the title bar. A normal build uses the checked-in ICO.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$src = Join-Path $PSScriptRoot '..\src'
$window = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $src 'Main.xaml')))
$mark = $window.FindName('Mark')
$mark.Measure([Windows.Size]::new(36,36))
$mark.Arrange([Windows.Rect]::new(0,0,36,36))
$brush = [Windows.Media.VisualBrush]::new($mark)
$brush.ViewboxUnits = 'Absolute'
$brush.Viewbox = [Windows.Rect]::new(1,1,34,34)
$sizes = 16,20,24,32,40,48,64,128,256
$frames = foreach ($size in $sizes) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $dc = $visual.RenderOpen()
    $dc.DrawRectangle($brush,$null,[Windows.Rect]::new(0,0,$size,$size))
    $dc.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.MemoryStream]::new()
    $png.Save($stream)
    [PSCustomObject]@{ Size=$size; Data=$stream.ToArray() }
    $stream.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $src 'Fireside.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16*$frames.Count
    foreach ($frame in $frames) {
        $writer.Write([byte]($frame.Size%256))
        $writer.Write([byte]($frame.Size%256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$frame.Data.Length)
        $writer.Write([int]$offset)
        $offset += $frame.Data.Length
    }
    foreach ($frame in $frames) { $writer.Write($frame.Data) }
} finally { $writer.Dispose() }
