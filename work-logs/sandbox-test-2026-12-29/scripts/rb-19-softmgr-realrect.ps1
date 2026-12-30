Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class WR19 {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int X, int Y, int cx, int cy, uint flags);
}
"@
$hTarget = [IntPtr]::Zero
$cb = [WR19+EnumProc]{
  param($h, $l)
  $sb = New-Object System.Text.StringBuilder 512
  [WR19]::GetWindowText($h, $sb, 512) | Out-Null
  if ($sb.ToString() -eq '2345软件管家-卸载') { $script:hTarget = $h; return $false }
  return $true
}
[WR19]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
if ($hTarget -ne [IntPtr]::Zero) {
  $r = New-Object WR19+RECT
  [WR19]::GetWindowRect($hTarget, [ref]$r) | Out-Null
  $w = $r.Right - $r.Left; $hgt = $r.Bottom - $r.Top
  SbLog "Win32 rect: L=$($r.Left) T=$($r.Top) R=$($r.Right) B=$($r.Bottom) w=$w h=$hgt"
  [WR19]::ShowWindow($hTarget, 9) | Out-Null
  [WR19]::SetWindowPos($hTarget, [IntPtr]::Zero, 120, 150, 0, 0, 0x0041) | Out-Null
  Start-Sleep -Milliseconds 500
  [WR19]::GetWindowRect($hTarget, [ref]$r) | Out-Null
  $x = $r.Right - 65
  $y = $r.Bottom - 190
  SbLog "Clicking 我要卸载 at $x,$y"
  Invoke-MouseClick $x $y | Out-Null
  Start-Sleep -Milliseconds 600
  Invoke-MouseClick $x $y | Out-Null
  Start-Sleep -Seconds 4
  SbShot 'rb-19-after-click.png' | Out-Null
} else { SbLog "Not found" }
