using System;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.SceneInformationPopupTypes;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// The main hero's death in the world (death_fixes; parity phase 5). <see cref="FamilyPopups"/> asks for the heir; this keeps the world still from the death to the
    /// hand-over, because the world has hands of its own that native's map doesn't:
    /// <list type="bullet">
    /// <item><b>The freeze:</b> native's OnBeforeMainCharacterDied ends the visit (PlayerEncounter.Finish), and half a second later SettlementPresence, whose player
    /// still stands inside the town, started a new one for the dying hero (HideoutPresence likewise in a camp's ring). The hand-over then makes a new main party, the
    /// visit has no party in it, its menu is no longer "unseen": it shows over the world and holds campaign time, and its Leave throws
    /// (PlayerTownVisitCampaignBehavior.game_menu_settlement_leave_on_consequence reads the main party's CurrentSettlement). <see cref="Dying"/> stops the walk-ins;
    /// <see cref="FamilyPopups"/> tidies whatever encounter is left.</item>
    /// <item>A captive's state menu reopened under the list (OpenWorldCampaignContext); an autosave of the dying hero's world (SaveService.Blocker).</item>
    /// <item>Old age in the player's own fight: the day's tick reaches the hero on the field, where native's map never ticks days. Put off to a day out of it (the
    /// illness asks again each day).</item>
    /// <item>A throw on the way would run the day's tick again on every tick after it (MBCampaignEvent.CheckUpdate moves on only after its handlers): the illness's
    /// death is caught and logged.</item>
    /// <item>The execution's scene is for the map only (RelevantContextType.Map): under the world it stood at the head of the notification queue for good and every later
    /// scene waited behind it. It shows over the world.</item>
    /// </list>
    /// </summary>
    public class DeathHandover : CampaignBehaviorBase
    {
        /// <summary>The campaign has ended with no heir (OnGameOver): the "Clan Destroyed" pop-up is up, the party cleared.</summary>
        public static bool GameOver { get; private set; }
        public static int Deaths { get; private set; }
        public static string LastDeath { get; private set; } = "";
        public static int IllnessPutOff { get; private set; }
        public static int ScenesFreed { get; private set; }

        /// <summary>From the main hero's death to the hand-over, or the end of the game: nothing may start for them.</summary>
        public static bool Dying => BattleSettings.DeathFixes && (FamilyPopups.HeirPending || GameOver);

        public DeathHandover() { GameOver = false; }

        public override void RegisterEvents()
        {
            CampaignEvents.OnBeforeMainCharacterDiedEvent.AddNonSerializedListener(this, OnBeforeMainCharacterDied);
            CampaignEvents.OnGameOverEvent.AddNonSerializedListener(this, OnGameOver);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnBeforeMainCharacterDied(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail, bool showNotification)
        {
            Deaths++;
            LastDeath = detail.ToString();
            Log.Info($"death: {victim?.Name} -- {detail}{(killer != null ? " by " + killer.Name : "")}; in {TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.CurrentSettlement?.Name?.ToString() ?? "the open"}, " +
                     $"menu {Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
        }

        private void OnGameOver()
        {
            GameOver = true;
            Log.Info("death: no heir -- the game is over");
        }

        // ---------------------------------------------------------------- patches

        public static void Apply(Harmony h)
        {

            Patch(h, AccessTools.Method(typeof(AgingCampaignBehavior), "KillMainHeroWithIllness"), "AgingCampaignBehavior.KillMainHeroWithIllness",
                prefix: nameof(IllnessPrefix), finalizer: nameof(IllnessFinalizer));
            Type scenes = AccessTools.TypeByName("TaleWorlds.MountAndBlade.GauntletUI.SceneNotification.GauntletSceneNotification");
            Patch(h, scenes == null ? null : AccessTools.Method(scenes, "OnShowSceneNotification"), "GauntletSceneNotification.OnShowSceneNotification", prefix: nameof(ScenePrefix));
        }

        private static void Patch(Harmony h, System.Reflection.MethodBase target, string name, string prefix = null, string finalizer = null)
        {
            try
            {
                if (target == null) throw new MissingMethodException(name);
                h.Patch(target, prefix: prefix == null ? null : new HarmonyMethod(typeof(DeathHandover), prefix), finalizer: finalizer == null ? null : new HarmonyMethod(typeof(DeathHandover), finalizer));
                GameplayHost.Patched.Add($"{name} (death_fixes)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
                Log.Info($"death: patch of {name} failed: {e.Message}");
            }
        }

        private static bool IllnessPrefix()
        {
            if (!BattleSettings.DeathFixes || OpenWorldCampaignContext.Current == null || !OpenWorldCampaignContext.InPlayerFight) return true;
            IllnessPutOff++;
            Log.Info("death: the illness would take the hero in the middle of their fight -- put off to a day out of it");
            return false;
        }

        private static Exception IllnessFinalizer(Exception __exception)
        {
            if (__exception == null || !BattleSettings.DeathFixes) return __exception;
            Log.Info($"death: the illness's death threw {__exception.GetType().Name}: {__exception.Message}\n{__exception.StackTrace}");
            return null;
        }

        private static void ScenePrefix(SceneNotificationData campaignNotification)
        {
            try
            {
                if (!BattleSettings.DeathFixes || OpenWorldCampaignContext.Current == null || !(campaignNotification is HeroExecutionSceneNotificationData scene)) return;
                if (scene.RelevantContext != SceneNotificationData.RelevantContextType.Map) return;
                AccessTools.Field(typeof(HeroExecutionSceneNotificationData), "<RelevantContext>k__BackingField").SetValue(scene, SceneNotificationData.RelevantContextType.Any);
                ScenesFreed++;
                Log.Info("death: the execution's scene (map only) shows over the world");
            }
            catch (Exception e)
            {
                Log.Info($"death: the execution's scene: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
