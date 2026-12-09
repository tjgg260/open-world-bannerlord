using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Code = Mono.Cecil.Cil.Code;
using OpCode = Mono.Cecil.Cil.OpCode;

// Offline Harmony-target check for CalradiaWorldEngine against the installed game (TaleWorlds, SandBox, StoryMode,
// NavalDLC), no game run:
//
//   dotnet build tools/harmonycheck -c Release -o <scratch>\harmonycheck
//   <scratch>\harmonycheck\HarmonyCheck.exe <a built CalradiaWorldEngine.dll, with its .pdb> [report.md]
//
// Build the mod into a scratch module first (-p:ModuleName=... -p:ModuleDir=...): the check runs its code, and the mod
// logs next to its DLL. Two halves:
//
//  * Dynamic. Every patch entry -- a static method taking nothing or one Harmony that calls Harmony.Patch, directly or
//    through helpers that are not entries themselves -- runs in a child process of its own with the real 0Harmony from
//    the Bannerlord.Harmony module, against the real game assemblies. Harmony then does what it does at start-up:
//    resolves the target, matches the patch methods' injected parameters, runs the transpilers. Recorded: each
//    Harmony.Patch call (applied, threw, or a null target), each patch-method parameter whose name or type does not fit
//    the target (Harmony does not check types), each AccessTools lookup that came back null, and the mod's own log
//    lines (its patch helpers log what they skip).
//  * Static. Every by-name reflection lookup anywhere in the mod whose type and name are constants
//    (typeof(X).GetMethod("Y", flags[, types]), AccessTools.Method/Field/Property/TypeByName/FieldRefAccess, ...) is
//    evaluated with real reflection against the installed assemblies: a lookup that finds nothing or is ambiguous is
//    reported, patch or not (the DLC's private fields our code reads, our own prefixes' names).
//
// Patch sites no entry reaches (a Harmony.Patch inside an iterator, say) are listed for reading by hand.
//
// "HarmonyCheck.exe <dll> --saves" checks the save definitions instead (see Saves).
// "HarmonyCheck.exe <copy of another mod's dll> --foreign <out.tsv>" checks someone else's mod (see Foreign).
namespace HarmonyCheck
{
    internal static class Program
    {
        internal static readonly string Game = Environment.GetEnvironmentVariable("BANNERLORD_DIR") ??
            @"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord";
        private static readonly string[] Modules = { "Native", "SandBoxCore", "SandBox", "StoryMode", "CustomBattle", "Multiplayer", "NavalDLC", "Bannerlord.Harmony" };
        internal static readonly List<string> Dirs = new List<string>();

