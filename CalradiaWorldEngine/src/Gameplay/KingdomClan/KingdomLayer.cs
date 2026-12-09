using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Patches;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Phase 4 (kingdom and clan, GAMEPLAY_PLAN.md): the small fixes that let the native kingdom and clan features run in
    /// the open world. DRAFT, not yet tested in game: everything here is off unless battle_settings.txt has
    /// "phase4_fixes=1" (read once, at module load). Every patch is also a no-op unless the living world runs.
    ///  1. "This action is disabled while in a mission": CampaignUIHelper.GetMapScreenActionIsEnabledWithReason and
    ///     DefaultArmyManagementCalculationModel.CanPlayerCreateArmy refuse whenever CampaignMission.Current is set --
    ///     always, in the open world. That greys out votes, policies, war and peace, annexing, fief gifts, governors,
    ///     clan and kingdom renames, leaving the kingdom, creating / managing / disbanding armies, clan parties and roles,
    ///     disbanding caravans. CampaignMission.Current is hidden for the duration of the two checks (not during a
    ///     conversation or the player's battle); their other checks (prisoner, encounter, siege, raid...) still apply.
    ///  2. MapNavigationHelper.SwitchToANewScreen pops the top state unless the map is on top: called from the world (a
    ///     notice's "inspect", NavigationHandler.Open*) it would pop the open world's MissionState. It only pushes there.
    ///  3. Mercenary and vassal offers are map notices (the map's notification panel isn't in the world): shown at once,
    ///     the mercenary one as the native accept / decline pop-up, the vassal one as a note to seek out the king.
    ///  4. A vote the player takes part in (a map notice too) is offered as "Examine / Later"; Examine opens the kingdom
    ///     screen on it, which runs the native vote.
    ///  5. What MapScreen does each hour and frame for decisions (Tick, OnHourlyTick, OnFrameTick): the "Critical Kingdom
    ///     Decision" pop-up for enforced decisions, and the kingdom screen forced open when the ruler must resolve one
    ///     (otherwise it is never resolved, and abdication stays blocked). Also MapState.OnHourlyTick's menu half.
    ///  6. Companion grievances: CompanionGrievanceBehavior.OnHourlyTick returns unless the map is the active state.
    /// Army membership (the player in someone's army) is <see cref="ArmyMembership"/>.
    /// </summary>
    internal static class KingdomLayer
    {
        public static bool Enabled { get; private set; }

        /// <summary>The fixes apply now: switched on, and the living world runs.</summary>
        public static bool On => Enabled && OpenWorldCampaignContext.Current != null;

        public static void Apply(Harmony h)
        {
            Enabled = BattleSettings.Phase4Fixes;
            if (!Enabled || h == null)
            {
                Log.Info("kingdom: Phase 4 fixes off (battle_settings.txt phase4_fixes=1 turns them on)");
                return;
            }
            Type uiHelper = AccessTools.TypeByName("TaleWorlds.CampaignSystem.ViewModelCollection.CampaignUIHelper");
            Patch(h, uiHelper == null ? null : AccessTools.Method(uiHelper, "GetMapScreenActionIsEnabledWithReason"), "CampaignUIHelper.GetMapScreenActionIsEnabledWithReason",
                prefix: nameof(HideCampaignMissionPrefix), finalizer: nameof(RestoreCampaignMissionFinalizer));
            Patch(h, AccessTools.Method(typeof(TaleWorlds.CampaignSystem.GameComponents.DefaultArmyManagementCalculationModel), "CanPlayerCreateArmy"),
                "DefaultArmyManagementCalculationModel.CanPlayerCreateArmy", prefix: nameof(HideCampaignMissionPrefix), finalizer: nameof(RestoreCampaignMissionFinalizer));
            Patch(h, AccessTools.Method(typeof(SandBox.View.Map.Navigation.MapNavigationHelper), "SwitchToANewScreen"), "MapNavigationHelper.SwitchToANewScreen",
                prefix: nameof(SwitchToANewScreenPrefix));
            Patch(h, AccessTools.Method(typeof(VassalAndMercenaryOfferCampaignBehavior), "CreateMercenaryOffer"), "VassalAndMercenaryOfferCampaignBehavior.CreateMercenaryOffer",
                postfix: nameof(MercenaryOfferPostfix));
            Patch(h, AccessTools.Method(typeof(VassalAndMercenaryOfferCampaignBehavior), "CreateVassalOffer"), "VassalAndMercenaryOfferCampaignBehavior.CreateVassalOffer",
                postfix: nameof(VassalOfferPostfix));
            Patch(h, AccessTools.Method(typeof(DefaultLogsCampaignBehavior), "OnKingdomDecisionAdded"), "DefaultLogsCampaignBehavior.OnKingdomDecisionAdded",
                postfix: nameof(DecisionAddedPostfix));
            Patch(h, AccessTools.Method(typeof(CompanionGrievanceBehavior), "OnHourlyTick"), "CompanionGrievanceBehavior.OnHourlyTick",
                prefix: nameof(GrievancePrefix), transpiler: nameof(MapStateBelowTranspiler));
            if (BattleSettings.FamilyPopups)
            {
                Patch(h, AccessTools.Method(typeof(SandBox.View.Map.MapScreen), "OnMarriageOfferedToPlayer"), "MapScreen.OnMarriageOfferedToPlayer", prefix: nameof(MarriageOfferedPrefix));
                Patch(h, AccessTools.Method(typeof(SandBox.View.Map.MapScreen), "OnHeirSelectionRequested"), "MapScreen.OnHeirSelectionRequested", prefix: nameof(HeirRequestedPrefix));
                Patch(h, AccessTools.Method(typeof(MarriageOfferCampaignBehavior), "CreateMarriageOffer"), "MarriageOfferCampaignBehavior.CreateMarriageOffer", postfix: nameof(MarriageOfferCreatedPostfix));
            }
        }

        private static void Patch(Harmony h, MethodBase target, string name, string prefix = null, string postfix = null, string transpiler = null, string finalizer = null)
        {
            string kinds = string.Join("+", new[] { prefix, postfix, transpiler, finalizer }.Where(k => k != null));
            try
            {
                if (target == null) throw new MissingMethodException(name);
                HarmonyMethod M(string n) => n == null ? null : new HarmonyMethod(typeof(KingdomLayer), n);
                h.Patch(target, prefix: M(prefix), postfix: M(postfix), transpiler: M(transpiler), finalizer: M(finalizer));
                GameplayHost.Patched.Add($"{name} ({kinds})");
                Log.Info($"harmony: patched {name} ({kinds})");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
                Log.Info($"harmony: FAILED to patch {name} ({kinds}): {e.GetType().Name}: {e.Message}");
            }
        }

        // ---- 1. "Disabled while in a mission" ----

        /// <summary>True when a map-screen action may run from the world now: not mid-conversation or in the player's
        /// battle (the native checks then still refuse for their own reasons).</summary>
        private static bool WorldAllowsMapActions()
        {
            Mission m = Mission.Current;
            return On && m != null && m == OpenWorldCampaignContext.Current.Mission && m.Mode != MissionMode.Conversation &&
                   m.Mode != MissionMode.Battle && !OpenWorldCampaignContext.InPlayerFight &&
                   Campaign.Current?.ConversationManager?.IsConversationInProgress != true;
        }

        private static void HideCampaignMissionPrefix(out ICampaignMission __state)
        {
            __state = null;
            if (!WorldAllowsMapActions()) return;
            __state = CampaignMission.Current;
            CampaignMission.Current = null;
        }

        private static Exception RestoreCampaignMissionFinalizer(Exception __exception, ICampaignMission __state)
        {
            if (__state != null) CampaignMission.Current = __state;
            return __exception;
        }

        // ---- 2. Screens pushed from the world ----

        private static bool SwitchToANewScreenPrefix(Action openNewScreenAction)
        {
            if (!On || !(ScreenManager.TopScreen is MissionScreen)) return true;
            openNewScreenAction?.Invoke();   // over the world; nothing popped
            return false;
        }

        // ---- 3/4. Offers and votes (map notices) ----

        private static readonly MethodInfo MercenaryPopUp = AccessTools.Method(typeof(VassalAndMercenaryOfferCampaignBehavior), "CreateMercenaryOfferDecisionPopUp");
        private static readonly Queue<Action> Pending = new Queue<Action>();

        /// <summary>Something to show at the next natural pause (FamilyPopups).</summary>
        internal static void Enqueue(Action show) => Pending.Enqueue(show);

        // ---- 3b. Family pop-ups (MapScreen's own are invisible under the world and lock the clock) ----

        private static bool MarriageOfferedPrefix()
        {
            if (!FamilyPopups.Enabled) return true;
            FamilyPopups.Offered();
            return false;
        }

        private static bool HeirRequestedPrefix(Dictionary<Hero, int> heirApparents)
        {
            if (!FamilyPopups.Enabled) return true;
            FamilyPopups.HeirRequested(heirApparents);
            return false;
        }

        private static void MarriageOfferCreatedPostfix()
        {
            if (FamilyPopups.Enabled && !NoticeView.Showing) FamilyPopups.Offered();   // (with the panel up the notice is clicked there)
        }

        private static void MercenaryOfferPostfix(VassalAndMercenaryOfferCampaignBehavior __instance, Kingdom kingdom)
        {
            // What clicking the notice does (OnVassalOrMercenaryServiceOfferedToPlayer -> the accept / decline pop-up).
            if (On && !NoticeView.Showing) Pending.Enqueue(() => MercenaryPopUp?.Invoke(__instance, new object[] { kingdom }));   // (the build's panel shows it)
        }

        private static void VassalOfferPostfix(Kingdom kingdom)
        {
            if (!On || NoticeView.Showing) return;
            Pending.Enqueue(() => InformationManager.ShowInquiry(new InquiryData(kingdom.Name.ToString(),
                new TextObject("{=!}{LEADER} offers you vassalage in {KINGDOM}. Seek them out to swear the oath.")
                    .SetTextVariable("LEADER", kingdom.Leader?.Name ?? TextObject.GetEmpty()).SetTextVariable("KINGDOM", kingdom.Name).ToString(),
                true, false, GameTexts.FindText("str_ok").ToString(), "", null, null)));
        }

        private static void DecisionAddedPostfix(KingdomDecision decision, bool isPlayerInvolved)
        {
            // The native notice's condition (DefaultLogsCampaignBehavior.OnKingdomDecisionAdded).
            if (!On || NoticeView.Showing || decision == null || !decision.NotifyPlayer || !isPlayerInvolved || decision.IsEnforced) return;
            Pending.Enqueue(() =>
            {
                if (decision.ShouldBeCancelled() || !decision.Kingdom.UnresolvedDecisions.Contains(decision)) return;
                TextObject what = decision.DetermineChooser()?.Leader?.IsHumanPlayerCharacter == true ? decision.GetChooseTitle() : decision.GetSupportTitle();
                InformationManager.ShowInquiry(new InquiryData(decision.Kingdom.Name.ToString(), what.ToString(), true, true,
                    new TextObject("{=bFzZwwjT}Examine").ToString(), new TextObject("{=!}Later").ToString(), () => OpenKingdom(decision), null));
            });
        }

        private static void OpenKingdom(KingdomDecision d) =>
            Game.Current.GameStateManager.PushState(Game.Current.GameStateManager.CreateState<KingdomState>(d));

        // ---- 5. Decisions the player must see (MapScreen's work) ----

        private static int _lastHour = -1;
        private static KingdomDecision _forced;
        private static readonly WeakReference<Campaign> _for = new WeakReference<Campaign>(null);   // whose Pending, _forced, _lastHour

        /// <summary>OpenWorldCampaignContext.AfterCampaignTick, every campaign tick (before its menu return).</summary>
        public static void Tick(Campaign c, MenuContext menu)
        {
            if (!On) return;
            if (!_for.TryGetTarget(out Campaign had) || had != c)
            {
                // Another campaign (a load, a new game): the queued pop-ups close over the old one's behaviour,
                // kingdoms and decisions -- accepting one joined an object of a discarded campaign.
                _for.SetTarget(c);
                Pending.Clear();
                _forced = null;
                _lastHour = -1;
                FamilyPopups.Reset();
            }
            FamilyPopups.Tick();   // an heir to choose is asked at once, in any menu
            int hour = (int)CampaignTime.Now.ToHours;
            if (hour != _lastHour)
            {
                _lastHour = hour;
                menu?.OnHourlyTick();   // MapState.OnHourlyTick's menu half
            }
            // Only at a natural pause in the world: nothing on top, no menu but a settlement's unseen visit menu.
            if (!(ScreenManager.TopScreen is MissionScreen) || InformationManager.IsAnyInquiryActive() || !WorldAllowsMapActions() ||
                (menu != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu)) || Hero.MainHero.IsPrisoner)
            {
                return;
            }
            if (Pending.Count > 0)
            {
                Pending.Dequeue()();
                return;
            }
            TaleWorlds.CampaignSystem.Kingdom k = Clan.PlayerClan?.Kingdom;
            if (k == null) return;
            // MapScreen.OnHourlyTick + Tick: enforced decisions the player takes part in.
            KingdomDecision critical = k.UnresolvedDecisions.FirstOrDefault(d => d.NotifyPlayer && d.IsEnforced && d.IsPlayerParticipant && !d.ShouldBeCancelled());
            if (critical != null)
            {
                critical.NotifyPlayer = false;
                InformationManager.ShowInquiry(new InquiryData(new TextObject("{=A7349NHy}Critical Kingdom Decision").ToString(), critical.GetChooseTitle().ToString(),
                    true, false, new TextObject("{=bFzZwwjT}Examine").ToString(), "", () => OpenKingdom(critical), null), true);
                return;
            }
            // MapScreen.OnFrameTick: the ruler must resolve it (the kingdom screen's own pop-up has no "later" either).
            KingdomDecision need = k.UnresolvedDecisions.FirstOrDefault(d => d.NeedsPlayerResolution && !d.ShouldBeCancelled());
            if (need != null && need != _forced)
            {
                _forced = need;
                OpenKingdom(need);
            }
        }

        // ---- 6. Companion grievances ----

        private static bool GrievancePrefix()
        {
            if (!On) return true;
            MenuContext menu = Campaign.Current?.CurrentMenuContext;
            // The grievance talk is a map conversation (held in the world): only when nothing else is going on.
            return WorldAllowsMapActions() && (menu == null || Settlements.SettlementPresence.IsHiddenVisitMenu(menu)) && !Interiors.Interiors.IsInside;
        }

        /// <summary>"is MapState" / "as MapState" on the active state becomes "the map state under the world".</summary>
        private static IEnumerable<CodeInstruction> MapStateBelowTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo below = AccessTools.Method(typeof(GameplayPatches), nameof(GameplayPatches.MapStateBelow));
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Castclass || ins.opcode == OpCodes.Isinst) && ins.operand as Type == typeof(MapState))
                {
                    yield return new CodeInstruction(OpCodes.Call, below) { labels = ins.labels, blocks = ins.blocks };
                    continue;
                }
                yield return ins;
            }
        }
    }
}
