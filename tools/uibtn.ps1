[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
$name = 'DayBar ' + [char]0x00B7 + ' ' + [char]0x5DE5 + [char]0x4F5C + [char]0x53F0
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
$win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
if (-not $win) { $win = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond) }
if (-not $win) { Write-Output 'no-window'; exit 1 }
Write-Output ('win rect: ' + $win.Current.BoundingRectangle)
$ct = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
$btns = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $ct)
$i = 0
foreach ($b in $btns) {
  Write-Output ('[' + $i + '] ' + $b.Current.Name + ' @ ' + $b.Current.BoundingRectangle)
  $i++
}
