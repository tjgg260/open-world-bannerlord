# Download the Poly Haven pilot (polyhaven_pilot.tsv: CC0, 28 files, about 362 MB) into
# C:\Users\tjgg2\cwe_asset_sources\polyhaven\<asset>\, one folder per asset, outside the repo. Only the listed
# https://dl.polyhaven.org/ URLs; each file lands as .part and is kept only if its size is the listed one; a file
# already there at that size is skipped. Writes manifest.tsv (file, bytes, SHA256) per asset. Nothing is run from
# these folders: the files are data, read by our own scripts (make_rock.py, make_ground.py) by path.
#   fetch_polyhaven.ps1 [-Root C:\Users\tjgg2\cwe_asset_sources\polyhaven] [-Only boulder_01,...] [-List polyhaven_set2.tsv]
param([string]$Root = 'C:\Users\tjgg2\cwe_asset_sources\polyhaven', [string[]]$Only = @(), [string]$List = 'polyhaven_pilot.tsv')
$list = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) $List
$rows = Get-Content $list | Where-Object { $_ -and $_ -notmatch '^#' -and $_ -notmatch '^asset\t' } | ForEach-Object {
    $f = $_ -split "`t"; [pscustomobject]@{ Asset = $f[0]; Map = $f[3]; Bytes = [long]$f[4]; Url = $f[5] }
}
$ProgressPreference = 'SilentlyContinue'
$got = 0; $skipped = 0; $bad = 0; $total = 0
foreach ($r in $rows) {
    if ($Only.Count -and $Only -notcontains $r.Asset) { continue }
    if ($r.Url -notmatch '^https://dl\.polyhaven\.org/file/ph-assets/') { "refused (not a Poly Haven asset URL): $($r.Url)"; $bad++; continue }
    $dir = Join-Path $Root $r.Asset
    New-Item -ItemType Directory -Force $dir | Out-Null
    $dst = Join-Path $dir ([IO.Path]::GetFileName(([uri]$r.Url).AbsolutePath))
    if ((Test-Path $dst) -and (Get-Item $dst).Length -eq $r.Bytes) { $skipped++; continue }
    $part = "$dst.part"
    try { Invoke-WebRequest -Uri $r.Url -OutFile $part -UseBasicParsing -TimeoutSec 600 } catch { "FAILED $($r.Url): $($_.Exception.Message)"; $bad++; continue }
    $len = (Get-Item $part).Length
    if ($len -ne $r.Bytes) { "SIZE MISMATCH $($r.Url): $len bytes, listed $($r.Bytes); kept as $part"; $bad++; continue }
    Move-Item $part $dst -Force
    $got++; $total += $len
    "{0} ({1:N1} MB)" -f $dst, ($len / 1MB)
}
foreach ($a in ($rows | Select-Object -ExpandProperty Asset -Unique)) {
    $dir = Join-Path $Root $a
    if (-not (Test-Path $dir)) { continue }
    Get-ChildItem $dir -File | Where-Object { $_.Extension -ne '.part' -and $_.Name -ne 'manifest.tsv' } | ForEach-Object { "{0}`t{1}`t{2}" -f $_.Name, $_.Length, (Get-FileHash $_.FullName -Algorithm SHA256).Hash } | Set-Content (Join-Path $dir 'manifest.tsv') -Encoding UTF8
}
"downloaded $got ({0:N1} MB), already there $skipped, problems $bad" -f ($total / 1MB)
