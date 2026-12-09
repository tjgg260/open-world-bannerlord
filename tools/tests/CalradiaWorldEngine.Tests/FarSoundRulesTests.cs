using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Audio;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-149 far sounds (Gameplay/Audio/FarSoundRules.cs; tools/design/FAR_SOUNDS.md): every event is one the game names; who makes what;
    /// bells and the gate at their hours only, once; the forge and woodcutting in working hours from the nearest source; dogs once per approach;
    /// the stand-in distance keeps the way and grows nearer as the player does; a rise muffles but never silences.</summary>
    public class FarSoundRulesTests
    {
        private static string Fixture(string name) =>
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures", name));

        private static FarSource Town(string id, float x, float y) => new FarSource { Id = id, X = x, Y = y, Town = true };
        private static FarSource Castle(string id, float x, float y) => new FarSource { Id = id, X = x, Y = y, Castle = true };
        private static FarSource Village(string id, float x, float y, bool smithy = false, bool timber = false, bool ruined = false) =>
            new FarSource { Id = id, X = x, Y = y, Village = true, Smithy = smithy, Timber = timber, Ruined = ruined };

        private static FarSoundPlan Plan(params FarSource[] s)
        {
            var p = new FarSoundPlan(3);
            p.SetSources(s);
            return p;
        }

        private static FarContext At(float hour, bool wet = false) => new FarContext { Hour = hour, Wet = wet };

        /// <summary>Ticks once a second from <paramref name="from"/> for <paramref name="seconds"/>, the hour advancing by <paramref name="hoursPerSecond"/>.</summary>
        private static List<FarWant> Run(FarSoundPlan p, float px, float py, float hour, float seconds, float hoursPerSecond = 0f, bool wet = false, int alive = 0)
        {
            var got = new List<FarWant>();
            for (float t = 0; t < seconds; t += 1f)
            {
                float h = (hour + t * hoursPerSecond) % 24f;
                if (p.Next(px, py, At(h, wet), t, alive, out FarWant w)) got.Add(w);
            }
            return got;
        }

        [Fact]
        public void EveryEventIsOneTheGameNames()
        {
            var known = new HashSet<string>(File.ReadAllLines(Fixture("native_sound_events.txt")).Where(l => l.StartsWith("event:/")));
            foreach (FarSoundSpec s in FarSoundTable.All)
                foreach (string e in s.Events)
                    Assert.True(known.Contains(e), $"{s.Kind}: the game never names {e}");
        }

        [Fact]
        public void WhoMakesWhat()
        {
            FarSource t = Town("town_V1", 0, 0), c = Castle("castle_V1", 0, 0);
            Assert.True(FarSoundTable.Makes(t, FarKind.Bell) && FarSoundTable.Makes(t, FarKind.Forge) && FarSoundTable.Makes(t, FarKind.GateCall));
            Assert.False(FarSoundTable.Makes(t, FarKind.Dogs) || FarSoundTable.Makes(t, FarKind.Woodcut));
            Assert.True(FarSoundTable.Makes(c, FarKind.Bell) && FarSoundTable.Makes(c, FarKind.GateCall));
            Assert.False(FarSoundTable.Makes(c, FarKind.Forge));
            Assert.True(FarSoundTable.Makes(Village("v", 0, 0), FarKind.Dogs));
            Assert.False(FarSoundTable.Makes(Village("v", 0, 0), FarKind.Forge));
            Assert.True(FarSoundTable.Makes(Village("v", 0, 0, smithy: true), FarKind.Forge));
            Assert.True(FarSoundTable.Makes(Village("v", 0, 0, timber: true), FarKind.Woodcut));
            // A raided village: the dogs only; no bell, no forge.
            FarSource r = Village("v", 0, 0, smithy: true, ruined: true);
            Assert.True(FarSoundTable.Makes(r, FarKind.Dogs));
            Assert.False(FarSoundTable.Makes(r, FarKind.Forge) || FarSoundTable.Makes(r, FarKind.Bell));
            // About half the villages have a chapel bell, fixed by id.
            int bells = Enumerable.Range(0, 200).Count(i => FarSoundTable.Makes(Village("village_" + i, 0, 0), FarKind.Bell));
            Assert.InRange(bells, 70, 130);
            Assert.Equal(FarSoundTable.Makes(Village("village_7", 0, 0), FarKind.Bell), FarSoundTable.Makes(Village("village_7", 5, 5), FarKind.Bell));
        }

        [Fact]
        public void CrossedFindsTheHourOnceAndWrapsMidnight()
        {
            Assert.True(FarSoundTable.Crossed(11.9f, 12.05f, FarSoundTable.BellHours, out float h));
            Assert.Equal(12f, h);
            Assert.False(FarSoundTable.Crossed(12.05f, 12.2f, FarSoundTable.BellHours, out _));
            Assert.False(FarSoundTable.Crossed(float.NaN, 12f, FarSoundTable.BellHours, out _));
            Assert.True(FarSoundTable.Crossed(23.5f, 6.5f, FarSoundTable.BellHours, out h));   // a long sleep over midnight to dawn
            Assert.Equal(6f, h);
            Assert.False(FarSoundTable.Crossed(19f, 5f, FarSoundTable.BellHours, out _));
        }

        [Fact]
        public void TheBellRingsOnceAtTheHourAfterItsDelay()
        {
            FarSoundPlan p = Plan(Town("town_V1", 500, 0));
            // 11:58 to past noon over two minutes of play (an hour a minute).
            List<FarWant> got = Run(p, 0, 0, 11.97f, 120f, 1f / 60f).Where(w => w.Spec.Kind == FarKind.Bell).ToList();
            Assert.Single(got);
            Assert.Equal("event:/mission/ambient/detail/distant_bells", got[0].Event);
            Assert.Equal(500f, got[0].Distance, 1);
        }

        [Fact]
        public void NoBellOutOfReachOrBetweenHours()
        {
            Assert.DoesNotContain(Run(Plan(Town("town_V1", 900, 0)), 0, 0, 11.97f, 120f, 1f / 60f), w => w.Spec.Kind == FarKind.Bell);
            Assert.DoesNotContain(Run(Plan(Town("town_V1", 300, 0)), 0, 0, 13.1f, 120f, 1f / 60f), w => w.Spec.Kind == FarKind.Bell);
        }

        [Fact]
        public void TheNearestTownRingsNotBoth()
        {
            FarSoundPlan p = Plan(Town("town_far", 700, 0), Town("town_near", -300, 0));
            List<FarWant> bells = Run(p, 0, 0, 11.97f, 120f, 1f / 60f).Where(w => w.Spec.Kind == FarKind.Bell).ToList();
            Assert.Single(bells);
            Assert.Equal("town_near", bells[0].Source.Id);
        }

        [Fact]
        public void TheGateCallsAtDuskFromACastle()
        {
            FarSoundPlan p = Plan(Castle("castle_V1", 0, 600));
            List<FarWant> got = Run(p, 0, 0, 19.97f, 120f, 1f / 60f);
            Assert.Single(got, w => w.Spec.Kind == FarKind.GateCall);
            Assert.Equal("event:/mission/ambient/detail/warning_bells", got.First(w => w.Spec.Kind == FarKind.GateCall).Event);
        }

        [Fact]
        public void TheForgeWorksByDayOnlyAndFromTheNearest()
        {
            FarSoundPlan p = Plan(Village("smiths", 300, 0, smithy: true), Town("town_V1", 380, 0));
            List<FarWant> day = Run(p, 0, 0, 10f, 120f).Where(w => w.Spec.Kind == FarKind.Forge).ToList();
            Assert.InRange(day.Count, 5, 30);
            Assert.All(day, w => Assert.Equal("smiths", w.Source.Id));
            Assert.All(day, w => Assert.StartsWith("event:/mission/movement/foley/blacksmith/", w.Event));
            Assert.Empty(Run(Plan(Village("smiths", 300, 0, smithy: true)), 0, 0, 21f, 120f).Where(w => w.Spec.Kind == FarKind.Forge));
        }

        [Fact]
        public void WoodcuttingStopsInTheRain()
        {
            Assert.NotEmpty(Run(Plan(Village("wood", 200, 0, timber: true)), 0, 0, 10f, 120f).Where(w => w.Spec.Kind == FarKind.Woodcut));
            Assert.Empty(Run(Plan(Village("wood", 200, 0, timber: true)), 0, 0, 10f, 120f, wet: true).Where(w => w.Spec.Kind == FarKind.Woodcut));
        }

        [Fact]
        public void DogsBarkOncePerApproach()
        {
            FarSoundPlan p = Plan(Village("v", 0, 0));
            var heard = new List<FarWant>();
            float t = 0;
            void Walk(float fromX, float toX)
            {
                for (float x = fromX; fromX < toX ? x <= toX : x >= toX; x += fromX < toX ? 10f : -10f, t += 1f)
                    if (p.Next(x, 0, At(14f), t, 0, out FarWant w) && w.Spec.Kind == FarKind.Dogs) heard.Add(w);
            }
            Walk(-700, -50);    // in: one bark
            Assert.Single(heard);
            Assert.InRange(heard[0].Distance, 280f, 300f);
            Walk(-50, -350);    // out, not far enough to re-arm (300 x 1.6 = 480)
            Walk(-350, -50);    // back in: no second bark
            Assert.Single(heard);
            Walk(-50, -600);    // away past 480: re-armed
            Walk(-600, -50);
            Assert.Equal(2, heard.Count);
        }

        [Fact]
        public void NoMoreThanTwoAliveButABellIsNotHeldBack()
        {
            FarSoundPlan busy = Plan(Village("smiths", 100, 0, smithy: true), Town("town_V1", 200, 0));
            Assert.DoesNotContain(Run(busy, 0, 0, 10f, 120f, alive: 2), w => w.Spec.Kind == FarKind.Forge);
            Assert.Contains(Run(Plan(Town("town_V1", 200, 0)), 0, 0, 11.97f, 120f, 1f / 60f, alive: 2), w => w.Spec.Kind == FarKind.Bell);
        }

        [Fact]
        public void TheStandInKeepsCloseSoundsAndGrowsNearerAsYouDo()
        {
            FarSoundSpec bell = FarSoundTable.Bell;
            Assert.Equal(10f, FarSoundTable.Proxy(bell, 10f));
            Assert.Equal(bell.ProxyFar, FarSoundTable.Proxy(bell, bell.Reach));
            float last = float.MaxValue;
            for (float d = bell.Reach; d >= 0; d -= 50f)
            {
                float p = FarSoundTable.Proxy(bell, d);
                Assert.True(p <= last && p <= d + 0.01f && p <= bell.ProxyFar, $"{d} m -> {p}");
                last = p;
            }
        }

        [Fact]
        public void ARiseMufflesButNeverSilences()
        {
            Assert.Equal(0f, FarSoundTable.Blocked(new[] { 100f, 100f, 100f, 100f }));
            Assert.Equal(0f, FarSoundTable.Blocked(new[] { 100f, 90f, 80f, 70f }));   // a valley between: open
            Assert.Equal(20f, FarSoundTable.Blocked(new[] { 100f, 120f, 100f }), 3);
            FarSoundSpec bell = FarSoundTable.Bell;
            Assert.Equal(40f, FarSoundTable.Muffled(bell, 40f, 0.5f));
            Assert.Equal(60f, FarSoundTable.Muffled(bell, 40f, 25f), 3);
            Assert.True(FarSoundTable.Muffled(bell, bell.ProxyFar, 50f) <= bell.ProxyFar * 1.25f + 0.01f);
        }

        [Fact]
        public void RingDelaysDifferAndStayUnderHalfAMinute()
        {
            var ds = Enumerable.Range(0, 40).Select(i => FarSoundPlan.RingDelay("town_" + i)).ToList();
            Assert.All(ds, d => Assert.InRange(d, 0f, 30f));
            Assert.True(ds.Distinct().Count() > 10);
        }
    }
}
