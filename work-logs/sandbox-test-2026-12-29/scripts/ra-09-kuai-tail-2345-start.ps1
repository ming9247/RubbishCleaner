SbLog "AppData kuaizip exists: $(Test-Path 'C:\Users\user\AppData\Roaming\kuaizip')"
if (Test-Path 'C:\Users\user\AppData\Roaming\kuaizip') {
  $kf = @(Get-ChildItem 'C:\Users\user\AppData\Roaming\kuaizip' -Recurse -File -Force -ErrorAction SilentlyContinue)
  SbLog "  kuaizip files=$($kf.Count) bytes=$(($kf | Measure-Object Length -Sum).Sum)"
}
foreach ($k in 'HKCU:\Software\KuaiZip','HKLM:\SOFTWARE\KuaiZip','HKLM:\SOFTWARE\WOW6432Node\KuaiZip') {
  SbLog "Reg $k exists: $(Test-Path $k)"
}

Select-RcTab '一致性报告' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '检查系统一致性' $true | Out-Null
Start-Sleep -Seconds 15
Dump-Rc 'ra-09-integrity-uia.txt'
SbShot 'ra-09-integrity.png' | Out-Null

# Launch 2345kantu installer
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name ConsentPromptBehaviorAdmin -Value 0 -ErrorAction SilentlyContinue
Start-Process -FilePath 'C:\Users\user\Downloads\sb\2345kantu.exe'
Start-Sleep -Seconds 15
Dump-ExternalWindows 'ra-09-2345-uia.txt'
Get-Process | Where-Object { $_.Path -like '*2345*' -or $_.MainWindowTitle -like '*2345*' -or $_.MainWindowTitle -like '*看图*' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
SbShot 'ra-09-2345-installer.png' | Out-Null
