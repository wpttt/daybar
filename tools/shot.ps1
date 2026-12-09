Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Win32 {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public struct RECT { public int Left, Top, Right, Bottom; }
}
"@
$p = Get-Process DayBar -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
$bmp = New-Object System.Drawing.Bitmap 1920, 1080
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen(0, 0, 0, 0, $bmp.Size)
$g.Dispose()
$bmp.Save("F:\GitProject\note\docs\mockups\shot_full.png")
if ($p) {
  $r = New-Object Win32+RECT
  [Win32]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
  $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
  if ($w -gt 100 -and $h -gt 100) {
    $rect = New-Object System.Drawing.Rectangle $r.Left, $r.Top, $w, $h
    $crop = $bmp.Clone($rect, $bmp.PixelFormat)
    $crop.Save("F:\GitProject\note\docs\mockups\shot.png")
    $crop.Dispose()
    Write-Output "$($r.Left),$($r.Top) ${w}x${h}"
  }
}
$bmp.Dispose()