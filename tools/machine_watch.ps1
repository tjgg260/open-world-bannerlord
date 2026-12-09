# The frame ride's machine watcher (see run_machine_guard.ps1): one line every 5 s into -Out (CSV): seconds since start, lane
# work in cores, its top processes, free memory MB, GPU clock MHz, power limit W, temperature C, and what the GPU said.
# It judges nothing; run_autotest.ps1 reads the file when the game ends. It ends when -StopFile appears or the runner is gone.
param([Parameter(Mandatory = $true)][string]$Out, [Parameter(Mandatory = $true)][string]$StopFile, [Parameter(Mandatory = $true)][int]$RunnerPid)
. (Join-Path $PSScriptRoot 'run_machine_guard.ps1')
$me = Get-Process -Id $PID
try { $me.PriorityClass = 'BelowNormal' } catch { }
$start = Get-Date
$prev = Get-MachineSnapshot
$prevAt = $start
$ram = New-Object System.Diagnostics.PerformanceCounter('Memory', 'Available MBytes')   # (a CIM query a sample cost 0.2 s of CPU)
$gpuEvery = 0
$gpu = ',,'
'T,Work,Top,Free,GpuClock,GpuPowerLimit,GpuTemp' | Out-File $Out -Encoding utf8
while (-not (Test-Path $StopFile) -and (Get-Process -Id $RunnerPid -ErrorAction SilentlyContinue)) {
    Start-Sleep -Seconds 5
    $now = Get-MachineSnapshot
    $at = Get-Date
    $sec = ($at - $prevAt).TotalSeconds
    $work = Get-WorkCores $prev $now $sec
    $top = (Get-WorkTop $prev $now $sec).Replace(',', ';')
    $free = [math]::Round($ram.NextValue())
    if (($gpuEvery++ % 2) -eq 0) {   # (nvidia-smi costs a process start: every 10 s)
        try {
            $q = & nvidia-smi --query-gpu=clocks.sm,enforced.power.limit,temperature.gpu --format=csv,noheader,nounits 2>$null | Select-Object -First 1
            if ($q) { $gpu = (([string]$q -split ',') | ForEach-Object { $_.Trim() }) -join ',' }
        } catch { }
    }
    ('{0:0},{1},{2},{3},{4}' -f ($at - $start).TotalSeconds, $work.ToString([System.Globalization.CultureInfo]::InvariantCulture), $top, $free, $gpu) | Out-File $Out -Append -Encoding utf8
    $prev = $now
    $prevAt = $at
}
