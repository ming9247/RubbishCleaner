$pkg = 'C:\Users\user\Downloads\sb\360safe.exe'
SbLog "360safe.exe exists: $(Test-Path $pkg) size=$((Get-Item $pkg -ErrorAction SilentlyContinue).Length)"
if (Test-Path $pkg) {
  Start-Process $pkg
  Start-Sleep -Seconds 12
}
Get-Process | Where-Object { $_.Path -match '360|Temp' -or $_.ProcessName -match '360|setup|inst' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Dump-ExternalWindows 'rc-01-ext.txt'
SbShot 'rc-01-360-setup.png' | Out-Null
