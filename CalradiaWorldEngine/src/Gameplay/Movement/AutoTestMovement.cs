using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CalradiaWorldEngine.Gameplay.Combat;

namespace CalradiaWorldEngine.Gameplay.Movement
{
    /// <summary>
    /// "play:movement" (AutoTestPlay; battle_settings.txt move_sprint=1, move_sprint_ai=1 and whatever move_speed /
    /// move_accel are on trial):
    /// <list type="number">
    /// <item>the player runs straight ahead (driven by his movement input): his time to top speed, his steady speed, the
    /// run clip playing on channel 0, its stride (the clip's root motion over its length) against how fast it plays --
    /// the foot slide, as a ratio of ground speed to clip speed (1 = none);</item>
    /// <item>the same run with the sprint key held: the speed gained against the sprint factor, wind spent, the clip's
    /// rate (and with move_anim_rate, the rate set), and the sprint ending when the key is let go;</item>
    /// <item>AI men ordered to charge an enemy 35 m off sprint ("charging") and stop near him.</item>
    /// </list>
    /// </summary>
    public sealed class AutoTestMovement
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly Action _goHome;
        private readonly List<Agent> _lab = new List<Agent>();

        public AutoTestMovement(Mission world, Action<bool, string> check, Action<string> record, Action goHome)
        {
            _world = world;
            _check = check;
            _record = record;
            _goHome = goHome;
        }

        private sealed class RunSample
        {
            public float TopSpeed, TimeTo90, ClipSpeed, PlayRate, Slide;
            public string Clip = "-";
            public float ClipLength, ClipStride;
        }

