Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
$all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($k in $all) {
    try {
        $n = $k.Current.Name
        if ($n -eq '日历' -or $n -eq '甘特图' -or $n -eq '全部') {
            $r = $k.Current.BoundingRectangle
            Write-Output ("{0} | {1} | {2},{3},{4},{5}" -f $k.Current.ControlType.ProgrammaticName, $n, $r.X, $r.Y, $r.Width, $r.Height)
        }
    } catch { }
}
