Set-MpPreference -PUAProtection Disabled -ErrorAction SilentlyContinue
Get-Process | Where-Object { $_.ProcessName -eq 'SecHealthUI' } | ForEach-Object { $_.CloseMainWindow() | Out-Null }
Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice','HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice' -ErrorAction SilentlyContinue | ForEach-Object { SbLog "Default handler $($_.PSPath.Split(':')[-1]) ProgId=$($_.ProgId)" }

$p = 'C:\Users\user\Downloads\360full.exe'
Remove-Item $p -Force -ErrorAction SilentlyContinue
& curl.exe -s -L -o $p --max-time 100 "https://sfdl.360safe.com/setup.exe"
SbLog "Downloaded size: $((Get-Item $p -ErrorAction SilentlyContinue).Length)"
Start-Process $p
Start-Sleep -Seconds 12
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Dump-ExternalWindows 'rc-15-ext.txt'
SbShot 'rc-15-360full.png' | Out-Null
