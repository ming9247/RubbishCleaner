$svcKey = 'HKLM:\SYSTEM\CurrentControlSet\Services\ZhuDongFangYu'
$sp = Get-ItemProperty $svcKey
SbLog "ZhuDongFangYu Type=$($sp.Type) Start=$($sp.Start) ImagePath=$($sp.ImagePath)"
$sig = Get-AuthenticodeSignature 'C:\Program Files (x86)\360\360Safe\deepscan\zhudongfangyu.exe'
SbLog "zhudongfangyu sig Status=$($sig.Status) Subject=$($sig.SignerCertificate.Subject)"

$rcPath = (Get-Process RubbishCleaner -ErrorAction SilentlyContinue | Select-Object -First 1).Path
SbLog "Restarting RC at $rcPath"
Get-Process RubbishCleaner -ErrorAction SilentlyContinue | ForEach-Object { $_.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 2
Get-Process RubbishCleaner -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2
Start-Process -FilePath $rcPath
Start-Sleep -Seconds 6

Select-RcTab '启动项检测' | Out-Null
Invoke-RcBtn '开始扫描' $true | Out-Null
$deadline = (Get-Date).AddSeconds(60)
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
    $stopBtn = Find-RcElByName '停止' $true 'ControlType.Button'
    if ($stopBtn -and -not $stopBtn.Current.IsEnabled) { break }
}
Start-Sleep -Seconds 2

# Find 360tray row and select it
$found = $false
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    foreach ($it in $items) {
        $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @(); foreach ($t in $txts) { $vals += $t.Current.Name }
        $joined = $vals -join ' | '
        if ($joined -match '360') {
            SbLog "AFTER RESTART 360 ROW: $joined"
            if (-not $found) { Invoke-UiaEl $it | Out-Null; $found = $true; Start-Sleep -Seconds 1 }
        }
    }
    # Detail pane texts on right side or bottom (score explanation)
    $allTxts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
    foreach ($t in $allTxts) {
        $n = $t.Current.Name
        if ($n -match '进程|窗口|签名|规则|360|命中|自保护|安装目录' -and $n.Length -gt 4 -and $n.Length -lt 200) {
            $r = $t.Current.BoundingRectangle
            if ($r.Y -gt 1300 -or $r.X -gt 1400 -or $n -match '进程未|正在运行|窗口|无可见') {
                SbLog "DETAIL [x=$([int]$r.X),y=$([int]$r.Y)] $n"
            }
        }
    }
}
Dump-Rc 'rc-29-dump.txt' | Out-Null
SbShot 'rc-29-360tray-selected.png'
