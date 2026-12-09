using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Portage (wishlist; tools/re/NAVAL_WISHLIST.md 1): light ships carried overland by their crews, slowly, the party
    /// on foot. Behind battle_settings.txt portage=1.
    /// <list type="bullet">
    /// <item>Which ships: light, shallow-draught hulls (the light longship, galleys, the catship, knarr and dhow,
    /// fishing boats) and the plain longship (northern_medium_ship, 30 t); never story hulls. Every ship of the party
    /// must qualify (one anchor per party: a ship left behind would need a second owner).</item>
    /// <item>Hauling crew: max(skeletal crew, tonnes x <see cref="BattleSettings.PortageMenPerTonne"/>) a ship, summed;
    /// healthy men count one, pack animals and horses four.</item>
    /// <item>Starting: going ashore with Ctrl+G (ShoreLaunch), or Ctrl+G by the party's ship left at a shore. The
    /// campaign: PortageBehavior.Hauling, the anchor cleared, the ships kept in the party.</item>
    /// <item>In the world: the flagship as a visual ship (VisualShipFactory: no physics, no navmesh) dragged along the
    /// player's track, bow first, pitched to the ground under bow and stern; up to <see cref="MaxHaulers"/> of the
    /// party's men walk at its sides; the hero walks at <see cref="BattleSettings.PortageSpeed"/> of normal.</item>
    /// <item>Ending: Ctrl+B at any shore with deep water launches the ships at once (they are at hand: no fleet to wait
    /// for), or Ctrl+G there leaves them anchored at that shore.</item>
    /// </list>
    /// The campaign side -- the speed model, the hour's launch, damage to hauled ships in a lost land battle, drag marks
    /// on the map, AI parties hauling -- is PortageCampaign's (naval_portage_* / naval_ai_portage).
    /// </summary>
    public class Portage : MissionLogic
    {
        public static int MaxHaulers = 12;
        public static float KeelLift = 0.8f;

        /// <summary>Hull masses in tonnes (mission_ships.xml, the research table); other light shallow hulls 25 t.</summary>
        public static readonly Dictionary<string, float> Tonnes = new Dictionary<string, float>
        {
            { "northern_light_ship", 18f }, { "western_light_ship", 20f }, { "central_light_ship", 20f }, { "battanian_light_ship", 24f },
            { "northern_trade_ship", 40f }, { "eastern_trade_ship", 40f }, { "fishing_ship", 60f }, { "southern_fishing_ship", 60f },
            { "northern_medium_ship", 30f },
        };

        public static Portage Instance => Mission.Current?.GetMissionBehavior<Portage>();

        private GameEntity _visual;
        private float _length = 20f, _beam = 5f;
        private Vec2 _shipAt, _shipFwd;
        private readonly List<Vec2> _trail = new List<Vec2>();
        private readonly List<Agent> _haulers = new List<Agent>();
        private float _t, _next;
        private Vec2 _lastHero;
        private bool _limited;
        private float _showAgainAt;   // (portage_spawn_once: no hull shown -- the next try)
        private bool _noHullSaid;

        /// <summary>Test only (set:portage_no_hull=1): the hull is never shown, as when a save loaded mid-haul finds no flagship
        /// or prefab -- HOTFIX row 22's case, where 0.1 spawned <see cref="MaxHaulers"/> haulers every frame.</summary>
        public static bool NoHullTest => BattleSettings.Raw("portage_no_hull") == "1";

        public bool Hauling => PortageBehavior.Hauling;
        public float Hauled { get; private set; }
        public int Haulers => _haulers.Count(a => a.IsActive());
        public GameEntity Visual => _visual;
        public Vec2 ShipAt => _shipAt;
        public float Length => _length;
        public string LastReport { get; private set; } = "";

        // ---------------------------------------------------------------- rules

        public static bool Eligible(Ship ship, out float tonnes)
        {
            tonnes = 0f;
            if (ship?.ShipHull == null) return false;
            string id = ship.ShipHull.StringId ?? "";
            if (id.Contains("story") || id.Contains("quest")) return false;
            if (Tonnes.TryGetValue(id, out tonnes)) return true;
            tonnes = 25f;
            return ship.ShipHull.Type.ToString() == "Light" && ship.ShipHull.CanNavigateShallowWater;
        }

        public static int CrewFor(Ship ship, float tonnes) =>
            Math.Max(ship.ShipHull.SkeletalCrewCapacity, (int)Math.Ceiling(tonnes * BattleSettings.PortageMenPerTonne));

        /// <summary>Whether the party can haul its ships now: switch on, every ship light enough, men enough, no War
        /// Sails story quest under way (its rafts and ferries assume ships are parked or at sea).</summary>
        public static bool CanHaul(out string why)
        {
            why = "";
            MobileParty party = MobileParty.MainParty;
            if (!BattleSettings.Portage) { why = "portage is off"; return false; }
            if (party.Ships.Count == 0) { why = "the party has no ships"; return false; }
            int needed = 0;
            foreach (Ship s in party.Ships)
            {
                if (!Eligible(s, out float t)) { why = $"{s.Name} ({s.ShipHull.StringId}) is too heavy to haul overland"; return false; }
                needed += CrewFor(s, t);
            }
            int have = party.MemberRoster.TotalHealthyCount + 4 * (party.ItemRoster.NumberOfPackAnimals + party.ItemRoster.NumberOfMounts);
            if (have < needed) { why = $"hauling takes {needed} men (pack animals and horses count 4), the party has {have}"; return false; }
            if (Campaign.Current.QuestManager.Quests.Any(q => q.IsOngoing && (q.GetType().Namespace ?? "").StartsWith("NavalDLC")))
            {
                why = "not during War Sails' story";
                return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- start and end

        /// <summary>The party starts hauling its ships from <paramref name="shipAt"/> (the hull's place at the shore),
        /// bow towards <paramref name="heading"/> (inland).</summary>
        public bool StartHauling(Vec2 shipAt, Vec2 heading, out string report)
        {
            if (!CanHaul(out report)) return false;
            MobileParty.MainParty.Anchor.ResetPosition();
            PortageBehavior.Hauling = true;
            Hauled = 0f;
            _trail.Clear();
            _shipAt = shipAt;
            _shipFwd = heading.IsNonZero() ? heading.Normalized() : new Vec2(1f, 0f);
            Agent me = Mission.MainAgent;
            _trail.Add(shipAt);   // the track starts at the water: the hull comes up it after the hero
            if (me != null) _trail.Add(me.Position.AsVec2);
            Show();
            SpawnHaulers();
            report = $"hauling {string.Join(", ", MobileParty.MainParty.Ships.Select(s => s.Name.ToString()))}: {Haulers} men at the hull ({_length:F0} m), " +
                     $"walking at {BattleSettings.PortageSpeed:P0}";
            LastReport = report;
            Say("Your men take up the ropes: the ships are hauled overland (slowly). Ctrl+B at deep water launches them.");
            Log.Info("portage: " + report);
            return true;
        }

        /// <summary>Hauling ends at a shore: the visual and the haulers go, the walk speed comes back. Returns where the
        /// hull was.</summary>
        public Vec2 SetDown()
        {
            PortageBehavior.Hauling = false;
            Vec2 at = _shipAt;
            Hide();
            foreach (Agent a in _haulers.Where(a => a.IsActive())) a.FadeOut(true, true);
            _haulers.Clear();
            Unlimit();
            Log.Info($"portage: set down after {Hauled:F0} m");
            return at;
        }

        private void Show()
        {
            Hide();
            if (NoHullTest)
            {
                if (!_noHullSaid) { _noHullSaid = true; Log.Info("portage: portage_no_hull=1 (test): the hull is not shown"); }
                return;
            }
            Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.FirstOrDefault();
            if (flag == null) return;
            string prefab = MBObjectManager.Instance.GetObject<MissionShipObject>(((IShipOrigin)flag).OriginShipId)?.Prefab;
            if (prefab == null) { Log.Info($"portage: no prefab for {flag.ShipHull.StringId}"); return; }
            try
            {
                _visual = VisualShipFactory.CreateVisualShip(prefab, Mission.Scene, flag.GetShipVisualSlotInfos(), flag.RandomValue,
                    flag.HitPoints / Math.Max(1f, flag.MaxHitPoints));
            }
            catch (Exception e)
            {
                Log.Info($"portage: the hauled ship could not be shown: {e.GetType().Name}: {e.Message}");
                _visual = null;
            }
            if (_visual == null) return;
            // Its size, measured along x before it is turned.
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(_shipAt.x, _shipAt.y, Mission.Scene.GetTerrainHeight(_shipAt, true));
            _visual.SetGlobalFrame(in f);
            Vec3 lo = _visual.GlobalBoxMin, hi = _visual.GlobalBoxMax;
            if (hi.x - lo.x > 4f && hi.x - lo.x < 80f) _length = hi.x - lo.x;
            if (hi.y - lo.y > 1.5f && hi.y - lo.y < 25f) _beam = hi.y - lo.y;
            Place();
        }

        private void Hide()
        {
            _visual?.Remove(0);
            _visual = null;
        }

        private void SpawnHaulers()
        {
            var troops = MobileParty.MainParty.MemberRoster.GetTroopRoster()
                .Where(e => !e.Character.IsHero && e.Number - e.WoundedNumber > 0)
                .SelectMany(e => Enumerable.Repeat(e.Character, Math.Min(MaxHaulers, e.Number - e.WoundedNumber)))
                .Take(MaxHaulers).ToList();
            int fromTheShore = 0;
            for (int i = 0; i < troops.Count; i++)
            {
                Vec3 at = Ground(Slot(i));
                if (!at.IsValid)
                {
                    // portage_haulers_ashore: the hull is still in the water (going ashore from the sea: every place beside
                    // it is off the navmesh). The man starts on the shore by the hero, and Lead walks him to his place once
                    // the hull has come up the track. Without the switch he is skipped and nothing spawns him later: nobody
                    // hauled (play:portage run 20261114_204631, "0 haulers").
                    if (BattleSettings.PortageHaulersAshore < 1) continue;
                    at = AshoreBy(i);
                    if (!at.IsValid) continue;
                    fromTheShore++;
                }
                Vec2 dir = _shipFwd;
                var data = new AgentBuildData(troops[i]).Team(Mission.PlayerTeam)
                    .TroopOrigin(new PartyAgentOrigin(PartyBase.MainParty, troops[i], -1, default, false))
                    .InitialPosition(in at).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                try
                {
                    Agent a = Mission.SpawnAgent(data);
                    _haulers.Add(a);
                }
                catch (Exception e)
                {
                    Log.Info($"portage: a hauler could not be spawned: {e.Message}");
                }
            }
            if (fromTheShore > 0) Log.Info($"portage: {fromTheShore} of {troops.Count} haulers start on the shore by the hero (no ground beside the hull yet; portage_haulers_ashore)");
        }

        /// <summary>portage_haulers_ashore: a place on the navmesh by the hero for hauler <paramref name="i"/>, on a ring
        /// 3 to 4.5 m round him (half that when the ring has no ground there); invalid when neither has ground.
        /// Level 2 tries a fan on the inland side first: 80 degrees either side of the way the hull will come (the hero
        /// stands at the water's edge, so the ring's seaward half is over water: 5 of 12 men found no ground there, run
        /// 20261114_211038), 3 and 5 m from him.</summary>
        private Vec3 AshoreBy(int i)
        {
            Agent me = Mission.MainAgent;
            if (me == null) return Vec3.Invalid;
            Vec2 hero = me.Position.AsVec2;
            if (BattleSettings.PortageHaulersAshore >= 2)
            {
                float turn = (-80f + i * (160f / Math.Max(1, MaxHaulers - 1))) * ((float)Math.PI / 180f);
                float cos = (float)Math.Cos(turn), sin = (float)Math.Sin(turn);
                var inland = new Vec2(_shipFwd.x * cos - _shipFwd.y * sin, _shipFwd.x * sin + _shipFwd.y * cos);
                Vec3 fan = Ground(hero + inland * (3f + (i % 2) * 2f));
                if (fan.IsValid) return fan;
            }
            float angle = i * (2f * (float)Math.PI / Math.Max(1, MaxHaulers));
            var away = new Vec2((float)Math.Cos(angle), (float)Math.Sin(angle));
            float ring = 3f + (i % 2) * 1.5f;
            Vec3 at = Ground(hero + away * ring);
            return at.IsValid ? at : Ground(hero + away * (ring * 0.5f));
        }

        /// <summary>Tests: the haulers within <paramref name="metres"/> of the hull's middle.</summary>
        public int HaulersWithin(float metres)
        {
            int n = 0;
            for (int i = 0; i < _haulers.Count; i++)
                if (_haulers[i].IsActive() && (_haulers[i].Position.AsVec2 - _shipAt).LengthSquared <= metres * metres) n++;
            return n;
        }

        // ---------------------------------------------------------------- the haul

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!PortageBehavior.Hauling)
            {
                if (_visual != null || _haulers.Count > 0) SetDown();
                return;
            }
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            if (_visual == null && _t > 3f)
            {
                // (portage_spawn_once, HOTFIX row 22: with no hull to show -- no flagship, no prefab, the visual threw -- 0.1 came
                // here every frame and spawned MaxHaulers more men each time. Now the hull is tried every 10 s and the haulers
                // are spawned only while there are none.)
                bool once = BattleSettings.PortageSpawnOnce;
                if (once && _t < _showAgainAt) return;
                // A save loaded while hauling: the hull behind the hero again.
                Vec2 back = me.Position.AsVec2 - me.LookDirection.AsVec2.Normalized() * (_length * 0.5f + 3f);
                _shipAt = back;
                _shipFwd = me.LookDirection.AsVec2.Normalized();
                _trail.Clear();
                _trail.Add(back);
                _trail.Add(me.Position.AsVec2);
                Show();
                if (!once || Haulers == 0) SpawnHaulers();
                if (_visual == null)
                {
                    if (once) _showAgainAt = _t + 10f;
                    return;
                }
            }
            Follow(me.Position.AsVec2);
            if (_t < _next) return;
            _next = _t + 0.5f;
            Limit(me);
            Lead();
        }

        /// <summary>The hull's middle stays on the player's track half a length and a rope behind them, bow on the track
        /// ahead.</summary>
        private void Follow(Vec2 hero)
        {
            if (_trail.Count == 0 || (hero - _trail[_trail.Count - 1]).Length > 1.5f)
            {
                if (_trail.Count > 0) Hauled += (hero - _trail[_trail.Count - 1]).Length;
                _trail.Add(hero);
            }
            float back = _length * 0.5f + 3f;
            Vec2 centre = PointBack(hero, back, out int used);
            if ((centre - _shipAt).Length < 0.05f) return;
            Vec2 bow = PointBack(hero, 3f, out _);
            Vec2 fwd = (bow - centre).Normalized();
            if (fwd.IsNonZero()) _shipFwd = (_shipFwd * 0.8f + fwd * 0.2f).Normalized();
            _shipAt = centre;
            if (used > 2 && _trail.Count > used + 4) _trail.RemoveRange(0, _trail.Count - used - 4);
            Place();
        }

        /// <summary>The point <paramref name="distance"/> m back along the track from the hero.</summary>
        private Vec2 PointBack(Vec2 hero, float distance, out int pointsUsed)
        {
            pointsUsed = 0;
            Vec2 p = hero;
            float left = distance;
            for (int i = _trail.Count - 1; i >= 0; i--)
            {
                pointsUsed++;
                float seg = (_trail[i] - p).Length;
                if (seg >= left && seg > 0.001f) return p + (_trail[i] - p) * (left / seg);
                left -= seg;
                p = _trail[i];
            }
            // The track is short (just started): keep the hull where it was, if it is behind; else straight back.
            return (_shipAt - hero).Length > distance ? _shipAt : hero - _shipFwd * distance;
        }

        /// <summary>On the ground: heights under bow and stern give the pitch, the hull raised by its keel.</summary>
        private void Place()
        {
            if (_visual == null) return;
            Scene scene = Mission.Scene;
            Vec2 bow = _shipAt + _shipFwd * (_length * 0.5f), stern = _shipAt - _shipFwd * (_length * 0.5f);
            float zb = scene.GetTerrainHeight(bow, true), zs = scene.GetTerrainHeight(stern, true), zm = scene.GetTerrainHeight(_shipAt, true);
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(_shipAt.x, _shipAt.y, Math.Max(zm, (zb + zs) * 0.5f) + KeelLift);
            f.rotation.f = new Vec3(_shipFwd.x, _shipFwd.y, (zb - zs) / Math.Max(1f, _length));
            f.rotation.f.Normalize();
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            _visual.SetGlobalFrame(in f);
        }

        private Vec2 Slot(int i)
        {
            float side = (i % 2 == 0 ? 1f : -1f) * (_beam * 0.5f + 1.3f);
            float along = _length * 0.5f - 2f - (i / 2) * 2.6f;
            return _shipAt + _shipFwd * along + _shipFwd.LeftVec() * side;
        }

        private Vec3 Ground(Vec2 p)
        {
            Scene scene = Mission.Scene;
            float h = scene.GetTerrainHeight(p, true);
            var face = PathFaceRecord.NullFaceRecord;
            Vec3 at = new Vec3(p.x, p.y, h + 0.3f);
            scene.GetNavMeshFaceIndex(ref face, at, true);
            return face.IsValid() ? at : Vec3.Invalid;
        }

        /// <summary>The haulers keep their places at the hull's sides.</summary>
        private void Lead()
        {
            for (int i = 0; i < _haulers.Count; i++)
            {
                Agent a = _haulers[i];
                if (!a.IsActive()) continue;
                Vec3 at = Ground(Slot(i));
                if (!at.IsValid) continue;
                if ((a.Position.AsVec2 - at.AsVec2).Length > 30f)
                {
                    a.TeleportToPosition(at);
                    continue;
                }
                var wp = new WorldPosition(Mission.Scene, at);
                a.SetScriptedPosition(ref wp, false);
            }
        }

        private void Limit(Agent me)
        {
            me.SetMaximumSpeedLimit(BattleSettings.PortageSpeed, true);
            me.MountAgent?.SetMaximumSpeedLimit(BattleSettings.PortageSpeed, true);
            _limited = true;
        }

        private void Unlimit()
        {
            if (!_limited) return;
            Agent me = Mission.MainAgent;
            me?.SetMaximumSpeedLimit(-1f, false);
            me?.MountAgent?.SetMaximumSpeedLimit(-1f, false);
            _limited = false;
        }

        protected override void OnEndMission()
        {
            Hide();
            _haulers.Clear();
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
