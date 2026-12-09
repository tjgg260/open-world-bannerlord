using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// battle_open_parts (diagnostic, G3 11-12): what native's Formation.SetArrangementOrder spends inside, at the fight's start.
    /// G3's pairs had PartyOrders' SetArrangementOrder(Line) on ~790 of the player's men at 83-142 ms (the Charge itself 9 ms).
    /// Timing patches (a prefix and a last postfix) on the calls it makes -- ArrangementOrder.OnCancel / OnApply / Rearrange,
    /// Formation.SetPositioning / ForceCalculateCaches / SetFormOrder / the defensiveness update, Agent.UpdateAgentProperties /
    /// RefreshBehaviorValues / EnforceShieldUsage, and the mission's stat model's UpdateAgentStats (with our postfixes on it) --
    /// summed only while PartyOrders gives the fight's orders (On), on the main thread. Patched at the mission's start (never at the
    /// main menu: see RemovalTiming), when the
    /// switch is on (set: words are read by then); nothing is changed, only timed.
    /// </summary>
    internal static class ArrangeTiming
    {
        public static bool On;
        public static string Status = "not patched";
        private static bool _tried;
        private static int _main = -1;
        private static readonly Dictionary<MethodBase, int> Bucket = new Dictionary<MethodBase, int>();
        private static readonly List<string> Names = new List<string>();
        private static double[] _ms = new double[0];
        private static int[] _calls = new int[0];

        public static void Apply()
        {
            if (_tried || !BattleSettings.BattleOpenParts) return;
            _tried = true;
            _main = Thread.CurrentThread.ManagedThreadId;
            var sw = Stopwatch.StartNew();
            int patched = 0;
            var failed = new List<string>();
            try
            {
                var h = new Harmony("calradiaworldengine.arrangetiming");
                var pre = new HarmonyMethod(typeof(ArrangeTiming).GetMethod(nameof(Pre), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.First };
                var post = new HarmonyMethod(typeof(ArrangeTiming).GetMethod(nameof(Post), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last };
                var targets = new List<(string, Type, string)>
                {
                    ("ArrangementOrder.OnCancel", typeof(ArrangementOrder), "OnCancel"),
                    ("ArrangementOrder.OnApply", typeof(ArrangementOrder), "OnApply"),
                    ("ArrangementOrder.Rearrange", typeof(ArrangementOrder), "Rearrange"),
                    ("Formation.SetPositioning", typeof(Formation), "SetPositioning"),
                    ("Formation.ForceCalculateCaches", typeof(Formation), "ForceCalculateCaches"),
                    ("Formation.SetFormOrder", typeof(Formation), "SetFormOrder"),
                    ("Formation.the defensiveness update", typeof(Formation), "UpdateAgentDrivenPropertiesBasedOnOrderDefensiveness"),
                    ("Agent.UpdateAgentProperties", typeof(Agent), "UpdateAgentProperties"),
                    ("Agent.RefreshBehaviorValues", typeof(Agent), "RefreshBehaviorValues"),
                    ("Agent.EnforceShieldUsage", typeof(Agent), "EnforceShieldUsage"),
                    // chargediag1 (20261112_021051): the charge's 124 ms is Rearrange 110 = ReapplyFormOrder's SetFormOrder 110, i.e. the
                    // new line's width set on 752 men from the column. The line's own steps (overloads timed apart: they call each other):
                    ("FormOrder.OnApply", typeof(FormOrder), "OnApply"),
                    ("LineFormation.RearrangeFrom", typeof(LineFormation), "RearrangeFrom"),
                    ("LineFormation.RearrangeTransferUnits", typeof(LineFormation), "RearrangeTransferUnits"),
                    ("LineFormation.WidenFormation", typeof(LineFormation), "WidenFormation"),
                    ("LineFormation.NarrowFormation", typeof(LineFormation), "NarrowFormation"),
                    ("LineFormation.BatchUnitPositionAvailabilities", typeof(LineFormation), "BatchUnitPositionAvailabilities"),
                    ("Formation.BatchUnitPositions (native's ground look-up)", typeof(Formation), "BatchUnitPositions"),
                    ("LineFormation.ShiftUnitsForwardsForWideningFormation", typeof(LineFormation), "ShiftUnitsForwardsForWideningFormation"),
                    ("LineFormation.GetUnitPositionForFillInFromNearby", typeof(LineFormation), "GetUnitPositionForFillInFromNearby"),
                    ("LineFormation.RelocateUnit", typeof(LineFormation), "RelocateUnit"),
                    ("LineFormation.OnFormationFrameChanged", typeof(LineFormation), "OnFormationFrameChanged"),
                    ("LineFormation.TryReaddingUnpositionedUnits", typeof(LineFormation), "TryReaddingUnpositionedUnits"),
                    ("LineFormation.ReconstructUnitsFromUnits2D", typeof(LineFormation), "ReconstructUnitsFromUnits2D"),
                    ("LineFormation.UpdateLocalPositionErrors", typeof(LineFormation), "UpdateLocalPositionErrors"),
                };
                object model = MissionGameModels.Current?.AgentStatCalculateModel;
                if (model != null) targets.Add(("the stat model's UpdateAgentStats (ours on it)", model.GetType(), "UpdateAgentStats"));
                foreach ((string name, Type type, string method) in targets)
                {
                    List<MethodInfo> ms = AccessTools.GetDeclaredMethods(type).Where(m => m.Name == method && !m.IsAbstract && !m.ContainsGenericParameters).ToList();
                    if (ms.Count == 0 && method == "UpdateAgentStats")
                    {
                        MethodInfo m = AccessTools.Method(type, method, new[] { typeof(Agent), typeof(AgentDrivenProperties) });
                        if (m != null) ms.Add(m);
                    }
                    if (ms.Count == 0) { failed.Add(name + " (not found)"); continue; }
                    int index = Names.Count;
                    Names.Add(name);
                    foreach (MethodInfo m in ms)
                    {
                        try
                        {
                            // Overloads apart (one calls the other: summed together they'd count twice), each named by its parameters.
                            if (ms.Count > 1 && m != ms[0])
                            {
                                index = Names.Count;
                                Names.Add($"{name} ({m.GetParameters().Length} args)");
                            }
                            else if (ms.Count > 1) Names[index] = $"{name} ({m.GetParameters().Length} args)";
                            Bucket[m] = index;
                            h.Patch(m, prefix: pre, postfix: post);
                            patched++;
                        }
                        catch (Exception e)
                        {
                            failed.Add($"{name}: {e.GetType().Name}");
                        }
                    }
                }
                _ms = new double[Names.Count];
                _calls = new int[Names.Count];
                Status = $"{patched} methods in {Names.Count} groups patched in {sw.Elapsed.TotalMilliseconds:F0} ms" +
                         (failed.Count > 0 ? $"; not: {string.Join(", ", failed)}" : "");
            }
            catch (Exception e)
            {
                Status = $"failed: {e.GetType().Name}: {e.Message}";
            }
            Log.Info($"arrange timing (battle_open_parts): {Status}");
        }

        private static void Pre(out long __state)
        {
            __state = On ? Stopwatch.GetTimestamp() : 0L;
        }

        private static void Post(long __state, MethodBase __originalMethod)
        {
            if (__state == 0L || !On || Thread.CurrentThread.ManagedThreadId != _main) return;
            if (!Bucket.TryGetValue(__originalMethod, out int i) || i >= _ms.Length) return;
            _ms[i] += (Stopwatch.GetTimestamp() - __state) * 1000.0 / Stopwatch.Frequency;
            _calls[i]++;
        }

        /// <summary>The sums since the last take, as "name ms (calls)", nested calls inside their callers'; then cleared.</summary>
        public static string Take()
        {
            if (_ms.Length == 0) return "";
            var parts = new List<string>();
            for (int i = 0; i < _ms.Length; i++)
            {
                if (_calls[i] > 0) parts.Add($"{Names[i]} {_ms[i]:F1} ms ({_calls[i]})");
                _ms[i] = 0.0;
                _calls[i] = 0;
            }
            return parts.Count == 0 ? "" : " [inside: " + string.Join(", ", parts) + "]";
        }
    }
}
