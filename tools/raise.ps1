Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Top {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
$name = 'DayBar ' + [char]0x00B7 + ' ' + [char]0x5DE5 + [char]0x4F5C + [char]0x53F0
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
$win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
if (-not $win) { Write-Output 'no-window'; exit 1 }
$h = [IntPtr]$win.Current.NativeWindowHandle
[void][Top]::ShowWindow($h, 9)
[void][Top]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0010)
[void][Top]::SetForegroundWindow($h)
Write-Output ('raised ' + $h)
