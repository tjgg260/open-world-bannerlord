using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Diagnostics (test argument "campaignprofile"): where the campaign's per-frame ticks spend their ~2.3 ms. Harmony
    /// prefix / postfix Stopwatch timers (no thread suspension) on the stages of Campaign.RealTick, Campaign.Tick and
    /// Campaign.LateAITick (decompiled TaleWorlds.CampaignSystem, v1.5.5), reported through <see cref="Perf"/> as "cp.*"
    /// in the world-systems line. Time not covered by a stage (RealTick's campaign entity components, Tick's own work)
    /// is the parent's figure minus its stages.
    /// </summary>
    internal static class CampaignTickProfile
    {
        private static readonly Dictionary<MethodBase, string> Names = new Dictionary<MethodBase, string>();
        private static bool _applied;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            var targets = new List<(string Type, string Method, string Name)>
            {
                ("TaleWorlds.CampaignSystem.Campaign", "WaitAsyncTasks", "cp.RealTick.waitAsync"),
                ("TaleWorlds.CampaignSystem.Campaign", "TickMapTime", "cp.RealTick.mapTime"),
                ("TaleWorlds.CampaignSystem.CampaignTickCacheDataStore", "RealTick", "cp.RealTick.tickData"),
                ("TaleWorlds.CampaignSystem.Siege.SiegeEventManager", "Tick", "cp.siegeEvents"),
                ("TaleWorlds.CampaignSystem.CampaignEventDispatcher", "Tick", "cp.Tick.eventDispatcher"),
                ("TaleWorlds.CampaignSystem.CampaignPeriodicEventManager", "OnTick", "cp.Tick.periodicOnTick"),
                ("TaleWorlds.CampaignSystem.CampaignPeriodicEventManager", "MobilePartyHourlyTick", "cp.Tick.partyHourly"),
                ("TaleWorlds.CampaignSystem.CampaignPeriodicEventManager", "TickPeriodicEvents", "cp.Tick.periodicEvents"),
                ("TaleWorlds.CampaignSystem.CampaignPeriodicEventManager", "TickPartialHourlyAi", "cp.Tick.partialHourlyAi"),
                ("TaleWorlds.CampaignSystem.MapEvents.MapEventManager", "Tick", "cp.Tick.mapEvents"),
                ("TaleWorlds.CampaignSystem.CampaignTickCacheDataStore", "Tick", "cp.Tick.tickData"),
                ("TaleWorlds.CampaignSystem.EncounterManager", "Tick", "cp.Tick.encounters"),
                ("TaleWorlds.CampaignSystem.Campaign", "PartiesThink", "cp.LateAI.partiesThink"),
            };
            var prefix = new HarmonyMethod(typeof(CampaignTickProfile), nameof(Prefix));
            var postfix = new HarmonyMethod(typeof(CampaignTickProfile), nameof(Postfix));
            int ok = 0;
            foreach (var (type, method, name) in targets)
            {
                MethodBase m = AccessTools.Method(AccessTools.TypeByName(type), method);
                if (m == null) { Log.Info($"campaign profile: no {type}.{method}"); continue; }
                Names[m] = name;
                try { h.Patch(m, prefix, postfix); ok++; }
                catch (Exception e) { Log.Info($"campaign profile: {type}.{method} not patched: {e.Message}"); }
            }
            Log.Info($"campaign profile: {ok} of {targets.Count} campaign tick stages timed (cp.* in the world-systems line)");
        }

        private static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void Postfix(MethodBase __originalMethod, long __state)
        {
            if (Names.TryGetValue(__originalMethod, out string name)) Perf.Add(name, __state);
        }
    }
}
