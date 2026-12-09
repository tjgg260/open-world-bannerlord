using CalradiaWorldEngine.Gameplay.Knowledge;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-160 delta 12-06 (tools/design/LIVING_LETTERS.md): anyone can carry a letter (living_letters_any_bearer), and AI
    /// Influence's letters carried (living_letters_aii). The pure rules.</summary>
    public class LetterBearerRulesTests
    {
        [Theory]
        [InlineData(LetterRules.ByCompanion, 40, 3, 40)]
        [InlineData(LetterRules.BySoldier, 40, 3, 20)]
        [InlineData(LetterRules.BySoldier, 1, 1, 1)]
        [InlineData(LetterRules.ByRunner, 40, 3, 6)]
        [InlineData(LetterRules.ByRunner, 40, 0, 4)]
        [InlineData(LetterRules.ByBoy, 40, 1, 1)]
        [InlineData(LetterRules.ByBoy, 40, 2, 2)]
        [InlineData(LetterRules.ByPilgrim, 40, 5, 5)]
        [InlineData(LetterRules.ByLordsMan, 40, 5, 0)]
        public void Each_bearer_has_its_cost(string bearer, int letterCost, int days, int cost) => Assert.Equal(cost, LetterRules.Cost(bearer, letterCost, days));

        [Fact]
        public void A_lords_man_costs_a_favour_a_notables_more()
        {
            Assert.Equal(1, LetterRules.Favour(LetterRules.ByLordsMan, false));
            Assert.Equal(2, LetterRules.Favour(LetterRules.ByLordsMan, true));
            Assert.Equal(0, LetterRules.Favour(LetterRules.ByRunner, true));
        }

        [Fact]
        public void A_runner_is_fastest_men_on_foot_slow()
        {
            Assert.True(LetterRules.Pace(LetterRules.ByRunner, true) > LetterRules.Pace(LetterRules.ByCompanion, true));
            Assert.True(LetterRules.Pace(LetterRules.BySoldier, false) < LetterRules.Pace(LetterRules.BySoldier, true));
            Assert.True(LetterRules.Pace(LetterRules.ByBoy, false) < 0.5f);
            Assert.True(LetterRules.Pace(LetterRules.ByPilgrim, false) < 0.5f);
        }

        [Fact]
        public void Armed_men_are_seen_less_a_boy_least()
        {
            Assert.Equal(0.5f, LetterRules.InterceptFactor(LetterRules.BySoldier));
            Assert.Equal(0.25f, LetterRules.InterceptFactor(LetterRules.ByBoy));
            Assert.Equal(1f, LetterRules.InterceptFactor(LetterRules.ByRunner));
        }

        [Fact]
        public void Lords_let_pilgrims_pass_and_a_lords_man_fears_only_his_lords_enemies()
        {
            Assert.True(LetterRules.StoppedBy(LetterRules.ByPilgrim, true, false, false));
            Assert.False(LetterRules.StoppedBy(LetterRules.ByPilgrim, false, true, true));
            Assert.False(LetterRules.StoppedBy(LetterRules.ByLordsMan, false, true, false));
            Assert.True(LetterRules.StoppedBy(LetterRules.ByLordsMan, false, false, true));
            Assert.True(LetterRules.StoppedBy(LetterRules.ByLordsMan, true, false, false));
            Assert.True(LetterRules.StoppedBy(LetterRules.ByRunner, false, true, false));
            Assert.False(LetterRules.StoppedBy(LetterRules.ByRunner, false, false, true));
        }

        [Fact]
        public void Only_a_runner_sells_a_letter_and_more_in_war()
        {
            Assert.Equal(0.08, LetterRules.BribeChance(LetterRules.ByRunner, false));
            Assert.Equal(0.20, LetterRules.BribeChance(LetterRules.ByRunner, true));
            Assert.Equal(0, LetterRules.BribeChance(LetterRules.ByBoy, true));
            Assert.Equal(0, LetterRules.BribeChance(LetterRules.BySoldier, true));
        }

        [Fact]
        public void A_boy_stays_near_and_a_pilgrim_goes_to_towns()
        {
            Assert.True(LetterRules.InReach(LetterRules.ByBoy, 2, false, out _));
            Assert.False(LetterRules.InReach(LetterRules.ByBoy, 3, true, out string why));
            Assert.Contains("too far", why);
            Assert.False(LetterRules.InReach(LetterRules.ByPilgrim, 1, false, out why));
            Assert.Contains("pilgrim", why);
            Assert.True(LetterRules.InReach(LetterRules.ByPilgrim, 9, true, out _));
            Assert.True(LetterRules.InReach(LetterRules.ByRunner, 30, false, out _));
        }

        [Fact]
        public void Who_comes_back_and_who_falls_in()
        {
            Assert.False(LetterRules.ComesBack(LetterRules.ByBoy));
            Assert.False(LetterRules.ComesBack(LetterRules.ByPilgrim));
            Assert.True(LetterRules.ComesBack(LetterRules.ByRunner));
            Assert.True(LetterRules.RejoinsRoster(LetterRules.BySoldier));
            Assert.True(LetterRules.RejoinsRoster(null));
            Assert.False(LetterRules.RejoinsRoster(LetterRules.ByRunner));
            Assert.False(LetterRules.RejoinsRoster(LetterRules.ByLordsMan));
        }

        [Fact]
        public void Each_bearer_is_lost_its_own_way_and_the_news_says_so()
        {
            Assert.Equal(LetterRules.Loss.Taken, LetterRules.LostHow(LetterRules.BySoldier));
            Assert.Equal(LetterRules.Loss.Taken, LetterRules.LostHow(LetterRules.ByLordsMan));
            Assert.Equal(LetterRules.Loss.RanHome, LetterRules.LostHow(LetterRules.ByBoy));
            Assert.Equal(LetterRules.Loss.Robbed, LetterRules.LostHow(LetterRules.ByRunner));
            Assert.Equal("Hardred, your spearman, riding with a letter, was taken near Sargot by looters",
                LetterRules.LostNews(LetterRules.BySoldier, "Hardred, your spearman", "Sargot", "looters"));
            Assert.Contains("came back crying", LetterRules.LostNews(LetterRules.ByBoy, "a boy", "Ortysia", ""));
            Assert.Contains("letter is gone", LetterRules.LostNews(LetterRules.ByRunner, "a runner", "Sargot", null));
        }

        [Fact]
        public void A_sold_letter_reads_as_a_story()
        {
            string s = LetterRules.Bribed("Garios", "he");
            Assert.Contains("Garios", s);
            Assert.Contains("He heard it already", s);
        }

        [Fact]
        public void Bearers_are_called_by_who_they_are()
        {
            Assert.Equal("Hardred, your spearman", LetterRules.Called(LetterRules.BySoldier, "Hardred", "spearman", null, null));
            Assert.Equal("a runner from Sargot", LetterRules.Called(LetterRules.ByRunner, null, null, null, "Sargot"));
            Assert.Equal("Garios's man", LetterRules.Called(LetterRules.ByLordsMan, null, null, "Garios", null));
            Assert.Equal("a pilgrim", LetterRules.Called(LetterRules.ByPilgrim, null, null, null, "Sargot"));
        }

        [Theory]
        [InlineData(LetterRules.ByRunner, 1, "by tomorrow night")]
        [InlineData(LetterRules.BySoldier, 4, "in 4 days")]
        [InlineData(LetterRules.ByBoy, 4, "Someone will bring the answer")]
        public void Setting_out_is_said_in_the_bearers_words(string bearer, int days, string part) => Assert.Contains(part, LetterRules.SetsOut(bearer, days));

        // ---------------------------------------------------------------- AI Influence's letters

        [Fact]
        public void The_bearer_waits_four_hours_for_an_ai_reply()
        {
            Assert.True(LetterRules.AiiWait(true, false, 100, 103.9));
            Assert.False(LetterRules.AiiWait(true, false, 100, 104));
            Assert.False(LetterRules.AiiWait(true, true, 100, 101));
            Assert.False(LetterRules.AiiWait(false, false, 100, 101));
        }

        [Fact]
        public void An_ai_reply_is_carried_once_never_twice()
        {
            Assert.Equal(LetterRules.AiiReplyFate.Carry, LetterRules.AiiAnswer(true, false, 0, 50));
            Assert.Equal(LetterRules.AiiReplyFate.Drop, LetterRules.AiiAnswer(true, true, 50, 60));
            Assert.Equal(LetterRules.AiiReplyFate.Pass, LetterRules.AiiAnswer(true, true, 50, 50 + LetterRules.AiiLateHours + 1));
            Assert.Equal(LetterRules.AiiReplyFate.Pass, LetterRules.AiiAnswer(false, false, 0, 0));
        }

        [Fact]
        public void A_held_letter_is_released_when_no_bearer_can_bring_it()
        {
            Assert.Null(LetterRules.ReleaseWhy(true, false, false, false, false, false, false, 10, 20));
            Assert.Equal("held too long", LetterRules.ReleaseWhy(true, false, false, false, false, false, false, 10, 28));
            Assert.Equal("the switch is off", LetterRules.ReleaseWhy(false, false, false, false, false, false, false, 10, 11));
            Assert.Equal("its bearer was lost", LetterRules.ReleaseWhy(true, false, false, false, false, false, true, 10, 11));
            Assert.Equal("the player is at sea", LetterRules.ReleaseWhy(true, true, false, false, false, false, false, 10, 11));
            Assert.Equal("the player is a prisoner", LetterRules.ReleaseWhy(true, true, true, true, true, false, false, 10, 11));
            Assert.Equal("the sender rides with the player", LetterRules.ReleaseWhy(true, false, false, false, false, true, false, 10, 11));
        }
    }
}
