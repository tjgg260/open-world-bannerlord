using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Sight;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125 alive_places_lookout_land (Logic/LookoutView): what a lookout's top sketches of the land's own places. Batch 4 vc10 run
    /// 20261127_155651 failed "from the lookout: 0 more places sketched" because the old rule counted only the wilderness table's 24 places.</summary>
    public class LookoutViewTests
    {
        private static LandPlace P(string id, string kind, float x, float y, int built = 2) => new LandPlace { Id = id, Kind = kind, X = x, Y = y, Built = built };

        private static SightRaster Flat(int n = 80, float cell = 50f, Func<float, float, float> height = null)
        {
            var h = new ushort[n * n];
            var c = new byte[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float x = (i + 0.5f) * cell, y = (j + 0.5f) * cell;
                    h[j * n + i] = (ushort)Math.Round(Math.Max(0f, height?.Invoke(x, y) ?? 100f) / 0.1f);
                }
            return new SightRaster(n, n, cell, 0f, 0f, 0.1f, 0f, h, c);
        }

        [Fact]
        public void OnlyPlacesOfNote_ThatStand_WithinReach_AndNotKnown()
        {
            var near = new List<LandPlace>
            {
                P("inn1", "inn", 2100, 2000),
                P("cot", "cottage", 2010, 2000),            // the country itself, not a mark
                P("farm", "farmstead", 2020, 2000),
                P("cross", "cross", 2030, 2000),            // a shrine of Places already
                P("lurk", "lurk", 2040, 2000, -1),          // a lonely stretch shows nothing
                P("ham0", "hamlet", 2050, 2000, 0),         // never built
                P("far", "mill", 2000 + LookoutView.Reach + 10f, 2000),
                P("known", "windmill", 2000, 2300),
                P("mill1", "mill", 2000, 1500),
            };
            List<LandPlace> got = LookoutView.Choose(near, 2000, 2000, id => id == "known", null);
            Assert.Equal(new[] { "inn1", "mill1" }, got.Select(p => p.Id).ToArray());
        }

        [Fact]
        public void NearestOfEachKindFirst_ThenTheNearestOthers_AtMostSix()
        {
            var near = new List<LandPlace>();
            for (int i = 0; i < 6; i++) near.Add(P("ale" + i, "alehouse", 2000 + 100 + i * 10, 2000));   // six alehouses nearest of all
            near.Add(P("inn", "inn", 2000, 3200));
            near.Add(P("ham", "hamlet", 2000, 900));
            near.Add(P("wind", "windmill", 3300, 2000));
            List<LandPlace> got = LookoutView.Choose(near, 2000, 2000, null, null);
            Assert.Equal(LookoutView.MaxMarks, got.Count);
            // every kind there is told, nearest of each; the slots left go to the nearest alehouses; told in the kinds' order
            Assert.Equal(new[] { "inn", "ham", "wind", "ale0", "ale1", "ale2" }, got.Select(p => p.Id).ToArray());
        }

        [Fact]
        public void ASeenPlaceStandsInForAHiddenOneOfItsKind_AndEachIsLookedAtOnce()
        {
            var near = new List<LandPlace> { P("innA", "inn", 2100, 2000), P("innB", "inn", 2400, 2000), P("ham", "hamlet", 2000, 2500) };
            var looks = new Dictionary<string, int>();
            List<LandPlace> got = LookoutView.Choose(near, 2000, 2000, null, p =>
            {
                looks[p.Id] = looks.TryGetValue(p.Id, out int k) ? k + 1 : 1;
                return p.Id != "innA";
            });
            Assert.Equal(new[] { "innB", "ham" }, got.Select(p => p.Id).ToArray());
            Assert.All(looks.Values, k => Assert.Equal(1, k));
        }

        [Fact]
        public void NothingAround_NothingChosen_NoSentence()
        {
            Assert.Empty(LookoutView.Choose(new List<LandPlace>(), 0, 0, null, null));
            Assert.Empty(LookoutView.Choose(null, 0, 0, null, null));
            Assert.Null(LookoutView.Sentence(new List<LandPlace>(), 0, 0));
        }

        [Fact]
        public void TheSentence_GroupsKinds_CountsThem_AndSaysWhichWay()
        {
            var picked = new List<LandPlace>
            {
                P("inn", "inn", 1500, 1000),        // east
                P("h1", "hamlet", 1000, 1600),      // north
                P("h2", "hamlet", 500, 500),        // south-west
                P("m", "mill", 1000, 1400),         // north
            };
            Assert.Equal("From up here you make out an inn to the east, two hamlets to the north and south-west and a mill to the north. You sketch them on your map.",
                         LookoutView.Sentence(picked, 1000, 1000));
            Assert.Equal("From up here you make out a deserted hamlet to the south. You sketch it on your map.",
                         LookoutView.Sentence(new List<LandPlace> { P("d", "deserted_hamlet", 1000, 200) }, 1000, 1000));
        }

        [Fact]
        public void TwoOfAKindTheSameWay_SayTheWayOnce()
        {
            var picked = new List<LandPlace> { P("a", "alehouse", 1000, 1600), P("b", "alehouse", 1010, 1800) };
            Assert.Equal("From up here you make out two alehouses to the north. You sketch them on your map.", LookoutView.Sentence(picked, 1000, 1000));
        }

        [Fact]
        public void Nouns_AndJoin()
        {
            Assert.Equal("an inn", LookoutView.Noun("inn", 1));
            Assert.Equal("three windmills", LookoutView.Noun("windmill", 3));
            Assert.Equal("two deserted hamlets", LookoutView.Noun("deserted_hamlet", 2));
            Assert.Equal("", LookoutView.Join(new string[0]));
            Assert.Equal("a and b", LookoutView.Join(new[] { "a", "b" }));
            Assert.Equal("a, b and c", LookoutView.Join(new[] { "a", "b", "c" }));
        }

        [Fact]
        public void EveryKindOfNote_ShowsAboveItsGround()
        {
            foreach (string k in LookoutView.Kinds) Assert.True(LookoutView.TopOf(k) > 0f, k);
            Assert.Equal(0f, LookoutView.TopOf("cottage"));
            Assert.True(LookoutView.TopOf("windmill") > LookoutView.TopOf("mill"));
        }

        [Fact]
        public void TheEye_StandsOnTheTrueSummit_NotTheMapsAveragedOne()
        {
            Assert.Equal(2.5f + 9.4f, LookoutView.EyeAbove(2.5f, 93.4f, 84.0f), 3);   // lk_0 on vc10: table 93.4, sight map 84.0
            Assert.Equal(2.5f, LookoutView.EyeAbove(2.5f, 80f, 84f));               // never below the map's ground
            Assert.Equal(2.5f, LookoutView.EyeAbove(2.5f, 300f, 84f));              // a wild read is not a summit
            Assert.Equal(2.5f, LookoutView.EyeAbove(2.5f, float.NaN, 84f));
        }

        [Fact]
        public void TheSightMap_AHillBetweenHidesAPlace_TheOpenSideDoesNot()
        {
            // a ridge 40 m high at x 2600-2700 between the lookout at (2000, 2000) and a hamlet at (3200, 2000); open country to the north
            SightRaster r = Flat(height: (x, y) => x >= 2600f && x <= 2700f ? 140f : 100f);
            LandPlace east = P("east", "hamlet", 3200, 2000), north = P("north", "hamlet", 2000, 3200);
            Assert.False(LookoutView.Sees(r, 2000, 2000, 2.5f, east));
            Assert.True(LookoutView.Sees(r, 2000, 2000, 2.5f, north));
            Assert.True(LookoutView.Sees(null, 2000, 2000, 2.5f, east));   // no sight map: by distance
            List<LandPlace> got = LookoutView.Choose(new List<LandPlace> { east, north }, 2000, 2000, null, p => LookoutView.Sees(r, 2000, 2000, 2.5f, p));
            Assert.Equal(new[] { "north" }, got.Select(p => p.Id).ToArray());
        }

        [Fact]
        public void AWindmillsSailsShowOverARiseThatHidesAMillsRoof()
        {
            // a low rise of 6 m halfway: the line to the mill's 7 m roof passes about 104.4 m over it, to the windmill's 14 m sails about 107.8
            SightRaster r = Flat(height: (x, y) => x >= 2550f && x <= 2650f ? 106f : 100f);
            Assert.False(LookoutView.Sees(r, 2000, 2000, 1.7f, P("m", "mill", 3200, 2000)));
            Assert.True(LookoutView.Sees(r, 2000, 2000, 1.7f, P("w", "windmill", 3200, 2000)));
        }

        [Fact]
        public void TheSwitchIsOffUntilItsRun()
        {
            Assert.Contains("Int(\"alive_places_lookout_land\", 1)", StubShapeTests.Source("BattleSettings.cs"));
        }
    }
}
