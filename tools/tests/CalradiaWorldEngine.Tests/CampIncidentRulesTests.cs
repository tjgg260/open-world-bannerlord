using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Camp;
using Xunit;
using E = CalradiaWorldEngine.Gameplay.Camp.CampEveningRules.Event;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>camp_incidents (R-151): R-151's share of native's incidents, by id, and the hold until the evening.</summary>
    public class CampIncidentRulesTests
    {
        /// <summary>The 30 ids of R147_INCIDENTS_TABLE.md, "The split" (things-todo-wild, 2026-12-02).</summary>
        private static readonly string[] Table =
        {
            "spoiled_food_supplies", "veterans_demand_privileges", "an_affair_of_honor", "troops_fight_over_insult", "arrow_proofing",
            "purebred_horse", "camp_fever", "lice_and_fleas", "saint_of_the_woods", "servants_of_mercy", "right_of_pillage",
            "donative_demand", "vedmaks_treasure", "wedding_celebration", "kannic_splendors", "honor_the_slain_foe", "coin_clipping",
            "vintage_of_victory", "no_time_to_mourn", "no_mood_for_mercy", "misplaced_vengeance", "sleeping_sentry",
            "ennoble_a_fighter", "gnostic_boys", "mad_dog", "ill_conceived_plans", "souvenirs", "failed_inspection", "job_offer",
            "just_rewards",
        };

        [Fact]
        public void TheThirtyIdsOfTheTableExactly()
        {
            var ours = new HashSet<string>(CampIncidentRules.Ids);
            Assert.Equal(30, CampIncidentRules.Count);
            Assert.Equal(30, ours.Count);
            Assert.True(ours.SetEquals(Table.Select(t => "incident_" + t)));
            foreach (string t in Table) Assert.True(CampIncidentRules.Ours("incident_" + t), t);
        }

        [Fact]
        public void OtherLanesRowsAreNotOurs()
        {
            // rows a by-type registration would have caught (R-147's), and R-146's siege rows
            foreach (string id in new[] { "incident_swaggering_shield_brothers", "incident_love_marriage", "incident_bloody_flux", "spoiled_food_supplies", "", null })
                Assert.False(CampIncidentRules.Ours(id), id ?? "null");
        }

        [Fact]
        public void EveryRowHasAnOpeningLineAndACast()
        {
            foreach (string id in CampIncidentRules.Ids)
            {
                Assert.True(CampIncidentRules.For(id, out CampIncidentRules.Row r), id);
                Assert.Equal(id, r.Id);
                Assert.False(string.IsNullOrWhiteSpace(r.Opening), id);
                Assert.True(r.Opening.Length <= 220, id);                       // one or two spoken lines
                Assert.DoesNotContain("{", r.Opening);                         // plain text: a brace would be read as a text variable
                Assert.InRange(CampIncidentRules.Actors(r.Cast), CampIncidentRules.MinActors(r.Cast), 3);
            }
            Assert.False(CampIncidentRules.For("incident_love_marriage", out _));
        }

        [Fact]
        public void PostBattleRowsAreMarkedForTheField()
        {
            foreach (string t in new[] { "saint_of_the_woods", "servants_of_mercy", "honor_the_slain_foe", "coin_clipping", "vintage_of_victory",
                "no_time_to_mourn", "no_mood_for_mercy", "misplaced_vengeance", "ennoble_a_fighter", "souvenirs", "just_rewards" })
            {
                Assert.True(CampIncidentRules.For("incident_" + t, out var r));
                Assert.True(r.Field, t);
            }
            Assert.True(CampIncidentRules.For("incident_camp_fever", out var fever));
            Assert.False(fever.Field);
            Assert.Equal(CampIncidentRules.Cast.Sick, fever.Cast);
        }

        [Fact]
        public void HoldKeepsOneNewestWins()
        {
            var h = new CampHold<string>();
            Assert.Null(h.Offer("a", 10.0));
            Assert.Equal("a", h.Item);
            Assert.Equal("a", h.Offer("b", 10.5));   // the displaced one comes back, to be resolved unseen
            Assert.Equal("b", h.Item);
            Assert.Equal(10.5, h.Since);
            Assert.Null(h.Offer("b", 11.0));         // the same one again displaces nothing
        }

        [Fact]
        public void HoldRunsOutAfterTwoDays()
        {
            var h = new CampHold<string>();
            h.Offer("a", 3.0);
            Assert.Null(h.Expired(3.0 + CampIncidentRules.HoldDays - 0.01));
            Assert.Equal("a", h.Expired(3.0 + CampIncidentRules.HoldDays));
            Assert.Null(h.Item);
            Assert.Null(h.Expired(100.0));
        }

        [Fact]
        public void TakeEmptiesTheHold()
        {
            var h = new CampHold<string>();
            Assert.Null(h.Take());
            h.Offer("a", 1.0);
            Assert.Equal("a", h.Take());
            Assert.Null(h.Item);
            Assert.Null(h.Expired(10.0));
        }

        [Fact]
        public void TheSceneComesBeforeGivingUp()
        {
            Assert.True(CampIncidentRules.GiveUpSeconds > CampIncidentRules.SceneSeconds);
        }

        [Fact]
        public void AnIncidentIsNeverPickedByWeight()
        {
            var n = new CampEveningRules.Night { Morale = 60f, FoodDays = 0.5f, Unpaid = true, WoundedShare = 0.5f, Men = 40, WonLately = true };
            Assert.Equal(0, CampEveningRules.Weight(E.Incident, n));
            for (int seed = 0; seed < 500; seed++) Assert.NotEqual(E.Incident, CampEveningRules.Pick(n, seed));
            Assert.Equal(0, CampEveningRules.Morale(E.Incident, 1));   // native's option carries the incident's own effects
        }
    }
}
