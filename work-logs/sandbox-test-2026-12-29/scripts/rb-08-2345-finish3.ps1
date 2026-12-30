Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WPos2 {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($w.Current.Name -eq '2345安全卫士' -and $pn -eq 'Un_A') {
    $r = $w.Current.BoundingRectangle
    $bx = [int]($r.X + $r.Width * 0.5)
    $by = [int]($r.Y + $r.Height * 0.838)
    SbLog "Clicking 完成 on 2345安全卫士 final screen at $bx,$by"
    Invoke-MouseClick $bx $by | Out-Null
  }
  if ($pn -eq 'Un_B') {
    $h = [IntPtr]$w.Current.NativeWindowHandle
    [WPos2]::SetWindowPos($h, [IntPtr]::Zero, 40, 180, 0, 0, 0x0040) | Out-Null
    SbLog "Moved Un_B window [$($w.Current.Name)] to 40,180 rect=$($w.Current.BoundingRectangle)"
  }
}
Start-Sleep -Seconds 8
SbLog "Un_A still running: $($null -ne (Get-Process -Name 'Un_A' -ErrorAction SilentlyContinue))"
SbLog "Un_B still running: $($null -ne (Get-Process -Name 'Un_B' -ErrorAction SilentlyContinue))"
Dump-ExternalWindows 'rb-08-ext.txt'
SbShot 'rb-08-unb-visible.png' | Out-Null
