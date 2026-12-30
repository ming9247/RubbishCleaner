Add-Type -MemberDefinition @'
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern bool EnumWindows(EnumProc cb, System.IntPtr l);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern bool EnumChildWindows(System.IntPtr p, EnumProc cb, System.IntPtr l);
public delegate bool EnumProc(System.IntPtr h, System.IntPtr l);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(System.IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(System.IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr h, System.IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr h);
public struct RECT { public int L, T, R, B; }
'@ -Name W32H -Namespace WH

function Get-AllTopHwnds {
    $res = New-Object System.Collections.Generic.List[System.IntPtr]
    $cb = [WH.W32H+EnumProc]{ param($h, $l) $script:__hwndList.Add($h); return $true }
    $script:__hwndList = $res
    [WH.W32H]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
    return $res
}
function Get-WinText($h) {
    $sb = New-Object System.Text.StringBuilder 512
    [WH.W32H]::GetWindowTextW($h, $sb, 512) | Out-Null
    return $sb.ToString()
}
function Click-DialogButton([string]$titlePart, [string[]]$btnLabels) {
    foreach ($h in (Get-AllTopHwnds)) {
        if (-not [WH.W32H]::IsWindowVisible($h)) { continue }
        $t = Get-WinText $h
        if ($titlePart -and $t -notlike "*$titlePart*") { continue }
        $r = New-Object 'WH.W32H+RECT'
        [WH.W32H]::GetWindowRect($h, [ref]$r) | Out-Null
        if (($r.R - $r.L) -lt 150 -or ($r.B - $r.T) -lt 80) { continue }
        $kids = New-Object System.Collections.Generic.List[System.IntPtr]
        $script:__kids = $kids
        $kcb = [WH.W32H+EnumProc]{ param($ch, $l) $script:__kids.Add($ch); return $true }
        [WH.W32H]::EnumChildWindows($h, $kcb, [IntPtr]::Zero) | Out-Null
        foreach ($kh in $kids) {
            $kcsb = New-Object System.Text.StringBuilder 128
            [WH.W32H]::GetClassNameW($kh, $kcsb, 128) | Out-Null
            if ($kcsb.ToString() -ne 'Button') { continue }
            $kt = Get-WinText $kh
            if ($btnLabels -contains $kt) {
                $br = New-Object 'WH.W32H+RECT'
                [WH.W32H]::GetWindowRect($kh, [ref]$br) | Out-Null
                [WH.W32H]::SetWindowPos($h, [IntPtr]::new(-1), 0, 0, 0, 0, 0x0043) | Out-Null
                [WH.W32H]::SetWindowPos($h, [IntPtr]::new(-2), 0, 0, 0, 0, 0x0043) | Out-Null
                Start-Sleep -Milliseconds 200
                Invoke-MouseClick ([int](($br.L + $br.R)/2)) ([int](($br.T + $br.B)/2)) | Out-Null
                SbLog "Clicked dialog button [$kt] in window [$t]"
                return $true
            }
        }
    }
    return $false
}
function Find-RcBtnMatch([string]$regex) {
    foreach ($w in (Get-RcTopWins)) {
        $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
        foreach ($b in $btns) { if ($b.Current.Name -match $regex) { return $b } }
    }
    return $null
}
function Click-RcBtn([string]$regex) {
    $b = Find-RcBtnMatch $regex
    if (-not $b -or -not $b.Current.IsEnabled) { SbLog "Btn [$regex] not found or disabled"; return $false }
    $r = $b.Current.BoundingRectangle
    Invoke-MouseClick ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2)) | Out-Null
    return $true
}

# Ensure startup scan done
Select-RcTab '启动项检测' | Out-Null
Start-Sleep -Seconds 1

# 1. Export CSV & HTML
$desk = [Environment]::GetFolderPath('Desktop')
$beforeCsv = @(Get-ChildItem $desk -Filter '*.csv' -ErrorAction SilentlyContinue).Name
$t0 = Get-Date
Click-RcBtn '^导出 CSV$' | Out-Null
Start-Sleep -Seconds 4
$afterCsv = @(Get-ChildItem $desk -Filter '*.csv' -ErrorAction SilentlyContinue).Name
SbLog "Export CSV elapsed=$((New-TimeSpan -Start $t0 -End (Get-Date)).TotalSeconds)s newFiles=$((Compare-Object -ReferenceObject @($beforeCsv) -DifferenceObject @($afterCsv) | Where-Object SideIndicator -eq '=>').InputObject -join ',')"
Click-RcBtn '^导出 HTML$' | Out-Null
Start-Sleep -Seconds 4
$afterHtml = @(Get-ChildItem $desk -Filter '*.html' -ErrorAction SilentlyContinue).Name
SbLog "Export HTML desktop html files: $($afterHtml -join ',')"
# Check Explorer windows opened
try {
    $shellWins = @( (New-Object -ComObject Shell.Application).Windows() )
    SbLog "Explorer windows open after export: $($shellWins.Count) -> $(($shellWins | ForEach-Object { $_.LocationURL }) -join '; ')"
    foreach ($sw in $shellWins) { $sw.Quit() }
} catch { SbLog "Shell.Windows COM err: $($_.Exception.Message)" }
SbShot 'rc-41-export.png'

