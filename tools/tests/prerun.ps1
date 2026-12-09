# The offline checks before any game run (CLAUDE.md section 1, rung 2), in one call:
#   1. python -I tools/check_settings_profile.py   (every switch in the shipping profile with the same default)
#   2. dotnet test tools/tests/CalradiaWorldEngine.Tests   (the offline unit tests; no game files at all)
#   3. dotnet test tools/tests/CalradiaWorldEngine.GameLibTests   (tests of code that needs the game's maths library; with no
#      game installed it builds with no tests in it)
#   0. python -I tools/check_control_chars.py   (no raw control characters in tools/**.py|.ps1 and src/**.cs; blocking)
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\tests\prerun.ps1 [-SkipProfile] [-Force]
#
# Exit 0 when all pass, else 1. It compiles (the tests), so like any compile it refuses to start while a Bannerlord.exe is up
# (CLAUDE.md: never compile beside a game); run it in a no-game queue slot (queue_slot.ps1) when the queue is busy. -Force
# skips that check (only when you know no measured run is going).
param([switch]$SkipProfile, [switch]$Force)
$ErrorActionPreference = 'Continue'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $Force -and (Get-Process -Name Bannerlord -ErrorAction SilentlyContinue)) {
    Write-Output 'prerun: a game is running -- not compiling beside it (use a queue_slot.ps1 slot, or -Force)'
    exit 1
}
$failed = @()
if (-not $SkipProfile) {
    # Reported, not blocking (yet): main itself had 81 problems on 2026-11-14 (32 "differs", 49 "missing from the profile").
    # Make it blocking (add to $failed) once that list is cleared.
    Write-Output '== check_settings_profile.py (reported; does not block until main is clean)'
    $lines = & python -I (Join-Path $root 'tools\check_settings_profile.py') 2>&1
    if ($LASTEXITCODE -ne 0) { Write-Output ('prerun: settings profile: ' + ($lines | Select-Object -Last 1)) } else { Write-Output 'prerun: settings profile clean' }
}
# Blocking: a raw control character in source is an escape that a shell or `python -c` edit wrote raw (bake_entities.py:250's
# backspace for \b, 3c4e134e; memory python-c-escape-trap). Seconds, no compile.
# Blocking: a test module (MiniHy, Hybrid) whose battle_settings.txt sets a feature switch tests something other than what ships
# (relay 11-30: terrain_ring=0 from the 11-05 block). Seconds, no compile.
Write-Output '== check_test_module_settings.py'
& python -I (Join-Path $root 'tools\tests\test_test_module_settings.py') | Select-Object -Last 1
if ($LASTEXITCODE -ne 0) { $failed += 'test_test_module_settings' }
& python -I (Join-Path $root 'tools\check_test_module_settings.py')
if ($LASTEXITCODE -ne 0) { $failed += 'check_test_module_settings' }
Write-Output '== check_control_chars.py'
& python -I (Join-Path $root 'tools\check_control_chars.py')
if ($LASTEXITCODE -ne 0) { $failed += 'check_control_chars' }
# Blocking: the shipping profile sets no never-set lever (tools/never_set.tsv; D079's road_ruts=1, R-132 11-30), and the lint's tests.
Write-Output '== check_test_words.py --profile'
& python -I (Join-Path $root 'tools\check_test_words.py') --profile
if ($LASTEXITCODE -ne 0) { $failed += 'check_test_words' }
& python -I -m unittest discover -s (Join-Path $root 'tools\tests') -p 'test_check_test_words.py'
if ($LASTEXITCODE -ne 0) { $failed += 'test_check_test_words' }
Write-Output '== test_scene_guard.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'test_scene_guard.ps1')
if ($LASTEXITCODE -ne 0) { $failed += 'test_scene_guard' }
Write-Output '== test_machine_guard.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'test_machine_guard.ps1')
if ($LASTEXITCODE -ne 0) { $failed += 'test_machine_guard' }
Write-Output '== test_queue_stale_locks.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'test_queue_stale_locks.ps1')
if ($LASTEXITCODE -ne 0) { $failed += 'test_queue_stale_locks' }
Write-Output '== test_mode_guard.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'test_mode_guard.ps1')
if ($LASTEXITCODE -ne 0) { $failed += 'test_mode_guard' }
$clock = [System.Diagnostics.Stopwatch]::StartNew()
foreach ($project in 'CalradiaWorldEngine.Tests', 'CalradiaWorldEngine.GameLibTests') {
    Write-Output "== dotnet test tools/tests/$project"
    & dotnet test (Join-Path $root "tools\tests\$project") -p:UseSharedCompilation=false -m:1 -nodeReuse:false --nologo
    if ($LASTEXITCODE -ne 0) { $failed += $project }
}
Write-Output ('prerun: tests took {0:F0} s' -f $clock.Elapsed.TotalSeconds)
if ($failed.Count -gt 0) { Write-Output ('prerun: FAILED: ' + ($failed -join ', ')); exit 1 }
Write-Output 'prerun: all offline checks pass'
exit 0
