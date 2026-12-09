# Runs "agenttest <scene> <count>" in the CalradiaWorldEngineAgents copy of the module, with native_patches.txt "agent_cap=<cap>" present only for this run, so other
# autotests sharing the module never see the native patch (run_autotest.ps1 writes it only once this run owns the
# game, and removes it at the end). Waits until no other test or game instance is running, then hands over to
# run_autotest.ps1, which builds this checkout's module once the run owns the game and saves the run's logs to
# %TEMP%\cwe_runs\<time>_<mode>.
# Example: powershell -ExecutionPolicy Bypass -File tools\run_agenttest.ps1 -Count 4000 -Cap 4000
# -Probe turns on CrashProbe (native faults + first-chance managed exceptions -> cwe_crash.txt) for this run only.
# -NoScratch leaves the per-frame matrix allocator unpatched (A/B tests of the "scratch" sites).
# -Scene <name> runs the agent test in that scene, e.g. an open-world scene; add -Naval for scenes built with --naval.
# -Extra "at:x,y" places the battle there (open worlds: on land, on the navmesh).
# -Pool N forces the Mission layout for N pool slots (-Cap 0 -Pool 2040 tests the re-layout at vanilla capacity).
param([int]$Count = 4000, [int]$Cap = 4000, [int]$Pool = 0, [switch]$Probe, [switch]$NoScratch, [switch]$Naval, [string]$Scene = "battle_terrain_001", [int]$TimeoutSeconds = 600, [int]$WaitMinutes = 60, [string]$Extra = "")

$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
# Agent tests run in their own copy of the module (own DLL, patch files, logs, results); world data and scenes come
# from the main CalradiaWorldEngine module. Still one game at a time across both copies.
$module = "CalradiaWorldEngineAgents"
$mod = "$game\Modules\$module"
$worldMod = "$game\Modules\CalradiaWorldEngine"
$waitUntil = (Get-Date).AddMinutes($WaitMinutes)
# world_test_waiting.txt: the world-test session has a run queued; let it go first (it deletes the file when done).
while ((Get-Process -Name Bannerlord, Watchdog, BannerlordStarter -ErrorAction SilentlyContinue) -or
       (Get-ChildItem "$game\Modules\CalradiaWorldEngine*\autotest.txt" -ErrorAction SilentlyContinue) -or
       (Test-Path "$worldMod\world_test_waiting.txt")) {
    if ((Get-Date) -gt $waitUntil) { Write-Output "game still busy after $WaitMinutes min; not starting"; exit 1 }
    Start-Sleep -Seconds 10
}
$patches = @()
if ($Cap -gt 0) { $patches += "agent_cap=$Cap" }
if ($Pool -gt 0) { $patches += "agent_pool=$Pool" }
if ($NoScratch) { $patches += "agent_scratch=0" }
$runFiles = @()
if ($patches) { $runFiles += "native_patches.txt=" + ($patches -join ';') }
if ($Probe) { $runFiles += "crash_probe.txt=agenttest" }
# run_autotest builds and deploys this checkout's module only once the run owns the game (shared module bin).
$launch = @{ TimeoutSeconds = $TimeoutSeconds; Mode = "agenttest $Scene $Count $Extra".Trim(); RunFiles = $runFiles; Module = $module
            Project = (Resolve-Path "$PSScriptRoot\..\CalradiaWorldEngine\CalradiaWorldEngine.csproj").Path }
if ($Naval) { $launch.Naval = $true }   # War Sails modules (run_autotest.ps1 -Naval, naval branch) for --naval world scenes
$out = & "$PSScriptRoot\run_autotest.ps1" @launch
$out
$saved = ($out | Select-String "^saved logs: (.*)$" | Select-Object -Last 1).Matches.Groups[1].Value
if ($saved) {
    Write-Output "--- native / hang lines"
    Select-String -Path "$saved\cwe_log.txt" -Pattern "native:|HANG|hang sampler" -ErrorAction SilentlyContinue | ForEach-Object { $_.Line }
    if (Test-Path "$saved\cwe_crash.txt") { Write-Output "--- crash probe"; Get-Content "$saved\cwe_crash.txt" -TotalCount 80 }
}
