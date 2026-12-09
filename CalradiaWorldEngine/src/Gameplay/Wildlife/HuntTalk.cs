using System;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>hunt_talk (audit 1201 item 13, THI-5; tools/design/NO_MENU_SWEEP.md 3.2): asking to join a hunt is a talk with the
    /// hunter, not a popup. His answer opens the talk: welcome, late (a beast is down: a share for carrying it), or refused (a lord's
    /// chase without leave). "I'll ride with you." joins.</summary>
    public static class HuntTalk
    {
        public static int Opened, Joins, LateShares;

        private static HuntJoinRules.Line _line;
        private static WildlifeLogic.HuntParty _hunt;

        public static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_hunt_open", "start", "cwe_hunt_reply", "{=!}{CWE_HUNT_LINE}", Opens, null, 1100);
            starter.AddPlayerLine("cwe_hunt_join", "cwe_hunt_reply", "cwe_hunt_joined", "{=!}I'll ride with you.", CanJoin, null);
            starter.AddPlayerLine("cwe_hunt_later", "cwe_hunt_reply", "close_window", "{=!}Another time.", CanJoin, null);
            starter.AddPlayerLine("cwe_hunt_bye", "cwe_hunt_reply", "close_window", "{=!}Then I'll leave you to it.", () => !CanJoin(), null);
            starter.AddDialogLine("cwe_hunt_joined", "cwe_hunt_joined", "close_window", "{=!}{CWE_HUNT_ACK}", SetAck, Joined);
        }

        private static bool CanJoin() => _line == HuntJoinRules.Line.Welcome || _line == HuntJoinRules.Line.Late;

        private static bool Opens()
        {
            _hunt = null;
            try
            {
                if (!BattleSettings.HuntTalk || !BattleSettings.AskHunt) return false;
                Agent a = Campaign.Current?.ConversationManager?.OneToOneConversationAgent as Agent;
                WildlifeLogic w = WildlifeLogic.Instance;
                WildlifeLogic.HuntParty h = w?.Hunt;
                if (a == null || h == null || h.State == WildlifeLogic.HuntState.Leave || !h.Hunters.Contains(a)) return false;
                _line = w.Answer(h, out string text);
                MBTextManager.SetTextVariable("CWE_HUNT_LINE", text);
                _hunt = h;
                Opened++;
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: the hunter's line failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private static bool SetAck()
        {
            MBTextManager.SetTextVariable("CWE_HUNT_ACK", _line == HuntJoinRules.Line.Late
                ? "Take it, then. We'll go on for one more before the light goes."
                : "Keep behind the dogs and keep quiet. We'll find you something.");
            return true;
        }

        private static void Joined()
        {
            WildlifeLogic w = WildlifeLogic.Instance;
            WildlifeLogic.HuntParty h = _hunt;
            if (w == null || h == null || h.Joined) return;
            bool late = _line == HuntJoinRules.Line.Late;
            w.Join(h, late);
            Joins++;
            if (late) LateShares++;
        }
    }
}
