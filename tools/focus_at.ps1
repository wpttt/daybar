param([int]$X, [int]$Y, [string]$Keys = "")
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WP {
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  public struct POINT { public int X, Y; }
}
"@
$p = New-Object WP+POINT
$p.X = $X; $p.Y = $Y
$h = [WP]::WindowFromPoint($p)
$root = [WP]::GetAncestor($h, 2)
[void][WP]::SetWindowPos($root, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002)
[void][WP]::SetForegroundWindow($root)
Start-Sleep -Milliseconds 250
Write-Output ("focused " + $root)
if ($Keys -ne "") {
  [System.Windows.Forms.SendKeys]::SendWait($Keys)
  Write-Output ("keys " + $Keys)
}
