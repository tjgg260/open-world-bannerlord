using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Offline reader (Cecil only: never loads or runs a mod's code): every mission behaviour a mod adds, the overrides it declares,
// and every Harmony patch it aims at Mission / Agent / behaviour types. One TSV row per finding.
static class P
{
    static readonly HashSet<string> Roots = new HashSet<string> { "MissionBehavior", "MissionLogic", "MissionView", "MissionNetwork" };
    static readonly string[] Overrides = { "OnMissionTick", "OnPreDisplayMissionTick", "OnAgentBuild", "OnAgentCreated", "OnAgentRemoved", "OnAgentHit", "OnScoreHit",
        "OnMissionScreenTick", "OnAgentDeleted", "OnAgentFleeing", "AfterStart", "OnBehaviorInitialize", "OnMissionModeChange", "OnEndMission" };
    static readonly HashSet<string> Aimed = new HashSet<string> { "Mission", "Agent", "MissionBehavior", "MissionLogic", "MissionView", "Formation", "Team", "MissionScreen", "MissionState", "MissionCombatMechanicsHelper" };

    static bool AllTargets;
    static int Main(string[] a)
    {
        string modules = a[0], outp = a[1]; AllTargets = a.Length > 2 && a[2] == "all";
        var res = new DefaultAssemblyResolver();
        string game = Path.GetFullPath(Path.Combine(modules, ".."));
        res.AddSearchDirectory(Path.Combine(game, "bin", "Win64_Shipping_Client"));
        foreach (string core in new[] { "Bannerlord.Harmony", "Native", "SandBox", "StoryMode", "NavalDLC", "Bannerlord.ButterLib", "Bannerlord.UIExtenderEx", "Bannerlord.MBOptionScreen" })
            res.AddSearchDirectory(Path.Combine(modules, core, "bin", "Win64_Shipping_Client"));
        var rows = new List<string>();
        foreach (string mod in Directory.GetDirectories(modules))
        {
            string name = Path.GetFileName(mod);
            if (name.StartsWith("scratch") || name.StartsWith("CWE") || name.StartsWith("CalradiaWorldEngine") || name == "Native" || name == "SandBox" || name == "StoryMode" || name == "NavalDLC" || name == "CustomBattle") continue;
            string bin = Path.Combine(mod, "bin", "Win64_Shipping_Client");
            if (!Directory.Exists(bin)) continue;
            foreach (string dll in Directory.GetFiles(bin, "*.dll"))
            {
                string fn = Path.GetFileName(dll);
                if (fn.StartsWith("TaleWorlds.") || fn.StartsWith("System.") || fn.StartsWith("Mono.") || fn == "0Harmony.dll" || fn.StartsWith("Microsoft.") || fn.StartsWith("SandBox") || fn.StartsWith("StoryMode") || fn.StartsWith("NavalDLC")) continue;
                try { Scan(name, fn, dll, res, rows); }
                catch (Exception e) { rows.Add(string.Join("\t", "ERROR", name, fn, e.GetType().Name, "", "", "")); }
            }
        }
        File.WriteAllLines(outp, rows);
        Console.WriteLine(rows.Count + " rows");
        return 0;
    }

    static void Scan(string name, string fn, string dll, IAssemblyResolver res, List<string> rows)
    {
        ModuleDefinition md = ModuleDefinition.ReadModule(dll, new ReaderParameters { InMemory = true, AssemblyResolver = res });
        var types = new List<TypeDefinition>();
        try { types = md.GetTypes().ToList(); } catch (Exception) { }
        var local = new Dictionary<string, TypeDefinition>();
        foreach (TypeDefinition t in types) local[t.FullName] = t;
        var behaviours = new Dictionary<string, TypeDefinition>();
        foreach (TypeDefinition t in types) { try { if (RootOf(t, local) != null) behaviours[t.FullName] = t; } catch (Exception) { } }
        var added = new Dictionary<string, string>();
        foreach (TypeDefinition t in types)
        {
            IList<MethodDefinition> methods; try { methods = t.Methods; } catch (Exception) { continue; }
            foreach (MethodDefinition m in methods)
            {
                try
                {
                    if (!m.HasBody) continue;
                    if (!m.Body.Instructions.Any(i => i.Operand is MethodReference mr && mr.Name == "AddMissionBehavior")) continue;
                    foreach (Instruction i in m.Body.Instructions)
                        if (i.OpCode.Code == Code.Newobj && i.Operand is MethodReference ctor && behaviours.ContainsKey(ctor.DeclaringType.FullName))
                            added[ctor.DeclaringType.FullName] = t.Name + "." + m.Name;
                }
                catch (Exception) { }
            }
        }
        foreach (var kv in behaviours)
        {
            TypeDefinition t = kv.Value;
            var ov = new List<string>();
            try { ov = Overrides.Where(o => t.Methods.Any(m => m.Name == o && m.IsVirtual && !m.IsAbstract)).ToList(); } catch (Exception) { }
            added.TryGetValue(kv.Key, out string where);
            rows.Add(string.Join("\t", "BEHAVIOUR", name, fn, kv.Key, RootOf(kv.Value, local), where ?? "", string.Join(",", ov)));
        }
        // Manual patches: ldtoken <type> ... ldstr "Name" close together (AccessTools.Method(typeof(T), "Name")) in a method that mentions Harmony.
        foreach (TypeDefinition t in types)
        {
            IList<MethodDefinition> ms; try { ms = t.Methods; } catch (Exception) { continue; }
            foreach (MethodDefinition m in ms)
            {
                try
                {
                    if (!m.HasBody) continue;
                    var ins = m.Body.Instructions;
                    if (!ins.Any(i => i.Operand is MethodReference mr && (mr.DeclaringType.Name == "Harmony" || mr.DeclaringType.Name == "AccessTools") )) continue;
                    for (int k = 0; k < ins.Count; k++)
                    {
                        if (ins[k].OpCode.Code != Code.Ldtoken || !(ins[k].Operand is TypeReference tr) || !(AllTargets || Aimed.Contains(tr.Name))) continue;
                        for (int j = k + 1; j < Math.Min(ins.Count, k + 6); j++)
                            if (ins[j].OpCode.Code == Code.Ldstr) { rows.Add(string.Join("	", "MANUAL", name, fn, t.FullName + "." + m.Name, tr.Name + "." + (string)ins[j].Operand, "", "")); break; }
                    }
                }
                catch (Exception) { }
            }
        }
        foreach (TypeDefinition t in types)
        {
            try
            {
                string classTarget = null;
                foreach (CustomAttribute c in t.CustomAttributes)
                    if (c.AttributeType.Name == "HarmonyPatch")
                        foreach (var arg in c.ConstructorArguments) if (arg.Value is TypeReference tr) classTarget = tr.Name;
                foreach (MethodDefinition m in t.Methods)
                {
                    string target = classTarget, meth = null;
                    bool any = false;
                    foreach (CustomAttribute c in m.CustomAttributes)
                    {
                        if (c.AttributeType.Name != "HarmonyPatch") continue;
                        any = true;
                        foreach (var arg in c.ConstructorArguments)
                        {
                            if (arg.Value is TypeReference tr) target = tr.Name;
                            else if (arg.Value is string s && meth == null) meth = s;
                        }
                    }
                    if (!any && classTarget == null) continue;
                    if (target != null && (AllTargets || Aimed.Contains(target)) && (any || m.CustomAttributes.Any(c => c.AttributeType.Name.StartsWith("Harmony"))))
                        rows.Add(string.Join("\t", "PATCH", name, fn, t.FullName, target + "." + (meth ?? "(" + m.Name + ")"), PatchKind(m), ""));
                }
            }
            catch (Exception) { }
        }
    }

    static string PatchKind(MethodDefinition m)
    {
        string k = m.Name;
        foreach (string h in new[] { "Prefix", "Postfix", "Transpiler", "Finalizer" })
            if (m.CustomAttributes.Any(c => c.AttributeType.Name == "Harmony" + h)) k = h;
        return k + (m.ReturnType.Name == "Boolean" ? ":bool" : "");
    }

    static string RootOf(TypeDefinition t, Dictionary<string, TypeDefinition> local)
    {
        TypeReference b = t.BaseType;
        for (int guard = 0; b != null && guard < 20; guard++)
        {
            if (b.Namespace != null && b.Namespace.StartsWith("TaleWorlds") && (Roots.Contains(b.Name) || (b.Name.StartsWith("Mission") && !b.Name.EndsWith("Handler")))) return b.Name;
            if (local.TryGetValue(b.FullName, out TypeDefinition bt)) b = bt.BaseType; else return null;
        }
        return null;
    }
}
