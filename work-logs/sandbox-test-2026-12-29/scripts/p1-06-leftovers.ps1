function Click-RcText([string]$txt) {
  $el = Find-RcElByName $txt $true 'ControlType.Text'
  if ($null -eq $el) { SbLog "TEXT NOT FOUND: $txt"; return }
  $r = $el.Current.BoundingRectangle
  $x = [int]($r.X + $r.Width/2); $y = [int]($r.Y + $r.Height/2)
  SbLog (Invoke-MouseClick $x $y)
}

Select-RcTab '一致性报告' | Out-Null
Start-Sleep -Seconds 1
Click-RcText 'RCOrphanSvc'
Start-Sleep -Seconds 2
Invoke-RcBtn '复制' $true | Out-Null
Start-Sleep -Seconds 1
SbLog "CLIPBOARD after row mouse click: $(Get-Clipboard -Raw)"
SbShot 'p1-06-svc-detail.png'

# Leftover file scan
Select-RcTab '残留扫描' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '扫描残留' $true | Out-Null
Start-Sleep -Seconds 35
Dump-Rc 'p1-06-files-scan-uia.txt'
SbShot 'p1-06-files-scan.png'
SbLog "Dirs before clean: RCGhostLeftover=$(Test-Path 'C:\Program Files\RCGhostLeftover') RCDeadDir=$(Test-Path 'C:\Program Files\RCDeadDir')"

# Clean file leftovers via mouse click on button matching ^清理 \d+ 项
$w = Get-RcTopWins | Select-Object -First 1
foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $b.Current.Name -match '^清理 \d+ 项') {
    SbLog "Clicking file clean btn: $($b.Current.Name) en=$($b.Current.IsEnabled)"
    if ($b.Current.IsEnabled) {
      $r = $b.Current.BoundingRectangle
      Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
    }
    break
  }
}
Start-Sleep -Seconds 2
Invoke-DialogBtn '确认清理残留目录' '确定' | Out-Null
Start-Sleep -Seconds 10
SbShot 'p1-06-files-after-clean-popup.png'
Invoke-DialogBtn '清理完成' '确定' | Out-Null
Start-Sleep -Seconds 25
SbLog "Dirs after clean: RCGhostLeftover=$(Test-Path 'C:\Program Files\RCGhostLeftover') RCDeadDir=$(Test-Path 'C:\Program Files\RCDeadDir')"
Dump-Rc 'p1-06-files-after-clean-uia.txt'

# Registry orphan scan
Invoke-RcBtn '扫描注册表残留' $true | Out-Null
Start-Sleep -Seconds 20
Dump-Rc 'p1-06-reg-scan-uia.txt'
SbShot 'p1-06-reg-scan.png'
SbLog "Key before reg clean: orphan111=$(Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{11111111-2222-3333-4444-555555555555}') nonmsi=$(Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RCNonMsiOrphan')"

foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $b.Current.Name -match '^清理 \d+ 个注册表残留') {
    SbLog "Clicking reg clean btn: $($b.Current.Name) en=$($b.Current.IsEnabled)"
    if ($b.Current.IsEnabled) {
      $r = $b.Current.BoundingRectangle
      Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
    }
    break
  }
}
Start-Sleep -Seconds 2
Invoke-DialogBtn '确认清理注册表残留' '确定' | Out-Null
Start-Sleep -Seconds 10
SbShot 'p1-06-reg-after-clean-popup.png'
Invoke-DialogBtn '注册表清理完成' '确定' | Out-Null
Start-Sleep -Seconds 20
SbLog "Key after reg clean: orphan111=$(Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{11111111-2222-3333-4444-555555555555}') nonmsi=$(Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RCNonMsiOrphan')"
$regBk = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\registry-backups'
Get-ChildItem $regBk -ErrorAction SilentlyContinue | ForEach-Object { SbLog "REG BACKUP: $($_.Name) ($($_.Length)B)"; Copy-Item $_.FullName $SbOut -Force }
Dump-Rc 'p1-06-reg-after-clean-uia.txt'
