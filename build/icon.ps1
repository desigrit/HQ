# Encode the six-panel mark as a multiresolution Windows icon.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference="Stop"
function Fill-RoundedRect($surface,$color,$x,$y,$width,$height,$radius) {
    $path=[Drawing.Drawing2D.GraphicsPath]::new()
    $diameter=2*$radius
    $path.AddArc($x,$y,$diameter,$diameter,180,90)
    $path.AddArc($x+$width-$diameter,$y,$diameter,$diameter,270,90)
    $path.AddArc($x+$width-$diameter,$y+$height-$diameter,$diameter,$diameter,0,90)
    $path.AddArc($x,$y+$height-$diameter,$diameter,$diameter,90,90)
    $path.CloseFigure()
    $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($color))
    $surface.FillPath($brush,$path)
    $brush.Dispose(); $path.Dispose()
}
$sizes=@(16,24,32,48,64,128,256)
$icons=@()
foreach ($n in $sizes) {
    $bitmap=[Drawing.Bitmap]::new($n,$n)
    $g=[Drawing.Graphics]::FromImage($bitmap)
    $g.ScaleTransform(($n/256),($n/256))
    $g.SmoothingMode='AntiAlias'
    Fill-RoundedRect $g '#202226' 4 4 248 248 54
    Fill-RoundedRect $g '#FFC93C' 36 50 86 86 17
    Fill-RoundedRect $g '#F3F4F5' 134 50 86 38 12
    Fill-RoundedRect $g '#F3F4F5' 134 100 86 36 12
    Fill-RoundedRect $g '#A5ACBA' 36 148 53 57 13
    Fill-RoundedRect $g '#D3D7DF' 101 148 54 57 13
    Fill-RoundedRect $g '#6CDCC6' 167 148 53 57 13
    $stream=[IO.MemoryStream]::new()
    $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $icons+=,($stream.ToArray())
    $stream.Dispose();$g.Dispose();$bitmap.Dispose()
}
$w=[IO.BinaryWriter]::new([IO.File]::Create([IO.Path]::GetFullPath("src/HQ/HQ.ico")))
$w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]$icons.Count)
$offset=6+16*$icons.Count
for ($i=0;$i -lt $icons.Count;$i++) {
    $w.Write([byte]($sizes[$i]%256));$w.Write([byte]($sizes[$i]%256))
    $w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]32)
    $w.Write([uint32]$icons[$i].Length);$w.Write([uint32]$offset)
    $offset+=$icons[$i].Length
}
foreach ($icon in $icons) { $w.Write([byte[]]$icon) }
$w.Dispose()
