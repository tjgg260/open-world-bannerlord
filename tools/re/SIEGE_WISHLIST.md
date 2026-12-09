# Siege wishlist: feasibility research (static, 2026-10-14)

GAMEPLAY_PLAN.md "Wishlist": stealth sieges, player-chosen breach points, destructible walls everywhere, and
single-soldier orders. This is research only, nothing is built. Sources: decompiled TaleWorlds.MountAndBlade,
TaleWorlds.CampaignSystem, SandBox and NavalDLC (v1.5.5 + War Sails), the native prefab XML, and our siege layers
(`src/Gameplay/Sieges`, `tools/world/siege_layer.py`, SIEGE_AUDIT.md).

**How each item fits what we have.** A siege layer is per settlement and is loaded only while it is besieged
(`SiegeLayer`). It brings the siege-only entities, the scripted navmesh faces and the paths, and it is scoped to the
settlement by `SiegeScope`. A campaign assault runs in place (`CampaignAssault` / `SiegeAssault`), and so does the
lord's hall (`LordsHallFight`). Interiors (tavern, lord's hall, prison) are pockets streamed above the town. All
wishlist items extend the layer and the assault, and none needs a separate mission.

---

## 1. Stealth sieges

At night, slip into a besieged town or castle and act there: open a gate, sabotage engines or food, kill or capture
the commander, or free prisoners. Each result feeds the assault or the campaign siege.

### Native systems

| Piece | Where | What it does | Needs in the scene / mission |
|---|---|---|---|
| Detection | `SandBox.Missions.AgentBehaviors.AlarmedBehaviorGroup` | Per-agent alarm factor (0 → 1 cautious → 2 alarmed) from sight and sound. **Sight:** a look cone from the head bone, falling off with distance (`1/(5+1.1·d²)`), halved when crouched, with day/night and indoor light factors (`Scene.IsDayTime`, `StealthIndoorLightingArea`). **Sound:** speed, crouching and armour noise (`GetEquipmentStealthBonus`), Roguery skill, `DifficultyModel.GetStealthDifficultyMultiplier`. Raises `AIStateFlag` Cautious, PatrollingCautious or Alarmed and sets a last suspicious position. Corpses seen also raise the alarm. **There is no line-of-sight ray cast:** cover is `StealthBox` volumes plus indoor lighting areas. | Agents with `CampaignAgentComponent.AgentNavigator` and this behaviour group (native town and hideout NPCs get it from their `LocationCharacter` behaviour setup). `Mission.OnAddSoundAlarmFactorToAgents` for noise events. |
| Cover | `TaleWorlds.MountAndBlade.Objects.StealthBox` | A volume (its own mesh is removed at init) inside which agents are hidden; `CoversStandingAgents`. | Placed entities with the script. |
| Stealth areas | `SandBox.Objects.StealthZone`, `StealthAreaMarker`, `StealthAreaUsePoint`, `StealthAreaMissionLogic` | Zones and use points where the hideout's sneak mode runs (enter, wait, ambush). | Scene entities (hideout scenes). |
| Patrols | `StealthPatrolPointMissionLogic` | Patrols for agents tagged `stealth_agent` / `stealth_agent_forced`, with checkpoints `sp_checkpoint_*`. | Tagged agents and points. |
| Fail counter / objectives | `StealthFailCounterMissionLogic`, `MissionObjectiveLogic` (+ views `MissionMainAgentDetectionView`, `MissionAgentAlarmStateView`, `MissionStealthFailCounterView`, `StealthMissionUIHandler`) | "Spotted N times = failed", the objective list and the detection meter on the HUD. | Views added to the mission screen. |
| Takedowns | `MissionCombatMechanicsHelper.ComputeBlowDamage`: `AgentApplyDamageModel.CanWeaponDealSneakAttack` + `AgentStatCalculateModel.GetSneakAttackMultiplier` → `AttackCollisionData.IsSneakAttack` | Sneak attacks on unaware agents get a damage multiplier. This is engine-wide and already active in any mission. | Nothing. |
| Bodies | `CorpseDraggingMissionLogic` (IPlayerInputEffector) | Drag corpses while crouched. | Behaviour only. |
| Prison break | `PrisonBreakMissionController` (SandBoxMissions prison-break mission) | Sneak into the dungeon and walk a prisoner out; uses `sp_prison_break_prisoner`, `MissionAgentHandler`, `StealthFailCounterMissionLogic`. | The dungeon scene (we stream it as an interior pocket). |
| Disguise / sneak-in | `DisguiseMissionLogic` (`OpenDisguiseMission`) + `DisguiseDetectionModel` | Walk the town disguised; guards shadow and check the player. | Town scene tags `npc_common`, `npc_wait`, `npc_passage`, `alley_marker`, `workshop_area_marker`, `spawnpoint_player`. |
| Hideout ambush | `HideoutAmbushMissionController` (+ boss-fight cinematic) | The stealth hideout: phases, ambush and boss duel. | Hideout scene entities. |
| War Sails | `NavalStorylineCaptivityMissionController`, `NavalStorylineAlleyFightMissionController`, `HelpingAnAllySetPieceBattleMissionController`, `Quest5SetPieceBattleMissionController` | Use the same SandBox stealth classes in story set pieces. **No separate naval stealth system** (the War Sails raid logic is a battle). | Quest scenes. |
| Gate from inside | `CastleGate.OpenDoor()` / `CloseDoor()`, `SetUsableTeam`, `StandingPointWithTeamLimit` | Gate levers are standing points; opening the gate is one call. | Present in every town and castle (in our world, as retagged gates). |
| Campaign effects | `SiegeEvent.BreakSiegeEngine(side, type)`; `BesiegerCamp.SetSiegeStrategy`; food stocks and `SettlementFoodModel`; `KillCharacterAction`, `TakePrisonerAction`, `EndCaptivityAction`; `SiegeEvent.SetSiegeEngineStatesAfterSiegeMission` | Native actions for every outcome: engine destroyed, starvation sped up, commander dead or captured, prisoners freed. | Campaign only. |

