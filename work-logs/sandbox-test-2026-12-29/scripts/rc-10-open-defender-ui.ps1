Start-Process 'windowsdefender:'
Start-Sleep -Seconds 8
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $p = Get-Process -Id $w.Current.ProcessId -ErrorAction SilentlyContinue
  if ($p -and ($p.ProcessName -match 'SecHealthUI|SystemSettings|SecurityHealth')) {
    SbLog "SECWIN: pid=$($w.Current.ProcessId) proc=$($p.ProcessName) name=[$($w.Current.Name)] rect=$($w.Current.BoundingRectangle)"
  }
}
$sec = Get-Process -Name 'SecHealthUI' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($sec) {
  $el = [System.Windows.Automation.AutomationElement]::FromHandle($sec.MainWindowHandle)
  foreach ($d in $el.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
    $ct = $d.Current.ControlType.ProgrammaticName
    if ($ct -in @('ControlType.Button','ControlType.Text','ControlType.Hyperlink','ControlType.CheckBox') -or $d.Current.AutomationId -match 'Toggle') {
      $n = $d.Current.Name
      if ($n -and ($n -match '病毒|防护|管理|实时|篡改|保护|设置')) {
        $tp = $null
        try { $tp = ($d.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)).Current.ToggleState } catch {}
        SbLog "  [$ct] [$n] autoId=$($d.Current.AutomationId) toggle=$tp rect=$($d.Current.BoundingRectangle)"
      }
    }
  }
}
SbShot 'rc-10-secui.png' | Out-Null