        private static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.Error.WriteLine("usage: HarmonyCheck <CalradiaWorldEngine.dll> [report.md]");
                return 2;
            }
            string mod = Path.GetFullPath(args[0]);
            Dirs.Add(Path.GetDirectoryName(mod));
            Dirs.Add(Path.Combine(Game, "bin", "Win64_Shipping_Client"));
            foreach (string m in Modules) Dirs.Add(Path.Combine(Game, "Modules", m, "bin", "Win64_Shipping_Client"));
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            Preload();
            int e = Array.IndexOf(args, "--entry");
            if (e >= 0) return Child.Run(mod, int.Parse(args[e + 1]));
            int foreign = Array.IndexOf(args, "--foreign");
            if (foreign >= 0) return Foreign.Run(mod, foreign + 1 < args.Length ? Path.GetFullPath(args[foreign + 1]) : null);
            if (args.Contains("--saves")) return Saves.Run(mod);
            if (args.Contains("--tripwire")) return Tripwire.Run(mod);
            if (args.Contains("--marshal")) return MarshalTest.Run(mod);
            if (args.Contains("--deadagent")) return DeadAgentTest.Run(mod);
            return Parent.Run(mod, args.Length > 1 ? Path.GetFullPath(args[1]) : null);
        }

        /// <summary>The game's assemblies loaded up front, as the game has them by the time patches go in (TypeByName
        /// searches only loaded assemblies).</summary>
        private static void Preload()
        {
            foreach (string d in Dirs.Skip(1).Where(Directory.Exists))
            {
                foreach (string f in Directory.GetFiles(d, "*.dll"))
                {
                    string n = Path.GetFileName(f);
                    if (!(n.StartsWith("TaleWorlds.") || n.StartsWith("SandBox") || n.StartsWith("StoryMode") || n.StartsWith("NavalDLC"))) continue;
                    try { Assembly.LoadFrom(f); }
                    catch { }   // native and mixed images
                }
            }
        }

        private static Assembly Resolve(object sender, ResolveEventArgs e)
        {
            string name = new AssemblyName(e.Name).Name;
            foreach (string d in Dirs)
            {
                string p = Path.Combine(d, name + ".dll");
                if (File.Exists(p)) return Assembly.LoadFrom(p);
            }
            return null;
        }

        internal static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        internal static string Name(Type t)
        {
            if (t == null) return "?";
            if (t.IsByRef) return "ref " + Name(t.GetElementType());
            if (t.IsArray) return Name(t.GetElementType()) + "[]";
            if (!t.IsGenericType) return t.Name;
            string n = t.Name;
            int tick = n.IndexOf('`');
            return (tick > 0 ? n.Substring(0, tick) : n) + "<" + string.Join(", ", t.GetGenericArguments().Select(Name)) + ">";
        }

        internal static string Describe(MethodBase m) =>
            m == null ? "(null)" : $"{m.DeclaringType?.FullName}.{m.Name}({string.Join(", ", m.GetParameters().Select(p => Name(p.ParameterType)))})";
    }

    /// <summary>One entry, in its own process: the recorders installed, the entry run, the records on stdout.</summary>
    internal static class Child
    {
        private static Module _mod;
        [ThreadStatic] private static int _lookupDepth, _patchDepth;
        [ThreadStatic] private static List<string> _pending;

        public static int Run(string modDll, int token)
        {
            Assembly asm = Assembly.LoadFrom(modDll);
            _mod = asm.ManifestModule;
            var self = new Harmony("cwe.harmonycheck");
            foreach (MethodInfo m in typeof(Harmony).GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == "Patch"))
                self.Patch(m, prefix: new HarmonyMethod(typeof(Child), nameof(PatchPrefix)), finalizer: new HarmonyMethod(typeof(Child), nameof(PatchFinalizer)));
            string[] lookups = { "TypeByName", "Method", "DeclaredMethod", "Field", "DeclaredField", "Property", "DeclaredProperty", "PropertyGetter",
                "PropertySetter", "DeclaredPropertyGetter", "DeclaredPropertySetter", "Constructor", "DeclaredConstructor", "Inner" };
            foreach (MethodInfo m in typeof(AccessTools).GetMethods(BindingFlags.Public | BindingFlags.Static)
                         .Where(m => lookups.Contains(m.Name) && !m.IsGenericMethodDefinition && !m.ReturnType.IsValueType))
                self.Patch(m, prefix: new HarmonyMethod(typeof(Child), nameof(LookupPrefix)), finalizer: new HarmonyMethod(typeof(Child), nameof(LookupFinalizer)));

            // Engine calls the mod's type initializers make (static ActionIndexCaches: an action's index from the engine),
            // answered here as the engine would once it is up, so those types initialise as they do in the game.
            // (The engine's animation interface, MBAPI.IMBAnimation, null outside the game: a proxy answering zeros. Not a
            // Harmony stub on MBAnimation.GetActionCodeWithName: JIT-compiling it runs ActionIndexCache's initialiser.)
            if (!StandInEngine()) Rec("ENTRY", "no MBAPI.IMBAnimation to stand in for: static ActionIndexCaches will fail to initialise");
            // The campaign's mission models with War Sails on (NavalDLCSubModule adds its models over SandBox's): the
            // patches on "the active stat / damage model" (MissionGameModels.Current) go on these types in the game.
            try
            {
                var models = new List<object>();
                foreach (string n in new[] { "NavalDLC.GameComponents.NavalAgentStatCalculateModel", "NavalDLC.GameComponents.NavalAgentApplyDamageModel" })
                {
                    Type t = Type.GetType(n + ", NavalDLC");
                    if (t == null) { Rec("ENTRY", $"no {n}: the active-model patches are checked against nothing"); continue; }
                    models.Add(Activator.CreateInstance(t));
                }
                Type mgm = Type.GetType("TaleWorlds.MountAndBlade.MissionGameModels, TaleWorlds.MountAndBlade");
                Type gm = Type.GetType("TaleWorlds.Core.GameModel, TaleWorlds.Core");
                Array list = Array.CreateInstance(gm, models.Count);
                for (int k = 0; k < models.Count; k++) list.SetValue(models[k], k);
                Activator.CreateInstance(mgm, list);
            }
            catch (Exception e) { Rec("ENTRY", "the campaign's mission models: " + Inner(e)); }

            // HARMONYCHECK_TRIPWIRE=1: the mod's worker tripwire installed first, as GameplayHost.ApplyPatches does, so
            // every patch below goes in with the tripwire folded into it.
            if (Environment.GetEnvironmentVariable("HARMONYCHECK_TRIPWIRE") != null)
            {
                try { asm.GetType("CalradiaWorldEngine.Gameplay.WorkerTripwire")?.GetMethod("Install")?.Invoke(null, new object[] { new Harmony("calradiaworldengine.gameplay") }); }
                catch (Exception e) { Rec("ENTRY", "worker tripwire install: " + Inner(e)); }
            }

            MethodInfo entry = (MethodInfo)_mod.ResolveMethod(token);
            // The module's shared Harmony instances, as the game has them by the time patches go in (not the entry's own:
            // SiegeScope.Patch makes its own and returns early when it has one).
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            foreach (Type t in types)
            {
                if (t == entry.DeclaringType || t.ContainsGenericParameters) continue;
                foreach (FieldInfo f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    bool host = f.Name == "_harmony" && f.FieldType == typeof(object);
                    if (f.FieldType != typeof(Harmony) && !host || f.IsInitOnly || f.IsLiteral) continue;
                    try { if (f.GetValue(null) == null) f.SetValue(null, new Harmony("calradiaworldengine.check." + t.Name)); }
                    catch (Exception e) { Rec("ENTRY", $"setting {t.Name}.{f.Name}: {Inner(e)}"); }
                }
            }

            string log = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(modDll), "..", "..", "cwe_log.txt"));
            long start = File.Exists(log) ? new FileInfo(log).Length : 0;
            try
            {
                // An instance entry (a behaviour's AfterStart that patches) on an object made without its constructor.
                object self2 = entry.IsStatic ? null : System.Runtime.Serialization.FormatterServices.GetUninitializedObject(entry.DeclaringType);
                entry.Invoke(self2, entry.GetParameters().Length == 1 ? new object[] { new Harmony("calradiaworldengine.gameplay") } : null);
            }
            catch (Exception e)
            {
                Rec("ENTRY", Inner(e) + " at " + Top(e));
            }
            // HARMONYCHECK_CALL=Namespace.Type.Method: after the entry, that method called twice on a bare object with
            // default arguments (floats 31) -- to see what a patch entry's patches do to a call (the system guard's catch).
            string call = Environment.GetEnvironmentVariable("HARMONYCHECK_CALL");
            if (call != null)
            {
                int dot = call.LastIndexOf('.');
                Type t = asm.GetType(call.Substring(0, dot));
                MethodInfo m = t?.GetMethod(call.Substring(dot + 1), BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int k = 0; k < 2 && m != null; k++)
                {
                    object target = m.IsStatic ? null : System.Runtime.Serialization.FormatterServices.GetUninitializedObject(t);
                    object[] args = m.GetParameters().Select(p => p.ParameterType == typeof(float) ? 31f : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
                    try { m.Invoke(target, args); Rec("ENTRY", $"call {k + 1} of {call}: returned"); }
                    catch (Exception e) { Rec("ENTRY", $"call {k + 1} of {call}: threw {Inner(e)}"); }
                }
                if (m == null) Rec("ENTRY", "no method " + call);
            }
            try
            {
                Type logType = asm.GetType("CalradiaWorldEngine.Log");
                logType?.GetMethod("Flush", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null);
                if (File.Exists(log))
                {
                    using (var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        fs.Seek(Math.Min(start, fs.Length), SeekOrigin.Begin);
                        using (var r = new StreamReader(fs))
                        {
                            string line;
                            while ((line = r.ReadLine()) != null) Rec("LOG", line.Length > 13 ? line.Substring(13) : line);
                        }
                    }
                }
                Type hostType = asm.GetType("CalradiaWorldEngine.Gameplay.GameplayHost");
                if (hostType?.GetField("PatchFailures")?.GetValue(null) is List<string> fails)
                    foreach (string f in fails) Rec("MODFAIL", f);
            }
            catch (Exception e)
            {
                Rec("ENTRY", "reading the mod's log: " + Inner(e));
            }
            Console.Out.Flush();
            return 0;
        }

        private static string Inner(Exception e)
        {
            while ((e is TargetInvocationException || e is TypeInitializationException) && e.InnerException != null) e = e.InnerException;
            return $"{e.GetType().Name}: {e.Message}";
        }

        /// <summary>The innermost exception's top frames.</summary>
        private static string Top(Exception e)
        {
            while (e.InnerException != null) e = e.InnerException;
            return string.Join(" < ", (e.StackTrace ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3));
        }

        private static void Rec(params string[] fields) => Console.WriteLine("REC\t" + string.Join("\t", fields.Select(Program.Clean)));

        /// <summary>The first frame of the mod's code on the stack (token, IL offset), or null.</summary>
        private static string ModFrame(bool immediate)
        {
            StackFrame[] frames = new StackTrace(2, false).GetFrames() ?? new StackFrame[0];
            if (Environment.GetEnvironmentVariable("HARMONYCHECK_TRACE") != null)
                Console.Error.WriteLine("frames: " + string.Join(" | ", frames.Take(6).Select(f => $"{f.GetMethod()?.DeclaringType?.FullName}::{f.GetMethod()?.Name} [{f.GetMethod()?.Module?.Assembly?.GetName().Name}]")));
            foreach (StackFrame f in frames)
            {
                MethodBase m = f.GetMethod();
                if (m == null || m.DeclaringType == null) continue;   // Harmony's replacement methods
                if (m.Module == _mod) return $"{m.MetadataToken}@{f.GetILOffset()}";
                if (immediate) return null;
            }
            return null;
        }

        private static void PatchPrefix(object[] __args, MethodBase __originalMethod)
        {
            if (_patchDepth++ > 0) return;
            string at = ModFrame(false);
            if (at == null) { _pending = null; return; }
            var original = __args[0] as MethodBase;
            ParameterInfo[] ps = __originalMethod.GetParameters();
            var parts = new List<string>();
            var rec = new List<string> { at, Program.Describe(original) };
            string key = original == null ? "" : original.Module.Name + ":" + original.MetadataToken;
            for (int i = 1; i < __args.Length && i < ps.Length; i++)
            {
                if (!(__args[i] is HarmonyMethod hm)) continue;
                parts.Add($"{ps[i].Name} {hm.method?.DeclaringType?.Name}.{hm.method?.Name ?? "(null)"}");
                if (hm.method == null) Rec("PARAM", at, Program.Describe(original), ps[i].Name + " (null)", "the patch method itself is null: its lookup found nothing");
                else if (ps[i].Name != "transpiler" && ps[i].Name != "ilmanipulator")
                    foreach (string why in CheckParams(original, hm.method)) Rec("PARAM", at, Program.Describe(original), $"{ps[i].Name} {hm.method.DeclaringType?.Name}.{hm.method.Name}", why);
            }
            rec.Add(string.Join(", ", parts));
            rec.Add(key);
            _pending = rec;
        }

        private static Exception PatchFinalizer(Exception __exception, object[] __args)
        {
            if (--_patchDepth > 0) return __exception;
            if (_pending != null)
            {
                string state = __args[0] == null ? "null" : __exception == null ? "ok" : "threw";
                Rec("PATCH", state, _pending[0], _pending[1], _pending[2], __exception == null ? "" : Inner(__exception), _pending[3]);
                _pending = null;
            }
            return __exception;
        }

        /// <summary>The engine's animation interface stood in for (false: there is none to stand in for).</summary>
        internal static bool StandInEngine()
        {
            FieldInfo animApi = Type.GetType("TaleWorlds.MountAndBlade.MBAPI, TaleWorlds.MountAndBlade")?.GetField("IMBAnimation", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (animApi == null) return false;
            if (animApi.GetValue(null) == null) animApi.SetValue(null, new Zeros(animApi.FieldType).GetTransparentProxy());
            return true;
        }

        /// <summary>An engine interface that answers every call with its return type's default.</summary>
        private sealed class Zeros : System.Runtime.Remoting.Proxies.RealProxy
        {
            public Zeros(Type t) : base(t) { }

            public override System.Runtime.Remoting.Messaging.IMessage Invoke(System.Runtime.Remoting.Messaging.IMessage msg)
            {
                var call = (System.Runtime.Remoting.Messaging.IMethodCallMessage)msg;
                Type ret = (call.MethodBase as MethodInfo)?.ReturnType ?? typeof(void);
                object value = ret.IsValueType && ret != typeof(void) ? Activator.CreateInstance(ret) : null;
                return new System.Runtime.Remoting.Messaging.ReturnMessage(value, null, 0, call.LogicalCallContext, call);
            }
        }

        private static void LookupPrefix() => _lookupDepth++;

        private static Exception LookupFinalizer(Exception __exception, object __result, object[] __args, MethodBase __originalMethod)
        {
            if (--_lookupDepth > 0 || __exception == null && __result != null) return __exception;
            string at = ModFrame(true);
            if (at == null) return __exception;
            string args = string.Join(", ", __args.Select(a => a is Type t ? "typeof(" + t.FullName + ")" : a is string s ? "\"" + s + "\"" :
                a is Type[] ts ? "[" + string.Join(", ", ts.Select(Program.Name)) + "]" : a == null ? "null" : a.ToString()));
            Rec("LOOKUP", at, $"AccessTools.{__originalMethod.Name}({args})", __exception == null ? "null" : Inner(__exception));
            return __exception;
        }

        private static readonly HashSet<string> Special = new HashSet<string> { "__state", "__originalMethod", "__args", "__runOriginal", "__exception", "__resultRef" };

        /// <summary>A patch method's injected parameters against the target: names Harmony will look for, types it won't check.</summary>
        internal static IEnumerable<string> CheckParams(MethodBase original, MethodInfo patch)
        {
            if (original == null) yield break;
            ParameterInfo[] op = original.GetParameters();
            Type ret = (original as MethodInfo)?.ReturnType ?? typeof(void);
            foreach (ParameterInfo p in patch.GetParameters())
            {
                string n = p.Name;
                Type pt = p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType;
                if (Special.Contains(n)) continue;
                if (n == "__instance")
                {
                    if (original.IsStatic) yield return "__instance on a static method";
                    else if (!Fits(pt, original.DeclaringType)) yield return $"__instance is {Program.Name(pt)}, the method's type is {Program.Name(original.DeclaringType)}";
                    continue;
                }
                if (n == "__result")
                {
                    if (ret == typeof(void)) yield return "__result on a void method";
                    else if (!Fits(pt, ret)) yield return $"__result is {Program.Name(pt)}, the method returns {Program.Name(ret)}";
                    continue;
                }
                if (n.StartsWith("___"))
                {
                    string field = n.Substring(3);
                    FieldInfo fi = null;
                    for (Type t = original.DeclaringType; t != null && fi == null; t = t.BaseType)
                        fi = t.GetField(field, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (fi == null) yield return $"{n}: no field {field} on {Program.Name(original.DeclaringType)}";
                    else if (!Fits(pt, fi.FieldType)) yield return $"{n} is {Program.Name(pt)}, the field is {Program.Name(fi.FieldType)}";
                    continue;
                }
                ParameterInfo o;
                if (n.StartsWith("__") && int.TryParse(n.Substring(2), out int index))
                {
                    if (index >= op.Length) { yield return $"{n}: the method has {op.Length} parameters"; continue; }
                    o = op[index];
                }
                else
                {
                    o = op.FirstOrDefault(x => x.Name == n);
                    if (o == null)
                    {
                        yield return $"{n}: no parameter of that name ({string.Join(", ", op.Select(x => Program.Name(x.ParameterType) + " " + x.Name))})";
                        continue;
                    }
                }
                Type ot = o.ParameterType.IsByRef ? o.ParameterType.GetElementType() : o.ParameterType;
                if (!Fits(pt, ot)) yield return $"{n} is {Program.Name(pt)}, the method's {o.Name} is {Program.Name(ot)}";
            }
        }

        private static bool Fits(Type patch, Type actual) =>
            patch == actual || patch == typeof(object) || patch.IsAssignableFrom(actual) || patch.ContainsGenericParameters || actual.ContainsGenericParameters;
    }

    /// <summary>
    /// HarmonyCheck.exe &lt;dll&gt; --saves: the save definitions as the game builds them at start-up -- native's own
    /// DefinitionContext.FillWithCurrentTypes over every loaded definer, ours with them -- plus what it leaves unchecked:
    /// an id two definitions share (named, not a bare "same key" throw), each of our saved classes' unmarked fields,
    /// saved member types with no definition, SyncData&lt;T&gt; types with none, and our subclasses of saved native types
    /// (issues, quests, party components ...) that no definer registers.
    /// </summary>
    internal static class Saves
    {
        private static readonly Dictionary<string, string> ById = new Dictionary<string, string>();
        private static readonly List<string> Reused = new List<string>();

        public static int Run(string modDll)
        {
            Assembly mod = Assembly.LoadFrom(modDll);
            Assembly save = Assembly.Load("TaleWorlds.SaveSystem");
            Type ctxType = save.GetType("TaleWorlds.SaveSystem.Definition.DefinitionContext");
            var h = new Harmony("cwe.savecheck");
            foreach (MethodInfo add in ctxType.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                         .Where(m => m.Name.StartsWith("Add") && m.Name.EndsWith("Definition") && m.GetParameters().Length == 1))
                h.Patch(add, prefix: new HarmonyMethod(typeof(Saves), nameof(AddPrefix)));
            object ctx = Activator.CreateInstance(ctxType);
            var problems = new List<string>();
            var notes = new List<string>();
            try { ctxType.GetMethod("FillWithCurrentTypes").Invoke(ctx, null); }
            catch (Exception e) { problems.Add("FillWithCurrentTypes threw: " + (e.InnerException ?? e)); }
            problems.AddRange(Reused);
            foreach (string err in (IEnumerable<string>)ctxType.GetProperty("Errors").GetValue(ctx)) problems.Add("definition error: " + err);
            MethodInfo getDef = ctxType.GetMethod("GetTypeDefinition", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Type) }, null);
            var defs = (System.Collections.IDictionary)ctxType.GetField("_allTypeDefinitions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ctx);
            bool Defined(Type t) => t.IsGenericParameter || getDef.Invoke(ctx, new object[] { t }) != null ||
                                    t.IsGenericType && getDef.Invoke(ctx, new object[] { t.GetGenericTypeDefinition() }) != null;

            Type[] types;
            try { types = mod.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            List<Type> ours = defs.Keys.Cast<Type>().Where(t => t.Assembly == mod).ToList();
            int fields = 0;
            foreach (Type t in ours.OrderBy(t => t.FullName))
            {
                if (t.IsEnum) continue;
                var saved = new HashSet<string>();
                for (Type b = t; b != null && b.Assembly == mod; b = b.BaseType)
                {
                    foreach (PropertyInfo p in b.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (!p.GetCustomAttributes(false).Any(a => a.GetType().Name == "SaveablePropertyAttribute")) continue;
                        saved.Add("<" + p.Name + ">k__BackingField");
                        fields++;
                        if (!Defined(p.PropertyType)) problems.Add($"{t.FullName}.{p.Name}: its type {Program.Name(p.PropertyType)} has no save definition");
                    }
                    foreach (FieldInfo f in b.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (f.GetCustomAttributes(false).Any(a => a.GetType().Name == "SaveableFieldAttribute"))
                        {
                            fields++;
                            if (!Defined(f.FieldType)) problems.Add($"{t.FullName}.{f.Name}: its type {Program.Name(f.FieldType)} has no save definition");
                        }
                        else if (!saved.Contains(f.Name) && !f.IsLiteral) notes.Add($"{b.FullName}.{f.Name} ({Program.Name(f.FieldType)}): not saved");
                    }
                }
            }
            // SyncData<T>: every T a behaviour hands the data store must have a definition.
            int synced = 0;
            foreach (Type t in types.Where(t => !t.IsAbstract && t.BaseType != null && t.BaseType.FullName == "TaleWorlds.CampaignSystem.CampaignBehaviorBase" || t.IsSubclassOf(typeof(object)) && t.Name.EndsWith("Behavior") && t.GetMethod("SyncData", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly) != null).Distinct())
            {
                MethodInfo sync = t.GetMethod("SyncData", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (sync == null) continue;
                List<CodeInstruction> code;
                try { code = PatchProcessor.GetOriginalInstructions(sync); }
                catch { continue; }
                foreach (CodeInstruction ci in code)
                {
                    if (!(ci.operand is MethodInfo m) || m.Name != "SyncData" || !m.IsGenericMethod) continue;
                    Type v = m.GetGenericArguments()[0];
                    synced++;
                    if (!Defined(v)) problems.Add($"{t.FullName}.SyncData: SyncData<{Program.Name(v)}> -- {Program.Name(v)} has no save definition (the save throws)");
                }
            }
            // Our subclasses of the native types the game saves as objects: each needs its own definition.
            string[] savedBases = { "TaleWorlds.CampaignSystem.Issues.IssueBase", "TaleWorlds.CampaignSystem.Issues.IssueBase+IssueQuestBase", "TaleWorlds.CampaignSystem.Issues.IssueQuestBase",
                "TaleWorlds.CampaignSystem.QuestBase", "TaleWorlds.CampaignSystem.Party.PartyComponents.PartyComponent", "TaleWorlds.CampaignSystem.Settlements.SettlementComponent",
                "TaleWorlds.ObjectSystem.MBObjectBase" };
            foreach (Type t in types.Where(t => !t.IsAbstract && !t.ContainsGenericParameters))
            {
                for (Type b = t.BaseType; b != null; b = b.BaseType)
                {
                    if (!savedBases.Contains(b.FullName)) continue;
                    if (!Defined(t)) problems.Add($"{t.FullName} ({b.Name}): no definer registers it -- saving one throws");
                    break;
                }
            }
            Console.WriteLine($"# Save definitions\n\n{defs.Count} definitions in all, {ours.Count} ours; {fields} saved members of ours; {synced} SyncData<T> calls checked\n");
            Console.WriteLine($"## Problems ({problems.Count})\n");
            foreach (string p in problems) Console.WriteLine("- " + p);
            Console.WriteLine($"\n## Fields of our saved classes not saved (by design or not: read them) ({notes.Count})\n");
            foreach (string n in notes) Console.WriteLine("- " + n);
            return problems.Count > 0 ? 1 : 0;
        }

        /// <summary>Every definition as it goes in: an id already taken is named (and left out, so the rest go in).</summary>
        private static bool AddPrefix(object __0)
        {
            if (__0 == null) return true;
            Type defType = __0.GetType();
            Type t = defType.GetProperty("Type")?.GetValue(__0) as Type;
            object id = defType.GetProperty("SaveId")?.GetValue(__0);
            string key = id?.GetType().GetMethod("GetStringId")?.Invoke(id, null) as string ?? id?.ToString();
            if (key == null) return true;
            string who = $"{t?.FullName} ({t?.Assembly.GetName().Name})";
            if (ById.TryGetValue(key, out string had))
            {
                if (had != who) Reused.Add($"save id {key}: {had} and {who}");
                return false;
            }
            ById[key] = who;
            return true;
        }
    }

    /// <summary>
    /// Which patch targets native can run on a worker thread: the methods marked callable from several threads
    /// (ManagedFromNativeCallback's isMultiThreadCallable -- EngineCallback, MBCallback ... (..., true)), and everything
    /// they reach in the game's, War Sails' and our assemblies: calls, and for a virtual or interface call every override
    /// and implementation (System.Object's own virtuals left out). Delegates are not followed (an event raised there
    /// is missed), nor System interfaces' implementations (IEnumerator.MoveNext and the like). One shortest path per
    /// reached target.
    /// </summary>
    internal sealed class CallbackReach
    {
        private readonly List<ModuleDefinition> _modules = new List<ModuleDefinition>();
        private readonly Dictionary<string, List<MethodDefinition>> _overriders = new Dictionary<string, List<MethodDefinition>>();

        public CallbackReach(ModuleDefinition mod)
        {
            var resolver = new DefaultAssemblyResolver();
            foreach (string d in Program.Dirs) resolver.AddSearchDirectory(d);
            _modules.Add(mod);
            foreach (string d in Program.Dirs.Skip(1).Where(Directory.Exists))
            {
                foreach (string f in Directory.GetFiles(d, "*.dll"))
                {
                    string n = Path.GetFileName(f);
                    if (!(n.StartsWith("TaleWorlds.") || n.StartsWith("SandBox") || n.StartsWith("StoryMode") || n.StartsWith("NavalDLC"))) continue;
                    try { _modules.Add(ModuleDefinition.ReadModule(f, new ReaderParameters { AssemblyResolver = resolver })); }
                    catch { }   // native images
                }
            }
        }

        private static string Key(MethodDefinition m) => m.Module.Name + ":" + m.MetadataToken.ToInt32();

        private static string Sig(MethodReference m) => m.Name + "(" + string.Join(",", m.Parameters.Select(p => p.ParameterType.FullName)) + ")";

        private void IndexOverrides()
        {
            foreach (ModuleDefinition md in _modules)
            {
                foreach (TypeDefinition t in md.GetTypes())
                {
                    foreach (MethodDefinition m in t.Methods.Where(x => x.IsVirtual))
                    {
                        // Explicit overrides (interface implementations by name: Ns.IFoo.Bar).
                        foreach (MethodReference o in m.Overrides) Add(o, m);
                        // A base type's virtual of the same signature.
                        if (!m.IsNewSlot)
                        {
                            for (TypeReference b = t.BaseType; b != null;)
                            {
                                TypeDefinition bd;
                                try { bd = b.Resolve(); } catch { bd = null; }
                                if (bd == null || bd.FullName == "System.Object") break;
                                MethodDefinition hit = bd.Methods.FirstOrDefault(x => x.IsVirtual && Sig(x) == Sig(m));
                                if (hit != null) { Add(hit, m); break; }
                                b = bd.BaseType;
                            }
                        }
                        // Interfaces the type implements, by signature.
                        foreach (InterfaceImplementation ii in t.Interfaces)
                        {
                            TypeDefinition id;
                            try { id = ii.InterfaceType.Resolve(); } catch { id = null; }
                            MethodDefinition im = id?.Methods.FirstOrDefault(x => Sig(x) == Sig(m));
                            if (im != null) Add(im, m);
                        }
                    }
                }
            }
        }

        private void Add(MethodReference baseMethod, MethodDefinition impl)
        {
            MethodDefinition b;
            try { b = baseMethod.Resolve(); } catch { b = null; }
            if (b == null || b == impl) return;
            string k = Key(b);
            if (!_overriders.TryGetValue(k, out List<MethodDefinition> l)) _overriders[k] = l = new List<MethodDefinition>();
            l.Add(impl);
        }

        public List<string> Reach(Dictionary<string, string> targets)
        {
            IndexOverrides();
            var parent = new Dictionary<string, (string From, string Name)>();
            var queue = new Queue<MethodDefinition>();
            int roots = 0;
            foreach (ModuleDefinition md in _modules)
                foreach (TypeDefinition t in md.GetTypes())
                    foreach (MethodDefinition m in t.Methods)
                    {
                        bool multi = m.CustomAttributes.Any(a => a.ConstructorArguments.Count >= 2 && a.ConstructorArguments[1].Value is bool b && b &&
                            a.Constructor.Parameters.Count >= 2 && a.Constructor.Parameters[1].Name == "isMultiThreadCallable");
                        if (multi && !parent.ContainsKey(Key(m)))
                        {
                            parent[Key(m)] = (null, "[native multi-thread callback] " + Name(m));
                            queue.Enqueue(m);
                            roots++;
                        }
                        // Managed fan-out: a method handed as a delegate to TWParallel / Parallel / Task / ThreadPool / a
                        // new Thread runs on workers too (ldftn, then the next call is into one of those).
                        if (!m.HasBody) continue;
                        IList<Instruction> code = m.Body.Instructions;
                        for (int i = 0; i < code.Count; i++)
                        {
                            if (code[i].OpCode.Code != Code.Ldftn && code[i].OpCode.Code != Code.Ldvirtftn || !(code[i].Operand is MethodReference fr)) continue;
                            for (int k = i + 1; k < code.Count && k < i + 24; k++)
                            {
                                if (code[k].OpCode.Code != Code.Call && code[k].OpCode.Code != Code.Callvirt && !(code[k].OpCode.Code == Code.Newobj && k > i + 1)) continue;
                                if (code[k].OpCode.Code == Code.Newobj && (code[k].Operand as MethodReference)?.DeclaringType.FullName != "System.Threading.Thread") continue;
                                string owner = (code[k].Operand as MethodReference)?.DeclaringType.FullName ?? "";
                                if (owner.EndsWith("TWParallel") || owner == "System.Threading.Tasks.Parallel" || owner.StartsWith("System.Threading.Tasks.Task") ||
                                    owner == "System.Threading.ThreadPool" || owner == "System.Threading.Thread")
                                {
                                    MethodDefinition fd;
                                    try { fd = fr.Resolve(); } catch { fd = null; }
                                    if (fd != null && !parent.ContainsKey(Key(fd)))
                                    {
                                        parent[Key(fd)] = (null, $"[{owner.Split('.').Last()} worker, from {Name(m)}] {Name(fd)}");
                                        queue.Enqueue(fd);
                                        roots++;
                                    }
                                }
                                break;
                            }
                        }
                    }
            while (queue.Count > 0)
            {
                MethodDefinition m = queue.Dequeue();
                if (!m.HasBody) continue;
                string from = Key(m);
                foreach (Instruction i in m.Body.Instructions)
                {
                    if (!(i.Operand is MethodReference r) || i.OpCode.Code != Code.Call && i.OpCode.Code != Code.Callvirt && i.OpCode.Code != Code.Newobj) continue;
                    if (r.DeclaringType.FullName == "System.Object") continue;
                    MethodDefinition d;
                    try { d = r.Resolve(); } catch { d = null; }
                    if (d == null) continue;
                    var next = new List<MethodDefinition> { d };
                    if (i.OpCode.Code == Code.Callvirt && d.IsVirtual && _modules.Contains(d.Module)) CollectOverriders(d, next);   // (not System's: IEnumerator.MoveNext would reach every iterator)
                    foreach (MethodDefinition n in next)
                    {
                        string k = Key(n);
                        if (parent.ContainsKey(k) || !_modules.Contains(n.Module)) continue;
                        parent[k] = (from, Name(n));
                        queue.Enqueue(n);
                    }
                }
            }
            var result = new List<string> { $"(roots: {roots} -- native multi-thread callbacks and managed fan-outs; {parent.Count} methods reached)" };
            foreach (KeyValuePair<string, string> t in targets.OrderBy(x => x.Value))
            {
                if (!parent.ContainsKey(t.Key)) continue;
                var path = new List<string>();
                for (string k = t.Key; k != null && path.Count < 40; k = parent[k].From) path.Add(parent[k].Name);
                path.Reverse();
                result.Add($"`{t.Value}`: {string.Join(" > ", path)}");
            }
            return result;
        }

        private void CollectOverriders(MethodDefinition m, List<MethodDefinition> into)
        {
            var seen = new HashSet<string>();
            var stack = new Stack<MethodDefinition>();
            stack.Push(m);
            while (stack.Count > 0)
            {
                MethodDefinition x = stack.Pop();
                if (!_overriders.TryGetValue(Key(x), out List<MethodDefinition> l)) continue;
                foreach (MethodDefinition o in l)
                    if (seen.Add(Key(o))) { into.Add(o); stack.Push(o); }
            }
        }

        private static string Name(MethodDefinition m) => m.DeclaringType.Name + "." + m.Name;
    }

    /// <summary>
    /// HarmonyCheck.exe &lt;dll&gt; --marshal: the mod's WorkerMarshal and SystemGuard installed as GameplayHost does, a bare
    /// Mission made current, then a real guarded override (BattleLod.OnAgentRemoved) called from a worker thread (queued,
    /// skipped there), from the main thread (run at once), and the mission's pre-tick (the queued call replayed).
    /// </summary>
    internal static class MarshalTest
    {
        public static int Run(string modDll)
        {
            Assembly asm = Assembly.LoadFrom(modDll);
            Type wm = asm.GetType("CalradiaWorldEngine.Gameplay.WorkerMarshal");
            Type sg = asm.GetType("CalradiaWorldEngine.Gameplay.SystemGuard");
            var h = new Harmony("calradiaworldengine.gameplay");
            wm.GetMethod("Install").Invoke(null, new object[] { h });
            sg.GetMethod("Apply").Invoke(null, new object[] { h });
            Console.WriteLine($"guarded {sg.GetProperty("Guarded").GetValue(null)}, through the marshal {sg.GetProperty("Marshalled").GetValue(null)}");
            Type missionType = Type.GetType("TaleWorlds.MountAndBlade.Mission, TaleWorlds.MountAndBlade");
            object mission = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(missionType);
            missionType.GetField("tickCompleted", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(mission, true);
            missionType.GetProperty("Current", BindingFlags.Static | BindingFlags.Public).GetSetMethod(true).Invoke(null, new[] { mission });
            Type lod = asm.GetType("CalradiaWorldEngine.Gameplay.Combat.BattleLod");
            object behaviour = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(lod);
            MethodInfo removed = lod.GetMethod("OnAgentRemoved");
            Type state = Type.GetType("TaleWorlds.Core.AgentState, TaleWorlds.Core");
            Type blow = Type.GetType("TaleWorlds.MountAndBlade.KillingBlow, TaleWorlds.MountAndBlade");
            object[] args = { null, null, Enum.ToObject(state, 4), Activator.CreateInstance(blow) };
            long Stat(string f) => (long)wm.GetField(f).GetValue(null);
            var t = new System.Threading.Thread(() => removed.Invoke(behaviour, args)) { Name = "native worker stand-in" };
            t.Start();
            t.Join();
            Console.WriteLine($"after a worker's call: queued {Stat("Marshaled")}, replayed {Stat("Replayed")} (1, 0 expected)");
            MethodInfo pre = missionType.GetMethod("OnPreTick", BindingFlags.Instance | BindingFlags.NonPublic);
            try { pre.Invoke(mission, new object[] { 0.016f }); }
            catch (Exception e) { Console.WriteLine($"(native's own OnPreTick body threw after our prefix, as expected offline: {(e.InnerException ?? e).GetType().Name})"); }
            Console.WriteLine($"after the pre-tick: queued {Stat("Marshaled")}, replayed {Stat("Replayed")}, dropped {Stat("Dropped")} (1, 1, 0 expected)");
            removed.Invoke(behaviour, args);
            Console.WriteLine($"after a main-thread call: queued {Stat("Marshaled")}, replayed {Stat("Replayed")} (still 1, 1: it ran at once)");
            for (int i = 0; i < 3; i++) { var w = new System.Threading.Thread(() => removed.Invoke(behaviour, args)); w.Start(); w.Join(); }
            object next = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(missionType);   // the next mission ticks
            missionType.GetField("tickCompleted", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(next, true);
            missionType.GetProperty("Current").GetSetMethod(true).Invoke(null, new[] { next });
            try { pre.Invoke(next, new object[] { 0.016f }); } catch (Exception) { }
            Console.WriteLine($"3 more queued, then another mission's tick: queued {Stat("Marshaled")}, replayed {Stat("Replayed")}, dropped {Stat("Dropped")} (4, 1, 3 expected)");
            // A removal and a drop for an agent that is gone (no agent at all here): the removal replays (bookkeeping, never
            // skipped), the drop is skipped.
            Type combat = asm.GetType("CalradiaWorldEngine.Gameplay.Combat.CombatMechanics");
            MethodInfo drop = combat.GetMethod("OnItemDrop", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            object mech = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(combat);
            var both = new System.Threading.Thread(() =>
            {
                removed.Invoke(behaviour, args);
                try { drop.Invoke(mech, new object[] { null, null }); } catch (Exception e) { Console.WriteLine("drop: " + (e.InnerException ?? e).Message); }
            });
            both.Start();
            both.Join();
            try { pre.Invoke(next, new object[] { 0.016f }); } catch (Exception) { }
            Console.WriteLine("stats: " + wm.GetProperty("Stats").GetValue(null));
            Console.WriteLine("(expected in the by-callback part: removal .../+1 replayed/0 skipped, drop 1/0/1)");
            return 0;
        }
    }

    /// <summary>
    /// HarmonyCheck.exe &lt;dll&gt; --deadagent: the mod's DeadAgentGuard on a bare Agent whose state reads Killed (its state
    /// pointer backed here): our code's mutator call (TownLife.Stop -> DisableScriptedMovement) refused; the same mutator
    /// called by this tool (standing in for native) let through; and let through for an active agent.
    /// </summary>
    internal static class DeadAgentTest
    {
        public static int Run(string modDll)
        {
            Assembly asm = Assembly.LoadFrom(modDll);
            Child.StandInEngine();   // Agent's type initializer asks the engine for action indices
            Type guard = asm.GetType("CalradiaWorldEngine.Gameplay.DeadAgentGuard");
            asm.GetType("CalradiaWorldEngine.Gameplay.WorkerMarshal").GetMethod("MainThreadTick").Invoke(null, null);
            guard.GetMethod("Apply").Invoke(null, new object[] { new Harmony("calradiaworldengine.gameplay") });
            Console.WriteLine($"mutators guarded: {guard.GetField("Patched").GetValue(null)}");
            Type agentType = Type.GetType("TaleWorlds.MountAndBlade.Agent, TaleWorlds.MountAndBlade");
            object agent = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(agentType);
            IntPtr state = System.Runtime.InteropServices.Marshal.AllocHGlobal(64);
            for (int i = 0; i < 64; i += 4) System.Runtime.InteropServices.Marshal.WriteInt32(state, i, 0);
            System.Runtime.InteropServices.Marshal.WriteInt32(state, 4);   // AgentState.Killed
            agentType.GetField("_statePointer", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(agent, new UIntPtr((ulong)state.ToInt64()));
            Console.WriteLine($"agent active: {agentType.GetMethod("IsActive").Invoke(agent, null)} (False expected)");
            MethodInfo stop = asm.GetType("CalradiaWorldEngine.Gameplay.Alive.TownLife")?.GetMethod("Stop", BindingFlags.Static | BindingFlags.Public);
            MethodInfo disable = agentType.GetMethod("DisableScriptedMovement");
            int Refused() => (int)guard.GetField("Refused").GetValue(null);
            string Try(Action a) { try { a(); return "returned"; } catch (Exception e) { return "went on into native (" + (e.InnerException ?? e).GetType().Name + ")"; } }
            Console.WriteLine($"ours (TownLife.Stop): {Try(() => stop.Invoke(null, new[] { agent }))}; refused {Refused()} (1 expected)");
            Console.WriteLine($"native's (this tool) on the dead agent: {Try(() => disable.Invoke(agent, null))}; refused {Refused()} (still 1)");
            System.Runtime.InteropServices.Marshal.WriteInt32(state, 1);   // AgentState.Active
            Console.WriteLine($"ours on an active agent: {Try(() => stop.Invoke(null, new[] { agent }))}; refused {Refused()} (still 1)");
            asm.GetType("CalradiaWorldEngine.Log")?.GetMethod("Flush", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null);
            string log = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(modDll), "..", "..", "cwe_log.txt"));
            foreach (string l in File.ReadAllLines(log).Reverse().Take(6).Reverse().Where(l => l.Contains("dead agent guard"))) Console.WriteLine("log: " + l);
            return 0;
        }
    }

    /// <summary>
    /// HarmonyCheck.exe &lt;dll&gt; --tripwire: the mod's WorkerTripwire on two patched methods of this tool -- the main
    /// thread's cost per call (with the tripwire vs the same patch without it), and a call from a worker thread logging.
    /// </summary>
    internal static class Tripwire
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int Watched(int x) => x + 1;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int Plain(int x) => x + 1;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int Moved(int x) => x + 1;

        private static void Post(ref int __result) => __result++;

        public static int Run(string modDll)
        {
            Assembly asm = Assembly.LoadFrom(modDll);
            Type tw = asm.GetType("CalradiaWorldEngine.Gameplay.WorkerTripwire");
            tw.GetMethod("Install").Invoke(null, new object[] { new Harmony("calradiaworldengine.gameplay") });
            var post = new HarmonyMethod(typeof(Tripwire), nameof(Post));
            new Harmony("calradiaworldengine.check").Patch(typeof(Tripwire).GetMethod(nameof(Watched)), postfix: post);   // ours: tripwire folded in
            new Harmony("other.mod").Patch(typeof(Tripwire).GetMethod(nameof(Plain)), postfix: post);                    // not ours: none
            new Harmony("calradiaworldengine.check").Patch(typeof(Tripwire).GetMethod(nameof(Moved)), postfix: post);
            Console.WriteLine($"watched slots: {tw.GetProperty("Watched").GetValue(null)}; results {Watched(1)} {Plain(1)} (3 3 expected)");
            Patches info = Harmony.GetPatchInfo(typeof(Tripwire).GetMethod(nameof(Watched)));
            Console.WriteLine("patches on Watched: prefixes " + string.Join(", ", info.Prefixes.Select(p => $"{p.owner}:{p.PatchMethod.Name}")) +
                              "; postfixes " + string.Join(", ", info.Postfixes.Select(p => $"{p.owner}:{p.PatchMethod.Name}")));
            const int N = 10_000_000;
            double best(Func<int, int> f)
            {
                double b = double.MaxValue;
                for (int r = 0; r < 5; r++)
                {
                    var sw = Stopwatch.StartNew();
                    int acc = 0;
                    for (int i = 0; i < N; i++) acc += f(i);
                    sw.Stop();
                    if (acc == 42) Console.Write("");
                    b = Math.Min(b, sw.Elapsed.TotalMilliseconds * 1e6 / N);
                }
                return b;
            }
            double with = best(Watched), without = best(Plain);
            Console.WriteLine($"main thread: {with:F2} ns a call with the tripwire, {without:F2} ns without: +{with - without:F2} ns");
            var t = new System.Threading.Thread(() => { for (int i = 0; i < 3; i++) Watched(i); }) { Name = "worker test" };
            t.Start();
            t.Join();
            Console.WriteLine($"worker-called after a worker thread's 3 calls: {tw.GetProperty("WorkerCalled").GetValue(null)} (1 expected)");
            // The main thread moves (the module loads on one thread, the game loop runs on another): a thread that hit a
            // slot becomes the main thread -> that hit was false, the slot is armed again; the old thread is now a worker.
            var loop = new System.Threading.Thread(() =>
            {
                Moved(7);
                Console.WriteLine($"a new thread's call: worker-called {tw.GetProperty("WorkerCalled").GetValue(null)} (2: a second slot taken)");
                tw.GetMethod("MainThreadTick").Invoke(null, null);
                Console.WriteLine($"it becomes the main thread: worker-called {tw.GetProperty("WorkerCalled").GetValue(null)} (1 expected: that slot re-armed)");
            });
            loop.Start();
            loop.Join();
            Moved(8);
            Console.WriteLine($"the old (loading) thread calls: worker-called {tw.GetProperty("WorkerCalled").GetValue(null)} (2 expected: logged as off-main)");
            asm.GetType("CalradiaWorldEngine.Log")?.GetMethod("Flush", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null);
            string log = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(modDll), "..", "..", "cwe_log.txt"));
            foreach (string l in File.ReadAllLines(log).Reverse().Take(40).Reverse().Where(l => l.Contains("worker tripwire"))) Console.WriteLine("log: " + l);
            return 0;
        }
    }

    /// <summary>Entries found, each run in its own process, the static scan, the report.</summary>
    internal static class Parent
    {
        private static ModuleDefinition _module;

        private sealed class Patch
        {
            public string Entry, State, Where, Target, With, Error, Key;
        }

        public static int Run(string modDll, string reportPath)
        {
            var resolver = new DefaultAssemblyResolver();
            foreach (string d in Program.Dirs) resolver.AddSearchDirectory(d);
            string pdb = Path.ChangeExtension(modDll, ".pdb");
            _module = ModuleDefinition.ReadModule(modDll, new ReaderParameters
            {
                AssemblyResolver = resolver, ReadSymbols = File.Exists(pdb), SymbolReaderProvider = File.Exists(pdb) ? new PortablePdbReaderProvider() : null,
            });
            List<MethodDefinition> methods = _module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).ToList();

            // --- entries
            var callees = new Dictionary<MethodDefinition, List<MethodDefinition>>();
            var direct = new HashSet<MethodDefinition>();
            foreach (MethodDefinition m in methods)
            {
                var list = new List<MethodDefinition>();
                foreach (Instruction i in m.Body.Instructions)
                {
                    if (!(i.Operand is MethodReference r)) continue;
                    if (IsPatch(r)) direct.Add(m);
                    MethodDefinition d = null;
                    try { d = r.Resolve(); } catch { }
                    if (d != null && d.Module == _module && d.HasBody) list.Add(d);
                }
                callees[m] = list;
            }
            var memo = new Dictionary<MethodDefinition, bool>();
            bool Reaches(MethodDefinition m)
            {
                if (memo.TryGetValue(m, out bool v)) return v;
                memo[m] = false;
                bool r = direct.Contains(m) || callees[m].Any(c => !EntrySig(c) && Reaches(c));
                memo[m] = r;
                return r;
            }
            List<MethodDefinition> entries = methods.Where(m => EntrySig(m) && Reaches(m)).ToList();
            // Instance methods that patch directly, with no parameters (a behaviour's AfterStart): run on a bare object.
            entries.AddRange(direct.Where(m => !m.IsStatic && m.Parameters.Count == 0 && !m.HasGenericParameters && !m.DeclaringType.HasGenericParameters &&
                !m.DeclaringType.IsAbstract && !m.DeclaringType.IsValueType && !m.DeclaringType.Name.Contains("<") && !m.IsConstructor));
            var covered = new HashSet<MethodDefinition>();
            void Cover(MethodDefinition m)
            {
                if (!covered.Add(m)) return;
                foreach (MethodDefinition c in callees[m]) if (!EntrySig(c)) Cover(c);
            }
            foreach (MethodDefinition e in entries) Cover(e);
            List<string> unreached = direct.Where(m => !covered.Contains(m)).SelectMany(m => m.Body.Instructions
                .Where(i => i.Operand is MethodReference r && IsPatch(r)).Select(i => $"{Where(m, i.Offset)} in {m.DeclaringType.Name}.{m.Name}")).ToList();

            // --- dynamic: each entry in its own process
            var patches = new List<Patch>();
            var param = new List<string>();
            var lookups = new List<string>();
            var entryErrors = new List<string>();
            var modLog = new List<string>();
            var modFails = new List<string>();
            var idle = new List<string>();
            string exe = Assembly.GetEntryAssembly().Location;
            foreach (MethodDefinition e in entries)
            {
                string name = $"{e.DeclaringType.FullName.Replace("CalradiaWorldEngine.", "")}.{e.Name}";
                string only = Environment.GetEnvironmentVariable("HARMONYCHECK_ONLY");   // one entry, when looking into it
                if (only != null && !name.Contains(only)) continue;
                Console.Error.WriteLine("entry " + name);
                var psi = new ProcessStartInfo(exe, $"\"{modDll}\" --entry {e.MetadataToken.ToInt32()}")
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                };
                var lines = new List<string>();
                var err = new StringBuilder();
                using (Process p = Process.Start(psi))
                {
                    p.OutputDataReceived += (s, a) => { if (a.Data != null) lock (lines) lines.Add(a.Data); };
                    p.ErrorDataReceived += (s, a) => { if (a.Data != null) lock (err) err.AppendLine(a.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(120000)) { p.Kill(); entryErrors.Add($"{name}: timed out (killed after 120 s)"); }
                    p.WaitForExit();
                    if (p.ExitCode != 0) entryErrors.Add($"{name}: exit code {p.ExitCode} {Program.Clean(err.ToString()).Trim()}");
                }
                if (!lines.Any(l => l.StartsWith("REC\tPATCH\t"))) idle.Add(name);
                foreach (string line in lines.Where(l => l.StartsWith("REC\t")))
                {
                    string[] f = line.Split('\t');
                    switch (f[1])
                    {
                        case "PATCH":
                            patches.Add(new Patch { Entry = name, State = f[2], Where = Where(f[3]), Target = f[4], With = f[5], Error = f[6], Key = f.Length > 7 ? f[7] : "" });
                            break;
                        case "PARAM":
                            param.Add($"{Where(f[2])}: {f[3]} -- {f[4]}: **{f[5]}**");
                            break;
                        case "LOOKUP":
                            lookups.Add($"{Where(f[2])}: `{f[3]}` -> {f[4]}");
                            break;
                        case "ENTRY":
                            entryErrors.Add($"{name}: {f[2]}");
                            break;
                        case "LOG":
                            modLog.Add($"{name}: {f[2]}");
                            break;
                        case "MODFAIL":
                            modFails.Add($"{name}: {f[2]}");
                            break;
                    }
                }
            }

            // --- static
            // --- static: patch targets native's multi-thread callbacks reach
            List<string> threaded = null;
            try
            {
                var targets = patches.Where(p => p.State == "ok" && p.Key.Length > 0).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Target);
                threaded = new CallbackReach(_module).Reach(targets);
            }
            catch (Exception e) { entryErrors.Add("multi-thread callback reach: " + e); }
            var scan = new StaticScan(_module, Where);
            foreach (MethodDefinition m in methods) scan.Method(m);

            // --- static: tables of ours that name native types by name (vc16 news_travels: LogFacts.ByType named a raid log entry
            // that is no IChatNotification, so LogFacts.From never saw it and no raid became news)
            var tables = new List<string>();
            try
            {
                Type lf = Assembly.LoadFrom(modDll).GetType("CalradiaWorldEngine.Gameplay.Knowledge.LogFacts");
                var byType = lf?.GetField("ByType", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null) as System.Collections.IDictionary;
                Assembly cs = Assembly.Load("TaleWorlds.CampaignSystem");
                Type[] csTypes;
                try { csTypes = cs.GetTypes(); }
                catch (ReflectionTypeLoadException e) { csTypes = e.Types.Where(t => t != null).ToArray(); }
                Type chat = csTypes.FirstOrDefault(t => t.IsInterface && t.Name == "IChatNotification");
                if (byType == null || chat == null) tables.Add($"LogFacts.ByType or IChatNotification not found (table {byType != null}, interface {chat != null})");
                else
                {
                    foreach (object key in byType.Keys)
                    {
                        string n = key as string;
                        Type t = csTypes.FirstOrDefault(x => x.Name == n);
                        if (t == null) tables.Add($"LogFacts.ByType: `{n}`: no such native type");
                        else if (!chat.IsAssignableFrom(t)) tables.Add($"LogFacts.ByType: `{n}` is no IChatNotification: LogFacts.From never sees it (use a campaign event)");
                    }
                }
            }
            catch (Exception e) { tables.Add("LogFacts.ByType check threw: " + e.GetType().Name + ": " + e.Message); }

            // --- report
            var sb = new StringBuilder();
            string[] words = { "fail", "not found", "missing", "exception", "could not", "couldn't", "no target", "skipped", "absent", "unavailable", "null" };
            List<string> modLogBad = modLog.Where(l => words.Any(w => l.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).Distinct().ToList();
            List<Patch> bad = patches.Where(p => p.State != "ok").ToList();
            var distinctOk = new HashSet<string>(patches.Where(p => p.State == "ok").Select(p => p.Target + "|" + p.With));
            sb.AppendLine("# Harmony target check");
            sb.AppendLine();
            sb.AppendLine($"Mod: `{modDll}`  ");
            sb.AppendLine($"Game: `{Program.Game}` (TaleWorlds {Version("TaleWorlds.Library")}, NavalDLC {Version("NavalDLC")}, 0Harmony {typeof(Harmony).Assembly.GetName().Version})");
            sb.AppendLine();
            sb.AppendLine($"- Patch entries run: {entries.Count}; Harmony.Patch calls made: {patches.Count} ({distinctOk.Count} distinct applied, {bad.Count(p => p.State == "threw")} threw, {bad.Count(p => p.State == "null")} on a null target)");
            sb.AppendLine($"- Patch methods whose parameters don't fit their target: {param.Distinct().Count()}");
            sb.AppendLine($"- AccessTools lookups that came back null while patching: {lookups.Distinct().Count()}");
            sb.AppendLine($"- Static by-name reflection lookups: {scan.Checked} checked, {scan.Misses.Count} found nothing, {scan.Errors.Count} threw, {scan.Unchecked} not constant (left to the dynamic half)");
            sb.AppendLine($"- Patch sites no entry reaches (read by hand): {unreached.Count}");
            sb.AppendLine($"- Entry errors: {entryErrors.Count}; the mod's own patch failures: {modFails.Distinct().Count()}");
            Section(sb, "Harmony.Patch threw", bad.Where(p => p.State == "threw").Select(p => $"{p.Where} ({p.Entry}): `{p.Target}` with {p.With}: **{p.Error}**"));
            Section(sb, "Harmony.Patch on a null target (the target didn't resolve)", bad.Where(p => p.State == "null").Select(p => $"{p.Where} ({p.Entry}): with {p.With}"));
            Section(sb, "Patch parameters that don't fit the target", param.Distinct());
            Section(sb, "Static lookups that found nothing", scan.Misses.Distinct());
            Section(sb, "Static lookups that threw (ambiguous and the like)", scan.Errors.Distinct());
            Section(sb, "Tables of ours that name native types wrongly (LogFacts.ByType: IChatNotification log entries only)", tables);
            Section(sb, "AccessTools lookups that came back null while patching (some are deliberate fallbacks)", lookups.Distinct());
            Section(sb, "The mod's own patch failures (GameplayHost.PatchFailures)", modFails.Distinct());
            Section(sb, "The mod's log lines that say something failed or was skipped", modLogBad);
            Section(sb, "Entry errors", entryErrors.Distinct());
            Section(sb, "Patch sites no entry reaches", unreached.Distinct());
            Section(sb, "Entries that made no Harmony.Patch call (a switch off in the shipping profile, a test-only argument, or state only the game has)", idle);
            if (threaded != null)
                Section(sb, "Patch targets reachable from native's multi-thread callbacks (static: calls, virtual and interface dispatch; delegates not followed)", threaded);
            Section(sb, "Applied", patches.Where(p => p.State == "ok").GroupBy(p => p.Target).OrderBy(g => g.Key)
                .Select(g => $"`{g.Key}` <- {string.Join("; ", g.Select(p => p.With).Distinct())}"));
            string text = sb.ToString();
            if (reportPath != null) File.WriteAllText(reportPath, text);
            Console.WriteLine(text);
            return bad.Count + param.Count + scan.Misses.Count + scan.Errors.Count + tables.Count > 0 ? 1 : 0;
        }

        private static string Version(string asm)
        {
            try { return Assembly.Load(asm).GetName().Version.ToString(); }
            catch { return "?"; }
        }

        private static void Section(StringBuilder sb, string title, IEnumerable<string> items)
        {
            List<string> list = items.ToList();
            sb.AppendLine();
            sb.AppendLine($"## {title} ({list.Count})");
            sb.AppendLine();
            if (list.Count == 0) sb.AppendLine("None.");
            foreach (string s in list) sb.AppendLine("- " + s);
        }

        private static bool IsPatch(MethodReference r) => r.DeclaringType.FullName == "HarmonyLib.Harmony" && r.Name == "Patch";

        private static bool EntrySig(MethodDefinition m) =>
            m.IsStatic && !m.HasGenericParameters && !m.DeclaringType.HasGenericParameters && !m.IsConstructor &&
            (m.Parameters.Count == 0 || m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "HarmonyLib.Harmony");

        private static string Where(string at)
        {
            string[] p = at.Split('@');
            if (p.Length != 2 || !int.TryParse(p[0], out int t) || !int.TryParse(p[1], out int off)) return "?";
            return _module.LookupToken(t) is MethodDefinition m ? Where(m, off) : "?";
        }

        internal static string Where(MethodDefinition m, int offset)
        {
            SequencePoint sp = m.DebugInformation?.SequencePoints?.Where(s => s.Offset <= offset && !s.IsHidden).LastOrDefault();
            if (sp == null) return $"{m.DeclaringType.Name}.{m.Name}+IL_{offset:x4}";
            string url = sp.Document.Url.Replace('\\', '/');
            int i = url.IndexOf("CalradiaWorldEngine/src/", StringComparison.OrdinalIgnoreCase);
            return $"{(i >= 0 ? url.Substring(i) : url)}:{sp.StartLine}";
        }
    }

    /// <summary>
    /// Constant reflection lookups read out of the IL (a straight-line stack walk: typeof tokens, strings, flag constants,
    /// Type arrays, single-assignment locals) and evaluated with the real API against the installed assemblies.
    /// </summary>
    internal sealed class StaticScan
    {
        private sealed class V
        {
            public TypeReference Token, Type;
            public string Str;
            public long? Int;
            public bool Null;
            public V[] Arr;
        }

        private static readonly V Unknown = new V();
        private static readonly HashSet<string> TypeApis = new HashSet<string> { "GetMethod", "GetField", "GetProperty", "GetEvent", "GetNestedType" };
        private static readonly HashSet<string> ToolApis = new HashSet<string> { "Method", "DeclaredMethod", "Field", "DeclaredField", "Property", "DeclaredProperty",
            "PropertyGetter", "PropertySetter", "DeclaredPropertyGetter", "DeclaredPropertySetter", "TypeByName", "Inner", "FieldRefAccess", "StaticFieldRefAccess" };

        private readonly ModuleDefinition _module;
        private readonly Func<MethodDefinition, int, string> _where;
        public readonly List<string> Misses = new List<string>(), Errors = new List<string>();
        public int Checked, Unchecked;

        public StaticScan(ModuleDefinition module, Func<MethodDefinition, int, string> where)
        {
            _module = module;
            _where = where;
        }

        private static bool Interesting(MethodReference r) =>
            (r.DeclaringType.FullName == "System.Type" || r.DeclaringType.FullName == "System.Reflection.TypeInfo") && TypeApis.Contains(r.Name) ||
            r.DeclaringType.FullName == "HarmonyLib.AccessTools" && ToolApis.Contains(r.Name);

        public void Method(MethodDefinition m)
        {
            if (!m.Body.Instructions.Any(i => i.Operand is MethodReference r && Interesting(r))) return;
            var stores = new Dictionary<int, int>();
            foreach (Instruction i in m.Body.Instructions)
            {
                int s = StoreIndex(i);
                if (s >= 0) stores[s] = stores.TryGetValue(s, out int c) ? c + 1 : 1;
            }
            var locals = new Dictionary<int, V>();
            var stack = new List<V>();
            V Pop()
            {
                if (stack.Count == 0) return Unknown;
                V v = stack[stack.Count - 1];
                stack.RemoveAt(stack.Count - 1);
                return v;
            }
            foreach (Instruction i in m.Body.Instructions)
            {
                OpCode op = i.OpCode;
                int store = StoreIndex(i), load = LoadIndex(i);
                if (store >= 0)
                {
                    V v = Pop();
                    locals[store] = stores[store] == 1 ? v : Unknown;
                    continue;
                }
                if (load >= 0) { stack.Add(locals.TryGetValue(load, out V lv) ? lv : Unknown); continue; }
                switch (op.Code)
                {
                    case Code.Ldtoken: stack.Add(i.Operand is TypeReference tr ? new V { Token = tr } : Unknown); continue;
                    case Code.Ldstr: stack.Add(new V { Str = (string)i.Operand }); continue;
                    case Code.Ldnull: stack.Add(new V { Null = true }); continue;
                    case Code.Ldsfld when i.Operand is FieldReference fr && fr.DeclaringType.FullName == "System.Type" && fr.Name == "EmptyTypes":
                        stack.Add(new V { Arr = new V[0] });
                        continue;
                    case Code.Ldc_I4_M1: case Code.Ldc_I4_0: case Code.Ldc_I4_1: case Code.Ldc_I4_2: case Code.Ldc_I4_3: case Code.Ldc_I4_4:
                    case Code.Ldc_I4_5: case Code.Ldc_I4_6: case Code.Ldc_I4_7: case Code.Ldc_I4_8:
                        stack.Add(new V { Int = op.Code == Code.Ldc_I4_M1 ? -1 : op.Code - Code.Ldc_I4_0 });
                        continue;
                    case Code.Ldc_I4_S: stack.Add(new V { Int = (sbyte)i.Operand }); continue;
                    case Code.Ldc_I4: stack.Add(new V { Int = (int)i.Operand }); continue;
                    case Code.Dup: { V v = Pop(); stack.Add(v); stack.Add(v); continue; }
                    case Code.Newarr:
                    {
                        V n = Pop();
                        stack.Add(n.Int.HasValue && n.Int >= 0 && n.Int <= 64 ? new V { Arr = new V[n.Int.Value] } : Unknown);
                        continue;
                    }
                    case Code.Stelem_Ref: case Code.Stelem_Any:
                    {
                        V v = Pop(), idx = Pop(), arr = Pop();
                        if (arr.Arr != null && idx.Int.HasValue && idx.Int >= 0 && idx.Int < arr.Arr.Length) arr.Arr[idx.Int.Value] = v;
                        continue;
                    }
                }
                if (i.Operand is MethodReference r && (op.Code == Code.Call || op.Code == Code.Callvirt))
                {
                    if (r.DeclaringType.FullName == "System.Type" && r.Name == "GetTypeFromHandle")
                    {
                        V t = Pop();
                        stack.Add(t.Token != null ? new V { Type = t.Token } : Unknown);
                        continue;
                    }
                    if (r.DeclaringType.FullName == "System.Type" && (r.Name == "MakeByRefType" || r.Name == "MakeArrayType") && r.Parameters.Count == 0)
                    {
                        V t = Pop();
                        stack.Add(t.Type != null ? new V { Type = r.Name == "MakeByRefType" ? (TypeReference)new ByReferenceType(t.Type) : new ArrayType(t.Type) } : Unknown);
                        continue;
                    }
                    if (Interesting(r))
                    {
                        var args = new V[r.Parameters.Count + (r.HasThis ? 1 : 0)];
                        for (int k = args.Length - 1; k >= 0; k--) args[k] = Pop();
                        Evaluate(m, i, r, args);
                        if (r.ReturnType.FullName != "System.Void") stack.Add(Unknown);
                        continue;
                    }
                }
                Generic(i, stack, Pop);
            }
        }

        private static int StoreIndex(Instruction i)
        {
            switch (i.OpCode.Code)
            {
                case Code.Stloc_0: return 0;
                case Code.Stloc_1: return 1;
                case Code.Stloc_2: return 2;
                case Code.Stloc_3: return 3;
                case Code.Stloc_S: case Code.Stloc: return ((VariableDefinition)i.Operand).Index;
                default: return -1;
            }
        }

        private static int LoadIndex(Instruction i)
        {
            switch (i.OpCode.Code)
            {
                case Code.Ldloc_0: return 0;
                case Code.Ldloc_1: return 1;
                case Code.Ldloc_2: return 2;
                case Code.Ldloc_3: return 3;
                case Code.Ldloc_S: case Code.Ldloc: return ((VariableDefinition)i.Operand).Index;
                default: return -1;
            }
        }

        private static void Generic(Instruction i, List<V> stack, Func<V> pop)
        {
            OpCode op = i.OpCode;
            int pops;
            switch (op.StackBehaviourPop)
            {
                case StackBehaviour.Pop0: pops = 0; break;
                case StackBehaviour.Pop1: case StackBehaviour.Popi: case StackBehaviour.Popref: pops = 1; break;
                case StackBehaviour.Pop1_pop1: case StackBehaviour.Popi_pop1: case StackBehaviour.Popi_popi: case StackBehaviour.Popi_popi8:
                case StackBehaviour.Popi_popr4: case StackBehaviour.Popi_popr8: case StackBehaviour.Popref_pop1: case StackBehaviour.Popref_popi:
                    pops = 2; break;
                case StackBehaviour.Popi_popi_popi: case StackBehaviour.Popref_popi_popi: case StackBehaviour.Popref_popi_popi8:
                case StackBehaviour.Popref_popi_popr4: case StackBehaviour.Popref_popi_popr8: case StackBehaviour.Popref_popi_popref:
                    pops = 3; break;
                case StackBehaviour.PopAll: stack.Clear(); pops = 0; break;
                case StackBehaviour.Varpop:
                    if (i.Operand is MethodReference mr) pops = mr.Parameters.Count + (mr.HasThis && op.Code != Code.Newobj ? 1 : 0);
                    else if (i.Operand is CallSite cs) pops = cs.Parameters.Count + (cs.HasThis ? 1 : 0) + 1;
                    else pops = op.Code == Code.Ret ? Math.Min(1, stack.Count) : 0;
                    break;
                default: pops = 0; break;
            }
            for (int k = 0; k < pops; k++) pop();
            int pushes;
            switch (op.StackBehaviourPush)
            {
                case StackBehaviour.Push0: pushes = 0; break;
                case StackBehaviour.Push1_push1: pushes = 2; break;
                case StackBehaviour.Varpush:
                    if (op.Code == Code.Newobj) pushes = 1;
                    else if (i.Operand is MethodReference mr) pushes = mr.ReturnType.FullName == "System.Void" ? 0 : 1;
                    else if (i.Operand is CallSite cs) pushes = cs.ReturnType.FullName == "System.Void" ? 0 : 1;
                    else pushes = 0;
                    break;
                default: pushes = 1; break;
            }
            for (int k = 0; k < pushes; k++) stack.Add(Unknown);
        }

        // --- evaluation with the real API

        private void Evaluate(MethodDefinition m, Instruction at, MethodReference api, V[] args)
        {
            string where = _where(m, at.Offset);
            try
            {
                bool generic = api is GenericInstanceMethod;
                if (api.Name == "FieldRefAccess" || api.Name == "StaticFieldRefAccess")
                {
                    // FieldRefAccess<T, F>(name) or FieldRefAccess<F>(Type, name): the field must be there.
                    Type owner;
                    string field;
                    if (generic && ((GenericInstanceMethod)api).GenericArguments.Count == 2 && args.Length == 1)
                    {
                        owner = ToType(((GenericInstanceMethod)api).GenericArguments[0]);
                        field = args[0].Str;
                    }
                    else if (args.Length == 2)
                    {
                        owner = args[0].Type != null ? ToType(args[0].Type) : null;
                        field = args[1].Str;
                    }
                    else { Unchecked++; return; }
                    if (owner == null || field == null) { Unchecked++; return; }
                    Checked++;
                    if (AccessTools.Field(owner, field) == null) Misses.Add($"{where}: `AccessTools.{api.Name}<{owner.FullName}>(\"{field}\")`: no such field");
                    return;
                }
                if (generic) { Unchecked++; return; }
                MethodInfo real = RealApi(api);
                if (real == null) { Unchecked++; return; }
                ParameterInfo[] ps = real.GetParameters();
                object target = null;
                int k = 0;
                if (!real.IsStatic)
                {
                    if (args[0].Type == null) { Unchecked++; return; }
                    target = ToType(args[0].Type);
                    if (target == null) { Unchecked++; return; }
                    k = 1;
                }
                var values = new object[ps.Length];
                for (int p = 0; p < ps.Length; p++)
                {
                    if (!Value(args[k + p], ps[p].ParameterType, out values[p])) { Unchecked++; return; }
                }
                Checked++;
                string call = Describe(real, target, values);
                object result;
                try { result = real.Invoke(target, values); }
                catch (TargetInvocationException e)
                {
                    Errors.Add($"{where}: `{call}`: **{e.InnerException?.GetType().Name}: {e.InnerException?.Message}**");
                    return;
                }
                if (result == null) Misses.Add($"{where}: `{call}`: nothing found");
            }
            catch (Exception e)
            {
                Unchecked++;
                Console.Error.WriteLine($"static scan {where}: {e.GetType().Name}: {e.Message}");
            }
        }

        private static string Describe(MethodInfo api, object target, object[] values)
        {
            string Show(object v) => v is Type t ? "typeof(" + t.FullName + ")" : v is string s ? "\"" + s + "\"" : v is Type[] ts ? "[" + string.Join(", ", ts.Select(Program.Name)) + "]" :
                v is BindingFlags f ? f.ToString().Replace(", ", "|") : v == null ? "null" : v.ToString();
            string args = string.Join(", ", values.Select(Show));
            return target != null ? $"typeof({((Type)target).FullName}).{api.Name}({args})" : $"AccessTools.{api.Name}({args})";
        }

        private bool Value(V v, Type want, out object value)
        {
            value = null;
            if (v.Null) return !want.IsValueType;
            if (want == typeof(string)) { value = v.Str; return v.Str != null; }
            if (want == typeof(Type)) { if (v.Type == null) return false; value = ToType(v.Type); return value != null; }
            if (want == typeof(BindingFlags)) { if (!v.Int.HasValue) return false; value = (BindingFlags)v.Int.Value; return true; }
            if (want == typeof(Type[]))
            {
                if (v.Arr == null) return false;
                var ts = new Type[v.Arr.Length];
                for (int i = 0; i < ts.Length; i++)
                {
                    if (v.Arr[i]?.Type == null) return false;
                    ts[i] = ToType(v.Arr[i].Type);
                    if (ts[i] == null) return false;
                }
                value = ts;
                return true;
            }
            return false;   // binders, modifiers, generics arrays given as values: left to the dynamic half
        }

        private static MethodInfo RealApi(MethodReference r)
        {
            Type owner = r.DeclaringType.FullName == "HarmonyLib.AccessTools" ? typeof(AccessTools) :
                r.DeclaringType.FullName == "System.Reflection.TypeInfo" ? typeof(TypeInfo) : typeof(Type);
            string[] want = r.Parameters.Select(p => p.ParameterType.FullName.Replace('/', '+')).ToArray();
            return owner.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).FirstOrDefault(m =>
                m.Name == r.Name && !m.IsGenericMethodDefinition && m.GetParameters().Select(p => p.ParameterType.FullName).SequenceEqual(want));
        }

        private readonly Dictionary<string, Assembly> _assemblies = new Dictionary<string, Assembly>();

        private Type ToType(TypeReference r)
        {
            if (r is ByReferenceType br) return ToType(br.ElementType)?.MakeByRefType();
            if (r is ArrayType at) return at.Rank == 1 ? ToType(at.ElementType)?.MakeArrayType() : ToType(at.ElementType)?.MakeArrayType(at.Rank);
            if (r is GenericInstanceType gi)
            {
                Type def = ToType(gi.ElementType);
                Type[] ga = gi.GenericArguments.Select(ToType).ToArray();
                return def == null || ga.Any(t => t == null) ? null : def.MakeGenericType(ga);
            }
            if (r is GenericParameter || r.IsPointer) return null;
            string asmName = r.Scope is AssemblyNameReference an ? an.Name : r.Scope is ModuleDefinition md ? md.Assembly.Name.Name : null;
            if (asmName == null) return null;
            if (!_assemblies.TryGetValue(asmName, out Assembly asm))
            {
                try
                {
                    asm = asmName == _module.Assembly.Name.Name ? Assembly.LoadFrom(_module.FileName) : Assembly.Load(asmName);
                }
                catch { asm = null; }
                _assemblies[asmName] = asm;
            }
            return asm?.GetType(r.FullName.Replace('/', '+'), false);
        }
    }
}
