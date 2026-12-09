# The GPU check of a pair's two arms (run_gpu_guard.ps1): reads each saved run's autotest_result.txt "gpu: limit A-B W" line.
#   .\tools\gpu_pair_check.ps1 -A %TEMP%\cwe_runs\<on arm> -B %TEMP%\cwe_runs\<off arm>
# Prints "gpu pair: ok ..." (exit 0) or the INVALID line (exit 1): the pair's frame half is not judged.
param([Parameter(Mandatory = $true)][string]$A, [Parameter(Mandatory = $true)][string]$B)
. (Join-Path $PSScriptRoot 'run_gpu_guard.ps1')
$la = Read-GpuLimits @(Get-Content (Join-Path $A 'autotest_result.txt') -ErrorAction SilentlyContinue)
$lb = Read-GpuLimits @(Get-Content (Join-Path $B 'autotest_result.txt') -ErrorAction SilentlyContinue)
$v = Get-GpuPairVerdict $la $lb
if ($v) { Write-Output $v; exit 1 }
Write-Output ('gpu pair: ok, arm A {0:0}-{1:0} W, arm B {2:0}-{3:0} W' -f $la.Min, $la.Max, $lb.Min, $lb.Max)
exit 0
