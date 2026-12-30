New-Item -ItemType Directory -Force -Path 'C:\Sandbox' | Out-Null
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name ConsentPromptBehaviorAdmin -Value 0 -ErrorAction SilentlyContinue
powercfg /change monitor-timeout-ac 0 | Out-Null
powercfg /change standby-timeout-ac 0 | Out-Null
reg add "HKCU\Control Panel\Desktop" /v ScreenSaveActive /t REG_SZ /d 0 /f | Out-Null
try { Set-MpPreference -DisableRealtimeMonitoring $true -ErrorAction Stop; SbLog "defender RTM disabled ok" } catch { SbLog "defender Set-MpPreference err: $($_.Exception.Message)" }
$mp = Get-MpComputerStatus
SbLog "defender RTP=$($mp.RealTimeProtectionEnabled) tamper=$($mp.IsTamperProtected) AMService=$($mp.AMServiceEnabled)"
SbLog "uac consent=$((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System').ConsentPromptBehaviorAdmin)"
SbLog "explorer procs: $((Get-Process explorer -ErrorAction SilentlyContinue | Measure-Object).Count)"
SbLog "uninstall entries count: $((Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Measure-Object).Count)"
SbLog "services count: $((Get-Service | Measure-Object).Count)"
try { $r = Invoke-WebRequest -Uri 'https://www.baidu.com' -UseBasicParsing -TimeoutSec 10; SbLog "net baidu status=$($r.StatusCode)" } catch { SbLog "net err: $($_.Exception.Message)" }
Dump-Rc 'p0-prep-uia.txt'
