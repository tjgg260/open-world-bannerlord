using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Wildlife;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-145 farm livestock (src/Gameplay/Wildlife/LivestockRules.cs, farm_livestock / pasture_flocks_seasons). The timetable cases
    /// in Fixtures/livestock_timetable.tsv are shared with tools/world/livestock_timetable.py (R-140's predictor): both must agree.
    /// </summary>
    public class LivestockRulesTests
    {
        private static string Fixture(string name) =>
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures", name));

        public static IEnumerable<object[]> Cases() =>
            File.ReadAllLines(Fixture("livestock_timetable.tsv")).Where(l => l.Length > 0 && l[0] != '#' && !l.StartsWith("kind\t"))
                .Select(l => l.Split('\t')).Select(f => new object[] { f[0], float.Parse(f[1], CultureInfo.InvariantCulture), int.Parse(f[2]), f[3], float.Parse(f[4], CultureInfo.InvariantCulture) });

        [Theory]
        [MemberData(nameof(Cases))]
        public void The_shared_timetable_cases_hold(string kind, float hour, int season, string state, float along)
        {
            Assert.Equal(state, LivestockRules.At(kind, hour, season).ToString());
            Assert.Equal(along, LivestockRules.Along(kind, hour, season), 3);
        }

        [Fact]
        public void The_case_file_covers_every_kind_and_every_state()
        {
            var rows = Cases().ToList();
            Assert.True(rows.Count >= 25);
            foreach (string k in new[] { "hens", "geese", "cows", "pigs", "sheep" }) Assert.Contains(rows, r => (string)r[0] == k);
            foreach (string s in new[] { "In", "Out", "Going", "Coming" }) Assert.Contains(rows, r => (string)r[3] == s);
        }

        [Theory]
        [InlineData("cows")]
        [InlineData("pigs")]
        public void Byre_and_sty_beasts_stay_in_all_winter(string kind)
        {
            for (float h = 0f; h < 24f; h += 0.25f) Assert.Equal(LivestockRules.State.In, LivestockRules.At(kind, h, LivestockRules.Winter));
        }

        [Fact]
        public void Everything_is_in_at_midnight_and_every_day_kind_is_out_at_noon_in_summer()
        {
            foreach (string k in new[] { "hens", "geese", "cows", "pigs", "sheep" })
            {
                for (int s = 0; s < 4; s++) Assert.Equal(LivestockRules.State.In, LivestockRules.At(k, 0f, s));
                Assert.Equal(LivestockRules.State.Out, LivestockRules.At(k, 12f, LivestockRules.Summer));
            }
        }

        [Fact]
        public void A_day_goes_in_order_in_going_out_coming_in_with_no_jumps_along_the_walk()
        {
            foreach (string k in new[] { "hens", "geese", "cows", "pigs", "sheep" })
            {
                for (int s = 0; s < 4; s++)
                {
                    var seen = new List<LivestockRules.State>();
                    float prev = 0f;
                    for (float h = 0f; h < 24f; h += 1f / 60f)
                    {
                        var st = LivestockRules.At(k, h, s);
                        if (seen.Count == 0 || seen[seen.Count - 1] != st) seen.Add(st);
                        float a = LivestockRules.Along(k, h, s);
                        Assert.InRange(a, 0f, 1f);
                        Assert.True(Math.Abs(a - prev) <= 1f / 60f + 1e-4f, $"{k} season {s} hour {h}: along jumps {prev} -> {a}");
                        prev = a;
                    }
                    if (LivestockRules.Day(k, s, out _, out _))
                        Assert.Equal(new[] { LivestockRules.State.In, LivestockRules.State.Going, LivestockRules.State.Out, LivestockRules.State.Coming, LivestockRules.State.In }, seen);
                    else Assert.Equal(new[] { LivestockRules.State.In }, seen);
                }
            }
        }

        [Fact]
        public void Winter_days_are_shorter_than_summer_days()
        {
            foreach (string k in new[] { "hens", "geese", "sheep" })
            {
                LivestockRules.Day(k, LivestockRules.Summer, out float sl, out float sh);
                LivestockRules.Day(k, LivestockRules.Winter, out float wl, out float wh);
                Assert.True(wh - wl < sh - sl, k);
            }
        }

        [Fact]
        public void Summer_takes_the_far_pasture_winter_the_near_and_spring_the_days_pick()
        {
            Assert.Equal(2, LivestockRules.PastureRank(LivestockRules.Summer, 3, 0));
            Assert.Equal(0, LivestockRules.PastureRank(LivestockRules.Winter, 3, 2));
            Assert.Equal(1, LivestockRules.PastureRank(LivestockRules.Spring, 3, 1));
            Assert.Equal(1, LivestockRules.PastureRank(LivestockRules.Autumn, 2, 5));
            Assert.Equal(0, LivestockRules.PastureRank(LivestockRules.Summer, 1, 0));
            Assert.Equal(-1, LivestockRules.PastureRank(LivestockRules.Summer, 0, 0));
        }

        [Fact]
        public void The_caps_hold_farms_and_beasts()
        {
            Assert.True(LivestockRules.MayStock(0, 0, 6));
            Assert.False(LivestockRules.MayStock(LivestockRules.FarmsNear, 0, 1));
            Assert.False(LivestockRules.MayStock(1, LivestockRules.BeastsCap - 2, 3));
            Assert.True(LivestockRules.MayStock(1, LivestockRules.BeastsCap - 3, 3));
            Assert.False(LivestockRules.MayStock(0, 0, 0));
            Assert.True(LivestockRules.Near < LivestockRules.Far);
            Assert.True(LivestockRules.Awake < LivestockRules.Near);
            // a farm must have a ring to come in on: the spawn floor well inside the stocking radius (200 m against the game's 200 m left none)
            Assert.True(LivestockRules.SpawnMin <= LivestockRules.Near * 0.5f);
            Assert.True(LivestockRules.SpawnMin >= 50f);
        }

        [Fact]
        public void Sleep_only_out_of_view_and_far()
        {
            Assert.False(LivestockRules.Sleeps(300f, false));
            Assert.False(LivestockRules.Sleeps(60f, true));
            Assert.True(LivestockRules.Sleeps(150f, true));
        }

        [Fact]
        public void Every_call_is_a_native_event_and_cows_and_the_night_are_silent()
        {
            var known = new HashSet<string>(File.ReadAllLines(Fixture("native_sound_events.txt")).Where(l => l.StartsWith("event:/")));
            foreach (string k in new[] { "hens", "geese", "pigs", "sheep", "dog" })
                for (int p = 0; p < 2; p++) Assert.Contains(LivestockRules.Call(k, p), known);
            Assert.Equal("", LivestockRules.Call("cows", 0));
            Assert.False(LivestockRules.Calls("cows", LivestockRules.State.Out, 5f, 999f, 0f));
            Assert.False(LivestockRules.Calls("hens", LivestockRules.State.In, 5f, 999f, 0f));
            Assert.False(LivestockRules.Calls("hens", LivestockRules.State.Out, LivestockRules.CallNear + 1f, 999f, 0f));
            Assert.False(LivestockRules.Calls("hens", LivestockRules.State.Out, 5f, LivestockRules.CallEvery - 1f, 0f));
            Assert.True(LivestockRules.Calls("hens", LivestockRules.State.Out, 5f, LivestockRules.CallEvery + 3f, 2f));
        }

        [Fact]
        public void Every_kind_spawns_as_a_native_monster_and_roams_tighter_at_night()
        {
            foreach (string k in new[] { "hens", "geese", "cows", "pigs", "sheep" })
            {
                Assert.NotEqual("", LivestockRules.Item(k));
                Assert.True(LivestockRules.Roam(k, LivestockRules.State.In) < LivestockRules.Roam(k, LivestockRules.State.Out));
            }
            Assert.Equal("hog", LivestockRules.Item("pigs"));
            Assert.Equal("", LivestockRules.Item("horses"));
        }

        [Fact]
        public void A_table_row_reads_and_bad_rows_are_refused()
        {
            Assert.True(LivestockRow.TryParse("cows\t10.5\t20\t3.25\t60\t70\t4\t3\tfarmstead_4\tvillage_V1_1", out var r));
            Assert.Equal("cows", r.Kind);
            Assert.Equal(10.5f, r.NightX);
            Assert.Equal(4f, r.DayZ);
            Assert.Equal(3, r.Count);
            Assert.Equal("farmstead_4", r.Farm);
            Assert.Equal("village_V1_1", r.Village);
            Assert.True(LivestockRow.TryParse("hens\t1\t2\t3\t4\t5\t6\t5\tcottage_2", out r));
            Assert.Equal("", r.Village);
            Assert.False(LivestockRow.TryParse("# kind ...", out _));
            Assert.False(LivestockRow.TryParse("sheep\t1\t2\t3\t4\t5\t6\t5\tf", out _));      // the village flock is WorkLife's
            Assert.False(LivestockRow.TryParse("camels\t1\t2\t3\t4\t5\t6\t5\tf", out _));
            Assert.False(LivestockRow.TryParse("hens\t1\t2\tnan\t4\t5\t6\t5\tf", out _));
            Assert.False(LivestockRow.TryParse("hens\t1\t2\t3\t4\t5\t6\t0\tf", out _));
            Assert.False(LivestockRow.TryParse("hens\t1\t2\t3\t4\t5\t6\t40\tf", out _));
            Assert.False(LivestockRow.TryParse("hens\t1\t2\t3", out _));
            Assert.False(LivestockRow.TryParse("hens\t1,5\t2\t3\t4\t5\t6\t5\tf", out _));
        }
    }
}
