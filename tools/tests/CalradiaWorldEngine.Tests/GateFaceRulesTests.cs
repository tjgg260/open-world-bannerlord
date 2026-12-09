using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// Streamed gates and whole-navmesh walks (src/GateFaceRules.cs, gate_no_face_scan, R-121 D039). Our gates carried a
    /// face id no face has; the engine walks every face for it, so each castle and town cost frames over 100 ms on arrival.
    /// </summary>
    public class GateFaceRulesTests
    {
        [Fact]
        public void On_a_gate_carries_natives_no_id_and_off_the_old_one()
        {
            Assert.Equal(-1, GateFaceRules.DisableOnOpen(true));
            Assert.Equal(999999, GateFaceRules.DisableOnOpen(false));
        }

        [Theory]
        [InlineData(true, 999999, true)]
        [InlineData(false, 999999, false)]
        [InlineData(true, 999998, false)]   // a real id is always walked
        [InlineData(true, 1000000, false)]
        [InlineData(true, 0, false)]
        [InlineData(true, -1, false)]
        public void Only_the_unused_id_is_answered_without_a_walk_and_only_when_on(bool on, int id, bool skip) =>
            Assert.Equal(skip, GateFaceRules.SkipWalk(on, id));

        [Fact]
        public void What_the_loader_gives_a_gate_passes_its_own_assert_only_when_on()
        {
            Assert.False(GateFaceRules.WalksForNothing(true, GateFaceRules.Unused, GateFaceRules.DisableOnOpen(true)));
            Assert.True(GateFaceRules.WalksForNothing(false, GateFaceRules.Unused, GateFaceRules.DisableOnOpen(false)));   // the bug
        }

        [Theory]
        [InlineData(41, -1, false)]
        [InlineData(41, 42, false)]
        [InlineData(-1, -1, true)]       // NavigationMeshId has no -1 test in native: it would walk
        [InlineData(41, -2, true)]
        [InlineData(41, 999999, false)]  // a piece's own value: the call is answered, no walk
        public void The_assert_by_id(int navMeshId, int disableOnOpen, bool bad) =>
            Assert.Equal(bad, GateFaceRules.WalksForNothing(true, navMeshId, disableOnOpen));

        [Fact]
        public void The_tally_counts_by_settlement_and_names_the_ids_that_found_nothing()
        {
            var t = new FaceWalkTally { Place = "castle_B1" };
            t.Walked(999999, 0, 60);
            t.Walked(999999, 0, 90);
            t.Walked(12, 7, 50);
            t.Place = "town_V7";
            t.SkippedWalk();
            Assert.Equal((3, 2, 1), (t.Walks, t.Empty, t.Skipped));
            var lines = t.Take();
            Assert.Equal(2, lines.Count);
            Assert.Equal("castle_B1: 3 whole-navmesh face walks, 200 ms, worst 90 ms (2 found no face: id 999999 x2); 0 answered without a walk", lines[0]);
            Assert.Equal("town_V7: 0 whole-navmesh face walks, 0 ms, worst 0 ms (0 found no face); 1 answered without a walk", lines[1]);
            Assert.Empty(t.Take());
            t.Reset();
            Assert.Equal((0, 0, 0), (t.Walks, t.Empty, t.Skipped));
        }

        [Fact]
        public void A_long_list_of_ids_is_cut()
        {
            var t = new FaceWalkTally { Place = "x" };
            for (int i = 0; i < 9; i++) t.Walked(100 + i, 0, 1);
            Assert.Contains("105 x1, ...", t.Take()[0]);
        }

        // ---- the source: every gate the loader brings up goes through the rules, and the world data's id is the same one

        private static string Root()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "CalradiaWorldEngine", "src", "NativeSettlementLoader.cs"))) return d.FullName;
            return null;
        }

        [Fact]
        public void No_code_gives_a_gate_a_face_id_of_its_own()
        {
            string src = Path.Combine(Root(), "CalradiaWorldEngine", "src");
            int n = 0;
            foreach (string f in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(f), @"\.NavigationMeshId(?<d>ToDisableOnOpen)?\s*=(?!=)\s*(?<v>[^;]+);"))
                {
                    n++;
                    string want = m.Groups["d"].Success ? "GateFaceRules.DisableOnOpen(" : "GateFaceRules.Unused";
                    Assert.True(m.Groups["v"].Value.StartsWith(want), $"{Path.GetFileName(f)}: {m.Value}");
                }
            Assert.Equal(2, n);   // one place, GateFaces
        }

        [Fact]
        public void The_world_builder_writes_the_same_unused_id()
        {
            string py = File.ReadAllText(Path.Combine(Root(), "tools", "world", "bake_entities.py"));
            Assert.Contains($"UNUSED_FACE_ID = '{GateFaceRules.Unused}'", py);
        }
    }
}
