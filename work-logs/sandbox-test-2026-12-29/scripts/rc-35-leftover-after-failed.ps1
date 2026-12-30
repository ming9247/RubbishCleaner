foreach ($w in (Get-RcTopWins)) {
    if ($w.Current.Name -eq '卸载未完成') {
        $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
        foreach ($b in $btns) {
            if ($b.Current.Name -eq '确定') {
                $r = $b.Current.BoundingRectangle
                Invoke-MouseClick ([int]($r.X + $r.Width/2)) ([int]($r.Y + $r.Height/2)) | Out-Null
                SbLog "Clicked 确定 via UIA rect ($($r.X),$($r.Y))"
            }
        }
    }
}
Start-Sleep -Seconds 1
Select-RcTab '残留扫描' | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'rc-35-leftover-dump.txt' | Out-Null
foreach ($w in (Get-RcTopWins)) {
    $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    SbLog "Leftover tab ListItems=$($items.Count)"
    $n = 0
    foreach ($it in $items) {
        if ($n -ge 12) { break }
        $txts = $it.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        $vals = @(); foreach ($t in $txts) { $vals += $t.Current.Name }
        SbLog ("  LITEM: " + ($vals -join ' | '))
        $n++
    }
}
SbShot 'rc-35b-leftover-after-failed.png'
