# Reimport an FBX of the Resource Browser's current folder with settings (fbxsettings.ps1's).
param([int]$ProcessId, [string]$Item, [int]$UnitIndex = 4, [string]$ZUp = "off", [string]$Skeletons = "off", [string]$SkelAnims = "off")
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$S\uia.ps1"
$r = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action rightclick -Within 'Resource' -Type ListItem -Name ("^" + [regex]::Escape($Item) + "$")
if ($LASTEXITCODE -ne 0) { "no item $Item"; exit 1 }
Start-Sleep -Milliseconds 1200
$r = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Type MenuItem -Name ("^Reimport " + [regex]::Escape($Item) + " with settings")
"menu: $($r -join ' / ')"
powershell -ExecutionPolicy Bypass -File "$S\fbxsettings.ps1" -ProcessId $ProcessId -UnitIndex $UnitIndex -ZUp $ZUp -Skeletons $Skeletons -SkelAnims $SkelAnims
