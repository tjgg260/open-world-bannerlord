# Start and stop the Modding Kit editor on the isolated root (%LOCALAPPDATA%\CWEEditorRoot) with the guards a run needs:
#
#   powershell -ExecutionPolicy Bypass -File tools\assets\editor\editor_session.ps1 -Start [-Module CWEAnimalImport] [-MinFreeGB 25]
#   powershell -ExecutionPolicy Bypass -File tools\assets\editor\editor_session.ps1 -Stop
#
# -Start refuses when Bannerlord is running or C: has less than -MinFreeGB free (each watchdog dump is ~0.7 GB, and the watcher closes the editor at the second new dump folder, so 25 GB by default);
# snapshots every file of the game folders the root junctions to (size and write time); resets the user's
# safely_exited flag if a dead editor left it at 0 (else the start goes into safe mode and dies); starts the editor
# without /suppress_message_boxes (so an assert's "always ignore?" box can be answered once, rather than answered "no"
# again and again, a dump each time) and with /DisableErrorReporting and /dont_save_cache; and starts the watcher
# (editor_watch.ps1), which answers the boxes, closes the editor at the second new crash dump folder, and when the
# editor has gone diffs the snapshot and resets the flag. The user's shared shader cache
# (C:\ProgramData\Mount and Blade II Bannerlord\Shaders) and Configs are covered too: shader_mapping.bin and the configs
# are backed up, and after the run the shader files the editor added are quarantined and the mapping restored (on
# 2026-10-25 the v1.4.8 editor added six core shaders and rewrote CoreShaders\D3D11\shader_mapping.bin there).
# -Stop closes the editor (Alt+F4, "No" to saving the scene), waits for the watcher's report and prints it.
# Run 2026-10-25: one session wrote 37 dumps (23 GB) in 90 s on entering edit mode (the v1.4.8 editor on 1.5.5 data
# asserts on animations it cannot find), all with /suppress_message_boxes.
# The switches (TaleWorlds.Native.dll of the v1.4.8 editor, read 2026-10-25): the engine starts Watchdog.exe unless
# IsDebuggerPresent() or strstr(command line, "no_watchdog") (RVA 0x3d82c-0x3d870), so /no_watchdog means no Watchdog:
# no crash dumps (the 23 GB loop: ~0.7 GB per assert) and none of its csrss-drawn "collect necessary files?" questions.
# That makes /suppress_message_boxes safe again: the engine answers its own asserts and warnings (dozens on start-up,
# the 1.5.5 Native's combat parameters and animations it doesn't know) without a box on the user's screen.
param([switch]$Start, [switch]$Stop, [string]$Module = 'CWEAnimalImport', [int]$MinFreeGB = 25, [string]$LockFile = '', [string]$Switches = '/no_watchdog /suppress_message_boxes /DisableErrorReporting')

$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$root = Join-Path $env:LOCALAPPDATA 'CWEEditorRoot'
$run = "$root\bin\Win64_Shipping_wEditor"
$state = Join-Path $env:LOCALAPPDATA 'CWEEditorSession'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$crashes = 'C:\ProgramData\Mount and Blade II Bannerlord\crashes'
$shared = @('bin', 'Data', 'GUI', 'Icons', 'Shaders', 'XmlEditor', 'XmlSchemas', 'modding_resources', 'Modules\Native')

function Config-File {
    $docs = [Environment]::GetFolderPath('MyDocuments')
    foreach ($d in @("$docs\Mount and Blade II Bannerlord", "$env:USERPROFILE\OneDrive\Documents\Mount and Blade II Bannerlord", "$env:USERPROFILE\Documents\Mount and Blade II Bannerlord")) {
        if (Test-Path "$d\Configs\engine_config.txt") { return "$d\Configs\engine_config.txt" }
    }
    return $null
}

