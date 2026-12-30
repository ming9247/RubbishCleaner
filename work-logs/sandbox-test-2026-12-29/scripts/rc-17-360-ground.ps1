SbLog "360 dir exists: $(Test-Path 'C:\Program Files (x86)\360\360Safe')"
if (Test-Path 'C:\Program Files (x86)\360') {
  Get-ChildItem 'C:\Program Files (x86)\360' -Recurse -Depth 2 -ErrorAction SilentlyContinue | Select-Object -First 30 | ForEach-Object { SbLog "  FS: $($_.FullName)" }
}
Get-ItemProperty 'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
  Where-Object { $_.DisplayName -match '360' -or $_.InstallLocation -match '360' -or $_.UninstallString -match '360' } | ForEach-Object {
    SbLog "REG APP: [$($_.DisplayName)] un=[$($_.UninstallString)] loc=[$($_.InstallLocation)]"
  }
Get-CimInstance Win32_Service | Where-Object { $_.PathName -match '360' } | ForEach-Object { SbLog "SVC: $($_.Name) state=$($_.State) path=$($_.PathName)" }
Get-ChildItem 'C:\Program Files (x86)' -Directory -ErrorAction SilentlyContinue | ForEach-Object { SbLog "PF86 DIR: $($_.Name)" }
Get-WinEvent -LogName 'Microsoft-Windows-Windows Defender/Operational' -MaxEvents 5 -ErrorAction SilentlyContinue | ForEach-Object { SbLog "DEF EVT $($_.Id) $($_.TimeCreated): $($_.Message.Substring(0, [Math]::Min(200, $_.Message.Length)))" }
Get-WinEvent -LogName 'Application' -MaxEvents 15 -ErrorAction SilentlyContinue | Where-Object { $_.LevelDisplayName -eq '错误' -or $_.ProviderName -match 'Error' } | ForEach-Object { SbLog "APP ERR: $($_.ProviderName) $($_.Message.Substring(0, [Math]::Min(250, $_.Message.Length)))" }
Get-ChildItem "$env:APPDATA\Microsoft\Windows\Recent" -Filter '*.lnk' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 5 | ForEach-Object { SbLog "RECENT: $($_.Name) $($_.LastWriteTime)" }
# Check temp extraction dirs of 360
Get-ChildItem $env:TEMP -Directory -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 10 | ForEach-Object { SbLog "TEMP DIR: $($_.FullName) mtime=$($_.LastWriteTime)" }
