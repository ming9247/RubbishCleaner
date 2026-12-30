$btn = Find-RcElByName '确定' $false 'ControlType.Button'
if ($btn) {
  $r = $btn.Current.BoundingRectangle
  SbLog "Clicking 确定 at $([int]($r.X+$r.Width/2)),$([int]($r.Y+$r.Height/2))"
  Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
} else { SbLog "No 确定 button found" }
Start-Sleep -Seconds 20
Get-Process | Where-Object { $_.Path -match '2345|SoftMgr' -or $_.ProcessName -match 'Un_|Uninstall' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path) title=[$($_.MainWindowTitle)]"
}
SbShot 'rb-17-unb.png' | Out-Null
Dump-ExternalWindows 'rb-17-ext.txt'
