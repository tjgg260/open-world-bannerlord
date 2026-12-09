# The game's vanilla shader pack and the editor root (coordinator, 2026-11-11).
#
# 2026-11-06 22:25 an editor session deleted <game>\Shaders\D3D11\compressed_shader_cache.sack (1,568,068,268 B, the
# v1.5.6 pack): CWEEditorRoot\Shaders was a junction to the game's Shaders, and the v1.4.8 editor found the 1.5.6 pack
# "old" and deleted it through the junction. Every game start after it compiled shaders at first sight (the user's
# 11.9 s freeze and the camera-turn stutters of 11-10). Restored 11-10 21:55 from the user's backup.
#
#   shader_pack_guard.ps1 -Check      exit 0 when the game's pack is there at its size and the run-time shader cache is
#                                     not older than the pack, else 1
#   shader_pack_guard.ps1 -Restore    put the pack back from the backup when it is missing or the wrong size (SHA-256
#                                     checked), then move the run-time shader cache aside (see below)
#   shader_pack_guard.ps1 -ClearCore  move the run-time shader cache aside (renamed, never deleted)
#   shader_pack_guard.ps1 -FixRoot    make the root's Shaders a real folder: Sources a junction to the game's, the two
#                                     headers copied, D3D11 the editor's own (empty) folder -- never the game's D3D11
#
# The run-time shader cache (2026-11-11): ProgramData\Mount and Blade II Bannerlord\Shaders\CoreShaders holds the
# permutations the engine compiled itself (numbered <n>{v,p,c}.sacx plus shader_mapping.bin, raw DXBC, no source hash).
# Compiled while the pack was missing (11-10 20:50..21:52, 737 files), it sat beside the restored pack and every world
# load after 11-10 21:55 lost the GPU ~8 s after the mission screen (nvlddmkm 153, "d3d_device_context_->Map at
# rglGPU_device::lock_texture Failed"). With the folder moved aside the same load passed and the engine compiled only
# the 2 permutations the pack lacks. So: whenever the pack changes (a restore, a game update), the cache goes aside
# before the next start. -Check calls a cache stale when any file in it is older than the pack's creation time (a
# restore or an update creates the pack anew; a copy keeps the old write time, so write times can't tell).
#
# -Game / -Root / -Backup / -Cache / -Size / -TestNoGameCheck are for tests on scratch folders; the defaults are the real ones.
# The pack's size and its backup follow the installed game version (bin\Win64_Shipping_Client\Version.xml): the v1.5.7
# update (Steam, 2026-11-14) brought a new pack, and the v1.5.6 one restored over it would break the game. An unknown
# version: -Check reports it, -Restore refuses (add the version to $Packs first).
param([switch]$Check, [switch]$Restore, [switch]$FixRoot, [switch]$ClearCore,
      [string]$Game = 'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord',
      [string]$Root = (Join-Path $env:LOCALAPPDATA 'CWEEditorRoot'),
      [string]$Backup = '',
      [string]$Cache = 'C:\ProgramData\Mount and Blade II Bannerlord\Shaders',
      [long]$Size = 0, [switch]$TestNoGameCheck)

$Packs = @{
    'v1.5.6' = @(1568068268, 'C:\Users\tjgg2\BannerlordBackup_v156_1104_code\compressed_shader_cache_v156.sack')
    'v1.5.7' = @(1568268676, 'C:\Users\tjgg2\Bannerlord_v157_code\compressed_shader_cache_v157.sack')   # port-157 lane, 11-14
}
$version = ''
$vx = Join-Path $Game 'bin\Win64_Shipping_Client\Version.xml'
if (Test-Path -LiteralPath $vx) { $m = [regex]::Match((Get-Content -LiteralPath $vx -Raw), 'Singleplayer Value="([^"]+)"'); if ($m.Success) { $version = $m.Groups[1].Value } }
if ($Size -eq 0 -and $Packs.ContainsKey($version)) { $Size = $Packs[$version][0] }
if ($Backup -eq '' -and $Packs.ContainsKey($version)) { $Backup = $Packs[$version][1] }
if ($Size -eq 0 -and ($Check -or $Restore)) { "UNKNOWN GAME VERSION '$version' ($vx): no shader pack size for it; add it to `$Packs in $PSCommandPath"; exit 6 }

$pack = Join-Path $Game 'Shaders\D3D11\compressed_shader_cache.sack'
$core = Join-Path $Cache 'CoreShaders'

function Pack-Ok { (Test-Path -LiteralPath $pack) -and ((Get-Item -LiteralPath $pack).Length -eq $Size) }

# the run-time cache's files older than the pack's creation (compiled for another pack, or for none)
function Core-Stale {
    if (-not (Test-Path -LiteralPath $core) -or -not (Test-Path -LiteralPath $pack)) { return @() }
    $born = (Get-Item -LiteralPath $pack).CreationTime
    @(Get-ChildItem -LiteralPath $core -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -lt $born })
}

