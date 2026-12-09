param([int]$MinW = 900)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class TOPW {
  public delegate bool Proc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(Proc p, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  public struct RECT { public int Left, Top, Right, Bottom; }
}
"@
$p = Get-Process DayBar | Select-Object -First 1
$cb = [TOPW+Proc]{
  param($h, $l)
  $pid2 = 0
  [void][TOPW]::GetWindowThreadProcessId($h, [ref]$pid2)
  if ($pid2 -eq $p.Id) {
    $r = New-Object TOPW+RECT
    [void][TOPW]::GetWindowRect($h, [ref]$r)
    $w = $r.Right - $r.Left
    if ($w -ge $script:MinW -and $w -lt 1900) {
      [void][TOPW]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040)
      [void][TOPW]::SetForegroundWindow($h)
      Write-Output ("topped " + $h)
    }
  }
  return $true
}
[void][TOPW]::EnumWindows($cb, [IntPtr]::Zero)
