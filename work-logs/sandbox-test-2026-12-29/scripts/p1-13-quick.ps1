$w = Get-RcTopWins | Select-Object -First 1
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and ($d.Current.Name -eq '保存(S)' -or $d.Current.Name -eq '保存')) {
    $r = $d.Current.BoundingRectangle
    SbLog "Clicking save dialog btn [$($d.Current.Name)] rect=$r"
    Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
    break
  }
}
Start-Sleep -Seconds 4
SbLog "export exists: $(Test-Path 'C:\Sandbox\user-layer-export.json')"
if (Test-Path 'C:\Sandbox\user-layer-export.json') {
  Copy-Item 'C:\Sandbox\user-layer-export.json' $SbOut -Force
  SbLog "content: $((Get-Content 'C:\Sandbox\user-layer-export.json' -Raw) -replace '\s+',' ')"
}

$w = Get-RcTopWins | Select-Object -First 1
foreach ($lb in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($lb.Current.ControlType.ProgrammaticName -ne 'ControlType.List' -or $lb.Current.IsOffscreen) { continue }
  foreach ($s in $lb.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($s.Current.ControlType.ProgrammaticName -eq 'ControlType.ScrollBar' -and $s.Current.Orientation -eq 1) {
      try {
        $rp = $s.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
        SbLog "vscrollbar val=$($rp.Current.Value) max=$($rp.Current.Maximum)"
        if ($rp.Current.Maximum -gt 0) { $rp.SetValue($rp.Current.Maximum) }
      } catch { SbLog "sb err: $($_.Exception.Message)" }
    }
  }
}
Start-Sleep -Seconds 2
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Text' -and $d.Current.Name -eq 'ghostlnk*' -and -not $d.Current.IsOffscreen) {
    $r = $d.Current.BoundingRectangle
    SbLog "found ghostlnk* at $r"
    Invoke-MouseClick ([int]($r.X+15)) ([int]($r.Y+8)) | Out-Null
    break
  }
}
Start-Sleep -Seconds 2
Invoke-RcBtn '删除规则' $true | Out-Null
Start-Sleep -Seconds 3
$userFile = 'C:\ProgramData\RubbishCleaner\trust-table.json'
SbLog "user trust json after delete: $(if(Test-Path $userFile){(Get-Content $userFile -Raw) -replace '\s+',' '}else{'FILE GONE'})"

# Re-test onboarding replay button via ScrollItemPattern
$btnGuide = Find-RcElByName '重新查看引导' $true 'ControlType.Button'
if ($btnGuide) {
  try { $btnGuide.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
  Start-Sleep -Seconds 1
  Invoke-RcBtn '重新查看引导' $true | Out-Null
  Start-Sleep -Seconds 2
  SbShot 'p1-13-onboarding-replay.png'
  Invoke-RcBtn '知道了，开始使用' $true | Out-Null
  SbLog "onboarding replay verified and dismissed"
}
