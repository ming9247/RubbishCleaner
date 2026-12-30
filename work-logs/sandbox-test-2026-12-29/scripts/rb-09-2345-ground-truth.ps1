$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($w.Current.Name -eq '2345安全卫士' -and $pn -eq 'Un_A') {
    $r = $w.Current.BoundingRectangle
    $bx = [int]($r.X + $r.Width * 0.371)
    $by = [int]($r.Y + $r.Height * 0.836)
    SbLog "Clicking 感谢使用，再见 at $bx,$by"
    Invoke-MouseClick $bx $by | Out-Null
  }
}
Start-Sleep -Seconds 8
SbLog "Un_A still running: $($null -ne (Get-Process -Name 'Un_A' -ErrorAction SilentlyContinue))"

# Ground truth after 2345 batch
Get-ChildItem 'C:\Program Files (x86)','C:\Program Files', "$env:APPDATA", "$env:LOCALAPPDATA", "$env:ProgramData" -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '2345|SoftMgr' } | ForEach-Object {
  $files = @(Get-ChildItem $_.FullName -Recurse -File -Force -ErrorAction SilentlyContinue)
  $sz = ($files | Measure-Object Length -Sum).Sum
  SbLog "LEFT DIR: $($_.FullName) files=$($files.Count) sizeMB=$([math]::Round($sz/1MB,1))"
  Get-ChildItem $_.FullName -Recurse -Filter '*ninst*.exe' -File -ErrorAction SilentlyContinue | ForEach-Object { SbLog "  LEFTOVER UNINSTALLER EXE: $($_.FullName)" }
}
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
  Where-Object { $_.DisplayName -match '2345|看图王' -or $_.UninstallString -match '2345' } | ForEach-Object {
    SbLog "LEFT UNINST REG: [$($_.DisplayName)] un=[$($_.UninstallString)] key=$($_.PSChildName)"
  }
Get-CimInstance Win32_Service | Where-Object { $_.Name -match '2345' -or $_.PathName -match '2345' } | ForEach-Object {
  $exe = $_.PathName -replace '^"([^"]+)".*','$1'
  SbLog "SVC: $($_.Name) state=$($_.State) start=$($_.StartMode) pathExists=$(Test-Path $exe) path=$($_.PathName)"
}
Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { ($_.Actions | Out-String) -match '2345|SoftMgr' } | ForEach-Object { SbLog "TASK: $($_.TaskName) state=$($_.State)" }
foreach ($rk in 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run','HKCU:\Software\Microsoft\Windows\CurrentVersion\Run') {
  $p = Get-ItemProperty $rk -ErrorAction SilentlyContinue
  if ($p) { $p.PSObject.Properties | Where-Object { $_.Value -is [string] -and $_.Value -match '2345' } | ForEach-Object { SbLog "RUN [$rk] $($_.Name) = $($_.Value)" } }
}
Get-ChildItem 'HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\PackageRepository' -ErrorAction SilentlyContinue | Out-Null
foreach ($k in 'HKCU:\Software\2345','HKLM:\Software\2345','HKLM:\SOFTWARE\WOW6432Node\2345','HKCU:\Software\2345Soft') {
  if (Test-Path $k) { SbLog "LEFT REG SOFTWARE KEY: $k" }
}

# Homepage hijack check: Edge shortcuts and policies
$wsh = New-Object -ComObject WScript.Shell
$lnkPaths = @(
  'C:\Users\user\Desktop\Microsoft Edge.lnk',
  'C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Microsoft Edge.lnk',
  'C:\Users\Public\Desktop\Microsoft Edge.lnk',
  'C:\Users\user\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\Microsoft Edge.lnk'
)
foreach ($lp in $lnkPaths) { if (Test-Path $lp) { SbLog "EDGE LNK $lp -> Target=$($wsh.CreateShortcut($lp).TargetPath) Args=$($wsh.CreateShortcut($lp).Arguments)" } }
foreach ($pk in 'HKCU:\Software\Policies\Microsoft\Edge','HKLM:\SOFTWARE\Policies\Microsoft\Edge') {
  if (Test-Path $pk) {
    $p = Get-ItemProperty $pk
    SbLog "EDGE POLICY $pk HomepageLocation=$($p.HomepageLocation) HomepageIsNewTabPage=$($p.HomepageIsNewTabPage)"
    if ($p.RestoreOnStartupURLs) { $p.RestoreOnStartupURLs.PSObject.Properties | Where-Object Name -notmatch '^PS' | ForEach-Object { SbLog "  RestoreOnStartupURL: $($_.Value)" } }
  }
}
Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice','HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice' -ErrorAction SilentlyContinue | ForEach-Object { SbLog "Default handler ProgId=$($_.ProgId)" }

# Refresh RC apps list
Select-RcTab '已安装软件' | Out-Null
Invoke-RcBtn '刷新列表' $true | Out-Null
Start-Sleep -Seconds 6
SbShot 'rb-09-rc-apps-after.png' | Out-Null
Dump-Rc 'rb-09-rc-apps-uia.txt'
