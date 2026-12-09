using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Sieges;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The stand-ins in Stubs/ must keep the shape of the real declarations they replace (read from the mod's source),
    /// or a test passes against something the game never runs.</summary>
    public class StubShapeTests
    {
        internal static string Source(string relative)
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, "CalradiaWorldEngine", "src", relative);
                if (File.Exists(p)) return File.ReadAllText(p);
            }
            throw new FileNotFoundException("CalradiaWorldEngine/src/" + relative + " not found above " + AppContext.BaseDirectory);
        }

        [Fact]
        public void SiegeAssault_Result_has_the_real_members_in_order()
        {
            Match m = Regex.Match(Source("Gameplay/Sieges/SiegeAssault.cs"), @"public enum Result \{([^}]*)\}");
            Assert.True(m.Success, "enum Result not found in SiegeAssault.cs");
            string[] real = m.Groups[1].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
            Assert.Equal(real, Enum.GetNames(typeof(SiegeAssault.Result)));
        }

        /// <summary>LootAmmoTollTests uses Frontier's toll numbers as literals (Frontier is game code): they must still be these.</summary>
        [Fact]
        public void Frontier_toll_constants_are_the_tested_ones()
        {
            string f = Source("Gameplay/Wilderness/Frontier.cs");
            Assert.Matches(@"TollShare = 0\.03f;", f);
            Assert.Matches(@"public static int TollMin = 5, TollMax = 80;", f);
            Assert.Matches(@"TollLedger\.CaravanToll\(c\.PartyTradeGold, TollShare, TollMin, TollMax\)", f);
        }

        [Fact]
        public void CampaignTicker_Hour_and_WorldClock_Now_Dark_exist()
        {
            Assert.Matches(@"class CampaignTicker\b[\s\S]*public static float Hour\b", Source("LivingWorld.cs"));
            string clock = Source("Gameplay/World/WorldClock.cs");
            Assert.Matches(@"public static Sky Now\(\)", clock);
            Assert.Matches(@"public bool Dark;", clock);
        }
    }
}
