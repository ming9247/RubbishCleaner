Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);' -Name SW -Namespace W
foreach ($w in (Get-RcTopWins)) {
    if ($w.Current.ClassName -eq 'Window') {
        $h = [IntPtr]$w.Current.NativeWindowHandle
        [W.SW]::ShowWindow($h, 3) | Out-Null
    }
}
Select-RcTab '已安装软件' | Out-Null
Start-Sleep -Seconds 1

# Find 360 row and click it by mouse (and check checkbox if present)
$selected = $false
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    foreach ($it in $items) {
        $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $firstTxt = if ($txts.Count -gt 0) { $txts[0].Current.Name } else { '' }
        if ($firstTxt -eq '360安全卫士') {
            $r = $it.Current.BoundingRectangle
            SbLog "360 row rect=$($r.X),$($r.Y),$($r.Width)x$($r.Height)"
            $cbs = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox)))
            SbLog "360 row checkboxes=$($cbs.Count)"
            if ($cbs.Count -gt 0) { Invoke-UiaEl $cbs[0] | Out-Null }
            else { Invoke-MouseClick ([int]($r.X + 120)) ([int]($r.Y + $r.Height/2)) | Out-Null }
            Start-Sleep -Seconds 1
            $selected = $true
        }
    }
}
$unBtn = Find-RcElByName '卸载选中的软件' $true 'ControlType.Button'
SbLog "卸载选中的软件 enabled after select = $($unBtn.Current.IsEnabled)"
if (-not $unBtn -or -not $unBtn.Current.IsEnabled) {
    # Try clicking row with SelectionItemPattern
    Select-RcRow '360安全卫士' | Out-Null
    Start-Sleep -Seconds 1
    $unBtn = Find-RcElByName '卸载选中的软件' $true 'ControlType.Button'
    SbLog "卸载选中的软件 enabled after Select-RcRow = $($unBtn.Current.IsEnabled)"
}

# Ground truth before
$beforeProcs = (Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -like '*\360\*' -or $_.Name -match '^360|ZhuDongFangYu' }).Count
$beforeFiles = (Get-ChildItem 'C:\Program Files (x86)\360' -Recurse -File -ErrorAction SilentlyContinue).Count
SbLog "BEFORE: 360 procs=$beforeProcs files under Program Files (x86)\360 = $beforeFiles"

$ur = $unBtn.Current.BoundingRectangle
$t0 = Get-Date
Invoke-MouseClick ([int]($ur.X + $ur.Width/2)) ([int]($ur.Y + $ur.Height/2)) | Out-Null
SbLog "Clicked 卸载选中的软件 at $(Get-Date -Format 'HH:mm:ss.fff')"

# Poll for 确认卸载 dialog
$confirmFound = $false
for ($i=0; $i -lt 40; $i++) {
    Start-Sleep -Milliseconds 500
    $dlg = $null
    foreach ($w in (Get-RcTopWins)) { if ($w.Current.Name -like '*确认卸载*') { $dlg = $w; break } }
    if ($dlg) {
        $elapsed = ((Get-Date) - $t0).TotalSeconds
        SbLog ("确认卸载 dialog appeared after {0:N2}s" -f $elapsed)
        $okBtn = Find-RcElByName '确定' $true 'ControlType.Button'
        $or = $okBtn.Current.BoundingRectangle
        Invoke-MouseClick ([int]($or.X + $or.Width/2)) ([int]($or.Y + $or.Height/2)) | Out-Null
        SbLog "Clicked 确定 on 确认卸载"
        $confirmFound = $true
        break
    }
}
if (-not $confirmFound) { SbLog "FATAL: 确认卸载 dialog never appeared"; return }

# Monitor for 90s
for ($k=0; $k -lt 18; $k++) {
    Start-Sleep -Seconds 5
    $status = ''
    foreach ($w in (Get-RcTopWins)) {
        $txts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        foreach ($t in $txts) {
            $r = $t.Current.BoundingRectangle
            if ($r.Y -gt 1220 -and $t.Current.Name.Length -gt 10 -and $r.Width -gt 300) { $status = $t.Current.Name }
        }
    }
    # Find external top-level windows (uninstallers, RC dialogs)
    $extWins = @()
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
        $c = $w.Current
        if ($c.ClassName -eq 'Window' -and $c.ProcessId -eq (Get-Process RubbishCleaner).Id) { continue }
        if ($c.ClassName -eq 'ConsoleWindowClass' -or $c.ClassName -like 'Progman*' -or $c.Name -eq '') { continue }
        $r = $c.BoundingRectangle
        if ($r.Width -lt 100 -or $r.Height -lt 60) { continue }
        if ($c.Name -match 'RubbishCleaner' -and $c.ClassName -eq '#32770') {
            # RC notify dialog -> log and capture buttons, don't auto close until 60s
            $extWins += "RC-DLG[$($c.Name) at $($r.X),$($r.Y),$($r.Width)x$($r.Height)]"
        } elseif ($c.Name -notmatch 'RubbishCleaner|360安全卫士$') {
            $extWins += "$($c.Name)(pid=$($c.ProcessId) cls=$($c.ClassName) rect=$([int]$r.X),$([int]$r.Y),$([int]$r.Width)x$([int]$r.Height))"
        }
    }
    $p360 = @((Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '360|ZhuDongFangYu|uninst|Un_A|Un_B|Au_' } | ForEach-Object { "$($_.ProcessName)($($_.Id))" }))
    SbLog ("[{0:N0}s] STATUS=[$status] 360/uninst procs: $($p360 -join ',') wins: $($extWins -join ' || ')")
    if ($k -eq 3 -or $k -eq 8 -or $k -eq 17) {
        SbShot ("rc-31-uninstall-{0}.png" -f $k)
    }
}
# Tail RC log
$logDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\logs'
$latestLog = Get-ChildItem $logDir -Filter '*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
SbLog "RC log file: $($latestLog.FullName)"
Get-Content $latestLog.FullName -Tail 40 -Encoding UTF8 | ForEach-Object { SbLog "RCLOG: $_" }
