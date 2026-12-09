param([string]$match = "DayBar", [switch]$off)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Top {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr ins, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  public static System.Collections.Generic.List<IntPtr> All() {
    var r = new System.Collections.Generic.List<IntPtr>();
    EnumWindows((h, l) => { r.Add(h); return true; }, IntPtr.Zero);
    return r;
  }
  public static string Title(IntPtr h) {
    var sb = new System.Text.StringBuilder(256);
    GetWindowText(h, sb, 256);
    return sb.ToString();
  }
}
"@
$SWP = 0x0001 -bor 0x0002 -bor 0x0010   # NOSIZE | NOMOVE | NOACTIVATE
$target = if ($off) { [IntPtr]::new(-2) } else { [IntPtr]::new(-1) }  # NOTOPMOST | TOPMOST
foreach ($h in [Top]::All()) {
  $t = [Top]::Title($h)
  if ($t -like "*$match*") {
    [Top]::SetWindowPos($h, $target, 0, 0, 0, 0, $SWP) | Out-Null
    Write-Output "$(if($off){'unpin'}else{'pin'}): $t"
  }
}