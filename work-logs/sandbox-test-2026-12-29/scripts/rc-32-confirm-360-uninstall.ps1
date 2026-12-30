# Find 确认卸载 dialog by enum all root windows (not just RC pid) and click its 确定
$root = [System.Windows.Automation.AutomationElement]::RootElement
$found = $false
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($w.Current.Name -eq '确认卸载') {
        $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
        foreach ($b in $btns) {
            if ($b.Current.Name -eq '确定') {
                $r = $b.Current.BoundingRectangle
                Invoke-MouseClick ([int]($r.X + $r.Width/2)) ([int]($r.Y + $r.Height/2)) | Out-Null
                SbLog "Clicked 确定 on 确认卸载 at $(Get-Date -Format 'HH:mm:ss.fff')"
                $found = $true
            }
        }
    }
}
if (-not $found) {
    # fallback fixed coords from screenshot: displayed (1077,711) -> physical (1270,838)
    Invoke-MouseClick 1270 838 | Out-Null
    SbLog "Clicked fallback (1270,838) for 确定"
}

for ($k=0; $k -lt 24; $k++) {
    Start-Sleep -Seconds 5
    $status = ''
    foreach ($w in (Get-RcTopWins)) {
        $txts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        foreach ($t in $txts) {
            $r = $t.Current.BoundingRectangle
            if ($r.Y -gt 1220 -and $t.Current.Name.Length -gt 10 -and $r.Width -gt 300) { $status = $t.Current.Name }
        }
    }
    $extWins = @()
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
        $c = $w.Current
        if ($c.ClassName -eq 'ConsoleWindowClass' -or $c.ClassName -like 'Progman*' -or $c.Name -eq '') { continue }
        $r = $c.BoundingRectangle
        if ($r.Width -lt 100 -or $r.Height -lt 60) { continue }
        $rcPid = (Get-Process RubbishCleaner).Id
        if ($c.ProcessId -eq $rcPid -and $c.ClassName -ne '#32770') { continue }
        if ($c.ProcessId -eq $rcPid -and $c.ClassName -eq '#32770') { $extWins += "RC-DLG[$($c.Name) rect=$([int]$r.X),$([int]$r.Y),$([int]$r.Width)x$([int]$r.Height)]" }
        else { $extWins += "EXT[$($c.Name) pid=$($c.ProcessId) cls=$($c.ClassName) rect=$([int]$r.X),$([int]$r.Y),$([int]$r.Width)x$([int]$r.Height)]" }
    }
    $procs = @((Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '360|ZhuDongFangYu|uninst|Un_A|Un_B|Au_|wscreg' } | ForEach-Object { "$($_.ProcessName)($($_.Id))" }))
    SbLog ("[{0:N0}s] STATUS=[$status]`n   procs: $($procs -join ', ')`n   wins: $($extWins -join ' || ')")
    if ($k -in @(2, 6, 11, 18, 23)) { SbShot ("rc-32-t{0}.png" -f ($k*5)) }
}
$logDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\logs'
$latestLog = Get-ChildItem $logDir -Filter '*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Get-Content $latestLog.FullName -Tail 50 -Encoding UTF8 | ForEach-Object { SbLog "RCLOG: $_" }
