# Set fields of the Resource Browser's Animation clip inspector (the selected clip) by their labels.
#   -Fields "Priority=10;Param 1=0.27;Combat parameter id=onehanded_right"   (edit boxes: the first edit right of the label)
#   -On "client_prediction,enforce_root_rotation" -Off "cyclic"             (flag check boxes, by label)
#   -Save                                                                   (presses the inspector's Save)
# Edits are typed (click, select all, type, Enter) so the inspector takes them as a user's edit; a field out of view is
# scrolled to first (the inspector's scroll bar by the mouse wheel over the inspector).
param([int]$ProcessId, [string]$Fields = "", [string]$On = "", [string]$Off = "", [switch]$Save, [switch]$Verbose2)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class CS { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, int d, UIntPtr e); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); }
"@
[CS]::SetProcessDPIAware() | Out-Null
$A = [System.Windows.Automation.AutomationElement]
$cond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $ProcessId)
function Win { @($A::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) | Where-Object { $_.Current.Name -match 'Resource' } | Select-Object -First 1 }
function Els { (Win).FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }
function Kind($e) { $e.Current.ControlType.ProgrammaticName -replace 'ControlType\.', '' }
$TOP, $BOTTOM = 230, 800   # the inspector's visible rows (screen y)
function Wheel([int]$d) { [CS]::SetCursorPos(1200, 520) | Out-Null; Start-Sleep -Milliseconds 120; for ($k = 0; $k -lt [Math]::Abs($d); $k++) { [CS]::mouse_event(0x0800, 0, 0, $(if ($d -gt 0) { 120 } else { -120 }), [UIntPtr]::Zero); Start-Sleep -Milliseconds 80 }; Start-Sleep -Milliseconds 500 }
function Find-Row([string]$label, [string]$kind) {
    for ($try = 0; $try -lt 14; $try++) {
        $all = @(Els)
        $lab = $all | Where-Object { try { (Kind $_) -eq 'Text' -and $_.Current.Name -eq $label -and $_.Current.BoundingRectangle.X -gt 975 } catch { $false } } | Select-Object -First 1
        if ($lab) {
            $ly = $lab.Current.BoundingRectangle.Y + $lab.Current.BoundingRectangle.Height / 2
            if ($ly -lt $TOP) { Wheel 3; continue }
            if ($ly -gt $BOTTOM) { Wheel -3; continue }
            $lx = $lab.Current.BoundingRectangle.X
            $cands = $all | Where-Object { try { (Kind $_) -eq $kind -and [Math]::Abs(($_.Current.BoundingRectangle.Y + $_.Current.BoundingRectangle.Height / 2) - $ly) -lt 11 -and $_.Current.BoundingRectangle.X -gt $lx } catch { $false } } | Sort-Object { $_.Current.BoundingRectangle.X }
            return @($cands)
        }
        Wheel -3   # not found among the elements: scroll down and look again
    }
    return @()
}
foreach ($pair in ($Fields -split ';' | Where-Object { $_ -match '=' })) {
    $k, $v = $pair -split '=', 2
    $idx = 0
    if ($k -match '^(.*)#(\d)$') { $k = $Matches[1]; $idx = [int]$Matches[2] }
    $c = Find-Row $k 'Edit'
    if ($c.Count -le $idx) { "FIELD '$k': no edit box"; continue }
    $e = $c[$idx]; $r = $e.Current.BoundingRectangle
    [CS]::SetForegroundWindow([IntPtr](Win).Current.NativeWindowHandle) | Out-Null
    [CS]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 150
    [CS]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [CS]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 250
    [System.Windows.Forms.SendKeys]::SendWait("^a")
    $esc = ($v -replace '([+^%~(){}\[\]])', '{$1}')
    if ($v -eq '') { [System.Windows.Forms.SendKeys]::SendWait("{DELETE}") } else { [System.Windows.Forms.SendKeys]::SendWait($esc) }
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}"); Start-Sleep -Milliseconds 350
    $now = try { $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { '?' }
    "FIELD '$k' = '$now'"
}
foreach ($spec in @(@($On, 'On'), @($Off, 'Off'))) {
    foreach ($k in ($spec[0] -split ',' | Where-Object { $_ })) {
        $c = Find-Row $k 'CheckBox'
        if ($c.Count -eq 0) { "FLAG '$k': no check box"; continue }
        $tp = $c[0].GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ("$($tp.Current.ToggleState)" -ne $spec[1]) { $tp.Toggle(); Start-Sleep -Milliseconds 250 }
        "FLAG '$k' = $($tp.Current.ToggleState)"
    }
}
if ($Save) {
    $b = @(Els) | Where-Object { try { (Kind $_) -eq 'Button' -and $_.Current.Name -eq 'Save' -and $_.Current.BoundingRectangle.X -gt 975 } catch { $false } } | Select-Object -First 1
    if ($b) { $r = $b.Current.BoundingRectangle; [CS]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 150; [CS]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [CS]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); "SAVED" } else { "no Save button" }
    Start-Sleep -Milliseconds 800
}
