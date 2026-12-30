$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq 'Windows Security') {
    foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $d.Current.Name -eq 'Tamper Protection') {
        $t = $d.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        SbLog "Before Tamper toggle: $($t.Current.ToggleState)"
        $t.Toggle()
        SbLog "Toggled Tamper Protection"
      }
    }
  }
}
Start-Sleep -Seconds 2
# Handle confirmation dialog (Yes button)
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -match 'Windows Security|Tamper|Windows 安全' -and $w.Current.ClassName -ne 'ApplicationFrameWindow') {
    SbLog "Dialog candidate: [$($w.Current.Name)] cls=$($w.Current.ClassName) rect=$($w.Current.BoundingRectangle)"
    foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') {
        SbLog "  dlg btn [$($b.Current.Name)] rect=$($b.Current.BoundingRectangle)"
        if ($b.Current.Name -in @('Yes','是','确定')) {
          $r = $b.Current.BoundingRectangle
          Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
        }
      }
    }
  }
}
Start-Sleep -Seconds 3
# Now turn Real-time protection off if still On
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq 'Windows Security') {
    foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $d.Current.Name -in @('Tamper Protection','Real-time protection')) {
        $t = $d.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        SbLog "Now $($d.Current.Name)=$($t.Current.ToggleState)"
        if ($t.Current.ToggleState -eq 'On') { $t.Toggle(); SbLog "Toggled $($d.Current.Name) to Off" }
      }
    }
  }
}
Start-Sleep -Seconds 2
# Check for another confirmation dialog for RT
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.ClassName -eq '#32770' -or $w.Current.Name -match '^Windows Security$' -and $w.Current.ClassName -ne 'ApplicationFrameWindow') {
    foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $b.Current.Name -in @('Yes','是')) {
        $r = $b.Current.BoundingRectangle
        SbLog "Confirming RT dialog Yes at $r"
        Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
      }
    }
  }
}
Start-Sleep -Seconds 3
SbLog "Defender status: IsTamperProtected=$((Get-MpComputerStatus).IsTamperProtected) RT=$((Get-MpComputerStatus).RealTimeProtectionEnabled)"
SbShot 'rc-14-tamper.png' | Out-Null
