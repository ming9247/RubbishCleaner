Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name ConsentPromptBehaviorAdmin -Value 0 -ErrorAction SilentlyContinue
try { Set-MpPreference -DisableRealtimeMonitoring $true -ErrorAction Stop; SbLog "RTM disabled" } catch { SbLog "RTM disable err: $($_.Exception.Message)" }
SbLog "RTP now: $((Get-MpComputerStatus).RealTimeProtectionEnabled)"

Start-Process -FilePath 'C:\Users\user\Downloads\sb\kuai.zip.exe'
Start-Sleep -Seconds 25
Dump-ExternalWindows 'ra-01-installer-uia.txt'
SbShot 'ra-01-installer.png' | Out-Null
# Also save screenshot into SbOut explicitly (SbShot already writes to SbOut when exists)
Get-Process | Where-Object { $_.Path -like '*kuaizip*' -or $_.Path -like '*kuai*' -or $_.ProcessName -like '*kuai*' -or $_.MainWindowTitle -like '*快压*' } | ForEach-Object {
  SbLog "PROC $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
