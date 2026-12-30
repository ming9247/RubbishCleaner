$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -match '安全中心|Security' -or $w.Current.ClassName -eq 'ApplicationFrameWindow') {
    SbLog "CAND: pid=$($w.Current.ProcessId) cls=$($w.Current.ClassName) name=[$($w.Current.Name)] rect=$($w.Current.BoundingRectangle)"
    if ($w.Current.Name -match '安全|Security') {
      foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        $ct = $d.Current.ControlType.ProgrammaticName
        $n = $d.Current.Name
        if ($n -and ($n -match '病毒|防护|管理|实时|篡改|保护|设置|防病毒') -or $ct -eq 'ControlType.CheckBox') {
          $tp = ''
          try { $tp = ($d.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)).Current.ToggleState } catch {}
          SbLog "  [$ct] [$n] toggle=$tp rect=$($d.Current.BoundingRectangle)"
        }
      }
    }
  }
}
