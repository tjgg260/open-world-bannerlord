# The GPU guard of run_autotest.ps1 (the relay and coordinator-3, 2026-12-02: vc15's R1 on arm 20261202_093640 rode at a 45 W GPU
# power limit, mean clock 1312 MHz, and its off arm 095136 at 110-118 W, 1891 MHz; the pair's frames were not comparable, and D160
# had been filed on the 45 W ride). The runner samples the GPU with nvidia-smi when the game starts and every 60 s (a short child
# process from the runner, never the game's thread) and writes "gpu: ..." into autotest_result. A frame ride whose lowest power
# limit is under the floor (-GpuFloorW, default 90) gets "INVALID: GPU ..." as its frame verdict: the run is not VOID, its other
# results stand, only its frames are not judged. tools/gpu_pair_check.ps1: two arms whose lowest limits are more than 10 W apart.
# (Dynamic Boost moves the enforced limit about 110-135 W in a healthy run, so the spread inside a run judges nothing.) Tests: tools/tests/test_gpu_guard.ps1.

$GpuPairMaxDiffW = 10.0

# One sample: {Limit (power.limit W), Enforced (enforced.power.limit W), Clock (clocks.sm MHz), Draw (power.draw W)}, or $null when
# nvidia-smi is missing or says something we can't read.
# (coordinator-3 12-02) nvidia-smi can hang around a TDR: it gets $timeoutMs, then is killed and the sample is $null, so the
# runner's watch loop keeps enforcing the game's timeout.
function Get-GpuSample([int]$timeoutMs = 5000, [string]$exe = 'nvidia-smi.exe', [string]$arguments = '--query-gpu=power.limit,enforced.power.limit,clocks.sm,power.draw --format=csv,noheader,nounits') {
    $p = $null
    try {
        $si = New-Object System.Diagnostics.ProcessStartInfo
        $si.FileName = $exe; $si.Arguments = $arguments
        $si.UseShellExecute = $false; $si.CreateNoWindow = $true
        $si.RedirectStandardOutput = $true; $si.RedirectStandardError = $true
        $p = [System.Diagnostics.Process]::Start($si)
        $out = $p.StandardOutput.ReadToEndAsync()
        $null = $p.StandardError.ReadToEndAsync()
        if (-not $p.WaitForExit($timeoutMs)) {
            try { $p.Kill() } catch { }
            return $null
        }
        $first = @(([string]$out.Result) -split "`r?`n" | Where-Object { $_.Trim() })
        if (-not $first.Count) { return $null }
        return (ConvertFrom-GpuLine $first[0])
    } catch { return $null } finally { if ($p) { $p.Dispose() } }
}

# "45.00, 45.00, 1312, 38.51" -> the sample. A field that is not a number ("[N/A]") is $null: this laptop's GPU says
# "[N/A], 115.44, 435, 8.88" (no power.limit, only the enforced one). $null when neither limit reads.
function ConvertFrom-GpuLine([string]$line) {
    if (-not $line) { return $null }
    $f = @($line -split ',' | ForEach-Object { $_.Trim() })
    if ($f.Count -lt 4) { return $null }
    $v = @()
    foreach ($x in $f[0..3]) {
        $d = 0.0
        if ([double]::TryParse($x, [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$d)) { $v += $d } else { $v += $null }
    }
    if ($null -eq $v[0] -and $null -eq $v[1]) { return $null }
    return [pscustomobject]@{ Limit = $v[0]; Enforced = $v[1]; Clock = $v[2]; Draw = $v[3] }
}

# The limit that binds: the lower of the set and the enforced limit (whichever read).
function Get-GpuBinding($s) {
    if ($null -eq $s.Limit) { return [double]$s.Enforced }
    if ($null -eq $s.Enforced) { return [double]$s.Limit }
    return [math]::Min([double]$s.Limit, [double]$s.Enforced)
}

# The line for autotest_result.
function Get-GpuSummary($samples) {
    $s = @($samples | Where-Object { $_ })
    if (-not $s.Count) { return 'gpu: no samples (nvidia-smi did not answer)' }
    $lim = @($s | ForEach-Object { Get-GpuBinding $_ } | Measure-Object -Minimum -Maximum)
    $c = @($s | Where-Object { $null -ne $_.Clock } | ForEach-Object { [double]$_.Clock })
    $d = @($s | Where-Object { $null -ne $_.Draw } | ForEach-Object { [double]$_.Draw })
    $clk = if ($c.Count) { '{0:0}' -f ($c | Measure-Object -Average).Average } else { '?' }
    $drw = if ($d.Count) { '{0:0}' -f ($d | Measure-Object -Average).Average } else { '?' }
    return ('gpu: limit {0:0}-{1:0} W, clock mean {2} MHz, draw mean {3} W ({4} samples)' -f $lim[0].Minimum, $lim[0].Maximum, $clk, $drw, $s.Count)
}

# A frame ride's GPU verdict: '' when its frames may be judged, else an INVALID line.
function Get-GpuFrameVerdict($samples, [double]$floorW = 90) {
    $s = @($samples | Where-Object { $_ })
    if (-not $s.Count) { return 'INVALID: GPU limit unknown (no nvidia-smi samples): this ride''s frames are not judged; the run is not VOID' }
    $lim = @($s | ForEach-Object { Get-GpuBinding $_ } | Measure-Object -Minimum -Maximum)[0]
    if ($lim.Minimum -lt $floorW) { return ('INVALID: GPU limit {0:0} W (under the {1:0} W floor; laptop power mode or battery?): this ride''s frames are not judged; the run is not VOID' -f $lim.Minimum, $floorW) }
    # (12-02, vc15 hour-19 ride 20261202_101623) no "moved" rule: Dynamic Boost moves the enforced limit 110-135 W in a healthy run
    # (the 135 when the GPU idles at the load), and that ride was marked INVALID for it while its 5 s watch read 110-117 W all ride.
    return ''
}

# The "gpu: limit A-B W" line of a result read back: @{Min; Max}, or $null.
function Read-GpuLimits([string[]]$resultLines) {
    foreach ($l in $resultLines) {
        if ($l -match '^gpu: limit ([\d.]+)-([\d.]+) W') { return @{ Min = [double]$Matches[1]; Max = [double]$Matches[2] } }
    }
    return $null
}

# The two arms of a pair: '' when their limits agree within $maxDiffW, else an INVALID line for the pair's frame half.
function Get-GpuPairVerdict($a, $b, [double]$maxDiffW = $GpuPairMaxDiffW) {
    if (-not $a -or -not $b) { return 'INVALID: GPU pair: an arm has no "gpu:" line; the pair''s frames are not judged' }
    # the lowest limit of each arm (Dynamic Boost raises the top in any healthy run): 45 vs 110 W is a pair apart, 110 vs 115 is not
    if ([math]::Abs($a.Min - $b.Min) -gt $maxDiffW) { return ('INVALID: GPU pair: arm A {0:0}-{1:0} W, arm B {2:0}-{3:0} W (lowest limits more than {4:0} W apart): the pair''s frames are not judged' -f $a.Min, $a.Max, $b.Min, $b.Max, $maxDiffW) }
    return ''
}
