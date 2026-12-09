using System.Linq;
using CalradiaWorldEngine.Gameplay.WorldStory.Sim;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-126 world_quests_warm: the first offer's warm-up rules (Sim/QuestWarmRules) and the pure dry run it ends with.</summary>
    public class QuestWarmRulesTests
    {
        [Fact]
        public void Under_the_loading_screen_the_load_holds_budget_clamped()
        {
            Assert.Equal(50.0, QuestWarmRules.Budget(true, 50, 2));
            Assert.Equal(QuestWarmRules.HeldCapMs, QuestWarmRules.Budget(true, 500, 2));
            Assert.Equal(1.0, QuestWarmRules.Budget(true, 0, 2));
            Assert.Equal(1.0, QuestWarmRules.Budget(true, double.NaN, 2));
        }

        [Fact]
        public void In_play_a_small_budget_never_more_than_the_cap()
        {
            Assert.Equal(2.0, QuestWarmRules.Budget(false, 50, 2));
            Assert.Equal(QuestWarmRules.PlayCapMs, QuestWarmRules.Budget(false, 50, 40));
            Assert.Equal(QuestWarmRules.PlayFloorMs, QuestWarmRules.Budget(false, 50, 0));
            Assert.True(QuestWarmRules.PlayCapMs < 100.0 / 10);   // (a tenth of the frame bar at most)
        }

        [Fact]
        public void A_step_stops_when_its_budget_is_spent()
        {
            double t = 0;
            int left = 100;
            // each item costs 1 ms on a fake clock: a 5 ms budget runs 5
            int ran = QuestWarmRules.Step(5, () => t, () => { if (left == 0) return false; left--; t += 1; return true; }, out bool finished);
            Assert.Equal(5, ran);
            Assert.False(finished);
            Assert.Equal(95, left);
        }

        [Fact]
        public void A_step_runs_at_least_one_item_even_over_budget_so_the_work_ends()
        {
            double t = 0;
            int left = 3;
            int ran = QuestWarmRules.Step(0.25, () => t, () => { if (left == 0) return false; left--; t += 10; return true; }, out bool finished);
            Assert.Equal(1, ran);
            Assert.False(finished);
            int frames = 1;
            while (!finished && frames < 10)
            {
                QuestWarmRules.Step(0.25, () => t, () => { if (left == 0) return false; left--; t += 10; return true; }, out finished);
                frames++;
            }
            Assert.True(finished);
            Assert.Equal(4, frames);   // three items, one a frame, then the frame that finds none left
        }

        [Fact]
        public void A_step_finishes_when_no_item_is_left()
        {
            double t = 0;
            int left = 2;
            int ran = QuestWarmRules.Step(50, () => t, () => { if (left == 0) return false; left--; t += 1; return true; }, out bool finished);
            Assert.Equal(2, ran);
            Assert.True(finished);
        }

        [Fact]
        public void The_offer_waits_only_while_a_started_warm_up_is_unfinished()
        {
            Assert.False(QuestWarmRules.OfferWaits(false, true, false));   // off: never waits
            Assert.False(QuestWarmRules.OfferWaits(true, false, false));   // on but never started (no world mission): no wait, never held for good
            Assert.True(QuestWarmRules.OfferWaits(true, true, false));     // warming: waits
            Assert.False(QuestWarmRules.OfferWaits(true, true, true));     // done: offers
        }

        [Fact]
        public void The_dry_run_composes_every_cause_kind_with_every_fact_known()
        {
            string[] all = { QuestParts.FGoods, QuestParts.FBand, QuestParts.FCamp, QuestParts.FNext, QuestParts.FRaider, QuestParts.FVillage,
                             QuestParts.FTown, QuestParts.FHost, QuestParts.FSpot, QuestParts.FRealm, QuestParts.FOther, QuestParts.FStory, QuestParts.FLedger };
            string[] kinds = QuestParts.CauseKinds.ToArray();
            Assert.NotEmpty(kinds);
            foreach (string k in kinds)
            {
                var plans = QuestParts.Compose(new QuestCause(k, "warm", all), "warm");
                Assert.NotEmpty(plans);   // (every want's ways are open with every fact: the warm-up runs each kind's whole table)
            }
        }
    }
}
