# The editor session's watcher (started by editor_session.ps1 -Start): while the editor runs it answers message boxes
# (an assert's "always ignore this failure?" Yes, an "Ignore" button, the safe-mode question No, and "save your
# changes?" No once -Stop has asked to close) and closes the editor at the second new crash folder (the watchdog writes
# a ~0.7 GB dump per assert). When the editor has gone it diffs the install snapshot, resets the user's safely_exited
# flag if the editor left it at 0, and writes report.txt.
param([int]$EditorPid, [string]$State, [string]$LockFile = '')
$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$crashes = 'C:\ProgramData\Mount and Blade II Bannerlord\crashes'
$shared = @('bin', 'Data', 'GUI', 'Icons', 'Shaders', 'XmlEditor', 'XmlSchemas', 'modding_resources', 'Modules\Native')
# the editor's own files in its bin, which every run writes (the launcher's app id, the editor's UI layout)
$expected = @('bin\Win64_Shipping_wEditor\steam_appid.txt', 'bin\Win64_Shipping_wEditor\imgui.ini')
$log = "$State\watch.log"
function Say([string]$m) { Add-Content $log ("{0} {1}" -f (Get-Date -Format 'HH:mm:ss'), $m) }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class EW { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, int d, UIntPtr e); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t); [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetDlgItemText(IntPtr h, int id, System.Text.StringBuilder s, int n); [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p); }
"@
# Two boxes UIA can't press (run 2026-10-25 14:07): the engine's "RGL WARNING" (its OK is a pane with control id 2,
# which ignores synthetic clicks) and the Watchdog's "*_*" question ("collect necessary files ... proceed?"), drawn by
# csrss, which takes no input from us, 14 of them queued. The editor waits on the Watchdog's answer and hangs. Both
# take a posted WM_COMMAND: the warning's OK (2), the question's No (7).
function DlgText([IntPtr]$h) { $sb = New-Object System.Text.StringBuilder 1024; [void][EW]::GetDlgItemText($h, 65535, $sb, 1024); "$sb" }
function AnswerPosted {
    for ($k = 0; $k -lt 30; $k++) {
        $h = [EW]::FindWindow('#32770', 'RGL WARNING'); $p = 0
        if ($h -ne [IntPtr]::Zero) { [void][EW]::GetWindowThreadProcessId($h, [ref]$p) }
        if ($h -ne [IntPtr]::Zero -and $p -eq $EditorPid) { Say "RGL WARNING: OK: $(DlgText $h)"; [void][EW]::PostMessage($h, 0x0111, [IntPtr]2, [IntPtr]::Zero); Start-Sleep -Milliseconds 700; continue }
        # a fatal engine error ("ERROR", one OK, control 2; 2026-10-25 14:20 and 14:25 create_data_texture, which stayed
        # on the user's screen): closed within a poll, its text logged; the editor exits after it
        $h = [EW]::FindWindow('#32770', 'ERROR'); $p = 0
        if ($h -ne [IntPtr]::Zero) { [void][EW]::GetWindowThreadProcessId($h, [ref]$p) }
        if ($h -ne [IntPtr]::Zero -and $p -eq $EditorPid) { Say "FATAL ERROR box: OK: $(DlgText $h)"; [void][EW]::PostMessage($h, 0x0111, [IntPtr]2, [IntPtr]::Zero); Start-Sleep -Milliseconds 700; continue }
        # an assert's "Would you like to always ignore this failure?" (its OK is control 1): yes, once for all
        $h = [EW]::FindWindow('#32770', 'Always Ignore?'); $p = 0
        if ($h -ne [IntPtr]::Zero) { [void][EW]::GetWindowThreadProcessId($h, [ref]$p) }
        if ($h -ne [IntPtr]::Zero -and $p -eq $EditorPid) { Say "assert: always ignore: OK"; [void][EW]::PostMessage($h, 0x0111, [IntPtr]1, [IntPtr]::Zero); Start-Sleep -Milliseconds 700; continue }
        $h = [EW]::FindWindow('#32770', '*_*')
        if ($h -ne [IntPtr]::Zero -and (DlgText $h) -match 'collect necessary files') { Say "watchdog question: No (no dump)"; [void][EW]::PostMessage($h, 0x0111, [IntPtr]7, [IntPtr]::Zero); Start-Sleep -Milliseconds 700; continue }
        break
    }
}
[EW]::SetProcessDPIAware() | Out-Null
$A = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$cond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $EditorPid)
$before = @(Get-Content "$State\crashes_before.txt" -ErrorAction SilentlyContinue)
$seenBox = @{}
$closedForDumps = $false
$sawWatchdog = $false
Say "watching editor pid $EditorPid"
function Press($w, [string]$pattern) {
    $b = @($w.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) | Where-Object { try { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Current.Name -match $pattern } catch { $false } } | Select-Object -First 1
    if (-not $b) { return $false }
    try { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { $r = $b.Current.BoundingRectangle; [EW]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 150; [EW]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [EW]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
    return $true
}
while (Get-Process -Id $EditorPid -ErrorAction SilentlyContinue) {
    Start-Sleep -Milliseconds 1500
    $new = @(Get-ChildItem $crashes -Directory -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Name })
    if ($new.Count -ge 2 -and -not $closedForDumps) {
        $closedForDumps = $true
        Say "STOP: $($new.Count) new crash folders ($(($new | ForEach-Object Name) -join ', ')): closing the editor"
        Stop-Process -Id $EditorPid -Force -ErrorAction SilentlyContinue
        break
    }
    AnswerPosted
    if (-not $sawWatchdog -and (Get-Process Watchdog -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$env:LOCALAPPDATA\CWEEditorRoot\*" })) { $sawWatchdog = $true; Say "a Watchdog is running beside the editor (started without /no_watchdog?): dumps possible" }
    try { $wins = @($A::RootElement.FindAll($TS::Children, $cond)) } catch { continue }
    foreach ($w in $wins) {
        try { $name = $w.Current.Name; $cls = $w.Current.ClassName } catch { continue }
        if ($cls -notmatch '#32770|MessageBox|rqMessageBox|Qt5QWindowIcon' -and $name -notmatch 'Closing') { continue }
        $text = (@($w.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) | ForEach-Object { try { $_.Current.Name } catch { '' } } | Where-Object { $_ }) -join ' | '
        $key = "$name|$text"
        if ($text -match 'always ignore') { if (Press $w '^(&)?Yes$') { Say "assert box: answered Yes (always ignore): $text" } }
        elseif ($text -match '(?i)safe mode') { if (Press $w '^(&)?No$') { Say "safe-mode question: answered No" } }
        elseif ($text -match '(^| \| )(&)?Ignore( \||$)') { if (Press $w '^(&)?Ignore$') { Say "assert: Ignore: $text" } }
        elseif (($name -eq 'Closing' -or $text -match 'save your changes') -and (Test-Path "$State\stopping")) {
            if (-not (Press $w '^(&)?No$')) {
                # (Qt's box exposes no buttons to UIA: "No" sits at 48 % across, 70 % down the box)
                $r = $w.Current.BoundingRectangle
                [EW]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null
                [EW]::SetCursorPos([int]($r.X + $r.Width * 0.48), [int]($r.Y + $r.Height * 0.70)) | Out-Null; Start-Sleep -Milliseconds 200
                [EW]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [EW]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
            }
            Say "save question on closing: No"
            Start-Sleep 2
        }
        elseif (-not $seenBox.ContainsKey($key)) { $seenBox[$key] = $true; Say "box left alone: '$name' [$cls] $text" }
    }
}
Say "editor gone"
# the install diff
$old = @{}
foreach ($l in Get-Content "$State\snapshot.tsv" -ErrorAction SilentlyContinue) { $f = $l -split "`t"; if ($f.Count -ge 3) { $old[$f[0]] = "$($f[1])`t$($f[2])" } }
$diff = New-Object System.Collections.ArrayList
$now = @{}
foreach ($d in $shared) {
    foreach ($fi in Get-ChildItem (Join-Path $game $d) -Recurse -File -Force -ErrorAction SilentlyContinue) {
        $rel = $fi.FullName.Substring($game.Length + 1); $v = "$($fi.Length)`t$($fi.LastWriteTimeUtc.Ticks)"; $now[$rel] = $true
        if (-not $old.ContainsKey($rel)) { [void]$diff.Add("added    $rel ($($fi.Length) bytes)") }
        elseif ($old[$rel] -ne $v) { [void]$diff.Add("changed  $rel") }
    }
}
foreach ($k in $old.Keys) { if (-not $now.ContainsKey($k)) { [void]$diff.Add("REMOVED  $k") } }
$unexpected = @($diff | Where-Object { $line = $_; -not ($expected | Where-Object { $line -match [regex]::Escape($_) }) })
# the user's shader cache: what the editor added is moved to the state's quarantine, a rewritten mapping restored
$userShaders = 'C:\ProgramData\Mount and Blade II Bannerlord\Shaders'
$shOld = @{}
foreach ($l in Get-Content "$State\shaders.tsv" -ErrorAction SilentlyContinue) { $f = $l -split "`t"; if ($f.Count -ge 3) { $shOld[$f[0]] = "$($f[1])`t$($f[2])" } }
$shLines = New-Object System.Collections.ArrayList
if (-not (Get-Process Bannerlord -ErrorAction SilentlyContinue)) {
    foreach ($fi in Get-ChildItem $userShaders -Recurse -File -Force -ErrorAction SilentlyContinue) {
        $rel = $fi.FullName.Substring($userShaders.Length + 1)
        $q = Join-Path "$State\shader_quarantine" $rel
        if (-not $shOld.ContainsKey($rel)) {
            New-Item -ItemType Directory -Force (Split-Path $q) | Out-Null; Move-Item $fi.FullName $q -Force
            [void]$shLines.Add("shader cache: the editor added ${rel}: moved to $q")
        } elseif ($shOld[$rel] -ne "$($fi.Length)`t$($fi.LastWriteTimeUtc.Ticks)") {
            $bak = Join-Path "$State\shader_backup" $rel
            if (Test-Path $bak) {
                New-Item -ItemType Directory -Force (Split-Path $q) | Out-Null; Move-Item $fi.FullName $q -Force; Copy-Item $bak $fi.FullName -Force
                [void]$shLines.Add("shader cache: the editor rewrote ${rel}: the backup restored (its version in $q)")
            } else { [void]$shLines.Add("shader cache: the editor changed $rel (no backup of it)") }
        }
    }
    foreach ($rel in @($shOld.Keys)) {
        $f = Join-Path $userShaders $rel
        if (Test-Path $f) { continue }
        $bak = Join-Path "$State\shader_backup" $rel
        if (Test-Path $bak) { Copy-Item $bak $f -Force; [void]$shLines.Add("shader cache: the editor removed ${rel}: the backup restored") }
        else { [void]$shLines.Add("shader cache: the editor removed $rel (no backup of it; the game rebuilds it)") }
    }
} else { [void]$shLines.Add("shader cache: not checked (a Bannerlord is running)") }
# the user's configs: any change but the safely_exited flag is listed (the backups stay in configs_before)
$cfgLines = New-Object System.Collections.ArrayList
$docs2 = [Environment]::GetFolderPath('MyDocuments')
$cfgDir = @("$docs2\Mount and Blade II Bannerlord\Configs", "$env:USERPROFILE\OneDrive\Documents\Mount and Blade II Bannerlord\Configs") | Where-Object { Test-Path $_ } | Select-Object -First 1
foreach ($b in Get-ChildItem "$State\configs_before" -File -ErrorAction SilentlyContinue) {
    $cur = Join-Path $cfgDir $b.Name
    if (-not (Test-Path $cur)) { [void]$cfgLines.Add("config $($b.Name): removed by the run (backup in configs_before)"); continue }
    $dl = @(Compare-Object (Get-Content $b.FullName) (Get-Content $cur) | Where-Object { $_.InputObject -notmatch '^safely_exited = ' })
    if ($dl.Count) {
        # the v1.4.8 editor rewrites the user's configs in its own format, dropping the newer game's keys (run
        # 2026-10-25 14:07: three Completed*Playthrough lines, keep_shader_cache_on_module_change): put the file back as
        # it was before the run, byte for byte, with the clean-exit flag set
        $l1 = [Text.Encoding]::GetEncoding(28591)
        $t = $l1.GetString([IO.File]::ReadAllBytes($b.FullName)) -replace 'safely_exited = 0', 'safely_exited = 1'
        [IO.File]::WriteAllBytes($cur, $l1.GetBytes($t))
        [void]$cfgLines.Add("config $($b.Name): the editor changed $($dl.Count) line(s): restored from configs_before: " + (($dl | Select-Object -First 6 | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join ' ; '))
    }
}
$newCrash = @(Get-ChildItem $crashes -Directory -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Name })
$gb = ($newCrash | ForEach-Object { (Get-ChildItem $_.FullName -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum } | Measure-Object -Sum).Sum / 1GB
$flag = ''
$docs = [Environment]::GetFolderPath('MyDocuments')
foreach ($cfg in @("$docs\Mount and Blade II Bannerlord\Configs\engine_config.txt", "$env:USERPROFILE\OneDrive\Documents\Mount and Blade II Bannerlord\Configs\engine_config.txt")) {
    if (-not (Test-Path $cfg)) { continue }
    $t = [IO.File]::ReadAllText($cfg)
    if ($t -match 'safely_exited = 0') { Copy-Item $cfg "$State\engine_config.after.txt" -Force; [IO.File]::WriteAllText($cfg, ($t -replace 'safely_exited = 0', 'safely_exited = 1'), (New-Object System.Text.UTF8Encoding $false)); $flag = "engine_config: the editor left safely_exited = 0: set back to 1 (backup $State\engine_config.after.txt)" }
    break
}
$report = @(
    "editor session report ($(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))",
    $(if ($unexpected.Count) { "INSTALL CHANGED outside the import module: $($unexpected.Count) file(s) -- tell the coordinator before anything else:" } else { "install: nothing changed in the shared game folders but the editor's own steam_appid.txt / imgui.ini" })
) + @($unexpected | Select-Object -First 200) + @(
    ("crash folders: {0} new ({1:N1} GB){2}" -f $newCrash.Count, $gb, $(if ($closedForDumps) { '; the editor was closed at the second' } else { '' })),
    $flag
) + @($shLines) + @($cfgLines)
$report | Set-Content "$State\report.txt" -Encoding UTF8
if ($LockFile -and (Test-Path $LockFile)) { Remove-Item $LockFile -Force -ErrorAction SilentlyContinue; Say "queue lock released: $LockFile" }
Say "report written"
