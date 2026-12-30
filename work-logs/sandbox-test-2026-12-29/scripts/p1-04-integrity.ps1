Invoke-DialogBtn '清理完成' '确定' | Out-Null
Start-Sleep -Seconds 6

# Create services via New-Service (reliable)
sc.exe delete RCOrphanSvc | Out-Null
Remove-Item 'HKLM:\SYSTEM\CurrentControlSet\Services\RCOrphanSvc' -Recurse -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
New-Service -Name 'RCOrphanSvc' -DisplayName 'RC孤儿服务测试' -BinaryPathName 'C:\RCGhostSvc\ghostsvc.exe' -StartupType Manual | Out-Null
New-Item -Path 'C:\Sandbox' -ItemType Directory -Force | Out-Null
'not a real exe' | Out-File 'C:\Sandbox\dummy-svc.exe' -Encoding ascii
New-Service -Name 'RCValidSvc' -DisplayName 'RC正常服务对照' -BinaryPathName 'C:\Sandbox\dummy-svc.exe' -StartupType Manual | Out-Null
Get-CimInstance Win32_Service -Filter "Name='RCOrphanSvc' or Name='RCValidSvc'" | ForEach-Object {
  SbLog "SVC $($_.Name): PathName=[$($_.PathName)] State=$($_.State)"
}

Invoke-RcBtn '最大化' $true | Out-Null
Select-RcTab '启动项检测' | Out-Null
Start-Sleep -Seconds 1
Dump-Rc 'p1-04-startup-after-clean-uia.txt'

Select-RcTab '一致性报告' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '检查系统一致性' $true | Out-Null
Start-Sleep -Seconds 15
Dump-Rc 'p1-04-integrity-uia.txt'
SbShot 'p1-04-integrity.png'

# Expand first row details to see manual command copy buttons
Invoke-RcBtn '▾' $false | Out-Null
Start-Sleep -Seconds 1
SbShot 'p1-04-integrity-expanded.png'

Invoke-RcBtn '导出 CSV' $true | Out-Null
Start-Sleep -Seconds 3
Invoke-RcBtn '导出 HTML' $true | Out-Null
Start-Sleep -Seconds 3
Get-ChildItem 'C:\Users\user\Desktop' -File | Where-Object { $_.Extension -in '.csv','.html' } | ForEach-Object {
  SbLog "DESK REPORT: $($_.Name) ($($_.Length)B)"
  Copy-Item $_.FullName $SbOut -Force
}
# Close file explorer windows cleanly via Shell COM (never CloseMainWindow on shell!)
(New-Object -ComObject Shell.Application).Windows() | ForEach-Object { try { $_.Quit() } catch {} }
