using System;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using SandBox.CampaignBehaviors;
using SandBox.Missions.MissionLogics.Arena;
using SandBox.ViewModelCollection.Tournament;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Arena
{
    /// <summary>
    /// Native tournament and arena calls that open missions of their own, sent to the town's arena in the running world:
    /// <list type="bullet">
    /// <item><c>FightTournamentGame.OpenMission</c> (the tournament menu's Join / Watch) -> <see cref="PocketTournament"/>;</item>
    /// <item><c>CampaignMission.OpenArenaStartMission</c> and SandBox's implementation (the town menu's "Practice fight")
    /// -> <see cref="ArenaPractice"/>, into the arena;</item>
    /// <item><c>ArenaPracticeFightMissionController.StartPlayerPractice</c> (not virtual; the arena master's line) on our
    /// controller -> <see cref="ArenaPractice.Begin"/>;</item>
    /// <item>the arena master's "Sign me up for the tournament" (ends the mission and sets the join menu as the next
    /// one) -> the join menu shown over the world when the talk ends;</item>
    /// <item><c>TournamentVM.EndTournamentMission</c> (Leave / Done: Mission.EndMission) -> the tournament closes in place.</item>
    /// </list>
    /// Every prefix lets the call through when the open world is not up, or the arena can't hold it.
    /// </summary>
    internal static class ArenaPatches
    {
        public static void Apply(Harmony h)
        {
            Patch(h, AccessTools.Method(typeof(FightTournamentGame), "OpenMission"), nameof(OpenTournamentPrefix));
            Patch(h, AccessTools.Method(typeof(CampaignMission), "OpenArenaStartMission"), nameof(OpenArenaPrefix));
            InterfaceMapping map = typeof(SandBox.CampaignMissionManager).GetInterfaceMap(typeof(CampaignMission.ICampaignMissionManager));
            int k = Array.FindIndex(map.InterfaceMethods, m => m.Name == "OpenArenaStartMission");
            if (k >= 0) Patch(h, map.TargetMethods[k], nameof(OpenArenaPrefix));
            Patch(h, AccessTools.Method(typeof(ArenaPracticeFightMissionController), "StartPlayerPractice"), nameof(StartPracticePrefix));
            Patch(h, AccessTools.Method(typeof(ArenaMasterCampaignBehavior), "conversation_arena_join_tournament_on_consequence"), nameof(JoinTournamentTalkPrefix));
            Patch(h, AccessTools.Method(typeof(TournamentVM), "EndTournamentMission"), nameof(EndTournamentPrefix));
        }

        private static void Patch(Harmony h, MethodBase target, string prefix)
        {
            try
            {
                if (target == null) throw new MissingMethodException(prefix);
                h.Patch(target, prefix: new HarmonyMethod(typeof(ArenaPatches).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)));
                Log.Info($"arena: patched {target.DeclaringType?.Name}.{target.Name}");
            }
            catch (Exception e)
            {
                Log.Info($"arena: FAILED to patch {target?.DeclaringType?.Name}.{target?.Name ?? prefix}: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool InOpenWorld => OpenWorldCampaignContext.Current != null && Game.Current?.GameStateManager.ActiveState is MissionState;

        [ThreadStatic] private static bool _inside;

        private static bool OpenTournamentPrefix(FightTournamentGame __instance, Settlement settlement, bool isPlayerParticipating)
        {
            if (!InOpenWorld) return true;
            PocketTournament p = PocketTournament.Instance;
            try
            {
                if (p != null && p.TryBegin(__instance, settlement, isPlayerParticipating)) return false;
            }
            catch (Exception e) { Log.Info($"arena: the tournament failed to start in place: {e}"); }
            // Not here: no native tournament mission over the world either (it would end the world with it).
            InformationManager.DisplayMessage(new InformationMessage("The arena can't hold the tournament right now."));
            return false;
        }

        private static bool OpenArenaPrefix(string scene, Location location, CharacterObject talkToChar, ref IMission __result)
        {
            if (_inside || !InOpenWorld) return true;
            ArenaPractice practice = ArenaPractice.Instance;
            if (practice == null) return true;
            _inside = true;
            try
            {
                if (!practice.BeginFromMenu(Settlement.CurrentSettlement)) return true;
                // ArenaMasterCampaignBehavior starts the practice on the next mission start (AfterMissionStarted); there is
                // none here, so the flag goes and ArenaPractice starts it once the player is in the arena.
                AccessTools.Field(typeof(ArenaMasterCampaignBehavior), "_enteredPracticeFightFromMenu")?.SetValue(Campaign.Current.GetCampaignBehavior<ArenaMasterCampaignBehavior>(), false);
                if (Campaign.Current.CurrentMenuContext != null) GameMenu.SwitchToMenu("town");   // the hidden visit menu: the world shows
                __result = Mission.Current;
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"arena: the practice failed to start in place: {e.GetType().Name}: {e.Message}");
                return true;
            }
            finally
            {
                _inside = false;
            }
        }

        private static bool StartPracticePrefix(ArenaPracticeFightMissionController __instance)
        {
            if (!(__instance is ArenaPractice practice)) return true;
            try { practice.Begin(); }
            catch (Exception e) { Log.Info($"arena: the practice failed to start: {e}"); }
            return false;
        }

        private static bool JoinTournamentTalkPrefix()
        {
            if (!InOpenWorld) return true;
            // Native: Mission.EndMission() and the join menu next. Here: the join menu over the world when the talk ends.
            Campaign.Current.ConversationManager.ConversationEndOneShot += () =>
            {
                try
                {
                    if (Campaign.Current.CurrentMenuContext != null) GameMenu.SwitchToMenu("menu_town_tournament_join");
                    else GameMenu.ActivateGameMenu("menu_town_tournament_join");
                    Log.Info("arena: the tournament's join menu over the world");
                }
                catch (Exception e) { Log.Info($"arena: showing the join menu failed: {e.GetType().Name}: {e.Message}"); }
            };
            return false;
        }

        private static bool EndTournamentPrefix(TournamentVM __instance)
        {
            if (!InOpenWorld || !PocketTournament.Running) return true;
            try { __instance.Tournament?.EndTournamentViaLeave(); }
            catch (Exception e) { Log.Info($"arena: finishing the tournament without the player failed: {e.GetType().Name}: {e.Message}"); }
            PocketTournament.Instance.RequestClose("the player left (Leave / Done)");
            return false;
        }
    }
}
