# The hybrid pilot (HYBRID_WORLD.md section 5, step 2): Sargot's window, 6 x 6 nodes of 1628 m aligned on the live world's node
# grid (whole-map nodes 7..12 x 10..15, x 11396..21164, y 16280..26048: the same height samples as live), built twice into
# Modules\CalradiaWorldEngineHybrid through the world build wrapper (its queue ticket, RAM guard, later steps):
#   cwe_naval_hy0  the twin: live build 71's flags, no --hybrid
#   cwe_naval_hy1  the same + --hybrid region:town_V1:3000
# The live module, Mini and CWEShadow are never written. -Setup makes the module (idempotent) and stops.
#   powershell -File pilot_sargot.ps1 -Setup
#   powershell -File pilot_sargot.ps1 -Scene cwe_naval_hy1 [-Twin]
# NOT RUN YET (2026-11-06): written at the end of the design session; the first run wants a session that can watch it.
#   powershell -File pilot_sargot.ps1 -Scene cwe_naval_hy0n -Twin -NavObstacles rocks,props   (today's world + the rock holes)
# -NavFit: with -NavObstacles, the faces round holes follow the ground (default 1.0,1.0 since 2026-11-08: hy7's hill and
# level walks pass; +6 % faces, 83 s of build); -NavFit off for the plain outline cut.
param([switch]$Setup, [string]$Scene = "cwe_naval_hy1", [switch]$Twin, [string]$NavObstacles = "", [switch]$Ponds, [string]$NavZ = "", [string]$NavFit = "1.0,1.0", [string]$ExtraArgs = "")
if ($NavFit -eq 'off') { $NavFit = '' }
$ErrorActionPreference = "Stop"
$mods = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules"
$live = "$mods\CalradiaWorldEngine"; $mini = "$mods\CalradiaWorldEngineMini"; $hy = "$mods\CalradiaWorldEngineHybrid"
$wt = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
$wrapper = "$wt\tools\handoff\world_build_full_world.ps1"

function Make-Module {
    New-Item -ItemType Directory -Force $hy | Out-Null
    # Read-only inputs: junctions to the live module (neither the world builder nor the DLL build writes these; the csproj's
    # CopyModuleFiles writes AssetSources and AssetPackages only for ModuleName CalradiaWorldEngine).
    foreach ($d in 'AssetSources', 'cells_naval_full', 'harvest', 'support_meshes', 'export', 'export_naval') {
        if (-not (Test-Path "$hy\$d") -and (Test-Path "$live\$d")) { New-Item -ItemType Junction -Path "$hy\$d" -Target "$live\$d" | Out-Null }
    }
    # Written by the world build, the DLL build (CopyModuleFiles: GUI, ModuleData, DoorStills, RuntimeAssets, Prefabs,
    # NavMeshPrefabs, SubModule.xml) or the game: own folders and copies, never links (~105 MB).
    foreach ($d in 'SceneObj', 'StreamPacks', 'SiegeLayers') { New-Item -ItemType Directory -Force "$hy\$d" | Out-Null }
    foreach ($d in 'ModuleData', 'GUI', 'DoorStills', 'RuntimeAssets', 'Prefabs', 'NavMeshPrefabs') {
        if (-not (Test-Path "$hy\$d") -and (Test-Path "$live\$d")) { Copy-Item -Recurse "$live\$d" "$hy\$d" }
        elseif (-not (Test-Path "$hy\$d")) { New-Item -ItemType Directory -Force "$hy\$d" | Out-Null }
    }
    if (-not (Test-Path "$hy\bin")) { Copy-Item -Recurse "$mini\bin" "$hy\bin" }
    if (-not (Test-Path "$hy\SubModule.xml")) {
        (Get-Content "$mini\SubModule.xml" -Raw) -replace 'CalradiaWorldEngineMini', 'CalradiaWorldEngineHybrid' | Set-Content "$hy\SubModule.xml" -Encoding utf8
    }
    # Settings as Mini's (= live's since 2026-11-06), the inputs the build reads beside its scene name.
    foreach ($f in 'battle_settings.txt', 'naval_world.txt') { if (Test-Path "$mini\$f") { Copy-Item "$mini\$f" "$hy\$f" -Force } }
    Get-ChildItem $live -File -Filter 'world_meta_*.txt' | Copy-Item -Destination $hy -Force
    Get-ChildItem $live -File -Filter 'battle_tiles_naval*.tsv' | Copy-Item -Destination $hy -Force
    # The engine's piece boxes (nav_obstacles.Sizes sizes the colliding prefabs from the module's largest native_boxes_*.tsv).
    if (-not (Test-Path "$hy\native_boxes_cwe_world.tsv")) { Copy-Item "$live\native_boxes_cwe_world.tsv" $hy }
    foreach ($f in 'wilderness_sites', 'interiors_in_buildings', 'native_interiors4', 'native_interiors3', 'native_interiors2', 'city_extent') {
        $src = "$live\${f}_cwe_naval_g2.tsv"; if (-not (Test-Path $src)) { $src = "$live\${f}_cwe_naval_full.tsv" }
        if ((Test-Path $src) -and -not (Test-Path "$hy\${f}_$Scene.tsv")) { Copy-Item $src "$hy\${f}_$Scene.tsv" -Force }
    }
    # Guard: nothing the build or the game writes may be a link into another module.
    foreach ($d in 'SceneObj', 'StreamPacks', 'SiegeLayers', 'NavMeshPrefabs', 'ModuleData', 'bin', 'GUI', 'DoorStills', 'RuntimeAssets', 'Prefabs') {
        if ((Get-Item "$hy\$d" -Force).LinkType) { throw "$hy\$d is a link: refusing (it would write into another module)" }
    }
    "module ready: $hy"
}

