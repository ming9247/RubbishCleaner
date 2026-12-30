Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr hWnd, int nCmdShow);' -Name SW2 -Namespace W2
foreach ($w in (Get-RcTopWins)) {
    [W2.SW2]::ShowWindow([IntPtr]$w.Current.NativeWindowHandle, 3) | Out-Null
}
Start-Sleep -Seconds 1

$utPath = 'C:\ProgramData\RubbishCleaner\trust-table.json'
$hadUserTable = Test-Path $utPath
$utBackup = if ($hadUserTable) { [IO.File]::ReadAllBytes($utPath) } else { $null }
if ($hadUserTable) { SbLog "WARN user table already existed; will restore" }

Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 2

# Scroll ScrollViewer to bottom
foreach ($w in (Get-RcTopWins)) {
    $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($el in $all) {
        $sp = $null
        if ($el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp)) {
            try { if ($sp.Current.VerticallyScrollable) { $sp.SetScrollPercent(-1, 100); SbLog "Scrolled element to bottom" } } catch {}
        }
    }
}
Start-Sleep -Seconds 1

# Select ComboBox item via SelectionItemPattern or dropdown
$cb = $null
foreach ($w in (Get-RcTopWins)) {
    $cbs = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)))
    foreach ($c in $cbs) { $cb = $c; break }
}
if ($cb) {
    SbLog "ComboBox before select value = $($cb.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection().Name)"
    $cb.ExpandCollapsePattern # noop check
    $ep = $cb.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $ep.Expand()
    Start-Sleep -Milliseconds 800
    $lis = $cb.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    foreach ($li in $lis) {
        if ($li.Current.Name -eq '进程名') {
            Invoke-UiaEl $li | Out-Null
            SbLog "Selected ComboBox item via UIA: $($li.Current.Name)"
            break
        }
    }
    Start-Sleep -Seconds 1
    SbLog "ComboBox after select = $($cb.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection().Name)"
}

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
# Find value edit by ToolTip or nearest to label 规则值
$valueEdit = $null
foreach ($w in (Get-RcTopWins)) {
    $labs = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
    $lv = $labs | Where-Object { $_.Current.Name -eq '规则值' } | Select-Object -First 1
    if ($lv) {
        $ly = $lv.Current.BoundingRectangle.Bottom
        $lx = $lv.Current.BoundingRectangle.Left
        foreach ($e in $edits) {
            $er = $e.Current.BoundingRectangle
            if ([math]::Abs($er.X - $lx) -lt 30 -and $er.Top -ge $ly -and ($er.Top - $ly) -lt 40) { $valueEdit = $e; break }
        }
    }
}
SbLog "valueEdit found=$($null -ne $valueEdit)"
if ($valueEdit) { $valueEdit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('wmpnscfg') }
Start-Sleep -Milliseconds 500
SbLog "valueEdit now = [$($valueEdit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)]"

$addBtn = $null
foreach ($w in (Get-RcTopWins)) {
    $bs = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    foreach ($b in $bs) { if ($b.Current.Name -eq '新增规则') { $addBtn = $b; break } }
}
SbLog "Invoke 新增规则: $(Invoke-UiaEl $addBtn)"
Start-Sleep -Seconds 2
SbLog "User table exists after add = $(Test-Path $utPath)"
if (Test-Path $utPath) { SbLog "User table content: $((Get-Content $utPath -Raw -Encoding UTF8))" }

function Scan-And-LogWmp($label) {
    Select-RcTab '启动项检测' | Out-Null
    Start-Sleep -Seconds 1
    Invoke-UiaEl (Find-RcElByName '开始扫描' $true 'ControlType.Button') | Out-Null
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
SbShot 'rc-43-same-session.png'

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
foreach ($w in (Get-RcTopWins)) { [W2.SW2]::ShowWindow([IntPtr]$w.Current.NativeWindowHandle, 3) | Out-Null }
Scan-And-LogWmp 'AFTER RC RESTART'

if ($hadUserTable) { [IO.File]::WriteAllBytes($utPath, $utBackup) } else { Remove-Item $utPath -Force -ErrorAction SilentlyContinue }
SbLog "Restored pre-test user trust table state (had=$hadUserTable)"
