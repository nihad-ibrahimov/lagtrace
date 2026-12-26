$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 16,24,32,48,64,128,256
$images = foreach ($n in $sizes) {
    $bmp = [Drawing.Bitmap]::new($n,$n)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform(($n/64),($n/64))
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(1,1,28,28,180,90)
    $path.AddArc(35,1,28,28,270,90)
    $path.AddArc(35,35,28,28,0,90)
    $path.AddArc(1,35,28,28,90,90)
    $path.CloseFigure()
    $brush = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0),[Drawing.Point]::new(54,64),[Drawing.Color]::FromArgb(109,248,205),[Drawing.Color]::FromArgb(29,202,168))
    $g.FillPath($brush,$path)
    $p = [Drawing.Pen]::new([Drawing.Color]::FromArgb(10,31,35),5)
    $p.LineJoin='Round'; $p.StartCap='Round'; $p.EndCap='Round'
    $g.DrawLines($p,[Drawing.Point[]]@('10,34','20,34','27,16','36,49','43,28','47,34','54,34'))
    $ms=[IO.MemoryStream]::new()
    $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
    [pscustomobject]@{n=$n;data=$ms.ToArray()}
    $ms.Dispose(); $g.Dispose(); $bmp.Dispose(); $path.Dispose(); $brush.Dispose(); $p.Dispose()
}
$wr=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'LagTrace.ico')))
try {
    $wr.Write([int16]0); $wr.Write([int16]1); $wr.Write([int16]$sizes.Count)
    $at=6+16*$sizes.Count
    foreach($i in $images){
        $wr.Write([byte]($i.n%256)); $wr.Write([byte]($i.n%256)); $wr.Write([int16]0)
        $wr.Write([int16]1); $wr.Write([int16]32);$wr.Write([int]$i.data.Length);$wr.Write([int]$at)
        $at+=$i.data.Length
    }
    foreach($i in $images){$wr.Write([byte[]]$i.data)}
}finally{$wr.Dispose()}
