param([int]$x, [int]$y, [string]$btn = "left")
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Mouse {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, IntPtr e);
}
"@
[Mouse]::SetCursorPos($x, $y) | Out-Null
Start-Sleep -Milliseconds 200
if ($btn -eq "right") {
  [Mouse]::mouse_event(0x0008, 0, 0, 0, [IntPtr]::Zero)
  Start-Sleep -Milliseconds 60
  [Mouse]::mouse_event(0x0010, 0, 0, 0, [IntPtr]::Zero)
} elseif ($btn -eq "double") {
  for ($i = 0; $i -lt 2; $i++) {
    [Mouse]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 40
    [Mouse]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 80
  }
} else {
  [Mouse]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
  Start-Sleep -Milliseconds 60
  [Mouse]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
}