        public IEnumerable<float> Run()
        {
            MovementFeel m = MovementFeel.Instance;
            _check(m != null, $"the movement logic is in the world ({string.Join(", ", MovementFeel.Patched)})");
            if (m == null) yield break;
            _check(MovementFeel.SprintOn, "move_sprint on");
            _goHome();
            yield return 2f;
            Agent me = Agent.Main;
            if (me == null || !me.IsActive()) { _check(false, "the player is on foot in the world"); yield break; }
            // On foot: native's dismount toggle, and if he stays up (it often won't in the world: the horse's channel-0
            // action), the horse killed under him (as the companions test does), the fall left to play out.
            for (int tries = 0; tries < 3 && me.IsActive() && me.HasMount; tries++)
            {
                me.Mount(me.MountAgent);
                for (int i = 0; i < 4 && me.HasMount; i++) yield return 0.5f;
                if (me.HasMount && me.MountAgent != null)
                {
                    _world.KillAgentCheat(me.MountAgent);
                    for (int i = 0; i < 10 && me.HasMount; i++) yield return 0.5f;
                    yield return 3f;
                }
            }
            me = Agent.Main;
            _check(me != null && me.IsActive() && !me.HasMount, "the player is on foot");
            if (me == null || !me.IsActive() || me.HasMount) yield break;
            yield return 2f;   // (up again after the fall)
            AgentDrivenProperties p = me.AgentDrivenProperties;
            _record($"  player stats: MaxSpeedMultiplier {p.MaxSpeedMultiplier:F3}, CombatMaxSpeedMultiplier {p.CombatMaxSpeedMultiplier:F3}, " +
                    $"TopSpeedReachDuration {p.TopSpeedReachDuration:F2} s, armour {p.ArmorEncumbrance:F1}; move_speed x{MovementFeel.SpeedFactor:F2}, move_accel x{MovementFeel.AccelFactor:F2}");

            // 1. The run.
            var run = new RunSample();
            foreach (float w in Measure(me, false, run)) yield return w;
            _record($"  run: top speed {run.TopSpeed:F2} m/s, 90 % of it after {run.TimeTo90:F2} s; clip {run.Clip} ({run.ClipLength:F2} s, stride {run.ClipStride:F2} m, " +
                    $"{run.ClipSpeed:F2} m/s at rate 1), playing at {run.PlayRate:F2}x -> ground/clip {run.Slide:F2}");
            _check(run.TopSpeed > 2.5f, $"the player runs ({run.TopSpeed:F2} m/s)");
            yield return 2f;

            // 2. The sprint.
            float runMultiplier = me.AgentDrivenProperties.MaxSpeedMultiplier;
            int startsBefore = m.SprintStarts;
            var sprint = new RunSample();
            float wind0 = m.WindOf(me);
            MovementFeel.ForceSprintKey = true;
            foreach (float w in Measure(me, true, sprint)) yield return w;
            bool was = m.SprintStarts > startsBefore;
            float wind1 = m.WindOf(me);
            MovementFeel.ForceSprintKey = false;
            yield return 0.5f;
            bool after = m.IsSprinting(me);
            MovementFeel.ForceSprintKey = null;
            // (capped below the engine's speed limit: MovementFeel.EngineSpeedCap over the run's own multiplier)
            float want = Math.Min(MovementFeel.SprintFactorOf(me), MovementFeel.EngineSpeedCap / Math.Max(0.1f, runMultiplier));
            float got = run.TopSpeed > 0f ? sprint.TopSpeed / run.TopSpeed : 0f;
            _record($"  sprint: top speed {sprint.TopSpeed:F2} m/s ({got:F2}x the run; factor {want:F2}), clip {sprint.Clip} playing at {sprint.PlayRate:F2}x -> ground/clip {sprint.Slide:F2}; " +
                    $"wind {wind0:P0} -> {wind1:P0}");
            _check(was && got > 1f + (want - 1f) * 0.6f, $"the sprint is faster ({got:F2}x, factor {want:F2})");
            _check(wind1 < wind0 - 0.05f, $"the sprint spends wind ({wind0:P0} -> {wind1:P0})");
            _check(!after, "the sprint ends when the key is let go");
            if (MovementFeel.AnimRateOn) _check(sprint.Slide > 0.75f && sprint.Slide < 1.33f, $"move_anim_rate: the run's feet keep up with the sprint (ground/clip {sprint.Slide:F2})");
            yield return 3f;

            // 3. AI men sprint to close on an archer.
            if (MovementFeel.SprintAiOn)
            {
                foreach (float w in AiCharge(m)) yield return w;
            }
            // 4. The speed ladder (last: once past the engine's limit the player stays stuck, run 2026-10-19 05:48): the player's MaxSpeedMultiplier stepped up past native's own ceiling (about 1.0: the
            // stat model's 0.7 plus athletics at 300), each step logged before it is applied -- the first sprint run died
            // at 1.14 (the log's last step is where the engine gives out).
            float baseMax = me.AgentDrivenProperties.MaxSpeedMultiplier;
            (Vec2 Start, Vec2 Dir)? line = OpenLine(me);
            _record(line.HasValue ? $"  speed ladder: on an open line from ({line.Value.Start.x:F0},{line.Value.Start.y:F0})" : "  speed ladder: no open line found nearby; running where he stands");
            // (Run 2026-10-18 23:41: 5.5 m/s up to 1.1, 0.08 m/s at 1.2 and 1.3 -- the engine gives out in between.)
            foreach (float target in new[] { 1.0f, 1.1f, 1.15f, 1.2f, 1.3f, 1.5f })
            {
                _record($"  speed ladder: MaxSpeedMultiplier {baseMax:F3} -> {target:F2} next");
                yield return 0.3f;
                MovementFeel.TestExtra = target / Math.Max(0.01f, baseMax);
                me.UpdateAgentProperties();
                _record($"  speed ladder: applied ({me.AgentDrivenProperties.MaxSpeedMultiplier:F3}); running");
                yield return 0.3f;
                var step = new RunSample();
                // (Every step from the same start on an open, flat line, the same way: running to and fro pinned the
                // player against the town's walls in earlier runs, which read as the engine stopping him.)
                if (line.HasValue)
                {
                    me.TeleportToPosition(Ground(line.Value.Start, me.Position.z) + new Vec3(0f, 0f, 0.1f));
                    me.LookDirection = new Vec3(line.Value.Dir.x, line.Value.Dir.y, 0f);
                    yield return 0.5f;
                }
                foreach (float w in Measure(me, false, step)) yield return w;
                _record($"  speed ladder: at {target:F2} the player ran {step.TopSpeed:F2} m/s ({step.TopSpeed / Math.Max(0.01f, run.TopSpeed):F2}x the run); " +
                        $"engine: forward unlimited {me.GetMaximumForwardUnlimitedSpeed():F2}, speed limit {me.GetCurrentSpeedLimit():F2}, max limit {me.GetMaximumSpeedLimit():F2}, " +
                        $"mode {me.MovementMode}, walk {me.WalkMode}, action0 {me.GetCurrentAction(0).GetName()}, MaxSpeedMultiplier {me.AgentDrivenProperties.MaxSpeedMultiplier:F3}");
            }
            MovementFeel.TestExtra = 1f;
            me.UpdateAgentProperties();
            yield return 1f;

            foreach (Agent a in _lab) if (a.IsActive()) a.FadeOut(true, false);
            _lab.Clear();
            _record($"  movement: {m.Report()}");
        }