function Core-Aside([string]$why) {
    if (-not (Test-Path -LiteralPath $core)) { "run-time shader cache: none at $core"; return $true }
    if (-not $TestNoGameCheck -and (Get-Process Bannerlord -ErrorAction SilentlyContinue)) { "a Bannerlord process is running: the run-time shader cache stays for now"; return $false }
    $n = @(Get-ChildItem -LiteralPath $core -Recurse -File -ErrorAction SilentlyContinue).Count
    $to = 'CoreShaders.aside_' + (Get-Date -Format 'yyyyMMdd_HHmmss')
    Rename-Item -LiteralPath $core -NewName $to
    if (Test-Path -LiteralPath $core) { "COULD NOT MOVE the run-time shader cache aside ($core)"; return $false }
    "run-time shader cache moved aside ($why): $n files -> $(Join-Path $Cache $to); the engine rebuilds what the pack lacks"
    return $true
}

if ($Check) {
    if (-not (Pack-Ok)) {
        $have = if (Test-Path -LiteralPath $pack) { '{0} B' -f (Get-Item -LiteralPath $pack).Length } else { 'missing' }
        "SHADER PACK NOT OK: $pack is $have (want $Size B). Restore it first: shader_pack_guard.ps1 -Restore (copies $Backup)"
        exit 1
    }
    $old = Core-Stale
    if ($old.Count -gt 0) {
        "RUN-TIME SHADER CACHE OLDER THAN THE PACK: $($old.Count) files in $core predate the pack ($((Get-Item -LiteralPath $pack).CreationTime)). A world load with it loses the GPU. Run shader_pack_guard.ps1 -ClearCore first."
        exit 1
    }
    "shader pack ok: $pack ($Size B); run-time shader cache not older than the pack"
    exit 0
}

if ($ClearCore) {
    $r = Core-Aside 'asked for'
    $r | Where-Object { $_ -is [string] }
    if ($r -contains $false) { exit 2 }
    exit 0
}

if ($Restore) {
    if (Pack-Ok) { "shader pack ok: nothing to restore"; exit 0 }
    if (-not $TestNoGameCheck -and (Get-Process Bannerlord -ErrorAction SilentlyContinue)) { "a Bannerlord process is running (the editor or the game): not restoring now"; exit 2 }
    if (-not (Test-Path -LiteralPath $Backup) -or (Get-Item -LiteralPath $Backup).Length -ne $Size) { "THE BACKUP IS NOT USABLE: $Backup"; exit 3 }
    New-Item -ItemType Directory -Force (Split-Path $pack) | Out-Null
    if (Test-Path -LiteralPath $pack) { Move-Item -LiteralPath $pack -Destination ($pack + '.wrong_' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }
    Copy-Item -LiteralPath $Backup -Destination $pack
    $a = (Get-FileHash -LiteralPath $Backup -Algorithm SHA256).Hash
    $b = (Get-FileHash -LiteralPath $pack -Algorithm SHA256).Hash
    if ($a -ne $b) { "RESTORE FAILED: the copy's SHA-256 differs from the backup"; exit 4 }
    "SHADER PACK RESTORED from $Backup ($Size B, SHA-256 $($b.Substring(0, 16))...) -- tell the coordinator"
    $r = Core-Aside 'the pack was restored'
    $r | Where-Object { $_ -is [string] }
    if ($r -contains $false) { "MOVE THE RUN-TIME SHADER CACHE ASIDE BEFORE THE NEXT START: shader_pack_guard.ps1 -ClearCore"; exit 5 }
    exit 0
}

if ($FixRoot) {
    $rs = Join-Path $Root 'Shaders'
    $it = Get-Item -LiteralPath $rs -Force -ErrorAction SilentlyContinue
    if ($it -and $it.LinkType -eq 'Junction') {
        # rmdir without /s on a junction drops the link, never the target (as editor_root_native.ps1 does)
        cmd /c rmdir "$rs" | Out-Null
        if (Test-Path -LiteralPath $rs) { "could not remove the Shaders junction at $rs"; exit 1 }
        "the root's Shaders junction removed (the game's folder untouched)"
    }
    New-Item -ItemType Directory -Force $rs | Out-Null
    New-Item -ItemType Directory -Force (Join-Path $rs 'D3D11') | Out-Null
    $src = Join-Path $rs 'Sources'
    if (-not (Test-Path -LiteralPath $src)) { New-Item -ItemType Junction -Path $src -Target (Join-Path $Game 'Shaders\Sources') | Out-Null }
    foreach ($f in Get-ChildItem -LiteralPath (Join-Path $Game 'Shaders') -File -ErrorAction SilentlyContinue) {
        Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $rs $f.Name) -Force
    }
    $d3d = Get-Item -LiteralPath (Join-Path $rs 'D3D11') -Force
    if ($d3d.LinkType) { "THE ROOT'S D3D11 IS A LINK: refusing"; exit 1 }
    "root Shaders is a real folder: Sources -> the game's, D3D11 the editor's own, headers copied"
    exit 0
}

'use -Check, -Restore or -FixRoot'
exit 1
