using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Technical spike (test only): "livingnew &lt;town&gt; 1 siegespike [att&lt;N&gt;] [def&lt;N&gt;] [secs&lt;N&gt;] [shots] [battlemode]
    /// [spread] [preload&lt;N&gt;]". spread: the layer loads over frames (4 ms of steps a frame, as CampaignAssault preloads
    /// it) and the frame times while it loads are recorded; preload&lt;N&gt;: spread, then the engines shelved for N seconds
    /// before the assault (the wait a preloaded layer goes through while the siege camp stands).
    /// Once the town has streamed in, its siege layer is loaded into the running open world, a native assault is set
    /// up in place (SiegeAssault: siege team AI, engines deployed at the deployment points) and N attackers and M
    /// defenders are spawned into the teams' formations. Every 10 s: frame times (wall clock), men per side, men inside
    /// the walls, ladder / tower / ram / gate states, lanes, formations' behaviours and a path probe. Results go to
    /// siege_spike.txt (module folder) and cwe_log.txt; AutoTestLiving ends the run once <see cref="Running"/> clears.
    /// </summary>
    public class SiegeSpike : MissionBehavior
    {
        /// <summary>A siege test is running (this spike, or SiegeCampaignTest): AutoTestLiving waits for it.</summary>
        public static bool Running { get; internal set; }

        private readonly string _id = AutoTest.Arguments.Length > 0 ? AutoTest.Arguments[0] : "town_EN1";
        private readonly int _att = Arg("att", 150), _def = Arg("def", 80), _secs = Arg("secs", 240);
        private readonly List<string> _out = new List<string>();
        private readonly Stopwatch _wall = Stopwatch.StartNew();
        private readonly List<double> _frames = new List<double>();
        private readonly HashSet<Agent> _mine = new HashSet<Agent>();
        private double _lastTick = -1;
        private float _t, _ready = -1f, _next;
        private int _phase;
        private SiegeLayer _layer;
        private SiegeAssault _assault;
        private float _started;
        private int _eventsSeen;
        private float _lastAssaultTick;
        private long _memBefore;
        private IDisposable _capScope;
        private readonly int _preload = Arg("preload", 0);
        private readonly bool _spread = AutoTest.Arguments.Contains("spread") || AutoTest.Arguments.Any(a => a.StartsWith("preload"));
        private float _shelvedUntil;
        private readonly List<double> _loadFrames = new List<double>();

        public SiegeSpike() { Running = true; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private static int Arg(string name, int dflt) =>
            AutoTest.Arguments.Where(a => a.StartsWith(name) && int.TryParse(a.Substring(name.Length), out _)).Select(a => int.Parse(a.Substring(name.Length))).DefaultIfEmpty(dflt).First();

        public override void OnMissionTick(float dt)
        {
            double now = _wall.Elapsed.TotalMilliseconds;
            if (_lastTick >= 0 && _phase == 3) _frames.Add(now - _lastTick);
            if (_lastTick >= 0 && (_phase == 4 || _phase == 5)) _loadFrames.Add(now - _lastTick);
            _lastTick = now;
            _t += dt;
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                Record($"SPIKE ERROR in phase {_phase}: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e)}");
                Finish("error");
            }
        }

        private void Tick()
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            switch (_phase)
            {
                case 0:
                    if (loader == null || Mission.MainAgent == null || Campaign.Current == null) return;
                    if (!loader.StreamComplete(_id) || !loader.NavLoaded(_id))
                    {
                        if (_t > 600f) Finish($"{_id} never finished streaming");
                        return;
                    }
                    if (_ready < 0f) _ready = _t;
                    if (_t - _ready < 8f) return;   // let the last pieces' bodies and the frame settle
                    if (!SiegeLayer.Exists(Mission.SceneName, _id))
                    {
                        Finish($"no siege layer for {_id} in {Mission.SceneName} (tools/world/siege_layer.py)");
                        return;
                    }
                    Record($"siege spike: {_id} streamed in at t={_ready:F0}s; attackers {_att}, defenders {_def}, {_secs} s");
                    _phase = 1;
                    break;
                case 1:
                    _memBefore = Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
                    loader.SetGates(_id, false);
                    _layer = SiegeLayer.Begin(Mission, _id);
                    Record($"layer: {_layer.StepCount} load steps{(_spread ? ", loading over frames (4 ms a frame)" : "")}");
                    _phase = 4;
                    break;
                case 4:
                    if (!_layer.Step(Mission, _spread ? 4.0 : double.MaxValue)) return;
                    Record($"layer: loaded -- {_layer.Report}; private memory {_memBefore} -> {Process.GetCurrentProcess().PrivateMemorySize64 >> 20} MB" +
                           (_spread ? $"; frames while loading: {LoadFrames()}" : ""));
                    if (_preload > 0)
                    {
                        _layer.ShelveEngines(true);
                        _shelvedUntil = _t + _preload;
                        _phase = 5;
                        break;
                    }
                    Setup(loader);
                    _phase = 2;
                    break;
                case 5:
                    if (_t < _shelvedUntil) return;
                    Record($"engines shelved for {_preload} s; frames meanwhile: {LoadFrames()}");
                    Setup(loader);
                    _phase = 2;
                    break;
                case 2:
                    Spawn();
                    _started = _t;
                    _lastAssaultTick = _t;
                    _next = _t + 5f;
                    _phase = 3;
                    break;
                case 3:
                    _assault.Tick(Mission, _t - _lastAssaultTick);
                    _lastAssaultTick = _t;
                    while (_assault.Events.Count > _eventsSeen) Record("  EVENT " + _assault.Events[_eventsSeen++]);
                    if (_t >= _next)
                    {
                        _next = _t + 10f;
                        Status();
                    }
                    int a = _mine.Count(x => x.IsActive() && x.Team == _assault.Attackers), d = _mine.Count(x => x.IsActive() && x.Team == _assault.Defenders);
                    if (AutoTest.Arguments.Contains("shots"))
                    {
                        if (_t - _started > 20f) Shot("siege_20s");
                        if (_t - _started > 90f) Shot("siege_90s");
                        if (_t - _started > 200f) Shot("siege_200s");
                        if (_t - _started > 300f) Shot("siege_300s");
                    }
                    if (_t - _started > _secs || _assault.Outcome != SiegeAssault.Result.Undecided)
                    {
                        Status();
                        Finish(_assault.Outcome != SiegeAssault.Result.Undecided ? $"{_assault.Outcome} after {_assault.DecidedAfter:F0} s" : $"time ({_secs} s), undecided");
                    }
                    break;
            }
        }

        private string LoadFrames()
        {
            if (_loadFrames.Count == 0) return "none";
            string r = $"{_loadFrames.Count} frames, avg {_loadFrames.Average():F1} ms, worst {_loadFrames.Max():F0} ms, {_loadFrames.Count(f => f > 100)} over 100 ms, " +
                       $"{_loadFrames.Count(f => f > 1000)} over 1 s";
            _loadFrames.Clear();
            return r;
        }

        private void Setup(NativeSettlementLoader loader)
        {
            var clock = Stopwatch.StartNew();
            Team attackers = Mission.AttackerTeam, defenders = Mission.DefenderTeam;
            Record($"teams: attackers {(attackers != null ? attackers.TeamIndex.ToString() : "NONE")}, defenders {(defenders != null ? defenders.TeamIndex.ToString() : "NONE")} (player team {Mission.PlayerTeam?.TeamIndex}), teams {Mission.Teams.Count}");
            var att = new List<SiegeEngineType> { DefaultSiegeEngineTypes.Ladder, DefaultSiegeEngineTypes.Ladder, DefaultSiegeEngineTypes.Ladder,
                                                  DefaultSiegeEngineTypes.Ladder, DefaultSiegeEngineTypes.SiegeTower, DefaultSiegeEngineTypes.Ram };
            var def = new List<SiegeEngineType> { DefaultSiegeEngineTypes.Ballista };
            if (BattleSettings.SiegePathSearchCap > 0) _capScope = AStarCapPatch.Scope(BattleSettings.SiegePathSearchCap);
            _assault = SiegeAssault.Begin(Mission, _layer, attackers, defenders, att, def);
            Record($"assault: {_assault.Report}");
            if (AutoTest.Arguments.Contains("battlemode"))
            {
                // Native siege missions run in Battle mode (MissionCombatantsLogic.AfterStart); the open world is StartUp.
                Mission.SetMissionMode(MissionMode.Battle, false);
                Record($"mission mode set to {Mission.Mode}");
            }
            Record($"setup total {clock.ElapsedMilliseconds} ms; Harmony tag queries narrowed {SiegeScope.TagQueriesFiltered}, results dropped {SiegeScope.TagResultsDropped}");
            ReachabilityGuard.Exempt = a => _mine.Contains(a);
            if (Mission.MainAgent != null)
            {
                Mission.MainAgent.SetMortalityState(Agent.MortalityState.Invulnerable);
                // Watch from just inside the gate.
                List<Vec3> gates = loader.GatePositions(_id);
                if (gates.Count > 0)
                {
                    Vec3 g = gates.OrderBy(p => (p.AsVec2 - _layer.Centre).Length).First();
                    Vec2 inward = (_layer.Centre - g.AsVec2).Normalized();
                    Vec2 at = g.AsVec2 + inward * 25f;
                    Vec3 pos = new Vec3(at.x, at.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(at.x, at.y, g.z + 5f)));
                    Mission.MainAgent.TeleportToPosition(pos);
                    Mission.MainAgent.LookDirection = new Vec3(-inward.x, -inward.y, 0.15f).NormalizedCopy();
                }
            }
        }

        private void Spawn()
        {
            var clock = Stopwatch.StartNew();
            Vec2 c = _layer.Centre;
            float reach = _layer.Outer + 150f;
            // The siege's own spawn set (the layer's battle_set): the peacetime world has a civilian one of its own,
            // whose attacker points lie inside the town.
            var layerTree = new List<GameEntity>();
            foreach (GameEntity r in _layer.Roots)
            {
                var sub = new List<GameEntity>();
                r.GetChildrenRecursive(ref sub);
                layerTree.AddRange(sub);
            }
            List<Vec3> Points(params string[] tags) => layerTree.Where(e => tags.Any(e.HasTag)).Select(e => e.GlobalPosition).ToList();
            List<Vec3> attPts = Points("attacker_infantry", "attacker_ranged").Where(p => !SiegeScope.IsInside(p.AsVec2)).ToList();
            List<Vec3> defPts = Points("defender_infantry", "defender_ranged");
            var dps = _assault.DeploymentPoints;
            if (attPts.Count == 0)
            {
                Vec2 m = dps.Where(d => d.Side == BattleSideEnum.Attacker).Select(d => d.GameEntity.GlobalPosition.AsVec2).Aggregate(Vec2.Zero, (s, p) => s + p);
                int n = Math.Max(1, dps.Count(d => d.Side == BattleSideEnum.Attacker));
                Vec2 at = m * (1f / n);
                at += (at - c).Normalized() * 40f;
                attPts.Add(new Vec3(at.x, at.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(at.x, at.y, 200f))));
            }
            if (defPts.Count == 0) defPts.Add(new Vec3(c.x, c.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(c.x, c.y, 200f))));
            Record($"spawn points: attackers {string.Join(" ", attPts.Select(P))}, defenders {string.Join(" ", defPts.Select(P))} (centre {c.x:F0},{c.y:F0})");
            CharacterObject[] Troops(string culture) => CharacterObject.All.Where(x => !x.IsHero && x.Culture?.StringId == culture && x.Tier >= 2 && x.Tier <= 4 && x.Occupation == Occupation.Soldier).ToArray();
            CharacterObject[] vl = Troops("vlandia"), em = Troops("empire");
            int sa = SpawnSide(_assault.Attackers, attPts, _att, vl, c), sd = SpawnSide(_assault.Defenders, defPts, _def, em, c);
            Record($"spawned {sa} attackers ({vl.Length} troop types) and {sd} defenders ({em.Length} troop types) in {clock.ElapsedMilliseconds} ms");
            foreach (Team t in new[] { _assault.Attackers, _assault.Defenders })
            {
                foreach (Formation f in t.FormationsIncludingSpecialAndEmpty.Where(f => f.CountOfUnits > 0)) f.SetControlledByAI(true);
                t.QuerySystem.Expire();
                try
                {
                    t.ResetTactic();
                }
                catch (Exception e)
                {
                    Record($"{(t == _assault.Attackers ? "attackers" : "defenders")}: ResetTactic failed: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e, 8)}");
                }
            }
        }

        private int SpawnSide(Team team, List<Vec3> pts, int count, CharacterObject[] pool, Vec2 centre)
        {
            if (pool.Length == 0) return 0;
            CharacterObject[] inf = pool.Where(x => !x.IsRanged && !x.IsMounted).ToArray(), rng = pool.Where(x => x.IsRanged && !x.IsMounted).ToArray();
            int spawned = 0;
            for (int i = 0; i < count; i++)
            {
                bool ranged = rng.Length > 0 && i % 3 == 2;
                CharacterObject ch = ranged ? rng[i % rng.Length] : (inf.Length > 0 ? inf[i % inf.Length] : pool[i % pool.Length]);
                Vec3 p = pts[i % pts.Count];
                int k = i / pts.Count;
                Vec2 xy = p.AsVec2 + new Vec2((k % 8 - 3.5f) * 1.3f, (k / 8 % 8 - 3.5f) * 1.3f);
                var pos = new Vec3(xy.x, xy.y, p.z);
                Vec2 dir = (centre - xy).Normalized();
                Formation f = team.GetFormation(ranged ? FormationClass.Ranged : FormationClass.Infantry);
                try
                {
                    // The open world has no AgentHumanAILogic (native battles add it), so an AI agent gets no
                    // HumanAIComponent and joining a formation throws: spawn outside the formation, add it, then join.
                    var data = new AgentBuildData(ch).Team(team).TroopOrigin(new SimpleAgentOrigin(ch))
                        .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).ClothingColor1(team.Color).ClothingColor2(team.Color2);
                    Agent a = Mission.SpawnAgent(data);
                    if (a == null) continue;
                    if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                    a.Formation = f;
                    // Agents spawn Patrolling and without automatic target selection in the open world (not a battle
                    // mission): they neither draw nor pick enemies (OpenWorldBattles.Enlist does the same).
                    a.SetWatchState(Agent.WatchState.Alarmed);
                    a.SetAutomaticTargetSelection(true);
                    _assault.Power.Add(team, ch);
                    _mine.Add(a);
                    _assault.Enlist(a);
                    spawned++;
                }
                catch (Exception e)
                {
                    if (spawned == 0 && i < 3) Record($"spawn of {ch.StringId} failed: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e, 8)}");
                }
            }
            return spawned;
        }

        private void Status()
        {
            float t = _t - _started;
            double avg = _frames.Count > 0 ? _frames.Average() : 0, worst = _frames.Count > 0 ? _frames.Max() : 0;
            double p95 = _frames.Count > 0 ? _frames.OrderBy(x => x).ElementAt((int)(_frames.Count * 0.95)) : 0;
            int frames = _frames.Count;
            _frames.Clear();
            var att = _mine.Where(x => x.IsActive() && x.Team == _assault.Attackers).ToList();
            var def = _mine.Where(x => x.IsActive() && x.Team == _assault.Defenders).ToList();
            int attInside = att.Count(x => SiegeScope.IsInside(x.Position.AsVec2));
            float groundZ(Agent x) => Mission.Scene.GetTerrainHeight(x.Position.AsVec2, true);
            int attHigh = att.Count(x => x.Position.z - groundZ(x) > 4f), defHigh = def.Count(x => x.Position.z - groundZ(x) > 4f);
            var ladderIds = new HashSet<int>(_layer.NavIds.Values);
            int onScripted = att.Count(x => ladderIds.Contains(x.GetCurrentNavigationFaceId()));
            int deadA = _mine.Count(x => !x.IsActive() && x.Team == _assault.Attackers), deadD = _mine.Count(x => !x.IsActive() && x.Team == _assault.Defenders);
            Record($"t={t:F0}s down: attackers {deadA}, defenders {deadD}; frames {frames}: avg {avg:F1} ms, p95 {p95:F1} ms, worst {worst:F0} ms ({Mission.Agents.Count} agents in mission); " +
                   $"attackers {att.Count} (inside {attInside}, above ground {attHigh}, on scripted faces {onScripted}), defenders {def.Count} (above ground {defHigh}); " +
                   $"inside-face overrides {SiegeScope.InsideOverrides}");
            // Why nobody falls: hostility, drawn weapons, the nearest enemy, watch states.
            int armed(List<Agent> l) => l.Count(x => x.GetPrimaryWieldedItemIndex() != EquipmentIndex.None);
            float nearest = float.MaxValue;
            foreach (Agent x in att.Take(40)) foreach (Agent y in def) nearest = Math.Min(nearest, (x.Position - y.Position).Length);
            Record($"  combat: teams enemies {_assault.Attackers.IsEnemyOf(_assault.Defenders)}/{_assault.Defenders.IsEnemyOf(_assault.Attackers)}; " +
                   $"weapons in hand: attackers {armed(att)}, defenders {armed(def)}; nearest enemy {(nearest < 1e9f ? nearest.ToString("F0") + " m" : "-")}; " +
                   $"watch states: {string.Join(",", att.Concat(def).GroupBy(x => x.CurrentWatchState).Select(g => g.Key + " " + g.Count()))}; " +
                   $"mission mode {Mission.Mode}; missiles fired A/D {_shotsA}/{_shotsD}, missile hits A/D {_missileHitsA}/{_missileHitsD}, " +
                   $"agent hits A/D {_hitsA}/{_hitsD}; ranged with ammo A/D {att.Count(x => x.IsRangedCached && Ammo(x) > 0)}/{def.Count(x => x.IsRangedCached && Ammo(x) > 0)} " +
                   $"of {att.Count(x => x.IsRangedCached)}/{def.Count(x => x.IsRangedCached)}");
            foreach (string line in SiegeDiagnostics.Report(Mission, _layer, _assault, att)) Record("  " + line);
        }

        // Combat counters: missiles fired, missile hits on agents, melee/missile blows registered, per side of the shooter.
        private int _shotsA, _shotsD, _missileHitsA, _missileHitsD, _hitsA, _hitsD;

        public override void OnAgentShootMissile(Agent shooterAgent, EquipmentIndex weaponIndex, Vec3 position, Vec3 velocity, Mat3 orientation, bool hasRigidBody, int forcedMissileIndex)
        {
            if (_assault == null || !_mine.Contains(shooterAgent)) return;
            if (shooterAgent.Team == _assault.Attackers) _shotsA++; else _shotsD++;
        }

        public override void OnMissileHit(Agent attacker, Agent victim, bool isCanceled, AttackCollisionData collisionData)
        {
            if (_assault == null || attacker == null || victim == null || !_mine.Contains(attacker)) return;
            if (attacker.Team == _assault.Attackers) _missileHitsA++; else _missileHitsD++;
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_assault == null || affectorAgent == null || !_mine.Contains(affectorAgent)) return;
            if (affectorAgent.Team == _assault.Attackers) _hitsA++; else _hitsD++;
        }

        private static int Ammo(Agent a)
        {
            int n = 0;
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                MissionWeapon w = a.Equipment[i];
                if (!w.IsEmpty && w.IsAnyConsumable()) n += w.Amount;
            }
            return n;
        }

        /// <summary>The navmesh face at a point: index, id (group) and island, ignoring and then honouring disabled faces.</summary>
        private string Face(Vec3 p)
        {
            var any = PathFaceRecord.NullFaceRecord;
            var enabled = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref any, p, false);
            Mission.Scene.GetNavMeshFaceIndex(ref enabled, p, true);
            return $"({p.x:F0},{p.y:F0},{p.z:F1}) face {any.FaceIndex} id {any.FaceGroupIndex} island {any.FaceIslandIndex}" +
                   (enabled.FaceIndex == any.FaceIndex ? "" : $" [enabled: {enabled.FaceIndex}]");
        }

        private string PathLen(Vec3 a, Vec3 b)
        {
            var wa = new WorldPosition(Mission.Scene, a);
            var wb = new WorldPosition(Mission.Scene, b);
            bool ok = Mission.Scene.GetPathDistanceBetweenPositions(ref wa, ref wb, 0.3f, out float d);
            return ok && d < 1e20f ? d.ToString("F0") + " m" : "NO PATH";
        }

        private static string Prop(object o, string name)
        {
            try { return o.GetType().GetProperty(name)?.GetValue(o)?.ToString() ?? ""; }
            catch (Exception) { return "?"; }
        }

        private static string P(Vec3 p) => $"({p.x:F0},{p.y:F0},{p.z:F0})";

        private readonly HashSet<string> _shots = new HashSet<string>();

        private void Shot(string tag)
        {
            if (!_shots.Add(tag)) return;
            try
            {
                string dir = Path.Combine(ModulePaths.Own, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, tag + ".png"));
            }
            catch (Exception) { }
        }

        private void Finish(string why)
        {
            if (_phase == 99) return;
            Record($"siege spike finished: {why}");
            try
            {
                _assault?.End(Mission);
                foreach (Agent a in _mine.Where(x => x.IsActive()).ToList()) a.FadeOut(true, true);
                _layer?.Unload(Mission);
                Record($"layer unloaded; private memory now {Process.GetCurrentProcess().PrivateMemorySize64 >> 20} MB (before the layer {_memBefore} MB)");
            }
            catch (Exception e)
            {
                Record($"cleanup failed: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e)}");
            }
            ReachabilityGuard.Exempt = null;
            _capScope?.Dispose();
            _capScope = null;
            _phase = 99;
            Running = false;
        }

        /// <summary>The mission ended (or the spike was removed) mid-run: the statics it set go back to rest.</summary>
        protected override void OnEndMission() => Abandon();

        public override void OnRemoveBehavior()
        {
            Abandon();
            base.OnRemoveBehavior();
        }

        private void Abandon()
        {
            if (_phase != 99 && _assault != null)
            {
                try { TeamAISiegeComponent.OnMissionFinalize(); } catch (Exception) { }
            }
            _phase = 99;
            _capScope?.Dispose();
            _capScope = null;
            SiegeScope.ResetAll();
            Running = false;
        }

        private void Record(string line)
        {
            _out.Add(line);
            Log.Info("siege spike: " + line);
            try { File.WriteAllLines(Path.Combine(ModulePaths.Own, "siege_spike.txt"), _out); } catch (IOException) { }
        }
    }
}
