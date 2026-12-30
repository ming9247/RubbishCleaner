# Fix orphan service ImagePath and verify
Set-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Services\RCOrphanSvc' -Name 'ImagePath' -Value 'C:\RCGhostSvc\ghostsvc.exe' -Force
foreach ($s in @('RCOrphanSvc','RCValidSvc')) {
  $ip = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$s" -Name ImagePath -ErrorAction SilentlyContinue).ImagePath
  SbLog "SVC $s ImagePath=$ip"
}
# Remove stray scheduled task from earlier attempt
Unregister-ScheduledTask -TaskName 'p1-01-plant-launch-run' -Confirm:$false -ErrorAction SilentlyContinue
SbLog "stray task removed: $(-not (Get-ScheduledTask -TaskName 'p1-01-plant-launch-run' -ErrorAction SilentlyContinue))"

# Maximize RC window
$wins = Get-RcTopWins
foreach ($w in $wins) {
  try {
    $wp = $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    if ($wp.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Maximized) { $wp.Maximize() }
  } catch { SbLog "max err: $($_.Exception.Message)" }
}
Start-Sleep -Seconds 1

Select-RcTab '启动项检测' | Out-Null
Invoke-RcBtn '开始扫描' | Out-Null
Start-Sleep -Seconds 12
Dump-Rc 'p1-02-a-all-uia.txt'
SbShot 'p1-02-a-all.png'
Copy-Item (Join-Path $SbOut 'p1-02-a-all-uia.txt') 'C:\Users\user\Downloads\sb\p1-02-latest.txt' -Force

# Orphan filter
Invoke-RcBtn '残留启动项' $false | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'p1-02-b-orphans-uia.txt'
SbShot 'p1-02-b-orphans.png'

# High risk filter
Invoke-RcBtn '高风险' $true | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'p1-02-c-high-uia.txt'
SbShot 'p1-02-c-high.png'

# Back to all and export CSV/HTML
Invoke-RcBtn '全部' $true | Out-Null
Start-Sleep -Seconds 1
$beforeDesk = @(Get-ChildItem 'C:\Users\user\Desktop' -File | ForEach-Object { $_.FullName })
Invoke-RcBtn '导出 CSV' $true | Out-Null
Start-Sleep -Seconds 3
Invoke-RcBtn '导出 HTML' $true | Out-Null
Start-Sleep -Seconds 3
$afterDesk = Get-ChildItem 'C:\Users\user\Desktop' -File
foreach ($f in $afterDesk) {
  if ($beforeDesk -notcontains $f.FullName -or $f.Extension -in '.csv','.html') {
    SbLog "DESK FILE: $($f.Name) ($($f.Length)B)"
    if ($f.Extension -in '.csv','.html') { Copy-Item $f.FullName (Join-Path $SbOut $f.Name) -Force }
  }
}
# Close explorer select windows to keep desktop clean
Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | ForEach-Object { $_.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 1

# Test CleanOrphans (click 清理 N 条)
Invoke-RcBtn '残留启动项' $false | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtnMouse '清理 ' $false | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'p1-02-d-clean-confirm-uia.txt'
SbShot 'p1-02-d-clean-confirm.png'
# Click 确定 in dialog (MessageBox OK is 确定)
Invoke-AnyBtnMouse '确定' $true | Out-Null
Start-Sleep -Seconds 14
Dump-Rc 'p1-02-e-after-clean-uia.txt'
SbShot 'p1-02-e-after-clean.png'

# Check registry leftovers remaining and backup files
$bkDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\backups'
Get-ChildItem $bkDir -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 3 | ForEach-Object { SbLog "BACKUP: $($_.FullName) ($($_.Length)B)"; Copy-Item $_.FullName $SbOut -Force }
$runKey = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue
SbLog "RCGhostRun still in HKCU Run: $($null -ne $runKey.RCGhostRun)"
SbLog "svch0st still in HKCU Run: $($null -ne $runKey.svch0st)"
SbLog "RCDeadDirEntry still in HKCU Run: $($null -ne $runKey.RCDeadDirEntry)"
