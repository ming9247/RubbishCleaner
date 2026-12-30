Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WinApi3 {
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  if ($wpid -eq 10288 -or $w.Current.Name -like '*软件管家*卸载*') {
    $h = [IntPtr]$w.Current.NativeWindowHandle
    SbLog "Found window pid=$wpid name=[$($w.Current.Name)] cls=$($w.Current.ClassName) offscreen=$($w.Current.IsOffscreen) rect=$($w.Current.BoundingRectangle) hwnd=$h"
    [WinApi3]::ShowWindow($h, 9) | Out-Null # SW_RESTORE
    [WinApi3]::MoveWindow($h, 60, 150, 700, 500, $true) | Out-Null
    [WinApi3]::SetWindowPos($h, [IntPtr]::Zero, 60, 150, 0, 0, 0x0043) | Out-Null # NOSIZE|NOMOVE|NOACTIVATE|SHOWWINDOW? (0x43 = NOSIZE|NOZORDER? no 0x40 show, 0x1 nosize, 0x2 nomove)
  }
}
Start-Sleep -Seconds 2
SbShot 'rb-11-unb-shown.png' | Out-Null

# Check RC selection & search box state now
Select-RcTab '已安装软件' | Out-Null
Start-Sleep -Seconds 1
Dump-Rc 'rb-11-rc-apps.txt'
SbShot 'rb-11-rc-clean.png' | Out-Null
