[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
$name = 'DayBar ' + [char]0x00B7 + ' ' + [char]0x5DE5 + [char]0x4F5C + [char]0x53F0
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
$win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
$ct = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
$btns = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $ct)
foreach ($b in $btns) {
  if ($b.Current.Name -eq [char]0x2039) {
    $p = $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $p.Invoke()
    Write-Output 'invoked-prev'
  }
}
