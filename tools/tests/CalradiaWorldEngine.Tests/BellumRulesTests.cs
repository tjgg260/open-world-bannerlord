using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Compat.Bellum;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Compat workstream 8, Bellum Civile in the world (compat_bellum; tools/design/COMPAT_BELLUM.md): the pure rules.</summary>
    public class BellumRulesTests
    {
        [Theory]
        [InlineData("Independence", true)]
        [InlineData("Abdication", true)]
        [InlineData("InstallRuler", true)]
        [InlineData("CrownTitleClaim", true)]
        [InlineData("Royalists", false)]
        [InlineData("Glory", false)]
        [InlineData("Nobility", false)]
        [InlineData("Liberty", false)]
        [InlineData(null, false)]
        public void Only_risings_are_cried_and_rallied(string type, bool rising) => Assert.Equal(rising, BellumRules.IsRising(type));

        private static bool Call(double age = 10, bool war = false, bool leads = true, bool army = false, bool siege = false, bool battle = false,
                                 bool player = false, bool before = false, float dist = 50f) =>
            BellumRules.Called(age, war, leads, army, siege, battle, player, before, dist);

        [Fact]
        public void A_free_member_lord_near_enough_is_called_once() => Assert.True(Call());

        [Fact]
        public void Nobody_busy_far_the_players_or_called_before()
        {
            Assert.False(Call(leads: false));
            Assert.False(Call(army: true));
            Assert.False(Call(siege: true));
            Assert.False(Call(battle: true));
            Assert.False(Call(player: true));
            Assert.False(Call(before: true));
            Assert.False(Call(dist: BellumRules.RallyMaxDistance + 1f));
        }

        [Fact]
        public void Only_in_the_rising_first_week_and_before_its_war()
        {
            Assert.True(Call(age: BellumRules.RallyWithinHours));
            Assert.False(Call(age: BellumRules.RallyWithinHours + 1));
            Assert.False(Call(age: -1));   // (its creation date unread)
            Assert.False(Call(war: true));
        }

        [Fact]
        public void The_rally_ends_at_its_time_or_when_the_rising_is_gone_or_at_war()
        {
            Assert.False(BellumRules.Released(10, false, false));
            Assert.True(BellumRules.Released(BellumRules.RallyHours, false, false));
            Assert.True(BellumRules.Released(1, true, false));
            Assert.True(BellumRules.Released(1, false, true));
        }

        [Fact]
        public void The_formed_cry_names_the_leader_the_cause_and_the_houses()
        {
            string s = BellumRules.Formed("Unqid", "dey Meroc", "Abdication", "Vlandia", "Derthert", new List<string> { "dey Tihr", "dey Folcun", "dey Gunric" });
            Assert.Contains("Unqid of dey Meroc claims that Derthert give up the crown of Vlandia.", s);
            Assert.Contains("Beside Unqid stand the houses of dey Tihr, dey Folcun and dey Gunric.", s);
        }

        [Fact]
        public void One_house_stands_and_more_than_four_are_counted()
        {
            Assert.Contains("Beside Unqid stands the house of dey Tihr.", BellumRules.Formed("Unqid", "dey Meroc", "CrownTitleClaim", "Vlandia", "Derthert", new List<string> { "dey Tihr" }));
            string many = BellumRules.Formed("Unqid", "dey Meroc", "Independence", "Vlandia", "Derthert", new List<string> { "a", "b", "c", "d", "e", "f" });
            Assert.Contains("the houses of a, b, c, d and 2 more.", many);
            Assert.DoesNotContain("Beside", BellumRules.Formed("Unqid", "dey Meroc", "Independence", "Vlandia", "Derthert", new List<string>()));
        }

        [Theory]
        [InlineData("Independence", "to rule their own lands apart from Vlandia")]
        [InlineData("InstallRuler", "to set a new ruler on the throne of Vlandia")]
        [InlineData("CrownTitleClaim", "the crown of Vlandia")]
        [InlineData("Glory", "a cause against Derthert")]
        public void Each_cause_in_a_criers_words(string type, string want) => Assert.Equal(want, BellumRules.Cause(type, "Vlandia", "Derthert"));
    }
}
