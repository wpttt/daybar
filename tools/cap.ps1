param([int]$Index = 0, [string]$Out = "docs\mockups\shot.png")
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class Cap {
  public delegate bool Proc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(Proc p, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public struct RECT { public int Left, Top, Right, Bottom; }
}
"@
$proc = Get-Process DayBar -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { Write-Output "no process"; exit 1 }
$found = @()
[Cap]::EnumWindows({
  param($h, $l)
  $pid2 = 0
  [Cap]::GetWindowThreadProcessId($h, [ref]$pid2) | Out-Null
  if ($pid2 -eq $proc.Id -and [Cap]::IsWindowVisible($h)) {
    $r = New-Object Cap+RECT
    [Cap]::GetWindowRect($h, [ref]$r) | Out-Null
    $sb = New-Object System.Text.StringBuilder 256
    [Cap]::GetWindowText($h, $sb, 256) | Out-Null
    $script:found += [pscustomobject]@{ H = $h; T = $sb.ToString(); W = ($r.Right - $r.Left); Ht = ($r.Bottom - $r.Top); L = $r.Left; Tp = $r.Top; R = $r.Right; B = $r.Bottom }
  }
  return $true
}, [IntPtr]::Zero) | Out-Null
$found = $found | Sort-Object -Property @{ Expression = { $_.W * $_.Ht }; Descending = $true }
if ($found.Count -eq 0) { Write-Output "no window"; exit 1 }
$w = $found[[Math]::Min($Index, $found.Count - 1)]
[Cap]::SetWindowPos($w.H, [IntPtr](-1), 0, 0, 0, 0, 0x0013) | Out-Null
Start-Sleep -Milliseconds 320
$bmp = New-Object System.Drawing.Bitmap ($w.R - $w.L), ($w.B - $w.Tp)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($w.L, $w.Tp, 0, 0, $bmp.Size)
$g.Dispose()
$bmp.Save((Join-Path 'F:\GitProject\note' $Out))
$bmp.Dispose()
[Cap]::SetWindowPos($w.H, [IntPtr](-2), 0, 0, 0, 0, 0x0013) | Out-Null
Write-Output ("{0} windows, picked '{1}' {2}x{3} at {4},{5}" -f $found.Count, $w.T, ($w.R - $w.L), ($w.B - $w.Tp), $w.L, $w.Tp)
