using System;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Pacing
{
    /// <summary>
    /// pass_time (R-163 B1, tools/design/MOD_TIME.md): passing days in the world, so other mods' "come back in 3 days" can be met.
    /// <list type="bullet">
    /// <item>A room at a town's inn, asked of the innkeeper (tavernkeeper_talk): one night, three nights or a week, paid by the
    /// night (ModTimeRules.BedCost). The native town wait runs and ends itself at the dawn that closes the stay.</item>
    /// <item>The camp's wait menu (CampMenuBehavior) offers three nights and a week beside native's "until dawn".</item>
    /// <item>The wild inn's "bed for the night" (WildDialogue) wakes at dawn.</item>
    /// </list>
    /// Every rest is one of the native wait menus CampRest already opens, so RealTimePacing runs it at the map's own
    /// fast-forward (a day in 20 s) and the hourly, daily and weekly ticks all fire as they did on the map. A hostile party still
    /// breaks the camp; a town's interrupts still end the town wait; [T] wakes early. pass_time_fade: eyes closing and opening
    /// (a short fade out and in) round falling asleep and waking; never a held black screen.
    /// <para>Cost: one null check a mission frame while nobody sleeps (CampRest.OnMissionTick calls <see cref="Tick"/>).</para>
    /// </summary>
    public static class PassTime
    {
        public static bool Enabled => BattleSettings.PassTime;

        /// <summary>The campaign time the current rest ends at (null: none of ours).</summary>
        internal static CampaignTime? Until;
        private static int _nights;
        private static string _where;
        private static int _grace;
        private static Action _afterTalk;

        public static int Sleeps { get; private set; }
        public static int Wakes { get; private set; }
        public static int RoomsTaken { get; private set; }
        public static string LastWake { get; private set; }

        /// <summary>Mission frames after a rest starts in which its menu may not be up yet.</summary>
        private const int GraceFrames = 30;

        /// <summary>A new or loaded campaign (CampMenuBehavior.RegisterEvents): the last one's rest means nothing here.</summary>
        internal static void Reset()
        {
            Until = null;
            _afterTalk = null;
            _grace = 0;
        }

        /// <summary>Sleeps until the dawn that ends so many nights, where the player stands (a town's wait, a village's, or the
        /// camp). Null when it started, else why not (CampRest's refusals).</summary>
        public static string Sleep(int nights, string where)
        {
            string why = CampRest.TryRest();
            if (why != null) return why;
            double hours = ModTimeRules.HoursToDawn(CampaignTime.Now.ToHours % 24.0, nights);
            Until = CampaignTime.Now + CampaignTime.Hours((float)hours);
            _nights = Math.Max(1, Math.Min(ModTimeRules.MaxNights, nights));
            _where = where;
            _grace = GraceFrames;
            Sleeps++;
            Blink();
            Log.Info($"pass time: asleep {(where != null ? "at " + where : "")} for {_nights} night(s), {hours:F1} h, until {Until} " +
                     $"(menu {Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            return null;
        }

        /// <summary>The camp's long rests: the camp is already made; it now ends itself at the dawn after so many nights.</summary>
        internal static void RestInCamp(int nights)
        {
            double hours = ModTimeRules.HoursToDawn(CampaignTime.Now.ToHours % 24.0, nights);
            Until = CampaignTime.Now + CampaignTime.Hours((float)hours);
            _nights = Math.Max(1, Math.Min(ModTimeRules.MaxNights, nights));
            _where = "camp";
            _grace = GraceFrames;
            Sleeps++;
            Blink();
            Log.Info($"pass time: camp rest for {_nights} night(s), {hours:F1} h, until {Until}");
        }

        /// <summary>CampRest.OnMissionTick, every mission frame: a room asked for in a talk starts once the talk has closed; a rest
        /// of ours ends at its time, on [T], or when its menu went by another way (a threat, an interrupt, the player). True when
        /// it took the rest key this frame (CampRest must not read it again).</summary>
        internal static bool Tick()
        {
            if (_afterTalk != null && Campaign.Current?.ConversationManager?.IsConversationInProgress != true)
            {
                Action a = _afterTalk;
                _afterTalk = null;
                try { a(); }
                catch (Exception e) { Log.Info($"pass time: after the talk: {e.GetType().Name}: {e.Message}"); }
            }
            if (Until == null || Campaign.Current == null) return false;
            if (_grace > 0) { _grace--; return false; }
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            string id = menu?.GameMenu?.StringId;
            bool resting = id == CampRest.CampMenu || id == CampRest.TownWaitMenu || id == CampRest.VillageWaitMenu;
            if (!resting)
            {
                LastWake = $"rest ended by another way ({id ?? "no menu"})";
                Log.Info($"pass time: {LastWake} at {CampaignTime.Now}");
                Until = null;
                Blink();
                return false;
            }
            if (ModTimeRules.Due(CampaignTime.Now.ToHours, Until.Value.ToHours))
            {
                Wake(menu, id, _nights == 1 ? "You wake at dawn, rested." : $"You wake at dawn after {_nights} nights' rest.");
                return false;
            }
            if (!WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.Rest)) return false;
            Wake(menu, id, "You rise early.");
            return true;
        }

        private static void Wake(MenuContext menu, string id, string message)
        {
            Until = null;
            Wakes++;
            LastWake = message;
            Blink();
            if (id == CampRest.CampMenu)
            {
                CampRest.BreakCamp(message);
                return;
            }
            // A town's or village's wait: native's own "Stop waiting" (VillageWaitPatch keeps the walk-in visit in a village).
            if (!Menus.NativeMenuOption.Run(menu, "wait_leave", out string why))
                Log.Info($"pass time: could not stop the wait in {id}: {why}");
            InformationManager.DisplayMessage(new InformationMessage(message));
            Gameplay.World.AtmosphereDirector.HiddenMoment("woke from a rest");   // hours passed: reflections re-rendered as the eyes open
            Log.Info($"pass time: woke at {CampaignTime.Now} in {id} -- {message}");
        }

        private static void Blink()
        {
            if (!BattleSettings.PassTimeFade) return;
            try { ScreenFadeController.BeginFadeOutAndIn(ModTimeRules.FadeOut, ModTimeRules.Black, ModTimeRules.FadeIn); }
            catch (Exception e) { Log.Info($"pass time: no fade ({e.GetType().Name})"); }
        }

        // ---------------------------------------------------------------- a room at a town's inn (talk)

        /// <summary>CampMenuBehavior's session launch: the innkeeper's rooms.</summary>
        internal static void AddLines(CampaignGameStarter starter)
        {
            foreach (int n in ModTimeRules.RestNights)
            {
                int nights = n;
                string text = nights == 1 ? "{=!}I'd like a room for the night. ({CWE_ROOM_1}{GOLD_ICON})"
                            : nights == 7 ? "{=!}A room for a week. ({CWE_ROOM_7}{GOLD_ICON})"
                            : "{=!}A room for " + nights + " nights. ({CWE_ROOM_" + nights + "}{GOLD_ICON})";
                starter.AddPlayerLine("cwe_inn_room_" + nights, "tavernkeeper_talk", "cwe_inn_room_given", text,
                    () => RoomCondition(nights), () => TakeRoom(nights), 100, (out TextObject why) => RoomClickable(nights, out why));
            }
            starter.AddDialogLine("cwe_inn_room_given", "cwe_inn_room_given", "close_window",
                "{=!}Up the stairs, the door at the end. Sleep well.", null, null);
        }

        private static int Men => MobileParty.MainParty?.MemberRoster?.TotalManCount ?? 1;

        private static bool RoomCondition(int nights)
        {
            if (!Enabled || OpenWorldCampaignContext.Current == null || Settlement.CurrentSettlement?.IsTown != true) return false;
            MBTextManager.SetTextVariable("CWE_ROOM_" + nights, ModTimeRules.BedCost(Men, nights));
            return true;
        }

        private static bool RoomClickable(int nights, out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= ModTimeRules.BedCost(Men, nights)) return true;
            why = new TextObject("{=!}You haven't the coin.");
            return false;
        }

        private static void TakeRoom(int nights)
        {
            int cost = ModTimeRules.BedCost(Men, nights);
            string town = Settlement.CurrentSettlement?.Name?.ToString() ?? "the inn";
            _afterTalk = () =>
            {
                string why = Sleep(nights, "the inn in " + town);
                if (why != null)
                {
                    InformationManager.DisplayMessage(new InformationMessage(why));
                    return;
                }
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, cost, true);   // paid once the room is taken
                RoomsTaken++;
                InformationManager.DisplayMessage(new InformationMessage($"You take a room at the inn in {town} for {(nights == 1 ? "the night" : nights + " nights")} ({cost} denars)."));
            };
        }
    }
}
