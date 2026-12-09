using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// script_list_trace (BattleSettings.ScriptListTrace, default 0; a diagnostic, no behaviour change): what the scratch
    /// scene's drop spends in the engine's managed tick lists. R1H_so1 (2026-11-09): 44 of 134 stalled piece-read samples
    /// were in Scene.ClearAll (0x1AF2D0), 28 of them in managed code under its per-script callback (native 0x521F21) --
    /// mscorlib's IndexOf loop. Each removed script goes through ManagedScriptHolder.RemoveScriptComponentFromAllTickLists,
    /// whose BehaviorTickRecord.RemoveFromRec searches the record's _addTo list linearly; _toTickForEditor's _addTo is only
    /// flushed by TickComponentsEditor (editor only), so in a game it holds every script the holder ever took.
    ///
    /// Counts and times those removals (inside a scratch drop or not), and per holder seen: whether it is the one the
    /// mission scene ticks, and its records' list lengths. Prefix/postfix on RemoveScriptComponentFromAllTickLists, a prefix
    /// on TickComponents (marks the ticked holders) -- only with the switch on.
    /// </summary>
    internal static class ScriptListTrace
    {
        private static bool _patched;
        [ThreadStatic] private static long _t0;
        public static bool InDrop;
        /// <summary>The holder the drop's first removal went to (id, ticked, record lengths), taken before that removal; null until one.</summary>
        public static string DropFirst;
        public static long DropCalls, DropTicks, OtherCalls, OtherTicks;
        private static readonly Dictionary<int, WeakReference> Holders = new Dictionary<int, WeakReference>();
        private static readonly HashSet<int> Ticked = new HashSet<int>();
        private static FieldInfo[] _records;
        private static FieldInfo _addTo, _removeFrom, _comps;

        public static bool Patched => _patched;

        public static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            try
            {
                var remove = AccessTools.Method(typeof(ManagedScriptHolder), "RemoveScriptComponentFromAllTickLists");
                var tick = AccessTools.Method(typeof(ManagedScriptHolder), "TickComponents");
                if (remove == null || tick == null) { GameplayHost.PatchFailures.Add("ManagedScriptHolder (script_list_trace): not found"); return; }
                GameplayHost.Harmony.Patch(remove, prefix: new HarmonyMethod(typeof(ScriptListTrace), nameof(RemovePrefix)), postfix: new HarmonyMethod(typeof(ScriptListTrace), nameof(RemovePostfix)));
                GameplayHost.Harmony.Patch(tick, prefix: new HarmonyMethod(typeof(ScriptListTrace), nameof(TickPrefix)));
                Type rec = typeof(ManagedScriptHolder).GetNestedType("BehaviorTickRecord", BindingFlags.NonPublic);
                var bf = BindingFlags.Instance | BindingFlags.NonPublic;
                _addTo = rec?.GetField("_addTo", bf);
                _removeFrom = rec?.GetField("_removeFrom", bf);
                _comps = rec?.GetField("_scriptComponents", bf);
                _records = Array.FindAll(typeof(ManagedScriptHolder).GetFields(bf), f => f.FieldType == rec);
                GameplayHost.Patched.Add("ManagedScriptHolder.RemoveScriptComponentFromAllTickLists / TickComponents (script_list_trace)");
                _patched = true;
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("ManagedScriptHolder (script_list_trace): " + e.Message);
            }
        }

        private static void RemovePrefix(ManagedScriptHolder __instance)
        {
            _t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int id = RuntimeHelpers.GetHashCode(__instance);
            lock (Holders) { if (!Holders.ContainsKey(id)) Holders[id] = new WeakReference(__instance); }
            if (InDrop && DropFirst == null) DropFirst = Describe(id, __instance);
        }

        private static string Describe(int id, ManagedScriptHolder h)
        {
            var recs = new List<string>();
            foreach (FieldInfo f in _records ?? new FieldInfo[0])
            {
                object r = f.GetValue(h);
                int Len(FieldInfo lf) => lf?.GetValue(r) is IList l ? l.Count : -1;
                int c = Len(_comps), a = Len(_addTo), x = Len(_removeFrom);
                if (c > 0 || a > 0 || x > 0) recs.Add($"{f.Name.TrimStart('_')} {c}/{a}/{x}");
            }
            return $"#{id:x}{(Ticked.Contains(id) ? " ticked" : "")}: {(recs.Count > 0 ? string.Join(", ", recs) : "empty")}";
        }

        private static void RemovePostfix()
        {
            long d = System.Diagnostics.Stopwatch.GetTimestamp() - _t0;
            if (InDrop) { DropCalls++; DropTicks += d; } else { OtherCalls++; OtherTicks += d; }
        }

        private static void TickPrefix(ManagedScriptHolder __instance)
        {
            int id = RuntimeHelpers.GetHashCode(__instance);
            if (Ticked.Count < 64 && Ticked.Add(id)) lock (Holders) { Holders[id] = new WeakReference(__instance); }
        }

        public static double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        /// <summary>Per live holder: id, ticked or not, and each record's lengths (scripts/addTo/removeFrom).</summary>
        public static string Report()
        {
            var parts = new List<string>();
            lock (Holders)
            {
                var dead = new List<int>();
                foreach (var kv in Holders)
                {
                    if (!(kv.Value.Target is ManagedScriptHolder h)) { dead.Add(kv.Key); continue; }
                    parts.Add(Describe(kv.Key, h));
                }
                foreach (int d in dead) Holders.Remove(d);
            }
            return $"tick-list removals in scratch drops {DropCalls} ({Ms(DropTicks):F0} ms), elsewhere {OtherCalls} ({Ms(OtherTicks):F0} ms); " +
                   $"holders (record scripts/addTo/removeFrom): {string.Join("; ", parts)}";
        }
    }
}
