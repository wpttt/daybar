param([string]$In, [string]$Out, [int]$X = 0, [int]$Y = 0, [int]$W = 0, [int]$H = 0, [double]$Zoom = 2)
Add-Type -AssemblyName System.Drawing
$bmp = [System.Drawing.Bitmap]::FromFile($In)
if ($W -le 0) { $W = $bmp.Width - $X }
if ($H -le 0) { $H = $bmp.Height - $Y }
$crop = $bmp.Clone((New-Object System.Drawing.Rectangle $X, $Y, $W, $H), $bmp.PixelFormat)
$big = New-Object System.Drawing.Bitmap ([int]($W * $Zoom)), ([int]($H * $Zoom))
$g = [System.Drawing.Graphics]::FromImage($big)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$g.DrawImage($crop, 0, 0, $big.Width, $big.Height)
$g.Dispose()
$big.Save($Out)
$big.Dispose(); $crop.Dispose(); $bmp.Dispose()
Write-Output "$Out ${W}x${H} x$Zoom"
