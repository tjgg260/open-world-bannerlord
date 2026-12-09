# Sieges round 3: a decisive in-place assault (plan)

Cloud session, 2026-10-15, branch `claude/cloud-sieges-r3` (from main `0a0ab03`). Written while the laptop is asleep:
**no game, no DLLs, no engine binary here. Every C# change on the branch is an UNCOMPILED DRAFT** and nothing has
been run in the game. The new files say so in their header, and edits to existing files are commented "Round 3
(UNCOMPILED DRAFT)". The only checks made in the cloud:
- every changed .cs file parses with Roslyn (C# 10, no syntax errors);
- `NavIslandPatch.cs`, `SiegeOutcome.cs` and `LadderFaceGate.cs` compile against hand-written stubs of the game types
  they use. That catches plain C# mistakes, not wrong game APIs.

What has to be checked on the laptop is collected in [section 6](#6-verify-on-the-laptop).

**Goal.** A decisive in-place assault, both ways (the player attacking, the player defending), at up to 2,000 men,
with the native result handed over.

**Done when** `siegecampaign` ends with an outcome (not "still undecided") in both directions at `battle_size=2000`,
the encounter menus that follow are native's, and the lord's hall runs after a pull-back. No load step or frame
during the assault may take over 250 ms.

What rounds 1–2 left (GAMEPLAY_PLAN, Phase 2 and "Known issues"):
- The ladders' navmesh faces are on while the ladder lies flat (OnLand). 16–20 men queue, 1–2 stand on the face and
  nobody climbs. Ladders only go up once the tower has arrived (~200 s).
- The assault never ends: `SiegeAssault.Decide` only knows "a side with nobody left". The handover
  (`SiegeAftermath.HandResult`) and `LordsHallFight` are written but have never been reached.
- Hitches. Loading a layer takes up to 5.4 s and a moving tower causes 0.5–0.9 s spikes. Both come from attaching
  faces "connected", which re-floods the islands of the whole 3.55M-face navmesh (`0x4B1640 → 0x410A10`).

---

## 1. Ladders

### 1.1 Faces follow the ladder (`LadderFaceGate`, drafted)
The rule is native's: a ladder's faces (`OnWallNavMeshId`) are on only while `State == OnWall` and the ladder is not
disabled. Every other state is off: OnLand, BeingRaised*, FallToWall, BeingPushedBack*, FallToLand.

Why they are on today: `SiegeLayer.ImportNav` imports the layer's prefab with every face enabled (the flag byte is
copied from the scene), then attaches the faces connected. Nothing switches them off afterwards. Whatever the ladder's
own `OnInit` / state code does, it either runs before the faces exist or only acts on a state change.

**Order matters.** Import the faces *on*, attach them connected, *then* switch them off. A disabled face gets no island
id when islands are flooded (the engine's rule, mirrored in `NavmeshImportPatch.Islands`). Faces that come in already
off could therefore end up with island -1 or a stale id, and path queries that start or end on them would be rejected
by the island check. The layer already does it in this order; the gate only adds the "off" step.

The gate (`Gameplay/Sieges/LadderFaceGate.cs`):
- **Built when the layer finishes loading** (`SiegeLayer.Finish` → `SiegeLayer.Gate`). The faces are off from then
  on, including the minutes a preloaded layer waits for its assault.
- **Assault start.** `SiegeAssault.Begin` enforces the gate again after deployment, so ladders that deployment
  disabled stay off.
- **Every frame.** A ladder whose state has changed has its faces set (`Scene.SetAbilityOfFacesWithId`; with hook D
  this walks only the layer's block).
- **Once a second.** The faces' real flags are read back (`NavIslandPatch.FaceEnabled`: face+0x139 bit 1, the import
  patch's verified layout). If something else switched them, a *drift* is logged and the gate puts it right. A drift
  tells us native ladder code is toggling them too.
- **Every switch is timed and logged.** That answers Q2 below: does switching re-flood islands? If it does, each
  switch costs ~0.6 s until hook F lands.

### 1.2 Earlier raising
Native AI raises no ladder until the siege tower has arrived. We don't know where that hold lives; candidates are
`TacticBreachWalls`' state machine, `SiegeLane` state, `UsableMachine.IsDeactivated` / `SiegeWeapon.ForcedUse`, and
`BehaviorWaitForLadders`.

Draft: after `siege_ladder_raise_after` seconds (default 45, 0 = native timing), a ladder still OnLand and not
disabled is **released**:
- `Activate()`, if it is deactivated;
- `SetForcedUse(true)`.

Both calls go through reflection and are logged with their results (MISSING / done / threw), so a wrong name does not
break the build. All ladders are released, not only those in the lanes the tactic picked. That spreads the attackers
over 4 ladders, which is what a decisive assault wants.

**Laptop step (decompiler, ~15 min):** find the hold. In decompiled TaleWorlds.MountAndBlade, search for readers of
`SiegeTower.HasArrivedAtTarget`, `IsDeactivated` and `ForcedUse` from `TacticBreachWalls`, `SiegeLane`,
`BehaviorUseSiegeMachines`, `BehaviorWaitForLadders` and `SiegeLadder`. If the hold is not one of the two levers above,
replace `Release` with a one-line Harmony postfix on the method that holds it (e.g. a "wait for towers" check returns
false once `raise_after` has passed). Native already contains the fallback for a destroyed tower, which is the same
behaviour.

Last resort, test only: a scripted raise (the ladder's state set through its own raise path). Not drafted; it would
skip the raise animation.

### 1.3 Queue limits
`LadderQueueManager` decides who climbs, how many at a time, and where the queue stands. The gate logs the attackers'
queue manager's numeric fields once. These are the real native names, which nobody here knows yet.
`siege_ladder_queue=field=value,...` in battle_settings.txt (or the test argument `queue:field=value/field=value`) sets
them by name on every ladder. Native defaults stay until the first test shows whether climbing works with the faces
gated. Only then tune, for example more climbers at a time on the 4 ladders of a 1,000-man side.

### 1.4 If they still don't climb once the faces are gated
Checks in order (the diagnostics already log each climber's height, speed, action and used object):
1. **The faces are marked as ladder faces.** `SiegeLadder.OnInit` → `Scene.MarkFacesWithIdAsLadder(OnWallNavMeshId)`
   runs on the remapped id (the layer rewrites `OnWallNavMeshId` before the entities load, and the faces exist by
   then). Check that the call is reached, and its result, by logging it from a Harmony postfix on
   `Scene.MarkFacesWithIdAsLadder`.
2. **What the face export drops.** `siege_layer.py` writes every edge as `(-1, a, b, -1, -1, 0)`, losing the edge
   ints 0, 3, 4 and 5, and sets face int 4 to -1. One of these could carry climb / ladder data. Offline: dump the
   source scene's ladder faces and their edges (`nmg.read`) and compare. If edge ints differ from -1 / 0 on ladder
   edges, carry them over (remapped).
3. **`LadderQueueManager` holds the head of the queue.** The diagnostics show `queued` but not the queue's own
   state. Add `IsDeactivated` and the climber count (field names from 1.3's log).

### 1.5 Face ids "inside the castle" (drafted, tool side)
Native reads face id % 10 == 1 as "inside the castle". Runtime ids are `GetNextDynamicNavMeshIdStart()` + local
(3, 4, 5, ...), so the locals 11, 21, 31 and 41 made wall-walk or ladder faces count as inside. `siege_layer.py
local_ids` now keeps each authored id's residue class (1 or not 1). `SiegeLayer.ImportNav` logs `id start % 10` and
how many scripted ids read as inside. This needs a layer rebuild, which round 2 already requires for the other 132
settlements.

---

## 2. A decisive end

### 2.1 Win and loss conditions (`SiegeOutcome`, drafted)
These are judged once a second on a snapshot, and the first match wins. Rules 1–2 are native. Rules 3–7 are ours,
because native ends sieges only by attrition, and with 2,000 men and the open world's stalls that never comes.

| # | Condition | Outcome |
|---|---|---|
| 1 | A side has nobody on the field or still to come | AttackersWon / DefendersWon |
| 2 | Player's assault: defenders remaining (standing + to come) ≤ `DefenderTroopNumberForSuccessfulPullBack` | DefendersPulledBack |
| 3 | **Walls taken.** At least max(12, 10 % of the attackers on the field) attackers hold a foothold (on the wall walk, i.e. 2.5 m above terrain at the wall ring, or 6 m inside it), with twice the defenders within 30 m of them, for `siege_hold_seconds` (30), while the attackers are not outnumbered more than 4:3 overall | walls taken* |
| 4 | **Gate and keep.** A gate is broken and at least 10 attackers are at the lord's hall door (25 m), twice its defenders, for 20 s | walls taken* |
| 5 | **Defenders broken.** 75 % of them fallen or fled, and the rest outnumbered 4:1 | walls taken* |
| 6 | **Attackers broken.** 60 % of them fallen or fled and no longer 3:2 up; or half the men they put on the field fled | AttackersRepulsed |
| 7 | **Stalled.** No progress for `siege_stall_seconds` (420) without a foothold; or `siege_time_limit` (1,500 s), judged on the foothold | AttackersRepulsed / walls taken* |

\* "Walls taken" is **DefendersPulledBack** in the player's assault (the survivors hold the keep, and the lord's hall
follows as in native). Otherwise it is **AttackersWon**.

Rules 3–7 wait `MinSeconds` (60 s) while men are still arriving.

"Progress" means any of: casualties of at least 1 % of the men on the field (at least 3) since the last mark, a ladder
OnWall, a tower or the ram arriving, a gate opening, or a foothold.

**Rule 2 needs checking.** I read `BattleEndLogic.EnableEnemyDefenderPullBack(n)` as "the defenders pull back once n
or fewer remain", but this is from memory. Confirm the direction of the comparison in decompiled
`BattleEndLogic.CheckIsEnemySideRetreatingOrOneSideDepleted` (or the method of that name). If native means "at least
n must remain to pull back", rule 2 becomes part of rule 1: no defenders left with ≥ n having fled.

### 2.2 Results to the campaign (`CampaignAssault` / `SiegeAftermath`, partly existing)

| Outcome | Player attacking | Player defending |
|---|---|---|
| AttackersWon | `AttackerVictory` → SetPlayerVictorious, CampaignBattleResult, `SetNextSiegeState` | `AttackerVictory` (the town falls; captivity as native) |
| DefendersPulledBack | `DefenderPullBack` → SetPlayerSiegeContinueWithDefenderPullBack, `SetNextSiegeState` (OnTheWalls → InTheLordsHall) | (does not happen: pull-back is the player's assault only) |
| DefendersWon | `DefenderVictory` | `DefenderVictory` → SetPlayerVictorious |
| AttackersRepulsed | **no result**: as the native retreat from the siege mission. What fell is already reported live; the siege menu goes on | `DefenderVictory`, enemyRetreated = true |

The handover is unchanged from round 1. It mirrors `CampaignMissionComponent.OnMissionResultReady` (victory /
pull-back, then `CampaignBattleResult.GetResult(state, enemyRetreated)`), `OnEndMission`'s engine states
(`SetSiegeEngineStatesAfterSiegeMission`) and `CampaignSiegeStateHandler.OnEndMission` (`SetNextSiegeState`). After
that, `SiegeAftermath.ShowEncounter` runs `PlayerEncounter.Update` and the encounter menu does the rest natively:
loot, prisoners, `ChangeOwnerOfSettlementAction`, captivity. Casualties are already in the MapEvent: every fall, wound
and rout went through the men's `PartyGroupAgentOrigin`s as it happened. Defenders who pull back are **not**
reported, so they stay in the garrison roster and the lord's hall's supplier finds them. This is the field-battle
pattern (`PlayerEncounter.CampaignBattleResult` + `Update`), and there are no hand-made roster edits.

Check on the laptop against decompiled sources:
- `CampaignSiegeStateHandler.OnEndMission`: when exactly does it call `SetNextSiegeState`? For AttackerVictory as
  well as pull-back? Today we call it for both, for the player attacker.
- The native retreat from a siege mission: what does `PlayerEncounter` look like afterwards, and which menu shows?
  The AttackersRepulsed / player-attacking row relies on our no-result path producing the same thing. Test T5b.

### 2.3 The pull-back and the lord's hall (GAMEPLAY_PLAN Phase 2, section 5)
- **The pull-back is seen.** On DefendersPulledBack, `SiegeAssault` sends every standing defender to the lord's hall
  door (`Interiors.DoorFrame(id, "lordshall")`) with a scripted, non-attacking move. Each one fades at the door,
  unreported, so he is still in the roster. After `PullBackSeconds` (20) the stragglers fade where they stand. Only
  then is the assault `Settled` and the result handed over. Reinforcements stop the moment the outcome is in.
- **The hall.** The encounter menu after the pull-back offers the attack on the hall. `MenuHelper.EncounterAttackConsequence`
  → troop selection (our prefix takes the native preselection, `≤ MaxAttackerSideTroopCount`) →
  `OpenSiegeLordsHallFightMission` → our prefix → `LordsHallFight`. That enters the `lordshall` interior pocket and
  fights there with the model's defender priority list (archers capped) and the selection, then
  `SiegeAftermath.HandResult` and the encounter menu: the town is taken. This all exists from round 1 and has never
  run. `siegecampaign hall` exercises it.
- **Later polish (not drafted):** the player and their selected men walk to the keep door and go in through it
  (`Interiors.Enter` at the door), instead of entering straight from the menu.

### 2.4 Both ways, and the 2,000-man budget
- **The player attacking:** the existing flow ("Lead an assault").
- **The player defending:** an AI army storms a town the player is inside. Native reaches
  `PlayerSiege.StartSiegeMission` → `OpenSiegeMissionWithDeployment(isPlayerAttacker: false)` through the
  encounter's "defend" option. `CampaignAssault.TryBegin` already takes either side: the player joins the defender
  team and `PullBackEnabled` is off.
  - Nothing preloads the layer, because only the player's own siege does. It loads at the assault at 30 ms a frame,
    which is ~20 s today and fast once hook F lands. Follow-up: preload a besieged settlement's layer when the player
    is inside it.
  - Test: `siegecampaign defend` (drafted, section 5).
- **2,000 men:** `MaxPerSide = battle_size / 2`, both teams topped up from the MapEvent's suppliers. At
  `battle_size=2000` that is up to 1,000 a side on the field, the rest as reserve, which counts towards "remaining".
  The rules use ratios, so they scale. The siege A\* cap (`siege_path_search_cap`) stays on.
- **AI against AI** in place stays out of scope: it resolves in the campaign simulation.

---

## 3. Hitches: local island updates (hooks F and G)

### 3.1 Where the time goes
`GameEntity.AttachNavigationMeshFaces(id, isConnected: true)` (`0x4B1640`) ends in `0x410A10`, which re-floods every
island of the navmesh: ~0.6 s per call on the world.
- The layer's own navmesh is 4+ calls: 2.4 s.
- A tower or the ram is 2.3–5.4 s.
- A moving tower re-attaches as it goes: 0.5–0.9 s spikes.

`NavmeshImportPatch` (hooks A–E) already removed the import-side costs. This is the last whole-map pass.

### 3.2 The idea: islands only merge
An island id answers one question: can a path exist between two faces (equal ids)? A* finds the actual path. A
connected attach adds links between the attached faces and their static neighbours, so islands can only merge.
`NavIslandPatch.Merge`:
1. **A** is every face in a recorded imported block (`NavmeshImportPatch.ImportedBlocks`,
   `ShipNavmeshFaces.FaceRanges`: ladders, wall segments, towers, the ram, ships), plus the faces of static ids that
   were switched on since the last re-flood.
2. Find A's components over A's own links. For each component, collect the island ids of its enabled, non-blocker
   static neighbours. Adjacency is what the import patch already reads: an edge's two faces (+0x10 / +0x18, count at
   +0x20) and the face's extra links (+0xF8..+0x100).
3. Islands that meet through a component are merged: union-find, and the smallest id stays. One linear pass over the
   face array relabels the rest (~30–80 ms, estimated). This happens only on a real merge, such as a ladder joining
   the town's island to the outside's.
4. A component with no static neighbour gets a fresh id (the island counter at nav+0x578, as hook B does).

Steady state (a moving tower re-attaching onto the island it is already part of) is a few thousand face reads,
well under 1 ms. Disabled faces in A count as joined, so switching a ladder on later needs no island work.

**Islands never split.** A detach or a disabled face leaves ids merged. That over-states reachability (A* then fails
the long way, under the siege path cap) and never under-states it, so no agent loses a path it has. When the layer
unloads, one native whole re-flood (`RequestFullReflood`) restores the peacetime islands. The 0.6 s happens under
the encounter menu.

### 3.3 The hook
A detour at the entry of `0x410A10`:
- The cave saves rcx/rdx/r8/r9 and calls managed `Local(arg, returnAddress)`.
- 1 means the update was done locally: return `HandledReturn`.
- 0 means run the displaced prologue and jump back, which is the engine's whole re-flood, unchanged.

The return address identifies the caller, so local mode only takes over callers on a whitelist (`LocalCallerRvas`),
filled in from mode 1's histogram. Other threads, other navmeshes, attaches of faces outside the recorded blocks, or
any exception all fall back to native.

Modes (`siege_island_mode`, or the test argument `island<N>`):

| Mode | What it does |
|---|---|
| 0 | Off: not installed (default) |
| 1 | Count: callers (by RVA) and timings, native always runs. Answers which paths re-flood: attach, frame change, ability switches |
| 2 | Shadow: native runs; our prediction is checked after it (`VerifyShadow`). Every face a prediction groups must share one native island. **Mismatches = 0 is the proof that our adjacency is complete** |
| 3 | Local: whitelisted callers are updated locally |

The patch installs itself lazily at the first siege layer, so a test can set the mode first.

### 3.4 Hook G: the moving tower
If the frame-change path ends in the same `0x410A10`, which mode 1 shows, G is F with that caller whitelisted.
Nothing more is needed: the tower's faces are a recorded block, and a re-attach onto the same island is the cheap
steady state.

If it uses another routine, give it a twin detour with the same managed body.

Fallback without native work: while the tower moves, turn off `SetUpdateValidtyOnFrameChangedOfFacesWithId` for its
ids and call `UpdateAttachedNavigationMeshFaces` ourselves every 2 s and on arrival. That means fewer spikes, though
each one is still 0.6 s.

### 3.5 Laptop RE before mode 3 (~1 h, `tools/re/disfn.py`, `callers.py`)
- **Q1.** Is `0x410A10` only the island re-flood (reset + flood), or does it also stitch the attached faces' edges?
  Only a pure re-flood may be skipped. Check the stack sample's split, and disassemble it.
- **Q2.** Do `SetAbilityOfFacesWithId` (`0x402040`) or `SetAbilityOfFaceWithIndex(..., determineIslands)` reach
  `0x410A10` or another island routine? The ladder gate's logged switch times answer it in game (ms per switch),
  and mode 1's caller histogram shows it.
- **Q3.** The first bytes at `0x410A10`: at least 5 bytes of whole instructions, nothing rip-relative, no branch
  back into them → `RefloodPrologue`.
- **Q4.** rcx at entry: the scene, or its navmesh (scene+0x2DA0)? → `ArgIsNav`. Its return value → `HandledReturn`.
  Single argument? → `DirectCallVerified`.
- **Q5.** The flood's adjacency (`0x3FE6A0`, the hook-B flood): edges + extra links only, or also another list?
  Shadow mode tests this empirically. Static reading saves a run.
- **Q6.** The callers (`callers.py 0x410A10`): attach (`0x4B1640` chain), frame change, import, other. These are
  candidates for `LocalCallerRvas`, confirmed by mode 1.
- **Q7.** Is it ever called off the main thread? Mode 1's `OffThread` counter answers that.

---

## 4. Ordered task list

Cloud means it is already drafted on this branch. Laptop means it needs the game, the binary or a decompiler.

| # | Task | Where | Size |
|---|---|---|---|
| 1 | Compile the branch; fix what the blind draft got wrong (names flagged VERIFY are reflection, so the build should only trip on plain C# mistakes) | laptop | 30 min |
| 2 | Decompiler: the ladder hold (1.2), `BattleEndLogic` pull-back direction (2.1), `CampaignSiegeStateHandler.OnEndMission` and the native siege retreat (2.2) | laptop | 30 min |
| 3 | **T1** ladder spike with the gate: faces off while OnLand, on at OnWall, climbers reach the wall top. If not, 1.4 | laptop | 1 run |
| 4 | Ladder hold: keep `Release`, or replace it with the Harmony postfix found in task 2 | laptop | 15 min |
| 5 | RE Q1–Q7, fill in `RefloodPrologue` / `ArgIsNav` / `HandledReturn` | laptop | 1 h |
| 6 | **T3/T4** island mode 1 then 2: the caller histogram, shadow mismatches = 0 | laptop | 2 runs |
| 7 | `LocalCallerRvas` from task 6; **T9** mode 3: layer load and tower spikes measured; ladder faces still joined (diagnostics) | laptop | 1–2 runs |
| 8 | **T2/T5** decisive end in the spike and the campaign (attack); thresholds tuned from the logs if needed | laptop | 2 runs |
| 9 | **T6** the lord's hall after a pull-back | laptop | 1 run |
| 10 | **T7** defend mode; fix the blind native calls in `SiegeCampaignTest.Defend` from its menu log | laptop | 1–2 runs |
| 11 | **T8** 2,000 men both ways; frame times and the agent cap | laptop | 2 runs |
| 12 | Rebuild all 133 layers (`siege_layer.py --nav walls`, with the `local_ids` change) | laptop | 30 min |
| 13 | GAMEPLAY_PLAN Phase 2 + known issues updated by the coordinator from the results | laptop | — |

The lean process applies (GAMEPLAY_PLAN, "Lean process"): one smoke test per step. Crashes and blockers get fixed;
small problems go into "Known issues for playtest".

---

## 5. Test plan
All tests run on cwe_naval_full:

```
run_autotest.ps1 -Module CalradiaWorldEngineSieges -Naval -Mode "livingnew town_EN1 1 <test> <args>" -RunFiles disable_behaviors.txt=townsfolk
```

New per-run arguments (`SiegeModule.TestSettings`; battle_settings.txt is not touched):

| Argument | Setting |
|---|---|
| `island<N>` | `siege_island_mode` |
| `raise<N>` | `siege_ladder_raise_after` (0 = native) |
| `hold<N>` | `siege_hold_seconds` |
| `stall<N>` | `siege_stall_seconds` |
| `limit<N>` | `siege_time_limit` |
| `queue:f=v/f=v` | `siege_ladder_queue` |

Files to read: `siege_spike.txt`, `siege_campaign.txt`, `cwe_log.txt`.

| Test | Mode | Pass when |
|---|---|---|
| T0 | build | compiles; the game starts; `sieges: patched ...` lines as before; no `navmesh island patch` install (mode 0) |
| T1 ladders | `siegespike att150 def80 secs360 raise45` | `ladder gate:` lines: faces **off** at load and while OnLand, **ON** at OnWall. No men on a flat ladder's faces (`on its faces 0` while OnLand). `released for raising after 45 s` shows what it did. At least 1 ladder OnWall well before the tower arrives. Climbers' height rising on `on the ladder:` lines, men `on the wall top` > 0. Switch times logged (Q2). Drifts = 0, or explained |
| T1b native timing | as T1 with `raise0` | the ladders wait for the tower as in round 2 (control) |
| T2 decisive (spike) | `siegespike att300 def120 secs900 hold20` | `decided after ... -- <reason>` before 900 s; the spike ends on it |
| T3 island count | `siegespike island1 secs120` | `island patch mode Count: N re-floods ... callers 0x...`: the histogram for Q6/Q7; nothing else changes |
| T4 island shadow | `siegespike island2 secs300` | `shadow K checks, 0 mismatches` |
| T5 campaign attack | `siegecampaign att600 def200 secs900` | `ok: a decisive end`; the menus that follow (continue / capture / the town's fate); the settlement's owner changes (with `hall`: after the hall) |
| T5b repulsed | `siegecampaign att80 def600 secs900` | `AttackersRepulsed` (broken or stalled), the attackers fall back, the siege menu comes back (`menu_siege_strategies` or `continue_siege_after_attack`), still under siege, no captivity unless the player fell |
| T6 the hall | `siegecampaign att600 def150 secs900 hall` | pull-back event and the defenders walking to the door; `lord's hall ... the fight begins`; `the hall is taken`; the owner changes |
| T7 defend | `siegecampaign defend att600 def200 secs900` | the menu log shows the joining path; `ok: the player fights on the defenders' team`; `ok: a decisive end`; afterwards the owner is unchanged on a defence won, or the town falls and the player is captured / escapes on a defence lost |
| T8 2,000 | T5 and T7 with `att1500 def800` (+ garrison), `battle_size=2000` | up to 1,000 a side on the field; frame avg/p95 logged every 10 s (round-1 budget: ~12 ms per 1,000 fighters on top of the world); no crash; decisive within 25 min |
| T9 hitches | `siegespike island3 secs300 spread` after T4 passes | layer load's longest step < 250 ms (was 2.3–5.4 s); during the tower's move no frame > 250 ms (was 0.5–0.9 s); `island patch ... local` > 0; ladder faces still joined (`LadderFaces`: 0 unjoined edges besides the sides, path foot→top) |
| Regression | `play:all` once at the milestone (lean process) | as before |

---

## 6. Verify on the laptop
1. The branch compiles (task 1). New files: `LadderFaceGate.cs`, `SiegeOutcome.cs`, `NavIslandPatch.cs`. Edited:
   `SiegeAssault.cs`, `CampaignAssault.cs`, `SiegeLayer.cs`, `SiegeModule.cs`, `SiegeDiagnostics.cs`,
   `SiegeCampaignTest.cs`, `BattleSettings.cs`, `NavmeshImportPatch.cs` (an accessor), `ShipNavmeshFaces.cs` (an
   accessor). Check that `NavIslandPatch` builds with `AllowUnsafeBlocks` (it is on) and that no iterator contains
   unsafe code (C# 10).
2. Native member names used through reflection (log lines show MISSING when wrong): `UsableMachine.IsDeactivated`,
   `Activate()`, `SiegeWeapon.ForcedUse`, `SetForcedUse(bool)`, `SiegeLadder._queueManagerForAttackers`,
   `StartBattleAction.ApplyStartAssaultAgainstWalls(MobileParty, Settlement)`, `MakePeaceAction.Apply`,
   `EncounterManager.StartSettlementEncounter`, `MobileParty.Position` / `Settlement.GatePosition` (same type).
3. Native members used directly that I believe exist but didn't see used in this repo:
   `Agent.SetScriptedPosition(ref WorldPosition, bool, AIScriptedFrameFlags)` (used elsewhere in the repo: fine),
   `new WorldPosition(Scene, Vec3)` (used in diagnostics: fine), `Kingdom.All`, `MobileParty.IsLordParty`,
   `MapEvent.EventType`.
4. Semantics from memory: `BattleEndLogic`'s pull-back comparison (2.1 rule 2); `CampaignSiegeStateHandler`'s
   `SetNextSiegeState` cases; the native retreat path (2.2).
5. Engine: Q1–Q7 (3.5). The cave's stack alignment (4 pushes + `sub rsp, 0x28` from an entry rsp ≡ 8 mod 16) and
   that rax / volatile registers after a handled return are what callers expect.
6. Face indices the gate caches can go stale if faces below them are removed (a ship's navmesh going). A stale index
   only makes the once-a-second read-back log a false drift and re-switch by id, which is harmless. If it is noisy,
   re-read the indices on drift.
7. Thresholds (`SiegeOutcome`, 2.1) are first guesses. Tune them from T2/T5/T8's "decided" lines.

## 7. What is on the branch
- `CalradiaWorldEngine/src/Gameplay/Sieges/LadderFaceGate.cs`: 1.1–1.3.
- `CalradiaWorldEngine/src/Gameplay/Sieges/SiegeOutcome.cs`: 2.1.
- `CalradiaWorldEngine/src/Gameplay/Sieges/NavIslandPatch.cs`: section 3. Inert until mode > 0 and the prologue is
  filled in.
- `SiegeAssault.cs`: the gate at assault start and per frame; `Decide` on the rules (snapshot, progress); the
  pull-back walk; `Result.AttackersRepulsed`.
- `CampaignAssault.cs`: initial strengths and the keep door to the rules; it waits for `Settled`; it maps the
  repulse (2.2); reinforcements stop once the outcome is in; a status line with the reason.
- `SiegeLayer.cs`: the island patch prepared at `Begin`; the gate at `Finish`; `id start % 10` logged; the shadow
  check after the attaches; the whole re-flood at unload.
- `SiegeModule.cs`: the test arguments of section 5.
- `SiegeDiagnostics.cs`: gate, island patch and outcome lines.
- `SiegeCampaignTest.cs`: the decisive-end check, and `defend` mode.
- `BattleSettings.cs`: `siege_island_mode`, `siege_ladder_raise_after`, `siege_ladder_queue`, `siege_hold_seconds`,
  `siege_stall_seconds`, `siege_time_limit`.
- `NavmeshImportPatch.cs` / `ShipNavmeshFaces.cs`: read-only block accessors.
- `tools/world/siege_layer.py`: `local_ids` (1.5). The only part that ran: the id assignment was checked on sample
  ids.
