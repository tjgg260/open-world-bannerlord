using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Mod compat workstream 2: which other mods' map notices come by messenger.</summary>
    public class ModNoticeRulesTests
    {
        [Theory]
        [InlineData("BetrothalOfferNotice", ModNoticeRules.Kind.Offer)]
        [InlineData("ExilePetitionMapNotification", ModNoticeRules.Kind.Offer)]
        [InlineData("DramalordQuestNotification", ModNoticeRules.Kind.Offer)]
        [InlineData("TitleAcquiredMapNotification", ModNoticeRules.Kind.Tiding)]
        [InlineData("DemesneLimitNotification", ModNoticeRules.Kind.Tiding)]
        [InlineData("WeaSeasonNotification", ModNoticeRules.Kind.Leave)]
        [InlineData("CustomSmithingStaminaMapNotification", ModNoticeRules.Kind.Leave)]
        [InlineData("CustomWorldEventsAnnouncerWinterMapNotification", ModNoticeRules.Kind.Leave)]
        public void The_notices_the_installed_mods_define_are_sorted(string type, ModNoticeRules.Kind kind) => Assert.Equal(kind, ModNoticeRules.Classify(type));

        [Theory]
        [InlineData("SomeNewAllianceProposalNotice", ModNoticeRules.Kind.Offer)]
        [InlineData("FleetReportMapNotification", ModNoticeRules.Kind.Tiding)]
        [InlineData("MysteryThing", ModNoticeRules.Kind.Leave)]
        [InlineData("", ModNoticeRules.Kind.Leave)]
        [InlineData(null, ModNoticeRules.Kind.Leave)]
        public void A_notice_we_have_not_seen_is_sorted_by_its_words_and_otherwise_left_on_the_strip(string type, ModNoticeRules.Kind kind) => Assert.Equal(kind, ModNoticeRules.Classify(type));

        [Fact]
        public void AI_Influence_s_own_notices_are_never_brought_twice()
        {
            Assert.True(ModNoticeRules.IsAiInfluence("AIInfluence"));
            Assert.True(ModNoticeRules.IsAiInfluence("AIInfluence.Modding"));
            Assert.False(ModNoticeRules.IsAiInfluence("Dramalord"));
            Assert.False(ModNoticeRules.IsAiInfluence(null));
            Assert.False(ModNoticeRules.Brings("BetrothalOfferNotice", "AIInfluence", 0, true));
            Assert.True(ModNoticeRules.Brings("BetrothalOfferNotice", "BellumCivile", 0, true));
        }

        [Fact]
        public void Off_or_too_many_waiting_leaves_the_notice_on_the_strip()
        {
            Assert.False(ModNoticeRules.Brings("BetrothalOfferNotice", "BellumCivile", 0, false));
            Assert.True(ModNoticeRules.Brings("BetrothalOfferNotice", "BellumCivile", ModNoticeRules.MaxWaiting - 1, true));
            Assert.False(ModNoticeRules.Brings("BetrothalOfferNotice", "BellumCivile", ModNoticeRules.MaxWaiting, true));
            Assert.False(ModNoticeRules.Brings("WeaSeasonNotification", "WorldEventsAnnouncer", 0, true));
        }
    }
}
