$root = [System.Windows.Automation.AutomationElement]::RootElement

# Inspect 2345安全组件 small dialog (class #32770)
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($w.Current.Name -eq '2345安全组件') {
    $r = $w.Current.BoundingRectangle
    SbLog "WIN 2345安全组件 pid=$wpid rect=$r"
    foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      SbLog "  EL $($d.Current.ControlType.ProgrammaticName) [$($d.Current.Name)] rect=$($d.Current.BoundingRectangle) en=$($d.Current.IsEnabled)"
    }
  }
  if ($w.Current.Name -eq '2345安全卫士' -and $pn -eq 'Un_A') {
    $r = $w.Current.BoundingRectangle
    $lx = [int]($r.X + $r.Width * 0.899)
    $ly = [int]($r.Y + $r.Height * 0.832)
    SbLog "Clicking 我要卸载 on Un_A window at $lx,$ly (rect $r)"
    Invoke-MouseClick $lx $ly | Out-Null
  }
}

Start-Sleep -Seconds 8
Dump-ExternalWindows 'rb-04-ext-after-woyao.txt'
Get-Process | Where-Object { $_.Path -match '2345' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($pn -match 'Un_|Uninstall' -or $w.Current.Name -match '2345') {
    SbLog "TOPWIN NOW: pid=$wpid proc=$pn cls=$($w.Current.ClassName) name=[$($w.Current.Name)] rect=$($w.Current.BoundingRectangle)"
    if ($pn -match 'Un_|Uninstall' -or $w.Current.ClassName -eq '#32770') {
      foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        $ct = $d.Current.ControlType.ProgrammaticName
        if ($ct -in @('ControlType.Button','ControlType.Text','ControlType.CheckBox','ControlType.Hyperlink','ControlType.RadioButton')) {
          SbLog "    $ct [$($d.Current.Name)] xy=$($d.Current.BoundingRectangle)"
        }
      }
    }
  }
}
Dump-Rc 'rb-04-rc.txt'
SbShot 'rb-04-state.png' | Out-Null
