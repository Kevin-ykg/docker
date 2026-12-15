# 在各个 DPI 独立绘制分层镜像与镜头，图标内的 PNG 共用同一套矢量坐标。
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$dir=Join-Path $PSScriptRoot '..\src\Desktop\Assets'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$sizes=16,24,32,48,64,128,256
$visual=New-Object Windows.Media.DrawingVisual
$ctx=$visual.RenderOpen()
$ctx.DrawRoundedRectangle([Windows.Media.Brush]'#0D2035',$null,[Windows.Rect]::new(1,1,62,62),14,14)
$ctx.DrawGeometry([Windows.Media.Brush]'#438CED',$null,[Windows.Media.Geometry]::Parse('M7 38 L32 50 57 38 57 46 32 58 7 46Z'))
$ctx.DrawGeometry([Windows.Media.Brush]'#36BEBF',$null,[Windows.Media.Geometry]::Parse('M7 26 L32 38 57 26 57 34 32 46 7 34Z'))
$ctx.DrawGeometry([Windows.Media.Brush]'#5BF4CF',$null,[Windows.Media.Geometry]::Parse('M7 21 L32 7 57 21 32 34Z'))
$ctx.DrawEllipse([Windows.Media.Brush]'#0C293E',$null,[Windows.Point]::new(32,21),10,8)
$ctx.DrawEllipse([Windows.Media.Brush]'#E9FCFF',$null,[Windows.Point]::new(32,21),4,4)
$ctx.Close()
$file=[IO.File]::Create((Join-Path $dir 'VisionDeployLab.ico'))
$writer=[IO.BinaryWriter]::new($file)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    foreach($n in $sizes) {
        $target=[Windows.Media.Imaging.RenderTargetBitmap]::new($n,$n,1.5*$n,1.5*$n,[Windows.Media.PixelFormats]::Pbgra32)
        $target.Render($visual)
        $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($target))
        $data=[IO.MemoryStream]::new()
        $encoder.Save($data)
        $writer.Write([byte]($n%256))
        $writer.Write([byte]($n%256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$data.Length)
        $writer.Write([uint32]$offset)
        $next=$file.Position
        $file.Position=$offset
        $writer.Write($data.ToArray())
        $offset+=$data.Length
        $file.Position=$next
        if ($n -eq 256) { [IO.File]::WriteAllBytes((Join-Path $dir 'VisionDeployLab.png'),$data.ToArray()) }
        $data.Dispose()
    }
} finally { $writer.Dispose() }
