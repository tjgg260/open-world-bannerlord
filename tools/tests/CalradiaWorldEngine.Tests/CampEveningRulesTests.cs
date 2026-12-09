using System.Collections.Generic;
using CalradiaWorldEngine;
using CalradiaWorldEngine.Gameplay.Camp;
using Xunit;
using E = CalradiaWorldEngine.Gameplay.Camp.CampEveningRules.Event;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>camp_life_fire (R-151): the evening at camp, tonight's event, its morale and the fish at dawn.</summary>
    public class CampEveningRulesTests
    {
        private static CampEveningRules.Night N(float morale = 50f, float food = 5f, bool unpaid = false, float wounded = 0f, int men = 30,
            bool won = false, E last = E.None, bool banned = false) =>
            new CampEveningRules.Night { Morale = morale, FoodDays = food, Unpaid = unpaid, WoundedShare = wounded, Men = men, WonLately = won, Last = last, DeserterBanned = banned };

        [Fact]
        public void Both_switches_are_off_in_the_shipping_profile()
        {
            Assert.True(BattleSettings.CampLifeFire);   // 0.2 fold: ships on
            Assert.True(BattleSettings.CompanionRequests);
        }

        [Theory]
        [InlineData(16.99f, false)]
        [InlineData(17f, true)]
        [InlineData(23.5f, true)]
        [InlineData(0f, true)]
        [InlineData(2.99f, true)]
        [InlineData(3f, false)]
        [InlineData(12f, false)]
        public void The_evening_is_five_in_the_afternoon_to_three_at_night(float hour, bool evening) =>
            Assert.Equal(evening, CampEveningRules.IsEvening(hour));

        [Fact]
        public void A_middling_night_can_only_be_a_story()
        {
            var n = N();
            Assert.Equal(1, CampEveningRules.Weight(E.Story, n));
            foreach (E e in new[] { E.Song, E.Quarrel, E.Deserter, E.Surgeon }) Assert.Equal(0, CampEveningRules.Weight(e, n));
            for (int seed = 0; seed < 50; seed++) Assert.Equal(E.Story, CampEveningRules.Pick(n, seed));
        }

        [Fact]
        public void High_morale_and_a_victory_bring_the_song()
        {
            Assert.Equal(2, CampEveningRules.Weight(E.Song, N(morale: 60f)));
            Assert.Equal(3, CampEveningRules.Weight(E.Song, N(morale: 60f, won: true)));
            Assert.Equal(1, CampEveningRules.Weight(E.Song, N(morale: 40f, won: true)));
        }

        [Fact]
        public void Each_cause_of_a_quarrel_adds_to_it()
        {
            Assert.Equal(2, CampEveningRules.Weight(E.Quarrel, N(morale: 40f)));
            Assert.Equal(3, CampEveningRules.Weight(E.Quarrel, N(morale: 40f, food: 1f)));
            Assert.Equal(4, CampEveningRules.Weight(E.Quarrel, N(morale: 40f, food: 1f, unpaid: true)));
            Assert.Equal(2, CampEveningRules.Weight(E.Quarrel, N(unpaid: true)));
        }

        [Fact]
        public void Deserters_need_low_morale_a_big_enough_party_and_no_flogging_lately()
        {
            Assert.Equal(3, CampEveningRules.Weight(E.Deserter, N(morale: 20f)));
            Assert.Equal(0, CampEveningRules.Weight(E.Deserter, N(morale: 20f, men: 7)));
            Assert.Equal(0, CampEveningRules.Weight(E.Deserter, N(morale: 20f, banned: true)));
            Assert.Equal(0, CampEveningRules.Weight(E.Deserter, N(morale: 30f)));
        }

        [Fact]
        public void A_quarter_wounded_is_the_surgeons_night()
        {
            Assert.Equal(2, CampEveningRules.Weight(E.Surgeon, N(wounded: 0.25f)));
            Assert.Equal(0, CampEveningRules.Weight(E.Surgeon, N(wounded: 0.24f)));
        }

        [Fact]
        public void Last_nights_event_is_not_played_again_but_a_story_may_be()
        {
            Assert.Equal(0, CampEveningRules.Weight(E.Song, N(morale: 80f, last: E.Song)));
            Assert.Equal(1, CampEveningRules.Weight(E.Story, N(last: E.Story)));
            for (int seed = 0; seed < 200; seed++) Assert.NotEqual(E.Song, CampEveningRules.Pick(N(morale: 80f, won: true, last: E.Song), seed));
        }

        [Fact]
        public void Too_few_men_make_no_evening()
        {
            Assert.Equal(E.None, CampEveningRules.Pick(N(men: 2), 7));
            Assert.NotEqual(E.None, CampEveningRules.Pick(N(men: 3), 7));
        }

        [Fact]
        public void The_pick_follows_the_weights_and_the_seed()
        {
            var bad = N(morale: 20f, food: 1f, unpaid: true, wounded: 0.3f);   // quarrel 4, deserter 3, surgeon 2, story 1
            Assert.Equal(CampEveningRules.Pick(bad, 12345), CampEveningRules.Pick(bad, 12345));
            var count = new Dictionary<E, int>();
            for (int seed = 0; seed < 10000; seed++) { E e = CampEveningRules.Pick(bad, seed); count[e] = count.TryGetValue(e, out int c) ? c + 1 : 1; }
            Assert.False(count.ContainsKey(E.Song));
            Assert.InRange(count[E.Quarrel], 3600, 4400);
            Assert.InRange(count[E.Deserter], 2600, 3400);
            Assert.InRange(count[E.Surgeon], 1600, 2400);
            Assert.InRange(count[E.Story], 700, 1300);
        }

        [Theory]
        [InlineData(E.Song, 0, 3)]
        [InlineData(E.Story, 0, 1)]
        [InlineData(E.Quarrel, 0, -2)]
        [InlineData(E.Quarrel, CampEveningRules.QuarrelSplitRations, 1)]
        [InlineData(E.Quarrel, CampEveningRules.QuarrelExtraWatch, -1)]
        [InlineData(E.Deserter, CampEveningRules.DeserterLetGo, 1)]
        [InlineData(E.Deserter, CampEveningRules.DeserterFlog, -2)]
        [InlineData(E.Deserter, CampEveningRules.DeserterSecondChance, 1)]
        [InlineData(E.Surgeon, 0, 0)]
        public void Each_night_leaves_its_morale(E e, int answer, int morale) => Assert.Equal(morale, CampEveningRules.Morale(e, answer));

        [Theory]
        [InlineData(0.5f, true, 30, 3)]
        [InlineData(0.5f, true, 4, 1)]
        [InlineData(0.5f, false, 30, 0)]
        [InlineData(1f, true, 30, 0)]
        [InlineData(0.5f, true, 0, 0)]
        public void Fish_at_dawn_when_food_is_short_by_water(float food, bool water, int men, int fish) =>
            Assert.Equal(fish, CampEveningRules.FishAtDawn(food, water, men));
    }
}
