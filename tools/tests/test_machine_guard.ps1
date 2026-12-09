# Tests of tools/run_machine_guard.ps1 (no game). Exit 0 when all pass.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\run_machine_guard.ps1')
$script:bad = 0
function Check([string]$what, $got, $want) {
    if ($got -ne $want) { $script:bad++; Write-Output "FAIL ${what}: got '$got', want '$want'" } else { Write-Output "ok   $what" }
}
function S([double]$t, [double]$work, [double]$free) { [pscustomobject]@{ T = $t; Work = $work; Free = $free } }

foreach ($m in 'livingnew town_V1 1 12 ridetour:0,12 rideroute:x', 'x pairframes y', 'x pairglide:1,2 y', 'x frameab z') { Check "frame ride: $m" (Test-FrameRide $m) $true }
Check 'not a frame ride' (Test-FrameRide 'livingnew town_V1 1 12 play:castleshots') $false

$a = @{ '1|5' = @{ Name = 'python'; Cpu = 10.0 }; '2|5' = @{ Name = 'explorer'; Cpu = 0.0 } }
$b = @{ '1|5' = @{ Name = 'python'; Cpu = 30.0 }; '2|5' = @{ Name = 'explorer'; Cpu = 50.0 }; '3|9' = @{ Name = 'find'; Cpu = 5.0 } }
Check 'work cores: two work processes, explorer not counted' (Get-WorkCores $a $b 10) 2.5
Check 'work cores: no time passed' (Get-WorkCores $a $b 0) 0
$c = @{ '9|1' = @{ Name = 'MsMpEng'; Cpu = 99.0 } }
Check 'Defender is not lane work' (Get-WorkCores $a $c 10) 0
Check 'a name is not a substring (pythonx)' (Get-WorkCores @{} @{ '1|1' = @{ Name = 'pythonx'; Cpu = 9.0 } } 1) 0

Check 'clean ride' (Get-MachineVerdict @((S 0 0.2 4000), (S 5 0.3 4000), (S 10 0.9 4000), (S 15 0.1 3600))) ''
Check 'one spike of work is not held' (Get-MachineVerdict @((S 0 0.1 4000), (S 5 3 4000), (S 10 0.1 4000))) ''
$v = Get-MachineVerdict @((S 0 1.5 4000), (S 5 1.5 4000), (S 10 2 4000), (S 15 0.1 4000))
Check 'work over a core for 10 s is void' ($v -match 'lane work over 1') $true
$v = Get-MachineVerdict @((S 0 0.1 2500), (S 5 0.1 2400), (S 10 0.1 2300))
Check 'free memory under the line for 10 s is void' ($v -match 'free memory under 3000 MB') $true
Check 'one dip of free memory is not held' (Get-MachineVerdict @((S 0 0 4000), (S 5 0 2000), (S 10 0 4000))) ''
Check 'no samples is void' ((Get-MachineVerdict @()) -match 'no samples') $true
if ($script:bad) { Write-Output "test_machine_guard: $($script:bad) FAILED"; exit 1 }
Write-Output 'test_machine_guard: all pass'
exit 0
