param([string]$text = "")
$ws = New-Object -ComObject WScript.Shell
if ($text.Length -gt 0) { $ws.SendKeys($text) }