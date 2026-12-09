# Make the 360-degree swing clip entries (COMBAT.md 9.4) in the Resource Browser's Assets folder of the import module:
# cwe_<stage>_swing_<angle><a|b>_<class> on the animation cwe_<stage>_swing_<angle>_<class>, its values from native's
# anchor clips of that class, "blends with" the native anchor below (a) or above (b). A release's blend in and out are
# 0.15 s each, not native's 0.3 / 0.2: the editor wants the two within the clip (0.333 s one-handed, 0.4 s otherwise).
# The 1h values were read in the editor on 2026-10-25. The 2h and staff rows hold the same values with their own lengths
# and the combat parameter ids of native's combat_parameters.xml; dump native's clips first (clipdump.ps1 on
# <stage>_<anchor>_<class>), correct the rows to what native shows, then run with -Confirmed.
# -Mount horseback: the mounted one-handed set (the combat lane, 92bd428): cwe_<stage>_swing_<angle><a|b>_1h_horseback on
# cwe_<stage>_swing_<angle>_1h_horseback, the foot set's values, blending with native's mounted anchors; its combat
# parameter ids are to be read off those native clips first, as for 2h and staff.
param([int]$ProcessId, [string]$Class = '1h', [string]$Mount = '', [string[]]$Only = @(), [switch]$Refill, [switch]$Confirmed)
$SP = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$SP\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
$partners = @{ '045' = @('slashright', 'overswing'); '135' = @('overswing', 'slashleft'); '225' = @('slashleft', 'thrust'); '315' = @('thrust', 'slashright') }
$readyFlags = 'client_prediction,enforce_root_rotation,enable_hand_spring_ik,allow_head_movement,affected_by_movement'
$classes = @{
    # ready id; release / blocked id by the cut's side (045 and 315 from the right, 135 and 225 from the left)
    '1h'    = @{ ok = $true; ready = '1h_others'; right = 'onehanded_right'; left = 'onehanded_left'; snd = 'event:/mission/combat/swing/med'
                 ready_st = @('0.4', '12'); release_st = @('0.333', '10', '0.277'); blocked_st = @('0.5', '15') }
    '2h'    = @{ ok = $false; ready = '2h_ready_Rot_Limit'; right = 'twohanded_right'; left = 'twohanded_left'; snd = 'event:/mission/combat/swing/heavy'
                 ready_st = @('0.467', '14'); release_st = @('0.4', '12', '0.333'); blocked_st = @('0.533', '16') }
    'staff' = @{ ok = $false; ready = 'polearm_ready_right'; right = 'polearm_right'; left = 'polearm_left'; snd = 'event:/mission/combat/swing/heavy'
                 ready_st = @('0.467', '14'); release_st = @('0.4', '12', '0.333'); blocked_st = @('0.533', '16') }
}
if (-not $classes.ContainsKey($Class)) { "unknown class $Class (1h, 2h, staff)"; exit 1 }
$C = $classes[$Class]
$sfx = ''
if ($Mount -eq 'horseback') {
    if ($Class -ne '1h') { "horseback: one-handed only"; exit 1 }
    $C = $C.Clone(); $C.ok = $false; $C.ready = '1h_others'; $C.right = 'onehanded_right_mounted'; $C.left = 'onehanded_left_mounted'
    $partners = @{ '045' = @('slash_horseback_right', 'overswing_horseback'); '135' = @('overswing_horseback', 'slash_horseback_left'); '225' = @('slash_horseback_left', 'thrust_1h_horseback'); '315' = @('thrust_1h_horseback', 'slash_horseback_right') }
    $sfx = '_horseback'
} elseif ($Mount) { "unknown mount $Mount (horseback)"; exit 1 }
if (-not $C.ok -and -not $Confirmed) { "the $Class$sfx values are not yet checked against native's clips: dump them (clipdump.ps1), correct the row, then pass -Confirmed"; exit 1 }
$side = @{ '045' = $C.right; '135' = $C.left; '225' = $C.left; '315' = $C.right }
$stage = @{
    'ready'   = @{ dur = $C.ready_st[0]; s2 = $C.ready_st[1]; p1 = '0'; pri = '10'; step = '-1'; snd = ''; bin = '0.3'; bout = '0'; flags = $readyFlags }
    'release' = @{ dur = $C.release_st[0]; s2 = $C.release_st[1]; p1 = $C.release_st[2]; pri = '10'; step = '0.2'; snd = $C.snd; bin = '0.15'; bout = '0.15'; flags = 'client_prediction,enforce_root_rotation' }
    'blocked' = @{ dur = $C.blocked_st[0]; s2 = $C.blocked_st[1]; p1 = '0'; pri = '15'; step = '-1'; snd = ''; bin = '0.08'; bout = '0.2'; flags = 'client_prediction,enforce_root_rotation,affected_by_movement' }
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
public static class MC { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, int d, UIntPtr e); }
"@
[MC]::SetProcessDPIAware() | Out-Null
function ScrollTop {
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Text', '-Name', '^Resource Browser$') | Out-Null
    Start-Sleep -Milliseconds 400
    [MC]::SetCursorPos(1200, 520) | Out-Null; Start-Sleep -Milliseconds 150
    for ($k = 0; $k -lt 40; $k++) { [MC]::mouse_event(0x0800, 0, 0, 120, [UIntPtr]::Zero); Start-Sleep -Milliseconds 30 }
    Start-Sleep -Milliseconds 600
}
function Has([string]$n) { [bool](UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'ListItem', '-Name', "^$n$", '-Max', '3')) }
foreach ($st in 'ready', 'release', 'blocked') {
    foreach ($ang in '045', '135', '225', '315') {
        foreach ($ab in 0, 1) {
            $name = "cwe_${st}_swing_${ang}$('ab'[$ab])_$Class$sfx"
            if ($Only.Count -and $Only -notcontains $name) { continue }
            Search $name
            $exists = Has $name
            if ($exists -and -not $Refill) { "$name exists: skipped"; continue }
            if (-not $exists) {
            # a new clip in Assets/ (the list cleared so its blank area is free)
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
            $src = "cwe_${st}_swing_${ang}_$Class$sfx"
            $p = if (UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'Button', '-Name', "^$src$", '-Max', '2')) { "already $src" } else { powershell -ExecutionPolicy Bypass -File "$SP\pickres.ps1" -ProcessId $ProcessId -Within 'Resource' -Current 'None' -Pick $src }
            if ("$p" -notmatch [regex]::Escape($src)) { "$name : source not set ($p)"; continue }
            powershell -ExecutionPolicy Bypass -File "$SP\clipset2.ps1" -Mode value -ProcessId $ProcessId -Fields "Duration=$($stage[$st].dur);Source 1=0;Source 2=$($stage[$st].s2)" -Save | Out-Null
            $part = $partners[$ang][$ab]
            $cid = if ($st -eq 'ready') { $C.ready } else { $side[$ang] }
            $f = "Param 1=$($stage[$st].p1);Priority=$($stage[$st].pri);Step points=$($stage[$st].step);Left hand pose=3;Right hand pose=3;Combat parameter id=$cid;Blend in period=$($stage[$st].bin);Blend out period=$($stage[$st].bout);Blends with action=act_${st}_${part}$(if ($sfx) { '' } else { "_$Class" });Blends with animation=${st}_${part}$(if ($sfx) { '' } else { "_$Class" })"
            if ($stage[$st].snd) { $f += ";Sound code=$($stage[$st].snd)" }
            $r = powershell -ExecutionPolicy Bypass -File "$SP\clipset2.ps1" -Mode value -ProcessId $ProcessId -Fields $f -On $stage[$st].flags -Save
            $bad = @($r | Where-Object { $_ -match 'no edit box|no check box|no Save' })
            "$name : source $src, partner $part, $cid; $(@($r | Where-Object { $_ -match '^FIELD|^FLAG' }).Count) set$(if ($bad) { '; PROBLEMS: ' + ($bad -join ' / ') })"
            if (-not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { "the editor exited"; exit 2 }
        }
    }
}
