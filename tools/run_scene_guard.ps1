# The scene guard of run_autotest.ps1 (the relay, 2026-11-22: runs voided by a wrong world_scene.txt on a window module).
# A window world is a cut of the map, played in its own local frame: native_scene_map_<scene>.txt has cx0 or cy0 not 0.
# On one, a living-world run must name its scene (-Scene), the module must be about to open that scene when the run claims
# the game, and cwe_log.txt must say that it did. Dot-sourced by run_autotest.ps1; tests: tools/tests/test_scene_guard.ps1.

# The folder a module reads its world from (ModulePaths.Data): its own, unless its world_data.txt names another module.
function Get-ModuleDataFolder([string]$modulesDir, [string]$module) {
    $own = Join-Path $modulesDir $module
    $pointer = Join-Path $own 'world_data.txt'
    if (Test-Path $pointer) {
        $other = ([string](Get-Content $pointer -Raw)).Trim()
        if ($other) { return [System.IO.Path]::GetFullPath((Join-Path $modulesDir $other)) }
    }
    return $own
}

# The world the module is about to open, as LivingWorld.ResolveScene reads it (the module's own world_scene.txt, then the
# data folder's; a name with no SceneObj folder is passed over). "" = none: the living world opens its default.
# A run file "world_scene.txt=<name>" stands in for the module's own.
function Get-ModuleScene([string]$modulesDir, [string]$module, [string[]]$runFiles = @()) {
    $own = Join-Path $modulesDir $module
    $data = Get-ModuleDataFolder $modulesDir $module
    $spec = [string](@($runFiles | Where-Object { $_ -like 'world_scene.txt=*' }) | Select-Object -Last 1)
    foreach ($dir in $own, $data) {
        $name = ''
        $file = Join-Path $dir 'world_scene.txt'
        if ($spec -and $dir -eq $own) { $name = $spec.Substring('world_scene.txt='.Length).Trim() }
        elseif (Test-Path $file) { $name = ([string](Get-Content $file -Raw)).Trim() }
        if ($name -and (Test-Path (Join-Path $data "SceneObj\$name"))) { return $name }
    }
    return ''
}

# The window's origin in map metres ("11396, 16280"), or "" for a whole map (or a scene with no map file).
function Get-WindowOrigin([string]$modulesDir, [string]$module, [string]$scene) {
    if (-not $scene) { return '' }
    $file = Join-Path (Get-ModuleDataFolder $modulesDir $module) "native_scene_map_$scene.txt"
    if (-not (Test-Path $file)) { return '' }
    $at = @{ cx0 = 0.0; cy0 = 0.0 }
    foreach ($line in Get-Content $file) {
        $kv = $line -split '='
        if ($kv.Count -eq 2 -and $at.ContainsKey($kv[0].Trim())) {
            $at[$kv[0].Trim()] = [double]::Parse($kv[1], [System.Globalization.CultureInfo]::InvariantCulture)
        }
    }
    if ($at.cx0 -eq 0 -and $at.cy0 -eq 0) { return '' }
    return ('{0:0}, {1:0}' -f $at.cx0, $at.cy0)
}

# Why this run may not start ("" = it may).
function Get-SceneRefusal([string]$mode, [string]$module, [string]$want, [string]$has, [string]$origin) {
    if ($want) {
        if ($want -cne $has) { return "scene guard: the ticket names $want, but $module would open '$has' (world_scene.txt); not starting" }
        return ''
    }
    if ($origin -and $mode -match '^living') {
        return "scene guard: $module would open the window world $has (origin $origin map m; spots are window-local): name it with -Scene $has; not starting"
    }
    return ''
}

# A world whose build stopped before its streaming cut (stream_settlements.py, an after-build step of the wrapper) still holds every
# settlement, road decal and countryside unit in its scene: cwe_naval_w1 on 2026-12-07 was 459 MB of xml, 2.05 M entities, and the game
# committed 52 GB and died (runs 20261207_121335, _123644). Refused: a scene.xscene of $limitBytes or more with no native_stream_<scene>.tsv.
# "" = fine (a small scene, a cut one, or no scene named).
function Get-UnstreamedRefusal([string]$modulesDir, [string]$module, [string]$scene, [long]$limitBytes = 64MB) {
    if (-not $scene) { return '' }
    $data = Get-ModuleDataFolder $modulesDir $module
    $xs = Join-Path $data "SceneObj\$scene\scene.xscene"
    if (-not (Test-Path $xs)) { return '' }
    $size = (Get-Item -LiteralPath $xs).Length
    if ($size -lt $limitBytes) { return '' }
    foreach ($dir in (Join-Path $modulesDir $module), $data) {
        if (Test-Path (Join-Path $dir "native_stream_$scene.tsv")) { return '' }
    }
    return "scene guard: $scene's scene.xscene is $([int]($size / 1MB)) MB and $module has no native_stream_$scene.tsv: its build stopped before the streaming cut (read the build wrapper's log; run stream_settlements.py); not starting"
}

