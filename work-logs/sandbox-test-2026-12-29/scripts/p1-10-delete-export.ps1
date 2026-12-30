Add-Type -AssemblyName System.Windows.Forms

Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 2
$w = Get-RcTopWins | Select-Object -First 1

# Find ghostlnk* text anywhere (including offscreen virtualized row) and ScrollIntoView
$found = $false
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Text' -and $d.Current.Name -eq 'ghostlnk*') {
    try { $d.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView(); SbLog "ScrollIntoView OK" } catch { SbLog "ScrollIntoView err: $($_.Exception.Message)" }
    Start-Sleep -Seconds 1
    $r = $d.Current.BoundingRectangle
    SbLog "ghostlnk* rect after scroll: $r off=$($d.Current.IsOffscreen)"
    Invoke-MouseClick ([int]($r.X+15)) ([int]($r.Y+8)) | Out-Null
    $found = $true
    break
  }
}
SbLog "found ghostlnk* text: $found"
Start-Sleep -Seconds 2
Invoke-RcBtn '删除规则' $true | Out-Null
Start-Sleep -Seconds 3
$userFile = 'C:\ProgramData\RubbishCleaner\trust-table.json'
SbLog "user trust json after delete: $(if(Test-Path $userFile){(Get-Content $userFile -Raw) -replace '\s+',' '}else{'FILE GONE'})"
Dump-Rc 'p1-10-after-delete-uia.txt'

# Export user layer via SaveFileDialog with explicit mouse focus on filename field
Invoke-RcBtnMouse '导出用户层' $true | Out-Null
Start-Sleep -Seconds 4
$root = [System.Windows.Automation.AutomationElement]::RootElement
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($dw in $wins) {
  if ($dw.Current.ClassName -eq '#32770') {
    SbLog "DIALOG CANDIDATE hwnd=$($dw.Current.NativeWindowHandle) pid=$($dw.Current.ProcessId) name=[$($dw.Current.Name)]"
    if ($dw.Current.Name -like '*导出*' -or $dw.Current.Name -like '*另存*' -or $dw.Current.Name -like '*Save*') {
      $desc = $dw.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
      $fnEdit = $null; $saveBtn = $null
      foreach ($d in $desc) {
        if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit' -and $d.Current.Name -like '*文件名*') { $fnEdit = $d }
        if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $d.Current.Name -like '保存*') { $saveBtn = $d }
      }
      if (-not $fnEdit) {
        # fallback: last Edit or Edit inside ComboBox
        foreach ($d in $desc) { if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit' -and $d.Current.BoundingRectangle.Y -gt 400) { $fnEdit = $d } }
      }
      if ($fnEdit) {
        $r = $fnEdit.Current.BoundingRectangle
        Invoke-MouseClick ([int]($r.X+30)) ([int]($r.Y+$r.Height/2)) | Out-Null
        Start-Sleep -Milliseconds 300
        [System.Windows.Forms.SendKeys]::SendWait('^a')
        $fnEdit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('C:\Sandbox\user-layer-export.json')
        SbLog "filename now: $($fnEdit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)"
      }
      Start-Sleep -Milliseconds 500
      if ($saveBtn) {
        $r = $saveBtn.Current.BoundingRectangle
        Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
        SbLog "clicked save btn"
      }
    }
  }
}
Start-Sleep -Seconds 4
SbLog "export file exists: $(Test-Path 'C:\Sandbox\user-layer-export.json')"
if (Test-Path 'C:\Sandbox\user-layer-export.json') { Copy-Item 'C:\Sandbox\user-layer-export.json' $SbOut -Force }
SbShot 'p1-10-end.png'
