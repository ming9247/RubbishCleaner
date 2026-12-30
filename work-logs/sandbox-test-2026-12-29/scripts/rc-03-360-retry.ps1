Get-Process -Name 'AgreementViewer' -ErrorAction SilentlyContinue | ForEach-Object { $_.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 1
# Move installer to front and click 重新下载
foreach ($w in ([System.Windows.Automation.AutomationElement]::RootElement).FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.Name -eq '360安全卫士-安装') {
    $r = $w.Current.BoundingRectangle
    SbLog "Installer rect=$r"
    # 重新下载 button at relative (0.5, 0.628) of window (879,466,600,380) -> y=466+238=704
    Invoke-MouseClick ([int]($r.X + $r.Width*0.5)) ([int]($r.Y + $r.Height*0.628)) | Out-Null
    SbLog "Clicked 重新下载"
  }
}
# Network diagnostics from guest
foreach ($url in @('https://www.baidu.com', 'https://www.360.cn', 'https://dl.360safe.com/inst360safe/inst.exe', 'http://dl.360safe.com/360safe/360safe.exe')) {
  try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $req = [System.Net.HttpWebRequest]::Create($url)
    $req.Timeout = 8000
    $req.Method = 'HEAD'
    $resp = $req.GetResponse()
    SbLog "NET OK $url -> $([int]$resp.StatusCode) in $($sw.ElapsedMilliseconds)ms"
    $resp.Close()
  } catch { SbLog "NET ERR $url -> $($_.Exception.Message)" }
}
Start-Sleep -Seconds 20
SbShot 'rc-03-retry.png' | Out-Null
