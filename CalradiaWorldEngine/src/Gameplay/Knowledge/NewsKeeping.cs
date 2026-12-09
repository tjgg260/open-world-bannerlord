using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// The player's own record of the news (WISHLIST_SOCIETY_WAR 1b, 1c; battle_settings quickinfo_news, news_page).
    /// <list type="bullet">
    /// <item><b>quickinfo_news</b>: native's quick-information banners (a companion's death, a ransom paid, a decision of the council,
    /// the party starving...) are still shown as they are -- nothing is patched or swallowed. They are only listened to, through
    /// MBInformationManager.FiringQuickInformation (the engine's own event), and each is entered in the player's journal as a fact
    /// with the source "a notice", once in ten game minutes for the same words, so what flashed past can be read again.</item>
    /// <item><b>news_page</b>: the key (news_key, Delete) opens the journal as a native multi-selection list: the newest
    /// <see cref="Lines"/> things the player knows, each with its age and who told them (on hover), crier and rider and
    /// notice and talk alike. For reading; nothing is chosen.</item>
    /// </list>
    /// </summary>
    public static class QuickNews
    {
        private static bool _hooked;
        private static readonly Dictionary<string, double> Seen = new Dictionary<string, double>();
        public static int Kept { get; private set; }

        /// <summary>Once for the process: listens to native's quick-information event (idempotent).</summary>
        public static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            MBInformationManager.FiringQuickInformation += OnQuick;
        }

        private static void OnQuick(string text, int extraTimeInMs, BasicCharacterObject announcer, Equipment equipment, string sound)
        {
            try
            {
                if (!BattleSettings.QuickInfoNews || !KnowledgeBehavior.Active || string.IsNullOrWhiteSpace(text) || text.Length < 8 || announcer != null) return;   // (a voiced line is talk, not a notice)
                KnowledgeBehavior k = KnowledgeBehavior.Instance;
                if (k == null || Campaign.Current == null || MobileParty.MainParty == null) return;
                double now = CampaignTime.Now.ToHours;
                if (Seen.TryGetValue(text, out double was) && now - was < 10.0 / 60.0) return;
                if (Seen.Count > 200) Seen.Clear();
                Seen[text] = now;
                Vec2 at = MobileParty.MainParty.Position.ToVec2();
                var f = new Fact { Kind = FactKind.Other, Importance = Importance.Local, Truth = Truth.True, Text = text.Trim(), AboutPlayer = true, X = at.x, Y = at.y,
                                   Settlement = LogFacts.Nearest(at)?.StringId };
                k.PlayerLearn(k.AddPrivate(f), "a notice");
                Kept++;
            }
            catch (Exception e) { Log.Info($"news: a quick notice not kept: {e.GetType().Name}: {e.Message}"); }
        }
    }

    /// <summary>The journal as a list to read (news_page): see <see cref="QuickNews"/>.</summary>
    public class NewsPage : MissionLogic
    {
        public const int Lines = 30;

        private InputKey _key = InputKey.Invalid;
        private bool _keyed;

        public static NewsPage Instance => Mission.Current?.GetMissionBehavior<NewsPage>();
        public static int Opened { get; private set; }
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.NewsPage || Mission.MainAgent == null || Campaign.Current == null) return;
            if (!_keyed)
            {
                _keyed = true;
                _key = Enum.TryParse(BattleSettings.NewsKey.Trim(), true, out InputKey k) ? k : InputKey.Invalid;
            }
            if (_key == InputKey.Invalid || !Input.IsKeyPressed(_key)) return;
            try { Open(); }
            catch (Exception e) { Log.Info($"news page: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>The journal now (tests call it): the lines, newest first.</summary>
        public static List<Fact> Journal()
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) return new List<Fact>();
            return k.Facts.Where(f => f.PlayerKnows && !string.IsNullOrWhiteSpace(f.Text)).OrderByDescending(f => f.PlayerHeard).Take(Lines).ToList();
        }

        private void Open()
        {
            if (Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation || Context.OpenWorldCampaignContext.InPlayerFight ||
                Campaign.Current.ConversationManager.IsConversationInProgress || InformationManager.IsAnyInquiryActive() ||
                Campaign.Current.CurrentMenuContext != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)) return;
            List<Fact> facts = Journal();
            if (facts.Count == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage("You have heard no news worth writing down."));
                return;
            }
            var items = new List<InquiryElement>();
            for (int i = 0; i < facts.Count; i++)
            {
                Fact f = facts[i];
                string text = f.Text.Length > 150 ? f.Text.Substring(0, 147) + "..." : f.Text;
                string hint = $"{PlayerNews.Age(f)}" + (string.IsNullOrEmpty(f.PlayerSource) ? "" : $", from {f.PlayerSource}") + (f.Truth != Truth.True ? " (a rumour)" : "");
                items.Add(new InquiryElement(i, text, null, true, hint));
            }
            Opened++;
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData("The news you have", "What you know of the realm, newest first: hover for when and from whom.", items, true, 0, 1,
                GameTexts.FindText("str_done").ToString(), GameTexts.FindText("str_cancel").ToString(), chosen => { }, null), true);
        }
    }
}
