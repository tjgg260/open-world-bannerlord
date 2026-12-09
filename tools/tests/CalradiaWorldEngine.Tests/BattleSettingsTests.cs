using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>BattleSettings holds process-wide state: its tests run one at a time, in this collection.</summary>
    [CollectionDefinition("BattleSettings", DisableParallelization = true)]
    public class BattleSettingsCollection { }

    /// <summary>
    /// The settings (BattleSettings.cs, compiled here unchanged): the shipping profile as the base layer, battle_settings.txt over
    /// it, and the parsed-number cache (settings_parsed_cache 0/1/2/3), whose every mode must give the same value for every key.
    /// </summary>
    [Collection("BattleSettings")]
    public class BattleSettingsTests : IDisposable
    {
        private static readonly Type S = typeof(BattleSettings);
        private static string TxtPath => Path.Combine(ModulePaths.Own, "battle_settings.txt");

        public BattleSettingsTests() => Reload(null);
        public void Dispose() => Reload(null);

        /// <summary>A fresh load, as at game start: battle_settings.txt written with <paramref name="txt"/> (null: no file).</summary>
        private static void Reload(string txt)
        {
            if (txt == null) File.Delete(TxtPath);
            else File.WriteAllText(TxtPath, txt);
            S.GetField("_values", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);
            S.GetField("_keptMode", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, int.MinValue);
            BattleSettings.Raw("battle_size");   // loads
        }

        private static Dictionary<string, string> ProfilePairs()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in BattleSettings.ProfileText().Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (line.StartsWith("#") || eq <= 0) continue;
                d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return d;
        }

        /// <summary>Every public static property of BattleSettings: its value, or the exception's type.</summary>
        private static Dictionary<string, string> ReadAll()
        {
            var d = new Dictionary<string, string>();
            foreach (PropertyInfo p in S.GetProperties(BindingFlags.Public | BindingFlags.Static))
            {
                if (p.GetIndexParameters().Length > 0) continue;
                string v;
                try { v = Show(p.GetValue(null)); }
                catch (TargetInvocationException e) { v = "throws " + e.InnerException?.GetType().Name; }
                d[p.Name] = v;
            }
            return d;
        }

        private static string Show(object o) => o is float f ? f.ToString("R") : o is double g ? g.ToString("R") : o?.ToString() ?? "null";

        [Fact]
        public void The_dll_carries_the_shipping_profile()
        {
            string text = BattleSettings.ProfileText();
            Assert.NotNull(text);
            Assert.True(ProfilePairs().Count > 500, $"{ProfilePairs().Count} keys in the profile");
        }

        /// <summary>A missing battle_settings.txt becomes a note with no switches, never a copy of the profile: a copy would be
        /// read back as the player's choices and pin every switch at this version's value through later updates.</summary>
        [Fact]
        public void A_missing_battle_settings_txt_gets_a_note_with_no_switches()
        {
            Assert.True(File.Exists(TxtPath));
            string[] lines = File.ReadAllLines(TxtPath);
            Assert.NotEmpty(lines);
            Assert.All(lines, l => Assert.StartsWith("#", l));
            foreach (KeyValuePair<string, string> kv in ProfilePairs()) Assert.Equal(kv.Value, BattleSettings.Raw(kv.Key));
            Assert.Contains(Log.Lines, l => l.Contains("with 0 overrides from battle_settings.txt"));
        }

        /// <summary>The note is read back as nothing at the next start: the profile's values, 0 overrides.</summary>
        [Fact]
        public void The_note_overrides_nothing_at_the_next_start()
        {
            Reload(BattleSettings.Template);
            foreach (KeyValuePair<string, string> kv in ProfilePairs()) Assert.Equal(kv.Value, BattleSettings.Raw(kv.Key));
            Assert.Equal(BattleSettings.Template, File.ReadAllText(TxtPath));
        }

        /// <summary>"As shipped" is the package's battle_settings.txt layered over the profile: a key in the file wins; a key only
        /// in the profile keeps the profile's value; a key in neither falls to the accessor's own default.</summary>
        [Fact]
        public void Battle_settings_txt_overrides_the_profile_key_by_key()
        {
            Dictionary<string, string> profile = ProfilePairs();
            Assert.Equal("1", profile["caravan_tolls"]);
            Reload("# a player's file\ncaravan_tolls=0\n  battle_size = 1500  \nnot_a_key=7\n=broken\n# battle_lod=1\n");
            Assert.Equal("0", BattleSettings.Raw("caravan_tolls"));
            Assert.False(BattleSettings.CaravanTolls);
            Assert.Equal(1500, BattleSettings.BattleSize);
            Assert.Equal("7", BattleSettings.Raw("not_a_key"));
            Assert.Equal(profile["water_field_query"], BattleSettings.Raw("water_field_query"));
            Assert.Equal(profile["battle_lod"], BattleSettings.Raw("battle_lod"));   // a commented-out line changes nothing
            Assert.Contains(Log.Lines, l => l.Contains("caravan_tolls=0 (profile 1)"));
        }

        [Fact]
        public void Keys_are_not_case_sensitive()
        {
            Reload("BATTLE_SIZE=1234\n");
            Assert.Equal(1234, BattleSettings.BattleSize);
        }

        /// <summary>The cache's promise: the value read is the same in every mode. Every property, the shipping profile, each mode
        /// read twice (the first read fills the cache, the second reads it).</summary>
        [Fact]
        public void Every_setting_reads_the_same_in_every_cache_mode()
        {
            CompareModes("the shipping profile");
        }

        /// <summary>The same with odd texts in every key the profile has: blanks, spaces, junk, overflow, signs, exponents.</summary>
        [Fact]
        public void Every_setting_reads_the_same_in_every_cache_mode_with_odd_texts()
        {
            string[] odd = { "", " ", "x", " 7 ", "-0", "+3", "2147483648", "-2147483649", "1e3", "0.5", "1,5", "NaN", "-Infinity", "0x10", "3.4E39" };
            var rng = new Random(3);
            var file = string.Join("\n", ProfilePairs().Keys.Where(k => k != "settings_parsed_cache").Select(k => $"{k}={odd[rng.Next(odd.Length)]}"));
            Reload(file);
            CompareModes("odd texts");
        }

        private static void CompareModes(string what)
        {
            Dictionary<string, string> baseline = null;
            foreach (string mode in new[] { "0", "1", "2", "3", "0" })
            {
                BattleSettings.Override("settings_parsed_cache", mode);
                Assert.Equal(int.Parse(mode), BattleSettings.SettingsParsedCache);
                for (int pass = 0; pass < 2; pass++)
                {
                    Dictionary<string, string> now = ReadAll();
                    now.Remove(nameof(BattleSettings.SettingsParsedCache));
                    if (baseline == null) { baseline = now; continue; }
                    var differ = baseline.Where(kv => now[kv.Key] != kv.Value).Select(kv => $"{kv.Key}: {kv.Value} vs {now[kv.Key]}").ToList();
                    Assert.True(differ.Count == 0, $"{what}, settings_parsed_cache={mode} pass {pass}: {differ.Count} differ: {string.Join("; ", differ.Take(10))}");
                }
            }
            Assert.True(baseline.Count > 500, $"{baseline.Count} properties read");
            Assert.DoesNotContain(Log.Lines, l => l.Contains("is NOT what its text gives"));
        }

        /// <summary>An override (the tests' set:key=value) replaces the kept numbers: the next read sees the new text in every mode.</summary>
        [Theory]
        [InlineData("0")]
        [InlineData("1")]
        [InlineData("2")]
        [InlineData("3")]
        public void An_override_is_seen_at_the_next_read(string mode)
        {
            BattleSettings.Override("settings_parsed_cache", mode);
            BattleSettings.Override("battle_size", "1800");
            Assert.Equal(1800, BattleSettings.BattleSize);
            Assert.Equal(1800, BattleSettings.BattleSize);
            BattleSettings.Override("battle_size", "2600");
            Assert.Equal(2600, BattleSettings.BattleSize);
            BattleSettings.Override("battle_size", null);
            Assert.Equal(2000, BattleSettings.BattleSize);   // in neither layer now: the accessor's default
            BattleSettings.Override("battle_lod_far", "250.5");
            Assert.Equal(250.5f, BattleSettings.BattleLodFar);
            BattleSettings.Override("battle_lod_far", "junk");
            Assert.Equal(160f, BattleSettings.BattleLodFar);
        }

        /// <summary>The flat table is full at 2,048 keys (and a run of 16 taken slots): keys past that are parsed at every read, with
        /// the same answers. Keys here are fresh string objects, not literals (each its own slot).</summary>
        [Theory]
        [InlineData("1")]
        [InlineData("2")]
        [InlineData("3")]
        public void Past_the_tables_limit_keys_still_read_right(string mode)
        {
            MethodInfo intRead = S.GetMethod("Int", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo floatRead = S.GetMethod("Float", BindingFlags.NonPublic | BindingFlags.Static);
            var keys = Enumerable.Range(0, 12000).Select(i => new string(("k" + i).ToCharArray())).ToArray();
            for (int i = 0; i < keys.Length; i++) BattleSettings.Override(keys[i], i % 5 == 0 ? "bad" : (i * 7).ToString());
            BattleSettings.Override("settings_parsed_cache", mode);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < keys.Length; i++)
                {
                    int want = i % 5 == 0 ? -1 : i * 7;
                    Assert.Equal(want, (int)intRead.Invoke(null, new object[] { keys[i], -1 }));
                    Assert.Equal((float)want, (float)floatRead.Invoke(null, new object[] { keys[i], -1f }));
                }
        }
    }
}
