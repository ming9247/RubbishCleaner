$p = 'C:\Users\user\Downloads\sb\360setup-full.exe'
SbLog "Pushed size: $((Get-Item $p).Length)"
Get-Process -Name '360safe','AgreementViewer' -ErrorAction SilentlyContinue | ForEach-Object {
  if ($_.ProcessName -ne '360safe' -or $_.Path -like '*Downloads*') { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
}
Start-Process $p
Start-Sleep -Seconds 12
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Dump-ExternalWindows 'rc-05-ext.txt'
SbShot 'rc-05-full360.png' | Out-Null