        /// <summary>The player driven straight ahead for 4 s from a standstill: speed every frame, the channel-0 action and
        /// its progress.</summary>
        private IEnumerable<float> Measure(Agent me, bool sprint, RunSample s)
        {
            // Driven as the walk tests drive him: no controller (the player's input would overwrite ours each frame),
            // the forward flag and input, the look held ahead.
            Vec2 ahead = me.LookDirection.AsVec2.Normalized();
            me.Controller = AgentControllerType.None;
            me.MovementFlags = Agent.MovementControlFlag.None;
            me.MovementInputVector = Vec2.Zero;
            yield return 1f;
            float t = 0f, top = 0f, at90 = -1f, lastT = _world.CurrentTime;
            Vec3 last = me.Position;
            var speeds = new List<(float T, float V)>();
            var progress = new List<(float T, float P, string Act)>();
            while (t < 4f)
            {
                me.LookDirection = new Vec3(ahead.x, ahead.y, 0f);
                me.MovementFlags = Agent.MovementControlFlag.Forward;
                me.MovementInputVector = new Vec2(0f, 1f);
                yield return 0f;
                float dt = Math.Max(0.001f, _world.CurrentTime - lastT);
                lastT = _world.CurrentTime;
                t += dt;
                Vec3 now = me.Position;
                float v = (now.AsVec2 - last.AsVec2).Length / dt;
                last = now;
                speeds.Add((t, v));
                ActionIndexCache act = me.GetCurrentAction(0);
                progress.Add((_world.CurrentTime, me.GetCurrentActionProgress(0), act.GetName() ?? "-"));
            }
            me.MovementFlags = Agent.MovementControlFlag.None;
            me.MovementInputVector = Vec2.Zero;
            me.Controller = AgentControllerType.Player;
            // Steady speed: the last 1.5 s, smoothed; time to 90 % of it.
            var tail = speeds.Where(x => x.T > 2.5f).Select(x => x.V).ToList();
            top = tail.Count > 0 ? tail.Average() : 0f;
            foreach (var x in speeds) if (x.V >= top * 0.9f) { at90 = x.T; break; }
            s.TopSpeed = top;
            s.TimeTo90 = at90;
            // The clip: the most common channel-0 action of the last 1.5 s, its length and stride, how fast it went round.
            float cut = progress.Count > 0 ? progress[progress.Count - 1].T - 1.5f : 0f;
            var late = progress.Where(x => x.T >= cut).ToList();
            string clip = late.GroupBy(x => x.Act).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "-";
            s.Clip = clip;
            ActionIndexCache code = ActionIndexCache.Create(clip);
            if (code.Index >= 0 && MBActionSet.CheckActionAnimationClipExists(me.ActionSet, in code))
            {
                s.ClipLength = MBActionSet.GetActionAnimationDuration(me.ActionSet, in code);
                s.ClipStride = MBActionSet.GetActionDisplacementVector(me.ActionSet, in code).AsVec2.Length;
                s.ClipSpeed = s.ClipLength > 0f ? s.ClipStride / s.ClipLength : 0f;
                // Progress advanced (with wraps) over the window, per second of clip time.
                float turns = 0f;
                for (int i = 1; i < late.Count; i++)
                {
                    if (late[i].Act != clip || late[i - 1].Act != clip) continue;
                    float d = late[i].P - late[i - 1].P;
                    if (d < -0.5f) d += 1f;
                    if (d > 0f) turns += d;
                }
                float span = late.Count > 1 ? late[late.Count - 1].T - late[0].T : 0f;
                s.PlayRate = span > 0f && s.ClipLength > 0f ? turns * s.ClipLength / span : 0f;
                s.Slide = s.ClipSpeed * s.PlayRate > 0.01f ? s.TopSpeed / (s.ClipSpeed * s.PlayRate) : 0f;
            }
            yield return 0.5f;
        }

