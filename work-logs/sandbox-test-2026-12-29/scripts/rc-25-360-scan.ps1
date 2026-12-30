function Dump-UiaChildren($el, $depth, $maxDepth) {
    if ($null -eq $el -or $depth -gt $maxDepth) { return }
    $kids = $el.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($k in $kids) {
        $c = $k.Current
        $r = $c.BoundingRectangle
        SbLog ("  " * $depth + "$($c.ControlType.ProgrammaticName) | [$($c.Name)] | xy=($([int]$r.X),$([int]$r.Y),$([int]$r.Width)x$([int]$r.Height))")
        Dump-UiaChildren $k ($depth + 1) $maxDepth
    }
}

# Ground truth for 360
SbLog "=== GROUND TRUTH: 360 uninstall entries ==="
$uninstPaths = @('HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*')
foreach ($p in $uninstPaths) {
    Get-ItemProperty $p -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match '360' } | ForEach-Object {
        SbLog "  [$($_.PSChildName)] Name=$($_.DisplayName) | InstallLoc=$($_.InstallLocation) | Uninstall=$($_.UninstallString) | Quiet=$($_.QuietUninstallString)"
    }
}
SbLog "=== GROUND TRUTH: 360 services ==="
foreach ($svc in (Get-Service -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '360' -or $_.DisplayName -match '360' })) {
    $img = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$($svc.Name)" -ErrorAction SilentlyContinue).ImagePath
    $st = (Get-CimInstance Win32_Service -Filter "Name='$($svc.Name)'" -ErrorAction SilentlyContinue).ProcessId
    SbLog "  SVC $($svc.Name) [$($svc.DisplayName)] Status=$($svc.Status) StartType=$($svc.StartType) Pid=$st Img=$img"
}
SbLog "=== GROUND TRUTH: Run keys matching 360 ==="
$runPaths = @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce')
foreach ($rp in $runPaths) {
    $it = Get-ItemProperty $rp -ErrorAction SilentlyContinue
    if ($it) {
        foreach ($prop in $it.PSObject.Properties) {
            if ($prop.Name -notmatch '^PS' -and ($prop.Name -match '360' -or [string]$prop.Value -match '360')) {
                SbLog "  RUN $rp :: $($prop.Name) = $($prop.Value)"
            }
        }
    }
}
SbLog "=== GROUND TRUTH: Scheduled tasks matching 360 ==="
Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -match '360' -or $_.TaskPath -match '360' } | ForEach-Object {
    SbLog "  TASK $($_.TaskPath)$($_.TaskName) State=$($_.State) Actions=$(($_.Actions | ForEach-Object { $_.Execute + ' ' + $_.Arguments }) -join '; ')"
}

# Close RC leftover modal dialogs first
$rcRoot = Get-RcRoot
$okBtn = Find-RcElByName '确定' $false 'ControlType.Button'
if ($okBtn) {
    $r = $okBtn.Current.BoundingRectangle
    if ($r.Width -gt 0) { Invoke-MouseClick ([int]($r.X + $r.Width/2)) ([int]($r.Y + $r.Height/2)); Start-Sleep -Milliseconds 500; SbLog "Closed leftover modal dialog" }
}

# Go to 启动项检测 and click 开始扫描
$tabStartup = Find-RcElByName '启动项检测' $false 'ControlType.TabItem'
if ($tabStartup) { try { $tabStartup.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch {} }
Start-Sleep -Milliseconds 500
$scanBtn = Find-RcElByName '开始扫描' $false 'ControlType.Button'
if ($scanBtn) {
    try { $scanBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); SbLog "Clicked 开始扫描" } catch { SbLog "Invoke failed: $($_.Exception.Message)" }
}
Start-Sleep -Seconds 20
$deadline = (Get-Date).AddSeconds(90)
while ((Get-Date) -lt $deadline) {
    $stopBtn = Find-RcElByName '停止' $false 'ControlType.Button'
    $scanning = $false
    if ($stopBtn) { if ($stopBtn.Current.IsEnabled) { $scanning = $true } }
    if (-not $scanning) { break }
    Start-Sleep -Seconds 3
}
Start-Sleep -Seconds 3
SbLog "=== RC startup status bar texts ==="
$allText = $rcRoot.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
foreach ($t in $allText) {
    $n = $t.Current.Name
    if ($n -match '扫描完成|发现.*启动项|共.*项|风险') {
        $r = $t.Current.BoundingRectangle
        if ($r.Y -gt 1150 -or $r.Y -lt 200) { SbLog "  STATUS [$n] y=$([int]$r.Y)" }
    }
}

# Dump DataGrid rows on startup tab
SbLog "=== RC startup DataGrid rows ==="
$grids = $rcRoot.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataGrid)))
SbLog "Found $($grids.Count) DataGrids"
foreach ($g in $grids) {
    $items = $g.FindAll([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem)))
    SbLog "Grid rows count=$($items.Count)"
    $idx = 0
    foreach ($it in $items) {
        if ($idx -ge 80) { SbLog "  ... truncated ..."; break }
        $cells = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @()
        foreach ($c in $cells) { $vals += $c.Current.Name }
        if ($vals.Count -eq 0) { $vals += $it.Current.Name }
        SbLog ("  ROW {0}: {1}" -f $idx, ($vals -join ' | '))
        $idx++
    }
}
SbShot 'rc-25-startup-with-360.png'
