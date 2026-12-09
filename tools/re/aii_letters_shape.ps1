param([string]$Out)
# Reflection-only shape of AII's letter path: the types' fields and properties, NPCInitiativeSystem's base and static members, and
# for each NPCInitiativeSystem method with a letter string, the methods it calls (call/callvirt/newobj) and who calls it.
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
$flags = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static,DeclaredOnly'
$res = New-Object System.Collections.Generic.List[string]
function Short([string]$n) { if ($n -match '^[A-Za-z_<>`0-9.]+$') { $n } else { 'obf' + ([Math]::Abs($n.GetHashCode()) % 100000) } }
function Sig($m) { try { (Short $m.Name) + '(' + (($m.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ', ') + ')' } catch { (Short $m.Name) + '(?)' } }
$types = try { $asm.GetTypes() } catch [Reflection.ReflectionTypeLoadException] { $_.Exception.Types | Where-Object { $_ } }
foreach ($tn in 'AIInfluence.PendingPlayerLetter', 'AIInfluence.PlayerMessengerRequest', 'AIInfluence.NPCInitiativeRequest', 'AIInfluence.NPCInitiativeSystem') {
    $t = $types | Where-Object { $_.FullName -eq $tn } | Select-Object -First 1
    if (-not $t) { $t = $types | Where-Object { $_.Name -eq ($tn -split '\.')[-1] } | Select-Object -First 1 }
    if (-not $t) { $res.Add("-- $tn not found"); continue }
    $res.Add("-- $($t.FullName) : $($t.BaseType.FullName)")
    foreach ($f in $t.GetFields($flags)) { $res.Add("   field $(if ($f.IsStatic) {'static '})$($f.FieldType.Name) $(Short $f.Name)") }
    foreach ($p in $t.GetProperties($flags)) { $res.Add("   prop $($p.PropertyType.Name) $(Short $p.Name)") }
    foreach ($c in $t.GetConstructors($flags)) { $res.Add("   ctor " + (Sig $c)) }
}
# Call graph inside NPCInitiativeSystem.
$sys = $types | Where-Object { $_.Name -eq 'NPCInitiativeSystem' } | Select-Object -First 1
$all = @($sys.GetMethods($flags)) + @($sys.GetConstructors($flags))
$callers = @{}
foreach ($m in $all) {
    $il = $null; try { $il = $m.GetMethodBody().GetILAsByteArray() } catch { }
    if (-not $il) { continue }
    $calls = New-Object System.Collections.Generic.List[string]
    $strs = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $il.Length - 4; $i++) {
        $op = $il[$i]
        $isCall = ($op -eq 0x28) -or ($op -eq 0x6F) -or ($op -eq 0x73)
        $tb = $il[$i + 4]
        if ($isCall -and (($tb -eq 0x06) -or ($tb -eq 0x0A) -or ($tb -eq 0x2B))) {
            $tok = [BitConverter]::ToInt32($il, $i + 1)
            try { $cm = $m.Module.ResolveMethod($tok); $nm = "$(Short $cm.DeclaringType.Name).$(Sig $cm)"; $calls.Add($nm); if ($cm.DeclaringType.Name -eq 'NPCInitiativeSystem') { $k = Sig $cm; if (-not $callers[$k]) { $callers[$k] = New-Object System.Collections.Generic.List[string] }; $callers[$k].Add((Sig $m)) } } catch { }
        }
        if ($op -eq 0x72 -and $il[$i + 4] -eq 0x70) { try { $strs.Add($m.Module.ResolveString([BitConverter]::ToInt32($il, $i + 1))) } catch { } }
    }
    $tag = ($strs | Where-Object { $_ -match 'NPC_MESSENGER|NPC_INITIATIVE|PostLetterNotice|Letter_' } | Select-Object -First 1)
    $res.Add("## $(if ($m.IsStatic) {'static '})$(Sig $m)  {$tag}")
    foreach ($c in ($calls | Select-Object -Unique)) { if ($c -match 'NPCInitiativeSystem|AIInfluence|Information|Pending|Messenger|Letter|Api|Event|Invoke|Add|Schedule|Request') { $res.Add("     -> $c") } }
}
$res.Add('#### callers')
foreach ($k in $callers.Keys) { $res.Add("$k <- " + (($callers[$k] | Select-Object -Unique) -join ' | ')) }
$res | Set-Content -Encoding utf8 $Out
