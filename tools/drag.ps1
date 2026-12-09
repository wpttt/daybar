param([int]$x1, [int]$y1, [int]$x2, [int]$y2, [int]$steps = 14)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class MDrag {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, IntPtr e);
}
"@
[MDrag]::SetCursorPos($x1, $y1) | Out-Null
Start-Sleep -Milliseconds 150
[MDrag]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 120
for ($i = 1; $i -le $steps; $i++) {
  $x = [int]($x1 + ($x2 - $x1) * $i / $steps)
  $y = [int]($y1 + ($y2 - $y1) * $i / $steps)
  [MDrag]::SetCursorPos($x, $y) | Out-Null
  Start-Sleep -Milliseconds 30
}
Start-Sleep -Milliseconds 120
[MDrag]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 200
Write-Output "drag $x1,$y1 -> $x2,$y2"