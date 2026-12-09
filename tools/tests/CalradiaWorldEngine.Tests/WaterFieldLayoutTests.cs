using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The water caves' data words (the coordinator 2026-11-15): WaterFieldPatch writes them through WaterFieldLayout, the caves
    /// (assembled by tools/re/water_field_caves.py) read them at DATA_LAYOUT. The two must agree word for word, and no literal
    /// offset may stay in WaterFieldPatch.cs -- the 0.1.1 hotfix's dry_sea at +0x28 is V2's gate_on, so a merge that brings a
    /// "+ 0x28" back would flip the underwater gate instead of the ships' word, silently. Both sources are copied beside the
    /// tests as data (the csproj's Sources items).
    /// </summary>
    public class WaterFieldLayoutTests
    {
        private static string Source(string name) => File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Sources", name));

        /// <summary>The caves tool's names -> WaterFieldLayout's constants.</summary>
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["pub"] = nameof(WaterFieldLayout.Pub), ["surf_ret"] = nameof(WaterFieldLayout.SurfRet), ["cnt_on"] = nameof(WaterFieldLayout.CntOn),
            ["cnt_a"] = nameof(WaterFieldLayout.CntA), ["cnt_b"] = nameof(WaterFieldLayout.CntB), ["scene"] = nameof(WaterFieldLayout.Scene),
            ["gate_on"] = nameof(WaterFieldLayout.GateOn), ["dry_sea"] = nameof(WaterFieldLayout.DrySea),
            ["cnt_c"] = nameof(WaterFieldLayout.CntC), ["c_res"] = nameof(WaterFieldLayout.CRes), ["c_xy"] = nameof(WaterFieldLayout.CXy), ["cam_xy"] = nameof(WaterFieldLayout.CamXy),
        };

        private static Dictionary<string, int> Constants() => typeof(WaterFieldLayout)
            .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(int))
            .ToDictionary(f => f.Name, f => (int)f.GetRawConstantValue());

        private static Dictionary<string, int> DataLayout()
        {
            Match m = Regex.Match(Source("water_field_caves.py"), @"^DATA_LAYOUT\s*=\s*\{(?<body>[^}]*)\}", RegexOptions.Multiline);
            Assert.True(m.Success, "DATA_LAYOUT not found in water_field_caves.py");
            return Regex.Matches(m.Groups["body"].Value, @"'(?<k>\w+)'\s*:\s*0x(?<v>[0-9A-Fa-f]+)")
                .Cast<Match>().ToDictionary(x => x.Groups["k"].Value, x => Convert.ToInt32(x.Groups["v"].Value, 16));
        }

        [Fact]
        public void Every_word_the_caves_read_is_the_one_WaterFieldPatch_writes()
        {
            Dictionary<string, int> layout = DataLayout(), consts = Constants();
            Assert.NotEmpty(layout);
            foreach (KeyValuePair<string, int> kv in layout)
            {
                Assert.True(Names.ContainsKey(kv.Key), $"the caves' word '{kv.Key}' has no WaterFieldLayout constant (add one, and to Names here)");
                Assert.True(consts.TryGetValue(Names[kv.Key], out int c), $"WaterFieldLayout.{Names[kv.Key]} is missing");
                Assert.True(c == kv.Value, $"'{kv.Key}': the caves read +0x{kv.Value:X}, WaterFieldLayout.{Names[kv.Key]} is +0x{c:X}");
            }
            foreach (string name in consts.Keys.Where(n => n != nameof(WaterFieldLayout.DataAt)))
                Assert.True(Names.Any(kv => kv.Value == name && layout.ContainsKey(kv.Key)), $"WaterFieldLayout.{name} is no word the caves read");
            // no two words on one offset
            Assert.Equal(layout.Count, layout.Values.Distinct().Count());
        }

        [Fact]
        public void The_data_half_starts_where_the_caves_put_it()
        {
            Match m = Regex.Match(Source("water_field_caves.py"), @"^DATA\s*=\s*0x(?<v>[0-9A-Fa-f]+)", RegexOptions.Multiline);
            Assert.True(m.Success, "DATA not found in water_field_caves.py");
            Assert.Equal(Convert.ToInt32(m.Groups["v"].Value, 16), WaterFieldLayout.DataAt);
        }

        /// <summary>Every data read or write in WaterFieldPatch.cs goes through WaterFieldLayout: a literal "+ 0x28" (or "+ 8")
        /// after DataAt / data is the trap this test is for.</summary>
        [Fact]
        public void WaterFieldPatch_has_no_literal_data_offset()
        {
            string src = Source("WaterFieldPatch.cs");
            string code = Regex.Replace(src, @"//[^\n]*", "");   // (the doc comments name the offsets on purpose)
            var hits = Regex.Matches(code,@"\b(DataAt|data)\s*\+\s*(0x[0-9A-Fa-f]+|\d+)\b").Cast<Match>().Select(x => x.Value).ToList();
            Assert.True(hits.Count == 0, "literal data offsets in WaterFieldPatch.cs (use WaterFieldLayout): " + string.Join("; ", hits));
            Assert.Contains("WaterFieldLayout.DrySea", code);
            Assert.Contains("WaterFieldLayout.GateOn", code);
        }
    }
}
