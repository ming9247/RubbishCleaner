Add-Type @"
using System;
using System.Runtime.InteropServices;
public class FgW2 {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '重要提醒' -and [int]$w.Current.ProcessId -eq 11600) {
    $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, '确定')))
    foreach ($b in $btns) {
      if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') {
        $r = $b.Current.BoundingRectangle
        SbLog "Clicking 确定 on 重要提醒 at $([int]($r.X+$r.Width/2)),$([int]($r.Y+$r.Height/2))"
        Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
      }
    }
  }
}
Start-Sleep -Seconds 15
SbShot 'rb-06-item1-progress.png' | Out-Null

foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '2345安全组件') {
    SbLog "2345安全组件 still open pid=$($w.Current.ProcessId) rect=$($w.Current.BoundingRectangle)"
    [FgW2]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null
  }
}
Start-Sleep -Seconds 2
SbShot 'rb-06-item2-front.png' | Out-Null

Get-Process | Where-Object { $_.Path -match '2345' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) title=[$($_.MainWindowTitle)]"
}
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($pn -match 'Un_|Uninstall' -or $w.Current.Name -match '2345.*(卸载|组件|卫士|管家|成功)') {
    SbLog "TOPWIN: pid=$wpid proc=$pn name=[$($w.Current.Name)] rect=$($w.Current.BoundingRectangle)"
  }
}
Dump-Rc 'rb-06-rc.txt'