### Feasibility: yes, mostly native pieces

- **Detection in the open world.**
  - **Cost:** `AlarmedBehaviorGroup.UpdateAgentAlarmState` loops over `Mission.AllAgents` for every guard every
    tick, which is O(guards × agents). A town with 40 sentries in a 2,000-agent world is about 80k distance checks a
    frame, which is fine, but nothing should get it outside the infiltrated settlement.
  - **Who gets it:** sentries only. The siege layer's defender spawn set plus the settlement's own guard spots.
  - **Day/night:** `Scene.IsDayTime` decides the night bonus (0.15 instead of 1.0 for sun/moon light), so the
    infiltration needs the world's day/night on (`battle_settings day_night`; see the atmosphere notes).
  - **No line of sight:** walls don't block sight natively either (hideout scenes rely on StealthBoxes). In a town
    that is crude: a guard behind a house "sees" through it. Add a cheap ray cast (`Scene.RayCastForClosestEntityOrTerrain`)
    from the guard's eye to the player only when the factor would rise. That is our own Harmony postfix on
    `GetVisualFactor`.
- **Cover.** Generate `StealthBox` entities in the siege layer:
  - in the shadow of walls, under carts and haystacks, in alleys;
  - built by `siege_layer.py` from prop classes (`bd_cart*`, hay, crates, `stall_*`) and from wall bases;
  - or authored per culture by hand later.
- **Behaviours in our mission.** Add `StealthFailCounterMissionLogic`, `CorpseDraggingMissionLogic` and the
  stealth views late, as `SiegeAssault.AddLate` does. Remove them afterwards.
  - `MissionObjectiveLogic` gives the objective UI ("Open the east gate", "Burn the tower").
- **Actions.** Each objective is a usable point in the layer (a `UsableMissionObject` with a standing point):
  - **Open a gate.** Use the gate lever: `CastleGate.OpenDoor()` plus the passage faces, as `SiegeAssault.Tick`
    already handles. The assault then starts with that lane open. Native: `SiegeLane.RefreshLane` sees the gate
    open and the lane becomes a breach. The campaign gets no persistent effect.
  - **Sabotage an engine.**
    - In the mission: set fire to a deployed engine (`SiegeWeapon.SetDisabledSynched`, burning particles).
    - In the campaign: `SiegeEvent.BreakSiegeEngine(besiegerCamp, type)`, which removes it from the camp. That is
      the defenders' side of the story. The attackers' side is sabotaging the defenders' ballistae and mangonels on
      the walls.
  - **Poison or burn supplies.** Cut the food stocks (Fortification food stocks) by a share, or a temporary
    `SettlementFoodModel` penalty (an "effect" list we keep).
  - **Commander.**
    - Kill: `KillCharacterAction.ApplyByMurder`.
    - Capture: knock-out (the hero falls unconscious), then carry him to the gate with corpse dragging, then
      `TakePrisonerAction`.
    - Either way, the garrison leaderless lowers morale. Native: the siege AI's `QuerySystem` and the formation
      `Captain`. In the campaign, the settlement's governor changes.
  - **Free prisoners.** The dungeon pocket (`Interiors`) plus `PrisonBreakMissionController`'s logic adapted (its
    prisoner spawn `sp_prison_break_prisoner`, the walk-out objective), then `EndCaptivityAction.ApplyByEscape` for
    lords. Freed troops join the party.
- **Where it runs.** In place. The besieged settlement is already streamed with its siege layer; the player walks
  in through a sneak entry: a sewer, rope or ladder spot generated in the layer, with a "climb" usable point.
  Nothing needs a new mission.

### Recommended approach

1. A `SiegeInfiltration` MissionLogic on the open world, active only for the player's own siege at night:
   - spawn sentries with `AlarmedBehaviorGroup`;
   - add the stealth views and the fail counter;
   - when the player is spotted: everyone alarmed, the player flees or fights (a sally-like skirmish); the campaign
     gets "infiltration failed" (renown −, the party gets wounded).
