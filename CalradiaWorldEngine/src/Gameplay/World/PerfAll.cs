using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The frame budget of everything switched on (BRIEFS_EVERYTHING, the performance lane): every world system's tick in
    /// the campaign's 10 s "world systems (ms per frame)" line, not only the ~25 that time themselves. Once, at the first
    /// open-world mission, each of this module's MissionBehavior types that declares OnMissionTick / OnMissionScreenTick
    /// and does not already call Perf.Start gets a Harmony prefix and postfix that time it under its type name (Perf).
    /// Tests are left out. battle_settings perf_all_systems (1; 0 = only the systems that time themselves).
    /// </summary>
    internal static class PerfAll
    {
        private static bool _applied;
        public static int Patched { get; private set; }

        public static void Apply()
        {
            bool trail = BattleSettings.CrashTrail, perf = BattleSettings.PerfAllSystems;
            if (_applied || (!perf && !trail)) return;
            _applied = true;
            Harmony h = GameplayHost.Harmony;
            if (h == null) return;
            MethodInfo perfStart = AccessTools.Method(typeof(Perf), nameof(Perf.Start));
            var prefix = new HarmonyMethod(AccessTools.Method(typeof(PerfAll), nameof(Prefix)));
            var postfix = new HarmonyMethod(AccessTools.Method(typeof(PerfAll), nameof(Postfix)));
            var trailPrefix = new HarmonyMethod(AccessTools.Method(typeof(PerfAll), nameof(TrailPrefix)));
            int skipped = 0, failed = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Type[] types;
            try { types = typeof(PerfAll).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            foreach (Type t in types)
            {
                if (t.IsAbstract || t.ContainsGenericParameters || !typeof(MissionBehavior).IsAssignableFrom(t)) continue;
                if (t.Name.StartsWith("AutoTest") || (t.Namespace?.EndsWith(".Tests") ?? false)) continue;
                foreach (string name in new[] { "OnMissionTick", "OnMissionScreenTick" })
                {
                    MethodInfo m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, new[] { typeof(float) }, null);
                    if (m == null || m.IsAbstract) continue;
                    try
                    {
                        if (trail)
                        {
                            // crash_trail: every system's tick leaves its name, the self-timed ones too.
                            TrailNames[m.MethodHandle.Value] = System.Text.Encoding.UTF8.GetBytes($"tick {t.Name}.{name}");
                            h.Patch(m, trailPrefix);
                            Trailed++;
                        }
                        if (!perf) continue;
                        if (PatchProcessor.GetOriginalInstructions(m).Any(ci => ci.operand is MethodInfo called && called == perfStart)) { skipped++; continue; }
                        h.Patch(m, prefix, postfix);
                        Patched++;
                    }
                    catch (Exception e)
                    {
                        failed++;
                        if (failed <= 3) Log.Info($"perf all: {t.Name}.{name} not timed: {e.GetType().Name}: {e.Message}");
                    }
                }
            }
            if (trail)
            {
                // (A set: word is in force only now: the probe's extras, if start-up did not have the switch yet.)
                CrashProbe.TrailExtras();
                // The native alley handler's tick (WorldAlleyHandler calls it) and every agent spawn.
                try
                {
                    MethodInfo alley = AccessTools.Method(typeof(SandBox.Missions.MissionLogics.MissionAlleyHandler), "OnMissionTick");
                    if (alley != null)
                    {
                        TrailNames[alley.MethodHandle.Value] = System.Text.Encoding.UTF8.GetBytes("tick MissionAlleyHandler.OnMissionTick (native)");
                        h.Patch(alley, trailPrefix);
                        Trailed++;
                    }
                    MethodInfo spawn = AccessTools.Method(typeof(Mission), "SpawnAgent");
                    if (spawn != null)
                    {
                        h.Patch(spawn, new HarmonyMethod(AccessTools.Method(typeof(PerfAll), nameof(SpawnPrefix))), new HarmonyMethod(AccessTools.Method(typeof(PerfAll), nameof(SpawnPostfix))));
                        Trailed++;
                    }
                    AgentTrail.Apply(h);   // (row 45: agents by native pointer -- spawn, FadeOut, SetTeam, removed, deleted)
                }
                catch (Exception e) { Log.Info($"crash trail: the native hooks failed: {e.GetType().Name}: {e.Message}"); }
                CrashTrail.Step($"trail: {Trailed} ticks and hooks leave their names");
                Log.Info($"crash trail: {Trailed} world system ticks and native hooks leave their names in cwe_trail_0.bin / _1.bin (crash_trail)");
            }
            if (!perf) return;
            Log.Info($"perf all: {Patched} world system ticks timed for the 10 s 'world systems' line ({skipped} time themselves, {failed} failed) in {sw.ElapsedMilliseconds} ms");
        }

        private static void Prefix(out long __state) => __state = System.Diagnostics.Stopwatch.GetTimestamp();

        // ---- crash_trail
        private static readonly System.Collections.Generic.Dictionary<IntPtr, byte[]> TrailNames = new System.Collections.Generic.Dictionary<IntPtr, byte[]>();
        public static int Trailed { get; private set; }

        private static void TrailPrefix(MethodBase __originalMethod)
        {
            if (TrailNames.TryGetValue(__originalMethod.MethodHandle.Value, out byte[] name)) CrashTrail.Step(name);
        }

        private static void SpawnPrefix(AgentBuildData __0) => CrashTrail.Step($"spawn agent {__0?.AgentCharacter?.StringId}");

        private static void SpawnPostfix(Agent __result)
        {
            CrashTrail.Step("spawn agent done");
            AgentTrail.Spawned(__result);
        }

        private static void Postfix(object __instance, long __state) => Perf.Add(__instance.GetType().Name, __state);
    }
}
