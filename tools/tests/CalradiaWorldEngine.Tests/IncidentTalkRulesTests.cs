using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>incidents_dialogue (D153; Logic/IncidentTalkRules): who speaks a native incident, the hail, where they come from,
    /// the hint under each choice and the last line.</summary>
    public class IncidentTalkRulesTests
    {
        [Fact]
        public void The_switch_is_off_in_the_profile() => Assert.False(BattleSettings.IncidentsDialogue);

        [Theory]
        [InlineData("PartyCampLife", IncidentTalkRules.Speaker.OwnMan)]
        [InlineData("FoodConsumption", IncidentTalkRules.Speaker.OwnMan)]
        [InlineData("Illness", IncidentTalkRules.Speaker.OwnMan)]
        [InlineData("HardTravel", IncidentTalkRules.Speaker.OwnMan)]
        [InlineData("PostBattle", IncidentTalkRules.Speaker.OwnMan)]
        [InlineData("Siege", IncidentTalkRules.Speaker.OwnMan)]
        [InlineData("TroopSettlementRelation", IncidentTalkRules.Speaker.Local)]
        [InlineData("PlightOfCivilians", IncidentTalkRules.Speaker.Local)]
        [InlineData("Workshop", IncidentTalkRules.Speaker.Local)]
        [InlineData("HuntingForaging", IncidentTalkRules.Speaker.Local)]
        [InlineData(null, IncidentTalkRules.Speaker.Local)]
        public void Who_brings_it_by_type(string type, IncidentTalkRules.Speaker who) =>
            Assert.Equal(who, IncidentTalkRules.SpeakerOf(type, null));

        [Fact]
        public void A_siege_or_battle_trigger_is_one_of_your_men()
        {
            Assert.Equal(IncidentTalkRules.Speaker.OwnMan, IncidentTalkRules.SpeakerOf("Profit", t => t == "DuringSiege"));
            Assert.Equal(IncidentTalkRules.Speaker.OwnMan, IncidentTalkRules.SpeakerOf("Profit", t => t == "LeavingBattle"));
            Assert.Equal(IncidentTalkRules.Speaker.Local, IncidentTalkRules.SpeakerOf("Profit", t => t == "LeavingVillage"));
        }

        [Fact]
        public void Your_men_say_captain_or_my_lady_locals_say_friend()
        {
            for (int seed = -5; seed < 9; seed++)
            {
                string m = IncidentTalkRules.Hail(IncidentTalkRules.Speaker.OwnMan, false, seed);
                string f = IncidentTalkRules.Hail(IncidentTalkRules.Speaker.OwnMan, true, seed);
                string l = IncidentTalkRules.Hail(IncidentTalkRules.Speaker.Local, true, seed);
                Assert.True(m.Contains("Captain") || m.Contains("captain"), m);
                Assert.True(f.Contains("My lady") || f.Contains("my lady"), f);
                Assert.DoesNotContain("{", m + f + l);
                Assert.DoesNotContain("aptain", l);
            }
        }

        [Fact]
        public void The_same_incident_the_same_hail()
        {
            Assert.Equal(IncidentTalkRules.Hail(IncidentTalkRules.Speaker.Local, false, 42), IncidentTalkRules.Hail(IncidentTalkRules.Speaker.Local, false, 42));
        }

        [Fact]
        public void The_opening_is_the_hail_then_natives_text()
        {
            Assert.Equal("A word, friend! As you ride off, a villager runs after you.", IncidentTalkRules.Opening("A word, friend!", " As you ride off, a villager runs after you. "));
            Assert.Equal("A word, friend!", IncidentTalkRules.Opening("A word, friend!", null));
            Assert.Equal("Text.", IncidentTalkRules.Opening(null, "Text."));
        }

        [Fact]
        public void The_hint_lists_the_effects_with_their_chance()
        {
            var parts = new List<IncidentTalkRules.HintPart>
            {
                new IncidentTalkRules.HintPart("-50 gold", 1f),
                new IncidentTalkRules.HintPart("+5 morale", 0.4f),
                new IncidentTalkRules.HintPart(" ", 1f),
            };
            Assert.Equal("-50 gold; +5 morale (40%)", IncidentTalkRules.HintText(parts));
            Assert.Equal("", IncidentTalkRules.HintText(null));
        }

        [Fact]
        public void The_hint_is_capped_whole_parts_only()
        {
            var parts = new List<IncidentTalkRules.HintPart>();
            for (int i = 0; i < 20; i++) parts.Add(new IncidentTalkRules.HintPart(new string('x', 40), 1f));
            string h = IncidentTalkRules.HintText(parts);
            Assert.True(h.Length <= IncidentTalkRules.HintCap, $"{h.Length}");
            Assert.EndsWith(new string('x', 40), h);
        }

        [Fact]
        public void The_last_line_is_what_native_says_happened()
        {
            Assert.Equal("You lost 50 gold. Morale rose.", IncidentTalkRules.Afterwards(new List<string> { "You lost 50 gold", " ", "Morale rose." }, IncidentTalkRules.Speaker.Local));
            Assert.Equal("As you say.", IncidentTalkRules.Afterwards(new List<string>(), IncidentTalkRules.Speaker.OwnMan));
            Assert.Equal("So be it, then.", IncidentTalkRules.Afterwards(null, IncidentTalkRules.Speaker.Local));
        }

        [Fact]
        public void Riding_they_wait_ahead_walking_they_come_after_you()
        {
            Assert.Equal(IncidentTalkRules.Approach.Behind, IncidentTalkRules.ApproachFor(1.4f));
            Assert.Equal(IncidentTalkRules.Approach.Ahead, IncidentTalkRules.ApproachFor(7f));
        }

        [Fact]
        public void Spots_are_swept_near_to_far_inside_the_span()
        {
            Assert.Equal(IncidentTalkRules.BehindMin, IncidentTalkRules.SpawnDistance(IncidentTalkRules.Approach.Behind, 0, 16));
            Assert.Equal(IncidentTalkRules.BehindMax, IncidentTalkRules.SpawnDistance(IncidentTalkRules.Approach.Behind, 15, 16), 3);
            Assert.Equal(IncidentTalkRules.AheadMin, IncidentTalkRules.SpawnDistance(IncidentTalkRules.Approach.Ahead, 0, 16));
            Assert.Equal(IncidentTalkRules.AheadMax, IncidentTalkRules.SpawnDistance(IncidentTalkRules.Approach.Ahead, 99, 16), 3);
            Assert.Equal(IncidentTalkRules.BehindMin, IncidentTalkRules.SpawnDistance(IncidentTalkRules.Approach.Behind, 3, 1));
            // out of view needs more than 200 m only ahead; behind the player is out of view by facing (PartyPresence.Hidden decides)
            Assert.True(IncidentTalkRules.AheadMin < IncidentTalkRules.AheadMax && IncidentTalkRules.BehindMin < IncidentTalkRules.BehindMax);
        }

        [Fact]
        public void A_speaker_who_cant_reach_you_gives_up()
        {
            Assert.False(IncidentTalkRules.GiveUp(40f, 20f));
            Assert.True(IncidentTalkRules.GiveUp(IncidentTalkRules.GiveUpMetres + 1f, 20f));
            Assert.True(IncidentTalkRules.GiveUp(10f, IncidentTalkRules.GiveUpSeconds + 1f));
        }
    }
}
