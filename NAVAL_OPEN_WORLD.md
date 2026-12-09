# War Sails in the open world — plan

**2026-10-13: the ship research and spike are in "Research 2026-10-13" at the end of this file, the campaign side in
`NAVAL_CAMPAIGN_RESEARCH.md`, and the build path in `GAMEPLAY_PLAN.md` Phase 3. Section 3 below is the older plan.**

Status 2026-10-11. Branch `claude/naval-dlc-9b4feb`. Goal: the one native world scene includes War Sails' Nordvyg,
ports, the DLC's hideouts and real naval play (ships on the sea, boarding), not a separate naval mission.

## 1. Move the world onto the War Sails campaign map

The DLC does not just add land: its `NavalDLC/SceneObj/Main_map` is a different, larger map (16 x 65 = 1040 map
units against the base map's 16 x 53 = 848), and its `ModuleData/settlements.xml` (540 settlements) moves every one of
the 493 shared settlements by 90-150 units, unevenly (no global warp fits better than ~40 units rms = 2 km at 50x).
Hideouts were moved freely. With NavalDLC loaded the campaign -- and so the living world's parties -- runs in DLC-map
coordinates. Seas, coastlines, ports and Nordvyg only line up on that map, so the open world should be built from it.

The pipeline is map-agnostic, so this is re-running it with the DLC's inputs (all opt-in with `--naval` / `-Naval`):

| step | base map (today) | War Sails map |
| --- | --- | --- |
| map heights + battle index | `run_autotest.ps1 -Mode worlddata` -> `export/` | `-Naval -Mode worlddata` -> `export_naval/` (TerrainExporter picks the folder) |
| battle scene relief | SandBox `sp_battle_scenes.xml` | + NavalDLC's land scenes (`nord_battle_terrain_*`); naval ones (open sea, coastal, river) are for water battles |
| stitched heights | `build_stitched_world.py --heights-only` -> `cells/`, `world_meta.txt` | `--naval --heights-only` -> `cells_naval/`, `world_meta_naval.txt` |
| settlements | SandBox `settlements.xml` | NavalDLC `settlements.xml`, DLC positions, DLC scene choices (`*_navalraid` villages, `empire_castle_g`...) |
| native scene | `build_native_scene.py ...` | `... --naval [--ports]`; loads only with `-Naval` |
| distant stand-ins | SandBox Main_map models | NavalDLC Main_map models (has the Nord ones) |

Cut-over (with the main session, which owns `cells/`, `world_meta.txt`, `cwe_pilot`): build the full naval heights,
rebuild the pilot/world scenes with `--naval`, then make the DLC map the default (and update LivingWorld's
`MapToScene`, which still has the old 20x constants). The base-map path stays for vanilla-only runs.

## 2. Ports

Each coastal settlement has a `port` location (a shipyard scene: `nord_shipyard`, `empire_shipyard`, ... 29 ports in
7 scenes) and a `port_posX/Y` on the map. `--ports` places that scene at the port position as its own placed
"settlement" (kind `port`, id `<settlement>_port`): terrain, props, navmesh, baked like a village. Next: orient the
shipyard so its water side faces the sea (today it faces away from its town), and keep the docks' water plane at the
world's sea level (the builder levels a scene to the land around it; a port must be levelled to the sea instead).

## 3. Ships on the sea

What the DLC has (NavalDLC.dll, reflected):
- `MissionShip` (MissionObject): one ship -- hull prefab from `ship_hulls.xml` / `mission_ships.xml`, physics through
  `NavalPhysics` (ScriptComponent: buoyancy on the `OceanWave2Sine` wave field), sails (`MissionSail`), oars
  (`ShipOarMachine`), helm (`ShipControllerMachine`), its own deck navmesh (`GetDynamicNavmeshIdStart`,
  `SetAbilityOfFaces`), anchor, damage/sinking.
- `NavalShipsLogic` (MissionLogic): owns every ship of the mission, ship <-> formation assignment, collisions,
  ramming, boarding/bridges (`OnBoardingOrder`, `OnBridgeConnected`, `ShipAttachmentMachine`), boundaries.
- `NavalAgentsLogic`: which agent is on which ship, reserves per ship, transfers between ships.
- `WaveParametersComputerLogic`, `NavalTrajectoryPlanningLogic` (ship AI paths), `NavalFloatsamLogic`,
  `ShipCollisionOutcomeLogic`, `NavalBattleEndLogic`, `NavalBoundaryForceFieldLogic`.
- `NavalMissions.OpenNavalBattleMission(MissionInitializerRecord)` and friends build a mission from these.

Approach, cheapest first:
1. **Sea surface.** The world scene's water is the template's flat plane at the stitched sea level. Copy the water
   setup of a DLC sea scene (`battle_terrain_opensea_*`: water prefab from `water_prefabs.xml`, wave/atmosphere
   parameters) into the world scene the way the builder already takes layers/atmosphere from its template, so the sea
   renders with waves and `NavalPhysics` has a wave field to float on.
2. **Static ships** at the ports: hull prefabs placed like settlement props (bake), with `NavalPhysics`/machines stripped
   -- moored boats to walk on. Proves the hull/deck navmesh loads in the world scene.
3. **One live ship.** Add `NavalShipsLogic` + `NavalAgentsLogic` + `WaveParametersComputerLogic` to the open-world
   mission (OnMissionBehaviorInitialize, only when NavalDLC is loaded and the scene was built `--naval`), spawn one
   `MissionShip` from a ship origin (the DLC's `IShipOrigin`; the player's fleet when the living world runs) at a port
   and put the player at the helm. Risks: these logics expect a naval mission (boundaries from the scene's naval
   spawn paths -- give them a boundary polygon around the sea in view; deployment phase -- skip via
   `SetDeploymentMode(false)` / `OnDeploymentFinished`); the world's 50x scale makes seas tens of km wide, so ship AI
   and boundaries should only cover the region near the player (like settlements are streamed by distance).
4. **Boarding and sea battles.** An encounter at sea in the living world (the bridge already polls the campaign for
   map events) spawns both sides' ships around the player instead of opening the DLC's naval battle mission; the
   DLC's ship AI, ramming, hooks and bridges then run inside the world mission. Agents on a deck use the ship's
   dynamic navmesh, so the open world's agent count (agent cap work) matters: a 3-ship fight is ~300 agents.
5. **Landing.** Crews step from deck to the world navmesh at ports and beaches: the ship's deck navmesh must connect to
   the world's (the DLC connects ship navmeshes to each other with bridges; ship <-> land needs the same at docks).

Open questions to RE before step 3: what `OpenNavalBattleMission` adds beyond the logics above (view behaviours,
`NavalMissionState`), whether `NavalPhysics` needs the scene's ocean flags set at scene load, and how the DLC's naval
raid mission (`NavalRaidMissionController`: ships landing at a village) mixes land and sea -- it is the closest thing to
the open world and the best template.

## 4. Hideouts

The DLC moved the hideouts (and adds sea-bandit ones, `sea_bandit_*_sv`). They are settlements with a hideout scene;
after the cut-over they can be placed like villages (same `--settlements` path, kind `hideout`) -- their scenes need
harvesting like the rest.

## Research 2026-10-13: ships inside the open-world mission

Static research on v1.5.5 + War Sails (decompiled NavalDLC.dll / NavalDLC.View.dll with ilspycmd; native RVAs for
`TaleWorlds.Native.dll` SHA256 `4c2054c5...`, see NATIVE_FINDINGS.md). The campaign side (ships on parties, embarking,
ports, PortState, naval map events) is in `NAVAL_CAMPAIGN_RESEARCH.md`.

### What `UsesNavalSimulatedWater` does
- It is `AtmosphereInfo.NauticalInfo.UsesNavalSimulatedWater`, part of the atmosphere the mission record hands to the
  engine (`MissionInitializerRecord.AtmosphereOnCampaign`). The native struct layout (registry function `0x4a93c0`):
  `nautical_info` at atmosphere `+0xAC`; inside it `wave_strength +0`, `wind_vector`, ..., `is_river_battle +0x14`,
  `is_inside_storm +0x18`, `uses_naval_simulated_water +0x1C`.
- The campaign sets it itself: `DefaultMapWeatherModel.GetAtmosphereModel(pos)` gives 1 when the map face under `pos` is
  River / Water / OpenSea / CoastalSea, else 0. The DLC's missions force it to 1 (`NavalMissions.OpenNaval*Mission`).
  Our world takes the atmosphere at the main party's position, so it is 0 whenever the party starts on land.
- The engine reads it **once, at mission load**, in the record's atmosphere callback `0x5ae520` (installed by mission
  init `0x5acbb0`), and only when `is_river_battle` is 0:
  - **1**: the water strength comes from the record (the campaign's wave strength) through `SetWaterStrength`
    (`0x1b25c0`: `scene+0x4318`, dirty flag `+0x43a9`), and the record's wind vector becomes the scene's global wind
    (`[scene+0x40ad8]+4`, normalised; this is what `Scene.GetGlobalWindVelocity` returns and the sails use).
  - **0**: the strength comes from the scene file (`water_strength`) when the scene has water properties
    (`scene+0x4358 > 0`), else a default; and when it has none, the water's **wind dependency** (`scene+0x431c`, 1.0
    from the scene constructor; console `set_water_wind_dependency` = `0x55f730`) is set to 0, giving calm,
    wind-less water.
