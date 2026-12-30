Invoke-MouseClick 94 210 | Out-Null
Start-Sleep -Seconds 4
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq 'Windows Security') {
    $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($d in $all) {
      if ($d.Current.Name -eq 'Manage settings' -and $d.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') {
        $r = $d.Current.BoundingRectangle
        SbLog "Clicking Manage settings at $r"
        Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
        break
      }
    }
  }
}
Start-Sleep -Seconds 4
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq 'Windows Security') {
    foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      $ct = $d.Current.ControlType.ProgrammaticName
      if ($ct -in @('ControlType.CheckBox','ControlType.Button','ControlType.Text')) {
        $n = $d.Current.Name
        if ($n -match 'Tamper|Real-time|protection|Manage|Cloud|Automatic') {
          $tp = ''
          try { $tp = ($d.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)).Current.ToggleState } catch {}
          SbLog "  [$ct] [$n] toggle=$tp rect=$($d.Current.BoundingRectangle)"
        }
      }
    }
  }
}
SbShot 'rc-12-vt-settings.png' | Out-Null
