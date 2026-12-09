using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// "budget" (the living test): one fixed route for measuring what a batch of switched-on world systems costs
    /// (BRIEFS_LIVING_WORLD, performance role; tools/perf/batch_cost.ps1 runs it with and without the batch). Once the
    /// start town is complete and 20 s more have passed: 30 s standing at its market (the sp_merchant spot nearest the town's
    /// centre, 2 m in front of it), then 30 s standing in the countryside 1.2 km out from the town's centre through its
    /// gate (15 s to settle there first). Per spot: wall-clock frame stats, people and animals in the mission, private
    /// memory, gen0 / gen2 collections, and each world system's ms a frame over the window (Perf, the systems that time
    /// their own ticks). Lines start with "budget:" for the script to read.
    /// </summary>
    public class BudgetProbe : MissionBehavior
    {
        public static bool Running { get; private set; }
        private const float Settle = 20f, CountrySettle = 15f, Window = 30f, CountryDistance = 1200f;
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly List<float> _ms = new List<float>();
        private float _t, _at, _inAt;
        private int _step, _stalls;
        private Dictionary<string, long> _perf0;
        private int _gc0, _gc2;
        private Vec3 _country;

        public BudgetProbe() => Running = true;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private static string Town => AutoTest.Arguments.Length > 0 ? AutoTest.Arguments[0] : "town_EN1";

        public override void OnMissionTick(float dt)
        {
            float wall = (float)_clock.Elapsed.TotalMilliseconds;
            _clock.Restart();
            if (!Running) return;
            _t += dt;
            try { Step(wall); }
            catch (Exception e)
            {
                TestResults.Add($"budget: FAIL at step {_step}: {e.GetType().Name}: {e.Message}");
                Running = false;
            }
        }

        private void Step(float wall)
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            switch (_step)
            {
                case 0:   // the town in, then a settle
                {
                    var st = NativeSettlementLoader.State(Town);
                    if (st?.Complete != true) return;
                    if (_inAt == 0f) { _inAt = _t; return; }
                    if (_t < _inAt + Settle) return;
                    Vec2 c = st.Value.Centre;
                    GameEntity m = Mission.Scene.FindEntitiesWithTag("sp_merchant").Where(e => (e.GlobalPosition.AsVec2 - c).Length < 600f)
                        .OrderBy(e => (e.GlobalPosition.AsVec2 - c).LengthSquared).FirstOrDefault();
                    Vec3 market = m != null ? m.GlobalPosition + Flat(m.GetGlobalFrame().rotation.f) * 2f : new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c, true));
                    // The countryside: out from the centre through the gate the test started at (the player's position now).
                    Vec2 outward = me.Position.AsVec2 - c;
                    if (outward.Length < 1f) outward = new Vec2(1f, 0f);
                    Vec2 cp = c + outward.Normalized() * CountryDistance;
                    _country = new Vec3(cp.x, cp.y, Mission.Scene.GetTerrainHeight(cp, true));
                    TestResults.Add($"budget: route -- {Town} market ({market.x:F0},{market.y:F0}), countryside ({_country.x:F0},{_country.y:F0}); " +
                                    $"settings: {Settings()}");
                    Begin(me, market, 0f);
                    _step = 1;
                    return;
                }
                case 1:
                case 3:
                    if (wall > 1000f) { _stalls++; return; }   // (a capture, a lost focus: not a frame)
                    _at += wall / 1000f;
                    if (_at < Window) { _ms.Add(wall); return; }
                    Report(_step == 1 ? "town" : "countryside");
                    if (_step == 1)
                    {
                        Begin(me, _country, -1f);
                        _step = 2;
                        return;
                    }
                    TestResults.Add("budget: done");
                    Running = false;
                    return;
                case 2:   // the countryside settles (streaming, grass) before its window
                    _at += wall / 1000f;
                    if (_at < CountrySettle) return;
                    Mark();
                    _step = 3;
                    return;
            }
        }

        private static Vec3 Flat(Vec3 f) { f.z = 0f; return f.Length > 0.1f ? f.NormalizedCopy() : Vec3.Zero; }

        private void Begin(Agent me, Vec3 at, float settle)
        {
            me.TeleportToPosition(at + new Vec3(0f, 0f, 0.2f));
            me.LookDirection = new Vec3(0f, 1f, -0.1f).NormalizedCopy();
            _at = 0f;
            if (settle >= 0f) Mark();
        }

        private void Mark()
        {
            _ms.Clear();
            _stalls = 0;
            _at = 0f;
            _perf0 = Perf.TotalsCopy();
            _gc0 = GC.CollectionCount(0);
            _gc2 = GC.CollectionCount(2);
        }

        private void Report(string spot)
        {
            var s = _ms.OrderBy(x => x).ToList();
            float P(float q) => s.Count == 0 ? 0f : s[Math.Min(s.Count - 1, (int)(q * s.Count))];
            float mean = s.Count == 0 ? 0f : s.Average();
            int humans = Mission.Agents.Count(a => a.IsHuman), animals = Mission.Agents.Count(a => !a.IsHuman && a.RiderAgent == null && !a.IsMount);
            int mounts = Mission.Agents.Count(a => a.IsMount);
            long mb = System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
            var systems = Perf.Between(_perf0, Perf.TotalsCopy(), s.Count);
            double ours = systems.Sum(x => x.Ms);
            TestResults.Add($"budget: {spot}: frame mean {mean:F2} ms, p50 {P(0.5f):F1}, p90 {P(0.9f):F1}, p99 {P(0.99f):F1}, worst {(s.Count > 0 ? s[s.Count - 1] : 0f):F1} " +
                            $"({s.Count} frames, {_stalls} stalls left out); people {humans}, mounts {mounts}, other animals {animals}; private {mb} MB; " +
                            $"GCs gen0 {GC.CollectionCount(0) - _gc0}, gen2 {GC.CollectionCount(2) - _gc2}; world systems {ours:F2} ms a frame");
            TestResults.Add($"budget: {spot} systems: " + string.Join(", ", systems.Where(x => x.Ms >= 0.01).Take(12).Select(x => $"{x.Name} {x.Ms:F2}")));
        }

        /// <summary>The run's gameplay switches that differ from the shipping profile (what this batch turned on).</summary>
        private static string Settings()
        {
            string[] set = AutoTest.Arguments.Where(a => a.StartsWith("set:")).Select(a => a.Substring(4)).ToArray();
            return set.Length == 0 ? "the shipping profile" : "profile + " + string.Join(", ", set);
        }
    }
}
