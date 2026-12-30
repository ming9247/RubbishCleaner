SbLog "=== GROUND TRUTH: Services/drivers in registry with 360 in key or ImagePath ==="
foreach ($k in (Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Services' -ErrorAction SilentlyContinue)) {
    $ip = (Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue).ImagePath
    if ($k.PSChildName -match '360' -or [string]$ip -match '360') {
        $dn = (Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue).DisplayName
        $st = (Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue).Start
        SbLog "  REGSVC $($k.PSChildName) [$dn] Start=$st Img=$ip"
    }
}
SbLog "=== Running processes with path 360 ==="
foreach ($pr in (Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object { $_.ExecutablePath -match '360' })) {
    SbLog "  PROC $($pr.Name) pid=$($pr.ProcessId) path=$($pr.ExecutablePath)"
}

# Close RC modal dialogs
foreach ($w in (Get-RcTopWins)) {
    if ($w.Current.ClassName -eq '#32770') {
        $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
        SbLog "Closing RC dialog [$($w.Current.Name)] with $($btns.Count) btns"
        if ($btns.Count -gt 0) { Invoke-UiaEl $btns[0] | Out-Null }
    }
}
Start-Sleep -Milliseconds 500

Select-RcTab '启动项检测' | Out-Null
Start-Sleep -Milliseconds 500
Invoke-RcBtn '开始扫描' $true | Out-Null
$deadline = (Get-Date).AddSeconds(120)
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 4
    $stopBtn = Find-RcElByName '停止' $true 'ControlType.Button'
    $scanning = $false
    if ($stopBtn) { if ($stopBtn.Current.IsEnabled) { $scanning = $true } }
    if (-not $scanning) {
        # also check status text
        break
    }
}
Start-Sleep -Seconds 2

$wins = Get-RcTopWins
foreach ($w in $wins) {
    $txts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
    foreach ($t in $txts) {
        $r = $t.Current.BoundingRectangle
        if ($r.Y -gt 1220 -and $t.Current.Name.Length -gt 4) { SbLog "STATUS BAR: $($t.Current.Name)" }
        if ($r.Y -lt 260 -and $t.Current.Name -match '共|风险|疑似|残留|正常|发现') { SbLog "SUMMARY TEXT [$([int]$r.X),$([int]$r.Y)]: $($t.Current.Name)" }
    }
}

# Dump all list items with texts
$rowsOut = New-Object System.Collections.Generic.List[string]
$seenY = @{}
foreach ($w in $wins) {
    $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($el in $all) {
        $ct = $el.Current.ControlType.ProgrammaticName
        if ($ct -notin @('ControlType.ListItem', 'ControlType.DataItem')) { continue }
        $r = $el.Current.BoundingRectangle
        if ($r.Width -lt 100 -or $r.Height -lt 15) { continue }
        $key = "$([int]$r.Y)_$([int]$r.X)"
        if ($seenY.ContainsKey($key)) { continue }
        $seenY[$key] = $true
        $txts = $el.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @()
        foreach ($t in $txts) { if ($t.Current.Name) { $vals += ($t.Current.Name -replace '\s+', ' ') } }
        $line = "y=$([int]$r.Y) name=[$($el.Current.Name)] :: $($vals -join ' | ')"
        $rowsOut.Add($line)
        if ($line -match '360' -or $vals.Count -gt 0) {
            # log only 360 or suspicious to log; full list to file
        }
        if ($line -match '360') { SbLog "360 ROW: $line" }
    }
}
$rowsOut | Out-File (Join-Path $SbOut 'rc-26-startup-rows.txt') -Encoding utf8
SbLog "Total unique list rows on startup tab: $($rowsOut.Count)"
Dump-Rc 'rc-26-dump.txt' | Out-Null
