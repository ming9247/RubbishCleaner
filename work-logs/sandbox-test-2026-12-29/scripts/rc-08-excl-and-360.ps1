$exDir = 'C:\Users\user\Downloads\sandbox-pup'
New-Item -ItemType Directory -Path $exDir -Force | Out-Null
$k = 'HKLM:\SOFTWARE\Microsoft\Windows Defender\Exclusions\Paths'
New-Item -Path $k -Force | Out-Null
New-ItemProperty -Path $k -Name $exDir -PropertyType String -Value $exDir -Force | Out-Null
# Also set PUA protection audit/off so Defender doesn't block PUP installers via MAPS
Set-MpPreference -PUAProtection Disabled -ErrorAction SilentlyContinue
SbLog "Exclusions in registry: $((Get-ItemProperty $k).PSObject.Properties | Where-Object Name -eq $exDir | Measure-Object).Count / RT=$(((Get-MpComputerStatus).RealTimeProtectionEnabled))"
Get-ItemProperty $k | Format-List | Out-String | ForEach-Object { SbLog $_ }

Get-ChildItem 'C:\Users\user\Downloads' -Filter '*360*' -ErrorAction SilentlyContinue | ForEach-Object { SbLog "DL: $($_.FullName) $($_.Length)" }
$p = Join-Path $exDir '360full.exe'
& curl.exe -s -L -o $p --max-time 100 "https://sfdl.360safe.com/setup.exe"
SbLog "Downloaded size: $((Get-Item $p -ErrorAction SilentlyContinue).Length)"
Start-Process $p
Start-Sleep -Seconds 12
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Dump-ExternalWindows 'rc-08-ext.txt'
SbShot 'rc-08-full360.png' | Out-Null
