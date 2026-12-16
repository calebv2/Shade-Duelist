# Paints the difficulty board face (512x512, same style and seed as the rules sign).
# Usage: powershell -File Arena/DifficultyBoard.ps1 <out.png>
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$img=[Drawing.Bitmap]::new(1536,1536)
$g=[Drawing.Graphics]::FromImage($img)
$g.SmoothingMode='AntiAlias'
$g.TextRenderingHint='AntiAliasGridFit'
$g.ScaleTransform(3,3)
$rand=[Random]::new(188)
function Get-Pigment([string]$t,[int]$a=255){[Drawing.Color]::FromArgb($a,[Drawing.ColorTranslator]::FromHtml("#"+$t))}
function Add-Stroke($t,$x,$y,$u,$v,$w,$a=255){
    $p=[Drawing.Pen]::new((Get-Pigment $t $a),[float]$w)
    $g.DrawLine($p,[float]$x,[float]$y,[float]$u,[float]$v)
    $p.Dispose()
}
function Add-Chip($t, [float[]]$coords){
    [Drawing.PointF[]]$v=for($i=0;$i -lt $coords.Length;$i+=2){ [Drawing.PointF]::new($coords[$i],$coords[$i+1]) }
    $b=[Drawing.SolidBrush]::new((Get-Pigment $t))
    $g.FillPolygon($b,$v)
    $b.Dispose()
}
$align=[Drawing.StringFormat]::new();$align.Alignment='Center';$align.LineAlignment='Center'
function Write-Tablet($s,$y,$sz,$t,$face='Trebuchet MS'){
    $f=[Drawing.Font]::new($face,$sz,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
    if($g.MeasureString($s,$f).Width -gt 470){throw "Too wide - $s"}
    $ink=[Drawing.SolidBrush]::new((Get-Pigment $t))
    $g.DrawString($s,$f,[Drawing.Brushes]::Black,[Drawing.PointF]::new(256,($y+1.8)),$align)
    $g.DrawString($s,$f,$ink,[Drawing.PointF]::new(256,$y),$align)
    $ink.Dispose();$f.Dispose()
}
function Write-At($s,$x,$y,$sz,$t,$face='Trebuchet MS'){
    $f=[Drawing.Font]::new($face,$sz,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
    $ink=[Drawing.SolidBrush]::new((Get-Pigment $t))
    $g.DrawString($s,$f,[Drawing.Brushes]::Black,[Drawing.PointF]::new($x,($y+1.8)),$align)
    $g.DrawString($s,$f,$ink,[Drawing.PointF]::new($x,$y),$align)
    $ink.Dispose();$f.Dispose()
}
function Add-Divider($y,$c,$d){
    foreach($s in -1,1){
        $x=256+$d*$s
        Add-Chip $c @($x,$y,($x+6*$s),($y-3),($x+11*$s),$y,($x+6*$s),($y+3))
        Add-Chip $c @(($x+10*$s),($y-1.3),($x+10*$s),($y+1.3),(256+208*$s),$y)
    }
}
$grain=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,512,512),(Get-Pigment '342b28'),(Get-Pigment '121215'),[float]90)
$g.FillRectangle($grain,0,0,512,512)
foreach($i in 0..1420){
    $x=$rand.Next(-80,510);$y=$rand.Next(512)
    Add-Stroke @('07070a','948878')[$i%2] $x $y ($x+$rand.Next(96)) ($y+$rand.NextDouble()*1.6-.8) (.4+$rand.NextDouble()*2) ($rand.Next(2,23))
}
foreach($y in 182,244,306,368,430){
    Add-Stroke '0a0808' 0 $y 512 ($y+1) 3.1 243
    Add-Stroke '665143' 0 ($y+2) 512 ($y+3) 1 157
}
foreach($i in 0..29){
    $p=[Drawing.Pen]::new((Get-Pigment '0b0808' (41-$i)),2)
    $g.DrawRectangle($p,$i,$i,(512-$i*2),(512-$i*2))
    $p.Dispose()
}
# Shrouded figure with narrow ember eyes
foreach($s in -1,1){
    $st=$g.Save()
    $g.TranslateTransform(256,0);$g.ScaleTransform($s,1)
    Add-Chip '140d0c' @(0,10,26,24,37,56,50,69,18,63,0,78)
    Add-Chip $(if($s -lt 0){'966852'}else{'634638'}) @(0,10,26,24,37,56,50,69,24,57,19,36,0,27)
    Add-Chip $(if($s -lt 0){'b6815e'}else{'87573d'}) @(0,10,0,27,19,36,26,24)
    Add-Chip '09080a' @(0,27,19,36,24,57,0,78)
    Add-Chip 'ed5934' @(4,49,19,42,14,50,6,52)
    Add-Chip 'ffbd73' @(6,49,15,46,11,49,6,51)
    Add-Chip '684a3a' @(0,77,22,61,18,66)
    $g.Restore($st)
}
Add-Divider 46 '946245' 53
Write-Tablet 'DIFFICULTY' 103 44 'e0c5a0' 'Georgia'
$bone='e1d6c1'
Write-Tablet 'Touch a level before you enter.' 149 27 $bone
$names=@('Novice','Apprentice','Standard','Veteran','Master')
$roman=@('I','II','III','IV','V')
for($i=0;$i -lt 5;$i++){
    $y=213+$i*62
    # Ember-red numeral in a small iron ring, the level name beside it, studs for the level count.
    $ring=[Drawing.Pen]::new((Get-Pigment '866a52'),[float]2.2)
    $g.DrawEllipse($ring,[float]62,[float]($y-22),[float]44,[float]44);$ring.Dispose()
    Write-At $roman[$i] 84 $y 24 'ff8163' 'Georgia'
    Write-At $names[$i] 256 $y 34 $bone
    for($k=0;$k -le $i;$k++){
        $b=[Drawing.SolidBrush]::new((Get-Pigment 'c9a46e'))
        $g.FillEllipse($b,[float](440-$k*13),[float]($y-5),[float]10,[float]10);$b.Dispose()
    }
}
foreach($i in 0..249){
    $x=$rand.Next(512);$y=$rand.Next(512)
    if($i%2 -eq 0){$x=if($i%4 -eq 0){$rand.Next(48)}else{512-$rand.Next(48)}}
    Add-Stroke @('efd9b4','090709','090709')[$i%3] $x $y ($x-$rand.Next(12)) ($y+$rand.Next(25)) (.3+.55*$rand.NextDouble()) ($rand.Next(10,55))
}
foreach($i in 0..2100){
    $x=$rand.Next(512);$y=$rand.Next(512)
    Add-Stroke @('dec19a','0a080a','0a080a','0a080a')[$i%4] $x $y ($x+$rand.Next(3)) ($y+$rand.NextDouble()) (.5+.8*$rand.NextDouble()) ($rand.Next(13,97))
}
$img.Save($args[0],[Drawing.Imaging.ImageFormat]::Png)
$g.Dispose();$grain.Dispose();$img.Dispose()