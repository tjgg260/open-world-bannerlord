# Make the clip entries of the 50 moves of AssetSources/cwe_anims_combat (jog, sprint, leans, limps, strafes, turns,
# dodges, shield punch, starts, stops, changes of pace) in the Resource Browser's Assets folder of the import module:
# each entry has the move's name (the names AnimData/ModuleData/action_sets.xml uses) and plays the animation
# <move>_anim (the FBX is imported from a copy of that name, so clip and animation never share a name), its whole length
# (tools/anim/previews/clips.txt), with the values of the native clip it stands in for. Those values come
# from move_clip_refs.tsv (reference clip, then "Field=value;..." and the flags to tick), written from clipdump.ps1 on
# each reference before the run; a move whose reference has no row is reported and skipped.
param([int]$ProcessId, [string[]]$Only = @(), [switch]$Refill)
$SP = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$SP\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
$repo = Resolve-Path "$SP\..\..\.."
# the native clip each move stands in for (the slot it takes in the derived sets, or the nearest one-shot for the
# moves code plays: a side stagger for the dodges, the forward stagger for the starts, stops and changes of pace)
function RefFor([string]$m) {
    if ($m -eq 'cwe_shield_punch') { return 'hand_shield_bash' }
    if ($m -match '^cwe_dodge_sidestep_(left|right)$') { return "stagger_$($Matches[1])" }
    if ($m -match '^cwe_strafe_run_(left|right)$') { return "run_$($Matches[1])_unarmed" }
    if ($m -match '^cwe_turn_in_place_') { return 'turn_unarmed' }
    if ($m -match '^cwe_limp_walk_') { return 'walk_forward_unarmed' }
    if ($m -match '^cwe_limp_run') { return 'run_forward_unarmed' }
    if ($m -match '^cwe_(jog|sprint)_(forward|lean_left|lean_right)(_\w+)?$') {
        switch ($Matches[3]) { '_onehand' { return 'run_forward_1h' } '_shield' { return 'run_forward_1h_with_shield' }
            '_twohand' { return 'run_forward_2h_axe' } '_ranged' { return 'run_forward_bow' } default { return 'run_forward_unarmed' } }
    }
    return 'stagger_forward'
}
$frames = @{}
foreach ($l in Get-Content "$repo\tools\anim\previews\clips.txt") { if ($l -match '^(cwe_\w+): (\d+) frames at 30 fps') { $frames[$Matches[1]] = [int]$Matches[2] } }
$refs = @{}
foreach ($l in Get-Content "$SP\move_clip_refs.tsv" -ErrorAction SilentlyContinue) {
    if ($l -match '^\s*#' -or -not $l.Trim()) { continue }
    $f = $l -split "`t"
    $refs[$f[0]] = @{ fields = $f[1]; flags = $(if ($f.Count -gt 2) { $f[2] } else { '' }) }
}
function UIA([string[]]$a) { powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId @a }
function Search([string]$t) {
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Edit', '-Name', '^$', '-Index', '1') | Out-Null
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait("^a")
    if ($t) { [System.Windows.Forms.SendKeys]::SendWait($t) } else { [System.Windows.Forms.SendKeys]::SendWait("{DELETE}") }
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
    Start-Sleep -Milliseconds 1800
}
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class MM { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, int d, UIntPtr e); }
"@
[MM]::SetProcessDPIAware() | Out-Null
function ScrollTop {
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Text', '-Name', '^Resource Browser$') | Out-Null
    Start-Sleep -Milliseconds 400
    [MM]::SetCursorPos(1200, 520) | Out-Null; Start-Sleep -Milliseconds 150
    for ($k = 0; $k -lt 40; $k++) { [MM]::mouse_event(0x0800, 0, 0, 120, [UIntPtr]::Zero); Start-Sleep -Milliseconds 30 }
    Start-Sleep -Milliseconds 600
}
function Has([string]$n) { [bool](UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'ListItem', '-Name', "^$n$", '-Max', '3')) }
foreach ($name in ($frames.Keys | Sort-Object)) {
    if ($Only.Count -and $Only -notcontains $name) { continue }
    $ref = RefFor $name
    if (-not $refs.ContainsKey($ref)) { "$name : no values for its reference $ref in move_clip_refs.tsv: skipped"; continue }
    Search $name
    $exists = Has $name
    if ($exists -and -not $Refill) { "$name exists: skipped"; continue }
    if (-not $exists) {
        Search ''
        UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Button', '-Name', '^Assets/$') | Out-Null
        Start-Sleep -Milliseconds 800
        UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Text', '-Name', '^Resource Browser$') | Out-Null
        Start-Sleep -Milliseconds 500
        powershell -ExecutionPolicy Bypass -File "$SP\clickat.ps1" -X 922 -Y 640 -Right | Out-Null
        Start-Sleep -Milliseconds 1200
        UIA @('-Action', 'click', '-Type', 'MenuItem', '-Name', '^Create$') | Out-Null
        Start-Sleep -Milliseconds 1200
        UIA @('-Action', 'click', '-Type', 'MenuItem', '-Name', '^Animation clip$') | Out-Null
        Start-Sleep -Milliseconds 2500
        [System.Windows.Forms.SendKeys]::SendWait("{ESC}")
        Start-Sleep -Milliseconds 500
        Search 'new_animation_clip'
        $fresh = @(UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'ListItem', '-Name', '^new_animation_clip(_\d+)?$', '-Max', '20') | ForEach-Object { ($_ -split "'")[1] })
        if ($fresh.Count -eq 0) { "$name : no new clip appeared"; continue }
        $nc = $fresh[-1]
        UIA @('-Action', 'rightclick', '-Within', 'Resource', '-Type', 'ListItem', '-Name', "^$nc$") | Out-Null
        Start-Sleep -Milliseconds 1200
        UIA @('-Action', 'click', '-Type', 'MenuItem', '-Name', '^Rename$') | Out-Null
        Start-Sleep -Milliseconds 1200
        [System.Windows.Forms.SendKeys]::SendWait("^a$name{ENTER}")
        Start-Sleep -Milliseconds 2000
        Search $name
        if (-not (Has $name)) { "$name : the rename did not take"; continue }
    }
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'ListItem', '-Name', "^$name$") | Out-Null
    Start-Sleep -Milliseconds 1500
    ScrollTop
    $src = "${name}_anim"
    $p = if (UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'Button', '-Name', "^$src$", '-Max', '2')) { "already $src" } else { powershell -ExecutionPolicy Bypass -File "$SP\pickres.ps1" -ProcessId $ProcessId -Within 'Resource' -Current 'None' -Pick $src }
    if ("$p" -notmatch [regex]::Escape($src)) { "$name : source not set ($p)"; continue }
    $fr = $frames[$name]
    powershell -ExecutionPolicy Bypass -File "$SP\clipset2.ps1" -Mode value -ProcessId $ProcessId -Fields ("Duration={0:0.###};Source 1=0;Source 2={1}" -f ($fr / 30.0), $fr) -Save | Out-Null
    $r = powershell -ExecutionPolicy Bypass -File "$SP\clipset2.ps1" -Mode value -ProcessId $ProcessId -Fields $refs[$ref].fields -On $refs[$ref].flags -Save
    $bad = @($r | Where-Object { $_ -match 'no edit box|no check box|no Save' })
    "$name : $fr frames, values of $ref; $(@($r | Where-Object { $_ -match '^FIELD|^FLAG' }).Count) set$(if ($bad) { '; PROBLEMS: ' + ($bad -join ' / ') })"
    if (-not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { "the editor exited"; exit 2 }
}
