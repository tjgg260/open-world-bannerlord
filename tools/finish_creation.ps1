# Free play stuck in character creation (explore.ps1 -New)? This finishes it from wherever it is: the choices made so
# far are kept, the rest take their defaults, and the world opens. The game checks every half second.
#   .\finish_creation.ps1 [-Module <name>]
# (.\snap.ps1 also works during creation: a screenshot plus which stage and menu the game is on.)
param([string]$Module = "CalradiaWorldEngine")

$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$folder = "$game\Modules\$Module\playtest"
if (-not (Get-Process Bannerlord -ErrorAction SilentlyContinue)) { Write-Host "Bannerlord is not running."; exit 1 }
New-Item -ItemType Directory -Force $folder | Out-Null
Set-Content "$folder\finish_creation.txt" (Get-Date -Format "yyyy-MM-dd HH:mm:ss")
for ($i = 0; $i -lt 20; $i++) {
    Start-Sleep -Milliseconds 250
    if (-not (Test-Path "$folder\finish_creation.txt")) { Write-Host "Character creation finished -- the world is opening."; exit 0 }
}
Remove-Item "$folder\finish_creation.txt" -ErrorAction SilentlyContinue
Write-Host "The game did not pick it up within 5 s (not in character creation, or not a free-play launch)."
exit 1
