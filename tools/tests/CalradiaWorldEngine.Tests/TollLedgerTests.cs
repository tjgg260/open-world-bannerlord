using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CalradiaWorldEngine.Gameplay.Wilderness;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The caravan toll table (FrontierBehavior.Tolled through TollLedger): the 0.1 save-breaker (HOTFIX_0_1_1 row 11). In 0.1 the
    /// table was cut only past 2,000 entries and saved as one string; a save archive stores each string's length in 16 bits, so
    /// past 32,767 bytes (about 500 passages) the save wrote and could never be loaded. Game run proof of the same rule:
    /// 20261113_013007 (0.1: the load threw) and 20261113_020125 (the fix: all pass).
    /// </summary>
    public class TollLedgerTests
    {
        private const double Now = 10_000;   // campaign hours

        private static string Key(int i) => $"caravan_template_vlandia_1_{17000 + i}|frontier_toll_{i % 23}";

        /// <summary>The table as Newtonsoft writes FrontierBehavior.Data (the other fields empty): what goes into the save.</summary>
        private static string Json(Dictionary<string, double> tolled)
        {
            var sb = new StringBuilder("{\"Forts\":{},\"Patrols\":{},\"Burnt\":{},\"Tolled\":{");
            bool first = true;
            foreach (KeyValuePair<string, double> kv in tolled)
            {
                if (!first) sb.Append(',');
                first = false;
                string v = kv.Value.ToString("R", CultureInfo.InvariantCulture);
                if (v.IndexOf('.') < 0 && v.IndexOf('E') < 0) v += ".0";
                sb.Append('"').Append(kv.Key).Append("\":").Append(v);
            }
            return sb.Append("},\"TollsPaid\":0,\"TollGold\":0}").ToString();
        }

        private static void AssertLoadable(IList<string> saved, string json)
        {
            Assert.Equal(json, string.Concat(saved));
            foreach (string s in saved)
                Assert.True(Encoding.UTF8.GetByteCount(s) <= TollLedger.SaveEntryMaxBytes,
                    $"a saved string of {Encoding.UTF8.GetByteCount(s)} bytes: over the archive's {TollLedger.SaveEntryMaxBytes}, the save can never be loaded");
        }

        /// <summary>The run's case: 600 passages older than a day (up to 8 days) and 600 recent, then a save.</summary>
        [Fact]
        public void Oversized_table_saves_in_strings_the_archive_can_load()
        {
            var tolled = new Dictionary<string, double>();
            var rng = new Random(11);
            for (int i = 0; i < 600; i++) tolled[Key(i)] = Now - 24 - rng.NextDouble() * 168;
            for (int i = 600; i < 1200; i++) tolled[Key(i)] = Now - rng.NextDouble() * 23.9;
            Assert.True(Encoding.UTF8.GetByteCount(Json(tolled)) > TollLedger.SaveEntryMaxBytes, "the case must be oversized to mean anything");

            TollLedger.BeforeSave(tolled, Now);
            string json = Json(tolled);
            AssertLoadable(TollLedger.SaveStrings(json), json);
        }

        /// <summary>A long campaign at a busy rate (10 new passages an hour, every hour for 60 days, the hourly prune running):
        /// every save along the way must stay loadable.</summary>
        [Fact]
        public void Long_campaign_with_hourly_prune_stays_loadable()
        {
            var tolled = new Dictionary<string, double>();
            int next = 0;
            int worstEntries = 0;
            for (int hour = 0; hour < 60 * 24; hour++)
            {
                double now = Now + hour;
                for (int k = 0; k < 10; k++) tolled[Key(next++)] = now;
                TollLedger.Prune(tolled, now);
                worstEntries = Math.Max(worstEntries, tolled.Count);
                if (hour % 24 == 23)
                {
                    TollLedger.BeforeSave(tolled, now);
                    string json = Json(tolled);
                    AssertLoadable(TollLedger.SaveStrings(json), json);
                }
            }
            Assert.True(worstEntries <= 10 * 25, $"the table held {worstEntries} passages; only the last day's are ever read");
        }

        /// <summary>Forgetting must never change a toll: every passage the reader would still see (paid within 24 h) is kept,
        /// through the hourly prune and the save.</summary>
        [Fact]
        public void Prune_never_changes_who_pays()
        {
            var rng = new Random(5);
            for (int round = 0; round < 50; round++)
            {
                var tolled = new Dictionary<string, double>();
                int n = rng.Next(0, 3000);
                for (int i = 0; i < n; i++) tolled[Key(i)] = Now - rng.NextDouble() * 200 + (i % 7 == 0 ? 0.5 : 0);
                var before = tolled.Keys.ToDictionary(k => k, k => TollLedger.PaidWithin(tolled, k, Now));
                TollLedger.Prune(tolled, Now);
                foreach (KeyValuePair<string, bool> kv in before) Assert.Equal(kv.Value, TollLedger.PaidWithin(tolled, kv.Key, Now));
                TollLedger.BeforeSave(tolled, Now);
                foreach (KeyValuePair<string, bool> kv in before) Assert.Equal(kv.Value, TollLedger.PaidWithin(tolled, kv.Key, Now));
            }
        }

        [Fact]
        public void PaidWithin_is_the_24_hour_window()
        {
            var tolled = new Dictionary<string, double> { ["a"] = Now - 23.99, ["b"] = Now - 24, ["c"] = Now };
            Assert.True(TollLedger.PaidWithin(tolled, "a", Now));
            Assert.False(TollLedger.PaidWithin(tolled, "b", Now));
            Assert.True(TollLedger.PaidWithin(tolled, "c", Now));
            Assert.False(TollLedger.PaidWithin(tolled, "never", Now));
        }

        /// <summary>A save made by 0.1 (one string; it loaded, so it was under the limit) is cut to its last day of passages on
        /// load, so the next save is small. The campaign clock may not be readable yet, so "now" is the table's newest passage.</summary>
        [Fact]
        public void Old_save_is_cut_to_its_last_day_on_load()
        {
            var tolled = new Dictionary<string, double>();
            for (int i = 0; i < 300; i++) tolled[Key(i)] = Now - 30 - i * 0.3;
            for (int i = 300; i < 350; i++) tolled[Key(i)] = Now - (i - 300) * 0.4;
            TollLedger.AfterLoad(tolled);
            Assert.Equal(50, tolled.Count);
            Assert.All(tolled.Values, t => Assert.True(Now - t < TollLedger.WindowHours));
        }

        [Fact]
        public void Empty_table_loads_and_saves()
        {
            var tolled = new Dictionary<string, double>();
            TollLedger.AfterLoad(tolled);
            TollLedger.Prune(tolled, Now);
            TollLedger.BeforeSave(tolled, Now);
            string json = Json(tolled);
            AssertLoadable(TollLedger.SaveStrings(json), json);
        }

        /// <summary>The chunks rejoin exactly and each stays under the archive's limit even when every character is 3 bytes of UTF-8.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(7999)]
        [InlineData(8000)]
        [InlineData(8001)]
        [InlineData(100_000)]
        public void Save_strings_rejoin_and_fit_even_as_3_byte_text(int length)
        {
            string json = new string('€', length);   // the euro sign: 3 bytes in UTF-8
            List<string> saved = TollLedger.SaveStrings(json);
            AssertLoadable(saved, json);
        }
    }
}