- Afterwards it is never read again, so the choice is made at open time. That is fine: `LivingWorld.OpenWorldMission`
  builds the record, and `NavalWorld.PrepareRecord` sets the flag there. After start, `Scene.SetWaterStrength`,
  `Scene.SetGlobalWindVelocity` / `SetGlobalWindStrengthVector` are live managed setters; only the wind dependency has
  no managed setter (a direct write of `scene+0x431c` + `+0x43a9 = 1` would do it).
- `cwe_naval_world` already has DLC water: `water_properties` with `wat_naval_sea_g`, level 26.9, strength 5.0, wind
  dependency 0.9 (the DLC's open-sea scenes use `wat_naval_ocean_g`, strength 2, dependency 1, and `wind_meters`
  instead of our `wind`).

### What NavalMissionState / NavalMissionScreen add
- `NavalMissionState.OpenNew` = `MissionState.HandleOpenNew` + `Mission.SetCloseProximityWaveSoundsEnabled(true)` +
  `Mission.ForceDisableOcclusion(true)`, then pushes the state. Both are public `Mission` calls we can make on our own
  mission. Occlusion is off in naval missions (the culler and moving hulls); the open world keeps it on.
- `NavalMissionScreen` only overrides `CanViewCharacter` / `CanToggleCamera` (off while steering a ship) and the
  teleport cheat. Rendering water is not in the screen; it is the scene's water renderer.
