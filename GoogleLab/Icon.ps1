$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$ico=Join-Path $PSScriptRoot 'FraDrive.ico'
$sizes=16,20,24,32,40,48,64,96,128,256
$icons=foreach($n in $sizes){
 $v=New-Object Windows.Media.DrawingVisual
 $c=$v.RenderOpen()
 $c.PushTransform([Windows.Media.ScaleTransform]::new($n/128,$n/128))
 $grad=[Windows.Media.LinearGradientBrush]::new([Windows.Media.Color]::FromRgb(28,116,245),[Windows.Media.Color]::FromRgb(14,37,108),65)
 $c.DrawRoundedRectangle($grad,$null,[Windows.Rect]::new(6,10,116,108),24,24)
 $c.DrawGeometry([Windows.Media.Brushes]::White,$null,[Windows.Media.Geometry]::Parse('M 26,90 L 43,31 102,31 96,48 58,48 55,57 85,57 80,73 50,73 45,90 Z'))
 $c.DrawRoundedRectangle([Windows.Media.Brushes]::Turquoise,$null,[Windows.Rect]::new(64,84,36,9),4,4)
 $c.Pop();$c.Close()
 $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($n,$n,96,96,[Windows.Media.PixelFormats]::Pbgra32)
 $bitmap.Render($v)
 $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
 $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
 $buf=[IO.MemoryStream]::new();$png.Save($buf)
 [pscustomobject]@{Size=$n;Bytes=$buf.ToArray()};$buf.Dispose()
}
$writer=[IO.BinaryWriter]::new([IO.File]::Create($ico))
try{
 $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$icons.Count)
 $offset=6+16*$icons.Count
 foreach($i in $icons){
  $writer.Write([byte]($i.Size%256));$writer.Write([byte]($i.Size%256));$writer.Write([uint16]0)
  $writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([int]$i.Bytes.Length);$writer.Write([int]$offset)
  $offset+=$i.Bytes.Length
 }
 foreach($i in $icons){$writer.Write([byte[]]$i.Bytes)}
}finally{$writer.Dispose()}
