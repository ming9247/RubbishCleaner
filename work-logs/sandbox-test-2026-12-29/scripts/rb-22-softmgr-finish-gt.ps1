Invoke-MouseClick 1179 773 | Out-Null
SbLog "Clicked 卸载完成 close button"
Start-Sleep -Seconds 12
SbLog "Un_A still running: $($null -ne (Get-Process -Name 'Un_A' -ErrorAction SilentlyContinue))"
Get-Process | Where-Object { $_.ProcessName -match 'msedge|chrome|iexplore|2345' } | ForEach-Object { SbLog "BROWSER/2345 PROC: $($_.ProcessName) pid=$($_.Id) title=[$($_.MainWindowTitle)]" }
SbShot 'rb-22-after-close.png' | Out-Null

Get-ChildItem 'C:\Program Files (x86)','C:\Program Files', "$env:APPDATA", "$env:LOCALAPPDATA", "$env:ProgramData" -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '2345|SoftMgr' } | ForEach-Object {
  $files = @(Get-ChildItem $_.FullName -Recurse -File -Force -ErrorAction SilentlyContinue)
  $sz = ($files | Measure-Object Length -Sum).Sum
  SbLog "LEFT DIR: $($_.FullName) files=$($files.Count) sizeMB=$([math]::Round($sz/1MB,1))"
  Get-ChildItem $_.FullName -Recurse -Filter '*ninst*.exe' -File -ErrorAction SilentlyContinue | ForEach-Object { SbLog "  LEFTOVER UNINST EXE: $($_.FullName)" }
}
Get-ChildItem "$env:APPDATA\SoftMgr_2345", "$env:APPDATA\2345SoftMgr" -ErrorAction SilentlyContinue | Select-Object -First 15 | ForEach-Object { SbLog "  SUB: $($_.FullName)" }
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
  Where-Object { $_.DisplayName -match '2345|看图王|软件管家' -or $_.UninstallString -match '2345|SoftMgr' } | ForEach-Object {
    SbLog "LEFT UNINST REG: [$($_.DisplayName)] key=$($_.PSChildName)"
  }
foreach ($k in 'HKCU:\Software\2345','HKLM:\Software\2345','HKLM:\SOFTWARE\WOW6432Node\2345','HKCU:\Software\2345Soft','HKCU:\Software\SoftMgr_2345') {
  if (Test-Path $k) { SbLog "LEFT REG SOFTWARE KEY: $k" }
}
Get-CimInstance Win32_Service | Where-Object { $_.Name -match '2345|SoftMgr' -or $_.PathName -match '2345|SoftMgr' } | ForEach-Object {
  $exe = $_.PathName -replace '^"([^"]+)".*','$1'
  SbLog "SVC: $($_.Name) state=$($_.State) start=$($_.StartMode) pathExists=$(Test-Path $exe) path=$($_.PathName)"
}
Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { ($_.Actions | Out-String) -match '2345|SoftMgr' } | ForEach-Object { SbLog "TASK: $($_.TaskName) state=$($_.State)" }

Select-RcTab '已安装软件' | Out-Null
Invoke-RcBtn '刷新列表' $true | Out-Null
Start-Sleep -Seconds 6
Dump-Rc 'rb-22-rc-apps.txt'
SbShot 'rb-22-rc-apps.png' | Out-Null

# Find RC log files
$logDirs = @("$env:APPDATA\RubbishCleaner", "$env:LOCALAPPDATA\RubbishCleaner", 'C:\ProgramData\RubbishCleaner')
foreach ($d in $logDirs) {
  if (Test-Path $d) {
    Get-ChildItem $d -Recurse -File -Include '*.log','*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 5 | ForEach-Object {
      SbLog "RC LOG FILE: $($_.FullName) size=$($_.Length) mtime=$($_.LastWriteTime)"
      Get-Content $_.FullName -Tail 45 -Encoding utf8 | ForEach-Object { SbLog "  LOG: $_" }
    }
  }
}
