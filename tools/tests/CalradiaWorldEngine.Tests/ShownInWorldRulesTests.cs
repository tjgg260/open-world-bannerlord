using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.ShownInWorldRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-163 B3 (Logic/ShownInWorldRules; tools/design/MOD_SHOWN_IN_WORLD.md): live campaign numbers -- prosperity, hearth,
    /// relation, influence, council matters, gold -- turned into what the player meets in the world.</summary>
    public class ShownInWorldRulesTests
    {
        [Fact]
        public void The_switches_are_on_in_the_profile()
        {
            Assert.True(BattleSettings.ShownCrowdWealth);
            Assert.True(BattleSettings.ShownHerdWealth);
            Assert.True(BattleSettings.ShownPlaceRelation);
            Assert.True(BattleSettings.ShownHallRelation);
            Assert.True(BattleSettings.ShownCouncilNews);
            Assert.True(BattleSettings.ShownMoneyChanger);
        }

        // ---------------- wealth ----------------

        [Theory]
        [InlineData(1000f, Wealth.Poor)]
        [InlineData(1999f, Wealth.Poor)]
        [InlineData(2000f, Wealth.Middling)]
        [InlineData(6000f, Wealth.Middling)]
        [InlineData(6001f, Wealth.Rich)]
        [InlineData(float.NaN, Wealth.Middling)]
        public void A_town_band_with_no_history(float prosperity, Wealth want) =>
            Assert.Equal(want, Band(prosperity, TownPoor, TownRich));

        [Fact]
        public void Bands_hold_near_an_edge_and_move_once_clearly_past_it()
        {
            // Poor stays poor until 5 % above the edge.
            Assert.Equal(Wealth.Poor, TownBand(Wealth.Poor, 2050f));
            Assert.Equal(Wealth.Middling, TownBand(Wealth.Poor, 2101f));
            // Middling does not drop to poor until 5 % below.
            Assert.Equal(Wealth.Middling, TownBand(Wealth.Middling, 1950f));
            Assert.Equal(Wealth.Poor, TownBand(Wealth.Middling, 1899f));
            // Rich stays rich just under the edge.
            Assert.Equal(Wealth.Rich, TownBand(Wealth.Rich, 5800f));
            Assert.Equal(Wealth.Middling, TownBand(Wealth.Rich, 5600f));
            Assert.Equal(Wealth.Middling, TownBand(Wealth.Middling, 6200f));
            Assert.Equal(Wealth.Rich, TownBand(Wealth.Middling, 6400f));
            // A jump across the middle goes straight through.
            Assert.Equal(Wealth.Rich, TownBand(Wealth.Poor, 9000f));
            Assert.Equal(Wealth.Poor, TownBand(Wealth.Rich, 500f));
            // NaN keeps what it had.
            Assert.Equal(Wealth.Rich, TownBand(Wealth.Rich, float.NaN));
        }

        [Fact]
        public void Village_bands_read_hearths()
        {
            Assert.Equal(Wealth.Poor, VillageBand(Wealth.Middling, 150f));
            Assert.Equal(Wealth.Middling, VillageBand(Wealth.Middling, 400f));
            Assert.Equal(Wealth.Rich, VillageBand(Wealth.Middling, 900f));
        }

        [Fact]
        public void The_crowd_follows_wealth_and_hardship_within_bounds()
        {
            Assert.Equal(1f, CrowdFactor(Wealth.Middling, false, false));
            Assert.True(CrowdFactor(Wealth.Rich, false, false) > 1f);
            Assert.True(CrowdFactor(Wealth.Poor, false, false) < 1f);
            Assert.True(CrowdFactor(Wealth.Middling, true, false) < CrowdFactor(Wealth.Poor, false, false));
            Assert.True(CrowdFactor(Wealth.Middling, false, true) < 1f);
            // Never deserted by wealth alone, never over the cap.
            Assert.Equal(0.3f, CrowdFactor(Wealth.Poor, true, true));
            Assert.True(CrowdFactor(Wealth.Rich, false, false) <= 1.25f);
        }

        [Theory]
        [InlineData(4, Wealth.Middling, false, 4)]
        [InlineData(4, Wealth.Rich, false, 5)]
        [InlineData(12, Wealth.Rich, false, 14)]
        [InlineData(1, Wealth.Rich, false, 2)]
        [InlineData(5, Wealth.Poor, false, 3)]
        [InlineData(1, Wealth.Poor, false, 1)]
        [InlineData(6, Wealth.Rich, true, 0)]
        [InlineData(0, Wealth.Rich, false, 0)]
        public void Pens_are_thin_full_or_empty(int built, Wealth w, bool looted, int want) =>
            Assert.Equal(want, HerdSize(built, w, looted));

        // ---------------- relation ----------------

        [Fact]
        public void A_place_feels_by_its_lord_and_its_notables()
        {
            Assert.Equal(0f, PlaceRelation(false, 50f, 0, 0f));
            Assert.Equal(-30f, PlaceRelation(true, -30f, 0, 0f));
            Assert.Equal(20f, PlaceRelation(false, 0f, 2, 40f));
            // 0.6 * -50 + 0.4 * 50 = -10: the people like you, the lord does not.
            Assert.Equal(-10f, PlaceRelation(true, -50f, 3, 150f), 3);
            Assert.Equal(100f, PlaceRelation(true, 200f, 1, 200f));
        }

        // ---------------- the hall ----------------

        [Fact]
        public void A_friend_passes_a_tier_bar_but_not_war_or_crime()
        {
            Assert.Equal(HallCall.Welcome, Hall(false, true, false, false, 30f));
            Assert.Equal(HallCall.Native, Hall(false, true, false, false, 29f));
            Assert.Equal(HallCall.Native, Hall(false, false, false, false, 80f));   // barred for another reason
            Assert.Equal(HallCall.Native, Hall(false, true, true, false, 80f));
            Assert.Equal(HallCall.Native, Hall(false, true, false, true, 80f));
        }

        [Fact]
        public void An_enemy_of_the_lord_pays_at_an_open_door()
        {
            Assert.Equal(HallCall.Cold, Hall(true, false, false, false, -40f));
            Assert.Equal(HallCall.Native, Hall(true, false, false, false, -39f));
            Assert.Equal(HallCall.Native, Hall(true, false, true, false, -90f));   // war is native's
            Assert.Equal(HallCall.Native, Hall(false, true, false, false, -90f));  // already barred: native's bribe stands
        }

        [Fact]
        public void The_cold_bribe_grows_with_the_town_and_the_hate()
        {
            Assert.Equal(100, ColdBribe(0f, -40f));
            Assert.Equal(200, ColdBribe(4000f, -40f));
            Assert.Equal(400, ColdBribe(4000f, -100f));
            Assert.Equal(2000, ColdBribe(100000f, -100f));
            Assert.Equal(100, ColdBribe(float.NaN, -40f));
            Assert.Equal(0, ColdBribe(3333f, -55f) % 10);
        }

        [Fact]
        public void The_guard_says_who_feels_what()
        {
            Assert.Contains("Lord Garios", HallWords(HallCall.Welcome, "Lord Garios"));
            Assert.Contains("worth my while", HallWords(HallCall.Cold, null));
            Assert.Equal("", HallWords(HallCall.Native, "x"));
        }

        // ---------------- influence and council ----------------

        [Theory]
        [InlineData(100f, 102f, Standing.None)]
        [InlineData(100f, 250f, Standing.Rising)]
        [InlineData(100f, 249f, Standing.None)]
        [InlineData(1000f, 1400f, Standing.None)]   // half again of 1000 is 500
        [InlineData(1000f, 1500f, Standing.Rising)]
        [InlineData(20f, -60f, Standing.Disgraced)]
        [InlineData(-60f, -200f, Standing.None)]   // already in disgrace: no news again
        [InlineData(float.NaN, 500f, Standing.None)]
        public void Influence_moves_that_are_news(float before, float now, Standing want) =>
            Assert.Equal(want, InfluenceMove(before, now));

        [Fact]
        public void One_cry_per_clan_a_week()
        {
            Assert.True(NewsDue(double.NaN, 10));
            Assert.False(NewsDue(10, 16.9));
            Assert.True(NewsDue(10, 17));
        }

        [Fact]
        public void The_crier_names_the_clan_and_the_court()
        {
            string r = InfluenceCry(Standing.Rising, "Lucon", "dey Lucon", "the Northern Empire", false);
            Assert.Contains("Lucon of dey Lucon", r);
            Assert.Contains("the court of the Northern Empire", r);
            Assert.Contains("fallen from favour", InfluenceCry(Standing.Disgraced, null, "dey Lucon", null, false));
            Assert.Equal("", InfluenceCry(Standing.None, "a", "b", "c", false));
            Assert.Equal("", InfluenceCry(Standing.Rising, "a", "", "c", false));
        }

        [Fact]
        public void A_council_matter_is_cried_plainly()
        {
            string c = CouncilCry("Vlandia", "Annex Ocs Hall?", "Derthert");
            Assert.Contains("council of Vlandia", c);
            Assert.Contains("put forward by Derthert", c);
            Assert.Contains(": Annex Ocs Hall.", c);
            Assert.Contains("a matter of the realm", CouncilCry("Vlandia", "  ", null));
            Assert.Equal("", CouncilCry(null, "x", "y"));
        }

        // ---------------- money ----------------

        [Fact]
        public void Money_mods_are_known_by_module_id()
        {
            Assert.True(IsMoneyMod("BannerLord.Banks"));
            Assert.True(IsMoneyMod("simplebank"));
            Assert.True(IsMoneyMod("AgricultureEstate"));
            Assert.False(IsMoneyMod("Fourberie"));
            Assert.False(IsMoneyMod(null));
            Assert.True(AnyMoneyMod(new[] { "Native", "SandBox", "SimpleBank" }));
            Assert.False(AnyMoneyMod(new[] { "Native", "SandBox" }));
            Assert.False(AnyMoneyMod(null));
        }

        [Fact]
        public void The_money_changer_kind_is_a_mod_kind()
        {
            Assert.StartsWith("mod_", MoneyChangerKind);
            Assert.True(CalradiaWorldEngine.Gameplay.Menus.ModMenuTalkRules.IsModKind(MoneyChangerKind));
        }

        [Fact]
        public void The_richest_merchant_keeps_the_coin()
        {
            var n = new List<Notable>
            {
                new Notable { Id = "gang", GangLeader = true, Gold = 90000 },
                new Notable { Id = "m_b", Merchant = true, Gold = 5000 },
                new Notable { Id = "artisan", Gold = 8000 },
                new Notable { Id = "m_a", Merchant = true, Gold = 5000 },
            };
            Assert.Equal(3, PickMoneyChanger(n));   // tie on gold: the first id
            n[1] = new Notable { Id = "m_b", Merchant = true, Gold = 7000 };
            Assert.Equal(1, PickMoneyChanger(n));   // a mod pays m_b: the office moves
        }

        [Fact]
        public void With_no_merchant_the_richest_honest_notable()
        {
            var n = new List<Notable>
            {
                new Notable { Id = "gang", GangLeader = true, Gold = 90000 },
                new Notable { Id = "artisan", Gold = 8000 },
                new Notable { Id = "headman", Gold = 9000 },
            };
            Assert.Equal(2, PickMoneyChanger(n));
            Assert.Equal(-1, PickMoneyChanger(new List<Notable> { new Notable { Id = "gang", GangLeader = true } }));
            Assert.Equal(-1, PickMoneyChanger(null));
        }

        [Fact]
        public void The_lines_point_and_greet()
        {
            Assert.Contains("her", WhereLine("Ira", true));
            Assert.Contains("Ira", WhereLine("Ira", true));
            Assert.Contains("stranger", WhereLine(null, false));
            Assert.Contains("strongbox", GreetLine(60000));
            Assert.Contains("Coin kept", GreetLine(6000));
            Assert.Contains("few denars", GreetLine(10));
        }
    }
}
