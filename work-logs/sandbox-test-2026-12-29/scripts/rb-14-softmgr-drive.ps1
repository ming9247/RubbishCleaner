Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WU14 {
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '确认卸载') {
    $h = [IntPtr][int64]$w.Current.NativeWindowHandle
    [WU14]::SetWindowPos($h, [IntPtr]::Zero, 120, 160, 0, 0, 0x0041) | Out-Null
    Start-Sleep -Milliseconds 300
    foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $b.Current.Name -eq '确定') {
        $r = $b.Current.BoundingRectangle
        Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
        SbLog "Clicked 确定 on 确认卸载"
      }
    }
  }
}
Start-Sleep -Seconds 18
Get-Process | Where-Object { $_.Path -match '2345|SoftMgr' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
$idx = 0
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($pn -match 'Un_|nsu|Uninst' -or $w.Current.Name -match '卸载' -and $w.Current.ClassName -ne '#32770') {
    if ($w.Current.Name -like 'RubbishCleaner*') { continue }
    $r = $w.Current.BoundingRectangle
    SbLog "UNB WIN: pid=$wpid proc=$pn cls=$($w.Current.ClassName) name=[$($w.Current.Name)] rect=$r"
    if ($w.Current.ClassName -eq 'RCShadowWindow') { continue }
    $h = [IntPtr][int64]$w.Current.NativeWindowHandle
    [WU14]::ShowWindow($h, 9) | Out-Null
    [WU14]::MoveWindow($h, (60 + $idx * 50), (120 + $idx * 40), [int]$r.Width, [int]$r.Height, $true) | Out-Null
    [WU14]::SetWindowPos($h, [IntPtr]::new(-1), (60 + $idx * 50), (120 + $idx * 40), 0, 0, 0x0041) | Out-Null
    [WU14]::SetWindowPos($h, [IntPtr]::new(-2), (60 + $idx * 50), (120 + $idx * 40), 0, 0, 0x0043) | Out-Null
    $idx++
  }
}
Start-Sleep -Seconds 1
Dump-ExternalWindows 'rb-14-ext.txt'
SbShot 'rb-14-softmgr-unb.png' | Out-Null
