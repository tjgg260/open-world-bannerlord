using System.Linq;
using CalradiaWorldEngine.Gameplay.Menus;
using Xunit;
using Why = CalradiaWorldEngine.Gameplay.Menus.PopupTalkRules.Why;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Other mods' popups as talk (mod_popups_as_talk; tools/design/MOD_MENUS_AS_TALK.md "Popups"): which popups become talk, and
    /// what is said and answered.</summary>
    public class PopupTalkRulesTests
    {
        [Theory]
        [InlineData("RandomEvents", true)]
        [InlineData("Fourberie", true)]
        [InlineData("BannerKings", true)]
        [InlineData("TaleWorlds.CampaignSystem", false)]
        [InlineData("SandBox", false)]
        [InlineData("StoryMode", false)]
        [InlineData("NavalDLC", false)]
        [InlineData("CalradiaWorldEngine", false)]
        [InlineData("CalradiaWorldEngine.AII", false)]
        [InlineData("MCMv5", false)]
        [InlineData("Bannerlord.ButterLib", false)]
        [InlineData("BetterExceptionWindow", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Only_a_gameplay_mods_popup_is_its(string assembly, bool mod) => Assert.Equal(mod, PopupTalkRules.IsFromMod(assembly));

        [Theory]
        [InlineData(true, true, false, false, 0, 1, 2, true, Why.Talk)]
        [InlineData(false, true, false, false, 0, 1, 2, true, Why.NotAMod)]
        [InlineData(true, false, false, false, 0, 1, 2, true, Why.NotInWorld)]
        [InlineData(true, true, true, false, 0, 1, 2, true, Why.Busy)]
        [InlineData(true, true, false, true, 0, 1, 2, true, Why.Timed)]
        [InlineData(true, true, false, false, 0, 3, 5, true, Why.ManyPicks)]
        [InlineData(true, true, false, false, 2, 2, 5, true, Why.ManyPicks)]
        [InlineData(true, true, false, false, 0, 1, 9, true, Why.TooManyChoices)]
        [InlineData(true, true, false, false, 0, 1, 0, true, Why.NoChoices)]
        [InlineData(true, true, false, false, 0, 1, 2, false, Why.NobodyNear)]
        public void Which_popups_become_talk(bool mod, bool world, bool busy, bool timed, int min, int max, int choices, bool near, Why expect) =>
            Assert.Equal(expect, PopupTalkRules.Decide(mod, world, busy, timed, min, max, choices, near));

        [Fact]
        public void A_timer_keeps_it_a_popup_even_with_someone_near_and_two_buttons()
        {
            Assert.Equal(Why.Timed, PopupTalkRules.Decide(true, true, false, true, 0, 1, 2, true));
        }

        [Theory]
        [InlineData("A Stranger", "A stranger asks for bread.", "A stranger asks for bread.")]
        [InlineData("The Merchant.", "He offers you a deal.", "The Merchant. He offers you a deal.")]
        [InlineData("Notice", "", "Notice")]
        [InlineData("", "Just the text.", "Just the text.")]
        [InlineData(null, null, "")]
        public void What_the_person_says(string title, string text, string expect) => Assert.Equal(expect, PopupTalkRules.Say(title, text));

        [Fact]
        public void Buttons_become_lines_yes_then_no_and_a_notice_gets_i_see()
        {
            var c = PopupTalkRules.ButtonChoices(true, "Help him", true, "Ride on");
            Assert.Equal(new[] { "Help him", "Ride on" }, c.Select(x => x.Text).ToArray());
            Assert.Equal(new[] { -1, -2 }, c.Select(x => x.Answer).ToArray());
            var only = PopupTalkRules.ButtonChoices(true, "  ", false, "x");
            Assert.Equal("Yes.", Assert.Single(only).Text);
            var none = PopupTalkRules.ButtonChoices(false, null, false, null);
            Assert.Equal("I see.", Assert.Single(none).Text);
            Assert.Equal(-1, none[0].Answer);
        }

        [Fact]
        public void A_pick_list_offers_its_enabled_items_then_never_mind()
        {
            var c = PopupTalkRules.PickChoices(new[] { "Wine", "Bread", "Salt" }, new[] { true, false, true }, true, "");
            Assert.Equal(new[] { "Wine", "Salt", "Never mind." }, c.Select(x => x.Text).ToArray());
            Assert.Equal(new[] { 0, 2, -2 }, c.Select(x => x.Answer).ToArray());
            Assert.Equal(2, PopupTalkRules.PickCount(new[] { true, false, true }, 3));
            Assert.Equal(2, PopupTalkRules.PickChoices(new[] { "A", "B" }, null, false, null).Count);
        }

        [Fact]
        public void The_ack_is_stable_by_seed()
        {
            Assert.Equal(PopupTalkRules.Ack(7), PopupTalkRules.Ack(7));
            Assert.False(string.IsNullOrEmpty(PopupTalkRules.Ack(-3)));
        }
    }
}
