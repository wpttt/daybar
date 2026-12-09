Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Sw {
  [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr h, bool alt);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
$name = 'DayBar ' + [char]0x00B7 + ' ' + [char]0x5DE5 + [char]0x4F5C + [char]0x53F0
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
$win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
$h = [IntPtr]$win.Current.NativeWindowHandle
[Sw]::SwitchToThisWindow($h, $true)
Start-Sleep -Milliseconds 300
[void][Sw]::SetForegroundWindow($h)
Write-Output ('fg now ' + [Sw]::GetForegroundWindow() + ' target ' + $h)
