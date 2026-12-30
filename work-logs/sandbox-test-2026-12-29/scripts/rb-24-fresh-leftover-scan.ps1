Invoke-RcBtn '扫描残留' $true | Out-Null
Start-Sleep -Seconds 2
Invoke-RcBtn '扫描注册表残留' $true | Out-Null
Start-Sleep -Seconds 15
Dump-Rc 'rb-24-leftover-results.txt'
SbShot 'rb-24-leftover-results.png' | Out-Null
Get-Content "$env:LOCALAPPDATA\RubbishCleaner\logs\app-20261230.log" -Tail 8 -Encoding utf8 | ForEach-Object { SbLog "LOG: $_" }