        private IEnumerable<float> AiCharge(MovementFeel m)
        {
            Agent me = Agent.Main;
            Vec2 look = me.LookDirection.AsVec2.Normalized();
            Vec2 side = new Vec2(-look.y, look.x);
            // An enemy of the player's team only (as the combat lab makes one), so nobody else joins in.
            Team enemyTeam = _world.Teams.Add(BattleSideEnum.Attacker, 0xFF902020u, 0xFFFFFFFFu, null, false, false, false);
            foreach (Team t in _world.Teams.Where(t => t != enemyTeam)) { t.SetIsEnemyOf(enemyTeam, false); enemyTeam.SetIsEnemyOf(t, false); }
            enemyTeam.SetIsEnemyOf(_world.PlayerTeam, true);
            _world.PlayerTeam.SetIsEnemyOf(enemyTeam, true);
            // Our men on the player's team (a team made for the lab has no formation set-up: Formation's setter threw in
            // ParallelUpdateCachedAndFormationValuesForAIAgent, run 2026-10-18 23:44), in a formation the player's
            // column doesn't use.
            Team ourTeam = _world.PlayerTeam;
            int before = m.AiSprintStarts;
            CharacterObject c = Hero.MainHero.Culture.BasicTroop;
            var ours = new List<Agent>();
            for (int i = 0; i < 6; i++)
            {
                Vec2 at = me.Position.AsVec2 + side * (i * 1.5f - 4f) + look * 3f;
                ours.Add(Spawn(c, ourTeam, at, look, me.Position.z));
            }
            CharacterObject archer = CharacterObject.All.FirstOrDefault(x => !x.IsHero && x.IsRanged && x.Culture == Hero.MainHero.Culture)
                                     ?? CharacterObject.All.FirstOrDefault(x => !x.IsHero && x.IsRanged) ?? c;
            Agent foe = Spawn(archer, enemyTeam, me.Position.AsVec2 + look * 38f, -look, me.Position.z);
            foe.SetIsAIPaused(true);
            yield return 0.5f;
            foreach (Agent a in ours) a.SetIsAIPaused(false);
            foreach (Agent a in ours)
            {
                a.SetTargetAgent(foe);
                var goal = new WorldPosition(_world.Scene, foe.Position);
                a.SetScriptedPosition(ref goal, false);   // (no formation: sent at him)
            }
            float best = 0f;
            Vec3[] from = ours.Select(a => a.Position).ToArray();
            for (int k = 0; k < 40; k++)
            {
                yield return 0.1f;
                best = Math.Max(best, ours.Where(a => a.IsActive()).Select(a => a.MovementVelocity.Length).DefaultIfEmpty(0f).Max());
            }
            int sprinted = m.AiSprintStarts - before;
            int nowSprinting = ours.Count(a => m.IsSprinting(a));
            _record($"  AI charge: {sprinted} sprints started, {nowSprinting} sprinting now (reasons: {string.Join(", ", ours.Select(m.WhySprinting).Where(w => w != "").Distinct())}), " +
                    $"fastest {best:F2} m/s");
            if (sprinted == 0)
            {
                foreach (Agent a in ours.Where(x => x.IsActive()).Take(2))
                {
                    Agent tgt = a.GetTargetAgent(), imm = a.ImmediateEnemy;
                    _record($"    (why not: target {tgt?.Name.ToString() ?? "none"}, immediate enemy {imm?.Name.ToString() ?? "none"}, " +
                            $"{a.Position.Distance(foe.Position):F0} m off, foe ranged {foe.HasRangedWeapon()}, walk {a.WalkMode}, wind {m.WindOf(a):P0})");
                }
            }
            _check(sprinted > 0, $"AI men sprint to close on an archer ({sprinted}; {archer.StringId})");
            foe.SetIsAIPaused(false);
            foe.SetMortalityState(Agent.MortalityState.Mortal);
        }

