# Close the editor's stray item windows (Material Editor, Texture Editor, Metamesh Editor ...) by a posted WM_CLOSE.
# Enter in the Resource Browser's search box opens the editor of a search's only match (import_batch.ps1's "already
# imported?" check does that), and such a window takes the keys meant for an inline rename: on 2026-10-25 22:3x the
# material names typed after Create went there and the materials stayed new_material. Run it before makemat.ps1.
param([int]$ProcessId)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class CE { [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); }
"@
$A = [System.Windows.Automation.AutomationElement]
$c = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $ProcessId)
$n = 0
foreach ($w in @($A::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $c)) | Where-Object { $_.Current.Name -match '^\w+ Editor ' }) {
    [void][CE]::PostMessage([IntPtr]$w.Current.NativeWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
    "closed: $($w.Current.Name)"
    $n++
    Start-Sleep -Milliseconds 500
}
"$n editor window(s) closed"
