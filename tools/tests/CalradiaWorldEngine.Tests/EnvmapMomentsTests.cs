using System;
using System.IO;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>World/EnvmapMoments and the director's refresh paths. The environment probe's refresh is 200-270 ms over two
    /// frames whatever the far plane (dn:s2), so it runs only at a door's exit or camp broken, at most once per two game hours.
    /// envmap_settlement and envmap_dawn_dusk (refreshes wanted in open play) were retired on 2026-12-01 (vc14 15b, pair run
    /// 20261201_203652); these tests keep them and any other refresh in play out.</summary>
    public class EnvmapMomentsTests
    {
        [Theory]
        [InlineData(-1e9, 0.0)]
        [InlineData(10.0, 11.0)]
        [InlineData(10.0, 11.999)]
        [InlineData(10.0, 12.0)]
        [InlineData(10.0, 15.0)]
        public void A_hidden_moment_keeps_the_two_hour_rule(double last, double now)
        {
            // As shipped in 0.1: RequestEnvmapRefresh returned while now - _lastRefreshHours < 2.0 (start -1e9).
            bool before = !(now - last < 2.0);
            var m = new EnvmapMoments();
            if (last > -1e8) Assert.True(m.Hidden(last));
            Assert.Equal(before, m.Hidden(now));
        }

        [Fact]
        public void A_refused_moment_does_not_restart_the_limit()
        {
            var m = new EnvmapMoments();
            Assert.True(m.Hidden(100.0));    // a door at hour 100
            Assert.False(m.Hidden(101.5));   // camp broken 1.5 h later: refused
            Assert.True(m.Hidden(102.0));    // two hours after the door, not after the refusal
            Assert.False(m.Hidden(103.9));
        }

        [Fact]
        public void The_director_refreshes_only_at_hidden_moments()
        {
            // The refresh is set only where a hidden moment passed the rule (RequestEnvmapRefresh, from HiddenMoment) and by the
            // tests' ForceEnvmapRefresh; nothing in play asks for one, and no screen watch is registered.
            string code = File.ReadAllText(Path.Combine(FindSrc(), "Gameplay", "World", "AtmosphereDirector.cs"));
            Assert.Equal(2, Regex.Matches(code, @"_refreshDue\s*=\s*true").Count);
            Assert.Matches(@"public void RequestEnvmapRefresh\(string why\)\s*\{\s*if \(!_moments\.Hidden\([^)]*\)\)\s*return;[\s\S]{0,300}?_refreshDue\s*=\s*true", code);
            Assert.Matches(@"public void ForceEnvmapRefresh\(\)\s*=>\s*_refreshDue\s*=\s*true", code);
            Assert.Matches(@"public static void HiddenMoment\(string why\)\s*\{\s*if \(!BattleSettings\.EnvmapRefresh\) return;", code);
            Assert.Equal(2, Regex.Matches(code, @"RequestEnvmapRefresh\(").Count);   // the declaration and HiddenMoment's call: nothing else asks
            Assert.DoesNotContain("IGameStateManagerListener", code);
            Assert.DoesNotContain("EnvmapSettlement", code);
            Assert.DoesNotContain("EnvmapDawnDusk", code);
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
