using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.CampaignSystem.TroopSuppliers;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// The campaign's siege assaults fought in place, in the open world, where the settlement stands.
    /// <para>The way in is native: the siege menu's "Lead an assault" (or the encounter's attack, or defending a town
    /// the enemy storms) reaches PlayerSiege.StartSiegeMission, which asks CampaignMission.OpenSiegeMissionWithDeployment
    /// for a siege mission; <see cref="SiegePatches"/> answers with the running open world instead and hands the call's
    /// arguments (the engines the camp built, the walls' hit points, the player's side) here.</para>
    /// <para>Here: the settlement's siege layer (loaded ahead, in steps, while the player's siege camp stands near it),
    /// the native assault set up in place (<see cref="SiegeAssault"/>), both sides' men from the MapEvent's own troop
    /// suppliers (PartyGroupTroopSupplier, as a native siege mission spawns them) on the layer's battle set, topped up
    /// as men fall, up to battle_settings.txt's battle size. Every fall, wound, rout and hit goes back through the
    /// men's origins as native BattleAgentLogic reports it; the end is native BattleEndLogic's (a side with nobody on
    /// the field or to come; the defenders pulled back into the keep when enough fled), and the result is handed to
    /// the campaign as the siege mission's CampaignMissionComponent and CampaignSiegeStateHandler hand it over --
    /// SetPlayerVictorious / SetPlayerSiegeContinueWithDefenderPullBack, CampaignBattleResult, the engines' states,
    /// Settlement.SetNextSiegeState -- then the encounter menu applies it (PlayerEncounter.Update), as after the
    /// native mission: the town taken, the lord's hall, captivity.</para>
    /// <para>The player walking away from the fight is the mission's retreat; the player falling ends their part in it
    /// (as a native player knocked out leaves the mission): no result, the encounter menu decides what follows.</para>
    /// </summary>
    public sealed class CampaignAssault : MissionLogic
    {
        public static CampaignAssault Instance => Mission.Current?.GetMissionBehavior<CampaignAssault>();

        /// <summary>An assault is being readied or fought (the open world's player fight: the encounter menu stays
        /// hidden, the escort stands down, OpenWorldBattles leaves the encounter alone).</summary>
        public static bool Running => Instance?.Busy == true;

        /// <summary>Within this distance of the player a besieged settlement's layer can take an assault.</summary>
        private const float AssaultRange = 1200f;
        /// <summary>The player's own siege: its layer loads ahead within this distance, and goes beyond UnloadRange.
        /// (Settlement pieces stream out beyond 3,200 m; the layer must be gone before what it hid is.)</summary>
        private const float PreloadRange = 900f, UnloadRange = 2000f;
        private const double PreloadBudgetMs = 4, ReadyingBudgetMs = 30;
        private const float RetreatDistance = 250f, RetreatSeconds = 8f, KnockedOutSeconds = 6f;

        private enum Phase { Idle, Loading, Fighting }

        private Phase _phase;
        private bool Busy => _phase != Phase.Idle;
        private readonly Dictionary<string, SiegeLayer> _layers = new Dictionary<string, SiegeLayer>();
        /// <summary>Layers an assault has used, with when they go: a layer serves one assault (its deployment points and
        /// engines are spent, as a native siege mission's scene is), and the next assault loads it afresh. Unloaded a few
        /// seconds after the fight, once the men on its ladders and towers have faded out.</summary>
        private readonly Dictionary<string, float> _spent = new Dictionary<string, float>();
        private float _t, _scan;

        // The assault.
        private MapEvent _event;
        private string _id;
        private bool _playerAttacker;
        private List<MissionSiegeWeapon> _attackerEngines, _defenderEngines;
        private float[] _wallHitPoints;
        private bool _hasTower;
        private SiegeLayer _layer;
        private SiegeAssault _assault;
        private float _requestedAt, _startedAt, _awayFor, _downAt = -1f;
        private Team _playerTeamBefore;
        // The player's command of their side in the assault (user, build 32: "I can't command them").
        private SideCommand _command;
        private IAgentOriginBase _playerOrigin, _playerOriginBefore;
        private MissionMode _modeBefore;
        private Func<Agent, bool> _exemptBefore;
        private IDisposable _capScope;
        private readonly Dictionary<BattleSideEnum, PartyGroupTroopSupplier> _suppliers = new Dictionary<BattleSideEnum, PartyGroupTroopSupplier>();
        private readonly Dictionary<BattleSideEnum, Queue<IAgentOriginBase>> _queue = new Dictionary<BattleSideEnum, Queue<IAgentOriginBase>>();
        private readonly Dictionary<BattleSideEnum, List<Vec3>> _infantryPoints = new Dictionary<BattleSideEnum, List<Vec3>>(), _rangedPoints = new Dictionary<BattleSideEnum, List<Vec3>>();
        private readonly Dictionary<BattleSideEnum, int> _slot = new Dictionary<BattleSideEnum, int>();
        private readonly Dictionary<Agent, BattleSideEnum> _side = new Dictionary<Agent, BattleSideEnum>();
        private SiegeAftermath.Tally _tally = new SiegeAftermath.Tally();
        private int _spawned, _noGround;
        private double _spawnMs;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Logic;

        /// <summary>Test / status line.</summary>
        public string Status => _phase == Phase.Idle ? $"idle; layers {string.Join(", ", _layers.Select(kv => $"{kv.Key} {kv.Value.StepsDone}/{kv.Value.StepCount}"))}"
            : _phase == Phase.Loading ? $"readying {_id}: layer step {_layer?.StepsDone}/{_layer?.StepCount}"
            : $"assault on {_id} {_t - _startedAt:F0} s: attackers {_assault.Standing(_assault.Attackers)}+{Reserve(BattleSideEnum.Attacker)}, defenders " +
              $"{_assault.Standing(_assault.Defenders)}+{Reserve(BattleSideEnum.Defender)}; {_tally.Killed} killed, {_tally.Wounded} wounded, {_tally.Routed} fled; outcome {_assault.Outcome}" +
              $"{(_assault.Outcome != SiegeAssault.Result.Undecided ? $" ({_assault.DecidedBecause}){(_assault.Settled ? "" : ", playing out")}" : _assault.Rules.Foothold ? ", attackers hold a foothold" : "")}";

        public SiegeAssault Assault => _assault;
        /// <summary>How the last assault was decided (its rules' outcome and why; Undecided if it ended otherwise).</summary>
        public (SiegeAssault.Result Outcome, string Because) Last { get; private set; } = (SiegeAssault.Result.Undecided, "");
        /// <summary>Tests: the attackers this assault put on the field.</summary>
        public IEnumerable<Agent> Attackers => _side.Where(kv => kv.Value == BattleSideEnum.Attacker).Select(kv => kv.Key);
        public SiegeLayer LayerOf(string id) => _layers.TryGetValue(id, out SiegeLayer l) ? l : null;

        // ---- The way in --------------------------------------------------------------------------------------------

        /// <summary>Whether this open world fights the MapEvent's assault in place (OpenWorldBattles then leaves it to
        /// the encounter menu, whose attack comes here through PlayerSiege.StartSiegeMission).</summary>
        public static bool Owns(MapEvent ev) =>
            ev != null && ev.IsSiegeAssault && ev.MapEventSettlement != null && Instance?.CanFightAt(ev.MapEventSettlement.StringId) == true;

        private bool CanFightAt(string id)
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || !SiegeLayer.Exists(Mission.SceneName, id) || !loader.StreamComplete(id) || !loader.NavLoaded(id)) return false;
            Vec2 c = loader.Centre(id);
            return c.IsValid && (c - PlayerPosition).Length < AssaultRange;
        }

        private Vec2 _lastPlayerPosition;

        private Vec2 PlayerPosition
        {
            get
            {
                if (Mission.MainAgent != null && Mission.MainAgent.IsActive()) _lastPlayerPosition = Mission.MainAgent.Position.AsVec2;
                return _lastPlayerPosition;
            }
        }

        /// <summary>From the CampaignMission.OpenSiegeMissionWithDeployment prefix: the assault begins (true), or the
        /// open world cannot fight this one in place (false: the call goes on natively).</summary>
        internal bool TryBegin(float[] wallHitPoints, bool hasAnySiegeTower, List<MissionSiegeWeapon> attackerEngines,
                               List<MissionSiegeWeapon> defenderEngines, bool isPlayerAttacker, bool isSallyOut, bool isReliefForceAttack)
        {
            MapEvent ev = PlayerEncounter.Battle ?? MobileParty.MainParty.MapEvent;
            CampaignSettlement s = ev?.MapEventSettlement;
            if (ev != null && (ev.IsNavalMapEvent || ev.IsBlockade || ev.IsBlockadeSallyOut))
            {
                Log.Info($"siege: {ev.EventType} at {s?.StringId ?? "?"} left to NavalFight");
                return false;
            }
            if (Busy || ev == null || s == null || isSallyOut || !CanFightAt(s.StringId))
            {
                Log.Info($"siege: assault at {s?.StringId ?? "?"} not fought in place ({(Busy ? "one is running" : ev == null ? "no battle" : isSallyOut ? "a sally-out" : "no layer, or not streamed in near the player")})");
                return false;
            }
            if (_spent.ContainsKey(s.StringId) && _layers.TryGetValue(s.StringId, out SiegeLayer used))
            {
                // A new assault right after the last one: its spent layer goes now, a fresh one loads.
                _spent.Remove(s.StringId);
                used.Unload(Mission);
                _layers.Remove(s.StringId);
            }
            _event = ev;
            _id = s.StringId;
            _playerAttacker = isPlayerAttacker;
            _attackerEngines = attackerEngines ?? new List<MissionSiegeWeapon>();
            _defenderEngines = defenderEngines ?? new List<MissionSiegeWeapon>();
            _wallHitPoints = wallHitPoints ?? new float[0];
            _hasTower = hasAnySiegeTower;
            if (!_layers.TryGetValue(_id, out _layer)) _layers[_id] = _layer = SiegeLayer.Begin(Mission, _id);
            _phase = Phase.Loading;
            _requestedAt = _t;
            Log.Info($"siege: assault on {s.Name} ({_id}) in place -- player {(isPlayerAttacker ? "attacking" : "defending")}{(isReliefForceAttack ? " (relief force)" : "")}, " +
                     $"engines {string.Join(",", _attackerEngines.Select(w => w.Type.StringId))} vs {string.Join(",", _defenderEngines.Select(w => w.Type.StringId))}, " +
                     $"walls {string.Join("/", _wallHitPoints.Select(h => h.ToString("P0")))}; layer {(_layer.Loaded ? "ready" : $"at step {_layer.StepsDone}/{_layer.StepCount}")}");
            if (!_layer.Loaded) Say($"The assault on {s.Name} is being readied...");
            return true;
        }

        // ---- Per frame ---------------------------------------------------------------------------------------------

        /// <summary>The siege A* cap goes once the player's siege is over (no siege event, no assault, no hall fight).</summary>
        private void ReleaseCapWhenSiegeEnds()
        {
            if (_capScope == null || _phase != Phase.Idle || LordsHallFight.Running || PlayerSiege.PlayerSiegeEvent != null) return;
            _capScope.Dispose();
            _capScope = null;
            Log.Info("siege: the siege is over -- A* cap released");
        }

        public override void OnMissionTick(float dt)
        {
            ReleaseCapWhenSiegeEnds();
            long perfStart = Perf.Start();
            try { TickBody(dt); }
            catch (Exception e)
            {
                Log.Info($"siege: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e, 8)}");
                if (_phase != Phase.Idle) Finish("an error", null);
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void TickBody(float dt)
        {
            _t += dt;
            if (Campaign.Current == null) return;
            if ((_scan -= dt) <= 0f)
            {
                _scan = 1f;
                ScanSieges();
            }
            switch (_phase)
            {
                case Phase.Idle:
                    // The player's own siege camp: its layer loads a few ms a frame (an engine's initialisation is one
                    // step of 1.5-6 s on the whole-map navmesh, the rest is spread thin).
                    SiegeLayer pre = _layers.Values.FirstOrDefault(l => !l.Loaded);
                    if (pre != null && pre.Step(Mission, PreloadBudgetMs)) pre.ShelveEngines(true);
                    break;
                case Phase.Loading:
                    if (_event.IsFinalized || PlayerEncounter.Current == null)
                    {
                        Finish("the battle ended before the assault", null);
                        return;
                    }
                    if (_layer.Step(Mission, ReadyingBudgetMs)) StartFight();
                    break;
                case Phase.Fighting:
                    Fight(dt);
                    break;
            }
        }

        /// <summary>Once a second: the player's siege layer loads ahead when its settlement is streamed in near them;
        /// layers of sieges that are over, or of settlements the player left far behind, are unloaded.</summary>
        private void ScanSieges()
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null) return;
            Vec2 me = PlayerPosition;
            foreach (KeyValuePair<string, SiegeLayer> kv in _layers.ToList())
            {
                if (Busy && kv.Key == _id) continue;
                if (_spent.TryGetValue(kv.Key, out float goAt) && _t >= goAt)
                {
                    Log.Info($"siege: layer {kv.Key} unloaded (its assault is over)");
                    _spent.Remove(kv.Key);
                    kv.Value.Unload(Mission);
                    _layers.Remove(kv.Key);
                    continue;
                }
                CampaignSettlement s = CampaignSettlement.Find(kv.Key);
                Vec2 c = loader.Centre(kv.Key);
                bool besieged = s != null && s.IsUnderSiege;
                bool far = !c.IsValid || (c - me).Length > UnloadRange;
                if (besieged && !far) continue;
                Log.Info($"siege: layer {kv.Key} unloaded ({(far ? "the player is far away" : "the siege is over")})");
                kv.Value.Unload(Mission);
                _layers.Remove(kv.Key);
            }
            // The player's own siege, else a friendly town under siege they stand in or by (DefendFromInside: its defence
            // can be joined).
            CampaignSettlement mine = PlayerSiege.BesiegedSettlement ?? DefendFromInside.Wanted;
            // (Only while the walls stand: after a pull-back the fight goes on in the lord's hall.)
            if (mine == null || _layers.ContainsKey(mine.StringId) || !BattleSettings.SiegePreload || mine.CurrentSiegeState != CampaignSettlement.SiegeState.OnTheWalls) return;
            string id = mine.StringId;
            Vec2 at = loader.Centre(id);
            if (!at.IsValid || (at - me).Length > PreloadRange || !loader.StreamComplete(id) || !loader.NavLoaded(id) || !SiegeLayer.Exists(Mission.SceneName, id)) return;
            Log.Info($"siege: {(mine == PlayerSiege.BesiegedSettlement ? "the player's siege of" : "the besieged town the player can defend,")} {mine.Name} -- its layer loads ahead");
            _layers[id] = SiegeLayer.Begin(Mission, id);
        }

        // ---- The assault -------------------------------------------------------------------------------------------

        private void StartFight()
        {
            var clock = Stopwatch.StartNew();
            Team attackers = Mission.AttackerTeam, defenders = Mission.DefenderTeam;
            if (attackers == null || defenders == null)
            {
                Finish("the open world has no attacker / defender teams", null);
                return;
            }
            Mission.GetMissionBehavior<NativeSettlementLoader>()?.SetGates(_id, false);
            // The player's side: as native Mission.JoinEnemyTeam, the player's team becomes the side they fight on.
            Team mine = _playerAttacker ? attackers : defenders;
            if (Mission.PlayerTeam != mine)
            {
                _playerTeamBefore = Mission.PlayerTeam;
                Mission.PlayerTeam = mine;
            }
            Agent me = Mission.MainAgent;
            if (me != null && me.Team != mine) me.SetTeam(mine, true);
            // The siege AI's path searches capped for the assault only (walkers elsewhere stay uncapped).
            if (BattleSettings.SiegePathSearchCap > 0 && _capScope == null) _capScope = AStarCapPatch.Scope(BattleSettings.SiegePathSearchCap);
            _assault = SiegeAssault.Begin(Mission, _layer, attackers, defenders, _attackerEngines, _defenderEngines, _wallHitPoints, _hasTower);
            _assault.PullBackEnabled = _playerAttacker;   // BattleEndLogic.EnableEnemyDefenderPullBack: the player's assault
            // A night infiltration's open outer gate is used up here (SiegeStealthEffects; SiegeInfiltration sets it).
            if (BattleSettings.SiegeStealthEffects) SiegeStealthEffects.OpenPendingGate(_id, attackers);
            _command = SideCommand.Give(mine, Mission.MainAgent, "in the assault");
            // The player is not enlisted (their troop slot is taken out of the queue): while they stand, their side is
            // not beaten -- a native battle does not end with the player up (LordsHallFight guards the same).
            BattleSideEnum mySide = _playerAttacker ? BattleSideEnum.Attacker : BattleSideEnum.Defender;
            _assault.Reserve = s => Reserve(s) + (s == mySide && _downAt < 0f && Mission.MainAgent != null && Mission.MainAgent.IsActive() ? 1 : 0);
            // Round 3 (not yet run): what the decisive-end rules measure against -- each side's men at the start, and
            // the lord's hall door (the keep rule, and where pulled-back defenders walk to).
            _assault.InitialAttackers = _event.AttackerSide.TroopCount;
            _assault.InitialDefenders = _event.DefenderSide.TroopCount;
            _assault.KeepDoor = Interiors.Interiors.DoorFrame(_id, "lordshall")?.Door;
            _assault.OnRouted = a =>
            {
                _tally.Routed++;
                if (a.Origin is PartyGroupAgentOrigin) a.Origin.SetRouted(false);
            };
            // Native siege missions run in battle mode (MissionCombatantsLogic.AfterStart).
            _modeBefore = Mission.Mode;
            Mission.SetMissionMode(MissionMode.Battle, false);
            _exemptBefore = ReachabilityGuard.Exempt;
            Func<Agent, bool> before = _exemptBefore;
            ReachabilityGuard.Exempt = a => _side.ContainsKey(a) || before?.Invoke(a) == true;
            // Men: the MapEvent's suppliers, each man an allocated troop with the origin that reports back.
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                _suppliers[side] = new PartyGroupTroopSupplier(_event, side);
                _queue[side] = new Queue<IAgentOriginBase>();
                _slot[side] = 0;
            }
            // The player's own men walking with them (Gameplay/Party/PartyPresence) stand down: the assault's men come from the
            // MapEvent's supplier, so the walkers would be doubles. The column forms again from the roster afterwards.
            Gameplay.Party.PartyPresence presence = Gameplay.Party.PartyPresence.Instance;
            if (presence != null)
            {
                List<Agent> walkers = presence.TakeMen(MobileParty.MainParty, Mission.MainAgent != null ? Mission.MainAgent.Position.AsVec2 : Vec2.Zero, 1e6f);
                foreach (Agent w in walkers) SafeFade.Leave(w);   // (siege_fades_safe: never a horse dropped under a fading rider)
                if (walkers.Count > 0) Log.Info($"siege: {walkers.Count} men walking with the player stand down for the assault");
            }
            FindSpawnPoints();
            PlacePlayer(me);
            _startedAt = _t;
            _awayFor = 0f;
            _downAt = -1f;
            _phase = Phase.Fighting;
            int perSide = MaxPerSide;
            Say($"The assault on {CampaignSettlement.Find(_id)?.Name} begins! ({_event.AttackerSide.TroopCount} attackers against {_event.DefenderSide.TroopCount} defenders)");
            Log.Info($"siege: assault on {_id} begins {_t - _requestedAt:F0} s after the attack -- set up in {clock.ElapsedMilliseconds} ms; {_event.AttackerSide.TroopCount} vs " +
                     $"{_event.DefenderSide.TroopCount} men, up to {perSide} a side on the field; spawn points attackers {_infantryPoints[BattleSideEnum.Attacker].Count}+" +
                     $"{_rangedPoints[BattleSideEnum.Attacker].Count}, defenders {_infantryPoints[BattleSideEnum.Defender].Count}+{_rangedPoints[BattleSideEnum.Defender].Count}; " +
                     $"layer: {_layer.Report}");
        }

        private static int MaxPerSide => Math.Max(10, BattleSettings.BattleSize / 2);

        private int Reserve(BattleSideEnum side)
        {
            if (!_suppliers.TryGetValue(side, out PartyGroupTroopSupplier s)) return 0;
            return _queue[side].Count + (s.AnyTroopRemainsToBeSupplied ? Math.Max(0, s.NumTroopsNotSupplied) : 0);
        }

        /// <summary>The layer's battle set (the siege's own spawn points: the world's civilian set has attackers inside
        /// the town): attacker_infantry / attacker_ranged outside the walls, defender_infantry / defender_ranged.</summary>
        private void FindSpawnPoints()
        {
            // The layer's own siege battle set first (sp_battle_set at the siege level: its spawn points carry their tags
            // from the prefab). The interior circle is no test here: on cwe_naval_full it reaches over the siege set's
            // attacker points just outside the walls. Scene-wide around the settlement only if the layer has none.
            Vec2 at0 = _layer.Centre;
            float reach = _layer.Outer + 200f;
            var layerTree = new List<GameEntity>();
            foreach (GameEntity r in _layer.Roots)
            {
                var sub = new List<GameEntity>();
                r.GetChildrenRecursive(ref sub);
                layerTree.AddRange(sub);
            }
            List<Vec3> Points(string tag, bool outside)
            {
                List<Vec3> own = layerTree.Where(e => e.HasTag(tag)).Select(e => e.GlobalPosition).ToList();
                if (own.Count > 0) return own;
                return Mission.Scene.FindEntitiesWithTag(tag).Select(e => e.GlobalPosition)
                    .Where(p => (p.AsVec2 - at0).Length <= reach && (!outside || !SiegeScope.IsInside(p.AsVec2))).ToList();
            }
            _infantryPoints[BattleSideEnum.Attacker] = Points("attacker_infantry", true);
            _rangedPoints[BattleSideEnum.Attacker] = Points("attacker_ranged", true);
            _infantryPoints[BattleSideEnum.Defender] = Points("defender_infantry", false);
            _rangedPoints[BattleSideEnum.Defender] = Points("defender_ranged", false);
            string P(List<Vec3> l) => string.Join(" ", l.Select(p => $"({p.x:F0},{p.y:F0}) {(p.AsVec2 - at0).Length:F0} m{(SiegeScope.IsInside(p.AsVec2) ? " in" : "")}"));
            Log.Info($"siege: spawn points -- attackers infantry {P(_infantryPoints[BattleSideEnum.Attacker])}, ranged {P(_rangedPoints[BattleSideEnum.Attacker])}; " +
                     $"defenders infantry {P(_infantryPoints[BattleSideEnum.Defender])}, ranged {P(_rangedPoints[BattleSideEnum.Defender])}");
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                if (_infantryPoints[side].Count == 0) _infantryPoints[side].AddRange(_rangedPoints[side]);
                if (_rangedPoints[side].Count == 0) _rangedPoints[side].AddRange(_infantryPoints[side]);
            }
            Vec2 c = _layer.Centre;
            if (_infantryPoints[BattleSideEnum.Attacker].Count == 0)
            {
                // No attacker set: in front of the attackers' deployment points, 40 m further out.
                var dps = _assault.DeploymentPoints.Where(d => d.Side == BattleSideEnum.Attacker).Select(d => d.GameEntity.GlobalPosition.AsVec2).ToList();
                Vec2 at = dps.Count > 0 ? dps.Aggregate(Vec2.Zero, (s, p) => s + p) * (1f / dps.Count) : c + new Vec2(_layer.Outer, 0f);
                at += (at - c).Normalized() * 40f;
                var p3 = new Vec3(at.x, at.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(at.x, at.y, 300f)));
                _infantryPoints[BattleSideEnum.Attacker].Add(p3);
                _rangedPoints[BattleSideEnum.Attacker].Add(p3);
            }
            if (_infantryPoints[BattleSideEnum.Defender].Count == 0)
            {
                var p3 = new Vec3(c.x, c.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(c.x, c.y, 300f)));
                _infantryPoints[BattleSideEnum.Defender].Add(p3);
                _rangedPoints[BattleSideEnum.Defender].Add(p3);
            }
        }

        /// <summary>The player with their side's men, as a siege mission deploys them: moved to their side's nearest
        /// spawn point when further than 60 m from it.</summary>
        private void PlacePlayer(Agent me)
        {
            if (me == null || !me.IsActive()) return;
            BattleSideEnum side = _playerAttacker ? BattleSideEnum.Attacker : BattleSideEnum.Defender;
            Vec3 best = _infantryPoints[side].OrderBy(p => (p.AsVec2 - me.Position.AsVec2).LengthSquared).First();
            if ((best.AsVec2 - me.Position.AsVec2).Length <= 60f) return;
            me.TeleportToPosition(best);
            Vec2 toward = (_layer.Centre - best.AsVec2).Normalized();
            me.LookDirection = new Vec3(toward.x, toward.y, 0f);
            Log.Info($"siege: the player joins the {side.ToString().ToLower()}s at ({best.x:F0},{best.y:F0})");
        }

        private void Fight(float dt)
        {
            if (_event.IsFinalized || PlayerEncounter.Current == null)
            {
                Finish("the campaign ended the battle", null);
                return;
            }
            if (_assault.Outcome == SiegeAssault.Result.Undecided) Reinforce();
            _assault.Tick(Mission, dt);
            if (_assault.Outcome != SiegeAssault.Result.Undecided && _assault.Settled)
            {
                // The player's own assault beaten back: as native when the player retreats from the siege mission -- what
                // fell is already reported, no result, and the siege menu goes on (continue_siege_after_attack). VERIFY the
                // menus that follow on the laptop (test plan T5).
                if (_assault.Outcome == SiegeAssault.Result.AttackersRepulsed && _playerAttacker) Finish("the attackers fall back: " + _assault.DecidedBecause, null);
                else Finish($"{_assault.Outcome}: {_assault.DecidedBecause}", _assault.Outcome);
                return;
            }
            if (_assault.Outcome != SiegeAssault.Result.Undecided) return;   // the pull-back plays out
            Agent me = Mission.MainAgent;
            if (_downAt >= 0f)
            {
                if (_t - _downAt > KnockedOutSeconds) Finish("the player was struck down", null);
                return;
            }
            if (me == null || !me.IsActive()) return;
            // Walking away from the walls is the mission's retreat.
            float d = (me.Position.AsVec2 - _layer.Centre).Length;
            _awayFor = d > _layer.Outer + RetreatDistance ? _awayFor + dt : 0f;
            if (_awayFor > RetreatSeconds) Finish("the player left the field", null);
        }

        /// <summary>Each side topped up to the battle size from its supplier, a few men a frame (both sides in turn), on
        /// the layer's battle set: infantry at the infantry points, ranged at the ranged ones; on foot, as natively in
        /// sieges.</summary>
        private void Reinforce()
        {
            long until = Stopwatch.GetTimestamp() + (long)(BattleSettings.SpawnBudgetMs * Stopwatch.Frequency / 1000.0);
            int max = MaxPerSide;
            var sides = new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender };
            for (int turn = 0; Stopwatch.GetTimestamp() < until; turn++)
            {
                bool any = false;
                foreach (BattleSideEnum side in sides)
                {
                    Team team = side == BattleSideEnum.Attacker ? _assault.Attackers : _assault.Defenders;
                    if (_assault.Standing(team) >= max || Mission.AllAgents.Count + 2 > SiegeAftermath.AgentCap - 80) continue;
                    IAgentOriginBase o = NextOrigin(side);
                    if (o == null) continue;
                    any = true;
                    long t0 = Stopwatch.GetTimestamp();
                    if (!Spawn(side, team, o)) _queue[side].Enqueue(o);   // tried again later rather than lost
                    _spawnMs += (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    if (Stopwatch.GetTimestamp() >= until) break;
                }
                if (!any) break;
            }
        }

        private IAgentOriginBase NextOrigin(BattleSideEnum side)
        {
            Queue<IAgentOriginBase> q = _queue[side];
            if (q.Count == 0)
            {
                PartyGroupTroopSupplier s = _suppliers[side];
                if (!s.AnyTroopRemainsToBeSupplied) return null;
                foreach (IAgentOriginBase o in s.SupplyTroops(Math.Min(50, Math.Max(1, s.NumTroopsNotSupplied))))
                {
                    if (o.Troop == CharacterObject.PlayerCharacter)
                    {
                        // The player's own troop slot: their agent takes this origin (hits score for the hero, the fall
                        // is reported for them), as a native mission spawns the player from it.
                        _playerOrigin = o;
                        Agent me = Mission.MainAgent;
                        if (me != null && me.IsActive())
                        {
                            _playerOriginBefore = me.Origin;
                            me.Origin = o;
                        }
                        continue;
                    }
                    q.Enqueue(o);
                }
            }
            return q.Count > 0 ? q.Dequeue() : null;
        }

        private bool Spawn(BattleSideEnum side, Team team, IAgentOriginBase origin)
        {
            var troop = (CharacterObject)origin.Troop;
            bool ranged = troop.IsRanged;
            List<Vec3> pts = ranged ? _rangedPoints[side] : _infantryPoints[side];
            Vec2 centre = _layer.Centre;
            for (int tries = 0; tries < 8; tries++)
            {
                int i = _slot[side]++;
                Vec3 p = pts[i % pts.Count];
                // A spiral of slots about the point (golden angle, 1.4 m apart): every man his own spot, however many come.
                int k = i / pts.Count;
                float r = 1.4f * (float)Math.Sqrt(k), ang = k * 2.39996f;
                Vec2 xy = p.AsVec2 + new Vec2(r * (float)Math.Cos(ang), r * (float)Math.Sin(ang));
                var pos = new Vec3(xy.x, xy.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(xy.x, xy.y, p.z + 2f)));
                // Off the navmesh (inside a wall, over a ditch): the next slot -- an agent put there sends the engine on a
                // whole-world nearest-face search.
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, pos, true);
                if (!face.IsValid())
                {
                    _noGround++;
                    continue;
                }
                Vec2 dir = (centre - xy).Normalized();
                if (side == BattleSideEnum.Defender) dir = -dir;
                try
                {
                    var data = new AgentBuildData(troop).Team(team).TroopOrigin(origin).Banner(origin.Banner)
                        .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true)
                        .ClothingColor1(team.Color).ClothingColor2(team.Color2);
                    Agent a = Mission.SpawnAgent(data);
                    if (a == null) return false;
                    // The open world has no AgentHumanAILogic (native battles add it): an AI agent gets no
                    // HumanAIComponent, and joining a formation throws without one.
                    if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                    a.Formation = team.GetFormation(ranged ? FormationClass.Ranged : FormationClass.Infantry);
                    // Agents spawn Patrolling and without automatic target selection in the open world.
                    a.SetWatchState(Agent.WatchState.Alarmed);
                    a.SetAutomaticTargetSelection(true);
                    _assault.Power.Add(team, troop);
                    _assault.Enlist(a);
                    _side[a] = side;
                    _spawned++;
                    return true;
                }
                catch (Exception e)
                {
                    if (_spawned == 0) Log.Info($"siege: spawn of {troop.StringId} failed: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e, 6)}");
                    return false;
                }
            }
            return false;
        }

        // ---- Reports back to the campaign, as BattleAgentLogic ------------------------------------------------------

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (_phase != Phase.Fighting) return;
            // (Mission.MainAgent is already null when the player's agent is removed -- OpenWorldBattles keeps the agent
            // for this; the hero's own character is the player's agent.)
            bool player = WorkerMarshal.IsMain(affected) || (WorkerMarshal.IsHuman(affected) && affected.Character == CharacterObject.PlayerCharacter);
            if (player && _downAt < 0f && (state == AgentState.Killed || state == AgentState.Unconscious))
            {
                // The player's fall: wounded (a hero is not killed in the field), as a native battle reports it.
                _downAt = _t;
                try { _playerOrigin?.SetWounded(); } catch (Exception e) { Log.Info($"siege: reporting the player's fall failed: {e.Message}"); }
                Hero.MainHero.HitPoints = 1;
                Say("You were struck down. The assault goes on without you...");
                return;
            }
            if (!_side.ContainsKey(affected) || _assault.WasRouted(affected)) return;   // (a rout is reported as he flees: SiegeAssault.OnRouted)
            SiegeAftermath.ReportRemoved(affected, state, _tally);
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon attackerWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_phase != Phase.Fighting || !_side.ContainsKey(affectedAgent) && affectedAgent != Mission.MainAgent) return;
            SiegeAftermath.ScoreHit(affectedAgent, affectorAgent, attackerWeapon, blow);
        }

        // ---- The end ----------------------------------------------------------------------------------------------

        /// <summary>The assault is over. With an outcome, as the siege mission ends: CampaignMissionComponent hands the
        /// result to the encounter (and the engines' states to the siege), CampaignSiegeStateHandler moves the siege on
        /// (the walls taken: the lord's hall next, or the town); then the encounter menu applies the result. Without one
        /// (a retreat, the player struck down) the encounter menu comes back as after a mission left early. Everyone
        /// still on the field stands down; the layer stays while the siege goes on.</summary>
        private void Finish(string how, SiegeAssault.Result? outcome)
        {
            Phase was = _phase;
            _phase = Phase.Idle;
            if (_assault != null) Last = (_assault.Outcome, _assault.DecidedBecause ?? "");
            bool resultHanded = false;
            string summary = $"assault on {_id} over ({how}) after {(was == Phase.Fighting ? _t - _startedAt : 0f):F0} s: {_tally.Killed} killed, {_tally.Wounded} wounded, {_tally.Routed} fled; spawned {_spawned} " +
                             $"({_spawnMs:F0} ms spawning, {_noGround} slots off the navmesh)";
            try
            {
                if (was == Phase.Fighting)
                {
                    SiegeAftermath.KeepHeroHealth(_side.Keys, Mission.MainAgent, _downAt >= 0f);
                    if (outcome.HasValue && PlayerEncounter.Current != null && !_event.IsFinalized)
                    {
                        HandResult(outcome.Value);
                        resultHanded = true;
                        summary += "; the encounter takes the result";
                    }
                }
            }
            catch (Exception e)
            {
                Log.Info($"siege: handing the result over failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
            // The field clears: survivors stand down (the parties are the campaign's again).
            foreach (Agent a in _side.Keys.Where(a => a.IsActive()).ToList()) SafeFade.Leave(a);   // (siege_fades_safe: Native+0x6E6D4D, run 20261203_172627)
            _side.Clear();
            try { _assault?.End(Mission); } catch (Exception e) { Log.Info($"siege: ending the assault failed: {e.Message}"); }
            // The A* cap stays while the siege goes on (ReleaseCapWhenSiegeEnds): released at the pull-back, the
            // uncapped world flooded the navmesh -- 17-21 s frames before the lord's hall (round 3, rebuilt world).
            if (_assault != null) _spent[_id] = _t + 5f;
            _assault = null;
            if (Mission.Mode == MissionMode.Battle) Mission.SetMissionMode(_modeBefore == MissionMode.Battle ? MissionMode.StartUp : _modeBefore, false);
            ReachabilityGuard.Exempt = _exemptBefore;
            _exemptBefore = null;
            Agent player = Mission.MainAgent;
            if (_playerOriginBefore != null && player != null && player.Origin == _playerOrigin) player.Origin = _playerOriginBefore;
            _playerOrigin = _playerOriginBefore = null;
            _command?.Restore();
            _command = null;
            if (_playerTeamBefore != null)
            {
                Mission.PlayerTeam = _playerTeamBefore;
                if (player != null && player.IsActive()) player.SetTeam(_playerTeamBefore, true);
                _playerTeamBefore = null;
            }
            _suppliers.Clear();
            _queue.Clear();
            Log.Info("siege: " + summary);
            Say(summary);
            // The encounter menu over the world again: it applies the result (or offers what is left to do).
            SiegeAftermath.ShowEncounter(resultHanded);
            if (_downAt >= 0f || player == null || !player.IsActive())
            {
                _downAt = -1f;
                Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
            }
            _event = null;
            _tally = new SiegeAftermath.Tally();
            _spawned = _noGround = 0;
            _spawnMs = 0;
        }

        private void HandResult(SiegeAssault.Result outcome)
        {
            BattleSideEnum mine = _playerAttacker ? BattleSideEnum.Attacker : BattleSideEnum.Defender;
            BattleState state = outcome == SiegeAssault.Result.AttackersWon ? BattleState.AttackerVictory :
                                outcome == SiegeAssault.Result.DefendersWon || outcome == SiegeAssault.Result.AttackersRepulsed ? BattleState.DefenderVictory :
                                BattleState.DefenderPullBack;
            bool playerWon = state == BattleState.AttackerVictory && mine == BattleSideEnum.Attacker || state == BattleState.DefenderVictory && mine == BattleSideEnum.Defender;
            // The enemy retreated (native's "enemy side retreating"): more of the beaten side fled than fell, or the
            // attackers fell back from the walls (round 3: the player defending).
            int fled = mine == BattleSideEnum.Attacker ? _assault.RoutedDefenders : _assault.RoutedAttackers;
            bool enemyRetreated = playerWon && (outcome == SiegeAssault.Result.AttackersRepulsed || fled > (_tally.Killed + _tally.Wounded) / 2);
            SiegeAftermath.HandResult(_event, mine, state, enemyRetreated, _assault.Engines);
        }

        protected override void OnEndMission() => TearDown();

        public override void OnRemoveBehavior()
        {
            TearDown();
            base.OnRemoveBehavior();
        }

        /// <summary>The mission ends (or this leaves it) with or without an assault on: the layers go, and the static
        /// siege state is reset so nothing reaches a later mission.</summary>
        private void TearDown()
        {
            _capScope?.Dispose();
            _capScope = null;
            if (_phase != Phase.Idle)
            {
                try { TeamAISiegeComponent.OnMissionFinalize(); } catch (Exception) { }
                _phase = Phase.Idle;
            }
            foreach (SiegeLayer l in _layers.Values)
            {
                try { l.Unload(Mission); } catch (Exception) { }
            }
            _layers.Clear();
            _spent.Clear();
            SiegeScope.ResetAll();
        }

        private static void Say(string text) => SiegeAftermath.Say(text);
    }
}
