Invoke-MouseClick 1253 800 | Out-Null
SbLog "Clicked 同意并安装"
Start-Sleep -Seconds 55
Get-Process | Where-Object { $_.Path -match '360' -or $_.ProcessName -match '360' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Dump-ExternalWindows 'rc-02-ext.txt'
SbShot 'rc-02-360-progress.png' | Out-Null
