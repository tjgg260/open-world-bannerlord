using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125 (LIVING_LAND.md section 4): when the rider may be told of something to do.</summary>
    public class MeetingRulesTests
    {
        private const float Noon = 12f, Midnight = 0.5f;

        [Fact]
        public void TheFirstThingIsAlwaysTold()
        {
            var r = new MeetingRules();
            Assert.True(r.May("farmstead", 0f, Noon));
            Assert.True(r.May("farmstead", 0f, Midnight));
        }

        [Fact]
        public void TheGapIsFortySecondsByDayAndNinetyByNight()
        {
            var r = new MeetingRules();
            r.Told("farmstead", 100f);
            Assert.False(r.May("shrine", 139.9f, Noon));
            Assert.True(r.May("shrine", 140f, Noon));
            Assert.False(r.May("shrine", 189.9f, Midnight));
            Assert.True(r.May("shrine", 190f, Midnight));
        }

        [Fact]
        public void AKindCannotSpeakStraightAfterItselfForFourMinutes()
        {
            var r = new MeetingRules();
            r.Told("shrine", 0f);
            Assert.False(r.May("shrine", 60f, Noon));
            Assert.False(r.May("shrine", 239.9f, Noon));
            Assert.True(r.May("shrine", 240f, Noon));
            Assert.True(r.May("mill", 60f, Noon));
        }

        [Fact]
        public void AnotherKindBetweenLetsItSpeakAgain()
        {
            var r = new MeetingRules();
            r.Told("shrine", 0f);
            r.Told("mill", 50f);
            Assert.True(r.May("shrine", 90f, Noon));      // 40 s after the mill, and the mill came last
        }

        [Fact]
        public void AMuchRarerThingSpeaksOverALesserOneAfterFifteenSeconds()
        {
            var r = new MeetingRules();
            r.Told("herbs", 100f);                                   // weight 1
            Assert.False(r.May("inn", 114.9f, Noon));                // 8, but not yet 15 s
            Assert.True(r.May("inn", 115f, Noon));
            Assert.False(r.May("boundary_stone", 115f, Noon));       // 3, not 3 above 1
            Assert.True(r.May("shrine", 115f, Noon));                // 4: exactly 3 above
            r.Told("inn", 115f);
            Assert.False(r.May("mill", 130f, Noon));                 // 6 is not 3 above 8
            Assert.True(r.May("mill", 155f, Noon));                  // the gap has passed
        }

        [Fact]
        public void TheKindsThatAlreadySpeakHaveAWeight()
        {
            foreach (string kind in new[] { "tale", "place:ruin", "work:field", "wayside:cart", "fishing", "herbs", "inn" })
                Assert.True(MeetingRules.Weight(kind) > 0, kind);
            Assert.True(MeetingRules.Weight("tale") > MeetingRules.Weight("wayside:cart"));
        }

        [Fact]
        public void DangerAndTalkAreNeverHeldBackAndDoNotHoldBackTheNext()
        {
            var r = new MeetingRules();
            r.Told("shrine", 100f);
            foreach (string kind in new[] { "ambush", "wolves", "alarm", "talk" }) Assert.True(r.May(kind, 101f, Noon));
            r.Told("ambush", 101f);
            Assert.Equal(100f, r.LastAt);                 // the ambush did not move the gap
            Assert.True(r.May("mill", 140f, Noon));
        }

        [Fact]
        public void NightIsFromNineToFive()
        {
            Assert.False(MeetingRules.IsNight(20.99f));
            Assert.True(MeetingRules.IsNight(21f));
            Assert.True(MeetingRules.IsNight(0f));
            Assert.True(MeetingRules.IsNight(4.99f));
            Assert.False(MeetingRules.IsNight(5f));
        }

        [Fact]
        public void TheRarerThingSpeaksWhenTwoCould()
        {
            Assert.Equal(2, MeetingRules.Best(new List<string> { "field", "shrine", "inn", "mill" }));
            Assert.Equal(0, MeetingRules.Best(new List<string> { "shrine", "farmstead" }));   // alike: the first
            Assert.Equal(-1, MeetingRules.Best(new List<string>()));
            Assert.Equal(0, MeetingRules.Weight("nothing known"));
        }

        [Fact]
        public void EveryPlaceKindInTheTableHasATellingRange()
        {
            foreach (string kind in new[] { "farmstead", "hamlet", "deserted_hamlet", "mill", "inn", "shrine", "gallows", "boundary_stone", "ford", "bridge",
                                            "crossroads", "holloway", "pasture", "wood", "field", "alehouse", "windmill", "smithy", "cross" })
                Assert.True(MeetingRules.Tell(kind) >= 40f && MeetingRules.Tell(kind) <= 250f, kind);
            Assert.Equal(0f, MeetingRules.Tell("nonsense"));
            Assert.Equal(0f, MeetingRules.Tell("lurk"));          // it is for an ambush
            Assert.Equal(0f, MeetingRules.Tell(null));
            Assert.True(MeetingRules.Tell("inn") > MeetingRules.Tell("shrine"));
        }

        [Fact]
        public void ARideAtACanterSpacesThemAndOnlyAMuchRarerThingComesSooner()
        {
            // 24 places of 6 kinds in turn, one every 30 s. Run 2026-11-22's slot failed an older form of this test (every gap 40 s or more):
            // a mill told 30 s after a field is the rule as meant, since it is 3 or more heavier and 15 s have passed.
            var r = new MeetingRules();
            string[] kinds = { "farmstead", "shrine", "field", "mill", "pasture", "gallows" };
            var told = new List<(float At, string Kind)>();
            for (int i = 0; i < 24; i++)
            {
                float t = i * 30f;
                string kind = kinds[i % kinds.Length];
                if (!r.May(kind, t, Noon)) continue;
                r.Told(kind, t);
                told.Add((t, kind));
            }
            Assert.InRange(told.Count, 10, 24);
            Assert.Equal((0f, "farmstead"), told[0]);
            Assert.Equal((60f, "field"), told[1]);
            Assert.Equal((90f, "mill"), told[2]);
            for (int i = 1; i < told.Count; i++)
            {
                float gap = told[i].At - told[i - 1].At;
                string kind = told[i].Kind, before = told[i - 1].Kind;
                Assert.NotEqual(before, kind);
                Assert.True(gap <= 120f, $"{gap} s before {kind}");
                if (gap >= MeetingRules.GapDay) continue;
                Assert.True(gap >= MeetingRules.GapOver, $"{gap} s before {kind}");
                Assert.True(MeetingRules.Weight(kind) >= MeetingRules.Weight(before) + MeetingRules.Over, $"{kind} {gap} s after {before} is not much rarer");
            }
        }

        [Fact]
        public void ResetForgetsTheLast()
        {
            var r = new MeetingRules();
            r.Told("shrine", 100f);
            r.Reset();
            Assert.True(r.May("shrine", 101f, Noon));
            Assert.Equal("", r.LastKind);
        }
    }
}
