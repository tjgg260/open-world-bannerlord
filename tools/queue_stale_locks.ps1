# Stale queue locks (dot-sourced by tools/run_autotest.ps1 and the coordinator's queue_slot.ps1; tests:
# tools/tests/test_queue_stale_locks.ps1).
# 25-11 10:47 to 26-11 17:1x the whole test queue and compile slot stood ~30 h: a cap's taskkill /T /F ended a world build
# wrapper before its cleanup, and Modules\CalradiaWorldEngineBuildLock\autotest.txt stayed behind. Every waiter reads any
# Modules\CalradiaWorldEngine*\autotest.txt as "busy", so nothing ran and nothing said so.
# The rule, for the BuildLock (the other autotest.txt files belong to a running game or to the slot hold, handled elsewhere):
# - the lock names its owner ("pid N") and N is dead: cleared;
# - it names no owner, it is older than any build may run (the slot cap is 180 min; StaleMinutes 240) and no world build
#   or slot work is running: cleared;
# - older than StaleMinutes and something still runs (or the owner is alive): kept, and an ALERT goes to the shared log
#   (at most once an hour per lock).
# Every clear is posted to the shared log as an ALERT too.
$script:QslLastScan = [datetime]::MinValue
$script:QslBuilderSeen = $false

# Pure verdict: 'clear', 'alert' or ''. Owner: 0 = no pid named; alive: the named pid runs; builder: a world build or
# slot work runs now.
function Get-StaleLockVerdict([double]$ageMinutes, [int]$ownerPid, [bool]$ownerAlive, [bool]$builder, [double]$staleMinutes = 240) {
    if ($ownerPid -gt 0) {
        if (-not $ownerAlive) { return 'clear' }
        if ($ageMinutes -gt $staleMinutes) { return 'alert' }
        return ''
    }
    if ($ageMinutes -le $staleMinutes) { return '' }
    if ($builder) { return 'alert' }
    return 'clear'
}

# True when a world build or a queue_slot work runs. The process scan costs ~0.3 s: at most once per 5 min.
function Test-BuilderRunning([string]$game) {
    $h = Join-Path $game 'Modules\CalradiaWorldEngineSlotHold\autotest.txt'
    $ht = "" + (Get-Content $h -Raw -ErrorAction SilentlyContinue)   # "" + : a missing file gives "", not $null
    $m = [regex]::Match($ht, 'queue_slot pid (\d+)')
    if ($m.Success -and (Get-Process -Id ([int]$m.Groups[1].Value) -ErrorAction SilentlyContinue)) { return $true }
    if (((Get-Date) - $script:QslLastScan).TotalMinutes -lt 5) { return $script:QslBuilderSeen }
    $script:QslLastScan = Get-Date
    $script:QslBuilderSeen = $false
    foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='python.exe' or Name='powershell.exe' or Name='pwsh.exe'" -ErrorAction SilentlyContinue)) {
        $c = [string]$p.CommandLine
        if ($c -match 'queue_slot\.ps1|run_autotest\.ps1') { continue }
        if ($c -match 'build_native_scene|world_build|build_full_world|editor_import') { $script:QslBuilderSeen = $true; break }
    }
    return $script:QslBuilderSeen
}

function Send-LockAlert([string]$sharedLog, [string]$key, [string]$text, [switch]$Always) {
    $mark = Join-Path $env:TEMP ("cwe_lock_alert_{0}.txt" -f ($key -replace '[^A-Za-z0-9]', '_'))
    if (-not $Always -and (Test-Path $mark) -and (Get-Item $mark).LastWriteTime -gt (Get-Date).AddMinutes(-60)) { return }
    Set-Content $mark (Get-Date -Format s) -ErrorAction SilentlyContinue
    if ($sharedLog -and (Test-Path $sharedLog)) {
        Add-Content $sharedLog ("`n## {0:yyyy-MM-dd HH:mm} queue ALERT (pid {1}): {2}" -f (Get-Date), $PID, $text) -ErrorAction SilentlyContinue
    }
    # Write-Host, not output: this runs inside Test-QueueBusy, whose output is its true/false.
    Write-Host ("{0:HH:mm:ss} queue ALERT: {1}" -f (Get-Date), $text)
}

# Call from a waiter's poll. Clears or alerts on a stale BuildLock; returns nothing.
function Clear-StaleQueueLocks([string]$game, [string]$sharedLog = '', [double]$staleMinutes = 240) {
    $f = Join-Path $game 'Modules\CalradiaWorldEngineBuildLock\autotest.txt'
    $item = Get-Item $f -ErrorAction SilentlyContinue
    if (-not $item) { return }
    $age = ((Get-Date) - $item.LastWriteTime).TotalMinutes
    $text = "" + (Get-Content $f -Raw -ErrorAction SilentlyContinue)
    $m = [regex]::Match($text, '\bpid (\d+)')
    $owner = if ($m.Success) { [int]$m.Groups[1].Value } else { 0 }
    if ($owner -eq 0 -and $age -le $staleMinutes) { return }   # the common case costs one Get-Item
    $alive = ($owner -gt 0) -and [bool](Get-Process -Id $owner -ErrorAction SilentlyContinue)
    $builder = if ($owner -gt 0) { $false } else { Test-BuilderRunning $game }
    $v = Get-StaleLockVerdict $age $owner $alive $builder $staleMinutes
    $say = ($text.Trim() -replace '\s+', ' ')
    if ($say.Length -gt 160) { $say = $say.Substring(0, 160) }
    if ($v -eq 'clear') {
        Remove-Item $f -Force -ErrorAction SilentlyContinue
        $d = Split-Path $f
        if (@(Get-ChildItem $d -Force -ErrorAction SilentlyContinue).Count -eq 0) { Remove-Item $d -Force -ErrorAction SilentlyContinue }
        $why = if ($owner -gt 0) { "its owner pid $owner is gone" } else { "{0:F0} min old, no owner named, no build running" -f $age }
        Send-LockAlert $sharedLog 'buildlock_clear' ("cleared a stale world build lock ({0}): '{1}'" -f $why, $say) -Always
    } elseif ($v -eq 'alert') {
        Send-LockAlert $sharedLog 'buildlock_old' ("the world build lock is {0:F0} min old and still held ({1}): every test and slot waits on it. '{2}'" -f $age, $(if ($owner -gt 0) { "owner pid $owner alive" } else { 'a build or slot work runs' }), $say)
    }
}
