using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Party;
using Xunit;
using Kind = CalradiaWorldEngine.Gameplay.Party.MarchRules.Kind;
using Pace = CalradiaWorldEngine.Gameplay.Party.MarchRules.Pace;
using Tired = CalradiaWorldEngine.Gameplay.Party.MarchRules.Tired;
using Who = CalradiaWorldEngine.Gameplay.Party.MarchRules.Who;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-89, tools/design/ARMY_MOVEMENT_TERRAIN.md 4.12 (march_gait_world) and 4.13 (march_paces): the offline tests the doc
    /// lists, on MarchRules (no game types).
    /// </summary>
    public class MarchRulesTests
    {
        private const float Dt = 0.5f;   // PartyPresence's update

        // ------------------------------------------------------------------ 4.12: the gait

        [Theory]
        [InlineData(100, 0, false, false, Kind.Foot, 1.3f)]
        [InlineData(100, 50, false, false, Kind.Foot, 1.3f)]     // mixed: the foot's pace
        [InlineData(100, 89, false, false, Kind.Foot, 1.3f)]     // 11 % on foot
        [InlineData(100, 90, false, false, Kind.Mounted, 1.7f)]  // 10 % on foot: riders
        [InlineData(40, 40, false, false, Kind.Mounted, 1.7f)]
        [InlineData(40, 40, true, false, Kind.Carts, 1.0f)]
        [InlineData(30, 30, false, true, Kind.Camels, 1.2f)]
        [InlineData(0, 0, false, false, Kind.Foot, 1.3f)]
        public void Gait_by_kind(int men, int riders, bool carts, bool camels, Kind kind, float gait)
        {
            Assert.Equal(kind, MarchRules.KindOf(men, riders, carts, camels));
            Assert.Equal(gait, MarchRules.Gait(kind));
        }

        [Fact]
        public void Tobler_slows_a_climb_and_never_speeds_a_walk()
        {
            Assert.Equal(1f, MarchRules.Tobler(0f), 2);
            Assert.Equal(1f, MarchRules.Tobler(-0.05f), 3);
            Assert.InRange(MarchRules.Tobler(0.2f), 0.45f, 0.55f);   // a 20 % hill: about half
            Assert.Equal(0.45f, MarchRules.Tobler(1f), 3);
            for (float g = -1f; g <= 1f; g += 0.01f) Assert.InRange(MarchRules.Tobler(g), 0.45f, 1f);
            Assert.Equal(1f, MarchRules.Tobler(float.NaN));
        }

        /// <summary>Runs a host for a time; returns the metres its head walked, the worst gap, and its halts' lengths.</summary>
        private static (float Walked, float WorstGap, List<float> Halts, float WalkingSpeedMean) RunWalk(float campaign, float gait, float seconds, int seed = 1, Func<float, float> campaignAt = null)
        {
            MarchRules.Spell s = MarchRules.Start(seed);
            float walked = 0f, worst = 0f, halt = 0f, walkTime = 0f, walkDist = 0f;
            var halts = new List<float>();
            for (float t = 0f; t < seconds; t += Dt)
            {
                float c = campaignAt != null ? campaignAt(t) : campaign;
                float v = MarchRules.StepWalk(ref s, Dt, c, gait);
                Assert.True(s.Lead <= 0f, "the head leads the campaign position");
                walked += v * Dt;
                worst = Math.Max(worst, -s.Lead);
                if (v > 0.01f) { walkTime += Dt; walkDist += v * Dt; }
                if (v <= 0.01f && c > 0.01f) halt += Dt;
                else if (halt > 0f) { halts.Add(halt); halt = 0f; }
            }
            return (walked, worst, halts, walkTime > 0f ? walkDist / walkTime : 0f);
        }

        [Theory]
        [InlineData(0.3f)]
        [InlineData(0.45f)]
        [InlineData(0.63f)]   // 2,000 men
        [InlineData(0.8f)]    // 1,000 men
        [InlineData(0.99f)]
        [InlineData(1.14f)]   // 300 men
        [InlineData(1.3f)]
        public void The_head_averages_the_campaign_speed(float campaign)
        {
            // Ten minutes: the head is never more than the leash from where the campaign has the party...
            var r = RunWalk(campaign, 1.3f, 600f);
            Assert.InRange(r.Walked - campaign * 600f, -MarchRules.Leash, MarchRules.Leash);
            // ...and over an hour the average is the campaign's within 1 %.
            r = RunWalk(campaign, 1.3f, 3600f);
            Assert.InRange(r.Walked / 3600f, campaign * 0.99f - 0.013f, campaign * 1.01f + 0.013f);
        }

        [Theory]
        [InlineData(0.63f)]
        [InlineData(0.8f)]
        [InlineData(0.95f)]
        public void A_slow_host_walks_at_the_gait_and_halts(float campaign)
        {
            var r = RunWalk(campaign, 1.3f, 1800f);
            Assert.InRange(r.WalkingSpeedMean, 1.25f, 1.35f);   // the packed run's bar: walking men at 1.25-1.35, against the campaign's 0.63-0.95
            Assert.True(r.Halts.Count >= 3, $"{r.Halts.Count} halts in half an hour");
            // (the first halt may be cut by the phase it started in)
            Assert.All(r.Halts.Skip(1), h => Assert.True(h >= MarchRules.MinHalt, $"a halt of {h} s"));
        }

        [Fact]
        public void The_leash_holds_through_changes_of_speed()
        {
            var rng = new Random(89);
            for (int run = 0; run < 200; run++)
            {
                float[] speeds = Enumerable.Range(0, 40).Select(_ => rng.Next(5) == 0 ? 0f : rng.Next(8) == 0 ? (float)(rng.NextDouble() * 9.0) : (float)(rng.NextDouble() * 1.6)).ToArray();
                var r = RunWalk(0f, rng.Next(2) == 0 ? 1.3f : 1.7f, 1200f, run, t => speeds[(int)(t / 30f)]);
                Assert.True(r.WorstGap <= MarchRules.Leash, $"run {run}: the head fell {r.WorstGap} m behind");
            }
        }

        [Fact]
        public void A_fast_or_stopped_party_has_no_halts()
        {
            foreach (float campaign in new[] { 1.0f, 1.11f, 1.3f, 1.59f, 2.1f, 9f })
            {
                var r = RunWalk(campaign, 1.3f, 900f);
                Assert.Empty(r.Halts);
                Assert.InRange(r.WorstGap, 0f, MarchRules.HaltDepth + 0.01f);
            }
            // A party the campaign has stopped: its head walks up to it and stands.
            MarchRules.Spell s = new MarchRules.Spell { Lead = -30f, Moving = false };
            float t = 0f;
            for (; t < 60f && s.Lead < -0.01f; t += Dt) Assert.InRange(MarchRules.StepWalk(ref s, Dt, 0f, 1.3f), 0f, 1.3f);
            Assert.InRange(t, 22f, 25f);
            Assert.Equal(0f, MarchRules.StepWalk(ref s, Dt, 0f, 1.3f));
        }

        [Fact]
        public void Spells_never_run_where_a_halt_would_be_short()
        {
            for (float gait = 0.6f; gait <= 1.8f; gait += 0.05f)
            {
                float below = MarchRules.SpellsBelow(gait);
                Assert.True(MarchRules.HaltDepth / below >= MarchRules.MinHalt - 0.01f);
                Assert.True(below <= gait * 0.85f + 1e-4f);
            }
        }

        [Fact]
        public void Parties_start_out_of_step()
        {
            float[] phases = Enumerable.Range(1, 400).Select(MarchRules.Phase).ToArray();
            Assert.All(phases, p => Assert.InRange(p, 0f, 0.99999f));
            // Spread: every tenth of the cycle has its share, and neighbours in id are not in step.
            for (int b = 0; b < 10; b++) Assert.InRange(phases.Count(p => (int)(p * 10) == b), 15, 70);
            Assert.True(Enumerable.Range(0, 399).Count(i => Math.Abs(phases[i] - phases[i + 1]) < 0.02f) < 30);
        }

        [Fact]
        public void A_man_varies_by_five_per_cent_at_most()
        {
            float[] v = Enumerable.Range(0, 2000).Select(MarchRules.Vary).ToArray();
            Assert.All(v, x => Assert.InRange(x, 0.95f, 1.05f));
            Assert.True(v.Max() - v.Min() > 0.08f);
        }

        [Fact]
        public void A_man_keeps_station()
        {
            Assert.Equal(1.3f, MarchRules.ManLimit(1.3f, 1f, 0f, true), 3);
            Assert.True(MarchRules.ManLimit(1.3f, 1f, 3f, true) > 1.3f);
            Assert.True(MarchRules.ManLimit(1.3f, 1f, -3f, true) < 1.3f);
            Assert.Equal(MarchRules.BriskWalk, MarchRules.ManLimit(1.3f, 1f, 30f, true), 3);     // never a run to regain a place
            Assert.Equal(1.3f * 0.6f, MarchRules.ManLimit(1.3f, 1f, -30f, true), 3);             // never a stop while his place moves
            Assert.Equal(1.3f * 0.95f, MarchRules.ManLimit(1.3f, 0.95f, 5f, false), 3);         // walking up to a place that stands
            Assert.Equal(4.4f * 1.25f, MarchRules.ManLimit(4.4f, 1f, 30f, true), 3);             // a run keeps its own margin
            Assert.Equal(1.7f * 1.25f, MarchRules.ManLimit(1.7f, 1f, 30f, true), 3);             // riders at a walk too
        }

        [Fact]
        public void The_accordion_closes_from_the_head_and_opens_from_the_head()
        {
            // A column of 100 ranks at 2.2 m; the head halts.
            float[] back = Enumerable.Range(0, 100).Select(i => i * 2.2f).ToArray();
            float[] now = (float[])back.Clone();
            var stoppedAt = new float[100];
            for (int i = 0; i < 100; i++) stoppedAt[i] = -1f;
            for (float t = 0f; t < 120f; t += Dt)
            {
                for (int i = 0; i < 100; i++)
                {
                    float before = now[i];
                    now[i] = MarchRules.BackNow(now[i], back[i], false, 0f, 1.3f, Dt);
                    Assert.InRange(before - now[i], 0f, 1.3f * Dt + 1e-4f);   // he walks up at the gait at the most
                    if (stoppedAt[i] < 0f && now[i] <= back[i] * MarchRules.HaltSpacing + 1e-4f) stoppedAt[i] = t;
                }
            }
            for (int i = 1; i < 100; i++)
            {
                Assert.Equal(back[i] * MarchRules.HaltSpacing, now[i], 3);                     // halt spacing reached: ranks 1.5 m
                Assert.True(stoppedAt[i] >= stoppedAt[i - 1], "a rank stopped before the one ahead");
            }
            Assert.Equal(1.5f, now[1] - now[0], 3);
            Assert.True(stoppedAt[99] > stoppedAt[1] + 30f, "the tail stops last");
            // The head steps off at 1.3 m/s: each man stands until march spacing is back, the tail last.
            var startedAt = new float[100];
            for (int i = 0; i < 100; i++) startedAt[i] = -1f;
            for (float t = 0f; t < 120f; t += Dt)
            {
                for (int i = 0; i < 100; i++)
                {
                    now[i] = MarchRules.BackNow(now[i], back[i], true, 1.3f, 1.3f, Dt);
                    if (startedAt[i] < 0f && now[i] >= back[i] - 1e-4f) startedAt[i] = t;
                }
            }
            for (int i = 1; i < 100; i++)
            {
                Assert.Equal(back[i], now[i], 3);
                Assert.True(startedAt[i] >= startedAt[i - 1]);
            }
            Assert.True(startedAt[99] > startedAt[1] + 30f, "the tail starts last");
            // A new lay-out that moves his place: he is held between halt and march spacing of the new one.
            Assert.Equal(10f, MarchRules.BackNow(40f, 10f, true, 1.3f, 1.3f, Dt), 3);
            Assert.Equal(20f * MarchRules.HaltSpacing, MarchRules.BackNow(2f, 20f, false, 0f, 1.3f, Dt), 3);
            Assert.Equal(7f, MarchRules.BackNow(float.NaN, 7f, true, 0f, 1.3f, Dt), 3);
        }

        // ------------------------------------------------------------------ 4.13: the paces

        [Fact]
        public void The_pace_table()
        {
            Assert.Equal(1.3f, MarchRules.PaceSpeed(Pace.Walk, Kind.Foot), 3);
            Assert.Equal(1.7f, MarchRules.PaceSpeed(Pace.Walk, Kind.Mounted), 3);
            Assert.Equal(1.0f, MarchRules.PaceSpeed(Pace.Walk, Kind.Carts), 3);
            Assert.Equal(2.0f, MarchRules.PaceSpeed(Pace.Quick, Kind.Foot), 3);      // 1.8 with a jog at 2.8 one minute in five
            Assert.Equal(2.6f, MarchRules.PaceSpeed(Pace.Quick, Kind.Mounted), 3);   // walk 1.7 and trot 3.5, half and half
            Assert.Equal(1.2f, MarchRules.PaceSpeed(Pace.Quick, Kind.Carts), 3);     // carts cannot keep up
            Assert.Equal(4.4f, MarchRules.PaceSpeed(Pace.AllOut, Kind.Foot), 3);
            Assert.Equal(9f, MarchRules.PaceSpeed(Pace.AllOut, Kind.Mounted), 3);
            Assert.Equal(1.2f, MarchRules.PaceSpeed(Pace.AllOut, Kind.Carts), 3);    // none: carts are left
            Assert.Equal(MarchRules.CamelQuick, MarchRules.PaceSpeed(Pace.AllOut, Kind.Camels), 3);   // caravans never run
            Assert.Equal(5f, MarchRules.PaceSpeed(Pace.AllOut, Kind.Foot, 5f, 10f), 3);   // party_pursuit's own settings
            Assert.Equal(10f, MarchRules.PaceSpeed(Pace.AllOut, Kind.Mounted, 5f, 10f), 3);
        }

        [Theory]
        [InlineData(Kind.Foot, 1f)]
        [InlineData(Kind.Mounted, 1f)]
        [InlineData(Kind.Foot, 0.8f)]   // a laden host: every speed scaled by its burden
        public void A_quick_march_as_shown_averages_its_pace(Kind kind, float burden)
        {
            MarchRules.PaceSpeeds(Pace.Quick, kind, 4.4f, 9f, out float lo, out float hi, out float average, out float depth);
            lo *= burden; hi *= burden; average *= burden; depth *= burden;
            MarchRules.Spell s = MarchRules.Start(5);
            float walked = 0f, fast = 0f, worst = 0f;
            const float seconds = 3000f;
            for (float t = 0f; t < seconds; t += Dt)
            {
                float v = MarchRules.Step(ref s, Dt, average, lo, hi, depth, false);
                Assert.InRange(v, lo - 1e-3f, hi + 1e-3f);   // no halts: men move at the pace
                walked += v * Dt;
                if (v > (lo + hi) / 2f) fast += Dt;
                worst = Math.Max(worst, -s.Lead);
            }
            Assert.InRange(walked / seconds, average * 0.99f, average * 1.01f);
            Assert.InRange(fast / seconds, kind == Kind.Foot ? 0.17f : 0.45f, kind == Kind.Foot ? 0.23f : 0.55f);   // a jog one minute in five; trot half
            Assert.True(worst <= MarchRules.Leash);
        }

        [Fact]
        public void Burden_takes_out_size_and_riders_only()
        {
            // native: 4.6 x (200 / (200 + men))^0.4 x (1 + 0.3 x riders' share), then everything else.
            float Native(int men, float riders, float rest) => (float)(4.6 * Math.Pow(200.0 / (200 + men), 0.4) * (1 + 0.3 * riders) * rest);
            foreach (int men in new[] { 20, 100, 300, 1000, 2000 })
                foreach (float riders in new[] { 0f, 0.3f, 1f })
                {
                    Assert.Equal(1f, MarchRules.Burden(Native(men, riders, 1f), men, riders, 4.6f), 3);
                    Assert.Equal(0.75f, MarchRules.Burden(Native(men, riders, 0.75f), men, riders, 4.6f), 3);   // night
                }
            Assert.Equal(0.4f, MarchRules.Burden(0.1f, 100, 0f, 4.6f), 3);
            Assert.Equal(1.15f, MarchRules.Burden(50f, 100, 0f, 4.6f), 3);
            // The factor: a 1,000-man host's 0.8 m/s becomes the quick march's 2.0; a band already faster is not slowed.
            float units = 3.91f / 1.4f;   // (the reference party's 3.91 is 1.4 m/s)
            float host = Native(1000, 0f, 1f);
            Assert.Equal(2.0f, host * MarchRules.SpeedFactor(host, 2.0f, units) / units, 2);
            Assert.Equal(1f, MarchRules.SpeedFactor(8f, 2.0f, units));
        }

        [Fact]
        public void Tiredness_builds_from_the_third_hour_and_costs_from_level_three()
        {
            Tired t = Tired.None;
            Assert.True(t.Fresh);
            var levels = new List<int>();
            var costly = new List<bool>();
            for (int hour = 1; hour <= 6; hour++)
            {
                Assert.True(MarchRules.MayQuick(t, 100f, false));
                MarchRules.Costs c = MarchRules.Hour(ref t, Pace.Quick, true, false);
                levels.Add(t.Level);
                costly.Add(c.Stragglers > 0f);
                if (c.Stragglers > 0f)
                {
                    Assert.Equal(0.005f, c.Stragglers);
                    Assert.Equal(0.005f, c.Lame);
                }
            }
            Assert.Equal(new[] { 0, 0, 1, 2, 3, 4 }, levels);
            Assert.Equal(new[] { false, false, false, false, true, true }, costly);
            Assert.False(MarchRules.MayQuick(t, 100f, false));   // six hours a day
            // An AI party stops sooner: tiredness under 3, morale over 30.
            Tired ai = Tired.None;
            int hours = 0;
            while (MarchRules.MayQuick(ai, 50f, true)) { MarchRules.Hour(ref ai, Pace.Quick, true, false); hours++; }
            Assert.Equal(5, hours);
            Assert.False(MarchRules.MayQuick(Tired.None, 30f, true));
            Assert.True(MarchRules.MayQuick(Tired.None, 30f, false));
        }

        [Fact]
        public void A_hard_day_slows_the_next_until_a_nights_sleep()
        {
            Tired t = Tired.None;
            for (int h = 0; h < 6; h++) MarchRules.Hour(ref t, Pace.Quick, true, false);
            Assert.Equal(1f, MarchRules.WalkFactor(t));
            for (int h = 0; h < 5; h++) MarchRules.Hour(ref t, Pace.Walk, false, false);   // the evening: resting
            MarchRules.Hour(ref t, Pace.Walk, false, true);                                // dawn
            Assert.Equal(1, t.HardDays);
            Assert.Equal(0.85f, MarchRules.WalkFactor(t));
            Assert.Equal(0f, t.QuickToday);
            for (int h = 0; h < 5; h++) MarchRules.Hour(ref t, Pace.Walk, true, false);    // marching on: no sleep yet
            Assert.Equal(0.85f, MarchRules.WalkFactor(t));
            // A second hard day: -30 %.
            for (int h = 0; h < 4; h++) MarchRules.Hour(ref t, Pace.Quick, true, false);
            MarchRules.Hour(ref t, Pace.Walk, false, true);
            Assert.Equal(2, t.HardDays);
            Assert.Equal(0.7f, MarchRules.WalkFactor(t));
            // Six hours halted: slept. Marching, it takes twelve.
            Tired walking = t;
            for (int h = 0; h < 6; h++) MarchRules.Hour(ref t, Pace.Walk, false, false);
            Assert.Equal(1f, MarchRules.WalkFactor(t));
            Assert.Equal(0, t.Level);
            for (int h = 0; h < 11; h++) MarchRules.Hour(ref walking, Pace.Walk, true, false);
            Assert.Equal(0.7f, MarchRules.WalkFactor(walking));
            MarchRules.Hour(ref walking, Pace.Walk, true, false);
            Assert.Equal(1f, MarchRules.WalkFactor(walking));
            // Caps.
            Tired cap = Tired.None;
            for (int h = 0; h < 40; h++) MarchRules.Hour(ref cap, Pace.Quick, true, h % 10 == 9);
            Assert.Equal(MarchRules.MaxLevel, cap.Level);
            Assert.Equal(2, cap.HardDays);
        }

        [Theory]
        [InlineData(1f)]   // 1x: a game day in 47 minutes
        [InlineData(2f)]   // 2x
        public void All_out_lasts_minutes_then_exhaustion(float clock)
        {
            float day = 47f * 60f / clock;
            foreach (Kind kind in new[] { Kind.Foot, Kind.Mounted })
            {
                Tired t = Tired.None;
                Assert.True(MarchRules.MayAllOut(t, kind));
                float seconds = 0f;
                bool lame;
                while (!MarchRules.Run(ref t, MarchRules.GameHours(0.5f, day), kind, out lame))
                {
                    Assert.False(lame);
                    seconds += 0.5f;
                    Assert.True(seconds < 600f);
                }
                float expected = (kind == Kind.Foot ? 1.5f : 1f) * day / 24f;   // foot about 3 real minutes at 1x, horses about 2
                Assert.InRange(seconds, expected - 1f, expected + 1f);
                if (clock == 1f) Assert.InRange(seconds, kind == Kind.Foot ? 170f : 112f, kind == Kind.Foot ? 182f : 122f);
                Assert.True(MarchRules.IsExhausted(t));
                Assert.False(t.Running);
                Assert.False(MarchRules.MayAllOut(t, kind));
                Assert.False(MarchRules.MayQuick(t, 100f, false));
                Assert.Equal(0.7f, MarchRules.WalkFactor(t));
                Assert.Equal(2f, t.Blown);
                MarchRules.Hour(ref t, Pace.Walk, true, false);   // one game hour
                Assert.False(MarchRules.IsExhausted(t));
                Assert.Equal(1f, t.Blown);                         // horses blown for two
                Assert.Equal(1f, MarchRules.WalkFactor(t));
                // Again within six hours: horses go lame.
                Assert.False(MarchRules.Run(ref t, 0.01f, kind, out lame));
                Assert.True(lame);
                MarchRules.StopRun(ref t);
                for (int h = 0; h < 6; h++) MarchRules.Hour(ref t, Pace.Walk, true, false);
                MarchRules.Run(ref t, 0.01f, kind, out lame);
                Assert.False(lame);
            }
            Assert.False(MarchRules.MayAllOut(Tired.None, Kind.Carts));
            Assert.False(MarchRules.MayAllOut(Tired.None, Kind.Camels));
        }

        [Fact]
        public void A_burst_called_off_keeps_what_it_used()
        {
            Tired t = Tired.None;
            MarchRules.Run(ref t, 1.0f, Kind.Foot, out _);
            MarchRules.StopRun(ref t);
            Assert.False(MarchRules.IsExhausted(t));
            Assert.True(MarchRules.Run(ref t, 0.6f, Kind.Foot, out bool lame));   // 1.0 + 0.6 > 1.5: no fresh legs from a pause
            Assert.True(lame);
            Tired rested = Tired.None;
            MarchRules.Run(ref rested, 1.0f, Kind.Foot, out _);
            MarchRules.StopRun(ref rested);
            for (int h = 0; h < 2; h++) MarchRules.Hour(ref rested, Pace.Walk, true, false);
            Assert.Equal(0f, rested.AllOut);
        }

        private static MarchRules.Situation Sit(bool chase = false, bool flee = false, bool reach = false, bool relief = false, bool muster = false, bool crossing = false, bool day = true) =>
            new MarchRules.Situation { Chasing = chase, Fleeing = flee, InReach = reach, Relieving = relief, LateForMuster = muster, RacingToCrossing = crossing, Day = day };

        [Fact]
        public void The_ai_pace_table()
        {
            Tired fresh = Tired.None;
            // Ordinary travel, patrol, caravan, villagers.
            foreach (Who w in new[] { Who.Lord, Who.Bandit, Who.Caravan, Who.Villager, Who.Other })
                Assert.Equal(Pace.Walk, MarchRules.Choose(Sit(), fresh, 60f, Kind.Foot, w));
            // Chasing a party that walks away; fleeing a stronger one.
            Assert.Equal(Pace.Quick, MarchRules.Choose(Sit(chase: true), fresh, 60f, Kind.Foot, Who.Lord));
            Assert.Equal(Pace.Quick, MarchRules.Choose(Sit(flee: true), fresh, 60f, Kind.Foot, Who.Lord));
            Assert.Equal(Pace.Walk, MarchRules.Choose(Sit(chase: true), fresh, 30f, Kind.Foot, Who.Lord));   // morale
            // Within the pursuit radius: all-out.
            Assert.Equal(Pace.AllOut, MarchRules.Choose(Sit(chase: true, reach: true), fresh, 60f, Kind.Mounted, Who.Lord));
            Assert.Equal(Pace.AllOut, MarchRules.Choose(Sit(flee: true, reach: true), fresh, 10f, Kind.Foot, Who.Villager));   // (a rout needs no morale)
            // Relief by day, muster, a race to a crossing: lords and armies.
            Assert.Equal(Pace.Quick, MarchRules.Choose(Sit(relief: true), fresh, 60f, Kind.Foot, Who.Lord));
            Assert.Equal(Pace.Walk, MarchRules.Choose(Sit(relief: true, day: false), fresh, 60f, Kind.Foot, Who.Lord));   // (the night hours are march_forced's)
            Assert.Equal(Pace.Quick, MarchRules.Choose(Sit(muster: true), fresh, 60f, Kind.Foot, Who.Lord));
            Assert.Equal(Pace.Quick, MarchRules.Choose(Sit(crossing: true), fresh, 60f, Kind.Foot, Who.Lord));
            Assert.Equal(Pace.Walk, MarchRules.Choose(Sit(relief: true), fresh, 60f, Kind.Foot, Who.Caravan));
            // Bandits: quick to flee; all-out only to flee or to spring.
            Assert.Equal(Pace.Quick, MarchRules.Choose(Sit(flee: true), fresh, 60f, Kind.Foot, Who.Bandit));
            Assert.Equal(Pace.AllOut, MarchRules.Choose(Sit(flee: true, reach: true), fresh, 60f, Kind.Foot, Who.Bandit));
            Assert.Equal(Pace.Walk, MarchRules.Choose(Sit(chase: true), fresh, 60f, Kind.Foot, Who.Bandit));
            Assert.Equal(Pace.AllOut, MarchRules.Choose(Sit(chase: true, reach: true), fresh, 60f, Kind.Foot, Who.Bandit));
            // Caravans: quick to flee only; all-out never.
            Assert.Equal(Pace.Quick, MarchRules.Choose(Sit(flee: true), fresh, 60f, Kind.Camels, Who.Caravan));
            Assert.Equal(Pace.Quick, MarchRules.Choose(Sit(flee: true, reach: true), fresh, 60f, Kind.Mounted, Who.Caravan));
            Assert.Equal(Pace.Walk, MarchRules.Choose(Sit(chase: true, reach: true), fresh, 60f, Kind.Mounted, Who.Caravan));
            // Exhausted, or tiredness 4 or more: walk, whatever the reason.
            Tired spent = Tired.None;
            spent.Exhausted = 0.5f;
            Tired tired = Tired.None;
            tired.Level = 4;
            foreach (Tired t in new[] { spent, tired })
                foreach (var s in new[] { Sit(chase: true, reach: true), Sit(flee: true, reach: true), Sit(relief: true), Sit(flee: true) })
                    Assert.Equal(Pace.Walk, MarchRules.Choose(s, t, 100f, Kind.Mounted, Who.Lord));
            // Tiredness 3: no more quick march, but still a last run.
            Tired three = Tired.None;
            three.Level = 3;
            Assert.Equal(Pace.Walk, MarchRules.Choose(Sit(chase: true), three, 60f, Kind.Foot, Who.Lord));
            Assert.Equal(Pace.AllOut, MarchRules.Choose(Sit(flee: true, reach: true), three, 60f, Kind.Foot, Who.Lord));
        }

        [Fact]
        public void The_players_key_cycles_and_the_burden_follows()
        {
            Tired fresh = Tired.None;
            Assert.Equal(Pace.Quick, MarchRules.NextPlayerPace(Pace.Walk, fresh, Kind.Foot));
            Assert.Equal(Pace.AllOut, MarchRules.NextPlayerPace(Pace.Quick, fresh, Kind.Foot));
            Assert.Equal(Pace.Walk, MarchRules.NextPlayerPace(Pace.AllOut, fresh, Kind.Foot));
            Tired spent = Tired.None;
            spent.Exhausted = 1f;
            Assert.Equal(Pace.Walk, MarchRules.NextPlayerPace(Pace.Walk, spent, Kind.Foot));
            Tired dayDone = Tired.None;
            dayDone.QuickToday = 6f;
            Assert.Equal(Pace.AllOut, MarchRules.NextPlayerPace(Pace.Walk, dayDone, Kind.Foot));   // no quick left: the key passes it over
            Assert.Equal(Pace.Walk, MarchRules.NextPlayerPace(Pace.Quick, fresh, Kind.Carts));
            // The burden: as it was at a walk, lifted at quick march, gone all-out.
            Assert.Equal(0.6f, MarchRules.BurdenAtPace(0.6f, Pace.Walk, Kind.Foot), 3);
            Assert.Equal(0.6f * 2.0f / 1.3f, MarchRules.BurdenAtPace(0.6f, Pace.Quick, Kind.Foot), 3);
            Assert.Equal(1f, MarchRules.BurdenAtPace(0.8f, Pace.Quick, Kind.Foot), 3);
            Assert.Equal(1f, MarchRules.BurdenAtPace(0.5f, Pace.AllOut, Kind.Foot), 3);
            Assert.Equal(0.6f, MarchRules.BurdenAtPace(0.5f, Pace.Quick, Kind.Carts), 3);          // carts limit quick to 1.2
        }

        [Fact]
        public void Shares_take_whole_men()
        {
            Assert.Equal(0, MarchRules.Take(0.005f, 0, 0.0));
            Assert.Equal(1, MarchRules.Take(0.005f, 200, 0.99));     // 1.0 expected
            Assert.Equal(0, MarchRules.Take(0.005f, 100, 0.5));      // 0.5 expected: one in two hours
            Assert.Equal(1, MarchRules.Take(0.005f, 100, 0.49));
            Assert.Equal(3, MarchRules.Take(1f, 3, 0.0));
            var rng = new Random(3);
            int taken = 0;
            for (int i = 0; i < 20000; i++) taken += MarchRules.Take(0.005f, 130, rng.NextDouble());
            Assert.InRange(taken / 20000.0, 0.62, 0.68);             // 0.65 an hour
        }

        [Fact]
        public void The_save_round_trips()
        {
            Tired t = Tired.None;
            MarchRules.Hour(ref t, Pace.Quick, true, false);
            for (int h = 0; h < 4; h++) MarchRules.Hour(ref t, Pace.Quick, true, false);
            MarchRules.Run(ref t, 0.37f, Kind.Mounted, out _);
            string s = MarchRules.Pack(Pace.AllOut, t);
            Assert.True(s.Length < 60);
            Assert.True(MarchRules.Unpack(s, out Pace pace, out Tired back));
            Assert.Equal(Pace.AllOut, pace);
            Assert.Equal(t.Level, back.Level);
            Assert.Equal(t.HardDays, back.HardDays);
            Assert.Equal(t.QuickToday, back.QuickToday, 2);
            Assert.Equal(t.AllOut, back.AllOut, 2);
            Assert.Equal(t.SinceAllOut, back.SinceAllOut, 2);
            Assert.Equal(t.Running, back.Running);
            foreach (string bad in new[] { null, "", "1,2", "9,0,0,0,0,0,0,0,0,0", "x,0,0,0,0,0,0,0,0,0", "1,0,0,a,0,0,0,0,0,0" })
            {
                Assert.False(MarchRules.Unpack(bad, out pace, out back));
                Assert.Equal(Pace.Walk, pace);
                Assert.True(back.Fresh);
            }
            Assert.True(MarchRules.Unpack(MarchRules.Pack(Pace.Walk, Tired.None), out _, out back));
            Assert.True(back.Fresh);
        }

        [Fact]
        public void A_foot_column_catches_up_on_an_even_ramp_and_never_sprints()
        {
            // D169: in place, the pace; just past 8 m a brisk walk, not a jog; the speed never jumps; 40 m and beyond, a jog and no more.
            Assert.Equal(1.4f, MarchRules.FootColumnLimit(1.4f, 5f));
            Assert.InRange(MarchRules.FootColumnLimit(1.4f, 8.1f), 1.7f, 1.9f);
            float last = MarchRules.FootColumnLimit(1.4f, 8f);
            for (float b = 8.5f; b <= 60f; b += 0.5f)
            {
                float v = MarchRules.FootColumnLimit(1.4f, b);
                Assert.True(v >= last - 1e-4f && v - last < 0.45f, $"jump at {b}: {last} to {v}");
                last = v;
            }
            Assert.Equal(MarchRules.CatchJog, MarchRules.FootColumnLimit(1.4f, 500f), 3);
        }

        [Fact]
        public void A_rider_at_or_past_a_standing_place_halts_and_never_turns_back_for_it()
        {
            // D170: within 3.5 m of a standing place he holds, in front or behind.
            Assert.True(MarchRules.RiderHolds(false, 3f, -1f));
            Assert.True(MarchRules.RiderHolds(false, 0.5f, 0f));
            // Passed it (ahead along the heading): held out to 10 m, not turned round.
            Assert.True(MarchRules.RiderHolds(false, 8f, 6f));
            Assert.False(MarchRules.RiderHolds(false, 12f, 11f));
            // Short of it by more than 3.5 m: he rides on to it.
            Assert.False(MarchRules.RiderHolds(false, 6f, -5f));
            // A moving place is never held: he aims ahead of it.
            Assert.False(MarchRules.RiderHolds(true, 1f, 0.5f));
            Assert.False(MarchRules.RiderHolds(true, 8f, 6f));
        }
    }
}