if ($Start) {
    if (Get-Process Bannerlord -ErrorAction SilentlyContinue) { "Bannerlord is running: not starting"; exit 1 }
    # The game's shader pack must be there, and the root's Shaders must not reach it (2026-11-06: the editor deleted it
    # through a junction; shader_pack_guard.ps1).
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$here\shader_pack_guard.ps1" -Check
    if ($LASTEXITCODE -ne 0) { "not starting: the game's shader pack is not as it should be"; exit 1 }
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$here\shader_pack_guard.ps1" -FixRoot -Root $root
    if ($LASTEXITCODE -ne 0) { "not starting: the root's Shaders could not be made safe"; exit 1 }
    $free = (Get-PSDrive C).Free / 1GB
    if ($free -lt $MinFreeGB) { "C: has {0:N1} GB free, under the {1} GB floor: not starting" -f $free, $MinFreeGB; exit 1 }
    New-Item -ItemType Directory -Force $state | Out-Null
    Get-ChildItem $state -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    # the install snapshot: path (relative to the game), length, write time
    $snap = foreach ($d in $shared) {
        Get-ChildItem (Join-Path $game $d) -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { "{0}`t{1}`t{2}" -f $_.FullName.Substring($game.Length + 1), $_.Length, $_.LastWriteTimeUtc.Ticks }
    }
    $snap | Set-Content "$state\snapshot.tsv" -Encoding UTF8
    $userShaders = 'C:\ProgramData\Mount and Blade II Bannerlord\Shaders'
    @(Get-ChildItem $userShaders -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { "{0}`t{1}`t{2}" -f $_.FullName.Substring($userShaders.Length + 1), $_.Length, $_.LastWriteTimeUtc.Ticks }) | Set-Content "$state\shaders.tsv" -Encoding UTF8
    # backed up: every mapping, and every file of CoreShaders (a few small files the v1.4.8 editor rewrites in place: on
    # 2026-10-25 22:03 it overwrote the game's eight core shaders, which had no backup; the watcher restores from these)
    $keep = @(Get-ChildItem $userShaders -Recurse -File -Force -Filter 'shader_mapping.bin' -ErrorAction SilentlyContinue) +
            @(Get-ChildItem (Join-Path $userShaders 'CoreShaders') -Recurse -File -Force -ErrorAction SilentlyContinue)
    foreach ($m in $keep) {
        $dst = Join-Path "$state\shader_backup" $m.FullName.Substring($userShaders.Length + 1)
        New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null
        Copy-Item $m.FullName $dst -Force
    }
    # A published package must not sit in the editable module: the editor then loads it beside the module's Assets,
    # every texture and animation twice, and dies as the menu opens ("desc.width > 0 && desc.height > 0" in
    # rglResourceManager.cpp:809, then create_data_texture; runs 2026-10-25 14:18-14:28, after the night's publish went
    # to the module's own AssetPackages). Moved aside, never deleted; publish to a folder outside the module.
    $mod = "$root\Modules\$Module"
    foreach ($pk in Get-ChildItem "$mod\AssetPackages" -Filter '*.tpac' -File -ErrorAction SilentlyContinue) {
        $dst = "$state\packages_moved_out\$(Get-Date -Format 'yyyyMMdd_HHmmss')"
        New-Item -ItemType Directory -Force $dst | Out-Null
        Move-Item $pk.FullName $dst -Force
        "a published package was in the import module: $($pk.Name) moved to $dst"
    }
    $cfgDir = Split-Path (Config-File)
    if ($cfgDir) { New-Item -ItemType Directory -Force "$state\configs_before" | Out-Null; Get-ChildItem $cfgDir -File | Copy-Item -Destination "$state\configs_before" -Force }
    # A module set other than the game's is a "mod change", which wipes the shader cache; the overnight runs had
    # keep_shader_cache_on_module_change at 1, the user has 0. Kept for the run; the watcher puts the config back from
    # configs_before afterwards. (Not the cause of the create_data_texture deaths of 2026-10-25 afternoon: those
    # came with it at 1 too.)
    $ec = Config-File
    if ($ec -and (Test-Path $ec)) {
        $l1 = [Text.Encoding]::GetEncoding(28591)
        $t = $l1.GetString([IO.File]::ReadAllBytes($ec))
        if ($t -match 'keep_shader_cache_on_module_change = 0') { [IO.File]::WriteAllBytes($ec, $l1.GetBytes(($t -replace 'keep_shader_cache_on_module_change = 0', 'keep_shader_cache_on_module_change = 1'))); "engine_config: keep_shader_cache_on_module_change = 1 for the run" }
    }
    @(Get-ChildItem $crashes -Directory -ErrorAction SilentlyContinue | ForEach-Object Name) | Set-Content "$state\crashes_before.txt" -Encoding UTF8
    $cfg = Config-File
    if ($cfg) {
        $t = [IO.File]::ReadAllText($cfg)
        if ($t -match 'safely_exited = 0') {
            Copy-Item $cfg "$state\engine_config.before.txt" -Force
            [IO.File]::WriteAllText($cfg, ($t -replace 'safely_exited = 0', 'safely_exited = 1'), (New-Object System.Text.UTF8Encoding $false))
            "engine_config: safely_exited was 0 (a dead run): set to 1, backup in $state"
        }
    }
    $args1 = "/singleplayer $Switches _MODULES_*Native*${Module}*_MODULES_"
    $p = Start-Process -FilePath "$run\Bannerlord.exe" -ArgumentList $args1 -WorkingDirectory $run -PassThru
    $p.Id | Set-Content "$state\pid.txt"
    $wa = @('-ExecutionPolicy', 'Bypass', '-File', "`"$here\editor_watch.ps1`"", '-EditorPid', $p.Id, '-State', "`"$state`"")
    if ($LockFile) { $wa += @('-LockFile', "`"$LockFile`"") }
    Start-Process powershell -WindowStyle Hidden -ArgumentList $wa | Out-Null
    "editor started: pid $($p.Id) ($args1); {0} files snapshotted; {1:N1} GB free; watcher running (log $state\watch.log)" -f @($snap).Count, $free
    exit 0
}

if ($Stop) {
    $id = [int](Get-Content "$state\pid.txt" -ErrorAction SilentlyContinue)
    $p = Get-Process -Id $id -ErrorAction SilentlyContinue
    if ($p) {
        Set-Content "$state\stopping" "stop requested"
        Add-Type @"
using System; using System.Runtime.InteropServices;
public static class ES { [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra); }
"@
        [ES]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep -Milliseconds 600
        [ES]::keybd_event(0x12, 0x38, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 250; [ES]::keybd_event(0x73, 0x3E, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 250; [ES]::keybd_event(0x73, 0x3E, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 150; [ES]::keybd_event(0x12, 0x38, 2, [UIntPtr]::Zero)
        "Alt+F4 sent; the watcher answers 'No' to saving the scene"
        Wait-Process -Id $id -Timeout 120 -ErrorAction SilentlyContinue
        if (Get-Process -Id $id -ErrorAction SilentlyContinue) { "the editor did not close in 2 minutes: killing it"; Stop-Process -Id $id -Force }
    }
    $t0 = Get-Date
    while (-not (Test-Path "$state\report.txt") -and ((Get-Date) - $t0).TotalSeconds -lt 180) { Start-Sleep 2 }
    Get-Content "$state\report.txt" -ErrorAction SilentlyContinue
    # The game's shader pack after the session: checked, and put back from the backup if the editor took it.
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$here\shader_pack_guard.ps1" -Restore
    exit 0
}
"use -Start or -Stop"
