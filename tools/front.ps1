param([string]$match = "DayBar")
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Front {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool f);
  [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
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
  public static bool Focus(IntPtr h) {
    if (IsIconic(h)) ShowWindow(h, 9); else ShowWindow(h, 5);
    var fg = GetForegroundWindow();
    uint p1; uint p2;
    var t1 = GetWindowThreadProcessId(h, out p1);
    var t2 = GetWindowThreadProcessId(fg, out p2);
    AttachThreadInput(t1, t2, true);
    var ok = SetForegroundWindow(h);
    AttachThreadInput(t1, t2, false);
    return ok;
  }
}
"@
$target = $null
foreach ($h in [Front]::All()) {
  $t = [Front]::Title($h)
  if ($t -like "*$match*") { $target = $h; Write-Output "found: $t" }
}
if ($null -eq $target) { Write-Output "no window matching $match"; exit 1 }
[Front]::Focus($target) | Out-Null
Write-Output "focused"