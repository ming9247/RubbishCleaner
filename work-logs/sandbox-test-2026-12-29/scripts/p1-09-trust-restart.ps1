Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WinPos {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@

# 1) Handle still-open SaveFileDialog via UIA directly
$root = [System.Windows.Automation.AutomationElement]::RootElement
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($w in $wins) {
  if ($w.Current.Name -like '*导出特征库*') {
    SbLog "Found save dialog: $($w.Current.Name) cls=$($w.Current.ClassName)"
    [WinPos]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 500
    $desc = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($d in $desc) {
      if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit' -and $d.Current.Name -like '*文件名*') {
        $d.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('C:\Sandbox\exported-trust.json')
        SbLog "Set filename via ValuePattern OK"
      }
    }
    Start-Sleep -Milliseconds 500
    foreach ($d in $desc) {
      if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $d.Current.Name -like '保存*') {
        $r = $d.Current.BoundingRectangle
        Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
        SbLog "Clicked save button via mouse"
        break
      }
    }
  }
}
Start-Sleep -Seconds 4
SbLog "exported JSON exists: $(Test-Path 'C:\Sandbox\exported-trust.json')"
if (Test-Path 'C:\Sandbox\exported-trust.json') {
  Copy-Item 'C:\Sandbox\exported-trust.json' $SbOut -Force
  $j = Get-Content 'C:\Sandbox\exported-trust.json' -Raw | ConvertFrom-Json
  SbLog "JSON keys: $(($j.PSObject.Properties.Name) -join ',') black=$($j.blacklist.Count) white=$($j.whitelist.Count)"
}

# 2) Restart RC and verify rule takes effect
Get-Process RubbishCleaner -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2
Start-Process -FilePath 'C:\Sandbox\RubbishCleaner.exe'
Start-Sleep -Seconds 18
Select-RcTab '启动项检测' | Out-Null
Invoke-RcBtn '开始扫描' $true | Out-Null
Start-Sleep -Seconds 12
Invoke-RcBtn '高风险' $true | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'p1-09-after-restart-highrisk-uia.txt'
SbShot 'p1-09-after-restart-highrisk.png'

# 3) Delete the user rule via Settings UI
Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 2
$w = Get-RcTopWins | Select-Object -First 1
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Text' -and $d.Current.Name -eq 'ghostlnk*' -and -not $d.Current.IsOffscreen) {
    $r = $d.Current.BoundingRectangle
    Invoke-MouseClick ([int]($r.X+15)) ([int]($r.Y+$r.Height/2)) | Out-Null
    SbLog "Selected user rule ghostlnk* in settings list"
    break
  }
}
Start-Sleep -Seconds 2
Invoke-RcBtn '删除规则' $true | Out-Null
Start-Sleep -Seconds 3
Dump-Rc 'p1-09-after-delete-rule-uia.txt'
$userFile = 'C:\ProgramData\RubbishCleaner\trust-table.json'
if (Test-Path $userFile) {
  SbLog "user trust json content: $(Get-Content $userFile -Raw)"
} else {
  SbLog "user trust json file removed"
}
