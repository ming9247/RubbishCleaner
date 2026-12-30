SbLog "exe exists: $(Test-Path 'C:\Sandbox\RubbishCleaner.exe') size=$((Get-Item 'C:\Sandbox\RubbishCleaner.exe').Length)"

# 1. Startup orphans & blacklist fake system name
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
Set-ItemProperty -Path $runKey -Name 'RCGhostRun' -Value '"C:\NoSuchDir\rc-ghost.exe" /start'
Set-ItemProperty -Path $runKey -Name 'svch0st' -Value '"C:\NoSuchDir\svch0st.exe"'
$startupDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup'
New-Item -ItemType Directory -Force -Path $startupDir | Out-Null
$ws = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut((Join-Path $startupDir 'RCGhostLink.lnk'))
$lnk.TargetPath = 'C:\NoSuchDir\ghostlnk.exe'
$lnk.Save()
SbLog "desktop.ini exists in Startup: $(Test-Path (Join-Path $startupDir 'desktop.ini'))"

# 2. File leftover (orphan uninstaller) + dead startup target dir
$loDir = 'C:\Program Files\RCGhostLeftover'
New-Item -ItemType Directory -Force -Path $loDir | Out-Null
Copy-Item 'C:\Windows\System32\notepad.exe' (Join-Path $loDir 'unins000.exe') -Force
Set-Content (Join-Path $loDir 'unins000.dat') 'test leftover' -Encoding ASCII
$deadDir = 'C:\Program Files\RCDeadDir'
New-Item -ItemType Directory -Force -Path $deadDir | Out-Null
Set-Content (Join-Path $deadDir 'readme.txt') 'dir remains, exe missing' -Encoding ASCII
Set-ItemProperty -Path $runKey -Name 'RCDeadDirEntry' -Value '"C:\Program Files\RCDeadDir\missing-app.exe"'

# 3. MSI orphan Uninstall key + non-MSI decoy with missing InstallLocation
$uRoot = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'
$msiKey = Join-Path $uRoot '{11111111-2222-3333-4444-555555555555}'
New-Item -Path $msiKey -Force | Out-Null
Set-ItemProperty -Path $msiKey -Name 'DisplayName' -Value 'RC测试-MSI孤儿卸载项'
Set-ItemProperty -Path $msiKey -Name 'WindowsInstaller' -Value 1 -Type DWord
Set-ItemProperty -Path $msiKey -Name 'UninstallString' -Value 'MsiExec.exe /X{11111111-2222-3333-4444-555555555555}'
$decoyKey = Join-Path $uRoot 'RCNonMsiOrphan'
New-Item -Path $decoyKey -Force | Out-Null
Set-ItemProperty -Path $decoyKey -Name 'DisplayName' -Value 'RC测试-非MSI卸载残留项'
Set-ItemProperty -Path $decoyKey -Name 'UninstallString' -Value 'C:\NoSuchDir\uninst.exe'
Set-ItemProperty -Path $decoyKey -Name 'InstallLocation' -Value 'C:\Program Files\RCMissingLoc\'

# 4. Orphan service (missing ImagePath outside Windows) + valid decoy service (existing exe outside Windows)
Copy-Item 'C:\Windows\System32\notepad.exe' 'C:\Sandbox\dummy-svc.exe' -Force
& sc.exe delete RCOrphanSvc 2>$null | Out-Null
& sc.exe create RCOrphanSvc 'binPath= C:\RCGhostSvc\ghostsvc.exe' 'start= demand' 'DisplayName= RC测试孤儿服务' | Out-Null
& sc.exe create RCValidSvc 'binPath= C:\Sandbox\dummy-svc.exe' 'start= demand' 'DisplayName= RC对照正常服务' | Out-Null
SbLog "RCOrphanSvc ImagePath=$((Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\RCOrphanSvc').ImagePath)"

# Launch fresh RubbishCleaner elevated on interactive desktop
Get-Process RubbishCleaner -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Process -FilePath 'C:\Sandbox\RubbishCleaner.exe' -WorkingDirectory 'C:\Sandbox'
Start-Sleep -Seconds 14
$procs = Get-Process RubbishCleaner -ErrorAction SilentlyContinue
foreach ($p in $procs) { SbLog "RC pid=$($p.Id) sess=$($p.SessionId) title=[$($p.MainWindowTitle)]" }
Dump-Rc 'p1-01-uia.txt'
SbShot 'p1-01a-before-onboarding.png'
Invoke-RcBtn '知道了，开始使用' $true
Start-Sleep -Seconds 2
SbShot 'p1-01b-main.png'
Dump-Rc 'p1-01b-uia.txt'
