# Click a resource field (a button showing its current value) and pick a resource by name in the editor's picker.
param([int]$ProcessId, [string]$Within, [string]$Current, [string]$Pick, [int]$Index = 0)
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$S\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
$r = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within $Within -Type Button -Name ("^" + [regex]::Escape($Current) + "$") -Index $Index
if ($LASTEXITCODE -ne 0) { "no field showing '$Current'"; exit 1 }
Start-Sleep -Milliseconds 1500
[System.Windows.Forms.SendKeys]::SendWait("^a")
[System.Windows.Forms.SendKeys]::SendWait($Pick)
Start-Sleep -Milliseconds 1800
$menu = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action dump -Within '^$' -Type Menu -Max 3 | Select-Object -First 1
if ($menu -match "\] ([\d,]+),([\d,]+) ") {
    $x = [int]($Matches[1] -replace ',', '') + 130; $y = [int]($Matches[2] -replace ',', '') + 160
    powershell -ExecutionPolicy Bypass -File "$S\clickat.ps1" -X $x -Y $y | Out-Null
} else { "no picker popup"; exit 1 }
Start-Sleep -Milliseconds 1500
$now = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action dump -Within $Within -Type Button -Name ("^" + [regex]::Escape($Pick) + "$") -Max 3
"picked: $($now -join ' / ')"
