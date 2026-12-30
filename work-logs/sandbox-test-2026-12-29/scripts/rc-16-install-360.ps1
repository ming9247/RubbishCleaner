Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WC16 { [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); }
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.ClassName -eq 'ApplicationFrameWindow') {
    [WC16]::PostMessage([IntPtr][int64]$w.Current.NativeWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
  }
}
Start-Sleep -Seconds 1
Invoke-MouseClick 1278 800 | Out-Null
SbLog "Clicked 同意并安装"
Start-Sleep -Seconds 45
Get-Process | Where-Object { $_.ProcessName -match '360' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Dump-ExternalWindows 'rc-16-ext.txt'
SbShot 'rc-16-360-installed.png' | Out-Null
