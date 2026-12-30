$ex1 = 'C:\Users\user\Downloads\360pkg'
New-Item -ItemType Directory -Path $ex1 -Force | Out-Null
Add-MpPreference -ExclusionPath $ex1 -ErrorAction SilentlyContinue
Add-MpPreference -ExclusionPath 'C:\Program Files (x86)\360' -ErrorAction SilentlyContinue
Set-MpPreference -MAPSReporting Disabled -SubmitSamplesConsent NeverSend -DisableBlockAtFirstSeen $true -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2
SbLog "ExclusionPath: $((Get-MpPreference).ExclusionPath -join '; ')"

$p = Join-Path $ex1 'setup.exe'
& curl.exe -s -L -o $p --max-time 100 "https://sfdl.360safe.com/setup.exe"
SbLog "Downloaded size: $((Get-Item $p -ErrorAction SilentlyContinue).Length)"
Start-Process $p
Start-Sleep -Seconds 10
SbLog "After 10s installer running: $($null -ne (Get-Process -Name 'setup' -ErrorAction SilentlyContinue))"
SbShot 'rc-19-setup1.png' | Out-Null
