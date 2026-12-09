using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.WatchChainRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-156 4c beacon_chain_sight: the chain follows the builder's lines of sight (watch_chain_&lt;scene&gt;.tsv).</summary>
    public class WatchChainRulesTests
    {
        private static readonly string[] Table =
        {
            "# R-156 4b watch chain by line of sight (watch_sight.py); next: owner | station id | blank (blind)",
            "id\towner\tkind\tsees_owner\tnext\thops\tpath_m\twatch_m\towner_out",
            "ob_tower_castle_V1\tcastle_V1\ttower\t1\towner\t1\t1252\t3721\t0",
            "ob_beacon_far\tcastle_V1\tbeacon\t0\tob_tower_castle_V1\t2\t4100\t900\t0",
            "ob_tower_castle_B1\tcastle_B1\ttower\t0\t\t0\t0\t2476\t0",
            "short\trow",
        };

        private static readonly HashSet<string> Stations = new HashSet<string> { "ob_tower_castle_V1", "ob_beacon_far", "ob_tower_castle_B1" };

        [Fact]
        public void The_table_is_read_without_its_comment_header_or_short_rows()
        {
            Dictionary<string, string> t = Parse(Table);
            Assert.Equal(3, t.Count);
            Assert.Equal("owner", t["ob_tower_castle_V1"]);
            Assert.Equal("", t["ob_tower_castle_B1"]);
        }

        [Fact]
        public void A_station_that_sees_its_castle_hands_to_it()
        {
            Assert.Equal(Hop.Owner, Resolve("ob_tower_castle_V1", Parse(Table), Stations.Contains, out string n));
            Assert.Null(n);
        }

        [Fact]
        public void A_station_out_of_sight_passes_to_the_one_it_sees()
        {
            Assert.Equal(Hop.Station, Resolve("ob_beacon_far", Parse(Table), Stations.Contains, out string n));
            Assert.Equal("ob_tower_castle_V1", n);
        }

        [Fact]
        public void A_blind_station_passes_nothing_and_tells_no_one()
        {
            Hop h = Resolve("ob_tower_castle_B1", Parse(Table), Stations.Contains, out _);
            Assert.Equal(Hop.Blind, h);
            Assert.False(TellsOwner(h, hasOwner: true, hasHost: true));
        }

        [Fact]
        public void A_next_station_that_is_not_in_the_world_leaves_it_blind()
        {
            Assert.Equal(Hop.Blind, Resolve("ob_beacon_far", Parse(Table), id => id != "ob_tower_castle_V1", out _));
        }

        [Fact]
        public void A_site_the_table_does_not_name_keeps_the_old_rule()
        {
            Assert.Equal(Hop.Fallback, Resolve("ob_watch_new", Parse(Table), Stations.Contains, out _));
            Assert.Equal(Hop.Fallback, Resolve("ob_tower_castle_V1", Parse(new string[0]), Stations.Contains, out _));
            Assert.Equal(Hop.Fallback, Resolve("ob_tower_castle_V1", null, Stations.Contains, out _));
        }

        [Fact]
        public void The_castle_hears_only_with_a_host_and_an_owner()
        {
            Assert.True(TellsOwner(Hop.Owner, true, true));
            Assert.False(TellsOwner(Hop.Owner, true, false));
            Assert.False(TellsOwner(Hop.Owner, false, true));
        }

        [Theory]
        [InlineData(0f, true)]
        [InlineData(1500f, true)]
        [InlineData(1501f, false)]
        [InlineData(-1f, false)]
        public void The_horn_is_heard_near_the_station(float metres, bool heard)
        {
            Assert.Equal(heard, HornHeard(metres));
        }

        [Fact]
        public void The_word_names_the_station()
        {
            Assert.Equal("the watchtower near Sargot", Source("tower", "Sargot"));
            Assert.Equal("the beacon", Source("beacon", null));
            Assert.Equal("the fort near Ocs Hall", Source("fort", "Ocs Hall"));
        }

        [Fact]
        public void A_fire_carried_by_the_chain_beats_a_rider()
        {
            // the R-146 hand-off: the hour the fire reaches the castle is the arrival, no pace on top (SiegeNewsRules)
            Assert.Equal(10.2, SiegeNewsRules.HeardAt(10.2, 6000f, SiegeNewsRules.Bearer.Beacon), 6);
            Assert.True(SiegeNewsRules.HeardAt(10.2, 6000f, SiegeNewsRules.Bearer.Beacon) < SiegeNewsRules.HeardAt(10.0, 6000f, SiegeNewsRules.Bearer.Rider));
        }
    }
}
