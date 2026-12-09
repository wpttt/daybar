param([int]$x = 1543, [int]$y = 536)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
for ($i = 0; $i -lt 12; $i++) {
  [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(($x - 1), ($y - 1))
  Start-Sleep -Milliseconds 25
  [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point($x, $y)
  Start-Sleep -Milliseconds 25
}
Write-Output "moved to $x,$y"