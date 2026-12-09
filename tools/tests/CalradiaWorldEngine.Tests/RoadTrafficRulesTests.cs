using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-159, road_traffic (LAND_MODEL step 9): the ledger's trips walked on its ways, and the older land_trips read the same way.</summary>
    public class RoadTrafficRulesTests
    {
        // The 0a ledger as ledger_adapt.py writes it (header, then a made_by comment), and land_trips as the builder writes it.
        private static readonly string[] Ledger =
        {
            "tid\tfrom\tto\tpurpose\twho\tper_day\tseason\thours\tgoods\tpeople\tbeasts\tways\tsrc\tsettlement\ttravel_h",
            "# made_by ledger_adapt.py@6f92786e3a45",
            "t0\tcastle_EW1\tcastle_village_EW1_1\tkin\t\t0.877\t1234\t6-20\t0\t1\t0\tr64;r65;r146\tledger\tcastle_EW1\t0.0",
            "t1\tcastle_EW1\ttown_EW4\tgarrison\t\t2.712\t1234\t6-18\t0\t1\t0\tr64;r65;r145;r9\tledger\tcastle_EW1\t0.0",
            "t2\tvillage_V1_1\ttown_V1\tmarket\t\t3.1\t1234\t5-12\t0\t3\t2\tr1;r2\tcampaign\tvillage_V1_1\t0.0",
            "t3\tfarmstead@4051,5692\tcastle_village_B1_2\thome\t\t0.6\t2\t5-20\t0\t1\t0\t\tledger\tcastle_village_B1_2\t0.0",
        };

        private static readonly string[] LandTrips =
        {
            "# from\tto\tkind\tsrc\tper_day\tseason\thour_from\thour_to\tgoods\tpeople\tbeasts\tpath_ids\thours",
            "castle_EW1\tvillage_EW4_4\tkin\trun\t0.877\t1234\t6\t20\t0\t1\t0\tr64;r66;r151;p2;p3\t0.0",
            "castle_EW4\ttown_V7\tcastle\trun\t2.712\t1234\t6\t18\t0\t1\t0\tr50;r57;r81\t0.0",
            "village_V1_1\ttown_V1\tmarket\tcampaign\t3.1\t1234\t5\t12\t0\t3\t2\tr1\t0.0",
        };

        private static List<TrafficTrip> ReadLedger()
        {
            var problems = new List<string>();
            var t = TrafficTrips.ReadLedger(Ledger, problems);
            Assert.Empty(problems);
            return t;
        }

        [Fact]
        public void The_ledger_reads_by_column_name_past_its_made_by_comment()
        {
            List<TrafficTrip> t = ReadLedger();
            Assert.Equal(4, t.Count);
            Assert.Equal("t1", t[1].Id);
            Assert.Equal("garrison", t[1].Purpose);
            Assert.Equal(6f, t[1].HourFrom); Assert.Equal(18f, t[1].HourTo);
            Assert.Equal(new[] { "r64", "r65", "r145", "r9" }, t[1].Ways);
            Assert.Equal(2, t[2].Beasts); Assert.Equal(3, t[2].People);
            Assert.Empty(t[3].Ways);
        }

        [Fact]
        public void Land_trips_read_into_the_ledgers_shape()
        {
            var problems = new List<string>();
            List<TrafficTrip> t = TrafficTrips.ReadLandTrips(LandTrips, problems);
            Assert.Empty(problems);
            Assert.Equal(3, t.Count);
            Assert.Equal("kin", t[0].Purpose);
            Assert.Equal("ledger", t[0].Src);                 // run -> ledger
            Assert.Equal("garrison", t[1].Purpose);           // castle -> garrison (ledger_schema.py)
            Assert.Equal(new[] { "r64", "r66", "r151", "p2", "p3" }, t[0].Ways);
            Assert.False(t[2].Ours);                          // a campaign journey is a real party
            Assert.Equal(TrafficTrips.Purpose("hamlet"), "kin");
        }

        [Fact]
        public void Columns_in_another_order_read_the_same()
        {
            var lines = new[] { "per_day\tto\tfrom\ttid\tpurpose\tways\tsrc\thours", "1.5\tb\ta\tt9\twood\tg3;g4\tledger\t6-17" };
            TrafficTrip t = TrafficTrips.ReadLedger(lines, new List<string>()).Single();
            Assert.Equal("a", t.From); Assert.Equal("b", t.To); Assert.Equal(1.5f, t.PerDay); Assert.Equal(new[] { "g3", "g4" }, t.Ways);
        }

        [Fact]
        public void Ledger_ways_read_polylines_and_skip_rows_without_one()
        {
            var lines = new[]
            {
                "wid\trank\tpolyline\tjoins\tserves\tcarries_day\tcrossing\tsrc\tsettlement\tlength_m",
                "# made_by ledger_adapt.py",
                "g0\t\t10.0,20.0;30.5,40.0;50,60\tjunction;junction\t\t\t\tnative_road_graph:road\t\t373.0",
                "r64\t\t\t\tmarket:18.4\t42.4\t\tland_ways:built\t\t",
                "w7\tfootpath\t1,2;3,4\t\t\t\t\tland_ways:footpath\t\t",
            };
            var problems = new List<string>();
            Dictionary<string, TrafficWay> w = TrafficTrips.ReadWays(lines, problems);
            Assert.Empty(problems);
            Assert.Equal(new[] { "g0", "w7" }, w.Keys.OrderBy(k => k));
            Assert.Equal(new[] { 10f, 30.5f, 50f }, w["g0"].Xs);
            Assert.Equal("footpath", w["w7"].Rank);
        }

        [Theory]
        [InlineData("r64", 64)]
        [InlineData("g0", 0)]
        [InlineData("p2", -1)]
        [InlineData("w7", -1)]
        [InlineData("r", -1)]
        public void Old_r_ids_and_ledger_g_ids_are_road_graph_edges(string wid, int edge) => Assert.Equal(edge, TrafficTrips.GraphEdge(wid));

        [Fact]
        public void Ranks_come_from_the_ledger_word_else_the_graph_tier()
        {
            Assert.Equal(RoadLifeRules.Road, TrafficTrips.Rank("main", 3));
            Assert.Equal(RoadLifeRules.Footpath, TrafficTrips.Rank("footpath", 1));
            Assert.Equal(RoadLifeRules.Lane, TrafficTrips.Rank("", 2));
            Assert.Equal(RoadLifeRules.Track, TrafficTrips.Rank("", 3));
            Assert.Equal(RoadLifeRules.Footpath, TrafficTrips.Rank("", 0));
        }

        [Theory]
        [InlineData("6-20", true, 6f, 20f)]
        [InlineData("5.5-12", true, 5.5f, 12f)]
        [InlineData("20-6", false, 0f, 24f)]
        [InlineData("", false, 0f, 24f)]
        public void Hours_read_from_to(string s, bool ok, float from, float to)
        {
            Assert.Equal(ok, TrafficTrips.Hours(s, out float f, out float t));
            if (ok) { Assert.Equal(from, f); Assert.Equal(to, t); }
        }

        [Fact]
        public void Only_our_trips_in_their_hours_and_season_walk()
        {
            List<TrafficTrip> t = ReadLedger();
            Assert.True(RoadTrafficRules.Active(t[0], 2, 6f));
            Assert.False(RoadTrafficRules.Active(t[0], 2, 20f));
            Assert.False(RoadTrafficRules.Active(t[0], 2, 5.9f));
            Assert.False(RoadTrafficRules.Active(t[2], 2, 8f));      // campaign: PartyPresence's
            Assert.True(RoadTrafficRules.Active(t[3], 2, 8f));       // season "2"
            Assert.False(RoadTrafficRules.Active(t[3], 4, 8f));
        }

        [Fact]
        public void Edges_chain_into_one_way_each_turned_to_meet_the_last()
        {
            var xs = new List<float[]> { new[] { 10f, 0f }, new[] { 30f, 10f }, new[] { 30f, 40f } };   // the first and second drawn backwards
            var ys = new List<float[]> { new[] { 0f, 0f }, new[] { 0f, 0f }, new[] { 0f, 0f } };
            var ox = new List<float>(); var oy = new List<float>();
            RoadTrafficRules.Chain(xs, ys, ox, oy);
            Assert.Equal(new[] { 0f, 10f, 30f, 40f }, ox);   // the shared ends kept once
        }

        [Fact]
        public void A_weighted_pick_follows_the_weights_and_skips_zeros()
        {
            var w = new List<float> { 0f, 3f, 0f, 1f };
            var counts = new int[4];
            for (uint s = 0; s < 4000; s++) counts[RoadTrafficRules.Pick(w, s * 2654435761u)]++;
            Assert.Equal(0, counts[0]); Assert.Equal(0, counts[2]);
            Assert.InRange(counts[1] / (float)counts[3], 2.4f, 3.7f);
            Assert.Equal(-1, RoadTrafficRules.Pick(new List<float> { 0f, 0f }, 7));
        }

        [Fact]
        public void Spawn_spots_lie_400_to_700_m_from_the_player_never_at_the_end()
        {
            var xs = Enumerable.Range(0, 41).Select(i => i * 50f).ToList();   // 2 km due east
            var ys = xs.Select(_ => 0f).ToList();
            float[] cum = RoadTrafficRules.Cumulative(xs, ys);
            List<float> spots = RoadTrafficRules.SpawnSpots(xs, ys, cum, 0f, 0f);
            Assert.NotEmpty(spots);
            Assert.All(spots, s => Assert.InRange(s, RoadTrafficRules.SpawnFrom, RoadTrafficRules.SpawnTo));
            Assert.Equal(400f, spots[0]);   // nearest first
            Assert.All(RoadTrafficRules.SpawnSpots(xs, ys, cum, 1500f, 0f), s => Assert.True(s <= 2000f - RoadTrafficRules.SpawnFrom));
        }

        [Fact]
        public void The_point_along_walks_the_way()
        {
            var xs = new List<float> { 0f, 100f, 100f }; var ys = new List<float> { 0f, 0f, 100f };
            float[] cum = RoadTrafficRules.Cumulative(xs, ys);
            Assert.Equal(200f, cum[2]);
            RoadTrafficRules.At(xs, ys, cum, 150f, out float x, out float y);
            Assert.Equal(100f, x, 3); Assert.Equal(50f, y, 3);
        }

        [Fact]
        public void Each_purpose_makes_its_group_and_kin_is_never_the_messenger_by_day()
        {
            Assert.Equal(LocalKind.Messenger, RoadTrafficRules.Kind("garrison", 123, RoadLifeRules.Morning));
            Assert.Equal(LocalKind.Messenger, RoadTrafficRules.Kind("levy", 123, RoadLifeRules.Morning));
            Assert.Equal(LocalKind.Carter, RoadTrafficRules.Kind("wood", 123, RoadLifeRules.Morning));
            Assert.Equal(LocalKind.Carter, RoadTrafficRules.Kind("mill", 123, RoadLifeRules.Morning));
            Assert.Equal(LocalKind.Pilgrims, RoadTrafficRules.Kind("pilgrim", 123, RoadLifeRules.Morning));
            Assert.Equal(LocalKind.Basket, RoadTrafficRules.Kind("field", 123, RoadLifeRules.Morning));
            for (uint s = 0; s < 3000; s++) Assert.NotEqual(LocalKind.Messenger, RoadTrafficRules.Kind("kin", s * 977u, RoadLifeRules.Afternoon));
        }

        [Fact]
        public void A_carter_or_a_trip_with_beasts_leads_a_mule()
        {
            Assert.True(RoadTrafficRules.Beast(LocalKind.Carter, 0));
            Assert.True(RoadTrafficRules.Beast(LocalKind.Basket, 2));
            Assert.False(RoadTrafficRules.Beast(LocalKind.Pilgrims, 0));
        }

        [Fact]
        public void LAND_MODELs_caps_hold_four_groups_twenty_people()
        {
            Assert.True(RoadTrafficRules.Fits(3, 16, 4, RoadTrafficRules.MaxGroups, RoadTrafficRules.MaxAgents));
            Assert.False(RoadTrafficRules.Fits(4, 10, 1, RoadTrafficRules.MaxGroups, RoadTrafficRules.MaxAgents));
            Assert.False(RoadTrafficRules.Fits(2, 18, 3, RoadTrafficRules.MaxGroups, RoadTrafficRules.MaxAgents));
        }

        [Fact]
        public void The_groups_wanted_sum_the_stretches_before_rounding()
        {
            // Run 20261202_193334: away from a town (density 0.2) a 600 m road stretch expects 0.36 groups and each stretch rounded to
            // none, so no walker came all ride. Summed first, six such stretches want two groups.
            float one = RoadLifeRules.ExpectedGroups(600f, RoadLifeRules.Road, 5000f, RoadLifeRules.Afternoon, false);
            Assert.InRange(one, 0.35f, 0.37f);
            Assert.Equal(0, RoadLifeRules.GroupsWanted(600f, RoadLifeRules.Road, 5000f, RoadLifeRules.Afternoon, false));
            Assert.Equal(2, RoadTrafficRules.WantedOf(one * 6));
            Assert.Equal(0, RoadTrafficRules.WantedOf(0.3f));
            Assert.Equal(1, RoadTrafficRules.WantedOf(0.5f));
            Assert.Equal(0, RoadTrafficRules.WantedOf(0f));
            Assert.Equal(0, RoadTrafficRules.WantedOf(-1f));
            Assert.Equal(RoadTrafficRules.MaxGroups, RoadTrafficRules.WantedOf(40f));
            // The rounded rule is unchanged for one stretch.
            Assert.Equal((int)System.Math.Round(RoadLifeRules.ExpectedGroups(1000f, RoadLifeRules.Road, 200f, RoadLifeRules.Morning, false),
                System.MidpointRounding.AwayFromZero), RoadLifeRules.GroupsWanted(1000f, RoadLifeRules.Road, 200f, RoadLifeRules.Morning, false));
        }
    }
}
