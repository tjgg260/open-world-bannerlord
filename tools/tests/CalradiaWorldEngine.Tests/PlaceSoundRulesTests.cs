using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Audio;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-94 place sounds (Gameplay/Audio/PlaceSoundRules.cs; tools/design/VALLEY_SOUND_TALK.md): every event is one the game names, who
    /// plays what and when, how near, how many at once, how often, and that a place in the table stays silent when it should.</summary>
    public class PlaceSoundRulesTests
    {
        private static string Fixture(string name) =>
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures", name));

        private static SoundContext Day(float hour = 12f, bool warm = true, bool wet = false, bool dark = false) =>
            new SoundContext { Hour = hour, Warm = warm, Wet = wet, Dark = dark };

        private static SoundPlace P(string id, string kind, float x, float y, string fate = "", float households = float.NaN) =>
            new SoundPlace { Id = id, Kind = kind, X = x, Y = y, Fate = fate, Households = households };

        private static PlaceSoundPlan Plan(params SoundPlace[] places)
        {
            var plan = new PlaceSoundPlan(7);
            plan.SetPlaces(places);
            return plan;
        }

        private static List<PlaceWant> Loops(PlaceSoundPlan plan, float px, float py, SoundContext c, ICollection<string> alive = null)
        {
            var into = new List<PlaceWant>();
            plan.Loops(px, py, c, alive ?? new HashSet<string>(), into);
            return into;
        }

        [Fact]
        public void EveryEventIsOneTheGameNames()
        {
            var known = new HashSet<string>(File.ReadAllLines(Fixture("native_sound_events.txt")).Where(l => l.StartsWith("event:/")));
            Assert.True(known.Count > 500, $"{known.Count} native names in the fixture");
            foreach (PlaceSoundSpec s in PlaceSoundTable.All.Concat(new[] { PlaceSoundTable.Flock }))
                Assert.True(known.Contains(s.Event), $"{s.Id}: the game never names {s.Event}");
        }

        [Fact]
        public void TheTableIsWellFormed()
        {
            foreach (PlaceSoundSpec s in PlaceSoundTable.All)
            {
                Assert.InRange(s.FromHour, 0f, 24f);
                Assert.InRange(s.ToHour, 0f, 24f);
                Assert.True(s.Reach >= 20f && s.Reach <= 160f, $"{s.Id}: reach {s.Reach}");
                if (s.Mode == PlaceSoundMode.Accent) Assert.True(s.MinGap > 0f && s.MaxGap >= s.MinGap, $"{s.Id}: gaps {s.MinGap}-{s.MaxGap}");
                Assert.True(s.Share >= 1);
            }
            Assert.Equal(PlaceSoundTable.All.Select(s => s.Kind + s.Event).Count(), PlaceSoundTable.All.Select(s => s.Kind + s.Event).Distinct().Count());
        }

        [Fact]
        public void HoursIncludingThoseThatWrapMidnight()
        {
            PlaceSoundSpec inn = PlaceSoundTable.For("inn").Single();
            Assert.True(inn.HourFits(23f));
            Assert.True(inn.HourFits(0.5f));
            Assert.False(inn.HourFits(1.5f));
            Assert.False(inn.HourFits(8f));
            Assert.True(inn.HourFits(11f));
            PlaceSoundPlan plan = Plan(P("i", "inn", 10, 0), P("a", "alehouse", 10, 5));
            Assert.Single(Loops(plan, 0, 0, Day(12f)));                     // the inn only: an alehouse opens at 15
            Assert.Equal(2, Loops(plan, 0, 0, Day(20f)).Count);
            Assert.Empty(Loops(plan, 0, 0, Day(6f)));
            Assert.Single(Loops(plan, 0, 0, Day(23.5f)));                    // the inn at the small hours; the alehouse is shut
        }

        [Fact]
        public void MillsRunByDayOnly()
        {
            PlaceSoundPlan plan = Plan(P("w", "windmill", 30, 0, households: 300), P("m", "mill", 0, 30, households: 200));
            Assert.Equal(2, Loops(plan, 0, 0, Day(10f)).Count);
            Assert.Empty(Loops(plan, 0, 0, Day(21f)));
            Assert.Empty(Loops(plan, 0, 0, Day(4f)));
            Assert.Equal("event:/mission/ambient/detail/building/windmill", Loops(plan, 0, 0, Day(10f)).First(w => w.Place.Id == "w").Spec.Event);
        }

        [Fact]
        public void BeesAreForTheWarmDryDaylightAndOnlyAThirdOfTheFarms()
        {
            PlaceSoundSpec hive = PlaceSoundTable.For("farmstead").First(s => s.Event.EndsWith("beehive"));
            var farms = Enumerable.Range(0, 90).Select(i => P("lp_farmstead_" + i, "farmstead", 5, 5, "lived_in", 1)).ToArray();
            // the share is a fixed choice by the farm's id (about 1 in 3), not a roll
            int keep = farms.Count(f => PlaceSoundTable.InShare(hive, f.Id));
            Assert.InRange(keep, 15, 45);
            Assert.Equal(keep, farms.Count(f => PlaceSoundTable.InShare(hive, f.Id)));
            // all 90 at one spot: never more than the loop budget, and every loop is a hive of a farm in the share
            List<PlaceWant> there = Loops(Plan(farms), 5, 5, Day(10f));
            Assert.Equal(PlaceSoundPlan.MaxLoops, there.Count);
            Assert.All(there, w => Assert.True(PlaceSoundTable.InShare(hive, w.Place.Id)));
            SoundPlace one = farms.First(f => PlaceSoundTable.InShare(hive, f.Id));
            PlaceSoundPlan p1 = Plan(one);
            Assert.Single(Loops(p1, one.X, one.Y, Day(10f)));
            Assert.Empty(Loops(p1, one.X, one.Y, Day(10f, warm: false)));      // winter
            Assert.Empty(Loops(p1, one.X, one.Y, Day(10f, wet: true)));        // rain
            Assert.Empty(Loops(p1, one.X, one.Y, Day(10f, dark: true)));       // dark
            Assert.Empty(Loops(p1, one.X, one.Y, Day(19f)));                   // evening
        }

        [Fact]
        public void OnlyPlacesWithPeopleHaveTheirAnimals()
        {
            SoundPlace lived = P("f1", "farmstead", 0, 0, "lived_in", 1);
            SoundPlace empty = P("f2", "farmstead", 0, 0, "", float.NaN);
            SoundPlace left = P("f3", "farmstead", 0, 0, "deserted", 2);
            Assert.True(lived.Lived);
            Assert.False(empty.Lived);
            Assert.False(left.Lived);                        // a deserted place with households on its row is still empty
            var heard = new HashSet<string>();
            foreach (SoundPlace p in new[] { lived, empty, left })
            {
                PlaceSoundPlan plan = Plan(p);
                for (float t = 0; t < 4000f; t += 2f)
                    if (plan.NextAccent(0, 0, Day(12f), t, out PlaceWant w)) heard.Add(w.Place.Id);
            }
            Assert.Contains("f1", heard);
            Assert.DoesNotContain("f2", heard);
            Assert.DoesNotContain("f3", heard);
        }

        [Fact]
        public void DesertedHoldingsGetACrowByDayNotAtNightOrInRain()
        {
            SoundPlace d = P("d1", "deserted", 0, 0, "deserted");
            SoundPlace d2 = P("d2", "deserted_hamlet", 0, 0, "deserted", 3);
            Assert.True(d.Deserted && d2.Deserted);
            int day = 0, night = 0, rain = 0;
            foreach (SoundPlace p in new[] { d, d2 })
            {
                var plan = Plan(p);
                for (float t = 0; t < 3000f; t += 2f)
                {
                    if (plan.NextAccent(0, 0, Day(12f), t, out PlaceWant a)) day++;
                    if (plan.NextAccent(0, 0, Day(23f), t, out PlaceWant b)) night++;
                    if (plan.NextAccent(0, 0, Day(12f, wet: true), t, out PlaceWant r)) rain++;
                }
            }
            Assert.True(day > 5, $"{day} crows by day");
            Assert.Equal(0, night);
            Assert.Equal(0, rain);
        }

        [Fact]
        public void PlacesWithNothingToSayAreNotKept()
        {
            PlaceSoundPlan plan = Plan(P("c", "cross", 1, 1), P("l", "lurk", 2, 2), P("x", "castle", 3, 3), P("w", "windmill", 4, 4, households: 5));
            Assert.Equal(1, plan.Sounding);
            Assert.Equal(1, plan.PlaceCount);
        }

        [Fact]
        public void LoopsComeNearestFirstAtMostThreeWithinReach()
        {
            var places = new[]
            {
                P("w1", "windmill", 70, 0), P("w2", "windmill", 20, 0), P("w3", "windmill", 40, 0), P("w4", "windmill", 55, 0),
                P("far", "windmill", 200, 0), P("m", "mill", 10, 0),
            };
            List<PlaceWant> loops = Loops(Plan(places), 0, 0, Day(10f));
            Assert.Equal(3, loops.Count);
            Assert.Equal(new[] { "m", "w2", "w3" }, loops.Select(l => l.Place.Id).ToArray());
            Assert.True(loops.Select(l => l.Distance).SequenceEqual(loops.Select(l => l.Distance).OrderBy(d => d)));
            Assert.DoesNotContain(loops, l => l.Place.Id == "far");
        }

        [Fact]
        public void ALoopAlreadyOnIsKeptPastItsReachButNotStartedThere()
        {
            PlaceSoundPlan plan = Plan(P("w", "windmill", 170, 0));   // windmill reach 150, stops beyond 195
            Assert.Empty(Loops(plan, 0, 0, Day(10f)));                                               // 170 m: not started
            // the key of the windmill's loop is its place id and the spec's id
            var alive = new HashSet<string> { "w|" + PlaceSoundTable.For("windmill")[0].Id };
            Assert.Single(Loops(plan, 0, 0, Day(10f), alive));                                       // already on: kept at 170 m
            Assert.Empty(Loops(plan, -40, 0, Day(10f), alive));                                      // 210 m: let go
        }

        [Fact]
        public void AnAccentIsNotAtOnceAndKeepsItsGaps()
        {
            SoundPlace f = P("f", "farmstead", 0, 0, "lived_in", 1);
            var plan = Plan(f);
            Assert.False(plan.NextAccent(0, 0, Day(12f), 0f, out _));     // first heard: a random part of a gap away
            var times = new List<float>();
            for (float t = 2f; t < 1500f; t += 2f)
                if (plan.NextAccent(0, 0, Day(12f), t, out PlaceWant w)) times.Add(t);
            Assert.True(times.Count >= 8, $"{times.Count} accents in 25 minutes at one farm");
            Assert.True(times.Count <= 60);
            for (int i = 1; i < times.Count; i++) Assert.True(times[i] - times[i - 1] >= PlaceSoundPlan.AccentGap - 0.01f, "the overall gap");
        }

        [Fact]
        public void AccentsPickTheNearestAndOnlyWithinReach()
        {
            var plan = Plan(P("near", "hamlet", 20, 0, "lived_in", 4), P("far", "hamlet", 150, 0, "lived_in", 4), P("mid", "hamlet", 40, 0, "lived_in", 4));
            var heard = new Dictionary<string, int>();
            for (float t = 0; t < 2400f; t += 2f)
                if (plan.NextAccent(0, 0, Day(12f), t, out PlaceWant w)) heard[w.Place.Id] = heard.TryGetValue(w.Place.Id, out int n) ? n + 1 : 1;
            Assert.True(heard.ContainsKey("near") && heard.ContainsKey("mid"), "heard: " + string.Join(", ", heard.Select(kv => kv.Key + " " + kv.Value)));
            Assert.False(heard.ContainsKey("far"));   // 150 m is beyond a hamlet's 90-120 m
        }

        [Fact]
        public void NothingFiresWithNoPlacesOrTheWrongHour()
        {
            Assert.False(Plan().NextAccent(0, 0, Day(12f), 100f, out _));
            var plan = Plan(P("f", "farmstead", 0, 0, "lived_in", 1));
            int n = 0;
            for (float t = 0; t < 2000f; t += 2f)
            {
                if (plan.NextAccent(0, 0, Day(12f, wet: true), t, out _)) n++;   // rain: the animals keep in
            }
            Assert.Equal(0, n);
        }

        [Fact]
        public void ThePlanCostsMicrosecondsForTheValleysWholeTable()
        {
            // The valley's 731 places in kinds' real proportions (R-94, relay: the sound must stay under 0.5 ms a frame; PlaceSounds runs the plan every 2 s).
            var kinds = new[] { "inn", "alehouse", "mill", "windmill", "farmstead", "hamlet", "cottage", "cottage", "cottage", "deserted", "cross", "lurk" };
            var rng = new Random(5);
            var places = new List<SoundPlace>();
            for (int i = 0; i < 731; i++) places.Add(P("p" + i, kinds[i % kinds.Length], (float)rng.NextDouble() * 6000f, (float)rng.NextDouble() * 6000f, i % 7 == 0 ? "deserted" : "lived_in", 3));
            PlaceSoundPlan plan = Plan(places.ToArray());
            var into = new List<PlaceWant>(16);
            // warm up, then time 2000 calls of both halves of an update at positions along a ride
            for (int i = 0; i < 200; i++) { plan.Loops(i * 10f, 3000f, Day(15f), null, into); plan.NextAccent(i * 10f, 3000f, Day(15f), i * 2f, out _); }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int calls = 2000;
            for (int i = 0; i < calls; i++)
            {
                float x = (i * 3f) % 6000f;
                plan.Loops(x, 3000f, Day(15f), null, into);
                plan.NextAccent(x, 3000f, Day(15f), 1000f + i * 2f, out _);
            }
            sw.Stop();
            double perCallMs = sw.Elapsed.TotalMilliseconds / calls;
            // an update is one call every 2 s (~120 frames): even 2 ms a call is 0.017 ms a frame, far below the 0.5 ms bar; the bound is loose so a busy machine cannot fail it
            Assert.True(perCallMs < 2.0, $"one update of the plan took {perCallMs:F4} ms for {plan.PlaceCount} places that can sound");
        }

        [Fact]
        public void TheGateNamesWhyTheSoundsAreClosed()
        {
            Assert.Null(PlaceSoundGate.Reason(true, true, true, false, false, false));
            Assert.Equal("switch off", PlaceSoundGate.Reason(false, true, true, false, false, false));
            Assert.Equal("no player agent", PlaceSoundGate.Reason(true, false, true, false, false, false));
            Assert.Equal("no campaign", PlaceSoundGate.Reason(true, true, false, false, false, false));
            Assert.Equal("the player is inside an interior", PlaceSoundGate.Reason(true, true, true, true, true, true));   // batch 4: stuck in a pocket after the tavern word            Assert.Equal("a player fight is on", PlaceSoundGate.Reason(true, true, true, false, true, true));
            Assert.Equal("a player fight is on", PlaceSoundGate.Reason(true, true, true, false, true, true));
            Assert.Equal("at sea", PlaceSoundGate.Reason(true, true, true, false, false, true));
        }

        [Fact]
        public void AFlocksBleatHasItsOwnTimerAndReach()
        {
            var plan = new PlaceSoundPlan(3);
            Assert.False(plan.FlockDue("v1", 30f, Day(12f), 0f));             // first sight: a delay
            int bleats = 0;
            for (float t = 2f; t < 600f; t += 2f) if (plan.FlockDue("v1", 30f, Day(12f), t)) bleats++;
            Assert.InRange(bleats, 8, 40);
            var other = new PlaceSoundPlan(3);
            other.FlockDue("v2", 130f, Day(12f), 0f);
            for (float t = 2f; t < 600f; t += 2f) Assert.False(other.FlockDue("v2", 130f, Day(12f), t), "out of reach");
            var night = new PlaceSoundPlan(3);
            night.FlockDue("v3", 20f, Day(22f), 0f);
            for (float t = 2f; t < 600f; t += 2f) Assert.False(night.FlockDue("v3", 20f, Day(22f), t), "the flock is in the fold");
        }
    }
}
