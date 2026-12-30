Get-Process -Name 'setup','360safe' -ErrorAction SilentlyContinue | Where-Object { $_.Path -match 'Downloads|Temp' } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2
Start-Process 'C:\Users\user\Downloads\360pkg\setup.exe'
Start-Sleep -Seconds 10
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -like '360*' -or $w.Current.ClassName -eq 'Q360InstallerMainWnd') {
    SbLog "WIN: name=[$($w.Current.Name)] cls=$($w.Current.ClassName) rect=$($w.Current.BoundingRectangle)"
    foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') {
        $br = $b.Current.BoundingRectangle
        if ($br.Height -ge 35 -and $br.Height -le 50 -and $br.Width -ge 140 -and $br.Width -le 180 -and $br.X -gt $w.Current.BoundingRectangle.X + $w.Current.BoundingRectangle.Width*0.4) {
          SbLog "CLICK green btn at $([int]($br.X+$br.Width/2)),$([int]($br.Y+$br.Height/2))"
          Invoke-MouseClick ([int]($br.X+$br.Width/2)) ([int]($br.Y+$br.Height/2)) | Out-Null
        }
      }
    }
  }
}
Start-Sleep -Seconds 45
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "AFTER PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
SbShot 'rc-22-360-progress.png' | Out-Null