Make-Module
if ($Setup) { exit 0 }
# Disk (the coordinator 2026-11-07): the hard stop is 5 GB free; a mini is estimated at ~0.5-1.5 GB, so it starts only with
# 5 GB + 2 GB of room, and the builder's python tree is stopped under 5 GB (the wrapper then fails and releases its lock).
$StopMB = 5120
$freeMB = [int]((Get-PSDrive C).Free / 1MB)
if ($freeMB -lt $StopMB + 2048) { "C: has $freeMB MB free, under 7 GB: not starting"; exit 4 }
# Live build 71's -Extra (determined-khorana's build71.sh), windowed: the node lists renumbered to the window (whole-map node
# minus (7, 10)); left out: --weight-lists-exact (its whole-map list check stopped the window's level-10 nodes, 14:21),
# --wilderness and the custom assets (wild_build needs the whole map's origin: run 2026-11-07 14:09
# asserted), the dumps and the memory profile.
$extra = @('--nodes', '6', '--center-x', '16280', '--center-y', '21164',
    '--water-fill', '--river-pools', '--water-fill-drop', '10', '--water-fill-river-levee', '12', '--water-fill-banks',
    '--countryside-road-sites', '--countryside-quarries', '--mills-on-water', '--bridges-every', '--countryside', 'all', '--tile-relief', '1.5',
    '--band-relief', 'all', '--band-relief-skip', 'ports:500,bridges:150', '--stamp-all', '--weight-level-nodes', '0,0..4,5:9;1,2..2,3:10',
    '--slope-curves', "$wt\tools\world\slope_curves_cwe_naval_g2.json", '--node-max-layers', '16',
    '--normal-level-nodes', '0,0..5,5:9', '--tile-flora', '--tile-trees', '--far-flora-budget', '1100000', '--flora-cells-all',
    '--smooth-spokes', '--ring-edge-exact', '--fine-edge-inside', '--own-wall-levels', 'all', '--ground-workers', '1', '--prt-pilot', 'town_V1',
    '--ground-palettes', 'all', '--flora-side-masks', '--palette-texture-budget-mb', '800', '--region-fine-jitter', '45', '--slice-budget', '100000',
    '--far-budget-trees', '--flora-snap', '--flora-clear-roads', '1.0', '--road-water-cap', '0.4', '--hard-exact', '2', '--palette-no-road-fold', '2',
    '--palette-core-slots', '4', '--palette-core-min', '1e-3', '--water-under-bridges', '--water-final-redo', '--bridge-channels', '--water-redo-settled',
    '--water-sea-whole-body', '--sea-strength', '1.0', '--river-cut-spikes', '--water-drop-under-sea', '--flora-clear-water', '--river-width-from-map',
    'battle-nav', '--long-bridges', '--bridge-deck-clear', '9.3', '--river-floodplain', '--river-cut-taper', '150', '--river-nav-relink',
    '--river-past-bridges', '--river-budget', '28', '--river-ridge-pass', '10,500', '--water-sloped', '--water-monotone', '--water-monotone-floor',
    '--water-plane-skirt', '--water-fill-passes', '40', '--water-cover-max', '--flora-count-match', '--meadow-native', '--flora-workers', '1',
    '--flora-footprints', 'C:\Users\tjgg2\AppData\Roaming\Claude\side-session-notes\local_9b0b4fe4-4c82-4b77-9f11-862587ed35b9\building_footprints_cwe_naval_g2.tsv',
    '--flora-footprint-margin', '1', '--trees-not-under-sea', '0.3', '--flora-trees-native', '--water-falls', '--port-sea-from-map', '--water-sea-fine', '0.15',
    '--river-nav-cut', '--river-shelf-past-band', '--paint-fine-land', '--port-river-level')
