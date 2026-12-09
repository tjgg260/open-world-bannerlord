using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;

// HarmonyCheck.exe <a copy of someone else's mod dll> --foreign <out.tsv>
//
// Another author's mod against the installed game, no game run. Always point it at a COPY of the DLL outside the game's
// Modules folder. What it records, one tab-separated line each (tools/design/MOD_INTEGRATION.md reads these):
//
//   TYPELOAD   a class of the mod the CLR will not load on this game (a removed base, a new abstract member)
//   MISSREF    a call/field/type reference into the game that does not resolve, with the methods holding it: the method
//              throws MissingMethodException the first time it runs (a daily tick that does stops all daily ticks)
//   ORPHAN     an "override" whose base method no longer exists: it compiles to a new slot, nobody calls it
//   PATCH      a [HarmonyPatch] class put through the real PatchClassProcessor on the real assemblies (Prepare, TargetMethod,
//              transpilers all run): ok + each target, or error + what it declared
//   PARAM      a patch method's injected parameter that does not fit the target (Harmony does not check types)
//   LOOKUP     a constant by-name reflection lookup that finds nothing (StaticScan)
//   MANUAL     a Harmony.Patch / CreateClassProcessor call site in the mod, for reading by hand
//
// The mod's SubModule never runs; only Prepare / TargetMethod(s) / transpilers do.
namespace HarmonyCheck
{
    internal static class Foreign
    {
        private static readonly string[] Deps = { "Bannerlord.MBOptionScreen", "Bannerlord.UIExtenderEx", "Bannerlord.ButterLib" };
        private static TextWriter _out;

        private static void Rec(params string[] fields)
        {
            _out.WriteLine(string.Join("\t", fields.Select(Program.Clean)));
            _out.Flush();
        }

        public static int Run(string modDll, string outPath)
        {
            foreach (string m in Deps) Program.Dirs.Add(Path.Combine(Program.Game, "Modules", m, "bin", "Win64_Shipping_Client"));
            _out = outPath == null ? Console.Out : new StreamWriter(outPath, false, new UTF8Encoding(false));
            Child.StandInEngine();

            var resolver = new DefaultAssemblyResolver();
            foreach (string d in Program.Dirs.Where(Directory.Exists)) resolver.AddSearchDirectory(d);
            ModuleDefinition module = ModuleDefinition.ReadModule(modDll, new ReaderParameters { AssemblyResolver = resolver });

            Rec("REFS", string.Join(" ", module.AssemblyReferences.Select(a => a.Name + "=" + a.Version)));
            foreach (CustomAttribute a in module.Assembly.CustomAttributes.Where(a => a.AttributeType.Name.Contains("TargetFramework") || a.AttributeType.Name.Contains("AssemblyFileVersion")))
                Rec("ASMATTR", a.AttributeType.Name, a.ConstructorArguments.Count > 0 ? a.ConstructorArguments[0].Value?.ToString() : "");

            MissingReferences(module);
            Assembly asm = Assembly.LoadFrom(modDll);
            Type[] types = LoadTypes(asm);
            OrphanOverrides(types, asm);
            Lookups(module);
            ManualSites(module);
            Patches(types);
            return 0;
        }

        private static bool Game(string scope)
        {
            if (scope == null) return false;
            return scope.StartsWith("TaleWorlds.") || scope.StartsWith("SandBox") || scope.StartsWith("StoryMode") || scope.StartsWith("NavalDLC");
        }

        private static string ScopeOf(TypeReference t)
        {
            while (t is TypeSpecification s) t = s.ElementType;
            while (t.DeclaringType != null) t = t.DeclaringType;
            return (t.Scope as AssemblyNameReference)?.Name;
        }

