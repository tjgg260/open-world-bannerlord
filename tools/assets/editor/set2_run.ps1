# Poly Haven set 2 (tools/assets/natural/set2_manifest.tsv) into the import module, in the open editor:
#   set2_run.ps1 -Phase stage                         (no editor needed: copies FBX and textures to AssetSources\cwe_set2)
#   set2_run.ps1 -ProcessId <editor> -Phase textures  (import_batch.ps1 on the PNGs; 2048s take ~2 min each)
#   set2_run.ps1 -ProcessId <editor> -Phase materials (rocks_run.ps1 -MaterialsOnly with set 2's bases)
#   set2_run.ps1 -ProcessId <editor> -Phase probe     (one plant material selected: its check boxes and combo boxes
#                                                      dumped to set2_probe.txt, nothing clicked; for the alpha-test pass)
#   set2_run.ps1 -ProcessId <editor> -Phase meshes    (the FBX: unit m, Z-up off, physics shapes on)
# Assets whose review column starts "hold" are left out. Textures are staged as <base>_d.png / <base>_n.png for the
# material <base>_mat (make_scan.py wrote them as <base>_mat_d / _n), the naming rocks_run.ps1 and makemat.ps1 use.
param([int]$ProcessId, [ValidateSet('stage', 'textures', 'materials', 'probe', 'meshes')][string]$Phase = 'stage',
      [string]$Src = 'C:\Users\tjgg2\cwe_asset_sources\processed_set2', [string]$Folder = 'cwe_set2')
$S = Split-Path -Parent $MyInvocation.MyCommand.Path
$manifest = Join-Path $S '..\natural\set2_manifest.tsv'
$dst = Join-Path $env:LOCALAPPDATA "CWEEditorRoot\Modules\CWEAnimalImport\AssetSources\$Folder"
$rows = @(Import-Csv $manifest -Delimiter "`t" | Where-Object { $_.review -notmatch '^hold' })
$bases = @($rows | ForEach-Object { $_.materials -split ',' } | Where-Object { $_ } | Sort-Object -Unique | ForEach-Object { $_ -replace '_mat$', '' })
$plants = @($rows | Where-Object { $_.plant -eq 'yes' } | ForEach-Object { $_.materials -split ',' } | Sort-Object -Unique)
"set 2: $($rows.Count) assets, $($bases.Count) materials ($($plants.Count) alpha-cut plant ones)"

switch ($Phase) {
    'stage' {
        if (Get-Process Bannerlord* -ErrorAction SilentlyContinue) { 'Bannerlord is running: staging only touches the import module, carrying on' }
        $tex = Join-Path $dst 'textures'
        New-Item -ItemType Directory -Force $dst, $tex | Out-Null
        $n = 0; $t = 0
        foreach ($r in $rows) {
            $f = Join-Path $Src "$($r.asset)\$($r.asset).fbx"
            if (Test-Path $f) { Copy-Item $f $dst -Force; $n++ } else { "missing: $f" }
        }
        foreach ($b in $bases) {
            foreach ($k in 'd', 'n') {
                $hit = Get-ChildItem $Src -Recurse -File -Filter "${b}_mat_$k.png" | Select-Object -First 1
                if ($hit) { Copy-Item $hit.FullName (Join-Path $tex "${b}_$k.png") -Force; $t++ } else { "missing: ${b}_mat_$k.png" }
            }
        }
        "staged $n FBX in $dst and $t textures in $tex"
    }
    'textures' {
        powershell -ExecutionPolicy Bypass -File "$S\import_batch.ps1" -ProcessId $ProcessId -Dir (Join-Path $dst 'textures') -Filter '*.png'
    }
    'materials' {
        powershell -ExecutionPolicy Bypass -File "$S\rocks_run.ps1" -ProcessId $ProcessId -Bases $bases -Folder $Folder -MaterialsOnly
    }
    'probe' {
        $m = $plants | Select-Object -First 1
        $u = "$S\uia.ps1"
        powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'Resource' -Type Edit -Name '^$' -Index 1 | Out-Null
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.SendKeys]::SendWait("^a$m{ENTER}")
        Start-Sleep -Milliseconds 1800
        powershell -ExecutionPolicy Bypass -File "$S\close_editors.ps1" -ProcessId $ProcessId | Out-Null
        powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action click -Within 'Resource' -Type ListItem -Name ("^" + [regex]::Escape($m) + "$") | Out-Null
        Start-Sleep -Milliseconds 1500
        $out = Join-Path $S 'set2_probe.txt'
        "material $m" | Set-Content $out -Encoding UTF8
        foreach ($ty in 'CheckBox', 'ComboBox', 'Button', 'Text') {
            "== $ty" | Add-Content $out -Encoding UTF8
            powershell -ExecutionPolicy Bypass -File $u -ProcessId $ProcessId -Action dump -Within 'Resource' -Type $ty -Max 200 | Add-Content $out -Encoding UTF8
        }
        "probe written: $out"
    }
    'meshes' {
        powershell -ExecutionPolicy Bypass -File "$S\rocks_run.ps1" -ProcessId $ProcessId -Bases $bases -Folder $Folder -GeoPattern 'cwe_*_geo.tpac'
    }
}
