# Free-play launcher (vanilla modules + CalradiaWorldEngine only; your launcher's mod list is untouched).
#   .\explore.ps1                               native 17 km Calradia scene with streamed settlements (default)
#   .\explore.ps1 -Scene cwe_world [-X 5000 -Y 8000]   another native scene (cwe_world: settlements baked in), optional start
#   .\explore.ps1 -Streamed [-X 4076 -Y 4500]   the older runtime-streamed world, optional start point (world metres)
#   .\explore.ps1 -Living save001 [-TimeScale 0.1]   the living world: the campaign save runs underneath
#   (time: battle_settings pacing=1, the default, runs the campaign at walking pace -- a day in ~47 min; waits and
#   camp rest (T) fast-forward. -TimeScale only applies with pacing=0)
#   .\explore.ps1 -New [-Start town_EN1] -Naval   the living world on a NEW campaign: the intro and native character creation
#                                               are yours, then the world opens at your culture's starting point (or -Start's gate)
#   add -Naval to also load the War Sails DLC (NavalDLC + StoryMode): needed for scenes built with --naval
#   add -QuickStart (with -New) to skip the intro and character creation: the default character, straight into the world
#   (tools/finish_creation.ps1 does the same from wherever creation is, mid-way, keeping the choices made so far)
#   add -FastHorse (with -New or -Living) for a really fast horse: your mount at 4x its speed (-HorseSpeed 1-4 to choose;
#   battle_settings.txt player_horse_speed does the same for every launch); a hero without a horse gets the fastest one
#   -GcHighMemPercent N (default 99; 0 = leave the runtime as it is): the share of the machine's memory in use above which
#   the game's .NET runtime turns to blocking full collections (its own default is 90); see the note at the launch below
#   -ExtraModules "CalradiaWorldEngineAnimals" (several with '*' between): other installed modules loaded before -Module, as
#   run_autotest.ps1 -ExtraModules does, so a play launch loads what the tests proved (the wildlife and livestock need Animals)
param([string]$Scene = "cwe_native_17km", [switch]$Streamed, [float]$X = -1, [float]$Y = -1, [string]$Living = "", [float]$TimeScale = 0.1, [switch]$Naval, [switch]$New, [string]$Start = "native", [string]$Module = "CalradiaWorldEngine", [switch]$FastHorse, [float]$HorseSpeed = 4, [switch]$QuickStart, [int]$GcHighMemPercent = 99, [string]$ExtraModules = "")

