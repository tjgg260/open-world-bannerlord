# The editor root's Native with one menu video: %LOCALAPPDATA%\CWEEditorRoot\Modules\Native as a real folder of links to
# the game's Native (a junction per subfolder, a hard link per root file), whose Videos\initial_menu\<culture>\1440p_pc.ivf
# are all hard links to the game's western_empire one (each culture keeps its own audio). Why: the v1.4.8 editor dies at its main menu on
# rglGPU_device_d3d11::create_data_texture when the menu plays a culture's 1440p video it can't take (2026-10-26 00:02:
# aserai; the starts that worked, 22:02 and 23:50, played western_empire's, which is encoded differently: 332 MB against
# 35-78 MB). Nothing in the install changes: every link points into it, the watcher's install diff still covers it.
#   editor_root_native.ps1 -Apply      (refuses while the editor runs)
#   editor_root_native.ps1 -Revert     (back to the single junction)
param([switch]$Apply, [switch]$Revert)
$game = 'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\Native'
$root = Join-Path $env:LOCALAPPDATA 'CWEEditorRoot\Modules\Native'
if (Get-Process Bannerlord -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$env:LOCALAPPDATA\CWEEditorRoot\*" }) { "the editor is running: not touching its root"; exit 1 }
if (-not (Test-Path "$game\SubModule.xml")) { "no game Native at $game"; exit 1 }
function Unlink([string]$p) {
    # a junction or a folder of links: remove the links only (rmdir without /s on a junction drops the link, never the target)
    $it = Get-Item $p -Force -ErrorAction SilentlyContinue
    if (-not $it) { return }
    if ($it.LinkType -eq 'Junction') { cmd /c rmdir "$p" | Out-Null; return }
    foreach ($c in Get-ChildItem $p -Force) {
        if ($c.PSIsContainer) { Unlink $c.FullName } else { Remove-Item $c.FullName -Force }   # files here are hard links
    }
    Remove-Item $p -Force
}
if ($Revert) {
    Unlink $root
    cmd /c mklink /J "$root" "$game" | Out-Null
    "reverted: $root -> $game"
} elseif ($Apply) {
    $it = Get-Item $root -Force -ErrorAction SilentlyContinue
    if ($it -and $it.LinkType -ne 'Junction') { "already a folder of links: nothing to do"; exit 0 }
    if ($it) { cmd /c rmdir "$root" | Out-Null }
    if (-not (Test-Path "$game\SubModule.xml")) { "STOP: the game's Native is not intact after removing the link"; exit 2 }
    New-Item -ItemType Directory $root | Out-Null
    foreach ($d in Get-ChildItem $game -Directory -Force) {
        if ($d.Name -eq 'Videos') { continue }
        cmd /c mklink /J "$root\$($d.Name)" "$($d.FullName)" | Out-Null
    }
    foreach ($f in Get-ChildItem $game -File -Force) { cmd /c mklink /H "$root\$($f.Name)" "$($f.FullName)" | Out-Null }
    New-Item -ItemType Directory "$root\Videos", "$root\Videos\initial_menu" | Out-Null
    foreach ($f in Get-ChildItem "$game\Videos" -File -Force) { cmd /c mklink /H "$root\Videos\$($f.Name)" "$($f.FullName)" | Out-Null }
    # each culture its own folder: the video a hard link to western_empire's 1440p_pc.ivf, its own audio (the menu plays
    # <culture>\1440p_pc.ivf with <culture>\Main_Menu_Videos_<...>.ogg) and any other file hard links to its own
    $we = "$game\Videos\initial_menu\western_empire\1440p_pc.ivf"
    foreach ($c in Get-ChildItem "$game\Videos\initial_menu" -Directory -Force) {
        $d = "$root\Videos\initial_menu\$($c.Name)"
        New-Item -ItemType Directory $d | Out-Null
        foreach ($f in Get-ChildItem $c.FullName -File -Force) {
            $src = if ($f.Name -eq '1440p_pc.ivf') { $we } else { $f.FullName }
            cmd /c mklink /H "$d\$($f.Name)" "$src" | Out-Null
        }
    }
    $dirs = @(Get-ChildItem $root -Directory -Force).Count; $files = @(Get-ChildItem $root -File -Force).Count
    $big = @(Get-ChildItem "$root\Videos\initial_menu\*\1440p_pc.ivf" | Where-Object { $_.Length -eq (Get-Item $we).Length }).Count
    "applied: $root with $dirs folders ($((Get-ChildItem $game -Directory).Count) in the game's) and $files files; $big of $(@(Get-ChildItem "$game\Videos\initial_menu" -Directory).Count) menu videos are western_empire's, each culture's audio its own"
} else { "pass -Apply or -Revert" }
