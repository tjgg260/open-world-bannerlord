using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Mod compatibility workstream 3: mod-made parties and cultures (ModPartyRules).</summary>
    public class ModPartyRulesTests
    {
        private static readonly string[] Pack = { "vlandian", "sturgian", "aserai", "imperial_low" };

        [Fact]
        public void A_native_accent_is_kept_even_when_the_pack_has_no_voices_of_it()
        {
            Assert.Equal("looters", ModPartyRules.AccentFor("looters", "vlandian", "sturgian", Pack, "looters"));
            Assert.Equal("aserai", ModPartyRules.AccentFor("aserai", null, null, Pack, "aserai"));
        }

        [Fact]
        public void An_unknown_culture_is_cast_in_his_sides_accent_then_the_towns_then_a_stable_pack_accent()
        {
            Assert.Equal("sturgian", ModPartyRules.AccentFor("", "sturgian", "vlandian", Pack, "rotr_gondor"));
            Assert.Equal("vlandian", ModPartyRules.AccentFor("", "forest_bandits", "vlandian", Pack, "rotr_gondor"));   // his side has no voices here
            Assert.Equal("vlandian", ModPartyRules.AccentFor(null, "", "", new[] { "vlandian" }, "x"));
            string a = ModPartyRules.AccentFor("", "", "", Pack, "rotr_gondor");
            Assert.Contains(a, Pack);
            Assert.Equal(a, ModPartyRules.AccentFor("", "", "", Pack.Reverse(), "rotr_gondor"));   // the same every time, whatever order the pack lists
            Assert.Equal("", ModPartyRules.AccentFor("", "vlandian", "vlandian", new string[0], "x"));   // a pack with none: unspoken
            Assert.Equal("", ModPartyRules.AccentFor("", "", "", null, null));
        }

        [Fact]
        public void Different_mod_cultures_may_sound_different()
        {
            var pack = new[] { "a", "b", "c", "d", "e", "f", "g", "h" };
            var picked = new[] { "gondor", "rohan", "mordor", "elves", "dwarves", "haradrim" }.Select(c => ModPartyRules.AccentFor("", "", "", pack, c)).Distinct().Count();
            Assert.True(picked >= 3, $"only {picked} accents for six cultures");
        }

        [Fact]
        public void A_troop_with_no_clothes_takes_his_cultures_kit_in_order_and_one_with_a_kit_none()
        {
            Assert.Equal(ModPartyRules.KitSource.Own, ModPartyRules.KitFor(true, true, true, true, true));
            Assert.Equal(ModPartyRules.KitSource.CultureBasic, ModPartyRules.KitFor(false, true, true, true, true));
            Assert.Equal(ModPartyRules.KitSource.CultureElite, ModPartyRules.KitFor(false, false, true, true, true));
            Assert.Equal(ModPartyRules.KitSource.CultureMilitia, ModPartyRules.KitFor(false, false, false, true, true));
            Assert.Equal(ModPartyRules.KitSource.Civilian, ModPartyRules.KitFor(false, false, false, false, true));
            Assert.Equal(ModPartyRules.KitSource.None, ModPartyRules.KitFor(false, false, false, false, false));
        }

        [Theory]
        [InlineData(0, 4, true)]
        [InlineData(3, 4, true)]
        [InlineData(4, 4, false)]
        [InlineData(0, 0, true)]    // a cap under 1 still lets one through
        [InlineData(1, 0, false)]
        public void New_party_groups_are_made_a_few_an_update(int made, int cap, bool may) => Assert.Equal(may, ModPartyRules.MayCreateGroup(made, cap));
    }
}
