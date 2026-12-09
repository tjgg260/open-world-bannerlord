# Tests of tools/queue_stale_locks.ps1 (no game; a fake game folder in %TEMP%). Exit 0 when all pass.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\queue_stale_locks.ps1')
$script:bad = 0
function Check([string]$what, $got, $want) {
    if ($got -ne $want) { $script:bad++; Write-Output "FAIL ${what}: got '$got', want '$want'" } else { Write-Output "ok   $what" }
}
# The verdict table.
Check 'named owner dead: clear'                 (Get-StaleLockVerdict 5 4242 $false $false) 'clear'
Check 'named owner alive, young: keep'          (Get-StaleLockVerdict 5 4242 $true $false) ''
Check 'named owner alive, old: alert'           (Get-StaleLockVerdict 300 4242 $true $false) 'alert'
Check 'no owner, young: keep (no scan)'         (Get-StaleLockVerdict 100 0 $false $false) ''
Check 'no owner, old, nothing runs: clear'      (Get-StaleLockVerdict 300 0 $false $false) 'clear'
Check 'no owner, old, a build runs: alert only' (Get-StaleLockVerdict 300 0 $false $true) 'alert'
Check 'the 180 min slot cap is not stale'       (Get-StaleLockVerdict 181 0 $false $false) ''

# End to end on a fake game folder (the 25-11 case: a no-pid lock, 6 h old, nothing running; then a dead-pid lock).
$g = Join-Path $env:TEMP ("cwe_qsl_test_{0}" -f $PID)
$d = Join-Path $g 'Modules\CalradiaWorldEngineBuildLock'
$log = Join-Path $g 'shared.md'
try {
    Remove-Item (Join-Path $env:TEMP 'cwe_lock_alert_buildlock_*.txt') -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory $d -Force | Out-Null
    Set-Content $log ''
    $f = Join-Path $d 'autotest.txt'
    Set-Content $f 'world build lock: cwe_naval_rm89vc8 (no pid)'
    (Get-Item $f).LastWriteTime = (Get-Date).AddHours(-6)
    $script:QslLastScan = Get-Date; $script:QslBuilderSeen = $false   # no process scan in a test
    Clear-StaleQueueLocks $g $log 6>$null
    Check 'old no-pid lock is cleared' (Test-Path $f) $false
    Check 'its folder goes too' (Test-Path $d) $false
    Check 'the clear is an ALERT in the shared log' ([bool](Select-String $log -Pattern 'queue ALERT.*cleared a stale world build lock' -Quiet)) $true

    New-Item -ItemType Directory $d -Force | Out-Null
    Set-Content $f 'world build lock: x whole-map build, pid 999999, set 10:00'
    Clear-StaleQueueLocks $g $log 6>$null
    Check 'dead-pid lock is cleared at once' (Test-Path $f) $false

    New-Item -ItemType Directory $d -Force | Out-Null
    Set-Content $f "world build lock: x whole-map build, pid $PID, set 10:00"
    Clear-StaleQueueLocks $g $log 6>$null
    Check 'live-pid lock stays' (Test-Path $f) $true

    Set-Content $f 'world build lock: y (no pid)'
    (Get-Item $f).LastWriteTime = (Get-Date).AddHours(-6)
    $script:QslLastScan = Get-Date; $script:QslBuilderSeen = $true    # a build runs
    Clear-StaleQueueLocks $g $log 6>$null
    Check 'old lock with a build running stays' (Test-Path $f) $true
    Check 'and is alerted' ([bool](Select-String $log -Pattern 'world build lock is \d+ min old and still held' -Quiet)) $true
} finally {
    Remove-Item $g -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $env:TEMP 'cwe_lock_alert_buildlock_*.txt') -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { Write-Output "test_queue_stale_locks: $($script:bad) FAILED"; exit 1 }
Write-Output 'test_queue_stale_locks: all pass'
