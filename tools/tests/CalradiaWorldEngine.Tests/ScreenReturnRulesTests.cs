using System;
using System.IO;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>screen_return_no_preload (D120; World/ScreenReturnRules, ScreenReturnPreload): every screen closed over the world
    /// stalled ~340 ms (run 20261201_203652) in the frame that pops it; native's MissionScreen.ActivateLoadingScreen preloads the
    /// whole scene each time the mission screen comes back. The skip must never touch the load, a battle or a mission that ended.</summary>
    public class ScreenReturnRulesTests
    {
        [Theory]
        [InlineData(true, true, false, true, true)]     // on, the open world, running, rendered before: a return from a screen
        [InlineData(false, true, false, true, false)]   // off: native
        [InlineData(true, false, false, true, false)]   // a battle or any other mission: native
        [InlineData(true, true, true, true, false)]     // the world ended (leaving it): native
        [InlineData(true, true, false, false, false)]   // the first activation, under the loading screen: native
        public void Only_a_return_to_the_running_world_skips_the_preload(bool on, bool openWorld, bool ended, bool rendered, bool skip)
        {
            Assert.Equal(skip, ScreenReturnRules.SkipPreload(on, openWorld, ended, rendered));
        }

        [Fact]
        public void The_patch_asks_the_rule_and_ships_off()
        {
            string src = FindSrc();
            string patch = File.ReadAllText(Path.Combine(src, "Gameplay", "World", "ScreenReturnPreload.cs"));
            Assert.Contains("\"ActivateLoadingScreen\"", patch);
            Assert.Contains("\"_onSceneRenderingStartedCalled\"", patch);
            Assert.Matches(@"if \(m == null \|\| !GameplayHost\.IsOpenWorld\(m\)\) return true;", patch);
            Assert.Matches(@"ScreenReturnRules\.SkipPreload\(BattleSettings\.ScreenReturnNoPreload, true, m\.MissionEnded, rendered\)", patch);
            string settings = File.ReadAllText(Path.Combine(src, "BattleSettings.cs"));
            Assert.Matches(@"ScreenReturnNoPreload => Int\(""screen_return_no_preload"", 1\) != 0;", settings);
            string profile = File.ReadAllText(Path.Combine(src, "..", "battle_settings.shipping.txt"));
            Assert.Matches(new Regex(@"^screen_return_no_preload=1\r?$", RegexOptions.Multiline), profile);
        }

        /// <summary>screen_jit_warm (D120's rest): the screens' first open paid the JIT (vc15 20261202_090545, character 253 ms first,
        /// 55 second). The warm runs once, in the world's AfterStart (the load), and ships off until its pair.</summary>
        [Fact]
        public void The_screen_warm_runs_in_the_load_and_ships_off()
        {
            string src = FindSrc();
            string battles = File.ReadAllText(Path.Combine(src, "OpenWorldBattles.cs"));
            Assert.Matches(@"JitWarm\.Run\(\);[^\n]*\n\s*Gameplay\.Battle\.JitWarm\.RunScreens\(\);", battles);
            string warm = File.ReadAllText(Path.Combine(src, "Gameplay", "Battle", "JitWarm.cs"));
            Assert.Contains("if (ScreensRan || !BattleSettings.ScreenJitWarm) return;", warm);
            Assert.Contains("\"CharacterDeveloper\", \"ClanScreen\", \"QuestsScreen\", \"Encyclopedia\", \"Inventory\", \"PartyScreen\"", warm);
            string settings = File.ReadAllText(Path.Combine(src, "BattleSettings.cs"));
            Assert.Matches(@"ScreenJitWarm => Int\(""screen_jit_warm"", 1\) != 0;", settings);
            string profile = File.ReadAllText(Path.Combine(src, "..", "battle_settings.shipping.txt"));
            Assert.Matches(new Regex(@"^screen_jit_warm=1\r?$", RegexOptions.Multiline), profile);
        }

        private static string FindSrc()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string src = Path.Combine(d.FullName, "CalradiaWorldEngine", "src");
                if (File.Exists(Path.Combine(src, "BattleSettings.cs"))) return src;
            }
            throw new DirectoryNotFoundException("CalradiaWorldEngine/src not found above " + AppContext.BaseDirectory);
        }
    }
}
