using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem.Settlements;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Who fills a lord's hall (tools/design/COMPAT_FEASTMOD.md F3): providers registered at session start (FeastMod's gatherings,
    /// Bellum's rally) answer for a settlement; RoomLife asks after our own wedding feast. A provider that throws is skipped (one
    /// log line), the rest still answer.
    /// </summary>
    public static class HallGatherings
    {
        private static readonly List<KeyValuePair<string, Func<Settlement, HallGathering>>> Providers = new List<KeyValuePair<string, Func<Settlement, HallGathering>>>();
        private static readonly HashSet<string> Threw = new HashSet<string>();

        public static int Count => Providers.Count;

        /// <summary>A second registration under the same name replaces the first (a new campaign registers again).</summary>
        public static void Register(string name, Func<Settlement, HallGathering> provider)
        {
            if (string.IsNullOrEmpty(name) || provider == null) return;
            Providers.RemoveAll(p => p.Key == name);
            Providers.Add(new KeyValuePair<string, Func<Settlement, HallGathering>>(name, provider));
        }

        public static HallGathering For(Settlement s)
        {
            if (s == null) return null;
            for (int i = 0; i < Providers.Count; i++)
            {
                try
                {
                    HallGathering g = Providers[i].Value(s);
                    if (g != null && HallRules.IsGathering(g.Kind)) return g;
                }
                catch (Exception e)
                {
                    if (Threw.Add(Providers[i].Key)) Log.Info($"alive: hall gathering '{Providers[i].Key}' failed: {e.GetType().Name}: {e.Message}");
                }
            }
            return null;
        }
    }
}
