$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '快压卸载程序') {
    $r = $w.Current.BoundingRectangle
    $bx = [int]($r.X + $r.Width * 0.5)
    $by = [int]($r.Y + $r.Height * 0.87)
    SbLog "Clicking 卸载完成 at $bx,$by"
    Invoke-MouseClick $bx $by | Out-Null
  }
}
Start-Sleep -Seconds 5
SbLog "KuaiZip_uninst still running: $($null -ne (Get-Process -Name 'KuaiZip_uninst' -ErrorAction SilentlyContinue))"

# Ground-truth inspection of leftovers
$kd = 'C:\Users\user\AppData\Roaming\快压'
if (Test-Path $kd) {
  $files = @(Get-ChildItem $kd -Recurse -File -Force -ErrorAction SilentlyContinue)
  SbLog "DIR $kd STILL EXISTS: $($files.Count) files, $([math]::Round((($files | Measure-Object Length -Sum).Sum)/1KB)) KB"
  foreach ($f in ($files | Select-Object -First 30)) { SbLog "  LEFT FILE: $($f.FullName) ($($f.Length)B)" }
} else { SbLog "DIR $kd REMOVED" }

Get-ChildItem 'C:\Users\user\AppData\Local','C:\ProgramData' -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match 'kuai|快压' } | ForEach-Object { SbLog "LEFTOVER DIR OTHER: $($_.FullName)" }
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
  Where-Object { $_.DisplayName -match '快压|KuaiZip' } | ForEach-Object { SbLog "LEFT UNINST REG: $($_.PSPath) [$($_.DisplayName)]" }
$t = Get-ScheduledTask -TaskName 'KuaiZip_Update' -ErrorAction SilentlyContinue
SbLog "KuaiZip_Update task after vendor uninstall: $(if ($t) { $t.State.ToString() } else { 'GONE' })"
Get-CimInstance Win32_Service | Where-Object { $_.Name -match 'kuai' -or $_.PathName -match 'kuai|快压' } | ForEach-Object { SbLog "LEFT SVC: $($_.Name) state=$($_.State) path=$($_.PathName)" }
Get-ChildItem 'C:\Users\user\Desktop','C:\ProgramData\Microsoft\Windows\Start Menu\Programs','C:\Users\user\AppData\Roaming\Microsoft\Windows\Start Menu\Programs' -Recurse -Filter '*快压*' -ErrorAction SilentlyContinue | ForEach-Object { SbLog "LEFT LNK: $($_.FullName)" }
Get-Process | Where-Object { $_.Path -like '*快压*' -or $_.ProcessName -match 'kuai' } | ForEach-Object { SbLog "LEFT PROC: $($_.ProcessName) pid=$($_.Id)" }

# Copy RC latest log
$logDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\logs'
if (-not (Test-Path $logDir)) { $logDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner' }
Get-ChildItem $logDir -Recurse -Include '*.log','*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 2 | ForEach-Object {
  SbLog "RC LOG FILE: $($_.FullName) ($($_.Length)B)"
  Copy-Item $_.FullName (Join-Path $SbOut ('rc-log-' + $_.Name)) -Force
}

# Refresh RC installed apps list
Select-RcTab '已安装软件' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '刷新列表' $true | Out-Null
Start-Sleep -Seconds 6
Dump-Rc 'ra-07-apps-refreshed-uia.txt'
SbShot 'ra-07-apps-refreshed.png' | Out-Null

# Run manual leftover file scan
Select-RcTab '残留扫描' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '扫描残留' $true | Out-Null
Start-Sleep -Seconds 35
Dump-Rc 'ra-07-leftover-scan-uia.txt'
SbShot 'ra-07-leftover-scan.png' | Out-Null
