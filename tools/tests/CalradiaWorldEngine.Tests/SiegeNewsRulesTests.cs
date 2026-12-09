using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.SiegeNewsRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-146 siege_alarm_news: word of a host travels at the bearer's pace, and a fast host can beat it.</summary>
    public class SiegeNewsRulesTests
    {
        [Theory]
        [InlineData(14000f, Bearer.Rider, 1.1f)]    // 0.1 h to set off + 1 h in the saddle
        [InlineData(5000f, Bearer.Foot, 1.3f)]      // 0.3 h + 1 h on foot
        [InlineData(0f, Bearer.Rider, 0.1f)]
        [InlineData(-5f, Bearer.Foot, 0.3f)]        // no negative road
        public void Word_travels_at_the_bearers_pace(float d, Bearer by, float hours) =>
            Assert.Equal(hours, TravelHours(d, by), 3);

        [Fact]
        public void A_rider_is_faster_than_refugees()
        {
            Assert.True(TravelHours(8000f, Bearer.Rider) < TravelHours(8000f, Bearer.Foot));
            Assert.Equal(10.0 + TravelHours(7000f, Bearer.Rider), HeardAt(10.0, 7000f, Bearer.Rider), 6);
        }

        [Theory]
        [InlineData(true, true, 10000f, true)]
        [InlineData(false, true, 10000f, false)]    // another realm's people do not run to warn this town
        [InlineData(true, false, 10000f, false)]    // nothing seen
        [InlineData(true, true, 16000f, false)]     // too far to bring word
        public void Who_sends_word(bool realm, bool sees, float d, bool want) => Assert.Equal(want, SendsWord(realm, sees, d));

        [Theory]
        [InlineData(12.0, 11.5, 10.0, 5000f, true)]
        [InlineData(11.0, 11.5, 10.0, 5000f, false)]   // not arrived yet: the town does not know
        [InlineData(19.0, 11.5, 10.0, 5000f, false)]   // 9 h old: stale
        [InlineData(12.0, 11.5, 10.0, 13000f, false)]  // the host has gone off
        public void When_the_town_knows(double now, double heard, double seen, float host, bool want) =>
            Assert.Equal(want, Knows(now, heard, seen, host));

        [Fact]
        public void A_fast_host_beats_the_refugees_but_not_a_rider()
        {
            // Seen 9 km out by a village 8 km from the town; mounted raiders at 12 km/h, foot word at 5 km/h.
            Assert.True(HostFirst(9000f, 12f, 8000f, Bearer.Foot, 2500f));    // 0.54 h vs 1.9 h: the raiders are seen from the walls first
            Assert.False(HostFirst(9000f, 4f, 8000f, Bearer.Rider, 2500f));   // a slow host on foot: the rider (0.67 h) is well ahead of it (1.6 h)
            Assert.False(HostFirst(9000f, 0f, 8000f, Bearer.Foot, 2500f));    // a host standing still never arrives
        }

        [Fact]
        public void The_first_word_counts() => Assert.Equal(3.0, First(3.0, 4.5));

        [Fact]
        public void A_beacon_carries_its_own_arrival()
        {
            // The chain gives the hour the fire reaches the owner; no pace is added on top.
            Assert.Equal(0f, TravelHours(12000f, Bearer.Beacon));
            Assert.Equal(10.2, HeardAt(10.2, 12000f, Bearer.Beacon), 6);
            // A fire 0.2 h after the sighting beats a rider from 8 km (0.67 h).
            Assert.Equal(10.2, First(10.2, HeardAt(10.0, 8000f, Bearer.Rider)), 6);
        }
    }
}
