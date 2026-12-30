Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WinEnum12 {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int n);
}
"@
$rcProcs = Get-Process | Where-Object { $_.ProcessName -match 'RubbishCleaner' }
SbLog "RC procs: $($rcProcs | ForEach-Object { "$($_.Id):$($_.ProcessName)" })"
$rcPids = @($rcProcs | ForEach-Object { [uint32]$_.Id })
$cb = [WinEnum12+EnumProc]{
  param($h, $l)
  $pid2 = 0
  [WinEnum12]::GetWindowThreadProcessId($h, [ref]$pid2) | Out-Null
  if ($rcPids -contains $pid2) {
    $cls = New-Object System.Text.StringBuilder 256
    $txt = New-Object System.Text.StringBuilder 512
    [WinEnum12]::GetClassName($h, $cls, 256) | Out-Null
    [WinEnum12]::GetWindowText($h, $txt, 512) | Out-Null
    $vis = [WinEnum12]::IsWindowVisible($h)
    $owner = [WinEnum12]::GetWindow($h, 4)
    $el = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    $br = if ($el) { $el.Current.BoundingRectangle.ToString() } else { '?' }
    SbLog "RC HWND h=$h vis=$vis owner=$owner cls=$($cls.ToString()) txt=[$($txt.ToString())] rect=$br"
  }
  return $true
}
[WinEnum12]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null

Get-Process | Where-Object { $_.ProcessName -match 'Un_|nsu|2345|SoftMgr' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
# Kill stuck Un_B from earlier batch
Get-Process -Name 'Un_B','Un_A' -ErrorAction SilentlyContinue | ForEach-Object {
  SbLog "Killing leftover uninstaller $($_.ProcessName) pid=$($_.Id)"
  Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
}
Start-Sleep -Seconds 1
Select-RcTab '已安装软件' | Out-Null
Start-Sleep -Seconds 1
$ub = Find-RcElByName '卸载选中' $false 'ControlType.Button'
if ($ub) { SbLog "Uninstall button now: [$($ub.Current.Name)] en=$($ub.Current.IsEnabled)" }
$items = (Get-RcTopWins) | ForEach-Object { $_.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) }
foreach ($it in $items) {
  $sel = $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
  SbLog "ListItem [$($it.Current.Name)] selected=$($sel.Current.IsSelected)"
}
Dump-Rc 'rb-12-rc.txt'
SbShot 'rb-12-rc.png' | Out-Null
