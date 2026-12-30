Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class W32 {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, StringBuilder title);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
"@
$dlg = [IntPtr]::Zero
$cb = [W32+EnumProc]{
  param($h, $l)
  $cls = New-Object System.Text.StringBuilder 256
  $txt = New-Object System.Text.StringBuilder 512
  [W32]::GetClassName($h, $cls, 256) | Out-Null
  [W32]::GetWindowText($h, $txt, 512) | Out-Null
  if ($txt.ToString() -eq '确认卸载') { $script:dlg = $h; return $false }
  return $true
}
# Need GetClassName/GetWindowText in W32
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class W32Text {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
}
"@
$cb = [W32+EnumProc]{
  param($h, $l)
  $cls = New-Object System.Text.StringBuilder 256
  $txt = New-Object System.Text.StringBuilder 512
  [W32Text]::GetClassName($h, $cls, 256) | Out-Null
  [W32Text]::GetWindowText($h, $txt, 512) | Out-Null
  if ($txt.ToString() -eq '确认卸载') { $script:dlg = $h; return $false }
  return $true
}
[W32]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
SbLog "dlg=$dlg"
if ($dlg -ne [IntPtr]::Zero) {
  $child = [IntPtr]::Zero
  while ($true) {
    $child = [W32]::FindWindowEx($dlg, $child, 'Button', $null)
    if ($child -eq [IntPtr]::Zero) { break }
    $r = New-Object W32+RECT
    [W32]::GetWindowRect($child, [ref]$r) | Out-Null
    SbLog "Child Button hwnd=$child rect=$($r.Left),$($r.Top),$($r.Right),$($r.Bottom)"
    $x = [int](($r.Left + $r.Right)/2); $y = [int](($r.Top + $r.Bottom)/2)
    Invoke-MouseClick $x $y | Out-Null
    Start-Sleep -Milliseconds 500
    break
  }
}
Start-Sleep -Seconds 20
Get-Process | Where-Object { $_.Path -match '2345|SoftMgr' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $r = $w.Current.BoundingRectangle
  if ($r.Width -gt 200 -and $w.Current.ClassName -ne 'HwndWrapper[RubbishCleaner;;fb95b3f8-9347-4567-b9ea-4f3d67188093]') {
    SbLog "TOPWIN pid=$($w.Current.ProcessId) cls=$($w.Current.ClassName) name=[$($w.Current.Name)] rect=$r"
  }
}
SbShot 'rb-16-unb.png' | Out-Null
Dump-ExternalWindows 'rb-16-ext.txt'
