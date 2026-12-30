$w = Get-RcTopWins | Select-Object -First 1
# Save the currently open Save dialog from RC window descendants
$desc = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
$fnBox = $null; $saveBtn = $null
foreach ($d in $desc) {
  $ct = $d.Current.ControlType.ProgrammaticName
  if ($ct -eq 'ControlType.ComboBox' -and $d.Current.Name -like '*文件名*') { $fnBox = $d }
  if ($ct -eq 'ControlType.Edit' -and $d.Current.Name -like '*文件名*') { $fnBox = $d }
  if ($ct -eq 'ControlType.Button' -and $d.Current.Name -like '保存*') { $saveBtn = $d }
}
SbLog "fnBox=$($null -ne $fnBox) saveBtn=$($null -ne $saveBtn)"
if ($fnBox) {
  try {
    $fnBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('C:\Sandbox\user-layer-export.json')
    SbLog "SetValue on filename box ok"
  } catch { SbLog "SetValue err: $($_.Exception.Message)" }
}
Start-Sleep -Milliseconds 500
if ($saveBtn) {
  $r = $saveBtn.Current.BoundingRectangle
  SbLog "save btn rect=$r"
  Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
}
Start-Sleep -Seconds 4
SbLog "export exists: $(Test-Path 'C:\Sandbox\user-layer-export.json')"
if (Test-Path 'C:\Sandbox\user-layer-export.json') {
  Copy-Item 'C:\Sandbox\user-layer-export.json' $SbOut -Force
  SbLog "content: $((Get-Content 'C:\Sandbox\user-layer-export.json' -Raw) -replace '\s+',' ')"
}

# Now delete ghostlnk* rule: scroll inner List's ScrollBar via RangeValuePattern to max
$w = Get-RcTopWins | Select-Object -First 1
$lists = @()
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.List' -and -not $d.Current.IsOffscreen) { $lists += $d }
}
SbLog "visible lists on settings: $($lists.Count)"
foreach ($lb in $lists) {
  try {
    foreach ($s in $lb.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($s.Current.ControlType.ProgrammaticName -eq 'ControlType.ScrollBar' -and $s.Current.Orientation -eq 0) {
        $rp = $s.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
        SbLog "scrollbar val=$($rp.Current.Value) max=$($rp.Current.Maximum)"
        if ($rp.Current.Maximum -gt 0) { $rp.SetValue($rp.Current.Maximum) }
      }
    }
  } catch { SbLog "scroll err: $($_.Exception.Message)" }
}
Start-Sleep -Seconds 2
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Text' -and $d.Current.Name -eq 'ghostlnk*' -and -not $d.Current.IsOffscreen) {
    $r = $d.Current.BoundingRectangle
    SbLog "found ghostlnk* now at $r"
    Invoke-MouseClick ([int]($r.X+15)) ([int]($r.Y+8)) | Out-Null
    break
  }
}
Start-Sleep -Seconds 2
Invoke-RcBtn '删除规则' $true | Out-Null
Start-Sleep -Seconds 3
$userFile = 'C:\ProgramData\RubbishCleaner\trust-table.json'
SbLog "user trust json after delete: $(if(Test-Path $userFile){(Get-Content $userFile -Raw) -replace '\s+',' '}else{'FILE GONE'})"
