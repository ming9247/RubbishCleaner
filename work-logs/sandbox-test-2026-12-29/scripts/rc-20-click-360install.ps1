$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '360安全卫士' -or $w.Current.Name -like '360安全卫士*') {
    $r = $w.Current.BoundingRectangle
    SbLog "Installer win: name=[$($w.Current.Name)] rect=$r"
    $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $best = $null
    foreach ($b in $btns) {
      $br = $b.Current.BoundingRectangle
      SbLog "  btn name=[$($b.Current.Name.Substring(0, [Math]::Min(50, $b.Current.Name.Length)))] rect=$br"
      if ($br.Height -ge 35 -and $br.Height -le 50 -and $br.Width -ge 140 -and $br.Width -le 180 -and $br.X -gt $r.X + $r.Width*0.4) {
        $best = $b
      }
    }
    if ($best) {
      $br = $best.Current.BoundingRectangle
      $cx = [int]($br.X + $br.Width/2); $cy = [int]($br.Y + $br.Height/2)
      SbLog "Clicking green install button at $cx,$cy"
      Invoke-MouseClick $cx $cy | Out-Null
    }
  }
}
Start-Sleep -Seconds 50
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
SbShot 'rc-20-after50s.png' | Out-Null
Dump-ExternalWindows 'rc-20-ext.txt'
