# Close installer window by clicking X (do not trigger 立即体验)
$root = [System.Windows.Automation.AutomationElement]::RootElement
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.ClassName -eq 'XApplication_WndCls') {
    $r = $w.Current.BoundingRectangle
    $xx = [int]($r.X + $r.Width * 0.948)
    $xy = [int]($r.Y + $r.Height * 0.072)
    SbLog "Closing installer at $xx,$xy"
    Invoke-MouseClick $xx $xy | Out-Null
  }
}
Start-Sleep -Seconds 3
Get-Process -Name 'kuai.zip' -ErrorAction SilentlyContinue | ForEach-Object { SbLog "installer still alive pid=$($_.Id), stopping"; Stop-Process -Id $_.Id -Force }

# Inspect install dir, signers, processes, services, Run keys
$dirs = @('C:\Users\user\AppData\Roaming\快压', "$env:ProgramData\快压", 'C:\Users\user\AppData\Local\快压')
foreach ($d in $dirs) {
  if (Test-Path $d) {
    SbLog "DIR EXISTS: $d"
    Get-ChildItem $d -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 60 | ForEach-Object {
      $sig = (Get-AuthenticodeSignature $_.FullName).SignerCertificate
      $subj = if ($sig) { $sig.Subject } else { 'NONE' }
      if ($_.Extension -in '.exe','.dll','.sys' -or $subj -ne 'NONE') {
        SbLog "  FILE $($_.FullName) ($($_.Length)B) signer=[$subj]"
      }
    }
  }
}
Get-CimInstance Win32_Service | Where-Object { $_.PathName -match 'kuai|快压' -or $_.Name -match 'kuai' -or $_.DisplayName -match '快压' } | ForEach-Object {
  SbLog "SVC: $($_.Name) [$($_.DisplayName)] state=$($_.State) start=$($_.StartMode) path=$($_.PathName)"
}
Get-Process | Where-Object { $_.Path -like '*快压*' -or $_.Path -like '*kuai*' -or $_.ProcessName -like '*kuai*' } | ForEach-Object {
  SbLog "PROC: $($_.ProcessName) pid=$($_.Id) path=$($_.Path)"
}
foreach ($rk in 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run','HKCU:\Software\Microsoft\Windows\CurrentVersion\Run') {
  $p = Get-ItemProperty $rk -ErrorAction SilentlyContinue
  if ($p) { $p.PSObject.Properties | Where-Object { $_.Value -is [string] -and $_.Value -match 'kuai|快压' } | ForEach-Object { SbLog "RUN [$rk] $($_.Name) = $($_.Value)" } }
}

# Launch RC and scan startup items
Start-Process -FilePath 'C:\Sandbox\RubbishCleaner.exe'
Start-Sleep -Seconds 15
Invoke-RcBtn '最大化' $true | Out-Null
Start-Sleep -Seconds 2
Select-RcTab '启动项检测' | Out-Null
Invoke-RcBtn '开始扫描' $true | Out-Null
Start-Sleep -Seconds 15
Dump-Rc 'ra-03-rc-all-uia.txt'
Invoke-RcBtn '高风险' $true | Out-Null
Start-Sleep -Seconds 2
SbShot 'ra-03-rc-high.png' | Out-Null
Invoke-RcBtn '全部' $true | Out-Null
Start-Sleep -Seconds 1

$beforeDesk = @(Get-ChildItem 'C:\Users\user\Desktop' -Filter 'RubbishCleaner-报告-*.csv' -File | ForEach-Object { $_.FullName })
Invoke-RcBtn '导出 CSV' $true | Out-Null
Start-Sleep -Seconds 4
$csv = Get-ChildItem 'C:\Users\user\Desktop' -Filter 'RubbishCleaner-报告-*.csv' -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($csv) {
  SbLog "CSV: $($csv.Name) $($csv.Length)B"
  Copy-Item $csv.FullName (Join-Path $SbOut $csv.Name) -Force
  $lines = Import-Csv $csv.FullName
  $lines | Where-Object { ($_ | Out-String) -match 'kuai|快压|Shanghai|广乐' } | ForEach-Object { SbLog "CSV KUAI ROW: $($_ | ConvertTo-Json -Compress)" }
  SbLog "Total CSV rows: $($lines.Count)"
}
(SbShot 'ra-03-rc-all.png') | Out-Null
