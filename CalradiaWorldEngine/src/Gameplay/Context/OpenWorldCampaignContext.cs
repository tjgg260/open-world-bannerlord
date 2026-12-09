using System;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Save;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Context
{
    /// <summary>
    /// The campaign mission context of the living open world, and the part of MapState.OnTick that native code relies
    /// on but that only runs while the map is the active state:
    /// <list type="bullet">
    /// <item>saving (SaveHandler.SaveTick; the campaign does not tick while a save is in progress),</item>
    /// <item>the battle simulation, if one was started,</item>
    /// <item>campaign time stopped while a menu (not a wait menu) or a conversation is open,</item>
    /// <item>the menu's own tick (MenuContext.OnTick: wait menus, progress),</item>
    /// <item>generic state menus (EncounterGameMenuModel.GetGenericStateMenu) and the captivity menus.</item>
    /// </list>
    /// CampaignTicker calls <see cref="BeforeCampaignTick"/> / <see cref="AfterCampaignTick"/> around its campaign tick.
    /// </summary>
    public class OpenWorldCampaignContext : MissionLogic
    {
        /// <summary>The running living open world (null otherwise): every gameplay patch checks this first.</summary>
        public static OpenWorldCampaignContext Current { get; private set; }

        private static readonly MethodInfo SaveTickMethod = typeof(SaveHandler).GetMethod("SaveTick", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo SimulationField = typeof(MapState).GetField("_battleSimulation", BindingFlags.Instance | BindingFlags.NonPublic);

        public int SaveTicks { get; private set; }
        public int MenuTicks { get; private set; }
        public int GenericMenusOpened { get; private set; }
        public string LastGenericMenu { get; private set; }
        public bool TimeHeld { get; private set; }

        /// <summary>Tests: campaign time held for the whole run (the pair's world half: no party moves, so none opens a
        /// meeting in a shot; the sky follows CampaignTicker.ForcedHour, not the campaign's clock).</summary>
        internal static bool TestHold;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            Current = this;
            Patches.GameplayPatches._endApproved = false;
            // The native screens over the world (the map-bar keys; MissionSingleplayerViewHandler checks these).
            Mission.IsInventoryAccessible = true;
            Mission.IsQuestScreenAccessible = true;
            Mission.IsCharacterWindowAccessible = true;
            Mission.IsPartyWindowAccessible = true;
            Mission.IsKingdomWindowAccessible = true;
            Mission.IsClanWindowAccessible = true;
            Mission.IsEncyclopediaWindowAccessible = true;
            Mission.IsBannerWindowAccessible = true;
        }

        public override void AfterStart()
        {
            Log.Info($"open world: campaign mission context up -- CampaignMission.Current {(CampaignMission.Current != null ? CampaignMission.Current.GetType().Name : "MISSING")}, " +
                     $"mode {Mission.Mode}; behaviours: {string.Join(", ", Mission.MissionBehaviors.Select(b => b.GetType().Name))}");
        }

        protected override void OnEndMission()
        {
            if (Current == this) Current = null;
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            if (Current == this) Current = null;
            base.OnRemoveBehavior();
        }

        private static MapState MapState => Game.Current?.GameStateManager.LastOrDefault<MapState>();

        /// <summary>Whether the open world itself has a player battle going (in-place fights take the encounter menu's
        /// place; nothing is shown or held for it meanwhile).</summary>
        public static bool InPlayerFight => Mission.Current?.GetMissionBehavior<OpenWorldBattles>()?.InPlayerFight == true || Sieges.SiegeModule.FightRunning || Hideouts.HideoutRaid.Starting;

        /// <summary>Before CampaignTicker's campaign tick. Returns true when the campaign must not tick this frame (a save
        /// is in progress), as MapState.OnTick returns early.</summary>
        public static bool BeforeCampaignTick(Campaign c, float dt)
        {
            OpenWorldCampaignContext ctx = Current;
            if (ctx == null)
            {
                c.TimeControlMode = CampaignTimeControlMode.UnstoppablePlay;
                return false;
            }
            if (c.SaveHandler.IsSaving)
            {
                SaveTickMethod?.Invoke(c.SaveHandler, null);
                ctx.SaveTicks++;
                return true;
            }
            MapState map = MapState;
            if (map != null && map.IsSimulationActive && SimulationField?.GetValue(map) is BattleSimulation sim)
            {
                // Battle/SimulationView shows it and ends it with its "Done"; without that view it ends on its own, the way
                // the scoreboard's "Done" does.
                sim.Tick(dt);
                if (sim.IsSimulationFinished && Battle.SimulationView.Instance?.Scoreboard == null)
                {
                    sim.OnFinished();
                    map.EndBattleSimulation();
                    Log.Info("open world: battle simulation finished");
                }
                else if (sim.IsSimulationFinished && c.CurrentMenuContext?.GameMenu?.StringId == "encounter")
                {
                    // Handed on (BattleSimulation.OnFinished opened the encounter menu: "Done" was pressed) but not ended:
                    // ended here -- the views do not tick under the menu, and the scoreboard would read the finished
                    // MapEvent (null) on its next tick. SimulationView closes it on its own next tick.
                    map.EndBattleSimulation();
                    Log.Info("open world: battle simulation finished and handed to the encounter menu -- ended");
                }
            }
            // Campaign time stops while a menu or a conversation is open (Campaign.Tick does this itself only when the
            // map is the active state); a wait menu runs it as it set it.
            MenuContext menu = c.CurrentMenuContext;
            bool talking = c.ConversationManager?.IsConversationInProgress == true;
            // (A raid's wait menu walked unseen runs at walking time: VC2; an unseen wait menu -- a hideout's -- is not a time skip.)
            bool waiting = menu?.GameMenu != null && menu.GameMenu.IsWaitActive && !Raids.RaidPresence.HidesMenu(menu) && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu);
            // (Not for the unseen menu of a settlement the player is walking around in.)
            bool hold = (menu != null && !waiting && !InPlayerFight && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu)) || talking ||
                        (KingdomClan.KingdomLayer.On && TaleWorlds.Library.InformationManager.IsAnyInquiryActive()) ||   // an offer or vote pop-up
                        Menus.SettlementMenuKey.Shows ||   // the unseen visit menu, shown on the settlement-menu key
                        KingdomClan.FamilyPopups.HeirPending ||   // the clan's leader is dead and an heir not yet chosen
                        Realm.CampaignOptionsView.IsUp ||   // the difficulty panel (campaign_options_menu)
                        OpenWorldBattles.ResultApplyDeferred ||   // battle_end_menu_next_frame: the fight's result waits a tick for its menu
                        TestHold;
            if (hold != ctx.TimeHeld)
            {
                ctx.TimeHeld = hold;
                Log.Info($"open world: campaign time {(hold ? "held" : "running")} ({(talking ? "conversation" : menu != null ? "menu " + menu.GameMenu?.StringId : TestHold ? "a test holds it" : "nothing open")})");
            }
            if (hold) c.TimeControlMode = CampaignTimeControlMode.Stop;
            else if (!waiting) c.TimeControlMode = CampaignTimeControlMode.UnstoppablePlay;
            // Real-time pacing (Gameplay/Pacing): walking time, or a wait's skip.
            Pacing.RealTimePacing.OnBeforeTick(c, waiting && !hold);
            return false;
        }

        /// <summary>After CampaignTicker's campaign tick.</summary>
        /// <summary>Tests: AfterCampaignTick throws this many more times (a menu throwing every frame).</summary>
        internal static int TestThrowAfterTick;

        public static void AfterCampaignTick(Campaign c, float dt)
        {
            if (TestThrowAfterTick > 0)
            {
                TestThrowAfterTick--;
                throw new InvalidOperationException("test: a hook that throws every frame");
            }
            OpenWorldCampaignContext ctx = Current;
            if (ctx == null)
            {
                return;
            }
            SaveService.Tick(dt);
            MenuContext menu = c.CurrentMenuContext;
            KingdomClan.KingdomLayer.Tick(c, menu);   // Phase 4: votes, offers, decisions the player must see
            if (menu != null)
            {
                menu.OnTick(dt);
                ctx.MenuTicks++;
                return;
            }
            if (c.ConversationManager?.IsConversationInProgress == true || InPlayerFight || ctx.Mission.MainAgent == null)
            {
                return;
            }
            if (KingdomClan.DeathHandover.Dying) return;   // (no state menu for the dying: a game over leaves the player "captive" under its pop-up)
            // Captivity: the player's captor holds them in the prisoner menus (PlayerCaptivity.Update only opens them
            // while the map is the active state).
            if (PlayerCaptivity.IsCaptive && PlayerCaptivity.CaptorParty != null)
            {
                ctx.OpenGenericMenu(PlayerCaptivity.CaptorParty.IsSettlement ? "settlement_wait" : "prisoner_wait");
                return;
            }
            // Generic state menus (Campaign.Tick does this only on the map). A battle the main party is in is fought in
            // place by OpenWorldBattles instead of the "encounter" menu.
            if (MobileParty.MainParty?.MapEvent != null)
            {
                return;
            }
            // The party left inside a settlement with no encounter (an encounter finished without forcing
            // the party out): native would open "town" / "town_outside", whose init needs the encounter (a NullReferenceException
            // every tick: a phase 4 test run went down this way). Out of the settlement instead, as walking out does.
            MobileParty main = MobileParty.MainParty;
            // (A visit of ours always has its encounter: without one it cannot go on either -- SettlementPresence then sees the
            // party out and ends it.)
            if (main?.CurrentSettlement != null && PlayerEncounter.Current == null && main.Army == null && main.AttachedTo == null)   // (an army member waits in a town without one)
            {
                Log.Info($"open world: the party was left in {main.CurrentSettlement.Name} with no encounter -- taken out of it");
                TaleWorlds.CampaignSystem.Actions.LeaveSettlementAction.ApplyForParty(main);
                return;
            }
            string generic = c.Models.EncounterGameMenuModel.GetGenericStateMenu();
            if (!string.IsNullOrEmpty(generic))
            {
                ctx.OpenGenericMenu(generic);
            }
        }

        private void OpenGenericMenu(string id)
        {
            GenericMenusOpened++;
            LastGenericMenu = id;
            Log.Info($"open world: generic state menu {id}");
            GameMenu.ActivateGameMenu(id);
        }
    }
}
