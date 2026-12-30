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
'@ -Name W32D -Namespace WD

function Get-AllTopHwnds {
    $res = New-Object System.Collections.Generic.List[System.IntPtr]
    $cb = [WD.W32D+EnumProc]{ param($h, $l) $script:__hwndList.Add($h); return $true }
    $script:__hwndList = $res
    [WD.W32D]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
    return $res
}
function Get-WinText($h) {
    $sb = New-Object System.Text.StringBuilder 512
    [WD.W32D]::GetWindowTextW($h, $sb, 512) | Out-Null
    return $sb.ToString()
}
function Click-DialogButton([string]$titlePart, [string[]]$btnLabels) {
    foreach ($h in (Get-AllTopHwnds)) {
        if (-not [WD.W32D]::IsWindowVisible($h)) { continue }
        $t = Get-WinText $h
        if ($titlePart -and $t -notlike "*$titlePart*") { continue }
        $r = New-Object 'WD.W32D+RECT'
        [WD.W32D]::GetWindowRect($h, [ref]$r) | Out-Null
        if (($r.R - $r.L) -lt 150 -or ($r.B - $r.T) -lt 80) { continue }
        $kids = New-Object System.Collections.Generic.List[System.IntPtr]
        $script:__kids = $kids
        $kcb = [WD.W32D+EnumProc]{ param($ch, $l) $script:__kids.Add($ch); return $true }
        [WD.W32D]::EnumChildWindows($h, $kcb, [IntPtr]::Zero) | Out-Null
        foreach ($kh in $kids) {
            $kcsb = New-Object System.Text.StringBuilder 128
            [WD.W32D]::GetClassNameW($kh, $kcsb, 128) | Out-Null
            if ($kcsb.ToString() -ne 'Button') { continue }
            $kt = Get-WinText $kh
            if ($btnLabels -contains $kt) {
                $br = New-Object 'WD.W32D+RECT'
                [WD.W32D]::GetWindowRect($kh, [ref]$br) | Out-Null
                [WD.W32D]::SetWindowPos($h, [IntPtr]::new(-1), 0, 0, 0, 0, 0x0043) | Out-Null
                [WD.W32D]::SetWindowPos($h, [IntPtr]::new(-2), 0, 0, 0, 0, 0x0043) | Out-Null
                Start-Sleep -Milliseconds 200
                Invoke-MouseClick ([int](($br.L + $br.R)/2)) ([int](($br.T + $br.B)/2)) | Out-Null
                SbLog "Clicked dialog button [$kt] in window [$t] at ($([int](($br.L+$br.R)/2)),$([int](($br.T+$br.B)/2)))"
                return $true
            }
        }
    }
    return $false
}

for ($i=0; $i -lt 3; $i++) {
    $closed = Click-DialogButton '卸载未完成' @('确定', 'OK')
    if (-not $closed) { break }
    Start-Sleep -Milliseconds 500
}

$runKey = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$valName = 'RCTestOrphan'
$valData = '"C:\NonExistent\RCTestGhost.exe" /run'
New-ItemProperty -Path $runKey -Name $valName -Value $valData -PropertyType String -Force | Out-Null
SbLog "Planted $valName in Run key"

Select-RcTab '启动项检测' | Out-Null
Start-Sleep -Milliseconds 500
$scanB = Find-RcElByName '开始扫描' $true 'ControlType.Button'
$sr = $scanB.Current.BoundingRectangle
Invoke-MouseClick ([int]($sr.X+$sr.Width/2)) ([int]($sr.Y+$sr.Height/2)) | Out-Null
$deadline = (Get-Date).AddSeconds(45)
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
    $sb = Find-RcElByName '停止' $true 'ControlType.Button'
    if ($sb -and -not $sb.Current.IsEnabled) { break }
}
Start-Sleep -Seconds 1
$cleanBtn = $null
foreach ($w in (Get-RcTopWins)) {
    $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    foreach ($b in $btns) {
        if ($b.Current.Name -like '清理残留启动项*' -or $b.Current.Name -eq '无需自动清理') {
            SbLog "CleanOrphans button text=[$($b.Current.Name)] enabled=$($b.Current.IsEnabled)"
            if ($b.Current.Name -like '清理残留启动项*' -and $b.Current.IsEnabled) { $cleanBtn = $b }
        }
    }
}
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    foreach ($it in $items) {
        $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @(); foreach ($t in $txts) { $vals += $t.Current.Name }
        $j = $vals -join ' | '
        if ($j -match 'RCTestOrphan') { SbLog "FOUND RCTestOrphan row: $j" }
    }
}

