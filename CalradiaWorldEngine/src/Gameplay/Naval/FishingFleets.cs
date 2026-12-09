using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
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
    /// Fishing at sea (battle_settings naval_fishing_boats):
    /// <list type="bullet">
    /// <item><b>The village boats.</b> A fishing village (its primary production is fish) within <see cref="ShowRadius"/>
    /// has two or three of its boats out by day (the native fishing_boat prop) on the water off its shore, each working a
    /// slow circle and riding the swell; at night they are in.</item>
    /// <item><b>Your own nets.</b> Aboard your own ship at sea, nearly stopped (under 1 m/s) and not in a fight: "[F] Cast
    /// the nets" -- fish into the hold by the men aboard (twice as much from a fishing ship, War Sails' fishing_ship hull),
    /// once every <see cref="NetHours"/> campaign hours.</item>
    /// </list>
    /// </summary>
    public class FishingFleets : MissionLogic
    {
        public const float ShowRadius = 1800f, HideRadius = 2300f, NetHours = 6f;

        private sealed class Boat
        {
            public GameEntity Entity;
            public Vec2 Centre;
            public float Radius, Phase, Speed;
        }

        private readonly Dictionary<Settlement, List<Boat>> _fleets = new Dictionary<Settlement, List<Boat>>();
        private List<Settlement> _villages;
        private float _next;
        private string _shown;
        private Action _act;
        private CampaignTime _lastNets = CampaignTime.Zero;

        public static int Catches { get; private set; }
        public int Boats => _fleets.Values.Sum(l => l.Count);

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.NavalFishingBoats || Campaign.Current == null) return;
            try
            {
                Work();
                if (_act != null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13) && Interaction.InteractionHub.Instance?.Focused == null &&
                    ShipBoardPrompt.Instance?.Current == null && NavalFlags.ClaimUseKey())
                {
                    Action a = _act;
                    _act = null;
                    _shown = null;
                    ShipBoardPrompt.Instance?.KeepHelm();
                    a();
                    return;
                }
                if (Mission.CurrentTime < _next) return;
                _next = Mission.CurrentTime + 1f;
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive()) return;
                Fleets(me.Position.AsVec2);
                string text = Nets(me, out Action act);
                _act = act;
                if (text != null && text != _shown) InformationManager.DisplayMessage(new InformationMessage($"[F] {text}", Colors.Yellow));
                _shown = text;
            }
            catch (Exception e)
            {
                Log.Info($"fishing fleets: {e.GetType().Name}: {e.Message}");
                _next = Mission.CurrentTime + 10f;
            }
        }

        protected override void OnEndMission()
        {
            foreach (Settlement s in _fleets.Keys.ToList()) Hide(s);
        }

        private static bool Fishing(Settlement s) => s.IsVillage && s.Village?.VillageType?.PrimaryProduction?.StringId == "fish";

        private void Fleets(Vec2 here)
        {
            if (_villages == null) _villages = Settlement.All.Where(Fishing).ToList();
            float hour = CampaignTicker.Hour;
            bool day = hour > 5.5f && hour < 19.5f;
            foreach (Settlement v in _villages)
            {
                float d = (LivingWorld.MapToScene(v.Position.ToVec2()) - here).Length;
                bool shown = _fleets.ContainsKey(v);
                if (shown && (!day || d > HideRadius || v.IsUnderRaid || v.IsRaided)) Hide(v);
                else if (!shown && day && d < ShowRadius && !v.IsUnderRaid && !v.IsRaided) Show(v);
            }
        }

        private void Show(Settlement v)
        {
            var list = new List<Boat>();
            _fleets[v] = list;
            Scene scene = Mission.Scene;
            Vec2 at = LivingWorld.MapToScene((v.HasPort ? v.PortPosition : v.Position).ToVec2());
            if (!NavalShore.FindWater(scene, at, 900f, out NavalShore.Spot spot, out _)) return;
            int n = 2 + Math.Abs(v.StringId.GetHashCode()) % 2;
            for (int i = 0; i < n; i++)
            {
                Vec2 c = spot.Water + spot.Seaward * (120f + 110f * i) + spot.Seaward.LeftVec() * (60f * (i - n / 2));
                if (WorldWater.DepthAt(scene, c) < 1.5f) continue;
                MatrixFrame fr = MatrixFrame.Identity;
                fr.origin = new Vec3(c.x, c.y, WorldWater.SurfaceAt(scene, c) - 0.3f);
                GameEntity e = GameEntity.Instantiate(scene, "fishing_boat", fr);
                if (e == null) break;
                list.Add(new Boat { Entity = e, Centre = c, Radius = 12f + 6f * i, Phase = i * 2.1f, Speed = 0.025f + 0.01f * i });
            }
            Log.Info($"fishing fleets: {list.Count} boats out off {v.Name}");
        }

        private void Hide(Settlement v)
        {
            if (!_fleets.TryGetValue(v, out List<Boat> list)) return;
            foreach (Boat b in list) b.Entity?.Remove(0);
            _fleets.Remove(v);
        }

        /// <summary>The boats work their circles, riding the water.</summary>
        private void Work()
        {
            if (_fleets.Count == 0) return;
            Scene scene = Mission.Scene;
            float t = Mission.CurrentTime;
            foreach (List<Boat> list in _fleets.Values)
            {
                foreach (Boat b in list)
                {
                    if (b.Entity == null) continue;
                    float a = b.Phase + t * b.Speed;
                    Vec2 p = b.Centre + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * b.Radius;
                    Vec2 tangent = new Vec2(-(float)Math.Sin(a), (float)Math.Cos(a));
                    MatrixFrame fr = MatrixFrame.Identity;
                    fr.rotation.f = new Vec3(tangent.x, tangent.y, 0f);
                    fr.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
                    fr.origin = new Vec3(p.x, p.y, WorldWater.SurfaceAt(scene, p) - 0.3f);
                    b.Entity.SetGlobalFrame(in fr);
                }
            }
        }

        /// <summary>Your own ship, nearly stopped at sea, out of a fight: the nets.</summary>
        private string Nets(Agent me, out Action act)
        {
            act = null;
            if (!MobileParty.MainParty.IsCurrentlyAtSea || NavalFight.Instance?.Active == true) return null;
            if ((CampaignTime.Now - _lastNets).ToHours < NetHours) return null;
            MissionShip ship = Mission.GetMissionBehavior<NavalShipsLogic>()?.AllShips.FirstOrDefault(s => !s.IsSinking && s.Team == Mission.PlayerTeam && s.GetIsAgentOnShip(me));
            if (ship == null || ship.Physics.LinearVelocity.Length > 1f) return null;
            if (WorldWater.DepthAt(Mission.Scene, ship.GlobalFrame.origin.AsVec2) < 3f) return null;
            act = () =>
            {
                ItemObject fish = MBObjectManager.Instance.GetObject<ItemObject>("fish");
                if (fish == null) return;
                int men = Math.Max(1, MobileParty.MainParty.MemberRoster.TotalHealthyCount);
                int n = 2 + men / 12 + MBRandom.RandomInt(3);
                if (ship.ShipOrigin?.Hull?.StringId?.Contains("fishing") == true) n *= 2;
                MobileParty.MainParty.ItemRoster.AddToCounts(fish, n);
                Hero.MainHero.AddSkillXp(DefaultSkills.Steward, 20f);
                _lastNets = CampaignTime.Now;
                Catches++;
                InformationManager.DisplayMessage(new InformationMessage($"The nets come up heavy: {n} {fish.Name}.", Colors.Yellow));
                Log.Info($"fishing fleets: nets cast from {ship.ShipOrigin?.Name}: {n} fish");
            };
            return "Cast the nets";
        }
    }
}
