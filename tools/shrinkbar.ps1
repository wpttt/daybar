Add-Type @"
using System;
using System.Runtime.InteropServices;
public class W {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
"@
$h = [IntPtr]4527618
[void][W]::SetWindowPos($h, [IntPtr]::Zero, 1565, 178, 324, 330, 0x0014)
Write-Output 'resized'
