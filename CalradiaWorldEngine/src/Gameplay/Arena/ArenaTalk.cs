using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Arena
{
    /// <summary>
    /// The arena's two menu-only choices made physical (vanilla completeness), as the arena master's lines in the world:
    /// <list type="bullet">
    /// <item>"Watch the tournament" (native town_arena's mno_tournament_event_watch, with its WatchTournament access rule):
    /// when the talk ends, native's PrepareForTournamentGame(false) -- held in the town's arena by PocketTournament, the
    /// player a spectator -- and TournamentManager.OnPlayerWatchTournament;</item>
    /// <item>the leaderboard (native's "Leaderboard" pop-up): "Who are the best fighters in the arenas?" -- he names the
    /// top of native's TournamentManager.GetLeaderboard and where the player stands.</item>
    /// </list>
    /// Only in the open world; the native menus are untouched.
    /// </summary>
    public sealed class ArenaTalk : CampaignBehaviorBase
    {
        public static int Watches { get; private set; }
        public static string LastBoard { get; private set; } = "";

        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);

        public override void SyncData(IDataStore dataStore)
        {
        }

        private static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddPlayerLine("cwe_arena_watch", "arena_master_talk", "close_window", "{=6bQIRaIl}Watch the tournament", CanWatch,
                () => Campaign.Current.ConversationManager.ConversationEndOneShot += () => Watch(Settlement.CurrentSettlement), 95);
            starter.AddPlayerLine("cwe_arena_board", "arena_master_talk", "cwe_arena_board_answer", "{=!}Who are the best fighters in the arenas?",
                () => OpenWorldCampaignContext.Current != null, null, 94);
            starter.AddDialogLine("cwe_arena_board_answer", "cwe_arena_board_answer", "arena_master_talk", "{=!}{CWE_ARENA_BOARD}",
                () => { MBTextManager.SetTextVariable("CWE_ARENA_BOARD", Board()); return true; }, null);
        }

        private static bool CanWatch()
        {
            Settlement s = Settlement.CurrentSettlement;
            if (OpenWorldCampaignContext.Current == null || s?.Town == null || Campaign.Current.TournamentManager.GetTournamentGame(s.Town) == null) return false;
            bool can = Campaign.Current.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(s, SettlementAccessModel.SettlementAction.WatchTournament, out bool disabled, out _);
            return can && !disabled;
        }

        /// <summary>Native's watch consequence (tests call it too): the town's tournament, the player watching.</summary>
        public static bool Watch(Settlement s)
        {
            try
            {
                TournamentGame game = s?.Town == null ? null : Campaign.Current.TournamentManager.GetTournamentGame(s.Town);
                if (game == null) return false;
                game.PrepareForTournamentGame(false);
                Campaign.Current.TournamentManager.OnPlayerWatchTournament(game.GetType(), s);
                Watches++;
                Log.Info($"arena: the player watches {s.Name}'s tournament");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"arena: watching the tournament failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>The arena master's answer: native's leaderboard, the top five and the player's place.</summary>
        public static string Board()
        {
            var board = Campaign.Current.TournamentManager.GetLeaderboard();
            if (board == null || board.Count == 0) return LastBoard = "Nobody has won a tournament yet. The sands are waiting for a name.";
            var top = board.Take(5).Select(kv => $"{kv.Key.Name} ({kv.Value} {(kv.Value == 1 ? "win" : "wins")})").ToList();
            int mine = board.FindIndex(kv => kv.Key == Hero.MainHero);
            string you = mine < 0 ? "You haven't won one yet." : mine < 5 ? "You're among them, as you know." : $"You stand {mine + 1}th, with {board[mine].Value}.";
            return LastBoard = $"The best in Calradia: {string.Join(", ", top)}. {you}";
        }
    }
}
