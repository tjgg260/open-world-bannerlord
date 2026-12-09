using System;

namespace CalradiaWorldEngine.Gameplay.WorldStory.Sim
{
    /// <summary>
    /// R-126 world_quests_warm (0): the rules of the first offer's warm-up, apart from the game so they can be tested offline
    /// (QuestWarmRulesTests). vc13 R1 (20261130_230642, cwe_log 4427-4431) had a 109 ms frame: campaign.Tick 86 ms, of it 70 ms
    /// between the end of NearNow and "a job arises" (choose, QuestParts.Compose, TryCast, IssueManager.CreateNewIssue). It was the
    /// session's first offer; runs 3 and 4 offered with no long frame, so the cost is the first call: the offer's code compiled (JIT)
    /// and its classes set up on the frame that needs them. The warm-up compiles that code before it is needed, a little each frame:
    /// a big share while the loading screen is up (nobody sees those frames), a small one after. Until it is done the hour's offer waits
    /// (the opening stays; the next hour tries again).
    /// </summary>
    public static class QuestWarmRules
    {
        /// <summary>The most a frame under the loading screen spends (the load hold's own budget, clamped).</summary>
        public const double HeldCapMs = 50.0;
        /// <summary>A frame in play: at least this, at most <see cref="PlayCapMs"/>.</summary>
        public const double PlayFloorMs = 0.25, PlayCapMs = 4.0;

        /// <summary>The frame's budget: under the loading screen the load hold's budget (1..50 ms); in play world_quests_warm_ms (0.25..4 ms).</summary>
        public static double Budget(bool screenHeld, double heldMs, double playMs)
        {
            if (screenHeld) return Clamp(heldMs, 1.0, HeldCapMs);
            return Clamp(playMs, PlayFloorMs, PlayCapMs);
        }

        /// <summary>One frame's work: items run until the budget is spent or none is left (<paramref name="runOne"/> false). At least
        /// one item a frame, so the work always ends. Returns how many ran; <paramref name="finished"/> when none is left.</summary>
        public static int Step(double budgetMs, Func<double> elapsedMs, Func<bool> runOne, out bool finished)
        {
            finished = false;
            int ran = 0;
            double start = elapsedMs();
            do
            {
                if (!runOne()) { finished = true; return ran; }
                ran++;
            } while (elapsedMs() - start < budgetMs);
            return ran;
        }

        /// <summary>The hour's offer waits only while a warm-up has started and not finished. Off, or never started (no world
        /// mission to tick it): no wait, so an offer can never be held for good.</summary>
        public static bool OfferWaits(bool warmOn, bool started, bool done) => warmOn && started && !done;

        private static double Clamp(double v, double lo, double hi)
        {
            if (double.IsNaN(v)) return lo;
            return v < lo ? lo : v > hi ? hi : v;
        }
    }
}
