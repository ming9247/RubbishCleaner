Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WinCheck {
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int max);
}
"@
$root = [System.Windows.Automation.AutomationElement]::RootElement
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($w in $wins) {
  if ($w.Current.ClassName -eq '#32770' -or $w.Current.Name -like '*关闭 Windows*') {
    $h = [IntPtr]$w.Current.NativeWindowHandle
    SbLog "DLGWIN pid=$($w.Current.ProcessId) hwnd=$h vis=$([WinCheck]::IsWindowVisible($h)) name=[$($w.Current.Name)] cls=$($w.Current.ClassName)"
  }
}
$p5128 = Get-Process -Id 5128 -ErrorAction SilentlyContinue
SbLog "pid5128 proc=$(if($p5128){$p5128.ProcessName}else{'GONE'})"

# Dismiss 关闭 Windows if visible: find its own descendants for 取消
foreach ($w in $wins) {
  if ($w.Current.Name -eq '关闭 Windows' -and [WinCheck]::IsWindowVisible([IntPtr]$w.Current.NativeWindowHandle)) {
    foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($b.Current.Name -eq '取消') { Invoke-UiaEl $b | Out-Null; SbLog "clicked cancel via UIA on 关闭 Windows" }
    }
  }
}

Select-RcTab '一致性报告' | Out-Null
Start-Sleep -Seconds 1

# Select service row via ListItem
$w = Get-RcTopWins | Select-Object -First 1
$items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($d in $items) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' -and $d.Current.Name -like '*RCOrphanSvc*') {
    SbLog "found service item name: $($d.Current.Name)"
    try { $d.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { Invoke-UiaEl $d | Out-Null }
    break
  }
}
Start-Sleep -Seconds 2
Dump-Rc 'p1-05-svc-detail-uia.txt'
SbShot 'p1-05-svc-detail.png'
Invoke-RcBtn '复制' $true | Out-Null
Start-Sleep -Seconds 1
SbLog "CLIPBOARD service cmd: $(Get-Clipboard -Raw)"

# Select issue row
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' -and $d.Current.Name -like '*RC测试*') {
    try { $d.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { Invoke-UiaEl $d | Out-Null }
    SbLog "selected issue row"
    break
  }
}
Start-Sleep -Seconds 2
Dump-Rc 'p1-05-issue-detail-uia.txt'
SbShot 'p1-05-issue-detail.png'
Invoke-RcBtn '复制' $true | Out-Null
Start-Sleep -Seconds 1
SbLog "CLIPBOARD issue advice: $(Get-Clipboard -Raw)"

# Export integrity CSV & HTML using index 1 (index 0 is top global toolbar)
foreach ($pair in @(@('导出 CSV','.csv'), @('导出 HTML','.html'))) {
  $matches = @()
  foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $d.Current.Name -eq $pair[0] -and $d.Current.IsEnabled) { $matches += $d }
  }
  SbLog "export btn count for $($pair[0]) = $($matches.Count)"
  if ($matches.Count -ge 2) { Invoke-UiaEl $matches[1] | Out-Null }
  Start-Sleep -Seconds 3
}
Get-ChildItem 'C:\Users\user\Desktop' -File | Where-Object { $_.LastWriteTime -gt (Get-Date).AddMinutes(-2) } | ForEach-Object {
  SbLog "NEW DESK FILE: $($_.Name) ($($_.Length)B)"
  Copy-Item $_.FullName $SbOut -Force
}
(New-Object -ComObject Shell.Application).Windows() | ForEach-Object { try { $_.Quit() } catch {} }
