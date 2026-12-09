param([int]$x = 0, [int]$y = 0, [int]$after = 600)
$block = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
using System.Collections.Generic;
public class MW {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  public delegate bool EnumProc(IntPtr h, IntPtr p);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, IntPtr e);
  public static List<string> Dump(int pid) {
    var list = new List<string>();
    EnumWindows((h, p) => {
      uint wp; GetWindowThreadProcessId(h, out wp);
      if (wp == (uint)pid && IsWindowVisible(h)) {
        var sb = new StringBuilder(256); GetClassName(h, sb, 256);
        RECT r; GetWindowRect(h, out r);
        list.Add(h + " " + sb + " " + r.L + "," + r.T + "," + r.R + "," + r.B);
      }
      return true;
    }, IntPtr.Zero);
    return list;
  }
  public static void RClick(int x, int y) {
    SetCursorPos(x, y); System.Threading.Thread.Sleep(200);
    mouse_event(0x0008, x, y, 0, IntPtr.Zero); System.Threading.Thread.Sleep(60);
    mouse_event(0x0010, x, y, 0, IntPtr.Zero);
  }
}
'@
Add-Type -TypeDefinition $block
$p = Get-Process DayBar | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
foreach ($l in [MW]::Dump($p.Id)) { Write-Output "before $l" }
[MW]::RClick($x, $y)
Start-Sleep -Milliseconds $after
foreach ($l in [MW]::Dump($p.Id)) { Write-Output "after $l" }
Write-Output ("foreground " + [MW]::GetForegroundWindow())