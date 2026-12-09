# Launches Bannerlord with only the vanilla modules + CalradiaWorldEngine in unattended autotest mode,
# answers "No" to the post-crash Safe Mode prompt, and waits for Modules/CalradiaWorldEngine/autotest_result.txt.
# -Naval also loads the War Sails DLC (NavalDLC, which needs StoryMode): for scenes built with --naval and for
# harvesting the DLC's scenes. Default: vanilla modules only.
# -RunFiles "native_patches.txt=agent_cap=4000;agent_pool=4080", "crash_probe.txt=1": files written into the module
# folder only once this run owns the game (after the wait below) and deleted when it ends, so no other session's run
# can pick them up. Separate lines of a file with ';'.
# -Project <path to CalradiaWorldEngine.csproj>: built and deployed only once this run owns the game (see below).
# -GameArgs "/maxThreadCount 12": extra engine command-line options for this run.
# -QuitWaitSeconds (default 45: a game that leaves a whole-map world takes ~30 s to exit, managed shutdown ~7 s of it)
# -SampleOnQuit: how long the game gets to quit by itself after the test, and a native thread
# sample (tools/sample_threads.ps1, into the saved logs) when it is still there after 12 s (diagnosing a slow quit).
# -ExtraModules "Lowborn": other authors' modules loaded for this run only, on the command line ('*' between several, in
# load order, placed before our module): the launcher's own list is not touched. Their dependencies must be named too
# (-Naval for StoryMode). tools/design/MOD_INTEGRATION.md has the module lists.
# -LeaveEngineConfig: this run writes nothing to the user's engine_config.txt (safely_exited and the shader-cache key are
# left alone; a Safe Mode prompt is answered No below). Refuses to start unless keep_shader_cache_on_module_change is
# already 1: a new module set would otherwise wipe the shader cache.
# -GcHighMemPercent 99: this run's game starts with the .NET runtime's high-memory threshold at that share of physical
# memory in use (COMPlus_GCHighMemPercent, set in this runner's own process just before the game starts; the runtime's
# default is 90), as tools/explore.ps1 does for a playtest launch. Default 0: the environment is left as it is, so a
# run is plain unless it asks. cwe_log.txt names what the game started with ("gc: high-memory threshold ...").
# -Scene cwe_naval_rm89d1: the world this run is for. Needed for a living-world run on a window world (one cut from the map,
# native_scene_map_<scene>.txt cx0/cy0 not 0). Refused (exit 4) when the module would open another world as the run claims
# the game; VOID (exit 5) when the run's log names another world or none. tools/run_scene_guard.ps1.
# Exit 7: the module's battle_settings.txt sets a feature switch (tools/check_test_module_settings.py); nothing queued.
# Exit 8: a set: word asks a key read only at load for what set: cannot do (tools/check_load_time_words.py); nothing queued.
param([int]$TimeoutSeconds = 900, [int]$StallSeconds = 180, [string]$Mode = "walk", [switch]$Naval, [string[]]$RunFiles = @(), [string]$Project = "", [string]$Module = "CalradiaWorldEngine", [string]$GameArgs = "", [int]$QuitWaitSeconds = 45, [switch]$SampleOnQuit, [string]$ExtraModules = "", [switch]$LeaveEngineConfig, [int]$GcHighMemPercent = 0, [string]$Scene = "", [double]$GpuFloorW = 90)

