Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
$all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($k in $all) {
    try {
        $n = $k.Current.Name
        if ($n -and ($n -match 'DayBar' -or $n -match '桌面日历')) {
            Write-Output ($k.Current.ControlType.ProgrammaticName + ' | ' + $n + ' | class=' + $k.Current.ClassName)
        }
    } catch { }
}
Write-Output '---done---'
