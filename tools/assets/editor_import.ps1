# The one-time editor import of our deer, boar and wolf (tools/assets/EDITOR_IMPORT_GUIDE.md "Animals"), done by
# Windows UI Automation instead of the user's clicks (tools/design/NEW_ASSETS_PIPELINE.md 1: the editor's Qt widgets
# are exposed to UIA; its Gauntlet main menu is not, so edit mode is entered with the menu's own Ctrl+E).
#
# Superseded in its UIA part (2026-10-25): the editor shows no "Discovered Files" dialog, so step 3 below stops in
# edit mode. The import was done with the helpers in tools/assets/editor (README.md there: the module needs an Assets
# folder, files come in by "Import new asset", the FBX settings, materials, owner skeletons, Publish Module). This
# script still does steps 1-2 and the launch; stop it once edit mode is up and go on with those helpers.
#
#   powershell -ExecutionPolicy Bypass -File tools\assets\editor_import.ps1 [-WaitForGame] [-Only cwe_deer,cwe_boar,cwe_wolf] [-TimeoutMinutes 40]
#
# 1. Waits (with -WaitForGame) until Bannerlord has been closed for 3 minutes and no test or world build holds the
#    queue; then holds it (the BuildLock) for the run.
# 2. Builds a throwaway module, Modules\CWEAnimalImport (a SubModule.xml with no DLL, depending on Native only, and
#    AssetSources with the animals' FBX and PNG copied from Modules\CalradiaWorldEngine\AssetSources): our own module's
#    DLL is built for the game, not for the Modding Kit's editor, and stays out of it.
# 3. Starts the editor (bin\Win64_Shipping_wEditor\Bannerlord.exe) with Native and that module, sends Ctrl+E on its
#    main menu (MBInitialScreenBase: Ctrl+E enters edit mode), then drives the Qt dialogs by UIA:
#    "Discovered Files for Import" (ticks only -Only's files, else Check all; Import), each "FBX Import Settings"
#    (the native skeleton by animal where it has a skeleton field; OK), any message box (logged; OK / Yes), then
#    Ctrl+S, then closes the editor (Save / Yes on its question).
# 4. Copies the tpacs the import wrote (Modules\CWEAnimalImport\Assets) into Modules\CalradiaWorldEngine\Assets, where
#    the game loads them; Gameplay/Wildlife/AnimalAssets then uses our meshes instead of the stand-ins.
# Every window, its UIA tree (first sight) and every action go to the log (Modules\CWEAnimalImport\editor_import_log.txt
# and stdout), so a dialog UIA can't drive is named exactly. Aborts and closes the editor if the game is started.
# -Shared: run the editor on the game's own Modules folder (every installed module) instead of the isolated root below.
param([switch]$WaitForGame, [string[]]$Only = @('cwe_deer', 'cwe_boar', 'cwe_wolf'), [int]$TimeoutMinutes = 40, [switch]$KeepModule, [switch]$Shared, [switch]$LegacyUia)

$ErrorActionPreference = 'Continue'
$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$editorDir = "$game\bin\Win64_Shipping_wEditor"
$editorExe = "$editorDir\Bannerlord.exe"
$mods = "$game\Modules"
# The isolated root (default): a folder outside the game whose bin, Shaders and other game folders are junctions to the
# game's own, and whose Modules holds only a junction to Native and the real import module. The editor enumerates and,
# in edit mode, loads every module of its Modules folder (run 1 loaded all ~250 installed and died on NavalDLC's
# version check); here it sees two. Nothing in the game folder is renamed or moved. Junctions are never deleted
# recursively (that would empty their targets): the root is kept and reused.
$root = Join-Path $env:LOCALAPPDATA "CWEEditorRoot"
$runDir = if ($Shared) { $editorDir } else { "$root\bin\Win64_Shipping_wEditor" }
$imp = if ($Shared) { "$mods\CWEAnimalImport" } else { "$root\Modules\CWEAnimalImport" }
$ours = "$mods\CalradiaWorldEngine"
# The queue hold: the shared editor run takes the BuildLock (it uses the game's own module folder); the isolated one has
# a lock of its own, which test runners honour as they honour any CalradiaWorldEngine*\autotest.txt, and runs beside a
# world build (the builder writes CalradiaWorldEngine's world; the isolated editor never sees that module).
$lockDir = if ($Shared) { "$mods\CalradiaWorldEngineBuildLock" } else { "$mods\CalradiaWorldEngineEditorImport" }
$lockFile = "$lockDir\autotest.txt"
$token = "editor import (G3 animals) " + [guid]::NewGuid().ToString('N')
$skeletons = @{ 'cwe_deer' = 'horse_skeleton'; 'cwe_boar' = 'hog_skeleton'; 'cwe_wolf' = 'dog_skeleton' }
$logLines = New-Object System.Collections.ArrayList

