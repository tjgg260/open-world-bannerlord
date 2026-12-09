# The pair harness: native's own scene and our open world at the same spot, camera and hour, side by side.
#   .\tools\pairs\run_pairs.ps1                                   the default set: every Epicrotea spot at 09:00 and 15:00
#   .\tools\pairs\run_pairs.ps1 -Requests "town_EN1:market:15;town_EN1:gate:15;town_EN1:market:19"
#   .\tools\pairs\run_pairs.ps1 -Hours 15,19                      every spot of pairs.tsv at each hour
#   .\tools\pairs\run_pairs.ps1 -SkipNative / -SkipWorld          one half only (the other's shots must already exist)
#   .\tools\pairs\run_pairs.ps1 -NoBuild                          launch the DLL already in the module copy
#   .\tools\pairs\run_pairs.ps1 -Set rock_pilot=0,terrain_ring=0  battle_settings values for both halves (set:key=value)
# A request is <settlement id>:<spot>:<hour>; an id "<settlement>@<tag>" is a second frame and spot set started at that
# settlement (another native scene: a battle terrain with -BattleNative, or the town itself when the plain id holds an
# identity frame). Spots may give scene_z as "g+1.7": that far above the ground under the eye, read in game (spots: tools/pairs/pairs.tsv, frames: tools/pairs/frames.tsv from
# tools/pairs/settlement_frames.py). Two game launches through tools/run_autotest.ps1, one after the other, each first
# measuring frame times at the town's gate and market (Gameplay/Tests/NativeCeiling) and then taking every shot:
#   native half  "livingnew <id> 1 <hour> nativetown pair:<all requests> pairdwell:N" -- native's own town centre,
#                entered as native's menu does (townsfolk and all); the hour per shot through Scene.TimeOfDay
#   world half   "livingnew <id> 1 <hour> worldtown pair:<all requests> pairdwell:N"  -- the open world; the hour per
#                shot forced through the world clock
#   -BattleNative: the old native half, a custom battle on the scene ("pair <requests of one hour>", one launch per hour).
# The shots hide the player, the mount and the UI and hold a free camera (MissionScreen.CustomCamera) at the eye.
# both with -Naval and -Module CalradiaWorldEnginePairs: a module copy of its own (its own DLL, log, autotest.txt),
# made here if missing with SceneObj junctioned to CalradiaWorldEngine\SceneObj and world_data.txt naming
# CalradiaWorldEngine (the deployed world and its data files are read from there; screenshots land in its screens
# folder). battle_settings.txt is copied from the live module before each run so the pair shows the deployed switches.
# The first launch builds the DLL from -Project into the copy (inside run_autotest's claim of the game, never into the
# live module). Then compose_pairs.py (python -I, Pillow) joins each pair into pair_<id>_<spot>_<hour>.png in -OutDir.
# Documented in src/AutoTestPair.cs: the native hour is the custom battle's own atmosphere (TOD_06/12/04/03/01_00_SemiCloudy
# at 6/12/15/18/22, the nearest for other hours) with Scene.TimeOfDay set to the hour; the world hour is the world
# clock's forced hour under the atmosphere director.
param(
    [string]$Requests = "",
    [float[]]$Hours = @(9, 15),
    [string[]]$Settlements = @("town_EN1"),
    [string]$Module = "CalradiaWorldEnginePairs",
    [string]$Levels = "",                 # the native half's scene levels; default "civilian level_3" (src/AutoTestPair.cs); "-" = the custom battle's default
    [int]$Dwell = 10,                   # seconds at each spot before the shot (streaming and flora)
    [int]$TimeoutSeconds = 1500,
    [string]$OutDir = "",
    [switch]$SkipNative,
    [switch]$SkipWorld,
    [switch]$BattleNative,
    [switch]$NoBuild,
    [string[]]$Set = @(),               # battle_settings values for both halves, "key=value" each (AutoTest's set:key=value words)
    [string[]]$Words = @()              # more autotest words for both halves, e.g. "pairwall:-" (the town half at the campaign's own wall level)
)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$live = "$game\Modules\CalradiaWorldEngine"
$mod = "$game\Modules\$Module"
$pairsTsv = Join-Path $PSScriptRoot "pairs.tsv"
$framesTsv = Join-Path $PSScriptRoot "frames.tsv"
if (-not (Test-Path $framesTsv)) { throw "no ${framesTsv}: run python -I tools/pairs/settlement_frames.py --world cwe_naval_full first" }

# The request list: given, or every spot of the settlements at each hour.
if (-not $Requests) {
    $spots = Get-Content $pairsTsv | Where-Object { $_ -and -not $_.StartsWith("#") } | ForEach-Object { $f = $_ -split "`t"; [pscustomobject]@{ Id = $f[0]; Spot = $f[1] } }
    $list = @()
    foreach ($h in $Hours) { foreach ($s in $spots) { if ($Settlements -contains $s.Id) { $list += ("{0}:{1}:{2}" -f $s.Id, $s.Spot, $h) } } }
    $Requests = $list -join ";"
}
$reqs = @($Requests -split ";" | Where-Object { $_ })
if (-not $reqs) { throw "no requests" }
$ids = @($reqs | ForEach-Object { (($_ -split ":")[0] -split "@")[0] } | Select-Object -Unique)   # (an array even for one id: $ids[0] of a lone string was its first letter, run 20261024_160333)
if ($ids.Count -gt 1) { Write-Output "note: the world half starts at $($ids[0]); spots at other settlements are reached by teleport (streaming there takes longer)" }

