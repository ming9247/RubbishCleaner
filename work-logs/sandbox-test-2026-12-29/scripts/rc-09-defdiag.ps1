$cs = Get-MpComputerStatus
SbLog "IsTamperProtected=$($cs.IsTamperProtected) RT=$($cs.RealTimeProtectionEnabled) TamperProtectionSource=$($cs.TamperProtectionSource)"
Get-WinEvent -LogName 'Microsoft-Windows-Windows Defender/Operational' -MaxEvents 30 -ErrorAction SilentlyContinue |
  Where-Object { $_.Id -in @(1116,1117,5007,1150,1151) } | Select-Object -First 10 | ForEach-Object {
    SbLog "EVENT $($_.Id) $($_.TimeCreated): $($_.Message -replace "`r?`n", ' | ')"
  }
try {
  Set-MpPreference -DisableRealtimeMonitoring $true -ErrorAction Stop
  SbLog "Set-MpPreference DisableRealtimeMonitoring succeeded"
} catch { SbLog "Set-MpPreference failed: $($_.Exception.Message)" }
Start-Sleep -Seconds 2
SbLog "After attempt RealTimeProtectionEnabled=$((Get-MpComputerStatus).RealTimeProtectionEnabled)"
