# Tournaments XPanded, Arena Overhaul Redux and More Arena Events in our world (workstream 8, design)

Owner: siege-works-2 (12-06). Plan: `MOD_COMPAT_PLAN.md` item 8. Code goes in `Gameplay/Compat/Tournaments/`, one switch
`compat_tournaments` (ON), inert unless one of the three mods is loaded. Read from the installed DLLs (Cecil and ILSpy, no mod code run):
Tournaments XPanded v1.4.1, Arena Overhaul Redux v1.5.7, More Arena Events. Nothing of theirs is edited or shipped; credits in the README.

**Player moment.** A herald in the square of Sargot reads: "A grand tournament at Epicrotea, three days from now, prize a silvered
helm." The notice board says the same, and a rider on the road knows it. At Epicrotea the lists stand on the field outside the gate, the
herald's crowd round the rail, the town fuller each hour. I walk into the arena; the brackets, the prize, the odds and the leaderboard
are the mods' own, and the stands are full.

**Pillars:** land with a story, people with routines, systems shown in the world. **Milestone:** after the world build; blocks nothing.

## What the mods do, and what our world does to it

Our `PocketTournament` runs the native `TournamentBehavior` in the town's arena pocket (our port of the fight controller), and our
`ArenaPractice` replaces native's practice controller. Both were written for the native game. Found by reading:

| # | Mod | What breaks or is missing in our world | Evidence |
|---|---|---|---|
| 1 | TXP | **Its achievement and leaderboard observer is never attached.** TXP adds `TXPTournamentMissionController` only at mission start and only if the mission already holds a `TournamentBehavior`; ours is added later. | `SubModule.TryAttachTournamentAchievementObserver` |
| 2 | AOR | **Team tournaments run as plain brackets.** AOR opens them by patching `TournamentMissionStarter.OpenTournamentFightMission`; our prefix on `FightTournamentGame.OpenMission` returns first, so `TeamTournamentInfo.Current.IsStarted` is ignored and teams never form. | `MissionStarterOpenTournamentFightMissionPatch` |
| 3 | MAE, AOR | **The practice fight ignores their tuning.** `ArenaPractice` overrides `OnMissionTick`, `AfterStart`, `OnAgentRemoved` and `OnEndMissionRequest` without calling base, so MAE's transpilers (spawn interval, enemies alive, total opponents, first wave) and AOR's prefixes and rewards on those methods never run. Our constants are 6 alive and 30 in all. `GetParticipantCharacters` we do call, so MAE's dynamic opponents and AOR's roster apply. | `ArenaPractice.cs`; MAE `PracticeFight_*_Tuning`; AOR `ArenaPracticeFightMissionControllerPatch` |
| 4 | MAE | **"Train Party" and "Prisoner Tournament" cannot be reached.** They are options on the `town_arena` menu; our visits are physical and that menu is never shown. | `MoreArenaEventsBehavior.OnSessionLaunched` |
| 5 | AOR | **Grand Tournaments are announced by a map notification only.** `GrandTournamentGame` derives from `FightTournamentGame`, so our redirect already holds it in the pocket. But a kingdom's tournament announced with a UI notice is nothing in the world. | `GrandTournamentNotifier.NotifyAnnounced`, `GrandTournamentScheduler` |
| 6 | TXP, AOR | Prizes, odds, bets, renown, injuries, the leaderboard rules: Harmony on native tournament classes we reuse unchanged. **Work as they are.** | patch lists in the scan |

## The build (each part behind `compat_tournaments`, a sub-key where it can be turned off alone)

1. **Observer** (0.5 day). In `PocketTournament.TryBegin`, after the native behaviour is added: if TXP's assembly is loaded, call its own
   `TXPTournamentMissionController.ShouldAttach()`, `TXPManager.Instance.Initialize(behavior)` and add the controller, by type name through
   reflection, guarded; log what was attached. Closes #1.
