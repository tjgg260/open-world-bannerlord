# Tests of tools/run_mode_guard.ps1 (no game). Exit 0 when all pass.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\run_mode_guard.ps1')
$script:bad = 0
function Check([string]$what, [bool]$ok, $got) {
    if (-not $ok) { $script:bad++; Write-Output "FAIL ${what}: got '$got'" } else { Write-Output "ok   $what" }
}

# R-158's void run, 12-02
$r = Get-ModeWordRefusal 'set:compat_aiinfluence_bridge=1 set:compat_aii_test_talk=1 set:compat_aii_freeze_probe=1 livingnew town_V1 1 play:things_aiinfluence'
Check 'a set: first word is refused' ($r -match '^-Mode starts with a set: word') $r
Check 'it names the mode word that would not run' ($r -match "'livingnew' would never run") $r
Check 'it gives the line in the right order' ($r -match [regex]::Escape('-Mode "livingnew town_V1 1 play:things_aiinfluence set:compat_aiinfluence_bridge=1 set:compat_aii_test_talk=1 set:compat_aii_freeze_probe=1"')) $r
$r = Get-ModeWordRefusal 'SET:combat_stamina=0 walk'; Check 'any case of set: is refused' ($r -match "'walk' would never run") $r
$r = Get-ModeWordRefusal '  set:a=1 walk'; Check 'leading spaces do not hide it' ($r -ne '') $r
$r = Get-ModeWordRefusal 'set:a=1 set:b=2'; Check 'only set: words: refused, no mode word' ($r -match 'no mode word') $r

$r = Get-ModeWordRefusal 'livingnew town_V1 1 set:compat_aiinfluence_bridge=1 play:things_aiinfluence'; Check 'the mode word first passes' ($r -eq '') $r
$r = Get-ModeWordRefusal 'walk'; Check 'the default passes' ($r -eq '') $r
$r = Get-ModeWordRefusal '  livingnew town_V1 1'; Check 'leading spaces pass (the game trims)' ($r -eq '') $r
$r = Get-ModeWordRefusal ''; Check 'an empty line passes (the game runs its default)' ($r -eq '') $r
$r = Get-ModeWordRefusal 'settle town_V1'; Check 'a word starting "set" without the colon passes' ($r -eq '') $r

if ($script:bad) { Write-Output "test_mode_guard: $($script:bad) FAILED"; exit 1 }
Write-Output 'test_mode_guard: all pass'
exit 0
