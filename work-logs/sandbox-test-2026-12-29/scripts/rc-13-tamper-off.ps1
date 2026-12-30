Invoke-MouseClick 461 577 | Out-Null
Start-Sleep -Seconds 4
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq 'Windows Security') {
    foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      $ct = $d.Current.ControlType.ProgrammaticName
      $n = $d.Current.Name
      $tp = ''
      try { $tp = ($d.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)).Current.ToggleState } catch {}
      if ($ct -eq 'ControlType.CheckBox' -or $n -match 'Tamper|Real-time') {
        SbLog "  [$ct] [$n] toggle=$tp rect=$($d.Current.BoundingRectangle)"
      }
    }
  }
}
SbShot 'rc-13-manage.png' | Out-Null
