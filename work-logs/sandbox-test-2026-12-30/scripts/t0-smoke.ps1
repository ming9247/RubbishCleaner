if (-not (Get-Process RubbishCleaner -ErrorAction SilentlyContinue)) {
    Start-Process 'C:\Sandbox\RubbishCleaner.exe'
    SbLog "Started RubbishCleaner from C:\Sandbox\RubbishCleaner.exe"
}
for ($i = 0; $i -lt 30; $i++) {
    Start-Sleep -Seconds 1
    $w = Get-RcTopWins
    if ($w -and $w.Count -gt 0) { SbLog "RC window ready: $($w[0].Current.Name)"; break }
}
# Maximize main window
foreach ($w in (Get-RcTopWins)) {
    Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr hWnd, int nCmdShow);' -Name SW -Namespace W -ErrorAction SilentlyContinue
    [W.SW]::ShowWindow([IntPtr]$w.Current.NativeWindowHandle, 3) | Out-Null
}
Start-Sleep -Seconds 2
# Dismiss first-run onboarding if present
Invoke-RcBtn '开始使用' $false | Out-Null
Invoke-RcBtn '知道了' $false | Out-Null
Invoke-RcBtn '稍后再说' $false | Out-Null
Start-Sleep -Seconds 1
Dump-Rc 't0-dump.txt' | Out-Null
foreach ($w in (Get-RcTopWins)) {
    SbLog "TopWin: [$($w.Current.Name)] hwnd=$($w.Current.NativeWindowHandle) cls=$($w.Current.ClassName)"
}
$p = Get-Process RubbishCleaner -ErrorAction SilentlyContinue | Select-Object -First 1
if ($p) { SbLog "MainWindowResponding=$($p.Responding)" }
