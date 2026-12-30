$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '2345安全卫士') {
    $r = $w.Current.BoundingRectangle
    $bx = [int]($r.X + $r.Width * 0.5)
    $by = [int]($r.Y + $r.Height * 0.758)
    SbLog "Clicking 一键安装 at $bx,$by (rect $r)"
    Invoke-MouseClick $bx $by | Out-Null
  }
}
Start-Sleep -Seconds 45
Dump-ExternalWindows 'rb-01-ext-uia.txt'
Get-Process | Where-Object { $_.Path -match '2345' -or $_.ProcessName -match '2345|protect|safe|guard' -or $_.MainWindowTitle -match '2345' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
  Where-Object { $_.DisplayName -match '2345' } | ForEach-Object {
    SbLog "UNINST REG: [$($_.DisplayName)] pub=[$($_.Publisher)] loc=[$($_.InstallLocation)] un=[$($_.UninstallString)]"
  }
Get-CimInstance Win32_Service | Where-Object { $_.PathName -match '2345' -or $_.Name -match '2345' } | ForEach-Object {
  SbLog "SVC: $($_.Name) [$($_.DisplayName)] state=$($_.State) start=$($_.StartMode) path=$($_.PathName)"
}
foreach ($rk in 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run','HKCU:\Software\Microsoft\Windows\CurrentVersion\Run') {
  $p = Get-ItemProperty $rk -ErrorAction SilentlyContinue
  if ($p) { $p.PSObject.Properties | Where-Object { $_.Value -is [string] -and $_.Value -match '2345' } | ForEach-Object { SbLog "RUN [$rk] $($_.Name) = $($_.Value)" } }
}
Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { ($_.Actions | Out-String) -match '2345' } | ForEach-Object { SbLog "TASK: $($_.TaskName) state=$($_.State)" }
SbShot 'rb-01-installed.png' | Out-Null
