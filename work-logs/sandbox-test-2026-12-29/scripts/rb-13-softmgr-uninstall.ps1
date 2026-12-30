Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WU13 {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
  [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr hWnd);
}
"@
$HWND_TOPMOST = [IntPtr]::new(-1)
$HWND_NOTOPMOST = [IntPtr]::new(-2)

function Get-MyModal([string]$titleLike) {
  $rcPids = @(Get-RcPids)
  foreach ($w in ([System.Windows.Automation.AutomationElement]::RootElement).FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($rcPids -contains [int]$w.Current.ProcessId -and $w.Current.ClassName -eq '#32770') {
      if (-not $titleLike -or $w.Current.Name -like "*$titleLike*") { return $w }
    }
  }
  return $null
}
function Show-ModalFront($w) {
  $h = [IntPtr]$w.Current.NativeWindowHandle
  [WU13]::ShowWindow($h, 5) | Out-Null
  [WU13]::SetWindowPos($h, $HWND_TOPMOST, 120, 160, 0, 0, 0x0041) | Out-Null
  [WU13]::SetWindowPos($h, $HWND_NOTOPMOST, 120, 160, 0, 0, 0x0043) | Out-Null
}
function Click-ModalBtn($w, [string]$btnName) {
  foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $b.Current.Name -eq $btnName -and $b.Current.IsEnabled) {
      $r = $b.Current.BoundingRectangle
      SbLog "Clicking [$($w.Current.Name)] button [$btnName] at $([int]($r.X+$r.Width/2)),$([int]($r.Y+$r.Height/2))"
      Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
      return $true
    }
  }
  SbLog "Button [$btnName] NOT found in [$($w.Current.Name)]"
  return $false
}

$mainWin = (Get-RcTopWins)[0]
$mainHwnd = [IntPtr][int64]$mainWin.Current.NativeWindowHandle
SbLog "Before dismissing modal: mainHwnd enabled=$([WU13]::IsWindowEnabled($mainHwnd))"
$m = Get-MyModal '批量卸载'
if ($m) {
  Show-ModalFront $m
  Start-Sleep -Milliseconds 500
  SbShot 'rb-13-hidden-modal-revealed.png' | Out-Null
  Click-ModalBtn $m '确定' | Out-Null
  Start-Sleep -Seconds 1
}
SbLog "After dismissing modal: mainHwnd enabled=$([WU13]::IsWindowEnabled($mainHwnd))"

Select-RcTab '已安装软件' | Out-Null
Set-RcSearchBox '软件管家' | Out-Null
Start-Sleep -Seconds 2
# Ensure only 软件管家 row selected
$rows = @()
foreach ($w in (Get-RcTopWins)) {
  foreach ($it in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))) {
    $rows += $it
  }
}
SbLog "ListItem count=$($rows.Count)"
foreach ($it in $rows) {
  $sel = $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
  if (-not $sel.Current.IsSelected) { $sel.AddToSelection() }
}
Start-Sleep -Milliseconds 500
$ub = Find-RcElByName '卸载选中' $false 'ControlType.Button'
SbLog "Uninstall btn: [$($ub.Current.Name)] en=$($ub.Current.IsEnabled)"
if (-not $ub.Current.IsEnabled) {
  # click row text directly
  foreach ($t in (Get-RcTopWins)[0].FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, '软件管家 - 2345')))) {
    $r = $t.Current.BoundingRectangle
    if ($r.Y -gt 150 -and $r.X -lt 200) { Invoke-MouseClick ([int]($r.X+15)) ([int]($r.Y+$r.Height/2)) | Out-Null; break }
  }
  Start-Sleep -Seconds 1
  $ub = Find-RcElByName '卸载选中' $false 'ControlType.Button'
  SbLog "Uninstall btn after row click: en=$($ub.Current.IsEnabled)"
}
Invoke-RcBtnMouse '卸载选中' $false | Out-Null
Start-Sleep -Seconds 1
$cf = $null
for ($i=0; $i -lt 10; $i++) {
  $cf = Get-MyModal '确认卸载'
  if ($cf) { break }
  Start-Sleep -Milliseconds 500
}
if ($cf) {
  Show-ModalFront $cf
  Start-Sleep -Milliseconds 400
  SbShot 'rb-13-confirm-dialog.png' | Out-Null
  Click-ModalBtn $cf '确定' | Out-Null
  SbLog "Confirmed solo uninstall of 软件管家 - 2345"
} else {
  SbLog "WARNING: 确认卸载 dialog did not appear"
}

Start-Sleep -Seconds 20
Get-Process | Where-Object { $_.Path -match '2345|SoftMgr' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
foreach ($w in ([System.Windows.Automation.AutomationElement]::RootElement).FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  $wpid = [int]$w.Current.ProcessId
  $proc = Get-Process -Id $wpid -ErrorAction SilentlyContinue
  $pn = if ($proc) { $proc.ProcessName } else { '?' }
  if ($pn -match 'Un_|nsu' -or $w.Current.Name -match '卸载|软件管家') {
    if ($wpid -in (Get-RcPids)) { continue }
    SbLog "EXT WIN: pid=$wpid proc=$pn cls=$($w.Current.ClassName) name=[$($w.Current.Name)] rect=$($w.Current.BoundingRectangle)"
  }
}
Dump-ExternalWindows 'rb-13-ext.txt'
SbShot 'rb-13-after-confirm.png' | Out-Null
