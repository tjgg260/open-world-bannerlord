using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>board_talk (audit 1201 item 13, THI-4; tools/design/NO_MENU_SWEEP.md 3.3): the notice board is read to the player by
    /// someone standing by it, as a talk, never a popup. Each notice or place sheet is one line the player can ask about; asking
    /// takes it down (the map pin and the chime as before). Nobody within 25 m: the player reads the sheets himself, as plain lines in
    /// the message log, and takes none down.</summary>
    public static class BoardTalk
    {
        public static int Talks, Taken, ReadAlone;
        public static string LastReader = "";

        private static Agent _reader;
        private static Settlement _town;
        private static readonly List<IssueBase> _notices = new List<IssueBase>();
        private static readonly List<Logic.PlaceLead> _sheets = new List<Logic.PlaceLead>();
        private static readonly List<string> _news = new List<string>();
        private static string _held;
        private static int _picked = -1;
        private static float _readAt = -100f;
        private static readonly List<BoardTalkRules.Candidate> Candidates = new List<BoardTalkRules.Candidate>(32);
        private static readonly List<Agent> CandidateAgents = new List<Agent>(32);

        /// <summary>The board was used: a reader talks, or the player reads alone. Returns false when board_talk is off.</summary>
        internal static bool Read(NoticeBoards board, Vec3 at, List<IssueBase> notices, List<string> news, List<Logic.PlaceLead> sheets, string held)
        {
            if (!BattleSettings.BoardTalk || board?.Town == null) return false;
            Mission m = Mission.Current;
            Agent me = m?.MainAgent;
            if (m == null || me == null) return false;
            Agent reader = Pick(m, me, at);
            if (reader != null && Conversation.OpenWorldConversations.Instance != null)
            {
                _town = board.Town;
                _reader = reader;
                _notices.Clear(); _notices.AddRange(notices);
                _sheets.Clear(); _sheets.AddRange(sheets);
                _news.Clear(); _news.AddRange(news);
                _held = held;
                _readAt = m.CurrentTime;
                if (Conversation.OpenWorldConversations.Instance.StartTalk(reader))
                {
                    LastReader = reader.Name;
                    Log.Info($"notice boards: {board.Town.Name}: {reader.Name} reads the board ({notices.Count} notices, {sheets.Count} sheets, {news.Count} news)");
                    return true;
                }
                _reader = null;
            }
            // No one to read it: the player reads it alone, a line each in the log.
            ReadAlone++;
            int k = 0;
            foreach (IssueBase i in notices) { if (k++ >= BoardTalkRules.MaxLines) break; InformationManager.DisplayMessage(new InformationMessage(NoticeBoards.Voice(i, board.Town))); }
            foreach (string n in news) InformationManager.DisplayMessage(new InformationMessage(n));
            foreach (Logic.PlaceLead l in sheets) { if (k++ >= BoardTalkRules.MaxLines) break; InformationManager.DisplayMessage(new InformationMessage(Logic.PlaceRumours.Sheet(l))); }
            if (held != null) InformationManager.DisplayMessage(new InformationMessage(held));
            InformationManager.DisplayMessage(new InformationMessage("The hand is cramped and the ink faded. Find someone to read you the details."));
            Log.Info($"notice boards: {board.Town.Name}: no one within {BoardTalkRules.ReachMetres:F0} m to read it -- read alone ({notices.Count} notices, {sheets.Count} sheets)");
            return true;
        }

        private static Agent Pick(Mission m, Agent me, Vec3 at)
        {
            Candidates.Clear();
            CandidateAgents.Clear();
            if (Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return null;
            People.SettlementPeople people = People.SettlementPeople.Instance;
            foreach (Agent a in m.Agents)
            {
                if (!a.IsActive() || !a.IsHuman || a == me) continue;
                float d = (a.Position - at).Length;
                if (d > BoardTalkRules.ReachMetres) continue;
                CharacterObject c = a.Character as CharacterObject;
                Candidates.Add(new BoardTalkRules.Candidate
                {
                    Distance = d,
                    Hostile = a.IsEnemyOf(me),
                    Child = a.Age < 16f,
                    Mounted = a.HasMount,
                    TownPerson = people?.Of(a) != null,
                    Guard = c != null && (c.Occupation == Occupation.Guard || c.Occupation == Occupation.PrisonGuard),
                });
                CandidateAgents.Add(a);
            }
            int i = BoardTalkRules.PickReader(Candidates, Candidates.Count);
            return i >= 0 ? CandidateAgents[i] : null;
        }

        public static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_board_open", "start", "cwe_board_list", "{=!}{CWE_BOARD_OPEN}", Opens, null, 1100);
            for (int k = 0; k < BoardTalkRules.MaxLines; k++)
            {
                int slot = k;
                starter.AddPlayerLine("cwe_board_ask_" + k, "cwe_board_list", "cwe_board_answer", "{=!}{CWE_BOARD_OPT_" + k + "}", () => Offered(slot), () => _picked = slot);
            }
            starter.AddPlayerLine("cwe_board_bye", "cwe_board_list", "close_window", "{=!}That's all, thanks.", null, Done);
            starter.AddDialogLine("cwe_board_answer", "cwe_board_answer", "cwe_board_list", "{=!}{CWE_BOARD_ANSWER}", Answer, TakeDown);
        }

        private static bool Opens()
        {
            try
            {
                if (!BattleSettings.BoardTalk || _reader == null) return false;
                if (Mission.Current == null || Mission.Current.CurrentTime - _readAt > 5f) { _reader = null; return false; }   // (only the talk the board began)
                if (Campaign.Current?.ConversationManager?.OneToOneConversationAgent as Agent != _reader) return false;
                int sheets = _notices.Count + _sheets.Count;
                string open = sheets == 0 && _news.Count == 0 ? "There's nothing up worth the reading. Old nail holes, mostly."
                    : $"Can't make out the hand? I'll read them for you. {(sheets == 0 ? "No work pinned up" : sheets == 1 ? "One sheet asks for someone" : $"{sheets} sheets ask for someone")}.";
                if (_news.Count > 0) open += " And the news: " + string.Join(" ", _news);
                if (_held != null) open += " " + _held;
                MBTextManager.SetTextVariable("CWE_BOARD_OPEN", open);
                SetOptions();
                Talks++;
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"notice boards: the reader's line failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private static void SetOptions()
        {
            BoardTalkRules.Offered(_notices.Count, _sheets.Count, out int n, out int s);
            for (int k = 0; k < BoardTalkRules.MaxLines; k++)
            {
                string t = k < n ? $"What's this one: {_notices[k].Title}?" : k < n + s ? $"And this: {Logic.PlaceRumours.Sheet(_sheets[k - n])}" : "";
                MBTextManager.SetTextVariable("CWE_BOARD_OPT_" + k, t);
            }
        }

        private static bool Offered(int slot)
        {
            if (_reader == null) return false;
            BoardTalkRules.Offered(_notices.Count, _sheets.Count, out int n, out int s);
            return slot < n + s;
        }

        private static bool Answer()
        {
            BoardTalkRules.Offered(_notices.Count, _sheets.Count, out int n, out int s);
            string a;
            if (_picked >= 0 && _picked < n) a = NoticeBoards.Voice(_notices[_picked], _town) + " Take it, if you want it. Mind you do the work.";
            else if (_picked >= n && _picked < n + s) a = $"{Logic.PlaceRumours.Sheet(_sheets[_picked - n])} I'll mark it for you.";
            else a = "That one's too faded to read.";
            MBTextManager.SetTextVariable("CWE_BOARD_ANSWER", a);
            return true;
        }

        private static void TakeDown()
        {
            NoticeBoards b = NoticeBoards.Instance;
            BoardTalkRules.Offered(_notices.Count, _sheets.Count, out int n, out int s);
            int k = _picked;
            _picked = -1;
            if (b == null || k < 0) return;
            if (k < n) { b.Choose(_notices[k]); _notices.RemoveAt(k); Taken++; }
            else if (k < n + s) { b.ChooseSheet(_sheets[k - n]); _sheets.RemoveAt(k - n); Taken++; }
            SetOptions();
        }

        private static void Done()
        {
            _reader = null;
            _picked = -1;
        }
    }
}
