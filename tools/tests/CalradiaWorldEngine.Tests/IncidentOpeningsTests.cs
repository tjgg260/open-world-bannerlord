using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>incidents_dialogue (D153; Logic/IncidentOpenings): every native land incident (the table's 101 rows) has a spoken
    /// opening in its speaker's own voice: no narration ("As you ride off..." is never spoken), no game variables (each line is
    /// recorded once), under the cap, a known voice.</summary>
    public class IncidentOpeningsTests
    {
        /// <summary>The table's 101 ids (shared notes roadmap/R147_INCIDENTS_TABLE.md; IncidentsCampaignBehaviour.InitializeIncidents, 1.5.6).</summary>
        private static readonly string[] TableIds =
        {
            "abundance_of_troublemakers", "an_affair_of_honor", "apples_from_heaven", "arrow_proofing", "at_the_breach", "back_taxes",
            "besiegers_blues", "bloody_flux", "boar_in_a_thicket", "broken_wagon", "camp_fever", "charitable_acts_recognition",
            "coin_clipping", "colicky_horses", "conflict_over_commons", "conflict_over_commons_both_yours", "cries_in_the_mist",
            "deadly_reputation", "desperate_times", "dodgy_spice", "donative_demand", "educational_advancements", "endebted_farmers",
            "ennoble_a_fighter", "failed_inspection", "false_money", "family_claims_bandit", "feeling_the_bite", "fertility_festival",
            "glanders_outbreak", "gnostic_boys", "gold_rush", "hammer_of_the_sun", "hand_in_the_strongbox", "haunted_dreams",
            "heat_and_dust", "honor_the_slain_foe", "horsefly_plague", "hunters_paradise", "ice_march", "ill_conceived_plans",
            "injury_accident", "intriguing_rumors", "job_offer", "jobs_for_the_lads", "just_rewards", "kannic_splendors",
            "letter_of_reference", "lice_and_fleas", "local_hero", "love_marriage", "mad_dog", "market_manipulation", "migrant_influx",
            "mining", "misplaced_vengeance", "nearly_a_gift_horse", "no_country_for_the_afflicted", "no_mood_for_mercy",
            "no_time_to_mourn", "nomads_wish_to_settle", "occupational_safety", "preemptive_work", "purebred_horse",
            "respect_for_the_slain", "riddles_on_the_road", "right_of_pillage", "rooster_theft", "saint_of_the_woods", "sandstorm_warning",
            "secession_of_the_plebs", "servants_of_mercy", "singing_for_supper", "sleeping_sentry", "soldier_in_debt",
            "solider_is_wanted_criminal", "sorrows_of_war", "souvenirs", "speculative_investment", "spoiled_food_supplies",
            "successful_harvest", "suitable_boy", "swaggering_shield_brothers", "tempting_berries", "the_deer_departed", "the_pavillon",
            "the_quiet_life", "third_party_arbitration", "through_proper_channels", "tiller_and_wanderer", "tipping_the_scales",
            "trade_proposal", "troops_fight_over_insult", "turn_pike", "vedmaks_treasure", "veteran_mentor", "veterans_demand_privileges",
            "vintage_of_victory", "wages_of_war_and_diseases", "water_supplies", "wedding_celebration",
        };

        [Fact]
        public void Every_table_row_has_an_opening()
        {
            Assert.Equal(101, TableIds.Length);
            var missing = TableIds.Where(id => !IncidentOpenings.TryGet(id, out _)).ToList();
            Assert.True(missing.Count == 0, "no opening: " + string.Join(", ", missing));
            Assert.Equal(TableIds.Length, IncidentOpenings.All.Length);
        }

        [Fact]
        public void One_opening_per_id()
        {
            var dup = IncidentOpenings.All.GroupBy(o => o.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.True(dup.Count == 0, "twice: " + string.Join(", ", dup));
        }

        [Fact]
        public void Natives_id_with_its_prefix_finds_it()
        {
            Assert.True(IncidentOpenings.TryGet("incident_broken_wagon", out IncidentOpenings.Opening o));
            Assert.Equal("broken_wagon", o.Id);
            Assert.False(IncidentOpenings.TryGet("incident_not_a_row", out _));
            Assert.False(IncidentOpenings.TryGet(null, out _));
        }

        private static readonly string[] Narration = { "As you ", "as you ride", "You ride", "you notice", "You notice", "You see ", "you see ", "You wake" };

        [Fact]
        public void No_line_is_narration()
        {
            var bad = IncidentOpenings.All.Where(o => Narration.Any(n => o.Line.Contains(n))).Select(o => o.Id + ": " + o.Line).ToList();
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        [Fact]
        public void No_line_carries_a_game_variable_and_each_is_short()
        {
            foreach (IncidentOpenings.Opening o in IncidentOpenings.All)
            {
                Assert.False(o.Line.Contains("{") || o.Line.Contains("}"), o.Id);
                Assert.True(o.Line.Length > 20 && o.Line.Length <= IncidentOpenings.LineCap, $"{o.Id}: {o.Line.Length}");
                Assert.Equal(o.Line.Trim(), o.Line);
                Assert.True(o.Line.EndsWith(".") || o.Line.EndsWith("?") || o.Line.EndsWith("!"), o.Id);
            }
        }

        [Fact]
        public void Every_voice_is_one_to_record()
        {
            foreach (IncidentOpenings.Opening o in IncidentOpenings.All)
                Assert.True(Array.IndexOf(IncidentOpenings.Voices, o.Voice) >= 0, $"{o.Id}: {o.Voice}");
        }

        [Fact]
        public void Your_own_men_speak_as_soldiers_and_locals_as_locals()
        {
            // (VOICE_VARIETY.md, lines fit the speaker: a soldier doesn't hawk; a villager doesn't call you captain)
            string[] mine = { "soldier", "sergeant", "veteran", "knight", "surgeon", "steward" };
            foreach (IncidentOpenings.Opening o in IncidentOpenings.All)
            {
                if (o.Speaker == IncidentOpenings.Who.OwnMan) Assert.True(Array.IndexOf(mine, o.Voice) >= 0, $"{o.Id}: one of your men speaks as {o.Voice}");
                else Assert.False(o.Line.StartsWith("Captain"), $"{o.Id}: a local calls you captain");
            }
        }

        [Fact]
        public void A_womans_voice_brings_a_woman()
        {
            Assert.True(IncidentOpenings.Female("villager_woman"));
            Assert.True(IncidentOpenings.Female("sister"));
            Assert.False(IncidentOpenings.Female("soldier"));
        }

        [Fact]
        public void Every_my_lord_row_has_its_lady_row()
        {
            int n = 0;
            foreach (IncidentOpenings.Opening o in IncidentOpenings.All)
            {
                string lady = IncidentOpenings.LineFor(o, true);
                Assert.DoesNotContain("my lord", lady, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(o.Line, IncidentOpenings.LineFor(o, false));
                if (IncidentOpenings.HasLady(o)) { n++; Assert.NotEqual(o.Line, lady); }
            }
            Assert.Equal(18, n);   // (the voice list's _lady rows: ambient-talk records each)
        }

        [Fact]
        public void A_woman_is_my_lady()
        {
            Assert.Equal("My lady, the barns are full. Thank you, my lady.", IncidentTalkRules.ForPlayer("My lord, the barns are full. Thank you, my lord.", true));
            Assert.Equal("My lord, the barns are full.", IncidentTalkRules.ForPlayer("My lord, the barns are full.", false));
            Assert.Equal("", IncidentTalkRules.ForPlayer(null, true));
        }

        [Fact]
        public void Another_mods_incident_gets_a_topic_never_narration()
        {
            Assert.Equal("A word, friend! It's about this: rooster theft.", IncidentTalkRules.Topic("A word, friend!", "Rooster theft"));
            Assert.Equal("A word, friend!", IncidentTalkRules.Topic("A word, friend!", null));
            Assert.Equal("A word, if you will.", IncidentTalkRules.Topic(null, ""));
        }
    }
}
