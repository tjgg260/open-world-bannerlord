# The machine guard of run_autotest.ps1 (the relay, 2026-11-22: three rm89e1 rides were voided by offline work beside them).
# A frame ride (a mode with ridetour, ridewalk, pairframes, pairglide or frameab) measures frames, so the machine must be its
# own. Before it starts and while it rides, the guard reads what the other lanes' work uses: CPU of the tools our sessions run
# (python, find, rg, dotnet, git ...) and free memory. Over one core for 10 s, or under 3 GB free for 10 s, the run is refused
# (exit 6) or marked VOID (exit 5). The rest of the machine (Defender, AWCC, the Claude app) is logged, not judged: AWCC and
# Defender alone are over one core here all day. GPU clock, power limit and temperature are logged beside it.
# Dot-sourced by run_autotest.ps1 and machine_watch.ps1; tests: tools/tests/test_machine_guard.ps1.

$MachineMaxWorkCores = 1.0
$MachineMinFreeMb = 3000
$MachineHoldSeconds = 10

# Our sessions' work tools. The runner itself, the watcher and queue_slot's waiting powershell use almost nothing.
$MachineWorkNames = @('python', 'pythonw', 'find', 'grep', 'rg', 'xargs', 'basename', 'du', 'sort', 'awk', 'sed', 'ls', 'git',
    'dotnet', 'MSBuild', 'VBCSCompiler', 'csc', 'HarmonyCheck', 'testhost', 'blender', 'ffmpeg', '7z', 'tar', 'robocopy', 'rclone',
    'node', 'cargo', 'rustc', 'fxc', 'sacx', 'CWEWorldBuilder')

function Test-FrameRide([string]$mode) { return [bool]($mode -match '\b(ridetour|ridewalk|pairframes|pairglide|frameab)\b') }

# Cores used by the work tools between two process snapshots (@{ "<pid>|<start ticks>" = @{ Name; Cpu (seconds) } }).
# A process that appears only in the second counts from zero (it started in between).
function Get-WorkCores($before, $after, [double]$seconds) {
    if ($seconds -le 0) { return 0.0 }
    $sum = 0.0
    foreach ($k in $after.Keys) {
        if ($MachineWorkNames -notcontains $after[$k].Name) { continue }
        $from = if ($before.ContainsKey($k)) { [double]$before[$k].Cpu } else { 0.0 }
        $d = [double]$after[$k].Cpu - $from
        if ($d -gt 0) { $sum += $d }
    }
    return [math]::Round($sum / $seconds, 2)
}

# The work processes using the most between two snapshots, as text.
function Get-WorkTop($before, $after, [double]$seconds, [int]$n = 3) {
    $rows = @()
    foreach ($k in $after.Keys) {
        if ($MachineWorkNames -notcontains $after[$k].Name) { continue }
        $from = if ($before.ContainsKey($k)) { [double]$before[$k].Cpu } else { 0.0 }
        $c = ([double]$after[$k].Cpu - $from) / [math]::Max(0.1, $seconds)
        if ($c -gt 0.2) { $rows += [pscustomobject]@{ Name = $after[$k].Name; Pid = ($k -split '\|')[0]; Cores = $c } }
    }
    return (($rows | Sort-Object Cores -Descending | Select-Object -First $n | ForEach-Object { '{0} ({1}) {2:0.0}' -f $_.Name, $_.Pid, $_.Cores }) -join ', ')
}

# Samples: [pscustomobject] with T (seconds), Work (cores), Free (MB). Returns '' or why it is void.
# "Held" = two or more consecutive samples past the line that span at least $MachineHoldSeconds.
function Get-MachineVerdict($samples) {
    $worst = @{ Work = 0.0; Free = [double]::MaxValue }
    $runs = @{ Work = @(); Free = @() }
    $cur = @{ Work = $null; Free = $null }
    foreach ($s in $samples) {
        foreach ($kind in 'Work', 'Free') {
            $past = if ($kind -eq 'Work') { $s.Work -gt $MachineMaxWorkCores } else { $s.Free -lt $MachineMinFreeMb }
            if (-not $past) { $cur[$kind] = $null; continue }
            if ($null -eq $cur[$kind]) { $cur[$kind] = $s.T } elseif (($s.T - $cur[$kind]) -ge $MachineHoldSeconds) {
                if ($runs[$kind].Count -eq 0 -or $runs[$kind][-1] -ne $cur[$kind]) { $runs[$kind] += $cur[$kind] }
            }
        }
        if ($s.Work -gt $worst.Work) { $worst.Work = $s.Work }
        if ($s.Free -lt $worst.Free) { $worst.Free = $s.Free }
    }
    $why = @()
    if ($runs.Work.Count) { $why += ('lane work over {0} core(s) for {1} s or more, {2} time(s), most {3:0.0} cores' -f $MachineMaxWorkCores, $MachineHoldSeconds, $runs.Work.Count, $worst.Work) }
    if ($runs.Free.Count) { $why += ('free memory under {0} MB for {1} s or more, {2} time(s), least {3:0} MB' -f $MachineMinFreeMb, $MachineHoldSeconds, $runs.Free.Count, $worst.Free) }
    if (@($samples).Count -eq 0) { return 'VOID: machine guard: no samples (the watcher did not run)' }
    if ($why.Count) { return 'VOID: machine guard: ' + ($why -join '; ') }
    return ''
}

# One snapshot of the work tools' CPU time, and the free memory in MB (what Windows calls available).
function Get-MachineSnapshot {
    $h = @{}
    foreach ($p in [System.Diagnostics.Process]::GetProcesses()) {
        if ($MachineWorkNames -notcontains $p.ProcessName) { $p.Dispose(); continue }
        try { $h["$($p.Id)|$($p.StartTime.Ticks)"] = @{ Name = $p.ProcessName; Cpu = $p.TotalProcessorTime.TotalSeconds } } catch { }
        $p.Dispose()
    }
    return $h
}

# Why a frame ride may not start now ('' = it may): work or free memory over a 10 s look.
function Get-MachineRefusal {
    $a = Get-MachineSnapshot
    $t = Get-Date
    Start-Sleep -Seconds 10
    $b = Get-MachineSnapshot
    $sec = ((Get-Date) - $t).TotalSeconds
    $work = Get-WorkCores $a $b $sec
    if ($work -gt $MachineMaxWorkCores) {
        return ('machine guard: lane work is using {0:0.0} cores ({1}): a frame ride does not start; end it or wait for it' -f $work, (Get-WorkTop $a $b $sec))
    }
    $free = [math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
    if ($free -lt $MachineMinFreeMb) { return ('machine guard: {0} MB of memory free, under {1}: a frame ride does not start' -f $free, $MachineMinFreeMb) }
    return ''
}
