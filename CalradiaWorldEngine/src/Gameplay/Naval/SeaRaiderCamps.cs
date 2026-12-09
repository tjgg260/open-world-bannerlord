using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipInput;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using CalradiaWorldEngine.Gameplay.Hideouts;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Real ships at the sea raiders' camps (battle_settings naval_raider_camps; HIDEOUTS_GAMEPLAY 6.4's "later": the
    /// raiders' own War Sails ships, which sail off). A sea camp is a hideout of the sea raiders' culture (the
    /// sea_bandit_a-d scenes). While HideoutPresence has it occupied in the campaign and the player is within
    /// <see cref="ShowRadius"/> m, up to <see cref="MaxShips"/> ships lie anchored in the deep water nearest the camp: the
    /// flagships of the camp's parties that own ships, else the raiders' light ship (northern_light_ship, the pirates'
    /// hull). A party of the camp that leaves sails off in its own ship (the mirror lets go of it until that ship goes:
    /// NavalFlags.Claimed); when the camp empties, the rest weigh anchor and stand out to sea. Ships go once out of sight.
    /// One spawn every two seconds (a spawn frame each).
    /// </summary>
    public class SeaRaiderCamps : MissionLogic
    {
        public const float ShowRadius = 1500f, HideRadius = 2100f, MooringReach = 500f;
        public const int MaxShips = 2;
        public const string RaiderHull = "northern_light_ship";

        private sealed class Moored
        {
            public MissionShip Ship;
            public MobileParty Party;       // the camp party whose ship it is (null: the camp's own)
            public float LeftAt = -1f;
            public int PoolSlot = -1;       // naval_ship_pool: the slot it came from (-1: spawned in play)
        }

        // naval_ship_pool: ownerless raider ships spawned under the loading screen and parked in War Sails' removed-ship pool
        // (NavalWorldLogic.Park); per mission, as this logic is (no static state).
        private ShipPoolRules.Slot[] _slots;
        private Ship[] _poolOrigin;
        private MissionShip[] _poolShip;
        private int _fillFailures;
        private bool _fillDone;
        private bool _hasFillFrame, _fillFrameTried;
        private MatrixFrame _fillFrame;

        private sealed class CampShips
        {
            public HideoutPresence.Camp Camp;
            public readonly List<Moored> Ships = new List<Moored>();
            public NavalShore.Spot Mooring;
            public bool HasMooring, Tried;
            // naval_raider_camps_staged: the next ship, prepared over frames before its spawn.
            public ShipPrewarm.Prepared Prep;
            public MobileParty PrepParty;
        }

        private readonly Dictionary<string, CampShips> _camps = new Dictionary<string, CampShips>();
        private float _t, _next;
        private NavalShipsLogic _ships;

        public static int ShipsShown { get; private set; }
        // things_shippool's counters (per mission, as this logic is)
        public int PoolMoorings, NewMoorings, ParkedAgain, SeenRefusals;
        public long WorstMooringMs;
        public int PoolSize => _slots?.Length ?? 0;
        public int PoolParked => _slots?.Count(x => x == ShipPoolRules.Slot.Parked) ?? 0;
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static bool IsSeaCamp(HideoutPresence.Camp c) => c?.Spot?.Settlement?.Culture?.StringId == "sea_raiders";

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.NavalRaiderCamps || Campaign.Current == null) return;
            _ships = _ships ?? Mission.GetMissionBehavior<NavalShipsLogic>();
            if (_ships == null) return;
            if (!_fillDone && BattleSettings.NavalShipPool > 0) FillPool();
            if (_t < _next) return;
            _next = _t + 2f;
            Agent me = Mission.MainAgent;
            HideoutPresence hp = HideoutPresence.Instance;
            if (me == null || hp == null) return;
            Vec2 here = me.Position.AsVec2;
            bool spawned = false;
            foreach (HideoutPresence.Camp c in hp.Camps)
            {
                if (!IsSeaCamp(c)) continue;
                float d = (c.Spot.Centre - here).Length;
                _camps.TryGetValue(c.Spot.Id, out CampShips cs);
                if (cs == null && (d > ShowRadius || !c.Wanted)) continue;
                if (cs == null) _camps[c.Spot.Id] = cs = new CampShips { Camp = c };
                if (d > HideRadius)
                {
                    // (the ships' pop-in rule on: past the hide radius a moored ship is still some 15 px tall; each goes when unseen,
                    // and the camp is dropped when none is left)
                    if (!SightRuleOn || ClearUnseen(cs)) { Clear(cs); _camps.Remove(c.Spot.Id); }
                    continue;
                }
                Follow(cs, here);
                if (!spawned && c.Wanted && d < ShowRadius) spawned = Moor(cs);
            }
        }

        /// <summary>One more ship at the camp's moorings if it has fewer than it should (true: one was spawned).</summary>
        private bool Moor(CampShips cs)
        {
            Settlement s = cs.Camp.Spot.Settlement;
            if (cs.Prep != null)
            {
                // Prepared two seconds ago (a few frames' work): spawned from it now, or still waiting.
                if (!cs.Prep.CanSpawn) return true;
                ShipPrewarm.Prepared p = cs.Prep;
                MobileParty party = cs.PrepParty;
                cs.Prep = null; cs.PrepParty = null;
                return SpawnMoored(cs, s, p.Origin, party, p.Frame, p);
            }
            var wanted = new List<(Ship Ship, MobileParty Party)>();
            foreach (MobileParty p in s.Parties.Where(p => p.IsActive && p.Ships.Count > 0 && (!NavalFlags.Claimed.TryGetValue(p, out string who) || who == "raider camp")))
            {
                Ship flag = p.Party.FlagShip ?? p.Ships.FirstOrDefault();
                if (flag != null) wanted.Add((flag, p));
            }
            int slot = -1;
            if (wanted.Count == 0 && s.Parties.Any(p => p.IsActive && p.IsBandit))
            {
                slot = TakeParked();
                if (slot >= 0) wanted.Add((_poolOrigin[slot], null));   // naval_ship_pool: the parked one, its origin kept
                else
                {
                    ShipHull hull = MBObjectManager.Instance.GetObject<ShipHull>(RaiderHull);
                    if (hull != null) wanted.Add((new Ship(hull), null));   // (unowned, as the ferry's: never in the campaign)
                }
            }
            int live = cs.Ships.Count(m => m.LeftAt < 0f);
            if (live >= Math.Min(MaxShips, wanted.Count)) return false;
            var next = wanted.FirstOrDefault(w => !cs.Ships.Any(m => w.Party != null && m.Party == w.Party));
            if (next.Ship == null || (next.Party == null && cs.Ships.Any(m => m.Party == null && m.LeftAt < 0f))) return false;
            Scene scene = Mission.Scene;
            if (!cs.Tried)
            {
                cs.Tried = true;
                cs.HasMooring = NavalShore.FindWater(scene, cs.Camp.Spot.Centre, MooringReach, out cs.Mooring, out string why);
                if (!cs.HasMooring) Log.Info($"raider camps: {s.Name} has no deep water within {MooringReach:F0} m ({why}); no ships");
            }
            if (!cs.HasMooring) return false;
            // Side by side along the shore, bows to the land.
            Vec2 along = cs.Mooring.Seaward.LeftVec();
            Vec2 at = cs.Mooring.Water + along * (32f * cs.Ships.Count);
            if (WorldWater.DepthAt(scene, at) < 3f) at = cs.Mooring.Water - along * (32f * cs.Ships.Count);
            if (WorldWater.DepthAt(scene, at) < 3f) return false;
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(at.x, at.y, WorldWater.SurfaceAt(scene, at));
            Vec2 bow = -cs.Mooring.Seaward;
            f.rotation.f = new Vec3(bow.x, bow.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            // naval_ship_pool or naval_pop_unseen on: no ship appears where the player can see it (the user, 11-27: no visible pop-in;
            // ShipSight: in view, not behind land, 4 px or taller); tried again in 2 s.
            if (!ShipPoolRules.MayAppearOrGo(SightRuleOn, SightRuleOn && ShipSight.Seen(scene, f.origin))) { SeenRefusals++; return false; }
            if (slot >= 0 && next.Party == null && ReferenceEquals(next.Ship, _poolOrigin[slot]))
                return SpawnMoored(cs, s, next.Ship, null, f, null, slot);   // (no prefab to prepare: War Sails takes the parked ship back)
            if (next.Party != null) NavalFlags.Claimed[next.Party] = "raider camp";
            if (BattleSettings.NavalRaiderCampsStaged)
            {
                // The prefab, its upgrades and deck navmesh one a frame from now (ShipPrewarm.Tick); the spawn at the next 2 s tick.
                cs.Prep = ShipPrewarm.Prepare(next.Ship, f);
                cs.PrepParty = next.Party;
                return true;
            }
            return SpawnMoored(cs, s, next.Ship, next.Party, f, null);
        }

        private bool SpawnMoored(CampShips cs, Settlement s, IShipOrigin origin, MobileParty party, MatrixFrame f, ShipPrewarm.Prepared prepared, int slot = -1)
        {
            try
            {
                Team team = Mission.GetMissionBehavior<OpenWorldBattles>()?.NeutralTeam ?? Mission.PlayerTeam;
                MissionShip ship = NavalWorldLogic.Spawn(_ships, origin, f, team, true, out long ms, prepared, initializeMachines: slot < 0);
                bool reused = slot >= 0 && ReferenceEquals(ship, _poolShip[slot]);
                if (slot >= 0 && !reused)
                {
                    // Built anew after all (the parked one had gone between the check and the spawn): its machines need their setup.
                    try { ship.FinalizeDeployment(true); ship.SetAnchor(true, true); }
                    catch (Exception e) { Log.Info($"raider camps: setting up a rebuilt pool ship failed: {e.GetType().Name}: {e.Message}"); }
                }
                if (slot >= 0)
                {
                    _slots[slot] = ShipPoolRules.Slot.InUse;
                    _poolShip[slot] = ship;   // (War Sails built a new one if the parked one had gone: then that one is the slot's)
                }
                cs.Ships.Add(new Moored { Ship = ship, Party = party, PoolSlot = slot });
                ShipsShown++;
                if (reused) PoolMoorings++; else NewMoorings++;
                if (ms > WorstMooringMs) WorstMooringMs = ms;
                Log.Info($"raider camps: {origin.Name} moored at {s.Name}{(party != null ? $" ({party.Name}'s)" : "")} in {ms} ms" +
                         (prepared != null ? $" (prepared over frames: {string.Join(" + ", prepared.StepMs.Select(x => x.ToString("F0")))} ms)" : "") +
                         (slot >= 0 ? (reused ? $" (from the ship pool, slot {slot})" : $" (pool slot {slot}: its parked ship had gone, built anew)") : ""));
                return true;
            }
            catch (Exception e)
            {
                if (slot >= 0) _slots[slot] = ShipPoolRules.Slot.Dead;
                if (party != null) NavalFlags.Claimed.Remove(party);
                Log.Info($"raider camps: a ship at {s.Name} not shown: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>A preparation not spawned (the camp went or emptied first): its entity goes, its party's claim too.</summary>
        private static void DropPrep(CampShips cs)
        {
            if (cs.Prep == null) return;
            try { ShipPrewarm.EndSpawn(cs.Prep); } catch (Exception e) { Log.Info("raider camps: dropping a prepared ship failed: " + e.Message); }
            if (cs.PrepParty != null) NavalFlags.Claimed.Remove(cs.PrepParty);
            cs.Prep = null; cs.PrepParty = null;
        }

        /// <summary>A camp party that left sails off in its ship; an emptied camp's ships stand out to sea; gone ones go.</summary>
        private void Follow(CampShips cs, Vec2 here)
        {
            Settlement s = cs.Camp.Spot.Settlement;
            bool empty = !cs.Camp.Wanted;
            if (empty) DropPrep(cs);   // emptied before its prepared ship spawned
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            foreach (Moored m in cs.Ships.ToList())
            {
                bool left = m.Party != null && (!m.Party.IsActive || m.Party.CurrentSettlement != s);
                if (m.LeftAt < 0f && (left || empty))
                {
                    m.LeftAt = _t;
                    try
                    {
                        m.Ship.SetAnchor(false, false);
                        m.Ship.SetCustomSailSetting(true, SailInput.Full);
                        Vec2 aim = cs.Mooring.Water + cs.Mooring.Seaward * 1000f;
                        if (m.Party != null && m.Party.IsActive && m.Party.IsCurrentlyAtSea) aim = LivingWorld.MapToScene(m.Party.TargetPosition.ToVec2());
                        if (m.Ship.IsAIControlled) m.Ship.AIController.SetTargetPosition(in aim);
                    }
                    catch (Exception e) { Log.Info($"raider camps: a ship could not sail off: {e.GetType().Name}: {e.Message}"); }
                    Log.Info($"raider camps: {(m.Party != null ? m.Party.Name.ToString() : "the camp")}'s ship sails off from {s.Name}{(empty ? " (the camp is empty)" : "")}");
                }
                if (m.LeftAt < 0f) continue;
                Vec3 at = m.Ship.GlobalFrame.origin;
                bool far = (at.AsVec2 - here).Length > HideRadius;
                // (rule on: removed or parked only out of view, whatever the distance or time: no visible pop-out)
                bool seen = SightRuleOn && ShipSight.Seen(Mission.Scene, at);
                bool hidden = !SightRuleOn && pp != null && pp.Hidden(at);
                bool gone = ShipPoolRules.GoneAfterLeaving(SightRuleOn, seen, far, hidden, _t - m.LeftAt);
                if (!gone) continue;
                Remove(m);
                cs.Ships.Remove(m);
            }
        }

        /// <summary>The ships' pop-in rule (ShipSight) for the camps: naval_pop_unseen, or naval_ship_pool (a pool ship's park and
        /// unpark are moves too).</summary>
        private bool SightRuleOn => _slots != null || BattleSettings.NavalPopUnseen;

        private void Remove(Moored m)
        {
            if (m.PoolSlot >= 0 && _slots != null && GiveBack(m)) return;
            try { _ships.RemoveShip(m.Ship); } catch (Exception e) { Log.Info("raider camps: remove failed: " + e.Message); }
            if (m.Party != null) NavalFlags.Claimed.Remove(m.Party);
        }

        /// <summary>naval_ship_pool: a pool ship going from its camp parked again (true), or its slot dead and the ship left for
        /// Remove to take out as before (false; true too when the park took it out though it did not pool it).</summary>
        private bool GiveBack(Moored m)
        {
            int slot = m.PoolSlot;
            bool aboard = false, player = false;
            try
            {
                player = m.Ship.IsPlayerControlled;
                foreach (Agent a in Mission.Agents)
                    if (a.IsActive() && m.Ship.GetIsAgentOnShip(a)) { aboard = true; break; }
            }
            catch (Exception) { aboard = true; }
            if (!ShipPoolRules.ParkOnReturn(true, aboard, player))
            {
                _slots[slot] = ShipPoolRules.Slot.Dead;
                Log.Info($"raider camps: pool ship {slot} not parked ({(player ? "the player's ship" : "someone aboard")}); removed");
                return false;
            }
            bool parked = false;
            try { parked = NavalWorldLogic.Park(_ships, m.Ship); }
            catch (Exception e) { Log.Info($"raider camps: parking pool ship {slot} failed: {e.GetType().Name}: {e.Message}"); }
            _slots[slot] = ShipPoolRules.AfterReturn(parked);
            if (parked) { ParkedAgain++; Log.Info($"raider camps: pool ship {slot} parked again, out of sight"); }
            return parked || !_ships.AllShips.Contains(m.Ship);
        }

        /// <summary>A parked pool ship to moor (its slot), checked still parked (a slot whose ship has gone is dead), or -1.</summary>
        private int TakeParked()
        {
            int slot;
            while ((slot = ShipPoolRules.Take(_slots)) >= 0)
            {
                if (NavalWorldLogic.IsParked(_ships, _poolShip[slot])) return slot;
                _slots[slot] = ShipPoolRules.Slot.Dead;
                Log.Info($"raider camps: pool ship {slot} is no longer parked (War Sails' pool was emptied); spawned in play from now");
            }
            return -1;
        }

        /// <summary>naval_ship_pool: one ownerless raider ship a frame spawned and parked while the loading screen is up (its 73 + 90 ms
        /// under the loading screen, not in play), at the first sea camp's deep water. Once the loading screen is down it stops: what is
        /// not pooled by then spawns in play as before.</summary>
        private void FillPool()
        {
            int size = BattleSettings.NavalShipPool;
            if (_slots == null)
            {
                _slots = new ShipPoolRules.Slot[size];
                _poolOrigin = new Ship[size];
                _poolShip = new MissionShip[size];
            }
            bool up = false;
            try { up = LoadingWindow.IsLoadingWindowActive; } catch (Exception) { }
            if (!ShipPoolRules.FillNow(_slots, _fillFailures, up))
            {
                _fillDone = true;
                Log.Info($"raider camps: ship pool {_slots.Count(x => x == ShipPoolRules.Slot.Parked)} of {size} parked " +
                         $"({(up ? "full or failing" : "the loading screen is down")}; {_fillFailures} failed{(_fillFrameTried && !_hasFillFrame ? ", no sea camp with deep water found" : "")})");
                return;
            }
            Team team = Mission.GetMissionBehavior<OpenWorldBattles>()?.NeutralTeam ?? Mission.PlayerTeam;
            if (team == null || !FillFrame()) return;   // (not yet: tried again next frame while the loading screen is up)
            ShipHull hull = MBObjectManager.Instance.GetObject<ShipHull>(RaiderHull);
            if (hull == null) { _fillFailures = ShipPoolRules.MaxFillFailures; return; }
            int slot = Array.IndexOf(_slots, ShipPoolRules.Slot.Empty);
            var origin = new Ship(hull);
            try
            {
                MissionShip ship = NavalWorldLogic.Spawn(_ships, origin, _fillFrame, team, true, out long ms);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (NavalWorldLogic.Park(_ships, ship))
                {
                    _slots[slot] = ShipPoolRules.Slot.Parked;
                    _poolOrigin[slot] = origin;
                    _poolShip[slot] = ship;
                    Log.Info($"raider camps: pool ship {slot} ({RaiderHull}) spawned in {ms} ms and parked in {sw.ElapsedMilliseconds} ms under the loading screen");
                }
                else
                {
                    _fillFailures++;
                    if (_ships.AllShips.Contains(ship)) _ships.RemoveShip(ship);
                    Log.Info($"raider camps: pool ship {slot} could not be parked; removed");
                }
            }
            catch (Exception e)
            {
                _fillFailures++;
                Log.Info($"raider camps: pool ship {slot} not spawned: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Where the pool's ships are spawned before they are parked: deep water by the first sea camp that has it.</summary>
        private bool FillFrame()
        {
            if (_fillFrameTried) return _hasFillFrame;
            HideoutPresence hp = HideoutPresence.Instance;
            if (hp == null || hp.Camps == null || !hp.Camps.Any()) return false;   // (the camps not read yet: next frame)
            _fillFrameTried = true;
            foreach (HideoutPresence.Camp c in hp.Camps)
            {
                if (!IsSeaCamp(c) || !NavalShore.FindWater(Mission.Scene, c.Spot.Centre, MooringReach, out NavalShore.Spot w, out _)) continue;
                _fillFrame = MatrixFrame.Identity;
                _fillFrame.origin = new Vec3(w.Water.x, w.Water.y, WorldWater.SurfaceAt(Mission.Scene, w.Water));
                _hasFillFrame = true;
                break;
            }
            return _hasFillFrame;
        }

        /// <summary>The camp's ships the player cannot see now are taken out (removed or parked); true when none is left.</summary>
        private bool ClearUnseen(CampShips cs)
        {
            DropPrep(cs);
            for (int i = cs.Ships.Count - 1; i >= 0; i--)
            {
                Moored m = cs.Ships[i];
                if (ShipSight.Seen(Mission.Scene, m.Ship.GlobalFrame.origin)) continue;
                Remove(m);
                cs.Ships.RemoveAt(i);
            }
            return cs.Ships.Count == 0;
        }

        private void Clear(CampShips cs)
        {
            DropPrep(cs);
            foreach (Moored m in cs.Ships) Remove(m);
            cs.Ships.Clear();
        }

        protected override void OnEndMission()
        {
            foreach (CampShips cs in _camps.Values)
            {
                if (cs.PrepParty != null) NavalFlags.Claimed.Remove(cs.PrepParty);   // (its entity goes with the scene)
                foreach (Moored m in cs.Ships)
                    if (m.Party != null) NavalFlags.Claimed.Remove(m.Party);
            }
            _camps.Clear();
            // (the pool's parked ships go with the scene: War Sails' own removed-ship pool is the scene's)
            _slots = null; _poolOrigin = null; _poolShip = null;
        }
    }
}
