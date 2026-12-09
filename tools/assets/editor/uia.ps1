# UIA helper for the editor: dump | invoke | expand | click | rightclick | dblclick | type | windows
param([int]$ProcessId = 39944, [string]$Action = "windows", [string]$Name = ".*", [string]$Type = "", [int]$Max = 200,
      [string]$Text = "", [int]$Index = 0, [string]$Within = "")
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class UK {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
  public static void Click(int x, int y, uint down, uint up, int times) {
    SetCursorPos(x, y); System.Threading.Thread.Sleep(250);
    for (int i = 0; i < times; i++) { mouse_event(down, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(60); mouse_event(up, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(90); }
  }
}
"@
[UK]::SetProcessDPIAware() | Out-Null
$A = [System.Windows.Automation.AutomationElement]
$cond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $ProcessId)
$wins = @($A::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond))
if ($Within) { $wins = @($wins | Where-Object { $_.Current.Name -match $Within }) }
function Kind($e) { try { $e.Current.ControlType.ProgrammaticName -replace 'ControlType\.', '' } catch { '?' } }
function All() { foreach ($w in $wins) { $w; $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) } }
function Pick() {
  @(All | Where-Object { try { $_.Current.Name -match $Name -and ($Type -eq '' -or (Kind $_) -eq $Type) } catch { $false } })
}
switch ($Action) {
  "windows" { foreach ($w in $wins) { $r = $w.Current.BoundingRectangle; "{0} [{1}] {2}x{3} at {4},{5}" -f $w.Current.Name, $w.Current.ClassName, $r.Width, $r.Height, $r.X, $r.Y } }
  "dump" {
    $n = 0
    foreach ($e in All) {
      try { $nm = $e.Current.Name; if ($nm -notmatch $Name -and $Name -ne '.*') { continue }; $k = Kind $e; if ($Type -and $k -ne $Type) { continue }
            $r = $e.Current.BoundingRectangle; "{0} '{1}' [{2}] {3:N0},{4:N0} {5:N0}x{6:N0}" -f $k, $nm, $e.Current.AutomationId, $r.X, $r.Y, $r.Width, $r.Height } catch { }
      if (++$n -ge $Max) { break }
    }
  }
  default {
    $els = Pick
    if ($els.Count -le $Index) { "no element matching '$Name' ($Type) [$($els.Count) found]"; exit 1 }
    $e = $els[$Index]
    $r = $e.Current.BoundingRectangle
    $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    "target: $(Kind $e) '$($e.Current.Name)' at $x,$y"
    if ($Within -and $Action -match "click") { foreach ($w in $wins) { [UK]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null }; Start-Sleep -Milliseconds 400 }
    switch ($Action) {
      "invoke" { try { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); "invoked" } catch { "no invoke ($($_.Exception.Message)): clicking"; [UK]::Click($x, $y, 2, 4, 1) } }
      "collapse" { try { $e.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); "collapsed" } catch { "no collapse: $($_.Exception.Message)" } }
      "expand" { try { $e.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); "expanded" } catch { "no expand: clicking"; [UK]::Click($x, $y, 2, 4, 1) } }
      "select" { try { $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); "selected" } catch { "no select: clicking"; [UK]::Click($x, $y, 2, 4, 1) } }
      "toggle" { try { $e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); "toggled: now $($e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState)" } catch { "no toggle: clicking"; [UK]::Click($x, $y, 2, 4, 1) } }
      "off" { $tp = $e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern); if ($tp.Current.ToggleState -eq "On") { $tp.Toggle() }; "now $($tp.Current.ToggleState)" }
      "on" { $tp = $e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern); if ($tp.Current.ToggleState -ne "On") { $tp.Toggle() }; "now $($tp.Current.ToggleState)" }
      "click" { [UK]::Click($x, $y, 2, 4, 1); "clicked" }
      "dblclick" { [UK]::Click($x, $y, 2, 4, 2); "double-clicked" }
      "rightclick" { [UK]::Click($x, $y, 8, 16, 1); "right-clicked" }
      "type" { try { $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text); "set value '$Text'" } catch { "no value pattern: $($_.Exception.Message)" } }
    }
  }
}




