using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// One system throwing does not take the others down (battle_settings system_guard). The rule of the world's failure
    /// policy (WorldHealth: logged once with its stack, one line on screen, that system off), applied to every system
    /// of the module at once rather than each remembering to catch:
    /// <list type="bullet">
    /// <item><b>What the game calls on them.</b> At load (<see cref="Apply"/>), every override the engine calls on this
    /// module's mission behaviours and views (ticks, agent events, start, end), its campaign behaviours' RegisterEvents
    /// and SyncData, and every method of theirs handed to the game as a delegate (campaign event listeners, menu and
    /// dialogue conditions and consequences) get a Harmony finalizer: an exception stops there, and that system -- the
    /// behaviour's type -- is off for the rest of the session (a prefix skips its methods from then on). Kept running
    /// even when off: SyncData (its saved state is never dropped) and the end-of-mission clean-ups. Methods returning a
    /// value are caught but never skipped (the game gets the default from a caught one).</item>
    /// <item><b>Their start-up.</b> Where the systems are made (GameplayHost, SubModule) each one is made in its own
    /// <see cref="Make{T}"/> / <see cref="Start"/>: a constructor, a type initialiser or a patch set that throws leaves
    /// only that one out.</item>
    /// </list>
    /// Test harness behaviours (Gameplay.Tests, AutoTest*) are left alone: a test fails loudly.
    /// </summary>
    public static class SystemGuard
    {
        private static readonly ConcurrentDictionary<Type, bool> Off = new ConcurrentDictionary<Type, bool>();
        private static readonly Dictionary<MethodBase, Type> SystemOf = new Dictionary<MethodBase, Type>();
        private static int _offCount;
        private static readonly HashSet<string> NeverSkipped = new HashSet<string>
        {
            "SyncData", "OnEndMission", "OnEndMissionInternal", "OnRemoveBehavior", "OnMissionStateFinalized", "OnMissionStateDeactivated",
            "OnMissionScreenFinalize", "OnMissionStateActivated", "OnClearScene",
        };

        public static int Guarded { get; private set; }
        public static int Marshalled { get; private set; }
        public static IEnumerable<string> Stopped => Off.Keys.Select(t => t.Name);
        public static bool IsOff(Type system) => _offCount > 0 && Off.ContainsKey(system);

        /// <summary>GameplayHost.ApplyPatches, last: the guard on every system's game-called methods.</summary>
        public static void Apply(Harmony h, bool missions = true, bool campaigns = true)
        {
            if (!BattleSettings.SystemGuard || h == null) return;
            var clock = Stopwatch.StartNew();
            Assembly own = typeof(SystemGuard).Assembly;
            Type[] types;
            try { types = own.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            var skip = new Dictionary<MethodBase, bool>();
            const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            int systems = 0;
            foreach (Type t in types)
            {
                if (t.ContainsGenericParameters || IsTest(t)) continue;
                bool mission = typeof(MissionBehavior).IsAssignableFrom(t), campaign = typeof(CampaignBehaviorBase).IsAssignableFrom(t);
                if (!mission && !campaign) continue;
                if (mission ? !missions : !campaigns) continue;   // defer_anim_patches applies the two halves apart (HOTFIX row 51)
                systems++;
                foreach (MethodInfo m in t.GetMethods(Declared))
                {
                    if (m.IsAbstract || m.ContainsGenericParameters) continue;
                    MethodInfo root = m.IsStatic ? m : m.GetBaseDefinition();
                    if (!m.IsStatic && !m.IsSpecialName && root != m && root.DeclaringType?.Assembly != own) Note(skip, m, t);   // the engine's override
                    foreach (MethodInfo handler in HandedToGame(m, own)) Note(skip, handler, t);
                }
            }
            int failed = 0;
            var prefix = new HarmonyMethod(typeof(SystemGuard), nameof(Prefix)) { priority = Priority.First };
            var finalizer = new HarmonyMethod(typeof(SystemGuard), nameof(Finalizer));
            var staticPrefix = new HarmonyMethod(typeof(SystemGuard), nameof(StaticPrefix)) { priority = Priority.First };
            var staticFinalizer = new HarmonyMethod(typeof(SystemGuard), nameof(StaticFinalizer));
            foreach (KeyValuePair<MethodBase, bool> kv in skip)
            {
                try
                {
                    bool isStatic = kv.Key.IsStatic;
                    // Native's agent callbacks: the worker marshal's prefix (main thread: this guard's rule; off it: queued).
                    HarmonyMethod marshal = kv.Value ? WorkerMarshal.For(kv.Key as MethodInfo) : null;
                    if (marshal != null) Marshalled++;
                    h.Patch(kv.Key, prefix: marshal ?? (kv.Value ? isStatic ? staticPrefix : prefix : null), finalizer: isStatic ? staticFinalizer : finalizer);
                    Guarded++;
                }
                catch (Exception e)
                {
                    if (failed++ < 5) Log.Info($"system guard: {kv.Key.DeclaringType?.Name}.{kv.Key.Name} not guarded: {e.Message}");
                }
            }
            Log.Info($"system guard: {Guarded} methods of {systems} systems guarded in {clock.ElapsedMilliseconds} ms ({failed} could not be; {Marshalled} agent callbacks through the worker marshal)");
        }

        private static bool IsTest(Type t)
        {
            for (Type o = t; o != null; o = o.DeclaringType)
                if (o.Name.StartsWith("AutoTest") || o.Namespace != null && o.Namespace.StartsWith("CalradiaWorldEngine.Gameplay.Tests")) return true;
            return false;
        }

        private static void Note(Dictionary<MethodBase, bool> skip, MethodInfo m, Type system)
        {
            if (skip.ContainsKey(m) || m.ContainsGenericParameters || m.DeclaringType == null || m.DeclaringType.ContainsGenericParameters) return;
            bool skippable = m.ReturnType == typeof(void) && !m.GetParameters().Any(p => p.ParameterType.IsByRef) && !NeverSkipped.Contains(m.Name);
            skip[m] = skippable;
            SystemOf[m] = system;
        }

        /// <summary>The module's own methods a method hands to the game as delegates: ldftn, then the next call is into
        /// TaleWorlds, SandBox, StoryMode or War Sails (an event's AddNonSerializedListener, AddPlayerLine, AddGameMenuOption)
        /// -- not a LINQ predicate or our own callback.</summary>
        private static IEnumerable<MethodInfo> HandedToGame(MethodInfo m, Assembly own)
        {
            List<CodeInstruction> code;
            try { code = PatchProcessor.GetOriginalInstructions(m); }
            catch { yield break; }
            for (int i = 0; i < code.Count; i++)
            {
                if ((code[i].opcode != OpCodes.Ldftn && code[i].opcode != OpCodes.Ldvirtftn) || !(code[i].operand is MethodInfo target) || target.DeclaringType?.Assembly != own) continue;
                for (int k = i + 1; k < code.Count && k < i + 24; k++)
                {
                    if (code[k].opcode != OpCodes.Call && code[k].opcode != OpCodes.Callvirt) continue;
                    string asm = (code[k].operand as MethodBase)?.DeclaringType?.Assembly.GetName().Name ?? "";
                    if (asm.StartsWith("TaleWorlds") || asm.StartsWith("SandBox") || asm.StartsWith("StoryMode") || asm.StartsWith("NavalDLC")) yield return target;
                    break;
                }
            }
        }

        private static Type SystemFor(object instance, MethodBase method) =>
            instance is MissionBehavior || instance is CampaignBehaviorBase ? instance.GetType() :
            method != null && SystemOf.TryGetValue(method, out Type t) ? t : method?.DeclaringType;

        /// <summary>The prefix's rule, for the worker marshal's prefixes: false once the system is off.</summary>
        internal static bool Allowed(object instance, MethodBase method) => Prefix(instance, method);

        private static bool Prefix(object __instance, MethodBase __originalMethod) => _offCount == 0 || !Off.ContainsKey(SystemFor(__instance, __originalMethod));

        private static Exception Finalizer(Exception __exception, object __instance, MethodBase __originalMethod)
        {
            if (__exception == null) return null;
            Stop(SystemFor(__instance, __originalMethod), __originalMethod?.Name, __exception);
            return null;   // the game goes on without that system
        }

        private static bool StaticPrefix(MethodBase __originalMethod) => Prefix(null, __originalMethod);

        private static Exception StaticFinalizer(Exception __exception, MethodBase __originalMethod) => Finalizer(__exception, null, __originalMethod);

        /// <summary>A system threw: off for the session, logged with its stack, shown once.</summary>
        public static void Stop(Type system, string where, Exception e)
        {
            if (system == null || !Off.TryAdd(system, true)) return;
            System.Threading.Interlocked.Increment(ref _offCount);
            Log.Info($"system guard: {system.Name} threw in {where}; off for this session");
            World.WorldHealth.Fail(system.Name, e);
        }

        /// <summary>A system made in its own guard: null (logged, shown) when its constructor or type initialiser throws.</summary>
        public static T Make<T>(Func<T> make) where T : class
        {
            if (!BattleSettings.SystemGuard) return make();
            try { return make(); }
            catch (Exception e)
            {
                Stop(typeof(T), "start", e is TypeInitializationException && e.InnerException != null ? e.InnerException : e);
                return null;
            }
        }

        /// <summary>A start-up step in its own guard (a patch set, a registration): logged and shown when it throws, the next one runs.</summary>
        public static void Start(Action step)
        {
            if (!BattleSettings.SystemGuard) { step(); return; }
            try { step(); }
            catch (Exception e)
            {
                Exception inner = e is TypeInitializationException && e.InnerException != null ? e.InnerException : e;
                string where = inner.TargetSite?.DeclaringType?.Name ?? step.Method.Name;
                Log.Info($"system guard: start-up step {where} failed -- {inner}");
                try { InformationManager.DisplayMessage(new InformationMessage($"[CWE] {where} could not start (details in cwe_log.txt).", Colors.Red)); }
                catch (Exception) { }
            }
        }

        /// <summary>The steps of a list made by an iterator: one that throws ends only the list (logged), the ones before stay.</summary>
        public static IEnumerable<T> Each<T>(Func<IEnumerable<T>> list)
        {
            IEnumerator<T> e = null;
            try { e = list().GetEnumerator(); }
            catch (Exception x) when (BattleSettings.SystemGuard) { Stop(typeof(T), "list", x); }
            if (e == null) yield break;
            while (true)
            {
                T current;
                try
                {
                    if (!e.MoveNext()) yield break;
                    current = e.Current;
                }
                catch (Exception x) when (BattleSettings.SystemGuard)
                {
                    Stop(list.Method.DeclaringType ?? typeof(T), "list", x);
                    yield break;
                }
                yield return current;
            }
        }

        /// <summary>An application-tick step that threw (its caller keeps a flag and skips it from then on).</summary>
        public static bool TickFailed(string name, Exception e)
        {
            Log.Info($"system guard: {name} stopped for this session after an error in its application tick -- {e}");
            try { InformationManager.DisplayMessage(new InformationMessage($"[CWE] {name} stopped after an error (details in cwe_log.txt).", Colors.Red)); }
            catch (Exception) { }
            return true;
        }
    }
}
