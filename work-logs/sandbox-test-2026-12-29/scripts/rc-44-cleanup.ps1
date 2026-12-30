$unKey = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A1A1A1A1-1111-2222-3333-444444444444}'
if (Test-Path $unKey) { Remove-Item $unKey -Recurse -Force }
$rbDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\registry-backups'
Remove-Item "$rbDir\orphan-{A1A1A1A1*" -Force -ErrorAction SilentlyContinue
$sbBk = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\backups'
Remove-Item "$sbBk\RubbishCleaner-启动项备份-20260101*" -Force -ErrorAction SilentlyContinue
SbLog "Cleanup done: unKey exists=$(Test-Path $unKey), rbFiles=$((Get-ChildItem $rbDir -Filter '*.reg' -ErrorAction SilentlyContinue).Count), sbBkFiles=$((Get-ChildItem $sbBk -Filter '*.reg' -ErrorAction SilentlyContinue).Count)"
SbLog "ProgramData trust-table exists=$(Test-Path 'C:\ProgramData\RubbishCleaner\trust-table.json')"
