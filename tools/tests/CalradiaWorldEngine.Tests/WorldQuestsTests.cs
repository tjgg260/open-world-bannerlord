using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.WorldStory.Sim;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-126 phase 1: the per-campaign salt, the director's order and the quest parts (tools/design/QUESTS_FROM_THE_WORLD.md).</summary>
    public class WorldQuestsTests
    {
        // ---------------------------------------------------------------- the salt

        [Fact]
        public void No_salt_leaves_every_key_and_pick_as_it_was()
        {
            Assert.Equal("cross_8|land_cross_kin|4", WorldSalt.Key("", "cross_8|land_cross_kin|4"));
            Assert.Equal("x", WorldSalt.Key(null, "x"));
            Assert.Equal(WorldSalt.Unit("abc"), WorldSalt.Unit("", "abc"));
            for (int n = 1; n < 8; n++) Assert.Equal(0, WorldSalt.PickAmong(n, "", "k" + n));
        }

        [Fact]
        public void A_salt_is_the_same_for_the_same_campaign_and_spreads_evenly()
        {
            Assert.Equal(WorldSalt.Unit("CAMPAIGN0001", "robbed:7"), WorldSalt.Unit("CAMPAIGN0001", "robbed:7"));
            Assert.NotEqual(WorldSalt.Unit("CAMPAIGN0001", "robbed:7"), WorldSalt.Unit("CAMPAIGN0002", "robbed:7"));
            double sum = 0;
            int low = 0;
            for (int i = 0; i < 10000; i++)
            {
                double u = WorldSalt.Unit("CAMPAIGN0001", "key" + i);
                Assert.InRange(u, 0.0, 0.9999999999);
                sum += u;
                if (u < 0.1) low++;
            }
            Assert.InRange(sum / 10000, 0.48, 0.52);
            Assert.InRange(low, 900, 1100);
        }

        [Fact]
        public void A_salted_pick_favours_the_front_but_reaches_the_back()
        {
            var seen = new int[4];
            for (int i = 0; i < 4000; i++) seen[WorldSalt.PickAmong(4, "salt" + i, "muster")]++;
            Assert.True(seen[0] > seen[1] && seen[1] > seen[2] && seen[2] > seen[3]);
            Assert.True(seen[3] > 100);
            Assert.InRange(seen[0] / 4000.0, 0.40, 0.52);   // 1 / (1 + 0.6 + 0.36 + 0.216) = 0.46
        }

        // ---------------------------------------------------------------- the director's order

        [Fact]
        public void With_no_salt_the_director_goes_nearest_first_as_since_0_1()
        {
            var d = new List<float> { 300f, 120f, 120f, 450f };
            var t = new List<string> { "muster", "letter", "grain", "letter" };
            var k = new List<string> { "a", "b", "c", "d" };
            Assert.Equal(new[] { 1, 2, 0, 3 }, QuestDirectorRules.Order(d, t, k, null, ""));
            // the template offered last waits 200 units: letter at 120 becomes 320, behind the muster at 300
            Assert.Equal(new[] { 2, 0, 1, 3 }, QuestDirectorRules.Order(d, t, k, "letter", ""));
        }

        [Fact]
        public void A_salt_changes_the_order_between_campaigns_and_keeps_it_within_one()
        {
            var d = new List<float> { 200f, 240f, 280f };
            var t = new List<string> { "muster", "letter", "grain" };
            var k = new List<string> { "muster:battania", "claim:romund", "starving:town_V4" };
            string First(string salt) => t[QuestDirectorRules.Order(d, t, k, null, salt)[0]];
            Assert.Equal(First("CAMPAIGN0001"), First("CAMPAIGN0001"));
            var firsts = new HashSet<string>();
            for (int i = 0; i < 60; i++) firsts.Add(First("CAMPAIGN" + i));
            Assert.Equal(3, firsts.Count);   // every one of the three comes first in some campaign
            for (int i = 0; i < 200; i++)
            {
                float s = QuestDirectorRules.Score(100f, "x", null, "CAMPAIGN" + i, "k");
                Assert.InRange(s, 100f * (1f - QuestDirectorRules.Spread), 100f * (1f + QuestDirectorRules.Spread));
            }
        }

        // ---------------------------------------------------------------- the parts

        [Fact]
        public void The_parts_table_is_sound()
        {
            Assert.Empty(QuestParts.Problems());
            foreach (string kind in QuestParts.CauseKinds)
                foreach (string want in QuestParts.WantsOf(kind)) Assert.NotNull(QuestParts.ShellOf(want));
        }

        [Fact]
        public void No_cause_or_no_facts_no_quest()
        {
            Assert.Empty(QuestParts.Compose(null, "CAMPAIGN0001"));
            Assert.Empty(QuestParts.Compose(new QuestCause("weather", "w1", "village"), "CAMPAIGN0001"));   // a cause the parts don't know
            Assert.Empty(QuestParts.Compose(new QuestCause("robbed", "r1"), "CAMPAIGN0001"));               // nothing known about it
            List<QuestPlan> onlyGoods = QuestParts.Compose(new QuestCause("robbed", "r2", QuestParts.FGoods), "");
            Assert.Single(onlyGoods);
            Assert.Equal("recover", onlyGoods[0].Want);
            Assert.Equal(new[] { "buy" }, onlyGoods[0].Ways);   // the band is gone: buying it back is the one way
            Assert.Equal("price", onlyGoods[0].Obstacle);
        }

        [Fact]
        public void The_old_causes_give_the_old_quests_with_no_salt()
        {
            Assert.Equal("muster", QuestParts.Compose(new QuestCause("muster", "m", QuestParts.FHost, QuestParts.FNext, QuestParts.FRaider), "")[0].Shell);
            Assert.Equal("grain", QuestParts.Compose(new QuestCause("starving", "s", QuestParts.FTown), "")[0].Shell);
            Assert.Equal("letter", QuestParts.Compose(new QuestCause("claim", "c", QuestParts.FRealm, QuestParts.FOther), "")[0].Shell);
            Assert.Equal("witness", QuestParts.Compose(new QuestCause("death", "d", QuestParts.FSpot), "")[0].Shell);
            Assert.Equal("birth", QuestParts.Compose(new QuestCause("birth", "b", QuestParts.FStory), "")[0].Shell);
        }

        [Fact]
        public void A_robbery_with_the_band_still_out_there_can_be_a_hunt_or_getting_it_back()
        {
            var c = new QuestCause("robbed", "rob_91079.9_6379_9996", QuestParts.FGoods, QuestParts.FBand, QuestParts.FCamp);
            List<QuestPlan> plans = QuestParts.Compose(c, "");
            Assert.Equal(new[] { "recover", "hunt" }, plans.Select(p => p.Want));
            Assert.Equal(new[] { "fight", "buy" }, plans[0].Ways);
            Assert.Equal(new[] { "fight", "find_camp" }, plans[1].Ways);
            Assert.All(plans, p => Assert.False(string.IsNullOrEmpty(p.Ignore)));
            var firsts = new HashSet<string>();
            for (int i = 0; i < 40; i++) firsts.Add(QuestParts.Compose(c, "CAMPAIGN" + i)[0].Want);
            Assert.Equal(2, firsts.Count);
        }

        [Fact]
        public void The_same_campaign_composes_the_same_plan_and_two_campaigns_often_do_not()
        {
            int differ = 0, n = 200;
            for (int i = 0; i < n; i++)
            {
                var c = new QuestCause("muster", "muster:host_" + i, QuestParts.FHost, QuestParts.FNext, QuestParts.FRaider);
                string a = QuestParts.Compose(c, "CAMPAIGN_A")[0].ToString(), again = QuestParts.Compose(c, "CAMPAIGN_A")[0].ToString();
                Assert.Equal(a, again);
                if (a != QuestParts.Compose(c, "CAMPAIGN_B")[0].ToString()) differ++;
            }
            Assert.InRange(differ, n * 40 / 100, n * 75 / 100);   // two wants, two obstacles: about half to two thirds differ
        }

        [Fact]
        public void A_ledger_cause_waits_for_its_facts()
        {
            Assert.Empty(QuestParts.Compose(new QuestCause("feud", "feud:a|b"), ""));
            Assert.Equal("peace", QuestParts.Compose(new QuestCause("feud", "feud:a|b", QuestParts.FLedger), "")[0].Shell);
        }
    }
}
