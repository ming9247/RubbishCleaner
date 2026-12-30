Select-RcTab '已安装软件' | Out-Null
Set-RcSearchBox '2345' | Out-Null
Start-Sleep -Seconds 2

# Click 软件管家 row text at left
foreach ($w in (Get-RcTopWins)) {
  $texts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, '软件管家 - 2345')))
  foreach ($t in $texts) {
    $r = $t.Current.BoundingRectangle
    if ($r.Y -gt 150 -and $r.X -lt 200) {
      SbLog "Clicking row at $([int]($r.X+15)),$([int]($r.Y+$r.Height/2))"
      Invoke-MouseClick ([int]($r.X+15)) ([int]($r.Y+$r.Height/2)) | Out-Null
      break
    }
  }
}
Start-Sleep -Seconds 2
$ub = Find-RcElByName '卸载选中' $false 'ControlType.Button'
SbLog "Solo uninstall btn: [$($ub.Current.Name)] en=$($ub.Current.IsEnabled)"

Invoke-RcBtnMouse '卸载选中' $false | Out-Null
Start-Sleep -Seconds 2
Invoke-DialogBtn '确认卸载' '确定' | Out-Null
SbLog "Confirmed solo uninstall of 软件管家 - 2345"

Start-Sleep -Seconds 15
Dump-ExternalWindows 'rb-10-ext-15s.txt'
Get-Process | Where-Object { $_.Path -match '2345|SoftMgr' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
foreach ($w in (Get-RcTopWins)) {
  foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))) {
    if ($d.Current.BoundingRectangle.Y -gt 1150) { SbLog "RC BOTTOM TEXT: $($d.Current.Name)" }
  }
}
SbShot 'rb-10-solo-15s.png' | Out-Null
