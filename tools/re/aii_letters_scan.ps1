param([string]$Pattern = 'NPC_MESSENGER|letter notice|Scheduled response|Delivering player|Player sent message|LetterDelivered|Player read message', [string]$Out)
# Reads AIInfluence.dll reflection-only (no code runs): every method whose IL loads a string matching $Pattern, with its
# declaring type, signature and all its strings. For R-160's AII letters bridge (LIVING_LETTERS.md).
$g = 'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord'
$dirs = @("$g\bin\Win64_Shipping_Client", "$g\Modules\AIInfluence\bin\Win64_Shipping_Client", "$g\Modules\SandBox\bin\Win64_Shipping_Client",
          "$g\Modules\SandBoxCore\bin\Win64_Shipping_Client", "$g\Modules\StoryMode\bin\Win64_Shipping_Client", "$g\Modules\NavalDLC\bin\Win64_Shipping_Client")
[AppDomain]::CurrentDomain.add_ReflectionOnlyAssemblyResolve({
    param($s, $e)
    $n = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    foreach ($d in $dirs) { $p = Join-Path $d "$n.dll"; if (Test-Path $p) { return [Reflection.Assembly]::ReflectionOnlyLoadFrom($p) } }
    try { return [Reflection.Assembly]::ReflectionOnlyLoad($e.Name) } catch { return $null }
})
$asm = [Reflection.Assembly]::ReflectionOnlyLoadFrom("$g\Modules\AIInfluence\bin\Win64_Shipping_Client\AIInfluence.dll")
try { $types = $asm.GetTypes() } catch [Reflection.ReflectionTypeLoadException] { $types = $_.Exception.Types | Where-Object { $_ } }
$flags = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static,DeclaredOnly'
$res = New-Object System.Collections.Generic.List[string]
$res.Add("types: $($types.Count)")
foreach ($t in $types) {
    $ms = @(); try { $ms = @($t.GetMethods($flags)) + @($t.GetConstructors($flags)) } catch { continue }
    foreach ($m in $ms) {
        $il = $null; try { $b = $m.GetMethodBody(); if ($b) { $il = $b.GetILAsByteArray() } } catch { }
        if (-not $il) { continue }
        $strs = New-Object System.Collections.Generic.List[string]
        for ($i = 0; $i -lt $il.Length - 4; $i++) {
            if ($il[$i] -eq 0x72 -and $il[$i + 4] -eq 0x70) {
                $tok = [BitConverter]::ToInt32($il, $i + 1)
                try { $strs.Add($m.Module.ResolveString($tok)) } catch { }
            }
        }
        if (($strs | Where-Object { $_ -match $Pattern }).Count -gt 0) {
            $sig = try { ($m.GetParameters() | ForEach-Object { "$($_.ParameterType.Name) $($_.Name)" }) -join ', ' } catch { '?' }
            $ret = try { $m.ReturnType.Name } catch { '?' }
            $res.Add("== $($t.FullName) :: $ret $($m.Name)($sig)  [static=$($m.IsStatic) public=$($m.IsPublic)]")
            foreach ($s in ($strs | Select-Object -Unique)) { if ($s.Length -gt 0) { $res.Add("   '" + ($s -replace "`r?`n", ' ').Substring(0, [Math]::Min(140, $s.Length)) + "'") } }
        }
    }
}
$res | Set-Content -Encoding utf8 $Out
