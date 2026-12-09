using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Arena;
using HarmonyLib;
using SandBox.Missions.MissionLogics.Arena;
using SandBox.Tournaments.MissionLogics;
using SandBox.ViewModelCollection.Tournament;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:tournament (VC3): the start town's tournament in its own arena in the running world, the native way in --
        /// the arena master's "Sign me up", the join menu over the world, Join -- then the native brackets and view, a bet,
        /// one of the player's matches fought in the arena (the player's world agent standing aside meanwhile), the rest
        /// left to native simulation (Leave), and the world as it was. Then a practice fight from the arena master: the
        /// opponents, the end, the master's payout talk.
        /// </summary>
        /// <summary>The arena's master: an ArenaMaster agent, not the Contests herald (Gameplay/Alive/Contests spawns him as the
        /// culture's TournamentMaster too, on the field outside the gate: the test talked to him, build 67's ring run), the one
        /// nearest the arena's entry when the arena is known.</summary>
        private Agent ArenaMasterOf(Interiors.InteriorInfo arena)
        {
            Agent herald = Alive.Contests.Instance?.Herald;
            var masters = _world.Agents.Where(a => a.IsActive() && a != herald && a.Character is CharacterObject c && c.Occupation == Occupation.ArenaMaster);
            return arena == null ? masters.FirstOrDefault() : masters.OrderBy(a => (a.Position - arena.Entry).LengthSquared).FirstOrDefault();
        }

        private IEnumerable<float> TournamentAndPractice()
        {
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            ArenaPocket pocket = ArenaPocket.Instance;
            PocketTournament host = PocketTournament.Instance;
            Check(pocket != null && host != null && _world.GetMissionBehavior<ArenaPracticeFightMissionController>() is ArenaPractice,
                  $"the arena behaviours are in the world (pocket {pocket != null}, tournament host {host != null}, practice controller {_world.GetMissionBehavior<ArenaPracticeFightMissionController>()?.GetType().Name ?? "MISSING"})");
            if (pocket == null || host == null) yield break;
            GoHome();
            yield return 2f;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            // A tournament on in the town (this test game only).
            ITournamentManager tm = Campaign.Current.TournamentManager;
            TournamentGame game = tm.GetTournamentGame(town.Town);
            if (game == null)
            {
                game = new FightTournamentGame(town.Town);
                tm.AddTournament(game);
                Record($"  a tournament announced in {town.Name} for the test");
            }
            // Into the town (the native visit) and its arena.
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Agent me = _world.MainAgent;
            if (presence != null && centre.IsValid)
            {
                me.TeleportToPosition(Ground(centre));
                for (int i = 0; i < 20 && presence.Inside == null; i++) yield return 0.5f;
            }
            Check(Settlement.CurrentSettlement == town, $"in {town.Name} (Settlement.CurrentSettlement {Settlement.CurrentSettlement?.Name})");
            // On foot (doors refuse riders), then in; the arena streams in first (it can take a minute here).
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;   // (the real dismount: never a faded horse)
            var entered = InteriorsApi.Enter(town.StringId, "arena");
            Record($"  entering the arena: {entered}");
            for (int i = 0; i < 240 && ArenaPocket.ArenaOf(town.StringId) == null; i++)
            {
                if (i % 100 == 99) Record($"  entering the arena again: {InteriorsApi.Enter(town.StringId, "arena")}");   // (a pending entry gives up after 60 s)
                yield return 0.5f;
            }
            var arena = ArenaPocket.ArenaOf(town.StringId);
            Check(arena != null, $"in {town.Name}'s arena (pocket {(arena != null ? arena.Scene : "not entered")})");
            if (arena == null) yield break;
            var all = ArenaPocket.Entities(arena).ToList();
            Func<string, int> tagged = t => all.Count(e => e.HasTag(t));
            Record($"  the arena: {all.Count} entities; arena_set {tagged("arena_set")}, tournament_fight {tagged("tournament_fight")}, tournament_practice {tagged("tournament_practice")}, " +
                   $"sp_arena {tagged("sp_arena")}, sp_arena_1..4 {tagged("sp_arena_1") + tagged("sp_arena_2") + tagged("sp_arena_3") + tagged("sp_arena_4")}, " +
                   $"sp_arena_respawn {tagged("sp_arena_respawn")}, camera_instance {tagged("camera_instance")}, sp_player_near_arena_master {tagged("sp_player_near_arena_master")}");
            yield return 3f;
            Agent master = ArenaMasterOf(arena);
            Check(master != null, $"the arena master is in the arena ({master?.Name})");
            me = _world.MainAgent;
            Agent worldMe = me;
            Team playerTeam = _world.PlayerTeam;
            int gold0 = Hero.MainHero.Gold;

            // 1. The native way in: "Sign me up for the tournament", then the join menu over the world, then Join.
            bool joinedByMenu = false;
            if (master != null)
            {
                me.TeleportToPosition(master.Position + (me.Position - master.Position).NormalizedCopy() * 1.8f);
                yield return 0.5f;
                Conversation.OpenWorldConversations.Instance?.StartTalk(master);
                yield return 1f;
                foreach (float w in DriveTalk("arena master", "arena_master_sign_up_tournament")) yield return w;
                for (int i = 0; i < 6 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "menu_town_tournament_join"; i++) yield return 0.5f;
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                Check(menu?.GameMenu?.StringId == "menu_town_tournament_join", $"after \"Sign me up\" the join menu is over the world (menu {menu?.GameMenu?.StringId ?? "none"})");
                if (menu?.GameMenu?.StringId == "menu_town_tournament_join")
                {
                    int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                    int join = Enumerable.Range(0, n).FirstOrDefault(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString == "mno_tournament_event_1");
                    Record($"  join menu: {string.Join(" | ", Enumerable.Range(0, n).Select(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString))}");
                    menu.InvokeConsequence(join);
                    joinedByMenu = true;
                }
            }
            if (!joinedByMenu)
            {
                Record("  (joined directly: PrepareForTournamentGame, as the join menu does)");
                game.PrepareForTournamentGame(true);
                tm.OnPlayerJoinTournament(game.GetType(), town);
            }
            for (int i = 0; i < 60 && host.Behavior == null; i++) yield return 0.5f;
            TournamentBehavior behavior = host.Behavior;
            PocketTournamentFight fight = host.Fight;
            Check(behavior != null && fight != null && _world.GetMissionBehavior<TournamentBehavior>() == behavior,
                  $"the tournament runs in the world: native TournamentBehavior {(behavior != null ? "in" : "MISSING")}, {behavior?.Rounds.Length ?? 0} rounds, " +
                  $"{behavior?.CurrentRound.Matches.Length ?? 0} matches in the first, {fight?.SpawnPointCount ?? 0} spawn points, no loading screen (state {Game.Current.GameStateManager.ActiveState.GetType().Name})");
            if (behavior == null) yield break;
            Check(host.View != null, $"the native tournament view is up ({host.View?.GetType().Name ?? "MISSING"})");
            Check(tm.GetTournamentGame(town.Town) == null, "the town's tournament is taken by the player joining (native OnPlayerJoinTournament)");
            // A bet.
            int bet = Math.Min(Math.Min(50, Hero.MainHero.Gold), behavior.GetMaximumBet());
            int goldBefore = Hero.MainHero.Gold;
            if (bet > 0 && behavior.BetOdd > 0f) behavior.PlaceABet(bet);
            Record($"  bet {bet} at odds {behavior.BetOdd}: gold {goldBefore} -> {Hero.MainHero.Gold}, expected {behavior.OverallExpectedDenars}");

            // 2. Matches until the player's: others skipped (the view's Skip); the player's fought in the arena.
            bool fought = false;
            for (int guard = 0; guard < 20 && behavior.CurrentMatch != null && !fought; guard++)
            {
                TournamentMatch m = behavior.CurrentMatch;
                if (m.State == TournamentMatch.MatchState.Started) { Fail("a match is still on after its wait"); break; }
                if (!m.IsPlayerParticipating())
                {
                    behavior.SkipMatch();
                    yield return 0.2f;
                    continue;
                }
                behavior.StartMatch();   // the view's Join
                yield return 1.5f;
                Agent body = _world.MainAgent;
                int participants = m.Participants.Count();
                Check(fight.Agents.Count >= participants - 1 && body != null && body != worldMe && fight.Agents.Contains(body) && pocket.Stashed == worldMe,
                      $"the player's match is on in the arena: {fight.Agents.Count} of {participants} fighting, the player in an arena body ({(body != worldMe ? "yes" : "NO")}), " +
                      $"the world agent standing aside ({(pocket.Stashed == worldMe ? "yes" : "NO")})");
                Check(_world.PlayerTeam == playerTeam && fight.Agents.All(a => pocket.Teams.Contains(a.Team)),
                      $"the world's player team untouched, the fighters on the arena teams ({string.Join(", ", fight.Agents.Select(a => a.Team?.TeamIndex).Distinct())})");
                if (body != null)
                {
                    body.Controller = AgentControllerType.AI;   // the player fights on their own
                    body.SetWatchState(Agent.WatchState.Alarmed);
                    body.SetAutomaticTargetSelection(true);
                }
                int fought0 = fight.MatchesFought;
                for (int i = 0; i < 360 && behavior.LastMatch != m; i++) yield return 0.5f;
                fought = behavior.LastMatch == m;
                Check(fought, $"the match ended ({m.State}): winners {string.Join(", ", m.Winners.Select(p => p.Character.Name))}");
                yield return 1f;
                Check(_world.MainAgent == worldMe && worldMe.IsActive() && worldMe.Controller == AgentControllerType.Player && pocket.Stashed == null && fight.Agents.Count == 0,
                      $"after the match the player's world agent is back in control (main agent {(_world.MainAgent == worldMe ? "the world one" : _world.MainAgent == null ? "none" : "ANOTHER")}), the arena cleared ({fight.Agents.Count} left)");
            }
            Check(fought, "the player fought a match");

            // 3. Leave: the rest decided natively, the tournament closes in place.
            object vm = host.View == null ? null : AccessTools.Field(host.View.GetType(), "_dataSource")?.GetValue(host.View);
            if (vm is TournamentVM tvm) AccessTools.Method(typeof(TournamentVM), "EndTournamentMission").Invoke(tvm, null);
            else host.RequestClose("test: leave");
            int closed0 = host.Closed;
            for (int i = 0; i < 20 && PocketTournament.Running; i++) yield return 0.5f;
            Check(!PocketTournament.Running && _world.GetMissionBehavior<TournamentBehavior>() == null && _world.GetMissionBehavior<PocketTournamentFight>() == null,
                  $"left: the tournament closed in place ({host.LastClose}), its behaviours gone");
            Check(_world.MainAgent == worldMe && worldMe.Controller == AgentControllerType.Player && _world.Mode != MissionMode.Battle && _world.Mode != MissionMode.Tournament,
                  $"the world as it was: the player's own agent in control, mission mode {_world.Mode}");
            Record($"  gold {gold0} -> {Hero.MainHero.Gold}; leaderboard {string.Join(", ", tm.GetLeaderboard().Take(3).Select(kv => $"{kv.Key.Name} {kv.Value}"))}");
            Check(WorldRunning(), "world running");

            // 4. Practice: "I'd like to participate in a practice fight" -- the native line starts it (StartPlayerPractice).
            ArenaPractice practice = ArenaPractice.Instance;
            master = ArenaMasterOf(arena);
            if (practice != null && master != null)
            {
                me = _world.MainAgent;
                me.TeleportToPosition(master.Position + (me.Position - master.Position).NormalizedCopy() * 1.8f);
                yield return 0.5f;
                Conversation.OpenWorldConversations.Instance?.StartTalk(master);
                yield return 1f;
                foreach (float w in DriveTalk("arena master", "arena_master_ask_for_practice_fight_fight", "arena_master_enter_practice_fight_confirm", "arena_join_fight")) yield return w;
                for (int i = 0; i < 6 && !practice.Active; i++) yield return 0.5f;
                if (!practice.Active)
                {
                    Record("  (the talk did not start it: StartPlayerPractice called as the line does)");
                    _world.SetMissionMode(MissionMode.Battle, false);
                    practice.StartPlayerPractice();
                    yield return 1f;
                }
                Check(practice.Active && practice.Spawned >= 3 && practice.Body != null && _world.MainAgent == practice.Body,
                      $"a practice fight in the arena: {practice.Spawned} opponents spawned, the player in an arena body ({(practice.Body != null && _world.MainAgent == practice.Body ? "yes" : "NO")})");
                if (practice.Body != null)
                {
                    practice.Body.Controller = AgentControllerType.AI;
                    practice.Body.SetWatchState(Agent.WatchState.Alarmed);
                    practice.Body.SetAutomaticTargetSelection(true);
                }
                for (int i = 0; i < 90 && practice.Active; i++) yield return 0.5f;
                if (practice.Active && practice.Body != null && practice.Body.IsActive())
                {
                    Record($"  after 45 s ({practice.Beaten} beaten) the player is knocked down (a cheat blow) to end it");
                    _world.KillAgentCheat(practice.Body);
                }
                for (int i = 0; i < 20 && practice.Active; i++) yield return 0.5f;
                Check(!practice.Active, $"the practice is over: {practice.Beaten} beaten (the master's post-fight line reads and clears AfterPractice as the talk opens)");
                yield return 1f;
                bool talking = Campaign.Current.ConversationManager.IsConversationInProgress;
                Check(talking, "the arena master talks after the practice (the payout lines)");
                if (talking) foreach (float w in DriveConversation("arena master, after")) yield return w;
                Check(!practice.AfterPractice, "the master's post-fight line ran (it clears AfterPractice and pays)");
                Check(_world.MainAgent == worldMe && worldMe.Controller == AgentControllerType.Player && pocket.Stashed == null, "the player's own agent back in control after the practice");
            }
            else Fail($"no practice (controller {practice != null}, master {master != null})");
            InteriorsApi.Exit();
            yield return 2f;
            Check(WorldRunning(), "world running");
        }

        /// <summary>A conversation driven towards given option ids (in order of preference), else onward, else out.</summary>
        private IEnumerable<float> DriveTalk(string tag, params string[] prefer)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            var picked = new HashSet<string>();
            for (int step = 0; step < 30 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count > 0)
                {
                    int pick = -1;
                    foreach (string id in prefer)
                    {
                        pick = options.FindIndex(o => o.Id == id && o.IsClickable);
                        if (pick >= 0) break;
                    }
                    // Onward: an option not taken yet (the master's questions loop back to the same list).
                    if (pick < 0) pick = options.FindIndex(o => o.IsClickable && o.Id != null && !picked.Contains(o.Id) && !o.Id.Contains("leave") && !o.Id.Contains("nevermind") && !o.Id.Contains("goodbye"));
                    if (pick < 0) pick = options.FindIndex(o => o.IsClickable && o.Id != null && !picked.Contains(o.Id));
                    if (pick < 0) pick = options.Count - 1;
                    Record($"  [{tag}] options: {string.Join(" | ", options.Select(o => o.Id))} -> {options[pick].Id}");
                    if (options[pick].Id != null) picked.Add(options[pick].Id);
                    cm.DoOption(pick);
                }
                else cm.ContinueConversation();
                yield return 0.7f;
            }
            if (cm.IsConversationInProgress)
            {
                Record($"  [{tag}] still talking after 30 steps; ended by hand");
                cm.EndConversation();
                yield return 1f;
            }
        }
    }
}
