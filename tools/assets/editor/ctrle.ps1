param([int]$ProcessId)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SlowKeys {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
"@
$h = (Get-Process -Id $ProcessId).MainWindowHandle
[SlowKeys]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 500
# left Ctrl (VK_LCONTROL, scan 0x1D) held across several frames while E (scan 0x12) goes down and up
[SlowKeys]::keybd_event(0xA2, 0x1D, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 400
[SlowKeys]::keybd_event(0x45, 0x12, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 400
[SlowKeys]::keybd_event(0x45, 0x12, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 800
[SlowKeys]::keybd_event(0xA2, 0x1D, 2, [UIntPtr]::Zero)
"sent slow LCtrl+E"
