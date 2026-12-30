Invoke-DialogBtn '关闭 Windows' '取消' | Out-Null
Start-Sleep -Seconds 1
Invoke-DialogBtn '清理完成' '确定' | Out-Null
Start-Sleep -Seconds 6
Invoke-RcBtn '最大化' $true | Out-Null
Start-Sleep -Seconds 1
Dump-Rc 'p1-03-after-dismiss-uia.txt'
SbShot 'p1-03-after-dismiss.png'

# Inspect services thoroughly
SbLog (sc.exe qc RCOrphanSvc | Out-String)
SbLog (sc.exe qc RCValidSvc | Out-String)
foreach ($s in @('RCOrphanSvc','RCValidSvc')) {
  $p = Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$s" -ErrorAction SilentlyContinue
  SbLog "RAW $s props: $(($p.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' } | ForEach-Object { \"$($_.Name)=$($_.Value)\" }) -join '; ')"
}
# Check RCValidSvc via CIM
Get-CimInstance Win32_Service -Filter "Name='RCOrphanSvc' or Name='RCValidSvc'" | ForEach-Object {
  SbLog "CIM $($_.Name): PathName=[$($_.PathName)] State=$($_.State)"
}
# Fix RCOrphanSvc via reg.exe add if needed
reg add "HKLM\SYSTEM\CurrentControlSet\Services\RCOrphanSvc" /v ImagePath /t REG_EXPAND_SZ /d "C:\RCGhostSvc\ghostsvc.exe" /f
SbLog "reg query after: $((reg query 'HKLM\SYSTEM\CurrentControlSet\Services\RCOrphanSvc' /v ImagePath) -join ' | ')"
