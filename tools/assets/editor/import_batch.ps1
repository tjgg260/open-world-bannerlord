# Import every FBX of a folder (or the files named) into the Resource Browser's Assets folder, one by one with
# import_one.ps1 and the same settings; an asset already listed under the file's name is skipped. The right-click goes to
# the list's blank strip right of its last column (922,640), clear of the items.
#   import_batch.ps1 -ProcessId <editor> -Dir <folder> [-Filter *_2h.fbx] [-UnitIndex 3 -ZUp on -SkelAnims on -Meshes off]
#   buildings (engine-space FBX): -UnitIndex 4 -ZUp off -SkelAnims off -Meshes on -Physics on
param([int]$ProcessId, [string]$Dir, [string]$Filter = '*.fbx', [int]$UnitIndex = 3, [string]$ZUp = 'on', [string]$SkelAnims = 'on', [string]$Meshes = 'off', [string]$Physics = 'off', [int]$BlankX = 922, [int]$BlankY = 640)
$SP = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$SP\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
function UIA([string[]]$a) { powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId @a }
$files = @(Get-ChildItem $Dir -Filter $Filter -File | Sort-Object Name)
"importing $($files.Count) files from $Dir"
$k = 0
foreach ($f in $files) {
    $k++
    $n = [IO.Path]::GetFileNameWithoutExtension($f.Name)
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Edit', '-Name', '^$', '-Index', '1') | Out-Null
    Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait("^a$n{ENTER}")
    Start-Sleep -Milliseconds 1500
    if (UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'ListItem', '-Name', "^$n$", '-Max', '2')) { "[$k/$($files.Count)] $n : already imported"; continue }
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Edit', '-Name', '^$', '-Index', '1') | Out-Null
    [System.Windows.Forms.SendKeys]::SendWait("^a{DELETE}{ENTER}")
    Start-Sleep -Milliseconds 1200
    $r = powershell -ExecutionPolicy Bypass -File "$SP\import_one.ps1" -ProcessId $ProcessId -File $f.FullName -UnitIndex $UnitIndex -ZUp $ZUp -SkelAnims $SkelAnims -Meshes $Meshes -Physics $Physics -BlankX $BlankX -BlankY $BlankY
    "[$k/$($files.Count)] $n : $(($r | Select-Object -Last 1))"
    if (-not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { "the editor exited"; exit 2 }
}
