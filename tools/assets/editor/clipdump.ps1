# Select a clip in the Resource Browser's list and print its Animation clip inspector: each label with the values of
# the edit boxes and buttons on its row (y within 12 px), scrolling the inspector to read it all.
param([int]$ProcessId, [string]$Clip)
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$S\uia.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class WH5 { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, int d, UIntPtr e); }
"@
[WH5]::SetProcessDPIAware() | Out-Null
powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'Resource' -Type ListItem -Name ("^" + [regex]::Escape($Clip) + "$") | Out-Null
Start-Sleep -Milliseconds 1800
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [System.Windows.Automation.AutomationElement]
$cond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $ProcessId)
$seen = @{}
for ($page = 0; $page -lt 6; $page++) {
    $w = @($A::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) | Where-Object { $_.Current.Name -match 'Resource' } | Select-Object -First 1
    $els = @($w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) | Where-Object { try { $_.Current.BoundingRectangle.X -gt 975 -and $_.Current.BoundingRectangle.Y -lt 2000 } catch { $false } }
    $rows = @{}
    foreach ($e in $els) {
        try {
            $r = $e.Current.BoundingRectangle; $k = $e.Current.ControlType.ProgrammaticName -replace 'ControlType\.', ''
            $v = $e.Current.Name
            if ($k -eq 'Edit') { try { $v = $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { } }
            if ($k -eq 'CheckBox') { try { $v = "[" + $e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState + "]" } catch { } }
            if (-not $v -or $k -match 'Group|Custom|Pane|ScrollBar|Thumb|Window') { continue }
            $y = [int]($r.Y / 12)
            if (-not $rows.ContainsKey($y)) { $rows[$y] = New-Object System.Collections.ArrayList }
            [void]$rows[$y].Add(@([int]$r.X, "$k=$v"))
        } catch { }
    }
    foreach ($y in ($rows.Keys | Sort-Object)) {
        $line = ($rows[$y] | Sort-Object { $_[0] } | ForEach-Object { $_[1] }) -join ' | '
        if (-not $seen.ContainsKey($line)) { $seen[$line] = $true; $line }
    }
    [WH5]::SetCursorPos(1200, 600) | Out-Null; Start-Sleep -Milliseconds 200
    for ($k = 0; $k -lt 5; $k++) { [WH5]::mouse_event(0x0800, 0, 0, -120, [UIntPtr]::Zero); Start-Sleep -Milliseconds 100 }
    Start-Sleep -Milliseconds 600
}