- Ship camera and keyboard steering are a mission **view**, `MissionShipControlView` (Gauntlet override
  `MissionGauntletShipControlView`): it reads the keys, calls `PlayerShipController.SetInput(...)` and moves the camera
  (back / shoulder / front modes). The DLC adds it to its own mission names through `[ViewMethod("NavalBattle")]` etc.
  Our "SimpleMountedPlayer" mission does not get it; add it with `MissionScreen.AddMissionView(
  ViewCreatorManager.CreateMissionView<MissionShipControlView>(...))` for free play.
- `OpenNavalBattleMission` pushes a **second** mission state. Naval battles in place therefore mean adding the naval
  logics to our mission, never calling the DLC's openers.

### Ship logics in our mission (what they need)
- `NavalShipsLogic` owns every `MissionShip`. Needs nothing at construction. `AfterStart` enables sea path-finding only
  when `Mission.IsNavalBattle || IsNavalRaidBattle` (= `MissionTeamAIType`), so AI ships in the open world steer
  without sea navmesh path-finding (straight-line targets) unless that is set.
- `NavalAgentsLogic` builds per-team data at `EarlyStart` from `Mission.Teams`; our teams are made later
  (`OpenWorldBattles.AfterStart`), so call `UpdateTeamAgentsData()` once they exist. It also adds
  `AgentNavalComponent` + `AgentNavalAIComponent` to **every** agent created.
