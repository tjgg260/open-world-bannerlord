using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>mod_places (MOD_COMPAT_PLAN workstream 4; Logic/ModPlaceRules): which quests are a mod's, where a mod quest's news
    /// belongs, what is said, how often, and the minimap's markers.</summary>
    public class ModPlaceRulesTests
    {
        [Fact]
        public void The_switches_are_on_in_the_profile()
        {
            Assert.True(BattleSettings.ModPlaces);
            Assert.True(BattleSettings.ModQuestScenes);
            Assert.True(BattleSettings.DiplomacyNews);
        }

        // ---------------- whose is it ----------------

        [Theory]
        [InlineData("TaleWorlds.CampaignSystem", false)]
        [InlineData("SandBox", false)]
        [InlineData("StoryMode", false)]
        [InlineData("NavalDLC", false)]
        [InlineData("CalradiaWorldEngine", false)]
        [InlineData("CalradiaWorldEngine.AII", false)]
        [InlineData("Helpers", false)]
        [InlineData("WeeklyQuests", true)]
        [InlineData("Dramalord", true)]
        [InlineData("Fourberie", true)]
        [InlineData("Bannerlord.Diplomacy.1.5.7", true)]
        [InlineData("AIInfluence", true)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void A_mods_assembly_is_neither_the_games_nor_ours(string assembly, bool mod) =>
            Assert.Equal(mod, ModPlaceRules.IsModAssembly(assembly));

        [Theory]
        [InlineData("WeeklyQuests", "WeeklyQuests")]
        [InlineData("Bannerlord.Diplomacy.1.5.7", "Diplomacy")]
        [InlineData("CompleteQuestsToGainSkills.v1.5.7", "CompleteQuestsToGainSkills")]   // (a "v1.5.7" tail is a version)
        [InlineData("Bannerlord.Diplomacy", "Diplomacy")]
        [InlineData("BellumCivile", "BellumCivile")]
        [InlineData(null, "a mod")]
        public void The_mod_as_a_person_names_it(string assembly, string name) => Assert.Equal(name, ModPlaceRules.ModName(assembly));

        // ---------------- which place holds the news ----------------

        private static ModPlaceRules.Named S(string id, string name = null) => new ModPlaceRules.Named(ModPlaceRules.Kind.Settlement, id, name ?? id, 10, 20, id, name ?? id);
        private static ModPlaceRules.Named H(string id, string at, bool giver = false) => new ModPlaceRules.Named(ModPlaceRules.Kind.Hero, id, id, 1, 2, at, at, giver);
        private static ModPlaceRules.Named P(string id, string at = null) => new ModPlaceRules.Named(ModPlaceRules.Kind.Party, id, id, 3, 4, at, at);

        [Fact]
        public void The_givers_settlement_comes_first()
        {
            var named = new List<ModPlaceRules.Named> { S("village_A"), H("notable_1", "village_B", giver: true), P("looters", "village_C") };
            Assert.Equal(1, ModPlaceRules.NewsPlace(named));
        }

        [Fact]
        public void A_giver_on_the_road_gives_way_to_the_first_settlement_named()
        {
            var named = new List<ModPlaceRules.Named> { H("lord_1", null, giver: true), S("village_A"), S("village_B") };
            Assert.Equal(1, ModPlaceRules.NewsPlace(named));
        }

        [Fact]
        public void Then_a_hero_in_a_settlement_then_a_party_in_one()
        {
            Assert.Equal(1, ModPlaceRules.NewsPlace(new List<ModPlaceRules.Named> { P("band", null), H("h", "village_A") }));
            Assert.Equal(1, ModPlaceRules.NewsPlace(new List<ModPlaceRules.Named> { H("h", null), P("band", "village_B") }));
        }

        [Fact]
        public void A_quest_that_names_no_place_has_none()
        {
            Assert.Equal(-1, ModPlaceRules.NewsPlace(null));
            Assert.Equal(-1, ModPlaceRules.NewsPlace(new List<ModPlaceRules.Named>()));
            Assert.Equal(-1, ModPlaceRules.NewsPlace(new List<ModPlaceRules.Named> { H("h", null), P("band", null) }));
        }

        [Fact]
        public void A_place_is_listed_once_and_a_giver_stays_one()
        {
            var list = new List<ModPlaceRules.Named>();
            ModPlaceRules.AddOnce(list, H("h1", "village_A"));
            ModPlaceRules.AddOnce(list, H("h1", "village_A", giver: true));
            ModPlaceRules.AddOnce(list, S("village_A"));
            ModPlaceRules.AddOnce(list, S("village_A"));
            ModPlaceRules.AddOnce(list, new ModPlaceRules.Named(ModPlaceRules.Kind.Hero, "", "x", 0, 0, null, null));
            Assert.Equal(2, list.Count);
            Assert.True(list[0].IsGiver);
        }

        // ---------------- what is said ----------------

        [Fact]
        public void The_start_of_a_quest_as_news()
        {
            Assert.Equal("Arwen of Calioc asks for help: Clear the hideout.", ModPlaceRules.QuestNews("Clear the hideout.", "Arwen", "Calioc"));
            Assert.Equal("Arwen asks for help: Clear the hideout.", ModPlaceRules.QuestNews("Clear the hideout", "Arwen", null));
            Assert.Equal("Word in Calioc: Clear the hideout.", ModPlaceRules.QuestNews("Clear the hideout", null, "Calioc"));
            Assert.Equal("Clear the hideout.", ModPlaceRules.QuestNews("Clear the hideout", null, null));
        }

        [Fact]
        public void An_unrendered_title_is_no_news()
        {
            Assert.Equal("", ModPlaceRules.QuestNews("{=abc}Clear {HIDEOUT}", "Arwen", "Calioc"));
            Assert.Equal("", ModPlaceRules.QuestNews("  ", "Arwen", "Calioc"));
            Assert.Equal("", ModPlaceRules.QuestNews(null, "Arwen", "Calioc"));
        }

        [Fact]
        public void The_news_is_one_capped_sentence()
        {
            string s = ModPlaceRules.QuestNews(new string('w', 20) + " " + new string('x', 400), "Arwen", "Calioc");
            Assert.True(s.Length <= ModPlaceRules.NewsCap, $"{s.Length}");
            Assert.EndsWith(".", s);
            Assert.DoesNotContain("\n", ModPlaceRules.QuestNews("a\nb", "Arwen", "Calioc"));
        }

        [Fact]
        public void The_end_of_a_quest_as_news()
        {
            Assert.Equal("Arwen of Calioc has what was asked: Clear the hideout.", ModPlaceRules.QuestDoneNews("Clear the hideout", "Arwen", "Calioc", true));
            Assert.Equal("Arwen of Calioc has given up on: Clear the hideout.", ModPlaceRules.QuestDoneNews("Clear the hideout", "Arwen", "Calioc", false));
            Assert.Equal("In Calioc, what was asked is done: Clear the hideout.", ModPlaceRules.QuestDoneNews("Clear the hideout", null, "Calioc", true));
            Assert.Equal("In Calioc, they have given up on: Clear the hideout.", ModPlaceRules.QuestDoneNews("Clear the hideout", null, "Calioc", false));
            Assert.Equal("", ModPlaceRules.QuestDoneNews("Clear the hideout", null, null, true));
            Assert.Equal("", ModPlaceRules.QuestDoneNews("{X}", "Arwen", "Calioc", true));
        }

        // ---------------- Diplomacy's factions (its treaties are living-letters': crier_treaties) ----------------

        [Fact]
        public void A_faction_is_told_with_its_demand()
        {
            Assert.Equal("Clan Ismund has raised a faction against the rule of Vlandia: they want the throne.", ModPlaceRules.FactionNews("Clan Ismund", "Vlandia", "they want the throne"));
            Assert.Equal("Clan Ismund has raised a faction against the rule of Vlandia.", ModPlaceRules.FactionNews("Clan Ismund", "Vlandia", null));
            Assert.Equal("", ModPlaceRules.FactionNews(null, "Vlandia", "x"));
        }

        // ---------------- how often ----------------

        [Fact]
        public void A_quest_is_told_once_and_the_day_is_capped()
        {
            var t = new ModPlaceRules.Told();
            Assert.True(t.TryTake("q1", 10.2));
            Assert.False(t.TryTake("q1", 10.4));   // never twice
            for (int i = 2; i <= ModPlaceRules.NewsPerDay; i++) Assert.True(t.TryTake("q" + i, 10.5));
            Assert.False(t.TryTake("one_too_many", 10.9));
            Assert.True(t.TryTake("one_too_many", 11.1));   // the next day
            Assert.False(t.TryTake(null, 12.0));
            Assert.False(t.TryTake("", 12.0));
        }

        [Fact]
        public void A_forgotten_quest_can_be_told_again()
        {
            var t = new ModPlaceRules.Told();
            Assert.True(t.TryTake("q1", 1.0));
            Assert.True(t.Has("q1"));
            t.Forget("q1");
            Assert.False(t.Has("q1"));
            Assert.True(t.TryTake("q1", 1.5));
            t.Clear();
            Assert.Equal(0, t.Count);
        }

        // ---------------- the minimap's marker ----------------

        [Fact]
        public void One_marker_a_place_with_the_title_as_its_label()
        {
            var named = new List<ModPlaceRules.Named> { H("notable_1", "village_B", giver: true), S("village_A", "Calioc"), P("looters") };
            List<ModPlaceRules.Marker> m = ModPlaceRules.Markers("q1", "Clear the hideout.", "WeeklyQuests", named);
            Assert.Equal(3, m.Count);
            Assert.All(m, x => { Assert.Equal("q1", x.HappeningId); Assert.Equal("Clear the hideout", x.Label); Assert.Equal("WeeklyQuests", x.Source); });
            Assert.Equal(new[] { ModPlaceRules.Kind.Hero, ModPlaceRules.Kind.Settlement, ModPlaceRules.Kind.Party }, m.Select(x => x.Kind).ToArray());
            Assert.True(m[0].IsGiver);
            Assert.Empty(ModPlaceRules.Markers("q", "t", "s", null));
        }
    }
}
