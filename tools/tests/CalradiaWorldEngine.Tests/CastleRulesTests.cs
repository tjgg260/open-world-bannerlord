using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-119 / R-121 week 5, P6a (CASTLE_POPULATION.md, SARGOT_PEOPLE.md): the garrison seen from outside. The fixture is Usanc Castle (castle_V1) as the shipped world's spot table has it
    /// (tools/world/people_census.py, 2026-11-22): 16 spots, 12 sp_guard, 2 sp_guard_lords_hall_gate, 1 sp_guard_patrol, 1 sp_prison_guard.
    /// </summary>
    public class CastleRulesTests
    {
        private static readonly string[] Usanc =
            Enumerable.Repeat("sp_guard", 12).Concat(new[] { "sp_guard_lords_hall_gate", "sp_guard_lords_hall_gate", "sp_guard_patrol", "sp_prison_guard" }).ToArray();

        [Theory]
        [InlineData(CastleRules.Morning)]
        [InlineData(CastleRules.Afternoon)]
        [InlineData(CastleRules.Dawn)]
        [InlineData(CastleRules.Evening)]
        public void Garrison_ByDayAndAtTheChanges_EveryPostIsManned(int phase)
        {
            Assert.Equal(16, CastleRules.GarrisonShown(60, 16, phase));   // Usanc with a full garrison
        }

        [Fact]
        public void Garrison_NeverMoreThanTheRoster_TheSpots_OrTheCap()
        {
            Assert.Equal(10, CastleRules.GarrisonShown(10, 16, CastleRules.Morning));    // a thin garrison
            Assert.Equal(16, CastleRules.GarrisonShown(200, 16, CastleRules.Morning));   // the spots
            Assert.Equal(24, CastleRules.GarrisonShown(200, 81, CastleRules.Morning));   // castle_B2 in the census: 81 spots, 24 guards, the cap
            Assert.Equal(0, CastleRules.GarrisonShown(0, 16, CastleRules.Morning));
            Assert.Equal(0, CastleRules.GarrisonShown(60, 0, CastleRules.Morning));
            Assert.Equal(0, CastleRules.GarrisonShown(-3, 16, CastleRules.Morning));
        }

        [Fact]
        public void Garrison_AtNight_IsAboutHalf_NeverBelowTheSentries_NeverAboveTheNightCap()
        {
            Assert.Equal(8, CastleRules.GarrisonShown(60, 16, CastleRules.Night));        // Usanc: half of 16
            Assert.Equal(12, CastleRules.GarrisonShown(200, 81, CastleRules.Night));      // half of 24 is 12, under the night cap of 14
            Assert.True(CastleRules.GarrisonShown(200, 81, CastleRules.Night) <= CastleRules.NightCap);
            Assert.Equal(2, CastleRules.GarrisonShown(2, 16, CastleRules.Night));          // two men: both stand
            Assert.Equal(2, CastleRules.GarrisonShown(3, 3, CastleRules.Night));           // half of 3 rounds up to 2
            Assert.Equal(1, CastleRules.GarrisonShown(1, 16, CastleRules.Night));          // one man, one sentry
            Assert.Equal(0, CastleRules.GarrisonShown(0, 16, CastleRules.Night));
        }

        [Fact]
        public void Garrison_AtNight_IsNeverMoreThanByDay()
        {
            for (int roster = 0; roster <= 100; roster += 3)
                for (int spots = 0; spots <= 90; spots += 5)
                    Assert.True(CastleRules.GarrisonShown(roster, spots, CastleRules.Night) <= CastleRules.GarrisonShown(roster, spots, CastleRules.Afternoon));
        }

        [Theory]
        [InlineData(CastleRules.Night, CastleRules.Dawn, true)]
        [InlineData(CastleRules.Afternoon, CastleRules.Evening, true)]
        [InlineData(CastleRules.Dawn, CastleRules.Morning, false)]
        [InlineData(CastleRules.Morning, CastleRules.Afternoon, false)]
        [InlineData(CastleRules.Evening, CastleRules.Night, false)]
        [InlineData(CastleRules.Dawn, CastleRules.Night, false)]
        [InlineData(CastleRules.Night, CastleRules.Night, false)]
        public void WatchChanges_OnlyAtDawnAndEvening(int from, int to, bool changes)
        {
            Assert.Equal(changes, CastleRules.WatchChanges(from, to));
        }

        [Fact]
        public void Torches_TwoAtTheGateByNightAndAtEvening_NoneByDay()
        {
            Assert.Equal(2, CastleRules.Torches(8, CastleRules.Night));
            Assert.Equal(2, CastleRules.Torches(8, CastleRules.Evening));
            Assert.Equal(1, CastleRules.Torches(1, CastleRules.Night));
            Assert.Equal(0, CastleRules.Torches(0, CastleRules.Night));
            foreach (int phase in new[] { CastleRules.Dawn, CastleRules.Morning, CastleRules.Afternoon }) Assert.Equal(0, CastleRules.Torches(8, phase));
        }

        [Fact]
        public void PostRank_GateBeforeHallGateBeforePatrolBeforeGuardBeforePrison()
        {
            Assert.True(CastleRules.PostRank("sp_guard_lords_hall_gate") < CastleRules.PostRank("sp_guard_patrol"));
            Assert.True(CastleRules.PostRank("sp_guard_patrol") < CastleRules.PostRank("sp_guard"));
            Assert.True(CastleRules.PostRank("sp_guard") < CastleRules.PostRank("sp_prison_guard"));
            Assert.True(CastleRules.PostRank("sp_guard_gate") < CastleRules.PostRank("sp_guard_lords_hall_gate"));
            Assert.Equal(CastleRules.PostRank("sp_guard"), CastleRules.PostRank("something_unknown"));
            Assert.Equal(CastleRules.PostRank("sp_guard"), CastleRules.PostRank(null));
            Assert.Equal(CastleRules.PostRank("sp_guard_patrol"), CastleRules.PostRank("SP_GUARD_PATROL"));
        }

        [Fact]
        public void PostsKept_UsancAtNight_KeepsTheHallGateAndThePatrolFirst()
        {
            var kept = CastleRules.PostsKept(Usanc, CastleRules.GarrisonShown(60, Usanc.Length, CastleRules.Night));   // 8 of 16
            Assert.Equal(8, kept.Count);
            Assert.Contains(12, kept);   // the two hall gates
            Assert.Contains(13, kept);
            Assert.Contains(14, kept);   // the patrol
            Assert.DoesNotContain(15, kept);   // the prison guard goes off first
            // the ordinary guards fill the rest in the order given
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, kept.Where(i => i < 12).OrderBy(i => i).ToArray());
        }

        [Fact]
        public void PostsKept_IsTheSameEveryCall_AndAllOrNone()
        {
            Assert.Equal(CastleRules.PostsKept(Usanc, 8), CastleRules.PostsKept(Usanc, 8));
            Assert.Equal(16, CastleRules.PostsKept(Usanc, 16).Count);
            Assert.Equal(16, CastleRules.PostsKept(Usanc, 99).Count);
            Assert.Empty(CastleRules.PostsKept(Usanc, 0));
            Assert.Empty(CastleRules.PostsKept(Usanc, -2));
            Assert.Empty(CastleRules.PostsKept(null, 4));
            Assert.Equal(16, CastleRules.PostsKept(Usanc, 99).Distinct().Count());
        }

        [Theory]
        [InlineData(false, false, 150f, true)]
        [InlineData(true, false, 150f, false)]    // a visit hands the castle to SettlementPeople
        [InlineData(false, true, 150f, false)]    // a siege shows its own state
        [InlineData(false, false, 200f, true)]
        [InlineData(false, false, 450f, true)]    // the ring is beyond the 200 m where nothing appears in view
        [InlineData(false, false, 451f, false)]   // outside the dressed ring nothing exists
        public void Dressed_OnlyWhenUnvisitedUnbesiegedAndNear(bool visited, bool siege, float metres, bool dressed)
        {
            Assert.Equal(dressed, CastleRules.Dressed(visited, siege, metres));
        }

        [Fact]
        public void UsancAtNoon_UsesEverySpotItHas()
        {
            Assert.Equal(Usanc.Length, CastleRules.GarrisonShown(40, Usanc.Length, CastleRules.Afternoon));
            Assert.Equal(16, Usanc.Length);
        }
    }
}
