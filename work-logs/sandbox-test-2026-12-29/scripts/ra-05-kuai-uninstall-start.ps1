# Dismiss onboarding by exact button rect mouse click
$wins = Get-RcTopWins
foreach ($w in $wins) {
  $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
  foreach ($b in $btns) {
    if ($b.Current.Name -eq '知道了，开始使用') {
      $r = $b.Current.BoundingRectangle
      SbLog "Onboarding btn rect: $r"
      Invoke-MouseClick ([int]($r.X + $r.Width/2)) ([int]($r.Y + $r.Height/2)) | Out-Null
      Start-Sleep -Seconds 2
    }
  }
}
$still = Find-RcElByName '知道了，开始使用' $true 'ControlType.Button'
SbLog "Onboarding still present: $($null -ne $still)"

Select-RcTab '已安装软件' | Out-Null
Set-RcSearchBox '快压' | Out-Null
Start-Sleep -Seconds 2

# Click the row text '快压' (exclude publisher column by choosing leftmost x)
$target = $null
foreach ($w in (Get-RcTopWins)) {
  $texts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, '快压')))
  foreach ($t in $texts) {
    $r = $t.Current.BoundingRectangle
    if ($r.Y -gt 150 -and $r.Width -lt 300) { if ($null -eq $target -or $r.X -lt $target.Current.BoundingRectangle.X) { $target = $t } }
  }
}
if ($target) {
  $r = $target.Current.BoundingRectangle
  SbLog "Clicking row at $([int]($r.X+20)),$([int]($r.Y+$r.Height/2)) (rect $r)"
  Invoke-MouseClick ([int]($r.X+20)) ([int]($r.Y+$r.Height/2)) | Out-Null
}
Start-Sleep -Seconds 2
$ub = Find-RcElByName '卸载选中' $false 'ControlType.Button'
if ($ub) { SbLog "Uninstall btn: [$($ub.Current.Name)] enabled=$($ub.Current.IsEnabled)" }

Invoke-RcBtnMouse '卸载选中的' $false | Out-Null
Start-Sleep -Seconds 3
Dump-Rc 'ra-05-confirm-uia.txt'
SbShot 'ra-05-confirm.png' | Out-Null

Invoke-DialogBtn '确认卸载' '确定' | Out-Null
SbLog "Clicked confirm uninstall"
Start-Sleep -Seconds 12
Dump-ExternalWindows 'ra-05-ext-uia.txt'
Get-Process | Where-Object { $_.ProcessName -match 'uninst|kuai' -or $_.Path -like '*快压*' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
$t = Get-ScheduledTask -TaskName 'KuaiZip_Update' -ErrorAction SilentlyContinue
if ($t) { SbLog "TASK KuaiZip_Update state after prep: $($t.State)" } else { SbLog "TASK KuaiZip_Update GONE" }
$t2 = Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { ($_.Actions | Out-String) -match '快压|kuai' }
foreach ($x in $t2) { SbLog "KUAI TASK: $($x.TaskName) state=$($x.State)" }
SbShot 'ra-05-vendor-first.png' | Out-Null
