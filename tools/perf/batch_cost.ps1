# What a batch of switched-on world systems costs (BRIEFS_LIVING_WORLD, the performance role).
#   .\tools\perf\batch_cost.ps1 -Batch "wildlife=1,weather_live=1,weather_effects=1" -Label weather_wildlife
#   .\tools\perf\batch_cost.ps1 -Batch "society_law=1" -Repeats 2          baseline / batch / baseline / batch
# Each launch is the living test with the "budget" probe (Gameplay/Tests/BudgetProbe.cs): once the start town is in, 30 s
# at its market and 30 s in the countryside 1.2 km out, both at a pinned hour; per spot the frame stats, people and
# animals, private memory, GCs and each world system's ms a frame. The baseline is the shipping profile as built; the
# batch is the same with set:key=value for every switch in -Batch. Then a table of the differences and the verdict:
# OVER BUDGET when a spot's mean frame rises more than -MaxFrameMs (1.0), its p90 more than 2x that, private memory more
# than -MaxMemoryMb (300), or one system costs more than -MaxSystemMs (0.5) a frame more than in the baseline.
# Machine noise between launches is large (30-80 % has been seen): the two runs go back to back on the same module
# copy, and -Repeats 2 alternates them (each launch ~5 min; one ticket of about 10 or 20 min).
param(
    [Parameter(Mandatory = $true)][string]$Batch,
    [string]$Label = "",
    [string]$Town = "town_EN1",
    [int]$Hour = 9,
    [int]$Repeats = 1,
    [string]$Module = "CalradiaWorldEngineRender2",
    [double]$MaxFrameMs = 1.0,
    [double]$MaxMemoryMb = 300,
    [double]$MaxSystemMs = 0.5,
    [switch]$NoBuild
)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$runner = Join-Path $repo "tools\run_autotest.ps1"
$project = Join-Path $repo "CalradiaWorldEngine\CalradiaWorldEngine.csproj"
if (-not $Label) { $Label = ($Batch -replace "[=,]", "_") }
$sets = @($Batch -split "," | Where-Object { $_ } | ForEach-Object { "set:" + $_.Trim() })
$base = "livingnew $Town 1 $Hour budget"
$withBatch = "$base " + ($sets -join " ")

function Invoke-Run([string]$mode, [bool]$build) {
    $args = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $runner, "-Mode", $mode, "-Naval", "-Module", $Module, "-TimeoutSeconds", "1200")
    if ($build) { $args += @("-Project", $project) }
    Write-Output "=== $(Get-Date -Format HH:mm:ss) $mode"
    $out = & powershell @args 2>&1 | ForEach-Object { "$_" }
    $saved = ($out | Where-Object { $_ -match "^saved logs: " } | Select-Object -Last 1) -replace "^saved logs: ", ""
    if (-not $saved -or -not (Test-Path "$saved\autotest_result.txt")) { Write-Output ($out | Select-Object -Last 15); throw "no result for: $mode" }
    $lines = Get-Content "$saved\autotest_result.txt" | Where-Object { $_ -match "budget: " } | ForEach-Object { $_ -replace "^.*?budget: ", "" }
    if (-not ($lines | Where-Object { $_ -eq "done" })) { Write-Output $lines; throw "the budget probe did not finish: $mode ($saved)" }
    return [pscustomobject]@{ Mode = $mode; Dir = $saved; Lines = $lines }
}

function Parse($run) {
    $r = @{}
    foreach ($spot in "town", "countryside") {
        $l = $run.Lines | Where-Object { $_ -like "${spot}: frame*" } | Select-Object -First 1
        $sys = $run.Lines | Where-Object { $_ -like "$spot systems:*" } | Select-Object -First 1
        $m = [regex]::Match($l, "mean ([\d.]+) ms, p50 ([\d.]+), p90 ([\d.]+), p99 ([\d.]+), worst ([\d.]+).*people (\d+), mounts (\d+), other animals (\d+); private (\d+) MB; GCs gen0 (\d+), gen2 (\d+); world systems ([\d.]+)")
        $systems = @{}
        if ($sys) { foreach ($p in ($sys -replace "^.*systems: ", "") -split ", ") { $f = $p -split " "; if ($f.Count -ge 2) { $systems[$f[0]] = [double]$f[1] } } }
        $r[$spot] = [pscustomobject]@{
            Mean = [double]$m.Groups[1].Value; P90 = [double]$m.Groups[3].Value; P99 = [double]$m.Groups[4].Value; Worst = [double]$m.Groups[5].Value
            People = [int]$m.Groups[6].Value; Mounts = [int]$m.Groups[7].Value; Animals = [int]$m.Groups[8].Value; Mb = [int]$m.Groups[9].Value
            Gen2 = [int]$m.Groups[11].Value; Ours = [double]$m.Groups[12].Value; Systems = $systems
        }
    }
    return $r
}