- `MissionShip.InitForMission` takes its formation from `Mission.GetTeam(side)` (player / `PlayerAllyTeam` /
  `PlayerEnemyTeam`), one ship per formation (max 8 per team side), registers fixed-tick and collision-filter callbacks
  on the scene, and makes the ship AI-controlled. `NavalAgentMoraleInteractionLogic` is optional (null-checked).
- `NavalTrajectoryPlanningLogic` (AI paths), `ShipCollisionOutcomeLogic` (ramming outcome), `NavalBattleEndLogic`,
  `DefaultNavalMissionLogic` (deployment), `WaveParametersComputerLogic` (a debug wave analyser; nothing reads it) are
  only needed for battles.
- The DLC's game models (`NavalAgentStatCalculateModel` etc.) are registered globally when the DLC is loaded.

### Ship origins, crew, helm
- `IShipOrigin` (TaleWorlds.Core) is implemented by the campaign `Ship` itself, so a party's ship is spawned directly:
  `NavalShipsLogic.SpawnShip(MobileParty.Ships[i], frame, team, formation, spawnAnchored)`. The prefab comes from
  `ShipHull.MissionShipObjectId` -> `MissionShipObject.Prefab`; damage in the mission writes back to the campaign ship.
- Controls: `MissionShip.SetController(Player | AI)`; `PlayerShipController.SetInput(ShipInputRecord)` takes
  rowers (forward / back / left / right), rudder (-1..1) and sails (raised / square sails raised / full);
  `AIShipController.SetTargetPosition / SetTargetState / SetTargetShip[WithOffset]`.
- Helm: `MissionShip.ShipControllerMachine.PilotStandingPoint`. When the player agent uses it,
  `MissionShip.UpdateController` switches the ship to the player controller (and back to AI if the ship's formation
  is AI-controlled).
- Oars push only when an agent is on the oar (`MissionOar.IsUsed`); sails push from the scene's global wind with no
  crew. Crew reach the oars through `ShipOrder.FormationJoinShip(formation)` + `SetShipOrderActive(true)`; native
  battles spawn crews through `NavalAgentsLogic` (`AddTroopOrigins`, `AssignTroops`, `SpawnNextBatch`).

### What the spike found in game (2026-10-14)
Results and costs are in `GAMEPLAY_PLAN.md` Phase 3, "Spike result". Engine and DLC behaviour learnt from it:
- **Behaviours added from `MBSubModuleBase.OnMissionBehaviorInitialize` never get `OnBehaviorInitialize`.**
  `Mission` runs that loop first (Mission.cs `MissionBehaviors[i].OnBehaviorInitialize()`), then calls the submodules.
  `NavalWorld.AddNavalLogics` calls it itself, in order. This holds for every behaviour this mod adds that way.
- **`SailWindProfile`** is a static table that the DLC's mission controllers create in `OnBehaviorInitialize` and free
  in `OnMissionStateFinalized`. Without it `MissionSail.InitSailRotationAccordingToWindDirection` throws inside
  `MissionShip.InitForMission`. The half-built ship then crashed the game about 25 s later.
- **`Mission.IsDeploymentFinished`** gates `MissionShip.UpdateController` (helm to player, back to AI) and
  `ShipOrder.Tick` (crew to oars). Only the internal `Mission.OnDeploymentFinished` sets it, when a battle's initial
  spawn completes. The open world sets the flag alone by reflection (`NavalWorldLogic`): broadcasting
  `OnDeploymentFinished` would also reach every streamed settlement's siege machines.
- A ship spawned after deployment must call **`MissionShip.FinalizeDeployment(true)`** itself: oar, helm, hook and
  bridge machines, wake and spray, `IsDeployed`.
- **Crew in a formation need a `HumanAIComponent`.** Native battles add it through `AgentHumanAILogic`. Without it,
  `Agent.set_Formation` throws in `ParallelUpdateCachedAndFormationValuesForAIAgent`, and the half-built agent crashed
  the game.
- The helm: taking `ShipControllerMachine.PilotStandingPoint` (`Agent.HandleStartUsingAction`) is enough once
  deployment is finished. `UpdateController` switches the ship to `PlayerShipController` and turns off the formation's
  AI control.