        /// <summary>An open, flat 35 m line near the player for the speed ladder: 16 directions, starts 20-80 m out, the
        /// ground within 1.5 m of level along it and nothing in the way at waist height.</summary>
        private (Vec2 Start, Vec2 Dir)? OpenLine(Agent me)
        {
            Scene scene = _world.Scene;
            for (float r = 20f; r <= 80f; r += 15f)
            {
                for (int k = 0; k < 16; k++)
                {
                    double a = k * Math.PI / 8.0;
                    var dir = new Vec2((float)Math.Cos(a), (float)Math.Sin(a));
                    Vec2 start = me.Position.AsVec2 + dir * r;
                    float z0 = Ground(start, me.Position.z).z, lo = z0, hi = z0;
                    bool ok = true;
                    for (float s = 5f; s <= 35f && ok; s += 5f)
                    {
                        float z = Ground(start + dir * s, z0).z;
                        lo = Math.Min(lo, z); hi = Math.Max(hi, z);
                        ok = hi - lo < 1.5f;
                    }
                    if (!ok) continue;
                    var from = new Vec3(start.x, start.y, z0 + 1f);
                    var to = new Vec3(start.x + dir.x * 35f, start.y + dir.y * 35f, z0 + 1f);
                    if (scene.RayCastForClosestEntityOrTerrain(from, to, out float _, 0.3f)) continue;
                    return (start, dir);
                }
            }
            return null;
        }

        private Vec3 Ground(Vec2 xy, float nearZ)
        {
            var wp = new WorldPosition(_world.Scene, new Vec3(xy.x, xy.y, nearZ + 1f));
            return new Vec3(xy.x, xy.y, wp.GetGroundZ());
        }

        private Agent Spawn(CharacterObject c, Team team, Vec2 at, Vec2 dir, float nearZ, Formation formation = null)
        {
            var wp = new WorldPosition(_world.Scene, new Vec3(at.x, at.y, nearZ + 1f));
            Vec3 pos = new Vec3(at.x, at.y, wp.GetGroundZ());
            var data = new AgentBuildData(c).Team(team).InitialPosition(in pos).InitialDirection(in dir).NoHorses(true)
                .TroopOrigin(new SimpleAgentOrigin(c)).Controller(AgentControllerType.AI);
            if (formation != null) data = data.Formation(formation);   // (spawned into it: Formation's setter threw on a fresh agent)
            Agent a = _world.SpawnAgent(data);
            a.SetMortalityState(Agent.MortalityState.Immortal);
            _lab.Add(a);
            return a;
        }
    }
}
