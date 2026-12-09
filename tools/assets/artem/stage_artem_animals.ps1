# Stage the companion module CalradiaWorldEngineAnimals (R-127: Artem's deer, boar, wolf and bear, ArtemsHunts v1.2.0,
# used with the author's permission) into a Modules folder: the generated XML from the repo (companion/...), and his
# pack and sounds from the durable copy (C:\Users\tjgg2\cwe_asset_sources\artemshunts_1.2.0, outside the repo: the pack is
# 184 MB, over GitHub's file limit), each file checked against that copy's SHA-256 manifest.
#   stage_artem_animals.ps1 [-Modules <game>\Modules] [-Name CalradiaWorldEngineAnimals]
# A run loads it with run_autotest.ps1 -ExtraModules CalradiaWorldEngineAnimals (and set:wildlife_artem_animals=1).
param([string]$Modules = 'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules',
      [string]$Name = 'CalradiaWorldEngineAnimals',
      [string]$Durable = 'C:\Users\tjgg2\cwe_asset_sources\artemshunts_1.2.0')
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) '..\..\..')).Path
$src = Join-Path $repo "companion\CalradiaWorldEngineAnimals"
$dst = Join-Path $Modules $Name
if (-not (Test-Path (Join-Path $src 'SubModule.xml'))) { throw "no generated companion in $src (run make_artem_xml.py first)" }
$manifest = @{}
Get-Content (Join-Path $Durable 'manifest.tsv') | ForEach-Object { $f = $_ -split "`t"; $manifest[$f[0] -replace '^\./', '' -replace '/', '\'] = @([long]$f[1], $f[2]) }
New-Item -ItemType Directory -Force (Join-Path $dst 'ModuleData'), (Join-Path $dst 'AssetPackages'), (Join-Path $dst 'ModuleSounds') | Out-Null
Copy-Item (Join-Path $src 'SubModule.xml') $dst -Force
Copy-Item (Join-Path $src 'ModuleData\*') (Join-Path $dst 'ModuleData') -Force
$n = 0; $bytes = 0
foreach ($rel in @($manifest.Keys | Where-Object { $_ -like 'AssetPackages\*' -or $_ -like 'ModuleSounds\*' })) {
    $from = Join-Path $Durable $rel
    $to = Join-Path $dst $(if ($rel -like 'AssetPackages\*') { 'AssetPackages\cwe_artem_animals.tpac' } else { $rel })
    $want = $manifest[$rel]
    $hash = (Get-FileHash $from -Algorithm SHA256).Hash.ToLower()
    if ((Get-Item $from).Length -ne $want[0] -or $hash -ne $want[1]) { throw "durable copy changed: $rel" }
    if (-not ((Test-Path $to) -and (Get-Item $to).Length -eq $want[0])) { Copy-Item $from $to -Force }
    $n++; $bytes += $want[0]
}
"staged $Name in $dst : the generated XML, $n files from the durable copy ({0:N0} MB), all matching the manifest" -f ($bytes / 1MB)