# The module copy: a junctioned SceneObj (never a real copy: memory test-pipeline-pitfalls), world_data.txt -> the live module.
if (-not (Test-Path $mod)) { New-Item -ItemType Directory $mod | Out-Null; Write-Output "made module copy $mod" }
$sceneObj = "$mod\SceneObj"
if (-not (Test-Path $sceneObj)) {
    New-Item -ItemType Junction -Path $sceneObj -Target "$live\SceneObj" | Out-Null
    Write-Output "junctioned $sceneObj -> $live\SceneObj"
} elseif ((Get-Item $sceneObj -Force).LinkType -ne "Junction") {
    throw "$sceneObj is a real folder, not a junction to the live module's SceneObj (it would load an old world): fix it first"
}
Set-Content "$mod\world_data.txt" "CalradiaWorldEngine"
Copy-Item "$live\battle_settings.txt" "$mod\battle_settings.txt" -Force
Copy-Item $pairsTsv "$mod\pairs.tsv" -Force
Copy-Item $framesTsv "$mod\pair_frames.tsv" -Force
$screens = "$live\screens"   # WorldData.Root\screens with world_data.txt pointing at the live module
if (-not $OutDir) { $OutDir = $screens }
New-Item -ItemType Directory -Force $OutDir | Out-Null
foreach ($r in $reqs) {
    $stem = "pair_" + ($r -replace ":", "_")
    if (-not $SkipNative) { Remove-Item "$screens\${stem}_native.png", "$screens\${stem}_native.txt", "$screens\${stem}_native.sun" -ErrorAction SilentlyContinue }
    if (-not $SkipWorld) { Remove-Item "$screens\${stem}_world.png", "$screens\${stem}_world.txt" -ErrorAction SilentlyContinue }
}

$runner = Join-Path $repo "tools\run_autotest.ps1"
$project = Join-Path $repo "CalradiaWorldEngine\CalradiaWorldEngine.csproj"
$extra = "pairdwell:$Dwell"
if ($Levels) { $extra += " pairlevels:" + ($Levels -replace " ", "_") }
foreach ($kv in $Set) { if ($kv -match '^\w+=\S+$') { $extra += " set:$kv" } else { throw "-Set takes key=value, not '$kv'" } }
foreach ($w in $Words) { if ($w -match '^\S+$') { $extra += " $w" } else { throw "-Words takes single words, not '$w'" } }
$built = $NoBuild
function Invoke-Half([string]$mode) {
    $args = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $runner, "-Mode", $mode, "-Naval", "-Module", $Module, "-TimeoutSeconds", $TimeoutSeconds)
    if (-not $script:built) { $args += @("-Project", $project); $script:built = $true }
    Write-Output "=== $(Get-Date -Format HH:mm:ss) launching: $mode"
    & powershell @args 2>&1 | ForEach-Object { "$_" }
}

$firstHour = ($reqs[0] -split ":")[2]
# The native half: native's own town centre, every request in one launch (-BattleNative: a custom battle per hour).
if (-not $SkipNative) {
    if ($BattleNative) {
        # One launch per native scene and hour: the custom battle loads the first request's scene only.
        $byHour = $reqs | Group-Object { (($_ -split ":")[0]) + "|" + ($_ -split ":")[2] }
        foreach ($g in $byHour) { Invoke-Half ("pair " + ($g.Group -join ";") + " " + $extra) }
    } else {
        # One launch per hour: the town centre's atmosphere is set when it opens (the campaign's sky for the launch hour);
        # Scene.TimeOfDay alone never moved native's sun (v3 pairs: the same sun at 9 and 18).
        $townByHour = $reqs | Group-Object { ($_ -split ":")[2] }
        foreach ($g in $townByHour) { Invoke-Half ("livingnew " + $ids[0] + " 1 " + $g.Name + " nativetown pair:" + ($g.Group -join ";") + " " + $extra) }
    }
}
# The world half: every request in one launch (the hour is forced per spot).
if (-not $SkipWorld) {
    Invoke-Half ("livingnew " + $ids[0] + " 1 " + $firstHour + " worldtown pair:" + ($reqs -join ";") + " " + $extra)
}

Write-Output "=== composing"
& python -I (Join-Path $PSScriptRoot "compose_pairs.py") --screens $screens --out $OutDir --only $Requests
foreach ($r in $reqs) {
    $stem = "pair_" + ($r -replace ":", "_")
    foreach ($half in "native", "world") {
        $txt = "$screens\${stem}_$half.txt"
        if (Test-Path $txt) { Get-Content $txt } else { Write-Output "${stem}_${half}: no shot" }
    }
}
Write-Output "pairs in $OutDir"
