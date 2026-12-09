param([switch]$Bar)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class FG {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
}
"@
$all = @()
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class Enum2 {
  public delegate bool Proc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(Proc p, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
}
"@
$found = @()
[Enum2]::EnumWindows({
  param($h, $l)
  $sb = New-Object System.Text.StringBuilder 256
  [Enum2]::GetWindowText($h, $sb, 256) | Out-Null
  $t = $sb.ToString()
  if ($t -like 'Avalonia*' -and [Enum2]::IsWindowVisible($h)) { $script:found += $h }
  return $true
}, [IntPtr]::Zero) | Out-Null
$target = $found | Sort-Object | Select-Object -First 1
if ($found.Count -ge 2) { $target = if ($Bar) { $found[0] } else { $found[1] } }
if ($target) { [FG]::ShowWindow($target, 9) | Out-Null; [FG]::SetForegroundWindow($target) | Out-Null; "focused $target" }
