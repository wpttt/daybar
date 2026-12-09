param([int]$x = 0, [int]$y = 0)
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class RC {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
}
"@
[RC]::SetCursorPos($x, $y) | Out-Null
Start-Sleep -Milliseconds 150
[RC]::mouse_event(0x0008, 0, 0, 0, [UIntPtr]::Zero)   # right down
Start-Sleep -Milliseconds 60
[RC]::mouse_event(0x0010, 0, 0, 0, [UIntPtr]::Zero)   # right up
"right-clicked $x,$y"