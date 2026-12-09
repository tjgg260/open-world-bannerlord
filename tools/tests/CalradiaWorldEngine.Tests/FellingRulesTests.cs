using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-137 tree_felling: the felled tree's key, the save, regrowth, the felled set read across threads, and the fall's maths.</summary>
    public class FellingRulesTests
    {
        private static FelledRow Row(string cell, float x, float y, double hours, string kind = "tree_high_o_pine") =>
            new FelledRow { Cell = cell, Kind = kind, X = x, Y = y, Z = 101.5f, FellHours = hours };

        // ---- the key ----

        [Fact]
        public void A_tree_is_known_by_cell_kind_and_position_to_five_centimetres()
        {
            string k = FellingRules.Key("tile_ff_16_17", "tree_high_o_pine", 4210.31f, 4598.02f);
            Assert.Equal(k, FellingRules.Key("tile_ff_16_17", "tree_high_o_pine", 4210.32f, 4598.01f));   // the same tree read again
            Assert.NotEqual(k, FellingRules.Key("tile_ff_16_17", "tree_high_o_pine", 4210.41f, 4598.02f));   // its neighbour 10 cm off
            Assert.NotEqual(k, FellingRules.Key("tile_ff_16_18", "tree_high_o_pine", 4210.31f, 4598.02f));   // another cell
            Assert.NotEqual(k, FellingRules.Key("tile_ff_16_17", "tree_beech", 4210.31f, 4598.02f));         // another kind
        }

        [Fact]
        public void The_key_does_not_depend_on_the_records_order()
        {
            var a = new FelledSet(new[] { Row("c", 1f, 2f, 0), Row("c", 5f, 6f, 0) });
            var b = new FelledSet(new[] { Row("c", 5f, 6f, 0), Row("c", 1f, 2f, 0) });
            Assert.True(a.Contains("c", "tree_high_o_pine", 5f, 6f) && b.Contains("c", "tree_high_o_pine", 5f, 6f));
            Assert.False(a.Contains("c", "tree_high_o_pine", 9f, 9f));
            Assert.False(FelledSet.Empty.Contains("c", "tree_high_o_pine", 1f, 2f));
        }

        // ---- the save ----

        [Fact]
        public void The_save_round_trips_bit_for_bit()
        {
            var rows = new List<FelledRow> { Row("tile_ff_16_17", 4210.3125f, 4598.0234f, 1234.5), Row("tile_ff_8_9", -12.75f, 0.1f, 99999.25, "tree_beech") };
            string s = FellingRules.Write("rm89vc11", rows);
            List<FelledRow> back = FellingRules.Parse(s, out string scene);
            Assert.Equal("rm89vc11", scene);
            Assert.Equal(2, back.Count);
            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(rows[i].Cell, back[i].Cell);
                Assert.Equal(rows[i].Kind, back[i].Kind);
                Assert.Equal(rows[i].X, back[i].X);
                Assert.Equal(rows[i].Y, back[i].Y);
                Assert.Equal(rows[i].Z, back[i].Z);
                Assert.Equal(rows[i].FellHours, back[i].FellHours);
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("garbage")]
        [InlineData("@;;;,,,;a,b,c,d,e,f;a,b,1,2,3;")]
        [InlineData("@x;c,k,NaN,1,1,1;c,k,1,1,1,notanumber;")]
        public void A_bad_or_empty_save_gives_no_rows_and_never_throws(string saved)
        {
            Assert.Empty(FellingRules.Parse(saved, out _));
        }

        [Fact]
        public void A_save_from_a_German_machine_reads_the_same()
        {
            var was = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                string s = FellingRules.Write("w", new[] { Row("c", 1.5f, 2.25f, 10.5) });
                Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
                FelledRow r = FellingRules.Parse(s, out _).Single();
                Assert.Equal(1.5f, r.X);
                Assert.Equal(10.5, r.FellHours);
            }
            finally { Thread.CurrentThread.CurrentCulture = was; }
        }

        [Fact]
        public void Separators_in_names_cannot_break_the_save()
        {
            string s = FellingRules.Write("a;b@c", new[] { Row("ce,ll;", 1f, 1f, 1, "ki;nd,") });
            FelledRow r = FellingRules.Parse(s, out string scene).Single();
            Assert.Equal("abc", scene);
            Assert.Equal("cell", r.Cell);
            Assert.Equal("kind", r.Kind);
        }

        // ---- the cap and regrowth ----

        [Fact]
        public void The_ledger_keeps_the_newest_300_and_one_row_a_tree()
        {
            var rows = new List<FelledRow>();
            for (int i = 0; i < 400; i++) rows.Add(Row("c", i, 0f, i));
            rows.Add(Row("c", 399f, 0f, 500));   // the same tree felled again later (it had grown back in another save)
            List<FelledRow> kept = FellingRules.Trim(rows, 600);
            Assert.Equal(FellingRules.MaxRows, kept.Count);
            Assert.Equal(100f, kept.Min(r => r.X));                                       // the oldest 100 gone
            Assert.Equal(500.0, kept.Single(r => r.X == 399f).FellHours);                 // one row, the newest
            Assert.Equal(kept.Count, kept.Select(FellingRules.Key).Distinct().Count());
        }

        [Fact]
        public void A_tree_grows_back_after_84_days_and_its_row_goes()
        {
            FelledRow r = Row("c", 1f, 1f, 1000);
            Assert.False(FellingRules.Regrown(r, 1000 + 84 * 24 - 1));
            Assert.True(FellingRules.Regrown(r, 1000 + 84 * 24));
            Assert.Empty(FellingRules.Trim(new[] { r }, 1000 + 85 * 24));
        }

        // ---- the felled set across threads (TREE_FELLING_STUDY.md risk 5) ----

        [Fact]
        public void Workers_reading_while_the_set_is_swapped_never_see_a_torn_set()
        {
            var sets = new FelledSet[] { new FelledSet(new[] { Row("c", 1f, 1f, 0) }), new FelledSet(new[] { Row("c", 1f, 1f, 0), Row("c", 2f, 2f, 0) }) };
            FelledSet current = sets[0];
            int errors = 0;
            using (var stop = new CancellationTokenSource())
            {
                Task[] readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
                {
                    while (!stop.IsCancellationRequested)
                    {
                        FelledSet s = Volatile.Read(ref current);
                        if (!s.Contains("c", "tree_high_o_pine", 1f, 1f)) Interlocked.Increment(ref errors);   // in both sets: must always be seen
                    }
                })).ToArray();
                for (int i = 0; i < 20000; i++) Volatile.Write(ref current, sets[i & 1]);
                stop.Cancel();
                Task.WaitAll(readers);
            }
            Assert.Equal(0, errors);
        }

        // ---- the blows ----

        [Theory]
        [InlineData(0f, 5)]
        [InlineData(4f, 6)]
        [InlineData(18f, 9)]      // vc15's pine: ~60 s at native's ~6.5 s a swing, inside fell_tree's 120 s
        [InlineData(30f, 12)]
        [InlineData(60f, 12)]
        [InlineData(float.NaN, 5)]
        public void Blows_to_fell_go_with_height(float h, int blows) => Assert.Equal(blows, FellingRules.BlowsToFell(h));

        // ---- the fall ----

        [Fact]
        public void The_tree_falls_away_from_the_axe()
        {
            FellVec d = FellingRules.FallDirection(new FellVec(0f, 0f, 0f), new FellVec(3f, 4f, 9f));
            Assert.Equal(0.6f, d.X, 4);
            Assert.Equal(0.8f, d.Y, 4);
            Assert.Equal(0f, d.Z);
            Assert.Equal(1f, FellingRules.FallDirection(new FellVec(1f, 1f, 0f), new FellVec(1f, 1f, 0f)).X);   // on the trunk: a direction, not NaN
        }

        [Fact]
        public void Turning_up_about_the_fall_axis_by_a_right_angle_lays_the_trunk_along_the_fall()
        {
            FellVec dir = new FellVec(0.6f, 0.8f, 0f);
            FellVec up = new FellVec(0f, 0f, 1f);
            FellVec lying = FellingRules.Rotate(up, FellingRules.Axis(dir), (float)Math.PI / 2f);
            Assert.Equal(dir.X, lying.X, 4);
            Assert.Equal(dir.Y, lying.Y, 4);
            Assert.Equal(0f, lying.Z, 4);
            // and keeps a scaled vector's length (a record's rotation carries its scale)
            FellVec scaled = new FellVec(0f, 0f, 1.37f);
            Assert.Equal(1.37f, FellingRules.Rotate(scaled, FellingRules.Axis(dir), 1.1f).Length, 4);
        }

        [Fact]
        public void On_level_ground_it_comes_to_rest_level()
        {
            Assert.Equal((float)Math.PI / 2f, FellingRules.RestAngle(new float[] { 10f, 10f, 10f, 10f, 10f, 10f }, 3f), 4);
        }

        [Fact]
        public void Downhill_it_lies_past_level_and_uphill_short_of_it()
        {
            float step = 3f, slope = (float)Math.Tan(0.2);
            var down = new float[6]; var up = new float[6];
            for (int i = 0; i < 6; i++) { down[i] = 50f - i * step * slope; up[i] = 50f + i * step * slope; }
            Assert.Equal((float)Math.PI / 2f + 0.2f, FellingRules.RestAngle(down, step), 3);
            Assert.Equal((float)Math.PI / 2f - 0.2f, FellingRules.RestAngle(up, step), 3);
        }

        [Fact]
        public void A_cliff_cannot_stand_the_trunk_on_end()
        {
            var cliff = new float[] { 0f, 30f, 60f, 90f, 120f, 150f };
            Assert.Equal((float)Math.PI / 2f - 0.6f, FellingRules.RestAngle(cliff, 2f), 4);
            Assert.Equal((float)Math.PI / 2f, FellingRules.RestAngle(null, 2f), 4);
        }

        [Fact]
        public void The_fall_eases_in_reaches_the_ground_on_time_bounces_and_settles()
        {
            float T = FellingRules.FallSeconds(15f), rest = (float)Math.PI / 2f;
            Assert.Equal(2.2f, T, 3);
            Assert.Equal(0f, FellingRules.Angle(0f, T, rest));
            float a1 = FellingRules.Angle(T * 0.25f, T, rest), a2 = FellingRules.Angle(T * 0.5f, T, rest);
            Assert.True(a2 > 3.5f * a1, "eases in (quadratic)");
            Assert.Equal(rest, FellingRules.Angle(T, T, rest), 4);
            float lowest = rest;
            for (float t = T; t < T + FellingRules.BounceSeconds; t += 0.01f) lowest = Math.Min(lowest, FellingRules.Angle(t, T, rest));
            Assert.InRange(rest - lowest, 0.02f, FellingRules.BounceRadians);              // a bounce, small
            Assert.Equal(rest, FellingRules.Angle(T + FellingRules.BounceSeconds + 0.1f, T, rest));
            Assert.False(FellingRules.Done(T + 0.5f, T));
            Assert.True(FellingRules.Done(T + FellingRules.BounceSeconds, T));
            for (float t = 0f; t < T + 2f; t += 0.01f) Assert.InRange(FellingRules.Angle(t, T, rest), 0f, rest + 1e-4f);   // never through the ground
        }

        [Fact]
        public void Taller_trees_take_longer_to_come_down()
        {
            Assert.True(FellingRules.FallSeconds(30f) > FellingRules.FallSeconds(15f));
            Assert.True(FellingRules.FallSeconds(0f) > 0.5f);
        }

        [Fact]
        public void A_stumps_turn_is_the_same_every_time()
        {
            Assert.Equal(FellingRules.Hash01("k"), FellingRules.Hash01("k"));
            Assert.InRange(FellingRules.Hash01("abc"), 0.0, 1.0);
        }
    }
}
