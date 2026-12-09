using System;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Knowledge;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-94 lines fit the speaker (AmbientTalkRules SpeakerTrades; audit 12-01 ALI-5; line_fit) and "What news?" fed from the place's own
    /// life (Knowledge/LocalNewsRules; audit THI-6; news_feed).</summary>
    public class SpeakerTradesTests
    {
        private static string RepoPath(params string[] parts) =>
            Path.GetFullPath(Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".." }.Concat(parts).ToArray()));

        [Fact]
        public void TheAuditsMusicianNoLongerTalksOfTheMill()
        {
            string musician = SpeakerTrades.TradeOf("Musician", false, true);
            Assert.Equal(SpeakerTrades.Entertainer, musician);
            Assert.False(SpeakerTrades.Fits("valley_mill_toll", musician));
            Assert.False(SpeakerTrades.Fits("road_pilgrim", musician));     // "There you are." on the road: on duty, no talk at all
            Assert.False(SpeakerTrades.Fits("news_war_taxes", SpeakerTrades.TradeOf("TavernGameHost", false, false)));
        }

        [Fact]
        public void TheLandsTalkIsAPeasants()
        {
            Assert.True(SpeakerTrades.Fits("valley_field_stones", SpeakerTrades.Peasant));
            foreach (string t in new[] { SpeakerTrades.Townsman, SpeakerTrades.Caravan, SpeakerTrades.Soldier, SpeakerTrades.Clergy })
            {
                Assert.False(SpeakerTrades.Fits("valley_field_stones", t));
                Assert.False(SpeakerTrades.Fits("valley_mill_toll", t));
                Assert.False(SpeakerTrades.Fits("road_villein", t));
            }
            Assert.True(SpeakerTrades.Fits("valley_inn_news", SpeakerTrades.Caravan));   // the inn is anyone's
        }

        [Fact]
        public void TownWorkAndHouseholdTalkAreTownsfolksAndPeasants()
        {
            Assert.True(SpeakerTrades.Fits("work_smith", SpeakerTrades.Townsman));
            Assert.False(SpeakerTrades.Fits("work_smith", SpeakerTrades.Caravan));
            Assert.False(SpeakerTrades.Fits("small_bread", SpeakerTrades.Soldier));
            Assert.True(SpeakerTrades.Fits("small_church", SpeakerTrades.Clergy));
            Assert.False(SpeakerTrades.Fits("small_wool", SpeakerTrades.Clergy));
            Assert.False(SpeakerTrades.Fits("hawk_market", SpeakerTrades.Clergy));
        }

        [Fact]
        public void CaravanMenKeepToTheRoadAndTheNews()
        {
            string guard = SpeakerTrades.TradeOf("CaravanGuard", true, true);
            Assert.Equal(SpeakerTrades.Caravan, guard);
            Assert.Equal(SpeakerTrades.Caravan, SpeakerTrades.TradeOf("Merchant", true, false));   // a caravan's master travels with it
            Assert.True(SpeakerTrades.Fits("road_bandits", guard));
            Assert.True(SpeakerTrades.Fits("news_war_taxes", guard));
            Assert.True(SpeakerTrades.Fits("bark_plain", guard));
        }

        [Theory]
        [InlineData("Villager", false, false, "peasant")]
        [InlineData("Townsfolk", false, true, "peasant")]
        [InlineData("Townsfolk", false, false, "townsman")]
        [InlineData("Preacher", false, false, "clergy")]
        [InlineData("Soldier", false, true, "soldier")]
        [InlineData("Mercenary", false, false, "caravan")]
        [InlineData("Headman", false, true, "peasant")]
        public void TradeFromOccupation(string occupation, bool caravan, bool rural, string trade) => Assert.Equal(trade, SpeakerTrades.TradeOf(occupation, caravan, rural));

        [Fact]
        public void OffEverySetFits()
        {
            Assert.True(SpeakerTrades.Fits("valley_mill_toll", null));
            Assert.True(SpeakerTrades.Fits(null, SpeakerTrades.Peasant));
        }

        /// <summary>Every set and line of every culture's table can still be said by someone (no set left with no speaker).</summary>
        [Fact]
        public void EverySetHasASpeakerWhoMaySayIt()
        {
            string[] speakers = SpeakerTrades.All.Where(t => t != SpeakerTrades.Entertainer).ToArray();
            int checkedSets = 0;
            foreach (string culture in AmbientTalkRules.Cultures)
            {
                string path = RepoPath("CalradiaWorldEngine", "ModuleData", "AmbientTalk", culture + ".tsv");
                if (!File.Exists(path)) continue;
                TalkTable t = TalkTable.Parse(File.ReadAllText(path));
                foreach (TalkSet s in t.Bodies)
                {
                    Assert.True(speakers.Any(x => SpeakerTrades.Fits(s.Id, x)), $"{culture}: nobody may say {s.Id}");
                    checkedSets++;
                }
                foreach (TalkLine l in t.Barks.Concat(t.Openers).Concat(t.Closers))
                    Assert.True(speakers.Any(x => SpeakerTrades.Fits(l.Set, x)), $"{culture}: nobody may say {l}");
            }
            Assert.True(checkedSets > 50, $"{checkedSets} sets checked");
        }
    }

    public class LocalNewsTests
    {
        private static LocalNewsRules.Item I(LocalNewsRules.LocalKind k, string text) => new LocalNewsRules.Item { Kind = k, Text = text };

        [Fact]
        public void AJobComesFirstBecauseItLeadsSomewhere()
        {
            var items = new[] { I(LocalNewsRules.LocalKind.Harvest, "h"), I(LocalNewsRules.LocalKind.Bandits, "b"), I(LocalNewsRules.LocalKind.Job, "j"), I(LocalNewsRules.LocalKind.Bread, "r") };
            Assert.Equal(2, LocalNewsRules.Choose(items, null));
        }

        [Fact]
        public void WhatWasToldIsNotToldAgainThenTheNext()
        {
            var items = new[] { I(LocalNewsRules.LocalKind.Job, "j1"), I(LocalNewsRules.LocalKind.Job, "j2"), I(LocalNewsRules.LocalKind.Bandits, "b") };
            Assert.Equal(0, LocalNewsRules.Choose(items, new System.Collections.Generic.HashSet<string>()));
            Assert.Equal(1, LocalNewsRules.Choose(items, new System.Collections.Generic.HashSet<string> { "j1" }));
            Assert.Equal(2, LocalNewsRules.Choose(items, new System.Collections.Generic.HashSet<string> { "j1", "j2" }));
            Assert.Equal(-1, LocalNewsRules.Choose(items, new System.Collections.Generic.HashSet<string> { "j1", "j2", "b" }));
            Assert.Equal(-1, LocalNewsRules.Choose(new LocalNewsRules.Item[0], null));
        }

        [Fact]
        public void TheWordsSayWhereAndWhom()
        {
            Assert.Equal("Old Garet at Ryibelet is looking for someone to help: rats in the granary. Ask him yourself.",
                LocalNewsRules.JobText("Old Garet", false, "Ryibelet", "Rats in the granary"));
            Assert.Contains("Ask her yourself.", LocalNewsRules.JobText("Mira", true, "Sargot", "A lost cow"));
            Assert.Equal("Some Looters were seen near Ryibelet, on the road to Sargot. Go armed.", LocalNewsRules.BanditsText("Looters", "Ryibelet", "Sargot"));
            Assert.Equal("The Red Hand were seen near Sargot. Go armed.", LocalNewsRules.BanditsText("The Red Hand", "Sargot", "Sargot"));
            Assert.Equal("Ryibelet's grain is going to market at Sargot. They'll want carts.", LocalNewsRules.HarvestText("Ryibelet", "Grain", "Sargot"));
        }

        [Theory]
        [InlineData(5f, 100f, 1f, true)]      // under a tenth: short whatever the trend
        [InlineData(15f, 100f, -2f, true)]    // under a fifth and falling
        [InlineData(15f, 100f, 2f, false)]    // under a fifth but filling
        [InlineData(50f, 100f, -5f, false)]
        [InlineData(5f, 0f, -1f, false)]      // no store at all: not a town's bread
        public void BreadShortWhenLowAndFalling(float stocks, float limit, float change, bool shortOf) => Assert.Equal(shortOf, LocalNewsRules.BreadShort(stocks, limit, change));
    }
}