        /// <summary>Every member and type reference into the game's assemblies, resolved by Cecil against the installed ones.</summary>
        private static void MissingReferences(ModuleDefinition module)
        {
            var holders = new Dictionary<string, HashSet<string>>();
            int checkedRefs = 0, unreadBodies = 0;
            void Check(object operand, string holder)
            {
                string missing = null;
                try
                {
                    switch (operand)
                    {
                        case MethodReference mr when !(mr is MethodDefinition):
                            if (!Game(ScopeOf(mr.DeclaringType))) return;
                            checkedRefs++;
                            if (mr.Resolve() == null) missing = "method " + mr.GetElementMethod().FullName;
                            break;
                        case FieldReference fr when !(fr is FieldDefinition):
                            if (!Game(ScopeOf(fr.DeclaringType))) return;
                            checkedRefs++;
                            if (fr.Resolve() == null) missing = "field " + fr.FullName;
                            break;
                        case TypeReference tr when !(tr is TypeDefinition):
                            if (tr is GenericParameter || !Game(ScopeOf(tr))) return;
                            checkedRefs++;
                            if (tr.Resolve() == null) missing = "type " + tr.FullName;
                            break;
                    }
                }
                catch (AssemblyResolutionException e) { missing = "assembly " + e.AssemblyReference.Name + " for " + operand; }
                if (missing == null) return;
                if (!holders.TryGetValue(missing, out HashSet<string> set)) holders[missing] = set = new HashSet<string>();
                set.Add(holder);
            }
            foreach (TypeDefinition t in module.GetTypes())
            {
                if (t.BaseType != null) Check(t.BaseType, t.FullName + " (base)");
                foreach (InterfaceImplementation i in t.Interfaces) Check(i.InterfaceType, t.FullName + " (interface)");
                foreach (FieldDefinition f in t.Fields) Check(f.FieldType, t.FullName + "." + f.Name + " (field type)");
                foreach (MethodDefinition m in t.Methods)
                {
                    Check(m.ReturnType, t.FullName + "." + m.Name + " (signature)");
                    foreach (ParameterDefinition p in m.Parameters) Check(p.ParameterType, t.FullName + "." + m.Name + " (signature)");
                    if (!m.HasBody) continue;
                    Mono.Cecil.Cil.MethodBody body;
                    try { body = m.Body; }
                    catch (Exception e) when (e is InvalidOperationException || e is IndexOutOfRangeException || e is ArgumentOutOfRangeException)
                    {
                        unreadBodies++;   // obfuscated IL Cecil can't decode: skip that method, read the rest
                        continue;
                    }
                    foreach (VariableDefinition v in body.Variables) Check(v.VariableType, t.FullName + "." + m.Name + " (local)");
                    foreach (Instruction i in body.Instructions)
                        if (i.Operand is MemberReference) Check(i.Operand, t.FullName + "." + m.Name);
                }
            }
            Rec("REFCOUNT", checkedRefs.ToString());
            if (unreadBodies > 0) Rec("UNREADBODY", unreadBodies.ToString());
            foreach (KeyValuePair<string, HashSet<string>> kv in holders.OrderBy(k => k.Key))
                Rec("MISSREF", kv.Key, string.Join(" | ", kv.Value.OrderBy(s => s)));
        }

