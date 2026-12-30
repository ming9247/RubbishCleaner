Select-RcTab '残留扫描' | Out-Null
Start-Sleep -Seconds 2
Dump-Rc 'rb-23-leftover-tab.txt'
SbShot 'rb-23-leftover-tab.png' | Out-Null
