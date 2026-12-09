using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Ports and moored ships (GAMEPLAY_PLAN Phase 3, NAVAL_OPEN_WORLD.md spec B). Within <see cref="ShowRadius"/> of the
    /// player, each port (Settlement.HasPort, PortPosition) shows the player's parked fleet when it is anchored there
    /// (MobileParty.Anchor at that settlement) and a couple of the shipyard's ships (Town.AvailableShips) as visual ships:
    /// VisualShipFactory.CreateVisualShip -- the hull prefab with only its ship_visual_only scripts, no MissionShip, no
    /// navmesh, no physics -- bobbing at the water line (set every frame from the water height). Berths: deep water
    /// (FindSea, 6 m under the keel and around it) nearest the port position, then 30 m apart along the shore. A moored
    /// ship turns into a live MissionShip only when boarded (<see cref="NavalBoarding"/>).
    /// </summary>
    public class NavalPortStreamer : MissionLogic
    {
        public const float ShowRadius = 1500f, HideRadius = 2000f;
        private const float WaterlineSink = 0.6f;   // hulls sit this far below the water height (no physics to find it)

        public sealed class Moored
        {
            public Settlement Port;
            public Ship Ship;
            public GameEntity Entity;
            public MatrixFrame Frame;
            public bool PlayerFleet;
        }

        private readonly Dictionary<Settlement, List<Moored>> _ports = new Dictionary<Settlement, List<Moored>>();
        private List<Settlement> _havePort;
        private float _next;
        private float _t;
        private readonly Dictionary<Settlement, float> _refreshed = new Dictionary<Settlement, float>();

        public static NavalPortStreamer Instance => Mission.Current?.GetMissionBehavior<NavalPortStreamer>();
        public IEnumerable<Moored> All => _ports.Values.SelectMany(l => l);
        public int Shown => _ports.Values.Sum(l => l.Count);

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            foreach (List<Moored> list in _ports.Values)
            {
                foreach (Moored m in list) Bob(m);
            }
            if (_t < _next || Campaign.Current == null) return;
            _next = _t + 1f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            if (_havePort == null) _havePort = Settlement.All.Where(s => s.HasPort).ToList();
            Vec2 at = me.Position.AsVec2;
            foreach (Settlement s in _havePort)
            {
                float d = (PortQuays.Quay(s) - at).Length;
                bool shown = _ports.ContainsKey(s);
                if (!shown && d < ShowRadius) Show(s);
                else if (shown && d > HideRadius) Hide(s);
                else if (shown && Stale(s)) Refresh(s);
            }
        }

        /// <summary>What is moored here is no longer what the port holds: a ship just bought or sold on the port's screen, the
        /// fleet docked or gone. (A berth read once on arrival left a bought ship unseen, and with it "[F] Board", until the
        /// player walked 2 km off and came back.) Not more than once in ten seconds for a port: a hull that cannot be shown
        /// would ask for ever.</summary>
        private bool Stale(Settlement s)
        {
            if (_refreshed.TryGetValue(s, out float last) && _t - last < 10f) return false;
            MobileParty mp = MobileParty.MainParty;
            bool docked = mp.Ships.Count > 0 && !mp.IsCurrentlyAtSea && mp.Anchor != null && mp.Anchor.IsAtSettlement(s);
            List<Moored> list = _ports[s];
            bool stale = docked != list.Any(m => m.PlayerFleet)
                         || list.Any(m => m.PlayerFleet ? m.Ship.Owner != PartyBase.MainParty : m.Ship.Owner != s.Party);
            if (stale) _refreshed[s] = _t;
            return stale;
        }

        /// <summary>The party put to sea: its other ships are not moored anywhere now.</summary>
        public void FleetLeft()
        {
            foreach (Moored m in All.Where(m => m.PlayerFleet).ToList()) Remove(m);
        }

        /// <summary>Re-reads a port's ships now (after the fleet was anchored or taken).</summary>
        public void Refresh(Settlement port)
        {
            if (_ports.ContainsKey(port)) Hide(port);
            Show(port);
        }

        public void Remove(Moored m)
        {
            if (_ports.TryGetValue(m.Port, out List<Moored> list)) list.Remove(m);
            m.Entity?.Remove(0);
            m.Entity = null;
        }

        private void Show(Settlement port)
        {
            var list = new List<Moored>();
            _ports[port] = list;
            // The berth is by the port's quay in the world (its shipyard scene, PortQuays); the fleet stays at the
            // campaign's PortPosition.
            Vec2 portAt = PortQuays.Quay(port);
            if (!PortQuays.Berth(Mission.Scene, port, out Vec2 berth, out Vec2 seaward, out bool onRiver))
            {
                Log.Info($"naval ports: {port.Name}: no deep water within 600 m of the port");
                return;
            }
            var ships = new List<(Ship ship, bool player)>();
            if (MobileParty.MainParty.Anchor != null && MobileParty.MainParty.Anchor.IsAtSettlement(port) && !MobileParty.MainParty.IsCurrentlyAtSea)
            {
                ships.AddRange(MobileParty.MainParty.Ships.Take(3).Select(s => (s, true)));
            }
            if (port.Town != null) ships.AddRange(port.Town.AvailableShips.Take(2).Select(s => (s, false)));
            Vec2 along = onRiver ? seaward : seaward.RightVec();   // on a river: one behind another along its lane
            for (int i = 0; i < ships.Count; i++)
            {
                Vec2 p = berth + along * (30f * ((i + 1) / 2) * (i % 2 == 0 ? 1f : -1f));
                try
                {
                    Moored m = Create(port, ships[i].ship, p, seaward, ships[i].player);
                    if (m != null) list.Add(m);
                }
                catch (Exception e)
                {
                    Log.Info($"naval ports: {port.Name}: {ships[i].ship.Name} could not be moored: {e.GetType().Name}: {e.Message}");
                }
            }
            Log.Info($"naval ports: {port.Name} shown with {list.Count} moored ships ({list.Count(m => m.PlayerFleet)} of the player's fleet) at ({berth.x:F0},{berth.y:F0})");
        }

        private Moored Create(Settlement port, Ship ship, Vec2 at, Vec2 heading, bool player)
        {
            string prefab = MBObjectManager.Instance.GetObject<MissionShipObject>(((IShipOrigin)ship).OriginShipId)?.Prefab;
            if (prefab == null) return null;
            GameEntity e = VisualShipFactory.CreateVisualShip(prefab, Mission.Scene, ship.GetShipVisualSlotInfos(), ship.RandomValue,
                ship.HitPoints / Math.Max(1f, ship.MaxHitPoints));
            if (e == null) return null;
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(at.x, at.y, WorldWater.SurfaceAt(Mission.Scene, at) - WaterlineSink);
            f.rotation.f = new Vec3(heading.x, heading.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            e.SetGlobalFrame(in f);
            return new Moored { Port = port, Ship = ship, Entity = e, Frame = f, PlayerFleet = player };
        }

        private void Bob(Moored m)
        {
            if (m.Entity == null) return;
            MatrixFrame f = m.Frame;
            f.origin.z = WorldWater.SurfaceAt(Mission.Scene, f.origin.AsVec2) - WaterlineSink;
            m.Entity.SetGlobalFrame(in f);
        }

        private void Hide(Settlement port)
        {
            if (!_ports.TryGetValue(port, out List<Moored> list)) return;
            foreach (Moored m in list) m.Entity?.Remove(0);
            _ports.Remove(port);
        }

        protected override void OnEndMission()
        {
            foreach (Settlement s in _ports.Keys.ToList()) Hide(s);
        }
    }
}
