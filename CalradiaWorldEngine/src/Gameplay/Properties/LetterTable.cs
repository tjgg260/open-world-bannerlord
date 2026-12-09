using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>
    /// The house's table and the hall's scribe (WISHLIST_SOCIETY_WAR section 2; battle_settings letters): your servant, at his table
    /// in your house, and your scribe in your hall take a letter -- "I'd like to write a letter" -- to
    /// <list type="bullet">
    /// <item>a hero of your clan leading a party: "come to me with all speed", "ride with me a while", or "meet me at" the
    /// settlement you are in (the party rides there; the rider comes back with the answer);</item>
    /// <item>a hero of your clan at home in a settlement (your spouse, a relative): "tell me how the house fares" -- the rider
    /// goes there and comes back with the hero's reply: the settlement, the children, up to two things it is saying
    /// (which you then know, from the letter).</item>
    /// </list>
    /// The riders and their cost are the courier system's (Knowledge/Couriers: a real party of two riders, interceptable;
    /// 20 denars and 1 for every 5 map units). Needs messengers (the Knowledge layer on).
    /// </summary>
    public static class LetterTable
    {
        private static Hero _to;
        private static string _answer = "";
        public static int Written { get; private set; }

        private static List<object> Recipients() =>
            Clan.PlayerClan.Heroes.Where(h => h.IsAlive && h != Hero.MainHero && !h.IsPrisoner &&
                                              ((h.PartyBelongedTo != null && h.PartyBelongedTo != MobileParty.MainParty && h.PartyBelongedTo.LeaderHero == h) ||
                                               (h.PartyBelongedTo == null && !h.IsChild && (h.CurrentSettlement ?? h.HomeSettlement) != null)))
                .Cast<object>().ToList();

        private static bool Can => BattleSettings.Letters && Couriers.On && Household.TalkingIs(HouseholdRole.Servant, HouseholdRole.Scribe);

        private static bool SetItem()
        {
            if (!(ConversationSentence.CurrentProcessedRepeatObject is Hero h)) return false;
            ConversationSentence.SelectedRepeatLine.SetTextVariable("CWE_LT_ITEM", $"{h.Name} ({Couriers.LetterCost(h)} denars)");
            return true;
        }

        private static bool Party => _to?.PartyBelongedTo != null;

        private static string Place => (Settlement.CurrentSettlement ?? Settlement.All.OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).First()).Name.ToString();

        internal static void AddDialogs(CampaignGameStarter s)
        {
            s.AddPlayerLine("cwe_lt_start", "cwe_household_options", "cwe_lt_who", "{=!}I'd like to write a letter.", () => Can && Recipients().Count > 0,
                () => ConversationSentence.SetObjectsToRepeatOver(Recipients(), 5), 400);
            s.AddDialogLine("cwe_lt_who_q", "cwe_lt_who", "cwe_lt_pick", "{=!}To whom shall it go?", null, null, 400);
            s.AddRepeatablePlayerLine("cwe_lt_item", "cwe_lt_pick", "cwe_lt_say", "{=!}{CWE_LT_ITEM}", "{=!}To someone else.", "cwe_lt_who",
                SetItem, () => _to = ConversationSentence.SelectedRepeatObject as Hero, 400);
            s.AddPlayerLine("cwe_lt_never", "cwe_lt_pick", "cwe_household_options", "{=!}Never mind.", null, null, 400);
            s.AddDialogLine("cwe_lt_say_q", "cwe_lt_say", "cwe_lt_kind", "{=!}And what shall it say?", null, null, 400);
            s.AddPlayerLine("cwe_lt_come", "cwe_lt_kind", "cwe_lt_reply", "{=!}Come to me with all speed.", () => Party, () => Send("come"), 400);
            s.AddPlayerLine("cwe_lt_follow", "cwe_lt_kind", "cwe_lt_reply", "{=!}Join me, and ride with me a while.", () => Party, () => Send("follow"), 400);
            s.AddPlayerLine("cwe_lt_meet", "cwe_lt_kind", "cwe_lt_reply", "{=!}Meet me at {CWE_LT_PLACE}.",
                () => { if (!Party) return false; MBTextManager.SetTextVariable("CWE_LT_PLACE", Place); return true; }, () => Send("meet"), 400);
            s.AddPlayerLine("cwe_lt_home", "cwe_lt_kind", "cwe_lt_reply", "{=!}Tell me how the house fares.", () => !Party, () => Send("home"), 400);
            s.AddPlayerLine("cwe_lt_never2", "cwe_lt_kind", "cwe_household_options", "{=!}Never mind.", null, null, 400);
            s.AddDialogLine("cwe_lt_reply_line", "cwe_lt_reply", "cwe_household_options", "{=!}{CWE_LT_ANSWER}", () => { MBTextManager.SetTextVariable("CWE_LT_ANSWER", _answer); return true; }, null, 400);
        }

        private static void Send(string kind)
        {
            string why = "";
            Couriers.Errand e = _to == null ? null : Couriers.SendLetter(_to, kind, out why);
            if (e != null) Written++;
            _answer = e != null ? "It will go out with the next rider." : $"It cannot be sent: {why}.";
            Log.Info($"properties: a letter ({kind}) to {_to?.Name}: {(e != null ? "sent" : "refused: " + why)}");
        }
    }
}