# 2. Open log folder
Click-RcBtn '^打开日志$' | Out-Null
Start-Sleep -Seconds 3
try {
    $shellWins2 = @( (New-Object -ComObject Shell.Application).Windows() )
    SbLog "Explorer windows open after 打开日志: $($shellWins2.Count) -> $(($shellWins2 | ForEach-Object { $_.LocationURL }) -join '; ')"
    foreach ($sw in $shellWins2) { $sw.Quit() }
} catch {}

# 3. Settings page tests
Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 2
# Offline update check (networking unchecked by default)
Click-RcBtn '^检查更新$' | Out-Null
Start-Sleep -Seconds 4
foreach ($w in (Get-RcTopWins)) {
    $txts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
    foreach ($t in $txts) {
        if ($t.Current.Name -match '联网|更新|备份|保留|正整数') { SbLog "SETTINGS TEXT: $($t.Current.Name)" }
    }
}

# Backup maintenance tests: plant 3 extra .reg in registry-backups and 1 file in backups
$rbDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\registry-backups'
New-Item -ItemType Directory -Force -Path $rbDir | Out-Null
for ($i=1; $i -le 3; $i++) {
    $p = Join-Path $rbDir ("orphan-{{TEST-0000-{0:D2}}} -2026010100000{0}.reg" -f $i)
    $p = $p -replace '\}\}', '}' -replace '\{\{', '{'
    # simpler valid header
    $p = Join-Path $rbDir ("orphan-TESTBK{0}-2026010100000{0}.reg" -f $i)
    $keyHex = 'HKEY_CURRENT_USER\SOFTWARE\RCTestBk{0}' -f $i
    $content = "Windows Registry Editor Version 5.00`r`n`r`n[$keyHex]`r`n`"x`"=`"1`"`r`n"
    [IO.File]::WriteAllText($p, $content, [Text.Encoding]::Unicode)
    (Get-Item $p).LastWriteTime = (Get-Date).AddDays(-10*$i)
}
$sbBkDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\backups'
New-Item -ItemType Directory -Force -Path $sbBkDir | Out-Null
$startupMarker = Join-Path $sbBkDir 'RubbishCleaner-启动项备份-20260101000000.reg'
[IO.File]::WriteAllText($startupMarker, "Windows Registry Editor Version 5.00`r`n", [Text.Encoding]::Unicode)
SbLog "Planted files: registry-backups total=$((Get-ChildItem $rbDir -Filter '*.reg').Count), backups total=$((Get-ChildItem $sbBkDir -Filter '*.reg').Count)"

# Set KeepBackupCount via UIA ValuePattern
$tb = $null
foreach ($w in (Get-RcTopWins)) {
    $eds = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
    foreach ($e in $eds) {
        try { $v = $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern); if ($v.Current.Value -match '^\d+$') { $tb = $e; break } } catch {}
    }
}
if ($tb) {
    $vp = $tb.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $vp.SetValue('abc')
    Click-RcBtn '^清理旧备份$' | Out-Null
    Start-Sleep -Seconds 2
    SbLog "After invalid input (abc) errorText check:"
    foreach ($w in (Get-RcTopWins)) {
        $txts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        foreach ($t in $txts) { if ($t.Current.Name -match '正整数') { SbLog "  ERR TEXT: $($t.Current.Name)" } }
    }
    $vp.SetValue('1')
    Click-RcBtn '^清理旧备份$' | Out-Null
    for ($t=0; $t -lt 15; $t++) {
        Start-Sleep -Seconds 1
        Click-DialogButton '确认清理旧备份' @('确定') | Out-Null
        if ((Get-ChildItem $rbDir -Filter '*.reg').Count -le 1) { break }
    }
    Start-Sleep -Seconds 2
    SbLog "After keep=1 clean: registry-backups remaining=$((Get-ChildItem $rbDir -Filter '*.reg').Count) -> $((Get-ChildItem $rbDir -Filter '*.reg').Name -join ',')"
    SbLog "Startup backups dir untouched? count=$((Get-ChildItem $sbBkDir -Filter '*.reg').Count), marker exists=$(Test-Path $startupMarker)"
    foreach ($w in (Get-RcTopWins)) {
        $txts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        foreach ($t in $txts) { if ($t.Current.Name -match '移入回收站|清理完成|清理未完成') { SbLog "  RESULT TEXT: $($t.Current.Name)" } }
    }
} else {
    SbLog "KeepBackupCount TextBox not found"
}
SbShot 'rc-41-settings.png'
# Cleanup planted files
Remove-Item $rbDir\orphan-TESTBK* -Force -ErrorAction SilentlyContinue
Remove-Item $startupMarker -Force -ErrorAction SilentlyContinue