2. **Team tournament** (phase 1 built; phase 2 on the wishlist, relay 12-06). A team tournament started while the pocket runs a plain
   bracket would be an inconsistent state. Phase 1 ends AOR's `TeamTournamentInfo` (its own `Finish()`), says so aloud ("This arena does not hold
   team tournaments yet: the lists are fought single") and runs the tournament as single bracket fights: the tournament is not lost (joining
   consumed it). Phase 2 is a port of AOR's `TeamTournamentBehavior` and team rounds to the pocket, as `PocketTournamentFight` is for native.
3. **Practice tuning** (built). `ArenaPractice` takes its numbers (alive at once, in all, how few left send the next, seconds between
   arrivals, first wave) from `TournamentCompat.ReadPractice`: AOR's own helpers (`GetActiveOpponentCount`, `GetTotalParticipantsCount`,
   `GetMinimumActiveOpponentCount`, `GetInitialParticipantsCount`) if AOR is loaded, else MAE's rule (as many opponents at once as stand on the
   player's side, one every 10 s, its total), else native's 6, 30, 2, 14 s. Numbers are made safe (`TournamentCompatRules.Sanitise`). Not done:
   AOR's `EnemyHitReward` and `OnAgentRemoved` patches (our payout is native's own line, after the fight); MAE's per-tick re-count of
   opponents as allies fall (fixed at the start).
4. **Their menu options go through the menu-as-talk adapter** (`claude/mod-menus-as-talk`, `mod_menu_talk.tsv`), not lines of ours. Checked:
   its table already holds both MAE rows (`mae_train_party`, `mae_prisoner_tournament`: menu `town_arena`, speaker arena, how `run`) and AOR's
   five (`town_arena_host_tournament`, `_nearby_tournaments`, `_enter_expansive_`, `_parry_`, `_team_practice_fight`), so the player meets one
   "other business" path. What it runs is MAE's own consequence. Ours is what happens next: "Train Party" sets MAE's flag and opens the arena;
   `ArenaPractice.Begin` takes the flag (`TournamentCompat.TakeTraining`), registers the controller as MAE's training controller, puts the
   party's heroes (at most five, fit ones) in the arena on the player's team, in their battle gear, and sizes the first wave as MAE does.
   "Prisoner Tournament" leads to MAE's own join menu (the adapter shows menus an option leads to) and then its `PrisonerFightTournamentGame`,
   a `FightTournamentGame` that our redirect already holds in the pocket; its freedom event is native's `TournamentFinished`, which the native
   behaviour still raises. AOR's parry, team and expansive practice modes run as a standard practice for now (wishlist). Closes #4.
5. **The heralds** (1 day). A new tournament, native or AOR's Grand one (postfix on `GrandTournamentNotifier.NotifyAnnounced`; for the
   rest a daily look at the towns holding one), becomes a `Proclamation` for the host realm's criers
   (`ProclamationsBehavior.Add`: read once in each town within a week), a line on its notice board (`NoticeBoards`), and a fact in the
   knowledge layer, so a rider or a tavern knows of it. The field outside the gate, the herald and the crowd already stand while
   `Town.HasTournament` (`Alive/Contests`); the crowd is larger on the tournament's last two days.
6. **Test words** (0.5 day): `tournament_compat` pins the switch, loads TXP, AOR and MAE, runs one pocket tournament and one practice, and checks
   the observer is attached, MAE's tuning numbers are the ones used, the announcement is read in a second town. `_off` must fail.

Cost: about 4.5 days with team phase 1 (6.5 with phase 2). One game-run pair. Frames: nothing per tick beyond the daily look.

## Risks

- **Reflection into other mods' internals** (private methods in MAE, types of TXP): by name, guarded, logged, off when the name is gone. Their
  versions change; `compat_tournaments=0` is the player's one line.
- **The stands.** The arena's own audience is the native scene's; what we add is the field outside the gate (rail, herald, crowd). Stands and
  awnings as props (KCD2's lists) are a later art piece, not built here.
- **Team tournaments** (#2) are the one part that could eat a week.
- **Prisoner tournaments** (MAE) free prisoners on a win: it must not strand them in our prisoner column (`prisoner_column`); checked in the word.

## Not checked

Everything above is read, not run. The hooks' behaviour in a game, the real private-method names in the installed MAE build beyond the ones
quoted, and AOR's grand tournament dates against our daily tick are not seen working.
