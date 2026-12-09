# External thread sampler for a stuck game (no debugger): suspends each thread of the process for a moment, reads
# its RIP and scans the top of its stack for return addresses into TaleWorlds.Native.dll, then prints per thread
# "module+RVA" frames (outermost last). Busy threads are listed first (CPU time delta over the sample interval).
# Usage: powershell -ExecutionPolicy Bypass -File tools\sample_threads.ps1 -ProcessId <pid> [-Samples 3]
# -Crash: for a crashed game the watchdog still holds (run_autotest.ps1's CRASHED branch): one pass, no busy-time wait, every
# thread listed with its stack pointer, return addresses into ANY module (the C runtime's abort and the system's fast-fail
# frames lie outside TaleWorlds.Native.dll), and up to -Frames of them (default 14).
param([Parameter(Mandatory = $true)][int]$ProcessId, [int]$Samples = 3, [int]$StackBytes = 0x1800, [switch]$Crash, [int]$Frames = 14)

Add-Type @"
using System; using System.Runtime.InteropServices;
public static class ThreadPeek {
  [DllImport("kernel32")] public static extern IntPtr OpenThread(uint a, bool i, uint id);
  [DllImport("kernel32")] public static extern IntPtr OpenProcess(uint a, bool i, int id);
  [DllImport("kernel32")] public static extern uint SuspendThread(IntPtr h);
  [DllImport("kernel32")] public static extern uint ResumeThread(IntPtr h);
  [DllImport("kernel32")] public static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32")] public static extern bool GetThreadContext(IntPtr h, IntPtr ctx);
  [DllImport("kernel32")] public static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, IntPtr n, out IntPtr r);
  // Returns RIP, RSP and a copy of the stack top, or null.
  public static ulong[] Peek(IntPtr proc, uint tid, int stackBytes, out byte[] stack) {
    stack = null;
    IntPtr h = OpenThread(0x0002 | 0x0008, false, tid);
    if (h == IntPtr.Zero) return null;
    IntPtr raw = Marshal.AllocHGlobal(1232 + 16);
    IntPtr ctx = new IntPtr((raw.ToInt64() + 15) & ~15L);
    try {
      if (SuspendThread(h) == 0xFFFFFFFF) return null;
      try {
        Marshal.WriteInt32(ctx + 0x30, 0x100003);
        if (!GetThreadContext(h, ctx)) return null;
        ulong rip = (ulong)Marshal.ReadInt64(ctx + 0xF8), rsp = (ulong)Marshal.ReadInt64(ctx + 0x98);
        stack = new byte[stackBytes]; IntPtr got;
        ReadProcessMemory(proc, new IntPtr((long)rsp), stack, new IntPtr(stackBytes), out got);
        return new ulong[] { rip, rsp };
      } finally { ResumeThread(h); }
    } finally { Marshal.FreeHGlobal(raw); CloseHandle(h); }
  }
}
"@

$p = Get-Process -Id $ProcessId
$proc = [ThreadPeek]::OpenProcess((0x0010 -bor 0x0400), $false, $ProcessId)
$mods = $p.Modules | ForEach-Object { [pscustomobject]@{ Name = $_.ModuleName; Base = [uint64]$_.BaseAddress.ToInt64(); Size = [uint64]$_.ModuleMemorySize } }
function Where-Addr([uint64]$a) {
    foreach ($m in $mods) { if ($a -ge $m.Base -and $a -lt $m.Base + $m.Size) { return "$($m.Name)+0x{0:X}" -f ($a - $m.Base) } }
    return $null
}
$native = $mods | Where-Object Name -eq "TaleWorlds.Native.dll"
$clr = $mods | Where-Object Name -eq "clr.dll"
if ($Crash) {
    # Every thread once. A value on the stack counts as a return address when it lies inside a loaded module.
    [uint64]$lo = ($mods | Measure-Object Base -Minimum).Minimum
    [uint64]$hi = 0; foreach ($m in $mods) { if ($m.Base + $m.Size -gt $hi) { $hi = $m.Base + $m.Size } }
    "=== crash sample: $(@($p.Threads).Count) threads, stack scan $StackBytes bytes, any module"
    foreach ($t in $p.Threads) {
        $stack = $null
        $r = [ThreadPeek]::Peek($proc, [uint32]$t.Id, $StackBytes, [ref]$stack)
        if (-not $r) { "[{0}] not readable" -f $t.Id; continue }
        $rip = Where-Addr $r[0]; if (-not $rip) { $rip = "0x{0:X} (no module: JIT code?)" -f $r[0] }
        $found = @()
        if ($stack) {
            for ($i = 0; $i -le $stack.Length - 8 -and $found.Count -lt $Frames; $i += 8) {
                $v = [BitConverter]::ToUInt64($stack, $i)
                if ($v -lt $lo -or $v -ge $hi) { continue }
                $w = Where-Addr $v
                if ($w) { $found += $w }
            }
        }
        "[{0}] rsp 0x{1:X} rip {2} < {3}" -f $t.Id, $r[1], $rip, ($found -join " < ")
    }
    [void][ThreadPeek]::CloseHandle($proc)
    return
}
for ($s = 1; $s -le $Samples; $s++) {
    $before = @{}; $p.Refresh(); foreach ($t in $p.Threads) { try { $before[$t.Id] = $t.TotalProcessorTime.TotalMilliseconds } catch {} }
    Start-Sleep -Milliseconds 700
    $p.Refresh()
    $rows = foreach ($t in $p.Threads) {
        $busy = 0; try { $busy = $t.TotalProcessorTime.TotalMilliseconds - $before[$t.Id] } catch {}
        $stack = $null
        $r = [ThreadPeek]::Peek($proc, [uint32]$t.Id, $StackBytes, [ref]$stack)
        if (-not $r) { continue }
        $hits = @(Where-Addr $r[0])   # (not $frames: PowerShell names ignore case, and -Frames is an [int] parameter)
        if ($stack) {
            for ($i = 0; $i -le $stack.Length - 8; $i += 8) {
                $v = [BitConverter]::ToUInt64($stack, $i)
                if ($native -and $v -ge $native.Base -and $v -lt $native.Base + $native.Size) { $hits += Where-Addr $v }
                elseif ($clr -and $v -ge $clr.Base -and $v -lt $clr.Base + $clr.Size) { $hits += Where-Addr $v }   # (a thread in the CLR: GC waits, managed locks)
            }
        }
        [pscustomobject]@{ Tid = $t.Id; BusyMs = [int]$busy; Frames = ($hits | Select-Object -First $Frames) -join " < " }
    }
    "=== sample $s"
    $rows | Where-Object { $_.Frames -match "TaleWorlds.Native|clr.dll" -or $_.BusyMs -gt 50 } | Sort-Object BusyMs -Descending |
        ForEach-Object { "[{0} busy {1} ms] {2}" -f $_.Tid, $_.BusyMs, $_.Frames }
}
[void][ThreadPeek]::CloseHandle($proc)
