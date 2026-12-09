using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interiors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.TroopSuppliers;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// The siege's last fight, in the settlement's own lord's hall (the interior pocket Gameplay/Interiors streams
    /// above the town), in place of SandBoxMissions.OpenSiegeLordsHallFightMission: after the walls fell with the
    /// defenders pulling back (the siege state is InTheLordsHall), the encounter's attack picks the men
    /// (MenuHelper.EncounterAttackConsequence: the strongest of the player's party and army, the troop selection
    /// taking its preselection here) and asks for the hall mission; <see cref="SiegePatches"/> sends it here.
    /// <para>As the native mission: the defenders from the campaign model's priority list (archers capped), the
    /// attackers from the player's selection, both through the MapEvent's suppliers; the player goes in with them.
    /// Falls, hits and the result go back as in <see cref="CampaignAssault"/>; the attackers taking the hall moves
    /// the siege on (CampaignSiegeStateHandler) and the encounter menu takes the town.</para>
    /// </summary>
    public sealed class LordsHallFight : MissionLogic
    {
        public static LordsHallFight Instance => Mission.Current?.GetMissionBehavior<LordsHallFight>();
        public static bool Running => Instance?._phase > Phase.Idle;

        private enum Phase { Idle, Entering, Fighting }

        private const float EnterTimeout = 60f, KnockedOutSeconds = 6f;

        private Phase _phase;
        private MapEvent _event;
        private string _id;
        private BattleSideEnum _playerSide;
        private FlattenedTroopRoster _attackerList, _defenderList;
        private float _t, _since, _enterTry, _downAt = -1f, _lastCasualty;
        /// <summary>No one fallen for this long: the side with more men standing has the hall.</summary>
        private const float StalemateSeconds = 120f;
        /// <summary>No one fallen for this long: every man is walked at his nearest foe (and one the door cannot reach is
        /// brought back to his side's end), every <see cref="EngageEverySeconds"/> until blood is drawn again.</summary>
        private const float EngageAfterSeconds = 20f, EngageEverySeconds = 6f;
        private float _lastEngage = -1f;
        private int _engagePulses, _engageTeleports;
        private readonly HashSet<Agent> _engaged = new HashSet<Agent>();
        private Team _playerTeamBefore, _attackers, _defenders;
        // The player's command of their side in the hall (user, build 32: "I can't command them"): the player's side's men
        // join formations (infantry / archers), charging until the player orders them.
        private SideCommand _command;
        private readonly HashSet<Formation> _charging = new HashSet<Formation>();
        private MissionMode _modeBefore;
        private Func<Agent, bool> _exemptBefore;
        private IAgentOriginBase _playerOrigin, _playerOriginBefore;
        private readonly Dictionary<BattleSideEnum, PartyGroupTroopSupplier> _suppliers = new Dictionary<BattleSideEnum, PartyGroupTroopSupplier>();
        private readonly Dictionary<BattleSideEnum, int> _toCome = new Dictionary<BattleSideEnum, int>();
        private readonly Dictionary<Agent, BattleSideEnum> _side = new Dictionary<Agent, BattleSideEnum>();
        private SiegeAftermath.Tally _tally = new SiegeAftermath.Tally();
        private InteriorInfo _hall;
        private Vec3 _attackerSpot, _defenderSpot;
        private int _slotA, _slotD;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Logic;

        public string Status => _phase == Phase.Idle ? "idle" : _phase == Phase.Entering ? $"entering the lord's hall of {_id}" :
            $"lord's hall of {_id} {_t - _since:F0} s: attackers {Standing(BattleSideEnum.Attacker)}+{_toCome[BattleSideEnum.Attacker]}, defenders " +
            $"{Standing(BattleSideEnum.Defender)}+{_toCome[BattleSideEnum.Defender]}; {_tally.Killed} killed, {_tally.Wounded} wounded";

        /// <summary>From the OpenSiegeLordsHallFightMission prefix: the fight begins (true), or it goes on natively.</summary>
        internal bool TryBegin(FlattenedTroopRoster attackerPriorityList)
        {
            MapEvent ev = PlayerEncounter.Battle ?? MobileParty.MainParty.MapEvent;
            string id = ev?.MapEventSettlement?.StringId;
            if (_phase != Phase.Idle || id == null || InteriorsApi.DoorFrame(id, "lordshall") == null)
            {
                Log.Info($"siege: lord's hall fight at {id ?? "?"} not fought in place ({(_phase != Phase.Idle ? "one is running" : "no lord's hall interior")})");
                return false;
            }
            var model = Campaign.Current.Models.SiegeLordsHallFightModel;
            _event = ev;
            _id = id;
            _playerSide = ev.PlayerSide;
            // Copies: the lists are empty by the time the player is in the hall (the native caller goes on with its roster
            // once this prefix returns), and MapEventSide.MakeReadyForMission sizes the side by the list -- empty lists
            // made nobody ready: "nobody to fight" in both towns (round 3, 2026-10-18).
            _attackerList = attackerPriorityList != null ? new FlattenedTroopRoster(attackerPriorityList) : null;
            FlattenedTroopRoster defenders = model.GetPriorityListForLordsHallFightMission(ev, BattleSideEnum.Defender, model.MaxDefenderSideTroopCount);
            _defenderList = defenders != null ? new FlattenedTroopRoster(defenders) : null;
            _toCome[BattleSideEnum.Attacker] = Math.Min(model.MaxAttackerSideTroopCount, attackerPriorityList?.Troops.Count() ?? 0);
            _toCome[BattleSideEnum.Defender] = Math.Min(model.MaxDefenderSideTroopCount, _defenderList.Troops.Count());
            _phase = Phase.Entering;
            _since = _t;
            // The siege's A* cap for the hall fight too (entering included): without it failed searches flood the
            // whole-map navmesh (round 3, run 3: 20-30 s frames on the search-slot lock 0x404FB0 while entering).
            _capScope?.Dispose();
            _capScope = BattleSettings.SiegePathSearchCap > 0 ? AStarCapPatch.Scope(BattleSettings.SiegePathSearchCap) : null;
            _enterTry = 0f;
            Log.Info($"siege: lord's hall fight at {id} in place -- {_toCome[BattleSideEnum.Attacker]} attackers against {_toCome[BattleSideEnum.Defender]} defenders");
            SiegeAftermath.Say("You storm the lord's hall...");
            return true;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_phase == Phase.Idle) return;
            try
            {
                if (_event.IsFinalized || PlayerEncounter.Current == null)
                {
                    Finish("the campaign ended the battle", null);
                    return;
                }
                if (_phase == Phase.Entering) Enter(dt);
                else Fight();
            }
            catch (Exception e)
            {
                Log.Info($"siege: lord's hall: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e, 8)}");
                Finish("an error", null);
            }
        }

        /// <summary>The player into the hall (the interior streams in first if need be; on foot: native doors refuse
        /// riders, so the player dismounts).</summary>
        private void Enter(float dt)
        {
            InteriorInfo inside = InteriorsApi.Current;
            if (inside != null && inside.SettlementId == _id && inside.LocationId == "lordshall")
            {
                _hall = inside;
                StartFight();
                return;
            }
            if (_t - _since > EnterTimeout)
            {
                Finish("the lord's hall never became ready", null);
                return;
            }
            if ((_enterTry -= dt) > 0f) return;
            _enterTry = 0.5f;
            EnterResult r = InteriorsApi.Enter(_id, "lordshall");
            if (r == EnterResult.Mounted && Mission.MainAgent != null) Interaction.MountToggle.RequestDismount();   // (inside the controller's frame: a flag set here was wiped)
            else if (r == EnterResult.Unavailable) Finish("the lord's hall is unavailable", null);
        }

        /// <summary>The hall refuses riders, as native doors do: the native dismount toggle is asked for (Agent.Mount on
        /// the own mount); a player dismounts by hand if that does not take. (Taking the controller away, or fading the
        /// horse from under the rider, is the test's business: SiegeCampaignTest.OnFoot.)</summary>
        private void Dismount(Agent me)
        {
            if (me.MountAgent != null) me.Mount(me.MountAgent);
        }

        private void StartFight()
        {
            _attackers = Mission.AttackerTeam;
            _defenders = Mission.DefenderTeam;
            if (_attackers == null || _defenders == null)
            {
                Finish("the open world has no attacker / defender teams", null);
                return;
            }
            Team mine = _playerSide == BattleSideEnum.Attacker ? _attackers : _defenders;
            if (Mission.PlayerTeam != mine)
            {
                _playerTeamBefore = Mission.PlayerTeam;
                Mission.PlayerTeam = mine;
            }
            Agent me = Mission.MainAgent;
            if (me != null && me.Team != mine) me.SetTeam(mine, true);
            _command = SideCommand.Give(mine, me, "in the lord's hall");

            // The player's own men walking with them (Gameplay/Party/PartyPresence) stand down: the hall fight's men come from the
            // MapEvent's supplier, so the walkers would be doubles. The column forms again from the roster afterwards.
            Gameplay.Party.PartyPresence presence = Gameplay.Party.PartyPresence.Instance;
            if (presence != null)
            {
                List<Agent> walkers = presence.TakeMen(MobileParty.MainParty, Mission.MainAgent != null ? Mission.MainAgent.Position.AsVec2 : Vec2.Zero, 1e6f);
                foreach (Agent w in walkers) SafeFade.Leave(w);   // (siege_fades_safe: never a horse dropped under a fading rider)
                if (walkers.Count > 0) Log.Info($"siege: {walkers.Count} men walking with the player stand down for the hall fight");
            }
            var model = Campaign.Current.Models.SiegeLordsHallFightModel;
            int archers = model.MaxDefenderArcherCount;
            Log.Info($"siege: lord's hall of {_id}: priority lists {_attackerList?.Count() ?? -1} attackers, {_defenderList?.Count() ?? -1} defenders (as the suppliers are made)");
            _suppliers[BattleSideEnum.Defender] = new PartyGroupTroopSupplier(_event, BattleSideEnum.Defender, _defenderList, (desc, party) =>
            {
                if (!party.GetTroop(desc).IsRanged) return true;
                if (archers <= 0) return false;
                archers--;
                return true;
            });
            _suppliers[BattleSideEnum.Attacker] = new PartyGroupTroopSupplier(_event, BattleSideEnum.Attacker, _attackerList, null);
            // Why a side has nobody ready: MapEventSide.MakeReady shares the side's size between its parties by their
            // healthy men at the map event's start (HealthyManCountAtStart / HealthyTroopCountAtMapEventStart).
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                MapEventSide es = _event.GetMapEventSide(side);
                var ready = typeof(MapEventSide).GetField("_readyTroopsPriorityList", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(es) as System.Collections.ICollection;
                Log.Info($"siege: lord's hall of {_id}: {side} ready {ready?.Count.ToString() ?? "?"}, healthy at start {es.HealthyTroopCountAtMapEventStart}, parties " +
                         string.Join(", ", es.Parties.Select(p => $"{p.Party.Name} start {p.HealthyManCountAtStart} now {p.Party.NumberOfHealthyMembers}")));
            }
            // What the suppliers draw on (round 3: both supplied nobody, the fight sat at 0+0 for minutes).
            MapEvent now = PlayerEncounter.Battle ?? MobileParty.MainParty.MapEvent;
            Log.Info($"siege: lord's hall of {_id}: map event {(_event == now ? "still the encounter's" : now == null ? "GONE from the encounter" : "REPLACED in the encounter")}, " +
                     $"finalized {_event.IsFinalized}, attackers {_event.AttackerSide.TroopCount} (ready {_event.AttackerSide.HasReadyTroops}, list {_attackerList?.Troops.Count() ?? 0}), " +
                     $"defenders {_event.DefenderSide.TroopCount} (ready {_event.DefenderSide.HasReadyTroops}, list {_defenderList?.Troops.Count() ?? 0})");
            // Attackers come in at the door; the defenders hold the far end of the hall.
            _attackerSpot = _hall.Entry;
            // The far end the attackers can reach: the farthest spot was a gallery 6 m up (z 673 against 667) where the
            // last defenders stood out of reach -- 14 against 4 for 100 s, no blow struck, until the stalemate (round 3).
            // ...and on the door's own floor: a gallery spot 6 m up passed the path check (its point resolved to the
            // floor below), and the hall sat 19 against 18 with every man 6.0 m from his foe -- straight under him (run 064413).
            _defenderSpot = _hall.Spots.Select(s => s.Frame.origin).Where(p => Math.Abs(p.z - _hall.Entry.z) < 1.5f)
                .OrderByDescending(p => (p - _hall.Entry).LengthSquared)
                .FirstOrDefault(p => Reachable(_hall.Entry, p));
            if (!_defenderSpot.IsValid || _defenderSpot == Vec3.Zero) _defenderSpot = _hall.Entry;
            Log.Info($"siege: lord's hall of {_id}: defenders at ({_defenderSpot.x:F1},{_defenderSpot.y:F1},{_defenderSpot.z:F1}), " +
                     $"{_hall.Spots.Count(sp => !Reachable(_hall.Entry, sp.Frame.origin))} of {_hall.Spots.Count} hall spots unreachable from the door");
            _modeBefore = Mission.Mode;
            Mission.SetMissionMode(MissionMode.Battle, false);
            _exemptBefore = ReachabilityGuard.Exempt;
            Func<Agent, bool> before = _exemptBefore;
            ReachabilityGuard.Exempt = a => _side.ContainsKey(a) || before?.Invoke(a) == true;
            _phase = Phase.Fighting;
            _since = _t;
            // Everyone now, in the frame the suppliers were made: a campaign tick in between lets the map event simulate,
            // and MapEventSide.EndSimulation clears the ready troops -- the suppliers then gave nobody (round 3).
            Spawn(all: true);
            Log.Info($"siege: lord's hall of {_id}: the fight begins (attackers at ({_attackerSpot.x:F0},{_attackerSpot.y:F0},{_attackerSpot.z:F0}), " +
                     $"defenders at ({_defenderSpot.x:F0},{_defenderSpot.y:F0},{_defenderSpot.z:F0}))");
        }

        private int Standing(BattleSideEnum side) => _side.Count(kv => kv.Value == side && kv.Key.IsActive());

        private void Fight()
        {
            Spawn();
            int att = Standing(BattleSideEnum.Attacker) + _toCome[BattleSideEnum.Attacker], def = Standing(BattleSideEnum.Defender) + _toCome[BattleSideEnum.Defender];
            if (_side.Count == 0 && att == 0 && def == 0)
            {
                Finish("nobody to fight: the suppliers gave no troops", null);
                return;
            }
            if (_side.Count > 0 && def == 0)
            {
                Finish("the hall is taken", BattleState.AttackerVictory);
                return;
            }
            if (_side.Count > 0 && att == 0 && (_downAt >= 0f || _playerSide != BattleSideEnum.Attacker || Mission.MainAgent == null || !Mission.MainAgent.IsActive()))
            {
                Finish("the hall holds", BattleState.DefenderVictory);
                return;
            }
            if (_downAt >= 0f)
            {
                if (_t - _downAt > KnockedOutSeconds) Finish("the player was struck down", null);
                return;
            }
            float quiet = _t - Math.Max(_lastCasualty, _since);
            if (quiet >= EngageAfterSeconds && _t - _lastEngage >= EngageEverySeconds) Engage(quiet);
            else if (quiet < EngageAfterSeconds && _engaged.Count > 0) Release();
            // A stalemate: the last men out of reach of each other (round 3: 14 against 6 standing after 916 s, one man
            // killed in the last ten minutes). The side with more men standing has the hall.
            if (_side.Count > 0 && _t - Math.Max(_lastCasualty, _since) > StalemateSeconds)
            {
                int a = Standing(BattleSideEnum.Attacker), d = Standing(BattleSideEnum.Defender);
                Finish($"a stalemate ({a} against {d} standing, nobody fallen for {StalemateSeconds:F0} s)", a > d ? BattleState.AttackerVictory : BattleState.DefenderVictory);
                return;
            }
            // Leaving the hall is the mission's retreat.
            if (!InteriorsApi.IsInside) Finish("the player left the hall", null);
        }

        /// <summary>Everyone in at once, a few a frame (the hall holds a few dozen at most), in a block at each end.</summary>
        private void Spawn(bool all = false)
        {
            long until = all ? long.MaxValue : Stopwatch.GetTimestamp() + (long)(BattleSettings.SpawnBudgetMs * Stopwatch.Frequency / 1000.0);
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Defender, BattleSideEnum.Attacker })
            {
                Team team = side == BattleSideEnum.Attacker ? _attackers : _defenders;
                while (_toCome[side] > 0 && Stopwatch.GetTimestamp() < until && Mission.AllAgents.Count + 2 < SiegeAftermath.AgentCap - 80)
                {
                    IAgentOriginBase o = _suppliers[side].SupplyOneTroop();
                    if (o == null)
                    {
                        _toCome[side] = 0;
                        break;
                    }
                    if (o.Troop == CharacterObject.PlayerCharacter)
                    {
                        _playerOrigin = o;
                        Agent me = Mission.MainAgent;
                        if (me != null && me.IsActive())
                        {
                            _playerOriginBefore = me.Origin;
                            me.Origin = o;
                        }
                        continue;
                    }
                    _toCome[side]--;
                    Vec3 at = side == BattleSideEnum.Attacker ? _attackerSpot : _defenderSpot;
                    Vec3 other = side == BattleSideEnum.Attacker ? _defenderSpot : _attackerSpot;
                    int k = side == BattleSideEnum.Attacker ? _slotA++ : _slotD++;
                    Agent a = SpawnOne(o, team, at, other, k);
                    if (a != null) _side[a] = side;
                    if (a != null && side == _playerSide && _command != null) JoinFormation(a, team);
                    else if (_spawnFailures++ < 3) Log.Info($"siege: lord's hall of {_id}: no spawn spot for {o.Troop?.Name} near ({at.x:F1},{at.y:F1},{at.z:F1})");
                }
            }
        }

        private int _spawnFailures;

        /// <summary>One of the player's side's men into his team's infantry or archers, so the player's orders reach him (a
        /// man without a formation hears none). A formation the hall takes is set to charge first: the man fights by his own
        /// choices as before, and the formation's order left from the assault (a wall or gate position) does not walk him off.</summary>
        private void JoinFormation(Agent a, Team team)
        {
            try
            {
                // The open world has no AgentHumanAILogic: joining a formation throws without a HumanAIComponent.
                if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                bool ranged = ((CharacterObject)a.Character).IsRanged;
                Formation f = team.GetFormation(ranged ? FormationClass.Ranged : FormationClass.Infantry);
                if (_charging.Add(f)) f.SetMovementOrder(MovementOrder.MovementOrderCharge);
                a.Formation = f;
            }
            catch (Exception e)
            {
                if (_spawnFailures++ < 6) Log.Info($"siege: lord's hall of {_id}: {a.Name} joined no formation: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The quiet hall brought to blows (run 20261018_203312: 14 against 4 for 100 s, no blow struck -- the
        /// men have no orders, only their own target selection, and the last defenders stood where it led nobody). Each
        /// man is walked at his nearest foe (a scripted position at the foe, renewed every pulse); one the door cannot
        /// reach is put back at his side's end first.</summary>
        private void Engage(float quiet)
        {
            _lastEngage = _t;
            var standing = _side.Where(kv => kv.Key.IsActive()).ToList();
            Agent me = Mission.MainAgent != null && Mission.MainAgent.IsActive() ? Mission.MainAgent : null;
            int walked = 0, back = 0, near = 0;
            var gaps = new List<float>();
            foreach (var kv in standing)
            {
                Agent a = kv.Key;
                if (a == me || a.IsPlayerControlled) continue;
                // The player ordered his formation something else (hold, follow, ...): the order stands.
                if (a.Formation != null && _charging.Contains(a.Formation) &&
                    a.Formation.GetReadonlyMovementOrderReference().OrderType != OrderType.Charge) continue;
                try
                {
                    if (!Reachable(a.Position, _hall.Entry))
                    {
                        Vec3 home = kv.Value == BattleSideEnum.Attacker ? _attackerSpot : _defenderSpot;
                        a.TeleportToPosition(home);
                        back++;
                    }
                    var foes = standing.Where(o => o.Value != kv.Value).Select(o => o.Key).ToList();
                    if (me != null && kv.Value != _playerSide) foes.Add(me);
                    Agent foe = foes.OrderBy(o => (o.Position - a.Position).LengthSquared).FirstOrDefault();
                    if (foe == null) continue;
                    float gap = (foe.Position - a.Position).Length;
                    gaps.Add(gap);
                    // Within reach of a foe: his own combat AI fights (a scripted walk held men standing next to their
                    // foes, no blow struck for 120 s -- run 045835, 36 walked, 19 against 17).
                    if (gap < 6f)
                    {
                        if (_engaged.Remove(a)) a.DisableScriptedMovement();
                        near++;
                        continue;
                    }
                    WorldPosition at = foe.GetWorldPosition();
                    a.SetScriptedPosition(ref at, false, Agent.AIScriptedFrameFlags.None);
                    _engaged.Add(a);
                    walked++;
                }
                catch (Exception e)
                {
                    if (_spawnFailures++ < 6) Log.Info($"siege: lord's hall of {_id}: engaging {a.Name} failed: {e.GetType().Name}: {e.Message}");
                }
            }
            _engageTeleports += back;
            if (_engagePulses++ % 5 == 0)
                Log.Info($"siege: lord's hall of {_id}: quiet for {quiet:F0} s ({Standing(BattleSideEnum.Attacker)} against {Standing(BattleSideEnum.Defender)}) -- " +
                         $"{walked} walked at their nearest foe, {near} within 6 m left to fight, {back} out of the door's reach put back (pulse {_engagePulses}); " +
                         $"nearest foe {(gaps.Count > 0 ? $"{gaps.Min():F1}..{gaps.Max():F1} m, median {gaps.OrderBy(g => g).ElementAt(gaps.Count / 2):F1} m" : "none")}");
        }

        /// <summary>Blood drawn again: the men go back to their own choices.</summary>
        private void Release()
        {
            foreach (Agent a in _engaged)
            {
                try { if (a.IsActive()) a.DisableScriptedMovement(); } catch (Exception) { }
            }
            _engaged.Clear();
        }

        private bool Reachable(Vec3 from, Vec3 to)
        {
            var a = new WorldPosition(Mission.Scene, from);
            var b = new WorldPosition(Mission.Scene, to);
            return Mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.3f, out float d) && d < 1e20f;
        }

        private Agent SpawnOne(IAgentOriginBase origin, Team team, Vec3 at, Vec3 facing, int k)
        {
            var troop = (CharacterObject)origin.Troop;
            Vec2 dir = (facing.AsVec2 - at.AsVec2).Normalized();
            Vec2 side90 = new Vec2(-dir.y, dir.x);
            for (int tries = 0; tries < 6; tries++, k += 7)
            {
                int row = k / 6, col = k % 6;
                // The block grows into the hall (toward the other side): grown behind the far end, rows stood past the
                // hall's own wall, off the navmesh or out of reach (run 20261018_203312's last four defenders).
                Vec2 xy = at.AsVec2 + dir * (row * 1.2f) + side90 * ((col - 2.5f) * 1.1f);
                var pos = new Vec3(xy.x, xy.y, at.z);
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, pos, true);
                // The pocket's faces may read as disabled to this lookup: every man of both sides found "no face" and the
                // hall fight ended with nobody spawned (round 3). Try again without the disabled check; the last try takes
                // the spot as it is (the hall's own floor height).
                if (!face.IsValid()) Mission.Scene.GetNavMeshFaceIndex(ref face, pos, false);
                if (!face.IsValid() && tries < 5) continue;
                // On this floor and reachable from the door; the last try takes the side's own spot (reachable by choice).
                if (face.IsValid())
                {
                    var fc = Vec3.Zero;
                    Mission.Scene.GetNavMeshCenterPosition(face.FaceIndex, ref fc);
                    if (Math.Abs(fc.z - at.z) > 2f || !Reachable(_hall.Entry, pos))
                    {
                        if (tries < 5) continue;
                        pos = at;
                    }
                }
                try
                {
                    var data = new AgentBuildData(troop).Team(team).TroopOrigin(origin).Banner(origin.Banner)
                        .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true)
                        .ClothingColor1(team.Color).ClothingColor2(team.Color2);
                    Agent a = Mission.SpawnAgent(data);
                    if (a == null) return null;
                    a.SetWatchState(Agent.WatchState.Alarmed);
                    a.SetAutomaticTargetSelection(true);
                    return a;
                }
                catch (Exception e)
                {
                    Log.Info($"siege: lord's hall spawn of {troop.StringId} failed: {e.GetType().Name}: {e.Message}");
                    return null;
                }
            }
            return null;
        }

        protected override void OnEndMission()
        {
            _phase = Phase.Idle;
            ReleaseCap();
            SiegeScope.ResetAll();
        }

        public override void OnRemoveBehavior()
        {
            _phase = Phase.Idle;
            ReleaseCap();
            SiegeScope.ResetAll();
            base.OnRemoveBehavior();
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (_phase != Phase.Fighting) return;
            // Only the hall's own men: the open world's walkers come and go all the time and kept the stalemate away.
            if (_side.ContainsKey(affected)) _lastCasualty = _t;
            // (Mission.MainAgent is already null when the player's agent is removed -- OpenWorldBattles keeps the agent
            // for this; the hero's own character is the player's agent.)
            bool player = WorkerMarshal.IsMain(affected) || (WorkerMarshal.IsHuman(affected) && affected.Character == CharacterObject.PlayerCharacter);
            if (player && _downAt < 0f && (state == AgentState.Killed || state == AgentState.Unconscious))
            {
                _downAt = _t;
                try { _playerOrigin?.SetWounded(); } catch (Exception e) { Log.Info($"siege: reporting the player's fall failed: {e.Message}"); }
                Hero.MainHero.HitPoints = 1;
                return;
            }
            if (_side.ContainsKey(affected)) SiegeAftermath.ReportRemoved(affected, state, _tally);
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon attackerWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_phase != Phase.Fighting || !_side.ContainsKey(affectedAgent) && affectedAgent != Mission.MainAgent) return;
            SiegeAftermath.ScoreHit(affectedAgent, affectorAgent, attackerWeapon, blow);
        }

        private IDisposable _capScope;

        private void ReleaseCap()
        {
            _capScope?.Dispose();
            _capScope = null;

        }

        private void Finish(string how, BattleState? state)
        {
            Phase was = _phase;
            _phase = Phase.Idle;
            ReleaseCap();
            Release();
            if (was == Phase.Fighting) Log.Info($"siege: lord's hall of {_id}: {_engagePulses} engage pulses, {_engageTeleports} men put back within the door's reach");
            bool handed = false;
            try
            {
                if (was == Phase.Fighting)
                {
                    SiegeAftermath.KeepHeroHealth(_side.Keys, Mission.MainAgent, _downAt >= 0f);
                    if (state.HasValue && PlayerEncounter.Current != null && !_event.IsFinalized)
                    {
                        SiegeAftermath.HandResult(_event, _playerSide, state.Value, false, null);
                        handed = true;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Info($"siege: lord's hall result failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
            foreach (Agent a in _side.Keys.Where(a => a.IsActive()).ToList()) SafeFade.Leave(a);   // (siege_fades_safe: Native+0x6E6D4D, run 20261203_172627)
            _side.Clear();
            if (was == Phase.Fighting)
            {
                if (Mission.Mode == MissionMode.Battle) Mission.SetMissionMode(_modeBefore == MissionMode.Battle ? MissionMode.StartUp : _modeBefore, false);
                ReachabilityGuard.Exempt = _exemptBefore;
            }
            _exemptBefore = null;
            Agent player = Mission.MainAgent;
            if (_playerOriginBefore != null && player != null && player.Origin == _playerOrigin) player.Origin = _playerOriginBefore;
            _playerOrigin = _playerOriginBefore = null;
            _command?.Restore();
            _command = null;
            _charging.Clear();
            if (_playerTeamBefore != null)
            {
                Mission.PlayerTeam = _playerTeamBefore;
                if (player != null && player.IsActive()) player.SetTeam(_playerTeamBefore, true);
                _playerTeamBefore = null;
            }
            if (InteriorsApi.IsInside && player != null && player.IsActive()) InteriorsApi.Exit();
            string summary = $"lord's hall of {_id}: {how} -- {_tally.Killed} killed, {_tally.Wounded} wounded";
            Log.Info("siege: " + summary + (handed ? "; the encounter takes the result" : ""));
            SiegeAftermath.Say(summary);
            SiegeAftermath.ShowEncounter(handed);
            if (_downAt >= 0f || player == null || !player.IsActive()) Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
            _downAt = -1f;
            _suppliers.Clear();
            _tally = new SiegeAftermath.Tally();
            _slotA = _slotD = 0;
            _event = null;
            _hall = null;
        }
    }
}
