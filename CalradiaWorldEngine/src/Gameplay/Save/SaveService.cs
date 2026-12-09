using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Save
{
    /// <summary>
    /// Saving from the open world: the native SaveHandler queue (SaveAs / QuickSave), ticked by
    /// <see cref="OpenWorldCampaignContext.BeforeCampaignTick"/> as MapState.OnTick ticks it. Never mid-conversation,
    /// mid-battle or with a menu or encounter open (the save would restore into a state the world cannot show yet),
    /// except a wait menu (autosaves).
    /// The world position needs nothing extra: the main party's map position follows the player.
    /// </summary>
    public static class SaveService
    {
        public static bool IsSaving => Campaign.Current?.SaveHandler.IsSaving == true;

        /// <summary>Why a save cannot be made now, or null. <paramref name="allowWait"/>: a wait menu over the world
        /// (resting in camp, waiting in a town, captivity) does not stop it -- the map autosaves during waits too, and a
        /// load resumes the wait (MapState.OnLoadingFinished).</summary>
        public static string Blocker(bool allowWait = false)
        {
            Campaign c = Campaign.Current;
            if (c == null) return "no campaign";
            if (OpenWorldCampaignContext.Current == null) return "the open world is not running";
            if (c.SaveHandler.IsSaving) return "already saving";
            if (KingdomClan.DeathHandover.Dying) return "the clan's leader is dead";   // (a save now reloads a dying hero, or a cleared party with no heir)
            if (c.ConversationManager?.IsConversationInProgress == true) return "in a conversation";
            if (OpenWorldCampaignContext.InPlayerFight || MobileParty.MainParty?.MapEvent != null) return "in a battle";
            // (Walking around a settlement is a native visit: an encounter with its unseen menu; saving is fine there.)
            bool visiting = Settlements.SettlementPresence.Instance?.Inside != null && Settlements.SettlementPresence.IsHiddenVisitMenu(c.CurrentMenuContext);
            bool waiting = allowWait && c.CurrentMenuContext?.GameMenu?.IsWaitActive == true &&
                           (PlayerEncounter.Current == null || PlayerEncounter.EncounterSettlement != null);
            // (A member of an army walks with native's army_wait menu current but unseen, ArmyMembership.HidesMenu: not "a menu is open". Run 20261117_053402:
            // an enlisted player's save was refused with "a menu is open" -- the same for any member of an army, and for the quicksave and the autosaves.)
            bool armyMenu = BattleSettings.SaveInArmy && KingdomClan.ArmyMembership.HidesMenu(c.CurrentMenuContext);
            if (PlayerEncounter.Current != null && !visiting && !waiting && !armyMenu) return "in an encounter";
            if (c.CurrentMenuContext != null && !visiting && !waiting && !armyMenu) return "a menu is open";
            return null;
        }

        public static bool SaveAs(string name)
        {
            string no = Blocker();
            if (no != null)
            {
                Log.Info($"save: not now ({no})");
                return false;
            }
            Campaign.Current.SaveHandler.SaveAs(name);
            Log.Info($"save: saving as {name}");
            return true;
        }

        /// <summary>Over the active save slot (MBSaveLoad.ActiveSaveSlotName), as the map's quicksave key.</summary>
        public static bool QuickSave()
        {
            string no = Blocker();
            if (no != null)
            {
                Log.Info($"save: no quicksave now ({no})");
                return false;
            }
            Campaign.Current.SaveHandler.QuickSaveCurrentGame();
            Log.Info($"save: quicksave into {MBSaveLoad.ActiveSaveSlotName ?? "(a new slot)"}");
            return true;
        }

        // ---- Manual saves (switch manual_save): the Esc menu's Save / Save As / Load (SaveMenu) and the quicksave key
        // (QuickSaveKey). The player's own saves: they go over the campaign's active slot or one the player names, never
        // over a save the open world did not make unless the player says so.

        /// <summary>Whether the campaign's active slot (MBSaveLoad.ActiveSaveSlotName) holds an open-world save: the campaign
        /// was started here, loaded from a save made in the world, or saved from the world by the player.</summary>
        public static bool SlotIsOurs { get; internal set; }

        /// <summary>The existing save a quicksave would write over although the open world never made it (a campaign loaded
        /// from a save made on the campaign map), or null. That overwrite is the player's to choose, in the menu.</summary>
        public static string ForeignSlot()
        {
            string slot = MBSaveLoad.ActiveSaveSlotName;
            return slot == null || SlotIsOurs || !MBSaveLoad.IsSaveGameFileExists(slot) ? null : slot;
        }

        /// <summary>A quicksave over the active slot, with a notice; false (and the reason on screen) when it cannot be made now.</summary>
        public static bool ManualQuickSave()
        {
            string no = Blocker();
            if (no != null)
            {
                InformationManager.DisplayMessage(new InformationMessage("Not saved: " + no + "."));
                Log.Info($"save: no quicksave now ({no})");
                return false;
            }
            InformationManager.DisplayMessage(new InformationMessage("Saving..."));
            return QuickSave();
        }

        // ---- Autosave. A save serializes the whole campaign in one frame: 1.4-3.7 s, about 110 gen0 and 40 gen1 GCs,
        // and a managed heap of about 800 MB (interiors run, 2026-10-14). So it never runs while the player walks. An
        // autosave becomes due (the game's AutoSaveInterval timer, -1 = off; walking into a settlement; starting to rest)
        // and is made at the next natural pause, with a "Saving..." notice first. A natural pause is a wait menu that is
        // open (resting, waiting in town, captivity), or the frame the world comes back from a menu, a conversation or a
        // screen. With autosave_wait_menus_s (D064) only the wait menu; the return only after that long (AutoSaveMoment).

        /// <summary>Real seconds an autosave other than the timer's must wait after the last one (walking in and out of
        /// a town, or of its interiors, asks again and again).</summary>
        public const double MinAutoSaveGap = 180.0;

        private static double _timer, _sinceLast = double.MaxValue / 2, _dueFor;
        private static bool _wasPaused, _screenSeen;
        public static int AutoSaves { get; private set; }
        public static string LastAutoSave { get; private set; }
        /// <summary>GameplayHost (game start and end): nothing of the last campaign's autosave timing carries over -- a
        /// due autosave made in the next campaign, or its first autosaves dropped by the old gap.</summary>
        internal static void Reset()
        {
            Due = null;
            _timer = 0;
            _dueFor = 0;
            _sinceLast = double.MaxValue / 2;
            _wasPaused = _screenSeen = false;
            _fieldWasOpen = false;
            SlotIsOurs = false;
        }

        /// <summary>The autosave waiting for a pause (null: none due).</summary>
        public static string Due { get; private set; }
        public static int Requests { get; private set; }

        /// <summary>Autosaves the calm-frame rule made (autosave_calm_late_s, D087): play:autosave_calm tells them from the
        /// wait-menu rule's.</summary>
        public static int CalmSaves { get; private set; }

        /// <summary>Test words only (play:autosave_calm): the due autosave has been due this many seconds already. The word's
        /// 60 s window can't wait out a batch's autosave_calm_late_s of 900 s (vc13 run 20261130_223601 failed so); aged to
        /// 20 s short of it, the calm rule still decides when, as in play.</summary>
        internal static void TestAgeDue(double seconds)
        {
            if (Due != null && seconds > _dueFor) _dueFor = seconds;
        }

        /// <summary>Tests never touch the player's autosave slots: their autosaves go to cwe_test_ saves, deleted by the
        /// test (AutoTestPlay) when it ends.</summary>
        public static readonly System.Collections.Generic.List<string> TestAutoSaves = new System.Collections.Generic.List<string>();

        /// <summary>An autosave is due and is made at the next pause. Dropped within <see cref="MinAutoSaveGap"/> of
        /// the last one, except the timer's.</summary>
        public static void Request(string why, bool timer = false)
        {
            Requests++;
            if (Due != null) return;
            if (!timer && _sinceLast < MinAutoSaveGap) return;
            Due = why;
            _dueFor = 0;
            Log.Info($"save: autosave due ({why}) -- made at the next pause");
        }

        /// <summary>GameplayHost.OnApplicationTick: a screen (inventory, party, ...) is up over the world.</summary>
        internal static void NoteScreenOpen() => _screenSeen = true;

        /// <summary>From OpenWorldCampaignContext's tick (real seconds).</summary>
        public static void Tick(float dt)
        {
            Campaign c = Campaign.Current;
            if (c == null) return;
            _sinceLast += dt;
            int minutes = c.SaveHandler.AutoSaveInterval;
            if (minutes >= 0 && (_timer += dt) >= minutes * 60.0)
            {
                _timer = 0;
                Request("timer", timer: true);
            }
            // A natural pause: a wait menu open, or the frame the world is back from a menu, a talk or a screen.
            MenuContext menu = c.CurrentMenuContext;
            bool talking = c.ConversationManager?.IsConversationInProgress == true;
            bool shownMenu = menu != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu) && !OpenWorldCampaignContext.InPlayerFight;
            bool waiting = shownMenu && menu.GameMenu?.IsWaitActive == true;
            bool returning = false;
            if (talking || (shownMenu && !waiting))
            {
                _wasPaused = true;
            }
            else
            {
                returning = _wasPaused || _screenSeen;
                _wasPaused = false;
            }
            _screenSeen = false;
            bool fieldOpen = Looting.LootField.Instance?.FieldOpen == true;
            bool fieldJustClosed = _fieldWasOpen && !fieldOpen;
            _fieldWasOpen = fieldOpen;
            if (Due == null) return;
            _dueFor += dt;
            float waitMenusS = BattleSettings.AutoSaveWaitMenusS;
            float lateS = BattleSettings.AutoSaveCalmLateS;
            if (AutoSaveMoment.Now(waiting, returning, _dueFor, waitMenusS))
            {
                if (waitMenusS > 0f && !waiting) Log.Info($"save: autosave ({Due}) waited {_dueFor:F0} s for a wait menu; made at the world's return (autosave_wait_menus_s)");
                AutoSave(Due);
            }
            else if (lateS > 0f && (fieldJustClosed || _dueFor >= lateS))
            {
                // autosave_calm_late_s (D087): no menu came; a calm frame of the open world will do (asked only when it could save).
                bool calm = !fieldOpen && !talking && !shownMenu && Blocker() == null
                            && !(Campaign.Current?.SandBoxManager?.SandBoxSaveManager?.IsAutoSaveDisabled() ?? false);
                if (AutoSaveMoment.NowOrCalm(waiting, returning, _dueFor, waitMenusS, calm, fieldJustClosed, lateS))
                {
                    Log.Info($"save: autosave ({Due}) due {_dueFor:F0} s with no menu{(fieldJustClosed ? ", made as the field of bodies was brought in" : "")}; made at a calm frame (autosave_calm_late_s {lateS:F0})");
                    CalmSaves++;
                    AutoSave(Due);
                }
            }
        }

        private static bool _fieldWasOpen;

        public static bool AutoSave(string why)
        {
            if (Looting.LootField.Instance?.FieldOpen == true) return false;   // the field of bodies is open: Due is kept, made once it is stripped or left
            if (Blocker(allowWait: true) != null || (Campaign.Current?.SandBoxManager?.SandBoxSaveManager?.IsAutoSaveDisabled() ?? false)) return false;
            // Shown this frame; the save itself runs on the next ones (SaveHandler.SaveTick: PreSave, then Saving).
            InformationManager.DisplayMessage(new InformationMessage("Saving..."));
            if (CampaignOptions.IsIronmanMode)
            {
                Campaign.Current.SaveHandler.QuickSaveCurrentGame();   // ironman: the one save
            }
            else if (AutoTest.Enabled)
            {
                string name = $"cwe_test_auto{TestAutoSaves.Count + 1}_{System.Diagnostics.Process.GetCurrentProcess().Id}";
                TestAutoSaves.Add(name);
                Campaign.Current.SaveHandler.SaveAs(name);
            }
            else
            {
                Campaign.Current.SaveHandler.ForceAutoSave();   // the game's own autosave slots
            }
            AutoSaves++;
            LastAutoSave = why;
            Due = null;
            _dueFor = 0;
            _sinceLast = 0;
            _timer = 0;
            Log.Info($"save: autosave ({why}) at a pause -- menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            return true;
        }
    }
}
