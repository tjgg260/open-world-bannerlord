using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Pacing
{
    /// <summary>
    /// Resting, the one time skip (T: H was also the world map's "where are we"): in a town or castle the native "Wait here for some time" (town_wait_menus); in
    /// the field the camp, a wait menu of ours (<see cref="CampMenuBehavior"/>) -- rest until dawn or break camp, and a
    /// hostile party coming near ends it. Both are native wait menus, so under <see cref="RealTimePacing"/> time runs at
    /// the wait's speed while they are open and at walking speed again after.
    /// </summary>
    public class CampRest : MissionLogic
    {
        public const string CampMenu = "cwe_camp";
        public const string TownWaitMenu = "town_wait_menus";
        public const string VillageWaitMenu = "village_wait_menus";
        /// <summary>T: free in native single-player missions (only multiplayer chat and photo mode's reset use it);
        /// H was the world map's "where are we" too, and one press did both.</summary>
        public const InputKey RestKey = InputKey.T;

        /// <summary>The open world's own keys, logged at start-up and shown once.</summary>
        public static string KeyList => $"{RestKey} make camp / wait in town, {Party.Scouts.Key} scouts out / back, M world map, H ask where you are, {Playtest.PlaytestSnap.KeyName} playtest snapshot, Page Up free camera (Page Down slow motion; . / , keyframes: save / play / clear), ' wait out a raid you are plundering, Ctrl+O from the campaign map into the world" +
                                             (BattleSettings.ManualSave ? $", {Save.QuickSaveKey.KeyName} quick save" : "");

        private static bool _keysShown;

        public override void AfterStart()
        {
            base.AfterStart();
            Log.Info("keys: " + KeyList);
            if (BattleSettings.PadKeys) Log.Info("keys, pad: " + WorldMap.CweMapKeys.PadList);
            if (_keysShown) return;
            _keysShown = true;
            InformationManager.DisplayMessage(new InformationMessage("Keys: " + KeyList + "."));
            if (BattleSettings.PadKeys && Input.IsGamepadActive) InformationManager.DisplayMessage(new InformationMessage("Pad: " + WorldMap.CweMapKeys.PadList + ". (Options > Keys lists them.)"));
        }

        /// <summary>Map units (50 m each) within which a hostile party keeps the player from resting, or wakes the camp.</summary>
        public const float ThreatRange = 8f;

        public static int Camps { get; private set; }
        public static int TownWaits { get; private set; }
        public static int Interrupts { get; private set; }
        public static string LastRefusal { get; private set; }
        public static string LastEnd { get; private set; }

        /// <summary>"Rest until dawn": the camp ends by itself at this time.</summary>
        internal static CampaignTime? Until;
        internal static CampaignTime NextThreatCheck = CampaignTime.Zero;

        public override void OnMissionTick(float dt)
        {
            if (PassTime.Tick()) return;   // pass_time (R-163): a rest of ours ending, or [T] waking from it
            if (Companions.Campfire.RemakeCamp && Campaign.Current != null && !Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                Companions.Campfire.RemakeCamp = false;
                string again = TryRest();
                if (again != null)
                {
                    Log.Info($"rest after a talk: not made -- {again}");
                    InformationManager.DisplayMessage(new InformationMessage(again));
                }
            }
            if (!WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.Rest) || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            if (Raids.RaidPresence.TakesWaitKey) { InformationManager.DisplayMessage(new InformationMessage($"Your men are plundering: [{Raids.RaidPresence.WaitKey}] waits on the raid.")); return; }   // a raid being walked: the key waits on the raid (VC2)
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu != null && !SettlementPresence.IsHiddenVisitMenu(menu)) return;   // a menu is already up
            // camp_life_fire (R-151): in the evening [T] makes camp in the world; [T] again sleeps (the wait menu below).
            if (Camp.CampEvening.OnRestKey()) return;
            string why = TryRest();
            if (why != null) InformationManager.DisplayMessage(new InformationMessage(why));
        }

        /// <summary>Starts resting where the player stands; null when it started, else why not.</summary>
        public static string TryRest()
        {
            LastRefusal = Refusal();
            if (LastRefusal != null)
            {
                Log.Info($"rest: refused -- {LastRefusal}");
                return LastRefusal;
            }
            Save.SaveService.Request("rest");   // made while the wait menu is up
            Settlement s = MobileParty.MainParty.CurrentSettlement;
            if (s != null && s.IsHideout) return Hideouts.HideoutOrders.Wait();   // a camp: native's wait until nightfall / morning
            if (s != null)
            {
                // What the visit menu's "Wait here for some time" does (a castle's too). A village's native option also
                // takes the party out of the village (LeaveSettlementAction) and its "Stop waiting" brings it back in;
                // the walk-in visit stays in, and VillageWaitPatch keeps it in when the wait stops.
                GameMenu.SwitchToMenu(s.IsVillage ? VillageWaitMenu : TownWaitMenu);
                TownWaits++;
                Log.Info($"rest: waiting in {s.Name} ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");
                return null;
            }
            Until = null;
            NextThreatCheck = CampaignTime.Now;
            GameMenu.ActivateGameMenu(CampMenu);
            Camps++;
            Log.Info($"rest: camp made at {MobileParty.MainParty.Position.ToVec2()} ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId}), {CampaignTime.Now}");
            return null;
        }

        internal static string Refusal()
        {
            Campaign c = Campaign.Current;
            if (c == null || OpenWorldCampaignContext.Current == null) return "Not in the open world.";
            if (PlayerCaptivity.IsCaptive) return "A prisoner does not choose when to rest.";
            if (OpenWorldCampaignContext.InPlayerFight || MobileParty.MainParty.MapEvent != null) return "You cannot rest in the middle of a fight.";
            if (c.ConversationManager.IsConversationInProgress) return "Not while talking.";
            if (MobileParty.MainParty.IsCurrentlyAtSea) return "You cannot make camp at sea.";
            if (MobileParty.MainParty.Army != null && MobileParty.MainParty.Army.LeaderParty != MobileParty.MainParty) return "Your army's leader decides when the army rests.";
            MenuContext menu = c.CurrentMenuContext;
            Settlement s = MobileParty.MainParty.CurrentSettlement;
            if (s != null)
            {
                if (menu == null || !SettlementPresence.IsHiddenVisitMenu(menu)) return "Not now.";
                if (s.IsHideout) return NativeMenuOptionAvailable(menu, "wait") ? null : "There is nothing to wait for here.";
                // (Native offers a village's wait only while it is not looted or being raided: village_wait_menus' condition.)
                if (s.IsVillage && s.Village.VillageState != Village.VillageStates.Normal) return $"There is no waiting in {s.Name} now.";
                bool can = c.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(s, SettlementAccessModel.SettlementAction.WaitInSettlement, out bool disable, out TextObject text);
                if (!can || disable) return text?.ToString() ?? $"You cannot wait in {s.Name}.";
                return null;
            }
            if (menu != null || PlayerEncounter.Current != null) return "Not now.";
            MobileParty threat = Threat();
            if (threat != null) return $"{threat.Name} is too close to make camp.";
            return null;
        }

        private static bool NativeMenuOptionAvailable(MenuContext menu, string option) => Menus.NativeMenuOption.Available(menu, option);

        /// <summary>The nearest hostile party within <see cref="ThreatRange"/> (none while parties leave the player
        /// alone, MobileParty.IgnoreByOtherPartiesTill).</summary>
        internal static MobileParty Threat()
        {
            MobileParty me = MobileParty.MainParty;
            if (me.ShouldBeIgnored) return null;
            Vec2 here = me.Position.ToVec2();
            IFaction mine = me.MapFaction;
            return MobileParty.All
                .Where(p => p != me && p.IsActive && p.CurrentSettlement == null && p.MapFaction != null && p.MapFaction.IsAtWarWith(mine) &&
                            p.MemberRoster.TotalHealthyCount > 0 && (p.Position.ToVec2() - here).LengthSquared < ThreatRange * ThreatRange)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared)
                .FirstOrDefault();
        }

        /// <summary>Ends the camp (the leave option, dawn, a threat).</summary>
        internal static void BreakCamp(string why)
        {
            Until = null;
            LastEnd = why ?? "broke camp";
            MenuContext menu = Campaign.Current?.CurrentMenuContext;
            if (menu?.GameMenu?.StringId == CampMenu)
            {
                if (menu.GameMenu.IsWaitActive) menu.GameMenu.EndWait();
                GameMenu.ExitToLast();
            }
            Log.Info($"rest: camp over -- {LastEnd} ({CampaignTime.Now})");
            Gameplay.World.AtmosphereDirector.HiddenMoment("camp broken");   // hours passed: reflections re-rendered behind the menu
            if (why != null) InformationManager.DisplayMessage(new InformationMessage(why));
        }

        internal static void CountInterrupt() => Interrupts++;
    }

    /// <summary>The camp's wait menu (added for every campaign; only <see cref="CampRest"/> opens it).</summary>
    public class CampMenuBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            // A new or loaded campaign: the last one's camp times mean nothing here (a stale NextThreatCheck kept a
            // reloaded rest autosave's camp from waking on threats until that time; a stale Until ended it at once).
            CampRest.Until = null;
            CampRest.NextThreatCheck = CampaignTime.Zero;
            PassTime.Reset();
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus);
        }

        public override void SyncData(IDataStore dataStore)
        {
        }

        private static void AddMenus(CampaignGameStarter starter)
        {
            starter.AddWaitGameMenu(CampRest.CampMenu,
                "{=!}You make camp and rest. Time passes quickly while you sleep; anyone hostile coming near will wake the camp.",
                args => MobileParty.MainParty.SetMoveModeHold(),
                args => { args.optionLeaveType = GameMenuOption.LeaveType.Wait; return true; },
                null, Tick, GameMenu.MenuAndOptionType.WaitMenuHideProgressAndHoursOption);
            starter.AddGameMenuOption(CampRest.CampMenu, "cwe_camp_dawn", "{=!}Rest until dawn",
                args => { args.optionLeaveType = GameMenuOption.LeaveType.Wait; return CampRest.Until == null && PassTime.Until == null; },
                args =>
                {
                    CampRest.Until = NextDawn();
                    Log.Info($"rest: until dawn ({CampRest.Until})");
                    args.MenuContext.Refresh();
                });
            // pass_time (R-163 B1): longer rests, so a mod's "come back in N days" can be met (tools/design/MOD_TIME.md).
            starter.AddGameMenuOption(CampRest.CampMenu, "cwe_camp_three", "{=!}Rest three nights",
                args => { args.optionLeaveType = GameMenuOption.LeaveType.Wait; return PassTime.Enabled && CampRest.Until == null && PassTime.Until == null; },
                args => { PassTime.RestInCamp(3); args.MenuContext.Refresh(); });
            starter.AddGameMenuOption(CampRest.CampMenu, "cwe_camp_week", "{=!}Rest a week",
                args => { args.optionLeaveType = GameMenuOption.LeaveType.Wait; return PassTime.Enabled && CampRest.Until == null && PassTime.Until == null; },
                args => { PassTime.RestInCamp(7); args.MenuContext.Refresh(); });
            PassTime.AddLines(starter);   // a room at a town's inn, asked of the innkeeper
            starter.AddGameMenuOption(CampRest.CampMenu, "cwe_camp_leave", "{=!}Break camp",
                args => { args.optionLeaveType = GameMenuOption.LeaveType.Leave; return true; },
                args => CampRest.BreakCamp(null), isLeave: true);
        }

        private static void Tick(MenuCallbackArgs args, CampaignTime dt)
        {
            if (CampRest.Until != null && CampaignTime.Now >= CampRest.Until.Value)
            {
                CampRest.BreakCamp("You wake at dawn and break camp.");
                return;
            }
            if (CampaignTime.Now < CampRest.NextThreatCheck) return;
            CampRest.NextThreatCheck = CampaignTime.Now + CampaignTime.Minutes(10);
            MobileParty threat = CampRest.Threat();
            if (threat != null)
            {
                CampRest.CountInterrupt();
                CampRest.BreakCamp($"You break camp: {threat.Name} is coming near.");
            }
        }

        /// <summary>The next 06:00.</summary>
        private static CampaignTime NextDawn()
        {
            double hour = CampaignTime.Now.ToHours % 24.0;
            double toDawn = hour < 6.0 ? 6.0 - hour : 30.0 - hour;
            return CampaignTime.Now + CampaignTime.Hours((float)toDawn);
        }
    }

    /// <summary>
    /// "Stop waiting" in a village (village_wait_menus): native re-enters the village the wait took the party out of
    /// (EnterSettlementAction, so a second SettlementEntered). The walk-in visit never left, so the visit menu comes
    /// back as it does in a town.
    /// </summary>
    internal static class VillageWaitPatch
    {
        public static void Apply(HarmonyLib.Harmony h)
        {
            System.Reflection.MethodInfo target = HarmonyLib.AccessTools.Method(typeof(TaleWorlds.CampaignSystem.CampaignBehaviors.PlayerTownVisitCampaignBehavior), "game_menu_stop_waiting_at_village_on_consequence");
            try
            {
                if (target == null) throw new System.MissingMethodException("game_menu_stop_waiting_at_village_on_consequence");
                h.Patch(target, prefix: new HarmonyLib.HarmonyMethod(typeof(VillageWaitPatch), nameof(StopPrefix)));
                GameplayHost.Patched.Add("PlayerTownVisitCampaignBehavior.game_menu_stop_waiting_at_village_on_consequence (prefix, village wait)");
                System.Reflection.MethodInfo generic = HarmonyLib.AccessTools.Method(typeof(TaleWorlds.CampaignSystem.GameComponents.DefaultEncounterGameMenuModel), "GetGenericStateMenu");
                if (generic == null) throw new System.MissingMethodException("GetGenericStateMenu");
                h.Patch(generic, postfix: new HarmonyLib.HarmonyMethod(typeof(VillageWaitPatch), nameof(GenericStatePostfix)));
                GameplayHost.Patched.Add("DefaultEncounterGameMenuModel.GetGenericStateMenu (postfix, village wait)");
            }
            catch (System.Exception e)
            {
                GameplayHost.PatchFailures.Add($"village wait stop: {e.Message}");
            }
        }

        /// <summary>Native's state menu reads a village's wait only for a party that left the village (its native wait);
        /// for the walk-in visit's wait, with the party still in, it said "village" and the wait menu's first tick
        /// switched away (run 20261021_051953).</summary>
        private static void GenericStatePostfix(ref string __result)
        {
            if (OpenWorldCampaignContext.Current == null) return;
            Settlement s = MobileParty.MainParty?.CurrentSettlement;
            if (s == null || !s.IsVillage || s.IsUnderRaid || PlayerEncounter.Current?.IsPlayerWaiting != true) return;
            if (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.VillageWaitMenu) __result = CampRest.VillageWaitMenu;
        }

        private static bool StopPrefix()
        {
            Settlement s = MobileParty.MainParty.CurrentSettlement;
            if (OpenWorldCampaignContext.Current == null || s == null || !s.IsVillage) return true;   // native's own wait (left the village)
            if (PlayerEncounter.Current != null) PlayerEncounter.Current.IsPlayerWaiting = false;
            GameMenu.SwitchToMenu("village");
            Log.Info($"rest: stopped waiting in {s.Name} -- still in the village (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");
            return false;
        }
    }
}
