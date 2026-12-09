# Tests of tools/run_gpu_guard.ps1 (no game; made-up nvidia-smi lines). Exit 0 when all pass.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\run_gpu_guard.ps1')
$script:bad = 0
function Check([string]$what, [bool]$ok, $got) {
    if (-not $ok) { $script:bad++; Write-Output "FAIL ${what}: got '$got'" } else { Write-Output "ok   $what" }
}
function S([string]$line) { ConvertFrom-GpuLine $line }

$s = S '45.00, 45.00, 1312, 38.51'; Check 'a line reads' ($s.Limit -eq 45 -and $s.Enforced -eq 45 -and $s.Clock -eq 1312 -and $s.Draw -eq 38.51) $s
$s = S '[N/A], 115.44, 435, 8.88'; Check 'this laptop: no power.limit, the enforced one binds' ($null -eq $s.Limit -and (Get-GpuBinding $s) -eq 115.44) $s
Check 'neither limit is no sample' ($null -eq (S '[N/A], [N/A], 1312, 38.51')) ''
$v = Get-GpuSummary @((S '[N/A], 100, [N/A], [N/A]')); Check 'no clock or draw prints ?' ($v -eq 'gpu: limit 100-100 W, clock mean ? MHz, draw mean ? W (1 samples)') $v
Check 'a short line is no sample' ($null -eq (S '45.00, 1312')) ''
Check 'empty is no sample' ($null -eq (S '')) ''
Check 'the lower of set and enforced binds' ((Get-GpuBinding (S '115.00, 60.00, 1500, 50')) -eq 60) ''

# vc15 R1 on arm, 12-02: 45 W all ride
$on = @(1..8 | ForEach-Object { S '45.00, 45.00, 1312, 40.0' })
$off = @((S '110.00, 110.00, 1880, 100'), (S '115.00, 115.00, 1890, 105'), (S '118.03, 118.03, 1900, 108'))
$v = Get-GpuSummary $on; Check 'summary of the 45 W ride' ($v -eq 'gpu: limit 45-45 W, clock mean 1312 MHz, draw mean 40 W (8 samples)') $v
$v = Get-GpuSummary @(); Check 'summary with no samples' ($v -match '^gpu: no samples') $v
$v = Get-GpuSummary @($null, (S '100, 100, 1800, 90')); Check 'a missing sample is skipped' ($v -match '\(1 samples\)') $v

$v = Get-GpuFrameVerdict $on; Check '45 W is under the floor: INVALID, not VOID' ($v -match '^INVALID: GPU limit 45 W \(under the 90 W floor' -and $v -match 'not VOID') $v
$v = Get-GpuFrameVerdict $on 40; Check 'the floor as given' ($v -eq '') $v
$v = Get-GpuFrameVerdict @((S '110, 110, 1880, 100'), (S '118, 118, 1900, 108')); Check '110-118 W: within 10 W, judged' ($v -eq '') $v
$v = Get-GpuFrameVerdict @((S '[N/A], 135, 400, 10'), (S '[N/A], 115, 1850, 100'), (S '[N/A], 117.23, 1860, 104')); Check 'vc15 hour 19: Dynamic Boost 115-135 W is judged' ($v -eq '') $v
$v = Get-GpuFrameVerdict @(); Check 'no samples: INVALID' ($v -match '^INVALID: GPU limit unknown') $v
$v = Get-GpuFrameVerdict @((S '90, 90, 1800, 80')); Check 'exactly the floor is judged' ($v -eq '') $v

$la = Read-GpuLimits @('x', (Get-GpuSummary $on), 'y'); Check 'a result line reads back' ($la.Min -eq 45 -and $la.Max -eq 45) $la
$lb = Read-GpuLimits @((Get-GpuSummary $off)); Check 'the off arm reads back' ($lb.Min -eq 110 -and $lb.Max -eq 118) $lb
Check 'no gpu line reads as null' ($null -eq (Read-GpuLimits @('nothing'))) ''
$v = Get-GpuPairVerdict $la $lb; Check 'the vc15 pop_view pair is INVALID' ($v -match '^INVALID: GPU pair: arm A 45-45 W, arm B 110-118 W') $v
$v = Get-GpuPairVerdict $lb @{ Min = 112; Max = 116 }; Check 'two arms within 10 W: ok' ($v -eq '') $v
$v = Get-GpuPairVerdict @{ Min = 100; Max = 100 } @{ Min = 111; Max = 111 }; Check '11 W apart: INVALID' ($v -match '^INVALID') $v
$v = Get-GpuPairVerdict @{ Min = 110; Max = 118 } @{ Min = 115; Max = 135 }; Check 'boost tops differ, lows within 10 W: ok' ($v -eq '') $v
$v = Get-GpuPairVerdict $la $null; Check 'an arm without a gpu line: INVALID' ($v -match 'no "gpu:" line') $v

$t0 = Get-Date
$h = Get-GpuSample 1000 'powershell.exe' '-NoProfile -Command "Start-Sleep -Seconds 20"'
$el = ((Get-Date) - $t0).TotalSeconds
Check 'a hanging nvidia-smi is killed at the timeout and gives no sample' ($null -eq $h -and $el -lt 5) "$h after $el s"
Check 'a missing nvidia-smi gives no sample' ($null -eq (Get-GpuSample 1000 'no_such_nvidia_smi.exe')) ''
$e = Get-GpuSample 5000 'cmd.exe' '/c echo 45.00, 45.00, 1312, 38.51'; Check 'a quick answer reads' ($e.Enforced -eq 45 -and $e.Clock -eq 1312) $e
$g = Get-GpuSample; Check 'nvidia-smi reads or answers null without throwing' ($null -eq $g -or (Get-GpuBinding $g) -gt 0) $g

if ($script:bad) { Write-Output "test_gpu_guard: $($script:bad) FAILED"; exit 1 }
Write-Output 'test_gpu_guard: all pass'
exit 0
