# Handover: Vanilla completeness audit (2026-10-19)

## 1. Lane and goal
- **Lane:** the vanilla completeness audit. Everything a player can do in native Bannerlord + War Sails sandbox, checked
  in the open world and recorded in a works / broken / missing table. Then fix the broken and missing items, most often
  met first. This comes from the coordinator; it is GAMEPLAY_PLAN.md "Priority now: a fully working open world"
  (user, 2026-10-19): native Bannerlord must work in the world.
- **Not this lane:**
  - Controls (mounting, the L1 order menu, prompts and the use key, menus over the world and their keys, the world map)
    and phase0's integration follow-ups belong to **phase0** (local_adf86e66). Its follow-ups: raid reachability,
    KeepFightGoing endings, PartyAiGuard, the evening cast, the VC4 alley thugs, dismount fades. Send real prompt, key or
    menu bugs to phase0.
  - Native incidents made physical belong to the naval session (local_5860fab1): no more incident work here. Alive-world
    work is stopped (user priority).
- **User decisions that apply:**
  - Physical first: a native menu only for what has no physical form.
  - No teleports or loading screens in the world.
  - Harmony allowed.
  - Executions are shown (2026-10-18; done in alive-worklife).
  - Sandbox only.
- **Rules:**
  - Code only.
  - Tests go through the main checkout's `tools/run_autotest.ps1` (first come first served, arrival tickets), always
    `-Naval`, with your own module copy (`-Module CalradiaWorldEngineE1`). Never `Modules\CalradiaWorldEngine\bin`.
  - Unattended: close a crashed game yourself, never click its dialogs.
  - Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`, use LF, and add explicit paths only.
  - Don't merge to main (the coordinator and phase0 do). Push your branches.

## 2. Branches (origin)
| Branch | Tip | State |
|---|---|---|
| `claude/vanilla-audit` | b7524ec | **Not merged.** Cut from `claude/integration-features` a046c86. Holds the audit table (GAMEPLAY_PLAN.md section "Vanilla completeness audit"), PartyHail, JoinBattle, Harbour and the people probes. None of it has run in game yet. |
| `claude/alive-worklife` | dbab3d4 | In integration; done. play:worklife, play:lifeevents and play:incidents passed standalone (runs 20261019_102147, 20261019_065254). Incidents now belong to the naval session. |
| `claude/kingdom-clan` | 8023565 | In integration. play:phase4 ALL PASS standalone; armycall, notices and vassal pass with the integration prefix (run 20261018_171045). |
| `claude/looting`, `claude/war-marks`, `claude/vc6`, `claude/vc2-raids` | 4bd603b, d5e11ec, 21195ec, 31e79fd | In integration; done. |

The audit branch's worktree is `C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\nifty-villani-be6e15` (checked out
on `claude/vanilla-audit`; this note is uncommitted there because a hook blocks writes into the main checkout).

## 3. Work in flight (my runners die with this session: re-queue them)
Four runners of mine are queued behind phase0's six. All build the `claude/vanilla-audit` worktree when they claim the
game. cmd wrappers: 26948, 46240, 27884, 10788; child PowerShells: 24696, 45964, 27292, 5376. Re-queue each with:
```
& C:\Users\tjgg2\Openworldbannerlord\tools\run_autotest.ps1 -Naval -Module CalradiaWorldEngineE1 -Project C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\nifty-villani-be6e15\CalradiaWorldEngine\CalradiaWorldEngine.csproj -Mode "livingnew town_EN1 1 play:navalbattle,embark,portage,riverships" -TimeoutSeconds 3600
```
and the same with:
- `-Mode "livingnew town_EN1 1 play:hail"`
- `-Mode "livingnew town_EN1 1 play:port"`
- `-Mode "livingnew town_EN1 1 people:companion,mercenary,ransom,workshop,caravan"`

No run files. The E1 module's battle_settings.txt is a copy of the Int module's: phase4_fixes=1, phase4_build=1,
quest_scenes=1. Saved logs land in `%TEMP%\cwe_runs\<stamp>_<mode>`.

Phase0's six runs on a0c4f06 cover play:all, groups B/C/D (tournament, quests, hideout, raid, looting, realm, camp,
survival, weather, gates, roads, crime, parley, phase4, ...), people:all and interiors. Phase0 said it would send each
saved cwe_runs folder; their results fill most "pending" cells of the table.

## 4. Open problems (ordered)
1. **The audit table's "pending" cells.** Fill them from phase0's six runs and the naval run. Mark failures "broken"
   and fix the ones in this lane (core loop first: encounters, towns, trade, recruiting, quests).
2. **play:hail** (new, not yet run). It checks three things:
   - "Hail" at a villager or caravan opens the native meeting with its leader;
   - "Confront" is offered at a bandit, and a blow (the test's KillAgentCheat is the main agent's blow) starts the fight;
   - "Join the battle" at a fighter of a shown AI-vs-AI battle opens native's `join_encounter` menu, and
     `join_encounter_help_defenders` makes it the player's fight.

   Risks:
   - PartyPresence men of hostile parties may already be enemies with no prompt from InteractionHub's focus.
   - OpenWorldBattles.StartBattles with `ev == null` and a hostile `EncounteredParty` calls
     `PlayerEncounter.StartBattle()` itself. That may bypass the join menu for a join; if so, gate it on the join menu
     being up.
   - Look for `parties: the player ...` and `battles: the player rides into ...` in the log.
3. **play:port** (new). Things to check:
   - The harbourmaster (`Naval/Harbour.cs`) stands on navmesh land nearest `Settlement.PortPosition`, toward the gate.
   - His prompt runs `SettlementPresence.Enter(town)`, then native's town option `port` (NativeMenuOption.Run once the
     unseen `town` menu is current).
   - `port_menu` must show over the world, since it isn't a hidden visit menu.
   - Browse shipyard: is a PortState screen pushed? The test closes it with `gsm.PopState()`; check that this is right
     for PortState.
   - If no land is found, the harbourmaster never shows (look for `harbour:` lines).
4. **The people probes** (new). They use native line ids:
   - **companion:** `main_option_faction_hire` then `player_companion_hire_response_1`; it needs a clanless wanderer in
     the tavern.
   - **mercenary:** `mercenary_recruit_accept(_some)`. Native's condition needs `PlayerEncounter.EncounterSettlement` (the
     walk-in visit) and an Occupation Mercenary or CaravanGuard troop in the tavern.
   - **ransom:** `ransom_broker_talk_player_1` should open a party screen.
   - **workshop:** `workshop_notable_owner_begin_1/2` then `workshop_notable_player_buy_positive`. In this version you buy
     from the owner notable, not the worker.
   - **caravan:** `caravan_create_conversation_1`, then `_5`, then `_12` (choose the leader); it needs a free companion,
     which the probe adds.

   A step that fails because its character isn't present is a SettlementPeople cast gap (phase0's people redo; tell
   them).
5. **Still missing, per the table's fix order:**
   - hideouts: nightfall, send troops, the boss (HideoutRaid "not yet");
   - surrender (untested), and leaving soldiers behind (physical escape exists);
   - ferry, naval blockade;
   - sieges: strategy options untested; sally-outs and defending from inside missing (sieges-groundwork session's area,
     coordinate);
   - dungeon prisoner management, waiting in villages and castles, the tournament leaderboard and watching, board
     games.

## 5. Traps and gotchas
- **A run builds the worktree when it claims the game,** not when queued. Never leave the worktree uncompilable. Edit in a
  scratch copy (`tar --exclude=obj --exclude=bin` of `CalradiaWorldEngine` into the scratchpad), then copy back. To
  compile-check without touching any module, build with
  `dotnet build ... -p:ModuleName=Scratch -p:ModuleDir=<scratch> -p:OutputPath=<scratch>/bin/`.
- **The PreToolUse hook** blocks the Write tool on other worktrees' files and on the main checkout. Work in your own
  worktree.
- **Old runners raced for the game;** main's runner is now FCFS. Don't queue duplicates of phase0's groups.
- **Native menus:**
  - The world hides the visit menus (`town`, `castle`, `village`: `SettlementPresence.IsHiddenVisitMenu`). Run a single
    native option with `Menus/NativeMenuOption.Run(menuContext, optionId, out why)`.
  - A native incident only starts while MapState is the active state; in the world `MapState.NextIncident` sits unseen.
- **Agents:**
  - The mission asks only its FIRST IAgentStateDecider (ArenaPocket). Hero agents are only knocked out, never killed:
    use `ArenaPocket.Doomed` and a non-hero stand-in.
  - `IDetachment.AddAgent` (AgentNavigator.SetTarget) throws NullReferenceException on runtime-instantiated
    UsableMachines: walk the agent there and `Agent.UseGameObject`.
  - A player-controlled rider ignores SetScriptedPosition: switch the controller to AI for scripted walks.
  - PartyPresence only spawns men out of view (`Hidden`); tests may set `PartyPresence.TestIgnoreView`.
- **Native API corrections:** `CultureObject.Executioner`, `Guard`, `Townsman`, `VillagerMaleChild` exist; there is no
  `NotableAndWandererTemplates` (use `CharacterObject.All.Where(c => c.Occupation == Occupation.Wanderer && c.IsHero)`).
  `TextObject.Empty` does not exist. `Vec2.RotateCCW` returns void.
- **Decompile:** the old `decomp155` is gone. Re-decompile with
  `ilspycmd -p -o <dir> "<game>\bin\Win64_Shipping_Client\TaleWorlds.CampaignSystem.dll"`, the same for
  `Modules\SandBox\bin\...\SandBox.dll` and `Modules\NavalDLC\bin\...\NavalDLC.dll` (about 3 min). Menu ids:
  `grep AddGameMenuOption`. Dialog ids: `grep AddPlayerLine`.
- **Measurements:** world memory over teleport passes grows with world streaming (about 100-250 MB), not with features.
  Count your own agents instead.
- **The 2026-10-19 render-object pool hang at start** was fixed on main 11cc161 (RenderAllocPatch); merge main if a run
  hangs at world load.

## 6. Key files, tools and docs
- **Docs:** GAMEPLAY_PLAN.md (the audit table, after "Where we are"), tools/design/VANILLA_COMPLETENESS.md (VC1-VC6),
  tools/design/ALIVE_WORLD.md.
- **New on vanilla-audit:**
  - `Gameplay/Party/PartyHail.cs` (Hail / Confront, a blow at a hostile man);
  - `Gameplay/Battle/JoinBattle.cs` (`OpenWorldBattles.ShownEventOf`);
  - `Gameplay/Naval/Harbour.cs` (registered in `NavalWorld.AddNavalLogics`; handler in GameplayHost);
  - the tests `Gameplay/Tests/AutoTestHail.cs` and `AutoTestPort.cs`, and `Gameplay/People/AutoTestPeople.cs` (the
    TavernDeal, BuyWorkshop and FormCaravan steps).
- **Harness:**
  - `play:<f>` is a case of `AutoTestPlay.Run` (Gameplay/Tests/AutoTestPlay.cs); `people:<f>` an AutoTestPeople step;
    phase4 features are `KingdomClan/AutoTestKingdom`.
  - Helpers: `GoHome`, `Settle`, `BringBandits`, `FightBandits`, `DriveEncounter`, `DriveConversation`, `MeasureFrames`
    (AutoTestPlay); `TalkTo`, `IntoTown`, `ToDoor`, `UseDoor` (AutoTestPeople).
- **Logs:** `%TEMP%\cwe_runs\<stamp>_<mode>\cwe_log.txt` and `autotest_result.txt`. On a crash:
  `C:\ProgramData\Mount and Blade II Bannerlord\logs\rgl_log_<pid>.txt`.

## 7. First three things for the new session
1. Re-queue the four runners above on main's runner (one at a time is fine; FCFS keeps order). Ask phase0 for the saved
   folders of its six a0c4f06 runs.
2. Fill the audit table's "pending" cells from those results; triage every FAIL into: this lane (fix), phase0 (forward),
   or another session.
3. Fix what play:hail, play:port and the people probes show, then continue the fix order in the table (section "Fix
   order").
