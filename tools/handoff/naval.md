# Handover: Ships and sea (naval core) — 2026-10-19

From session 774e88b5 (worktree `.claude/worktrees/ecstatic-solomon-b75f38`). Meant for
`tools/handoff/naval.md` (the session's hook blocks writes to the main checkout); not committed.

## 1. Lane and goal

**Ships and sea, at realistic speed** (GAMEPLAY_PLAN.md "Priority now", user 2026-10-19: only what makes the open
world fully work; wishlist waits):
- ships in water at every port, not on land; moored ships;
- embarking and sea travel; sea battles in place; the sea-party mirror; river ships;
- the round-1 / round-3 reports: "boats and jetties on dry land, some boats floating" (Epicrotea snaps 1-3), "the river
  port's longships and boats on dry ground behind a water strip" (round 3, snap 022);
- **check ports across the whole map** (not just Epicrotea): list every port whose ships aren't in water after the
  water-fill rebuild; terrain fixes go to the ground session.

User decisions that apply: physical-first, real-time, vanilla + War Sails, Harmony allowed (GAMEPLAY_PLAN "Roadmap
decisions"); tests at realistic horse speed (the user plays at real speeds; no 40 m/s teleport rides).

## 2. Branches (integration a0c4f06, main e2ef0e9 when written)

| Branch | Tip | State |
|---|---|---|
| `claude/naval-core` | 2d14a25 | **This lane, new.** Off integration 4a1828b + `Gameplay/Naval/PortAuditTest.cs` and the `play:portaudit` case. Not merged. Untested in game (run queued, see 3). |
| `claude/vc1-naval-battles` | a786619 | Sea battles in place (VC1). In integration, not main. |
| `claude/portage-embark` | 9dacab0 | Embark anywhere + portage. In integration, not main. |
| `claude/river-ships` | 443d521 | Ships on the rivers (lanes, steering at bridges). In integration, not main. |
| `claude/alive-roadside` | 54019e0 | **Paused wishlist.** Alive wave 1 (roadside encounters, tavern music + board games, fishing), merged with integration 4a1828b; incidents unified into the worklife session's `PhysicalIncidents`; tests in `AutoTestAliveRoadside.cs`. Standalone wave-1 run passed (6bae5b1); the merged-tip run of six features is queued (see 3). Not in integration. |
| `claude/alive-wave2` | e22d437 | **Paused wishlist.** Alive wave 2 (jobs as native issues + notice boards, tavern brawls, discoverable places + map marks, festival contests). Compiles; never run in game. Needs alive-roadside's later merges (integration, the test-file rename) merged in first. |
| Earlier fix branches | `wildlife-baggage` b4deb37, `knowledge-dialogue` 6c22499, `wilderness` c2df1ac, `quest-scroll` 38f4952 | In integration, not main. |

## 3. Work in flight (these runners die with this session)

**No live runners.** Both gave up after 360 min in the queue without starting: the naval run (44492: port audit + sea
battle + embark, never run) and the alive-roadside merged run (45332, never run on 54019e0). Re-queue both from here.
Re-queue with main's runner:

```
powershell -ExecutionPolicy Bypass -File C:/Users/tjgg2/Openworldbannerlord/tools/run_autotest.ps1 -Mode "livingnew town_EN1 1 play:portaudit,navalbattle,embark" -Naval -Project "<worktree of claude/naval-core>\CalradiaWorldEngine\CalradiaWorldEngine.csproj" -Module CalradiaWorldEngineNaval -RunFiles "crash_probe.txt=1" -TimeoutSeconds 4800
```
(The queued one builds a scratch export of the same tree; use a worktree of `claude/naval-core`.)

```
powershell -ExecutionPolicy Bypass -File C:/Users/tjgg2/Openworldbannerlord/tools/run_autotest.ps1 -Mode "livingnew town_EN1 1 play:roadside,tavern,fishing,incidents,worklife,lifeevents" -Naval -Project "<worktree of claude/alive-roadside>\CalradiaWorldEngine\CalradiaWorldEngine.csproj" -Module CalradiaWorldEngineNaval -RunFiles "crash_probe.txt=1" -TimeoutSeconds 4200
```
(Paused lane: only if the coordinator still wants alive-roadside merged; if it passes, tell the coordinator.)

Not yet queued: the Phase 3 sequence, mode `livingnew town_EN1 1 12 navalplay` (NavalPlayTest: steering view, ports
and moored ships, boarding, the sea-party mirror).

## 4. Open problems, in order

1. **Which ports' boats are out of the water** (first deliverable). `play:portaudit` (naval-core):
   - reads every `ship_e` (447), `ship_a` (92), `fishing_boat` (69), `dromon_ship_visual` (3) and
     `sp_villager_sitting_on_dock` (111) row of `native_props_cwe_naval_full.tsv` (163 settlements have boats);
   - classifies each against `GetTerrainHeight` / `GetWaterLevelAtPosition(p, true, true)`: in water, on dry land
     (ground above the water), floating (origin > 1.2 m over the surface), sunk (> 3 m under);
   - visits every port (`Settlement.HasPort`) plus the 25 worst settlements, waits for `StreamComplete`, checks again
     (settlement water streamed in), and checks each port's berth (`NavalSpikeTest.FindSea` from `PortPosition`,
     600 m, as `NavalPortStreamer`) and its moored ships;
   - writes `Modules/CalradiaWorldEngineNaval/port_audit_cwe_naval_full.tsv` and `port_audit_summary_*.txt`.
   Unknown until it runs: whether a prop's table z is its waterline (tune thresholds on the first report), and whether
   `GetWaterLevelAtPosition` sees the water-fill planes. Next: run it, give the dry/floating list per settlement to the
   ground session, fix placement on our side where it's ours.
2. **Moored ships at river ports.** `NavalPortStreamer` / `NavalShore` measure depth against `Scene.GetWaterLevel()`
   (the sea plane); river reaches have their own planes above it. A river port can get no berth, or a ship at sea
   level under the river surface. Check against the audit's port lines; use the local water plane.
3. **Sea battles / embark / mirror on the current integration** (combat and movement merged on top): unknown. The
   queued run covers navalbattle and embark; queue `navalplay` for boarding, sea travel and the mirror.
4. **Flora render list out of memory on long fast rides** (handed to the ground session): `rglFlora_render_task`
   (vtable 0xB18690, slot 13 = 0x523590) → parallel job 0x3F0E00 → 0x3E52C0 → vector push_back 0x3F00C0 (32-byte
   records, capacity doubles); at 1 GB (33.5 M records) the 2 GB doubling failed (Native+0x7161F4 "could not get new
   memory", rsi 0x80000000). Seen on 42 m/s teleport rides; the ground session's gallop ride decides if real play hits it.

## 5. Traps and gotchas

- **Never fade the player's horse to put them on foot** (`MountAgent.FadeOut(true, false)`, as main's
  `AutoTestPeople.Dismount` does): the player stays "mounted" on a deleted horse; the next native query of the mount's
  action (a conversation's start) crashes at `Native+0x6E217E` (`[agent+0x588]` null, read of 0x2470). Do: horse out
  of the hero's Battle/Civilian equipment, `me.FadeOut(true, true)`, `OpenWorldPlayer.Respawn()`, teleport back
  (`OnFoot()` in `AutoTestAliveRoadside.cs`).
- **Match a crash's register to an agent:** `typeof(Agent).GetField("_pointer", NonPublic|Instance)`; compare with
  `rcx` in cwe_crash.txt (`Happenings.Ptr`).
- **First-frames freeze** = per-frame paged allocator overflow (0xDA1C0 / 0xDA0E0, 262,144 render objects a frame):
  fixed on main (RenderAllocPatch, page shift 12→15). GAMEPLAY_PLAN known issues has the sites.
- **No height-ignoring 2D navmesh query** (`GetNavMeshFaceIndex(ref face, Vec2, false, true, true)`): crashed the
  engine (Native+0x4CAE3B). Use the 3D query at lifts +0.3 / +1 / +2 m with an outward search.
- Road points fail the navmesh query at terrain+0.3 (faces above the terrain). `native_roads_<scene>.tsv` roads are
  short junction-to-junction pieces (longest near Epicrotea ~2.7 km).
- **Runners:** one of your own queued per worktree; a run builds `-Project` when it claims the game, so don't switch
  that worktree's branch until then. TaskStop leaves the PowerShell child alive: kill it by command line.
- **Build without touching a module in use:** `dotnet build ... -p:ModuleName=CalradiaWorldEngineNaval "-p:ModuleDir=<scratch>\mod"`.
- **Native RE:** capstone + pefile (python without `-I`; don't name a script `dis.py`). RTTI: `[vtable-8]` → COL →
  TypeDescriptor. The callback table at 0x62FExx maps native functions to `IMBAgent` ids.
- War Sails in the world (memory `naval-ships-in-world`): `SailWindProfile.InitializeProfile()`, deployment finished
  by reflection, `FinalizeDeployment(true)`, `NavalViewPatches` (ship HUD needs `PlayerEnemyTeam`), never
  `NavalMissions.Open*`.

## 6. Key files, tools, docs

- Code: `CalradiaWorldEngine/src/Gameplay/Naval/` (`NavalPorts.cs` = NavalPortStreamer, `NavalShore.cs`,
  `ShoreLaunch.cs`, `NavalBoarding.cs`, `NavalPartyMirror.cs`, `NavalFight*.cs`, `RiverShips.cs`, `RiverLanes.cs`,
  `Portage*.cs`, `PortAuditTest.cs`); `NativeSettlementLoader.cs` (`PropPositions`, `StreamComplete`).
- Data: `Modules/CalradiaWorldEngine/native_props_cwe_naval_full.tsv` (prefab, x, y, z, …, settlement id in column 15),
  `native_ship_lanes_cwe_naval_full.tsv`.
- Docs: `NAVAL_OPEN_WORLD.md`, GAMEPLAY_PLAN Phase 3 and "Known issues for playtest", `tools/re/NAVAL_WISHLIST.md`,
  `tools/design/ALIVE_WORLD.md` (paused lane).
- Logs: `%TEMP%\cwe_runs\<stamp>_<mode>\` (autotest_result.txt, cwe_log.txt, cwe_crash.txt with the crash probe).

## 7. First three things

1. Check out `claude/naval-core` in a worktree and re-queue the port audit (command in 3); read
   `port_audit_summary_cwe_naval_full.txt` and the tsv; tune the thresholds if the table z isn't the waterline.
2. Send the dry / floating / no-berth list per settlement to the ground session; fix moored-ship berths at river
   ports on our side (local water plane, not sea level).
3. Queue `livingnew town_EN1 1 12 navalplay` on naval-core to recheck boarding, sea travel and the sea-party mirror on
   the current integration; fix what fails.
