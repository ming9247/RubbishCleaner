# Close leftover http link picker & old online installer
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WClose {
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -like '选择一个应用*' -or $w.Current.ClassName -eq 'ApplicationFrameWindow' -and $w.Current.ProcessId -ne 3228) {
    [WClose]::PostMessage([IntPtr][int64]$w.Current.NativeWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
  }
}
Get-Process -Name '360safe','AgreementViewer' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*Downloads*' -or $_.ProcessName -eq 'AgreementViewer' } | ForEach-Object {
  $_.CloseMainWindow() | Out-Null
}
Start-Sleep -Seconds 2
$p = 'C:\Users\user\Downloads\sb\360setup-full.exe'
SbLog "Pushed size: $((Get-Item $p).Length)"
Start-Process $p
Start-Sleep -Seconds 12
Get-Process | Where-Object { $_.ProcessName -match '360|setup' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Dump-ExternalWindows 'rc-04-ext.txt'
SbShot 'rc-04-full360.png' | Out-Null
