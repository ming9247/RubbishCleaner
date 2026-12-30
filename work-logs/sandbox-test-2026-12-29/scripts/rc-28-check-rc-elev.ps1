Add-Type -MemberDefinition @'
[DllImport("kernel32.dll", SetLastError=true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
[DllImport("kernel32.dll", SetLastError=true)] public static extern bool CloseHandle(IntPtr h);
[DllImport("advapi32.dll", SetLastError=true)] public static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr tok);
[DllImport("advapi32.dll", SetLastError=true)] public static extern bool GetTokenInformation(IntPtr tok, int cls, out int info, int len, out int ret);
[DllImport("kernel32.dll", SetLastError=true)] public static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, System.Text.StringBuilder buf, ref uint size);
'@ -Name NT -Namespace W
function Test-Elev($pidToTest) {
    $h = [W.NT]::OpenProcess(0x1000, $false, $pidToTest) # PROCESS_QUERY_LIMITED_INFORMATION
    $err1 = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
    $path = ''
    if ($h -ne [IntPtr]::Zero) {
        $sb = New-Object System.Text.StringBuilder 1024
        $sz = [uint32]$sb.Capacity
        [W.NT]::QueryFullProcessImageNameW($h, 0, $sb, [ref]$sz) | Out-Null
        $path = $sb.ToString()
        [W.NT]::CloseHandle($h) | Out-Null
    }
    $th = [W.NT]::OpenProcess($pidToTest, 0x0400, $false) # dummy overload check below
    $ph = [W.NT]::OpenProcess(0x0400, $false, $pidToTest) # PROCESS_QUERY_INFORMATION
    $tok = [IntPtr]::Zero
    $elev = -1
    if ($ph -ne [IntPtr]::Zero) {
        if ([W.NT]::OpenProcessToken($ph, 8, [ref]$tok)) { # TOKEN_QUERY
            $ret = 0
            [W.NT]::GetTokenInformation($tok, 20, [ref]$elev, 4, [ref]$ret) | Out-Null # TokenElevation
            [W.NT]::CloseHandle($tok) | Out-Null
        }
        [W.NT]::CloseHandle($ph) | Out-Null
    }
    SbLog "PID $pidToTest OpenProcess(0x1000) h=$h err=$err1 path=$path TokenElevation=$elev"
}
foreach ($p in (Get-Process RubbishCleaner, 360tray, 360Safe, ZhuDongFangYu, cmd -ErrorAction SilentlyContinue)) { Test-Elev $p.Id }
