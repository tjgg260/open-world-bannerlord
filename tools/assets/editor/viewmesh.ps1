# Set the Model Viewer's selected mesh entity to a mesh by name and capture the viewport.
param([int]$ProcessId, [string]$Mesh, [string]$Current, [string]$Out)
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$S\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'Model' -Type Button -Name "^$Current$" | Out-Null
Start-Sleep -Milliseconds 1500
[System.Windows.Forms.SendKeys]::SendWait("^a")
[System.Windows.Forms.SendKeys]::SendWait($Mesh)
Start-Sleep -Milliseconds 1500
$menu = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action dump -Within '^$' -Type Menu -Max 3 | Select-Object -First 1
if ($menu -match "\] ([\d,]+),([\d,]+) ") {
    $x = [int]($Matches[1] -replace ',', '') + 130; $y = [int]($Matches[2] -replace ',', '') + 160
    powershell -ExecutionPolicy Bypass -File "$S\clickat.ps1" -X $x -Y $y | Out-Null
} else { "no picker popup"; exit 1 }
Start-Sleep -Milliseconds 2500
powershell -ExecutionPolicy Bypass -File "$S\capscreen.ps1" -Out $Out -X 440 -Y 160 -W 520 -H 700 -Scale 0.9 | Out-Null
"shown $Mesh"
