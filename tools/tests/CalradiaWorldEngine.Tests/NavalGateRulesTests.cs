using System;
using System.IO;
using CalradiaWorldEngine.Gameplay.Naval;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The War Sails world gate (Gameplay/Naval/NavalGateRules.cs, compiled here unchanged; NavalWorld.Resolve calls it).
    /// The user, 2026-11-15: "Ships on". Before that the gate was an empty naval_world.txt in the module folder, and the
    /// tests opened it themselves, so players ran a path no test did. Now naval_world (the shipping profile, 1) opens it;
    /// naval_world=0 is the players' off line, under which the test routes work as before.
    /// </summary>
    [Collection("BattleSettings")]
    public class NavalGateRulesTests
    {
        private const string World = "cwe_naval_hyw", Copy = "CalradiaWorldEngineMiniHy";

        private static bool Open(bool loaded, string scene, bool profile, bool autoTest, string[] args, string module, bool file, out string how) =>
            NavalGateRules.Decide(loaded, () => scene, profile, autoTest, () => args, module, () => file, out how);

        private static bool Open(bool profile, params string[] args) => Open(true, World, profile, args.Length > 0, args, Copy, false, out _);

        // ---- the profile

        [Fact]
        public void The_profile_opens_it_in_a_War_Sails_world()
        {
            Assert.True(Open(true, World, true, false, null, NavalGateRules.LiveModule, false, out string how));
            Assert.Equal("the profile (naval_world=1)", how);
        }

        [Fact]
        public void The_profile_opens_it_in_the_live_module_with_no_test_and_no_file()
        {
            Assert.True(Open(true, "cwe_naval_hw2", true, false, null, NavalGateRules.LiveModule, false, out _));
        }

        [Fact]
        public void Nothing_opens_it_without_War_Sails_loaded()
        {
            Assert.False(Open(false, World, true, true, new[] { "navalspike" }, Copy, true, out string how));
            Assert.Equal("War Sails not loaded", how);
        }

        [Theory]
        [InlineData("cwe_full")]
        [InlineData("cwe_mini")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("CWE_NAVAL_HYW")]   // the scene names are lower case; the prefix test is exact
        public void Nothing_opens_it_outside_a_War_Sails_world(string scene)
        {
            Assert.False(Open(true, scene, true, true, new[] { "navalspike" }, Copy, true, out string how));
            Assert.Equal("not a War Sails world", how);
        }

        [Fact]
        public void The_scene_is_not_asked_when_War_Sails_is_not_loaded()
        {
            bool asked = false;
            NavalGateRules.Decide(false, () => { asked = true; return World; }, true, false, null, Copy, null, out _);
            Assert.False(asked);
        }

        // ---- the players' off line, naval_world=0

        [Fact]
        public void The_off_line_shuts_it_for_a_player()
        {
            Assert.False(Open(true, World, false, false, null, NavalGateRules.LiveModule, false, out string how));
            Assert.Equal("shut (naval_world=0)", how);
        }

        [Fact]
        public void With_the_off_line_a_test_with_no_naval_word_stays_shut()
        {
            Assert.False(Open(false, "livingnew", "town_V1", "1", "play:harmony,ports", "realpace"));
        }

        [Theory]
        [InlineData("navalspike")]
        [InlineData("navalspawn")]
        [InlineData("play:navalbattle")]
        [InlineData("play:harmony,embark")]
        [InlineData("play:portage")]
        [InlineData("play:riverships")]
        [InlineData("play:rivership")]
        public void With_the_off_line_the_older_naval_words_open_it_as_before(string word)
        {
            Assert.True(Open(true, World, false, true, new[] { "livingnew", word }, Copy, false, out string how));
            Assert.Equal("a naval test word", how);
        }

        [Theory]
        [InlineData("play:sail_embark")]
        [InlineData("play:sail_shut")]
        [InlineData("play:setsail")]
        [InlineData("play:harmony,ferry")]
        [InlineData("play:blockade")]
        [InlineData("play:navalplay")]
        public void With_the_off_line_the_file_words_need_the_test_file_in_a_module_copy(string word)
        {
            Assert.True(Open(true, World, false, true, new[] { word }, Copy, true, out string how));
            Assert.Equal(NavalGateRules.TestGateFile + " in " + Copy, how);
            Assert.False(Open(true, World, false, true, new[] { word }, Copy, false, out how));
            Assert.Equal("shut: no " + NavalGateRules.TestGateFile + " in this module copy", how);
        }

        [Theory]
        [InlineData("CalradiaWorldEngine")]
        [InlineData("calradiaworldengine")]
        public void The_file_words_never_open_it_in_the_live_module(string module)
        {
            Assert.False(Open(true, World, false, true, new[] { "play:sail_embark" }, module, true, out string how));
            Assert.Equal("shut: the sail_* words do not open it in the live module", how);
        }

        [Fact]
        public void A_sail_word_does_not_pass_the_older_embark_rule()
        {
            // "play:sail_embark" contains "embark": it must go through the file, not open the gate by the word alone.
            Assert.False(Open(true, World, false, true, new[] { "play:sail_embark" }, Copy, false, out _));
        }

        [Fact]
        public void The_test_file_is_not_asked_for_the_older_words()
        {
            bool asked = false;
            Assert.True(NavalGateRules.Decide(true, () => World, false, true, () => new[] { "play:portage" }, Copy, () => { asked = true; return false; }, out _));
            Assert.False(asked);
        }

        // ---- the switch and the source

        [Fact]
        public void The_shipped_profile_and_the_code_both_turn_ships_on()
        {
            string shipped = null;
            foreach (string raw in BattleSettings.ProfileText().Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("naval_world=")) shipped = line.Substring("naval_world=".Length).Trim();
            }
            Assert.Equal("1", shipped);
            try
            {
                BattleSettings.Override("naval_world", null);
                Assert.True(BattleSettings.NavalWorldOn);    // the code's own default agrees with the profile
                BattleSettings.Override("naval_world", "0");
                Assert.False(BattleSettings.NavalWorldOn);   // the players' off line
            }
            finally { BattleSettings.Override("naval_world", shipped); }
        }

        /// <summary>The old file gate must not come back beside the key: a player's off line has to mean off.</summary>
        [Fact]
        public void The_gate_reads_no_naval_world_txt()
        {
            string src = null;
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null && src == null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, "CalradiaWorldEngine", "src", "Gameplay", "Naval");
                if (File.Exists(Path.Combine(p, "NavalWorld.cs"))) src = p;
            }
            Assert.NotNull(src);
            foreach (string f in new[] { "NavalWorld.cs", "NavalGateRules.cs" })
            {
                string text = File.ReadAllText(Path.Combine(src, f));
                Assert.DoesNotContain("\"naval_world.txt\"", text);
            }
            Assert.Contains("NavalGateRules.Decide(", File.ReadAllText(Path.Combine(src, "NavalWorld.cs")));
        }
    }
}
