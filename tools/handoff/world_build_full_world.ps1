# Builds the whole-map world (cells_naval_full, native ground) as its own scene, taking one turn in the shared test
# queue: lets -LetFinish foreign runs finish (then claims the first free moment; else after 90 s free), holds
# Modules\CalradiaWorldEngineBuildLock\autotest.txt while building (every runner waits on it), and always deletes it.
param([string]$Scene = "cwe_naval_full", [int]$MinFreeMb = 2500, [int]$LetFinish = 2, [switch]$Stream, [switch]$Default, [switch]$Hideouts, [switch]$Water, [switch]$Rivers, [switch]$Roadside, [switch]$RoadDecals, [switch]$Profile, [string[]]$Extra = @(), [switch]$BuildOnly, [string]$ModuleDir = "", [int]$Grid = 1,
      [double]$Scale = 1.0, [int]$Verts = 257, [int]$SeaLevel = 0, [switch]$IgnoreHold, [int]$MinFreeDiskGb = 0, [switch]$RiverLanes)
# -MinFreeDiskGb n (the coordinator 2026-11-12, hybrid build 2): at its turn the build claims only with at least n GB free on
# the module's drive; under it the ticket is held (the queue waits behind it, as for any turn) until there is. 0 = no check.
# -IgnoreHold: the coordinator's world_test_waiting.txt (no automated game or editor runs while the user is at the PC)
# does not hold this build -- it puts nothing on screen (coordinator 2026-10-25). A running game still does.
# -Scale k: a world k times wider beside the whole map (tools/world/bigmap/scaled_world.py's rules: the same 16 x 16 nodes,
# k times as big; cells_naval_full_x<k> and battle_tiles_naval*_x<k>.tsv, made first by build_stitched_world.py --scale
# 50k; flora budgets by area). -Verts: vertices a node side (513 = level 9: 9.5 m at 1.5x). -SeaLevel n: open-sea nodes
# lowered to height level n after the builder (bigmap/node_levels.py). The game picks the world by world_scene.txt.
$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$mods = "$game\Modules"
$mod = "$mods\CalradiaWorldEngine"
# -Grid k: k x as many nodes a side, each 1 / k as wide, at the same ground detail (1628 m nodes: TERRAIN_PER_PLACE.md section 15). -Extra's node numbers are the builder's: count them on this grid.
# -ModuleDir: build into another module folder under Modules (a shadow copy: tools/world/build_cache.py's identity checks);
# the deployed world is untouched there, so nothing is copied aside or put back.
$shadow = [bool]$ModuleDir
if ($shadow) { $mod = $ModuleDir }
$lockDir = "$mods\CalradiaWorldEngineBuildLock"
# The builder of this wrapper's own checkout (main, a worktree): tools\world beside tools\handoff.
$wd = (Resolve-Path (Join-Path $PSScriptRoot "..\world")).Path
$sp = Split-Path -Parent $MyInvocation.MyCommand.Path
function Busy { (Get-Process -Name Bannerlord -ErrorAction SilentlyContinue) -or (Get-ChildItem "$mods\CalradiaWorldEngine*\autotest.txt" -ErrorAction SilentlyContinue) -or (-not $IgnoreHold -and (Test-Path "$mods\CalradiaWorldEngine\world_test_waiting.txt")) }
# The shared queue's tickets (tools/run_autotest.ps1 on main, a6def92): first come, first served; only the oldest live
# ticket may claim, through the CalradiaWorldEngineQueue.lock directory, then the build lock holds the queue.
$queueLock = "$mods\CalradiaWorldEngineQueue.lock"
$tickets = "$mods\CalradiaWorldEngineQueue.tickets"
New-Item -ItemType Directory $tickets -Force | Out-Null
$ticket = Join-Path $tickets ("{0}_{1}.txt" -f (Get-Date -Format "yyyyMMddHHmmssfff"), $PID)
Set-Content $ticket "world build $Scene"
function MyTurn {
    foreach ($t in (Get-ChildItem $tickets -Filter *.txt -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $owner = [int]($t.BaseName -split '_')[1]
        if ($owner -eq $PID) { return $true }
        if (Get-Process -Id $owner -ErrorAction SilentlyContinue) { return $false }
        Remove-Item $t.FullName -Force -ErrorAction SilentlyContinue
    }
    return $true
}
"$(Get-Date -Format HH:mm:ss) queued (ticket $([IO.Path]::GetFileName($ticket)))"
$diskHeld = $false
function DiskGb { [math]::Round((Get-PSDrive ($mod.Substring(0, 1))).Free / 1GB, 1) }
while ($true) {
    $stale = Get-Item $queueLock -ErrorAction SilentlyContinue
    if ($stale -and $stale.CreationTime -lt (Get-Date).AddMinutes(-2)) { Remove-Item $queueLock -Recurse -Force -ErrorAction SilentlyContinue }
    if (-not (Busy) -and (MyTurn)) {
        if ($MinFreeDiskGb -gt 0) {
            $fd = DiskGb
            if ($fd -lt $MinFreeDiskGb) {
                if (-not $diskHeld) { "$(Get-Date -Format HH:mm:ss) HOLDING the ticket: $($mod.Substring(0, 1)): $fd GB free, under $MinFreeDiskGb GB (-MinFreeDiskGb): not claiming"; $diskHeld = $true }
                Start-Sleep -Seconds 10
                continue
            }
            if ($diskHeld) { "$(Get-Date -Format HH:mm:ss) $($mod.Substring(0, 1)): $fd GB free again: claiming"; $diskHeld = $false }
        }
        try { New-Item -ItemType Directory $queueLock -ErrorAction Stop | Out-Null } catch { Start-Sleep -Seconds (Get-Random -Minimum 3 -Maximum 12); continue }
        if (-not (Busy)) { break }
        Remove-Item $queueLock -Recurse -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Seconds 10
}
New-Item -ItemType Directory -Force $lockDir | Out-Null
Set-Content -Path "$lockDir\autotest.txt" -Value "world build lock: $Scene whole-map build, pid $PID, set $(Get-Date -Format HH:mm:ss). Test runners wait while this exists; deleted when the build ends (a lock whose pid is gone is cleared by the queue: tools/queue_stale_locks.ps1)." -Encoding utf8
Remove-Item $ticket -Force -ErrorAction SilentlyContinue
Remove-Item $queueLock -Recurse -Force -ErrorAction SilentlyContinue
"$(Get-Date -Format HH:mm:ss) lock taken"
if ($MinFreeDiskGb -gt 0) { "$(Get-Date -Format HH:mm:ss) $($mod.Substring(0, 1)): $(DiskGb) GB free at the claim (-MinFreeDiskGb $MinFreeDiskGb)" }

# The builder rewrites the deployed world in place (from the template: terrain.bin ~40 min in, the scene at the end) and
# keeps no copy, so a failed or stopped build left no playable world (2026-10-19). Its files are copied aside first and
# put back if any step fails; the copy is deleted after a good build.
$bak = "$mods\CalradiaWorldEngineWorldBackup\$Scene"
# (Not the ground plates: ~10 GB for every settlement, hard links into the build cache, which re-links them in seconds;
# a put-back world keeps the failed build's plates, which only differ where a settlement moved.)
$worldDirs = @("SceneObj\$Scene", "SceneObj\${Scene}__prewarm", "SceneObj\${Scene}_flprewarm0", "SceneObj\${Scene}_flprewarm1", "SceneObj\${Scene}_flprewarm2", "SceneObj\${Scene}_flprewarm3", "StreamPacks\$Scene", "StreamPacks\${Scene}_flora", "StreamPacks\${Scene}_interiors", "SiegeLayers\$Scene", "terrain_fine_$Scene", "terrain_fine_${Scene}_L12")   # (L12: the finer fine-height nodes, --fine-extra)
function Copy-World([string]$From, [string]$To) {
    foreach ($d in $worldDirs) {
        if (Test-Path "$From\$d") { $null = robocopy "$From\$d" "$To\$d" /MIR /R:1 /W:1 /NJH /NJS /NFL /NDL /NP; if ($LASTEXITCODE -ge 8) { return $false } }
    }
    New-Item -ItemType Directory -Force "$To" | Out-Null
    Get-ChildItem $From -File -Filter "*$Scene*" -ErrorAction SilentlyContinue | Copy-Item -Destination $To -Force
    return $true
}
# Every module's compiled terrain shaders for the scene (they bake in its layers; the engine keeps a cache newer than
# scene.xscene): cleared after every swap or restore, good build or put back, so a world never meets another's cache
# (2026-10-24: a restored build 36 under build 37/38's cache drew Epicrotea's market as a flat reflective sheet).
function Clear-TerrainCaches {
    $troot = Join-Path $env:ProgramData 'Mount and Blade II Bannerlord\Shaders\TerrainShaders'
    if (-not (Test-Path $troot)) { return }
    foreach ($m in Get-ChildItem $troot -Directory -ErrorAction SilentlyContinue) {
        $c = Join-Path $m.FullName $Scene
        if (Test-Path $c) {
            Remove-Item -Recurse -Force $c -ErrorAction SilentlyContinue
            "$(Get-Date -Format HH:mm:ss) terrain shader cache cleared: $c" + $(if (Test-Path $c) { ' (STILL THERE: in use?)' } else { '' })
        }
    }
}
$backedUp = $false
# A failed build's navmesh staging file (build_native_scene.py writes it beside the scene folder until that is written).
Remove-Item "$mod\navmesh_$Scene.bin.new" -Force -ErrorAction SilentlyContinue
if (-not $BuildOnly -and -not $shadow -and (Test-Path "$mod\SceneObj\$Scene\scene.xscene") -and ((Get-PSDrive ($mod.Substring(0, 1))).Free -gt 6GB)) {
    Remove-Item -Recurse -Force $bak -ErrorAction SilentlyContinue
    $backedUp = Copy-World $mod $bak
    "$(Get-Date -Format HH:mm:ss) deployed world copied aside ($backedUp): $bak"
    # The ground plates (~10 GB of hard links into the build cache) are not copied but renamed aside -- instant, no
    # space -- and renamed back if the build fails (build 44, 2026-10-26: the failed plate stage had emptied the live
    # folder under the put-back manifest).
    $plates = "$mod\ground_plates_$Scene"
    Remove-Item -Recurse -Force "$plates.prev" -ErrorAction SilentlyContinue
    if (Test-Path $plates) {
        # (a scan or a stray handle can hold the folder for a while: a few tries; still held, the build does not start --
        # the plate stage would rebuild the live folder under the put-back manifest)
        for ($k = 0; $k -lt 6 -and (Test-Path $plates); $k++) {
            try { Rename-Item $plates "ground_plates_$Scene.prev" -ErrorAction Stop } catch { Start-Sleep -Seconds 10 }
        }
        if (Test-Path $plates) {
            "$(Get-Date -Format HH:mm:ss) STOPPED: the ground plates folder could not be renamed aside (in use)"
            Remove-Item -Recurse -Force $lockDir -ErrorAction SilentlyContinue
            exit 1
        }
        "$(Get-Date -Format HH:mm:ss) ground plates renamed aside: $plates.prev"
    }
} elseif (-not $BuildOnly -and -not $shadow) { "$(Get-Date -Format HH:mm:ss) WARNING: no copy of the deployed world (no world yet, or under 6 GB free)" }

function Run-Guarded([string]$Log, [string[]]$PyArgs) {
    $p = Start-Process -FilePath python -ArgumentList $PyArgs -WorkingDirectory $wd -RedirectStandardOutput $Log -RedirectStandardError "$Log.err" -PassThru -WindowStyle Hidden
    $null = $p.Handle
    $peak = 0; $minFree = 1e9
    while (-not $p.HasExited) {
        Start-Sleep -Seconds 3
        try { $p.Refresh(); $mb = [int]($p.PrivateMemorySize64 / 1MB); if ($mb -gt $peak) { $peak = $mb } } catch {}
        $free = $null
        try { $free = (Get-CimInstance Win32_PerfFormattedData_PerfOS_Memory -ErrorAction Stop).AvailableMBytes } catch {}
        if ($null -eq $free) { continue }   # a cancelled WMI read is no reading, not 0 MB (build 48: it stopped the stats stage)
        if ($free -lt $minFree) { $minFree = $free }
        # The whole tree: the builder's worker processes (plates, painting) outlived a Stop-Process of the builder alone and
        # kept the fine heights mapped and the plates folder written under the put-back world (build 44, 2026-10-26).
        if ($free -lt $MinFreeMb) { $null = & taskkill /PID $p.Id /T /F 2>&1; Write-Host "STOPPED: available RAM $free MB (peak $peak MB)"; return $false }
    }
    Write-Host "$(Get-Date -Format HH:mm:ss) $([IO.Path]::GetFileName($Log)): exit $($p.ExitCode), peak private $peak MB (main process), lowest available RAM $minFree MB"
    Add-Content "$sp\exits_$Scene.txt" "$([IO.Path]::GetFileName($Log)): exit $($p.ExitCode)"   # (the oddity gate's A13 reads the stage exits)
    return ($p.ExitCode -eq 0)
}
Remove-Item "$sp\exits_$Scene.txt" -ErrorAction SilentlyContinue
$ok = $false
try {
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $sfx = if ($Scale -eq 1.0) { '' } else { '_x' + ($Scale.ToString('0.##', $inv) -replace '\.', '') }
    $cellsDir = "cells_naval_full$sfx"
    $centre = (26048 * $Scale).ToString('0.###', $inv)
    $args_ = @('-I', '-u', 'build_native_scene.py', "`"$mod`"", $Scene, '--nodes', "$(16 * $Grid)", '--node-size', (3256 * $Scale / $Grid).ToString('0.###', $inv), '--verts', "$((($Verts - 1) / $Grid) + 1)",
        '--weight-level', "$(9 - [int][math]::Log($Grid, 2))", '--max-layers', '3', '--navmesh-quad', '32', '--center-x', $centre, '--center-y', $centre,
        '--settlements', 'all', '--settlement-blend', '40', '--settlement-blend-max', '120', '--relax-settlements',
        '--relax-blend', '300', '--bake-settlements', '--naval', '--ports', '--battle-tiles', '--max-slope', '50',
        '--cells-dir', $cellsDir, '--tiles-file', "battle_tiles_naval_pilot$sfx.tsv", '--ground-tiles-file', "battle_tiles_naval$sfx.tsv",
        '--ground', 'native', '--no-ground-stats', '--near-flora-budget', "$([int64](22000000 * $Scale * $Scale))", '--far-flora-budget', "$([int64](450000 * $Scale * $Scale))", '--flora-stream-radius', '300')
    if ($Stream) { $args_ += '--flora-stream' }
    if ($Hideouts) { $args_ += '--hideouts' }
    if ($Water) { $args_ += '--settlement-water' }
    if ($Rivers) { $args_ += '--rivers' }
    if ($Roadside) { $args_ += '--roadside' }
    if ($RoadDecals) { $args_ += '--road-decals' }
    $args_ += @($Extra | ForEach-Object { $_ -split '\|' } | Where-Object { $_ })   # -File hands an array over as one string: '|' separates
    # -Profile: the builder under the phase0 session's RAM profiler (peak of the process tree by printed stage).
    if ($Profile) { $args_ = @('-I', '-u', 'bigmap\profile_build.py', '--out', "`"$sp\prof_$Scene.csv`"", '--', 'python') + $args_ }
    $ok = Run-Guarded "$sp\build_$Scene.log" $args_
    if ($BuildOnly) { $ok = $false; "builder only: later steps skipped" }
    if ($ok) { $ok = Run-Guarded "$sp\stream_$Scene.log" @('-I', '-u', 'stream_settlements.py', "`"$mod`"", $Scene, '--pack', '--road-stream', '--tile-stream', '--water-stream') }
    # Derived from native_props_<scene>.tsv, which every build rewrites: the people's spots and the alleys. Left from an
    # older build they put a whole town's cast off the navmesh (Marunath, 2026-10-20: its level offset had moved 8 m).
    if ($ok) { $ok = Run-Guarded "$sp\spots_$Scene.log" @('-I', '-u', 'settlement_spots.py', "`"$mod`"", $Scene, '--naval') }
    if ($ok) { $ok = Run-Guarded "$sp\alleys_$Scene.log" @('-I', '-u', 'alley_areas.py', "`"$mod`"", $Scene, '--naval') }
    # The workshops' quarters (marker position and radius, the radius read from the town's own scene): WorkshopLook swaps
    # their props and signs for the town's workshops' types (native WorkshopMissionHandler's work).
    if ($ok) { $ok = Run-Guarded "$sp\workshops_$Scene.log" @('-I', '-u', 'workshop_areas.py', "`"$mod`"", $Scene, '--naval') }
    # The ships' lanes (naval lane), from the built terrain and the rivers against the sea: 10-17's had gone stale
    # (560 nodes / 13.5 km against 810 / 19.8 km on 10-20's world).
    # (--ship-lanes-plan builds: the lanes on the build's own plan, ship_lanes_plan_<scene>.json; the old lanes reported beside them)
    $planArgs = @(); if (Test-Path "$mod\ship_lanes_plan_$Scene.json") { $planArgs = @('--plan', "`"$mod\ship_lanes_plan_$Scene.json`"") }
    if ($ok) { $ok = Run-Guarded "$sp\shiplanes_$Scene.log" (@('-I', '-u', 'ship_lanes.py', "`"$mods`"", "`"$mod`"", '--scene', $Scene, '--cells', $cellsDir) + $planArgs) }
    # -RiverLanes (R-133, off by default): ships' lanes on the perched rivers too, from the ribbons (river_lanes.py --merge: the
    # sea lanes above kept; depth from the module's 2D bake if one is there, else still water over the built bed).
    if ($ok -and $RiverLanes) { $ok = Run-Guarded "$sp\riverlanes_$Scene.log" @('-I', '-u', 'river_lanes.py', "`"$mod`"", $Scene, '--cells', $cellsDir, '--merge') }
    # D102 (naval lane, 12-01): each sea port's berth on water joined to the open sea (port_berths_<scene>.tsv, read with
    # naval_berth_table=1). Before the sea nodes are lowered (it reads terrain.bin as ship_lanes does). Not fatal: without the
    # table the game keeps its own search.
    if ($ok) { $null = Run-Guarded "$sp\berths_$Scene.log" @('-I', '-u', 'port_berths.py', "`"$mod`"", $Scene, '--logs', "`"$sp`"") }
    # The live interiors set (interiors4) depends on the world only through its door rows: door_drift.py (towns lane)
    # exits non-zero when a door moved more than 0.25 m, and the set is rewritten then (~2 min; its NavMeshPrefabs
    # cwe_in4_* are indexed at game start, so inside the lock is fine). Skipped while the script is not on this branch.
    if ($ok -and (Test-Path "$wd\door_drift.py")) {
        if (-not (Run-Guarded "$sp\doors_$Scene.log" @('-I', '-u', 'door_drift.py', "`"$mod`"", $Scene, 'interiors4'))) {
            $ok = Run-Guarded "$sp\interiors4_$Scene.log" @('-I', '-u', 'stream_interiors.py', "`"$mod`"", $Scene, '--naval', '--set=interiors4')
        }
    }
    if ($ok -and $Default) { $ok = Run-Guarded "$sp\interiors_$Scene.log" @('-I', '-u', 'stream_interiors.py', "`"$mod`"", $Scene, '--naval') }
    if ($ok -and $Default) { $ok = Run-Guarded "$sp\sieges_$Scene.log" @('-I', '-u', 'siege_layer.py', "`"$mods`"", "`"$mod`"", $Scene, "`"$mod`"", '--engines', 'primary') }
    # World check: every gate walkable through on its own axis (exit 1 = a blocked gate); writes native_gates_<scene>.tsv.
    if ($ok) { $ok = Run-Guarded "$sp\gates_$Scene.log" @('-I', '-u', 'gate_scan.py', "`"$mod`"", $Scene, '--write', '--navmesh-quad', '32') }
    # Open-sea nodes lowered last: the steps above (ship lanes, interiors, ...) read terrain.bin with every node at one
    # size (ship_lanes broke on the 33-vertex sea nodes, cwe_naval_x15 2026-10-25).
    if ($ok -and $SeaLevel -gt 0) { $ok = Run-Guarded "$sp\levels_$Scene.log" @('-I', '-u', 'bigmap\node_levels.py', "`"$mod\SceneObj\$Scene`"", '--levels', "sea=$SeaLevel") }
    # Last: every file the builder's log says it wrote is still there and not empty (build 61 removed its flora side masks just
    # after writing them; the game was the first to notice). Exit 1 names them, and the build counts as failed.
    if ($ok) { $ok = Run-Guarded "$sp\written_$Scene.log" @('-I', '-u', 'written_check.py', "`"$sp\build_$Scene.log`"", "`"$mod`"") }
}
finally {
    if ($backedUp -and -not $ok -and -not $BuildOnly) {
        $back = Copy-World $bak $mod
        "$(Get-Date -Format HH:mm:ss) build failed: the previous world put back ($back)"
        if (Test-Path "$mod\ground_plates_$Scene.prev") {
            # Retried like the rename aside: a scan or a stray handle can hold it for a while (build 44b's put-back hit
            # "Access denied" once and the live module was left with only the .prev folder, 2026-10-26).
            for ($k = 0; $k -lt 12 -and (Test-Path "$mod\ground_plates_$Scene.prev"); $k++) {
                try {
                    Remove-Item -Recurse -Force "$mod\ground_plates_$Scene" -ErrorAction SilentlyContinue
                    Rename-Item "$mod\ground_plates_$Scene.prev" "ground_plates_$Scene" -ErrorAction Stop
                } catch { Start-Sleep -Seconds 5 }
            }
            if (Test-Path "$mod\ground_plates_$Scene.prev") { "$(Get-Date -Format HH:mm:ss) WARNING: the ground plates could NOT be put back: rename $mod\ground_plates_$Scene.prev by hand" }
            else { "$(Get-Date -Format HH:mm:ss) ground plates put back" }
        }
    }
    if ($backedUp -and $ok) {
        Remove-Item -Recurse -Force $bak -ErrorAction SilentlyContinue
        Remove-Item -Recurse -Force "$mod\ground_plates_$Scene.prev" -ErrorAction SilentlyContinue
    }
    if (-not $BuildOnly) { Clear-TerrainCaches }
    Remove-Item -Recurse -Force $lockDir -ErrorAction SilentlyContinue
    "$(Get-Date -Format HH:mm:ss) lock released (build ok: $ok)"
}
if ($ok) {
    # The gate reads files only (1.7 GB): after the lock, so tests can resume meanwhile.
    $null = Run-Guarded "$sp\stats_$Scene.log" @('-I', '-u', 'ground_stats.py', 'world', "`"$mod`"", $Scene)
    # The oddity gate (tools/world/oddity_gate.py; the user 2026-11-05: check a build for oddities): PASS / FAIL per check with
    # the worst examples, against the previous build's numbers (cwe_world_cache\oddity_<scene>.json). Report only; ~1 min.
    $null = Run-Guarded "$sp\oddity_$Scene.log" @('-I', '-u', 'oddity_gate.py', "`"$mod`"", $Scene, '--logs', "`"$sp`"", '--wrapper-out', "`"$sp\exits_$Scene.txt`"")
    Get-Content "$sp\oddity_$Scene.log" -ErrorAction SilentlyContinue | Where-Object { $_ -match '^(FAIL|oddity gate)' }
}
