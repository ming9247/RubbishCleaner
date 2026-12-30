Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WP20 {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int X, int Y, int cx, int cy, uint flags);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '2345软件管家-卸载') {
    $h = [IntPtr][int64]$w.Current.NativeWindowHandle
    SbLog "Found window hwnd=$h class=$($w.Current.ClassName) rect=$($w.Current.BoundingRectangle)"
    [WP20]::SetWindowPos($h, [IntPtr]::new(-1), 0, 0, 0, 0, 0x0043) | Out-Null
    [WP20]::SetWindowPos($h, [IntPtr]::new(-2), 0, 0, 0, 0, 0x0043) | Out-Null
  }
}
Start-Sleep -Milliseconds 400
Invoke-MouseClick 1424 828 | Out-Null
Start-Sleep -Seconds 5
SbShot 'rb-20-step1.png' | Out-Null
