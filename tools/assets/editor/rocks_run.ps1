# The natural pilot's materials and meshes, in the open editor (its textures are already in the import module):
#   rocks_run.ps1 -ProcessId <editor> [-Only cwe_rock_moss,...]
# Per material: close stray editor windows, Create > Material in a subfolder of Assets with the name typed blind right
# after, then the name checked ON DISK (<name>_mtl.tpac, any folder); one retry; if it still fails, stop and
# report (the coordinator: no looping). Then its maps: the name searched (the search's single match opens its editor:
# closed again), the item selected, diffuse and normal picked, saved. Then the 11 FBX (unit m, Z-up off, physics on).
# Why a subfolder: Create opens an inline name box on the new item only when the item is in view. Overnight (13 items,
# rb2.png) it was, at the list's end; with ~150 items it lands out of view, no box opens, and the typed name goes to the
# list's type-ahead (it jumped to cwe_rock_lichen_boulder_d and Enter opened its Texture Editor: 2026-10-25 22:3x and
# 23:5x). In an empty folder the few new items stay in view. UIA reports the list as focused even while the box is open,
# so the name is typed blind and checked on disk.
# Set 2 (2026-11-05): -Bases <material bases> -Folder <AssetSources folder> -GeoPattern <geo name filter> run any set the same way.
param([int]$ProcessId, [string[]]$Only = @(), [switch]$MaterialsOnly,
      [string[]]$Bases = @('cwe_rock_lichen_boulder', 'cwe_rock_moss', 'cwe_rock_stone', 'cwe_rock_dry_boulder_a', 'cwe_rock_dry_boulder_b'),
      [string]$Folder = 'cwe_rocks', [string]$GeoPattern = 'cwe_rock_*_geo.tpac')
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$S\uia.ps1"
$assets = Join-Path $env:LOCALAPPDATA 'CWEEditorRoot\Modules\CWEAnimalImport\Assets'
Add-Type -AssemblyName System.Windows.Forms
function UIA([string[]]$a) { powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId @a }
function Close { powershell -ExecutionPolicy Bypass -File "$S\close_editors.ps1" -ProcessId $ProcessId | Select-Object -Last 1 }
function Search([string]$t) {
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Edit', '-Name', '^$', '-Index', '1') | Out-Null
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait("^a")
    if ($t) { [System.Windows.Forms.SendKeys]::SendWait($t) } else { [System.Windows.Forms.SendKeys]::SendWait("{DELETE}") }
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
    Start-Sleep -Milliseconds 1800
    Close | Out-Null
}
function MatFile([string]$name) { Get-ChildItem $assets -Recurse -File -Filter "${name}_mtl.tpac" -ErrorAction SilentlyContinue | Select-Object -First 1 }
function IntoFolder {
    # the subfolder for the materials: "New folder" in Assets (made here if missing; its name doesn't matter)
    Search ''
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Button', '-Name', '^Assets/$') | Out-Null
    Start-Sleep -Milliseconds 800
    if (-not (Test-Path (Join-Path $assets 'New folder'))) {
        powershell -ExecutionPolicy Bypass -File "$S\clickat.ps1" -X 922 -Y 640 -Right | Out-Null
        Start-Sleep -Milliseconds 1200
        UIA @('-Action', 'click', '-Type', 'MenuItem', '-Name', '^Create$') | Out-Null
        Start-Sleep -Milliseconds 1200
        UIA @('-Action', 'click', '-Type', 'MenuItem', '-Name', '^Folder$') | Out-Null
        Start-Sleep -Milliseconds 2000
        [System.Windows.Forms.SendKeys]::SendWait("{ESC}")
        Start-Sleep -Milliseconds 800
    }
    Search 'New folder'
    UIA @('-Action', 'dblclick', '-Within', 'Resource', '-Type', 'ListItem', '-Name', '^New folder$') | Out-Null
    Start-Sleep -Milliseconds 1500
    Close | Out-Null
    Search ''   # (the filter would hide the new material, and with it the name box)
    return [bool](UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'Button', '-Name', '^New folder/$', '-Max', '2'))
}
function CreateNamed([string]$name) {
    Close | Out-Null
    if (-not (IntoFolder)) { "could not open the materials' subfolder"; return $false }
    powershell -ExecutionPolicy Bypass -File "$S\clickat.ps1" -X 922 -Y 640 -Right | Out-Null
    Start-Sleep -Milliseconds 1200
    UIA @('-Action', 'click', '-Type', 'MenuItem', '-Name', '^Create$') | Out-Null
    Start-Sleep -Milliseconds 1200
    UIA @('-Action', 'click', '-Type', 'MenuItem', '-Name', '^Material$') | Out-Null
    Start-Sleep -Milliseconds 2000
    [System.Windows.Forms.SendKeys]::SendWait("^a")
    [System.Windows.Forms.SendKeys]::SendWait("$name{ENTER}")
    Start-Sleep -Milliseconds 2500
    return [bool](MatFile $name)
}
$mats = $Bases
foreach ($base in $mats) {
    if ($Only.Count -and $Only -notcontains $base) { continue }
    $name = "${base}_mat"
    if (-not (MatFile $name)) {
        $ok = CreateNamed $name
        if (-not $ok) { "${name}: not on disk after the first try (strays: $(@(Get-ChildItem $assets -Filter 'new_material*_mtl.tpac' -Recurse).Name -join ', ')); retrying"; $ok = CreateNamed $name }
        if (-not $ok) { "STOP: $name did not take its name in two tries; the strays: $(@(Get-ChildItem $assets -Filter 'new_material*_mtl.tpac').Name -join ', ')"; exit 3 }
        "${name}: created, on disk"
    } else { "${name}: already on disk" }
    Search $name
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'ListItem', '-Name', ("^" + [regex]::Escape($name) + "$")) | Out-Null
    Start-Sleep -Milliseconds 1500
    Close | Out-Null
    foreach ($pair in @(@("${base}_d", 'default_editor_texture_d'), @("${base}_n", 'default_editor_texture_n'))) {
        if (UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'Button', '-Name', ("^" + [regex]::Escape($pair[0]) + "$"), '-Max', '2')) { continue }
        powershell -ExecutionPolicy Bypass -File "$S\pickres.ps1" -ProcessId $ProcessId -Within 'Resource' -Current $pair[1] -Pick $pair[0] | Out-Null
        Close | Out-Null
    }
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Button', '-Name', '^Save$') | Out-Null
    Start-Sleep -Milliseconds 1500
    $set = @(UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'Button', '-Name', ("^(" + [regex]::Escape("${base}_d") + "|" + [regex]::Escape("${base}_n") + ")$"), '-Max', '4')).Count
    "${name}: $set of 2 maps set"
    if (-not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { "the editor exited"; exit 2 }
}
if ($MaterialsOnly) { 'materials done (meshes not imported: -MaterialsOnly)'; exit 0 }
Search ''
Close | Out-Null
$dir = Join-Path $env:LOCALAPPDATA "CWEEditorRoot\Modules\CWEAnimalImport\AssetSources\$Folder"
powershell -ExecutionPolicy Bypass -File "$S\import_batch.ps1" -ProcessId $ProcessId -Dir $dir -Filter '*.fbx' -UnitIndex 4 -ZUp off -SkelAnims off -Meshes on -Physics on |
    ForEach-Object { ($_ -split ' : ')[0] + ' : ' + ((($_ -split ' : ', 2)[1]) -replace 'done: .*', 'done') }
Close | Out-Null
"geo on disk: $(@(Get-ChildItem $assets -Recurse -Filter $GeoPattern).Count) of $(@(Get-ChildItem $dir -Filter '*.fbx').Count) FBX"
