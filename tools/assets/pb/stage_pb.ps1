# Stage the companion module CalradiaWorldEnginePB (R-139: Persistent Bannerlord 1.8.0 pieces, used with the PB team's
# permission) into a Modules folder: the generated text from the repo (companion\CalradiaWorldEnginePB), and the packs
# from the durable copy (C:\Users\tjgg2\cwe_fb2\ext_persistent\pb_1.8.0, outside the repo: 205 MB of packs), each file
# checked against companion\CalradiaWorldEnginePB\pb_binaries.tsv (SHA-256). Sounds and music only on request.
#   stage_pb.ps1 [-Modules <game>\Modules] [-Name CalradiaWorldEnginePB] [-Sounds] [-Music]
# Never stage into a module a game is running from. Nothing PB here is placed or loaded until an owner turns it on.
param([string]$Modules = 'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules',
      [string]$Name = 'CalradiaWorldEnginePB',
      [string]$Durable = 'C:\Users\tjgg2\cwe_fb2\ext_persistent\pb_1.8.0',
      [string]$TunesDurable = 'C:\Users\tjgg2\cwe_fb2\ext_persistent\pb_r141_music',
      [switch]$Sounds, [switch]$Music)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) '..\..\..')).Path
$src = Join-Path $repo 'companion\CalradiaWorldEnginePB'
$dst = Join-Path $Modules $Name
if (-not (Test-Path (Join-Path $src 'SubModule.xml'))) { throw "no generated companion in $src (run pb_catalogue.py, then pb_module.py)" }
if (Get-Process -Name 'Bannerlord*' -ErrorAction SilentlyContinue) { throw 'a game is running: stage when it has closed' }
New-Item -ItemType Directory -Force $dst | Out-Null
foreach ($d in 'Prefabs', 'ModuleData', 'Atmospheres', 'Music') {
    $t = Join-Path $dst $d
    if (Test-Path $t) { Remove-Item -Recurse -Force $t }
    Copy-Item -Recurse (Join-Path $src $d) $t
}
Copy-Item (Join-Path $src 'SubModule.xml') $dst -Force
Copy-Item (Join-Path $src 'README.md') $dst -Force
$n = 0; $bytes = 0
foreach ($line in (Get-Content (Join-Path $src 'pb_binaries.tsv') | Select-Object -Skip 1)) {
    $f = $line -split "`t"
    $rel = $f[0]; $to = $f[1]
    if ($to -eq '-') { continue }
    if ($rel -like 'ModuleSounds/*' -and -not $Sounds) { continue }
    if ($rel -like 'ModuleData/Music/*' -and -not $Music) { continue }
    $from = Join-Path $Durable ($rel -replace '/', '\')
    $target = Join-Path $dst ($to -replace '/', '\')
    $hash = (Get-FileHash -LiteralPath $from -Algorithm SHA256).Hash.ToLower()
    if ((Get-Item -LiteralPath $from).Length -ne [long]$f[2] -or $hash -ne $f[3]) { throw "durable copy changed: $rel" }
    New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
    if (-not ((Test-Path -LiteralPath $target) -and (Get-Item -LiteralPath $target).Length -eq [long]$f[2])) { Copy-Item -LiteralPath $from $target -Force }
    $n++; $bytes += [long]$f[2]
}
# R-141: the rendered tunes (tools/assets/pb/pb_music.py), checked against pb_music.tsv, into Music\PC (PSAI: travel) and
# ModuleSounds\pb_music (the tavern and hall musicians' module sounds). Only with -Music.
if ($Music) {
    foreach ($line in (Get-Content (Join-Path $src 'pb_music.tsv') | Select-Object -Skip 1)) {
        $f = $line -split "`t"
        $from = Join-Path $TunesDurable ($f[1] -replace '/', '\')
        $hash = (Get-FileHash -LiteralPath $from -Algorithm SHA256).Hash.ToLower()
        if ((Get-Item -LiteralPath $from).Length -ne [long]$f[3] -or $hash -ne $f[4]) { throw "rendered tune changed: $($f[1]) (re-run pb_music.py)" }
        $leaf = Split-Path -Leaf $from
        foreach ($to in (Join-Path $dst "Music\PC\$leaf"), (Join-Path $dst "ModuleSounds\pb_music\$leaf")) {
            New-Item -ItemType Directory -Force (Split-Path -Parent $to) | Out-Null
            Copy-Item -LiteralPath $from $to -Force
        }
        $n++; $bytes += [long]$f[3]
    }
}
"staged $Name in $dst : the generated text, $n files from the durable copy ({0:N0} MB), all matching pb_binaries.tsv" -f ($bytes / 1MB)
