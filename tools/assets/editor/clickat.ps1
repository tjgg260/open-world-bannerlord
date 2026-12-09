param([int]$X, [int]$Y, [switch]$Right)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class CA {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
}
"@
[CA]::SetProcessDPIAware() | Out-Null
[CA]::SetCursorPos($X, $Y) | Out-Null
Start-Sleep -Milliseconds 300
$d, $u = if ($Right) { 8, 16 } else { 2, 4 }
[CA]::mouse_event($d, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80; [CA]::mouse_event($u, 0, 0, 0, [UIntPtr]::Zero)
"clicked $X,$Y"
