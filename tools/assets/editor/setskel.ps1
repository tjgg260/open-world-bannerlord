# Set the Owner Skeleton of skeleton animations in the Resource Browser (without it a clip on the animation won't save:
# "Please set owner skeleton name for anim"): for each name, search it, select it, pick the skeleton in the field that
# shows None, and press the inspector's Save. An animation that already shows the skeleton is skipped.
#   setskel.ps1 -ProcessId <editor> -Names cwe_ready_swing_045_2h,... [-Skeleton human_skeleton]
param([int]$ProcessId, [string[]]$Names, [string]$Skeleton = 'human_skeleton')
$SP = Split-Path -Parent $MyInvocation.MyCommand.Path
$u = "$SP\uia.ps1"
Add-Type -AssemblyName System.Windows.Forms
function UIA([string[]]$a) { powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId @a }
function Search([string]$t) {
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Edit', '-Name', '^$', '-Index', '1') | Out-Null
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait("^a")
    [System.Windows.Forms.SendKeys]::SendWait($t)
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
    Start-Sleep -Milliseconds 1800
}
foreach ($n in $Names) {
    Search $n
    if (-not (UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'ListItem', '-Name', "^$n$", '-Max', '2'))) { "$n : not in the list"; continue }
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'ListItem', '-Name', "^$n$") | Out-Null
    Start-Sleep -Milliseconds 1500
    if (UIA @('-Action', 'dump', '-Within', 'Resource', '-Type', 'Button', '-Name', "^$Skeleton$", '-Max', '2')) { "$n : already $Skeleton"; continue }
    $p = powershell -ExecutionPolicy Bypass -File "$SP\pickres.ps1" -ProcessId $ProcessId -Within 'Resource' -Current 'None' -Pick $Skeleton
    if ("$p" -notmatch [regex]::Escape($Skeleton)) { "$n : skeleton not set ($p)"; continue }
    UIA @('-Action', 'click', '-Within', 'Resource', '-Type', 'Button', '-Name', '^Save$') | Out-Null
    Start-Sleep -Milliseconds 900
    "$n : $Skeleton, saved"
    if (-not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { "the editor exited"; exit 2 }
}
