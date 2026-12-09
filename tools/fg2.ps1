Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class Fg2 {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
}
"@
$h = [Fg2]::GetForegroundWindow()
$c = New-Object System.Text.StringBuilder 256
[void][Fg2]::GetClassName($h, $c, 256)
$t = New-Object System.Text.StringBuilder 256
[void][Fg2]::GetWindowText($h, $t, 256)
Write-Output ('fg=' + $h + ' class=' + $c.ToString() + ' title=' + $t.ToString() + ' visible=' + [Fg2]::IsWindowVisible($h) + ' iconic=' + [Fg2]::IsIconic($h))
