# Handover: native systems, controls and integration (2026-10-19)
(Meant for tools\handoff\integration.md in the main checkout. This session's worktree guard refused that path, so it
was written here; copy it over.)

## 1. Lane and goal
Native Bannerlord must work in the open world: encounters, battles, quests, trade, recruiting, kingdom and clan. Controls
must work: mounting, the L1 order menu, prompts, menus, the map. This lane also gets integration clean and onto main.
User decisions that apply (GAMEPLAY_PLAN.md "Priority now", 2026-10-19):
- Only work that makes the open world fully work comes first. Wishlist work waits; finished branches may still merge
  if their runs pass.
- Run tests at realistic horse speed: no `horse=4` from now on.
- The bigger map is paused until the user decides after the next playtest. Nothing gets built.
- Harmony is allowed. No new native code caves or call-site detours without the coordinator.
- One game at a time, through main's runner (`tools/run_autotest.ps1`, first come, first served). Tests run fully
  unattended: close the game yourself on a crash. Never touch the user's saves.
- The audit session (local_a6d2872a) owns native and War Sails *actions*: trade, recruiting, quests and their
  preconditions, kingdom and clan, sieges, ships. This lane owns controls and the integration follow-ups. Send real
  prompt, key or menu bugs here.

## 2. Branches
- `claude/integration-features` = `claude/mount-fix` = **a0c4f06**. This is the integration tip, 276 commits ahead of
  main (main e2ef0e9). Not yet merged to main: waiting on a clean combined run (section 3).
- Already on main: the remount fix, cherry-picked as 446272e (XmlPoolPatch 0x5F1A92). Deployed by the coordinator.
- `claude/integration-review` 1652be8 and `claude/society-law` 141db36: older; everything in them is in integration.
- `claude/bigger-map` 37b9a12: **PAUSED**, unbuilt and switchable. It holds:
  - `tools/world/bigmap/scaled_world.py` and `build_cwe_naval_full_x15.ps1`;
  - the baseline commands in `tools/world/bigmap/baseline_cwe_naval_full/`;
  - the AxisGrid RAM cut in build_native_scene.
  The world session has been told not to build it.
- My worktrees, in this session's scratchpad (gone on archive; recreate from origin): `mount` (= integration),
  `ir_int`, `bigmap`, `sl_rec`, `ir_fight`.

