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
'@ -Name W32F -Namespace WF

function Get-AllTopHwnds {
    $res = New-Object System.Collections.Generic.List[System.IntPtr]
    $cb = [WF.W32F+EnumProc]{ param($h, $l) $script:__hwndList.Add($h); return $true }
    $script:__hwndList = $res
    [WF.W32F]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
    return $res
}
function Get-WinText($h) {
    $sb = New-Object System.Text.StringBuilder 512
    [WF.W32F]::GetWindowTextW($h, $sb, 512) | Out-Null
    return $sb.ToString()
}
function Click-DialogButton([string]$titlePart, [string[]]$btnLabels) {
    foreach ($h in (Get-AllTopHwnds)) {
        if (-not [WF.W32F]::IsWindowVisible($h)) { continue }
        $t = Get-WinText $h
        if ($titlePart -and $t -notlike "*$titlePart*") { continue }
        $r = New-Object 'WF.W32F+RECT'
        [WF.W32F]::GetWindowRect($h, [ref]$r) | Out-Null
        if (($r.R - $r.L) -lt 150 -or ($r.B - $r.T) -lt 80) { continue }
        $kids = New-Object System.Collections.Generic.List[System.IntPtr]
        $script:__kids = $kids
        $kcb = [WF.W32F+EnumProc]{ param($ch, $l) $script:__kids.Add($ch); return $true }
        [WF.W32F]::EnumChildWindows($h, $kcb, [IntPtr]::Zero) | Out-Null
        foreach ($kh in $kids) {
            $kcsb = New-Object System.Text.StringBuilder 128
            [WF.W32F]::GetClassNameW($kh, $kcsb, 128) | Out-Null
            if ($kcsb.ToString() -ne 'Button') { continue }
            $kt = Get-WinText $kh
            if ($btnLabels -contains $kt) {
                $br = New-Object 'WF.W32F+RECT'
                [WF.W32F]::GetWindowRect($kh, [ref]$br) | Out-Null
                [WF.W32F]::SetWindowPos($h, [IntPtr]::new(-1), 0, 0, 0, 0, 0x0043) | Out-Null
                [WF.W32F]::SetWindowPos($h, [IntPtr]::new(-2), 0, 0, 0, 0, 0x0043) | Out-Null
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

# Launch RC
$rcProc = Get-Process RubbishCleaner -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $rcProc) {
    Start-Process 'C:\Sandbox\RubbishCleaner.exe'
    SbLog "Launched RC"
}
for ($i=0; $i -lt 30; $i++) {
    Start-Sleep -Seconds 1
    $w = Get-RcTopWins
    if ($w -and $w.Count -gt 0) { SbLog "RC window ready after ${i}s: $($w[0].Current.Name)"; break }
}
$guid = '{A1A1A1A1-1111-2222-3333-444444444444}'
$unKey = "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$guid"
if (Test-Path $unKey) { Remove-Item $unKey -Recurse -Force }
New-Item -Path $unKey -Force | Out-Null
New-ItemProperty -Path $unKey -Name 'DisplayName' -Value 'RC-Test-MSI-Orphan' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $unKey -Name 'WindowsInstaller' -Value 1 -PropertyType DWord -Force | Out-Null

Select-RcTab '残留扫描' | Out-Null
Start-Sleep -Seconds 1
$rsBtn = Find-RcBtnMatch '^扫描注册表残留$'
$rr = $rsBtn.Current.BoundingRectangle
Invoke-MouseClick ([int]($rr.X+$rr.Width/2)) ([int]($rr.Y+$rr.Height/2)) | Out-Null
$rcClean = $null
for ($t=0; $t -lt 30; $t++) {
    Start-Sleep -Seconds 1
    $rcClean = Find-RcBtnMatch '个注册表残留$'
    if ($rcClean) { break }
}
SbLog "Registry clean button: name=[$($rcClean.Current.Name)] en=$($rcClean.Current.IsEnabled)"
if ($rcClean -and $rcClean.Current.IsEnabled) {
    $cr = $rcClean.Current.BoundingRectangle
    Invoke-MouseClick ([int]($cr.X+$cr.Width/2)) ([int]($cr.Y+$cr.Height/2)) | Out-Null
}
for ($t=0; $t -lt 20; $t++) {
    Start-Sleep -Seconds 1
    Click-DialogButton '确认清理注册表残留' @('确定') | Out-Null
    if (-not (Test-Path $unKey)) {
        Click-DialogButton '注册表清理完成' @('确定') | Out-Null
        break
    }
}
SbLog "Key deleted by clean = $(-not (Test-Path $unKey))"

Select-RcTab '备份历史' | Out-Null
Start-Sleep -Seconds 1
$refBtn = Find-RcBtnMatch '^刷新$'
if ($refBtn) { $r2 = $refBtn.Current.BoundingRectangle; Invoke-MouseClick ([int]($r2.X+$r2.Width/2)) ([int]($r2.Y+$r2.Height/2)) | Out-Null }
Start-Sleep -Seconds 3
$targetRow = $null
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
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
    SbLog "Rollback btn en=$($rbBtn.Current.IsEnabled)"
    if ($rbBtn -and $rbBtn.Current.IsEnabled) {
        $br = $rbBtn.Current.BoundingRectangle
        Invoke-MouseClick ([int]($br.X+$br.Width/2)) ([int]($br.Y+$br.Height/2)) | Out-Null
        for ($t=0; $t -lt 15; $t++) {
            Start-Sleep -Seconds 1
            Click-DialogButton '确认回滚' @('确定') | Out-Null
            if (Test-Path $unKey) { break }
        }
    }
}
SbLog "CLEAN-BASE FINAL key restored = $(Test-Path $unKey)"
if (Test-Path $unKey) { SbLog "Restored DisplayName = $((Get-ItemProperty -Path $unKey).DisplayName)" }

# Startup scan for wmpnscfg on clean base
$ws = Get-AuthenticodeSignature 'C:\Program Files\Windows Media Player\wmpnscfg.exe' -ErrorAction SilentlyContinue
SbLog "Guest wmpnscfg Get-AuthenticodeSignature Status=$($ws.Status) Signer=$($ws.SignerCertificate.Subject)"
Select-RcTab '启动项检测' | Out-Null
Start-Sleep -Seconds 1
$scanB = Find-RcBtnMatch '^开始扫描$'
if ($scanB -and $scanB.Current.IsEnabled) {
    $sr = $scanB.Current.BoundingRectangle
    Invoke-MouseClick ([int]($sr.X+$sr.Width/2)) ([int]($sr.Y+$sr.Height/2)) | Out-Null
    Start-Sleep -Seconds 3
    $deadline = (Get-Date).AddSeconds(40)
    while ((Get-Date) -lt $deadline) {
        $sb = Find-RcBtnMatch '^停止$'
        if ($sb -and -not $sb.Current.IsEnabled) { break }
        Start-Sleep -Seconds 1
    }
}
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    foreach ($it in $items) {
        $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @(); foreach ($t in $txts) { $vals += $t.Current.Name }
        $j = $vals -join ' | '
        if ($j -match 'wmpnscfg') { SbLog "CleanBase wmpnscfg row: $j" }
    }
}
Dump-Rc 'rc-39-dump.txt' | Out-Null
SbShot 'rc-39-clean-rollback.png'
