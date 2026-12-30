# Wait for outer installer to exit (max 70s)
$sw = [Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 70) {
  $p = Get-Process -Name '2345kantu' -ErrorAction SilentlyContinue
  if (-not $p) { SbLog "Outer installer exited after $([int]$sw.Elapsed.TotalSeconds)s"; break }
  Start-Sleep -Seconds 4
}
Start-Sleep -Seconds 5
Dump-ExternalWindows 'rb-02-ext-uia.txt'
SbShot 'rb-02-after-installer-exit.png' | Out-Null

Get-Process | Where-Object { $_.Path -match '2345' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path)"
}
Get-CimInstance Win32_Service | Where-Object { $_.PathName -match '2345' -or $_.Name -match '2345' } | ForEach-Object {
  SbLog "SVC: $($_.Name) state=$($_.State) start=$($_.StartMode) path=$($_.PathName)"
}
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
  Where-Object { $_.DisplayName -match '2345' -or $_.UninstallString -match '2345' } | ForEach-Object {
    SbLog "UNINST REG: [$($_.DisplayName)] pub=[$($_.Publisher)] loc=[$($_.InstallLocation)] un=[$($_.UninstallString)]"
  }

# RC startup scan
Select-RcTab '启动项检测' | Out-Null
Invoke-RcBtn '开始扫描' $true | Out-Null
Start-Sleep -Seconds 20
Invoke-RcBtn '高风险' $true | Out-Null
Start-Sleep -Seconds 1
SbShot 'rb-02-startup-high.png' | Out-Null
Invoke-RcBtn '全部' $true | Out-Null
Invoke-RcBtn '导出 CSV' $true | Out-Null
Start-Sleep -Seconds 4
$csv = Get-ChildItem 'C:\Users\user\Desktop' -Filter 'RubbishCleaner-报告-*.csv' -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($csv) {
  Copy-Item $csv.FullName (Join-Path $SbOut $csv.Name) -Force
  SbLog "CSV saved: $($csv.Name)"
}
(New-Object -ComObject Shell.Application).Windows() | ForEach-Object { try { $_.Quit() } catch {} }

# Apps tab
Select-RcTab '已安装软件' | Out-Null
Invoke-RcBtn '刷新列表' $true | Out-Null
Start-Sleep -Seconds 6
Set-RcSearchBox '2345' | Out-Null
Start-Sleep -Seconds 3
Dump-Rc 'rb-02-apps-2345-uia.txt'
SbShot 'rb-02-apps-2345.png' | Out-Null
Set-RcSearchBox '' | Out-Null
Start-Sleep -Seconds 2
Set-RcSearchBox '安全卫士' | Out-Null
Start-Sleep -Seconds 3
SbShot 'rb-02-apps-safe.png' | Out-Null
