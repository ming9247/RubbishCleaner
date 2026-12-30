Add-Type -AssemblyName System.ServiceProcess
foreach ($p in (Get-Process -Name '360tray','360Safe','ZhuDongFangYu' -ErrorAction SilentlyContinue)) {
    $viaPsPath = try { $p.Path } catch { "ERR: $($_.Exception.Message)" }
    $viaMainModule = try { $p.MainModule.FileName } catch { "ERR: $($_.Exception.Message)" }
    SbLog "$($p.ProcessName) pid=$($p.Id) Path=$viaPsPath MainModule=$viaMainModule"
}
# Check if Run key command has arguments affecting executablePath
$val = (Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run').'360Safetray'
SbLog "Run key raw value: [$val]"
# Check StartupScanner path extraction — run UninstallPreparationService-style enumeration via .NET? Just check what processes WMI vs Process.MainModule sees
$wmi360 = Get-CimInstance Win32_Process -Filter "Name='360tray.exe'"
SbLog "WMI ExecutablePath=[$($wmi360.ExecutablePath)] CommandLine=[$($wmi360.CommandLine)]"
