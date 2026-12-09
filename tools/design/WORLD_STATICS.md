# Per-world static state (WorldStatics)

Status: built on `claude/world-statics-clear`, switch `world_statics_clear` default 0. Compiled clean in the shared slot
(3098a819, and 688e6ba1 with main merged in). Proven for row 36 by run 20261115_054145; an on/off pair of main's
eleven words (20261115_061953 / 20261115_065918); row 35 not yet shown by a run (see "How it was proven").
Owner: the port lane. Tracker: HOTFIX_0_1_1 rows 35 and 36.

## The problem

A static field outlives the world it was filled in. After a load, or a quit to the menu and a new game, it still holds
the last world's agents, entities, formations, teams and missions. Their managed objects are alive; their native side
is gone. The first call that reaches native memory through one of them reads freed memory.

- Row 36: `Alive.AlivePeople.Extras` kept the life systems' people through a load. The next world's crowd budget
  asked each `IsActive()`, which reads the native agent's state through a cached pointer. Once that memory was
  unmapped the game died with an AccessViolationException as a town's cast was set out (runs 20261115_011531,
  20261115_014325, 20261115_042559). It is in 0.1 and 0.1.1.
- Row 35: `MountLimit.ByAgent` kept the last world's agents the same way.

## The rule

Every static field that holds an `Agent`, a `GameEntity`, a `Formation`, a `Team`, a `Mission` or a `MissionObject`,
alone or in a collection, registers on the line after its declaration:

```csharp
private static readonly HashSet<Agent> Held = new HashSet<Agent>();
internal static readonly bool WorldStateHeld = WorldStatics.Register("PartyPresence.Held", Held);

private static Agent _patron;
internal static readonly bool WorldStatePatron = WorldStatics.Register("TavernBrawl._patron", () => _patron = null, () => _patron != null ? 1 : 0);
```

- A collection is passed as it is: its `Count` is what it holds and `Clear()` lets go of it. Anything else gives a clear
  and, when it can, a count of what it holds (a class's own reset: `Register("CityClutter._all", Reset, () => _all.Count)`).
- The name is `Class.Field`, as the source scan reads it.
- A static field initializer runs with its type's other statics, so the clear is registered before the field can have
  been filled. A type that is never used registers nothing and has nothing to clear.
- The clear is managed work only: `Clear()`, `= null`, or the class's own reset when it has one (it keeps the class's
  other counters in step). It must be safe to run twice and with the world gone. It never calls anything on what the
  field held.

## When the clears run

With `world_statics_clear=1`, twice:

1. As a world ends: `Gameplay/World/WorldExit.WorldEnds`, once, whichever of `OnEndMissionInternal` and
   `OnRemoveBehavior` comes first. This lets go of the last world's objects early and covers whatever reads a static
   between two worlds. A system whose own end code walks its list after this finds it empty and does nothing.
2. As the next world is about to open: `LivingWorld`, on the line before `MissionState.OpenNew`. No behaviour of the new
   world exists yet, so whatever the statics hold is stale by definition. This is the run that cannot be missed.

Each run logs one line, naming the fields that held something and how much:
`world statics: 35 per-world statics cleared as the world ended; 3 held something: AlivePeople.Extras 14, ...
(world_statics_clear)`, with the first failure if a clear threw. With the switch at 0 nothing is cleared; the registrations still happen (one list entry
a field).

## What is registered (41)

Collections of agents, from the coordinator's audit of 2026-11-15:
`AlivePeople.Extras`, `Hiding.Held`, `ArenaPocket.Doomed`, `FormationRecache.Tallies`, `FormationRecache.Counted`,
`CombatAnims.OwnSet`, `CombatAnims.Wishes`, `CombatAnims.Applied`, `PartyPresence.Held`, `Scouts.Riding`,
`Scouts.Chasing`, `VisitMissionEvents.Followers` (its own `Reset`), `SafeFade._pending`, `SiegeInfiltration._sight`,
`SiegePatches.FaceIds`, `MountLimit.ByAgent`, `TavernLife._seated`.

