using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Helpers;
using NavalDLC.Missions.AI.Tactics;
using NavalDLC.Missions.AI.TeamAI;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.TroopSuppliers;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CalradiaWorldEngine.Gameplay.Sieges;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// VC1: the player's sea battle fought ship to ship in the running world, on War Sails' own mission logic, with the
    /// native aftermath (tools/design/VANILLA_COMPLETENESS.md, VC1; entry points checked against the NavalDLC
    /// decompile). What NavalMissions.OpenNavalBattleMission builds as a new mission, done here on the live one:
    /// <list type="number">
    /// <item>Ships: the player's (the one the hero is aboard, or the flagship spawned under them), the player's other
    /// ships and allies' beside it, the enemy parties' ships (the mirror's ship where it was shown, NavalPartyMirror),
    /// up to <see cref="MaxShipsPerSide"/> a side. NavalWorldLogic.Spawn (the freeze fixes) as everywhere.</item>
    /// <item>Teams: the open world's player team and OpenWorldBattles' enemy team (the first Defender and Attacker
    /// teams, so the DLC's per-role ship tables see them as PlayerTeam / EnemyTeam). Mission.PlayerEnemyTeam is set
    /// to the enemy team for the fight (the DLC's HUD and orders read it), back to what it was after.</item>
    /// <item>Team AI: NavalMissionCombatantsLogic.EarlyStart replayed on both teams (MissionTeamAIType NavalBattle,
    /// TeamAINavalComponent, TacticNavalBalancedOffense, + TacticNavalLineDefense for the defender), installed before
    /// the crews come so formations get the naval behaviours, then TeamAI.OnDeploymentFinished (its ship lookup). All
    /// of it taken off again after: the team AI, order controllers, detachment ticking and AI control as they were.</item>
    /// <item>Crews: the MapEvent's own PartyGroupTroopSupplier origins (each fall, wound and hit reports to the MapEvent,
    /// as BattleAgentLogic: SiegeAftermath), spawned onto each ship's crew frames and added to it
    /// (NavalAgentsLogic.AddAgentToShip; not the DLC's spawn logic, which picks teams by side role only). A crew that
    /// was already aboard the player's ship keeps fighting with origins swapped in. Below-deck men top a crew up.</item>
    /// <item>ShipCollisionOutcomeLogic for ramming damage. Not added: the DLC's NavalBattleEndLogic (ending it ends
    /// the mission), ShipRetreatLogic and the boundary / deployment logics (the world has no battle boundary), and
    /// SeaPathfindingEnabled (it switches off navmesh face id 1 scene-wide).</item>
    /// <item>The end, checked every 0.5 s: a side with nobody left on deck and nothing to send (beaten), or the
    /// enemy's ships all more than <see cref="EscapeDistance"/> m away for <see cref="EscapeTime"/> s (escaped).
    /// Then as after a native naval mission: ships of the beaten parties to PlayerEncounter.CapturedShipsInEncounter
    /// (as NavalBattleEndLogic), the result to the encounter (SetPlayerVictorious, CampaignBattleResult), and the
    /// "encounter" menu runs PlayerEncounter.Update: casualties, loot, prisoners, LootShips (PortStateHelper.OpenAsLoot).</item>
    /// <item>Afterwards the fight's other ships are taken away once out of sight (or after a minute).</item>
    /// </list>
    /// </summary>
    public class NavalFight : MissionLogic
    {
        public static int MaxShipsPerSide = 4, MaxShipsPerParty = 2, MaxCrewPerShip = 30, TopUpPerTick = 4;
        public static float EscapeDistance = 1500f, EscapeTime = 20f;

        public sealed class FightShip
        {
            public MissionShip Ship;
            public BattleSideEnum Side;
            public PartyBase Party;
            public bool Spawned;       // ours (taken away after the fight); the player's boarded ship is not
            public bool Joined;        // its crew has joined it (ShipOrder.FormationJoinShip)
        }

        private static readonly PropertyInfo TeamAIProperty = typeof(Team).GetProperty("TeamAI");
        private static readonly PropertyInfo PlayerEnemyProperty = typeof(Mission.TeamCollection).GetProperty("PlayerEnemy");
        private static readonly FieldInfo TickDetachmentsField = AccessTools.Field(typeof(Team), "_tickDetachments");
        private static readonly FieldInfo CustomOrdersField = AccessTools.Field(typeof(Team), "_alreadyHasCustomOrderController");

        public static NavalFight Instance => Mission.Current?.GetMissionBehavior<NavalFight>();

        private MapEvent _ev;
        private BattleSideEnum _mine, _theirs;
        private readonly HashSet<MapEvent> _fought = new HashSet<MapEvent>(), _failed = new HashSet<MapEvent>();
        private readonly List<FightShip> _ships = new List<FightShip>();
        private readonly Dictionary<Agent, FightShip> _crew = new Dictionary<Agent, FightShip>();
        private readonly Dictionary<Agent, IAgentOriginBase> _originBefore = new Dictionary<Agent, IAgentOriginBase>();
        private readonly Dictionary<BattleSideEnum, List<PartyGroupAgentOrigin>> _below = new Dictionary<BattleSideEnum, List<PartyGroupAgentOrigin>>();
        private readonly Dictionary<Agent, Formation> _landFormation = new Dictionary<Agent, Formation>();
        private readonly List<(MissionShip Ship, float Until)> _leftovers = new List<(MissionShip, float)>();
        private IAgentOriginBase _playerOrigin, _playerOriginBefore;
        private Team _player, _enemy, _playerEnemyBefore;
        private Mission.MissionTeamAITypeEnum _aiTypeBefore;
        private readonly Dictionary<Team, (TeamAIComponent AI, OrderController Master, OrderController Player, bool Tick, bool Custom)> _teamBefore =
            new Dictionary<Team, (TeamAIComponent, OrderController, OrderController, bool, bool)>();
        private readonly Dictionary<Formation, bool> _aiControlBefore = new Dictionary<Formation, bool>();
        private NavalShipsLogic _shipsLogic;
        private NavalAgentsLogic _agentsLogic;
        private ShipCollisionOutcomeLogic _collisions;
        private bool _engaging, _playerDown;
        private float _t, _next, _escapeFor, _startedAt, _respawnAt = -1f;
        private readonly SiegeAftermath.Tally _tally = new SiegeAftermath.Tally();

        public bool Active { get; private set; }
        public int Fights { get; private set; }
        public int BridgesConnected { get; private set; }
        public int BoardingOrders { get; private set; }
        public int ShipsSunk { get; private set; }
        public int Spawned { get; private set; }
        public int Killed => _tally.Killed;
        public int Wounded => _tally.Wounded;
        public int Routed => _tally.Routed;
        public int CapturedShips { get; private set; }
        public float StartedAt => _startedAt;
        public string LastOutcome { get; private set; } = "";
        public MapEvent Event => _ev;
        public MissionShip PlayerShip { get; private set; }
        public IEnumerable<FightShip> Ships => _ships;
        public IEnumerable<MissionShip> ShipsOf(BattleSideEnum side) => _ships.Where(s => s.Side == side).Select(s => s.Ship);
        public int OnDeck(BattleSideEnum side) => _crew.Count(kv => kv.Value.Side == side && kv.Key.IsActive());
        public int BelowDeck(BattleSideEnum side) => _below.TryGetValue(side, out var l) ? l.Count : 0;
        public BattleSideEnum PlayerSide => _mine;

        /// <summary>This MapEvent is fought here now, or was and its result waits for the encounter menu.</summary>
        public bool Owns(MapEvent ev) => ev != null && (Active && ev == _ev || _fought.Contains(ev));

        public IEnumerable<string> Report()
        {
            foreach (FightShip s in _ships)
            {
                int deck = _crew.Count(kv => kv.Value == s && kv.Key.IsActive());
                yield return $"{s.Side} {s.Party?.Name}: {s.Ship.ShipOrigin.Name} ({s.Ship.ShipOrigin.Hull.StringId}), {deck} on deck, " +
                             $"{s.Ship.Physics.LinearVelocity.Length:F1} m/s, {s.Ship.Physics.NavalSinkingState}, connected {s.Ship.GetIsConnected()}, " +
                             $"{(PlayerShip != null && s.Ship != PlayerShip ? $"{(s.Ship.GlobalFrame.origin - PlayerShip.GlobalFrame.origin).Length:F0} m from the player's ship" : "the player's ship")}";
            }
        }

        // ---------------------------------------------------------------- the hand-off

        /// <summary>NavalFightGate: the player's sea battle is attacked the native way, the encounter menu's "attack"
        /// (BeHostileAction, then CampaignMission.OpenNavalBattleMission -- caught by NavalBattlePatches, which calls
        /// <see cref="BeginFromOpener"/> -- then PlayerEncounter.StartAttackMission and MapEvent.BeginWait). If that
        /// failed before the opener, the fight begins here directly with the same bookkeeping.</summary>
        public bool Engage(MapEvent ev)
        {
            if (Active || _failed.Contains(ev) || PlayerEncounter.Current == null) return Active && ev == _ev;
            _engaging = true;
            try
            {
                MenuHelper.EncounterAttackConsequence(null);
            }
            catch (Exception e)
            {
                Log.Info($"naval fight: the encounter's attack failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
            finally
            {
                _engaging = false;
            }
            if (!Active && !_failed.Contains(ev) && Begin(ev, out string why))
            {
                try
                {
                    PlayerEncounter.StartAttackMission();
                    ev.BeginWait();
                }
                catch (Exception e)
                {
                    Log.Info($"naval fight: StartAttackMission / BeginWait failed: {e.GetType().Name}: {e.Message}");
                }
            }
            if (!Active)
            {
                _failed.Add(ev);
                Log.Info("naval fight: could not begin -- the battle is fought on foot (OpenWorldBattles)");
            }
            return Active;
        }

        /// <summary>From the OpenNavalBattleMission prefixes: true = fought here (the opener returns the running world's
        /// mission); false = the native naval mission opens (outside the gate) or nothing (inside it).</summary>
        internal bool BeginFromOpener(out bool swallow)
        {
            swallow = _engaging;
            MapEvent ev = PlayerEncounter.Battle ?? MobileParty.MainParty.MapEvent;
            if (Active) return ev == _ev;
            bool ok = ev != null && Begin(ev, out string why);
            if (!ok && _engaging && ev != null) _failed.Add(ev);
            return ok;
        }

        // ---------------------------------------------------------------- begin

        private bool Begin(MapEvent ev, out string why)
        {
            why = "";
            try
            {
                return BeginInner(ev, out why);
            }
            catch (Exception e)
            {
                why = $"{e.GetType().Name}: {e.Message}";
                Log.Info($"naval fight: begin failed: {why}\n{e.StackTrace}");
                try { Restore(); } catch (Exception e2) { Log.Info("naval fight: restoring after a failed begin failed: " + e2.Message); }
                return false;
            }
        }

        private bool BeginInner(MapEvent ev, out string why)
        {
            why = "";
            Agent me = Mission.MainAgent;
            _shipsLogic = Mission.GetMissionBehavior<NavalShipsLogic>();
            _agentsLogic = Mission.GetMissionBehavior<NavalAgentsLogic>();
            var battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            _player = Mission.PlayerTeam;
            _enemy = battles?.EnemyTeam;
            if (me == null || !me.IsActive() || _shipsLogic == null || _agentsLogic == null || _player == null || _enemy == null || ev.IsFinalized)
            {
                why = $"not ready (player {(me != null ? "up" : "none")}, ship logics {_shipsLogic != null}/{_agentsLogic != null}, teams {_player != null}/{_enemy != null})";
                Log.Info("naval fight: " + why);
                return false;
            }
            _ev = ev;
            _mine = ev.PlayerSide;
            _theirs = _mine.GetOppositeSide();
            _ships.Clear();
            _crew.Clear();
            _originBefore.Clear();
            _landFormation.Clear();
            _below.Clear();
            _playerDown = false;
            _fought.Remove(ev);
            var notes = new List<string>();

            // The player's ship: the one the hero stands on, else the flagship under the hero.
            MissionShip mine = _shipsLogic.AllShips.FirstOrDefault(s => !s.IsSinking && s.GetIsAgentOnShip(me));
            bool boarded = mine != null;
            if (mine == null)
            {
                Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.FirstOrDefault();
                if (flag == null) { why = "the player's party has no ship"; Log.Info("naval fight: " + why); return false; }
                // A blockade's battle (breaking it from the sea, or a sally-out by the besieged): the player may be in the
                // town, far from the water -- the flagship comes to the port's berth (PortQuays: its quay in the world).
                Vec2 want = me.Position.AsVec2, face = want + me.LookDirection.AsVec2 * 100f;
                TaleWorlds.CampaignSystem.Settlements.Settlement blockaded = BattleSettings.NavalBlockade && (ev.IsBlockade || ev.IsBlockadeSallyOut) ? ev.MapEventSettlement : null;
                if (blockaded != null && blockaded.HasPort && PortQuays.Berth(Mission.Scene, blockaded, out Vec2 berth, out Vec2 berthHeading, out _))
                {
                    want = berth;
                    face = berth + berthHeading * 100f;
                    notes.Add($"the {(ev.IsBlockadeSallyOut ? "sally-out" : "blockade")} at {blockaded.Name}: the flagship at its berth");
                }
                if (!Frame(want, face, blockaded != null ? 600f : 0f, out MatrixFrame at)) { why = "no deep water near the player"; Log.Info("naval fight: " + why); return false; }
                NavalWorldLogic.EnsureTeamData(_agentsLogic);
                mine = NavalWorldLogic.Spawn(_shipsLogic, flag, at, _player, false, out long ms);
                NavalBoarding.TakeHelm(Mission, mine);
                me = Mission.MainAgent;
                notes.Add($"the flagship {flag.Name} under the player in {ms} ms");
            }
            PlayerShip = mine;
            _ships.Add(new FightShip { Ship = mine, Side = _mine, Party = PartyBase.MainParty, Spawned = !boarded, Joined = boarded });

            // Teams: the player's enemy for the DLC's HUD and orders, the team AI type, land men out of the way.
            _playerEnemyBefore = Mission.PlayerEnemyTeam;
            PlayerEnemyProperty?.SetValue(Mission.Teams, _enemy);
            _aiTypeBefore = Mission.MissionTeamAIType;
            Mission.MissionTeamAIType = Mission.MissionTeamAITypeEnum.NavalBattle;
            int land = ClearLandFormations();
            if (land > 0) notes.Add($"{land} men ashore on the fight's teams out of their formations");
            WorldBattlePower.Ensure(Mission);   // the naval tactics' first decision asks for the teams' power
            InstallTeamAI(_player);
            InstallTeamAI(_enemy);

            // The MapEvent's men, as its own supplier hands them out (healthy ones, by priority).
            foreach (BattleSideEnum side in new[] { _mine, _theirs })
            {
                var list = new List<PartyGroupAgentOrigin>();
                var supplier = new PartyGroupTroopSupplier(ev, side);
                foreach (IAgentOriginBase o in supplier.SupplyTroops(Math.Max(1, ev.GetMapEventSide(side).TroopCount)))
                {
                    if (!(o is PartyGroupAgentOrigin origin)) continue;
                    if (origin.Troop == CharacterObject.PlayerCharacter) { _playerOrigin = o; continue; }
                    list.Add(origin);
                }
                _below[side] = list;
            }
            if (_playerOrigin != null)
            {
                _playerOriginBefore = me.Origin;
                me.Origin = _playerOrigin;
            }
            // The crew already aboard the player's ship fights for the MapEvent: same men, their origins swapped in.
            int swapped = 0;
            foreach (Agent a in Mission.Agents.Where(a => a != me && a.IsActive() && a.IsHuman && a.Team == _player && mine.GetIsAgentOnShip(a)).ToList())
            {
                var mineBelow = _below[_mine];
                int k = mineBelow.FindIndex(o => o.Troop == a.Character && o.Party == PartyBase.MainParty);
                if (k < 0) continue;
                _originBefore[a] = a.Origin;
                a.Origin = mineBelow[k];
                mineBelow.RemoveAt(k);
                _crew[a] = _ships[0];
                swapped++;
            }
            if (swapped > 0) notes.Add($"{swapped} men already aboard fight for the battle");

            // Ships: the player's other ships and allies' beside the player's, the enemy ahead (or where it was shown).
            Vec2 at0 = mine.GlobalFrame.origin.AsVec2, fwd = mine.GlobalFrame.rotation.f.AsVec2.Normalized();
            Vec2 side0 = fwd.LeftVec();
            int slot = 1;
            foreach (MapEventParty mp in ev.GetMapEventSide(_mine).Parties.OrderByDescending(p => p.Party == PartyBase.MainParty))
            {
                foreach (Ship ship in ShipsToShow(mp.Party, mp.Party == PartyBase.MainParty ? mine.ShipOrigin as Ship : null))
                {
                    if (ShipsOf(_mine).Count() >= MaxShipsPerSide) break;
                    Vec2 want = at0 + side0 * (70f * ((slot + 1) / 2) * (slot % 2 == 0 ? 1f : -1f)) - fwd * 20f;
                    slot++;
                    if (Frame(want, want + fwd * 100f, 300f, out MatrixFrame f)) SpawnFightShip(ship, f, _mine, mp.Party, notes);
                }
            }
            slot = 0;
            foreach (MapEventParty mp in ev.GetMapEventSide(_theirs).Parties.OrderByDescending(p => p.Party.NumberOfHealthyMembers))
            {
                MatrixFrame? shown = mp.Party.IsMobile ? NavalPartyMirror.Instance?.TakeOver(mp.Party.MobileParty) : null;
                Vec2 partyAt = LivingWorld.MapToScene(mp.Party.Position.ToVec2());
                foreach (Ship ship in ShipsToShow(mp.Party, null))
                {
                    if (ShipsOf(_theirs).Count() >= MaxShipsPerSide) break;
                    MatrixFrame f;
                    bool placed;
                    if (shown.HasValue && slot == 0)
                    {
                        Vec2 o = shown.Value.origin.AsVec2;
                        placed = Frame(o, o + shown.Value.rotation.f.AsVec2.Normalized() * 100f, 100f, out f);   // level, its heading
                    }
                    else
                    {
                        // Where the party is, if it is within reach; else 350 m ahead of the player. Facing the player.
                        Vec2 c = (partyAt - at0).Length < 900f ? partyAt : at0 + fwd * 350f;
                        Vec2 across = (at0 - c).Normalized().LeftVec();
                        Vec2 want = c + across * (80f * slot);
                        placed = Frame(want, at0, 400f, out f);
                    }
                    slot++;
                    if (placed) SpawnFightShip(ship, f, _theirs, mp.Party, notes);
                    shown = null;
                }
            }
            if (!ShipsOf(_theirs).Any())
            {
                why = "no enemy ship could be placed";
                Log.Info("naval fight: " + why);
                Restore();
                return false;
            }

            // Crews: each ship its deck crew from the side's men (its own party's first).
            foreach (FightShip s in _ships) Man(s, Math.Min(MaxCrewPerShip, s.Ship.ShipOrigin.MainDeckCrewCapacity) - _crew.Count(kv => kv.Value == s));
            foreach (Team t in new[] { _player, _enemy })
            {
                try { t.TeamAI?.OnDeploymentFinished(); } catch (Exception e) { notes.Add($"{t.Side} team AI OnDeploymentFinished failed: {e.Message}"); }
            }
            // The player's other ships sail under the AI (the player's team keeps the player's formations otherwise).
            foreach (FightShip s in _ships.Where(s => s.Side == _mine && s.Ship != mine && s.Ship.Formation != null)) s.Ship.Formation.SetControlledByAI(true);

            _shipsLogic.BridgeConnectedEvent += OnBridgeConnected;
            _shipsLogic.BoardingOrderEvent += OnBoardingOrder;
            _shipsLogic.ShipSunkEvent += OnShipSunk;
            if (Mission.GetMissionBehavior<ShipCollisionOutcomeLogic>() == null)
            {
                _collisions = new ShipCollisionOutcomeLogic(Mission);
                Mission.AddMissionBehavior(_collisions);
                _collisions.OnBehaviorInitialize();
            }
            // Native battle missions run in battle mode (MissionCombatantsLogic.AfterStart; the siege lane's CampaignAssault
            // the same): out of it the crews stood on their decks facing each other, bridges down, nobody crossing
            // (runs 2026-10-21 16:39 and 16:45, the second with the deck-navmesh patches off).
            _modeBefore = Mission.Mode;
            if (Mission.Mode != MissionMode.Battle) Mission.SetMissionMode(MissionMode.Battle, false);
            Active = true;
            Fights++;
            _startedAt = _t;
            _escapeFor = 0f;
            _next = _t + 0.5f;
            string enemies = string.Join("+", ev.GetMapEventSide(_theirs).Parties.Select(p => p.Party.Name.ToString()).Take(3));
            notes.Add($"ships {ShipsOf(_mine).Count()} vs {ShipsOf(_theirs).Count()}, on deck {OnDeck(_mine)} vs {OnDeck(_theirs)}, below {BelowDeck(_mine)} vs {BelowDeck(_theirs)}, " +
                      $"the player's troop slot {(_playerOrigin != null ? "from the MapEvent" : "NOT supplied")}");
            Say($"{enemies} close in at sea! ({OnDeck(_theirs) + BelowDeck(_theirs)} men against your {OnDeck(_mine) + BelowDeck(_mine) + 1})");
            Log.Info($"naval fight: sea battle {ev.EventType} against {enemies} at ({at0.x:F0},{at0.y:F0}): {string.Join("; ", notes)}");
            return true;
        }

        /// <summary>A party's ships in the fight: its flagship first, then the largest, up to MaxShipsPerParty.</summary>
        private static IEnumerable<Ship> ShipsToShow(PartyBase party, Ship already)
        {
            if (party == null || !party.IsMobile) return Enumerable.Empty<Ship>();
            var all = party.MobileParty.Ships.Where(s => s != already).OrderByDescending(s => s == party.FlagShip).ThenByDescending(s => s.ShipHull.MainDeckCrewCapacity).ToList();
            return all.Take(Math.Max(0, MaxShipsPerParty - (already != null ? 1 : 0)));
        }

        private void SpawnFightShip(Ship ship, MatrixFrame frame, BattleSideEnum side, PartyBase party, List<string> notes)
        {
            try
            {
                MissionShip s = NavalWorldLogic.Spawn(_shipsLogic, ship, frame, side == _mine ? _player : _enemy, false, out long ms);
                _ships.Add(new FightShip { Ship = s, Side = side, Party = party, Spawned = true });
                Spawned++;
                notes.Add($"{party.Name}'s {ship.Name} ({ship.ShipHull.StringId}) in {ms} ms");
            }
            catch (Exception e)
            {
                notes.Add($"{party.Name}'s {ship.Name} could not be spawned: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Deep water near <paramref name="want"/> (within <paramref name="search"/> m), facing
        /// <paramref name="face"/>.</summary>
        private bool Frame(Vec2 want, Vec2 face, float search, out MatrixFrame frame)
        {
            frame = MatrixFrame.Identity;
            Scene scene = Mission.Scene;
            Vec2 sea = want;
            if (WorldWater.SeaLevelAt(scene, want) - scene.GetTerrainHeight(want, true) < 3f && !NavalSpikeTest.FindSea(scene, want, out sea, out _, Math.Max(search, 50f))) return false;
            Vec2 dir = (face - sea).Normalized();
            if (!dir.IsNonZero()) dir = new Vec2(1f, 0f);
            frame.origin = new Vec3(sea.x, sea.y, scene.GetWaterLevelAtPosition(sea, true, false));
            frame.rotation.f = new Vec3(dir.x, dir.y, 0f);
            frame.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            return true;
        }

        /// <summary>Up to <paramref name="count"/> men of the ship's side come on deck at its crew frames (its own
        /// party's men first) and join its formation.</summary>
        private int Man(FightShip s, int count)
        {
            if (count <= 0 || s.Ship.IsSinking || !_below.TryGetValue(s.Side, out var below) || below.Count == 0) return 0;
            Formation formation = s.Ship.Formation;
            Team team = s.Ship.Team ?? (s.Side == _mine ? _player : _enemy);
            if (formation == null) return 0;
            int n = 0;
            while (n < count && below.Count > 0)
            {
                int k = below.FindIndex(o => o.Party == s.Party);
                if (k < 0) k = 0;
                PartyGroupAgentOrigin origin = below[k];
                below.RemoveAt(k);
                var troop = origin.Troop;
                if (!s.Ship.GetNextCrewSpawnGlobalFrame(out MatrixFrame at)) at = s.Ship.GetNextOuterInnerSpawnGlobalFrame();
                Vec2 dir = at.rotation.f.AsVec2.Normalized();
                Vec3 pos = at.origin;
                try
                {
                    var data = new AgentBuildData(troop).Team(team).TroopOrigin(origin).InitialPosition(in pos).InitialDirection(in dir)
                        .Controller(AgentControllerType.AI).NoHorses(true);
                    global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, origin.Party);   // troop_livery (R-102)
                    Agent a = Mission.SpawnAgent(data);
                    if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                    a.Formation = formation;
                    _agentsLogic.AddAgentToShip(a, s.Ship);
                    _crew[a] = s;
                    n++;
                }
                catch (Exception e)
                {
                    Log.Info($"naval fight: {troop?.Name} could not come on deck: {e.GetType().Name}: {e.Message}");
                }
            }
            if (n > 0 && !s.Joined)
            {
                s.Ship.ShipOrder.FormationJoinShip(formation);
                s.Ship.SetShipOrderActive(true);
                s.Joined = true;
            }
            return n;
        }

        /// <summary>Men of the fight's teams standing in formations without a ship (the open world's walkers): out of
        /// them for the fight (the DLC's ship orders look up a ship for every opposing formation with men).</summary>
        private int ClearLandFormations()
        {
            int n = 0;
            foreach (Agent a in Mission.Agents.Where(a => a.IsActive() && (a.Team == _player || a.Team == _enemy) && a.Formation != null).ToList())
            {
                if (_shipsLogic.GetShip(a.Formation, out MissionShip ship) && ship != null) continue;
                _landFormation[a] = a.Formation;
                a.Formation = null;
                n++;
            }
            return n;
        }

        /// <summary>NavalMissionCombatantsLogic.EarlyStart for one team (SiegeAssault's way: the AI is set before its
        /// tactics, so AddTeamAI's first decision has options).</summary>
        private void InstallTeamAI(Team t)
        {
            _teamBefore[t] = (t.TeamAI, t.MasterOrderController, t.PlayerOrderController,
                              TickDetachmentsField?.GetValue(t) as bool? ?? true, CustomOrdersField?.GetValue(t) as bool? ?? false);
            foreach (Formation f in t.FormationsIncludingSpecialAndEmpty) _aiControlBefore[f] = f.IsAIControlled;
            var ai = new TeamAINavalComponent(Mission, t, 5f, 1f);
            TeamAIProperty?.SetValue(t, ai);
            foreach (Formation f in t.FormationsIncludingSpecialAndEmpty.Where(f => f.CountOfUnits > 0).ToList()) ai.OnUnitAddedToFormationForTheFirstTime(f);
            t.AddTacticOption(new TacticNavalBalancedOffense(t));
            if (t.Side == BattleSideEnum.Defender) t.AddTacticOption(new TacticNavalLineDefense(t));
            t.AddTeamAI(ai, false);
            try
            {
                t.QuerySystem.Expire();
                t.ResetTactic();
            }
            catch (Exception e)
            {
                Log.Info($"naval fight: {t.Side} team tactic reset failed: {e.Message}");
            }
        }

        // ---------------------------------------------------------------- the fight

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_respawnAt > 0f && _t > _respawnAt)
            {
                _respawnAt = -1f;
                if (Mission.MainAgent == null || !Mission.MainAgent.IsActive()) Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
            }
            if (_t < _next) return;
            _next = _t + 0.5f;
            try
            {
                if (Active) Update();
                else if (_leftovers.Count > 0) ClearLeftovers();
            }
            catch (Exception e)
            {
                Log.Info($"naval fight: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 5f;
            }
        }

        private void Update()
        {
            if (_ev.IsFinalized || PlayerEncounter.Current == null || !Campaign.Current.MapEventManager.MapEvents.Contains(_ev))
            {
                End(null, "the encounter ended outside the fight", false);
                return;
            }
            // Below-deck men come up to ships whose deck crew is down to half.
            foreach (FightShip s in _ships)
            {
                int deck = _crew.Count(kv => kv.Value == s && kv.Key.IsActive());
                int full = Math.Min(MaxCrewPerShip, s.Ship.ShipOrigin.MainDeckCrewCapacity);
                if (deck < full / 2) Man(s, Math.Min(TopUpPerTick, full - deck));
            }
            Agent me = Mission.MainAgent;
            bool playerUp = me != null && me.IsActive() && !_playerDown;
            int mine = OnDeck(_mine) + (playerUp ? 1 : 0), theirs = OnDeck(_theirs);
            bool mineAfloat = _ships.Any(s => s.Side == _mine && !s.Ship.IsSinking), theirsAfloat = _ships.Any(s => s.Side == _theirs && !s.Ship.IsSinking);
            if (theirs == 0 && (BelowDeck(_theirs) == 0 || !theirsAfloat))
            {
                End(_mine, "victory at sea", true);
                return;
            }
            if (mine == 0 && (BelowDeck(_mine) == 0 || !mineAfloat))
            {
                End(_theirs, "defeat at sea", true);
                return;
            }
            // Escape: every enemy ship still afloat far from the player's.
            Vec3 at = (PlayerShip != null && !PlayerShip.IsSinking ? PlayerShip.GlobalFrame.origin : me?.Position) ?? Vec3.Zero;
            float nearest = _ships.Where(s => s.Side == _theirs && !s.Ship.IsSinking).Select(s => (s.Ship.GlobalFrame.origin - at).AsVec2.Length).DefaultIfEmpty(float.MaxValue).Min();
            _escapeFor = nearest > EscapeDistance ? _escapeFor + 0.5f : 0f;
            if (_escapeFor >= EscapeTime) End(null, "the ships drew apart", true);
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (!Active) return;
            if (WorkerMarshal.IsMain(affected) && _playerOrigin != null && affected.Origin == _playerOrigin)
            {
                _playerDown = true;
                SiegeAftermath.ReportRemoved(affected, state, _tally);
                return;
            }
            if (_crew.TryGetValue(affected, out FightShip s))
            {
                _crew.Remove(affected);
                _originBefore.Remove(affected);
                if (affected.Origin is PartyGroupAgentOrigin) SiegeAftermath.ReportRemoved(affected, state, _tally);
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon attackerWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (!Active || affectorAgent == null) return;
            if (_crew.ContainsKey(affectorAgent) || affectorAgent == Mission.MainAgent) SiegeAftermath.ScoreHit(affectedAgent, affectorAgent, attackerWeapon, blow);
        }

        private void OnBridgeConnected(MissionShip source, MissionShip target)
        {
            BridgesConnected++;
            Log.Info($"naval fight: bridge from {source?.ShipOrigin?.Name} to {target?.ShipOrigin?.Name}");
        }

        private void OnBoardingOrder(MissionShip boarding, MissionShip boarded) => BoardingOrders++;

        private void OnShipSunk(MissionShip ship)
        {
            if (_ships.Any(s => s.Ship == ship)) ShipsSunk++;
        }

        // ---------------------------------------------------------------- the end

        /// <summary>The result to the encounter (OpenWorldBattles.EndPlayerFight's native path), the world as it was.</summary>
        private void End(BattleSideEnum? winner, string how, bool handResult)
        {
            MapEvent ev = _ev;
            Active = false;
            _fought.Add(ev);
            string summary = $"{how}: {Killed} killed, {Wounded} wounded, {ShipsSunk} ships sunk, {BridgesConnected} bridges";
            Agent me = Mission.MainAgent;
            try
            {
                foreach (var kv in _crew.Where(kv => kv.Key.IsActive() && kv.Key.Character is CharacterObject c && c.IsHero && c.HeroObject != null))
                {
                    ((CharacterObject)kv.Key.Character).HeroObject.HitPoints = Math.Max(1, (int)kv.Key.Health);
                }
                if (me != null && me.IsActive() && !_playerDown) Hero.MainHero.HitPoints = Math.Max(1, (int)me.Health);
                if (handResult && PlayerEncounter.Current != null && !ev.IsFinalized)
                {
                    // As NavalBattleEndLogic: the beaten side's ships in the fight are taken (the MapEvent's loot hands
                    // them out: PlayerEncounter.ReceivedLootShips, then the LootShips step's ship screen).
                    if (winner.HasValue)
                    {
                        BattleSideEnum loser = winner.Value.GetOppositeSide();
                        var beaten = ev.PartiesOnSide(loser).Select(p => p.Party).ToList();
                        foreach (FightShip s in _ships)
                        {
                            if (s.Ship.ShipOrigin is Ship ship && beaten.Contains(ship.Owner) && !PlayerEncounter.Current.CapturedShipsInEncounter.Contains(ship))
                            {
                                PlayerEncounter.Current.CapturedShipsInEncounter.Add(ship);
                                CapturedShips++;
                            }
                        }
                        if (winner == _mine) PlayerEncounter.SetPlayerVictorious();
                        PlayerEncounter.CampaignBattleResult = CampaignBattleResult.GetResult(winner == BattleSideEnum.Attacker ? BattleState.AttackerVictory : BattleState.DefenderVictory);
                    }
                    else
                    {
                        PlayerEncounter.CampaignBattleResult = CampaignBattleResult.GetResult(BattleState.None, false);
                    }
                    summary += "; the encounter takes the result";
                }
            }
            catch (Exception e)
            {
                Log.Info($"naval fight: handing the result to the encounter failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
            Restore();
            LastOutcome = summary;
            Say(summary);
            Log.Info("naval fight: " + summary);
            if (handResult && PlayerEncounter.Current != null) ApplyResult();
            bool lost = winner.HasValue && winner.Value != _mine;
            if (_playerDown && !lost) _respawnAt = _t + 6f;
            _playerDown = false;
        }

        /// <summary>The world as before the fight: teams, team AI, formations, origins; the fight's other ships go once
        /// out of sight.</summary>
        private MissionMode _modeBefore = MissionMode.StartUp;

        private void Restore(bool missionEnding = false)
        {
            if (Mission.Mode == MissionMode.Battle && _modeBefore != MissionMode.Battle)
            {
                try { Mission.SetMissionMode(_modeBefore, false); } catch (Exception e) { Log.Info("naval fight: mission mode back failed: " + e.Message); }
            }
            if (_shipsLogic != null)
            {
                _shipsLogic.BridgeConnectedEvent -= OnBridgeConnected;
                _shipsLogic.BoardingOrderEvent -= OnBoardingOrder;
                _shipsLogic.ShipSunkEvent -= OnShipSunk;
            }
            if (_collisions != null)
            {
                // Not while the mission ends: EndMissionInternal is still walking MissionBehaviors, and a removal there
                // throws "Collection was modified" after we return (TavernLife's quit-to-menu crash, 2026-11-05).
                if (!missionEnding)
                    try { Mission.RemoveMissionBehavior(_collisions); } catch (Exception e) { Log.Info("naval fight: removing ShipCollisionOutcomeLogic failed: " + e.Message); }
                _collisions = null;
            }
            Agent me = Mission.MainAgent;
            if (_playerOrigin != null && me != null && me.Origin == _playerOrigin && _playerOriginBefore != null) me.Origin = _playerOriginBefore;
            _playerOrigin = _playerOriginBefore = null;
            // The player's men still on deck are the party's again (not the finished MapEvent's).
            foreach (var kv in _crew.ToList())
            {
                Agent a = kv.Key;
                if (!a.IsActive() || kv.Value.Side != _mine || !(a.Character is CharacterObject troop)) continue;
                PartyBase party = kv.Value.Party ?? PartyBase.MainParty;
                a.Origin = _originBefore.TryGetValue(a, out IAgentOriginBase before) ? before : new PartyAgentOrigin(party, troop, -1, default, false);
            }
            foreach (var kv in _teamBefore)
            {
                Team t = kv.Key;
                try
                {
                    if (t.HasTeamAi) t.ClearTacticOptions();
                    TeamAIProperty?.SetValue(t, kv.Value.AI);
                    if (kv.Value.Master != null && kv.Value.Player != null) t.SetCustomOrderController(kv.Value.Master, kv.Value.Player);
                    CustomOrdersField?.SetValue(t, kv.Value.Custom);
                    TickDetachmentsField?.SetValue(t, kv.Value.Tick);
                }
                catch (Exception e)
                {
                    Log.Info($"naval fight: taking the naval team AI off failed: {e.GetType().Name}: {e.Message}");
                }
            }
            _teamBefore.Clear();
            foreach (var kv in _aiControlBefore)
            {
                try { kv.Key.SetControlledByAI(kv.Value); } catch (Exception) { }
            }
            _aiControlBefore.Clear();
            Mission.MissionTeamAIType = _aiTypeBefore;
            PlayerEnemyProperty?.SetValue(Mission.Teams, _playerEnemyBefore);
            foreach (var kv in _landFormation)
            {
                if (kv.Key.IsActive() && kv.Key.Formation == null) kv.Key.Formation = kv.Value;
            }
            _landFormation.Clear();
            foreach (FightShip s in _ships.Where(s => s.Spawned && s.Ship != PlayerShip)) _leftovers.Add((s.Ship, _t + 60f));
            // The enemy's men leave with their ships; the player's other ships' crews too (the party's men are below).
            foreach (var kv in _crew.Where(kv => kv.Value.Ship != PlayerShip).ToList()) _crew.Remove(kv.Key);
        }

        private void ClearLeftovers()
        {
            Vec3 at = Mission.MainAgent?.Position ?? Vec3.Zero;
            foreach (var l in _leftovers.ToList())
            {
                bool far = (l.Ship.GlobalFrame.origin - at).AsVec2.Length > 400f;
                if (!far && _t < l.Until) continue;
                _leftovers.Remove(l);
                try
                {
                    foreach (Agent a in Mission.Agents.Where(a => a.IsActive() && a != Mission.MainAgent && l.Ship.GetIsAgentOnShip(a)).ToList()) a.FadeOut(false, true);
                    _shipsLogic.RemoveShip(l.Ship);
                }
                catch (Exception e)
                {
                    Log.Info("naval fight: taking a ship away failed: " + e.Message);
                }
            }
        }

        /// <summary>OpenWorldBattles.ApplyResult: the encounter menu runs PlayerEncounter.Update with the result.</summary>
        private static void ApplyResult()
        {
            try
            {
                Gameplay.Battle.BattleSummary.Begin("sea fight");   // battle_summary_in_world: the result applied unseen
                if (PlayerEncounter.Current != null && PlayerEncounter.Current.EncounterState == PlayerEncounterState.Begin) PlayerEncounter.Update();
                var menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId == "encounter") menu.Refresh();
                else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ActivateGameMenu("encounter");
                Log.Info($"naval fight: result applied by the encounter -- menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, encounter {(PlayerEncounter.Current != null ? PlayerEncounter.Current.EncounterState.ToString() : "closed")}");
            }
            catch (Exception e)
            {
                Log.Info($"naval fight: applying the result failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        protected override void OnEndMission()
        {
            if (Active)
            {
                Active = false;
                try { Restore(missionEnding: true); } catch (Exception) { }
            }
            _leftovers.Clear();
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
