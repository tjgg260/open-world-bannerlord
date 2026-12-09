using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Pb;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-141: Persistent Bannerlord's music merge and the gun rules (Gameplay/Pb/PbRules.cs).</summary>
    public class PbRulesTests
    {
        private static readonly HashSet<int> Native = new HashSet<int> { 1, 28, 29, 30, 31, 33, 34, 10247 };

        [Fact]
        public void NativeThemesAreKept()
        {
            Assert.Equal(PbRules.MergeStep.Keep, PbRules.Step(1, true, Native, out _));
            Assert.Equal(PbRules.MergeStep.Keep, PbRules.Step(10247, false, Native, out _));
            Assert.Equal(PbRules.MergeStep.Keep, PbRules.Step(PbRules.ThemeBase - 1, true, Native, out _));
            Assert.Equal(PbRules.MergeStep.Keep, PbRules.Step(PbRules.ThemeBase + PbRules.ThemeSpan, true, Native, out _));
        }

        [Fact]
        public void OursMoveIntoTheirNativeThemeWhenOn()
        {
            Assert.Equal(PbRules.MergeStep.MoveInto, PbRules.Step(PbRules.ThemeBase + 34, true, Native, out int t));
            Assert.Equal(34, t);
            Assert.Equal(PbRules.MergeStep.MoveInto, PbRules.Step(PbRules.ThemeBase + 10247, true, Native, out t));   // War Sails' NordCampaign
            Assert.Equal(10247, t);
        }

        [Fact]
        public void OursAreDroppedWhenOffOrTheirThemeIsMissing()
        {
            Assert.Equal(PbRules.MergeStep.Drop, PbRules.Step(PbRules.ThemeBase + 34, false, Native, out int t));
            Assert.Equal(-1, t);
            // War Sails not loaded: no theme 10247, so its tune is left out, never a theme of its own.
            Assert.Equal(PbRules.MergeStep.Drop, PbRules.Step(PbRules.ThemeBase + 10247, true, new HashSet<int> { 1, 34 }, out t));
        }

        [Fact]
        public void TheGeneratorUsesTheSameIdsAndOnlyTravelThemes()
        {
            string src = File.ReadAllText(Path.Combine(Repo(), "tools", "assets", "pb", "pb_music.py"));
            Assert.Equal(PbRules.ThemeBase, int.Parse(Regex.Match(src, @"^THEME_BASE = (\d+)", RegexOptions.Multiline).Groups[1].Value));
            // Every theme it may join is a native travel theme (MusicTheme: campaign themes; none of the battle ones).
            string block = Regex.Match(src, @"NATIVE_THEMES = \{(.*?)\}", RegexOptions.Singleline).Groups[1].Value;
            var travel = new HashSet<int> { 1, 3, 7, 16, 18, 20, 22, 24, 28, 29, 30, 31, 32, 33, 34, 10247, 10248, 10249 };
            foreach (Match m in Regex.Matches(block, @"(\d+):")) Assert.Contains(int.Parse(m.Groups[1].Value), travel);
            // The generated soundtrack's themes are all in our range and join one of those.
            string st = File.ReadAllText(Path.Combine(Repo(), "companion", "CalradiaWorldEnginePB", "Music", "soundtrack.xml"));
            int n = 0;
            foreach (Match m in Regex.Matches(st, @"<Theme>\s*<Name>[^<]*</Name>\s*<Id>(\d+)</Id>"))
            {
                int id = int.Parse(m.Groups[1].Value);
                Assert.True(PbRules.IsPbTheme(id), $"theme {id} outside our range");
                Assert.Contains(id - PbRules.ThemeBase, travel);
                n++;
            }
            Assert.True(n > 0);
        }

        [Fact]
        public void TheCompanyComesOnlyToBigTownsAndRarely()
        {
            Assert.False(PbRules.CompanyHere(false, 9000f, 0f));                       // a castle
            Assert.False(PbRules.CompanyHere(true, PbRules.CompanyTownProsperity - 1f, 0f));
            Assert.True(PbRules.CompanyHere(true, PbRules.CompanyTownProsperity, 0f));
            Assert.False(PbRules.CompanyHere(true, 9000f, PbRules.CompanyChance));
            Assert.InRange(PbRules.CompanyChance, 0.02f, 0.15f);
            Assert.Equal(0, PbRules.CompanyTier(7999f, 0f));
            Assert.Equal(1, PbRules.CompanyTier(8000f, 0.1f));
            Assert.Equal(0, PbRules.CompanyTier(8000f, 0.5f));
            Assert.Equal(3, PbRules.CompanyCount(0f));
            Assert.Equal(7, PbRules.CompanyCount(0.9999f));
            Assert.Equal(7, PbRules.CompanyCount(5f));
            Assert.Equal(3, PbRules.CompanyCount(-1f));
        }

        [Fact]
        public void FrightFallsWithDistanceAndEndsAtTheRadius()
        {
            Assert.Equal(-PbRules.FrightMax, PbRules.Fright(0f), 3);
            Assert.True(PbRules.Fright(4f) < PbRules.Fright(9f));
            Assert.Equal(0f, PbRules.Fright(PbRules.FrightRadius));
            Assert.Equal(0f, PbRules.Fright(-1f));
            Assert.True(PbRules.Fright(PbRules.FrightRadius - 0.01f) <= 0f);
            Assert.True(PbRules.FrightCooldown >= 5f);
        }

        [Fact]
        public void GunsKeepTheirPlaceAgainstTheLoadedCrossbows()
        {
            Assert.Equal((1f, 1f), PbRules.GunScale(PbRules.NativeCrossbowSpeed, PbRules.NativeCrossbowDamage));
            var (s, d) = PbRules.GunScale(PbRules.NativeCrossbowSpeed * 4f, PbRules.NativeCrossbowDamage * 1.25f);   // an RBM-like list
            Assert.Equal(4f, s, 3);
            Assert.Equal(1.25f, d, 3);
            Assert.Equal((1f, 1f), PbRules.GunScale(0f, 0f));            // no crossbows: unchanged
            Assert.Equal(6f, PbRules.GunScale(10000f, 80f).speed);       // clamped
            Assert.Equal(0.5f, PbRules.GunScale(1f, 80f).speed);
        }

        [Fact]
        public void TheBombardNeedsARichRealmAndALongSiege()
        {
            Assert.True(PbRules.Bombard("onager", PbRules.BombardGold, PbRules.BombardDays));
            Assert.False(PbRules.Bombard("trebuchet", 10000000, 30f));
            Assert.False(PbRules.Bombard("onager", PbRules.BombardGold - 1, 30f));
            Assert.False(PbRules.Bombard("onager", 10000000, PbRules.BombardDays - 0.1f));
        }

        [Fact]
        public void LateEraArmsOnlyTierThreeAndUp()
        {
            Assert.Null(PbRules.LateEraGun(2));
            Assert.Equal("pb141_handgonne", PbRules.LateEraGun(3));
            Assert.Equal("pb141_early_arquebus", PbRules.LateEraGun(4));
            Assert.Equal("pb141_arquebus", PbRules.LateEraGun(6));
            Assert.Equal(0, PbRules.LateEraStock(2999f));
            Assert.Equal(2, PbRules.LateEraStock(7000f));
            // Every gun id the rules name is in the companion's items file.
            string items = File.ReadAllText(Path.Combine(Repo(), "companion", "CalradiaWorldEnginePB", "ModuleData", "Items", "pb_r141_guns.xml"));
            foreach (int tier in new[] { 3, 4, 5 }) Assert.Contains($"id=\"{PbRules.LateEraGun(tier)}\"", items);
        }

        private static string Repo()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "CalradiaWorldEngine", "src")) && Directory.Exists(Path.Combine(d.FullName, "companion"))) return d.FullName;
            throw new DirectoryNotFoundException("no checkout above " + AppContext.BaseDirectory);
        }
    }
}
