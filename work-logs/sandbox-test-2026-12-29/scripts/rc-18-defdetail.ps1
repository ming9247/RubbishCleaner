$cs = Get-MpComputerStatus
SbLog "RT=$($cs.RealTimeProtectionEnabled) Behavior=$($cs.BehaviorMonitorEnabled) IOAV=$($cs.IoavProtectionEnabled) OnAccess=$($cs.OnAccessProtectionEnabled) Antispyware=$($cs.AntispywareEnabled)"
Set-MpPreference -MAPSReporting Disabled -SubmitSamplesConsent NeverSend -DisableBlockAtFirstSeen $true -DisableBehaviorMonitoring $false -ErrorAction SilentlyContinue
Get-WinEvent -LogName 'Microsoft-Windows-Windows Defender/Operational' -MaxEvents 12 -ErrorAction SilentlyContinue |
  Where-Object { $_.Id -in @(1116,1117,5001,5000) } | ForEach-Object {
    SbLog "=== $($_.Id) $($_.TimeCreated) ==="
    SbLog ($_.Message -replace "`r?`n", ' ; ')
  }
Get-ChildItem 'C:\Users\user\Downloads' -Filter '360*' -ErrorAction SilentlyContinue | ForEach-Object { SbLog "FILE: $($_.FullName) $($_.Length)" }
