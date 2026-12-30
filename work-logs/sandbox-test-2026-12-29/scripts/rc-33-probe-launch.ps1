# Close RC 卸载未完成 dialog by EnumWindows/Win32 FindWindow + button click
Add-Type -MemberDefinition @'
[DllImport("user32.dll", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string title);
[DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr h, int id);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
[DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, int e);
'@ -Name U32b -Namespace W2
$h = [W2.U32b]::FindWindowW('#32770', '卸载未完成')
SbLog "卸载未完成 hwnd=$h"
if ($h -ne [IntPtr]::Zero) {
    $b = [W2.U32b]::GetDlgItem($h, 1)
    if ($b -ne [IntPtr]::Zero) {
        # click center of button via rect
        Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out R r); public struct R { public int L,T,Rt,B; }' -Name U32c -Namespace W2
        $rect = New-Object W2.R
        [W2.U32c]::GetWindowRect($b, [ref]$rect) | Out-Null
        [W2.U32b]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 200
        Invoke-MouseClick ([int](($rect.L+$rect.Rt)/2)) ([int](($rect.T+$rect.B)/2)) | Out-Null
        SbLog "Closed 卸载未完成"
    }
}

# Check uninst.exe file & ACL
$un = 'C:\Program Files (x86)\360\360Safe\uninst.exe'
SbLog "uninst exists=$(Test-Path $un) size=$((Get-Item $un).Length)"
$acl = Get-Acl $un
foreach ($a in $acl.Access) { SbLog "ACL: $($a.IdentityReference) $($a.FileSystemRights) $($a.AccessControlType)" }

# Test explorer launch UseShellExecute=false
foreach ($us in @($false, $true)) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'explorer.exe'
    $psi.Arguments = '/select,"C:\Users\user\Desktop\RubbishCleaner-报告-20261230-014003.csv"'
    $psi.UseShellExecute = $us
    $sw = [Diagnostics.Stopwatch]::StartNew()
    try {
        $p = [Diagnostics.Process]::Start($psi)
        $sw.Stop()
        SbLog "Launch explorer UseShellExecute=$us OK pid=$($p.Id) elapsed=$($sw.ElapsedMilliseconds)ms"
    } catch {
        $sw.Stop()
        SbLog "Launch explorer UseShellExecute=$us FAIL elapsed=$($sw.ElapsedMilliseconds)ms err=$($_.Exception.Message)"
    }
}

# Test uninst launch UseShellExecute=false
$psi2 = New-Object System.Diagnostics.ProcessStartInfo
$psi2.FileName = $un
$psi2.WorkingDirectory = Split-Path $un
$psi2.UseShellExecute = $false
$sw2 = [Diagnostics.Stopwatch]::StartNew()
try {
    $p2 = [Diagnostics.Process]::Start($psi2)
    $sw2.Stop()
    SbLog "Launch uninst UseShellExecute=false OK pid=$($p2.Id) HasExited=$($p2.HasExited) elapsed=$($sw2.ElapsedMilliseconds)ms"
} catch {
    $sw2.Stop()
    SbLog "Launch uninst UseShellExecute=false FAIL elapsed=$($sw2.ElapsedMilliseconds)ms err=$($_.Exception.Message)"
}
Start-Sleep -Seconds 5
Get-Process uninst,Au_,Un_A,Un_B -ErrorAction SilentlyContinue | ForEach-Object { SbLog "uninst proc now: $($_.ProcessName) pid=$($_.Id) mainWin=[$($_.MainWindowTitle)]" }
SbShot 'rc-33-after-uninst-launch.png'