- **AI ships ground.** `NavalShipsLogic.SeaPathfindingEnabled` is set only when `Mission.IsNavalBattle ||
  IsNavalRaidBattle`. Otherwise `AIShipController` heads straight for its target and runs onto shoals. An uncrewed AI
  ship also leaves its sails furled (it only rows) unless `MissionShip.SetCustomSailSetting(true, SailInput.Full)`.
- **Spawn time is in the scripts.** `NavalShipsLogic.SpawnShip` took 3.5-4.3 s per ship, the same for a hull spawned
  seconds before. `GameEntity.Instantiate` of the same prefab without script callbacks took 46 ms.
- **Wind.** With `UsesNavalSimulatedWater = 1` the scene still kept the wind from its file: `wind` 1.505, 1.317,
  read back as 7.8 m/s. The campaign's record wind (-0.26, 0.01) did not take. `NavalWorldLogic` sets the water
  strength from the wind as the DLC does (7.8 m/s -> 2.6). Setting the wind from the campaign weather is
  `Scene.SetGlobalWindVelocity`.
- Adding `MissionShipControlView` to a running `MissionScreen` (`AddMissionView` + `OnBehaviorInitialize`) with the
  hero already at a helm crashed the game within a frame. Attach it when the screen is built.
- `PlayerShipController.SetInput(ShipInputRecord)` from a `MissionLogic` tick drives a ship reliably, which is what
  mirrored and scripted ships need.

## The ship-spawn freeze: where the time goes (2026-10-14)
Measured with the `navalspawn` test (`livingnew town_EN1 1 12 navalspawn`, `NavalSpawnTest`):
- five hulls are spawned one after another near town_EN1;
- per spawn, Harmony timers on the DLC's steps and a main-thread native sampler (`SpawnProfiler`, built on
  `HangSampler.SampleMainThread`).

**Where the time goes.** Nearly all of a 3.5-4.3 s spawn is in `MissionShip.OnInit` → `AttachDynamicNavmeshToEntity`.
Three steps each walk all 3.55M navmesh faces of the War Sails world; they are fine in a 4 km battle scene.
- **Face switching.** `Scene.SetAbilityOfFacesWithId` (native `0x4c6560` → `0x402040`).
  - `MissionShip.SetAbilityOfFaces` loops 49 ids and runs twice (`AttachDynamicNavmeshFromMachines`, then
    `MissionObject.OnInit`), plus the conditional id: **98 calls** at about 26 ms each, **2.5-2.7 s**.
  - **Fixed:** `ShipNavmeshFaces` (Harmony). It records the face block each import appends (the scene's face vector
    `scene+0x3218` only grows) and switches an id's faces by index (`SetAbilityOfFaceWithIndex`); ids with no faces return
    at once. Measured 0-1 ms for the 98 calls. The deck navmesh still works: crew walked to 7 oars.
- **Attaching.** `AttachNavigationMeshFaces` (`0x4b1640` → `0x40f490`) walks `scene+0x3218` comparing each face's
  id (`face+0x130`).
  - 5-10 calls a ship (deck and boarding points): **0.6-1.0 s**.
  - **Fix written, untested:** `NavmeshScanPatch`. A native detour at `0x40f563` (`33 f6 48 89 74 24 28`) starts the
    walk at the ship's block, set per call from a Harmony prefix; 0 means the whole array, the native behaviour.
  - The managed face APIs (`get_nav_mesh_face_count` `0x4ca510`, `get_id_of_nav_mesh_face` `0x4c99c0`) read the same
    vector, so the indices match.
  - The block is revalidated before every hint.
- **Importing.** `ImportNavigationMeshPrefab` (`load_nav_mesh_prefab` `0x4c6710`): **0.7-0.85 s**, and 3-8 s for the
  first ship of a run.
  - It runs a merge (`0x3fea30`, 1,769 instructions, partly scene-wide), then `0x3fd850`, which recomputes every face of
    the scene: it calls `0x3f9fa0` for each face of `scene+0x3218`, plus two more scene-wide vectors.
  - **Fix written, untested:** `ShipNavmeshPool`. It imports deck navmeshes ahead, at their own dynamic id block, with
    the faces off; a spawning ship takes a block (Harmony prefix on `MissionShip.AttachDynamicNavmeshToEntity`).
  - A native alternative for later: limit `0x3fd850` to the faces just appended (same vector), and find the scene-wide
    part of the merge.
