using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-147 x R-158 wave 2, hailed on the road (AiiHailRules; tools/design/R147_AII_WAVE2.md): which scenes hail, never
    /// nagging, and the person's reason is the scene's real state, capped.</summary>
    public class AiiHailRulesTests
    {
        [Fact]
        public void The_switch_is_off_in_the_profile() => Assert.False(BattleSettings.CompatAiiHailed);

        [Theory]
        [InlineData("BrokenWagon", true)]
        [InlineData("Wounded", true)]
        [InlineData("Refugees", true)]
        [InlineData("Pilgrims", true)]
        [InlineData("LostChild", true)]
        [InlineData("Deserters", false)]   // they keep out of the way
        [InlineData("Funeral", false)]     // they don't stop for a stranger
        [InlineData("Duel", false)]
        [InlineData(null, false)]
        public void Which_scenes_hail(string kind, bool hails) => Assert.Equal(hails, AiiHailRules.Hails(kind));

        [Fact]
        public void A_walker_passing_close_is_hailed()
        {
            Assert.True(AiiHailRules.MayHail("BrokenWagon", 20f, 1.4f, 999f, null, false));
        }

        [Fact]
        public void Never_nagging()
        {
            Assert.False(AiiHailRules.MayHail("BrokenWagon", 40f, 1.4f, 999f, null, false));                      // too far
            Assert.False(AiiHailRules.MayHail("BrokenWagon", 20f, 6f, 999f, null, false));                        // riding past
            Assert.False(AiiHailRules.MayHail("BrokenWagon", 20f, 1.4f, AiiHailRules.GapSeconds - 1f, null, false));   // too soon after the last
            Assert.False(AiiHailRules.MayHail("BrokenWagon", 20f, 1.4f, 999f, "BrokenWagon", false));             // the same kind twice in a row
            Assert.True(AiiHailRules.MayHail("Wounded", 20f, 1.4f, 999f, "BrokenWagon", false));
            Assert.False(AiiHailRules.MayHail("BrokenWagon", 20f, 1.4f, 999f, null, true));                       // a talk, a fight, a request out
            Assert.False(AiiHailRules.MayHail("Funeral", 5f, 0f, 999f, null, false));
        }

        [Theory]
        [InlineData("BrokenWagon", "axle")]
        [InlineData("Wounded", "wounded")]
        [InlineData("Refugees", "food")]
        [InlineData("Pilgrims", "coins")]
        [InlineData("LostChild", "home")]
        public void Each_reason_says_what_they_want_and_names_our_action(string kind, string word)
        {
            string s = AiiHailRules.Situation(new AiiHailRules.SceneIn { Kind = kind, Where = "on the road about 1 km east of Calioc", Home = "Calioc", Village = "Ilias", Goal = "Sargot" });
            Assert.Contains(word, s);
            Assert.Contains("mod:" + AiiHailRules.HelpAction, s);
            Assert.Contains("Do not invent", s);
            Assert.True(s.Length <= AiiHailRules.SituationCap, $"{s.Length}");
            Assert.DoesNotContain("{", s);
        }

        [Fact]
        public void The_real_state_is_in_the_reason()
        {
            string r = AiiHailRules.Situation(new AiiHailRules.SceneIn { Kind = "Refugees", Village = "Ilias", Goal = "Sargot" });
            Assert.Contains("Raiders burned Ilias", r);
            Assert.Contains("making for Sargot", r);
            string w = AiiHailRules.Situation(new AiiHailRules.SceneIn { Kind = "Wounded", Where = "on the road by Calioc", Winner = "Derthert's Party", Loser = "Looters" });
            Assert.Contains("Derthert's Party broke Looters", w);
            string c = AiiHailRules.Situation(new AiiHailRules.SceneIn { Kind = "LostChild" });
            Assert.DoesNotContain(" to .", c);
            Assert.Contains("on the road", c);
        }

        [Fact]
        public void A_kind_that_does_not_hail_has_no_reason() =>
            Assert.Equal("", AiiHailRules.Situation(new AiiHailRules.SceneIn { Kind = "Funeral" }));

        [Fact]
        public void A_long_reason_is_cut_but_keeps_the_action()
        {
            string s = AiiHailRules.Situation(new AiiHailRules.SceneIn { Kind = "Refugees", Village = new string('v', 400), Goal = new string('g', 300) });
            Assert.True(s.Length <= AiiHailRules.SituationCap, $"{s.Length}");
            Assert.EndsWith("mod:" + AiiHailRules.HelpAction + ".", s);
        }

        [Theory]
        [InlineData(null, 0f, null, "on the road")]
        [InlineData("Calioc", 120f, "east", "on the road by Calioc")]
        [InlineData("Calioc", 1100f, "east", "on the road about 1 km east of Calioc")]
        [InlineData("Calioc", 600f, "north", "on the road 600 m north of Calioc")]
        public void Where_as_a_person_says_it(string near, float metres, string compass, string said) =>
            Assert.Equal(said, AiiHailRules.Where(near, metres, compass));
    }
}
