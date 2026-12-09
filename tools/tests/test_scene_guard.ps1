# Tests of tools/run_scene_guard.ps1 in a made-up Modules folder (no game). Exit 0 when all pass.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\run_scene_guard.ps1')
$root = Join-Path ([System.IO.Path]::GetTempPath()) ('cwe_scene_guard_' + [guid]::NewGuid().ToString('N'))
$script:bad = 0
function Check([string]$what, $got, $want) {
    if ($got -cne $want) { $script:bad++; Write-Output "FAIL ${what}: got '$got', want '$want'" } else { Write-Output "ok   $what" }
}
function Put([string]$path, [string]$text) {
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    [System.IO.File]::WriteAllText($path, $text)
}
try {
    foreach ($s in 'win', 'whole') { New-Item -ItemType Directory -Force "$root\Hy\SceneObj\$s" | Out-Null }
    New-Item -ItemType Directory -Force "$root\Copy" | Out-Null
    Put "$root\Hy\native_scene_map_win.txt" "scale=50.0`ncx0=11396.000`ncy0=0.000`n"
    Put "$root\Hy\native_scene_map_whole.txt" "scale=50.0`r`ncx0=0.000`r`ncy0=0.000`r`n"
    Check 'no world_scene.txt' (Get-ModuleScene $root 'Hy') ''
    Put "$root\Hy\world_scene.txt" "whole`r`n"
    Check 'the module own scene' (Get-ModuleScene $root 'Hy') 'whole'
    Check 'a run file stands in' (Get-ModuleScene $root 'Hy' @('a.txt=1', 'world_scene.txt=win')) 'win'
    Check 'a scene that does not exist is passed over' (Get-ModuleScene $root 'Hy' @('world_scene.txt=nope')) ''
    Put "$root\Copy\world_data.txt" "Hy`n"
    Check 'a module copy reads the data module scene' (Get-ModuleScene $root 'Copy') 'whole'
    Put "$root\Copy\world_scene.txt" 'win'
    Check 'a module copy own scene first' (Get-ModuleScene $root 'Copy') 'win'
    Check 'window origin' (Get-WindowOrigin $root 'Hy' 'win') '11396, 0'
    Check 'window origin through a copy' (Get-WindowOrigin $root 'Copy' 'win') '11396, 0'
    Check 'a whole map has none' (Get-WindowOrigin $root 'Hy' 'whole') ''
    Check 'no map file has none' (Get-WindowOrigin $root 'Hy' 'other') ''
    $o = '11396, 0'
    Check 'window, not named: refused' ([bool](Get-SceneRefusal 'livingnew town_V1 1' 'Hy' '' 'win' $o)) $true
    Check 'window, another named: refused' ([bool](Get-SceneRefusal 'livingnew town_V1 1' 'Hy' 'whole' 'win' $o)) $true
    Check 'window, named: starts' (Get-SceneRefusal 'livingnew town_V1 1' 'Hy' 'win' 'win' $o) ''
    Check 'whole map, not named: starts' (Get-SceneRefusal 'livingnew town_V1 1' 'Hy' '' 'whole' '') ''
    Check 'whole map, window named: refused' ([bool](Get-SceneRefusal 'livingnew town_V1 1' 'Hy' 'win' 'whole' '')) $true
    Check 'window, not a living mode: starts' (Get-SceneRefusal 'worlddata' 'Hy' '' 'win' $o) ''
    $log = "$root\cwe_log.txt"
    Check 'nothing named: not checked' (Get-SceneVoid '' $log) ''
    Check 'no log: void' ([bool](Get-SceneVoid 'win' $log)) $true
    Put $log "15:24:46.383 living world: opened win from the campaign at map (Vec2) X: 1 Y: 2`r`n"
    Check 'the same scene: fine' (Get-SceneVoid 'win' $log) ''
    Check 'another scene: void' ([bool](Get-SceneVoid 'whole' $log)) $true
    # early guard (12-01): the first opened world while the game runs
    Check 'early: nothing named' (Get-SceneEarlyVoid '' $log) ''
    Check 'early: the right world' (Get-SceneEarlyVoid 'win' $log) ''
    Check 'early: the wrong world' ([bool](Get-SceneEarlyVoid 'whole' $log)) $true
    Check 'early: no log yet' (Get-SceneEarlyVoid 'win' "$root\nolog.txt") ''
    Put "$root\early.txt" "12:00 loading`n"
    Check 'early: not opened yet' (Get-SceneEarlyVoid 'win' "$root\early.txt") ''
    # run-file owner stamp (12-01)
    New-Item -ItemType Directory -Force "$root\Own" | Out-Null
    Check 'owner: none' (Get-RunFilesOwner "$root\Own") ''
    Check 'owner: not mine when none' (Test-RunFilesMine "$root\Own" 'tokA') $false
    Set-RunFilesOwner "$root\Own" '20261201165023003_75568.txt' 'tokA'
    Check 'owner: the stamped ticket' (Get-RunFilesOwner "$root\Own") '20261201165023003_75568.txt'
    Check 'owner: mine' (Test-RunFilesMine "$root\Own" 'tokA') $true
    Check 'owner: not another token' (Test-RunFilesMine "$root\Own" 'tokB') $false
    Clear-RunFilesOwner "$root\Own" 'tokB'
    Check 'owner: another token does not clear it' (Get-RunFilesOwner "$root\Own") '20261201165023003_75568.txt'
    Clear-RunFilesOwner "$root\Own" 'tokA'
    Check 'owner: cleared by its own token' (Get-RunFilesOwner "$root\Own") ''
    # a stale stamp (coordinator-3 12-01): its ticket gone and no autotest.txt holds its token
    New-Item -ItemType Directory -Force "$root\Mods\CalradiaWorldEngineHy", "$root\Mods\CalradiaWorldEngineQueue.tickets" | Out-Null
    $hy = "$root\Mods\CalradiaWorldEngineHy"; $tq = "$root\Mods\CalradiaWorldEngineQueue.tickets"
    Check 'live owner: none' (Get-LiveRunFilesOwner $hy $tq "$root\Mods") ''
    Set-RunFilesOwner $hy '20261201165023003_75568.txt' 'tokC'
    Put "$tq\20261201165023003_75568.txt" 'mode'
    Check 'live owner: its ticket still queued' (Get-LiveRunFilesOwner $hy $tq "$root\Mods") '20261201165023003_75568.txt'
    Remove-Item "$tq\20261201165023003_75568.txt"
    Put "$hy\autotest.txt" 'mode  (unattended engine test; run tokC)'
    Check 'live owner: its run holds the game' (Get-LiveRunFilesOwner $hy $tq "$root\Mods") '20261201165023003_75568.txt'
    Put "$hy\autotest.txt" 'mode  (unattended engine test; run tokD)'
    Check 'live owner: another run holds the game: stale' (Get-LiveRunFilesOwner $hy $tq "$root\Mods") ''
    Remove-Item "$hy\autotest.txt"
    Check 'live owner: the runner died: stale' (Get-LiveRunFilesOwner $hy $tq "$root\Mods") ''
    # the streaming cut (12-07: cwe_naval_w1 loaded with every settlement still in its scene)
    New-Item -ItemType Directory -Force "$root\Mods\Big\SceneObj\w1", "$root\Mods\Big\SceneObj\small" | Out-Null
    Put "$root\Mods\Big\SceneObj\w1\scene.xscene" ('x' * 5000)
    Put "$root\Mods\Big\SceneObj\small\scene.xscene" ('x' * 100)
    Check 'unstreamed: no scene named' (Get-UnstreamedRefusal "$root\Mods" 'Big' '' 1000) ''
    Check 'unstreamed: a small scene passes' (Get-UnstreamedRefusal "$root\Mods" 'Big' 'small' 1000) ''
    Check 'unstreamed: a big scene with no manifest is refused' ((Get-UnstreamedRefusal "$root\Mods" 'Big' 'w1' 1000) -like 'scene guard: w1*no native_stream_w1.tsv*not starting') $true
    Put "$root\Mods\Big\native_stream_w1.tsv" "town_V1`tw1__town_V1__0000`n"
    Check 'unstreamed: a big scene with its manifest passes' (Get-UnstreamedRefusal "$root\Mods" 'Big' 'w1' 1000) ''
    Check 'unstreamed: the default limit lets a 5 kB scene through' (Get-UnstreamedRefusal "$root\Mods" 'Big' 'w1') ''
} finally {
    Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { Write-Output "test_scene_guard: $($script:bad) FAILED"; exit 1 }
Write-Output 'test_scene_guard: all pass'
exit 0
