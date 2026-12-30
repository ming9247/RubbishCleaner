$bkDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\registry-backups'
$f = Get-ChildItem $bkDir -Filter '*.reg' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
SbLog "Target file: $($f.FullName)"
$unKey = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A1A1A1A1-1111-2222-3333-444444444444}'
if (Test-Path $unKey) { Remove-Item $unKey -Recurse -Force }

$psi = New-Object System.Diagnostics.ProcessStartInfo('reg.exe', "import `"$($f.FullName)`"")
$psi.UseShellExecute = $false
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $p = [System.Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEnd()
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit(15000)
    SbLog ("Exact psi from PowerShell: exit={0} elapsed={1}ms out=[{2}] err=[{3}]" -f $p.ExitCode, $sw.ElapsedMilliseconds, $out.Trim(), $err.Trim())
    SbLog "Key restored via exact psi = $(Test-Path $unKey)"
} catch {
    SbLog "Exact psi from PowerShell THREW: $($_.Exception.GetType().FullName): $($_.Exception.Message) inner=$($_.Exception.InnerException)"
}

# Check RC process environment PATH and injected 360 modules
$rc = Get-Process RubbishCleaner -ErrorAction SilentlyContinue | Select-Object -First 1
if ($rc) {
    SbLog "RC pid=$($rc.Id) path=$($rc.Path)"
    $mods = $rc.Modules | Where-Object { $_.ModuleName -match '360|safe|hook|qihoo|zhudong' -or $_.FileName -notlike 'C:\Windows\*' -and $_.FileName -notlike 'C:\Sandbox\*' } | ForEach-Object { $_.ModuleName + ' (' + $_.FileName + ')' }
    SbLog "RC non-Windows/Sandbox modules ($($mods.Count)): $($mods -join '; ')"
}