function Say([string]$s) {
    $line = "{0} {1}" -f (Get-Date -Format 'HH:mm:ss'), $s
    [void]$logLines.Add($line)
    Write-Host $line   # (not the output stream: the functions below return what they did)
    if (Test-Path $imp) { try { Add-Content -Path "$imp\editor_import_log.txt" -Value $line -Encoding UTF8 } catch {} }
}

function Test-GameRunning { [bool](Get-Process -Name Bannerlord -ErrorAction SilentlyContinue | Where-Object { $_.Path -notlike "$editorDir*" -and $_.Path -notlike "$root\bin*" }) }
function Test-QueueBusy {
    $held = @(Get-ChildItem "$mods\CalradiaWorldEngine*\autotest.txt" -ErrorAction SilentlyContinue | Where-Object { $Shared -or $_.Directory.Name -ne 'CalradiaWorldEngineBuildLock' })
    ($held.Count -gt 0) -or ($Shared -and (Test-Path "$ours\world_test_waiting.txt"))
}
function Test-LowMemory { ((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1MB) -lt 10 }   # (GB free: the editor wants a few; a world build beside it must not starve)

# ------------------------------------------------------------------------------------------------- 1. the machine
if (-not (Test-Path $editorExe)) { Write-Output "no Modding Kit editor at $editorExe"; exit 2 }
$ver = (Select-String -Path "$editorDir\Version.xml" -Pattern 'Value="([^"]+)"' -ErrorAction SilentlyContinue).Matches | ForEach-Object { $_.Groups[1].Value } | Select-Object -First 1
$gver = (Select-String -Path "$game\bin\Win64_Shipping_Client\Version.xml" -Pattern 'Value="([^"]+)"' -ErrorAction SilentlyContinue).Matches | ForEach-Object { $_.Groups[1].Value } | Select-Object -First 1
Write-Output "editor $ver, game $gver"
# Run 2026-10-24 23:28: the v1.4.8 editor on the v1.5.5 game reached its menu and took Ctrl+E, but edit mode loads
# every official module whatever the module list says, and it died on "NavalDLC version is not matched with base game!"
# (rgl_log of pid 45584, a crash dump at 23:29:21). Until the Modding Kit matches the game, don't start it.
if ($Shared -and $ver -and $gver -and $ver -ne $gver -and -not $env:CWE_EDITOR_ANY_VERSION) {
    Write-Output "the Modding Kit is $ver but the game is ${gver}: edit mode crashes on the newer modules (NavalDLC). Switch the Modding Kit's Steam branch (Library > Tools > Modding Kit > Properties > Betas) to the game's version, then run again."
    exit 4
}
$deadline = (Get-Date).AddHours(12)
$quietSince = $null
while ($true) {
    $busy = (Test-GameRunning) -or (Test-QueueBusy) -or (Get-Process -Name Bannerlord -ErrorAction SilentlyContinue) -or (Test-LowMemory)
    if (-not $busy) {
        if ($null -eq $quietSince) { $quietSince = Get-Date }
        if (-not $WaitForGame -or ((Get-Date) - $quietSince).TotalSeconds -ge 180) { break }
    }
    else {
        if (-not $WaitForGame) { Write-Output "Bannerlord or a test is running; not starting (use -WaitForGame)"; exit 3 }
        $quietSince = $null
    }
    if ((Get-Date) -gt $deadline) { Write-Output "the game was not closed within 12 hours; not starting"; exit 3 }
    Start-Sleep -Seconds 15
}
New-Item -ItemType Directory $lockDir -Force | Out-Null
if (Test-Path $lockFile) { Write-Output "the build lock is held: $(Get-Content $lockFile -Raw)"; exit 3 }
Set-Content $lockFile "$token -- the Modding Kit editor is open for the animals' import (tools/assets/editor_import.ps1); test runners wait while this exists"

$editor = $null
$shaderSidecar = $null
$engineConfig = $null
$shaderKey = 'keep_shader_cache_on_module_change'
try {
    # --------------------------------------------------------------------------------------------- 2. the module
    if (-not $Shared) {
        New-Item -ItemType Directory "$root\Modules" -Force | Out-Null
        foreach ($d in 'bin', 'Data', 'GUI', 'Icons', 'XmlEditor', 'XmlSchemas', 'modding_resources') {
            if ((Test-Path "$game\$d") -and -not (Test-Path "$root\$d")) { New-Item -ItemType Junction -Path "$root\$d" -Target "$game\$d" | Out-Null }
        }
        # Shaders is never a junction (2026-11-06: the v1.4.8 editor deleted the game's 1.5.6 compressed_shader_cache.sack
        # through it): a real folder with Sources linked and an own D3D11 (shader_pack_guard.ps1 -FixRoot).
        & powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\editor\shader_pack_guard.ps1" -FixRoot -Root $root | ForEach-Object { Say $_ }
        if ($LASTEXITCODE -ne 0) { $result = 'not started (the root''s Shaders could not be made safe)'; return }
        if (-not (Test-Path "$root\Modules\Native")) { New-Item -ItemType Junction -Path "$root\Modules\Native" -Target "$mods\Native" | Out-Null }
        Copy-Item "$game\package_info.txt" "$root\package_info.txt" -Force -ErrorAction SilentlyContinue
        $links = @(Get-ChildItem $root -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | ForEach-Object Name) + @(Get-ChildItem "$root\Modules" -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | ForEach-Object { "Modules\" + $_.Name })
        Write-Output "isolated root $root (junctions: $($links -join ', '))"
    }
    # An import module that already holds imported assets is the editor's own working state (the 2026-10-25 import:
    # the animals, the swing animations and clips): it is kept and only its AssetSources refreshed.
    $kept = @(Get-ChildItem "$imp\Assets" -Filter *.tpac -ErrorAction SilentlyContinue).Count -gt 0
    if ($kept) { Say "the import module holds $(@(Get-ChildItem "$imp\Assets" -Filter *.tpac).Count) imported assets: kept" }
    elseif ((Test-Path $imp) -and -not ((Get-Item $imp -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { Remove-Item $imp -Recurse -Force }
    New-Item -ItemType Directory "$imp\AssetSources" -Force | Out-Null
    New-Item -ItemType Directory "$imp\Assets" -Force | Out-Null   # (the Resource Browser lists a module only with it)
    Set-Content "$imp\SubModule.xml" -Encoding UTF8 -Value @'
<?xml version="1.0" encoding="UTF-8"?>
<Module>
  <Name value="CWE Animal Import"/>
  <Id value="CWEAnimalImport"/>
  <Version value="v0.0.1"/>
  <SingleplayerModule value="true"/>
  <MultiplayerModule value="false"/>
  <DependedModules>
    <DependedModule Id="Native"/>
  </DependedModules>
  <SubModules/>
  <Xmls/>
</Module>
'@
    foreach ($n in $Only) {
        $src = "$ours\AssetSources\$n"
        if (-not (Test-Path $src)) { Say "missing $src (deploy main first)"; continue }
        Copy-Item $src "$imp\AssetSources\$n" -Recurse -Force
        Say "staged ${n}: $((Get-ChildItem "$imp\AssetSources\$n").Name -join ', ')"
    }
    $before = @(Get-ChildItem "$imp\Assets" -Filter *.tpac -ErrorAction SilentlyContinue)

    # The engine's Safe Mode prompt after an unclean exit: marked clean, as run_autotest.ps1 does.
    $engineConfig = Join-Path ([Environment]::GetFolderPath('MyDocuments')) "Mount and Blade II Bannerlord\Configs\engine_config.txt"
    if (Test-Path $engineConfig) { (Get-Content $engineConfig) -replace '^safely_exited = 0$', 'safely_exited = 1' | Set-Content $engineConfig }
    # A new module set would wipe the shader cache ("Mod change detected"; the next battle recompiles for 10+ min): kept
    # for this run as run_autotest.ps1 keeps it, the user's value restored at the end (the same sidecar file).
    $shaderKey = 'keep_shader_cache_on_module_change'
    $shaderSidecar = "$ours\engine_config_shader_cache.orig"
    if (Test-Path $engineConfig) {
        $line = Select-String -Path $engineConfig -Pattern "^$shaderKey = (.*)$" | Select-Object -First 1
        if ($line -and -not (Test-Path $shaderSidecar)) {
            Set-Content $shaderSidecar $line.Matches[0].Groups[1].Value
            (Get-Content $engineConfig) -replace "^$shaderKey = .*$", "$shaderKey = 1" | Set-Content $engineConfig
        }
    }

    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    Add-Type @"
using System; using System.Runtime.InteropServices;
public static class EdKeys {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
  public static void RightClick(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(150); mouse_event(8, 0, 0, 0, UIntPtr.Zero); mouse_event(16, 0, 0, 0, UIntPtr.Zero); }
  public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(150); mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
  // The engine polls keys once a frame and enters edit mode on "LeftControl down while E is released"
  // (MBInitialScreenBase.OnFrameTick): the left Ctrl key with its scan code, held across slow frames.
  public static void Chord(IntPtr h, byte mod, byte modScan, byte key, byte keyScan) {
    ShowWindow(h, 9); SetForegroundWindow(h); System.Threading.Thread.Sleep(500);
    keybd_event(mod, modScan, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(400);
    keybd_event(key, keyScan, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(400);
    keybd_event(key, keyScan, 2, UIntPtr.Zero); System.Threading.Thread.Sleep(800);
    keybd_event(mod, modScan, 2, UIntPtr.Zero);
  }
}
"@
    $A = [System.Windows.Automation.AutomationElement]
    $TS = [System.Windows.Automation.TreeScope]

    # --------------------------------------------------------------------------------------------- 3. the editor
    # Through the guarded session (tools/assets/editor/editor_session.ps1): a 25 GB disk floor, the install snapshot
    # and diff, the assert boxes answered once, the editor closed at the second crash dump, the user's safely_exited
    # flag restored. Its watcher keeps the queue's lock until the editor has gone. The dialog flow below
    # (-LegacyUia) is the one this script guessed before the editor was understood; it is kept only for reference.
    if (-not $LegacyUia) {
        $r = & powershell -ExecutionPolicy Bypass -File "$PSScriptRoot\editor\editor_session.ps1" -Start -Module CWEAnimalImport -LockFile $lockFile
        $r | ForEach-Object { Say $_ }
        if ($LASTEXITCODE -ne 0) { $result = 'not started'; return }
        $keepLock = $true
        Say "edit mode: tools\assets\editor\ctrle.ps1, then the helpers (tools\assets\editor\README.md); stop with editor_session.ps1 -Stop"
        return
    }
    $argList = "/singleplayer /suppress_message_boxes _MODULES_*Native*CWEAnimalImport*_MODULES_"
    $editor = Start-Process -FilePath "$runDir\Bannerlord.exe" -ArgumentList $argList -WorkingDirectory $runDir -PassThru
    Say "editor started: pid $($editor.Id) ($argList)"

    function Windows {
        $c = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $editor.Id)
        try { @($A::RootElement.FindAll($TS::Children, $c)) } catch { @() }
    }
    function Descendants($w) { try { @($w.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) } catch { @() } }
    function Dump($w, [string]$why) {
        $all = Descendants $w
        Say "window '$($w.Current.Name)' ($why): $($all.Count) elements"
        foreach ($e in ($all | Select-Object -First 150)) {
            try { Say ("    {0} '{1}' [{2}]" -f $e.Current.ControlType.ProgrammaticName.Replace('ControlType.', ''), $e.Current.Name, $e.Current.AutomationId) } catch {}
        }
    }
    function Buttons($w, [string]$pattern) {
        Descendants $w | Where-Object { try { ($_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) -and $_.Current.Name -match $pattern } catch { $false } }
    }
    function Press($w, [string]$pattern, [string]$what) {
        $b = Buttons $w $pattern | Select-Object -First 1
        if ($null -eq $b) { Say "  no '$pattern' button in '$($w.Current.Name)' ($what)"; return $false }
        try { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Say "  pressed '$($b.Current.Name)' ($what)"; return $true }
        catch { Say "  '$($b.Current.Name)' would not press: $($_.Exception.Message)"; return $false }
    }
    function Text($w) { (Descendants $w | ForEach-Object { try { $_.Current.Name } catch {} } | Where-Object { $_ }) -join ' | ' }

    $start = Get-Date
    $seen = @{}
    $phase = 'menu'          # menu -> editor -> discovered -> settings -> saved -> closing
    $lastDialog = Get-Date
    $ctrlE = 0
    $lastCtrlE = Get-Date
    $scanTried = $false
    $imported = 0
    $result = 'timed out'
    while (((Get-Date) - $start).TotalMinutes -lt $TimeoutMinutes) {
        Start-Sleep -Milliseconds 1500
        if ($editor.HasExited) {
            # (a launcher that starts the real process and leaves: follow the process from the editor's folder)
            $child = Get-Process -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -like "$runDir*" -or $_.Path -like "$editorDir*" } catch { $false } } | Select-Object -First 1
            if ($child) { Say "following the editor's process $($child.ProcessName) pid $($child.Id)"; $editor = $child; continue }
            Say "the editor exited (code $($editor.ExitCode)) in phase $phase"; $result = "editor exited in phase $phase"; break
        }
        if (Test-GameRunning) { Say "the game was started: stopping"; $result = 'aborted: the game was started'; break }
        $wins = Windows
        if ($wins.Count -eq 0) { continue }
        $main = $wins | Sort-Object { try { $_.Current.BoundingRectangle.Width * $_.Current.BoundingRectangle.Height } catch { 0 } } -Descending | Select-Object -First 1
        foreach ($w in $wins) {
            $key = "$($w.Current.Name)|$($w.Current.NativeWindowHandle)"
            if (-not $seen.ContainsKey($key)) { $seen[$key] = $true; Dump $w 'first sight' }
        }
        # The main menu is Gauntlet (no UIA children): Ctrl+E enters edit mode.
        if ($phase -eq 'menu') {
            $n = (Descendants $main).Count
            if ($n -gt 15) { $phase = 'editor'; Say "edit mode is up ($n elements in '$($main.Current.Name)')"; $lastDialog = Get-Date; continue }
            if (((Get-Date) - $start).TotalSeconds -gt 45 -and ((Get-Date) - $lastCtrlE).TotalSeconds -gt 30 -and $ctrlE -lt 6) {
                [EdKeys]::Chord([IntPtr]$main.Current.NativeWindowHandle, 0xA2, 0x1D, 0x45, 0x12)
                $ctrlE++
                $lastCtrlE = Get-Date
                Say "sent Ctrl+E to '$($main.Current.Name)' ($ctrlE)"
            }
            continue
        }
        foreach ($w in $wins) {
            if ($w -eq $main) { continue }
            $name = $w.Current.Name
            $text = Text $w
            if ($name -match 'Discovered' -or $text -match 'select the files you want to import') {
                $lastDialog = Get-Date
                $boxes = Descendants $w | Where-Object { try { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::CheckBox -or $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -or $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::TreeItem } catch { $false } }
                $toggled = 0
                foreach ($b in $boxes) {
                    $want = $false
                    foreach ($o in $Only) { if ($b.Current.Name -like "*$o*") { $want = $true } }
                    try {
                        $tp = $b.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
                        $on = $tp.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On
                        if ($want -ne $on) { $tp.Toggle(); $toggled++ }
                    } catch {}
                }
                if ($toggled -eq 0 -and -not ($boxes | Where-Object { foreach ($o in $Only) { if ($_.Current.Name -like "*$o*") { return $true } }; $false })) {
                    Say "  the file list has no named items UIA can tick: Check all"
                    [void](Press $w '^Check all' 'discovered files')
                }
                else { Say "  ticked our files ($toggled toggles over $($boxes.Count) items)" }
                Start-Sleep -Milliseconds 500
                if (Press $w '^Import' 'discovered files') { $phase = 'settings' }
                continue
            }
            if ($name -match 'Import Settings|FBX' -or $text -match 'Import Settings') {
                $lastDialog = Get-Date
                $which = ($Only | Where-Object { $text -like "*$_*" -or $name -like "*$_*" } | Select-Object -First 1)
                $skel = if ($which) { $skeletons[$which] } else { $null }
                if ($skel) {
                    $combo = Descendants $w | Where-Object { try { ($_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ComboBox -or $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit) -and ($_.Current.Name -match 'keleton' -or $_.Current.AutomationId -match 'keleton') } catch { $false } } | Select-Object -First 1
                    if ($combo) {
                        try { $combo.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($skel); Say "  skeleton set to $skel for $which" }
                        catch { Say "  the skeleton field of $which took no value: $($_.Exception.Message)" }
                    }
                    else { Say "  no skeleton field in '$name' for $which (left as the dialog chose)" }
                }
                if (Press $w '^(OK|Ok|Import|Accept)$' "settings of $which") { $imported++ }
                continue
            }
            # Anything else small: a message box. Its text goes to the log; then OK / Yes.
            Say "  dialog '$name': $text"
            $lastDialog = Get-Date
            if (-not (Press $w '^(OK|Ok|Yes|Continue|Save)$' 'message')) { [void](Press $w '^(Close|Cancel|No)$' 'message (no OK)') }
        }
        # In edit mode with no discovery dialog after 90 s: the Resource Browser's own scan, by its context menu on our
        # module ("Scan all items for modifications and reimport", or "Import new asset").
        if ($phase -eq 'editor' -and -not $scanTried -and ((Get-Date) - $lastDialog).TotalSeconds -gt 90) {
            $scanTried = $true
            $all = Descendants $main
            $rb = $all | Where-Object { try { $_.Current.Name -match 'Resource Browser' -and ($_.Current.ControlType -eq [System.Windows.Automation.ControlType]::MenuItem -or $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) } catch { $false } } | Select-Object -First 1
            if ($rb) { try { $rb.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Say "  opened the Resource Browser"; Start-Sleep -Seconds 3 } catch { Say "  the Resource Browser item would not open: $($_.Exception.Message)" } }
            $node = @(Windows | ForEach-Object { Descendants $_ }) | Where-Object { try { $_.Current.Name -match 'CWEAnimalImport' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::TreeItem } catch { $false } } | Select-Object -First 1
            if ($null -eq $node) { Say "  no 'CWEAnimalImport' item in a tree: the Resource Browser's module tree is not reachable by UIA" }
            else {
                $r = $node.Current.BoundingRectangle
                [EdKeys]::RightClick([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
                Start-Sleep -Seconds 2
                $item = @(Windows | ForEach-Object { Descendants $_ }) | Where-Object { try { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::MenuItem -and $_.Current.Name -match 'Scan all items|reimport|Import new asset' } catch { $false } } | Select-Object -First 1
                if ($item) {
                    try { $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Say "  chose '$($item.Current.Name)' on CWEAnimalImport" }
                    catch { $ir = $item.Current.BoundingRectangle; [EdKeys]::Click([int]($ir.X + $ir.Width / 2), [int]($ir.Y + $ir.Height / 2)); Say "  clicked '$($item.Current.Name)' on CWEAnimalImport" }
                    $lastDialog = Get-Date
                }
                else { Say "  the module's context menu has no scan / import item UIA can see" }
            }
            continue
        }
        if ($phase -eq 'editor' -and ((Get-Date) - $lastDialog).TotalSeconds -gt 240) {
            Say "no 'Discovered Files for Import' dialog in 4 minutes of edit mode"
            $result = "no discovery dialog"
            break
        }
        if ($phase -eq 'settings' -and ((Get-Date) - $lastDialog).TotalSeconds -gt 120) {
            [EdKeys]::Chord([IntPtr]$main.Current.NativeWindowHandle, 0xA2, 0x1D, 0x53, 0x1F)
            Say "the import is quiet for 2 minutes ($imported settings dialogs): sent Ctrl+S"
            $phase = 'saved'
            $lastDialog = Get-Date
            continue
        }
        if ($phase -eq 'saved' -and ((Get-Date) - $lastDialog).TotalSeconds -gt 45) {
            $phase = 'closing'
            try { $main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Say "asked the editor to close" }
            catch { Say "the main window would not close by UIA: $($_.Exception.Message)" }
            $lastDialog = Get-Date
            continue
        }
        if ($phase -eq 'closing' -and ((Get-Date) - $lastDialog).TotalSeconds -gt 120) { $result = 'closed by force'; break }
    }
    if ($phase -eq 'closing' -and $editor.HasExited) { $result = 'done' }
}
finally {
    if ($editor -and -not $editor.HasExited) { Say "stopping the editor"; Stop-Process -Id $editor.Id -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 3 }
    if (-not $keepLock -and (Test-Path $lockFile) -and (Get-Content $lockFile -Raw).Contains($token)) { Remove-Item $lockFile -Force }
    if ($shaderSidecar -and (Test-Path $shaderSidecar) -and (Test-Path $engineConfig)) {
        $v = (Get-Content $shaderSidecar -Raw).Trim()
        (Get-Content $engineConfig) -replace "^$shaderKey = .*$", "$shaderKey = $v" | Set-Content $engineConfig
        Remove-Item $shaderSidecar -ErrorAction SilentlyContinue
    }
}

# ------------------------------------------------------------------------------------------------- 4. the tpacs
$made = @(Get-ChildItem "$imp\Assets" -Recurse -Filter *.tpac -ErrorAction SilentlyContinue)
Say "result: $result; tpacs in $imp\Assets: $($made.Count) ($(($made | ForEach-Object Name) -join ', '))"
if ($made.Count -gt 0) {
    New-Item -ItemType Directory "$ours\Assets" -Force | Out-Null
    foreach ($t in $made) { Copy-Item $t.FullName "$ours\Assets\$($t.Name)" -Force }
    Say "copied $($made.Count) tpacs into $ours\Assets"
}
$logCopy = "$ours\editor_import_log.txt"
try { $logLines | Set-Content $logCopy -Encoding UTF8 } catch {}
if ($made.Count -gt 0 -and -not $KeepModule -and $LegacyUia) { Remove-Item $imp -Recurse -Force -ErrorAction SilentlyContinue }
if ($made.Count -gt 0) { exit 0 } else { exit 1 }
