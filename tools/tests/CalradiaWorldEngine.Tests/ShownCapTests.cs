using CalradiaWorldEngine.Gameplay.Party;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125, party_near_walkers: the men shown near the player have a cap, nearest party first (ShownCap).</summary>
    public class ShownCapTests
    {
        [Fact]
        public void Off_shows_every_man()
        {
            int left = 0;
            Assert.Equal(221, ShownCap.Share(221, 0, ref left));
        }

        [Fact]
        public void Three_hosts_at_the_gate_stay_under_the_cap_plus_representatives()
        {
            // run 20261123_182144: 135, 132 and 221 men, nearest first
            int cap = 200, left = cap, shown = 0;
            int[] got = new int[3];
            int[] hosts = { 135, 132, 221 };
            for (int i = 0; i < hosts.Length; i++) shown += got[i] = ShownCap.Share(hosts[i], cap, ref left);
            Assert.Equal(135, got[0]);   // the nearest whole
            Assert.Equal(65, got[1]);    // the rest of the cap
            Assert.Equal(8, got[2]);     // representatives only: 3 + 221 / 40
            Assert.True(shown <= cap + 10);
        }

        [Fact]
        public void The_nearest_host_is_whole_even_over_the_cap_and_those_behind_are_thinned()
        {
            int cap = 200, left = cap;
            Assert.Equal(221, ShownCap.Share(221, cap, ref left));
            Assert.Equal(0, left);
            Assert.Equal(6, ShownCap.Share(135, cap, ref left));   // 3 + 135 / 40
            Assert.Equal(6, ShownCap.Share(132, cap, ref left));
        }

        [Fact]
        public void A_small_party_past_the_cap_is_shown_whole_up_to_its_representatives()
        {
            int left = 0;
            Assert.Equal(2, ShownCap.Share(2, 200, ref left));
            Assert.Equal(3, ShownCap.Share(30, 200, ref left));
            Assert.Equal(10, ShownCap.Share(800, 200, ref left));
        }

        [Fact]
        public void Under_the_cap_nothing_changes()
        {
            int left = 200;
            Assert.Equal(40, ShownCap.Share(40, 200, ref left));
            Assert.Equal(160, left);
        }
    }
}
