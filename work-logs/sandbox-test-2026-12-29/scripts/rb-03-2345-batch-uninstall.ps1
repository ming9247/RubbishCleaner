# Verify OpenProcess access on 2345 service processes vs normal process
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class OPCheck {
  [DllImport("kernel32.dll", SetLastError=true)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] public static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, System.Text.StringBuilder sb, ref uint size);
  [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
}
"@
foreach ($pidCheck in @(4996,908,5688, $PID)) {
  $pobj = Get-Process -Id $pidCheck -ErrorAction SilentlyContinue
  if (-not $pobj) { continue }
  $h = [OPCheck]::OpenProcess(0x1000, $false, [uint32]$pidCheck)
  $err = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
  $pathStr = ''
  if ($h -ne [IntPtr]::Zero) {
    $sb = New-Object System.Text.StringBuilder 1024
    $sz = [uint32]1024
    if ([OPCheck]::QueryFullProcessImageNameW($h, 0, $sb, [ref]$sz)) { $pathStr = $sb.ToString() }
    [OPCheck]::CloseHandle($h) | Out-Null
  }
  SbLog "OpenProcess(0x1000) pid=$pidCheck name=$($pobj.ProcessName) handle=$h lastErr=$err qpath=[$pathStr]"
}

# Select all 3 2345 rows in RC Apps list
Select-RcTab '已安装软件' | Out-Null
Set-RcSearchBox '2345' | Out-Null
Start-Sleep -Seconds 2
foreach ($w in (Get-RcTopWins)) {
  $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
  foreach ($it in $items) {
    try {
      $sp = $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
      if ($sp) { $sp.AddToSelection() }
    } catch { SbLog "sel err: $($_.Exception.Message)" }
  }
}
Start-Sleep -Seconds 2
$ub = Find-RcElByName '卸载选中' $false 'ControlType.Button'
SbLog "Batch uninstall button: [$($ub.Current.Name)] en=$($ub.Current.IsEnabled)"
SbShot 'rb-03-before-batch-btn.png' | Out-Null

Invoke-RcBtnMouse '卸载选中' $false | Out-Null
Start-Sleep -Seconds 3
Dump-Rc 'rb-03-confirm-uia.txt'
SbShot 'rb-03-confirm.png' | Out-Null

Invoke-DialogBtn '确认卸载' '确定' | Out-Null
SbLog "Confirmed batch uninstall of 3 2345 apps"
Start-Sleep -Seconds 18

Dump-ExternalWindows 'rb-03-after18s-ext.txt'
Get-Process | Where-Object { $_.Path -match '2345' -or $_.ProcessName -match '2345|Uninst' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
Get-CimInstance Win32_Service | Where-Object { $_.PathName -match '2345' -or $_.Name -match '2345' } | ForEach-Object {
  SbLog "SVC: $($_.Name) state=$($_.State) start=$($_.StartMode)"
}
Dump-Rc 'rb-03-rc-status.txt'
SbShot 'rb-03-after18s.png' | Out-Null
