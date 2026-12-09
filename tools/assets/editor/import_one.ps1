# Import one file into the Resource Browser's current folder: right-click its blank area > Import new asset > the Open
# dialog > (FBX) meshes only > Import. Prints the windows it saw.
param([int]$ProcessId, [string]$File, [int]$BlankX = 700, [int]$BlankY = 805, [string]$ZUp = "off", [int]$UnitIndex = 4, [string]$SkelAnims = "off", [string]$Meshes = "on", [string]$Physics = "off")
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$S\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
function W { powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action windows }
powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'Resource' -Type Button -Name '^Assets/$' | Out-Null
Start-Sleep -Milliseconds 600
powershell -ExecutionPolicy Bypass -File "$S\clickat.ps1" -X $BlankX -Y $BlankY -Right | Out-Null
Start-Sleep -Milliseconds 1200
$r = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Type MenuItem -Name '^Import new asset$'
"menu: $($r -join ' / ')"
$deadline = (Get-Date).AddSeconds(15)
do { Start-Sleep -Milliseconds 700; $w = W } until (($w -join "`n") -match '^Open ' -or (Get-Date) -gt $deadline)
if (($w -join "`n") -notmatch '(?m)^Open ') { "no Open dialog: $($w -join ' | ')"; exit 1 }
# the file name box (its edit is the [1148] pane, 451,882 in a 1278x798 dialog at 164,197)
$box = powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action dump -Within '^Open$' -Max 800 | Select-String "\[1148\]" | Select-Object -Last 1
if ($box -match "\] ([\d,]+),([\d,]+) ([\d,]+)x([\d,]+)") {
    $bx = [int]($Matches[1] -replace ',', '') + 40; $by = [int]($Matches[2] -replace ',', '') + 12
} else { $bx = 763; $by = 894 }
powershell -ExecutionPolicy Bypass -File "$S\clickat.ps1" -X $bx -Y $by | Out-Null
Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait("^a")
[System.Windows.Forms.SendKeys]::SendWait($File)
Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
$t0 = Get-Date
do {
    Start-Sleep -Milliseconds 800; $w = W; $j = $w -join "`n"
    $settled = ($j -notmatch '(?m)^(Open|Importing file) ') -and ((Get-Date) - $t0).TotalSeconds -gt 4
} until ($j -match 'Settings' -or $settled -or ((Get-Date) - $t0).TotalSeconds -gt 40)
"after open: $($w -join ' | ')"
if (($w -join "`n") -match 'FBX Import Settings') {
    powershell -ExecutionPolicy Bypass -File "$S\fbxsettings.ps1" -ProcessId $ProcessId -UnitIndex $UnitIndex -ZUp $ZUp -SkelAnims $SkelAnims -Meshes $Meshes -Physics $Physics
}
elseif (($w -join "`n") -match 'Settings') {
    "a settings dialog that is not the FBX one:"
    powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action dump -Within 'Settings' -Max 80
}
$deadline = (Get-Date).AddSeconds(60)
do { Start-Sleep -Milliseconds 1000; $w = W } until ((($w -join "`n") -notmatch 'Importing|Settings') -or (Get-Date) -gt $deadline)
"done: $($w -join ' | ')"



