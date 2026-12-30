$root = [System.Windows.Automation.AutomationElement]::RootElement
$target = $null
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '2345软件管家-卸载') {
    $target = $w; break
  }
}
if ($target) {
  $r = $target.Current.BoundingRectangle
  SbLog "Uninstaller rect: $r"
  $x = [int]($r.X + $r.Width * 0.912)
  $y = [int]($r.Y + $r.Height * 0.667)
  SbLog "Clicking 我要卸载 at $x,$y"
  Invoke-MouseClick $x $y | Out-Null
} else { SbLog "2345软件管家-卸载 window not found" }
Start-Sleep -Seconds 4
SbShot 'rb-18-step1.png' | Out-Null
Dump-ExternalWindows 'rb-18-ext.txt'
