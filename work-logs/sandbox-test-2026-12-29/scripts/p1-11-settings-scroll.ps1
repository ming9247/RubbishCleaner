Invoke-RcBtn '最大化' $true | Out-Null
Start-Sleep -Seconds 1
Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 2

$w = Get-RcTopWins | Select-Object -First 1
# Scroll inner ListBox to bottom via ScrollPattern
foreach ($l in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($l.Current.ControlType.ProgrammaticName -eq 'ControlType.List') {
    try {
      $sp = $l.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
      if ($sp.Current.VerticallyScrollable) { $sp.SetVerticalScrollPercent(100); SbLog "List scroll set 100%" }
    } catch {}
  }
}
Start-Sleep -Seconds 2
# Refresh element collection after scroll realization
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Text' -and $d.Current.Name -eq 'ghostlnk*' -and -not $d.Current.IsOffscreen) {
    $r = $d.Current.BoundingRectangle
    SbLog "Clicking realized ghostlnk* at $($r.X),$($r.Y)"
    Invoke-MouseClick ([int]($r.X+15)) ([int]($r.Y+8)) | Out-Null
    break
  }
}
Start-Sleep -Seconds 2
Invoke-RcBtn '删除规则' $true | Out-Null
Start-Sleep -Seconds 3
$userFile = 'C:\ProgramData\RubbishCleaner\trust-table.json'
SbLog "user trust json after delete: $(if(Test-Path $userFile){(Get-Content $userFile -Raw) -replace '\s+',' '}else{'FILE GONE'})"

# Scroll settings outer page to bottom via ScrollItemPattern on 导出用户层 button then export
$targetBtn = Find-RcElByName '导出用户层' $true 'ControlType.Button'
if ($targetBtn) {
  try { $targetBtn.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
}
Start-Sleep -Seconds 1
Invoke-RcBtnMouse '导出用户层' $true | Out-Null
Start-Sleep -Seconds 4
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($dw in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($dw.Current.ClassName -eq '#32770') {
    SbLog "OPEN DIALOG: [$($dw.Current.Name)] pid=$($dw.Current.ProcessId)"
    if ($dw.Current.Name -like '*导出特征库*') {
      $desc = $dw.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
      foreach ($d in $desc) {
        if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit' -and $d.Current.Name -like '*文件名*') {
          $d.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('C:\Sandbox\user-layer-export.json')
          SbLog "SetValue filename ok: $($d.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)"
        }
      }
      Start-Sleep -Milliseconds 500
      foreach ($d in $desc) {
        if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $d.Current.Name -like '保存*') {
          $r = $d.Current.BoundingRectangle
          Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
          SbLog "Clicked 保存 button"
          break
        }
      }
    }
  }
}
Start-Sleep -Seconds 4
SbLog "user-layer-export.json exists: $(Test-Path 'C:\Sandbox\user-layer-export.json')"
if (Test-Path 'C:\Sandbox\user-layer-export.json') {
  Copy-Item 'C:\Sandbox\user-layer-export.json' $SbOut -Force
  SbLog "content: $((Get-Content 'C:\Sandbox\user-layer-export.json' -Raw) -replace '\s+',' ')"
}

# Test onboarding replay (scroll to 重新查看引导 via ScrollItemPattern)
$btnGuide = Find-RcElByName '重新查看引导' $true 'ControlType.Button'
if ($btnGuide) {
  try { $btnGuide.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
  Start-Sleep -Seconds 1
}
Invoke-RcBtnMouse '重新查看引导' $true | Out-Null
Start-Sleep -Seconds 2
SbShot 'p1-11-onboarding-replay.png'
Invoke-RcBtn '知道了，开始使用' $true | Out-Null
Start-Sleep -Seconds 1
