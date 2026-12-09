Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class Fg {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(int x, int y);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
}
"@
$fg = [Fg]::GetForegroundWindow()
$sb = New-Object System.Text.StringBuilder 256
[void][Fg]::GetWindowText($fg, $sb, 256)
Write-Output ("fg={0} title={1}" -f $fg, $sb.ToString())
$h = [Fg]::WindowFromPoint(700, 120)
$sb2 = New-Object System.Text.StringBuilder 256
[void][Fg]::GetWindowText($h, $sb2, 256)
Write-Output ("at700,120 hwnd={0} title={1}" -f $h, $sb2.ToString())
