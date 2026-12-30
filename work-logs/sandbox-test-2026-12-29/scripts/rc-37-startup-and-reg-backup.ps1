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
'@ -Name W32E -Namespace WE

function Get-AllTopHwnds {
    $res = New-Object System.Collections.Generic.List[System.IntPtr]
    $cb = [WE.W32E+EnumProc]{ param($h, $l) $script:__hwndList.Add($h); return $true }
    $script:__hwndList = $res
    [WE.W32E]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
    return $res
}
function Get-WinText($h) {
    $sb = New-Object System.Text.StringBuilder 512
    [WE.W32E]::GetWindowTextW($h, $sb, 512) | Out-Null
    return $sb.ToString()
}
function Click-DialogButton([string]$titlePart, [string[]]$btnLabels) {
    foreach ($h in (Get-AllTopHwnds)) {
        if (-not [WE.W32E]::IsWindowVisible($h)) { continue }
        $t = Get-WinText $h
        if ($titlePart -and $t -notlike "*$titlePart*") { continue }
        $r = New-Object 'WE.W32E+RECT'
        [WE.W32E]::GetWindowRect($h, [ref]$r) | Out-Null
        if (($r.R - $r.L) -lt 150 -or ($r.B - $r.T) -lt 80) { continue }
        $kids = New-Object System.Collections.Generic.List[System.IntPtr]
        $script:__kids = $kids
        $kcb = [WE.W32E+EnumProc]{ param($ch, $l) $script:__kids.Add($ch); return $true }
        [WE.W32E]::EnumChildWindows($h, $kcb, [IntPtr]::Zero) | Out-Null
        foreach ($kh in $kids) {
            $kcsb = New-Object System.Text.StringBuilder 128
            [WE.W32E]::GetClassNameW($kh, $kcsb, 128) | Out-Null
            if ($kcsb.ToString() -ne 'Button') { continue }
            $kt = Get-WinText $kh
            if ($btnLabels -contains $kt) {
                $br = New-Object 'WE.W32E+RECT'
                [WE.W32E]::GetWindowRect($kh, [ref]$br) | Out-Null
                [WE.W32E]::SetWindowPos($h, [IntPtr]::new(-1), 0, 0, 0, 0, 0x0043) | Out-Null
                [WE.W32E]::SetWindowPos($h, [IntPtr]::new(-2), 0, 0, 0, 0, 0x0043) | Out-Null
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

# ---------- Part 1: Startup orphan cleanup & .reg manual restore ----------
$runKey = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$valName = 'RCTestOrphan'
$valData = '"C:\NonExistent\RCTestGhost.exe" /run'
New-ItemProperty -Path $runKey -Name $valName -Value $valData -PropertyType String -Force | Out-Null

Select-RcTab '启动项检测' | Out-Null
Start-Sleep -Milliseconds 500
$scanB = Find-RcBtnMatch '^开始扫描$'
$sr = $scanB.Current.BoundingRectangle
Invoke-MouseClick ([int]($sr.X+$sr.Width/2)) ([int]($sr.Y+$sr.Height/2)) | Out-Null
Start-Sleep -Seconds 3
$deadline = (Get-Date).AddSeconds(30)
while ((Get-Date) -lt $deadline) {
    $sb = Find-RcBtnMatch '^停止$'
    if ($sb -and -not $sb.Current.IsEnabled) { break }
    Start-Sleep -Seconds 1
}
Start-Sleep -Seconds 1

$cleanBtn = Find-RcBtnMatch '^清理 \d+ 条$'
SbLog "Startup clean button found=$($null -ne $cleanBtn) text=$($cleanBtn.Current.Name) en=$($cleanBtn.Current.IsEnabled)"
if ($cleanBtn -and $cleanBtn.Current.IsEnabled) {
    $cr = $cleanBtn.Current.BoundingRectangle
    Invoke-MouseClick ([int]($cr.X+$cr.Width/2)) ([int]($cr.Y+$cr.Height/2)) | Out-Null
}
for ($t=0; $t -lt 25; $t++) {
    Start-Sleep -Seconds 1
    Click-DialogButton '确认清理残留启动项' @('确定') | Out-Null
    $cur = (Get-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue).$valName
    if ($null -eq $cur) {
        Click-DialogButton '部分项清理失败' @('确定') | Out-Null
        Click-DialogButton '清理完成' @('确定') | Out-Null
        break
    }
    # Log any non-RC external popup titles (e.g. 360 HIPS)
    if ($t -eq 5 -or $t -eq 15) {
        foreach ($h in (Get-AllTopHwnds)) {
            $tt = Get-WinText $h
            if ($tt -and $tt -notlike '*RubbishCleaner*' -and [WE.W32E]::IsWindowVisible($h)) {
                $rr = New-Object 'WE.W32E+RECT'; [WE.W32E]::GetWindowRect($h, [ref]$rr) | Out-Null
                if (($rr.R-$rr.L) -gt 200 -and ($rr.R-$rr.L) -lt 1200) { SbLog "Visible top win [$tt] ($([int]$rr.L),$([int]$rr.T))" }
            }
        }
    }
}
$cur = (Get-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue).$valName
SbLog "Startup reg value after clean: [$cur]"
Click-DialogButton '部分项清理失败' @('确定') | Out-Null
Click-DialogButton '清理完成' @('确定') | Out-Null
Start-Sleep -Seconds 2
SbShot 'rc-37-after-startup-clean.png'

$bkDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\backups'
$bkFile = Get-ChildItem $bkDir -Filter '*.reg' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($bkFile) {
    SbLog "STARTUP BACKUP: $($bkFile.Name) size=$($bkFile.Length)"
    Get-Content $bkFile.FullName | ForEach-Object { SbLog "  REG: $_" }
    # Test manual double-click equivalent: reg import
    if ($null -eq $cur) {
        $imp = & reg.exe import $bkFile.FullName 2>&1
        SbLog "reg import output: $imp exit=$LASTEXITCODE"
        $re = (Get-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue).$valName
        SbLog "Startup reg value after manual reg import: [$re] MATCH=$($re -eq $valData)"
    }
} else {
    SbLog "NO STARTUP BACKUP FOUND in $bkDir"
}
# Clean up test value
Remove-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue
SbLog "Cleaned up RCTestOrphan from Run key"

# ---------- Part 2: MSI registry orphan clean & BackupHistory rollback ----------
$guid = '{A1A1A1A1-1111-2222-3333-444444444444}'
$unKey = "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$guid"
if (Test-Path $unKey) { Remove-Item $unKey -Recurse -Force }
New-Item -Path $unKey -Force | Out-Null
New-ItemProperty -Path $unKey -Name 'DisplayName' -Value 'RC-Test-MSI-Orphan' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $unKey -Name 'WindowsInstaller' -Value 1 -PropertyType DWord -Force | Out-Null
SbLog "Planted fake MSI orphan key $unKey"

Select-RcTab '残留扫描' | Out-Null
Start-Sleep -Seconds 1
$rsBtn = Find-RcBtnMatch '^扫描注册表残留$'
if (-not $rsBtn) { SbLog "FATAL: 扫描注册表残留 button not found" } else {
    $rr = $rsBtn.Current.BoundingRectangle
    Invoke-MouseClick ([int]($rr.X+$rr.Width/2)) ([int]($rr.Y+$rr.Height/2)) | Out-Null
    SbLog "Clicked 扫描注册表残留"
}
$rcClean = $null
for ($t=0; $t -lt 30; $t++) {
    Start-Sleep -Seconds 1
    $rcClean = Find-RcBtnMatch '个注册表残留$'
    $noneB = Find-RcBtnMatch '^无(可清理项|注册表残留)$'
    if ($rcClean -or $noneB) { break }
}
SbLog "Registry clean button: name=[$($rcClean.Current.Name)] en=$($rcClean.Current.IsEnabled)"
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    foreach ($it in $items) {
        $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @(); foreach ($t in $txts) { $vals += $t.Current.Name }
        $j = $vals -join ' | '
        if ($j -match 'RC-Test-MSI-Orphan') { SbLog "FOUND reg orphan row: $j" }
    }
}

if ($rcClean -and $rcClean.Current.IsEnabled) {
    $cr = $rcClean.Current.BoundingRectangle
    Invoke-MouseClick ([int]($cr.X+$cr.Width/2)) ([int]($cr.Y+$cr.Height/2)) | Out-Null
    SbLog "Clicked 清理 N 个注册表残留"
}
for ($t=0; $t -lt 25; $t++) {
    Start-Sleep -Seconds 1
    Click-DialogButton '确认清理注册表残留' @('确定') | Out-Null
    if (-not (Test-Path $unKey)) {
        Click-DialogButton '部分条目清理失败' @('确定') | Out-Null
        Click-DialogButton '注册表清理完成' @('确定') | Out-Null
        break
    }
}
SbLog "Fake MSI key exists after clean = $(Test-Path $unKey)"
Click-DialogButton '部分条目清理失败' @('确定') | Out-Null
Click-DialogButton '注册表清理完成' @('确定') | Out-Null
SbShot 'rc-37-after-reg-clean.png'

$rbBkDir = Join-Path $env:LOCALAPPDATA 'RubbishCleaner\registry-backups'
$rbFiles = Get-ChildItem $rbBkDir -Filter '*.reg' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending
SbLog "registry-backups count=$($rbFiles.Count)"
foreach ($f in ($rbFiles | Select-Object -First 2)) {
    SbLog "RB BACKUP: $($f.Name) size=$($f.Length)"
    Get-Content $f.FullName | ForEach-Object { SbLog "  RBREG: $_" }
}

Select-RcTab '备份历史' | Out-Null
Start-Sleep -Seconds 1
$refBtn = Find-RcBtnMatch '^刷新$'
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
        if (($vals -join ' ') -like '*A1A1A1A1*') { $targetRow = $it }
    }
}
if ($targetRow) {
    $tr = $targetRow.Current.BoundingRectangle
    Invoke-MouseClick ([int]($tr.X + 150)) ([int]($tr.Y + $tr.Height/2)) | Out-Null
    Start-Sleep -Seconds 1
    $rbBtn = Find-RcBtnMatch '^回滚选中的备份'
    SbLog "Rollback button found=$($null -ne $rbBtn) enabled=$($rbBtn.Current.IsEnabled)"
    if ($rbBtn -and $rbBtn.Current.IsEnabled) {
        $br = $rbBtn.Current.BoundingRectangle
        Invoke-MouseClick ([int]($br.X+$br.Width/2)) ([int]($br.Y+$br.Height/2)) | Out-Null
        for ($t=0; $t -lt 20; $t++) {
            Start-Sleep -Seconds 1
            Click-DialogButton '确认回滚' @('确定') | Out-Null
            if (Test-Path $unKey) { break }
        }
    }
}
SbLog "FINAL fake MSI key restored after in-app rollback = $(Test-Path $unKey)"
if (Test-Path $unKey) {
    SbLog "  Restored DisplayName = $((Get-ItemProperty -Path $unKey).DisplayName)"
}
# Cleanup test key (keep backup files? remove test backup to not pollute)
if (Test-Path $unKey) { Remove-Item $unKey -Recurse -Force }
Dump-Rc 'rc-37-backup-history-dump.txt' | Out-Null
SbShot 'rc-37-backup-history.png'
