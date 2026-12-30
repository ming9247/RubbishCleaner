Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name ConsentPromptBehaviorAdmin -Value 0
try { Set-MpPreference -DisableRealtimeMonitoring $true -ErrorAction Stop; SbLog "Set-MpPreference RTM=false succeeded" } catch { SbLog "Set-MpPreference failed: $($_.Exception.Message)" }
$mp = Get-MpComputerStatus
SbLog "Defender RTP=$($mp.RealTimeProtectionEnabled) tamper=$($mp.IsTamperProtected)"
SbLog "ConsentPromptBehaviorAdmin=$((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System').ConsentPromptBehaviorAdmin)"
$r = Invoke-WebRequest -Uri 'https://www.baidu.com' -UseBasicParsing -TimeoutSec 10
SbLog "HTTP baidu=$($r.StatusCode)"
