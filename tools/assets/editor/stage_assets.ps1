# Copy assets' editor FBX into one folder of the import module's AssetSources, for import_batch.ps1. Copies only
# (nothing in the module is removed); an asset without its FBX is listed.
#   stage_assets.ps1 [-List buildings_import.txt] [-Folder cwe_buildings] [-Module CWEAnimalImport]
#   stage_assets.ps1 -List rocks_import.txt -Folder cwe_rocks -Src C:\Users\tjgg2\cwe_asset_sources\processed
# -Src: the FBX are <Src>\<name>\<name>.fbx (the natural pilot's processed outputs, outside the repo) instead of the
# repo's CalradiaWorldEngine\AssetSources\<name>\<name>.fbx; a list line "tex <base>" also copies <Src>\_textures\<base>_d.png
# and _n.png (import them, then makemat.ps1 <base>_mat, before the meshes).
param([string]$List = '', [string]$Folder = 'cwe_buildings', [string]$Module = 'CWEAnimalImport', [string]$Src = '')
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $List) { $List = Join-Path $here 'buildings_import.txt' } elseif (-not (Split-Path $List)) { $List = Join-Path $here $List }
$repo = Resolve-Path (Join-Path $here '..\..\..')
$dst = Join-Path $env:LOCALAPPDATA "CWEEditorRoot\Modules\$Module\AssetSources\$Folder"
New-Item -ItemType Directory -Force $dst | Out-Null
$n = 0; $t = 0
foreach ($line in Get-Content $List | Where-Object { $_.Trim() -and $_ -notmatch '^\s*#' } | ForEach-Object { $_.Trim() }) {
    if ($line -match '^tex\s+(\S+)$') {
        foreach ($sfx in '_d.png', '_n.png') {
            $p = Join-Path $Src "_textures\$($Matches[1])$sfx"
            if (Test-Path $p) { Copy-Item $p $dst -Force; $t++ } else { "missing: $p" }
        }
        continue
    }
    $srcFile = if ($Src) { Join-Path $Src "$line\$line.fbx" } else { Join-Path $repo "CalradiaWorldEngine\AssetSources\$line\$line.fbx" }
    if (-not (Test-Path $srcFile)) { "missing: $srcFile"; continue }
    Copy-Item $srcFile $dst -Force
    $n++
}
"staged $n FBX and $t textures in $dst"
