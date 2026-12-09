# Create a material in the Resource Browser's current folder, name it, set its diffuse (and normal) map, save it.
param([int]$ProcessId, [string]$Name, [string]$Diffuse, [string]$Normal, [int]$BlankX = 700, [int]$BlankY = 805)
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$S\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'Resource' -Type Button -Name '^Assets/$' | Out-Null
Start-Sleep -Milliseconds 600
powershell -ExecutionPolicy Bypass -File "$S\clickat.ps1" -X $BlankX -Y $BlankY -Right | Out-Null
Start-Sleep -Milliseconds 1200
powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Type MenuItem -Name '^Create$' | Out-Null
Start-Sleep -Milliseconds 1200
$r = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Type MenuItem -Name '^Material$'
if ($LASTEXITCODE -ne 0) { "no Create > Material"; exit 1 }
Start-Sleep -Milliseconds 2000
[System.Windows.Forms.SendKeys]::SendWait("^a")
[System.Windows.Forms.SendKeys]::SendWait("$Name{ENTER}")
Start-Sleep -Milliseconds 2000
$r = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'Resource' -Type ListItem -Name ("^" + [regex]::Escape($Name) + "$")
if ($LASTEXITCODE -ne 0) { "the material did not take the name $Name"; exit 1 }
Start-Sleep -Milliseconds 1500
powershell -ExecutionPolicy Bypass -File "$S\pickres.ps1" -ProcessId $ProcessId -Within 'Resource' -Current 'default_editor_texture_d' -Pick $Diffuse
$n = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action dump -Within 'Resource' -Type Button -Name ("^" + [regex]::Escape($Normal) + "$") -Max 2
if (-not $n) { powershell -ExecutionPolicy Bypass -File "$S\pickres.ps1" -ProcessId $ProcessId -Within 'Resource' -Current 'default_editor_texture_n' -Pick $Normal }
else { "normal map already $Normal" }
powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'Resource' -Type Button -Name '^Save$' | Select-Object -Last 1
