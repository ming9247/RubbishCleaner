Start-Sleep -Seconds 25
Get-Process | Where-Object { $_.ProcessName -match 'Un_|2345SoftMgr' -or $_.Path -match 'SoftMgr_2345' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
SbShot 'rb-21-unb-state.png' | Out-Null
Dump-ExternalWindows 'rb-21-ext.txt'