## 3. Work in flight
The full combined set on a0c4f06, in order. No runner of mine is alive any more.
Done:
- A `play:all` -> `C:\Users\tjgg2\AppData\Local\Temp\cwe_runs\20261019_161043_livingnew_town_EN1_1_play_all`
  - 17/20 PASS. FAIL: pacing ("the town's wait skips time 0.45 h/s", "walked out of Epicrotea"); parties (banner
    bearers, scouts reported 0); ambush (riderless horse didn't come back).
- B `play:hideout,...,questscroll` -> `...\20261019_164651_..._play_hideout_questscenes_ambushes_looting_weather_camp_survival_warma_etc`
  - Mostly FAIL; only weather, gates and questscroll pass. **Suspect: the escape menu was opened by a stray desktop click (4.1); re-run.**
- C -> `...\20261019_172550_..._play_heraldry_recognition_crime_parley_fightresolves_wilderness_knowl_etc`
  - 15/20 PASS. FAIL, one check each:
    - wilderness: the inn near Epicrotea has 2 people;
    - routines: "the cast was redone at dusk ()";
    - banter: a victory remark;
    - properties: the workshop foreman is not in town;
    - lifeevents: listeners 0 / prison 3 -> 1.
  - Not looked at yet. routines and properties may touch SettlementPeople.Refresh (4858954 / cd7d690).
The runner died (exit 127) as D began; no game of mine was left. D, E and F never ran.
Not run yet (re-queue these):
```
powershell -NoProfile -ExecutionPolicy Bypass -Command "& 'C:\Users\tjgg2\Openworldbannerlord\tools\run_autotest.ps1' -Mode '<MODE>' -Naval -Project '<worktree>\CalradiaWorldEngine\CalradiaWorldEngine.csproj' -Module CalradiaWorldEngineGameplay -TimeoutSeconds 4200 -RunFiles 'crash_probe.txt=1' -QuitWaitSeconds 90 -SampleOnQuit"
```
with `<MODE>` set to each of:
- C (done, see above; re-run after fixes): `livingnew town_EN1 1 play:heraldry,recognition,crime,parley,fightresolves,wilderness,knowledge,messengers,dialogue,routines,festival,night,wildlife,baggage,banter,campfire,properties,worklife,lifeevents,incidents`
- D: `livingnew town_EN1 1 play:notices,mercenary,vassal,council,armycall,followarmy,fief,clanparty,courtship,combat,lastingwounds,fighterai,directions,combat2,combat3,movement,anims,court`
- E: `livingnew town_EN1 1 people:all` (TimeoutSeconds 2400)
- F: `livingnew town_EN1 1 interiors` (TimeoutSeconds 2400)
Re-run B as well after fixing 4.1. Send the saved run folders to the audit session (local_a6d2872a); it dropped its
duplicate runs and reads ours.

## 4. Open problems, in order
1. **CORRECTION (coordinator, 2026-10-19): probably an artefact, not a game bug.** Around 16:05-16:07 the coordinator
   clicked a desktop crash-report box during a run. The click opened the native escape menu in the game, and
   "Return to the Game" didn't register. Treat group B's failures and the layer dump below as suspect. Re-check on a
   clean run (play:controls with the layer dump, then group B) before changing any code for the L1 X/circle issue.
   Original finding: **the escape menu is left up over the world.** In run B, play:controls listed the layers with
   the order menu open:
   `MissionEscapeMenu HIT focus [All]` sat above `MissionOrder` and `SceneLayer`. A layer that is focused, takes all
   input and is hit blocks the gamepad order menu: GauntletOrderUIHandler.TickInput reads the pad only when the scene
   or order layer is hit. That explains X/circle doing nothing (round 2). It probably pauses the world too, which
   would explain group B's failures (fights never start, ambushes never spring).
   Next: find who opens the MissionGauntletSingleplayerEscapeMenu, or leaves its layer active. Candidates: a test
   step, game key 4 (Esc), a menu close. Then check it is closed at feature start, in Settle.
2. Pacing / parties / ambush in play:all (above): not looked at yet. Pacing's "walked out of Epicrotea" may be the
   VC4/curfew gates at night.
3. Controls with a real gamepad: once 4.1 is fixed, the user must press X and circle in the L1 menu. No test can press
   pad buttons.
4. KeepFightGoing's stall "victory" (OpenWorldBattles.KeepFightGoing): fled fighters are faded and routed, but the
   MapEvent still holds them. For a village raid this leaves "Attack!" again and again. It is rare now that spots are
   reachable; it needs a real outcome for the encounter.
5. Raid's no-blow fights at Forin: RaidPresence now keeps only spots a path reaches from the gate. Not yet seen at
   Forin itself.
6. Houses: with properties on, a house door offers "Buy this house". The interiors test skips houses the player does
   not own (expected).

## 5. Traps and gotchas
- **Native 0x5F1A9B is the agent's Mount-event handler, not AI-only:**
  - `test r8b,2` checks Mount;
  - a Player controller (`[rdi+0x568]==2`) uses the interaction agent;
  - AI calls the free-horse search 0x5D8950.
  The old patch made the `js` there unconditional, so nobody could mount. Patch only the call at 0x5F1A92
  (`b8ffffffff`). Disassemble with a capstone script; never name it `dis.py` (it shadows the stdlib).
- **The player's event flags are cleared every frame:** MissionMainAgentController.ControlTick sets them to 0 in
  OnPreMissionTick, then FocusStateCheckTick handles the use key. Anything that sets Mount/Dismount from a mission
  tick is wiped before the engine sees it. Use `Gameplay/Interaction/MountToggle` (a postfix on FocusStateCheckTick).
  Tests use `MountTrace.Dismount/RequestDismount`.
- **Never FadeOut the player's horse:** the player stays "mounted" on a deleted horse, and the next talk or object use
  crashes at Native+0x6E217E. That caused the silent deaths after test teleports.
- Native ignores a dismount during the mount animation: wait for action0 `act_none`.
- **Silent deaths with no WER entry:** check what the test did in the last second (teleports, fades, conversations).
  Leaving a settlement mid-conversation removes the partner, so end the talk first.
- **VC4 alley thugs walk up and start talks at night.** In Conversation mode every door, curfew and interaction
  handler declines. Tests must end or play through a talk someone else started (Settle, routines, interiors and
  people already do).
- **SettlementPeople.Refresh** (the routines' dusk/dawn redo) must fill unloaded interiors with `_populated=false`.
  Keep the arena master and Claimed characters (native adds the arena master only on SettlementEntered).
- WorldAlleys.Retag must not take spots with their own `sp_` role.
- **Test harness:**
  - after an exception, AutoTestPlay fails the feature once and moves on;
  - Settle ends a stuck conversation by clearing ConversationEndOneShot;
  - BringColumn runs only 2 s after a teleport, for 60 m to 1.5 km.
- **The quest-scroll test** calls the quest's own `QuestAcceptedConsequences`. A bare StartQuest left a half-made
  Landlord quest that sent a party to engage null, and the campaign tick threw every frame. PartyAiGuard now guards
  that.
- **Army of Poachers:** the issue's preconditions want 15 healthy men, relation above -10 and no war with the giver.
  With fewer men native's "not offered" explanation is shown. Native behaviour, not a bug.
- **Runner:**
  - one game at a time, through main's runner;
  - a stopped runner can leave its game running: check Bannerlord.exe and the module's autotest.txt;
  - don't launch with a bash `&` (no completion notice).
  - The module copy for these runs is CalradiaWorldEngineGameplay; its battle_settings match Int (quest_scenes=1 etc.).
- **Frames:** 100+ ms frames came from the water-fill world's 48,778 water planes (fixed in WaterStreamer, a731bd5).
  If frames go slow again, timing-sensitive results are suspect.

## 6. Key files, tools and docs
- **Tests:** `src/Gameplay/Tests/AutoTestPlay.cs` (Run, Settle, Tick catch, BringColumn), `AutoTestControls.cs`
  (remount, order layers), `MountTrace.cs`, `AutoTestRaid.cs`, `AutoTestRoutines.cs`, `AutoTestAmbushes.cs`;
  `src/Gameplay/People/AutoTestPeople.cs`; `src/Gameplay/Interiors/AutoTestInteriors.cs`.
- **Game code touched:** `src/XmlPoolPatch.cs` (engine patches), `src/OpenWorldBattles.cs` (KeepFightGoing,
  HoldSimulation, diagnostics), `Gameplay/Patches/PartyAiGuard.cs`, `src/LivingWorld.cs` (CampaignTicker: three
  separate tries), `Gameplay/Raids/RaidPresence.cs`, `Gameplay/People/SettlementPeople.cs`,
  `Gameplay/Quests/WorldAlleys.cs`, `Gameplay/Interaction/MountToggle.cs`, `Gameplay/Settlements/SettlementPresence.cs`
  (`_outside` menus are refusals).
- **Decompiling:** `~/.dotnet/tools/ilspycmd -p -o <dir> <dll>`.
- **Docs:** GAMEPLAY_PLAN.md (Priority now), tools/design/BIGGER_MAP_PLAN.md (paused), tools/world/bigmap/README.md.

## 7. First three things for the new session
1. Re-run play:controls and group B on a clean run, with nobody clicking the desktop. Read play:controls' layer
   line: is any layer above MissionOrder or SceneLayer focused and taking all input? Only if one is, as in 4.1, find
   who leaves it up. Then judge group B's failures again.
2. Re-queue the combined runs D, E and F (and C after its fixes; section 3) on the integration tip, without horse=4. Send each run folder
   to the audit session.
3. If A–F come back clean, apart from the audit session's items, merge integration into main. Tell the coordinator so
   they deploy for the user's next playtest. Then ask the user to press X and circle in the L1 menu.
