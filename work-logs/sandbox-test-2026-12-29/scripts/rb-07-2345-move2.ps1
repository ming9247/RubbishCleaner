Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WPos {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '2345安全组件' -and [int]$w.Current.ProcessId -eq 10036) {
    $h = [IntPtr]$w.Current.NativeWindowHandle
    [WPos]::SetWindowPos($h, [IntPtr]::Zero, 40, 180, 0, 0, 0x0041) | Out-Null # SWP_NOSIZE | SWP_SHOWWINDOW
    SbLog "Moved 2345安全组件 to 40,180"
  }
}
Start-Sleep -Seconds 25

foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($pn -match 'Un_|Uninstall' -or $w.Current.Name -match '2345') {
    SbLog "TOPWIN: pid=$wpid proc=$pn name=[$($w.Current.Name)] rect=$($w.Current.BoundingRectangle)"
  }
}
Get-Process | Where-Object { $_.Path -match '2345' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path)"
}
SbShot 'rb-07-after25s.png' | Out-Null
