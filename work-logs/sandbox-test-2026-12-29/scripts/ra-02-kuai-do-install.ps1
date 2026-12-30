$root = [System.Windows.Automation.AutomationElement]::RootElement
$win = $null
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.ClassName -eq 'XApplication_WndCls' -and $w.Current.Name -eq '快压') { $win = $w; break }
}
if (-not $win) { SbLog "installer window not found!"; return }
$r = $win.Current.BoundingRectangle
$bx = [int]($r.X + $r.Width * 0.5)
$by = [int]($r.Y + $r.Height * 0.787)
SbLog "Clicking quick install at $bx,$by (win rect $r)"
Invoke-MouseClick $bx $by | Out-Null
Start-Sleep -Seconds 15
SbShot 'ra-02-progress.png' | Out-Null

for ($i=0; $i -lt 10; $i++) {
  Start-Sleep -Seconds 5
  $p = Get-Process -Id 8776 -ErrorAction SilentlyContinue
  if (-not $p) { SbLog "installer process exited at iter $i"; break }
}
Dump-ExternalWindows 'ra-02-after-install-ext-uia.txt'
SbShot 'ra-02-after-install.png' | Out-Null

Get-ChildItem 'C:\Program Files','C:\Program Files (x86)' -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match 'kuai|kuaizip|2345' -or $_.Name -match '压缩' } | ForEach-Object {
  SbLog "INSTALL DIR: $($_.FullName)"
}
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
  Where-Object { $_.DisplayName -match '快压|KuaiZip|2345' } | ForEach-Object {
    SbLog "UNINST REG: [$($_.DisplayName)] publisher=[$($_.Publisher)] loc=[$($_.InstallLocation)] un=[$($_.UninstallString)]"
  }
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run','HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue | ForEach-Object {
  $_.PSObject.Properties | Where-Object { $_.Value -is [string] -and $_.Value -match 'kuai' } | ForEach-Object { SbLog "RUN KEY: $($_.Name) = $($_.Value)" }
}
