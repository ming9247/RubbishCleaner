# Dismiss onboarding modal if present
Invoke-DialogBtn '风险分' '知道了，开始使用' | Out-Null
Start-Sleep -Seconds 1
Invoke-DialogBtn '知道' '知道了，开始使用' | Out-Null
Start-Sleep -Seconds 1

# Check what the 1 orphan startup item is
Invoke-RcBtn '残留启动项' $false | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'ra-04-orphan-uia.txt'
SbShot 'ra-04-orphan.png' | Out-Null

# Scheduled tasks & services related to kuai
Get-ScheduledTask -ErrorAction SilentlyContinue | ForEach-Object {
  $t = $_
  $acts = ($t.Actions | ForEach-Object { "$($_.Execute) $($_.Arguments)" }) -join '; '
  if ($acts -match 'kuai|快压' -or $t.TaskName -match 'kuai|快压') {
    SbLog "TASK: $($t.TaskPath)$($t.TaskName) state=$($t.State) actions=$acts"
  }
}
Get-CimInstance Win32_Service | Where-Object { $_.PathName -match 'kuai|快压' -or $_.DisplayName -match '快压' } | ForEach-Object {
  SbLog "SVC: $($_.Name) state=$($_.State) start=$($_.StartMode) path=$($_.PathName)"
}

# Installed apps tab
Select-RcTab '已安装软件' | Out-Null
Start-Sleep -Seconds 2
SbShot 'ra-04-apps-initial.png' | Out-Null
Dump-Rc 'ra-04-apps-initial-uia.txt'

Set-RcSearchBox '快压' | Out-Null
Start-Sleep -Seconds 3
Dump-Rc 'ra-04-apps-search-uia.txt'
SbShot 'ra-04-apps-search.png' | Out-Null
