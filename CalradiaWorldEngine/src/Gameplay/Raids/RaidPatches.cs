using System;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Raids
{
    /// <summary>
    /// The land-raid battle mission kept off the open world (VC2): the encounter menu's Attack on a village
    /// (MenuHelper.EncounterAttackConsequence, v1.5.5) calls PlayerEncounter.StartVillageBattleMission, which opens
    /// CampaignMission.OpenBattleMission(the village_center scene, false, "land_raid") -- a separate mission pushed over
    /// the world. In the world the raid's MapEvent is already fought in place by OpenWorldBattles, so the opener does
    /// nothing there (the SiegePatches pattern; also on SandBox's CampaignMissionManager in case the small wrapper is
    /// inlined). Raids from the sea (CampaignMission.OpenNavalRaidMission) wait for VC1. Only with vc2_raids on.
    /// </summary>
    internal static class RaidPatches
    {
        public static int KeptOff { get; private set; }

        public static void Apply(Harmony h)
        {
            Patch(h, AccessTools.Method(typeof(PlayerEncounter), nameof(PlayerEncounter.StartVillageBattleMission)), nameof(StartVillageBattleMissionPrefix));
            InterfaceMapping map = typeof(SandBox.CampaignMissionManager).GetInterfaceMap(typeof(CampaignMission.ICampaignMissionManager));
            int k = Array.FindIndex(map.InterfaceMethods, m => m.Name == "OpenBattleMission" && m.GetParameters().Length == 3);
            Patch(h, k >= 0 ? map.TargetMethods[k] : null, nameof(OpenBattleMissionPrefix));
        }

        private static void Patch(Harmony h, MethodBase target, string prefix)
        {
            string name = target == null ? prefix : $"{target.DeclaringType?.Name}.{target.Name}";
            try
            {
                if (target == null) throw new MissingMethodException(prefix);
                h.Patch(target, prefix: new HarmonyMethod(typeof(RaidPatches).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)));
                GameplayHost.Patched.Add($"{name} (prefix)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
            }
        }

        private static bool InOpenWorld => RaidPresence.Enabled && OpenWorldCampaignContext.Current != null && Game.Current?.GameStateManager.ActiveState is MissionState;

        private static bool StartVillageBattleMissionPrefix()
        {
            if (!InOpenWorld) return true;
            KeptOff++;
            Log.Info($"raids: the land-raid mission kept off the world -- the raid on {MapEvent.PlayerMapEvent?.MapEventSettlement?.Name} is fought in place");
            return false;
        }

        private static bool OpenBattleMissionPrefix(string scene, bool usesTownDecalAtlas, string sceneLevels, ref IMission __result)
        {
            if (!InOpenWorld || sceneLevels == null || !sceneLevels.Contains("land_raid")) return true;
            KeptOff++;
            Log.Info($"raids: OpenBattleMission({scene}, {sceneLevels}) kept off the world -- fought in place");
            __result = Mission.Current;
            return false;
        }
    }
}