# What is wrong with the scene the run logged ("" = nothing).
function Get-SceneVoid([string]$want, [string]$logFile) {
    if (-not $want) { return '' }
    $opened = @()
    if (Test-Path $logFile) {
        $opened = @(Select-String -Path $logFile -Pattern 'living world: opened (\S+) from the campaign' |
            ForEach-Object { $_.Matches[0].Groups[1].Value } | Select-Object -Unique)
    }
    if ($opened.Count -eq 0) { return "VOID: scene guard: the ticket named $want; cwe_log.txt names no opened world" }
    if ($opened.Count -ne 1 -or $opened[0] -cne $want) { return "VOID: scene guard: the ticket named $want; the run opened $($opened -join ', ')" }
    return ''
}

# While the game runs (the relay 12-01, vc14 run 3 VOID: a run played hw4 for 58 min before the end-of-run guard caught it): the
# first world the log says it opened, against the ticket's. "" = nothing named, nothing opened yet, or the right world.
function Get-SceneEarlyVoid([string]$want, [string]$logFile) {
    if (-not $want -or -not (Test-Path $logFile)) { return '' }
    $first = Select-String -Path $logFile -Pattern 'living world: opened (\S+) from the campaign' | Select-Object -First 1
    if (-not $first) { return '' }
    $got = $first.Matches[0].Groups[1].Value
    if ($got -cne $want) { return "VOID: scene guard: the ticket named $want; the run opened $got (closed at once)" }
    return ''
}

# Who owns the module's run files (the relay 12-01, the same run 3: a caller's own clean-up put hw4 back over the next run's
# world_scene.txt). The runner writes "<ticket> <token>" into runfiles_owner.txt when it writes its run files, and removes
# both only while the stamp is still its own. A caller that tidies the module after its run (puts a home world back) does so
# only when no owner is stamped: Get-RunFilesOwner returns the stamped ticket, "" when none.
function Set-RunFilesOwner([string]$mod, [string]$ticket, [string]$token) {
    Set-Content (Join-Path $mod 'runfiles_owner.txt') "$ticket $token" -Encoding ascii
}
function Get-RunFilesOwner([string]$mod) {
    $f = Join-Path $mod 'runfiles_owner.txt'
    if (-not (Test-Path $f)) { return '' }
    return (([string](Get-Content $f -Raw)).Trim() -split '\s+')[0]
}
function Test-RunFilesMine([string]$mod, [string]$token) {
    $f = Join-Path $mod 'runfiles_owner.txt'
    if (-not (Test-Path $f)) { return $false }
    $t = (([string](Get-Content $f -Raw)).Trim() -split '\s+')
    return ($t.Count -ge 2 -and $t[1] -eq $token)
}
function Clear-RunFilesOwner([string]$mod, [string]$token) {
    if (Test-RunFilesMine $mod $token) { Remove-Item (Join-Path $mod 'runfiles_owner.txt') -ErrorAction SilentlyContinue }
}

# The owner of the run files, unless the stamp is stale (coordinator-3 12-01: a runner that died mid-run leaves the stamp behind,
# and a later run with no run files never replaces it, so a caller's clean-up would skip for ever). Stale = the stamp's ticket is
# no longer in the queue folder AND no CalradiaWorldEngine*\autotest.txt under the Modules folder carries its token (a live run
# removed its ticket at the claim, but its autotest.txt holds the token until it ends). "" = no owner, or a stale stamp.
function Get-LiveRunFilesOwner([string]$mod, [string]$ticketsDir, [string]$modulesDir) {
    $f = Join-Path $mod 'runfiles_owner.txt'
    if (-not (Test-Path $f)) { return '' }
    $t = (([string](Get-Content $f -Raw)).Trim() -split '\s+')
    if ($t.Count -lt 2) { return '' }
    if ($ticketsDir -and (Test-Path (Join-Path $ticketsDir $t[0]))) { return $t[0] }
    foreach ($a in @(Get-ChildItem $modulesDir -Directory -Filter 'CalradiaWorldEngine*' -ErrorAction SilentlyContinue)) {
        $at = Join-Path $a.FullName 'autotest.txt'
        if ((Test-Path $at) -and ([string](Get-Content $at -Raw)).Contains($t[1])) { return $t[0] }
    }
    return ''
}