Collections of entities and missions, found by the same search:
`UsablePoints.Doomed` (its own `ResetDoomed`), `WallBreaches.Targets`, `WallBreaches.Prebuilt`, `NativeClimbs.Kept`,
`SiegeLayer.KeptNav`, `CityClutter._all` (its own `Reset`), `CropCalendar._all` (its own `Clear`), `MoverBodies.Pending`,
`VisitMissionEvents.Added` (mission behaviours a quest listener added: found by the unit-tests lane's scan).

Single fields:
`RoadsideTalk._agent`, `TavernBrawl._patron`, `Campfire._fire`, `RiderFocusPatch._rider`, `SkyMarkers._star`,
`CiviliansTeam._team`, `CiviliansTeam._for`, `SafeFade._for`, `SiegePatches._faceIdsFor`, `SiegeScope._insideMission`,
`SiegeDiagnostics._presentMission`, `Campfire._a`, `Campfire._b`, `MountProbe._rider`, `MountProbe._horse` (the last four
found by the unit-tests lane's scan of 2026-11-15).

Several of these already cleared themselves somewhere (CombatAnims, Scouts, FormationRecache, CityClutter,
CropCalendar, UsablePoints, SafeFade by comparing its mission). Registering them costs nothing and makes the rule one
rule. `AlivePeople.Extras`, `PartyPresence.Held`, `ArenaPocket.Doomed` and `MountLimit.ByAgent` had no clear at all.

## What is not registered, and why

- Scene caches that compare their scene with the current one before use: `PortalDoors._ownScene`, `WorldWater._scene`,
  `CultureAtmospheres._scene`, `SkyMarkers._scene`, `SceneLook._scene`. They validate themselves.
- `ProbeTiles.Placed`: reset with the table's own generation by `PrtWindow` at start, and read by workers; clearing it
  from another place would race them.
- `WorkerMarshal._rA`, `_rB`, `_rATeam`, `_rAMount`: set and cleared inside one replay call.
- `StaticMovers._watch`: a one-shot diagnostic list, null again when it has reported.
- `NavalBattleTest._enemyBefore`: a test's own field.

The source scan (the unit-tests lane, `tools/tests`) should fail on any static field of the six types that is neither
registered nor on this list.

## Each owner's part

The coordinator's entry of 15-11 04:31 in the shared log asks every lane whose name is above to read its field and post
whether a stale entry can be read after a load, and how. A registered clear makes the answer "no" from the next world's
opening on; it does not replace reading the code between a world's end and that opening.

## How it was proven

- Offline: the source scan (the unit-tests lane, `claude/static-mission-refs`), and `WorldStaticsTests` in tools/tests:
  the switch off clears nothing, what held something is named with its count, a throwing clear does not stop the rest,
  the two calls are in place, every registration has its own name. Run in the shared slot of 2026-11-15 06:31 on
  688e6ba1: 77 tests pass (its 12 among them), build 0 errors, harmonycheck 0, profile 904 keys and 0 problems.
- In game, row 36: run **20261115_054145**, `livingnew town_V1 1 9 play:tollledger,things_arena,saveload realpace
  set:world_statics_clear=1` on MiniHy, built from 3098a819 (the narrow guard `people_extras_mission_guard` is not in
  that tree). ALL PASS, the game quit by itself, no exception line, rgl_log_errors header only.
  - Three loads, each with its two lines. As the worlds ended:
    - `05:32:06.001 ... 34 per-world statics cleared as the world ended; 5 held something: SafeFade._for 1,
      CombatAnims.Wishes 109, CropCalendar._all 132, SkyMarkers._star 1, AlivePeople.Extras 134`
    - `05:34:14.108 ... 4 held something: CombatAnims.Wishes 73, CropCalendar._all 24, SkyMarkers._star 1,
      AlivePeople.Extras 11`
    - `05:39:24.354 ... 37 ... 4 held something: CombatAnims.Wishes 65, CropCalendar._all 144, SkyMarkers._star 1,
      AlivePeople.Extras 11`
    - at the quit, `05:41:35.635`: those four and `CiviliansTeam._team 1`, `CiviliansTeam._for 1`.
  - Every "is about to open" run found nothing held (the end run had already let go).
  - The step that killed the off arms ran: `05:36:16.247 people: crowd budget -- Sargot: native 59 strollers, 0 out, 0
    sent home for 14 extras`, and the visit went on for three minutes; things_arena PASS (both arms).
  - What was cleared formed again in each new world: "pole star: sprite made" and "crop calendar: the fields show
    summer" after every load.
  - Off arm: 20261115_042559 (`play:tollledger,things_arena`, no clear, no guard) died in that crowd budget.
- In game, the eleven-word line on main as merged (688e6ba1), one build, an on arm and an off arm:
  `livingnew town_V1 1 9 play:harmony,simulation,map,routend,places_load,tollledger,things_arena,townfight,bardsong,
  things_offer_save,saveload realpace`, the guard at 1 from the profile in both.
  - **On, 20261115_061953** (`set:world_statics_clear=1`): five loads and the quit, both lines round each; no exception
    line, no cwe_crash.txt; nine words pass. Held at a world end: `CombatAnims.Wishes`, `CropCalendar._all`,
    `SkyMarkers._star`, `AlivePeople.Extras` (122 at the first), `SafeFade._for`, `UsablePoints.Doomed` 263,
    `CiviliansTeam._team` / `._for`. The guard logged nothing beside the clear. After the clears the arena (both arms),
    the town fight, the bard's song, the offer's arm B and saveload's ground and place checks pass.
  - **Off, 20261115_065918** (no set: word): no exception line; the guard alone drops the stale extras
    (`06:48:31.717 people: 123 extras of an ended mission dropped`).
  - townfight fails the same check in both arms (`a guard comes to arrest the player ()`): it is the line's order
    (the word ran first in every run where that check passed), not the clear.
  - things_offer_save arm A's "the rider is still on his way after the load" fails on and passes off. It is a race:
    the rider starts beside the player and reached him under 16 s (on), 25 s (off) and 69 s (20261115_045823) after
    the world opened; the check is at 16 s. The arrival is decided on the campaign side (`Knowledge/Couriers.cs`),
    which reads no registered field. Not settled by a run.
  - things_arena fails off only, on the payout check (the practice ended with one man beaten): the clear was off.
- In game, row 35: **not shown by any of these runs.** No run has a "the mount cap failed" / "the stride hold failed"
  line with the clear on, but `MountLimit.ByAgent` held nothing at any clear, and the off arm 20261115_065918 has none
  either. Both arms say "mounted True" at places_load; the runs with row 35's lines (20261115_011531, _014325, _045823,
  20261114_213018) say "mounted False". The line fills the table only by chance. The cause by its stack (045823's
  cwe_crash.txt: `PartyBurden.Hold` -> `MountLimit.Set` -> `Apply` -> the walk over the table's keys ->
  `Agent.IsActive`) is a key of an ended world; a table emptied before the world opens cannot hold one. The R-89
  lane's play:saveload check is the instrument that fills the table before a load every time.
- Frames: none needed; nothing runs per tick.

## Not checked

- Row 35 by a run (above). 1.5.6. A quit to the menu and a new game (only loads were run).
- The fields that held nothing in the runs: 8 of the 38 registered ever held something, the other 30 were cleared
  empty, and 3 never registered (their types were not used). Sieges, scouts, ambushes, campfires and tavern brawls
  were not in the runs.
- Every owner's end-of-world code against an already empty list (read in full only for CiviliansTeam and SafeFade:
  both compare their mission before use, so a cleared pair and a stale pair take the same path).
- Statics of other types that hold these indirectly (a class with an Agent field, kept in a static list).
