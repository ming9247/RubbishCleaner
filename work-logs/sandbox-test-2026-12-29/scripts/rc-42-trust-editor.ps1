$utPath = 'C:\ProgramData\RubbishCleaner\trust-table.json'
$hadUserTable = Test-Path $utPath
$utBackup = if ($hadUserTable) { [IO.File]::ReadAllBytes($utPath) } else { $null }
SbLog "Pre-existing user trust table = $hadUserTable"

Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 2

# Select 进程名 in ComboBox
$cb = $null
foreach ($w in (Get-RcTopWins)) {
    $cbs = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)))
    foreach ($c in $cbs) { $cb = $c; break }
}
if ($cb) {
    $r = $cb.Current.BoundingRectangle
    Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
    Start-Sleep -Milliseconds 800
    $itemFound = $false
    foreach ($w in (Get-RcTopWins)) {
        $lis = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
        foreach ($li in $lis) { if ($li.Current.Name -eq '进程名') { $lr = $li.Current.BoundingRectangle; Invoke-MouseClick ([int]($lr.X+20)) ([int]($lr.Y+$lr.Height/2)) | Out-Null; $itemFound = $true; break } }
    }
    SbLog "ComboBox 进程名 selected = $itemFound"
    Start-Sleep -Seconds 1
}

# Set RuleValueText
$edits = @()
foreach ($w in (Get-RcTopWins)) {
    $eds = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
    foreach ($e in $eds) { $edits += $e }
}
$edits = $edits | Sort-Object { $_.Current.BoundingRectangle.Y }
for ($i=0; $i -lt $edits.Count; $i++) {
    $vp = $edits[$i].GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    SbLog "Edit[$i] y=$($edits[$i].Current.BoundingRectangle.Y) val=[$($vp.Current.Value)]"
}
if ($edits.Count -ge 3) {
    $edits[1].GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('wmpnscfg')
    $edits[2].GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('sandbox-test-whitelist')
}

$addBtn = Find-RcElByName '新增规则' $true 'ControlType.Button'
$ar = $addBtn.Current.BoundingRectangle
Invoke-MouseClick ([int]($ar.X+$ar.Width/2)) ([int]($ar.Y+$ar.Height/2)) | Out-Null
Start-Sleep -Seconds 2
SbLog "User table exists after add = $(Test-Path $utPath)"
if (Test-Path $utPath) { SbLog "User table content: $((Get-Content $utPath -Raw -Encoding UTF8))" }

function Scan-And-LogWmp($label) {
    Select-RcTab '启动项检测' | Out-Null
    Start-Sleep -Seconds 1
    $scanB = Find-RcElByName '开始扫描' $true 'ControlType.Button'
    $sr = $scanB.Current.BoundingRectangle
    Invoke-MouseClick ([int]($sr.X+$sr.Width/2)) ([int]($sr.Y+$sr.Height/2)) | Out-Null
    Start-Sleep -Seconds 3
    $deadline = (Get-Date).AddSeconds(40)
    while ((Get-Date) -lt $deadline) {
        $sb = Find-RcElByName '停止' $true 'ControlType.Button'
        if ($sb -and -not $sb.Current.IsEnabled) { break }
        Start-Sleep -Seconds 1
    }
    Start-Sleep -Seconds 1
    foreach ($w in (Get-RcTopWins)) {
        $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
        foreach ($it in $items) {
            $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
            $vals = @(); foreach ($t in $txts) { $vals += $t.Current.Name }
            $j = $vals -join ' | '
            if ($j -match 'wmpnscfg') { SbLog "[$label] wmpnscfg: $j" }
        }
    }
}

Scan-And-LogWmp 'SAME SESSION after adding rule'
SbShot 'rc-42-same-session.png'

# Restart RC via graceful close
$rc = Get-Process RubbishCleaner | Select-Object -First 1
$rc.CloseMainWindow() | Out-Null
for ($i=0; $i -lt 10 -and -not $rc.HasExited; $i++) { Start-Sleep -Milliseconds 500 }
if (-not $rc.HasExited) { Stop-Process -Id $rc.Id -Force }
Start-Sleep -Seconds 2
Start-Process 'C:\Sandbox\RubbishCleaner.exe'
for ($i=0; $i -lt 30; $i++) {
    Start-Sleep -Seconds 1
    if ((Get-RcTopWins).Count -gt 0) { break }
}
Start-Sleep -Seconds 3
Scan-And-LogWmp 'AFTER RC RESTART'

# Cleanup: restore user table state
if ($hadUserTable) { [IO.File]::WriteAllBytes($utPath, $utBackup) } else { Remove-Item $utPath -Force -ErrorAction SilentlyContinue }
SbLog "Restored pre-test user trust table state (had=$hadUserTable)"
