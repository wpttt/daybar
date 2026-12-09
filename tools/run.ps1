$env:DAYBAR_DEBUG = "1"
Start-Process -FilePath "F:\GitProject\note\src\DayBar\bin\Debug\net8.0\DayBar.exe" -WorkingDirectory "F:\GitProject\note\src\DayBar\bin\Debug\net8.0"
Start-Sleep -Seconds 4
Write-Output "started"