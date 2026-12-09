param([int]$X=360, [int]$Y=90, [int]$W=1216, [int]$H=819)
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class RW2 {
  public delegate bool Proc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(Proc p, IntPtr l);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  public struct RECT { public int Left, Top, Right, Bottom; }
}
"@
$proc = Get-Process DayBar | Select-Object -First 1
$best = [IntPtr]::Zero
$bestW = 0
$cb = [RW2+Proc]{
  param($h, $l)
  $pid2 = 0
  [void][RW2]::GetWindowThreadProcessId($h, [ref]$pid2)
  if ($pid2 -eq $proc.Id) {
    $r = New-Object RW2+RECT
    [void][RW2]::GetWindowRect($h, [ref]$r)
    $w = $r.Right - $r.Left
    if ($w -gt $script:bestW -and $w -lt 1900) { $script:bestW = $w; $script:best = $h }
  }
  return $true
}
[void][RW2]::EnumWindows($cb, [IntPtr]::Zero)
if ($best -ne [IntPtr]::Zero) {
  [void][RW2]::ShowWindow($best, 9)
  [void][RW2]::SetWindowPos($best, [IntPtr]::Zero, $X, $Y, $W, $H, 0x0040 -bor 0x0004)
  [void][RW2]::SetForegroundWindow($best)
  Write-Output ("restored " + $best + " w=" + $bestW)
} else { Write-Output "not found" }
