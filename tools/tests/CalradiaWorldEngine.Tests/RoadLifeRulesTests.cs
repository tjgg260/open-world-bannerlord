using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-121 week 5, P3 and P4 (SARGOT_PEOPLE.md): road life's density, hour and market-day factors, the seeded kinds and sizes, and the caps that bound the budget.</summary>
    public class RoadLifeRulesTests
    {
        [Theory]
        [InlineData(0f, 1f)]
        [InlineData(400f, 1f)]
        [InlineData(401f, 0.6f)]
        [InlineData(1500f, 0.6f)]
        [InlineData(1501f, 0.35f)]
        [InlineData(3000f, 0.35f)]
        [InlineData(3001f, 0.2f)]
        [InlineData(-5f, 1f)]
        public void Density_ByDistanceToTheTown(float metres, float expected)
        {
            Assert.Equal(expected, RoadLifeRules.Density(metres));
        }

        [Fact]
        public void Density_NeverRisesWithDistance()
        {
            float last = float.MaxValue;
            for (float m = 0f; m <= 5000f; m += 50f)
            {
                float d = RoadLifeRules.Density(m);
                Assert.True(d <= last, $"{m} m");
                last = d;
            }
        }

        [Fact]
        public void GroupsPerKm_ByRank_BusierRoadsHoldMore()
        {
            Assert.True(RoadLifeRules.GroupsPerKm(RoadLifeRules.Road) > RoadLifeRules.GroupsPerKm(RoadLifeRules.Lane));
            Assert.True(RoadLifeRules.GroupsPerKm(RoadLifeRules.Lane) > RoadLifeRules.GroupsPerKm(RoadLifeRules.Track));
            Assert.True(RoadLifeRules.GroupsPerKm(RoadLifeRules.Track) > RoadLifeRules.GroupsPerKm(RoadLifeRules.Footpath));
            Assert.Equal(RoadLifeRules.GroupsPerKm(RoadLifeRules.Footpath), RoadLifeRules.GroupsPerKm(99));
        }

        [Fact]
        public void HourFactor_ANightOfAlmostNobody_TheMorningBusiest()
        {
            Assert.Equal(0.05f, RoadLifeRules.HourFactor(RoadLifeRules.Night));
            Assert.True(RoadLifeRules.HourFactor(RoadLifeRules.Morning) > RoadLifeRules.HourFactor(RoadLifeRules.Afternoon));
            Assert.True(RoadLifeRules.HourFactor(RoadLifeRules.Afternoon) > RoadLifeRules.HourFactor(RoadLifeRules.Dawn));
            Assert.True(RoadLifeRules.HourFactor(RoadLifeRules.Dawn) > RoadLifeRules.HourFactor(RoadLifeRules.Evening));
            Assert.True(RoadLifeRules.HourFactor(RoadLifeRules.Evening) > RoadLifeRules.HourFactor(RoadLifeRules.Night));
        }

        [Fact]
        public void MarketFactor_OnlyOnAMarketDay_NearTheTown_InTheMorningAndAfternoon()
        {
            Assert.Equal(3f, RoadLifeRules.MarketFactor(true, RoadLifeRules.Morning, 800f));
            Assert.Equal(1.5f, RoadLifeRules.MarketFactor(true, RoadLifeRules.Afternoon, 800f));
            Assert.Equal(1f, RoadLifeRules.MarketFactor(true, RoadLifeRules.Evening, 800f));
            Assert.Equal(1f, RoadLifeRules.MarketFactor(true, RoadLifeRules.Night, 800f));
            Assert.Equal(1f, RoadLifeRules.MarketFactor(false, RoadLifeRules.Morning, 800f));    // no market
            Assert.Equal(1f, RoadLifeRules.MarketFactor(true, RoadLifeRules.Morning, 1501f));   // too far out
            Assert.Equal(3f, RoadLifeRules.MarketFactor(true, RoadLifeRules.Morning, 1500f));
        }

        [Fact]
        public void GroupsWanted_AKilometreOfRoadByRankPhaseAndDistance()
        {
            // a road, in the gate zone, in the morning: 3 per km x 1 x 1.2 = 3.6 -> 4
            Assert.Equal(4, RoadLifeRules.GroupsWanted(1000f, RoadLifeRules.Road, 200f, RoadLifeRules.Morning, false));
            // a footpath far out at night: nothing
            Assert.Equal(0, RoadLifeRules.GroupsWanted(1000f, RoadLifeRules.Footpath, 2500f, RoadLifeRules.Night, false));
            // no road, no groups
            Assert.Equal(0, RoadLifeRules.GroupsWanted(0f, RoadLifeRules.Road, 200f, RoadLifeRules.Morning, false));
            Assert.Equal(0, RoadLifeRules.GroupsWanted(-50f, RoadLifeRules.Road, 200f, RoadLifeRules.Morning, false));
        }

        [Fact]
        public void GroupsWanted_MarketMorningDoublesAndMore_ButNeverPastTheCap()
        {
            int plain = RoadLifeRules.GroupsWanted(1500f, RoadLifeRules.Lane, 300f, RoadLifeRules.Morning, false);
            int market = RoadLifeRules.GroupsWanted(1500f, RoadLifeRules.Lane, 300f, RoadLifeRules.Morning, true);
            Assert.True(market > plain);
            Assert.Equal(RoadLifeRules.MaxGroups, RoadLifeRules.GroupsWanted(100000f, RoadLifeRules.Road, 100f, RoadLifeRules.Morning, true));
        }

        [Fact]
        public void GroupsWanted_FarFromTownIsAlwaysSparserThanNear()
        {
            for (int phase = 0; phase < 5; phase++)
                for (int rank = 0; rank < 4; rank++)
                    Assert.True(RoadLifeRules.GroupsWanted(2000f, rank, 2800f, phase, false) <= RoadLifeRules.GroupsWanted(2000f, rank, 100f, phase, false));
        }

        [Fact]
        public void Seed_IsTheSameForTheSameRoadAndTime_AndDiffersWhenAnythingDoes()
        {
            uint s = RoadLifeRules.Seed(7, 3, 90117, 9);
            Assert.Equal(s, RoadLifeRules.Seed(7, 3, 90117, 9));
            Assert.NotEqual(s, RoadLifeRules.Seed(8, 3, 90117, 9));
            Assert.NotEqual(s, RoadLifeRules.Seed(7, 4, 90117, 9));
            Assert.NotEqual(s, RoadLifeRules.Seed(7, 3, 90118, 9));
            Assert.NotEqual(s, RoadLifeRules.Seed(7, 3, 90117, 10));
        }

        [Fact]
        public void Kind_ByNight_IsAlwaysTheMessenger()
        {
            for (uint seed = 0; seed < 500; seed += 7) Assert.Equal(LocalKind.Messenger, RoadLifeRules.KindFor(seed * 2654435761u, RoadLifeRules.Night));
        }

        [Fact]
        public void Kind_ByDay_FollowsTheWeights_ForTheMostPart()
        {
            var counts = new Dictionary<LocalKind, int>();
            const int n = 11000;
            for (int i = 0; i < n; i++)
            {
                LocalKind k = RoadLifeRules.KindFor(RoadLifeRules.Seed(i, i / 7, 100, 10), RoadLifeRules.Morning);
                counts[k] = counts.TryGetValue(k, out int c) ? c + 1 : 1;
            }
            // carter 3, pedlar 2, basket 3, pilgrims 2, messenger 1 of 11: each within a fifth of its share
            void Near(LocalKind k, int weight) => Assert.InRange(counts[k], (int)(n * weight / 11.0 * 0.8), (int)(n * weight / 11.0 * 1.2));
            Near(LocalKind.Carter, 3);
            Near(LocalKind.Pedlar, 2);
            Near(LocalKind.Basket, 3);
            Near(LocalKind.Pilgrims, 2);
            Near(LocalKind.Messenger, 1);
        }

        [Fact]
        public void Size_ByKind_StaysInTheGroupBounds()
        {
            for (uint seed = 0; seed < 600; seed++)
                foreach (LocalKind k in new[] { LocalKind.Carter, LocalKind.Pedlar, LocalKind.Basket, LocalKind.Pilgrims, LocalKind.Messenger })
                {
                    int size = RoadLifeRules.SizeFor(seed * 40503u, k);
                    Assert.InRange(size, 1, RoadLifeRules.MaxGroupSize);
                }
            Assert.Equal(2, RoadLifeRules.SizeFor(1, LocalKind.Carter));
            Assert.Equal(1, RoadLifeRules.SizeFor(1, LocalKind.Pedlar));
            Assert.Equal(1, RoadLifeRules.SizeFor(1, LocalKind.Messenger));
        }

        [Fact]
        public void Caps_TheGroupsTimesTheLargestGroupFitTheAgentBudget()
        {
            Assert.True(RoadLifeRules.MaxGroups * RoadLifeRules.MaxGroupSize <= RoadLifeRules.MaxAgents);
            Assert.Equal(32, RoadLifeRules.AgentCap(false, RoadLifeRules.Morning));
            Assert.Equal(44, RoadLifeRules.AgentCap(true, RoadLifeRules.Morning));
            Assert.Equal(32, RoadLifeRules.AgentCap(true, RoadLifeRules.Afternoon));
        }
    }
}
