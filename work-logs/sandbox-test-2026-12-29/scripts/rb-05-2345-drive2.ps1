Add-Type @"
using System;
using System.Runtime.InteropServices;
public class FgWin {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
}
"@

$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($w.Current.Name -eq '2345安全卫士' -and $pn -eq 'Un_A') {
    $r = $w.Current.BoundingRectangle
    [FgWin]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 500
    # Check '删除保存的个人配置' checkbox
    $cx = [int]($r.X + $r.Width * 0.071)
    $cy = [int]($r.Y + $r.Height * 0.933)
    SbLog "Clicking config delete checkbox at $cx,$cy"
    Invoke-MouseClick $cx $cy | Out-Null
    Start-Sleep -Seconds 1
    $bx = [int]($r.X + $r.Width * 0.372)
    $by = [int]($r.Y + $r.Height * 0.843)
    SbLog "Clicking 狠心卸载 at $bx,$by"
    Invoke-MouseClick $bx $by | Out-Null
  }
}
Start-Sleep -Seconds 12
SbShot 'rb-05-after-uninstall1-click.png' | Out-Null

# Bring 2345安全组件 window to front and dump
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '2345安全组件') {
    $r = $w.Current.BoundingRectangle
    SbLog "Bringing 2345安全组件 (pid=$($w.Current.ProcessId)) to front, rect=$r"
    [FgWin]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null
    [FgWin]::BringWindowToTop([IntPtr]$w.Current.NativeWindowHandle) | Out-Null
  }
}
Start-Sleep -Seconds 2
SbShot 'rb-05-uninstall2-front.png' | Out-Null

# Check RC current status and process list
Dump-Rc 'rb-05-rc.txt'
Get-Process | Where-Object { $_.Path -match '2345' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($pn -match 'Un_|Uninstall' -or $w.Current.Name -match '2345.*(卸载|组件|卫士|管家|成功)') {
    SbLog "TOPWIN: pid=$wpid proc=$pn name=[$($w.Current.Name)] rect=$($w.Current.BoundingRectangle)"
  }
}
