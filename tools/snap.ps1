# Playtest snapshot: what the player sees now, and where they are.
#   .\snap.ps1                      asks the running game (Gameplay/Playtest/PlaytestSnap) for snap_NNN.png + snap_NNN.txt
#   .\snap.ps1 -Module <name>       another installed copy of the module (default CalradiaWorldEngine)
# The game takes the screenshot itself (works in fullscreen). If the game is not running or does not answer within
# -Timeout seconds, the Bannerlord window is captured from the desktop instead (a borderless/windowed game only; a
# fullscreen one may come out black) and the script says so.
param([string]$Module = "CalradiaWorldEngine", [int]$Timeout = 10)

$game = "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
$folder = "$game\Modules\$Module\playtest"
New-Item -ItemType Directory -Force $folder | Out-Null
$before = @(Get-ChildItem $folder -Filter "snap_*.done" -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
$proc = Get-Process Bannerlord -ErrorAction SilentlyContinue | Select-Object -First 1

if ($proc) {
    Set-Content "$folder\snap_request.txt" (Get-Date -Format "yyyy-MM-dd HH:mm:ss")
    $deadline = (Get-Date).AddSeconds($Timeout)
    while ((Get-Date) -lt $deadline) {
        $new = Get-ChildItem $folder -Filter "snap_*.done" -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Name } | Sort-Object Name | Select-Object -Last 1
        if ($new) {
            $stem = Join-Path $folder ($new.BaseName)
            Write-Host "png: $stem.png"
            Write-Host "txt: $stem.txt"
            $status = Get-Content $new.FullName -Raw
            if ($status -notmatch "ok") { Write-Host "note: $status" }
            Write-Host ""
            Get-Content "$stem.txt"
            exit 0
        }
        Start-Sleep -Milliseconds 250
    }
    Remove-Item "$folder\snap_request.txt" -ErrorAction SilentlyContinue
    Write-Host "The game did not answer within $Timeout s (not in the open world yet, a loading screen, or paused) -- desktop capture instead."
} else {
    Write-Host "Bannerlord is not running -- desktop capture instead."
}

# Fallback: the Bannerlord window (or the whole primary screen) from the desktop.
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SnapWin {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
}
"@
$n = 1
while ((Test-Path ("$folder\snap_{0:D3}.png" -f $n)) -or (Test-Path ("$folder\snap_{0:D3}.txt" -f $n))) { $n++ }
$stem = "$folder\snap_{0:D3}" -f $n
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$what = "the primary screen"
if ($proc -and $proc.MainWindowHandle -ne [IntPtr]::Zero) {
    $r = New-Object SnapWin+RECT
    if ([SnapWin]::GetWindowRect($proc.MainWindowHandle, [ref]$r) -and ($r.Right - $r.Left) -gt 0) {
        $bounds = New-Object System.Drawing.Rectangle $r.Left, $r.Top, ($r.Right - $r.Left), ($r.Bottom - $r.Top)
        $what = "the Bannerlord window"
    }
}
$bmp = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
$bmp.Save("$stem.png", [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Set-Content "$stem.txt" ("snap {0:D3} at {1} -- DESKTOP CAPTURE of {2} (the game did not answer: no position or world details)" -f $n, (Get-Date -Format "yyyy-MM-dd HH:mm:ss"), $what)
Set-Content "$stem.done" "desktop"
Write-Host "png: $stem.png (desktop capture of $what)"
Write-Host "txt: $stem.txt"
