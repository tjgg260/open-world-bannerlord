using CalradiaWorldEngine.Gameplay.Compat.Diplomacy;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Compat workstream 8, Diplomacy in the world (compat_diplomacy; tools/design/COMPAT_DIPLOMACY.md): the pure rules.</summary>
    public class DiplomacyRulesTests
    {
        private static DiplomacyRules.Parley D(bool captive = false, bool leads = true, bool siege = false, bool army = false, bool battle = false, int rel = 0) =>
            DiplomacyRules.Decide(captive, leads, siege, army, battle, rel);

        [Fact]
        public void A_free_lord_leading_his_party_rides_to_parley() => Assert.Equal(DiplomacyRules.Parley.Rides, D());

        [Fact]
        public void A_sworn_enemy_will_not_ride_but_a_cool_one_will()
        {
            Assert.Equal(DiplomacyRules.Parley.Refuses, D(rel: -31));
            Assert.Equal(DiplomacyRules.Parley.Rides, D(rel: -30));
        }

        [Fact]
        public void Busy_lords_stay_where_they_are_and_captivity_comes_first()
        {
            Assert.Equal(DiplomacyRules.Parley.Captive, D(captive: true, siege: true));
            Assert.Equal(DiplomacyRules.Parley.NoParty, D(leads: false));
            Assert.Equal(DiplomacyRules.Parley.BusyInBattle, D(battle: true, siege: true));
            Assert.Equal(DiplomacyRules.Parley.BusyInSiege, D(siege: true, army: true));
            Assert.Equal(DiplomacyRules.Parley.BusyInArmy, D(army: true));
        }

        [Fact]
        public void The_report_says_where_to_find_him()
        {
            Assert.Equal("Garios lies before Ortysia and cannot leave the lines. He will hear you there.",
                         DiplomacyRules.Report(DiplomacyRules.Parley.BusyInSiege, "Garios", "he", "Ortysia", null));
            Assert.Equal("Ira will receive you at Sargot.", DiplomacyRules.Report(DiplomacyRules.Parley.NoParty, "Ira", "she", "Sargot", null));
            Assert.Equal("Ira will receive you.", DiplomacyRules.Report(DiplomacyRules.Parley.NoParty, "Ira", "she", null, null));
            Assert.Contains("rides with Derthert's host", DiplomacyRules.Report(DiplomacyRules.Parley.BusyInArmy, "Garios", "he", null, "Derthert's host"));
            Assert.Contains("Seek her out", DiplomacyRules.Report(DiplomacyRules.Parley.BusyInBattle, "Ira", "she", null, null));
            Assert.Contains("under the white banner", DiplomacyRules.Report(DiplomacyRules.Parley.Rides, "Garios", "he", null, null));
        }

        [Fact]
        public void The_parley_hold_is_the_ride_and_a_half_plus_spare_capped()
        {
            Assert.Equal(12.0, DiplomacyRules.HoldHours(0f, 5f));
            Assert.Equal(27.0, DiplomacyRules.HoldHours(50f, 5f));                        // 10 h ride * 1.5 + 12
            Assert.Equal(DiplomacyRules.ParleyMaxHours, DiplomacyRules.HoldHours(1000f, 5f));
            Assert.Equal(DiplomacyRules.ParleyMaxHours, DiplomacyRules.HoldHours(10f, 0f)); // no pace: the cap, never a division by zero
        }

        [Theory]
        [InlineData(DiplomacyRules.Treaty.AllianceMade, "has made alliance with Battania")]
        [InlineData(DiplomacyRules.Treaty.AllianceEnded, "the alliance with Battania is at an end")]
        [InlineData(DiplomacyRules.Treaty.TradePact, "trade pact with Battania")]
        [InlineData(DiplomacyRules.Treaty.NonAggression, "and Battania have sworn not to make war")]
        public void Each_treaty_has_its_cry(DiplomacyRules.Treaty t, string part) =>
            Assert.Contains(part, DiplomacyRules.Cry(t, "Derthert, King of Vlandia,", "Battania", null));

        [Fact]
        public void A_call_to_arms_names_the_enemy_or_says_their_enemy()
        {
            Assert.EndsWith("rides against Sturgia!", DiplomacyRules.Cry(DiplomacyRules.Treaty.CallToArms, "Derthert", "Battania", "Sturgia"));
            Assert.EndsWith("rides against their enemy!", DiplomacyRules.Cry(DiplomacyRules.Treaty.CallToArms, "Derthert", "Battania", null));
        }
    }
}
