# Wishlist campaign research: portage and embark-anywhere (static, BL 1.5.5 + War Sails)

Builds on `NAVAL_CAMPAIGN_RESEARCH.md` (not repeated). Aliases:
- `MP` = BASE `TaleWorlds.CampaignSystem.Party/MobileParty.cs`; `AP` = BASE `TaleWorlds.CampaignSystem.Naval/AnchorPoint.cs`
- `NH` = BASE `Helpers/NavigationHelper.cs`; `G` = `NAV/NavalDLC.GameComponents/`
- NAV line numbers are raw ILSpy output (with the `//IL_` comment lines).

**Correction to the prior notes:** the "Shallow Draft" speed term is **not** a penalty for deep-draft hulls. It applies
**only to hulls with `CanNavigateShallowWater`**: each one adds +6.6 % of its own campaign speed on CoastalSea/River/
UnderBridge faces and subtracts 6.6 % elsewhere (OpenSea). Deep-draft hulls get no term at all (`G/NavalDLCPartySpeedCalculationModel.cs:221-230`).
No code anywhere stops a deep-draft ship from entering a river.

---------------------------------------------------------------------------------------------------
## A. Portage (carrying light ships overland)

### A.1 Native behaviour of a ship-owning party on land
- **Capability.** `HasNavalNavigationCapability` (MP:312 -> `G/NavalPartyNavigationModel.cs:132-151`) is true whenever the party
  owns ships (`Ships.Count > 0`), on land or at sea. A landed party's `NavigationCapability` (MP:498-512) is therefore
  `All` (Default|Naval). `HasLandNavigationCapability` is a separate saved flag (MP:308, `SetLandNavigationAccess` MP:1648).
- **Where the fleet goes on landing.** In `FinishNavigationTransitionInternal` (MP:1748-1785), when the transition lands the
  party (`flag == false`) and it owns ships: `Anchor.Position = Position;` (MP:1761). At that moment `Position` is still
  the **sea-side** transition start (set by `InitializeNavigationTransitionParallel` MP:1690-1706). After that `_position`
  becomes the land end point, and `Anchor.SetLastUsedDisembarkPosition(EndPositionForNavigationTransition)` (MP:1783).
  Landing in a port settlement instead sets `Anchor.Settlement = settlement` (`EnterSettlementAction.ApplyForParty` :83-86).
