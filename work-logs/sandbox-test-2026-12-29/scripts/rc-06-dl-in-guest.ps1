$p = 'C:\Users\user\Downloads\360setup-full.exe'
Remove-Item $p -Force -ErrorAction SilentlyContinue
$out = & curl.exe -s -L -o $p --max-time 100 -w "http=%{http_code} size=%{size_download} speed=%{speed_download}" "https://sfdl.360safe.com/setup.exe" 2>&1
SbLog "curl out: $out"
SbLog "File size: $((Get-Item $p -ErrorAction SilentlyContinue).Length)"
if ((Get-Item $p -ErrorAction SilentlyContinue).Length -gt 100MB) {
  Start-Process $p
  Start-Sleep -Seconds 12
  Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
    SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
  }
  Dump-ExternalWindows 'rc-06-ext.txt'
  SbShot 'rc-06-full360.png' | Out-Null
}
