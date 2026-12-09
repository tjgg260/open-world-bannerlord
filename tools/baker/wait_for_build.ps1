# Dot-source in a bake script and call Wait-ForBuild before each heavy step. Reads only: takes no ticket and no lock.
# It waits while a world build holds the builder's lock file (tools/handoff/world_build_full_world.ps1) and for free RAM.
function Wait-ForBuild([int]$FreeMb = 6000) {
    $lock = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaWorldEngineBuildLock\autotest.txt"
    while ((Test-Path $lock) -or (Get-Counter '\Memory\Available MBytes').CounterSamples[0].CookedValue -lt $FreeMb) {
        Start-Sleep -Seconds 30
    }
}
