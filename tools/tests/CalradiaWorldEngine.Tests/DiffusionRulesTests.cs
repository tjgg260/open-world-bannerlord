using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Knowledge;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>news_spread_chain (vc17 news_travels): news goes on from a place the day it arrives, so a chain of short hops
    /// carries it as far as it should (the old one-pass day lost hours each hop and died after three or four).</summary>
    public class DiffusionRulesTests
    {
        // A road of places p0..p9, each hop 15 h at caravan pace; every hop lies within the 33.7 h neighbour reach.
        private static IList<string> Line(string id)
        {
            int i = int.Parse(id.Substring(1));
            var l = new List<string>();
            if (i > 0) l.Add("p" + (i - 1));
            if (i < 9) l.Add("p" + (i + 1));
            return l;
        }

        private static double Hop(string a, string b) => 15.0;
        private static bool Any(string to, string from) => true;
        private const double Window = 33.7 + 24.0;

        private static int DayReached(bool chain, string place, out double stamp)
        {
            var held = new Dictionary<string, double> { ["p0"] = 12.0 };
            for (int day = 1; day <= 40; day++)
            {
                DiffusionRules.Spread(held, day * 24.0, Window, chain, Line, Hop, Any);
                if (held.TryGetValue(place, out stamp)) return day;
            }
            stamp = -1;
            return -1;
        }

        [Fact]
        public void The_old_day_loses_the_news_after_a_few_hops()
        {
            Assert.Equal(-1, DayReached(false, "p9", out _));   // the defect, kept as the off arm
        }

        [Fact]
        public void The_chain_carries_it_to_the_end_at_the_true_travel_time()
        {
            int day = DayReached(true, "p9", out double stamp);
            Assert.Equal(12.0 + 9 * 15.0, stamp, 6);   // heard when a traveller would have brought it
            Assert.Equal(7, day);                      // the first day's pass after 147 h
        }

        [Fact]
        public void A_place_reached_today_passes_it_on_today()
        {
            var held = new Dictionary<string, double> { ["p0"] = 0.0 };
            int added = DiffusionRules.Spread(held, 48.0, Window, true, Line, Hop, Any);
            Assert.Equal(3, added);   // p1 at 15, p2 at 30, p3 at 45, all by hour 48
            Assert.Equal(45.0, held["p3"], 6);
            Assert.False(held.ContainsKey("p4"));   // 60 h: tomorrow
        }

        [Fact]
        public void The_earliest_route_wins()
        {
            var nb = new Dictionary<string, IList<string>>
            {
                ["a"] = new List<string> { "b", "c" }, ["b"] = new List<string> { "d" }, ["c"] = new List<string> { "d" }, ["d"] = new List<string>(),
            };
            var hours = new Dictionary<string, double> { ["ab"] = 2, ["bd"] = 20, ["ac"] = 10, ["cd"] = 3 };
            var held = new Dictionary<string, double> { ["a"] = 0.0 };
            DiffusionRules.Spread(held, 48.0, Window, true, id => nb[id], (x, y) => hours[x + y], Any);
            Assert.Equal(13.0, held["d"], 6);   // a-c-d (13 h), not a-b-d (22 h)
        }

        [Fact]
        public void A_place_it_may_not_go_stays_without_it()
        {
            var held = new Dictionary<string, double> { ["p0"] = 0.0 };
            DiffusionRules.Spread(held, 48.0, Window, true, Line, Hop, (to, from) => to != "p2");
            Assert.True(held.ContainsKey("p1"));
            Assert.False(held.ContainsKey("p2"));
            Assert.False(held.ContainsKey("p3"));   // only through p2
        }

        [Fact]
        public void A_holder_past_its_window_spreads_no_more()
        {
            // (In play it spread on its earlier days; the window bounds each day's work to the recent holders.)
            var held = new Dictionary<string, double> { ["p0"] = 0.0 };
            Assert.Equal(0, DiffusionRules.Spread(held, Window + 1.0, Window, true, Line, Hop, Any));
            Assert.False(held.ContainsKey("p1"));
        }
    }
}