- **The fleet stays put.** `AnchorPoint` is pure data (AP): `_position`, `_settlement`, `_lastUsedDisembarkPosition`, `ArrivalTime`,
  `IsDisabled`. No behaviour moves it while the party walks away. The only writers are listed in the prior notes, plus
  `KingdomManager.cs:265` (siege capture with blockade: anchor to the captured town) and `ChangeShipOwnerAction.cs:49-51` (a party
  receiving its first ship gets its anchor at the giver's settlement). The party can walk anywhere, and its ships
  stay in `Party.Ships` the whole time.
- **What ships do for a land party: nothing.**
  - Land speed is `BaseModel.CalculateBaseSpeed` (`G/NavalDLCPartySpeedCalculationModel.cs:58-66`), which ignores ships.
  - Ship holds (`Ship.InventoryCapacity`) count **only at sea** (`G/NavalDLCInventoryCapacityModel.cs:32-52`). Cargo that fitted
    in the holds becomes "Overburdened" on landing.
  - Ships are lootable only in naval map events: `FieldBattleEventComponent.CanLootDefeatedPartyShips` = `IsNavalMapEvent && no retreat`
    (:373-378). If a non-player clan party is destroyed **on land**, its ships are redistributed by
    `NavalShipDistributionCampaignBehavior.OnMobilePartyDestroyed` (:28-34).
- **Calling the fleet.** `AnchorPoint.CallFleet(Settlement)` (AP:156-164) is the only call API, and it takes a **settlement**.
  It sets `ArrivalTime = Now + PartyTransitionModel.GetFleetTravelTimeToSettlement` (`G/NavalDLCPartyTransitionModel.cs:87-127`:
  remaining ETA + `pow(navalDist,0.95)/35` h, clamped 3..48 h, ShoreMaster perk, total capped 48 h). It then sets
  `Settlement` (Position = PortPosition). While `IsMovingToPoint`, `Position` returns Invalid (AP:63-71) and nothing travels
  visibly: arrival is a timestamp, and `Campaign.cs:852-856` -> `TryUpdatePlayerAnchorInfo` prints "Your fleet has arrived".
  The player can reach it only from the port menu (`call_fleet`, NavalTransitionCampaignBehavior:188-205).
  **There is no call-to-a-coast API.** `Anchor.Position` has a public setter, but `ArrivalTime` is `private set`.
- **AI parties already get an implicit "fleet meets you".** When an AI party embarks at any shore, the embark duration is
  `GetTransitionTimeForEmbarking` (`G/NavalDLCPartyTransitionModel.cs:25-71`):
  - 48 h if the anchor is invalid (:40-42);
  - otherwise `MapDistanceModel.GetDistance(Anchor.Position, EndPositionForNavigationTransition, Naval)`; 0 h under 10 units (:65),
    else `pow(d,0.95)/35` h clamped 3..48 (:139-147).
  So the ships "sail around" to the new shore, abstractly. **Nothing lets ships travel *with* a party over land.**
- `ResetPosition()` (AP:287-291) is called on every embark (`SetSailAtPosition` MP:1708-1719, finished sea transition MP:1755-1758),
  on raft state (MP:381), on `LeaveSettlementAction` at sea (:28-31), and by the storyline.

### A.2 What portage needs (design and patch points)
Native has **one anchor per party**, so every ship is either "with the party at sea" or "parked at Anchor". Portage
needs a third state, "hauled with the party on land". Recommended model, which keeps native saves and AI untouched:

1. **Hauled state lives in our own `CampaignBehaviorBase`** (SyncData: the set of hauled `Ship`s + a flag), not in AnchorPoint.
   - **Start hauling** (the player at the anchor or at a shore, with only hauling-eligible ships): call `Anchor.ResetPosition()`, so
     no stale coast anchor remains, and mark the ships hauled. Ships stay in `Party.Ships`, so `HasNavalNavigationCapability`
     stays true.
   - **Partial portage.** Ships left behind must leave the party: `ChangeShipOwnerAction.ApplyByStashingShipIntoSettlement`
     (port only), or a hidden "fleet" `MobileParty` holding at sea (`ApplyByTransferring`). There is no native partial-anchor.
2. **Re-launch at another shore/river:** `MainParty.SetSailAtPosition(seaPos)` (instant; it resets the anchor anyway), or a timed
   launch (B.1 recipe) where our **wrapped transition model returns the haul-launch time** for hauled parties. That is a
   `PartyTransitionModel` subclass added with `CampaignGameStarter.AddModel`. Models chain via `MBGameModel<T>.BaseModel`
   (`TaleWorlds.Core/MBGameModel.cs:5-10`), so no Harmony is needed. Without it, an invalid anchor means a **48 h** embark (:40-42).
3. **Do not move `Anchor.Position` onto land.** `AnchorPoint.CheckPositionsForMapChangeAndUpdateIfNeeded` (AP:273-285, called from
   MP:2142 on load and map change) snaps any non-naval anchor to the nearest naval face. `GetTransitionTimeForEmbarking`
   would then measure from that snapped point.
   - If a visible "fleet follows" anchor is wanted anyway, write a **naval** point: `new CampaignVec2(v, isOnLand:false)` on a
     valid naval face.
   - A **call-fleet-to-a-coast** variant: set `Anchor.Position = seaPoint`, then set `ArrivalTime` via
     `AccessTools.PropertySetter(typeof(AnchorPoint),"ArrivalTime")` to `Now + hours`, recomputing the private
     `GetAnchorReachDurationInHours` formula.
4. **Hauling speed penalty:** a wrapping `PartySpeedModel` (AddModel after NavalDLC's) whose `CalculateBaseSpeed` calls
   `BaseModel.CalculateBaseSpeed(...)` and, when `!IsCurrentlyAtSea && hauling`, does
   `AddFactor(-x, "Hauling ships")`. The penalty could scale by hull mass / crew (table below), like the herd/cargo factors in
   `DefaultPartySpeedCalculatingModel.cs:133-186`. Then call `MobileParty.UpdateVersionNo()` (public, MP:3099) to dirty the
   cached speed (`_lastCalculatedBaseSpeedExplained`, MP:3146-3182).
   - **Caveat:** our player moves physically, so the campaign speed only affects AI and time math. The in-world
     walk speed must be slowed mission-side.
5. **Capacity and cargo while hauling (optional):** wrap `InventoryCapacityModel` to keep the hold capacity on land, or keep the
   native land rule (cargo must fit pack animals).

Harmony targets, only if the wrapper approach is not enough:
- `NavalDLCPartyTransitionModel.GetTransitionTimeForEmbarking` (postfix; launch time for hauled parties)
- `NavalDLCPartySpeedCalculationModel.CalculateBaseSpeed` (postfix; hauling penalty)
- `AnchorPoint.CheckPositionsForMapChangeAndUpdateIfNeeded` (prefix skip if we ever park an anchor on land)
- `MobileParty.FinishNavigationTransitionInternal` (postfix; on landing with hauled ships, re-`ResetPosition` the anchor
  instead of `Anchor.Position = Position`)
- `MobileParty.IsCurrentlyAtSea` setter (postfix only to observe; propagates to attached parties and fires
  `OnMobilePartyNavigationStateChanged` MP:517-541; prefer the campaign event `OnMobilePartyNavigationStateChanged`)

`CheckTransitionParallel` and `NavalTransitionCampaignBehavior` need no change for portage in our world (see B.1).

**Risks:**
- AI parties never haul. Their landed fleets stay at the coast, which is fine.
- Partial portage needs a second ship owner.
- Hauled ships at land map events are untouched natively. Decide on loot and burning ourselves.
- `Anchor.IsDisabled` during blockades (MP:3266/3275).
- Storyline code that caches/restores the anchor (`NavalStorylineCampaignBehavior:1556-1651`, `RaftStateCampaignBehavior:152-183`,
  `FerryCampaignBehavior:100/193`) assumes ships are either at the anchor or at sea.

### A.3 Ship properties that could gate portage
`ShipHull` (`CORE/ShipHull.cs`) has these fields:
- `Type` {Light=0, Medium=1, Heavy=2}, `CanNavigateShallowWater`, `BaseSpeed`, `SeaWorthiness`
- crew capacities: `Total/MainDeck/SkeletalCrewCapacity`
- `InventoryCapacity`, `MaxHitPoints`, `Value`, `HasHold`, `IsTradeShip`, `MapVisualScale`
- `ProductionBuildWeight`: a shipyard production weight, not mass

There is **no campaign mass**. The physical mass is `MissionShipObject.Mass` (`mission_ships.xml` `mass=`, kg, `CORE/MissionShipObject.cs:16/169`),
reached via `hull.MissionShipObjectId`. `Ship.ShipWeightFactor` (`Ship.cs:292`) is a mission physics multiplier.
The best gate is **Type==Light && CanNavigateShallowWater**, with haul crew = SkeletalCrewCapacity and a penalty from mass.

All 49 hulls in `NavalDLC/ModuleData/ship_hulls.xml`. Columns: shallow = can_navigate_shallow_water; crew = total/deck/skeletal;
spd = base_speed; seaw = sea_worthiness; inv = inventory_capacity; mass = mission_ships.xml kg. **S** = storyline/quest hull.

| id | type | shallow | crew t/d/s | spd | seaw | inv | hp | value | mass | mission ship |
|---|---|---|---|---|---|---|---|---|---|---|
| northern_trade_ship | light | Y | 18/18/6 | 3.2 | 25 | 8000 | 9000 | 6000 | 40000 | ship_knarr (trade) |
| eastern_trade_ship | light | Y | 16/16/6 | 3.2 | 26 | 7700 | 9600 | 6000 | 40000 | ship_dhow (trade) |
| western_trade_ship | medium | N | 30/20/8 | 3.3 | 32 | 11000 | 16000 | 13000 | 70000 | ship_trade_cog (trade) |
| empire_trade_ship | medium | N | 35/25/10 | 3.3 | 40 | 12000 | 19200 | 16000 | 80000 | ship_corbita (trade) |
| northern_light_ship | light | Y | 32/32/8 | 3.4 | 35 | 1800 | 9000 | 8500 | 18000 | ship_lightlongship |
| battanian_light_ship | light | Y | 36/36/10 | 3.2 | 20 | 2200 | 11200 | 11000 | 24000 | ship_catship |
| western_light_ship | light | Y | 32/32/8 | 3.1 | 22 | 1400 | 10800 | 8000 | 20000 | ship_galley |
| central_light_ship | light | Y | 30/30/8 | 3.1 | 21 | 1400 | 10000 | 7500 | 20000 | ship_meditlight |
| southern_fishing_ship | light | Y | 12/12/6 | 3.2 | 18 | 1000 | 4000 | 5000 | 60000 | ship_fishing_southern |
| fishing_ship | light | Y | 35/35/10 | 3.0 | 40 | 2500 | 4000 | 12000 | 60000 | ship_fishing |
| nord_mediumballista_ship | medium | Y | 52/52/18 | 3.1 | 48 | 3200 | 18000 | 26000 | 40000 | nord_mediumballista_ship |
| northern_medium_ship | medium | Y | 54/54/22 | 3.3 | 43 | 2600 | 14800 | 24000 | 30000 | ship_longship |
| battanian_medium_ship | medium | Y | 50/50/20 | 3.1 | 22 | 2800 | 17200 | 25500 | 60000 | ship_catship_medium |
| western_medium_ship | medium | N | 60/42/18 | 3.3 | 27 | 2800 | 18600 | 25000 | 60000 | ship_cog |
| eastern_medium_ship | medium | N | 60/40/18 | 3.3 | 28 | 2800 | 20000 | 26000 | 60000 | ship_meditmedium |
| empire_medium_ship | medium | N | 60/48/24 | 3.3 | 24 | 2800 | 22000 | 28000 | 50000 | ship_liburna |
| sturgia_heavy_ship | heavy | Y | 96/70/36 | 3.2 | 46 | 3200 | 30000 | 45000 | 60000 | ship_sturgianheavylongship |
| nord_medium_ship | heavy | Y | 106/106/32 | 3.4 | 48 | 3200 | 30000 | 50000 | 36000 | ship_drakkar |
| vlandia_heavy_ship | heavy | N | 108/66/36 | 3.2 | 38 | 4000 | 42000 | 72000 | 180000 | ship_roundship |
| khuzait_heavy_ship | heavy | N | 100/66/32 | 3.2 | 34 | 4000 | 32000 | 62000 | 120000 | ship_xebec |
| eastern_heavy_ship | heavy | N | 94/66/30 | 3.2 | 27 | 4000 | 34000 | 60000 | 130000 | ship_lightdromon |
| aserai_heavy_ship | heavy | N | 112/76/36 | 3.2 | 36 | 4800 | 56000 | 75000 | 200000 | ship_meditheavy |
| empire_heavy_ship | heavy | N | 120/80/44 | 3.2 | 32 | 4800 | 60000 | 80000 | 220000 | ship_dromon |
| S ship_knarr_storyline | light | Y | 15/15/5 | 4.0 | 40 | 3000 | 160000 | 12000 | 30000 | |
| S ship_knarr_storyline_2 | light | Y | 45/45/10 | 4.0 | 40 | 3000 | 160000 | 12000 | (none) | |
| S ship_lightlongship_storyline | light | Y | 40/40/10 | 4.0 | 35 | 900 | 140000 | 19000 | 18000 | |
| S ship_lightlongship_q1 | light | Y | 20/20/8 | 3.0 | 35 | 800 | 110000 | 10000 | 18000 | |
| S ship_meditlight_storyline / _q5 | light | Y | 20/20/8 | 2.7 / 3.0 | 21 / 35 | 600 / 800 | 1500 / 2100 | 12000 / 10000 | 20000 | |
| S naval_storyline_quest_4_boss_light_ship | light | Y | 24/24/8 | 2.7 | 22 | 600 | 18600 | 12000 | 20000 | |
| S ballista_ship_galley_storyline | light | Y | 24/24/8 | 2.7 | 22 | 600 | 10800 | 12000 | 20000 | |
| S ship_birlinn_storyline | light | Y | 24/24/10 | 2.8 | 20 | 600 | 1400 | 16000 | 18000 | |
| S burning_fishing_ship | light | Y | 20/20/10 | 3.0 | 40 | 2500 | 30000 | 12000 | 40000 | |
| S burning_cog_ship | medium | Y | 20/20/8 | 2.9 | 32 | 3600 | 2600 | 18000 | 70000 | |
| S ship_storyline_quest_4_boss_cog_ship | medium | Y | 54/36/18 | 2.9 | 27 | 1600 | 18600 | 25000 | 80000 | |
| S naval_storyline_quest_4_player_medit_ship | medium | Y | 48/32/18 | 2.8 | 28 | 1600 | 20000 | 28000 | 90000 | |
| S western_trade_ship_storyline, ship_trade_cog_q1, _q3 | medium | Y | 30/20/8 | 2.9 | 32 | 3600 | 16000-260000 | 14000-18000 | 70000 | |
| S ship_liburna_storyline / ship_liburna_q2_storyline | medium | Y | 60/40/24, 60/48/24 | 2.9 | 24 | 1200 | 6000 / 320000 | 30000 | 50000 / 60000 | |
| S longship_storyline_q1 | medium | Y | 40/40/22 | 2.9 | 43 | 1100 | 240000 | 24000 | 30000 | |
| S ship_dromon_storyline | heavy | Y | 150/1/1 | 2.8 | 32 | 2200 | 6000 | 80000 | 220000 | |
| S purigs_roundship_storyline / naval_storyline_quest_4_boss_round_ship / crusas_roundship_nested_q5 | heavy | Y | 100/56-66/36 | 2.8 | 38 | 2200 | 5600-42000 | 72000 | 180000 | |
| S ship_lodya_storyline | heavy | Y | 95/70/36 | 2.8 | 46 | 1400 | 4200 | 50000 | 60000 | |
| S ship_meditheavy_storyline | heavy | Y | 112/74/36 | 2.8 | 36 | 2400 | 3100 | 75000 | 230000 | |

All storyline hulls are flagged shallow, including the heavy ones, so a `CanNavigateShallowWater`-only gate would admit them.
Hull `MapVisualScale` ranges 0.05-0.072.

---------------------------------------------------------------------------------------------------
## B. Embark anywhere on water

### B.1 What blocks the player, and the AI path
Each line below **independently** stops a player standing on land from embarking:
1. `MP:3003` `CheckTransitionParallel`: `if (AttachedTo != null || (IsMainParty && !IsCurrentlyAtSea) || ...) return;`. The
   main party on land never enters the automatic transition. (The AI uses the same method with
   `NH.GetEmbarkDisembarkDataForTick` and starts the transition when the coast edge is within this tick's move, MP:3009-3022.)
2. `G/NavalPartyNavigationModel.cs:175`: `CanPlayerNavigateToPosition` returns **false for any naval-valid target** while the
   main party is on land, and line 192 forces `navigationType = Default`. `MapState.ProcessTravel` (BASE `GameState/MapState.cs:120-141`)
   therefore never issues a sea move. A dead-zone click is retargeted to `TransitionStartPosition`, the land side (:129-132).
3. Even if (1) were removed, `CheckTransitionParallel` needs `MoveTargetPoint` beyond the edge (MP:3017,
   `MoveTargetPoint.Distance(cur) > edgeDist`). A land-only path never points there.

`GetEmbarkAndDisembarkDataForPlayer(..., isMoveTargetOnLand)` (NH:82-126) **never reads `isMoveTargetOnLand`**. Both call sites
pass `true` for it.

**Minimal native-style patch (for MapScreen-style travel):**
- (a) Harmony prefix on `NavalPartyNavigationModel.CanPlayerNavigateToPosition`: when the main party is on land, has ships and
  the target is naval-valid, return `navigationType = All` plus the path check from lines 194-208.
- (b) Transpile `MobileParty.CheckTransitionParallel` to drop the `IsMainParty && !IsCurrentlyAtSea` clause, or gate it on
  "has ships". It runs inside the **parallel** party tick, so the patch must be thread-safe and allocation-free.
- (c) Embark time is already right: `GetTransitionTimeForEmbarking` gives 0 if the anchor is within 10 units, `pow(d,.95)/35` h
  (3-48) if the fleet must come around, and 48 h with no anchor. Override it for a "boats at hand" design.

**For our open world (recommended, no Harmony):** we write `MainParty.Position` every frame, the party is not "moving", and
`CheckTransitionParallel` (only reached from `TryToMoveThePartyWithCurrentTickMoveData`, MP:2979-2986) never runs. So:
1. Validate the shore with public API:
   - `var d = NavigationHelper.GetEmbarkDisembarkDataForTick(new CampaignVec2(p, true), dirToWater);`
   - require `d.IsValidTransition && !IsTerrainTypeValidForNavigationType(endType, Default) && IsTerrainTypeValidForNavigationType(endType, Naval)`
     (the same test as MP:3014-3015).
2. Instant: `MainParty.SetSailAtPosition(d.TransitionEndPosition)`. This resets the anchor and attached parties.
   Timed: set `EndPositionForNavigationTransition` and `NavigationTransitionStartTime` through `AccessTools.PropertySetter`
   (both `private set`). The start-time setter computes the duration from the model (MP:572-593).
   - The campaign tick puts a non-moving transitioning party in `_transitioningPartyIndices`
     (`CampaignTickCacheDataStore.cs:241-245`). It then runs `CommonTransitioningPartyTick` -> `FinishNavigationTransitionInternal`
     (:164/175/344), which flips `IsCurrentlyAtSea` and moves the party to the end point.
   - Freeze our per-frame position writes until then.
   - Do **not** call `InitializeNavigationTransitionParallel` by reflection: its `ref gridChange` list feeds the spatial-grid update.

### B.2 Shore suitability: face types only
- An edge is valid if `CalculateTransitionStartAndEndPosition` (NH:128-157) finds:
  - the last point on the current layer's navmesh along the travel direction (`GetLastPointOnNavigationMeshFromPositionToDestination`,
    with the other layer's face groups excluded);
  - ±`GetEmbarkDisembarkThresholdDistance()` (0.5 map units, `G/NavalPartyNavigationModel.cs:21-24`) perpendicular to it;
  - the "start" point valid on the current layer and the "end" point on the opposite layer. If both offsets hit valid faces of
    the current layer, the edge is rejected.
- The layer is `CampaignVec2.IsOnLand` -> `GetNavMeshFaceIndex(..., isRegion1)`. **The region is defined purely by face group:**
  `MapScene.cs:160-161` `SetNavMeshRegionMap(GetRegionMapping(model))`, and `SandBoxHelpers.cs:311-320` marks a type as region 1 iff
  it is valid for `Default`.
- There is **no slope, depth or shore-type notion** anywhere in the campaign code. Beach (20) and Cliff (21) exist in the enum,
  but the War Sails navmesh has **0** faces of either.
  - War Sails navmesh face counts (20,848 faces): Plain 6616, Desert 906, Forest 2908, Steppe 784, Mountain 4794,
    River 973, RuralArea 473, CoastalSea 2112, OpenSea 880, NonNavigableRiver 327, UnderBridge 75. No Lake, Water,
    Snow, Swamp, Dune, Bridge, Fording or Beach.
  - Mountain, RuralArea and NonNavigableRiver are neither land-walkable (`DefaultPartyNavigationModel.cs:19-26`) nor naval
    (`G/NavalPartyNavigationModel.cs:26-49`). A coast whose land side is a Mountain face is never a valid landing, which is an
    implicit "cliff" rule.
- For physical suitability in our 3D world (slope, water depth at the hull's draft), add our own check on the scene
  heightfield and water level. Nothing native exists.

### B.3 Rivers
- **River (11) is naval-valid** (`G/NavalPartyNavigationModel.cs:44`), and so is UnderBridge (25). NonNavigableRiver (22) is
  valid for neither. Land parties treat River as a wall (no Default validity). `DefaultPartySpeedCalculatingModel.cs:288` (Fording
  -30 %) only applies on Water/River/UnderBridge/Bridge/Fording faces.
- **Connectivity** (scratch analysis of `NavalDLC/SceneObj/Main_map/navmesh.bin` via the repo's `tools/navmesh`; edge-shared
  adjacency over naval types):
  - The main naval component has 3718 faces (CoastalSea 2112, OpenSea 880, **River 657**, UnderBridge 69). **657 of 973 river
    faces connect to the sea.** They reach up to ~448 map units inland by path (p50 113, p90 314).
  - One inland river system of **321 faces (River 315, UnderBridge 6)** at map x 825-939, y 141-435 is **not** connected to the
    sea and has no port. There is also 1 stray face at (678,316).
  - **863 river faces border walkable land**, so almost any riverbank is a valid native embark edge.
- **41 of 117 ports are river ports** (nearest naval face is River). Examples: town_EW1, town_EW6, town_ES3, town_A7, town_V3,
  town_N4, castle_N6 (≈407 units up-river), and many villages. All of them are in the sea-connected component.
  AI naval travel to them, `SetPartyAiAction(..., Naval, isTargetingPort)`, therefore paths up rivers natively.
  - Naval raids hit villages with river ports: the raid mission's `TerrainType = 11` is hard-coded (`NAV/NavalDLC.Missions/NavalMissions.cs:252`).
  - River naval battles exist: `sp_battle_scenes.xml` has 11 `terrain="River"` + 5 `UnderBridge` naval scenes
    (`river_bt_{aserai_01,aserai_02,empireEast_01,empirewest_01,vlandia_01,vlandia_02,nord_01,nord_02}_4x4km`, `is_naval="true"`).
  - The atmosphere gets `IsRiverBattle = (terrain == River)` (`DefaultMapWeatherModel.cs:183`).
  - Incidents check `IsOnRiver()` (`NavalIncidentsCampaignBehaviour.cs:3427-3433`).
- **Hull rules on rivers:**
  - River gives a +50 % speed factor at sea (`G/...SpeedCalculationModel.cs:218`).
  - Shallow hulls get +6.6 % each on River/Coastal/UnderBridge and -6.6 % elsewhere (:221-230). Deep-draft hulls are
    **never blocked or slowed** on rivers.
  - The other `CanNavigateShallowWater` uses are naval-raid ship selection (`MenuHelper.cs:414`, `ShipHelper.cs:103`, max 3 by deck crew),
    raid simulation (`RaidEventComponent.cs:241`, `G/NavalDLCCombatSimulationModel.cs:331`) and the UI (`ShipStatsVM.cs:276`).
  - The RiverRaider perk and the Nord culture feat apply on 11/18/25 (:235-241).
- **In our world the rivers are dry** (ROADS_DESIGN.md §2.2: 3 % of River texels are below sea level). Embarking on rivers in 3D
  needs roadmap W0 (carved and watered rivers) first. The campaign side already supports it.
- **Unverified quirk:** for an embark into the land-locked river system, `GetDistance(anchor, end, Naval)` uses
  `GetClosestEntranceToFace` estimates (`G/NavalDLCMapDistanceModel.cs:189-237`), not a real path. So an AI party could
  "embark" there after ≤48 h even though no sea route exists.

### B.4 Horses and troops at sea
- **Nothing is removed on embarking.** Mounts stay in `ItemRoster` and mounted troops keep their horses. Every effect is a model
  term that keys off `IsCurrentlyAtSea`:
  - **Weight at sea:** each mount item weighs 50, pack animals 30, livestock 20 (`G/NavalDLCInventoryCapacityModel.cs:94-125`;
    perks NavalHorde/Optimization). Each **non-hero troop with an equipped horse adds 50** (:62-90). Spare mounts and pack animals
    give **no carry capacity at sea** (`DefaultInventoryCapacityModel.cs:81-90`). Over-capacity feeds "Overburdened" in the naval speed
    model (`G/...SpeedCalculationModel.cs:145-150`).
  - **Wages at sea:** -20 % overall (`G/NavalDLCPartyWageModel.cs:64`), with perk factors scaled by the mounted-troop wage share
    (:56, NavalHorde).
  - **Auto-resolve:** `GetContextModifier` returns 0 for SeaBattle/OpenSeaBattle/RiverBattle (`G/NavalDLCMilitaryPowerModel.cs:159`), so
    the land cavalry bonus is gone at sea. In NavalRaid, mounted ranged defenders get -0.5 (:174).
  - **Missions:** `DefaultNavalMissionAgentSpawnLogic.GetSpawnHorses` always returns false (`NAV/NavalDLC.Missions.MissionLogics/DefaultNavalMissionAgentSpawnLogic.cs:198-201`).
    Naval raids spawn **both** sides without horses (`NavalRaidMissionAgentSpawnLogic.cs:233, 596`).
  - Troops beyond ship capacity are never removed (prior notes: Overmanned speed factor).
- Design hook: a "horses need ship space" rule would be a wrapping `InventoryCapacityModel`/`PartySpeedModel` (AddModel chain).
  Physically leaving horses ashore needs our own roster bookkeeping. Nothing native does it.

---------------------------------------------------------------------------------------------------
## Summary tables

| feature | native systems | patch points (prefer AddModel wrappers) | risks |
|---|---|---|---|
| Portage | `MobileParty.Anchor`/`AnchorPoint`, `FinishNavigationTransitionInternal`, `PartyTransitionModel`, `PartySpeedModel`, `InventoryCapacityModel`, `ChangeShipOwnerAction` | our behaviour + `Anchor.ResetPosition`/`SetSailAtPosition`; wrapped transition model (haul launch time); wrapped speed model ("Hauling" factor) + `UpdateVersionNo()`; optional Harmony: `FinishNavigationTransitionInternal` postfix, `AnchorPoint.CheckPositionsForMapChangeAndUpdateIfNeeded` prefix, `ArrivalTime` setter via AccessTools | one-anchor-per-party (partial portage needs a 2nd owner); storyline/raft/ferry anchor caching; land map events ignore ships; physical walk speed is mission-side |
| Embark anywhere | `NH.GetEmbarkDisembarkDataForTick`, `CheckTransitionParallel` (MP:3001), `NavalPartyNavigationModel.CanPlayerNavigateToPosition` (:153-209), `MapState.ProcessTravel`, `GetTransitionTimeForEmbarking`, region map | open world: our shore check + `SetSailAtPosition` or a reflected `NavigationTransitionStartTime`/`EndPositionForNavigationTransition` (campaign tick finishes it); MapScreen-style: Harmony prefix on `CanPlayerNavigateToPosition` + transpile MP:3003 | parallel-tick patch safety; per-frame position writes during transition; shores are face-type only (add slope/depth checks); rivers are dry in our world until W0 |
