# Handoff: Sieges lane (2026-10-19)

## 1. Lane and goal
In-place sieges inside the one open-world mission, through to the capture: the assault, ladders actually climbed, the
lord's hall fought, the town changing hands with the native result handed over (owner, prisoners, loot, town's-fate menu).
User decisions that apply:
- vanilla-equivalent sieges at normal sizes;
- no oversized sieges, and the siege wishlist (stealth, camp life) is paused;
- physical-first, real-time, vanilla + War Sails, Harmony OK;
- no native detours or code caves;
- tests fully unattended (close the game yourself, never click crash dialogs, never touch saves).

Done goal: town_EN1 captured in one `siegecampaign ... hall` run, with the owner changing, the town's-fate menu shown, and
ladders carrying men onto the walls.

## 2. Branches
- `claude/amazing-jepsen-586f06`, tip **f6dc661**, pushed.
  - 67 commits ahead of main, none merged. Round 2 (f5ebd6b, 4d969e3) was merged long ago.
  - origin/main (to 11cc161 RenderAllocPatch) was merged in at a4c8434.
  - Contains all of `claude/breach-walls` (tip ce82288, the breach session's BreachNav/WallProbe).
- `claude/breach-walls` (ce82288): the breach session's; fully merged into mine.
- `claude/siege-wishlist` (79a5832): camp life + stealth plan; paused, not merged, don't touch.

## 3. Work in flight
- One runner is live: bash PID 14428 / 5328, which drives powershell PID 23808, the EN1 run of f6dc661.
- It dies with this session. Re-queue from the worktree root with main's runner:
```
powershell -NoProfile -Command "& 'C:/Users/tjgg2/Openworldbannerlord/tools/run_autotest.ps1' -Module CalradiaWorldEngineSieges -Naval -Project 'C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\amazing-jepsen-586f06\CalradiaWorldEngine\CalradiaWorldEngine.csproj' -Mode 'livingnew town_EN1 1 siegecampaign att500 def0 garrison100 militia50 secs1500 stall300 hall' -RunFiles @('disable_behaviors.txt=townsfolk','crash_probe.txt=1') -TimeoutSeconds 3000"
```
- V1 run: the same command with `town_V1` and `secs900`.
- Test flags: `noagain` (no second assault), `again<N>` (watch the second assault N s, default 120), `hallmortal`
  (the hero is mortal in the hall; by default he is invulnerable there).
- The runner builds the project from the worktree when it claims the game. Logs go to
  `%TEMP%\cwe_runs\<stamp>_livingnew_town_*`; read cwe_log.txt, cwe_crash.txt and autotest_result.txt.
- Before a layer-format change, rebuild the siege layers. The scratchpad chain did this; the steps:
  - copy `Modules\CalradiaWorldEngine\SiegeLayers\cwe_naval_full\*` and `NavMeshPrefabs\cwe_siege_*` into
    `Modules\CalradiaWorldEngineSieges\...`;
  - run `python tools/world/siege_layer.py <Modules> <Modules>/CalradiaWorldEngine cwe_naval_full <Modules>/CalradiaWorldEngineSieges --only town_EN1,town_V1`.

## 4. Open problems (ordered)
1. **The walls are not taken reliably at EN1.**
   - Runs since 2026-10-19 00:00: 064413, 081438 and 124107 took the walls; 025341, 105931 and 153905 were repulsed.
   - Every success came through a gate opened by attackers. Native `CastleGate.IsAgentOnInconvenientNavmesh` lets only
     "inside" agents (face id %10==1) work the gate. Attackers at the gate read the stale cached face id 1, so they
     open it. That is luck.
   - Ladders: since 7856dbb they get raised (a transpiler makes `IsAgentOnInconvenientNavmesh` of UsableMachine,
     SiegeTower and StrategicArea read the real face; CastleGate is deliberately excluded, beb106c).
   - Climbing trickles. `LadderQueueManager` releases one man every 0.2–0.3 s, only while runners (users not on ladder
     faces) are under 6. Released men walk at 0.2× speed. Queue users stand 0.5–2.3 m *below* the ladder's ground point
     (physical ground lies under the world navmesh at the wall foot; IsInside's comment records 3.5 m). They clog the
     runner slots. Climbers move at about 0.3 m/s.
   - Next step: start each climb's foot pad at the physical ground (a raycast) and ramp it to the world navmesh, in
     `Breach/NativeClimbs.cs`. Or route the navmesh-versus-ground height at wall feet to the world session.
   - Don't patch LadderQueueManager with a scene lookup: it runs in OnTickParallel (worker threads).
2. **Town's fate after the hall: untested since the fix.**
   - Native flow: DoEnd → Finish (ExitToLast, menu context null) → SiegeAssaultEventComponent.TryHandlePlayerEncounterEnd
     → StartSettlementEncounter → PlayerEncounter.Init (ActivateGameMenu) → SwitchToMenu("menu_settlement_taken").
   - Fixed so far:
     - screens over the world (loot, party) pause the mission. The test closes them from the application tick
       (662a2c7), and the menu is refreshed on return like `MapState.OnActivate` (9833662, `OpenWorldMenus.AppTick`);
     - SwitchToMenu with no menu open now opens the menu (8883418);
     - the test keeps driving menus after the hall and checks that the owner changed (b74b486).
   - Last run, 124107: the hero was knocked out in the hall, so there was no result. The hero is now invulnerable in the
     test hall (22c8308).
   - Next: confirm in a run that walls → hall → loot → `menu_settlement_taken` → owner change.
3. **Second assault after a fall-back.**
   - Fixed in sequence:
     - stale detachments and behaviours (26fa654: the formations' behaviour list is put back at End, removed machines
       purged);
     - BehaviorDefendCastleKeyPosition throwing in a half-done Begin (2ef5131: per-formation try plus retry, and the
       SiegeLane.IsPowerBehindLane lane-query fix);
     - TacticDefendCastle null lists (f6dc661: empty lists, then ManageFormationCounts once for the defenders).
   - f6dc661 is untested; the running EN1 run may reach it.
4. **Lord's hall.**
   - Now ends by combat (081438: "the hall is taken").
   - The defender spot must be on the door's floor (|dz| < 1.5): a gallery 6 m up passed the path check. Spawns grow into
     the hall on reachable floor. Engage pulses walk men at foes only when more than 6 m away.
   - The stalemate (120 s) remains as a backstop.
5. **Post-capture hang (203312): not seen again.**
   - Depth guards (log at 16, skip at 32) sit on every entry point from CaptureHeroes to the town's fate (8883418).
   - If it recurs, the guard names the recursion in cwe_log.txt ("re-entered 16 deep").
6. **Environment, not this lane.**
   - Since about 00:05 every session's runs average 105–180 ms a frame (was 30–40). Possibly something on main; not
     investigated.
   - "N men of Eren's Party go into the battle as they stand" sometimes gives only about 312 of 501 attackers.
   - The 0acf6b7 "found no ground for its ranks" spam showed once.

## 5. Traps and gotchas
- Agent.GetCurrentNavigationFaceId is **stale** at the wall foot (it reads the wall walk above: id 1).
  - Use SiegeAssault.FaceIdAt (3D `Scene.GetNavMeshFaceIndex(ref rec, Vec3, false)`).
  - The 2D isRegion1 lookup crashes natively (+0x4BED7E).
  - SiegePatches.FaceIdFor caches it for 0.5 s per agent.
- Navmesh faces never leave the scene once imported (removing the holder entity leaves them off).
  - Re-importing a climb over the old one joined the new to the old.
  - NativeClimbs keeps climbs per settlement (`Kept`) and reuses them on a layer reload.
- A connected attach re-floods the whole map's islands (0x410A10, seconds). One import + one attach per phase.
- Overlapping enabled faces were reported to crash (BreachNav.CoverUnder switches world faces off under pads).
  - Switching off the face a pad links to strands the pad.
  - Native ladders now end in a lip at the world walk's edge (bisection), no overlap; fallback is a pad plus cover.
  - EN1's walk faces are long: compare within 2 m of the walk height.
- The join check must end on a *world* wall-walk point, not on the climb's own pad (the old "top->walk True" lie).
- `TeamAISiegeAttacker.OnUnitAddedToFormationForTheFirstTime` adds behaviours only when there's no BehaviorCharge yet.
- The open world's teams already have men when the siege team AI arrives (native never does). Behaviours and tactics then
  initialise in odd orders; see problem 3.
- MapEventSide.EndSimulation clears _readyTroopsPriorityList. The hall spawns everyone in the frame the suppliers are made.
- CastleGate frames (_middleFrame/_defenseWaitFrame) are taken in the streaming scratch scene; they are recomputed at the
  assault.
- SiegeCampaignTest is a MissionBehavior: it does not tick while an InventoryState/PartyState is pushed over the world
  (use its static AppTick, called from GameplayHost.OnApplicationTick).
- Bash reads a running script incrementally: never edit a chain script while it runs.
- `git revert -q` is not a flag (my own slip).
- The worktree merge tool refuses because the repo's origin isn't pinned in the app (Help → Troubleshooting); merge by git.
- Compile checks: `dotnet build CalradiaWorldEngine/CalradiaWorldEngine.csproj -c Release -p:ModuleName=CalradiaWorldEngineSieges -p:ModuleDir=<scratch>\build\mod -p:OutputPath=<scratch>\build\bin\`.
  Never build into Modules\CalradiaWorldEngine\bin.

## 6. Key files, tools and docs
- **`CalradiaWorldEngine/src/Gameplay/Sieges/`:**
  - `CampaignAssault.cs` (the OpenSiegeMissionWithDeployment prefix, phases, the A* cap);
  - `SiegeAssault.cs` (Begin/End, team AI, behaviours snapshot and restore, stale detachments, FaceIdAt);
  - `SiegeLayer.cs` (load and unload, ImportNav);
  - `SiegePatches.cs` (all Harmony: face-id transpiler, depth guards, SwitchToMenu rescue, slot-cost and vacant-point
    guards, lane query);
  - `LordsHallFight.cs`, `SiegeAftermath.cs`, `SiegeDiagnostics.cs` (30 s reports: ladders, standing points, gates,
    lanes), `SiegeCampaignTest.cs`;
  - `Breach/NativeClimbs.cs` (mine);
  - `Breach/BreachNav.cs` and `Breach/WallProbe.cs` (the breach session's).
- `Gameplay/Menus/OpenWorldMenus.cs` (AppTick refresh), `Gameplay/GameplayHost.cs` (app-tick hooks).
- `tools/world/siege_layer.py`, `GAMEPLAY_PLAN.md` (round-3 notes, "Priority now").
- Decompiles: run `ilspycmd -t <Type> <dll>` (e.g. TacticDefendCastle, LadderQueueManager, PlayerEncounter,
  SiegeAssaultEventComponent).
- Memory: sieges-in-place.md.

## 7. First three things for the new session
1. Read the result of the f6dc661 EN1 run, re-queuing if it died with this session:
   - did the second assault start cleanly;
   - did the hall → loot → `menu_settlement_taken` → owner change happen;
   - grep: `decided after`, `the hall is taken`, `back from a screen`, `switch to`, `the town taken after the hall`,
     `siege behaviours failed`, `formation counts managed`.
2. If the town's fate still fails, follow the menus from `encounter menu --` onwards. The native chain is in problem 2.
3. Make ladders reliable (problem 1): put the foot pad at the physical ground in NativeClimbs and check that queue users
   stop standing below the ladder's ground point, using SiegeDiagnostics' "queue users" lines.
