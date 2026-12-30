$il = (whoami /groups | Out-String) -split "`n" | Where-Object { $_ -match 'Mandatory Level|强制' }
SbLog "Integrity: $il"
foreach ($target in @(@('cmd.exe', '/c echo hi > C:\Users\user\Downloads\sb\c1.txt'), @('notepad.exe', ''), @('C:\Windows\explorer.exe', '/select,"C:\Users\user\Desktop"'), @('C:\Program Files (x86)\360\360Safe\360Safe.exe', ''))) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $target[0]
    $psi.Arguments = $target[1]
    $psi.UseShellExecute = $false
    $sw = [Diagnostics.Stopwatch]::StartNew()
    try {
        $p = [Diagnostics.Process]::Start($psi)
        $sw.Stop()
        SbLog "Start $($target[0]) OK pid=$($p.Id) elapsed=$($sw.ElapsedMilliseconds)ms"
        if ($target[0] -eq 'notepad.exe') { Start-Sleep -Milliseconds 500; try { $p.Kill() } catch {} }
    } catch {
        $sw.Stop()
        SbLog "Start $($target[0]) FAIL elapsed=$($sw.ElapsedMilliseconds)ms err=$($_.Exception.Message)"
    }
}
# Check 360 windows including hidden or small popup windows
Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, System.IntPtr lp); public delegate bool EnumProc(System.IntPtr h, System.IntPtr l); [DllImport("user32.dll")] public static extern int GetWindowTextW(System.IntPtr h, System.Text.StringBuilder s, int n); [DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr h);' -Name EW -Namespace W3
$list = New-Object System.Collections.Generic.List[string]
$cb = [W3.EW+EnumProc]{ param($h, $l)
    $sb = New-Object System.Text.StringBuilder 256
    [W3.EW]::GetWindowTextW($h, $sb, 256) | Out-Null
    if ([W3.EW]::IsWindowVisible($h) -and $sb.Length -gt 0) { $script:list.Add("$h [$($sb.ToString())]") }
    return $true
}
[W3.EW]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
SbLog "Visible windows: $($list -join ' ; ')"
