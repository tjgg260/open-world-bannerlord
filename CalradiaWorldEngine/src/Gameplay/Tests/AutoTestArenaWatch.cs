using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Arena;
using SandBox.Tournaments.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:arenawatch (vanilla completeness: watching a tournament, the leaderboard): the nearest friendly town's
        /// tournament (announced for the test if none); the arena master's "Watch the tournament" offered when he is there
        /// (else native's watch consequence called as the line does): the tournament held in the arena with the player
        /// watching, then left; his answer about the best fighters is native's leaderboard.
        /// </summary>
        private IEnumerable<float> ArenaWatchTest()
        {
            PocketTournament host = PocketTournament.Instance;
            Check(host != null && Campaign.Current.GetCampaignBehavior<ArenaTalk>() != null, $"tournament host {host != null}, arena talk behaviour {Campaign.Current.GetCampaignBehavior<ArenaTalk>() != null}");
            if (host == null) yield break;
            GoHome();
            yield return 2f;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            ITournamentManager tm = Campaign.Current.TournamentManager;
            if (tm.GetTournamentGame(town.Town) == null) tm.AddTournament(new FightTournamentGame(town.Town));
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            if (presence != null && centre.IsValid)
            {
                foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;
                _world.MainAgent.TeleportToPosition(Ground(centre));
                for (int i = 0; i < 20 && presence.Inside == null; i++) yield return 0.5f;
            }
            Check(Settlement.CurrentSettlement == town, $"in {town.Name} (Settlement.CurrentSettlement {Settlement.CurrentSettlement?.Name})");
            if (Settlement.CurrentSettlement != town) yield break;
            // (Not Settle: it closes the encounter, which is the visit -- native's watch then has no settlement: run 20261021_000724.)
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Campaign.Current.ConversationManager.EndConversation(); yield return 1f; }

            // The leaderboard, as the arena master answers it.
            string board = ArenaTalk.Board();
            Check(!string.IsNullOrEmpty(board), $"the leaderboard: \"{board}\" (native's {tm.GetLeaderboard().Count} entries)");

            // Watching: the master's line when he is in town, else the line's consequence.
            Agent master = ArenaMasterOf(null);
            bool viaTalk = false;
            if (master != null)
            {
                Agent me = _world.MainAgent;
                me.TeleportToPosition(master.Position + (me.Position - master.Position).NormalizedCopy() * 1.8f);
                yield return 0.5f;
                Conversation.OpenWorldConversations.Instance?.StartTalk(master);
                yield return 1f;
                foreach (float w in DriveTalk("arena master", "cwe_arena_watch")) yield return w;
                viaTalk = true;
            }
            else
            {
                Record("  (no arena master in town -- a Towns-lane cast gap: the watch line's consequence called as it does)");
                ArenaTalk.Watch(town);
            }
            for (int i = 0; i < 120 && host.Behavior == null; i++) yield return 0.5f;
            TournamentBehavior behavior = host.Behavior;
            Check(behavior != null && !behavior.IsPlayerParticipating, $"watching {(viaTalk ? "from the arena master's line" : "(the line's consequence)")}: the tournament in the arena, the player a spectator " +
                  $"(behaviour {(behavior != null ? "in" : "MISSING")}, participating {behavior?.IsPlayerParticipating}; watches {ArenaTalk.Watches})");
            if (behavior != null)
            {
                for (int guard = 0; guard < 3 && behavior.CurrentMatch != null; guard++) { behavior.StartMatch(); yield return 3f; }
                host.RequestClose("test: done watching");
                for (int i = 0; i < 20 && PocketTournament.Running; i++) yield return 0.5f;
                Check(!PocketTournament.Running && WorldRunning(), $"left the stands: closed ({host.LastClose}), world running {WorldRunning()}");
            }
            GoHome();
            yield return 2f;
        }
    }
}
