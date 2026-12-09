Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class W {
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public struct POINT { public int X, Y; }
  public struct RECT { public int Left, Top, Right, Bottom; }
}
"@ -ErrorAction SilentlyContinue
$x = $args[0]; $y = $args[1]
$p = New-Object W+POINT
$p.X = [int]$x; $p.Y = [int]$y
$h = [W]::WindowFromPoint($p)
$sb = New-Object System.Text.StringBuilder 256
[W]::GetClassName($h, $sb, 256) | Out-Null
$pid2 = 0
[W]::GetWindowThreadProcessId($h, [ref]$pid2) | Out-Null
$proc = (Get-Process -Id $pid2 -ErrorAction SilentlyContinue).ProcessName
Write-Output "hwnd=$h class=$($sb.ToString()) pid=$pid2 proc=$proc"
# 找顶层窗口
$top = [W]::GetAncestor($h, 2)
$sb2 = New-Object System.Text.StringBuilder 256
[W]::GetClassName($top, $sb2, 256) | Out-Null
$r = New-Object W+RECT
[W]::GetWindowRect($top, [ref]$r) | Out-Null
Write-Output "top=$top class=$($sb2.ToString()) rect=$($r.Left),$($r.Top),$($r.Right),$($r.Bottom)"