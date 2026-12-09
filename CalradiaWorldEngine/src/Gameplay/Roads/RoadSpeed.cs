using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Buildings;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Roads
{
    /// <summary>
    /// Roads and travel speed (ROADS_DESIGN.md 7.1, R6a; battle_settings.txt <c>roads_speed</c>):
    /// <list type="bullet">
    /// <item>Campaign parties: a postfix on DefaultPartySpeedCalculatingModel.CalculateFinalSpeed (War Sails' model calls
    /// it as its base) -- on a road T1 +20 %, T2 +12 %, T3 +6 % ("Road" in the tooltip), and the forest's -20 % cancelled.
    /// A village track's bonus grows with the Roads and Paths level of the fortification keeping it (+2 % a level, 7.6:
    /// read live, so a level change counts at once).</item>
    /// <item>The player (the main party follows the player's agent, so the campaign bonus can't apply): off road the
    /// player's mount is held to 85 % in forest or on slopes over 15 degrees; on roads it runs free.</item>
    /// </list>
    /// </summary>
    public static class RoadSpeed
    {
        public static bool On => BattleSettings.RoadsSpeed;

        private static readonly TextObject RoadText = new TextObject("{=cwe_road}Road");
        private static readonly TextObject RoadForestText = new TextObject("{=cwe_road_forest}Road through the forest");

        // ---- tests
        // (The speed model runs in the campaign's parallel party ticks: Interlocked; the last-bonus text is a plain write.)
        private static int _bonuses;
        public static int Bonuses => _bonuses;

        public static void Apply(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(DefaultPartySpeedCalculatingModel), nameof(DefaultPartySpeedCalculatingModel.CalculateFinalSpeed)),
                    postfix: new HarmonyMethod(typeof(RoadSpeed), nameof(SpeedPostfix)));
                GameplayHost.Patched.Add("DefaultPartySpeedCalculatingModel.CalculateFinalSpeed (postfix, roads)");
                Log.Info("roads: patched DefaultPartySpeedCalculatingModel.CalculateFinalSpeed (road speed; on with roads_speed=1)");
            }
            catch (Exception e) { GameplayHost.PatchFailures.Add("DefaultPartySpeedCalculatingModel.CalculateFinalSpeed (roads)"); Log.Info($"roads: FAILED to patch the party speed model: {e.GetType().Name}: {e.Message}"); }
        }

        private static void SpeedPostfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            if (!On || mobileParty == null || mobileParty.IsCurrentlyAtSea) return;
            try
            {
                RoadNetwork net = RoadNetwork.Published;   // (a worker never loads it: RoadRouting.MainTick does)
                if (net == null) return;
                Vec2 world = LivingWorld.MapToScene(mobileParty.Position.ToVec2());
                int tier = net.TierAt(world);
                if (tier == 0) return;
                float bonus = Bonus(net, world, tier);
                // (No TextObject here: this runs on the campaign's worker threads. ForestKin: not the plain -20 % that is cancelled.)
                bool forest = Campaign.Current.MapSceneWrapper.GetFaceTerrainType(mobileParty.CurrentNavigationFace) == TerrainType.Forest;
                if (forest && (mobileParty.EffectiveScout?.GetPerkValue(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultPerks.Scouting.ForestKin) ?? false))
                {
                    // Native eases the forest's -20 % only for a ForestKin party that is 75 % on foot (DefaultPartySpeedCalculatingModel).
                    float foot = 0f;
                    for (int i = 0; i < mobileParty.MemberRoster.Count; i++) if (!mobileParty.MemberRoster.GetCharacterAtIndex(i).IsMounted) foot += mobileParty.MemberRoster.GetElementNumber(i);
                    if (foot / Math.Max(1, mobileParty.MemberRoster.TotalManCount) >= 0.75f) forest = false;
                }
                __result.AddFactor(bonus + (forest ? 0.2f : 0f), forest ? RoadForestText : RoadText);
                System.Threading.Interlocked.Increment(ref _bonuses);
            }
            catch (Exception) { }
        }

        /// <summary>The factor a road adds at a point: by tier, a village track's raised by its keeper's Roads and Paths.</summary>
        public static float Bonus(RoadNetwork net, Vec2 world, int tier)
        {
            float bonus = RoadNetwork.SpeedFactor(tier) - 1f;
            if (tier == 3 && net.NearestRoad(world, 40f, out RoadNetwork.Segment s, out _, out _) && s.Keeper != null)
            {
                int level = RoadsAndPathsLevel(s.Keeper);
                if (level > 1) bonus += 0.02f * (level - 1);
            }
            return bonus;
        }

        /// <summary>The live level of a town's or castle's Roads and Paths (0 when it has none).</summary>
        public static int RoadsAndPathsLevel(string settlementId)
        {
            Settlement s = Settlement.Find(settlementId);
            Town town = s?.Town;
            if (town?.Buildings == null) return 0;
            for (int i = 0; i < town.Buildings.Count; i++)   // (no enumerator: this runs on the campaign's worker threads)
            {
                Building b = town.Buildings[i];
                if (b.BuildingType == DefaultBuildingTypes.SettlementRoadsAndPaths || b.BuildingType == DefaultBuildingTypes.CastleRoadsAndPaths) return b.CurrentLevel;
            }
            return 0;
        }
    }

    /// <summary>
    /// The player's mount off road (7.1): 85 % of its speed in forest or on slopes over 15 degrees, full speed on roads and
    /// open ground. Checked every half second; only the player's own mount is touched.
    /// </summary>
    public class RoadMountCap : MissionLogic
    {
        private float _timer;
        private Agent _capped;

        public static int Caps { get; private set; }
        public static string LastState { get; private set; }

        public override void OnMissionTick(float dt)
        {
            if (!RoadSpeed.On || (_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try
            {
                Agent me = Mission.MainAgent;
                Agent mount = me != null && me.IsActive() ? me.MountAgent : null;
                if (_capped != null && _capped != mount) { Release(_capped); _capped = null; }
                if (mount == null) return;
                RoadNetwork net = RoadNetwork.Current;
                if (net == null) return;
                Vec2 at = me.Position.AsVec2;
                int tier = net.TierAt(at);
                bool rough = false;
                string why = "on a road";
                if (tier == 0)
                {
                    Vec3 n = Mission.Scene.GetNormalAt(at);
                    bool steep = n.z < (float)Math.Cos(15.0 * Math.PI / 180.0);
                    bool forest = false;
                    if (TaleWorlds.CampaignSystem.Campaign.Current != null)
                    {
                        var map = new CampaignVec2(LivingWorld.SceneToMap(at), true);
                        forest = map.IsValid() && TaleWorlds.CampaignSystem.Campaign.Current.MapSceneWrapper.GetFaceTerrainType(map.Face) == TerrainType.Forest;
                    }
                    rough = steep || forest;
                    why = steep && forest ? "forest, steep" : steep ? "steep" : forest ? "forest" : "open ground";
                }
                LastState = $"T{tier} {why}";
                if (rough && _capped != mount)
                {
                    World.MountLimit.Set(mount, "road", 0.85f, true);   // (with a blown horse's canter: World/MountLimit)
                    _capped = mount;
                    Caps++;
                }
                else if (!rough && _capped == mount)
                {
                    Release(mount);
                    _capped = null;
                }
            }
            catch (Exception e)
            {
                Log.Info($"roads: the mount cap failed: {e.GetType().Name}: {e.Message}");
                _timer = 5f;
            }
        }

        private static void Release(Agent mount)
        {
            World.MountLimit.Clear(mount, "road");
        }
    }
}
