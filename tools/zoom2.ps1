param([string]$In="docs\mockups\wb_now.png", [string]$Out="docs\mockups\zoom1.png", [int]$X=340, [int]$Y=320, [int]$W=840, [int]$H=120, [int]$Scale=2)
Add-Type -AssemblyName System.Drawing
$src = [System.Drawing.Bitmap]::FromFile((Resolve-Path $In))
$rect = New-Object System.Drawing.Rectangle $X, $Y, $W, $H
$crop = $src.Clone($rect, $src.PixelFormat)
$bmp = New-Object System.Drawing.Bitmap ($W*$Scale), ($H*$Scale)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$g.DrawImage($crop, 0, 0, $bmp.Width, $bmp.Height)
$g.Dispose()
$bmp.Save((Join-Path (Get-Location) $Out))
$src.Dispose()
Write-Output "saved $Out"
