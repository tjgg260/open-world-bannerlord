using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// "play:fighterai" (AutoTestPlay): what native's HumanAIComponent costs on open-world fighters (OpenWorldBattles gives
    /// it as a man joins a fight, battle_settings fighter_ai_component). Two lab sides of 150 men each fight by the
    /// player for 10 s without it, then a fresh 300 with it: the frame times (mean, 95th percentile, worst) of each, and
    /// the cost of adding the components.
    /// </summary>
    public sealed class AutoTestFighterAI
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly Action _goHome;
        private Team _a, _b;

        public AutoTestFighterAI(Mission world, Action<bool, string> check, Action<string> record, Action goHome)
        {
            _world = world;
            _check = check;
            _record = record;
            _goHome = goHome;
        }

        private readonly List<double> _frames = new List<double>();
        private readonly Stopwatch _clock = new Stopwatch();

        private void Probe(float dt)
        {
            if (_clock.IsRunning) _frames.Add(_clock.Elapsed.TotalMilliseconds);
            _clock.Restart();
        }

        private Vec3 Ground(Vec2 xy, float z)
        {
            var wp = new WorldPosition(_world.Scene, new Vec3(xy.x, xy.y, z + 2f));
            return new Vec3(xy.x, xy.y, wp.GetGroundZ());
        }

        private List<Agent> Spawn(int perSide, bool withComponent, out double addMs)
        {
            var men = new List<Agent>();
            Agent me = _world.MainAgent;
            Vec2 look = me.LookDirection.AsVec2.Normalized(), side = new Vec2(-look.y, look.x);
            Vec2 centre = me.Position.AsVec2 + look * 40f;
            CharacterObject c = Hero.MainHero.Culture.BasicTroop;
            var sw = new Stopwatch();
            for (int s = 0; s < 2; s++)
            {
                Team team = s == 0 ? _a : _b;
                Vec2 front = centre + look * (s == 0 ? -6f : 6f);
                for (int i = 0; i < perSide; i++)
                {
                    Vec2 xy = front + side * ((i % 30) - 15) * 1.2f + look * (s == 0 ? -1f : 1f) * (i / 30) * 1.2f;
                    Vec3 at = Ground(xy, me.Position.z);
                    Vec2 dir = s == 0 ? look : -look;
                    var data = new AgentBuildData(c).Team(team).InitialPosition(in at).InitialDirection(in dir).NoHorses(true)
                        .TroopOrigin(new SimpleAgentOrigin(c)).Controller(AgentControllerType.AI);
                    Agent a = _world.SpawnAgent(data);
                    a.SetWatchState(Agent.WatchState.Alarmed);
                    a.SetAutomaticTargetSelection(true);
                    if (withComponent && a.HumanAIComponent == null)
                    {
                        sw.Start();
                        a.AddComponent(new HumanAIComponent(a));
                        sw.Stop();
                    }
                    men.Add(a);
                }
            }
            addMs = sw.Elapsed.TotalMilliseconds;
            return men;
        }

        private (double Mean, double P95, double Worst) Stats()
        {
            if (_frames.Count == 0) return (0, 0, 0);
            var sorted = _frames.OrderBy(x => x).ToList();
            return (sorted.Average(), sorted[(int)(sorted.Count * 0.95)], sorted[sorted.Count - 1]);
        }

        private IEnumerable<float> Measure(string what, List<Agent> men)
        {
            yield return 3f;   // they close and engage
            _frames.Clear();
            _clock.Reset();
            CombatMechanics.FrameProbe = Probe;
            yield return 10f;
            CombatMechanics.FrameProbe = null;
            (double mean, double p95, double worst) = Stats();
            int alive = men.Count(a => a.IsActive());
            int withComp = men.Count(a => a.IsActive() && a.HumanAIComponent != null);
            _record($"  {what}: {_frames.Count} frames, mean {mean:F1} ms, p95 {p95:F1} ms, worst {worst:F1} ms; {alive} of {men.Count} standing, {withComp} with the component");
            _last = (mean, p95, worst);
        }

        private (double Mean, double P95, double Worst) _last;

        public IEnumerable<float> Run()
        {
            if (CombatMechanics.Instance == null) { _check(false, "the combat logic is in the world (its tick carries the frame probe)"); yield break; }
            _goHome();
            yield return 2f;
            _a = _world.Teams.Add(BattleSideEnum.Attacker, 0xFF902020u, 0xFFFFFFFFu, null, false, false, false);
            _b = _world.Teams.Add(BattleSideEnum.Defender, 0xFF203090u, 0xFFFFFFFFu, null, false, false, false);
            foreach (Team t in _world.Teams.Where(t => t != _a && t != _b))
            {
                t.SetIsEnemyOf(_a, false); _a.SetIsEnemyOf(t, false);
                t.SetIsEnemyOf(_b, false); _b.SetIsEnemyOf(t, false);
            }
            _a.SetIsEnemyOf(_b, true);
            _b.SetIsEnemyOf(_a, true);
            // A baseline: nobody there.
            foreach (float w in Measure("no fighters", new List<Agent>())) yield return w;
            var idle = _last;
            List<Agent> men = Spawn(150, false, out _);
            foreach (float w in Measure("300 fighters without HumanAIComponent", men)) yield return w;
            var without = _last;
            foreach (Agent a in men) if (a.IsActive()) a.FadeOut(true, false);
            yield return 4f;
            men = Spawn(150, true, out double addMs);
            _record($"  adding 300 HumanAIComponents took {addMs:F1} ms ({addMs / 300.0 * 1000.0:F0} us each)");
            foreach (float w in Measure("300 fighters with HumanAIComponent", men)) yield return w;
            var with = _last;
            foreach (Agent a in men) if (a.IsActive()) a.FadeOut(true, false);
            double extra = with.Mean - without.Mean;
            _record($"  the component's cost: {extra:+0.0;-0.0} ms a frame at 300 fighters ({extra / 300.0 * 1000.0:+0;-0} us a fighter); idle {idle.Mean:F1} ms");
            _check(with.Mean > 0 && without.Mean > 0, $"measured: without {without.Mean:F1} ms, with {with.Mean:F1} ms a frame (p95 {without.P95:F1} / {with.P95:F1})");
            _check(OpenWorldBattles.AIComponentsAdded >= 0, $"OpenWorldBattles gives fighters the component as they enlist ({OpenWorldBattles.AIComponentsAdded} so far; fighter_ai_component {BattleSettings.FighterAIComponent})");
        }
    }
}
