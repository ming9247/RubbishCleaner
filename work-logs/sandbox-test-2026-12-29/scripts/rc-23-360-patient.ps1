$root = [System.Windows.Automation.AutomationElement]::RootElement
Invoke-MouseClick 1243 760 | Out-Null
SbLog "Clicked 确定 on env cleanup; entering patient loop"
$clickedInstall = $false
for ($i=0; $i -lt 18; $i++) {
  Start-Sleep -Seconds 10
  $foundBig = $false
  foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
    $r = $w.Current.BoundingRectangle
    if (($w.Current.Name -like '360安全卫士*' -or $w.Current.ClassName -eq 'Q360InstallerMainWnd') -and $r.Width -gt 450 -and $r.Height -gt 250) {
      $foundBig = $true
      SbLog "Iter ${i}: big installer window [$($w.Current.Name)] cls=$($w.Current.ClassName) rect=$r"
      if (-not $clickedInstall) {
        $x = [int]($r.X + $r.Width * 0.665)
        $y = [int]($r.Y + $r.Height * 0.887)
        Invoke-MouseClick $x $y | Out-Null
        SbLog "  Clicked green install at $x,$y"
        Start-Sleep -Seconds 2
        SbShot "rc-23-after-install-click.png" | Out-Null
        $clickedInstall = $true
      }
    } elseif ($w.Current.Name -eq '360安全卫士' -and $r.Width -lt 450) {
      SbLog "Iter ${i}: small dialog still present [$($w.Current.Name)] rect=$r"
    }
  }
  $procs = @(Get-Process | Where-Object { $_.ProcessName -match '360' })
  if ($i % 3 -eq 0 -or $procs.Count -gt 0) {
    SbLog "Iter $i procs: $($procs | ForEach-Object { "$($_.ProcessName)($($_.Id))" })"
  }
  if ($procs | Where-Object { $_.ProcessName -match '360Tray|360Safe' }) {
    SbLog "360 main processes started!"
    break
  }
}
Start-Sleep -Seconds 10
Get-Process | Where-Object { $_.ProcessName -match '360' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
SbShot 'rc-23-final.png' | Out-Null
