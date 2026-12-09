using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.View;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Naval blockades in the world (vanilla completeness: War Sails blockades a besieged port when the besiegers have
    /// ships -- SiegeEvent.IsBlockadeActive, set as the siege starts or later -- and the map shows the besiegers' ships in
    /// arcs off the port, NavalDLCViewHelpers.BlockadeVisualHelper). Here, within <see cref="ShowRadius"/> of the player,
    /// every blockaded port shows the besieging parties' ships (flagships first, at most <see cref="MaxShips"/>) as visual
    /// ships in deep water on native's arcs (GetPositionsOnBlockadeArc: from the port position out, away from the town),
    /// broadside to the port, bobbing at the water line; they go when the blockade lifts or the player is beyond
    /// <see cref="HideRadius"/>. The blockade's battles are naval map events at the port: NavalFight fights them.
    /// </summary>
    public class NavalBlockade : MissionLogic
    {
        public const float ShowRadius = 1800f, HideRadius = 2300f;
        public static int MaxShips = 12;
        private const float WaterlineSink = 0.6f, Apart = 45f;

        private sealed class Shown
        {
            public Ship Ship;
            public GameEntity Entity;
            public MatrixFrame Frame;
        }

        private readonly Dictionary<Settlement, List<Shown>> _ports = new Dictionary<Settlement, List<Shown>>();
        private readonly Dictionary<Settlement, int> _signature = new Dictionary<Settlement, int>();
        private float _t, _next;

        public static NavalBlockade Instance => Mission.Current?.GetMissionBehavior<NavalBlockade>();
        public static int Blockades { get; private set; }
        public int ShownAt(Settlement port) => _ports.TryGetValue(port, out List<Shown> l) ? l.Count(s => s.Entity != null) : 0;
        public IEnumerable<MatrixFrame> FramesAt(Settlement port) => _ports.TryGetValue(port, out List<Shown> l) ? l.Select(s => s.Frame) : Enumerable.Empty<MatrixFrame>();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.NavalBlockade) return;
            // A sea fight brings the blockaders' real ships (NavalFight): the shown ones go meanwhile.
            if (NavalFight.Instance?.Active == true)
            {
                foreach (Settlement s in _ports.Keys.ToList()) Hide(s, "a sea fight is on");
                return;
            }
            foreach (List<Shown> list in _ports.Values)
            {
                foreach (Shown s in list) Bob(s);
            }
            if (_t < _next || Campaign.Current == null) return;
            _next = _t + 2f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            try
            {
                Vec2 at = me.Position.AsVec2;
                foreach (Settlement s in _ports.Keys.ToList())
                {
                    bool active = s.SiegeEvent != null && s.SiegeEvent.IsBlockadeActive;
                    if (!active || (LivingWorld.MapToScene(s.PortPosition.ToVec2()) - at).Length > HideRadius) Hide(s, active ? "out of sight" : "the blockade lifted");
                }
                foreach (SiegeEvent e in Campaign.Current.SiegeEventManager.SiegeEvents)
                {
                    Settlement s = e?.BesiegedSettlement;
                    if (s == null || !s.HasPort || !e.IsBlockadeActive || e.ReadyToBeRemoved) continue;
                    if ((LivingWorld.MapToScene(s.PortPosition.ToVec2()) - at).Length > ShowRadius) continue;
                    List<Ship> ships = Ships(e);
                    int sig = ships.Aggregate(17, (h, x) => h * 31 + x.GetHashCode());
                    if (_ports.ContainsKey(s) && _signature.TryGetValue(s, out int old) && old == sig) continue;
                    if (_ports.ContainsKey(s)) Hide(s, "its ships changed");
                    Show(s, ships, sig);
                }
            }
            catch (Exception ex)
            {
                Log.Info($"naval blockade: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                _next = _t + 10f;
            }
        }

        /// <summary>The besiegers' ships, the leader's flagship first, then each party's flagship, then the rest.</summary>
        private static List<Ship> Ships(SiegeEvent e)
        {
            var parties = e.BesiegerCamp.GetInvolvedPartiesForEventType().Where(p => p.Ships.Count > 0).ToList();
            PartyBase leader = e.BesiegerCamp.LeaderParty?.Party;
            parties = parties.OrderBy(p => p == leader ? 0 : 1).ToList();
            var flags = parties.Select(p => p.FlagShip ?? p.Ships.First()).ToList();
            var rest = parties.SelectMany(p => p.Ships.Where(x => !flags.Contains(x)));
            return flags.Concat(rest).Take(MaxShips).ToList();
        }

        private void Show(Settlement port, List<Ship> ships, int sig)
        {
            Scene scene = Mission.Scene;
            var list = new List<Shown>();
            _ports[port] = list;
            _signature[port] = sig;
            Vec2 portAt = LivingWorld.MapToScene(port.PortPosition.ToVec2());
            Vec2 town = LivingWorld.MapToScene(port.Position.ToVec2());
            // Native's arcs (map units: 1.2 between arcs, ~60 m here), as many places as ships and some spare for land.
            List<Vec3> arc = NavalDLCViewHelpers.BlockadeVisualHelper.GetPositionsOnBlockadeArc(port, 6, ships.Count * 2 + 6, 1.6f, 1.2f);
            var placed = new List<Vec2>();
            int skipped = 0;
            foreach (Vec3 a in arc)
            {
                if (placed.Count >= ships.Count) break;
                Vec2 p = LivingWorld.MapToScene(a.AsVec2);
                if (!Deep(scene, p))
                {
                    // Off the land: the nearest deep water within 200 m (FindSea's 6 m under the keel).
                    if (!NavalSpikeTest.FindSea(scene, p, out Vec2 sea, out _, 200f)) { skipped++; continue; }
                    p = sea;
                }
                if (placed.Any(q => (q - p).Length < Apart)) { skipped++; continue; }
                placed.Add(p);
            }
            for (int i = 0; i < placed.Count; i++)
            {
                Vec2 p = placed[i];
                Vec2 out_ = (p - portAt).LengthSquared > 1f ? (p - portAt).Normalized() : (portAt - town).Normalized();
                Vec2 heading = out_.IsNonZero() ? out_.LeftVec() : new Vec2(1f, 0f);   // broadside to the port
                try
                {
                    Shown s = Create(ships[i], p, heading);
                    if (s != null) list.Add(s);
                }
                catch (Exception e)
                {
                    Log.Info($"naval blockade: {port.Name}: {ships[i].Name} not shown: {e.GetType().Name}: {e.Message}");
                }
            }
            Blockades++;
            Log.Info($"naval blockade: {port.Name} blockaded by {port.SiegeEvent.BesiegerCamp.LeaderParty?.Name}: {list.Count} of {ships.Count} ships shown off its port " +
                     $"({skipped} arc places on land or crowded)");
        }

        private static bool Deep(Scene scene, Vec2 p) => WorldWater.SeaLevelAt(scene, p) - scene.GetTerrainHeight(p, true) > 4f;

        private Shown Create(Ship ship, Vec2 at, Vec2 heading)
        {
            string prefab = MBObjectManager.Instance.GetObject<MissionShipObject>(((IShipOrigin)ship).OriginShipId)?.Prefab;
            if (prefab == null) return null;
            GameEntity e = VisualShipFactory.CreateVisualShip(prefab, Mission.Scene, ship.GetShipVisualSlotInfos(), ship.RandomValue,
                ship.HitPoints / Math.Max(1f, ship.MaxHitPoints));
            if (e == null) return null;
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(at.x, at.y, Mission.Scene.GetWaterLevelAtPosition(at, true, false) - WaterlineSink);
            f.rotation.f = new Vec3(heading.x, heading.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            e.SetGlobalFrame(in f);
            return new Shown { Ship = ship, Entity = e, Frame = f };
        }

        private void Bob(Shown s)
        {
            if (s.Entity == null) return;
            MatrixFrame f = s.Frame;
            f.origin.z = Mission.Scene.GetWaterLevelAtPosition(f.origin.AsVec2, true, false) - WaterlineSink;
            s.Entity.SetGlobalFrame(in f);
        }

        private void Hide(Settlement port, string why)
        {
            if (!_ports.TryGetValue(port, out List<Shown> list)) return;
            foreach (Shown s in list) s.Entity?.Remove(0);
            _ports.Remove(port);
            _signature.Remove(port);
            Log.Info($"naval blockade: {port.Name}'s blockade ships taken away ({why})");
        }

        protected override void OnEndMission()
        {
            foreach (Settlement s in _ports.Keys.ToList()) Hide(s, "the world closed");
        }
    }
}
