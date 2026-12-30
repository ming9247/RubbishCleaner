# Dismiss the late 卸载程序已结束 modal
Invoke-DialogBtn '卸载程序已结束' '确定' | Out-Null
Start-Sleep -Seconds 1

$t = 'C:\Users\user\AppData\Local\Temp\uninst.exe'
SbLog "Temp root uninst.exe exists: $(Test-Path $t)"
if (Test-Path $t) {
  $fi = Get-Item $t -Force
  SbLog "Temp uninst.exe size=$($fi.Length) lastWrite=$($fi.LastWriteTime) signer=$((Get-AuthenticodeSignature $t).SignerCertificate.Subject)"
}
Get-ChildItem 'C:\Users\user\AppData\Local\Temp' -Force -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 15 | ForEach-Object {
  SbLog "TEMP ENTRY: $($_.Name) type=$($_.PSIsContainer) size=$($_.Length) lw=$($_.LastWriteTime)"
}
# Empty subdirs left in 快压
$kd = 'C:\Users\user\AppData\Roaming\快压'
if (Test-Path $kd) {
  Get-ChildItem $kd -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { SbLog "KUAI REMAINING: $($_.FullName) (container=$($_.PSIsContainer))" }
}
# Check uninstall-snapshots dir content
$snapDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\uninstall-snapshots'
Get-ChildItem $snapDir -ErrorAction SilentlyContinue | ForEach-Object {
  SbLog "SNAP FILE: $($_.Name) ($($_.Length)B)"
  $j = Get-Content $_.FullName -Raw | ConvertFrom-Json
  SbLog "  snap SoftwareName=$($j.softwareName) installLocation=$($j.installLocation) fileCount=$($j.fileCount) rootPaths=$($j.rootPaths -join ';')"
}
# Run registry orphan scan now
Select-RcTab '残留扫描' | Out-Null
Start-Sleep -Seconds 1
Invoke-RcBtn '扫描注册表残留' $true | Out-Null
Start-Sleep -Seconds 20
Dump-Rc 'ra-08-reg-scan-uia.txt'
SbShot 'ra-08-reg-scan.png' | Out-Null