if ($LeaveEngineConfig) {
    $checkConfig = Join-Path ([Environment]::GetFolderPath('MyDocuments')) "Mount and Blade II Bannerlord\Configs\engine_config.txt"
    if (-not (Select-String -Path $checkConfig -Pattern '^keep_shader_cache_on_module_change = 1$' -Quiet)) {
        Write-Output "-LeaveEngineConfig: keep_shader_cache_on_module_change is not 1, a new module set would wipe the shader cache; not starting"
        exit 1
    }
}
$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$bin = "$game\bin\Win64_Shipping_Client"
# -Module: which copy of the module this run loads (CalradiaWorldEngine, or a second copy such as
# CalradiaWorldEngineAgents with its own DLL, log, autotest.txt and switches; see src/ModulePaths.cs).
$mod = "$game\Modules\$Module"
. "$PSScriptRoot\run_scene_guard.ps1"
. "$PSScriptRoot\run_standby_guard.ps1"   # (12-02) no claim within 15 min of Modern Standby; a run it falls inside is VOID
. "$PSScriptRoot\run_machine_guard.ps1"   # a frame ride needs the machine to itself
. "$PSScriptRoot\run_gpu_guard.ps1"       # (12-02) GPU power limit and clock in every result; a frame ride under -GpuFloorW W is INVALID
. "$PSScriptRoot\run_mode_guard.ps1"      # (12-02) the mode word must lead -Mode: a set: first word is refused (exit 9, no ticket)
$modeRefusal = Get-ModeWordRefusal $Mode
if ($modeRefusal) { Write-Output $modeRefusal; exit 9 }
$frameRide = Test-FrameRide $Mode
# R-132 11-30 (D079 reached vc12's run words through an all-on list): refuse words or run files setting a never-set lever
# (tools/never_set.tsv), before any ticket is written.
$ctwArgs = @("-I", "$PSScriptRoot\check_test_words.py", "--mode", $Mode)
foreach ($rf in $RunFiles) {   # an inline "name=text" spec (tabs, newlines) is no path: Test-Path threw on it (12-02, every shot tour)
    $isFile = ($rf -notmatch '[=\t\r\n]') -and (Test-Path -LiteralPath $rf -PathType Leaf)
    if ($isFile) { $ctwArgs += @("--file", $rf) }
}
$ctwOut = & python @ctwArgs
if ($LASTEXITCODE -ne 0) { $ctwOut | ForEach-Object { Write-Output $_ }; exit 4 }
# At the queue only a missing -Scene is refused: another lane's run may hold world_scene.txt while this one waits.
if (-not $Scene) {
    $sceneHas = Get-ModuleScene "$game\Modules" $Module $RunFiles
    $refusal = Get-SceneRefusal $Mode $Module $Scene $sceneHas (Get-WindowOrigin "$game\Modules" $Module $sceneHas)
    if ($refusal) { Write-Output $refusal; exit 4 }
}
# A test module's battle_settings.txt holds test-only keys, never a feature switch: the DLL's profile decides what is on, and a
# run changes a switch with set: words (relay 11-30: MiniHy/Hybrid kept the 11-05 block, terrain_ring=0, so valley runs did not
# test what ships). Refused before queueing (exit 7, no ticket). tools/check_test_module_settings.py, tools/test_module_keys.txt.
# (12-02, vc15 R1 refused) while another run holds the module, its battle_settings.txt is that run's own run file (stamped in
# runfiles_owner.txt, put back when it ends): not checked then, so a ticket can be queued behind a running game.
if (Test-Path "$game\Modules\$Module\autotest.txt") {
    $heldBy = Get-RunFilesOwner "$game\Modules\$Module"
    Write-Output "settings check skipped: another run holds $Module$(if ($heldBy) { " ($heldBy)" }); its battle_settings.txt is that run's"
}
else {
    $staleSettings = & python -I "$PSScriptRoot\check_test_module_settings.py" $Module --game $game 2>&1
    if ($LASTEXITCODE -eq 1) { Write-Output $staleSettings; exit 7 }
}
# A set: word on a key the DLL reads only at load (S5 12-01: the 15a pair's on arm asked set:terrain_lod_fine_scale=1, ran 50 minutes
# with it off and was VOID): refused before queueing (exit 8, no ticket) unless a battle_settings.txt run file loads that value.
# tools/check_load_time_words.py, tools/load_time_keys.txt (kept equal to SettingsLoadTime.cs by its test).
$ltwArgs = @("-I", "$PSScriptRoot\check_load_time_words.py", "--mode", $Mode)
foreach ($rf in $RunFiles) { $ltwArgs += @("--runfile", $rf) }
$ltwOut = & python @ltwArgs 2>&1
if ($LASTEXITCODE -eq 1) { $ltwOut | ForEach-Object { Write-Output $_ }; exit 8 }
# Several sessions share this module (one log, one flag file): never start while another test or game instance is
# running, or both runs are ruined (shared cwe_log.txt/autotest.txt, and the other run's native_patches.txt applies).
# Waiting runners all see the queue free at the same moment, so the claim is atomic: creating the
# CalradiaWorldEngineQueue.lock directory succeeds for one runner only. That runner re-checks, writes its
# autotest.txt (which holds the queue from then on) and drops the directory. A directory older than 2 min is
# left over from a killed runner.
$busyUntil = (Get-Date).AddMinutes(1440)
$queueLock = "$game\Modules\CalradiaWorldEngineQueue.lock"
# A queue_slot hold whose slot process is gone is stale (11-16: a PC restart left the R-92 compile slot's hold behind and
# the whole queue stood 2 h 20 min). Remove it before reading the queue as busy.
function Clear-StaleSlotHold {
    $h = Join-Path $game 'Modules\CalradiaWorldEngineSlotHold\autotest.txt'
    if (-not (Test-Path $h)) { return }
    $m = [regex]::Match([string](Get-Content $h -Raw -ErrorAction SilentlyContinue), 'queue_slot pid (\d+)')
    if ($m.Success -and -not (Get-Process -Id ([int]$m.Groups[1].Value) -ErrorAction SilentlyContinue)) { Remove-Item $h -Force -ErrorAction SilentlyContinue }
}
. "$PSScriptRoot\queue_stale_locks.ps1"   # a world build lock left by a killed build (11-25: the queue stood ~30 h)
$queueAlertLog = "$env:APPDATA\Claude\side-session-notes\local_9b0b4fe4-4c82-4b77-9f11-862587ed35b9\coordinator_to_lanes.md"
function Test-QueueBusy {
    Clear-StaleSlotHold
    $null = Clear-StaleQueueLocks $game $queueAlertLog
    (Get-Process -Name Bannerlord -ErrorAction SilentlyContinue) -or (Get-ChildItem "$game\Modules\CalradiaWorldEngine*\autotest.txt" -ErrorAction SilentlyContinue) -or
        (Test-HoldLive)   # a session (e.g. an 8-11 GB world build) or the user's play shortcut asked for the machine
}
# The play shortcut writes 'launcher pid N' into its hold and lifts it when the game closes; a PC put to sleep while the game
# quit left it behind (2026-11-05 21:44 -> the queue stood two hours). A shortcut's hold whose PowerShell is gone is stale.
# A session's hold (no pid) is its own to lift.
function Test-HoldLive {
    $h = "$game\Modules\CalradiaWorldEngine\world_test_waiting.txt"
    if (-not (Test-Path $h)) { return $false }
    $m = [regex]::Match([string](Get-Content $h -Raw -ErrorAction SilentlyContinue), 'launcher pid (\d+)')
    if (-not $m.Success) { return $true }
    $p = Get-Process -Id ([int]$m.Groups[1].Value) -ErrorAction SilentlyContinue
    return [bool]($p -and $p.ProcessName -eq 'powershell')
}
# First come, first served: each waiting runner holds a ticket (its arrival time and process id); only the oldest live
# ticket may claim the game. Tickets of runners that died are dropped. (Without this the claim was a race, and a run
# could wait three hours while later ones went first.)
# Bannerlord cannot start without Steam: after the 11-16 restart a run sat its whole 55-min timeout with no mod log. Refuse
# to queue instead (no ticket, no claim, nothing left behind).
if (-not (Get-Process -Name steam -ErrorAction SilentlyContinue)) { Write-Output "Steam is not running: not queuing (start Steam, then queue again)"; exit 3 }
$tickets = "$game\Modules\CalradiaWorldEngineQueue.tickets"
New-Item -ItemType Directory $tickets -Force | Out-Null
$ticket = Join-Path $tickets ("{0}_{1}.txt" -f (Get-Date -Format "yyyyMMddHHmmssfff"), $PID)
Set-Content $ticket $(if ($Scene) { "$Mode  [scene $Scene]" } else { $Mode })
function Test-MyTurn {
    foreach ($t in (Get-ChildItem $tickets -Filter *.txt -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $owner = [int]($t.BaseName -split '_')[1]
        if ($owner -eq $PID) { return $true }
        if (Get-Process -Id $owner -ErrorAction SilentlyContinue) { return $false }
        Remove-Item $t.FullName -Force -ErrorAction SilentlyContinue
    }
    return $true
}
# A waiting runner gives its RAM back once a minute (2026-11-09: 39 queued runners held 2.1 GB of working set while the game
# ran at 98 % memory load, and the CLR did blocking gen2s mid-ride). Pages come back on demand; commit is unchanged.
$trim = $null
try {
    Add-Type -Namespace CweQueue -Name Ws -MemberDefinition '[DllImport("psapi.dll")] public static extern bool EmptyWorkingSet(IntPtr h);' -ErrorAction Stop
    $trim = { [void][CweQueue.Ws]::EmptyWorkingSet([System.Diagnostics.Process]::GetCurrentProcess().Handle) }
} catch { }
$waits = 0
while ($true) {
    if ($trim -and ($waits++ % 6) -eq 0) { & $trim }
    if ((Get-Date) -gt $busyUntil) { Get-ChildItem $tickets -Filter ("*_{0}.txt" -f $PID) -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue; Write-Output "another test/game is still running after 24 h; not starting"; exit 1 }
    $stale = Get-Item $queueLock -ErrorAction SilentlyContinue
    if ($stale -and $stale.CreationTime -lt (Get-Date).AddMinutes(-2)) { Remove-Item $queueLock -Recurse -Force -ErrorAction SilentlyContinue }
    if (-not (Test-QueueBusy) -and (Test-MyTurn)) {
        # (12-02, vc14 run 3 VOID: the lid closed mid-run) the head of the queue waits out 15 min of steady wake; the rest wait behind it
        $standbyWait = Get-StandbyWait (Get-StandbyEvents (Get-Date).AddMinutes(-20)) (Get-Date)
        if ($standbyWait) { if ($standbyWait -ne $standbySaid) { Write-Output $standbyWait; $standbySaid = $standbyWait }; Start-Sleep -Seconds 30; continue }
        try { New-Item -ItemType Directory $queueLock -ErrorAction Stop | Out-Null } catch { Start-Sleep -Seconds (Get-Random -Minimum 3 -Maximum 12); continue }
        if (-not (Test-QueueBusy)) { break }
        Remove-Item $queueLock -Recurse -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Seconds 10
}
$runClaimedAt = Get-Date
# The scene guard again, now that this run owns the game (the last run's results are still untouched).
$sceneHas = Get-ModuleScene "$game\Modules" $Module $RunFiles
$sceneOrigin = Get-WindowOrigin "$game\Modules" $Module $sceneHas
$refusal = Get-SceneRefusal $Mode $Module $Scene $sceneHas $sceneOrigin
if (-not $refusal) { $refusal = Get-UnstreamedRefusal "$game\Modules" $Module $sceneHas }
if ($refusal) {
    Get-ChildItem $tickets -Filter ("*_{0}.txt" -f $PID) -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    Remove-Item $queueLock -Recurse -Force -ErrorAction SilentlyContinue
    Write-Output $refusal
    exit 4
}
if ($frameRide) {
    $refusal = Get-MachineRefusal
    if ($refusal) {
        Get-ChildItem $tickets -Filter ("*_{0}.txt" -f $PID) -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
        Remove-Item $queueLock -Recurse -Force -ErrorAction SilentlyContinue
        Write-Output $refusal
        exit 6
    }
}
if ($Scene) { Write-Output ("scene guard: {0}{1}" -f $Scene, $(if ($sceneOrigin) { ", a window: origin $sceneOrigin map m, spots are window-local" } else { ", a whole map" })) }
Remove-Item "$mod\autotest_result.txt", "$mod\cwe_log.txt", "$mod\cwe_crash.txt", "$mod\cwe_hang.txt", "$mod\cwe_trail_0.bin", "$mod\cwe_trail_1.bin", "$mod\autotest_void.txt" -ErrorAction SilentlyContinue
$token = [guid]::NewGuid().ToString("N")
Set-Content "$mod\autotest.txt" "$Mode  (unattended engine test - delete to disable; run $token)"
$myTicketName = (Get-ChildItem $tickets -Filter ("*_{0}.txt" -f $PID) -ErrorAction SilentlyContinue | Select-Object -First 1).Name
if (-not $myTicketName) { $myTicketName = "pid$PID" }
Get-ChildItem $tickets -Filter ("*_{0}.txt" -f $PID) -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue   # by pid: a ticket renamed for its queue place (coordinator stamps) goes too
Remove-Item $queueLock -Recurse -Force -ErrorAction SilentlyContinue
$runFileNames = @()
foreach ($spec in $RunFiles) {
    $eq = $spec.IndexOf('=')
    if ($eq -lt 1) { continue }
    $name = $spec.Substring(0, $eq)
    Set-Content "$mod\$name" ($spec.Substring($eq + 1) -split ';')
    $runFileNames += $name
}
# (12-01, vc14 run 3 VOID) the run files carry this run's stamp: only the run that owns them removes them, and a caller's own
# clean-up after its run (a home world put back) leaves the module alone while another run's stamp is there (Get-RunFilesOwner).
if ($runFileNames.Count) { Set-RunFilesOwner $mod $myTicketName $token }
# -Project: build (and so deploy) that CalradiaWorldEngine.csproj only now, while this run owns the game: sessions build
# different branches into the same module bin, and a build outside the claim can replace the DLL another run is about
# to launch. A failed build releases the game and ends the run.
if ($Project) {
    $helpersGone = (Get-Date).AddSeconds(60)   # the last game's helpers keep the DLL locked for a few seconds
    while ((Get-Process -Name Watchdog, BannerlordStarter -ErrorAction SilentlyContinue) -and (Get-Date) -lt $helpersGone) {
        Start-Sleep -Seconds 2
    }
    $build = dotnet build $Project -c Release -nologo "-p:ModuleName=$Module"
    if ($LASTEXITCODE -ne 0) {
        $build | Select-String " error " | Select-Object -First 5
        Write-Output "build of $Project failed; not starting"
        if (-not $runFileNames.Count -or (Test-RunFilesMine $mod $token)) { foreach ($name in $runFileNames) { Remove-Item "$mod\$name" -ErrorAction SilentlyContinue }; Clear-RunFilesOwner $mod $token }
        else { Write-Output "restore skipped: run files owned by $(Get-RunFilesOwner $mod)" }
        if ((Get-Content "$mod\autotest.txt" -Raw -ErrorAction SilentlyContinue).Contains($token)) { Remove-Item "$mod\autotest.txt" }
        exit 1
    }
    $dll = Get-Item "$mod\bin\Win64_Shipping_Client\CalradiaWorldEngine.dll"
    Write-Output "built $Project -> CalradiaWorldEngine.dll $($dll.LastWriteTime.ToString('HH:mm:ss'))"
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class AutoTestInput {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
}
"@

# The engine shows a blocking "Safe Mode" prompt when engine_config.txt says the last session did not exit cleanly
# (safely_exited = 0, e.g. after a test instance was closed). Mark it clean so unattended launches never stall on it.
$engineConfig = Join-Path ([Environment]::GetFolderPath('MyDocuments')) "Mount and Blade II Bannerlord\Configs\engine_config.txt"
if ((Test-Path $engineConfig) -and -not $LeaveEngineConfig) {
    (Get-Content $engineConfig) -replace '^safely_exited = 0$', 'safely_exited = 1' | Set-Content $engineConfig
}
# Sessions alternate builds with different module sets; with keep_shader_cache_on_module_change = 0 every switch makes
# the engine wipe the runtime shader cache ("Mod change detected") and the next battle load recompiles it for 10+ min.
# Keep the cache during test runs only: the user's value is saved in a sidecar and put back when the run ends. A run
# that was killed before restoring leaves the sidecar behind, and the next launch restores from it first.
$shaderKey = 'keep_shader_cache_on_module_change'
$shaderSidecar = "$mod\engine_config_shader_cache.orig"
function Set-EngineConfigValue([string]$key, [string]$value) {
    if ((Test-Path $engineConfig) -and -not $LeaveEngineConfig) {
        (Get-Content $engineConfig) -replace "^$key = .*$", "$key = $value" | Set-Content $engineConfig
    }
}
if (Test-Path $shaderSidecar) { Set-EngineConfigValue $shaderKey (Get-Content $shaderSidecar -Raw).Trim() }
if ((Test-Path $engineConfig) -and -not $LeaveEngineConfig) {
    $line = Select-String -Path $engineConfig -Pattern "^$shaderKey = (.*)$" | Select-Object -First 1
    if ($line) {
        Set-Content $shaderSidecar $line.Matches[0].Groups[1].Value
        Set-EngineConfigValue $shaderKey "1"
    }
}
# A launch straight after the previous instance closed can hang at "Loading packages" while its helper processes
# (Watchdog, BannerlordStarter) still hold game files: wait for them to go, then let things settle.
$deadline = (Get-Date).AddSeconds(60)
while ((Get-Process -Name Bannerlord, Watchdog, BannerlordStarter -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
}
Start-Sleep -Seconds 8
# Bannerlord.Harmony first: the module depends on it for its gameplay hooks (src/Gameplay/Patches).
# The library modules (UIExtenderEx, ButterLib, MCM = MBOptionScreen) must load before Native; other mods named Bannerlord.* (Diplomacy, PartyAI, ...) are ordinary mods and keep their load-order place (relay 12-06, R-163: Diplomacy loaded before Native), so they go right after Harmony
# (as tools/explore.ps1); other extras load just before the module.
$libs = @(); $rest = @()
if ($ExtraModules) { foreach ($m in $ExtraModules.Split('*')) { if (-not $m -or $m -eq 'Bannerlord.Harmony') { continue }; if ($m -match '^Bannerlord\.(ButterLib|UIExtenderEx|MBOptionScreen|BUTRLoader|BLSE\..*)$') { $libs += $m } else { $rest += $m } } }
# BetterExceptionWindow must load before ButterLib (ButterLib shows a stop dialog otherwise: run 20261207_092322), and the libraries go in BUTR's order.
$rank = @{ 'BetterExceptionWindow' = 0; 'Bannerlord.BUTRLoader' = 1; 'Bannerlord.ButterLib' = 2; 'Bannerlord.UIExtenderEx' = 3; 'Bannerlord.MBOptionScreen' = 4 }
if ($rest -contains 'BetterExceptionWindow') { $rest = @($rest | Where-Object { $_ -ne 'BetterExceptionWindow' }); $libs += 'BetterExceptionWindow' }
$libs = @($libs | Sort-Object { if ($rank.ContainsKey($_)) { $rank[$_] } else { 5 } })
$lib = if ($libs.Count) { ($libs -join '*') + '*' } else { "" }
$extra = if ($rest.Count) { ($rest -join '*') + '*' } else { "" }
$modules = if ($Naval) { "Bannerlord.Harmony*$lib" + "Native*SandBoxCore*Sandbox*StoryMode*CustomBattle*NavalDLC*$extra$Module" } else { "Bannerlord.Harmony*$lib" + "Native*SandBoxCore*Sandbox*CustomBattle*$extra$Module" }
if ($GcHighMemPercent -ge 1 -and $GcHighMemPercent -le 99) {
    $env:COMPlus_GCHighMemPercent = '{0:X}' -f $GcHighMemPercent
    Write-Output "gc high-memory threshold $GcHighMemPercent % for this game (COMPlus_GCHighMemPercent=$($env:COMPlus_GCHighMemPercent))"
}
$launchedAt = Get-Date   # the engine's crash dumps written after this are this run's
$p = Start-Process -FilePath "$bin\Bannerlord.exe" -WorkingDirectory $bin -PassThru `
    -ArgumentList "/singleplayer $GameArgs _MODULES_*$modules*_MODULES_"
Write-Output "started pid $($p.Id) $(Get-Date -Format HH:mm:ss) modules $modules"

$watchCsv = Join-Path $env:TEMP ("cwe_machine_" + $token + ".csv")
$watchStop = $watchCsv + ".stop"
$watch = $null
$root = [System.Windows.Automation.AutomationElement]::RootElement
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$safeModeAnswered = $false
# What was on screen in a hang (R-127, 2026-11-24: the ArtemsHunts double load, 20261124_215223, sat 15 minutes with no
# module log and nothing showed why): the desktop and the text of the game's own windows (a message box's words), taken
# once when no module log has appeared 240 s after the start, when the run stalls, and when it times out. Kept with the
# saved logs as hang_<when>.png / .txt (the picture holds the whole desktop: local only, never archived).
$hangShots = @()
$noLogShot = $false
function Save-HangShot([string]$when, [int]$gamePid) {
    $base = Join-Path $env:TEMP ("cwe_hang_" + $token + "_" + $when)
    try {
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing -ErrorAction Stop
        $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
        $bmp.Save("$base.png", [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bmp.Dispose()
    } catch { }
    try {
        $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $gamePid)))
        $lines = @(foreach ($w in $wins) {
            "window: " + $w.Current.Name
            $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) |
                ForEach-Object { $_.Current.Name } | Where-Object { $_ } | Select-Object -First 40 | ForEach-Object { "  " + $_ }
        })
        Set-Content "$base.txt" $(if ($lines.Count) { $lines } else { "no window of pid $gamePid" })
    } catch { }
    return $base
}
# (12-02, run_gpu_guard.ps1) the GPU's power limit and clock: once now, then every 60 s, a short nvidia-smi from this runner
$gpuSamples = New-Object System.Collections.Generic.List[object]
$gpuNext = Get-Date
while ((Get-Date) -lt $deadline) {
    if ((Get-Date) -ge $gpuNext) { $gs = Get-GpuSample; if ($gs) { $gpuSamples.Add($gs) }; $gpuNext = (Get-Date).AddSeconds(60) }
    if ((Test-Path "$mod\autotest_result.txt") -and (Select-String -Path "$mod\autotest_result.txt" -Pattern "AUTOTEST DONE" -Quiet)) { Write-Output "DONE"; break }
    if (-not (Get-Process -Id $p.Id -ErrorAction SilentlyContinue)) {
        # The game can restart itself early in a load (2026-11-06: after the user's own session, each launch's first
        # process shut down ~5 s in, 'Non-Zero Device Reference Count', and a second one ran the test with no runner).
        # Follow the new process for this module, once it is up, instead of calling the run over.
        $next = $null
        for ($w = 0; $w -lt 20 -and -not $next; $w++) {
            Start-Sleep 1
            $next = Get-CimInstance Win32_Process -Filter "Name='Bannerlord.exe'" -ErrorAction SilentlyContinue |
                Where-Object { $_.ProcessId -ne $p.Id -and $_.CommandLine -match ('\*' + [regex]::Escape($Module) + '\*_MODULES_') } | Select-Object -First 1
        }
        if ($next) {
            $p = Get-Process -Id $next.ProcessId -ErrorAction SilentlyContinue
            if ($p) { Write-Output "the game restarted itself: following pid $($p.Id) $(Get-Date -Format HH:mm:ss)"; continue }
        }
        Write-Output "GAME EXITED"; break
    }
    # A crash whose dialog the watchdog never logs ("The application faced a problem", seen 2026-10-14 with nothing in
    # watchdog_log or rgl_log_errors) leaves the game up behind its dialog forever: once the module's own log has been
    # written, three minutes without a line means the game is gone or frozen. Close it; never answer the dialog.
    $logFile = Get-Item "$mod\cwe_log.txt" -ErrorAction SilentlyContinue
    # (12-01, vc14 run 3: 58 min on hw4 before the end-of-run guard voided it) the wrong world closes the run as soon as it is opened.
    if ($Scene -and $logFile -and -not $sceneEarlyChecked) {
        $early = Get-SceneEarlyVoid $Scene "$mod\cwe_log.txt"
        if ($early) {
            Write-Output "$early $(Get-Date -Format HH:mm:ss)"
            Add-Content "$mod\autotest_void.txt" $early
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            Stop-Process -Name Watchdog -Force -ErrorAction SilentlyContinue
            break
        }
        if (Select-String -Path "$mod\cwe_log.txt" -Pattern "living world: opened" -Quiet) { $sceneEarlyChecked = $true }
    }
    if (-not $logFile -and -not $noLogShot -and ((Get-Date) - $launchedAt).TotalSeconds -gt 240) {
        $noLogShot = $true
        $hangShots += Save-HangShot "nolog" $p.Id
        Write-Output "NO MODULE LOG 240 s after the start $(Get-Date -Format HH:mm:ss): the desktop and the game's window text kept (hang_nolog.*)"
    }
    if ($frameRide -and -not $watch -and $logFile -and (Select-String -Path "$mod\cwe_log.txt" -Pattern "living world: opened" -Quiet)) {
        $watch = Start-Process powershell -WindowStyle Hidden -PassThru -ArgumentList @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", ("`"" + $PSScriptRoot + "\machine_watch.ps1`""),
            "-Out", ("`"" + $watchCsv + "`""), "-StopFile", ("`"" + $watchStop + "`""), "-RunnerPid", $PID)
    }
    if ($logFile -and ((Get-Date) - $logFile.LastWriteTime).TotalSeconds -gt $StallSeconds) {
        Write-Output "STALLED $(Get-Date -Format HH:mm:ss): no log line for $StallSeconds s (crash dialog or freeze); sampling its threads, then closing the game"
        $hangShots += Save-HangShot "stalled" $p.Id
        # (Where it froze: kept with the saved logs as stall_threads.txt.)
        $stallSample = & powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\sample_threads.ps1" -ProcessId $p.Id -Samples 3 2>&1 | Out-String
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        Stop-Process -Name Watchdog -Force -ErrorAction SilentlyContinue
        break
    }
    # A crash: the watchdog holds the game behind its "send a crash report?" dialog. Never answer it (never send a
    # report): note the crash and close the game ourselves, so nobody has to click anything.
    # An engine error box ("ERROR" window with an OK button, e.g. a failed GPU resource) blocks the game too.
    $err = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "ERROR")))))
    if ($err) {
        $msg = ($err.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) |
            ForEach-Object { $_.Current.Name } | Where-Object { $_ -and $_ -ne "OK" }) -join " "
        Write-Output "ENGINE ERROR $(Get-Date -Format HH:mm:ss): $msg"
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        Stop-Process -Name Watchdog -Force -ErrorAction SilentlyContinue
        break
    }
    $wd = "C:\ProgramData\Mount and Blade II Bannerlord\logs\watchdog_log_$($p.Id).txt"
    if ((Test-Path $wd) -and (Select-String -Path $wd -Pattern "Crash occurred" -Quiet)) {
        Write-Output "CRASHED $(Get-Date -Format HH:mm:ss)"
        # (Where it died: the watchdog still holds the process at the crash, so every thread's frames can be read before it
        # is closed -- kept with the saved logs as crash_threads.txt. A death the crash probe cannot see (a fast-fail, a stack
        # overflow) shows here: HOTFIX_0_1_1 row 36, 2026-11-15.)
        $crashSample = & powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\sample_threads.ps1" -ProcessId $p.Id -Crash -Frames 40 -StackBytes 0x6000 2>&1 | Out-String
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        Stop-Process -Name Watchdog -Force -ErrorAction SilentlyContinue
        break
    }
    # After another session ran a different module set, the engine shows an informational "Mod change detected"
    # box (it clears the shader cache) with a single OK button that blocks the launch until clicked.
    $modBox = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "Mod change detected")))))
    if ($modBox) {
        # A mouse click on its OK pane does not register; Enter on the activated box does.
        $shell = New-Object -ComObject WScript.Shell
        if ($shell.AppActivate($p.Id)) {
            Start-Sleep -Milliseconds 400
            $shell.SendKeys("{ENTER}")
            Write-Output "answered Mod change detected: OK"
        }
    }
    if (-not $safeModeAnswered) {
        $w = $root.FindFirst([System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "Safe Mode")))
        if ($w) {
            $no = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "No")))
            [void][AutoTestInput]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle)
            Start-Sleep -Milliseconds 300
            $r = $no.Current.BoundingRectangle
            [void][AutoTestInput]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
            [AutoTestInput]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [AutoTestInput]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
            # The screen click can miss (12-07: runs 20261207_092322-era Safe Mode prompts sat 45 min); a click posted to the
            # No pane's own window always lands (the dialog's buttons are plain panes, no Invoke pattern).
            $nh = [IntPtr]$no.Current.NativeWindowHandle
            if ($nh -ne [IntPtr]::Zero) {
                [void][AutoTestInput]::PostMessage($nh, 0x0201, [IntPtr]1, [IntPtr]0x000A000A)
                [void][AutoTestInput]::PostMessage($nh, 0x0202, [IntPtr]0, [IntPtr]0x000A000A)
            }
            $safeModeAnswered = $true
            Write-Output "answered Safe Mode: No"
        }
    }
    Start-Sleep -Seconds 3
}
if ((Get-Date) -ge $deadline -and (Get-Process -Id $p.Id -ErrorAction SilentlyContinue)) {
    $hangShots += Save-HangShot "timeout" $p.Id
    Write-Output "TIMED OUT $(Get-Date -Format HH:mm:ss) after $TimeoutSeconds s: the desktop and the game's window text kept (hang_timeout.*)"
}
$gpuLine = Get-GpuSummary $gpuSamples
if (Test-Path "$mod\autotest_result.txt") { Add-Content "$mod\autotest_result.txt" $gpuLine }
Write-Output $gpuLine
if ($frameRide) {   # the frame verdict only: the run is not VOID, so not into autotest_void.txt
    $gpuInvalid = Get-GpuFrameVerdict $gpuSamples $GpuFloorW
    if ($gpuInvalid) { if (Test-Path "$mod\autotest_result.txt") { Add-Content "$mod\autotest_result.txt" $gpuInvalid }; Write-Output $gpuInvalid }
}
$machineVoid = ""
if ($watch) {
    Set-Content $watchStop "stop"
    $watch.WaitForExit(15000) | Out-Null
    if (-not $watch.HasExited) { Stop-Process -Id $watch.Id -Force -ErrorAction SilentlyContinue }
    $samples = @(Import-Csv $watchCsv -ErrorAction SilentlyContinue | Where-Object { [double]$_.T -ge 60 } |   # (the first minute is the load)
        ForEach-Object { [pscustomobject]@{ T = [double]$_.T; Work = [double]$_.Work; Free = [double]$_.Free } })
    $machineVoid = Get-MachineVerdict $samples
    if ($machineVoid) {
        Add-Content "$mod\autotest_result.txt" $machineVoid
        Add-Content "$mod\autotest_void.txt" $machineVoid
        Write-Output $machineVoid
    }
    Remove-Item $watchStop -Force -ErrorAction SilentlyContinue
}
# "set:" words that named a key read only while the module loaded (SettingsLoadTime): the game wrote "VOID: ..." lines to
# autotest_void.txt; they go into the result too, so an off arm that never turned off cannot pass unnoticed.
$voids = Get-Content "$mod\autotest_void.txt" -ErrorAction SilentlyContinue
if ($voids) {
    if (Test-Path "$mod\autotest_result.txt") { Add-Content "$mod\autotest_result.txt" $voids }
    $voids | ForEach-Object { Write-Output $_ }
}
$sceneVoid = Get-SceneVoid $Scene "$mod\cwe_log.txt"
if ($sceneVoid) {
    Add-Content "$mod\autotest_result.txt" $sceneVoid
    Add-Content "$mod\autotest_void.txt" $sceneVoid
    Write-Output $sceneVoid
}
$standbyVoid = Get-StandbyVoid (Get-StandbyEvents $runClaimedAt) $runClaimedAt (Get-Date)
if ($standbyVoid) {
    Add-Content "$mod\autotest_result.txt" $standbyVoid
    Add-Content "$mod\autotest_void.txt" $standbyVoid
    Write-Output $standbyVoid
}
Write-Output "--- result"; Get-Content "$mod\autotest_result.txt" -ErrorAction SilentlyContinue
Write-Output "--- log"; Get-Content "$mod\cwe_log.txt" -Tail 40 -ErrorAction SilentlyContinue
$quitStart = Get-Date
$quitSample = $null
while ((Get-Process -Id $p.Id -ErrorAction SilentlyContinue) -and ((Get-Date) - $quitStart).TotalSeconds -lt $QuitWaitSeconds) {
    if ($SampleOnQuit -and -not $quitSample -and ((Get-Date) - $quitStart).TotalSeconds -gt 12) {
        $quitSample = & powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\sample_threads.ps1" -ProcessId $p.Id -Samples 3 2>&1 | Out-String
    }
    Start-Sleep -Seconds 1
}
if (-not (Get-Process -Id $p.Id -ErrorAction SilentlyContinue)) { Write-Output "--- game quit by itself after $([int]((Get-Date) - $quitStart).TotalSeconds) s" }
if (Get-Process -Id $p.Id -ErrorAction SilentlyContinue) {
    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
    Stop-Process -Name Watchdog -Force -ErrorAction SilentlyContinue
    Write-Output "--- game did not quit by itself; closed it"
}
if ((Test-Path $shaderSidecar) -and -not $LeaveEngineConfig) {
    Set-EngineConfigValue $shaderKey (Get-Content $shaderSidecar -Raw).Trim()
    Remove-Item $shaderSidecar -ErrorAction SilentlyContinue
}
if (-not $runFileNames.Count -or (Test-RunFilesMine $mod $token)) { foreach ($name in $runFileNames) { Remove-Item "$mod\$name" -ErrorAction SilentlyContinue }; Clear-RunFilesOwner $mod $token }
else { Write-Output "restore skipped: run files owned by $(Get-RunFilesOwner $mod)" }
# The module's log files are shared and the next run clears them: keep a copy of this run's before releasing the game.
$modeTag = $Mode -replace '[^\w]+', '_'
if ($modeTag.Length -gt 90) { $modeTag = $modeTag.Substring(0, 90) + "_etc" }   # long play: lists overflowed MAX_PATH and lost the saved logs
$saved = Join-Path $env:TEMP ("cwe_runs\" + (Get-Date -Format "yyyyMMdd_HHmmss") + "_" + $modeTag)
New-Item -ItemType Directory -Force $saved | Out-Null
# An engine fatal (a GPU error, say) exits without our crash file: the engine's own error log says so.
$rglErrors = "C:\ProgramData\Mount and Blade II Bannerlord\logs\rgl_log_errors_$($p.Id).txt"
$fatal = Select-String -Path $rglErrors -Pattern '^ERROR:' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($fatal) { Write-Output "CRASHED engine fatal: $($fatal.Line)" }
# (cwe_trail_*.bin: the crash trail, only there with crash_trail=1, 24 MB each; read with tools/trail_read.py <run folder>.)
foreach ($f in "cwe_log.txt", "cwe_crash.txt", "cwe_hang.txt", "autotest_result.txt", "autotest_void.txt", "cwe_trail_0.bin", "cwe_trail_1.bin") { Copy-Item "$mod\$f" $saved -ErrorAction SilentlyContinue }
Copy-Item $rglErrors $saved -ErrorAction SilentlyContinue
if ($watch) { Copy-Item $watchCsv (Join-Path $saved "machine_watch.csv") -ErrorAction SilentlyContinue; Remove-Item $watchCsv -Force -ErrorAction SilentlyContinue }
# After a crash, keep the engine's own log and its dump: the NEXT game's start clears ProgramData\...\crashes, so a crash
# found later had lost its dump (npc-audit 2026-11-13, run 20261113_025704). A dump is ~0.7 GB: kept only with 20 GB free.
if ($fatal -or (Test-Path "$mod\cwe_crash.txt")) {
    Copy-Item "C:\ProgramData\Mount and Blade II Bannerlord\logs\rgl_log_$($p.Id).txt" $saved -ErrorAction SilentlyContinue
    $dumpDone = (Get-Date).AddSeconds(90)   # the watchdog writes the dump; wait for it to finish (it exits) before copying
    while ((Get-Process -Name Watchdog -ErrorAction SilentlyContinue) -and (Get-Date) -lt $dumpDone) { Start-Sleep -Seconds 2 }
    $dumps = @(Get-ChildItem "C:\ProgramData\Mount and Blade II Bannerlord\crashes" -Directory -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -gt $launchedAt })
    $freeGb = (Get-PSDrive C).Free / 1GB
    foreach ($d in $dumps) {
        if ($freeGb -lt 20) { Write-Output ("crash dump {0} NOT kept: C: has {1:N1} GB free" -f $d.Name, $freeGb); continue }
        Copy-Item $d.FullName (Join-Path $saved ("crash_" + $d.Name)) -Recurse -ErrorAction SilentlyContinue
        Write-Output "crash dump kept: $(Join-Path $saved ("crash_" + $d.Name))"
    }
}
if ($quitSample) { Set-Content (Join-Path $saved "quit_threads.txt") $quitSample }
if ($stallSample) { Set-Content (Join-Path $saved "stall_threads.txt") $stallSample }
if ($crashSample) { Set-Content (Join-Path $saved "crash_threads.txt") $crashSample }
foreach ($h in $hangShots) {
    foreach ($ext in '.png', '.txt') {
        if (Test-Path "$h$ext") { Move-Item "$h$ext" (Join-Path $saved ("hang_" + ($h -replace '^.*_', '') + $ext)) -Force -ErrorAction SilentlyContinue }
    }
}
Write-Output "saved logs: $saved"
# The temp copy is not durable (runs of 14-15 Nov were gone on 11-22): the text goes to %USERPROFILE%\cwe_run_archive, gzipped.
try { & "$PSScriptRoot\archive_run.ps1" -Run $saved } catch { Write-Output "archive: failed ($($_.Exception.Message)); the run is only in $saved" }
# Only remove the flag if it is still ours: a later run may have written its own.
if ((Test-Path "$mod\autotest.txt") -and (Get-Content "$mod\autotest.txt" -Raw).Contains($token)) {
    Remove-Item "$mod\autotest.txt" -ErrorAction SilentlyContinue
}
if ($sceneVoid -or $machineVoid) { exit 5 }
