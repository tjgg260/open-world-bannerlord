# Offline unit tests

Fast tests for the mod's rule logic, with no game. CLAUDE.md section 1, rung 2: run them before any game run. They are the
referee: "it works" means the tests agree.

## Run

```
dotnet test tools/tests/CalradiaWorldEngine.Tests
```

Or every offline check before a run (the control-character check, the settings profile check, then the tests; the profile
check is reported but does not block yet, as main itself fails it: 81 problems on 2026-11-14). `tools/check_control_chars.py`
blocks: a raw control character in a tracked .py, .cs or .ps1 under tools/ or src/ is an escape that an edit wrote raw
(bake_entities.py:250's backspace for `\b`, found 2026-11-21); it takes seconds and needs no compile.
It also blocks on `tools/check_test_words.py --profile` and its tests: no lever on `tools/never_set.tsv` (a value a defect proved
wrong in a game run: D079's `road_ruts=1`) in the shipping profile. `run_autotest.ps1` runs the same lint on every run's words and
run files before it writes a ticket, and refuses the run (exit 4).

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\tests\prerun.ps1
```

Both compile, so the usual rule holds: not beside a running game. With the queue busy, run them in a no-game slot
(`queue_slot.ps1 -MaxMinutes 5`). A run takes seconds and builds only into `tools/tests/CalradiaWorldEngine.Tests/bin`, never
into a game module. One test only: `dotnet test tools/tests/CalradiaWorldEngine.Tests --filter "FullyQualifiedName~HouseRules"`.

## How it works

- `net472`, x64, C# 10: the same as `CalradiaWorldEngine.csproj`.
- No game DLLs. The project compiles the mod's own source files that hold no TaleWorlds types (the `Compile` items in the
  `.csproj`), plus stand-ins in `Stubs/`: `GameStubs.cs` (`Log`, `ModulePaths`, `AutoTest`) and `WorldStubs.cs` (the few
  members of game-typed classes that pure files name: `CampaignTicker.Hour`, `WorldClock.Now().Dark`, `SiegeAssault.Result`).
  `StubShapeTests` checks every stand-in, and every game constant a test copies as a literal, against the real source text.
  The tests run on the game's 1.5.6 or 1.5.7 alike, and while it is mid-update.
- Some tests read the mod's source as text (`SettingsLoadTimeTests`, `StubShapeTests`): they find `CalradiaWorldEngine/src`
  above the test's bin folder, so run them from a checkout (or a `git archive` of one), not from a copied bin.
- Packages: `xunit` 2.9.3, `xunit.runner.visualstudio` 4.0.1 and `Microsoft.NET.Test.Sdk` 18.12.0, pinned (approved
  2026-11-14). Ask the relay before adding any other.

## What is tested

| Tests | Mod code | Why |
|---|---|---|
| `TollLedgerTests` | `Gameplay/Wilderness/TollLedger.cs` (FrontierBehavior's toll table) | The 0.1 save-breaker (HOTFIX_0_1_1 row 11): an oversized table, the 24 h trim, the old-save cut on load, chunks the save archive can load |
| `BattleSettingsTests` | `BattleSettings.cs`, whole, with the shipping profile embedded as in the DLL | The profile as the base layer, `battle_settings.txt` over it, and `settings_parsed_cache` 0/1/2/3 reading the same value for every setting |
| `LootPlanTests` | `Gameplay/Logic/LootPlan.cs` (loot_bodies, R-59) | The field's loot laid on the man who wore each piece: the same item, else the same kind, else the least laden; goods spread; the dearest first |
| `AmbushPlanTests` | `Gameplay/Logic/AmbushPlan.cs` (ambush_parties, R-59) | Which road site a band takes against which quarry (reach, lead, corridor, strength edge, time in cover) and the spring test |
| `AmbushRulesTests` | `Gameplay/Logic/AmbushRules.cs` + the road-site gate and score in `AmbushPlan` | Who may lie in wait and who may be waited for, by level (level 2: calculating lords at war, two at most); the site's 3 m bank / 35 degree bend rule and score |
| `InnRulesTests` | `Gameplay/Logic/InnRules.cs` (R-88) | The meal's price, the "told of an inn" geometry and words, the travellers' stop (who, when, how long, how many) and its stable roll |
| `SightTests` | `Gameplay/Sight/SightRaster.cs`, `SightRules.cs` (R-92 line of sight) | The sight rules on fixture maps: ground, crests, forest thinning, walls, light, dust, hysteresis, hearing, symmetry, the file format, step bounds, last-known, the AI pair cache, crests; with env `CWE_SIGHT_MAP`, the builder's real map at a known place and the ray's cost |
| `MarchRulesTests` | `Gameplay/Party/MarchRules.cs` (R-89: `march_gait_world`, `march_paces`) | The gait by kind; walk-and-halt spells (the head averages the campaign speed, the 50 m leash through speed changes, halts of 45 s or more, phases spread); the accordion; the pace table and duty cycles; tiredness, stragglers, lame horses, all-out limits at 1x and 2x; the AI's pace table; the player's key and the burden; the save's packing |
| `RoadJoinTests` | `Gameplay/Roads/RoadJoin.cs` (R-125: `roads_move`) | Where a trip joins and leaves a road, its stretch's kept points in travel order, the slack, the simplification. |
| `RoadKnotsTests` | `Gameplay/Roads/RoadKnots.cs` (R-125: `roads_move`) | A village party in knots along the road: how many, in order, within 200 m, a gap between. |
| `MarchGoingTests`, `MarchDayTests`, `MarchCrossingsTests`, `MarchOrderTests` (one file, `MarchCampaignRulesTests.cs`) | `Gameplay/Party/MarchGoing.cs`, `GoingRaster.cs`, `MarchDay.cs`, `MarchCrossings.cs`, `MarchOrder.cs` (R-89) | The design's tables row by row: the going and its raster file, the march day and rest, bridge and ford halts, the ford save fix, the march order, scouts, the broad front |
| `CompassRulesTests` | `Gameplay/Logic/CompassRules.cs` (the HUD compass, R-95) | The strip's bearing maths, the wander table of COMPASS.md 6.1 row by row, the caps (a fix, a road, standing still), the easing and the wander curve, who sells the needle |
| `KeyRulesTests` | `Gameplay/KeyRules.cs` (the quicksave key, HOTFIX row 12) | The shipped quicksave_key is free in the key census of run 20261114_223703 (native, War Sails, ours) and in every key our code polls; F5's clash with native's order key 5 shown |
| `NavalGateRulesTests` | `Gameplay/Naval/NavalGateRules.cs` (the War Sails world gate; NavalWorld.Resolve) | The user, 11-15: "Ships on". `naval_world` (profile 1) opens the gate in a War Sails world with War Sails loaded; `naval_world=0` is the players' off line, under which the test routes work as before (the file words only in a module copy with sail_gate.txt; `sail_embark` never by the old "embark" rule). Profile and code default agree; the gate reads no naval_world.txt. |
| `ServiceRulesTests` | `Gameplay/Enlisted/ServiceRules.cs` (R-112, enlisting in a lord's army) | The rank ladder's thresholds both ways (soldier, veteran, sergeant, officer), promotion barred by three offences in a week, the pay table equals native's wage table by tier, pay day and arrears, the loot share by rank, the offence ladder (warning, stoppage, flogging, guardhouse, dismissal), the refuse rules, desertion against discharge and what each pays |
| `GateFaceRulesTests` | `GateFaceRules.cs` (gate_no_face_scan, R-121 D039) | Our gates never hand the engine a face id with no faces (it walks the whole navmesh for it): the rule, the per-settlement tally, and the source text of every place that gives a gate an id |
| `EnvmapMomentsTests` | `Gameplay/World/EnvmapMoments.cs` + the source text of `AtmosphereDirector.cs` (envmap_refresh; envmap_settlement and envmap_dawn_dusk retired 12-01, vc14 15b) | The environment refresh (200-270 ms over two frames) at a door or camp broken keeps 0.1's two-hour rule, a refused moment does not restart it, and the director sets a refresh nowhere but there and in the tests' force: no refresh asked in play, no screen watch, no retired switch |
| `ScreenReturnRulesTests` | `Gameplay/World/ScreenReturnRules.cs` + the source text of `ScreenReturnPreload.cs`, `BattleSettings.cs` and the shipping profile (screen_return_no_preload; D120) | The whole-world preload on a return from a screen is skipped only with the switch on, in the running open world, once it has rendered (never the load, a battle or a world that ended); the patch asks that rule, and the switch ships 0 |
| `FilePollTests` | `Gameplay/Playtest/FilePoll.cs` (snap_poll_worker, R-121 D054) | The snapshot request file is checked on a pool thread: the main thread reads a flag only, a yes is seen once, a stalled check is skipped not queued, and the switch sits before the old main-thread File.Exists |
| `PrewarmBodiesTests` | `PrewarmBodiesRules.cs` (prewarm_prefab_bodies, R-121 D055 b) | A placed prefab's physics shapes (through nested prefabs, cycles cut; the first module's definition wins) are queued when the prewarm scene lacks them. |
| `ResultFileWriterTests` | `Gameplay/Tests/ResultFileWriter.cs` (autotest_result_writer, R-121 D055 c) | autotest_result.txt off the main thread: posts never wait, lines posted during a write fold into one, the DONE line is written last on the caller's thread, failed writes are counted. |
| `RideCarryRulesTests` | `RideCarryRules.cs` (the ride's `ridecarry` test word, R-121) | The per-window line counts live pieces, tiles apart, and names the units held only by the 2.5-3.2 km removal margin, biggest first; units with no pieces are skipped |
| `StreamMarginRulesTests` | `StreamMarginRules.cs` (stream_margin_standin_m, R-121) | A whole settlement held only by the removal margin hides its pieces behind its stand-in past load radius + margin, and shows them again only back within the load radius; off, still loading, no stand-in or removing never hides |
| `WorldStaticsTests` | `WorldStatics.cs` (per-world static state, HOTFIX rows 35 and 36) | A static list of a world's agents left full through a load killed the game in the next town (row 36). The clears: nothing with the switch off, what held something is named with its count, a throwing clear does not stop the rest, a second run is harmless; and from the source: the two calls that run the clears are in place, every registration has its own `Class.Field` name, and none was lost in a merge (41). |
| `FieldRulesTests` | `Gameplay/Alive/FieldRules.cs` (R-121 week 5 P1: field work, `SARGOT_PEOPLE.md`) | The work-site row reads as `WorkSites.Of` read it before (radius default 7 m, lower-cased kind, facing in degrees) plus the crop column (winter, spring, fallow, grass, or spelled out); a crop only narrows `WorkCalendar`'s year (spring corn sown in spring, winter corn in autumn, fallow ploughed in summer, a fallow carries no harvest); the nearest four furlongs are picked allocation-free; 6 a furlong and 4 furlongs make the budget's 24. The season table is a proposal. |
| `CastleRulesTests` | `Gameplay/Alive/CastleRules.cs` (R-119 / week 5 P6a: a castle's garrison seen from outside) | Men shown by roster, guard spots and day phase (Usanc's 16 spots from `people_census.py`; castle_B2's 81 spots capped at 24; about half by night, never under two sentries, at most 14), the watch changing at Dawn and Evening only, two torches by night, post rank and which posts keep a man (the same every call), and when a castle is dressed at all. |
| `RoadLifeRulesTests` | `Gameplay/Alive/RoadLifeRules.cs` (week 5 P3/P4: road life and market-day flow) | Density by distance to the town, groups a kilometre by rank, the hour and market-day factors, the seeded kind and size of a group (same road and time, same group; the kind weights over 11,000 draws), and the caps (8 groups, 32 agents, 12 more on a market morning). |
| `PastureRulesTests` | `Gameplay/Alive/PastureRules.cs` (week 5 P2: a village flock's pasture) | Which of a village's nearest three pasture furlongs the flock grazes on a day (by distance, ties to the lower index, none within 900 m: -1, negative days in range) and the cap of 3 flocks (21 agents). |

| `SiegeOutcomeTests` | `Gameplay/Sieges/SiegeOutcome.cs` | When an in-place assault ends and who won: each of the seven rules at its edge, in order |
| `SiegeCampaignRulesTests` | `Gameplay/Sieges/SurrenderRules.cs`, `AttritionRules.cs` | A starving garrison's terms (chance, days, once), the siege camp's fever (risk, sick men, 25 a day) and desertion |
| `RoutineClockTests` | `Gameplay/Routines/RoutineClock.cs` | The settlements' day: its parts, the guard shifts, events once each, over midnight, a test's jump back |
| `HouseRulesTests` | `Gameplay/Properties/HouseRules.cs` | A town house's price and rent (rounding), the 90-day limit, the buy-out, the rent day's warning and lapse |
| `LootAmmoTollTests` | `Gameplay/Looting/PurseRules.cs`, `TollLedger` tolls | Battle purses always add up to the native gold; the caravan and the player's tolls |
| `KnowledgeRulesTests` | `Gameplay/Knowledge/KnowledgeRules.cs`, `Fact.cs` | What the world remembers and for how long; the capped store's order of forgetting; a long campaign within its caps |
| `SaveFormatTests` | `Gameplay/WarMarks/MoundSave.cs`, `SurrenderRules` save | Strings written into saves read back as written, in any Windows language (de, fr, tr), and damaged rows are skipped |
| `SurvivalRulesTests` | `Gameplay/Survival/SurvivalRules.cs` | The march's fatigue (14 h to full, dark, mud, thirst), rest, the quarter message, horses' grain and days short, the foragers' haul, the speed and morale penalties |
| `SpeciesTests` | `Gameplay/Wildlife/Species.cs` | The animals' table and the look-up an unknown id falls back through |
| `StubShapeTests` | the stand-ins in `Stubs/` | Each stand-in keeps the real declaration's shape |
Rules moved out of game code for these tests (each call site computes the same values in the same order, the same random draws
included; each test file has an "as before" test running the old inline expression beside the helper): `HouseRules`
(PropertiesBehavior), `PurseRules` (LootField.LayPurses), `TollLedger.CaravanToll` /
`PlayerToll` (Frontier, WildDialogue), `SurrenderRules` (SiegeSurrender), `AttritionRules` (SiegeAttrition), `SurvivalRules` (SurvivalBehavior), `MoundSave` (BattleMounds), `KnowledgeRules`
(KnowledgeBehavior).

## Adding tests

1. **Find the rule.** A method whose answer is arithmetic or a decision table, with edges: limits, rounding, days, saves.
2. **Already pure?** (no `TaleWorlds`, `HarmonyLib` or `SandBox` usings; it may use `BattleSettings`, `Log`, `ModulePaths`,
   `AutoTest`): add the file to the `.csproj`'s `Compile` items and test it as it is.
3. **Tangled with game types?** Move the pure part into a small static class in its own file next to it (`XxxRules.cs`), with
   no game usings: primitives in, primitives out. Have the game code call it, computing the same values in the same order
   (keep random draws where they were: pass the roll in). No behaviour change, so no switch. Copy the old expression into an
   "as before" test and compare over a wide range or many random cases.
4. **A pure file that names one or two game-typed members?** Add a stand-in to `Stubs/WorldStubs.cs` (same namespace and
   names, only those members) and a `StubShapeTests` check against the real declaration.
5. **A game constant in a test** (a share, a cap from a game-typed class): write it as a literal and add a `StubShapeTests`
   check that the source still says that.
6. **Process-wide state** (BattleSettings, a static clock): put the class in a named `[Collection]` so its tests don't run
   beside another class that changes that state. `[Collection("BattleSettings")]` for anything that reads settings defaults.
7. **An escaped bug leaves a test behind** (CLAUDE.md section 1): it must fail on the old code and pass on the fix.
8. Add a row to the table above. Then run the tests, and compile the mod (`-p:ModuleName=scratch`) in the same no-game slot.

## Code that needs the game's maths library

Mod code that uses `TaleWorlds.Library` (Vec3, MathF, MBMath) but no engine: `tools/tests/CalradiaWorldEngine.GameLibTests`,
a second project.

```
dotnet test tools/tests/CalradiaWorldEngine.GameLibTests
```

(`prerun.ps1` runs both.) It references the installed game's DLLs read only, from `bin\Win64_Shipping_Client`. Only
`TaleWorlds.Library` and its two managed dependencies are copied into its bin, and the mod's file is compiled unchanged.
`TaleWorlds.CampaignSystem` and `TaleWorlds.Core` are there to compile against only: a tested method must not touch their
types at run time. Without the game installed, the project builds with no tests in it, which is the clean skip. To add a file,
add a `Compile` item under the `HaveGameLibs` condition, and a test file in `Tests/`.

| Tests | Mod code | Why |
|---|---|---|
| `WorldClockTests` | `Gameplay/World/WorldClock.cs` | The shared dark flag (the sun below -6 degrees), day length through the year (15.6 h / 8.4 h at 46 N), noon due south, the light-curve hour, the moon, the season tables, the engine's sun fields round trip |
| `AutoSaveMomentTests` | `Gameplay/Save/AutoSaveMoment.cs` | When a due autosave is made (D064): today a wait menu or the world's return; with autosave_wait_menus_s only a wait menu, the return only after that long |

## Run logs: where the proof of a run id is kept

`%TEMP%\cwe_runs\<run id>_...` is the first place, but Windows' own temp cleaning can remove it. The same text (results, logs,
crash and hang files, thread samples; no pictures, no dumps) is gzipped into `%USERPROFILE%\cwe_run_archive\<run folder>\` by
`run_autotest.ps1` when a run ends. Backfill: `tools\archive_run.ps1 -AllUnder "$env:TEMP\cwe_runs"`. If the temp copy is gone, look there.