if ($cleanBtn) {
    $cr = $cleanBtn.Current.BoundingRectangle
    Invoke-MouseClick ([int]($cr.X+$cr.Width/2)) ([int]($cr.Y+$cr.Height/2)) | Out-Null
    SbLog "Clicked clean orphans button"
}
for ($t=0; $t -lt 25; $t++) {
    Start-Sleep -Seconds 1
    Click-DialogButton '确认清理' @('确定') | Out-Null
    Click-DialogButton '清理残留' @('确定') | Out-Null
    $cur = (Get-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue).$valName
    if ($null -eq $cur) { break }
}
$cur = (Get-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue).$valName
SbLog "Registry value after clean: [$cur]"
SbShot 'rc-36-after-clean-startup.png'

$bkDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\backups'
$files = Get-ChildItem $bkDir -Filter '*.reg' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending
foreach ($f in ($files | Select-Object -First 3)) {
    SbLog "BACKUP FILE: $($f.FullName) size=$($f.Length) mtime=$($f.LastWriteTime.ToString('HH:mm:ss'))"
    Get-Content $f.FullName | ForEach-Object { SbLog "  REG: $_" }
}

Select-RcTab '备份历史' | Out-Null
Start-Sleep -Seconds 1
$refBtn = Find-RcElByName '刷新' $true 'ControlType.Button'
if ($refBtn) { $rr = $refBtn.Current.BoundingRectangle; Invoke-MouseClick ([int]($rr.X+$rr.Width/2)) ([int]($rr.Y+$rr.Height/2)) | Out-Null }
Start-Sleep -Seconds 3
$targetRow = $null
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    SbLog "BackupHistory ListItems=$($items.Count)"
    foreach ($it in $items) {
        $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @(); foreach ($t in $txts) { $vals += $t.Current.Name }
        SbLog "  BK ROW: $($vals -join ' | ')"
        if (($vals -join ' ') -like '*CurrentVersion*Run*') { if (-not $targetRow) { $targetRow = $it } }
    }
}
if ($targetRow) {
    $tr = $targetRow.Current.BoundingRectangle
    Invoke-MouseClick ([int]($tr.X + 200)) ([int]($tr.Y + $tr.Height/2)) | Out-Null
    Start-Sleep -Seconds 1
    $rbBtn = Find-RcElByName '回滚选中的备份…' $true 'ControlType.Button'
    if (-not $rbBtn) { $rbBtn = Find-RcElByName '回滚选中的备份' $false 'ControlType.Button' }
    SbLog "Rollback button found=$($null -ne $rbBtn) enabled=$($rbBtn.Current.IsEnabled)"
    if ($rbBtn -and $rbBtn.Current.IsEnabled) {
        $br = $rbBtn.Current.BoundingRectangle
        Invoke-MouseClick ([int]($br.X+$br.Width/2)) ([int]($br.Y+$br.Height/2)) | Out-Null
        for ($t=0; $t -lt 15; $t++) {
            Start-Sleep -Seconds 1
            Click-DialogButton '确认回滚' @('确定') | Out-Null
            $restoredNow = (Get-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue).$valName
            if ($restoredNow -eq $valData) {
                # Close any info/result dialog then stop loop
                Click-DialogButton '回滚完成' @('确定') | Out-Null
                break
            }
        }
    }
}
$restored = (Get-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue).$valName
SbLog "FINAL registry value after rollback: [$restored] MATCH=$($restored -eq $valData)"
Dump-Rc 'rc-36-backup-dump.txt' | Out-Null
SbShot 'rc-36-backup-history.png'
