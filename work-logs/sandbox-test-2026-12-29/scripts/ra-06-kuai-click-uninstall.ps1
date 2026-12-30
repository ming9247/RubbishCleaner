$p = Get-Process -Name 'KuaiZip_uninst' -ErrorAction SilentlyContinue
if (-not $p) { SbLog 'KuaiZip_uninst NOT RUNNING at job start!' } else { SbLog "KuaiZip_uninst running pid=$($p.Id)" }

$root = [System.Windows.Automation.AutomationElement]::RootElement
$clicked = $false
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  if ($p -and $wpid -eq $p.Id) {
    $r = $w.Current.BoundingRectangle
    SbLog "Vendor win cls=$($w.Current.ClassName) name=[$($w.Current.Name)] rect=$r"
    $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($d in $all) {
      if ($d.Current.Name -match '直接卸载|继续卸载|确认卸载') {
        $dr = $d.Current.BoundingRectangle
        if ($dr.Width -gt 20 -and $dr.Height -gt 10) {
          SbLog "Found UIA text [$($d.Current.Name)] rect=$dr -> clicking"
          Invoke-MouseClick ([int]($dr.X + $dr.Width/2)) ([int]($dr.Y + $dr.Height/2)) | Out-Null
          $clicked = $true
          break
        }
      }
    }
    if (-not $clicked) {
      $bx = [int]($r.X + $r.Width * 0.366)
      $by = [int]($r.Y + $r.Height * 0.846)
      SbLog "Fallback relative click at $bx,$by"
      Invoke-MouseClick $bx $by | Out-Null
      $clicked = $true
    }
  }
}
Start-Sleep -Seconds 15
Dump-ExternalWindows 'ra-06-ext-uia.txt'
$p2 = Get-Process -Name 'KuaiZip_uninst' -ErrorAction SilentlyContinue
SbLog "After 15s KuaiZip_uninst running: $($null -ne $p2)"
Get-Process | Where-Object { $_.Path -like '*快压*' -or $_.ProcessName -match 'kuai' } | ForEach-Object { SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path)" }
SbShot 'ra-06-after-click1.png' | Out-Null
