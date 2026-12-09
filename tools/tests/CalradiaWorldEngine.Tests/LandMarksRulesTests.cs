using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-142 lasting marks (LASTING_MARKS.md): fields by the land plan, burned fields, kilns, mines and spoil, fruit,
    /// saplings, the saved ledger, and the PB state table held to PB's own prefab files.</summary>
    public class LandMarksRulesTests
    {
        private const string Header = "# id\tkind\tcrop\tx\ty\tradius\tvillage\top\tday_from\tday_to\thour_from\thour_to\tpeople\tcarts\tteams\tarea_ha\twalk_m\tfurlong";

        private static string Row(string furlong, string crop, string op, int d0, int d1, string kind = "field") =>
            $"{furlong}_field\t{kind}\t{crop}\t100.5\t200.5\t90\tvillage_x\t{op}\t{d0}\t{d1}\t8\t16\t6\t1\t0\t2.8\t920\t{furlong}";

        /// <summary>Winter corn as the vc11 plan has it: ploughed and sown in autumn (days 44-48), weeded in spring, reaped in
        /// summer (days 30-35).</summary>
        private static Furlong Winter()
        {
            var t = FurlongTable.Parse(new[]
            {
                "# made_by land_growth_labour.py", Header,
                Row("0_1", "winter", "ploughing and sowing", 44, 48),
                Row("0_1", "winter", "weeding", 10, 12),
                Row("0_1", "winter", "reaping", 30, 35),
            });
            return t["0_1"];
        }

        // ---- the furlong table ----

        [Fact]
        public void The_table_gathers_each_furlongs_days_by_operation_and_skips_bad_rows()
        {
            var t = FurlongTable.Parse(new[]
            {
                Header,
                Row("0_1", "winter", "ploughing and sowing", 44, 45),
                Row("0_1", "winter", "reaping", 30, 31),
                Row("0_2", "fallow", "ploughing the fallow", 20, 22),
                Row("0_3", "", "garden work", 1, 2, kind: "garden"),   // not a field
                "junk\tline",
                Row("0_4", "winter", "reaping", 9, 3),   // days backwards
            });
            Assert.Equal(new[] { "0_1", "0_2" }, t.Keys.OrderBy(k => k));
            Assert.Equal(FieldRules.WinterCorn, t["0_1"].Crop);
            Assert.Equal(new[] { 44, 45 }, t["0_1"].Sow.OrderBy(d => d));
            Assert.Equal(new[] { 30, 31 }, t["0_1"].Reap.OrderBy(d => d));
            Assert.Equal(new[] { 20, 21, 22 }, t["0_2"].Plough.OrderBy(d => d));
            Assert.Equal(100.5f, t["0_1"].X);
        }

        [Fact]
        public void A_run_over_the_years_end_is_one_run()
        {
            var days = new HashSet<int> { 82, 83, 0, 1, 40 };
            Assert.Equal(82, LandMarksRules.RunStart(days));
            Assert.Equal(1, LandMarksRules.RunEnd(days));
        }

        // ---- fields ----

        [Fact]
        public void Winter_corn_goes_young_growing_ripe_reaped_then_stubble_until_it_is_sown()
        {
            Furlong f = Winter();
            Assert.Equal(FieldLook.Bare, LandMarksRules.FieldLookOn(f, 48, out _));      // the day it is sown
            Assert.Equal(FieldLook.Young, LandMarksRules.FieldLookOn(f, 55, out _));     // green through the winter
            Assert.Equal(FieldLook.Growing, LandMarksRules.FieldLookOn(f, 10, out _));   // spring, the weeding
            Assert.Equal(FieldLook.Ripe, LandMarksRules.FieldLookOn(f, 27, out float r0));   // gold before the reapers come
            Assert.Equal(0f, r0);
            Assert.Equal(FieldLook.Ripe, LandMarksRules.FieldLookOn(f, 30, out float r1));
            Assert.Equal(FieldLook.Ripe, LandMarksRules.FieldLookOn(f, 35, out float r2));
            Assert.True(r1 > 0f && r1 < r2 && r2 < 1f, $"reaped share grows over the reaping: {r1} then {r2}");
            Assert.Equal(FieldLook.Bare, LandMarksRules.FieldLookOn(f, 36, out _));      // stubble
            Assert.Equal(FieldLook.Bare, LandMarksRules.FieldLookOn(f, 43, out _));
        }

        [Fact]
        public void Every_day_of_the_year_has_one_look_and_the_crop_stands_between_sowing_and_reaping()
        {
            Furlong f = Winter();
            int standing = 0;
            for (int d = 0; d < LandMarksRules.Year; d++)
            {
                FieldLook? l = LandMarksRules.FieldLookOn(f, d, out float share);
                Assert.NotNull(l);
                Assert.InRange(share, 0f, 1f);
                if (l != FieldLook.Bare) standing++;
            }
            Assert.Equal(71, standing);   // days 49 to 29 the next year growing (65), and the six reaping days
        }

        [Fact]
        public void A_fallow_or_unplanned_furlong_is_left_to_the_season_calendar()
        {
            var t = FurlongTable.Parse(new[] { Header, Row("0_2", "fallow", "ploughing the fallow", 20, 22) });
            Assert.Null(LandMarksRules.FieldLookOn(t["0_2"], 21, out _));
            Assert.Null(LandMarksRules.FieldLookOn(null, 21, out _));
        }

        [Fact]
        public void Strips_are_reaped_in_a_stable_order_and_in_the_planned_share()
        {
            int cut = 0;
            for (int i = 0; i < 1000; i++)
            {
                string k = "strip_" + i;
                bool a = LandMarksRules.StripReaped(k, 0.4f);
                Assert.Equal(a, LandMarksRules.StripReaped(k, 0.4f));
                if (a) { cut++; Assert.True(LandMarksRules.StripReaped(k, 0.7f), "a strip cut stays cut as the share grows"); }
            }
            Assert.InRange(cut, 340, 460);
            Assert.False(LandMarksRules.StripReaped("strip_1", 0f));
        }

        [Fact]
        public void A_raid_on_standing_corn_leaves_it_burned_until_the_next_ploughing()
        {
            Furlong f = Winter();
            // raided on day 20 (growing); the next sowing is day 44: burned for 24 days, then the season's look again.
            Assert.Equal(FieldLook.Burned, LandMarksRules.FieldLookOn(f, 21, out _, burnedDoy: 20, daysSinceBurn: 1));
            Assert.Equal(FieldLook.Burned, LandMarksRules.FieldLookOn(f, 40, out _, burnedDoy: 20, daysSinceBurn: 20));
            Assert.Equal(LandMarksRules.FieldLookOn(f, 45, out _), LandMarksRules.FieldLookOn(f, 45, out _, burnedDoy: 20, daysSinceBurn: 25));
            // a raid on stubble burns nothing that lasts
            Assert.Equal(FieldLook.Bare, LandMarksRules.FieldLookOn(f, 40, out _, burnedDoy: 38, daysSinceBurn: 2));
            // a year on, nothing
            Assert.NotEqual(FieldLook.Burned, LandMarksRules.FieldLookOn(f, 21, out _, burnedDoy: 20, daysSinceBurn: 85));
        }

        // ---- kilns ----

        [Fact]
        public void A_kiln_goes_round_stacked_burning_opened_and_stands_cold_in_winter()
        {
            var seen = new Dictionary<MarkState, int>();
            for (int day = 0; day < 12; day++)
            {
                MarkState s = LandMarksRules.KilnOn("site:3", day, FieldRules.Summer, true);
                seen[s] = seen.TryGetValue(s, out int n) ? n + 1 : 1;
            }
            Assert.Equal(3, seen[MarkState.Unlit]);
            Assert.Equal(6, seen[MarkState.Burning]);
            Assert.Equal(3, seen[MarkState.Ready]);
            Assert.Equal(MarkState.Unlit, LandMarksRules.KilnOn("site:3", 5, FieldRules.Winter, true));
            Assert.Equal(MarkState.Unlit, LandMarksRules.KilnOn("site:3", 5, FieldRules.Summer, false));
            Assert.Equal(LandMarksRules.KilnOn("site:3", 7, 1, true), LandMarksRules.KilnOn("site:3", 19, 1, true));   // the round is 12 days
        }

        [Fact]
        public void Kilns_are_not_all_lit_on_the_same_day()
        {
            var burning = Enumerable.Range(0, 30).Count(i => LandMarksRules.KilnOn("site:" + i, 100, FieldRules.Summer, true) == MarkState.Burning);
            Assert.InRange(burning, 5, 25);
        }

        // ---- mines and spoil ----

        [Fact]
        public void A_mine_face_is_worked_out_then_a_new_one_driven()
        {
            int full = 0, spent = 0;
            int round = LandMarksRules.FaceDays("iron") + LandMarksRules.NewFaceDays;
            // over whole rounds of worked days (7 calendar days give 6 worked)
            for (int d = 0; d < round * 7; d++)
            {
                if (LandMarksRules.MineOn("site:9", "iron", d) == MarkState.Full) full++; else spent++;
            }
            Assert.True(full > spent && spent > 0, $"full {full}, depleted {spent}");
            Assert.True(LandMarksRules.FaceDays("gold") > LandMarksRules.FaceDays("silver") && LandMarksRules.FaceDays("silver") > LandMarksRules.FaceDays("coal"));
        }

        [Fact]
        public void Spoil_heaps_only_grow_to_six()
        {
            int last = 0;
            for (int d = 0; d < 400; d++)
            {
                int n = LandMarksRules.SpoilHeaps(d);
                Assert.True(n >= last && n >= 1 && n <= LandMarksRules.MaxSpoil);
                last = n;
            }
            Assert.Equal(1, LandMarksRules.SpoilHeaps(0));
            Assert.Equal(6, last);
            Assert.Equal(LandMarksRules.MaxSpoil, LandMarksRules.SpoilSlots.Length);
        }

        [Fact]
        public void Spoil_kiln_and_face_slots_stay_clear_of_the_builders_site_kit()
        {
            // countryside.py LAYOUTS['mine'] / ['quarry'] / ['charcoal']: the kit's furthest pieces (site frame, metres).
            var kit = new (float X, float Y)[] { (0, 0), (6, 4), (-6, 4), (2, -6), (3, 7), (-9, -2), (-6, -4), (-7, -1), (8, -5), (10, 1), (7, 3), (-6, 5), (3, -7), (4, 6), (-3, -4), (9, -2), (-10, 2),
                                                 (6, 2), (-7, 3), (7, -4), (-5, -5), (4, 6), (-9, -1), (-3, 5), (3, -2),
                                                 (-8.5f, 8.5f) };   // and WorkLife's rest spot: radius + 5 m at 135 deg (default radius 7)
            var ours = LandMarksRules.SpoilSlots.Concat(new[] { LandMarksRules.KilnSlot, LandMarksRules.MineSlot }).ToList();
            foreach (var p in ours)
                foreach (var k in kit)
                    Assert.True(Math.Sqrt((p.X - k.X) * (p.X - k.X) + (p.Y - k.Y) * (p.Y - k.Y)) >= 3.0, $"{p} is within 3 m of the kit piece at {k}");
            for (int i = 0; i < ours.Count; i++)
                for (int j = i + 1; j < ours.Count; j++)
                    Assert.True(Math.Sqrt(Math.Pow(ours[i].X - ours[j].X, 2) + Math.Pow(ours[i].Y - ours[j].Y, 2)) >= 4.0, $"{ours[i]} and {ours[j]} overlap");
        }

        [Fact]
        public void A_mine_works_its_villages_ore()
        {
            Assert.Equal("silver", LandMarksRules.OreOf("silver_mine"));
            Assert.Equal("salt", LandMarksRules.OreOf("salt_mine"));
            Assert.Equal("iron", LandMarksRules.OreOf("iron_mine"));
            Assert.Equal("iron", LandMarksRules.OreOf(null));
            Assert.Equal("pb_silver_mine", LandMarksRules.MinePrefab("silver"));
            Assert.Equal("pb_iron_mine", LandMarksRules.MinePrefab("iron"));
        }

        // ---- fruit and beds ----

        [Fact]
        public void Apples_hang_late_summer_to_autumn_and_olives_autumn_to_winter()
        {
            Assert.Equal(MarkState.Empty, LandMarksRules.FruitOn("pb_apple_tree", 5));
            Assert.Equal(MarkState.Fruits, LandMarksRules.FruitOn("pb_apple_tree", 35));
            Assert.Equal(MarkState.Empty, LandMarksRules.FruitOn("pb_apple_tree", 70));
            Assert.Equal(MarkState.Fruits, LandMarksRules.FruitOn("pb_olive_tree_1", 50));
            Assert.Equal(MarkState.Empty, LandMarksRules.FruitOn("pb_olive_tree_1", 30));
        }

        [Fact]
        public void A_bed_grows_ripens_and_is_lifted()
        {
            Assert.Equal(MarkState.Growing, LandMarksRules.BedOn(3));
            Assert.Equal(MarkState.Grown, LandMarksRules.BedOn(35));
            Assert.Equal(MarkState.Harvested, LandMarksRules.BedOn(60));
        }

        // ---- saplings ----

        [Fact]
        public void A_stump_stands_alone_a_season_then_a_sapling_grows_until_the_tree_is_back()
        {
            Assert.Equal(0f, LandMarksRules.SaplingScale(5));
            float a = LandMarksRules.SaplingScale(22), b = LandMarksRules.SaplingScale(60);
            Assert.True(a >= 0.35f && a < b && b <= 1f, $"{a} then {b}");
            Assert.Equal(0f, LandMarksRules.SaplingScale(FellingRules.RegrowDays));
            string k = FellingRules.Key("tile_ff_16_17", "tree_high_o_pine", 4210.31f, 4598.02f);
            Assert.Equal(LandMarksRules.SaplingPrefab(k), LandMarksRules.SaplingPrefab(k));
            var o = LandMarksRules.SaplingOffset(k);
            double r = Math.Sqrt(o.X * o.X + o.Y * o.Y);
            Assert.InRange(r, 0.69, 1.21);
        }

        // ---- the ledger ----

        [Fact]
        public void The_ledger_round_trips_and_skips_bad_rows()
        {
            var marks = new List<LandMark>
            {
                new LandMark { Kind = "raid", Key = "village_EW1_1", X = 6327.6f, Y = 108.1f, Hours = 2400.5, Value = 20 },
                new LandMark { Kind = "ditch", Key = "c,a;m@p", X = -1.25f, Y = 3e4f, Hours = 1, Value = -0.5f },
            };
            string s = LandMarksRules.Write(1234.5, marks);
            List<LandMark> back = LandMarksRules.Parse(s + "bad;raid,x,1,2,notanumber,0;;", out double epoch);
            Assert.Equal(1234.5, epoch);
            Assert.Equal(2, back.Count);
            Assert.Equal("village_EW1_1", back[0].Key);
            Assert.Equal(6327.6f, back[0].X);
            Assert.Equal(2400.5, back[0].Hours);
            Assert.Equal("camp", back[1].Key);   // separators cleaned out
            Assert.Equal(-0.5f, back[1].Value);
            Assert.Empty(LandMarksRules.Parse(null, out double none));
            Assert.Equal(-1, none);
        }

        [Fact]
        public void The_ledger_drops_old_marks_keeps_the_newest_per_key_and_holds_its_cap()
        {
            var marks = new List<LandMark>();
            for (int i = 0; i < 500; i++) marks.Add(new LandMark { Kind = "raid", Key = "v" + i, Hours = 19000 + i });
            marks.Add(new LandMark { Kind = "raid", Key = "v1", Hours = 20000 });   // raided again
            marks.Add(new LandMark { Kind = "raid", Key = "old", Hours = 0 });       // a year and more ago
            List<LandMark> kept = LandMarksRules.Trim(marks, 20001);
            Assert.Equal(LandMarksRules.MaxMarks, kept.Count);
            Assert.DoesNotContain(kept, m => m.Key == "old");
            Assert.Single(kept, m => m.Key == "v1");
            Assert.Equal(20000, kept.Last().Hours);   // newest last
            Assert.DoesNotContain(kept, m => m.Key == "v0");   // the oldest went
        }

        [Fact]
        public void The_index_finds_marks_by_cell_and_by_key()
        {
            var idx = new LandMarkIndex(new[]
            {
                new LandMark { Kind = "raid", Key = "a", X = 10, Y = 10 },
                new LandMark { Kind = "raid", Key = "b", X = 300, Y = 10 },
                new LandMark { Kind = "raid", Key = "c", X = -10, Y = 10 },
            });
            Assert.Single(idx.InCell(200, 200));
            Assert.Equal("a", idx.InCell(200, 200)[0].Key);
            Assert.Equal("c", idx.InCell(-1, 1)[0].Key);
            Assert.Empty(idx.InCell(10, 5000));
            Assert.Equal("b", idx.Of("raid", "b").Key);
            Assert.Null(idx.Of("ditch", "b"));
            Assert.Equal(0, LandMarkIndex.Empty.Count);
        }

        [Fact]
        public void The_draws_match_the_inspectors_port_bit_for_bit()
        {
            // tools/world/inspector/spawned.py hash01, run on the same keys (python -I, 2026-11-29).
            Assert.Equal(0.23977260227309832, LandMarksRules.Hash01("site:3#kiln"), 12);
            Assert.Equal(0.512677986294189, LandMarksRules.Hash01("site:0#spoil0"), 12);
            Assert.Equal(0.6167694073209468, LandMarksRules.Hash01("strip_1"), 12);
            Assert.Equal(0.6689221886147099, LandMarksRules.Hash01(""), 12);
        }

        // ---- the PB state prefabs, held to PB's files ----

        private static string Root()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "companion", "CalradiaWorldEnginePB", "Prefabs"))) return d.FullName;
            throw new DirectoryNotFoundException("companion/CalradiaWorldEnginePB/Prefabs not found above " + AppContext.BaseDirectory);
        }

        [Fact]
        public void Every_state_child_is_a_direct_child_of_its_PB_prefab_and_the_default_shown_is_a_state()
        {
            var tops = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(Path.Combine(Root(), "companion", "CalradiaWorldEnginePB", "Prefabs"), "*.xml"))
            {
                XDocument doc;
                try { doc = XDocument.Load(file); } catch (Exception) { continue; }
                foreach (XElement e in doc.Root?.Elements("game_entity") ?? Enumerable.Empty<XElement>())
                    tops[(string)e.Attribute("name") ?? ""] = e;
            }
            foreach (var fam in LandMarksRules.States)
            {
                Assert.True(tops.ContainsKey(fam.Key), $"{fam.Key} is not a PB prefab");
                var kids = tops[fam.Key].Element("children")?.Elements("game_entity").ToList() ?? new List<XElement>();
                var names = kids.Select(k => (string)k.Attribute("name")).ToList();
                foreach (var st in fam.Value)
                    if (st.Value != null) Assert.True(names.Contains(st.Value), $"{fam.Key}: {st.Key} shows {st.Value}, which is not its child ({string.Join(", ", names)})");
                var shownByDefault = kids.Where(k => (string)k.Attribute("visible") != "false").Select(k => (string)k.Attribute("name"))
                                         .Where(n => fam.Value.Values.Contains(n)).ToList();
                // PB shows both of the apple tree's children by default; the layer always sets a state as it places or finds one.
                Assert.True(shownByDefault.Count == 1 || (fam.Key == "pb_apple_tree" && shownByDefault.Count == 2), $"{fam.Key}: {shownByDefault.Count} state children shown by default");
            }
        }
    }
}
