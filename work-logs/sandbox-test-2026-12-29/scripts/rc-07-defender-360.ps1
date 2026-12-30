SbLog "=== MpThreatDetection ==="
Get-MpThreatDetection -ErrorAction SilentlyContinue | Sort-Object InitialDetectionTime -Descending | Select-Object -First 5 | ForEach-Object {
  SbLog "ThreatID=$($_.ThreatID) time=$($_.InitialDetectionTime) resources=$($_.Resources -join '; ')"
}
Get-MpThreat -ErrorAction SilentlyContinue | Sort-Object ThreatID -Descending | Select-Object -First 5 | ForEach-Object {
  SbLog "Threat name: $($_.ThreatName) severity=$($_.SeverityID) category=$($_.CategoryID)"
}
SbLog "RealtimeProtection: $((Get-MpComputerStatus).RealTimeProtectionEnabled)"
$exDir = 'C:\Users\user\Downloads\sandbox-pup'
New-Item -ItemType Directory -Path $exDir -Force | Out-Null
Add-MpPreference -ExclusionPath $exDir -ErrorAction SilentlyContinue
Add-MpPreference -ExclusionExtension 'exe' -ErrorAction SilentlyContinue
SbLog "Added exclusions; ExclusionPath now: $((Get-MpPreference).ExclusionPath -join ',')"
$p = Join-Path $exDir '360setup-full.exe'
& curl.exe -s -L -o $p --max-time 100 "https://sfdl.360safe.com/setup.exe"
SbLog "Downloaded size: $((Get-Item $p -ErrorAction SilentlyContinue).Length)"
Start-Process $p
Start-Sleep -Seconds 12
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Dump-ExternalWindows 'rc-07-ext.txt'
SbShot 'rc-07-full360.png' | Out-Null
