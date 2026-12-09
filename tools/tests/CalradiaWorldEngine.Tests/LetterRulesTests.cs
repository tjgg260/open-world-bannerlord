using CalradiaWorldEngine.Gameplay.Knowledge;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-160 living letters (living_letters; tools/design/LIVING_LETTERS.md): the pure rules.</summary>
    public class LetterRulesTests
    {
        private static bool May(string kind, bool alive = true, bool met = true, bool isPlayer = false, bool prisoner = false, bool child = false,
                                bool isLord = true, bool sameClan = false) =>
            LetterRules.MayWriteTo(kind, alive, met, isPlayer, prisoner, child, isLord, sameClan, out _);

        [Fact]
        public void A_met_free_lord_may_get_any_letter_but_home()
        {
            Assert.True(May(LetterRules.Goodwill));
            Assert.True(May(LetterRules.News));
            Assert.True(May(LetterRules.Follow));
            Assert.True(May(LetterRules.Meet));
            Assert.False(May(LetterRules.Home));
        }

        [Fact]
        public void Nobody_dead_unmet_captive_a_child_or_the_player()
        {
            Assert.False(May(LetterRules.News, alive: false));
            Assert.False(May(LetterRules.News, met: false));
            Assert.False(May(LetterRules.News, prisoner: true));
            Assert.False(May(LetterRules.News, child: true));
            Assert.False(May(LetterRules.News, isPlayer: true));
        }

        [Fact]
        public void Kin_get_home_letters_not_goodwill()
        {
            Assert.True(May(LetterRules.Home, isLord: false, sameClan: true));
            Assert.False(May(LetterRules.Goodwill, sameClan: true));
            Assert.True(May(LetterRules.Follow, isLord: false, sameClan: true));
        }

        [Fact]
        public void A_commoner_outside_the_clan_cannot_be_asked_to_ride()
        {
            Assert.False(May(LetterRules.Follow, isLord: false));
            Assert.False(May(LetterRules.Meet, isLord: false));
            Assert.True(May(LetterRules.News, isLord: false));
        }

        [Fact]
        public void Why_is_said()
        {
            LetterRules.MayWriteTo(LetterRules.News, true, false, false, false, false, true, false, out string why);
            Assert.Equal("you have never met them", why);
            Assert.False(LetterRules.MayWriteTo("poem", true, true, false, false, false, true, false, out why));
            Assert.Equal("no such letter", why);
        }

        [Theory]
        [InlineData(0, 2)]
        [InlineData(-5, 2)]
        [InlineData(74, 2)]
        [InlineData(75, 3)]
        [InlineData(150, 4)]
        [InlineData(300, 6)]
        [InlineData(1000, 6)]
        public void Goodwill_grows_with_the_bearers_charm(int charm, int gain) => Assert.Equal(gain, LetterRules.GoodwillGain(charm));

        [Fact]
        public void Goodwill_counts_once_in_thirty_days()
        {
            Assert.True(LetterRules.GoodwillCounts(double.NaN, 100));
            Assert.True(LetterRules.GoodwillCounts(-1, 100));
            Assert.False(LetterRules.GoodwillCounts(100, 100 + 29 * 24));
            Assert.True(LetterRules.GoodwillCounts(100, 100 + 30 * 24));
        }

        [Theory]
        [InlineData(false, 10, false, false, true)]
        [InlineData(false, 9, false, false, false)]
        [InlineData(false, 50, true, false, false)]
        [InlineData(false, 50, false, true, false)]
        [InlineData(true, -50, false, true, true)]
        public void A_lord_agrees_only_as_a_friend_at_peace_and_free_of_an_army(bool sameClan, int relation, bool atWar, bool inArmy, bool agrees) =>
            Assert.Equal(agrees, LetterRules.Agrees(sameClan, relation, atWar, inArmy));

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(2, 2)]
        [InlineData(40, 2)]
        [InlineData(-3, 0)]
        public void She_takes_up_to_two_riders(int mounted, int escorts) => Assert.Equal(escorts, LetterRules.Escorts(mounted));

        [Theory]
        [InlineData(true, true, false, LetterRules.OnLoad.Keep)]
        [InlineData(false, true, false, LetterRules.OnLoad.HandBack)]
        [InlineData(false, true, true, LetterRules.OnLoad.LeaveCaptive)]
        [InlineData(true, true, true, LetterRules.OnLoad.LeaveCaptive)]
        [InlineData(false, false, false, LetterRules.OnLoad.Drop)]
        public void A_load_keeps_hands_back_or_leaves_her_to_native_captivity(bool rides, bool alive, bool captive, LetterRules.OnLoad what) =>
            Assert.Equal(what, LetterRules.Loaded(rides, alive, captive));

        [Fact]
        public void Unasked_she_rejoins_after_a_day()
        {
            Assert.False(LetterRules.RejoinsUnasked(10, 33));
            Assert.True(LetterRules.RejoinsUnasked(10, 34));
            Assert.False(LetterRules.RejoinsUnasked(-1, 1000));
        }
        // ---- the ride

        [Theory]
        [InlineData(true, false, false, true, true, LetterRules.Reach.Party)]        // in a party: to the party, wherever it goes
        [InlineData(true, false, false, false, true, LetterRules.Reach.Settlement)]  // at home: to the gate
        [InlineData(false, false, false, true, true, LetterRules.Reach.TurnBack)]    // died while she rode
        [InlineData(true, true, false, false, true, LetterRules.Reach.TurnBack)]     // taken while she rode
        [InlineData(true, false, true, true, true, LetterRules.Reach.TurnBack)]      // he joined the player himself
        [InlineData(true, false, false, false, false, LetterRules.Reach.TurnBack)]   // nowhere to be found
        public void She_rides_to_his_party_or_his_gate_or_turns_back(bool alive, bool prisoner, bool withPlayer, bool inParty, bool hasSettlement, LetterRules.Reach want) =>
            Assert.Equal(want, LetterRules.WhereTo(alive, prisoner, withPlayer, inParty, hasSettlement));

        [Fact]
        public void Days_away_are_there_and_back_with_a_third_for_the_roads()
        {
            Assert.Equal(1, LetterRules.DaysAway(0f, 11f));
            Assert.Equal(1, LetterRules.DaysAway(50f, 11f));     // 2 * 50 / 11 * 1.33 = 12 h
            Assert.Equal(2, LetterRules.DaysAway(150f, 11f));    // 36 h
            Assert.Equal(5, LetterRules.DaysAway(400f, 11f));    // 97 h
            Assert.Equal(1, LetterRules.DaysAway(400f, 0f));     // no pace known: a day, never a division by zero
        }

        [Fact]
        public void A_bearer_afoot_walks_back_no_faster_than_six_hours()
        {
            Assert.Equal(6.0, LetterRules.AfootHours(0f));
            Assert.Equal(6.0, LetterRules.AfootHours(20f));
            Assert.Equal(25.0, LetterRules.AfootHours(100f));
        }

        [Fact]
        public void Caught_up_on_her_way_back_she_already_has_the_answer()
        {
            Assert.Equal(LetterRules.Stage.Outbound, LetterRules.StageOf(false, 0));
            Assert.Equal(LetterRules.Stage.Back, LetterRules.StageOf(true, 0));
            Assert.Equal(LetterRules.Stage.Back, LetterRules.StageOf(true, 120));
        }

        // ---- the answer

        [Fact]
        public void A_goodwill_answer_says_whether_it_counted()
        {
            Assert.Contains("was pleased", LetterRules.Answer(LetterRules.Goodwill, true, "Garios", "he", 4, null, null, null));
            string again = LetterRules.Answer(LetterRules.Goodwill, true, "Ira", "she", 0, null, null, null);
            Assert.Contains("not long since your last", again);
            Assert.Contains("She sends her thanks", again);
            Assert.Contains("He sends his thanks", LetterRules.Answer(LetterRules.Goodwill, true, "Chistoph", "he", 0, null, null, null));
        }

        [Fact]
        public void A_name_with_his_in_it_is_left_alone() =>
            Assert.StartsWith("Chistoph took it kindly", LetterRules.Answer(LetterRules.Goodwill, true, "Chistoph", "she", 0, null, null, null));

        [Fact]
        public void A_news_answer_carries_the_news_or_says_there_is_none()
        {
            Assert.Equal("Garios writes back: Bandits hold the ford.", LetterRules.Answer(LetterRules.News, true, "Garios", "he", 0, null, "Bandits hold the ford.", null));
            Assert.Contains("little to tell", LetterRules.Answer(LetterRules.News, true, "Garios", "he", 0, null, "", null));
        }

        [Fact]
        public void A_summons_is_agreed_or_refused_with_his_reason()
        {
            Assert.Equal("Garios will meet you at Sargot.", LetterRules.Answer(LetterRules.Meet, true, "Garios", "he", 0, "Sargot", null, null));
            Assert.Contains("on the road to you", LetterRules.Answer(LetterRules.Follow, true, "Garios", "he", 0, null, null, null));
            Assert.Equal("Garios will not come. He says there is a war between you.",
                         LetterRules.Answer(LetterRules.Follow, false, "Garios", "he", 0, null, null, LetterRules.WhyNot(true, 50, true, false)));
        }

        [Theory]
        [InlineData(false, 50, false, false, "there are no men to bring")]
        [InlineData(true, 50, true, false, "there is a war between you")]
        [InlineData(true, 50, false, true, "the host can't spare a lance")]
        [InlineData(true, 9, false, false, "you are not yet such friends")]
        public void He_says_why_not(bool leads, int relation, bool atWar, bool inArmy, string want) =>
            Assert.Equal(want, LetterRules.WhyNot(leads, relation, atWar, inArmy));

        [Fact]
        public void An_undelivered_letter_comes_back_with_the_reason()
        {
            Assert.Contains("is dead", LetterRules.Undelivered("Garios", false, false));
            Assert.Contains("held captive", LetterRules.Undelivered("Garios", true, true));
            Assert.Contains("could not find Garios", LetterRules.Undelivered("Garios", true, false));
        }

        [Fact]
        public void Come_to_me_is_for_lords_and_kin_like_the_other_summons()
        {
            Assert.True(May(LetterRules.Come));
            Assert.False(May(LetterRules.Come, isLord: false));
            Assert.True(May(LetterRules.Come, isLord: false, sameClan: true));
        }
    }
}
