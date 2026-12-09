using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipInput;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The roads' ferries (battle_settings naval_road_ferry): where the road builder found no way but across water it
    /// left a ferry landing (roads.py "ferry", the cwe_ferry_landing asset in custom_assets_&lt;scene&gt;.tsv: x, y, the
    /// heading it faces the water). At each landing within <see cref="ShowMetres"/> a ferryman stands; "Cross by ferry"
    /// (a fare of <see cref="FarePerMan"/> a man) puts the player on his boat, a light live ship he sails to the other
    /// side -- the landing's partner (the nearest landing across the water within <see cref="PairMetres"/> m), else the
    /// first land straight out from it -- and lands the player there. The party crosses with the player: its map
    /// position waits (NavalFlags.Crossing) and follows the landing.
    /// </summary>
    public class RoadFerry : MissionLogic
    {
        public const float ShowMetres = 250f, DropMetres = 350f, PairMetres = 3000f, FarePerMan = 1f, MaxSeconds = 240f;

        private sealed class Landing
        {
            public Vec2 At;
            public Vec2 Out;          // toward the water
            public Landing Partner;
            public Vec2 Far;          // the land on the other side (scene)
            public Agent Man;
            public Vec3 Stand;
        }

        private List<Landing> _landings;
        private float _timer;
        private MissionShip _boat;
        private Landing _from;
        private Vec2 _toWater;
        private Vec3 _toLand;
        private float _since;

        public static RoadFerry Instance => Mission.Current?.GetMissionBehavior<RoadFerry>();
        public static int Crossings { get; private set; }
        public static string Last { get; private set; } = "";
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static void Register() => InteractionHub.Register(new Handler(), first: true);

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.NavalRoadFerry || Campaign.Current == null) return;
            try
            {
                if (_boat != null) { Sail(); return; }
                if ((_timer -= dt) > 0f) return;
                _timer = 1f;
                if (_landings == null) Load();
                UpdateMen();
            }
            catch (Exception e)
            {
                Log.Info($"road ferry: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }

        protected override void OnEndMission()
        {
            NavalFlags.Crossing = false;
            _boat = null;
        }

        private void Load()
        {
            _landings = new List<Landing>();
            string path = Path.Combine(WorldData.Root, $"custom_assets_{Mission.SceneName}.tsv");
            if (File.Exists(path))
            {
                var inv = CultureInfo.InvariantCulture;
                foreach (string line in File.ReadLines(path))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 5 || f[0] != "cwe_ferry_landing") continue;
                    if (!float.TryParse(f[1], NumberStyles.Float, inv, out float x) || !float.TryParse(f[2], NumberStyles.Float, inv, out float y)) continue;
                    float.TryParse(f[4], NumberStyles.Float, inv, out float deg);
                    float a = deg * (float)Math.PI / 180f;
                    _landings.Add(new Landing { At = new Vec2(x, y), Out = new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) });
                }
            }
            Scene scene = Mission.Scene;
            foreach (Landing l in _landings)
            {
                // The partner: the nearest other landing with water between (the road builder's two sides of a crossing).
                l.Partner = _landings.Where(o => o != l && (o.At - l.At).Length < PairMetres && Wet(scene, (o.At + l.At) * 0.5f))
                    .OrderBy(o => (o.At - l.At).Length).FirstOrDefault();
                if (l.Partner == null)
                {
                    // Else the first land past at least 40 m of water straight out (the heading it faces, else toward the
                    // deepest water near it).
                    Vec2 dir = l.Out.IsNonZero() ? l.Out : new Vec2(1f, 0f);
                    l.Far = FarShore(scene, l.At, dir);
                    if (!l.Far.IsValid && NavalSpikeTest.FindSea(scene, l.At, out Vec2 sea, out _, 600f)) l.Far = FarShore(scene, l.At, (sea - l.At).Normalized());
                }
                else l.Far = l.Partner.At;
            }
            Log.Info($"road ferry: {_landings.Count} ferry landings, {_landings.Count(l => l.Partner != null)} with a partner across, {_landings.Count(l => l.Partner == null && l.Far.IsValid)} with a far shore");
        }

        private static bool Wet(Scene scene, Vec2 p) => WorldWater.DepthAt(scene, p) > 0.5f;

        private static Vec2 FarShore(Scene scene, Vec2 from, Vec2 dir)
        {
            float wet = 0f;
            for (float r = 10f; r <= PairMetres; r += 10f)
            {
                Vec2 p = from + dir * r;
                if (Wet(scene, p)) { wet += 10f; continue; }
                if (wet >= 40f) return p;
            }
            return Vec2.Invalid;
        }

        private void UpdateMen()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            Vec2 here = me.Position.AsVec2;
            foreach (Landing l in _landings)
            {
                float d = (l.At - here).Length;
                if (l.Man != null && (!l.Man.IsActive() || d > DropMetres))
                {
                    if (l.Man.IsActive()) l.Man.FadeOut(true, true);
                    l.Man = null;
                }
                if (d > ShowMetres || l.Man != null || !l.Far.IsValid) continue;
                Vec3 stand = Ferry.Land(l.At + l.Out * 10f, l.At - l.Out * 30f);
                if (!stand.IsValid) continue;
                l.Stand = stand;
                Settlement near = Settlement.All.Where(s => s.IsVillage || s.IsTown).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - l.At).LengthSquared).FirstOrDefault();
                CharacterObject c = near?.Culture?.Villager ?? CharacterObject.PlayerCharacter.Culture.Villager;
                if (c == null) continue;
                Equipment clothes = (c.RandomCivilianEquipment ?? c.FirstBattleEquipment).Clone();
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) clothes[i] = EquipmentElement.Invalid;
                Vec2 face = l.Out.IsNonZero() ? l.Out : new Vec2(0f, 1f);
                Vec3 at = stand;
                l.Man = Mission.SpawnAgent(new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SimpleAgentOrigin(c, -1, null, default)).Equipment(clothes)
                    .InitialPosition(in at).InitialDirection(in face).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true));
                l.Man?.SetMaximumSpeedLimit(0.01f, false);
            }
        }

        private Landing LandingOf(Agent a) => _landings?.FirstOrDefault(l => l.Man == a);

        private static int Fare() => Math.Max(5, (int)Math.Ceiling(FarePerMan * (MobileParty.MainParty?.MemberRoster.TotalManCount ?? 1)));

        /// <summary>Across from this landing (tests call it too).</summary>
        internal bool Cross(Agent man, out string why)
        {
            why = null;
            Landing l = LandingOf(man);
            if (l == null || _boat != null) { why = "no ferry here"; return false; }
            if (MobileParty.MainParty.IsCurrentlyAtSea || MobileParty.MainParty.Army != null) { why = "not with an army or at sea"; return false; }
            int fare = Fare();
            if (Hero.MainHero.Gold < fare) { why = $"the fare is {fare} denars"; return false; }
            Scene scene = Mission.Scene;
            Vec2 from = NavalShore.FindWater(scene, l.At, 120f, out NavalShore.Spot spot, out _) ? spot.Water : l.At + l.Out * 20f;
            Vec2 toWater = NavalShore.FindWater(scene, l.Far, 120f, out NavalShore.Spot far, out _) ? far.Water : l.Far - (l.Far - l.At).Normalized() * 20f;
            Vec3 toLand = Ferry.Land(toWater, l.Far + (l.Far - l.At).Normalized() * 30f);
            if (!toLand.IsValid) { why = "no landing on the other side"; return false; }
            ShipHull hull = MBObjectManager.Instance.GetObject<ShipHull>("fishing_ship") ?? MBObjectManager.Instance.GetObject<ShipHull>("northern_light_ship");
            if (hull == null) { why = "no boat"; return false; }
            MatrixFrame f = MatrixFrame.Identity;
            Vec2 head = (toWater - from).Normalized();
            f.origin = new Vec3(from.x, from.y, WorldWater.SurfaceAt(scene, from));
            f.rotation.f = new Vec3(head.x, head.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            _boat = NavalWorldLogic.Spawn(Mission.GetMissionBehavior<NavalShipsLogic>(), new Ship(hull), f, Mission.PlayerTeam, false, out long ms);
            _boat.SetCustomSailSetting(true, SailInput.Full);
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, fare, true);
            _from = l;
            _toWater = toWater;
            _toLand = toLand;
            _since = Mission.CurrentTime;
            NavalFlags.Crossing = true;
            Aboard();
            Last = $"across from ({l.At.x:F0},{l.At.y:F0}) to ({toLand.x:F0},{toLand.y:F0}), {(toLand.AsVec2 - l.At).Length:F0} m, fare {fare} ({hull.StringId} in {ms} ms)";
            Log.Info("road ferry: " + Last);
            InformationManager.DisplayMessage(new InformationMessage($"The ferryman pushes off ({fare} denars).", Colors.Yellow));
            return true;
        }

        private void Aboard()
        {
            Agent me = Mission.MainAgent;
            Vec3 at = _boat.GetCaptainSpawnGlobalFrame().origin + new Vec3(0f, 0f, 0.3f);
            if (me == null || !me.IsActive() || me.MountAgent != null)
            {
                CharacterObject hero = Hero.MainHero.CharacterObject;
                Vec2 dir = _boat.GlobalFrame.rotation.f.AsVec2.Normalized();
                me?.FadeOut(true, true);
                var data = new AgentBuildData(hero).Team(Mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(hero, -1, null, default))
                    .InitialPosition(in at).InitialDirection(in dir).Controller(AgentControllerType.Player).NoHorses(true);
                me = Mission.SpawnAgent(data);
                me.WieldInitialWeapons();
            }
            else me.TeleportToPosition(at);
        }

        private void Sail()
        {
            Agent me = Mission.MainAgent;
            Vec2 at = _boat.GlobalFrame.origin.AsVec2;
            bool there = (at - _toWater).Length < 35f;
            bool late = Mission.CurrentTime - _since > MaxSeconds;
            if (!there && !late)
            {
                if (_boat.IsAIControlled) _boat.AIController.SetTargetPosition(in _toWater);
                if (me != null && me.IsActive() && (me.Position.AsVec2 - at).Length > 30f) Aboard();   // overboard: back on the boat
                return;
            }
            // Ashore on the far side.
            if (me != null && me.IsActive())
            {
                if (me.IsUsingGameObject) me.StopUsingGameObject(true);
                me.TeleportToPosition(_toLand + new Vec3(0f, 0f, 0.3f));
            }
            NavalFlags.Crossing = false;
            MobileParty.MainParty.Position = new CampaignVec2(LivingWorld.SceneToMap(_toLand.AsVec2), true);
            try { Mission.GetMissionBehavior<NavalShipsLogic>()?.RemoveShip(_boat); } catch (Exception e) { Log.Info("road ferry: boat not removed: " + e.Message); }
            _boat = null;
            Crossings++;
            Last += late ? "; landed after the time ran out" : "; landed";
            Log.Info("road ferry: " + Last);
            InformationManager.DisplayMessage(new InformationMessage("The ferry lands you on the far side.", Colors.Yellow));
        }

        public class Handler : IInteractionHandler
        {
            public string Id => "road_ferry";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}Cross by ferry ({FARE} denars)");
                if (!BattleSettings.NavalRoadFerry || !(target is Agent a) || Instance?.LandingOf(a) == null || Instance._boat != null) return false;
                verb.SetTextVariable("FARE", Fare());
                Mission m = Mission.Current;
                if (m == null || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle) return false;
                return Campaign.Current?.ConversationManager?.IsConversationInProgress != true;
            }

            public bool Interact(Agent player, IFocusable target)
            {
                if (!(target is Agent a) || Instance == null) return false;
                bool ok = Instance.Cross(a, out string why);
                if (!ok) InformationManager.DisplayMessage(new InformationMessage($"The ferryman shakes his head: {why}.", Colors.Yellow));
                return ok;
            }
        }
    }
}
