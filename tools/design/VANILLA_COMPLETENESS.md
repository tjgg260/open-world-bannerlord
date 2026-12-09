# Vanilla completeness (VC1-VC6): implementation plans

Design only (cloud session, 2026-10-15, branch `claude/cloud-vc-designs`). Nothing here has been compiled or run: there
is no Bannerlord install in the cloud container. The row is GAMEPLAY_PLAN.md "VC". **Sandbox only:** the main
storyline and the War Sails story are out of scope.

The design rules this follows (GAMEPLAY_PLAN.md, top and "Roadmap decisions"):
- physical first, with a menu only for what has no physical form;
- no loading screens and no teleports in the world;
- real-time travel, waiting is the only time skip;
- real-size parties.

**How sure each name is:**
- **known**: the name is in our code, or in our research notes with a file and line
  (NAVAL_CAMPAIGN_RESEARCH.md, NAVAL_OPEN_WORLD.md, tools/design/WISHLIST_*.md, the Phase 4 audit).
- **verify**: recalled from the v1.x decompile but not checked against v1.5.5. Check the name, the signature and the
  behaviour in the decompile (`decomp155\`) before writing code against it.

Each section gives:
1. what we already have;
2. the native entry points;
3. the build, step by step;
4. the Harmony patches;
5. the `play:` test;
6. the risks;
7. what to verify on the laptop.

The recommended order and the sizes are at the end.

---

## 0. Shared groundwork (used by several items)

### 0.1 The three seams we already use
Every VC item reuses one of these. No new mechanism is needed.

| Seam | Where it is today | Used by |
|---|---|---|
| **Hand-off from `OpenWorldBattles`**: `StartBattles` skips a player MapEvent that another system owns (`CampaignAssault.Owns(ev)`) | `src/OpenWorldBattles.cs:262` | VC1 (`NavalFight.Owns`), VC2 (`RaidPresence` only shows; the fight itself stays in `OpenWorldBattles`) |
| **Prefix on a native mission opener**: run the fight in place, `__result = Mission.Current; return false`, and let the call through when we can't | `Gameplay/Sieges/SiegePatches.cs` (siege and lord's hall), `GameplayPatches.OpenConversationMissionPrefix` | VC1, VC2 (sea raid), VC3, VC4 |
| **A physical action runs a native menu option**: the menu shows over the world (`OpenWorldMenus`), or its option is run by id | `SiegeCampaignTest.Invoke("menu_siege_strategies_lead_assault")`, `SettlementPresence.EndVisit` (the leave option) | VC2 (hostile actions), VC3 (join the tournament), VC6 (besiege, manage town) |

### 0.2 New pieces worth building once (in the first VC turn that needs them)
1. **`MissionOpenerGuard`** (`Gameplay/Patches/MissionOpenerGuard.cs`).
   - A logging prefix on every native mission opener that can be reached in the world:
     - `CampaignMission.Open*` (all statics);
     - SandBox's `CampaignMissionManager` methods (found through the interface map, as `SiegePatches` does);
     - `SandBoxMissions.Open*`;
     - War Sails' `NavalMissionManager` (verify the name) and `NavalMissions.Open*` (known).
   - A specific prefix (siege, tournament, ...) runs first. The guard sees only the calls nobody handled.
   - It logs the opener, its caller (one `StackFrame`, for the log only) and the active quest, if any.
   - It counts the calls into `GameplayHost.UnhandledOpeners` and shows one message on screen.
   - **Fallback:**
     - a battle opener goes to the native simulation ("send troops": `SimulationView` exists);
     - anything else is let through as today: native pushes a second `MissionState` over the world.
     - The second mission is the one sanctioned loading screen. It is logged as a known issue, never silent.
   - Phase 0's notes say what that push needs to come back cleanly: restore `Mission.Current`, `MissionState.Current`
     and `CampaignMission.Current` on pop.
   - This is VC4's census at runtime, and the safety net for VC1-VC6.
2. **Naval guard in `OpenWorldBattles`, needed before VC1.**
   - Today a player MapEvent at sea (`MapEvent.IsNavalMapEvent`, known) would be fought as a land battle: men spawned on
     the water.
   - An AI sea battle within 450 m would be "shown" the same way.
   - Until VC1 lands:
     - skip naval events in `StartShownBattle`;
     - send the player's naval events to the native simulation.
   - It is one condition in `StartBattles` (two lines).
3. **`NativeMenuAction.Run(menuId, optionId)`** (`Gameplay/Menus/`).
   - Switches the current (hidden visit) menu to `menuId`, runs the option's condition and then its consequence, as
     `GameMenuManager.RunConsequencesOfMenuOption` does (known: used by `SettlementPresence.EndVisit`).
   - Then switches back to the visit menu if the consequence didn't move on.
   - Used by dialogue lines and interaction prompts that stand in for menu buttons.
4. **Visit mission-start shim** (VC3, VC4; see 4.3).
5. **`MissionFightHandler` in the world** (VC4; see 4.3).

---

## VC1. Naval battles (fleet against fleet at sea)

**Goal.** A hostile encounter at sea is fought in place:
- by the ships that are already on the water around you;
- on War Sails' own ship logic (ramming, grappling, boarding bridges, oars, sails);
- with the native aftermath: casualties, XP, loot, captured ships through the loot screen.

AI fleets fighting near you are shown.

**Status (2026-10-16, branch `claude/vc1-naval-battles`): written and compiled, not yet run.** Behind
`battle_settings.txt` `naval_battles=1` (default 0: as before).
- `NavalFightGate`, `NavalFight` and `NavalBattlePatches` (all in `Gameplay/Naval`).
- The test is `play:navalbattle` (`NavalBattleTest`; the plan below calls it `play:seabattle`).

Changes from the plan, after checking it against the decompile:
- **Crews.** They are spawned by us with the MapEvent's own `PartyGroupTroopSupplier` origins, then added with
  `AddAgentToShip`. The DLC's spawn logic picks teams by side role only. Casualties go to the MapEvent as
  `BattleAgentLogic` reports them (`SiegeAftermath`).
- **Not done:** `SeaPathfindingEnabled`. It switches off navmesh face id 1 scene-wide.
- **New:** a null-safe copy of `ShipOrder`'s closest-enemy-ship query. The original throws on land formations on
  the opposite side.
- **AI-vs-AI sea battles (step 5) and blockades are not done yet.** The mirror only keeps a party's ship in place
  for the fight to take over.

### What we have (known, our code)
- **The naval world** (`Gameplay/Naval/NavalWorld.cs`).
  - The DLC's ship logics run inside the world mission: `NavalShipsLogic`, `NavalAgentsLogic`,
    `NavalTrajectoryPlanningLogic` and `NavalAgentMoraleInteractionLogic`, plus our `NavalWorldLogic` (wind table,
    `IsDeploymentFinished = true`).
  - It is **still opt-in** (`naval_world.txt` or a `naval*` test argument).
- **Spawning** (`NavalWorldLogic.Spawn`): 17-89 ms a ship, from the navmesh pool and the prewarm.
- **Boarding your own ship** (`NavalBoarding.Board`): a live `MissionShip`, the hero at the helm, up to 24 crew at the
  oars, and `SetSailAtPosition`.
- **Parties at sea as live AI ships** (`NavalPartyMirror`): the flagship of each, within 1.2 km, at most 8.
  - **It drops a party as soon as `Party.MapEvent != null`**, so a fleet vanishes when its battle starts.
- **The player's land battle** (`OpenWorldBattles.StartPlayerFight` / `EndPlayerFight` / `ApplyResult`). This is the
  native-aftermath pattern to copy:
  - the `PartyGroupTroopSupplier`;
  - `PartyGroupAgentOrigin` reporting falls and hits;
  - the result goes into `PlayerEncounter.CampaignBattleResult`, then the "encounter" menu runs
    `PlayerEncounter.Update`.

### Native entry points
| Entry point | What it is | Sure? |
|---|---|---|
| `MapEvent.IsNavalMapEvent` (`!Position.IsOnLand`); `PlayerEncounter.IsNavalEncounter()` | which battles are naval | known (research §5) |
| `MenuHelper.EncounterAttackConsequence` (BASE/Helpers/MenuHelper.cs:265), non-settlement / blockade / sally-out branch :372-397 | calls `CampaignMission.OpenNavalBattleMission(rec)`, then `PlayerEncounter.StartAttackMission()` and `MapEvent.PlayerMapEvent.BeginWait()` | known |
| `CampaignMission.OpenNavalBattleMission(MissionInitializerRecord)` → `ICampaignMissionManager`, which War Sails wraps in `NavalMissionManager` (`NavalDLCSubModule.OnAfterGameInitializationFinished` :93) → `NavalMissions.OpenNavalBattleMission` (NavalMissions.cs:116) | **the opener to prefix** (three layers: patch all three, as `SiegePatches` does) | known; the manager's class name: verify |
| `NavalDLCManager.Instance.GameModels.ShipDeploymentModel`: `GetMapEventPartiesOfPlayerTeams`, `GetShipDeploymentLimitsOfPlayerTeams`, `GetSuitablePlayerShip`, `FillShipsOfTeamParties`, `GetOrderedCaptainsForPlayerTeamShips`, `GetTeamShipDeploymentLimit` | which ships fight, per team, up to 8 a side | known (research §1) |
| `DefaultNavalMissionLogic(playerShips, allyShips, enemyShips, limits…)`, `InitializeShipAssignments()` → `NavalShipsLogic.SetShipAssignment(TeamSideEnum, FormationClass, IShipOrigin)`; `DeployBattleSide` → `SpawnShip(formation, frame, spawnAnchored)` | assigning ships to formations (one ship per formation) | known |
| `NavalShipsLogic.SpawnShip(IShipOrigin, frame, Team, formation = null, spawnAnchored, …)` (NavalShipsLogic.cs:908) | spawning any ship | known |
| `NavalShipsLogic.SeaPathfindingEnabled`: set in `AfterStart` only when `Mission.IsNavalBattle \|\| IsNavalRaidBattle` | AI ships path around shoals | known; whether it can be set later: verify |
| `Mission.MissionTeamAIType` (`NavalBattle` = 4); `Mission.IsNavalBattle` | gates the DLC models and the tutorials | known |
| The behaviours `NavalMissions.OpenNavalBattleMission` adds: `NavalFloatsamLogic`, `DefaultNavalMissionAgentSpawnLogic(PartyGroupTroopSupplier ×2)`, `NavalBattleAgentLogic`, `NavalBattleEndLogic`, `NavalMissionCombatantsLogic`, `ShipCollisionOutcomeLogic`, `ShipRetreatLogic`, `NavalBoundaryForceFieldLogic`, `NavalAssignPlayerRoleInTeamMissionController`, the deployment controller and handler | the menu to choose from | known (research §5) |
| `NavalAgentsLogic.AddTroopOrigins` / `AssignTroops` / `SpawnNextBatch` / `AddAgentToShip` / `UpdateTeamAgentsData` | crews per ship, reserves below deck | known (names); signatures: verify |
| Boarding: `NavalShipsLogic.OnBoardingOrder`, `OnBridgeConnected`, `ShipAttachmentMachine` | grapple and bridge | known (names); how an order is given: verify |
| `Ship.OnShipDamaged` (destroys the campaign `Ship` at 0 hp) | ship damage written back | known |
| `PlayerEncounter.DoLootShips` (:1500) → `PortStateHelper.OpenAsLoot(lootShips, onEnd)`; `CapturedShipsInEncounter` / `ReceivedLootShips` | captured ships after a win | known |
| `BlockadeBattleEventComponent` (position: the port's `PortPosition`) | blockade battles are naval too | known |
| `MenuContext.OpenNavalTroopSelection` → `GauntletNavalMenuTroopSelectionView` (needs `MapScreen.Instance`) | the naval troop picker (raids) | known |
| The naval team AI that `NavalMissionCombatantsLogic` installs (a `TeamAINaval…` component and naval tactics) | ship AI that rams and boards | **verify** (class names) |
| `Mission.PlayerEnemyTeam` / `PlayerAllyTeam` setters | `MissionShip.InitForMission` takes its formation from `GetTeam(side)`; `PlayerEnemyTeam` is null in the world outside battles (known from `NavalViewPatches`) | verify the setter |
| The DLC's ship-order view (`MissionGauntletNaval…OrderView` or similar) | ordering your other ships | verify |
| The ship tutorials (`NGUI/.../Tutorial/Ship*Tutorial.cs`), which test `Mission.Current.IsNavalBattle` | they would pop up during an in-place fight | known (research §6) |

### Build
**Prerequisites:**
- `NavalWorld` on by default in War Sails worlds (Phase 3 path step 0).
- Boarding and the mirrored sea parties working (turn 5: done, with known issues).

**Steps:**
1. **The guard (0.2.2) becomes the hand-off.**
   - `OpenWorldBattles.StartBattles` passes a naval player MapEvent to `NavalFight.Begin(ev)` instead of starting a
     land fight.
   - Naval events are never "shown" as land fights.
   - **The route in.** On a hostile naval encounter, run the native "encounter" menu's attack option (not the battle
     directly; the option id is `MenuHelper.EncounterAttackConsequence`'s menu entry: verify). Native then does its own
     bookkeeping (`StartAttackMission`, `BeginWait`) and calls `OpenNavalBattleMission`, which the prefix turns into
     `NavalFight.Begin`.
   - So there is one path whether the player clicks Attack or a party engages them. A land fight starts at once; a
     sea fight starts as soon as the menu step has run, which is unseen.
2. **`NavalFight : MissionLogic`** (`Gameplay/Naval/NavalFight.cs`). Begin:
   1. **Ships.**
      - Call the deployment model's methods in the order the DLC opener calls them, to get the player, ally and
        enemy `IShipOrigin` lists and the limits. The ships that fight are the native ones.
      - **Placement without teleports:**
        - a ship already live stays where it is: the player's boarded ship, and `NavalPartyMirror`'s flagships;
        - a ship not yet in the world spawns behind its own flagship, out of the player's view where possible, at
          80-150 m formation offsets (`AIShipController.SetTargetShipWithOffset`, known from Phase 3).
        - One spawn a frame, through `ShipPrewarm`.
   2. **Ship to formation.** Each ship gets its team's formation, as `DefaultNavalMissionLogic.InitializeShipAssignments`
      does. **Spike question 1:** can a live `MissionShip` be re-bound to a formation and team (verify)?
      - If not: spawn the battle ship at the live ship's exact frame and velocity, and swap. The helm, the crew and
        the camera move to the same spots on the new ship in the same frame, the way `NavalBoarding` swaps a visual
        ship for a live one (94 ms).
   3. **Teams.** The player's ship goes on `Mission.PlayerTeam`, enemies on `OpenWorldBattles.EnemyTeam`, and allies
      (another lord's fleet on your side) on the player team.
      - Set `Mission.PlayerEnemyTeam` for the fight (verify the setter) and clear it at the end: `NavalViewPatches`
        already relies on it being null outside fights.
      - Call `NavalAgentsLogic.UpdateTeamAgentsData()`.
   4. **Team AI.**
      - `Mission.MissionTeamAIType = NavalBattle` for the fight only.
      - Set `NavalShipsLogic.SeaPathfindingEnabled`, since `AfterStart` has already run.
      - Install the naval team AI on both teams as `NavalMissionCombatantsLogic` does at `EarlyStart`/`AfterStart`
        (verify the class), the way `SiegeAssault.Begin` replays `MissionCombatantsLogic`.
   5. **Crews.**
      - `PartyGroupTroopSupplier(ev, side)` per side.
      - Add `DefaultNavalMissionAgentSpawnLogic(attackerSupplier, defenderSupplier)` at runtime, calling
        `OnBehaviorInitialize` and `AfterStart` ourselves (as `NavalWorld.AddNavalLogics` does).
      - Or call `NavalAgentsLogic.AddTroopOrigins` / `AssignTroops` / `SpawnNextBatch` directly. Pick in the spike.
      - Main-deck crews spawn first; reserves below deck come up as men fall (native).
      - The player's own deck crew (`NavalBoarding`) is adopted, with origins swapped to the supplier's, as
        `OpenWorldBattles.Adopt` does.
   6. **Battle logics added for the fight and removed at the end:**
      - **added:** `ShipCollisionOutcomeLogic`, `NavalBattleAgentLogic` (verify it reports through the origins, else
        report in our own `OnAgentRemoved` / `OnAgentHit` as `OpenWorldBattles` does), `NavalFloatsamLogic`
        (optional), `AgentVictoryLogic`;
      - **not added:** `NavalBoundaryForceFieldLogic` (the world has no edges), the deployment logics, `ShipRetreatLogic`
        (it sails to boundaries that don't exist; our own retreat rule replaces it).
      - **`NavalBattleEndLogic`:** not added; `NavalFight` decides the end. If a DLC model asks for it, add it: its
        `EndMission` is held by our patch anyway.
   7. **The player:** at the helm of their ship as now; general of the team. Allied ships fight on AI.
      - The DLC's ship-order view is a follow-up (verify that it exists and that it can be built with the screen like
        `MissionGauntletShipControlView`).
3. **The end** (checked every 0.5 s, like `UpdatePlayerFight`):
   - **A side beaten:** no ship of the side afloat with a standing crew, and nobody left to come up.
   - **Escape:**
     - the player's ship is more than 1.5 km from every enemy ship for 20 s;
     - an enemy ship that runs the same way counts as routed.
     - (On land the distance is 160 m.)
   - **Result** as on land:
     1. `SetPlayerVictorious`;
     2. `CampaignBattleResult.GetResult(...)`;
     3. `ApplyResult` (steps the encounter out of `Begin`, then the "encounter" menu);
     4. `PlayerEncounter.Update` → `DoLootShips` → `PortStateHelper.OpenAsLoot`. `PortState` pushes over a mission
        like `InventoryState` does (research §6).
   - Hero health goes back to the campaign, as `EndPlayerFight` does.
4. **Cleanup:**
   - Clear `MissionTeamAIType`, the sea path-finding flag, `PlayerEnemyTeam` and the added logics.
   - Survivors of the player's crew stay at the oars.
   - Sunk ships finish sinking and are removed out of sight.
   - Captured ships:
     - those taken into your fleet: removed when out of view. **Known limitation:** the party's other ships are not
       shown yet (Phase 3 step 2, "the party's other ships follow");
     - those left: they sink.
   - Surviving enemy parties are mirrored again.
5. **AI-against-AI sea battles near the player.**
   - `NavalPartyMirror` keeps a party that is in a MapEvent: the condition `m.Party.MapEvent != null` comes out of
     the drop test.
   - `NavalFight.Show(ev)` steers both sides' flagships at each other.
     - With a small crew (6-10 a ship, from `PartyGroupTroopSupplier`) the real boarding can play out.
     - Casualties stay campaign-decided, as `UpdateShownBattle` does.
   - When the MapEvent ends, the losing side's ship is removed out of sight, or sinks if it was destroyed.
   - Budget: at most 2 shown sea battles, 4 ships each.
6. **Blockades** (`BlockadeBattleEventComponent`) go through the same path. Their position is the port's
   `PortPosition`, so the town is in view.

### Harmony patches
- **Prefix:**
  - `CampaignMission.OpenNavalBattleMission`;
  - War Sails' `NavalMissionManager.OpenNavalBattleMission` and `NavalMissions.OpenNavalBattleMission`;
  - with a `[ThreadStatic] _inside` guard, as in `SiegePatches`.
- **Prefix** `MenuContext.OpenNavalTroopSelection`: take the native preselection, as `SiegePatches.TroopSelectionPrefix`
  does. Its Gauntlet view dereferences `MapScreen.Instance`.
- **Tutorials:** a prefix on the ship tutorials' activation check (verify the method; the file list is in research §6)
  returns false while the world runs. This stops a tutorial firing during an in-place fight.
- `NavalPartyMirror` is changed directly: no patch.

### Test: `play:seabattle` (with `-Naval`, start `town_EN1`; in `play:all` only once naval is on by default)
1. Board the player's moored ship at the nearest port (the `NavalPlayTest` path). Give the party 30 troops.
2. Sail 300 m out.
   - Drive the ship control view's controls, not `SetInput`. Turn 5 found the view overwrites scripted input every
     frame.
3. Bring a hostile sea party: a sea-raider or enemy lord's party with 1-2 ships and about 20 men, 400 m off, at war,
   with `SetMoveEngageParty(MainParty)`.
4. **Check:**
   - the fight started with no new mission state (`ActiveState` is the world's `MissionState`, `Mission.Current`
     unchanged), the same check as the siege test;
   - `IsNavalBattle` during the fight;
   - both sides' ships live with crews;
   - sea path-finding on.
5. Force contact:
   - teleport the enemy alongside (tests may teleport);
   - give the boarding order (verify the API);
   - check `OnBridgeConnected` fires and men cross.
6. Fight to an end within 240 s. After that, cheat blows on the enemy crew, as the scout test does.
7. **Check:**
   - casualties reported to the MapEvent (side casualty counts > 0);
   - the encounter menu ran;
   - the loot screen (`PortState` loot) opened and was closed by the test;
   - back in the world, the party still at sea;
   - `MissionTeamAIType` reset and the added logics gone;
   - the worst frame in the 2 s after Begin under 150 ms.
8. Shown battle: put an AI fleet in battle with another 600 m away. Check both flagships are still shown and steered
   while their MapEvent runs.

### Risks
1. **Re-binding live ships** (spike question 1). The swap fallback costs a spawn (17-89 ms) per ship and a one-frame
   pose jump if velocities don't match.
2. **The DLC expects its own mission.** Models keyed on `IsNavalBattle`, deployment-finished flags and the boundary
   logic. `NavalWorldLogic` already fakes deployment; expect a few more null references the first run (each one gets
   a guard, like `NavalViewPatches`).
3. **Retreat AI with no boundaries.** AI ships that decide to retreat may circle. Our escape and rout rule ends them;
   watch for ships that never decide.
4. **Agent budget.** 8 ships × 40-80 crew a side is up to 1,300 men on deck, under `battle_size`, plus ~0.6 ms of main
   thread a ship.
5. **Defeat at sea.** Captivity on a ship (`CaptivityPresence` leads the player behind the captor on land). For VC1:
   put the player below deck (hidden) on the captor's flagship until it lands. That is a known issue for the playtest,
   not a blocker.
6. **Captured ships not visible afterwards** (follow-up: the fleet follows, Phase 3 step 2).
7. **Water look** (the known foam issue) and wind direction affect sailing into contact.

### Verify on the laptop
- The `NavalMissionManager` class name.
- How to bind or re-bind a live ship to a formation.
- The `PlayerEnemyTeam` setter.
- The naval team-AI classes.
- Whether `NavalBattleAgentLogic` reports through `PartyGroupAgentOrigin`.
- The boarding-order API.
- The ship-order view.
- The encounter menu's attack option id.

### Size
4-6 lean turns:
- spike and Begin, one ship against one: 2;
- the end, aftermath and loot: 1;
- fleets, allies, shown battles and blockades: 1-2;
- buffer: 1.

---

## VC2. Village raids, defence and foraging

**Goal:**
- **Raid in place.** Your party fights the militia among the village's own houses. Then your men loot house by house,
  fires spread as the village's hit points fall, and villagers flee. Native raid progress, loot, relation and crime
  apply.
- **Defend a village** under raid by walking in.
- **Foraging:** the native "force supplies" and "force volunteers" actions, done physically, and buying at a friendly
  village.

### Built (2026-10-16, laptop, code only: compiled, not yet run)
Branch `claude/vc2-raids`, behind `battle_settings` **`vc2_raids`** (0 by default until the `play:raid` smoke test
passes; the test turns it on for its own run). `raid_physical` (default 1) walks the looting.

**Native flow, checked against the v1.5.5 + War Sails decompile** (`VillageHostileActionCampaignBehavior`,
`EncounterGameMenuBehavior`, `PlayerEncounter`, `RaidEventComponent`, `MenuHelper`):
1. The "village" menu's `hostile_action` option switches to `village_hostile_action`. Its options are `raid_village`,
   `force_peasants_to_give_volunteers`, `force_peasants_to_give_supplies` and `forget_it`.
2. Each action then goes to `raid_village_resist` or `raid_village_no_resist` (likewise `force_supplies_*` and
   `force_volunteers_*`). Which one is decided by `WillVillageResistHostileAction`: militia strength against the
   party's.
3. `*_continue` runs `BeHostileAction.ApplyEncounterHostileAction` (relation, crime, war), sets
   `PlayerEncounter.ForceRaid` / `ForceSupplies` / `ForceVolunteers`, and switches to `encounter`.
   `PlayerEncounter.StartBattleInternal` then makes the `RaidEventComponent` (or the forcing components).
4. With the defenders down, the encounter menu's raid option leads to `raiding_village`: a wait menu whose progress
   is 1 - hit points.
5. `RaidEventComponent.Update` loots in 0.05 hit-point chunks while `DefenderSide.TroopCount == 0`: hearth, gold,
   items, `WasEverInLootingPhase`.
6. `OnMapEventEnded` opens `village_player_raid_ended`.
7. **The land opener:** `MenuHelper.EncounterAttackConsequence` calls `PlayerEncounter.StartVillageBattleMission`, which
   calls `CampaignMission.OpenBattleMission(village_center scene, false, "land_raid")`.
8. **Sea raids:** `StartSeaRaidMission` calls `OpenNavalRaidMission`. Not done; that waits for VC1.
9. **Joining an AI raid:** `EncounterManager.StartPartyEncounter(MainParty, raider)` reaches `PlayerEncounter.Init`,
   which activates `join_encounter` (options `join_encounter_help_defenders` / `_help_attackers`).
10. **The village market:** `InventoryScreenHelper.OpenScreenAsTrade(ItemRoster, Village)`. The "trade" option has no
    consequence of its own.

**Code** (`src/Gameplay/Raids/`, `Menus/NativeMenuAction.cs`):
- **`VillageHandler`, on a non-hero villager in the village you're visiting:**
  - with a weapon drawn, "Threaten the village" runs the native `hostile_action`, so the hostile-action menu shows
    over the world;
  - unarmed, "Buy products" on a passer-by opens the village market.
  - The cast keeps its Talk.
- **`RaidPatches`:** prefixes on `PlayerEncounter.StartVillageBattleMission` and on SandBox's
  `CampaignMissionManager.OpenBattleMission(scene, atlas, "land_raid")`. They keep the land-raid mission off the
  world; the militia fight is `OpenWorldBattles`' in-place fight, with the defenders at the village's `sp_npc_*`
  spots.
- **`RaidPresence`:**
  - `Owns(ev)`: a village MapEvent with no defenders left isn't a fight. `OpenWorldBattles` leaves it to native and
    stops showing it.
  - `raiding_village` is unseen and runs at walking time (`SettlementPresence.IsHiddenVisitMenu`, the context's
    waiting flag). H shows the native wait, which skips time; `CampRest` gives up H during a raid.
  - Walking 200 m from the centre runs `raiding_village_end`.
  - A progress message every 10%.
  - Up to 12 of the player's men loot the houses in threes. Houses are picked by prefab name: house, hut, barn,
    shed, storage.
  - One `outdoor_fire_large` per 0.05 chunk, up to 12, and a `battleground_smoke_far` column. The fires go out out
    of sight after the raid.
  - **AI raids within 600 m:** up to 8 looters from the raider's roster walk the houses, and fires follow.
    "Defend the village" (`DefendHandler`), or striking a looter, runs the native join. Once in the fight, the
    looters are handed to `OpenWorldBattles.Adopt`.
  - Villagers: `Townsfolk` treats a village that is raided, forced or threatened (any hostile-action menu, for 2
    minutes) like a siege. Its people run for doors, or 80 m out where there are none.

**Not done / known gaps:**
- sea raids (VC1);
- ~~the village cast pops out when the raid ends the visit~~: done 2026-10-26 (`raid_cast_runs`): the seen cast runs for the nearest door, or away, and fades there;
- armed cast members aren't adopted as militia fighters;
- ~~no looting animation~~: done 2026-10-26 (`raid_loot_pose`): looters at a doorstep bend to the loot with native's pick-up clips;
- "physically striking a raider" relies on `OnAgentHit` firing for a non-enemy (PlayerTeam) agent: verify.
- ~~The forced-volunteers "walk out and fall in" show isn't built~~: done 2026-10-26 (`raid_volunteers`, Raids/VolunteersFallIn): when the party screen closes with
  more men than before the forcing, that many villagers (12 at most) walk out of unseen homes to the player and fall in behind him.

### What we have
- **`SettlementPresence`.**
  - Walking into a village starts the native visit; the "village" menu stays **unseen**. So today the native
    "take a hostile action" button is **unreachable**.
  - A village under raid or raided is not entered (known, `SettlementPresence.cs:150`).
- **`OpenWorldBattles`.**
  - Any player MapEvent that isn't owned elsewhere becomes an in-place fight. A raid's militia battle would be fought
    as a field battle with the defenders spawned at the settlement party's position.
  - AI raids within 450 m are shown as fights; nothing is shown once the looting starts.
- **Pacing.**
  - A native wait menu skips time at ×4 (`RealTimePacing`). The raid's progress menu is a wait menu, so today it would
    show as a modal menu and race through the raid in seconds. That is not physical.
- **Research ready** (tools/design/WISHLIST_WORLD.md §2): village states, `RaidEventComponent`, the damage model, fire
  and smoke assets, and the `VillageScars` design.

### Native entry points
| Entry point | What it is | Sure? |
|---|---|---|
| `Village.VillageStates` {Normal, BeingRaided, ForcedForVolunteers, ForcedForSupplies, Looted}; `ChangeVillageStateAction`; `CampaignEvents.VillageStateChanged` / `VillageBeingRaided` / `VillageLooted` / `RaidCompletedEvent` | the raid's state | known (WISHLIST_WORLD §2) |
| `RaidEventComponent.Update` (drains `Settlement.SettlementHitPoints` in 0.05 chunks); `DefaultRaidModel.CalculateHitDamage` = (√troops + 5) / 900 an hour | progress, and when loot arrives | known |
| `MenuHelper.EncounterAttackConsequence`, raid branch :321-357; `MapEventHelper.GetRaidContext(...)` | the land-raid battle opener and the sea / land split | known (research §5); **the land opener's name and the scene level it uses (War Sails village scenes have `land_raid` levels): verify** |
| `MenuHelper.StartSeaRaidMission` (:400) → `CampaignMission.OpenNavalRaidMission(TroopRoster, BattleSideEnum, List<Ship>)`; `NavalRaidMissionController` (`landing_00N` paths, `jumping_N` frames) | raids from the sea | known |
| The village hostile-action behaviour and its menus: `village_hostile_action`, the raid, force-supplies and force-volunteers options, `raiding_village` (the progress wait menu), `village_looted` | the native flow | **verify** (behaviour class and menu and option ids) |
| `BeHostileAction` (`ApplyMinorCoercionHostileAction` / `ApplyMajorCoercionHostileAction` / `ApplyHostileAction`) | relation, crime and war on hostile actions | verify (names); the effects are known (WISHLIST_SOCIETY_WAR, crime section) |
| `EncounterManager.StartPartyEncounter(PartyBase, PartyBase)`; the `join_encounter` menu; `PlayerEncounter.JoinBattle(BattleSideEnum)` | joining an AI raid as a defender | verify |
| `PlayerEncounter` raid finish (loot items arrive in the raider's `ItemRoster` each chunk) | the loot | verify |
| Village market: the "village" menu's trade option → `InventoryManager.OpenScreenAsTrade(...)` | buying at a village | verify |

### Build
1. **The way in: a physical prompt for the hostile-action menu.**
   - `VillageThreatHandler` (an `IInteractionHandler`): "[F] Threaten the village" on the village headman or any
     village notable.
     - Hostile or neutral factions only.
     - Never in your own or your kingdom's villages (native conditions apply anyway).
   - It runs `NativeMenuAction.Run("village_hostile_action", …)`, so the native hostile-action menu shows over the
     world with all its own options, conditions and the "this means war" warning.
   - `SettlementPresence` treats this menu as shown, not as a hidden visit menu.
   - Alternative (pick at build time): dialogue lines on the headman ("Hand over your grain, or we take it.") whose
     consequences run the same options. The menu route is fewer lines and keeps native wording; dialogue is more
     physical. **Recommend:** the menu first, dialogue as polish.
2. **The militia fight, in place.** Native starts the raid MapEvent and the encounter.
   - Either `OpenWorldBattles` picks it up at once, or the menu's attack reaches the land-raid opener, which a prefix
     turns into the same in-place fight. Patch both, so whichever path native takes lands in place.
   - **Change in `OpenWorldBattles`:** for `ev.IsRaid`, the defender side spawns at the village's own spots (village
     centre `sp_*` rows from `native_spots_<world>.tsv`, which `SettlementPeople` already reads), not 45 m out. The
     attackers come from where they stand.
   - The village's cast (`SettlementPeople`) and `Townsfolk` within the fight radius:
     - the armed ones (militia occupations) are adopted as fighters;
     - the rest flee (step 3).
3. **The looting phase, physical (`RaidPresence`, `Gameplay/Raids/RaidPresence.cs`)**, while the player's MapEvent is
   a raid and the village is `BeingRaided`.
   - **The menu:** `raiding_village` stays **unseen** (added to the hidden set) and time runs at walking pace. A HUD
     line shows "Raiding Ryibelet: 45%" (from `SettlementHitPoints`).
     - H opens the native wait (`RealTimePacing` makes it ×4) for a player who wants to skip.
     - Walking more than 200 m from the village centre is the menu's leave option.
     - Setting: `raid_physical` (1 = default; 0 shows the native wait menu as today).
   - **Your men:**
     - the column (`PartyPresence`, waiting outside during visits) splits into looting groups;
     - each group walks to a house (building prop rows of the village, by prefab class: `*house*`, `*barn*`,
       `*storage*`), stands there for 20-40 s, and moves on;
     - looting animation: verify an `act_*` pickup or interact action; or none at first.
   - **Fires:**
     - one more building burns per 0.05 hit-point chunk (the native chunk), the nearest unburnt one to a looting
       group;
     - prefabs `outdoor_fire_large` and particle `psys_fire_smoke_env_point` (known assets);
     - a smoke column, `battleground_smoke_far`, visible to 4 km.
     - This is the "BeingRaided" row of the wishlist's `VillageScars`, minus the builder's burn kit: building classes
       stand in for it until the kit exists.
     - Fires go out out of sight after the raid. The full scars (ruins, rebuilding) stay wishlist.
   - **Villagers:**
     - the visit cast and the `Townsfolk` crowd run (scripted move, alarmed) toward the bound town or castle;
     - they fade beyond 150 m, out of view;
     - none respawn while the village is `BeingRaided` or `Looted`.
   - **The end:** native `village_looted` is shown over the world (a real outcome notice). Continue → back to walking.
     The loot is already in the party's `ItemRoster` (native, per chunk).
4. **AI raids near the player (shown).**
   - The militia battle is shown as now.
   - After it, `RaidPresence` runs the same show for the raiding party: its walkers (`PartyPresence`) go looting, the
     fires follow the hit points, and villagers flee.
   - Verify that `PartyPresence` keeps showing a party whose MapEvent is a raid. If not, add that case.
5. **Defence: `DefendHandler`.**
   - "[F] Defend <village>" on any raider within 150 m of a raid MapEvent, when the player is at war with the raiders.
     Physically striking a raider does the same.
   - It calls `EncounterManager.StartPartyEncounter(MainParty, raiderLeaderParty)`. The native `join_encounter` menu
     shows over the world and "Help the defenders" joins; then `OpenWorldBattles` fights it in place.
   - The menu can later be skipped by calling `PlayerEncounter.JoinBattle(Defender)` directly when the player struck
     first (verify both calls).
6. **Foraging.**
   - **Hostile:** "force supplies" and "force volunteers" come from the same hostile-action menu (step 1), with native
     consequences: items, relation, crime, and war if the faction was neutral. The show:
     - the village cast goes indoors (the `SiegeTransition` pattern: walk to a door, fade);
     - two of your men carry sacks from a storehouse to the column (30 s, cosmetic);
     - forced volunteers walk out and fall in, as `Recruitment`'s recruits do.
   - **Friendly:** buying at the village market.
     - Verify whether a village notable already has a trade line (`PeopleTalkHandler`).
     - If not, add a headman line that runs the village menu's trade option through `NativeMenuAction`.
   - Countryside foraging (men leave the column and bring food back) stays the wishlist's survival item 7.
7. **Raids from the sea (with VC1).**
   - Prefix `OpenNavalRaidMission`: the raid is fought in place at the village.
   - The sea side's ships anchor 100-200 m off. The crews spawn on the nearest beach navmesh, out of view where
     possible, and walk in.
   - The native `landing_00N` sailing in waits for "landing anywhere" (Phase 3 step 5). Ships beaching physically is a
     follow-up.

### Harmony patches
- **Prefix** on the land-raid opener named in `EncounterAttackConsequence`'s raid branch (verify which; likely a
  `CampaignMission.Open*BattleMission` with the village scene): run in place.
- **Prefix** on `CampaignMission.OpenNavalRaidMission` (and War Sails' manager layer).
- **Prefix** on `MenuContext.OpenNavalTroopSelection` (shared with VC1).
- No patch for the menus. `SettlementPresence`'s hidden set gets `raiding_village` (behind `raid_physical`) and loses
  nothing.

### Test: `play:raid` (start at a village, e.g. `livingnew village_EN1_1 1 play:raid`; the id is the village next to Epicrotea: check)
1. **Raid.**
   - Give the party 40 troops. Walk into a neutral village. Use `VillageThreatHandler`.
   - Check `village_hostile_action` is over the world. Run its raid option.
   - Answer the war warning with Accept: the test answers it itself (`PopupCloser` takes the cancel button).
2. **Check the fight:** no separate mission; militia spawned in the village and fought; the encounter took the result.
3. **Raid phase** (60 s of walking time):
   - `raiding_village` not shown;
   - the HUD line rising;
   - fires ≥ 1 and rising with hit points;
   - villagers fled (counted);
   - your men at houses.
4. **Skip.** Press H (the wait) to the end. Check:
   - `VillageState == Looted`;
   - loot in the `ItemRoster`;
   - relation with the village notables down; war declared (native);
   - `village_looted` shown, then back in the world.
5. **`defend`.**
   - Make the player a mercenary of the village's kingdom (`ChangeKingdomAction`). Bring an enemy lord at war, put him
     next to the village, and order him to raid it (`SetMoveRaidSettlement`, verify).
   - Wait for `BeingRaided`, then use `DefendHandler`. Check `join_encounter` shows, joining works, and the fight is
     in place.
6. **`forage`.** Force supplies at a neutral village. Check items gained, the crime or relation change, the cast gone
   indoors, and back in the world.

### Risks
1. **The exact native flow** (which menu, whether the militia battle needs Attack) differs between versions. The test
   logs every menu id seen (`DriveEncounter`), so one run maps it.
2. **War warning pop-ups and "you will be at war"** must reach the player: native inquiries already show over the
   world.
3. **Fires cost:** 20-40 emitters a village, ~0.1 ms main thread (wishlist estimate). Cap at 12 burning buildings.
4. **Building classes from prefab names are a guess** until the builder's burn kit lands. Some fires will sit on sheds.
5. **Defending needs the AI raid to be visible.** If `PartyPresence` hides parties in MapEvents, step 4 grows.
6. **Village re-entry.** A looted village is `NoAccess`. You can still walk through it, and `SettlementPresence`
   doesn't start a visit (already).

### Verify on the laptop
- The hostile-action behaviour and its menu and option ids.
- The land-raid opener and scene level.
- `StartPartyEncounter` / `JoinBattle`.
- Whether `PartyPresence` shows raiding parties.
- The village trade route.
- `SetMoveRaidSettlement`.

### Size
3 lean turns:
- threat route, militia fight in place, raid phase: 1.5;
- defend, AI raid show, foraging: 1;
- buffer: 0.5.

Plus 1 with VC1 for sea raids.

---

## VC3. Tournaments and the arena

**Goal:**
- Tournaments in each town's own arena: native brackets, betting and prizes.
- Arena practice fights.
- You walk in through the arena door, talk to the arena master, and fight. No new mission.

### What we have
- **The arena pocket.** The arena's interior scene streams as a pocket when you near its door ("arena" in the
  interiors set). It keeps the world's light, and it has every spawn set, spot and camera of the native scene
  (Phase 4 audit).
- **People.** The arena master is **not spawned**: the "arena" location isn't in `SettlementPeople`'s list (Phase 4
  audit, People "Open").
- **Phase 4's design** (GAMEPLAY_PLAN.md, "Physical designs: Tournaments in the arena pocket"): `PocketTournament`,
  `PocketTournamentFight`, and a prefix on the opener. This section turns it into steps.
- **The pocket-fight precedent.** `LordsHallFight` runs a native fight in an interior pocket: its own teams, spots
  from `InteriorInfo.Spots`, results through origins.
- **The on-demand view precedent.** `SimulationView` builds a native Gauntlet scoreboard on the mission screen only
  when needed.

### Native entry points
| Entry point | What it is | Sure? |
|---|---|---|
| `TournamentCampaignBehavior` (the arena menus); `Town.HasTournament`; `TournamentManager` (`Campaign.Current.TournamentManager.GetTournamentGame(town)`); `CampaignEvents.TournamentStarted` / `Finished` | tournaments in the campaign | known (WISHLIST_WORLD §5) for the behaviour, events and `HasTournament`; manager calls: verify |
| `town_arena` menu, with options "join the tournament", "watch", "practice fight" and "leaderboard" | the native way in | **verify** (ids) |
| `FightTournamentGame.OpenMission(Settlement, bool isPlayerParticipating)` → `TournamentMissionStarter.OpenTournamentFightMission(scene, tournamentGame, settlement, culture, isPlayerParticipating)` | **the opener to prefix** | names known (Phase 4 audit); signature: verify |
| `TournamentBehavior` (rounds, matches, `PlaceABet`, `EndTournamentViaLeave`, prize, winner) | the tournament's state, kept native | known (Phase 4 audit); members: verify |
| `TournamentFightMissionController` (spawns a match, clears teams and corpses mission-wide, sets the player team, spawns a new player) | **to replace** with `PocketTournamentFight` | known (audit) |
| An interface between `TournamentBehavior` and the fight controller (`ITournamentGameBehavior`: `StartMatch`, `SkipMatch`, `IsMatchEnded`, `OnMatchEnded`) | the seam that lets our fight controller plug in | **verify** (if it exists, no subclassing is needed) |
| `MissionGauntletTournamentView` / `TournamentVM` | brackets, betting and results UI | known (audit); constructor: verify |
| `SandBoxMissions.OpenArenaStartMission(scene, location, character)`; `ArenaPracticeFightMissionController` | practice | known (audit) |
| The arena master's dialogues (the arena-master behaviour), whose conditions look for the practice controller | practice and payout | known that they throw without the controller (audit); class name: verify |
| `SandBoxMissions.OpenArenaDuelMission` / `ArenaDuelMissionController` | duels (some quests: see VC4) | known (WISHLIST_SOCIETY_WAR, duels) |
| `MissionMode.Tournament` and the damage rules keyed on it (knock-outs, never deaths) | tournament damage | verify |
| `Agent.UpdateSpawnEquipmentAndRefreshVisuals(Equipment)` | re-equipping the one player agent per match | known (audit); exact name: verify |
| `DefaultTournamentModel` (start chance), `CanMainHeroJoinTournament` / `CanMainHeroWatchTournament` (need `IsDay`) | eligibility | known (WISHLIST_WORLD) |

### Build
1. **The arena master.**
   - Add "arena" to `SettlementPeople`'s town locations. The master stands at `spawnpoint_tournamentmaster` once the
     pocket is loaded.
   - "Talk" works through `PeopleTalkHandler`.
2. **The way in: dialogue lines on the arena master**, with the native menu options' conditions:
   - "I wish to enter the tournament."
   - "I'll watch the tournament."
   - "I'd like a practice bout."
   - "Who leads the rankings?"
   - The consequence runs the matching `town_arena` option through `NativeMenuAction`, so all native checks run (day
     only, disguise, wounded, prize display).
   - The practice line is only needed if the native master has none (verify).
3. **`PocketTournament`** (`Gameplay/Arena/PocketTournament.cs`), from the prefix on
   `OpenTournamentFightMission`.
   - If the player is not inside this town's arena pocket, a message says "The tournament is about to begin: go to
     the arena." It starts when they come in through the door. After 3 real minutes it calls
     `EndTournamentViaLeave` (native simulates the rest), and the tournament is not lost silently.
   - Add native `TournamentBehavior` to the world mission, with `OnBehaviorInitialize` and `AfterStart` called by us
     (the `NavalWorld` pattern), and with our fight controller as its game behaviour.
   - Set `Mission.Mode` to the tournament mode for matches. Check that `CampaignMissionComponent`'s mode switching
     doesn't fight it, and put the old mode back after.
4. **`PocketTournamentFight`** (~400 lines, the Phase 4 port of `TournamentFightMissionController`).
   - **Teams:** a fixed pool of arena teams, hostile only to each other. Never `Mission.PlayerTeam` /
     `OpenWorldBattles`' teams: the player is re-teamed for a match and put back.
   - **NPC participants:** spawned at the pocket's team spawn spots (`InteriorInfo.Spots`, the arena's `sp_*` team
     tags: verify the tag names in the manifest), in their match equipment. They stand ready.
   - **The player** keeps their one agent (no respawn, no teleport):
     - between matches they wait at the arena's side (the spectator or waiting spot);
     - at "next match" they are re-equipped with the match equipment and walk to their team's marked spot;
     - the match starts when they are within 4 m, or after 30 s wherever they stand.
     - Their own equipment comes back after the tournament.
   - **Knock-outs:** a lethal blow knocks out instead of killing (the native tournament damage rule, verify). An
     `OnAgentHit` guard keeps the player at 1 HP, which counts as out (the audit's design).
   - **Cleanup** after each match: only our participants and the items dropped inside the pocket. Native clears every
     agent and item in the mission, which here is the whole world.
   - **Tag lookups** are scoped to the pocket's entities, by entity ancestry among `InteriorInfo.Entities` (the
     `SiegeScope` idea).
5. **The UI: `TournamentScreenView`**, our own mission view on the `SimulationView` pattern.
   - It creates `TournamentVM` and its Gauntlet movie layer when `PocketTournament` starts, and releases them at the
     end.
   - **Not** the native `MissionGauntletTournamentView` added to the running screen: adding a view to a running
     screen crashed the game (ship control view, 2026-10-14). The native view also looks for `TournamentBehavior` at
     screen build time.
   - Betting, the bracket and the end screen are the VM's (native).
   - **Leave** is a prefix on `TournamentVM`'s leave: `EndTournamentViaLeave`, then our close.
6. **Practice (`PocketArenaPractice`).**
   - A prefix on `SandBoxMissions.OpenArenaStartMission`: walk to the arena instead (as in step 3).
   - While the player is inside the arena pocket, attach a subclass of `ArenaPracticeFightMissionController`, or a
     port if it needs the separate mission's teams (verify). The master's lines and payout then work.
   - Waves spawn at the pocket's spots; the player fights until knocked out; payout by rank (native).
   - A HUD on the `SimulationView` pattern if the native practice view needs the separate mission.
7. **Watching.**
   - The player stands in the stands. The matches run with NPCs only (16 agents a match).
   - Crowds in the stands (`Townsfolk` at the spectator spots) are polish, and tie in with the festival wishlist.
8. **Duels** (`OpenArenaDuelMission`) are built on the same pocket and team pool: listed in VC4.

### Harmony patches
- **Prefix** `TournamentMissionStarter.OpenTournamentFightMission` (and the `ICampaignMissionManager` method behind it,
  if one exists: verify).
- **Prefix** `SandBoxMissions.OpenArenaStartMission`.
- **Prefix** `TournamentVM`'s leave method (verify: `ExecuteLeave` or `EndTournamentMission`).
- **Prefix** on any native call inside `TournamentBehavior` that ends the mission. This is already safe: `EndMission`
  is held.

### Tests
**`play:tournament`** (start `town_EN1`; force a tournament there, e.g. `TournamentManager.AddTournament(new FightTournamentGame(town))`, verify):
1. Walk in through the arena door (`Interiors.Enter(id, "arena")`). Check the arena master is spawned and talks.
2. Join through his line. Check:
   - no new mission state;
   - `TournamentBehavior` running in the world;
   - the bracket view open.
3. Bet 100.
4. Match 1: participants spawned in the pocket; the player re-equipped and walked to their spot; the match starts.
   Knock opponents out with cheat blows. Check none died, and everyone outside the pocket is untouched (`Townsfolk` and
   cast counts the same before and after cleanup).
5. Play on to the final: the prize item in the `ItemRoster`, renown up, the bet paid, the tournament over in the
   campaign. Run it once more with "leave after round 1" (`EndTournamentViaLeave`).
6. Back in the arena, own equipment on; worst frame at a match start under 100 ms.

**`play:practice`:** the master's practice line; 2 waves (cheat); knocked out; payout received; arena agents cleaned
up.

### Risks
1. **The fight-controller seam.** If `TournamentBehavior` calls `TournamentFightMissionController` by type rather than
   through an interface, `PocketTournamentFight` must subclass it and override its scene-wide parts. More lines, same
   design.
2. **The tournament UI over a running world.** The view is built on demand, as `SimulationView` is. If the VM needs the
   native view's camera hooks, the bracket camera is skipped.
3. **The no-teleport rule** makes match starts slower (walk to the spot). The 30 s timeout keeps it moving.
4. **Mission mode switching** shared with `CampaignMissionComponent` and conversations (Phase 0 crash: a talk ending in
   a barter left the mode wrong).
5. **The arena pocket** loads only when you near its door. A tournament joined from outside has to wait for it (the
   `Interiors` "Loading" path already handles this).

### Verify on the laptop
- The `town_arena` option ids.
- `OpenTournamentFightMission`'s signature, and whether it has a manager method.
- The behaviour ↔ controller seam.
- The tournament damage and knock-out rule.
- `TournamentVM`'s constructor and leave method.
- The arena spot tag names.
- Practice's dependency on its mission.

### Size
3 lean turns:
- master, way in, `PocketTournament` with one match: 1;
- the full bracket, betting, UI and prize: 1;
- practice and polish: 1.

---

## VC4. Quests and issues that open their own mission

**Goal.** Every native issue or quest whose fight or scene was a separate mission runs in place. The ones that can't
yet are listed.

### What we have
- **Quests are taken in conversation** (`people:quest` passes: "Purchase Stolen Goods", "Overpriced Raw Materials").
- **Quest characters** added to a settlement's locations appear with the cast.
- **Quest parties on the map** are real campaign parties, so `PartyPresence` shows them and `OpenWorldBattles` fights
  them.
- **Hideouts** come with 5b (`OpenHideoutBattleMission` / `OpenHideoutAmbushMission` prefixes, `HideoutRaid`).
- **Tavern games** (`MissionBoardGameLogic`) are Phase 4 item 5.

### Why some quests break in the world: three patterns
1. **A mission opener** (`CampaignMission.Open…`, `SandBoxMissions.Open…`): a separate scene. Each one needs a prefix
   and an in-place controller, like the siege.
2. **A logic added when a settlement mission starts.** Quests subscribe to the campaign's mission-started event and,
   when `Settlement.CurrentSettlement` is their target, add their own `MissionLogic` to the new town or village
   mission. In the world that event fired once, when the world opened, before any visit, so **those logics are never
   added**. The quest then can't progress, or throws when a dialogue looks for its logic.
3. **`MissionFightHandler`.**
   - Town and village missions carry `MissionFightHandler` (SandBox), and quests start their street and house fights
     with `MissionFightHandler.StartCustomFight(...)` (known from the crime notes: `IsAgentJusticeWarrior`,
     `StartCustomFight`).
   - The world has no `MissionFightHandler`, so `GetMissionBehavior<MissionFightHandler>()` is null and the quest
     throws.

### 4.1 Step 1: the census (do this first, on the laptop)
The list below is from memory of the v1.x sources. **The census is the source of truth.**

1. **Static.** A script over `decomp155\` (add `tools/re/quest_census.py`, next to `callers.py` / `xref.py`) lists,
   for every type in an `Issues` or `Quests` namespace (SandBox, TaleWorlds.CampaignSystem, NavalDLC), every call to:
   - `CampaignMission.Open*`, `SandBoxMissions.Open*`, `NavalMissions.Open*`, `TournamentMissionStarter.*`;
   - `MissionFightHandler` / `StartCustomFight`;
   - `AddMissionBehavior`;
   - subscriptions to the mission started / ended events (verify the event names: `CampaignEvents.OnMissionStartedEvent`,
     `OnMissionEndedEvent`);
   - `GetMissionBehavior<`.

   Output: `tools/re/QUEST_CENSUS.md`, one row per issue or quest with its pattern (1, 2, 3, field, none).
2. **Runtime.** `MissionOpenerGuard` (0.2.1) logs every opener that reaches the world, with the active quest. The
   playtest fills in anything the static pass missed.

### 4.2 Expected list (from memory; the census confirms or corrects it)
| Issue / quest (SandBox unless noted) | What opens or breaks | Pattern | In place |
|---|---|---|---|
| **Rival Gang Moving In** (`RivalGangMovingInIssueBehavior`) | a gang street fight in the town | 1: a settlement battle opener (likely `OpenBattleMissionWhileEnteringSettlement`, verify) | `StreetFight`: an `OpenWorldBattles` player fight centred on the player in the town, men spawning from the streets and alleys round them (the town's `sp_*` spots), with the opener's troop caps. Results through the quest's MapEvent (verify that one exists) |
| **Family Feud** (`FamilyFeudIssueBehavior`) | a fight with the culprit's kin in a village | 2 + 3 (verify) | visit shim + world fight handler; the village is already a visit |
| **Prodigal Son** (`ProdigalSonIssueBehavior`) | find the son in a town house or tavern, fight his captors | 2 + 3, or a house mission (verify) | house pocket (`house_1..3` interiors exist) + shim + fight handler |
| **Notable Wants Daughter Found** (`NotableWantsDaughterFoundIssueBehavior`) | search a village, talk to suspects, fight the rogue | 2 + 3 (verify) | shim + fight handler |
| **The Spy Party** (`TheSpyPartyIssueQuestBehavior`) | find a spy in a town by asking around; a fight or duel at the end | 2 + 3 or a duel opener (verify) | shim + fight handler, or VC3's duel |
| **Betting Fraud** (`BettingFraudIssueBehavior`) | throw tournament matches | tournament | VC3 (check the quest reads the match result through `TournamentBehavior`) |
| **Rural Notable Inn and Out** (`RuralNotableInnAndOutIssueBehavior`) | win a board game in the tavern | board game | Phase 4 item 5 (tavern games in the pocket) |
| **Nearby Bandit Base** (`NearbyBanditBaseIssueBehavior`) | clear a hideout | hideout opener | 5b `HideoutRaid` |
| **Alleys** (`AlleyCampaignBehavior`: taking over an alley, defending yours) | an alley fight; the defence may be its own opener (`OpenAlleyFightMission`, verify) | 1 or 3 | `StreetFight` at the alley's area. The bake strips alley markers, like workshop areas: `settlement_spots.py` writes the alley areas too (the same fix as Phase 4's `native_workshops_<world>.tsv`) |
| **Prison break** (`PrisonBreakCampaignBehavior`; an activity, not an issue) | rescue a prisoner from a dungeon | 1: `SandBoxMissions.OpenPrisonBreakMission` (verify) | dungeon pocket + its guards (`SettlementPeople`) + a port of the prison-break controller (verify the class) |
| **Duels** (lord duels, some quests) | `SandBoxMissions.OpenArenaDuelMission` | 1 | VC3's pocket and team pool; outside a town, `HideoutRaid`'s duel code (5b) |
| Caravan Ambush, Escort Merchant Caravan, Merchant Army of Poachers, Merchant Needs Help With Outlaws, Extortion By Deserters, Smugglers, Snare the Wealthy, Lord Wants Rival Captured, Landlord Training for Retainers, Raid an Enemy Territory | map parties and MapEvents | field | already in place (`OpenWorldBattles`); "Raid an enemy territory" uses VC2. Check that quest parties aren't hidden map parties (`IsVisible` / invisible flags) that `PartyPresence` skips |
| Headman Needs Grain / Herd / Tools / Draught Animals, Lord Needs Horses / Garrison Troops / Tutor, Artisan Overpriced Goods / Can't Sell, Gang Leader Needs Weapons / Offload Stolen Goods, Landlord Needs Access to Commons / Manual Laborers, Revenue Farming, Scout Enemy Garrisons, Captured by Bounty Hunters | delivery, conversation, travel | none (Revenue Farming: check for a resisting-village fight) | already work through talk and the world |
| War Sails issues (`NavalDLC` issue and quest namespaces; story quests excluded) | sea fights, ports | naval openers (verify) | VC1; any other naval scene opener → `MissionOpenerGuard` fallback until ported |
| Out of VC4 but in the same family | the disguise sneak-in (`SandBoxMissions.OpenDisguiseMission`), "fight your way through" at a gate | 1 | the crime and disguise wishlist; the guard's fallback until then |

### 4.3 Build
1. **The census** (4.1), plus `MissionOpenerGuard` (0.2.1) if not already in.
2. **The visit shim** (`Gameplay/Settlements/VisitMissionEvents.cs`), for pattern 2.
   - On `SettlementPresence.EnteredSettlement`, and on `Interiors.Entered` / `Exited` (a location change), call the
     mission-started listeners again **selectively**:
     - read the event's listener list (an `MbEvent` field: verify how to get its invocation list);
     - call only listeners whose declaring type is an issue or quest behaviour (in an `Issues` or `Quests`
       namespace), plus any the census names;
     - pass `Mission.Current`.
   - Each listener checks the settlement or location itself and adds its logic.
   - **No duplicates:** before calling, note which behaviour types the mission has; after, drop any second instance of
     a type already present.
   - **Leaving:** on `LeftSettlement`, call the same listeners' mission-ended counterparts, if they subscribe to one,
     and remove the behaviours they added. Native quests expect the mission to end when you leave.
   - `OnBehaviorInitialize` and `AfterStart` are called for added behaviours (the `NavalWorld` pattern).
3. **`WorldFightHandler`** (`Gameplay/Settlements/WorldFightHandler.cs`), for pattern 3.
   - Add native `MissionFightHandler` to the world at open, if its initialise and start steps need nothing a town
     mission has that we don't (verify: `MissionAgentHandler`, location logics).
   - Otherwise a subclass that overrides those parts. Quests call `GetMissionBehavior<MissionFightHandler>()`, so it
     must be the type or a subclass.
   - `StartCustomFight(playerSide, opponentSide, …)` works on agents already standing in the world: the visit cast,
     quest characters, the player's companions.
   - Team scoping: its teams must not be `OpenWorldBattles`' player and enemy teams while a field fight runs. One
     fight at a time: refuse a custom fight during a player battle (the quest's own retry covers it).
   - Mission mode back afterwards (the Phase 0 barter lesson).
4. **`StreetFight`**, for pattern 1 town and village battle openers (Rival Gang, the alleys, gate fights).
   - A prefix on the opener calls `OpenWorldBattles`' player fight with a "settlement" placement:
     - the centre is the player;
     - spawns at the settlement's own spots within 60 m, not 45 m out on the road;
     - the opener's troop caps are kept.
   - It is the same code as the field fight (native aftermath through the quest's MapEvent). Only placement changes.
5. **Per-quest fixes** the census turns up: dialogue conditions that look for a native logic (as the arena master's
   do), scene tag lookups (scope them to the visit, the `SiegeScope` way).
6. **The prison break**, last of the in-place ports: a dungeon-pocket controller ported from the native one.
   - The guards are already the dungeon's cast.
   - The escape route is the dungeon's exit door, then the town gate. Its alarm uses `WorldFightHandler`.

### Harmony patches
- `MissionOpenerGuard`: prefixes on every opener (logging, and the fallback policy).
- Specific prefixes: the settlement-battle opener (`StreetFight`), `OpenAlleyFightMission` (if it exists),
  `OpenPrisonBreakMission`, `OpenArenaDuelMission` (to VC3 or 5b).
- None for patterns 2 and 3: the shim and the world fight handler are plain code.

### Test: `play:quests` (start `town_EN1`)
1. **Census check:** every issue type on the map (`Campaign.Current.IssueManager.Issues`) has a census row. The test
   fails on an unknown issue type: a new one in v1.5.5.
2. **Per quest** (each a sub-feature: `quests:rivalgang`, `familyfeud`, `prodigal`, `daughter`, `spy`, `alley`):
   - Force the issue on a notable (`IssueManager` creation API: verify), take it in conversation, and travel by
     teleport (tests may).
   - Check the step that used to open a mission now runs in place: no new mission state, the logic present (shim),
     the fight started through `WorldFightHandler` or `StreetFight`.
   - Win with cheat blows, finish the quest, and check the native success (relation or gold change, quest log
     complete).
3. **Guard:** call an unported opener (e.g. the prison break before its port). Check the guard logs it, the fallback
   runs, and the world is back afterwards.

### Risks
1. **The selective listener replay** is the least native-like piece. A listener with side effects beyond adding a
   logic could double up. The census reads each listener before it is allowed in (an allow list, not a namespace
   rule, once the census exists).
2. **`MissionFightHandler` sharing teams** with `OpenWorldBattles`. The one-fight-at-a-time rule avoids the worst
   case.
3. **Quests that assume the mission ends** to reset state (e.g. "you left the village": the quest fails). The leave
   hook covers the common case; the census finds the rest.
4. **Size is open** until the census. 4.2 has about 10 non-trivial rows.

### Verify on the laptop
- The whole of 4.2 (the census).
- The mission-started and mission-ended event names, and how to read their listeners.
- `MissionFightHandler`'s dependencies.
- The opener names: settlement battle, alley, prison break, duel.
- The issue creation API for tests.

### Size
5-7 lean turns:
- census, guard, visit shim and world fight handler: 2;
- `StreetFight` and the first 3 quests: 1-2;
- the remaining quests and alleys: 1-2;
- prison break: 1.

Tavern games (the Inn and Out quest) and hideouts (Nearby Bandit Base) are counted in their own rows.

### Status (branch `claude/vc4-quest-scenes`; switch `quest_scenes`, off until the smoke test passes)
The census is in (`tools/re/quest_census.py` → `tools/re/QUEST_CENSUS.md`, static, over the v1.5.5 decompile). It
corrects 4.2 in places:
- **Rival Gang Moving In** is pattern 1: `PlayerEncounter.StartCombatMissionWithDialogueInTownCenter` →
  `CampaignMission.OpenCombatMissionWithDialogue`. The census script marks it "field" because the opener call is in
  `PlayerEncounter`, not the quest.
- **Gang Leader Needs Weapons** opens `OpenBattleMissionWhileEnteringSettlement` (the guards at the gate).
- **Landlord's Company of Trouble** and **Merchant's Army of Poachers** open `OpenBattleMission` (not field fights).
- **The Spy Party** ends in `OpenArenaDuelMission`.
- **`ArenaDuelQuestTask`** is dead code in v1.5.5 (nothing creates it).

In place (code in `Gameplay/Quests/`, wired in `GameplayHost`; all of it only when `quest_scenes=1`):
| Quest / call | How it runs in place |
|---|---|
| Gang Leader Needs Weapons (`OpenBattleMissionWhileEnteringSettlement`) | `QuestScenes` prefix → `OpenWorldBattles.TakeFight`: placement Gate (the enemy between the player and the gate, 20 m), the native caps +1. The quest's menu, not "encounter", is re-run for the result. The quest's MapState gates are lifted (`MapStateBelow` transpilers) |
| Landlord's Company of Trouble, Merchant's Army of Poachers (`OpenBattleMission`) | the same, placement Field, or SettlementCentre for `land_raid` scenes. Poachers' quest menu on arriving in the village is kept as a visit (`SettlementPresence.Enter`) and its menu gate is lifted |
| Rival Gang Moving In (`OpenCombatMissionWithDialogue`) | `TakeFight` with placement AroundPlayer (25/25 caps) and TalkFirst: everyone holds and the gang leader walks up to talk. The quest's `StartFight` on a stand-in `CombatMissionWithDialogueController` (`WorldCombatDialogue`) releases the fight. A betrayal swaps the turned men's teams. Hitting a held fighter starts it too |
| The Spy Party's duel (`OpenArenaDuelMission`) | `PocketDuel`: into the town's arena pocket (tournament set, two farthest `sp_arena` points, the quest's health); on the spot if there is no arena or it doesn't load in 60 s. The quest's callback gets the winner once, then the town menu re-runs. Its EndMission + NextLocation is taken by the menu pump |
| Family Feud, Prodigal Son, Notable Wants Daughter Found (mission hooks + `StartCustomFight`) | `VisitMissionEvents` replays those three quests' BeforeMissionOpened / OnMissionStarted listeners per visit and location change (house interiors included: `house_1..3` cast), and OnMissionEnded as the player leaves, before `OnSettlementLeft`. `WorldFightHandler` (a `MissionFightHandler` in the world, with its own enemy team set as `Mission.PlayerEnemyTeam`) runs their fights and restores teams. Spawned visit characters get an `AgentNavigator` |
| Location openers (`OpenTownCenterMission`, `OpenCastleCourtyardMission`, `OpenVillageMission`, `OpenIndoorMission`) | for the settlement the player is in: into that interior (or out to the street), and the opener's talk becomes a map conversation. Daughter's "search the village" is one of these |
| Alleys: the gangs (`AlleyCampaignBehavior`) | `tools/world/alley_areas.py` lists every `common_area_N` marker (`CommonAreaMarker`, 12 m) from the props table into `native_alleys_<world>.tsv` (1330 areas in 416 settlements, villages included). `SettlementPeople` gives an area's npc_common / sp_guard / sp_notable spots to its alley (`alley_N` only), as `MissionAgentHandler` re-keys them round each `AreaMarker`. So the gangs stand in their alleys, and Family Feud's `alley_2` people in the village's |
| Alleys: taking one over (`MissionAlleyHandler.StartCommonAreaBattle`) | `WorldAlleyHandler` (a `MissionAlleyHandler`) joins the world for each town or village visit. Its thug cache is kept up from the visit's cast each second (native caches once, on the first tick), and its guard list is the visit's guards only. It steps aside in a field battle's Battle mode. A thug walks up and talks; "start the fight" is a `WorldFightHandler` street fight; the win offers the alley (native inquiry, party screen) |
| Alleys: defending yours (`OpenAlleyFightMission`) | `WorldAlleys` prefix: the fight is on the spot. The alley's own people already standing there fight as themselves, the rest of its roster spawns round the player, and the attackers come 17 m off, as one street fight. The hidden visit menu shows while it lasts. Falls come off the rosters (`AlleyFightMissionHandler.OnAgentRemoved`), the player down calls `OnPlayerDiedInMission`, and then `manage_alley` re-runs to read won or lost. The way in: "Go to alley" on your alley's people runs the hidden town menu's option (`NativeMenuAction`) |
| The prison break (`OpenPrisonBreakMission`) | `WorldPrisonBreak`, in the dungeon pocket. `tools/world/prison_break_spots.py` writes the break level's own layer from the 7 `*_dungeon_stealth` scenes into `native_prisonbreak.tsv`, in the pocket's frame: the player's way in, the prisoner's place, the guards' patrol areas, and the cell doors the break level has open. Native fills the prison (`PrisonBreakCampaignBehavior`: the prisoner, 8 guards). The guards walk their areas and are alarmed by native's alarm AI. The controller is a port of `PrisonBreakMissionController`: talk to the prisoner unseen, the dead guards replaced at the reinforcement points, the prisoner following and told to wait, 15 s alarmed before the prisoner fails, and the door held (`Interiors.ExitHold`) as `UpdateDoorPermission` does. Native's result menus follow. The way in: "Stage a prison break" on the dungeon's guards runs the dungeon menu's option |
| Family Feud's culprit (following the player) | `VisitMissionEvents` spawns `LocationEncounter.CharactersAccompanyingPlayer` that follow at mission start at the player's side, on the player's team, with `FollowAgentBehavior`, as `MissionLocationLogic.SpawnCharactersAccompanyingPlayer` does in every town or village mission. One already standing in the cast is taken instead. They come along on a location change and leave with the visit. So the culprit is within the quest's 10 m |
| Every other `CampaignMission.Open*` | logged with an on-screen note, then let through (`GuardPrefix`) |

Not in place:
1. **The disguise sneak-in** (`OpenDisguiseMission`): with the crime and disguise wishlist (out of VC4, 4.2's last
   row). The guard lets it through.
2. **`ArenaDuelQuestTask`**: dead code in v1.5.5 (nothing creates it). Nothing to port.

Approximations, to check in the playtest:
- The prison guards' patrol is ours (scripted positions round the area's points, in Index order, with each point's
  wait). Native `PatrolAgentBehavior` needs the scene's `PatrolPoint` entities, and the pocket only has their positions.
- The break doesn't switch the world to `MissionMode.Stealth` (native's stealth HUD and fail counter UI). The 15 s
  counter is ours, with a message.
- The alley defence spawns round the player, not by `DefaultMissionDeploymentPlan` in a scene of its own.
- Alley radii are the prefab's 12 m: a scene's own override of `AreaRadius` isn't in the props table.

Review (2026-10-17, main 1e0da40 merged in):
- The guard now runs last and stays quiet when another prefix already held the opener in place. Before, with
  `quest_scenes=1`, a siege assault, a hideout raid, an arena fight or a conversation logged "GUARD -- not in place"
  and flashed it on screen, because Harmony runs every prefix.
- `play:questscenes` checks the census: every issue type on the map must be in `QUEST_CENSUS.md`. A War Sails or
  new issue type fails the step and is named.
- Gaps filled (main ee14f6f merged in): alleys (the gangs' areas, the takeover brawl, defending yours), the prison
  break, and the characters following the player (Family Feud's culprit). New: `Gameplay/Quests/WorldAlleys.cs`,
  `WorldPrisonBreak.cs`, `Gameplay/Menus/NativeMenuAction.cs` (0.2.3), `InteractionHub.RegisterFirst`,
  `Interiors.ExitHold`, and `SettlementPeople.Claimed` (characters a quest piece spawns itself). Data under new names:
  `native_alleys_<world>.tsv` and `native_prisonbreak.tsv`.

Test: `play:questscenes` (`Gameplay/Quests/AutoTestQuestScenes.cs`; not in `play:all`), start `town_EN1`, with
`quest_scenes=1`. It drives each native entry point the way its quest calls it, because forcing a quest on a notable
from code isn't reliable:
- the patches, the street-fight team, the duel logic, the listener lists;
- a bandit encounter fought through `OpenBattleMissionWhileEnteringSettlement` (caps, no second mission, the
  encounter closes);
- the talk-first opener held, then released by `StartFight`;
- a `StartCustomFight` street fight won, with teams back;
- the visit: hooks replayed, `OpenTownCenterMission` taken, the pump after a blocked EndMission;
- an `OpenArenaDuelMission` duel conceded (the callback once, the player back);
- alleys:
  - the areas, the gangs in them, the handler's thug cache;
  - a takeover brawl won and the alley left empty;
  - an `OpenAlleyFightMission` defence on the spot: the falls off the rosters, then `manage_alley` reading the result;
- the prison break:
  - native's prisoner and 8 guards in the dungeon pocket, the door held;
  - the talk (phase 2, following), the way out, `settlement_prison_break_success`;
- a following character: at the player's side, and it follows;
- the leave hook.

Verify in game (with the smoke test):
- `Mission.PlayerEnemyTeam` set through the private setter holds for the whole session.
- `PlayerEncounter.LocationEncounter` after `RestartPlayerEncounter` during a visit.
- Any quest that stalls on NextLocation or EndMission (the pump should cover it).
- War Sails' `CampaignMissionManager` runtime type (the interface patches find it through `GetInterfaceMap`).
- One real quest end to end per row of the table above.

---

## VC5. Real character creation, sandbox start

**Goal.** Free play starts like native: from the main menu's sandbox, the native character creation runs (culture,
background, face, banner, clan name, options). Then the world opens where the native start puts the party, and the
campaign map is never seen. Test starts may skip creation; free play must not.

### What we have
- **Free play today:**
  - a native start, which shows the campaign map, then Ctrl+O (`SubModule.OnApplicationTick` →
    `LivingWorld.OpenWorldMission`); or
  - `playnew` (`AutoTest.cs:156`), which **finishes creation with its defaults** (`FinalizeCharacterCreationState`),
    like `livingnew`, and puts the party at a settlement's gate.
- **The world** spawns the hero from `Hero.MainHero.CharacterObject` where the main party stands
  (`OpenWorldPlayer.SpawnAt`), so the face and equipment come from the hero. Check: the build data sets no body
  properties of its own.
- **Saves.** A save made in the world reopens the world on load (`OpenWorldSaveBehavior`).
- **War Sails pop-ups.** "Call of the Oceans" is suppressed (`StoryPopups`). "Troubled Waters" stays native.

### Native entry points
| Entry point | What it is | Sure? |
|---|---|---|
| `SandBox.SandBoxGameManager` → `Campaign(CampaignGameMode.Campaign, options)`; `AdvancedStartOptionsManager.CreateCampaignStartOptions()` | the sandbox start | known (`AutoTest.cs:173`) |
| The intro `VideoPlaybackState` → `CharacterCreationState` | before creation | known (`AutoTest.cs:184-197`) |
| `CharacterCreationState.FinalizeCharacterCreationState()` | the test's skip | known |
| Creation stages (culture, face generator, generic narrative menus, banner editor, clan naming, review, options) and their content class (`SandboxCharacterCreationContent` or similar) | what the player goes through, and what the test drives | **verify** (class and stage names) |
| The content's finalise step, which places the main party at the culture's start settlement | the start position | verify |
| `CampaignEvents.OnCharacterCreationIsOverEvent` | creation finished | known (War Sails hooks `OnCharacterCreationIsOver`) |
| A global loading window (`LoadingWindow.EnableGlobalLoadingWindow` / `DisableGlobalLoadingWindow`) | covering the world's first load | verify |

### Build
1. **`WorldStart`** (`Gameplay/Start/WorldStart.cs`).
   - A campaign behaviour that listens to the character-creation-over event and sets `pending`.
   - On the first application tick where `MapState` is active and the campaign is ready (the main party has a valid
     position, no state pushed above the map), it calls `LivingWorld.OpenWorldMission()`. That is the same moment
     `AutoTest` stage 3 uses today.
   - The global loading window is held from creation's end until the world has streamed its first ring around the
     player (`CellStreamer` reports ready). So the map is never seen, and the one load reads as part of starting the
     game.
   - Setting: `battle_settings.txt` `world_on_start` (1 = default in War Sails worlds; 0 = the native map plus Ctrl+O,
     for debugging).
2. **The start position.** Keep the native one: don't move the party.
   - If it isn't on walkable world navmesh (a reachability check on the spawn point), move it to that settlement's
     gate and log it.
3. **`playnew`** becomes the real free-play launcher: the native sandbox start, the intro video, **full creation by
   the user**, then `WorldStart`.
   - Only `livingnew` (tests) keeps the default finalise and the "settlement" argument.
   - A plain launch with no test mode: the main menu's own sandbox button gives the same flow through `WorldStart`.
4. **Carry-over checks.** These are mostly native; confirm each:
   - the face (`Hero.MainHero.BodyProperties` on the world agent);
   - the background's equipment;
   - culture and skills;
   - the clan banner on banner bearers (`PartyPresence` uses the leader's banner);
   - the clan name.
5. **Pop-ups after creation.** "Call of the Oceans" stays off. "Troubled Waters" is the War Sails story's offer:
   leave it native, so the sandbox player can decline. Story mode is out of scope, and the offer is just a choice.

### Harmony patches
None needed. If the map is visible for a frame between creation and the world, a prefix on `MapScreen`'s first
activation would skip it while `pending` (verify).

### Test: `livingcreate <culture> 1 play:creation` (a new AutoTest mode)
1. Like `livingnew`, but stage 4 drives creation instead of finalising it with defaults:
   - pick the culture by id;
   - take the second option at every narrative stage;
   - randomise the face once;
   - set the clan name "Testclan";
   - finish through the review stage's own "done".
   - (The stage API names are to verify; the driver walks whatever stages the content lists.)
2. **Check:**
   - `WorldStart` opened the world (not the test's stage 3);
   - the map was never the top screen for more than one frame (log `MapScreen` activations);
   - the hero's culture, clan name and equipment match the choices;
   - the world agent's body properties equal the hero's;
   - the party stands where native put it (within 50 m of the native start settlement's gate or position);
   - no "Call of the Oceans".
3. Repeat for two cultures, one of them War Sails' Nord (if creation offers it).

### Risks
- **Two big loads back to back** (the campaign map scene, then the world): the same as `livingnew` today, so no new
  cost. Only the loading window is new.
- **A native start position on sea or off the world's land.** Covered by the gate fallback.
- **Creation stage APIs differ in v1.5.5** (advanced start options are new). The test driver must walk stages
  generically.

### Verify on the laptop
- The stage classes and the content class.
- The finalise step's start position.
- The loading window API.
- Whether the War Sails sandbox adds a Nord or naval background.

### Size
1 lean turn.

---

## VC6. Kingdom and army actions not covered by turn 6

**Built 2026-10-17 (code only: compiled, not yet run; branch `claude/vc6`, which merges `claude/kingdom-clan`, the
verified Phase 4 build, as its base).**

**Turn 6 already covers:**
- the notice panel and couriers (`NoticeView`: army calls, peace, alliance, call to war, marriage and ransom offers);
- the army management screen (create, call, cohesion, disband);
- army columns and the army in words;
- the court lines (governor, council, fief, army call);
- town and castle management through the governor's line;
- clan parties.

**New in VC6** (`src/Gameplay/Realm/RealmBridges`, switch `vc6_realm`, default 0). The outside menus' ids were checked in
the v1.5.5 decompile.
- **The gates** of a fortification at war with you: within 60 m, the use key runs
  `EncounterManager.StartSettlementEncounter`. The native `town_outside` / `castle_outside` menu then shows over the
  world, with `town_besiege` (besiege), scout the keep, sneak in, and leave. This closes the "you can't start a siege in
  free play" gap.
- **The keep door** (the lord's hall door) of a fortification you're visiting offers the keep's native options:
  - manage the garrison (`PartyScreenHelper.OpenScreenAsManageTroops` on the garrison party);
  - donate troops (`OpenScreenAsDonateGarrisonWithCurrentSettlement`);
  - donate prisoners (`OpenScreenAsDonatePrisoners`);
  - the clan stash (`InventoryScreenHelper.OpenScreenAsStash`).

  Each has native's own conditions and is offered as a native multi-selection inquiry.

**`play:realm`** is the census. Each action is recorded as reached, missing screen or crash:
- vassalage and a fief;
- walking into your castle, the keep options, a companion made governor, the castle's management, a companion's party;
- an army: create it, call a lord, the management screen, disband it;
- approaching an enemy's gates, besieging, lifting the siege;
- five kingdom decisions (policy, war, peace, alliance, expulsion) on the kingdom screen;
- the ransom screen;
- leaving the kingdom and founding one (`KingdomManager.CreateKingdom`, as the governor's talk does).

Launch it with `phase4_fixes=1` and `phase4_build=1` in battle_settings; they're read when the module loads.
Marriage offers, mercenary and vassal offers and courtship are `play:phase4`'s.

**Not done:**
- an army overlay view (turn 6's army status in words stands in);
- raids as army leader (VC2);
- AI marriage offers forced in a test.

The census of the first run decides the next fixes.

**Turn 6** ("Phase 4 kingdom and clan") is the Phase 4 drafts and their `play:kingdom` test (GAMEPLAY_PLAN.md,
"Drafted" 1-7):
- actions refused in a mission (lifted);
- `SwitchToANewScreen` without the pop;
- mercenary and vassal offers as pop-ups;
- votes as "Examine / Later";
- MapScreen's decision work;
- companion grievances;
- `ArmyMembership`.

VC6 is everything else on the row's list. It is **done when a native campaign can reach each of these without a missing
screen or a crash.**

### Gap found while studying the code (important)
**You can't start a siege in free play.**
- `SettlementPresence.Enter` ends the visit of a settlement that doesn't let the player in, through that menu's leave
  option (`SettlementPresence.cs:213-218`).
- For an enemy town or castle that menu is the outside menu, which holds native "Besiege".
- The siege test starts its siege from code (`SiegeCampaignTest.cs:159`). Nothing in the world reaches "Besiege".
- The same goes for an army leader's siege, and for a lord's army besieging with the player in it, unless the AI
  leads.

### Item by item
| Action | Native route | Open world today | VC6 work |
|---|---|---|---|
| **Besiege a town or castle** (as a lord, or as army leader) | the outside menu → besiege → `SiegeEventManager.StartSiegeEvent`, `PlayerSiege.StartPlayerSiege` (known from the siege test) | **unreachable** | `GateHandler`: "[F] Besiege <town>" within 60 m of an enemy gate, running the outside menu's besiege option through `NativeMenuAction` (verify the menu and option ids). The siege menu then shows over the world (the test already sees `menu_siege_strategies`). Also: "[F] Wait outside" ends nothing, and the gate is a physical matter |
| **Raid as army leader** | VC2's hostile-action menu; army members join the MapEvent natively | VC2 | none beyond VC2. Check that army members' men loot (`RaidPresence` for every raider party) |
| **Siege and raid as an army member** | the leader's AI decides; you are in `army_wait`, then the siege menus | `ArmyMembership` hides `army_wait`; the siege menus are untested in an army | check the siege menus show for an army member, and that "Lead an assault" / "join the assault" reach `CampaignAssault` |
| **Create an army, call lords** | K → Armies → `ArmyManagementVM`; influence | draft 1 lifts the refusal | check the called lords walk to you (`PartyPresence`) and attach |
| **Gather and lead an army** | `Army.Gather`, members steer on `MainParty.NextTargetPosition` | draft `ArmyMembership` (lead: target = player) | **army columns** (Phase 4 order item 6), if turn 6 didn't land them: members walk as blocks behind your column, with low cohesion shown as straggling |
| **Cohesion, boosting it, the member list** | the map's army overlay (`Army.HourlyTick`, dispersion) | ticks natively; ~~no overlay~~ **overlay built 2026-10-26** (`army_overlay`, KingdomClan/ArmyOverlayView: native `ArmyMenuOverlayVM` + the "ArmyOverlay" movie, key `army_overlay_key` for the cursor) | `ArmyOverlayView`: a mission view hosting the native army overlay VM (verify the class name), on the `SimulationView` pattern; a key or HUD line |
| **Call to war, alliances, declaring war, making peace** | K → Diplomacy proposals → kingdom decisions; AI requests reach the player as map notices (alliances and call-to-war are newer diplomacy: verify they are in v1.5.5, and their notice types) | screens: draft 1; **notices unseen** | `OpenWorldNotificationView` (below) |
| **Kingdom decisions and policies** (votes, enforced decisions, ruler resolution, annexing, fief claims, expulsion, king selection) | K → Decisions; notices; `MapScreen.Tick` / `OnFrameTick` | drafts 1, 4, 5 | run each decision type once in the test (below); fix what throws |
| **Fiefs: gifting, claims** | kingdom decisions (`SettlementClaimantDecision` and the preliminary vote: verify) | drafts | test |
| **Governors** | clan screen → Fiefs | draft 1 | test |
| **Town management** (projects, daily default, tax) | the town menu's manage option → `MenuTownManagementView` | **unreachable** (the town menu is unseen) | a governor or castellan line, "Let us discuss the town's affairs", runs that option through `NativeMenuAction`. Our menu view context must host the management menu view (verify `MenuViewContext` adds it as on the map) |
| **Garrison** (leave or take troops, donate prisoners) | the keep's menus → party screen (`PartyScreenManager` manage-garrison: verify) | **unreachable** | the same governor or castellan line, or "[F] Garrison" at the keep door |
| **The clan stash and warehouse** | town menu options | unreachable | an interaction at the keep or warehouse (Phase 4's workshop item covers the warehouse) |
| **Marriages** (courtship, barter, wedding; marrying off clan members; AI offers) | lord conversation, barter, notices | courtship works but is untested; **AI offers unseen** | `play:courtship` from Phase 4's list + the notification view |
| **Companions' parties** (create, disband, change leader, orders) | clan screen → Parties | draft 1 | check the new party appears at your position and walks off (`PartyPresence`), and that disbanding brings it home |
| **Mercenary and vassal contracts** (join, offers, renewal, leaving) | lord talk; offers as notices | talk works; offers: draft 3 | check the vassal path ("visit the king") end to end, and contract expiry notices |
| **Your own kingdom** (create, rename, abdicate) | the governor's talk; K | works / drafts | test once |

**`OpenWorldNotificationView`.** This is the Phase 4 audit's "real fix": a mission view hosting `MapNotificationVM` and
its movie, ticked, with the map's input handling, on the `SimulationView` pattern.
- **If turn 6 shipped it,** VC6 only checks it.
- **If not,** it is VC6's biggest item. It replaces drafts 3-4's pop-ups for everything else: army calls, peace and
  alliance offers, marriage offers, call-to-war requests, decision notices.
- **Its "inspect"** goes through draft 2's no-pop `SwitchToANewScreen`.

### Native entry points (VC6-specific; the turn 6 ones are in the Phase 4 audit)
| Entry point | Sure? |
|---|---|
| `SiegeEventManager.StartSiegeEvent(settlement, party)`, `PlayerSiege.StartPlayerSiege(side)`, `PlayerSiege.StartSiegePreparation()` | known (the siege test) |
| The outside menus and their besiege option | verify (ids) |
| `MapNotificationVM` and its movie; the army overlay VM | known (audit) / verify |
| `ArmyManagementVM`; `Army` (cohesion, `Gather`) | known (audit) |
| The kingdom decision classes (policy, declare war, make peace, settlement claimant and preliminary, king selection, expel clan) | verify (names) |
| `MenuTownManagementView`; the town menu's manage option | known (audit) for the view; option id: verify |
| The party screen's manage-garrison opener | verify |
| `MobilePartyHelper.CreateNewClanMobileParty` (clan parties) | verify |
| The diplomacy additions (alliances, call to war) and their notices | verify they are in v1.5.5 |

### Build
1. **The census test** (`play:realm`, below) runs first and records reached / missing screen / crash per action. The
   table above is the expected result.
2. **`GateHandler`** (besiege), and the menu-bridge lines (town management, garrison, stash), all through
   `NativeMenuAction`.
3. **`OpenWorldNotificationView`**, if turn 6 didn't build it.
4. **`ArmyOverlayView`.**
5. **Army columns**, if turn 6 didn't build them.
6. Fixes for whatever the census shows: each expected to be a guard or one `NativeMenuAction` line.

### Harmony patches
- None new for the gate and the bridges: they run native consequences.
- The notification view may need the map-screen-only notice paths re-pointed. The audit's draft 2 covers "inspect";
  verify the rest (e.g. a notice's sound or focus calls on `MapScreen.Instance`).

### Test: `play:realm` (start `town_EN1`, `phase4_fixes=1`; turn 6's `play:kingdom` runs first in the same launch)
Each step records `reached` / `missing screen` / `crash`:
1. Join a kingdom as a vassal (talk to the king: teleport for the test). Receive a fief (cheat
   `ChangeOwnerOfSettlementAction`).
2. Make a companion governor. Open town management through the governor's line and change the daily default. Leave 10
   troops in the garrison.
3. Create a clan party for a companion. It walks off.
4. Create an army: call 2 lords, who walk up. Check the cohesion overlay. Boost cohesion.
5. Lead the army to an enemy castle. Use "[F] Besiege". The siege menu shows and the camp builds (the siege test path
   from here).
6. Lead it to an enemy village and raid it (VC2).
7. Propose a war declaration and a peace (K). Vote on a policy. Each AI decision notice is examined through the
   notification view.
8. Receive an AI marriage offer (force one: verify the offer API) and answer it through the notice.
9. Leave the kingdom and become a mercenary of another (talk). Let the contract run to its notice.

### Risks
1. **Turn 6 scope.** If the notification view and army columns are left out of turn 6, VC6 grows by about 2 turns.
2. **Menu views in our menu context** (town management) may need the map screen. Check `MenuViewContext`'s menu-view
   hosting outside `MapScreen`.
3. **Newer diplomacy** (alliances, call to war) may have its own map-only UI paths. The census finds them.
4. **Army members' physical movement** is the hardest to look right (pacing). It is checked, not perfected, here.

### Verify on the laptop
- The outside menus' ids.
- The army overlay VM.
- The decision classes.
- The garrison opener.
- The diplomacy additions.
- `MenuViewContext` hosting menu views.

### Size
3-5 lean turns:
- census, gate and bridges: 1;
- the notification view (if needed): 1-2;
- army overlay and columns (columns if needed): 1;
- fixes: 1.

---

## Recommended order and sizes

| # | Turn(s) | Item | Lean turns (~2 h) | Needs |
|---|---|---|---|---|
| 1 | first | **Shared groundwork:** `MissionOpenerGuard`, the naval guard in `OpenWorldBattles`, `NativeMenuAction`; then **VC5** | 1 + 1 | nothing |
| 2 | | **VC4 part a:** the census, the visit shim, `WorldFightHandler`, `StreetFight` | 2 | 1 |
| 3 | | **VC2** raids, defence, foraging | 3 | 1 (`NativeMenuAction`) |
| 4 | | **VC6** realm and army actions | 3-5 | turn 6 merged; VC2 for raids |
| 5 | | **VC3** tournaments and practice | 3 | 2 (the shim, for the arena master's practice lines) |
| 6 | | **VC4 part b:** the remaining quests, alleys, prison break | 3-5 | 2, 5 (duels) |
| 7 | last | **VC1** naval battles (+1 for sea raids, VC2 step 7) | 4-6 (+1) | naval world on by default; Phase 3 steps 0, 2 and 3 |

**Total: about 21-27 lean turns** (42-54 hours of the laptop's game time at the lean pace). The row's "one lean turn
each" is too low for VC1, VC3, VC4 and VC6.

**Why this order, not VC1-VC6 as listed:**
- **Guards first.** Two things in the current build can do real damage in free play: a sea encounter fought as a land
  battle on the water, and an unknown quest opener pushing a second mission. Both are a few lines to guard, so they go
  first.
- **VC5 next.** It is the smallest, and the playtest needs a real free-play start.
- **Then VC4a.** Its census and shared pieces (shim, fight handler, guard log) remove unknowns from every later turn.
- **VC2 and VC6 are the war loop.** Lords raid constantly, and today the player can't besiege or raid in free play at
  all. That matters more to a playtest than tournaments.
- **VC1 last.** It is the largest and riskiest, and depends on the naval track's maturity (naval world default,
  sea path-finding). Until then, the guard sends sea battles to the native simulation, so they still resolve.

If the user keeps the listed order (VC1 first): do the shared groundwork first anyway, then VC1 with its 4-6 turns.

## Consolidated laptop verification list
Things to read in the decompile before the turn that uses them, in turn order:
1. **Groundwork:**
   - all `CampaignMission.Open*`, `SandBoxMissions.Open*` and `NavalMissions.Open*` methods, for the guard's patch
     list;
   - War Sails' mission manager class.
2. **VC5:**
   - the creation stage and content classes;
   - the finalise step's start position;
   - the loading window API.
3. **VC4a:**
   - the census script output;
   - the mission-started and mission-ended events and how to read their listeners;
   - `MissionFightHandler`'s dependencies;
   - the settlement-battle opener.
4. **VC2:**
   - the hostile-action behaviour, menus and option ids;
   - the land-raid opener;
   - `StartPartyEncounter` / `JoinBattle`;
   - `SetMoveRaidSettlement`;
   - the village trade route;
   - whether `PartyPresence` shows raiders.
5. **VC6:**
   - the outside menus' ids;
   - the army overlay VM;
   - the decision classes;
   - the garrison opener;
   - the diplomacy additions;
   - `MenuViewContext` hosting menu views.
6. **VC3:**
   - the `town_arena` option ids;
   - the tournament opener's signature and manager method;
   - the behaviour ↔ controller seam;
   - the knock-out rule;
   - `TournamentVM`'s constructor and leave method;
   - the arena spot tags;
   - practice's dependencies.
7. **VC4b:**
   - each remaining quest's opener;
   - the prison-break controller;
   - `OpenArenaDuelMission` users.
8. **VC1:**
   - re-binding a live ship to a formation;
   - the `PlayerEnemyTeam` setter;
   - the naval team-AI classes;
   - `NavalBattleAgentLogic` reporting;
   - the boarding-order API;
   - the ship-order view;
   - the encounter attack option id.