# (Extra's items reach python unquoted: no spaces in them, so the maps go to the worktree, not under Program Files.)
if (-not $Twin) { $extra += @('--hybrid', 'region:town_V1:3000', '--hybrid-maps', "$wt\tools\handoff\hybrid_maps_$Scene") }
# -ExtraArgs "<flags>" (R-50, 2026-11-14): more builder flags after the line above, split on spaces (argparse takes the last of a repeated
# flag, so --center-x X --center-y Y here moves the window).
if ($ExtraArgs) { $extra += @($ExtraArgs -split '\s+' | Where-Object { $_ }) }
if ($NavObstacles) { $extra += @('--nav-obstacles', $NavObstacles) }
if ($NavObstacles -and $NavZ) { $extra += @('--nav-obstacles-z', $NavZ) }   # ground: rebuilt lattice points at the terrain's height (2026-11-08)
if ($NavObstacles -and $NavFit) { $extra += @('--nav-obstacles-fit', $NavFit) }   # e.g. 1.0,1.0: faces round holes follow the ground (2026-11-08)
if ($Ponds -and -not $Twin) { $extra += @('--hybrid-ponds') }   # off by default since 2026-11-08 (water-plane-grazing-overdraw)
"$(Get-Date -Format HH:mm:ss) $Scene start (twin: $Twin), free $freeMB MB; code $(git -C $wt log --oneline -1)"
$wargs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"", '-Scene', $Scene, '-ModuleDir', "`"$hy`"", '-Grid', '2', '-IgnoreHold',
    '-MinFreeMb', '2500', '-Stream', '-Default', '-Hideouts', '-Water', '-Rivers', '-Roadside', '-RoadDecals', '-Extra', "`"$($extra -join '|')`"")
$log = "$hy\pilot_$Scene.log"
$w = Start-Process -FilePath powershell -ArgumentList $wargs -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err"
$null = $w.Handle
function Tree-Of([int]$root) {
    $all = Get-CimInstance Win32_Process
    $out = @(); $todo = @($root)
    while ($todo.Count) { $p = $todo[0]; $todo = @($todo | Select-Object -Skip 1); $kids = @($all | Where-Object { $_.ParentProcessId -eq $p }); $out += $kids; $todo += @($kids | ForEach-Object { $_.ProcessId }) }
    return $out
}
$low = 9e9
$started = $false
while (-not $w.HasExited) {
    Start-Sleep -Seconds 5
    $free = [int]((Get-PSDrive C).Free / 1MB)
    $tree = @(Tree-Of $w.Id)
    if (-not $started -and ($tree | Where-Object { $_.Name -eq 'python.exe' })) {
        $started = $true
        "$(Get-Date -Format HH:mm:ss) builder started, C: $free MB free"
    }
    if (-not $started -and $free -lt $StopMB + 2048 -and -not (Test-Path "$mods\CalradiaWorldEngineBuildLock")) {
        # Still queued and the disk has fallen under 7 GB: withdraw before taking the slot (no lock held yet).
        foreach ($p in $tree) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
        Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue
        "$(Get-Date -Format HH:mm:ss) NOT STARTED: C: $free MB free at my turn, under 7 GB"
        exit 4
    }
    if ($free -lt $low) { $low = $free }
    if ($free -lt $StopMB) {
        foreach ($p in (Tree-Of $w.Id | Where-Object { $_.Name -eq 'python.exe' })) { $null = & taskkill /PID $p.ProcessId /T /F 2>&1 }
        "$(Get-Date -Format HH:mm:ss) STOPPED: C: $free MB free, under 5 GB (the builder's python tree killed; the wrapper puts nothing back in a shadow module)"
    }
}
"$(Get-Date -Format HH:mm:ss) wrapper exit $($w.ExitCode); lowest free C: $low MB; now $([int]((Get-PSDrive C).Free / 1MB)) MB"
Get-Content $log -Tail 6
