using System;
using System.Collections.Generic;
using System.Linq;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// The caravan toll table's rules (FrontierBehavior's "Tolled": caravan|site -> the hour it last paid), with no game types, so
    /// the offline tests (tools/tests) run them: when a caravan pays again, which passages are forgotten, and how the table goes
    /// into a save.
    /// <para>In 0.1 the table was cut only past 2,000 entries (then those older than 48 h), though the only reader asks for the
    /// last 24 h, and saved as one string: past 32,767 bytes (about 500 passages) the save wrote and could never be loaded
    /// (HOTFIX_0_1_1 row 11; runs 20261113_013007 as shipped, 20261113_020125 fixed). Now passages older than a day go every hour
    /// and before every save, the JSON is saved in 8,000-character chunks, and an old save's table is cut to its last day.</para>
    /// </summary>
    internal static class TollLedger
    {
        /// <summary>A caravan pays once per passage of this many hours (the only reader of the table).</summary>
        public const double WindowHours = 24;

        /// <summary>A save archive stores each entry's length in 16 bits: one string longer than this many bytes (UTF-8) is
        /// written, and can never be loaded again.</summary>
        public const int SaveEntryMaxBytes = 32767;

        /// <summary>Characters a saved chunk (as TravelFamiliarityBehavior): under the limit even as 3-byte UTF-8.</summary>
        public const int SaveChunk = 8000;

        /// <summary>True when this caravan paid at this site within the window (it passes free).</summary>
        public static bool PaidWithin(Dictionary<string, double> tolled, string key, double now) =>
            tolled.TryGetValue(key, out double t) && now - t < WindowHours;

        /// <summary>Every hour: passages older than the window go (they are never read again).</summary>
        public static void Prune(Dictionary<string, double> tolled, double now)
        {
            if (tolled.Count == 0) return;
            foreach (string k in tolled.Where(kv => now - kv.Value >= WindowHours).Select(kv => kv.Key).ToList()) tolled.Remove(k);
        }

        /// <summary>Before a save: the same cut, so the save holds only the last day.</summary>
        public static void BeforeSave(Dictionary<string, double> tolled, double now) => Prune(tolled, now);

        /// <summary>The save's strings for the table's JSON: chunks of <see cref="SaveChunk"/> characters ("cwe_frontier_v2_*";
        /// none for an empty string).</summary>
        public static List<string> SaveStrings(string json)
        {
            var parts = new List<string>();
            for (int at = 0; at < json.Length; at += SaveChunk) parts.Add(json.Substring(at, Math.Min(SaveChunk, json.Length - at)));
            return parts;
        }

        /// <summary>After a load: a 0.1 save's table cut to the last day of passages it holds (the campaign's clock may not be
        /// readable yet, so "now" is its newest passage).</summary>
        public static void AfterLoad(Dictionary<string, double> tolled)
        {
            if (tolled.Count > 0) Prune(tolled, tolled.Values.Max());
        }

        /// <summary>A caravan's toll at a road fort (Frontier's hourly rule): a share of its trade gold, between the least and the
        /// most, and never more than it carries (0: it carries nothing, and passes).</summary>
        public static int CaravanToll(int tradeGold, float share, int min, int max)
        {
            int toll = Math.Max(min, Math.Min(max, (int)(tradeGold * share)));
            return Math.Min(toll, tradeGold);
        }

        /// <summary>The player's toll at a wilderness post (WildDialogue.Toll): 5 denars and one per ten men; with toll_tariff the
        /// load pays too, 2 a pack animal and 1 per 400 denars of trade goods (the goods' part at most 40).</summary>
        public static int PlayerToll(int men, bool tariff, int packAnimals, int tradeGoodsValue) =>
            5 + men / 10 + (tariff ? packAnimals * 2 + Math.Min(40, tradeGoodsValue / 400) : 0);
    }
}
