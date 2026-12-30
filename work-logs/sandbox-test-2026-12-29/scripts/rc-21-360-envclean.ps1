Invoke-MouseClick 1243 760 | Out-Null
SbLog "Clicked 确定 on env cleanup dialog"
Start-Sleep -Seconds 40
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
SbShot 'rc-21-after-clean.png' | Out-Null
Dump-ExternalWindows 'rc-21-ext.txt'
