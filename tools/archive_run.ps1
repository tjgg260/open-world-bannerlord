# Keeps the proof of test runs: gzips a run folder's text (results, logs, crash / hang files, thread samples; no pictures, no
# dumps) into <ArchiveRoot>\<run folder name>\<file>.gz. %TEMP%\cwe_runs is not durable: ten runs of 14-15 Nov 2026 were gone
# on 22 Nov (Windows' own temp cleaning is the likely cause, not proven). Nothing is ever deleted here; a file already in the
# archive is left alone.
#   archive_run.ps1 -Run <folder>            one run (run_autotest.ps1 calls this when a run ends)
#   archive_run.ps1 -AllUnder <cwe_runs>     every run there not archived yet (folders younger than 2 minutes wait)
param([string]$Run = "", [string]$AllUnder = "", [string]$ArchiveRoot = "", [double]$StopAboveGb = 3)
$ErrorActionPreference = 'Stop'
if (-not $ArchiveRoot) { $ArchiveRoot = Join-Path $env:USERPROFILE 'cwe_run_archive' }

function Compress-Run([string]$folder) {
    $folder = (Get-Item $folder).FullName   # "..", a short 8.3 name: the files below are named from the full path
    $name = Split-Path $folder -Leaf
    $target = Join-Path $ArchiveRoot $name
    $n = 0
    foreach ($f in (Get-ChildItem $folder -File -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^(autotest_result|autotest_void|cwe_log|cwe_crash|cwe_hang|rgl_log.*|.*_threads)\.txt$|^machine_watch\.csv$' -and $_.Length -lt 200MB })) {
        $rel = $f.FullName.Substring($folder.TrimEnd('\').Length + 1)
        $dest = Join-Path $target ($rel + '.gz')
        if (Test-Path $dest) { continue }
        New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
        $part = $dest + '.part'
        $in = [System.IO.File]::Open($f.FullName, 'Open', 'Read', 'ReadWrite')
        try {
            $out = [System.IO.File]::Create($part)
            try {
                $gz = New-Object System.IO.Compression.GZipStream($out, [System.IO.Compression.CompressionMode]::Compress)
                try { $in.CopyTo($gz) } finally { $gz.Dispose() }
            } finally { $out.Dispose() }
        } finally { $in.Dispose() }
        Move-Item $part $dest
        (Get-Item $dest).LastWriteTime = $f.LastWriteTime
        $n++
    }
    return $n
}

if ($Run) {
    if (-not (Test-Path $Run)) { Write-Output "archive: no such run folder $Run"; exit 1 }
    Write-Output ("archive: {0} file(s) of {1} kept in {2}" -f (Compress-Run $Run), (Split-Path $Run -Leaf), $ArchiveRoot)
} elseif ($AllUnder) {
    $files = 0; $runs = 0
    foreach ($d in (Get-ChildItem $AllUnder -Directory | Where-Object { $_.Name -match '^\d{8}_\d{6}' -and $_.LastWriteTime -lt (Get-Date).AddMinutes(-2) } | Sort-Object Name)) {
        if (Test-Path $ArchiveRoot) {
            $have = (Get-ChildItem $ArchiveRoot -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
            if ($have -gt $StopAboveGb * 1GB) { Write-Output ("archive: stopped, {0:N2} GB held, limit {1} GB" -f ($have / 1GB), $StopAboveGb); break }
        }
        $k = Compress-Run $d.FullName
        if ($k) { $files += $k; $runs++ }
    }
    $total = (Get-ChildItem $ArchiveRoot -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    Write-Output ("archive: {0} file(s) of {1} run(s) added; {2:N1} MB in {3}" -f $files, $runs, ($total / 1MB), $ArchiveRoot)
} else { Write-Output 'archive: give -Run or -AllUnder'; exit 2 }
