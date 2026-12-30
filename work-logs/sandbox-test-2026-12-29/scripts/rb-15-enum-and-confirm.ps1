Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class WE15 {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
"@
$targets = @()
$cb = [WE15+EnumProc]{
  param($h, $l)
  $pid2 = 0
  [WE15]::GetWindowThreadProcessId($h, [ref]$pid2) | Out-Null
  $cls = New-Object System.Text.StringBuilder 256
  $txt = New-Object System.Text.StringBuilder 512
  [WE15]::GetClassName($h, $cls, 256) | Out-Null
  [WE15]::GetWindowText($h, $txt, 512) | Out-Null
  $vis = [WE15]::IsWindowVisible($h)
  $rcPids = @(Get-RcPids)
  if ($txt.ToString() -match '卸载|软件管家' -or ($rcPids -contains [int]$pid2 -and $cls.ToString() -eq '#32770')) {
    $el = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    $br = if ($el) { $el.Current.BoundingRectangle.ToString() } else { 'no-el' }
    SbLog "ENUM h=$h vis=$vis pid=$pid2 cls=$($cls.ToString()) txt=[$($txt.ToString())] uiaName=[$($el.Current.Name)] rect=$br"
    if ($vis -and $txt.ToString() -eq '确认卸载') { $script:targets += $el }
  }
  return $true
}
[WE15]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
foreach ($el in $targets) {
  $h = [IntPtr][int64]$el.Current.NativeWindowHandle
  [WE15]::SetWindowPos($h, [IntPtr]::new(-1), 120, 160, 0, 0, 0x0041) | Out-Null
  Start-Sleep -Milliseconds 500
  foreach ($b in $el.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') {
      SbLog "  modal btn: [$($b.Current.Name)] rect=$($b.Current.BoundingRectangle)"
      if ($b.Current.Name -eq '确定') {
        $r = $b.Current.BoundingRectangle
        Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
        SbLog "  CLICKED 确定"
      }
    }
  }
}
Start-Sleep -Seconds 18
Get-Process | Where-Object { $_.Path -match '2345|SoftMgr' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
SbShot 'rb-15-after-ok.png' | Out-Null
Dump-ExternalWindows 'rb-15-ext.txt'