$baseRuns = @(); $batchRuns = @()
$build = -not $NoBuild
for ($i = 0; $i -lt $Repeats; $i++) {
    $baseRuns += Parse (Invoke-Run $base $build); $build = $false
    $batchRuns += Parse (Invoke-Run $withBatch $false)
}

function Avg($runs, $spot, $field) { ($runs | ForEach-Object { $_[$spot].$field } | Measure-Object -Average).Average }
$report = @("batch cost: $Label -- $Batch ($Repeats x baseline / batch, $Town at ${Hour}:00, module $Module, $(Get-Date -Format 'yyyy-MM-dd HH:mm'))")
$over = @()
foreach ($spot in "town", "countryside") {
    $d = [ordered]@{}
    foreach ($f in "Mean", "P90", "P99", "Worst", "People", "Animals", "Mb", "Gen2", "Ours") {
        $a = Avg $baseRuns $spot $f; $b = Avg $batchRuns $spot $f
        $d[$f] = "{0:N1} -> {1:N1} ({2:+0.0;-0.0})" -f $a, $b, ($b - $a)
    }
    $report += "  ${spot}: frame mean $($d.Mean) ms, p90 $($d.P90), p99 $($d.P99), worst $($d.Worst); people $($d.People), animals $($d.Animals); " +
               "private $($d.Mb) MB; gen2 GCs $($d.Gen2); world systems $($d.Ours) ms"
    $dMean = (Avg $batchRuns $spot "Mean") - (Avg $baseRuns $spot "Mean")
    $dP90 = (Avg $batchRuns $spot "P90") - (Avg $baseRuns $spot "P90")
    $dMb = (Avg $batchRuns $spot "Mb") - (Avg $baseRuns $spot "Mb")
    if ($dMean -gt $MaxFrameMs) { $over += "$spot mean frame +$('{0:N1}' -f $dMean) ms" }
    if ($dP90 -gt 2 * $MaxFrameMs) { $over += "$spot p90 +$('{0:N1}' -f $dP90) ms" }
    if ($dMb -gt $MaxMemoryMb) { $over += "$spot private memory +$('{0:N0}' -f $dMb) MB" }
    $names = @($batchRuns | ForEach-Object { $_[$spot].Systems.Keys }) | Select-Object -Unique
    $grew = foreach ($n in $names) {
        $a = ($baseRuns | ForEach-Object { if ($_[$spot].Systems.ContainsKey($n)) { $_[$spot].Systems[$n] } else { 0 } } | Measure-Object -Average).Average
        $b = ($batchRuns | ForEach-Object { if ($_[$spot].Systems.ContainsKey($n)) { $_[$spot].Systems[$n] } else { 0 } } | Measure-Object -Average).Average
        [pscustomobject]@{ Name = $n; Base = $a; Batch = $b; Delta = $b - $a }
    }
    $top = $grew | Sort-Object Delta -Descending | Select-Object -First 6
    $report += "    systems that grew: " + (($top | ForEach-Object { "{0} {1:N2} -> {2:N2}" -f $_.Name, $_.Base, $_.Batch }) -join ", ")
    foreach ($g in $grew) { if ($g.Delta -gt $MaxSystemMs) { $over += "$spot $($g.Name) +$('{0:N2}' -f $g.Delta) ms a frame" } }
}
if ($over.Count -eq 0) { $report += "  verdict: within budget (frame +$MaxFrameMs ms, p90 +$(2 * $MaxFrameMs), memory +$MaxMemoryMb MB, one system +$MaxSystemMs ms)" }
else { $report += "  verdict: OVER BUDGET -- " + ($over -join "; ") }
$report += "  runs: $($baseRuns.Count) baseline, $($batchRuns.Count) batch (logs under %TEMP%\cwe_runs)"
$report | ForEach-Object { Write-Output $_ }
$outDir = Join-Path $repo "tools\perf\results"
New-Item -ItemType Directory -Force $outDir | Out-Null
$report | Set-Content -Encoding utf8 (Join-Path $outDir ("batch_{0}_{1}.txt" -f (Get-Date -Format "yyyyMMdd_HHmm"), $Label))