$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$bin = "$game\bin\Win64_Shipping_Client"
$mod = "$game\Modules\$Module"   # -Module: another installed copy of the module (src/ModulePaths.cs)
if ($New) {
    # A new sandbox campaign: native character creation (culture, face, background), then the open world over it at the
    # culture's starting point ("native"), or at -Start's gate. Nothing is saved.
    $launch = "playnew $Start $TimeScale"
    if ($QuickStart) { $launch = "$launch quick"; Write-Host "Quick start: the intro and character creation are skipped (the default character)." }
} elseif ($Living) {
    # The living world: a campaign save loaded underneath (read only), its parties walking the open world near you.
    $launch = "livingplay $Living $TimeScale"
} elseif ($Streamed) {
    $launch = if ($X -ge 0 -and $Y -ge 0) { "explore $X $Y" } else { "explore" }
} else {
    $launch = if ($X -ge 0 -and $Y -ge 0) { "explorenative $Scene $X $Y" } else { "explorenative $Scene" }
}
if ($FastHorse -and ($New -or $Living)) {
    # The player's mount at N times its native speed and acceleration (Gameplay/World/FastHorse; at most 4x, ~3x seamless).
    $speed = [math]::Max(1, [math]::Min(4, $HorseSpeed))
    $launch = "$launch horse=$speed"
    Write-Host "Fast horse: your mount runs at ${speed}x its speed (settlements stream in seamlessly up to ~3x; 4x is the cap)."
} elseif ($FastHorse) {
    Write-Host "-FastHorse needs -New or -Living (the campaign's open world); ignored."
}
Set-Content "$mod\autotest.txt" "$launch  (free-play launch; the mod deletes this file once the world starts)"
# The engine shows a blocking "Safe Mode" prompt when engine_config.txt says the last session did not exit cleanly
# (safely_exited = 0, e.g. after a test instance was closed). Mark it clean so the launch never stalls on it.
$engineConfig = Join-Path ([Environment]::GetFolderPath('MyDocuments')) "Mount and Blade II Bannerlord\Configs\engine_config.txt"
if (Test-Path $engineConfig) {
    (Get-Content $engineConfig) -replace '^safely_exited = 0$', 'safely_exited = 1' | Set-Content $engineConfig
}
# Bannerlord.Harmony first: the module depends on it for its gameplay hooks.
# The library modules (UIExtenderEx, ButterLib, MCM = MBOptionScreen) must load before Native; other mods named Bannerlord.* (Diplomacy, PartyAI, ...) are ordinary mods and keep their load-order place (relay 12-06, R-163: Diplomacy loaded before Native), so they go right after Harmony.
$libs = @(); $rest = @()
if ($ExtraModules) { foreach ($m in $ExtraModules.Split('*')) { if (-not $m) { continue }; if ($m -match '^Bannerlord\.(ButterLib|UIExtenderEx|MBOptionScreen|BUTRLoader|BLSE\..*)$') { $libs += $m } else { $rest += $m } } }
# BetterExceptionWindow must load before ButterLib (ButterLib shows a stop dialog otherwise: run 20261207_092322), and the libraries go in BUTR's order.
$rank = @{ 'BetterExceptionWindow' = 0; 'Bannerlord.BUTRLoader' = 1; 'Bannerlord.ButterLib' = 2; 'Bannerlord.UIExtenderEx' = 3; 'Bannerlord.MBOptionScreen' = 4 }
if ($rest -contains 'BetterExceptionWindow') { $rest = @($rest | Where-Object { $_ -ne 'BetterExceptionWindow' }); $libs += 'BetterExceptionWindow' }
$libs = @($libs | Sort-Object { if ($rank.ContainsKey($_)) { $rank[$_] } else { 5 } })
$lib = if ($libs.Count) { ($libs -join '*') + '*' } else { "" }
$extra = if ($rest.Count) { ($rest -join '*') + '*' } else { "" }   # (the runner's order: extras just before the module)
$modules = if ($Naval) { "Bannerlord.Harmony*$lib" + "Native*SandBoxCore*Sandbox*StoryMode*CustomBattle*NavalDLC*$extra$Module" } else { "Bannerlord.Harmony*$lib" + "Native*SandBoxCore*Sandbox*CustomBattle*$extra$Module" }
# With more than 90 % of the machine's memory in use the game's .NET runtime prefers blocking full collections to
# background ones: two or three frames of 300-450 ms in a ride, and a full-world game alone holds ~22 GB. The runtime
# reads COMPlus_GCHighMemPercent (a hex number) once at start-up; at 99 % those frames were gone in both rides of the
# 2026-11-10 pair (tools/design/REGION_SARGOT.md). The variable is set in this launcher's own process only, which the
# game inherits: nothing on the machine changes. cwe_log.txt names what the game started with ("gc: high-memory
# threshold ...").
if ($GcHighMemPercent -ge 1 -and $GcHighMemPercent -le 99) { $env:COMPlus_GCHighMemPercent = '{0:X}' -f $GcHighMemPercent }
Start-Process -FilePath "$bin\Bannerlord.exe" -WorkingDirectory $bin `
    -ArgumentList "/singleplayer _MODULES_*$modules*_MODULES_"
Write-Output "Launched: $launch. The game opens a custom battle; after ~10 s the enemy is removed and the world is yours."
Write-Output "Walk up to a town or castle: townsfolk stroll its streets. Press F10 near one to declare a siege (guards shut the gates, townsfolk run indoors); F10 again lifts it."
