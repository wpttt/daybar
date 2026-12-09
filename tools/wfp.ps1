Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class W {
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  public struct POINT { public int X; public int Y; }
}
"@
$p = New-Object W+POINT
$p.X = [int]$args[0]; $p.Y = [int]$args[1]
$h = [W]::WindowFromPoint($p)
$sb = New-Object System.Text.StringBuilder 256
[void][W]::GetClassName($h, $sb, 256)
$t = New-Object System.Text.StringBuilder 256
[void][W]::GetWindowText($h, $t, 256)
Write-Output ("hwnd={0} class={1} title={2}" -f $h, $sb.ToString(), $t.ToString())