2. Objectives as layer entities: `siege_layer.py` writes gate levers, engine sabotage points (on the defenders'
   ranged engines and the attackers' camp engines), the granary (`bd_sack*` / stores near the keep), the commander
   (in the lord's hall pocket) and the dungeon.
3. Results go to the campaign at once (actions above), and as assault modifiers held until the next assault
   (gate open, engines out).

**Effort:** about 2–3 weeks: detection setup and the line-of-sight postfix (3 days), the objectives (1 week), the
campaign effects and the UI (1 week), the layer tool (2 days).

**Risks:**
- `AlarmedBehaviorGroup` needs `AgentNavigator`. Our sentries must be built as native town guards are
  (LocationCharacter-style behaviour sets) or get the group added by hand.
- HUD views must be added to the open world's mission screen (GameplayHost.NewViews pattern).
- Night lighting in our world must be dark enough to matter (the atmosphere work).

---

## 2. Player-chosen breach points (ladders and towers anywhere)

### How native attaches them

- **SiegeLadder** (`SiegeLadder.cs`, spawned by `SiegeLadderSpawner`).
  - **Spawner parameters:** `SideTag` (left / middle / right → `WeaponSide`), `TargetWallSegmentTag`,
    `OnWallNavMeshId`, `DownStateRotationRadian`, `UpperStateRotationRadian`, `BarrierTagToRemove`,
    `IndestructibleMerlonsTag` (`AssignParametersFromSpawner`).
  - **Geometry:** one fixed-length prefab per height: `siege_ladder_6m / 7m / 8m / 11m / 14m` (+ ghost, design and
    spawner variants). The ladder rotates about its base from the down to the up angle (animation
    `siege_ladder_rise`). The up angle is what lays it on the wall top.
  - **Navmesh:** one face group, `OnWallNavMeshId`, runs from the ground to the wall walk. It is marked
    `Scene.MarkFacesWithIdAsLadder(id, true)` (agents climb on it) and enabled with `SetAbilityOfFacesWithId` when
    the ladder is up. The faces are part of the scene's static navmesh, connected at both ends. Our layer imports
    them from `NavMeshPrefabs/cwe_siege_<id>.bin`; ladder faces are joined to the ground and the wall top
    (SIEGE_AUDIT, the town_EN1 check).
  - **Climbing control:** `LadderQueueManager` (two per ladder: attackers 3 wide, defenders 1) on the ladder entity,
    keyed to the face id. Neighbour ladders share queues.
  - **The wall it targets:** the first entity tagged `TargetWallSegmentTag` that has a `WallSegment`. It sets
    `wall.AttackerSiegeWeapon = this`.
  - **AI barriers:** entities tagged `BarrierTagToRemove` (invisible walls on the wall walk) are removed when the
    ladder goes up.
- **SiegeTower** (`SiegeTower.cs`, `SiegeTowerSpawner`).
  - **Parameters:** `PathEntityName`, `TargetWallSegmentTag`, `SideTag`, the ditch, soil and ground face ids
    (`SoilNavMeshID1/2`, `DitchNavMeshID1/2`, `GroundToSoilNavMeshID1/2`, `SoilGenericNavMeshID`,
    `GroundGenericNavMeshID`), the open-state ramp rotation, `BarrierTagToRemove`.
  - **Prefabs:** one per wall height: `siege_tower_5m / 9m / 12m`.
  - **Movement:** `SiegeWeaponMovementComponent` follows a named scene path (`Scene.GetPathWithName`, `PathTracker`)
    at the path's own frames. It does **not** follow the terrain: the path points must lie on smooth ground. Wheels
    spin from the distance travelled.
  - **The ditch:** when deployed, the soil faces replace the ditch faces (`SwapFaceConnectionsWithID(groundToSoil,
    ditch, soil)` + `SetAbilityOfFacesWithId`). Back again when it is removed.
  - **Own navmesh:** dynamic, ids `DynamicNavmeshIdStart + 1…7`. +3 is the gate and ramp face that joins the wall
    top when the ramp drops (`GetGateNavMeshId`); +1, 5, 6, 7 are the ladders inside it ("difficult" ids).
- **Lanes and AI.**
  - `TeamAISiegeComponent`'s constructor collects every `SiegeWeapon` (ladders, ram, towers =
    `PrimarySiegeWeapons`), every `WallSegment` and `CastleGate` (= `CastleKeyPositions`).
  - **Exactly 3 `SiegeLane`s** by `FormationAI.BehaviorSide` (left / middle / right). Each lane has the engines and
    defence points with that side.
  - **Lane state:** `SiegeLane.DetermineLaneState`: Unused, Used, Active, Contested, Conceited, Abandoned, Safe.
    `RefreshLane` drops disabled engines and sets `IsBreach` when a defence point is a breached wall.
  - **Which lanes get used:** `TacticBreachWalls.DetermineCurrentLanes`:
    - breaches first;
    - otherwise the usable lanes, with a preference for non-ladder engines once a breach exists;
    - for small armies, only the biggest lane (`CalculateLaneCapacity`);
    - otherwise the gate lanes.
  - **Engines in use:** the formations' `BehaviorUseSiegeMachines` / `BehaviorWaitForLadders` /
    `BehaviorAssaultWalls`, through `UsableMachine` detachments and standing points.
  - **Deployment points** only decide which engine stands where at start (`SiegeWeaponAutoDeployer`). Engines don't
    need them afterwards.

### Can we generate one for any wall segment at runtime? Yes, with limits

**For a ladder at a chosen spot on a wall:**
1. **Wall-top geometry.** Find the wall walk and the outer face: ray-cast down from above the chosen point
   (`Scene.RayCastForClosestEntityOrTerrain`) and read the world navmesh there (`GetNavMeshFaceIndex`; the
   wall-walk faces are id 0 in our world, flagged by height). That gives the top height h, the wall's outer normal
   and the ground at the foot.
2. **The ladder.** Pick the shortest prefab longer than √(h² + run²) from 6, 7, 8, 11, 14 m. Instantiate
   `siege_ladder_<n>m` (the spawner's own prefab) with `SpawnerEntityMissionHelper`, or copy what the spawner does.
   Call `AssignParametersFromSpawner(side, tag, faceId, down, up, barrierTag, "")`; the up angle comes from h and
   the base distance.
3. **The navmesh.** Write a ladder face group (a quad strip from the foot to the wall walk, edges snapped to the
   ground faces and the wall-walk faces) as a NavMeshPrefab file. We already write these (`nmg.write`), and it ports
   to C#. Import it with `ImportNavigationMeshPrefab` at a fresh id, attach connected (`SiegeLayer.ImportNav`), and
   `MarkFacesWithIdAsLadder` happens in the ladder's `OnInit`.
4. **The wall it targets.** Create a `WallSegment` entity at the wall top (a small prefab of ours: the WallSegment
   script with `SideTag` and the `middle_pos` / `wait_pos` children carrying `TacticalPosition`) and tag it for the
   ladder. The lane gets its defence point.
5. **The AI barrier.** Optional: one `_barrier` entity on the wall walk, tagged, so defenders don't wander off it.
6. **The lane.** Choose the side by the wall's bearing from the settlement centre (left / middle / right as the
   native scene's lanes: we know their origins from `*_attacker_origin` tags). Add the ladder to that lane's
   `PrimarySiegeWeapons` and the new WallSegment to its `DefensePoints` before `OnDeploymentFinished`
   (`SiegeAssault.Begin` already runs that order). There are only 3 lanes; a 4th would need `TacticBreachWalls`
   and `SiegeQuerySystem` to accept it. `TeamAISiegeComponent.Tick` iterates `SiegeLanes.Count`, but the tactic and
   the query system assume three sides, so map new points onto the nearest side.

**For a tower:** possible but heavier.
- **Prefab:** 5, 9 or 12 m by wall height; the ramp must reach the wall walk within about ±1 m.
- **Path:** generate a path from a start point 80–150 m out to the wall face (`Scene.AddPath` / `AddPathPoint`, as
  the layer already does for native paths). It needs ground graded smooth enough for the tower (slope < ~10°; the
  tower doesn't follow the terrain). Sample the world heightmap along the line and reject spots that are too
  rough, or offer only spots where it is smooth.
- **Ditch:** no ditch faces (ids −1): towns without a moat don't need them. Where a moat exists, generate a
  soil-fill face group the same way as ladder faces.
- **Navmesh:** the tower brings its own dynamic navmesh (the prefab's). The +3 ramp face must meet the wall-walk
  faces when the ramp drops. Native authors line them up; for generated spots, add a short bridge face group at the
  wall edge, enabled on arrival (`HasArrivedAtTarget`).

**Choosing the spot (siege camp phase).**
- In the open world the player walks around the besieged walls during the camp phase (`menu_siege_strategies` is
  shown over the world).
- An interaction ("Mark a breach point") on any wall stretch: the interaction framework (InteractionHub) gets a
  "wall" target when the player looks at a wall within 30 m.
- A ghost of the engine (the native `_ghost` prefabs: `siege_ladder_8m_ghost`, `siege_tower_9m_ghost`) shows the
  placement, green or red by the checks above (height fits a prefab, ground slope, tower path clear, not within
  10 m of another engine).
- Confirming adds the spot to the camp's plan, and the campaign engine counts still apply. A ladder spot costs
  nothing, matching native, where ladders are free with preparations; a tower spot needs a built tower.
- Spots are saved with the siege (`OpenWorldSaveBehavior`). At the assault, `SiegeAssault.Begin` spawns the
  engines at the chosen spots instead of the deployment points (or in addition to them).
- Optional UI: a top-down "siege plan" overlay of the walls (the native deployment-phase order-of-battle screen is
  for formations, not engines).

**Effort:**
- Ladders anywhere: about 2 weeks. Wall-top probe, prefab choice, runtime navmesh prefab writer in C#, a
  WallSegment marker prefab, lane mapping and the interaction.
- Towers: another 1.5–2 weeks. Path generation, the slope check, the ramp bridge face.

**Risks:**
- The ladder up-angle must lay the ladder's top bar on the wall's crenels (the native angles are authored). A wrong
  angle floats or clips the ladder. Use the wall-walk edge height plus the prefab's known bar offset.
- Merlons in the way: `IndestructibleMerlonsTag` and the merlon `DestructableComponent`s. Natively a ladder's merlon
  breaks. Pick the nearest merlon and break it (`DestructableComponent.SetDestructionLevel`), or snap the spot to a
  crenel.
- Ladder navmesh connectivity is the open question from the assault spike (does a connected attach join prefab
  faces to static faces?). Settle it first, because generated ladders depend on it.
- The lane AI was tuned for 3 authored lanes. Many generated points on one side make one fat lane; that is acceptable.

---

## 3. Destructible walls everywhere

### What native has

- **WallSegment breaches.** Only some wall prefabs have broken forms. Of about 280 `*castle_wall*` prefabs,
  **30 have a `_broken` variant**: the `a` and `d` straight pieces per culture and level (`empire_castle_wall_a_l3_broken`,
  `battania_castle_wall_d_l1_broken`, `nord_castle_wall_a_l1_broken` + merlons...).
  - **Structure:** a scene's breachable section is a root holding the `WallSegment` script, with a `solid_child`
    (the intact wall, its own WallSegment) and a `broken_child` (`visible="false"`, the breached mesh with a rubble
    ramp).
  - **Navmesh ids** on the root WallSegment: `_properGroundOutside/InsideNavmeshID`, `_underDebrisOutside/Inside`,
    `_overDebrisOutside/Inside`, `_underDebrisGeneric`, `_overDebrisGeneric`, `_onSolidWallGeneric`.
  - **Switching:** `OnChooseUsedWallSegment(isBroken)` (called by `SiegeMissionPreparationHandler` from the
    campaign's wall hit points) swaps the children and the faces: separate ground from under-debris, disable
    under-debris, enable over-debris and merge it with proper ground, disable the faces on top of the solid wall.
    It sets `IsBreachedWall` and moves `MiddleFrame` to the broken child's `middle_pos`. The lane becomes a breach
    (`SiegeLane.RefreshLane`) and `TacticBreachWalls` sends everyone through.
  - **Only before the fight.** Native never breaks a wall during the battle. Mangonels and trebuchets in a siege
    mission hit merlons and engines (`DestructableComponent` with `DestroyedByStoneOnly`), not walls.
- **DestructableComponent** (`DestructableComponent.cs`). A chain of destruction states (`DestructionStates` = prefab
  names, e.g. `debris_empire_l3`), applied as hit points fall:
  - `ReplaceEntityWithBrokenEntity` instantiates or shows the next state at the reference entity's frame;
  - children with `BodyFlags.Dynamic` become rigid bodies with an impulse (`ApplyPhysics`) and are removed after
    10–12 s (`Mission.AddTimerToDynamicEntity`);
  - the state's MissionObject may switch navmesh faces on (`SetAbilityOfFaces(true)`).
  - That is the engine's whole "fracture": pre-fractured pieces swapped in, no runtime mesh cutting.
- **Gates** (`CastleGate`) are destructible (`IsDestructable`) and open their passage, which `SiegeAssault.Tick`
  handles.

### Options

**(a) Builder-generated broken variants per segment.** `siege_layer.py` (offline) does this:
1. Walks every wall piece of the settlement (prefab instances `*_castle_wall_*`).
2. For pieces with a native `_broken` sibling (same culture, letter and level): copies the native structure (root
   WallSegment, solid child = the piece, broken child = `<prefab>_broken`, hidden), with the scene's `mesh_bender`
   bend copied to both.
3. For pieces without one (b and c straights, corners, towers): uses the culture's `a` broken mesh scaled along the
   wall (a straight `a` wall is 10–12 m), and a flat cut where the length differs (an end cap from the `_broken`
   prefab's edge). Corners and towers stay unbreakable.
4. **Breach navmesh per segment:** generated in the layer's nav prefab.
   - an under-debris strip (the ground faces at the wall foot, inside and out, cut along the wall line);
   - an over-debris ramp (from outside ground up the rubble to inside ground);
   - ids allocated per segment, so the native switching code runs unchanged.
5. A breach then works exactly as native (`OnChooseUsedWallSegment`), at assault start (campaign bombardment) or
   during it (below).

- **AI:** the native lane logic as is. Every generated segment needs a `SideTag` → lane mapping (by bearing), and
  `TacticBreachWalls` already prefers breaches.
- **Memory:** broken meshes are shared resources, already loaded by any castle using them. Per segment it is one
  more entity tree, hidden. A town has 60–110 wall segments (SIEGE_AUDIT "walls"); about 60–100 extra entities and
  about 10–20 navmesh faces each, ≈ 1–2k faces per settlement. That is small next to a settlement's piece count.
  Only in the layer, so only while besieged. Pack size grows maybe +20–40% per layer.
- **Performance:** none while intact (hidden entities aren't drawn). A breach is one `OnChooseUsedWallSegment`:
  face switching, which costs the island re-floods measured on the whole-map navmesh (navmesh-faceid-index.md), up
  to ~1–5 s per switch until the face-id index hooks land. **That is the blocker for breaking walls mid-battle.**
- **Effort:** about 2–3 weeks: the variant matching and scaling, the navmesh strips and ramp in the tool, lane
  mapping.

**(b) Runtime damage by swapping pieces (mid-battle breaching).** On top of (a):
- Give each breachable segment a hit-point pool (our own `MissionObject`, or a `DestructableComponent` on the solid
  child with `DestroyedByStoneOnly`).
- Mangonel and trebuchet stones (`RangedSiegeWeapon` projectiles hit `OnHit`) wear it down; at 0 → call
  `OnChooseUsedWallSegment(true)` mid-mission, plus a debris burst (a native debris state `debris_<culture>_l3`
  with dynamic bodies) and particles.
- An intermediate damaged state can be the native `damage_decal` entities (shown, as `SiegeMissionPreparationHandler`
  does) and merlon breaks.
- **AI:** the lanes refresh every tick (`TeamAISiegeComponent.Tick` → `RefreshLane` / `DetermineLaneState`), so a
  wall breached mid-battle becomes a breach lane by itself, and `TacticBreachWalls` re-plans. Defenders reposition
  through the native `TacticDefendCastle` lane logic.
- **Memory:** debris bodies (10–30 per breach) live 10–12 s.
- **Performance:**
  - the face switch (above) is the cost to fix first;
  - aiming: the native ranged-siege AI targets engines and formations (`RangedSiegeWeaponAi`), not walls. Wall
    targets for AI crews need our own targeting (pick the lane's wall segment and aim at its centre).
  - The player's own engines can simply aim at walls.
- **Effort:** +1–2 weeks after (a), plus the navmesh face-id index (native hooks F/G, already designed).

**(c) True runtime fracture.** The engine has none: no mesh cutting, no Voronoi fracture, no runtime collision
cooking. DestructableComponent only swaps pre-built states.
- **Possible offline:** pre-fracture each wall piece into chunks (Blender Voronoi, then a new `debris_*` prefab per
  wall piece). That needs a mesh pipeline into Bannerlord resources (`.tpac` / ModuleData models), which we don't
  have.
- The runtime would be the same as (b) with a better-looking state.
- **AI:** as (b); the navmesh still comes from generated ramps, not from the fractured shapes.
- **Memory and performance:** chunked meshes per wall type (MBs per culture); dynamic bodies per breach (30–100).
  Fine for a few breaches at a time.
- **Verdict:** not worth it now. (a) + (b) give breaches anywhere with native-looking rubble.

### Recommendation

Do **(a)** in the layer tool, then **(b)** once the face-id index hooks make face switching cheap (they are needed
for engine loading anyway). Skip (c).

**Risks:**
- Scaled `a` broken meshes on odd-length walls will look stretched. Restrict breaches to wall lengths within ±15%
  of the `a` piece, or use end caps.
- `mesh_bender` (curved walls) on broken meshes: copy the bend amount. Unverified that the broken meshes bend the
  same.
- Generated ramps must avoid inside buildings: clip the inside ground strip to free navmesh (`GetNavMeshFaceIndex`
  on the world mesh).

---

## 4. Single-soldier orders (user, 2026-10-14)

"Take down that guard with your bow so we can put a ladder at the back of the settlement." Order one man instead
of a formation.

### Native systems

- **Native's orders** go to formations only (`OrderController`: move, charge, fire at will / hold fire, facing),
  and the formation AI decides each man's target. Nothing in the game orders a single agent. The per-agent AI calls
  underneath are all public on `Agent` (thin wrappers over `MBAPI.IMBAgent`):

| Call | Effect |
|---|---|
| `SetAutomaticTargetSelection(false)` + `SetTargetAgent(target)` | He fights only that agent (melee or ranged, by his weapon). `GetTargetAgent()` reads it back. |
| `SetScriptedPosition(ref pos, humanLikeDelay, flags)` / `SetScriptedPositionAndDirection` | He walks or runs to a spot. Flags (`AIScriptedFrameFlags`): `GoToPosition`, `NoAttack` (hold fire on the way), `DoNotRun`, **`Crouch`** (sneak there), `RangerCanMoveForClearTarget` (an archer shifts for a clear shot), `NeverSlowDown`, `Drag` (carry a body). |
| `SetScriptedTargetEntity(entity, AISpecialCombatModeFlags.AttackEntity)` | He attacks an object: a door, an engine, a barricade. |
| `SetLookAgent(agent)` | He watches someone (aiming before the order to loose). |
| `DisableScriptedMovement()`, `SetAutomaticTargetSelection(true)` | Back to normal. |
| Formation membership: `agent.Formation = null` / back, `SetDetachableFromFormation` | Out of his formation while the order runs, so the formation AI doesn't pull him back. |
| `UsableMachine` standing points (`agent.UseGameObject`) | "Use that": the gate lever (`CastleGate`), a ladder (`SiegeLadder`), a ballista. |

- **Line of fire:** `Scene.RayCastForClosestEntityOrTerrain` from the archer's eye to the target's.
- **Range:** the weapon's `MissionWeapon` stats.
- **Firing spot:** sample points around the target at bow range (30–80 m), keep those on the navmesh
  (`GetNavMeshFaceIndex`) with a clear ray, prefer cover (`StealthBox`, walls, night shadow) and a short path.
- **Native's own ranged AI** then aims and looses. With `RangerCanMoveForClearTarget` he fixes small occlusions
  himself.

### Detection (with stealth sieges)

- The target and the sentries around him run `AlarmedBehaviorGroup` (section 1). The archer walking up raises
  their alarm by sight and sound. With `Crouch`, at night, and from cover it rises slowly.
- A miss or a wound alarms the target. A kill is a sneak attack only if the target was unaware (`IsSneakAttack`:
  damage multiplier).
- A body in view of another sentry raises his alarm (the corpse check in `GetVisualFactor`). A follow-up order,
  "drag him out of sight" (`Drag` flag / corpse dragging), becomes part of the plan.
- **Result:** the sentry's wall stretch has no defender. That is the spot for a player-chosen ladder (section 2), or
  the gate lever for a "use that" order.

### How the player gives the order

- In the open world, with the interaction framework (InteractionHub):
  1. look at one of your men and hold interact: a small radial opens (Shoot / Take down / Follow me / Hold here /
     Use that / Drag body / Cancel);
  2. look at the target: an agent, a door, a lever, a ladder spot. It is highlighted.
- A man under an order gets a marker; his order shows in a short list (the native order HUD is per formation).
- **Squads:** select 2–5 men (look at them in turn) for one order. "You three, shoot the wall guards when I say."
- **Timing orders:** "Wait for my signal" (shoot on a key press) for coordinated takedowns.

### Feasibility

**Yes.** Everything the order needs is public and native.
- The work is ours: the interaction and radial, an order behaviour that runs each order as a small state machine
  (go to the spot, aim, loose, report; give up when the target moves out of range or the path fails), the
  firing-spot search, and the HUD.
- **Effort:** about 1 week for shoot / take down / follow / hold / use; +3–4 days for squads, signals and drag.
- **Fits:** stealth sieges (section 1) and breach points (section 2). It also works in field battles and townsfolk
  fights. It runs in the open world itself, so it works anywhere.

### Risks

- The formation and siege AI re-assign men (the `TacticBreachWalls` detachments). An ordered man must be out of his
  formation and excluded from detachments (`UsableMachine` users) until the order ends.
- Target agents that die, are removed, or are re-streamed (townsfolk fading) need `OnAgentRemoved` handling.
- An archer's shots at long range miss a lot (native accuracy), so "take down" may take several arrows and alarm the
  target. That is also a design lever.

---

## Built: breach points and walls (branch claude/breach-walls, 2026-10-17, not yet run)

Managed code only, in `src/Gameplay/Sieges/Breach/`, every slice behind a switch that defaults to off. The plan's slice
names (tools/design/SIEGE_WISHLIST_PLAN.md on claude/siege-wishlist):

| Slice | What | Switch | Test flag (siegecampaign) |
|---|---|---|---|
| B1 | `WallProbe`: across the wall along the radius, ray casts find the top and the outer face; the wall walk is the navmesh face on top; ladder by height (lean 12-30 degrees), foot slope, gate and engine gaps, lane by the nearest `*_attacker_origin` | `siege_breach_points` | `breachprobe` |
| B2 | `BreachPoints`: a copy of a layer ladder spawner (its authored frames) moved to the spot, lean recomputed from the template's own top offset and reach, a copied wall segment as the target, the climb a generated NMG9 face group (`BreachNav`: ground pad, run, walk pad) imported at a fresh dynamic id and attached connected | same | `breachplan`, `ladderat<x>,<y>` |
| B3 | SideTag by lane; engines exist before the siege team AI, so its lanes collect them (added to the lanes too if the AI exists) | same | same |
| B4 | `BreachPlan` (saved as strings) + `BreachPlanner`: Ctrl+B in the siege camp marks the wall in view (probe, ghost, Ctrl+B again); built at once in the camp phase | same | same (rows round-trip) |
| B5 | Tower: a layer tower spawner copy whose wall height matches within 0.8 m, its path moved with the ground's heights (<= 10 degrees), a ramp bridge face group on arrival; replaces a deployed native tower one for one | `siege_breach_towers` | `breachtower` |
| W1 | The campaign's wall hit points break any number of native breachable sections, ordered round from the outer gate | `siege_breachable_walls` | `walls0` |
| W3 | Stones (physics missiles, `Mission.MissileHitCallback` postfix) wear wall pools down: native sections break natively; any other wall piece breaks at runtime (piece hidden, the culture's `_a_l<n>_broken` scaled in its place, a rubble-ramp face group, the walk's faces over the gap off one by one, a breached wall segment copy added to the lane) | `siege_wall_damage` (`siege_wall_hit_points` 600, `siege_wall_stone_damage` 100) | `wallhp<n>` |
| W4 | `WallTarget` (ITargetable, tagged attackMe) at lane walls and pools; attacker engines' threat seekers reset | same | same |

Navmesh cost: a connected attach re-floods the whole map's islands (seconds; the sieges session's measurements), so
generated faces come in batches: every planned spot's faces in one import and one attach update (as the layer loads,
then at the assault's start for spots marked since; Ctrl+B only plans), and the rubble ramps of the wall pieces by
the lanes' walls (`siege_wall_prebuilt`, 8) in one batch at the assault's start, switched off until their wall falls.
Only a breach elsewhere imports at the moment it falls (logged as a hitch). Wall-walk faces over a gap are switched
off with one island update.

Not done: W2 (builder-generated broken variants and per-segment breach navmesh in `siege_layer.py`): the runtime
breach of W3 covers any straight wall piece without a rebuild, with a generated ramp instead of authored faces. W0
(the peacetime breach gaps) stays the sieges session's.

Decisions taken (the plan's open ones, to revisit): a ladder spot costs nothing; a tower spot needs a tower the camp
built; at most 6 spots a siege (`siege_breach_max`); walls do break mid-battle (W3, behind its switch); the AI keeps
native lanes for its own sieges.

Runs 1-12 (town_EN1, module copy CalradiaWorldEngineOrders, 2026-10-17/18) answered:
- **B0: yes.** A connected attach of our generated faces joins them to the world's static faces: the generated
  ladder's climb has a path from the foot to the wall walk (7.1 m for 9.3 m straight), the runtime rubble ramp across
  a breach (19.2 m for 15.7 m). (The layer's own native ladders do not join: 1 face, an unjoined edge, no island --
  the sieges session's open problem, not this one.)
- **Prefab names:** the engine imports only navmesh prefab names it indexed at start-up, and reads the file at import
  (play:navwrite). Generated faces go into shipped placeholders `NavMeshPrefabs/cwe_breach_slot_00..15.bin`.
- **Costs:** a ladder batch 346 ms, 3 ramps in one batch 0.7-1.5 s, a pre-built ramp switched on 20 ms; a native
  section broken mid-battle 0.78-0.95 s.
- **Crashes found and fixed:** a ramp laid over the world's ground faces (two faces over the same ground: the game
  went down within seconds of use, no report) -- the ramp now lies over the wall's footprint and the world faces under
  it go off first, as native under-debris faces do; and a wall broken under a ladder -- ladders within 10 m of a
  breach are disabled, breach candidates keep 10 m from ladders. Ladders alone, breaches alone and both together then
  ran 300-400 s assaults.
- **The probe** works on the layer's straight wall pieces (their own box) with the navmesh for the ground (a town's
  ground is its own meshes, metres above the terrain). At town_EN1 one of 24 stretches fits a ladder (6.5 m wall, 8 m
  ladder at 24 degrees); most of its walls are 13-20 m over the ground outside or have no navmesh at their foot.
- **WallTarget** (the mod's own script component) is accepted by the engine.
- Not seen yet: a generated ladder raised and climbed (native holds the ladders in these runs: the assault itself is
  the sieges session's open work), stones from attacker engines (the test camps build a tower and a ram only).

## Summary

| Item | Verdict | Approach | Effort | Main risk |
|---|---|---|---|---|
| Stealth sieges | Feasible, mostly native parts | `AlarmedBehaviorGroup` sentries + stealth views + fail counter in the open world at night; objectives as layer usable points; outcomes through native campaign actions (`BreakSiegeEngine`, food, `KillCharacterAction`/`TakePrisonerAction`, `EndCaptivityAction`, gate open as an assault modifier); prison break in the dungeon pocket | 2–3 weeks | No line of sight natively (add a ray-cast postfix); sentries need `AgentNavigator`; night must be dark |
| Player-chosen breach points | Feasible for ladders, harder for towers | Wall-top probe → ladder prefab by height → generated ladder face group (NavMeshPrefab written at runtime) → WallSegment marker → nearest of the 3 lanes; towers add a generated path with a slope check and a ramp bridge face; choose spots in the camp phase by interaction with ghost prefabs | Ladders 2 weeks, towers +1.5–2 weeks | Ladder face connectivity (open from the spike); ladder up-angle vs crenels; only 3 lanes |
| Single-soldier orders | Feasible, all native calls | Look at a man, pick an order, look at the target; per-agent `SetTargetAgent` / `SetScriptedPosition` (Crouch, RangerCanMoveForClearTarget) / `SetScriptedTargetEntity` / use points, out of his formation; firing-spot search with ray checks and cover | ~1 week (+3–4 days squads and signals) | Formation and siege AI re-assigning men; long-range misses alarm the target |
| Destructible walls everywhere | Feasible: (a) + (b) | Builder makes per-segment broken variants (native `_broken` siblings where they exist, the scaled `a` piece elsewhere) + breach navmesh; runtime HP pools break them mid-battle via `OnChooseUsedWallSegment`; true fracture not supported | (a) 2–3 weeks, (b) +1–2 weeks | Face switching cost on the whole-map navmesh (needs the face-id index hooks); stretched meshes |
