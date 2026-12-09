using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Phase 4 builds (GAMEPLAY_PLAN.md "Phase 4 audit": the rows marked "needs build", and the physical-first ways into
    /// the rows marked "small fix"). Compiled and API-checked against v1.5.5 (2026-10-16), not yet smoke-tested: off unless battle_settings.txt has phase4_build=1
    /// AND phase4_fixes=1 (the fixes in <see cref="KingdomLayer"/> make the native screens and actions work from the
    /// world; these pieces rely on them).
    /// <list type="bullet">
    /// <item><see cref="NoticeView"/>: the map's notification panel over the world (the native MapNotificationVM and its
    /// movie): votes, offers, marriage offers, army calls, peace offers. A key gives it the cursor.</item>
    /// <item><see cref="Couriers"/>: offers brought physically, by a messenger who walks up to the player; "Hear the
    /// messenger" runs the notice as a click would.</item>
    /// <item><see cref="KingdomCourt"/>: conversation lines: the realm's council (decisions, policies) with the ruler;
    /// calling a lord into the player's army; companions leading parties and governing fiefs; a governor's town
    /// management; a clan party brought back.</item>
    /// <item><see cref="TownManagement"/>: the native town management overlay over the world (the hidden visit menu's
    /// MenuViewContext shown for it).</item>
    /// <item><see cref="ArmyManagementView"/>: the native army management screen over the world (a key; the map bar's
    /// "gather army" has no world counterpart).</item>
    /// <item><see cref="ArmyColumn"/>: parties in the player's army (or the army the player follows) walk as blocks behind
    /// its leader instead of at their raw map offsets; low cohesion straggles. <see cref="ArmyStatus"/> reports cohesion.</item>
    /// </list>
    /// Hooks are one line each: GameplayHost (patches, views, logic, dialog), PartyPresence (the column's anchors),
    /// OpenWorldMenuView (town management), KingdomLayer (pop-ups give way to the panel), AutoTestPlay (play:* features).
    /// </summary>
    internal static class KingdomBuild
    {
        /// <summary>Switched on (both switches); read at module load.</summary>
        public static bool Enabled { get; private set; }

        /// <summary>The build applies now: switched on and the living world runs.</summary>
        public static bool On => Enabled && KingdomLayer.On;

        public static void Apply(Harmony h)
        {
            Enabled = BattleSettings.Phase4Build && BattleSettings.Phase4Fixes;
            if (!Enabled)
            {
                Log.Info($"kingdom: Phase 4 build off (battle_settings.txt phase4_build=1 with phase4_fixes=1 turns it on; now {BattleSettings.Phase4Build}/{BattleSettings.Phase4Fixes})");
                return;
            }
            Interaction.InteractionHub.Register(new CourierHandler());
            ArmyManagementView.Apply(h);
            Log.Info("kingdom: Phase 4 build on (notice panel, couriers, court lines, town and army management, army columns)");
        }

        /// <summary>GameplayHost.CampaignWorldBehaviors: the build's mission logic (couriers, the army column's status).</summary>
        public static IEnumerable<MissionBehavior> Behaviors()
        {
            if (!Enabled) yield break;
            yield return new KingdomWorld();
        }

        /// <summary>GameplayHost.CampaignWorldViews: the notice panel and army management (null when off).</summary>
        public static IEnumerable<MissionView> Views()
        {
            if (!Enabled) yield break;
            yield return new NoticeView();
            yield return new ArmyManagementView();
            if (BattleSettings.ArmyOverlay) yield return new ArmyOverlayView();   // the map's army overlay (army_overlay)
        }

        /// <summary>A key from battle_settings.txt (an InputKey name), or the fallback.</summary>
        internal static InputKey Key(string name, InputKey fallback) =>
            Enum.TryParse(name, true, out InputKey k) && k != InputKey.Invalid ? k : fallback;

        /// <summary>The world is quiet: no conversation, menu (but the unseen visit), battle, captivity or pop-up.</summary>
        internal static bool Quiet()
        {
            Mission m = Mission.Current;
            if (!On || m == null || m.MainAgent == null || !m.MainAgent.IsActive()) return false;
            if (m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Barter) return false;
            if (Campaign.Current.ConversationManager?.IsConversationInProgress == true || OpenWorldCampaignContext.InPlayerFight) return false;
            var menu = Campaign.Current.CurrentMenuContext;
            if (menu != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu)) return false;
            return !Hero.MainHero.IsPrisoner && !TaleWorlds.Library.InformationManager.IsAnyInquiryActive();
        }
    }

    /// <summary>The build's per-frame work in the world: dialog lines added once per campaign, couriers, army status,
    /// town management.</summary>
    public class KingdomWorld : MissionLogic
    {
        public static KingdomWorld Instance => Mission.Current?.GetMissionBehavior<KingdomWorld>();

        public Couriers Couriers { get; } = new Couriers();
        public ArmyStatus ArmyStatus { get; } = new ArmyStatus();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!KingdomBuild.On) return;
            try
            {
                KingdomCourt.AddDialog();
                KingdomCourt.Tick(dt);
                TownManagement.Tick(dt);
                Couriers.Tick(Mission, dt);
                ArmyStatus.Tick(dt);
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: world tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        protected override void OnEndMission()
        {
            Couriers.Clear();
            base.OnEndMission();
        }
    }
}
