using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// save_trace (BattleSettings.SaveTrace, default 0; a diagnostic, no behaviour change): one line per save with its split, for the
    /// user's 1.7-2.4 s freeze at the autosave entering Sargot (11-10: one 1,667 ms frame with 109 gen0, 38 gen1 and 1 gen2 GCs in it).
    /// <list type="bullet">
    /// <item><b>The save:</b> SaveHandler.SaveTick's Saving step, timed whole, with the GCs and the managed bytes allocated inside it
    /// (AppDomain monitoring, switched on with the trace).</item>
    /// <item><b>Its parts:</b> CampaignEventDispatcher.OnBeforeSave (every behaviour's SyncData into the data store), SaveManager.Save,
    /// and inside SaveContext.Save its steps (CollectObjects, CollectSaveDatas, WriteObjects, WriteContainers), and each save driver's
    /// Save (the file write, or the hand-off to the async writer).</item>
    /// <item><b>Behaviours:</b> every CampaignBehaviorBase.SyncData override in the loaded assemblies, vanilla's and ours, timed while a
    /// save runs; the ten dearest named.</item>
    /// </list>
    /// </summary>
    internal static class SaveTrace
    {
        private static bool _patched, _inSave;
        private static long _t0, _alloc0;
        private static int _g0, _g1, _g2;
        private static readonly Dictionary<string, double> Parts = new Dictionary<string, double>();
        private static readonly Dictionary<string, double> Sync = new Dictionary<string, double>();
        private static FieldInfo _saveStep;
        public static int Saves;

        public static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            _patched = true;
            var h = GameplayHost.Harmony;
            int parts = 0, syncs = 0, failed = 0;
            try { AppDomain.MonitoringIsEnabled = true; } catch (Exception) { }
            void Try(Action patch) { try { patch(); } catch (Exception e) { failed++; GameplayHost.PatchFailures.Add("save_trace: " + e.Message); } }
            Type T(string n) => AccessTools.TypeByName(n);
            void Part(Type t, string name, Type[] args = null)
            {
                MethodInfo m = t == null ? null : args != null ? AccessTools.Method(t, name, args) : AccessTools.Method(t, name);
                if (m == null || m.IsAbstract) return;
                Try(() => { h.Patch(m, prefix: new HarmonyMethod(typeof(SaveTrace), nameof(PartPrefix)), postfix: new HarmonyMethod(typeof(SaveTrace), nameof(PartPostfix))); parts++; });
            }
            Part(typeof(CampaignEventDispatcher), "OnBeforeSave");
            Part(T("TaleWorlds.SaveSystem.SaveManager"), "Save");
            Type ctx = T("TaleWorlds.SaveSystem.Save.SaveContext");
            Part(ctx, "Save");
            Part(ctx, "CollectObjects", Type.EmptyTypes);
            Part(ctx, "CollectSaveDatas");
            Part(ctx, "WriteObjects");
            Part(ctx, "WriteContainers");
            foreach (string d in new[] { "TaleWorlds.SaveSystem.AsyncFileSaveDriver", "TaleWorlds.SaveSystem.FileDriver", "TaleWorlds.SaveSystem.InMemDriver" })
                Part(T(d), "Save");
            // Every behaviour's SyncData (declared overrides only; a behaviour without one has nothing to time).
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); } catch (Exception) { continue; }
                foreach (Type t in types)
                {
                    if (t.IsAbstract || t.IsGenericTypeDefinition || !typeof(CampaignBehaviorBase).IsAssignableFrom(t)) continue;
                    MethodInfo m = t.GetMethod("SyncData", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, new[] { typeof(IDataStore) }, null);
                    if (m == null || m.IsAbstract) continue;
                    Try(() => { h.Patch(m, prefix: new HarmonyMethod(typeof(SaveTrace), nameof(SyncPrefix)), postfix: new HarmonyMethod(typeof(SaveTrace), nameof(SyncPostfix))); syncs++; });
                }
            }
            // The save itself: SaveHandler.SaveTick, timed only on the frame its step is Saving (it runs every frame otherwise).
            Type handler = typeof(Campaign).Assembly.GetType("TaleWorlds.CampaignSystem.SaveHandler");
            _saveStep = handler == null ? null : AccessTools.Field(handler, "_saveStep");
            MethodInfo tick = handler == null ? null : AccessTools.Method(handler, "SaveTick");
            if (tick != null && _saveStep != null)
                Try(() => h.Patch(tick, prefix: new HarmonyMethod(typeof(SaveTrace), nameof(TickPrefix)), postfix: new HarmonyMethod(typeof(SaveTrace), nameof(TickPostfix))));
            else failed++;
            Log.Info($"save trace: on -- {parts} save parts and {syncs} behaviours' SyncData timed while a save runs; {failed} patches failed");
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static void TickPrefix(object __instance, out bool __state)
        {
            __state = false;
            try { __state = _saveStep.GetValue(__instance)?.ToString() == "Saving"; } catch (Exception) { }
            if (!__state) return;
            _inSave = true;
            Parts.Clear();
            Sync.Clear();
            _g0 = GC.CollectionCount(0); _g1 = GC.CollectionCount(1); _g2 = GC.CollectionCount(2);
            try { _alloc0 = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize; } catch (Exception) { _alloc0 = -1; }
            _t0 = Stopwatch.GetTimestamp();
        }

        private static void TickPostfix(bool __state)
        {
            if (!__state) return;
            _inSave = false;
            double ms = Ms(Stopwatch.GetTimestamp() - _t0);
            long alloc = -1;
            try { if (_alloc0 >= 0) alloc = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - _alloc0; } catch (Exception) { }
            Saves++;
            string parts = string.Join(", ", Parts.Select(kv => $"{kv.Key} {kv.Value:F0}"));
            double syncAll = Sync.Values.Sum();
            string top = string.Join(", ", Sync.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key} {kv.Value:F1}"));
            Log.Info($"save trace: save #{Saves} {ms:F0} ms; GCs gen0 {GC.CollectionCount(0) - _g0}, gen1 {GC.CollectionCount(1) - _g1}, gen2 {GC.CollectionCount(2) - _g2}; " +
                     $"allocated {(alloc >= 0 ? (alloc / 1048576.0).ToString("F0") + " MB" : "?")}; parts (inclusive): {parts}; " +
                     $"SyncData {syncAll:F0} ms over {Sync.Count} behaviours, dearest: {top}");
        }

        private static void PartPrefix(out long __state) => __state = _inSave ? Stopwatch.GetTimestamp() : 0;

        private static void PartPostfix(MethodBase __originalMethod, long __state)
        {
            if (__state == 0 || !_inSave) return;
            string key = __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name;
            Parts.TryGetValue(key, out double v);
            Parts[key] = v + Ms(Stopwatch.GetTimestamp() - __state);
        }

        private static void SyncPrefix(out long __state) => __state = _inSave ? Stopwatch.GetTimestamp() : 0;

        private static void SyncPostfix(MethodBase __originalMethod, long __state)
        {
            if (__state == 0 || !_inSave) return;
            string key = __originalMethod.DeclaringType?.Name ?? "?";
            Sync.TryGetValue(key, out double v);
            Sync[key] = v + Ms(Stopwatch.GetTimestamp() - __state);
        }
    }
}
