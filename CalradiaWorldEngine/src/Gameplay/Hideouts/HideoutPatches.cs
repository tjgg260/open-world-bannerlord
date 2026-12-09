using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// Native hideout code, held in the open world (HIDEOUTS_GAMEPLAY 7.2). Each patch lets the call through unless the
    /// open world is up:
    /// <list type="bullet">
    /// <item>P1 CampaignMission.OpenHideoutBattleMission / OpenHideoutAmbushMission (and SandBox's implementations): while
    /// a raid starts, no new mission -- the battle is fought in place (HideoutRaid, OpenWorldBattles).</item>
    /// <item>P2 HideoutCampaignBehavior.ArrangeHideoutTroopCountsForMission and P3 AdjustTroopCountForHideoutAssault: no
    /// bandits deleted from the camp nor padded into it (the user: no artificial scaling; the whole camp fights).</item>
    /// <item>P8 HideoutCampaignBehavior.HourlyTickSettlement: the hourly roll, which ignores line of sight, only rumours
    /// the camp (battle_settings hideout_spotting: rumour | native | off); seeing it spots it (HideoutPresence).</item>
    /// <item>P9 BanditSpawnCampaignBehavior.SelectANonInfestedHideoutOfSameCultureByWeight: never a camp within 1.5 km
    /// of the player or a scout (a camp would appear from nothing in front of them); that fill waits for the next.</item>
    /// </list>
    /// </summary>
    internal static class HideoutPatches
    {
        public static readonly List<string> Applied = new List<string>(), Failed = new List<string>();
        public const float NoFillKm = 1.5f;
        public static int PickerFiltered { get; private set; }
        public static int Rumours { get; private set; }

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static void Apply(Harmony h)
        {
            Patch(h, AccessTools.Method(typeof(CampaignMission), "OpenHideoutBattleMission"), nameof(OpenerPrefix), null);
            Patch(h, AccessTools.Method(typeof(CampaignMission), "OpenHideoutAmbushMission"), nameof(OpenerPrefix), null);
            try
            {
                InterfaceMapping map = typeof(SandBox.CampaignMissionManager).GetInterfaceMap(typeof(CampaignMission.ICampaignMissionManager));
                foreach (string name in new[] { "OpenHideoutBattleMission", "OpenHideoutAmbushMission" })
                {
                    int k = Array.FindIndex(map.InterfaceMethods, m => m.Name == name);
                    if (k >= 0) Patch(h, map.TargetMethods[k], nameof(OpenerPrefix), null);
                }
            }
            catch (Exception e)
            {
                Failed.Add($"CampaignMissionManager hideout openers: {e.Message}");
            }
            Patch(h, typeof(HideoutCampaignBehavior).GetMethod("ArrangeHideoutTroopCountsForMission", Any), nameof(NoTrimPrefix), null);
            Patch(h, typeof(HideoutCampaignBehavior).GetMethod("AdjustTroopCountForHideoutAssault", Any), nameof(NoPadPrefix), null);
            Patch(h, typeof(HideoutCampaignBehavior).GetMethod("HourlyTickSettlement", Any), nameof(SpottingRollPrefix), null);
            Patch(h, typeof(BanditSpawnCampaignBehavior).GetMethod("SelectANonInfestedHideoutOfSameCultureByWeight", Any), null, nameof(PickerPostfix));
            Log.Info($"hideouts: patches -- {Applied.Count} applied{(Failed.Count > 0 ? ", FAILED: " + string.Join("; ", Failed) : "")}");
        }

        private static void Patch(Harmony h, MethodBase target, string prefix, string postfix)
        {
            string name = $"{target?.DeclaringType?.Name}.{target?.Name ?? prefix ?? postfix}";
            try
            {
                if (target == null) throw new MissingMethodException(prefix ?? postfix);
                h.Patch(target,
                    prefix: prefix != null ? new HarmonyMethod(typeof(HideoutPatches).GetMethod(prefix, Any)) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(HideoutPatches).GetMethod(postfix, Any)) : null);
                Applied.Add(name);
                GameplayHost.Patched.Add($"{name} ({(prefix != null ? "prefix" : "postfix")}, hideouts)");
            }
            catch (Exception e)
            {
                Failed.Add($"{name}: {e.Message}");
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
            }
        }

        private static bool InOpenWorld => OpenWorldCampaignContext.Current != null && Game.Current?.GameStateManager.ActiveState is MissionState;

        /// <summary>One call reaches both openers when the wrapper is not inlined: the inner one lets it through.</summary>
        [ThreadStatic] private static bool _inside;

        /// <summary>P1: native's raid asks for its mission -- the open world is it.</summary>
        private static bool OpenerPrefix(ref IMission __result)
        {
            if (_inside || !InOpenWorld || !HideoutRaid.Starting) return true;
            HideoutRaid.OpenerCaught = true;
            __result = Mission.Current;
            Log.Info("hideouts: native's hideout mission held in place (the raid is fought in the world)");
            return false;
        }

        /// <summary>P2: the camp's men are all there (native would delete those over its cap, or pad a small camp).</summary>
        private static bool NoTrimPrefix()
        {
            if (!InOpenWorld || !HideoutRaid.Starting) return true;
            HideoutRaid.TrimsSkipped = true;
            return false;
        }

        /// <summary>P3: no bandits from nowhere (native pads an assault to 25).</summary>
        private static bool NoPadPrefix() => !(InOpenWorld && HideoutRaid.Starting);

        /// <summary>P8: the hourly roll (as native: within the hideout spotting distance, chance 1 - d^2/R^2) rumours the
        /// camp instead of spotting it.</summary>
        private static bool SpottingRollPrefix(Settlement settlement)
        {
            string mode = BattleSettings.HideoutSpotting;
            if (!InOpenWorld || mode == "native" || !HideoutPresence.Enabled || HideoutPresence.Instance == null) return true;
            if (mode == "off" || settlement == null || !settlement.IsHideout || settlement.Hideout == null || !settlement.Hideout.IsInfested || settlement.IsVisible) return false;
            try
            {
                float r = Campaign.Current.Models.MapVisibilityModel.GetHideoutSpottingDistance();
                float d2 = MobileParty.MainParty.Position.DistanceSquared(settlement.Position);
                float chance = 1f - d2 / (r * r);
                // R-92 line of sight: the roll counts only if the player or a scout can see the camp's smoke (by day) or fires.
                Sight.SightLogic sight = BattleSettings.LineOfSight && Sight.SightLogic.Ready ? Sight.SightLogic.Instance : null;
                if (chance > 0f && sight != null)
                {
                    HideoutSpot sp = Mission.Current != null ? HideoutSpots.Of(Mission.Current.SceneName, settlement) : null;
                    Vec2 camp = sp != null ? sp.Centre : LivingWorld.MapToScene(settlement.Position.ToVec2());
                    if (!sight.HideoutInSight(settlement, camp)) return false;
                }
                if (chance > 0f && settlement.Parties.Count > 0 && MBRandom.RandomFloat < chance) RumourInstead(settlement, MobileParty.MainParty);
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: the spotting roll failed: {e.Message}");
            }
            return false;
        }

        /// <summary>A rumour of the camp: an "about here" ring on the world map, and a quiet line. True if recorded.</summary>
        public static bool RumourInstead(Settlement s, MobileParty heardBy)
        {
            HideoutRumours rumours = HideoutRumours.Instance;
            HideoutSpot spot = Mission.Current != null ? HideoutSpots.Of(Mission.Current.SceneName, s) : null;
            if (rumours == null || spot == null) return false;
            bool fresh = !rumours.Rumoured(spot.Id, out _);
            rumours.AddRumour(spot.Id, spot.Centre);
            if (fresh)
            {
                Rumours++;
                InformationManager.DisplayMessage(new InformationMessage("Herders speak of bandits camped somewhere near here.", Colors.Gray));
                Log.Info($"hideouts: a rumour of {spot.Id} (native's hourly roll; {(spot.Centre - (Mission.Current.MainAgent?.Position.AsVec2 ?? spot.Centre)).Length:F0} m away)");
            }
            return true;
        }

        /// <summary>P9: a camp picked to be filled within 1.5 km of the player or a scout is not filled now.</summary>
        private static void PickerPostfix(ref Hideout __result)
        {
            if (__result == null || !InOpenWorld || !NearPlayer(__result.Settlement)) return;
            PickerFiltered++;
            Log.Info($"hideouts: {__result.Settlement.StringId} not filled now -- within {NoFillKm:F1} km of the player or a scout");
            __result = null;
        }

        /// <summary>Whether a camp is within 1.5 km of the player or one of their scouts (its placed centre).</summary>
        public static bool NearPlayer(Settlement s)
        {
            if (s == null || Mission.Current == null) return false;
            HideoutSpot spot = HideoutSpots.Of(Mission.Current.SceneName, s);
            Vec2 c = spot?.Centre ?? LivingWorld.MapToScene(s.Position.ToVec2());
            Agent me = Mission.Current.MainAgent;
            float limit = NoFillKm * 1000f;
            if (me != null && (me.Position.AsVec2 - c).Length < limit) return true;
            return Party.Scouts.NearestScout(c) < limit;
        }
    }
}
