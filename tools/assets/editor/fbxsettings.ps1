# Fill the open "FBX Import Settings" dialog and press Import: the unit (None, mm, dm, cm, m: index), Z-up on/off,
# meshes on, skeletons/animations/physics as asked. The check boxes in order (2026-10-25): 0 Convert to Z-up, 1 Remove
# physics shape type name, 2 Import meshes, 3 Order polygons by 2nd UV, 4 Import skeletons, 5 Import skeletal
# animations, 6 Import morph animations, 7 Import physics shapes (the bo_<name> objects).
param([int]$ProcessId, [int]$UnitIndex = 4, [string]$ZUp = "off", [string]$Skeletons = "off", [string]$SkelAnims = "off", [string]$Meshes = "on", [string]$Physics = "off")
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$S\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
$t0 = Get-Date
do { Start-Sleep -Milliseconds 700; $w = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action windows } until (($w -join ' ') -match 'FBX Import Settings' -or ((Get-Date) - $t0).TotalSeconds -gt 25)
if (($w -join ' ') -notmatch 'FBX Import Settings') { "no settings dialog"; exit 1 }
powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'FBX Import Settings' -Type ComboBox -Name '^$' -Index 0 | Out-Null
Start-Sleep -Milliseconds 700
[System.Windows.Forms.SendKeys]::SendWait("{HOME}")
for ($k = 0; $k -lt $UnitIndex; $k++) { Start-Sleep -Milliseconds 150; [System.Windows.Forms.SendKeys]::SendWait("{DOWN}") }
Start-Sleep -Milliseconds 300
[System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
Start-Sleep -Milliseconds 700
$set = @{ 0 = $ZUp; 2 = $Meshes; 4 = $Skeletons; 5 = $SkelAnims; 6 = "off"; 7 = $Physics }
foreach ($i in 0, 2, 4, 5, 6, 7) { $r = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action $set[$i] -Within 'FBX Import Settings' -Type CheckBox -Name '^$' -Index $i; "box $i -> $($r[-1])" }
powershell -ExecutionPolicy Bypass -File "$S\capscreen.ps1" -Out "$env:LOCALAPPDATA\CWEEditorSession\fbx_last.png" -X 1040 -Y 530 -W 480 -H 560 -Scale 0.7 | Out-Null
powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action invoke -Within 'FBX Import Settings' -Type Button -Name '^Import$' | Select-Object -Last 1
$t0 = Get-Date
do { Start-Sleep -Milliseconds 1000; $w = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action windows } until ((($w -join ' ') -notmatch 'Importing|Settings') -or ((Get-Date) - $t0).TotalSeconds -gt 90)
"done"

