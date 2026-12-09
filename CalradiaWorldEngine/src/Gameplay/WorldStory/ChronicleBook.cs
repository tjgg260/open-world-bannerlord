using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// The campaign's history as a book to read: the key (world_story_book_key) in the world, or "Read the chronicle" in the camp menu for a pad.
    /// It shows what the player has heard, and what has become common knowledge with time; what happened last week on the far side of the map is
    /// not in it yet. A native list, oldest of the page first, hover for when and from whom; older pages through the button.
    /// </summary>
    public class ChronicleBook : MissionLogic
    {
        public const int PageLines = 30;
        /// <summary>News this old is common knowledge, heard of or not (days): the realm's and the region's.</summary>
        public const double RealmKnownDays = 21, RegionKnownDays = 63;

        private InputKey _key = InputKey.Invalid;
        private bool _keyed;

        public static int Opened { get; private set; }
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!WorldStoryBehavior.On || Mission.MainAgent == null || Campaign.Current == null) return;
            if (!_keyed)
            {
                _keyed = true;
                _key = Enum.TryParse(BattleSettings.WorldStoryBookKey.Trim(), true, out InputKey k) ? k : InputKey.Invalid;
            }
            if (_key == InputKey.Invalid || !Input.IsKeyPressed(_key)) return;
            if (Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation || Context.OpenWorldCampaignContext.InPlayerFight ||
                Campaign.Current.ConversationManager.IsConversationInProgress || InformationManager.IsAnyInquiryActive() ||
                Campaign.Current.CurrentMenuContext != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)) return;
            try { Open(0); }
            catch (Exception e) { Log.Info($"chronicle book: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>"Read the chronicle" in the camp.</summary>
        internal static void AddMenu(CampaignGameStarter starter)
        {
            starter.AddGameMenuOption(Pacing.CampRest.CampMenu, "cwe_camp_chronicle", "{=cwe_ws_book_menu}Read the chronicle",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Default;
                    return WorldStoryBehavior.On;
                },
                args =>
                {
                    try { Open(0); }
                    catch (Exception e) { Log.Info($"chronicle book: {e.GetType().Name}: {e.Message}"); }
                });
        }

        /// <summary>What the player can read now, oldest first.</summary>
        internal static List<ChronicleEntry> Known(StoryData d)
        {
            double now = CampaignTime.Now.ToHours;
            return d.Entries.Where(x => x.Heard || now - x.Hours > (x.Weight >= 2 ? RealmKnownDays : RegionKnownDays) * 24).ToList();
        }

        internal static void Open(int page)
        {
            StoryData d = WorldStoryBehavior.Instance?.Data;
            if (d == null) return;
            List<ChronicleEntry> known = Known(d);
            if (known.Count == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage(Chronicle.T("{=cwe_ws_book_empty}Nothing written yet: you have heard nothing worth keeping.")));
                return;
            }
            int end = Math.Max(0, known.Count - page * PageLines), start = Math.Max(0, end - PageLines);
            var items = new List<InquiryElement>();
            for (int i = start; i < end; i++)
            {
                ChronicleEntry e = known[i];
                string hint = Chronicle.Date(e.Hours) + (e.Heard && !string.IsNullOrEmpty(e.HeardFrom) ? ". " + Chronicle.T("{=cwe_ws_book_from}You had it from {FROM}.", ("FROM", e.HeardFrom)) : "");
                items.Add(new InquiryElement(i, Clip(e.Text), null, true, hint));
            }
            bool older = start > 0;
            Opened++;
            string title = Chronicle.T("{=cwe_ws_book_title}The chronicle of the campaign");
            string blurb = Chronicle.T("{=cwe_ws_book_blurb}What you know of these years, as you heard it. Hover over a line for when, and from whom.");
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(title, blurb, items, true, 0, 1,
                GameTexts.FindText("str_done").ToString(), older ? Chronicle.T("{=cwe_ws_book_older}Earlier years") : GameTexts.FindText("str_cancel").ToString(),
                chosen => { }, older ? (chosen => Open(page + 1)) : (Action<List<InquiryElement>>)null), true);
        }

        private static string Clip(string text) => text.Length > 170 ? text.Substring(0, 167) + "..." : text;
    }
}
