# Search for exported json anywhere likely
foreach ($p in @('C:\Sandbox', 'C:\Users\user\Documents', 'C:\Users\user\Desktop', 'C:\Windows\System32')) {
  Get-ChildItem $p -Filter '*.json' -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '*export*' -or $_.Name -like '*trust-table*' } | ForEach-Object {
    SbLog "FOUND JSON: $($_.FullName) ($($_.Length)B)"
    Copy-Item $_.FullName $SbOut -Force
  }
}
Get-ChildItem 'C:\Sandbox' -ErrorAction SilentlyContinue | ForEach-Object { SbLog "C:\Sandbox item: $($_.Name)" }

# Scroll inner ListBox with mouse wheel and select ghostlnk*
Select-RcTab '设置' | Out-Null
Start-Sleep -Seconds 1
$w = Get-RcTopWins | Select-Object -First 1
$lbRect = $null
foreach ($l in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($l.Current.ControlType.ProgrammaticName -eq 'ControlType.List' -and -not $l.Current.IsOffscreen -and $l.Current.BoundingRectangle.Width -gt 400) { $lbRect = $l.Current.BoundingRectangle; break }
}
if ($lbRect) {
  $cx = [int]($lbRect.X + $lbRect.Width/2); $cy = [int]($lbRect.Y + $lbRect.Height/2)
  for ($i=0; $i -lt 15; $i++) { [SbMouse]::Wheel($cx, $cy, -120*5) }
  SbLog "wheeled listbox at $cx,$cy"
}
Start-Sleep -Seconds 2
$w = Get-RcTopWins | Select-Object -First 1
foreach ($d in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($d.Current.ControlType.ProgrammaticName -eq 'ControlType.Text' -and $d.Current.Name -eq 'ghostlnk*' -and -not $d.Current.IsOffscreen) {
    $r = $d.Current.BoundingRectangle
    SbLog "found ghostlnk* at $r"
    Invoke-MouseClick ([int]($r.X+15)) ([int]($r.Y+8)) | Out-Null
    break
  }
}
Start-Sleep -Seconds 2
Invoke-RcBtn '删除规则' $true | Out-Null
Start-Sleep -Seconds 3
$userFile = 'C:\ProgramData\RubbishCleaner\trust-table.json'
SbLog "user trust json after delete: $(if(Test-Path $userFile){(Get-Content $userFile -Raw) -replace '\s+',' '}else{'FILE GONE'})"
SbShot 'p1-14-end.png'
