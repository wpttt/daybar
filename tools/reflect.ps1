$a = [System.Reflection.Assembly]::LoadFrom('F:\GitProject\note\src\DayBar\bin\Release\net8.0\Avalonia.Base.dll')
$types = $a.GetTypes() | Where-Object { $_.GetMethods('Static,Public,NonPublic') | Where-Object { $_.Name -eq 'SetTextRenderingMode' } }
foreach ($t in $types) {
  Write-Output ('TYPE: ' + $t.FullName)
  $t.GetMethods('Static,Public,NonPublic') | Where-Object { $_.Name -eq 'SetTextRenderingMode' } | ForEach-Object { Write-Output $_.ToString() }
}
$e = $a.GetTypes() | Where-Object { $_.Name -eq 'TextRenderingMode' }
foreach ($x in $e) { Write-Output ('ENUM: ' + $x.FullName); [Enum]::GetNames($x) }