Select-RcTab '启动项检测' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '开始扫描' $true | Out-Null
Start-Sleep -Seconds 10
Dump-Rc 'rb-25-startup.txt'
SbShot 'rb-25-startup.png' | Out-Null
Get-Content 'C:\Users\user\Downloads\sb\rb-25-files\rb-25-startup.txt' | Select-String '2345|残留|失效|清理|共 ' | ForEach-Object { SbLog "STARTUP UI: $($_.Line.Trim())" }

Select-RcTab '一致性报告' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '检查系统一致性' $true | Out-Null
Start-Sleep -Seconds 12
Dump-Rc 'rb-25-integrity.txt'
SbShot 'rb-25-integrity.png' | Out-Null
Get-Content 'C:\Users\user\Downloads\sb\rb-25-files\rb-25-integrity.txt' | Select-String 'Text \|' | ForEach-Object { SbLog "INTEGRITY: $($_.Line.Trim())" }
Get-Content "$env:LOCALAPPDATA\RubbishCleaner\logs\app-20261230.log" -Tail 6 -Encoding utf8 | ForEach-Object { SbLog "LOG: $_" }