        private static Type[] LoadTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException e)
            {
                foreach (string s in e.LoaderExceptions.Where(x => x != null).Select(x => x.Message).Distinct()) Rec("TYPELOAD", s);
                return e.Types.Where(t => t != null).ToArray();
            }
        }

        /// <summary>An override whose base went away compiles to a new virtual: no error, and nobody calls it again.</summary>
        private static void OrphanOverrides(IEnumerable<Type> types, Assembly asm)
        {
            foreach (Type t in types)
            {
                MethodInfo[] methods;
                try { methods = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                catch (Exception e) { Rec("TYPELOAD", t.FullName + ": " + e.Message); continue; }
                foreach (MethodInfo m in methods)
                {
                    try
                    {
                        if (!m.IsVirtual || (m.Attributes & System.Reflection.MethodAttributes.NewSlot) != 0) continue;
                        if (m.GetBaseDefinition() == m) Rec("ORPHAN", t.FullName, Program.Describe(m));
                    }
                    catch (Exception e) { Rec("TYPELOAD", Program.Describe(m) + ": " + e.Message); }
                }
            }
        }

        private static void Lookups(ModuleDefinition module)
        {
            var scan = new StaticScan(module, (m, off) => $"{m.DeclaringType.FullName}.{m.Name}");
            foreach (MethodDefinition m in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
            {
                try { scan.Method(m); }
                catch (Exception e) { Rec("LOOKUPERR", m.FullName, e.Message); }
            }
            Rec("LOOKUPCOUNT", scan.Checked.ToString(), scan.Unchecked.ToString());
            foreach (string s in scan.Misses.Distinct()) Rec("LOOKUP", s);
            foreach (string s in scan.Errors.Distinct()) Rec("LOOKUPAMBIG", s);
        }

        private static void ManualSites(ModuleDefinition module)
        {
            foreach (MethodDefinition m in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
            {
                IEnumerable<Instruction> code;
                try { code = m.Body.Instructions; }
                catch (Exception e) when (e is InvalidOperationException || e is IndexOutOfRangeException || e is ArgumentOutOfRangeException) { continue; }
                foreach (Instruction i in code)
                {
                    if (!(i.Operand is MethodReference r) || r.DeclaringType.FullName != "HarmonyLib.Harmony") continue;
                    if (r.Name == "Patch" || r.Name == "PatchAll" || r.Name == "CreateClassProcessor" || r.Name == "CreateReversePatcher")
                        Rec("MANUAL", r.Name, m.DeclaringType.FullName + "." + m.Name);
                }
            }
        }

        /// <summary>Every class with a class-level [HarmonyPatch], as the three mods' own loops pick them.</summary>
        private static void Patches(IEnumerable<Type> types)
        {
            int n = 0;
            foreach (Type t in types)
            {
                bool has;
                try { has = t.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0; }
                catch (Exception e) { Rec("PATCH", t.FullName, "attrerror", "", "", e.Message); continue; }
                if (!has) continue;
                n++;
                string declared = Declared(t);
                var h = new Harmony("foreigncheck." + n);
                try
                {
                    List<MethodInfo> done = h.CreateClassProcessor(t).Patch();
                    List<MethodBase> targets = h.GetPatchedMethods().ToList();
                    if (targets.Count == 0)
                        Rec("PATCH", t.FullName, done == null ? "none" : "skipped", declared, "", "no method patched (Prepare false, no attribute body, or optional)");
                    foreach (MethodBase target in targets)
                    {
                        Patches info = Harmony.GetPatchInfo(target);
                        var kinds = new List<string>();
                        void Kind(string k, IEnumerable<Patch> ps)
                        {
                            foreach (Patch p in ps.Where(p => p.owner == h.Id))
                            {
                                kinds.Add(k);
                                if (k == "transpiler") continue;
                                foreach (string why in Child.CheckParams(target, p.PatchMethod))
                                    Rec("PARAM", t.FullName, Program.Describe(target), k + " " + p.PatchMethod.Name, why);
                            }
                        }
                        Kind("prefix", info.Prefixes);
                        Kind("postfix", info.Postfixes);
                        Kind("transpiler", info.Transpilers);
                        Kind("finalizer", info.Finalizers);
                        Rec("PATCH", t.FullName, "ok", Program.Describe(target), string.Join("+", kinds), "");
                    }
                }
                catch (Exception e)
                {
                    Rec("PATCH", t.FullName, "error", declared, "", Inner(e));
                }
            }
        }

        private static string Inner(Exception e)
        {
            var parts = new List<string>();
            for (Exception x = e; x != null && parts.Count < 4; x = x.InnerException) parts.Add(x.GetType().Name + ": " + x.Message);
            return string.Join(" <- ", parts);
        }

        /// <summary>What the class's attributes ask for, whether or not it resolves.</summary>
        private static string Declared(Type t)
        {
            try
            {
                HarmonyMethod m = HarmonyMethod.Merge(HarmonyMethodExtensions.GetFromType(t));
                bool dyn = t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Any(x => x.Name == "TargetMethod" || x.Name == "TargetMethods" ||
                    x.GetCustomAttributes(typeof(HarmonyTargetMethod), true).Length + x.GetCustomAttributes(typeof(HarmonyTargetMethods), true).Length > 0);
                string args = m.argumentTypes == null ? "" : "(" + string.Join(", ", m.argumentTypes.Select(Program.Name)) + ")";
                return $"{m.declaringType?.FullName}.{m.methodName}{args}{(m.methodType != null && m.methodType != MethodType.Normal ? " [" + m.methodType + "]" : "")}{(dyn ? " +TargetMethod" : "")}";
            }
            catch (Exception e) { return "(attributes unreadable: " + e.Message + ")"; }
        }
    }
}
