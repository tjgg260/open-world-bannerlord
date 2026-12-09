using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipInput;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Campaign parties at sea shown as ships (NAVAL_OPEN_WORLD.md spec D, first cut). PartyMirror / PartyPresence leave
    /// parties that are IsCurrentlyAtSea out; here each one within <see cref="LiveRadius"/> of the player gets its
    /// flagship as a live AI MissionShip (NavalWorldLogic.Spawn) at the party's campaign position, sails set, steered
    /// every 2 s toward where the party is now (AIShipController.SetTargetPosition). A ship more than
    /// <see cref="CatchUpDistance"/> behind its party and out of the player's sight is moved to it (the PartyMirror
    /// straggler rule). It goes when the party is beyond <see cref="DropRadius"/>, lands, or is gone. At most
    /// <see cref="MaxLive"/> ships. Not yet: crews on deck, the 1.2-4 km visual ring, campaign-path waypoints.
    /// </summary>
    public class NavalPartyMirror : MissionLogic
    {
        public static float LiveRadius = 1200f, DropRadius = 1600f, CatchUpDistance = 300f;
        public static int MaxLive = 8;

        private sealed class Mirrored
        {
            public MobileParty Party;
            public MissionShip Ship;
            public List<Agent> Crew = new List<Agent>();
            public float InEventSince = -1f;   // its party in a MapEvent since (a shown sea battle may take the ship over)
            public bool WaitLogged;            // naval_pop_unseen: "waits in view" logged once
            public int PoolSlot = -1;          // naval_mirror_pool: the slot its ship came from (-1: spawned in play)
            public bool Ownerless;             // naval_mirror_pool: its ship's origin is the pool's own Ship, not the party's (may be parked)
            public Queue<CharacterObject> CrewToCome;   // naval_mirror_pool: deck crew still to board, a few a frame
        }

        // naval_mirror_pool (D117): ownerless ships of the nearest fleets' hulls, spawned under the loading screen and parked in War
        // Sails' removed-ship pool (NavalWorldLogic.Park); per mission, as this logic is (no static state).
        private ShipPoolRules.Slot[] _slots;
        private Ship[] _poolOrigin;
        private MissionShip[] _poolShip;
        private string[] _poolHull;
        private int[] _poolType;
        private List<string> _fillHulls;
        private int _fillFailures;
        private bool _fillDone, _fillFrameTried, _hasFillFrame, _crewPending;
        private MatrixFrame _fillFrame;
        // A fleet with no pooled ship of its hull or class: prepared over frames (ShipPrewarm), spawned at the next tick.
        private MobileParty _prepParty;
        private ShipPrewarm.Prepared _prep;
        /// <summary>naval_mirror_pool's counters (things_mirrorpool, logs): ships taken from the pool by hull and by class, parked
        /// again, spawned in play from a preparation, kept in an empty slot, and the worst spawn in play (ms).</summary>
        public int PoolByHull, PoolByClass, ParkedAgain, PreparedSpawns, Adopted;
        public long WorstShowMs;

        /// <summary>The team a passing fleet sails on (battle_settings naval_fleet_crews): the world's neutral team on the
        /// player's side (OpenWorldBattles.NeutralTeam: never the player's enemy, never in the player's own orders or HUD
        /// fleet), else the player's team as before.</summary>
        private Team FleetTeam => BattleSettings.NavalFleetCrews ? Mission.GetMissionBehavior<OpenWorldBattles>()?.NeutralTeam ?? Mission.PlayerTeam : Mission.PlayerTeam;

        /// <summary>A deck crew from the party's roster (its healthy troops, up to naval_fleet_crew_max): AI men at the ship's
        /// crew frames, on the ship's team, added to the ship (NavalAgentsLogic.AddAgentToShip).</summary>
        private void Man(Mirrored m)
        {
            if (!BattleSettings.NavalFleetCrews) return;
            var agents = Mission.GetMissionBehavior<NavalAgentsLogic>();
            if (agents == null) return;
            int want = Math.Min(BattleSettings.NavalFleetCrewMax, m.Ship.ShipOrigin.MainDeckCrewCapacity);
            var troops = m.Party.MemberRoster.GetTroopRoster()
                .Where(e => e.Character != null && !e.Character.IsHero && e.Number - e.WoundedNumber > 0)
                .SelectMany(e => Enumerable.Repeat(e.Character, Math.Max(0, e.Number - e.WoundedNumber)))
                .Take(want).ToList();
            if (BattleSettings.NavalMirrorPool > 0)
            {
                // naval_mirror_pool (D117): a few a frame (BoardCrew), not the whole deck crew in the ship's own frame.
                if (troops.Count == 0) return;
                m.CrewToCome = new Queue<CharacterObject>(troops);
                _crewPending = true;
                return;
            }
            foreach (CharacterObject troop in troops)
            {
                if (!Board(m, troop, agents)) break;
            }
            OrderCrew(m);
        }

        /// <summary>One man of the deck crew spawned at the ship's next crew frame and added to it; false when the DLC has no crew
        /// record for the ship's team (then no more are spawned).</summary>
        private bool Board(Mirrored m, CharacterObject troop, NavalAgentsLogic agents)
        {
            if (!m.Ship.GetNextCrewSpawnGlobalFrame(out MatrixFrame at)) at = m.Ship.GetNextOuterInnerSpawnGlobalFrame();
            Vec2 dir = at.rotation.f.AsVec2.Normalized();
            Vec3 pos = at.origin;
            var data = new AgentBuildData(troop).Team(m.Ship.Team)
                .TroopOrigin(new PartyAgentOrigin(m.Party.Party, troop, -1, default, false))
                .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
            global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, m.Party.Party);   // troop_livery (R-102)
            Agent a = Mission.SpawnAgent(data);
            if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
            a.Formation = m.Ship.Formation;
            try { agents.AddAgentToShip(a, m.Ship); }
            catch (NullReferenceException)
            {
                a.FadeOut(true, true);   // no crew record for the ship's team: no crew rather than one the DLC cannot track
                return false;
            }
            m.Crew.Add(a);
            return true;
        }

        /// <summary>naval_mirror_pool: up to <see cref="MirrorPoolRules.CrewPerFrame"/> men a frame onto the shown ships whose crews
        /// are still coming; a ship's crew is ordered to the oars once all of it is aboard. Every frame while any are waiting.</summary>
        private void BoardCrew()
        {
            var agents = Mission.GetMissionBehavior<NavalAgentsLogic>();
            int budget = MirrorPoolRules.CrewPerFrame;
            bool more = false;
            foreach (Mirrored m in _live.Values)
            {
                if (m.CrewToCome == null) continue;
                int n = MirrorPoolRules.CrewNow(m.CrewToCome.Count, budget);
                for (int i = 0; i < n; i++)
                {
                    budget--;
                    bool ok;
                    try { ok = agents != null && Board(m, m.CrewToCome.Dequeue(), agents); }
                    catch (Exception e)
                    {
                        Log.Info($"naval mirror: {m.Party.Name}'s crew not spawned: {e.GetType().Name}: {e.Message}");
                        ok = false;
                    }
                    if (!ok) { m.CrewToCome.Clear(); break; }
                }
                if (m.CrewToCome.Count == 0)
                {
                    m.CrewToCome = null;
                    OrderCrew(m);
                }
                else more = true;
            }
            _crewPending = more;
        }

        /// <summary>The crew aboard joins the ship's formation and is ordered to the oars.</summary>
        private void OrderCrew(Mirrored m)
        {
            if (m.Crew.Count > 0 && m.Ship.Formation != null)
            {
                try
                {
                    m.Ship.ShipOrder.FormationJoinShip(m.Ship.Formation);
                    m.Ship.SetShipOrderActive(true);
                    m.Ship.ShipOrder.SetOrderOarsmenLevel(1);
                }
                catch (Exception e) { Log.Info($"naval mirror: {m.Party.Name}'s crew not ordered to the oars: {e.Message}"); }
            }
        }

        /// <summary>The crew off the ship before it goes (they fade, as a party walking out of sight does).</summary>
        private static void Unman(Mirrored m)
        {
            foreach (Agent a in m.Crew)
            {
                if (a != null && a.IsActive()) a.FadeOut(true, true);
            }
            m.Crew.Clear();
            m.CrewToCome = null;   // (naval_mirror_pool: the men still to board never come)
        }

        private readonly Dictionary<MobileParty, Mirrored> _live = new Dictionary<MobileParty, Mirrored>();
        private float _t, _next, _nextSteer;
        private NavalShipsLogic _ships;

        public static NavalPartyMirror Instance => Mission.Current?.GetMissionBehavior<NavalPartyMirror>();
        public int Live => _live.Count;
        public int Spawned { get; private set; }
        public int Removed { get; private set; }
        public int CaughtUp { get; private set; }

        public IEnumerable<string> Report()
        {
            foreach (Mirrored m in _live.Values)
            {
                Vec2 party = LivingWorld.MapToScene(m.Party.Position.ToVec2());
                Vec2 ship = m.Ship.GlobalFrame.origin.AsVec2;
                yield return $"{m.Party.Name}: {m.Party.Ships.Count} ships, shown {m.Ship.ShipOrigin.Name}; ship {(ship - party).Length:F0} m from the party, " +
                             $"{m.Ship.Physics.LinearVelocity.Length:F1} m/s, {m.Ship.Physics.NavalSinkingState}";
            }
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (Campaign.Current == null) return;
            if (BattleSettings.NavalMirrorPool > 0)
            {
                // naval_mirror_pool (D117), every frame: the pool filled while the loading screen is up, the crews boarding a few a frame.
                _ships = _ships ?? Mission.GetMissionBehavior<NavalShipsLogic>();
                if (_ships != null && !_fillDone) FillPool(BattleSettings.NavalMirrorPool);
                if (_crewPending) BoardCrew();
            }
            if (_t < _next) return;
            _next = _t + 1f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            _ships = _ships ?? Mission.GetMissionBehavior<NavalShipsLogic>();
            if (_ships == null) return;
            Vec2 at = me.Position.AsVec2;
            // Leaving: too far, landed, gone.
            foreach (Mirrored m in _live.Values.ToList())
            {
                Vec2 p = LivingWorld.MapToScene(m.Party.Position.ToVec2());
                if (m.Party.MapEvent != null && KeepForFight(m.Party)) continue;   // NavalFight takes its ship over
                // A party gone into a battle: a few seconds for SeaBattlesShown (naval_ai_battles) to take the ship over in
                // place, instead of the ship vanishing and a new one appearing.
                if (m.Party.MapEvent != null && BattleSettings.NavalAiBattles && m.Party.MapEvent.IsNavalMapEvent && !m.Party.MapEvent.IsFinalized)
                {
                    if (m.InEventSince < 0f) m.InEventSince = _t;
                    if (_t - m.InEventSince < 3f) continue;
                }
                bool going = NavalFlags.Claimed.ContainsKey(m.Party) || !m.Party.IsActive || !m.Party.IsCurrentlyAtSea || m.Party.MapEvent != null || (p - at).Length > DropRadius;
                // naval_pop_unseen (D076): a ship that should go waits while the player can see it (the user, 11-27: no visible pop-in).
                if (going && !ShipPoolRules.MayAppearOrGo(BattleSettings.NavalPopUnseen, BattleSettings.NavalPopUnseen && ShipSight.Seen(Mission.Scene, m.Ship.GlobalFrame.origin)))
                {
                    Waited++;
                    if (!m.WaitLogged) { m.WaitLogged = true; Log.Info($"naval mirror: {m.Party.Name}'s ship should go but is in view; it waits until unseen"); }
                    continue;
                }
                if (NavalFlags.Claimed.ContainsKey(m.Party))
                {
                    Unman(m);
                    try { if (PopIn.PopLog.On) PopIn.PopLog.Event("ship", false, m.Ship.GlobalFrame.origin, 22f, 15f, 0f); Release(m); } catch (Exception e) { Log.Info("naval mirror: remove failed: " + e.Message); }
                    _live.Remove(m.Party);
                    Removed++;
                    continue;
                }
                if (!m.Party.IsActive || !m.Party.IsCurrentlyAtSea || m.Party.MapEvent != null || (p - at).Length > DropRadius)
                {
                    Unman(m);
                    try { if (PopIn.PopLog.On) PopIn.PopLog.Event("ship", false, m.Ship.GlobalFrame.origin, 22f, 15f, 0f); Release(m); } catch (Exception e) { Log.Info("naval mirror: remove failed: " + e.Message); }
                    _live.Remove(m.Party);
                    Removed++;
                }
            }
            // Coming: the nearest parties at sea within reach, one a second (a spawn is one ~20-90 ms frame).
            if (_prep != null) SpawnPrepared(at);   // naval_mirror_pool: a fleet prepared over frames is this tick's spawn
            else if (_live.Count < MaxLive)
            {
                // naval_pop_unseen (D076): the nearest whose spot the player cannot see now (in view, it waits).
                MobileParty next = MobileParty.All
                    .Where(p => p.IsActive && p != MobileParty.MainParty && p.IsCurrentlyAtSea && p.MapEvent == null && p.Ships.Count > 0 && !_live.ContainsKey(p) &&
                                !NavalFlags.Claimed.ContainsKey(p))
                    .Select(p => (p, d: (LivingWorld.MapToScene(p.Position.ToVec2()) - at).Length))
                    .Where(x => x.d < LiveRadius).OrderBy(x => x.d).Select(x => x.p)
                    .FirstOrDefault(p => !BattleSettings.NavalPopUnseen || !SpotSeen(LivingWorld.MapToScene(p.Position.ToVec2())));
                if (next != null) Show(next);
            }
            if (_t > _nextSteer)
            {
                _nextSteer = _t + 2f;
                foreach (Mirrored m in _live.Values)
                {
                    try { Steer(m, at); }
                    catch (Exception e) { Log.Info($"naval mirror: steering {m.Party.Name} failed: {e.GetType().Name}: {e.Message}"); }
                }
            }
        }

        /// <summary>The nearest party shown at sea within this range whose faction is at war with the player's (bandits are).</summary>
        public MobileParty NearestHostile(Vec2 at, float range)
        {
            MobileParty best = null;
            float bestD = range;
            IFaction mine = MobileParty.MainParty.MapFaction;
            foreach (Mirrored m in _live.Values)
            {
                if (!m.Party.IsActive || m.Party.MapEvent != null || m.Party.MapFaction == null || !m.Party.MapFaction.IsAtWarWith(mine)) continue;
                float d = (m.Ship.GlobalFrame.origin.AsVec2 - at).Length;
                if (d < bestD) { bestD = d; best = m.Party; }
            }
            return best;
        }

        /// <summary>A party in the player's sea battle while naval battles are on (VC1): its ship stays where it is for
        /// NavalFight to take over (<see cref="TakeOver"/>) instead of vanishing as the battle starts.</summary>
        private static bool KeepForFight(MobileParty party) =>
            BattleSettings.NavalBattles && party.MapEvent.IsNavalMapEvent && party.MapEvent == MobileParty.MainParty.MapEvent && !party.MapEvent.IsFinalized;

        /// <summary>NavalFight: the shown ship of a party in the player's sea battle. It is taken away here and its frame
        /// returned, where the fight spawns the party's ship on the enemy's team (null when the party was not shown).</summary>
        public MatrixFrame? TakeOver(MobileParty party)
        {
            if (party == null || !_live.TryGetValue(party, out Mirrored m)) return null;
            MatrixFrame f = m.Ship.GlobalFrame;
            Unman(m);   // the fight spawns the party's own crew with its MapEvent origins
            try { Release(m); } catch (Exception e) { Log.Info("naval mirror: remove for the fight failed: " + e.Message); }
            _live.Remove(party);
            Removed++;
            Log.Info($"naval mirror: {party.Name}'s ship handed to the sea battle at ({f.origin.x:F0},{f.origin.y:F0})");
            return f;
        }

        /// <summary>Ships that waited a second in view before going (naval_pop_unseen; tests and logs).</summary>
        public static int Waited;

        /// <summary>A spot on the water the player can see now (ShipSight, for a ship there).</summary>
        private bool SpotSeen(Vec2 p) => ShipSight.Seen(Mission.Scene, new Vec3(p.x, p.y, Mission.Scene.GetWaterLevelAtPosition(p, true, false)));

        private void Show(MobileParty party)
        {
            Ship flag = party.Party.FlagShip ?? party.Ships.FirstOrDefault();
            if (flag == null) return;
            Vec2 p = LivingWorld.MapToScene(party.Position.ToVec2());
            Scene scene = Mission.Scene;
            if (WorldWater.SeaLevelAt(scene, p) - scene.GetTerrainHeight(p, true) < 3f) return;   // not deep enough here (yet)
            Vec2 heading = (LivingWorld.MapToScene(party.TargetPosition.ToVec2()) - p).Normalized();
            if (!heading.IsNonZero()) heading = new Vec2(1f, 0f);
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(p.x, p.y, scene.GetWaterLevelAtPosition(p, true, false));
            f.rotation.f = new Vec3(heading.x, heading.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            if (BattleSettings.NavalMirrorPool > 0)
            {
                ShowPooled(party, flag, f);
                return;
            }
            try
            {
                MissionShip ship = NavalWorldLogic.Spawn(_ships, flag, f, FleetTeam, false, out long ms);
                if (PopIn.PopLog.On) PopIn.PopLog.Event("ship", true, f.origin, 22f, 15f, 0f);   // (the pop-in gate: a hull and mast, no fade)
                ship.SetCustomSailSetting(true, SailInput.Full);
                var mirrored = new Mirrored { Party = party, Ship = ship };
                _live[party] = mirrored;
                try { Man(mirrored); }
                catch (Exception e) { Log.Info($"naval mirror: {party.Name}'s crew not spawned: {e.GetType().Name}: {e.Message}"); }
                Spawned++;
                Log.Info($"naval mirror: {party.Name} ({party.Ships.Count} ships) shown as {flag.Name} ({flag.ShipHull.StringId}) in {ms} ms");
            }
            catch (Exception e)
            {
                Log.Info($"naval mirror: {party.Name} could not be shown: {e.GetType().Name}: {e.Message}");
            }
        }

        private void Steer(Mirrored m, Vec2 player)
        {
            Vec2 party = LivingWorld.MapToScene(m.Party.Position.ToVec2());
            Vec2 ship = m.Ship.GlobalFrame.origin.AsVec2;
            bool oldFar = (ship - player).Length > 500f && (party - player).Length > 500f;
            bool rule = BattleSettings.NavalPopUnseen;
            if ((party - ship).Length > CatchUpDistance &&
                ShipPoolRules.MayCatchUp(rule, rule && ShipSight.Seen(Mission.Scene, m.Ship.GlobalFrame.origin), rule && SpotSeen(party), oldFar))
            {
                MatrixFrame f = m.Ship.GlobalFrame;
                RiverLanes.Node lane = RiverShips.On ? RiverLanes.Nearest(Mission.SceneName, party, 300f) : null;
                if (lane != null) party = lane.At;   // a party on a river is caught up on its lane, in the channel
                f.origin = new Vec3(party.x, party.y, f.origin.z);
                NavalWorldLogic.Teleport(_ships, m.Ship, f, true);
                CaughtUp++;
                return;
            }
            // Lead the party a little: its campaign target direction, 150 m ahead of where it is.
            Vec2 target = LivingWorld.MapToScene(m.Party.TargetPosition.ToVec2());
            Vec2 dir = (target - party).Normalized();
            Vec2 aim = dir.IsNonZero() ? party + dir * 150f : party;
            if (RiverShips.On) aim = RiverLanes.Waypoint(Mission.SceneName, ship, aim);   // on a river: along its lanes, not over the banks
            if (m.Ship.IsAIControlled) m.Ship.AIController.SetTargetPosition(in aim);
        }

        // ---- naval_mirror_pool (D117) ----

        /// <summary>A fleet coming into reach: a parked pool ship of its hull, else of its class (named after the fleet's flagship;
        /// War Sails takes it back from its removed-ship pool: enabled and moved, no prefab, no factory). With neither, its own
        /// ownerless ship is prepared over frames (ShipPrewarm: prefab, upgrades, deck navmesh, one a frame) and spawned at the next tick.</summary>
        private void ShowPooled(MobileParty party, Ship flag, MatrixFrame f)
        {
            ShipHull hull = flag.ShipHull;
            int slot = TakeParked(hull.StringId, (int)hull.Type);
            if (slot >= 0)
            {
                Ship pooled = _poolOrigin[slot];
                pooled.SetName(flag.Name);
                Place(party, pooled, f, null, slot, _poolHull[slot] == hull.StringId);
                return;
            }
            var own = new Ship(hull);   // (unowned, as the camps' and the ferry's: never in the campaign; it can be parked when it goes)
            own.SetName(flag.Name);
            _prep = ShipPrewarm.Prepare(own, f);
            _prepParty = party;
        }

        /// <summary>The prepared fleet's ship spawned once its preparation is done, or the preparation dropped when the fleet is no
        /// longer wanted (landed, in a battle, claimed, shown already, or out of reach). Its spot was unseen when it was chosen; the
        /// prepared hull stands there since (as the raider camps' does), so no second sight test.</summary>
        private void SpawnPrepared(Vec2 at)
        {
            MobileParty party = _prepParty;
            bool wanted = party != null && party.IsActive && party.IsCurrentlyAtSea && party.MapEvent == null && !_live.ContainsKey(party) &&
                          !NavalFlags.Claimed.ContainsKey(party) && (LivingWorld.MapToScene(party.Position.ToVec2()) - at).Length < DropRadius;
            ShipPrewarm.Prepared p = _prep;
            switch (MirrorPoolRules.PrepNext(wanted, p.CanSpawn))
            {
                case MirrorPoolRules.PrepStep.Wait:
                    return;
                case MirrorPoolRules.PrepStep.Drop:
                    _prep = null; _prepParty = null;
                    try { ShipPrewarm.EndSpawn(p); } catch (Exception e) { Log.Info("naval mirror: dropping a prepared ship failed: " + e.Message); }
                    return;
                default:
                    _prep = null; _prepParty = null;
                    Place(party, (Ship)p.Origin, p.Frame, p, -1, true);
                    return;
            }
        }

        /// <summary>The ship into the world (from the pool when <paramref name="slot"/> is one, else prepared or built) and shown
        /// as the fleet's: sails set, its crew coming a few a frame.</summary>
        private void Place(MobileParty party, Ship origin, MatrixFrame f, ShipPrewarm.Prepared prepared, int slot, bool sameHull)
        {
            try
            {
                MissionShip ship = NavalWorldLogic.Spawn(_ships, origin, f, FleetTeam, false, out long ms, prepared, initializeMachines: slot < 0);
                bool reused = slot >= 0 && ReferenceEquals(ship, _poolShip[slot]);
                if (slot >= 0 && !reused)
                {
                    // Built anew after all (the parked one had gone between the check and the spawn): its machines need their setup.
                    try { ship.FinalizeDeployment(true); }
                    catch (Exception e) { Log.Info($"naval mirror: setting up a rebuilt pool ship failed: {e.GetType().Name}: {e.Message}"); }
                }
                if (slot >= 0)
                {
                    _slots[slot] = ShipPoolRules.Slot.InUse;
                    _poolShip[slot] = ship;   // (War Sails built a new one if the parked one had gone: then that one is the slot's)
                }
                if (PopIn.PopLog.On) PopIn.PopLog.Event("ship", true, f.origin, 22f, 15f, 0f);
                ship.SetCustomSailSetting(true, SailInput.Full);
                var mirrored = new Mirrored { Party = party, Ship = ship, PoolSlot = slot, Ownerless = true };
                _live[party] = mirrored;
                try { Man(mirrored); }
                catch (Exception e) { Log.Info($"naval mirror: {party.Name}'s crew not spawned: {e.GetType().Name}: {e.Message}"); }
                Spawned++;
                if (reused) { if (sameHull) PoolByHull++; else PoolByClass++; }
                else if (prepared != null) PreparedSpawns++;
                if (!reused && ms > WorstShowMs) WorstShowMs = ms;
                Log.Info($"naval mirror: {party.Name} ({party.Ships.Count} ships) shown as {origin.Name} ({origin.ShipHull.StringId}) in {ms} ms" +
                         (reused ? $" (from the mirror pool, slot {slot}, {(sameHull ? "its hull" : "its class")})" :
                          slot >= 0 ? $" (mirror pool slot {slot}: its parked ship had gone, built anew)" :
                          prepared != null ? $" (prepared over frames: {string.Join(" + ", prepared.StepMs.Select(x => x.ToString("F0")))} ms)" : ""));
            }
            catch (Exception e)
            {
                if (slot >= 0) _slots[slot] = ShipPoolRules.Slot.Dead;
                Log.Info($"naval mirror: {party.Name} could not be shown: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>A shown ship going: parked back in the pool (its own slot, or an empty one for a ship spawned in play) when it is
        /// the pool's kind and nobody stays aboard; else removed as before.</summary>
        private void Release(Mirrored m)
        {
            if (m.Ownerless && _slots != null && GiveBack(m)) return;
            _ships.RemoveShip(m.Ship);
        }

        /// <summary>True when the ship is out of the world afterwards (parked, or taken out by a park that did not pool it).</summary>
        private bool GiveBack(Mirrored m)
        {
            int slot = m.PoolSlot;
            bool adopt = slot < 0;
            if (adopt && (slot = MirrorPoolRules.Adopt(_slots)) < 0) return false;
            bool aboard = false, player = false;
            try
            {
                player = m.Ship.IsPlayerControlled;
                // (its own crew is fading out, Unman: the engine removes them within a frame or two; anyone else keeps it out of the pool)
                foreach (Agent a in Mission.Agents)
                    if (a.IsActive() && !a.IsFadingOut() && m.Ship.GetIsAgentOnShip(a)) { aboard = true; break; }
            }
            catch (Exception) { aboard = true; }
            if (!ShipPoolRules.ParkOnReturn(true, aboard, player))
            {
                if (!adopt) _slots[slot] = ShipPoolRules.Slot.Dead;
                Log.Info($"naval mirror: {m.Party.Name}'s ship not parked ({(player ? "the player's ship" : "someone aboard")}); removed");
                return false;
            }
            bool parked = false;
            try { parked = NavalWorldLogic.Park(_ships, m.Ship); }
            catch (Exception e) { Log.Info($"naval mirror: parking {m.Party.Name}'s ship failed: {e.GetType().Name}: {e.Message}"); }
            if (adopt)
            {
                if (parked && m.Ship.ShipOrigin is Ship origin)
                {
                    _slots[slot] = ShipPoolRules.Slot.Parked;
                    _poolOrigin[slot] = origin;
                    _poolShip[slot] = m.Ship;
                    _poolHull[slot] = origin.ShipHull.StringId;
                    _poolType[slot] = (int)origin.ShipHull.Type;
                    Adopted++;
                }
            }
            else _slots[slot] = ShipPoolRules.AfterReturn(parked);
            if (parked)
            {
                ParkedAgain++;
                Log.Info($"naval mirror: {m.Party.Name}'s ship parked in the mirror pool, slot {slot}{(adopt ? " (kept: spawned in play)" : "")}");
            }
            return parked || !_ships.AllShips.Contains(m.Ship);
        }

        /// <summary>A parked pool ship for a fleet (its slot): its hull first, else its class; checked still parked (a slot whose ship
        /// has gone is dead), or -1.</summary>
        private int TakeParked(string hull, int type)
        {
            if (_slots == null) return -1;
            int slot;
            while ((slot = MirrorPoolRules.Take(_slots, _poolHull, _poolType, hull, type)) >= 0)
            {
                if (NavalWorldLogic.IsParked(_ships, _poolShip[slot])) return slot;
                _slots[slot] = ShipPoolRules.Slot.Dead;
                Log.Info($"naval mirror: pool ship {slot} is no longer parked (War Sails' pool was emptied); dead");
            }
            return -1;
        }

        /// <summary>One ownerless ship a frame spawned and parked while the loading screen is up (its spawn under the loading screen,
        /// not in play), of the hulls the nearest fleets at sea sail (MirrorPoolRules.PickHulls). Once the loading screen is down it
        /// stops: what is not pooled by then is prepared over frames in play, and kept in an empty slot when it goes.</summary>
        private void FillPool(int size)
        {
            if (_slots == null)
            {
                _slots = new ShipPoolRules.Slot[size];
                _poolOrigin = new Ship[size];
                _poolShip = new MissionShip[size];
                _poolHull = new string[size];
                _poolType = new int[size];
            }
            bool up = false;
            try { up = LoadingWindow.IsLoadingWindowActive; } catch (Exception) { }
            if (_fillHulls == null && up) _fillHulls = FillHulls(size);
            int slot = Array.IndexOf(_slots, ShipPoolRules.Slot.Empty);
            if (!ShipPoolRules.FillNow(_slots, _fillFailures, up) || _fillHulls == null || slot >= _fillHulls.Count)
            {
                _fillDone = true;
                Log.Info($"naval mirror: pool {_slots.Count(x => x == ShipPoolRules.Slot.Parked)} of {size} parked " +
                         $"({(up ? "full, failing or no more hulls" : "the loading screen is down")}; {_fillFailures} failed; hulls {string.Join(", ", _fillHulls ?? new List<string>())}" +
                         $"{(_fillFrameTried && !_hasFillFrame ? "; no fleet at sea over deep water found" : "")})");
                return;
            }
            Team team = FleetTeam;
            if (team == null || !FillFrame()) return;   // (not yet: tried again next frame while the loading screen is up)
            ShipHull hull = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ShipHull>(_fillHulls[slot]);
            if (hull == null) { _fillFailures++; _slots[slot] = ShipPoolRules.Slot.Dead; return; }
            var origin = new Ship(hull);
            try
            {
                MissionShip ship = NavalWorldLogic.Spawn(_ships, origin, _fillFrame, team, false, out long ms);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (NavalWorldLogic.Park(_ships, ship))
                {
                    _slots[slot] = ShipPoolRules.Slot.Parked;
                    _poolOrigin[slot] = origin;
                    _poolShip[slot] = ship;
                    _poolHull[slot] = hull.StringId;
                    _poolType[slot] = (int)hull.Type;
                    Log.Info($"naval mirror: pool ship {slot} ({hull.StringId}) spawned in {ms} ms and parked in {sw.ElapsedMilliseconds} ms under the loading screen");
                }
                else
                {
                    _fillFailures++;
                    _slots[slot] = ShipPoolRules.Slot.Dead;
                    if (_ships.AllShips.Contains(ship)) _ships.RemoveShip(ship);
                    Log.Info($"naval mirror: pool ship {slot} could not be parked; removed");
                }
            }
            catch (Exception e)
            {
                _fillFailures++;
                _slots[slot] = ShipPoolRules.Slot.Dead;
                Log.Info($"naval mirror: pool ship {slot} not spawned: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The fleets at sea now, nearest the player first: their flagships' hulls to pool.</summary>
        private static List<string> FillHulls(int size)
        {
            Vec2 me = LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
            var fleets = new List<MirrorPoolRules.Fleet>();
            foreach (MobileParty p in MobileParty.All)
            {
                if (!p.IsActive || p == MobileParty.MainParty || !p.IsCurrentlyAtSea || p.Ships.Count == 0) continue;
                Ship flag = p.Party.FlagShip ?? p.Ships.FirstOrDefault();
                if (flag?.ShipHull == null) continue;
                fleets.Add(new MirrorPoolRules.Fleet(flag.ShipHull.StringId, (int)flag.ShipHull.Type, (LivingWorld.MapToScene(p.Position.ToVec2()) - me).Length));
            }
            return MirrorPoolRules.PickHulls(fleets, size);
        }

        /// <summary>Where the pool's ships are spawned before they are parked: deep water (3 m, as Show asks) under the nearest fleet
        /// at sea that has it. Tried once.</summary>
        private bool FillFrame()
        {
            if (_fillFrameTried) return _hasFillFrame;
            _fillFrameTried = true;
            Scene scene = Mission.Scene;
            Vec2 me = LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
            float best = float.MaxValue;
            foreach (MobileParty party in MobileParty.All)
            {
                if (!party.IsActive || party == MobileParty.MainParty || !party.IsCurrentlyAtSea) continue;
                Vec2 p = LivingWorld.MapToScene(party.Position.ToVec2());
                float d = (p - me).Length;
                if (d >= best || WorldWater.SeaLevelAt(scene, p) - scene.GetTerrainHeight(p, true) < 3f) continue;
                best = d;
                _fillFrame = MatrixFrame.Identity;
                _fillFrame.origin = new Vec3(p.x, p.y, scene.GetWaterLevelAtPosition(p, true, false));
                _hasFillFrame = true;
            }
            return _hasFillFrame;
        }

        protected override void OnEndMission()
        {
            _live.Clear();
            if (_prep != null)
            {
                try { ShipPrewarm.EndSpawn(_prep); } catch (Exception) { }
                _prep = null; _prepParty = null;
            }
        }
    }
}
