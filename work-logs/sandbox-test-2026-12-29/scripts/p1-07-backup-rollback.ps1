$wowUn = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'
$natUn = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'
SbLog "nonmsi decoy: WOW64=$(Test-Path "$wowUn\RCNonMsiOrphan") Native=$(Test-Path "$natUn\RCNonMsiOrphan")"
SbLog "orphan111 before rollback: WOW64=$(Test-Path "$wowUn\{11111111-2222-3333-4444-555555555555}")"

Select-RcTab '备份历史' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '刷新' $true | Out-Null
Start-Sleep -Seconds 3
Dump-Rc 'p1-07-backup-list-uia.txt'
SbShot 'p1-07-backup-list.png'

# Click on a Text element in the row containing 11111111
$clicked = $false
$w = Get-RcTopWins | Select-Object -First 1
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Text' -and $d.Current.Name -like '*11111111*' -and -not $d.Current.IsOffscreen) {
    $r = $d.Current.BoundingRectangle
    SbLog "Clicking backup row text [$($d.Current.Name)] at $($r.X),$($r.Y)"
    Invoke-MouseClick ([int]($r.X+20)) ([int]($r.Y+$r.Height/2)) | Out-Null
    $clicked = $true
    break
  }
}
SbLog "row text clicked: $clicked"
Start-Sleep -Seconds 2
Invoke-RcBtnMouse '回滚选中的备份…' $true | Out-Null
Start-Sleep -Seconds 2
SbShot 'p1-07-rollback-confirm.png'
Invoke-DialogBtn '确认回滚' '确定' | Out-Null
Start-Sleep -Seconds 8

SbLog "orphan111 AFTER rollback: WOW64=$(Test-Path "$wowUn\{11111111-2222-3333-4444-555555555555}")"
if (Test-Path "$wowUn\{11111111-2222-3333-4444-555555555555}") {
  $dn = (Get-ItemProperty "$wowUn\{11111111-2222-3333-4444-555555555555}").DisplayName
  SbLog "restored DisplayName = [$dn]"
}
Dump-Rc 'p1-07-after-rollback-uia.txt'
SbShot 'p1-07-after-rollback.png'

# Also verify non-msi decoy STILL untouched
SbLog "nonmsi decoy STILL exists after all: $(Test-Path "$wowUn\RCNonMsiOrphan")"