- **The rest is small:**
  - `GameEntity.Instantiate` of the prefab: 1-2 ms;
  - `CleanNonExistingUpgrades`: 15 ms;
  - `InitForMission`: 4-24 ms (157 ms cold);
  - `FinalizeDeployment`: 2-19 ms.

The first run of the next naval turn checks the two untested fixes:
- `navalspawn` (ships 1-2 on the original path, then a pool preload, ships 3-5 importing, ships 6-7 from the pool);
- worst frame per spawn, memory, and crew on ship 6.

## Next steps: implementation specs (2026-10-14)
Code goes in `src/Gameplay/Naval/`. Every ship spawn goes through `NavalWorldLogic.Spawn`, with the face fix, the scan
patch and the pool. Tests extend `navalspike` / `navalspawn`.

### A. Steering view, built with the screen (in code, untested)
- `GameplayHost.CampaignWorldViews` (Phase 0's view list for the open world) returns
  `NavalWorld.ShipControlView(mission)`: the DLC's `MissionShipControlView` through `NavalViewCreator`, so the Gauntlet
  HUD comes with it. It is null when naval play is off.
- The views get `OnBehaviorInitialize` before the naval logics exist, so `AddNavalLogics` calls it again on the view
  (it only looks up `NavalShipsLogic`).
- From then on the native flow works:
  - taking a helm (`OnObjectUsed`) hands the keys to the ship: W/S oars, A/D rudder, sail settings;
  - the ship camera modes;
  - leaving the helm gives them back.
- Test: free play with `naval_world.txt`; an unattended run checks that the view exists and that its `ControllerMachine`
  is set after boarding.

### B. Ports and moored ships
- **Where.** `Settlement.PortPosition` (map) → scene.
  - The DLC's shipyard scenes have dock pieces (`dock_base_a`, `dock_part_a`) but no mooring markers, so mooring spots
    are computed: the builder (`build_native_scene.py --ports`) places the port scene facing the sea and levelled to sea
    level, and writes up to 4 berths per port into `native_ports_<scene>.tsv`.
  - A berth is a frame along the dock edge, at least 6 m deep (the `FindSea` test), heading out to sea.
  - At runtime, a missing berth falls back to `FindSea` from the port position.
- **What.** The player's parked fleet (`MobileParty.Anchor`, when its `Settlement` is this port or `Position` is near)
  and a few ships of the shipyard stock (`Town.AvailableShips`), 2-3 per port.
- **How.** Within ~1 km of the player, visual ships:
  - `VisualShipFactory.CreateVisualShip(prefab, scene, slots, seed, hpRatio, sail colours, createPhysics: true)`, so they
    bob on the waves (`GauntletPortScreen` floats ships this way);
  - no navmesh, no logic;
  - streamed in and out like settlement props, by `NavalPortStreamer` (new `MissionLogic`).
- **Becoming live.** A visual ship turns into a `MissionShip` only when it is boarded (C). The pool must already hold
  its hull's deck navmesh: preload one block per hull of the player's fleet at world load, and refill when the game
  already stalls (a menu, a conversation, entering an interior).
- **Cost.** Visual ships are mesh-only: tens of MB, no CPU.
- **Test.** At town_EN1's port, the moored fleet is visible and floating, and walking away unloads it.

### C. Boarding by your own party
- **Prompt.** An `IInteractionHandler` ("board") on Phase 0's `InteractionHub`: looking at a moored ship of the player's
  fleet within ~20 m of its berth gives "[F] Board".
- **Boarding:**
  1. The visual ship is replaced by a live `MissionShip` at the same frame (pooled navmesh, anchored).
  2. The hero is placed at the deck's captain frame (`GetCaptainSpawnGlobalFrame`; a mounted hero comes aboard on foot)
     and takes the helm through the native standing point.
  3. Phase 1's `EscortColumn` hands its agents over: they fade out ashore and respawn on deck at the crew frames
     (`GetNextCrewSpawnGlobalFrame`), up to `MainDeckCrewCapacity`. Each gets a `HumanAIComponent`, joins the ship's
     formation and is added with `NavalAgentsLogic.AddAgentToShip`.
  4. `ShipOrder.FormationJoinShip` + `SetShipOrderActive(true)` + `SetOrderOarsmenLevel` send them to the oars. The rest
     of the roster stays "below deck", as natively: up to `TotalCrewCapacity`, not spawned.
- **Casting off.** Weighing anchor (the helm view's key, or leaving the berth by 15 m) calls
  `MainParty.SetSailAtPosition`; the party is at sea from then. `OpenWorldPlayer` already writes sea positions while at
  sea. `EscortColumn` must stay off while `IsCurrentlyAtSea`.
- **Landing** (any coast):
  1. When the hero walks off the deck onto the world navmesh (not on the ship's faces, `GetIsAgentOnShip` false, within
     30 m of the hull): `MainParty.DisembarkToPosition(map pos)`. Teleports never trigger the campaign's own coast check.
  2. The ship anchors where it is and becomes the parked fleet (`Anchor` takes the party's position on disembarking, and
     `SetLastUsedDisembarkPosition`).
  3. The deck crew fade out and `EscortColumn` forms ashore again.
  4. Boarding the parked ship again is C from step 1, without the visual swap.
- **Other ships of the fleet.** They follow as AI ships with skeleton crews (`AIShipController.SetTargetShipWithOffset`
  on the flagship), live only within ~1 km.
- **Test.** `navalboard`: board at a berth, cast off, sail 60 s with the escort rowing, land on a beach, check the
  campaign state (`IsCurrentlyAtSea`, `Anchor.Position`) at each step.

### D. At-sea campaign parties as ships
`PartyMirror` (LivingWorld.cs) skips `IsCurrentlyAtSea` parties. A new `NavalPartyMirror` (`MissionLogic`, 1 s
cadence) takes them, in three rings around the player:
- **Live, under ~1.2 km.**
  - The party's `FlagShip` (plus up to 2 more for fleets over 3 ships) as an AI `MissionShip` on a neutral team. It is
    spawned through the pool, beyond view range or behind the camera where possible.
  - Steering follows the campaign, not a straight line: each 2 s, `AIShipController.SetTargetPosition` toward the party's
    next path point on the campaign's sea navmesh (`MobileParty.Path` / `NextTargetPosition`, map → scene). The campaign
    path already avoids land, so ships don't ground the way the spike's AI ship did. The scene's own sea path-finding is
    off outside naval battles.
  - Sails are forced (`SetCustomSailSetting(true, Full)`); crew agents only within ~300 m (a skeleton crew from the
    roster, rowing).
  - Speed check: a ship far behind its party (over 200 m, out of view) is teleported along the path
    (`NavalShipsLogic.TeleportShip`), the `PartyMirror` straggler rule.
- **Visual, ~1.2-4 km.** A floating visual ship (as B), moved to the party position every second. No physics or
  navmesh: cheap.
- **Gone, beyond 4 km.** A ship leaving the live ring is removed (`NavalShipsLogic.RemoveShip`).
  - Check in the test whether its navmesh faces leave the scene vector; if they stay, return the block to the pool.
  - `ShipNavmeshFaces` / `NavmeshScanPatch` drop a block that moved.
- **Transitions.** When the party lands (`IsCurrentlyAtSea` turns false), the ship anchors and is left as a visual ship;
  the men come ashore as the usual `PartyMirror` walkers. Embarking is the reverse.
- **Budget** (spike numbers): ~0.6 ms of frame time and 26-43 MB a live ship, so about 15-20 live ships near the player.
  The pool must hold a block per hull in reach: preload, at world load, the hulls of every at-sea party within ~10 km,
  and refill in stalls.
- **Test.** `navalmirror`: sail the player's ship through a sea lane. Count live and visual ships against the campaign's
  parties at sea, check no ship grounds, and check the worst frame when a ship goes live (under 50 ms once the pool and
  the scan patch hold).
