using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.ModSceneRules;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-163 B5 (mod_scenes_in_place): which opener goes where, who a caller is, and the triage of the 31 mods that open a scene.</summary>
    public class ModSceneRulesTests
    {
        [Theory]
        [InlineData("OpenArenaStartMission")]
        [InlineData("OpenArenaDuelMission")]
        [InlineData("OpenAlleyFightMission")]
        [InlineData("OpenIndoorMission")]
        [InlineData("OpenConversationMission")]
        [InlineData("OpenBattleMission")]
        [InlineData("OpenPrisonBreakMission")]
        [InlineData("OpenSiegeLordsHallFightMission")]
        public void A_known_opener_has_its_in_place_version(string opener)
        {
            Assert.Equal(Route.InPlace, ForOpener(opener, out string where));
            Assert.False(string.IsNullOrWhiteSpace(where));
        }

        [Theory]
        [InlineData("OpenSomethingNew")]
        [InlineData("")]
        [InlineData(null)]
        public void An_unknown_opener_is_a_gap_and_says_so(string opener)
        {
            Assert.Equal(Route.Gap, ForOpener(opener, out string where));
            Assert.Contains("guard", where);
        }

        [Fact]
        public void Opener_names_are_matched_exactly()
        {
            Assert.Equal(Route.Gap, ForOpener("openarenastartmission", out _));
        }

        [Theory]
        [InlineData("TaleWorlds.MountAndBlade", "game")]
        [InlineData("SandBox.View", "game")]
        [InlineData("NavalDLC", "game")]
        [InlineData("System.Core", "game")]
        [InlineData("0Harmony", "game")]
        [InlineData("Bannerlord.Harmony", "game")]
        [InlineData("CalradiaWorldEngine", "ours")]
        [InlineData("MolochsDuels", "mod")]
        [InlineData("EnhancedBattleTest", "mod")]
        [InlineData("RBM", "mod")]
        [InlineData("", "game")]
        public void An_assembly_belongs_to_the_game_to_us_or_to_a_mod(string assembly, string kind) => Assert.Equal(kind, CallerKind(assembly));

        [Theory]
        [InlineData(true, true, "mod", false, "LetThrough")]
        [InlineData(false, true, "mod", false, "Pass")]    // switch off: nothing to judge
        [InlineData(true, false, "mod", false, "Pass")]    // no open world: the mod's own scene is the game's business
        [InlineData(true, true, "game", false, "Pass")]
        [InlineData(true, true, "ours", false, "Pass")]
        [InlineData(true, true, "mod", true, "Pass")]      // inside a scene we opened ourselves
        public void The_verdict_on_a_mods_own_scene(bool on, bool world, string caller, bool inside, string want) =>
            Assert.Equal(want, OpenNewVerdict(on, world, caller, inside));

        [Fact]
        public void The_triage_names_31_distinct_mods()
        {
            Assert.Equal(31, Mods.Length);
            Assert.Equal(31, Mods.Select(m => m.Id.ToLowerInvariant()).Distinct().Count());
            Assert.All(Mods, m => { Assert.False(string.IsNullOrWhiteSpace(m.Mechanism)); Assert.False(string.IsNullOrWhiteSpace(m.Note)); });
        }

        [Fact]
        public void Every_mod_that_calls_an_opener_by_name_is_routed_by_that_openers_table_entry()
        {
            foreach (ModRow m in Mods.Where(x => x.Route == Route.InPlace))
            {
                Assert.Equal(Route.InPlace, ForOpener(m.Mechanism, out _));   // the mechanism is the opener's name
            }
        }

        [Fact]
        public void The_gaps_are_the_ones_the_doc_names()
        {
            string[] gaps = Mods.Where(m => m.Route == Route.Gap).Select(m => m.Id).OrderBy(x => x).ToArray();
            Assert.Equal(new[] { "BluntArenaWeapons", "EnhancedBattleTest", "MolochsDuels" }, gaps);
            Assert.Equal(3, Count(Route.Gap));
        }

        [Fact]
        public void Only_the_mods_that_open_a_state_of_their_own_use_OpenNew()
        {
            Assert.All(Mods.Where(m => m.Mechanism.Contains("OpenNew")), m => Assert.Equal(Route.Gap, m.Route));
        }

        [Fact]
        public void Find_is_case_blind_and_misses_cleanly()
        {
            Assert.Equal(Route.Gap, Find("molochsduels")?.Route);
            Assert.Null(Find("NoSuchMod"));
        }
    }
}
