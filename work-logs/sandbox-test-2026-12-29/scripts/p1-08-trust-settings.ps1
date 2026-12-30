Add-Type -AssemblyName System.Windows.Forms

# 1) Installed apps tab quick check
Select-RcTab '已安装软件' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '刷新列表' $true | Out-Null
Start-Sleep -Seconds 5
Set-RcSearchBox 'RC' | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'p1-08-apps-search-rc-uia.txt'
SbShot 'p1-08-apps-search.png'
Set-RcSearchBox '' | Out-Null

# 2) Settings: add namePattern blacklist ghostlnk*
Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 2

# ComboBox selection
$w = Get-RcTopWins | Select-Object -First 1
$combos = @()
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.ComboBox' -and -not $d.Current.IsOffscreen) { $combos += $d }
}
SbLog "visible combos in settings: $($combos.Count)"
if ($combos.Count -gt 0) {
  try { $combos[0].GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } catch {}
  Start-Sleep -Seconds 1
  # find ListItem 进程名通配
  $root = [System.Windows.Automation.AutomationElement]::RootElement
  $lis = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  foreach ($li in $lis) {
    if ($li.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' -and $li.Current.Name -eq '进程名通配') {
      $r = $li.Current.BoundingRectangle
      Invoke-MouseClick ([int]($r.X+30)) ([int]($r.Y+$r.Height/2)) | Out-Null
      SbLog "selected combo item 进程名通配"
      break
    }
  }
}
Start-Sleep -Seconds 1

# Edits on settings tab (visible): RuleValue, RuleNote
$edits = @()
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit' -and $d.Current.IsEnabled -and -not $d.Current.IsOffscreen -and $d.Current.BoundingRectangle.Width -gt 50) { $edits += $d }
}
SbLog "settings visible edits count: $($edits.Count)"
for ($i=0; $i -lt $edits.Count; $i++) { SbLog "edit#$i rect=$($edits[$i].Current.BoundingRectangle) val=$($edits[$i].GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)" }

# Set RuleValue & Note by bounding rect position (right side of form, below 规则值 label)
# Find Text labels 规则值 and 备注（可空）
$rvLabel = Find-RcElByName '规则值' $true 'ControlType.Text'
$noteLabel = Find-RcElByName '备注（可空）' $true 'ControlType.Text'
function Set-EditBelow($labelEl, [string]$val) {
  $lr = $labelEl.Current.BoundingRectangle
  $best = $null; $bestY = 99999
  $w = Get-RcTopWins | Select-Object -First 1
  foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($d.Current.ControlType.ProgrammaticName -ne 'ControlType.Edit') { continue }
    $r = $d.Current.BoundingRectangle
    if ($r.Y -gt $lr.Y -and $r.Y -lt ($lr.Y + 50) -and [math]::Abs($r.X - $lr.X) -lt 60) {
      if ($r.Y -lt $bestY) { $bestY = $r.Y; $best = $d }
    }
  }
  if ($best) { $best.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($val); SbLog "set edit below [$($labelEl.Current.Name)] => $val" }
  else { SbLog "no edit below [$($labelEl.Current.Name)]" }
}
Set-EditBelow $rvLabel 'ghostlnk*'
Set-EditBelow $noteLabel 'sandbox-test'

# Ensure 加入黑名单 checked
$cb = Find-RcElByName '加入黑名单（不勾选则加入白名单）' $true 'ControlType.CheckBox'
if ($cb) {
  $tp = $null
  if ($cb.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$tp)) {
    if ($tp.Current.ToggleState -ne 1) { $tp.Toggle(); SbLog "toggled blacklist checkbox ON" }
  }
}
Start-Sleep -Milliseconds 500
Invoke-RcBtn '新增规则' $true | Out-Null
Start-Sleep -Seconds 3
SbShot 'p1-08-rule-added.png'
Dump-Rc 'p1-08-rule-added-uia.txt'

# Rescan startup to check ghostlnk now blacklisted
Select-RcTab '启动项检测' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '开始扫描' $true | Out-Null
Start-Sleep -Seconds 12
Dump-Rc 'p1-08-startup-blacklisted-uia.txt'
Invoke-RcBtn '残留启动项' $false | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'p1-08-orphan-blacklisted-uia.txt'
SbShot 'p1-08-orphan-blacklisted.png'

# Export merged trust table JSON via SaveFileDialog
Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtnMouse '导出合并表（全部规则）' $true | Out-Null
Start-Sleep -Seconds 4
SbShot 'p1-08-save-dialog.png'
[System.Windows.Forms.SendKeys]::SendWait('C:\Sandbox\exported-trust.json')
Start-Sleep -Milliseconds 500
[System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
Start-Sleep -Seconds 4
SbLog "exported JSON exists: $(Test-Path 'C:\Sandbox\exported-trust.json')"
if (Test-Path 'C:\Sandbox\exported-trust.json') {
  Copy-Item 'C:\Sandbox\exported-trust.json' $SbOut -Force
  $j = Get-Content 'C:\Sandbox\exported-trust.json' -Raw | ConvertFrom-Json
  SbLog "JSON blacklist count=$($j.blacklist.Count) whitelist count=$($j.whitelist.Count)"
}
