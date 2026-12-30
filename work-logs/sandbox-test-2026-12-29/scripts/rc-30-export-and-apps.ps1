# Close explorer windows opened by export after checking
Invoke-RcBtn '导出 CSV' $true | Out-Null
Start-Sleep -Seconds 2
Invoke-RcBtn '导出 HTML' $true | Out-Null
Start-Sleep -Seconds 3
$desktop = [Environment]::GetFolderPath('Desktop')
Get-ChildItem $desktop -Filter 'RubbishCleaner*' | Sort-Object LastWriteTime -Descending | Select-Object -First 4 | ForEach-Object {
    SbLog "EXPORTED FILE: $($_.FullName) size=$($_.Length)"
    if ($_.Extension -eq '.csv') {
        $lines = Get-Content $_.FullName -Encoding UTF8
        SbLog "CSV line count=$($lines.Count) header=$($lines[0])"
        foreach ($l in $lines) { if ($l -match '360|主动防御|ZhuDongFangYu') { SbLog "CSV ROW: $l" } }
        $lines | Out-File (Join-Path $SbOut 'export-startup.csv') -Encoding utf8
    }
}
# Close explorer windows just opened
Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -ne '' } | ForEach-Object { $_.CloseMainWindow() | Out-Null }

# Expand 360tray row via its expand button
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    foreach ($it in $items) {
        if ($it.Current.Name -like '*360tray*' -or ($it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name }) -join ' ' -match '360tray') {
            $btns = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
            SbLog "360tray row buttons count=$($btns.Count)"
            foreach ($b in $btns) { SbLog "  btn [$($b.Current.Name)]"; Invoke-UiaEl $b | Out-Null }
            Start-Sleep -Seconds 1
            Dump-Rc 'rc-30-expanded.txt' | Out-Null
        }
    }
}

# Switch to 已安装软件
Select-RcTab '已安装软件' | Out-Null
Start-Sleep -Seconds 2
# Log buttons available on this tab
$w = (Get-RcTopWins)[0]
$allBtns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
foreach ($b in $allBtns) {
    if ($b.Current.IsEnabled -and -not $b.Current.IsOffscreen) {
        $r = $b.Current.BoundingRectangle
        if ($r.Y -lt 220) { SbLog "TOP BTN: [$($b.Current.Name)] xy=($([int]$r.X),$([int]$r.Y))" }
    }
}
# Find refresh/scan button on this page
foreach ($name in @('刷新列表', '刷新', '重新扫描', '扫描软件', '读取已安装软件')) {
    $b = Find-RcElByName $name $true 'ControlType.Button'
    if ($b -and $b.Current.IsEnabled) { Invoke-UiaEl $b | Out-Null; SbLog "Clicked $name"; break }
}
Start-Sleep -Seconds 5
Dump-Rc 'rc-30-apps-dump.txt' | Out-Null
# Dump rows on apps tab
foreach ($w2 in (Get-RcTopWins)) {
    $items = $w2.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    SbLog "Apps tab ListItems: $($items.Count)"
    foreach ($it in $items) {
        $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @(); foreach ($t in $txts) { $vals += ($t.Current.Name -replace '\s+',' ') }
        SbLog ("  APP ROW: " + ($vals -join ' | '))
    }
}
SbShot 'rc-30-apps-tab.png'
