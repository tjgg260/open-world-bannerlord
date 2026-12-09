# Tests of tools/run_standby_guard.ps1 (no game, no event log: made-up events). Exit 0 when all pass.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\run_standby_guard.ps1')
$script:bad = 0
function Check([string]$what, [bool]$ok, $got) {
    if (-not $ok) { $script:bad++; Write-Output "FAIL ${what}: got '$got'" } else { Write-Output "ok   $what" }
}
function Ev([string]$t, [string]$r = 'Lid') { [pscustomobject]@{ Time = [datetime]::ParseExact("2026-12-02 $t", 'yyyy-MM-dd HH:mm:ss', $null); Reason = $r } }
function At([string]$t) { [datetime]::ParseExact("2026-12-02 $t", 'yyyy-MM-dd HH:mm:ss', $null) }

# vc14 run 3, 12-02: the lid closed at 00:26:34, flaps at 01:27-01:28
$ev = @((Ev '00:26:34'), (Ev '01:27:10' '16777220'), (Ev '01:28:41' '16777220'))
$w = Get-StandbyWait @() (At '01:30:00'); Check 'no events: claim' ($w -eq '') $w
$w = Get-StandbyWait $ev (At '01:30:55'); Check 'two minutes after a flap: wait' ($w -match 'not claiming until 01:43:41') $w
$w = Get-StandbyWait $ev (At '01:43:42'); Check 'fifteen minutes quiet: claim' ($w -eq '') $w
$w = Get-StandbyWait $ev (At '00:30:00'); Check 'the newest event in the window counts, not a later one' ($w -match 'at 00:26:34 \(reason Lid\)') $w
$w = Get-StandbyWait @((Ev '01:00:00')) (At '01:05:00') 3; Check 'quiet minutes as given' ($w -eq '') $w
$w = Get-StandbyWait @((Ev '01:00:00' '')) (At '01:05:00'); Check 'no reason prints ?' ($w -match 'reason \?') $w

$v = Get-StandbyVoid $ev (At '00:15:53') (At '01:28:00'); Check 'run 3 is void' ($v -match '^VOID: standby guard: .* \(2 Kernel-Power 506/507 events: 00:26:34 \(Lid\), 01:27:10 \(16777220\)\)') $v
$v = Get-StandbyVoid $ev (At '01:45:00') (At '02:15:00'); Check 'a run after the flaps is not void' ($v -eq '') $v
$v = Get-StandbyVoid @() (At '01:45:00') (At '02:15:00'); Check 'no events: not void' ($v -eq '') $v
$v = Get-StandbyVoid $ev (At '00:26:34') (At '00:26:34'); Check 'an event on the edge counts' ($v -match '^VOID') $v
$many = @(1..5 | ForEach-Object { Ev ("01:0{0}:00" -f $_) })
$v = Get-StandbyVoid $many (At '01:00:00') (At '02:00:00'); Check 'five events: the count, the first three named' (($v -match '5 Kernel-Power') -and ($v -notmatch '01:04:00')) $v

$e = Get-StandbyEvents ((Get-Date).AddMinutes(-1)); Check 'the event log reads without throwing' ($e -is [array] -or $null -eq $e -or $e.Count -ge 0) $e

if ($script:bad) { Write-Output "test_standby_guard: $($script:bad) FAILED"; exit 1 }
Write-Output 'test_standby_guard: all pass'
exit 0
