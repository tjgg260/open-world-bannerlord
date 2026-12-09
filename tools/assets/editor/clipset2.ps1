# Faster clip-inspector setter: everything is looked up inside the inspector (found by its title), with UIA's own
# conditions. -Mode value: edits by ValuePattern (no click); -Mode type: click + select all + type + Enter.
param([int]$ProcessId, [string]$Fields = "", [string]$On = "", [string]$Off = "", [switch]$Save, [string]$Mode = "type", [string]$Title = "Animation clip inspector")
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class CS2 { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, int d, UIntPtr e); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); }
"@
[CS2]::SetProcessDPIAware() | Out-Null
$A = [System.Windows.Automation.AutomationElement]
$CT = [System.Windows.Automation.ControlType]
$TS = [System.Windows.Automation.TreeScope]
function PC($p, $v) { New-Object System.Windows.Automation.PropertyCondition($p, $v) }
function AndC($a, $b) { New-Object System.Windows.Automation.AndCondition($a, $b) }
$win = $A::RootElement.FindFirst($TS::Children, (AndC (PC $A::ProcessIdProperty $ProcessId) (PC $A::NameProperty 'Resource Browser')))
if (-not $win) { "no Resource Browser"; exit 1 }
$ttl = $win.FindFirst($TS::Descendants, (AndC (PC $A::ControlTypeProperty $CT::Text) (PC $A::NameProperty $Title)))
if (-not $ttl) { "no inspector '$Title'"; exit 1 }
$walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
$p1 = $walker.GetParent($ttl)
$insp = if ($p1) { $walker.GetParent($p1) } else { $null }
if (-not $insp) { $insp = $p1 }
if (-not $insp) { $insp = $win }
$TOP, $BOTTOM = 230, 800
function Wheel([int]$d) { [CS2]::SetCursorPos(1200, 520) | Out-Null; Start-Sleep -Milliseconds 100; for ($k = 0; $k -lt [Math]::Abs($d); $k++) { [CS2]::mouse_event(0x0800, 0, 0, $(if ($d -gt 0) { 120 } else { -120 }), [UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }; Start-Sleep -Milliseconds 400 }
function MidY($e) { $r = $e.Current.BoundingRectangle; $r.Y + $r.Height / 2 }
function Row([string]$label, $ct, [switch]$Visible) {
    for ($try = 0; $try -lt 12; $try++) {
        $lab = $insp.FindFirst($TS::Descendants, (AndC (PC $A::ControlTypeProperty $CT::Text) (PC $A::NameProperty $label)))
        if (-not $lab) { return @() }
        $ly = MidY $lab
        if ($Visible) { if ($ly -lt $TOP) { Wheel ([Math]::Max(1, [int](($TOP - $ly) / 120) + 1)); continue }; if ($ly -gt $BOTTOM) { Wheel (-([Math]::Max(1, [int](($ly - $BOTTOM) / 120) + 1))); continue } }
        $lx = $lab.Current.BoundingRectangle.X
        $all = $insp.FindAll($TS::Descendants, (PC $A::ControlTypeProperty $ct))
        return @($all | Where-Object { [Math]::Abs((MidY $_) - $ly) -lt 11 -and $_.Current.BoundingRectangle.X -gt $lx } | Sort-Object { $_.Current.BoundingRectangle.X })
    }
    return @()
}
foreach ($pair in ($Fields -split ';' | Where-Object { $_ -match '=' })) {
    $k, $v = $pair -split '=', 2
    $c = Row $k $CT::Edit -Visible:($Mode -eq 'type')
    if ($c.Count -eq 0) { "FIELD '$k': no edit box"; continue }
    $e = $c[0]
    if ($Mode -eq 'value') {
        try { $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($v) } catch { "FIELD '$k': SetValue failed: $($_.Exception.Message)"; continue }
    } else {
        $r = $e.Current.BoundingRectangle
        [CS2]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle) | Out-Null
        [CS2]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 120
        [CS2]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [CS2]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 200
        [System.Windows.Forms.SendKeys]::SendWait("^a")
        if ($v -eq '') { [System.Windows.Forms.SendKeys]::SendWait("{DELETE}") } else { [System.Windows.Forms.SendKeys]::SendWait(($v -replace '([+^%~(){}\[\]])', '{$1}')) }
        [System.Windows.Forms.SendKeys]::SendWait("{ENTER}"); Start-Sleep -Milliseconds 250
    }
    $now = try { $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { '?' }
    "FIELD '$k' = '$now'"
}
foreach ($spec in @(@($On, 'On'), @($Off, 'Off'))) {
    foreach ($k in ($spec[0] -split ',' | Where-Object { $_ })) {
        $c = Row $k $CT::CheckBox
        if ($c.Count -eq 0) { "FLAG '$k': no check box"; continue }
        $tp = $c[0].GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ("$($tp.Current.ToggleState)" -ne $spec[1]) { $tp.Toggle(); Start-Sleep -Milliseconds 150 }
        "FLAG '$k' = $($tp.Current.ToggleState)"
    }
}
if ($Save) {
    $b = $win.FindFirst($TS::Descendants, (AndC (PC $A::ControlTypeProperty $CT::Button) (PC $A::NameProperty 'Save')))
    if ($b) { $r = $b.Current.BoundingRectangle; [CS2]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle) | Out-Null; [CS2]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 150; [CS2]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [CS2]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); "SAVED" } else { "no Save button" }
    Start-Sleep -Milliseconds 700
}


