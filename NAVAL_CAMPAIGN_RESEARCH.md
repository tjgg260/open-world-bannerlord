# War Sails (NavalDLC) campaign-side naval research (static decompile, BL 1.5.5)

Path aliases used below (decompile with `~/.dotnet/tools/ilspycmd -p -o <dir> <dll>`):
- `BASE` = TaleWorlds.CampaignSystem.dll (base game 1.5.5, which holds most of the naval *campaign* core)
- `NAV` = Modules/NavalDLC/bin/Win64_Shipping_Client/NavalDLC.dll; `NVIEW` = NavalDLC.View.dll; `NGUI` = NavalDLC.GauntletUI.dll;
  `NVM` = NavalDLC.ViewModelCollection.dll; `CORE` = TaleWorlds.Core.dll
- Line numbers are in ILSpy's output for those DLLs (v1.5.5, War Sails as installed 2026-10-13).

Main finding: most of the naval *campaign* model (Ship, AnchorPoint, PortState, NavigationHelper, embark/disembark transitions, MapEvent naval checks, MenuHelper naval dispatch) is in the **base game** (TaleWorlds.CampaignSystem 1.5.x). NavalDLC.dll adds models, behaviours, menus, the missions and the screens.

---------------------------------------------------------------------------------------------------
## 1. Ship data

### Types
| Type | Assembly / file | Notes |
|---|---|---|
| `IShipOrigin` | TaleWorlds.Core `CORE/TaleWorlds.Core/IShipOrigin.cs` | What missions consume: Hull, Name, OriginShipId, IsPlayerShip, HP/MaxHP/MaxFireHP, Sail HP, Total/MainDeck/SkeletalCrewCapacity, DefaultFormationGroupIndex, many physics factors (ForwardDrag, ShipWeight, Rudder, OarForce, SailForce...), RandomValue, CustomSailPatternId; `OnShipDamaged(raw, rammingShip, out modified)`, `OnSailDamaged`, `GetShipVisualSlotInfos()`, `GetShipSlotAndPieceNames()` |
| `ShipHull : MBObjectBase` | `CORE/TaleWorlds.Core/ShipHull.cs` | XML template: `AvailableSlots (Dictionary<string,ShipSlot>)`, BaseSpeed, Value, HasHold, **CanNavigateShallowWater**, CanEquipFigurehead, SeaWorthiness, `ShipType Type`, IsTradeShip, **MissionShipObjectId** (-> `MissionShipObject.Prefab`), DefaultFormationGroup, InventoryCapacity, MaxHitPoints, MaxFireHitPoints, MaxSailHitPoints, TotalCrewCapacity, MainDeckCrewCapacity, SkeletalCrewCapacity, **MapVisualScale**, FloatingForceMultiplier |
| `ShipUpgradePiece`, `ShipSlot`, `ShipVisualSlotInfo`, `MissionShipObject` | `CORE/TaleWorlds.Core/*.cs` | pieces give multipliers (MaxHitPointsBonusMultiplier, CrewCapacityBonusMultiplier, SeaWorthinessBonus, SiegeEngine...) |
| `Ship : IShipOrigin, IRandomOwner` (sealed) | **base** `BASE/TaleWorlds.CampaignSystem.Naval/Ship.cs` | the campaign ship |
| `Figurehead`, `DefaultFigureheads`, `AnchorPoint` | `BASE/TaleWorlds.CampaignSystem.Naval/` | |
| `CustomBattleShip : IShipOrigin` | NavalDLC.CustomBattle.dll | the only other implementation (custom battle) |

`Ship` saveable state: `_shipPieces (slotTag -> ShipUpgradePiece)`, `readonly ShipHull ShipHull`, `_hitPoints`, `_sailHitPoints`, `_owner (PartyBase)`, `_name`, `_unlockedUpgradePieces`, `Figurehead`, IsInvulnerable, IsTradeable, IsUsedByQuest, RandomValue (visual seed), CustomSailPatternId (not saved).
- Derived: `MaxHitPoints = hull.MaxHitPoints * (1 + sum piece bonus)`, `TotalCrewCapacity`, `MainDeckCrewCapacity`, `SkeletalCrewCapacity` (= hull), `SeaWorthiness`, `InventoryCapacity`, `GetCampaignSpeed() = hull.BaseSpeed*(1+CampaignSpeedBonusFactor)`, `GetCombatFactor()`, `GetSiegeEngines()`.
- `Owner` setter moves the ship between `PartyBase._ships` (`owner?.RemoveShipInternal / AddShipInternal`). Use `ChangeShipOwnerAction.ApplyBy*` (Transferring/Trade/Looting/Production/MobilePartyCreation/StashingShipIntoSettlement/UnstashingShipFromSettlement/TemporarilyRemoving.../GivingBack...) rather than the setter.
- `OnShipDamaged` -> `CampaignShipDamageModel.GetShipDamage`, and `HitPoints<=0` -> `DestroyShipAction.Apply(this)`. So **mission damage writes straight back into the campaign Ship** (MissionShip calls it through IShipOrigin).
- `IShipOrigin.IsPlayerShip => _owner == PartyBase.MainParty`; `OriginShipId => ShipHull.MissionShipObjectId`.
- Equip: `EquipUpgradePiece(slotTag, piece)`, `ChangeFigurehead(f)`, `GetShipVisualSlotInfos()` (slot tag -> piece prefab child tag, plus `"figurehead"`).

### Party side
- `PartyBase.Ships` (`MBReadOnlyList<Ship>`, BASE/.../Party/PartyBase.cs:448), `PartyBase.FlagShip => Ships.MaxBy(FlagshipScore)` (:450), `GetShipsVersion()`.
- `MobileParty.Ships => Party.Ships` (MobileParty.cs:310). Settlement ships (shipyard stock + player stash) are `Settlement.Party.Ships`, exposed as `Town.AvailableShips` (Town.cs:277).
- `MapEventParty.Ships` is used by mission setup (a snapshot per map event party).

### How missions get IShipOrigin lists
`NavalMissions.OpenNavalBattleMission(rec)` (`NAV/NavalDLC.Missions/NavalMissions.cs:116`) does everything through `NavalDLCManager.Instance.GameModels.ShipDeploymentModel` (implemented by `NAV/NavalDLC.GameComponents/NavalDLCShipDeploymentModel.cs`):
```
GetMapEventPartiesOfPlayerTeams(playerSideParties, isPlayerSergeant, out playerMEP, out playerTeamMEPs, out allyTeamMEPs);
GetShipDeploymentLimitsOfPlayerTeams(playerTeamMEPs, allyTeamMEPs, out playerLimit, out allyLimit);
val.Add(GetSuitablePlayerShip(playerMEP, playerTeamMEPs));      // flagship pick: lowest skeletal crew that the troops can man
FillShipsOfTeamParties(playerTeamMEPs, playerLimit, val);        // candidate ships ordered, >=65% crew fill, skeletal-crew swaps
GetOrderedCaptainsForPlayerTeamShips(...); GetTeamShipDeploymentLimit(enemyMEPs); FillShipsOfTeamParties(enemyMEPs, ..., val3);
new DefaultNavalMissionLogic(val, val2, val3, limits...)          // MBList<IShipOrigin> per team (player / ally / enemy)
```
- Limits: `GetShipDeploymentLimit(party)` = 3 (8 if `IgnoreDeploymentLimits`) + perks; `GetMaximumDeployableTroopCountForTeam` = sum of `TotalCrewCapacity` of up to **8** ships.
- Inside the mission: `DefaultNavalMissionLogic.InitializeShipAssignments()` -> `NavalShipsLogic.SetShipAssignment(TeamSideEnum, FormationClass, IShipOrigin)` (one ship per formation, so at most 8 per team side); `DeployBattleSide` -> `NavalShipsLogic.SpawnShip(formation, frame, spawnAnchored:true)` -> `MissionShipFactory.CreateMissionShip(index, ShipAssignment, shipsLogic, frame)` (`NAV/NavalDLC/MissionShipFactory.cs:18`): `Mission.CreateMissionObjectFromPrefab(MissionShipObject.Prefab)`, adds `ShipVisual`, `MissionShip.InitForMission`. A public overload `SpawnShip(IShipOrigin, frame, Team, formation=null, spawnAnchored, ...)` (NavalShipsLogic.cs:908) is what you would use to spawn arbitrary ships.
- `OpenNavalRaidMission(TroopRoster, BattleSideEnum navalSide, List<Ship> allShips)` simply casts each `Ship` to IShipOrigin (NavalMissions.cs:263-266).
- Story missions use `MobileParty.MainParty.Ships` / `item.Party.Ships` directly (NavalMissions.cs:611-621).
- No separate "ShipHelper for origins". `Helpers.ShipHelper` (`BASE/Helpers/ShipHelper.cs`) gives `TryGetShipBanner`, `TryGetSailColors(IShipOrigin, out colors)`, `GetSailColorsForParty`, `GetOrderedNavalRaidShipsOfPlayerParty`, `GetClanPartyToGetAvailableShip`. `NavalDLCHelpers` (NAV/NavalDLC/NavalDLCHelpers.cs) has `GetSetPieceBattleShips`, `IsNavalRaidMissionOpen`, `IsShipOrdersAvailable`, `AddUpgradePiecesToPartyShips`, `SetCustomSailPatternOfPartyShips`.

### Visual-only ships (for moored ships and mirrored sea parties in our scene)
- `NavalDLCViewHelpers.ShipVisualHelper.GetShipEntity(Ship, Scene, slots, createPhysics=false)` (NVIEW/NavalDLC.View/NavalDLCViewHelpers.cs:53) -> `VisualShipFactory.CreateVisualShip(prefab, scene, slots, seed, hpRatio, sail1, sail2, createPhysics, floatingForceMult)` (base TaleWorlds.MountAndBlade/VisualShipFactory.cs:35). With `createPhysics:true` the prefab keeps its `NavalPhysics` script (GauntletPortScreen floats ships this way: `z = scene.GetWaterLevelAtPosition(..) - NavalPhysics.StabilitySubmergedHeightOfShip`).
- `GetShipEntityForCampaign` -> `VisualShipFactory.CreateVisualShipForCampaign` copies from `_shipEntityCache`. That cache is built for the **map scene** in `NavalDLCViewSubModule.OnAfterGameInitializationFinished` (`VisualShipFactory.InitializeShipEntityCache(MapScene.Scene)`), so for our scene use `CreateVisualShip` (or call InitializeShipEntityCache on our scene, but that clears the map's cache).
- The campaign map draws **one ship per party, its FlagShip** (`NavalMobilePartyVisual.AddShipVisual(Ship flagship)` :979), plus the player's anchored fleet (`AnchorVisual`, which also uses `PartyBase.MainParty.FlagShip`).

---------------------------------------------------------------------------------------------------
## 2. Embark / disembark

### State on MobileParty (`BASE/TaleWorlds.CampaignSystem.Party/MobileParty.cs`)
- `enum NavigationType { None=0, Default=1 (land), Naval=2, All=3 }` (:37). `NavigationCapability` (:498) = Default if `HasLandNavigationCapability` (saveable, `SetLandNavigationAccess`) | Naval if `HasNavalNavigationCapability` (=> `PartyNavigationModel.HasNavalNavigationCapability`: NavalPartyNavigationModel returns true if the party owns ships, or it is attached to / has attached parties with ships; **the main party only if it owns ships**).
- `IsCurrentlyAtSea` (:515) backed by `_isCurrentlyAtSea`. The setter propagates to attached parties, fires `CampaignEventDispatcher.OnMobilePartyNavigationStateChanged`, and dirties visuals. Writers:
  - `SetSailAtPosition(pos)` (:1708): `IsCurrentlyAtSea=true; Position=TargetPosition=pos; Anchor.ResetPosition()` (attached parties too).
  - `DisembarkToPosition(pos)` (:1721): `IsCurrentlyAtSea=false; Position=TargetPosition=pos`.
  - `FinishNavigationTransitionInternal()` (:1748): flips `_isCurrentlyAtSea` after a timed transition. Position becomes `EndPositionForNavigationTransition` (or the settlement Port/Gate). On landing with ships it sets `Anchor.Position = Position` (the fleet stays where you landed), then `Anchor.SetLastUsedDisembarkPosition(...)`, re-paths, and fires the event.
  - `InitializeMobilePartyAtPosition(pos)` (:2672) sets `IsCurrentlyAtSea = !pos.IsOnLand`. `ChangeIsCurrentlyAtSeaCheat()`. Attach-to-army sync (:1837).
- `CurrentSettlement` setter (:620) puts the party at `IsCurrentlyAtSea ? PortPosition : GatePosition`.
- Transition fields: `NavigationTransitionStartTime`, `NavigationTransitionDuration` (from `PartyTransitionModel`), `EndPositionForNavigationTransition`, `IsTransitionInProgress`, `CancelNavigationTransition()`, `StartTransitionNextFrameToExitFromPort` (AI leaving port by sea, set by SetPartyAiAction).
- `CampaignVec2.IsOnLand` picks the **navmesh layer**. `MapScene.GetFaceIndex` -> `_scene.GetNavMeshFaceIndex(ref rec, pos, vec2.IsOnLand, ...)` (SandBox/MapScene.cs:251). Land and sea faces overlap in a coastal band, which the code calls the "dead zone". `MobileParty.CheckPositionsForMapChangeAndUpdateIfNeeded()` (:2131) **snaps** a party whose `Position.IsOnLand` disagrees with `IsCurrentlyAtSea` to the nearest valid face. Our per-frame `MainParty.Position` writes must therefore build `new CampaignVec2(v, isOnLand: !IsCurrentlyAtSea)`.

### Automatic coast transitions: parties can land anywhere on a coast, with no special landing points
`MobileParty.TryToMoveThePartyWithCurrentTickMoveData` -> `CheckTransitionParallel` (:3001):
```
if (AttachedTo != null || (IsMainParty && !IsCurrentlyAtSea) || IsTransitionInProgress || !CurrentNavigationFace.IsValid()
    || !(IsCurrentlyAtSea ? HasLandNavigationCapability : HasNavalNavigationCapability)) return;
data = IsMainParty ? NavigationHelper.GetEmbarkAndDisembarkDataForPlayer(Position, dir, MoveTargetPoint, true)
                   : NavigationHelper.GetEmbarkDisembarkDataForTick(Position, dir);
... if end face is invalid for current nav type but valid for All, and edge is within reach this tick:
    InitializeNavigationTransitionParallel(data.TransitionStartPosition, data.TransitionEndPosition, ...)
```
- **The player can disembark on any coast face** while sailing; the timed transition lasts `NavalDLCPartyTransitionModel.GetTransitionTimeDisembarking` = 2 h (perk Unflinching), 0 during ferry/raft auto travel.
- **The player can never embark by walking into the sea** (`IsMainParty && !IsCurrentlyAtSea` returns early, and `NavalPartyNavigationModel.CanPlayerNavigateToPosition` refuses sea targets when on land). The player embarks only by:
  1. Port menu "Set sail" -> `NavalTransitionCampaignBehavior.SetSail()` = `MainParty.SetSailAtPosition(Settlement.CurrentSettlement.PortPosition); PlayerEncounter.Finish(true)`. Also "Leave" (`leave_at_sea`) from castle/village menus when already at sea.
  2. Walking to the anchored fleet: `AnchorPoint` is an `IInteractablePoint`; `MobileParty.SetMoveGoToInteractablePoint(anchor, ...)`, `EncounterManager` (:38-52) calls `CanPartyInteract` (main party only, within NeededMaximumLandDistanceForEncounteringMobileParty of `_lastUsedDisembarkPosition`), then `AnchorPoint.OnPartyInteraction` -> `mobileParty.SetSailAtPosition(anchor.Position)`.
- AI parties embark and disembark at any coast through the same check. Embark duration `GetTransitionTimeForEmbarking`: 0 if the anchor is within 10 units, else proportional to the naval distance from Anchor to the transition point (the fleet sails to them), 48 h if there is no anchor.
- Player dead-zone click handling lives only in `MapState.ProcessTravel(moveTargetPoint)` (BASE/.../GameState/MapState.cs:121-143). It retargets to `TransitionStart/EndPosition` and cancels a transition when the player clicks back out to sea.

### NavigationHelper (`BASE/Helpers/NavigationHelper.cs`), all public members
`class EmbarkDisembarkData {IsValidTransition, NavMeshEdgePosition, TransitionStartPosition, TransitionEndPosition, IsTargetingTheDeadZone, IsTargetingOwnSideOfTheDeadZone; static Invalid}`;
`IsPositionValidForNavigationType(CampaignVec2|PathFaceRecord, NavigationType)`, `CanPlayerNavigateToPosition(vec2, out navType)`, `GetClosestNavMeshFaceCenterPositionForPosition(vec2, int[] excludedFaceIds)`, `GetEmbarkDisembarkDataForTick(pos, dir)`, `GetEmbarkAndDisembarkDataForPlayer(pos, dir, moveTarget, isMoveTargetOnLand)`, `FindPointAroundPosition(center, navCap, maxDist, minDist=0, requirePath=true, uniform=false)`, `FindReachablePointAroundPosition(center, int[] excluded | navCap, maxDist, minDist, uniform)`, `FindPointInsideArea(min,max,navCap)` / `(min,max,center,navCap,maxDist,minDist,requirePathFromCenter)`, `IsPointInsideBorders`, `GetInteractionDataForMainParty(settlement, out canNavigate, out bestNavType, out isTargetingPort)` (port when at sea and `HasPort`).
Edge search is `MapSceneWrapper.GetLastPointOnNavigationMeshFromPositionToDestination(face, from, to, invalidTerrainTypes)` with an offset of ±`GetEmbarkDisembarkThresholdDistance()` (=0.5 map units in NavalPartyNavigationModel) across the edge.

### NavalTransitionCampaignBehavior (`NAV/NavalDLC.CampaignBehaviors/NavalTransitionCampaignBehavior.cs`)
- `town` option `port` "Go to the port" (cond `visit_port_condition`: CurrentSettlement.HasPort && IsTown && `SettlementAccessModel.CanMainHeroAccessLocation(...,"port")`) -> `GameMenu.ActivateGameMenu("port_menu")`.
- Menu `port_menu` (init: `MenuLocations = [LocationComplex "port"]`, background `<culture>_port`), with options:
  - `leave_option` / `leave_option_isleave` "Go to the town center", depending on `GetIsSetSailEnabled()`.
  - `call_fleet`: `MainParty.Anchor.CallFleet(settlement)` (fleet travels, `ArrivalTime`; ETA from `PartyTransitionModel.GetFleetTravelTimeToSettlement`, capped at 48 h). Shown when the party has ships and the anchor is not at this settlement.
  - `inspect_fleet` "Browse shipyard" (only while your fleet is away): `PortStateHelper.OpenAsRestricted(town, reason)`.
  - `manage_fleet`: `PortStateHelper.OpenAsTrade(town)`. Needs the anchor at this settlement, or the party has no ships.
  - `repair_ships`: `RepairShipAction.Apply(ship, settlement)` for each damaged ship (gold from `ShipCostModel.GetShipRepairCost`).
  - `trade`: `InventoryScreenHelper.OpenScreenAsTrade`.
  - `enter_port` "Take a walk around the port": `PlayerEncounter.LocationEncounter.CreateAndOpenMissionController(LocationComplex.Current.GetLocationWithId("port"))`. **The port is its own Location scene.**
  - `port_wait` -> `port_wait_menu` (wait menu that auto-returns when the fleet arrives).
  - `sail_option` "Set sail" (leave-type): requires army leader or no army, `HasNavalNavigationCapability`, and `Anchor.IsAtSettlement(current)`. Runs `SetSail()`.
- `castle` and `village` options `leave_at_sea` (when `MainParty.IsCurrentlyAtSea`) run the same `set_sail_consequence`.

### AnchorPoint (`BASE/TaleWorlds.CampaignSystem.Naval/AnchorPoint.cs`)
`MobileParty.Anchor` (saveable) is the parked fleet. Members: `Position` (invalid while moving), `Settlement` (setting it puts Position at PortPosition and lastDisembark at GatePosition), `IsMovingToPoint`, `ArrivalTime`, `CallFleet(settlement)`, `IsAtSettlement`, `IsTargetingSettlement`, `ResetPosition()` (called on embark), `SetLastUsedDisembarkPosition`, `GetInteractionPosition` (= last disembark position), `OnPartyInteraction`, `CheckPositionsForMapChangeAndUpdateIfNeeded`. `Campaign.cs:856` ticks `Anchor.TryUpdatePlayerAnchorInfo()` (prints the "fleet arrived" message).

### Troops beyond ship capacity
No troops are removed. `NavalDLCPartySpeedCalculationModel.CalculateNavalBaseSpeed` applies "Undermanned (have/skeletal)" when men < sum SkeletalCrewCapacity, "Overmanned" with factor `1/(men/maxCrew) - 1` when men > sum TotalCrewCapacity, plus overburdened/over-fleet-size penalties. In battle only the crew of up to 8 deployed ships spawns (`GetMaximumDeployableTroopCountForTeam`).
Losing every ship at sea gives raft state: `RaftStateCampaignBehavior` (OnShipDestroyed/MapEventEnded) -> `RaftStateChangeAction.ActivateRaftStateForParty`, and the party drifts ashore (`IsInNavalAutoTravel`). Ferries (`FerryCampaignBehavior`, `Campaign.PlayerDataForNavalAutoTravel`) are the other auto-travel.

---------------------------------------------------------------------------------------------------
## 3. At-sea movement and AI

- **One campaign navmesh**, with land and sea faces told apart by face group = `TerrainType`. Naval-valid types (`NavalPartyNavigationModel.IsTerrainTypeValidForNaval`): Lake 8, Water 10, River 11, CoastalSea 18, OpenSea 19, LandRestriction 23, SeaRestriction 24, UnderBridge 25. `All` = naval ∪ base land types. `GetInvalidTerrainTypesForNavigationType(navType)` gives cached `int[]` excluded face groups.
- Pathing: `MobileParty.ComputePath(target, navType, ...)` -> `MapSceneWrapper.GetPathBetweenAIFaces(fromFace, toFace, from, to, r, Path, invalidTerrainTypes, 2f, RegionSwitchCostFromSeaToLand, RegionSwitchCostFromLandToSea)` (MobileParty.cs:3842). Costs are 50/50 in `NavalDLCMapDistanceModel`, so mixed land and sea paths are one search with a region-switch penalty, and the transition happens where the path crosses the coast. `DesiredAiNavigationType` chooses the mode. `SetPartyAiAction.*(..., navigationType, isFromPort, isTargetingPort)` sets `IsTargetingPort` (move target = `PortPosition`).
- Distances: `NavalDLCMapDistanceModel` keeps separate settlement distance caches per NavigationType (`RegisterDistanceCache`), `GetDistance(..., isFromPort, isTargetingPort, navCap, out landRatio)`, and `GetTransitionCostAdjustment`.
- Speed: `NavalDLCPartySpeedCalculationModel` (NAV/.../NavalDLCPartySpeedCalculationModel.cs). At sea: `(avg ship campaign speed + min ship speed)/2`, crew factors, a shallow-draft penalty for hulls without `CanNavigateShallowWater` on river/coastal faces, Open Sea/River terrain effects, wind boost from `MapWeatherModel.GetWindForPosition` (60° dead zone), culture feat, skills and perks. The speed cache is invalidated on face, wind or night changes (MobileParty.cs:3105).
- Encounter radius at sea is 1.5 (2.5 in army) (`NavalDLCEncounterModel`). Many AI checks require `IsCurrentlyAtSea` to match between parties (DefaultMobilePartyAIModel:42/135/209/245, AiEngagePartyBehavior:76, FieldBattleEventComponent:317), so land and sea parties normally do not fight each other.
- Hazards: `SeaDamageCampaignBehavior.HourlyTickParty` (hull wear by SeaWorthiness), `StormCampaignBehavior` / `NAV/NavalDLC.Map/StormManager`, and `PiratesCampaignBehavior` plus `NavalPatrolPartiesCampaignBehavior` (sea-only parties).

---------------------------------------------------------------------------------------------------
## 4. Ports, shipyard, GameStates

- Settlement: `Settlement.PortPosition` (CampaignVec2, `isOnLand:false`, from XML `port_posX/port_posY`), `HasPort` (set by `SetPortPosition`, = pos != 0) (BASE/.../Settlements/Settlement.cs:275/292/696/969). The shipyard stock is `Town.AvailableShips` (= `Settlement.Party.Ships`), filled by `ShipProductionCampaignBehavior` and `NavalShipDistributionCampaignBehavior`. The "port" `Location` in `LocationComplex` is walkable (port scene).
- **GameState `PortState`** (base, `BASE/TaleWorlds.CampaignSystem.GameState/PortState.cs`), `IsMenuState => true`, fields `PortScreenMode`, `LeftOwner/RightOwner`, `LeftShips/RightShips`, `OnEndAction` (invoked in `OnFinalize`). `enum PortScreenModes { Story, Restricted, TradeMode, LootMode, Manage, ManageOther }`.
- Opened only via `Helpers.PortStateHelper` (BASE/Helpers/PortStateHelper.cs), which does `GameStateManager.Current.PushState(CreateState<PortState>(args))`: `OpenAsTrade(town)`, `OpenAsLoot(lootShips, onEnd)` (from `PlayerEncounter.DoLootShips` :1500 after a won naval battle), `OpenAsRestricted(town, reason)`, `OpenAsStoryMode(settlement)`, `OpenAsManageFleet(leftShips)` (from the map nav-bar element `ManageFleetNavigationElement` at sea), `OpenAsManageOtherFleet(party, onEnd)` (ClanFleetManagementCampaignBehavior).
- Screen `GauntletPortScreen` `[GameStateScreen(typeof(PortState))]` (NGUI/NavalDLC.GauntletUI.Screens/GauntletPortScreen.cs:34) creates **its own scene** (`Scene.CreateNewScene`, reads `"prototype_port_scene_wide"` in a settlement or `"scn_port"` otherwise, atmosphere from `MapWeatherModel` at PortPosition or MainParty.Position) and floats ships with `ShipVisualHelper.GetShipEntity(..., createPhysics:true)`.
- Transactions are committed on Confirm by the `PortScreen*ModeHandler`s (NVM/NavalDLC.ViewModelCollection.Port.PortScreenHandlers). For example `PortScreenTradeModeHandler.OnConfirmChanges`: `ChangeShipOwnerAction.ApplyByTrade`, `ApplyByUnstashingShipFromSettlement`, repairs (`RepairShipAction`), upgrades/figureheads (`Ship.EquipUpgradePiece`, `ChangeFigurehead`), gold. Prices come from `ShipCostModel`. AI equivalents: `ShipTradeCampaignBehavior`, `ShipRepairCampaignBehavior`, `ShipUpgradeCampaignBehavior`.
- GameStates the DLC adds or uses:
  - `NavalMissionState : MissionState` (NAV/NavalDLC/NavalMissionState.cs). `OpenNew(name, rec, handler)` = `CreateState<NavalMissionState>()`, `HandleOpenNew`, `SetCloseProximityWaveSoundsEnabled(true)`, `ForceDisableOcclusion(true)`, `PushState`. Screen: `NavalMissionScreen` `[GameStateScreen(typeof(NavalMissionState))]`.
  - `PortState` (base type, DLC screen).
  - `NavalMapScreen : MapScreen` `[GameStateScreen(typeof(MapState))]`, the DLC's replacement map screen (adds the manage-fleet hotkey and NavalMapNavigationHandler).
  - DLC Gauntlet overrides for existing states: CharacterDeveloperState, ClanState, KingdomState, QuestsState. `VideoPlaybackState` is used for storyline video.

---------------------------------------------------------------------------------------------------
## 5. Naval encounters, battles, raids

- `MapEvent.IsNavalMapEvent => !Position.IsOnLand` (BASE/.../MapEvents/MapEvent.cs:239). Position comes from `Component.GetMapEventPosition()`: FieldBattle = settlement position or **attacker leader position** (FieldBattleEventComponent.cs:410); `BlockadeBattleEventComponent` = besieged settlement **PortPosition** (:240). `PlayerEncounter.IsNavalEncounter()` (:801) = `_mapEvent?.IsNavalMapEvent`.
- Dispatch (base): `MenuHelper.EncounterAttackConsequence` (BASE/Helpers/MenuHelper.cs:265):
  - Non-settlement / blockade / sally-out branch (:372-397): `flag = PlayerEncounter.IsNavalEncounter()`; scene = `SceneModel.GetBattleSceneForMapPatch(mapPatchAtMainPartyPos, flag)` (separate `IsNaval` battle scenes in `SingleplayerBattleScenes`); `rec.TerrainType = GetFaceTerrainType(MainParty.CurrentNavigationFace)`; then `CampaignMission.OpenNavalBattleMission(rec2)` if naval. Then `PlayerEncounter.StartAttackMission(); MapEvent.PlayerMapEvent.BeginWait();`.
  - Village raid branch (:321-357), using `MapEventHelper.GetRaidContext(battle, out raiderSide, out raiderHasSea, out raiderHasLand, out villageSideHasSea, out villageSideHasLand, out wasEverInLooting)` (sea presence means a party with `IsCurrentlyAtSea`). Not yet looting with sea raiders: `StartSeaRaidMission(battle, raiderSide)`. Looting with sea defenders only: open-water `OpenNavalBattleMission`. Mixed: `StartSeaRaidMission(battle, otherSide)`.
  - `CampaignMission.OpenNavalBattleMission/OpenNavalRaidMission` -> `Campaign.Current.CampaignMissionManager` (ICampaignMissionManager). NavalDLC wraps it with `NavalMissionManager(baseManager)` in `NavalDLCSubModule.OnAfterGameInitializationFinished` (:93), which forwards to `NavalMissions.*`. The only other caller is the dev cheat `NavalForceStartNavalMissionCampaignBehavior:279`.
- `NavalMissions.OpenNavalBattleMission` reads `MobileParty.MainParty.MapEvent` and `MapEvent.PlayerMapEvent` and sets `rec.AtmosphereOnCampaign.NauticalInfo.UsesNavalSimulatedWater = 1`. Behaviours: NavalShipsLogic, NavalFloatsamLogic, NavalAgentsLogic, DefaultNavalMissionLogic, NavalTrajectoryPlanningLogic, DefaultNavalMissionAgentSpawnLogic(PartyGroupTroopSupplier x2), NavalMissionDeploymentPlanningLogic, NavalBattleAgentLogic, WaveParametersComputerLogic, CampaignMissionComponent, NavalAgentMoraleInteractionLogic, NavalBattleEndLogic, NavalMissionCombatantsLogic(... `MissionTeamAITypeEnum 4` = NavalBattle), ShipCollisionOutcomeLogic, ShipRetreatLogic, NavalBoundaryForceFieldLogic, NavalAssignPlayerRoleInTeamMissionController, NavalDeploymentMissionController/Handler, plus the standard battle logics. `Mission.IsNavalBattle => MissionTeamAIType == NavalBattle` (Mission.cs:1381) gates many DLC models.
- **Naval raid** `OpenNavalRaidMission(navalRaidTroops, navalSide, allShips)` (NavalMissions.cs:236): used only for **coastal village raids** where one side came by sea.
  - Scene is the village's **`village_center` scene with `SceneLevels = "naval_raid"`**, `TerrainType = 11`.
  - Ships are the naval side's shallow-draft hulls (`CanNavigateShallowWater`), ordered by MainDeckCrewCapacity, max 3 (`MenuHelper.StartSeaRaidMission` :400). The player picks troops and ships via `MenuContext.OpenNavalTroopSelection` (handled by `GauntletNavalMenuTroopSelectionView`), and troops are capped at the summed MainDeckCrewCapacity.
  - The naval side spawns aboard. `NavalRaidMissionController` sails the ships along scene-authored `landing_00N[_k]` path entities (max 4 ships, 8 nodes), and crews jump ashore at `jumping_N` frames. The land side spawns normally (`player_spawn_frame` for a defending player). `MissionTeamAITypeEnum 5` = NavalRaid. This is the only native "ships + land" mix, and it depends on hand-placed scene markup.
- After a battle, captured ships (`PlayerEncounter.CapturedShipsInEncounter` / `ReceivedLootShips`) are offered via `PortStateHelper.OpenAsLoot`, and unclaimed loot ships are destroyed. Sunk ships were already destroyed by `Ship.OnShipDamaged`.

---------------------------------------------------------------------------------------------------
## 6. Code that assumes MapState / no mission (breaks or no-ops with our MissionState on top)

Hard blockers:
- `NVIEW/NavalDLC.View.Map.Navigation/ManageFleetNavigationElement.cs:110`: `if (Mission.Current != null) return NavigationPermissionItem(false, "str_cannot_open_fleet")`. **The at-sea "Fleet" nav-bar button is always disabled while our world mission exists.** Call `PortStateHelper.OpenAsManageFleet(...)` ourselves. Lines :24/:32 test `ActiveState is PortState` (fine).
- Nested missions: `NavalMissionState.OpenNew` (NAV/NavalDLC/NavalMissionState.cs) **pushes a second MissionState**. Mission.Current is replaced while it runs, and every `NavalMissions.Open*` goes this way. Running naval battles "in place" therefore means adding the naval behaviours (NavalShipsLogic, NavalAgentsLogic, DefaultNavalMissionLogic, etc.) to our own mission, not calling OpenNavalBattleMission. The DLC models key off `Mission.IsNavalBattle` (`MissionTeamAIType`).
- `BASE/.../GameState/MapState.cs:121-143` `MapState.ProcessTravel`: the only place that handles player dead-zone retargeting and cancels a disembark when the player clicks back to sea. It runs only on MapScreen clicks, and our direct Position writes bypass it. Also `CheckTransitionParallel` (MobileParty.cs:2986/3001) runs only for parties that are moving (`NextMoveDistance>0 && IsMoving`), so **teleporting MainParty.Position never triggers a disembark**. Call `DisembarkToPosition` / `SetSailAtPosition` explicitly.

Soft (silently skipped when ActiveState is not MapState):
- `NAV/NavalDLC.CampaignBehaviors/NavalForceStartNavalMissionCampaignBehavior.cs:126` (`ActiveState is MapState`, dev cheat only).
- `NAV/NavalDLC.Storyline/NavalStorylineData.cs:442-446` (`TeleportCameraToMainParty` after a storyline teleport) and `:460` (`FadeToBlack` only on MapState).
- `NAV/NavalDLC.Storyline.CampaignBehaviors/NavalStorylineThirdActFifthQuestBehaviour.cs:413-418` (camera teleport).
- `NAV/NavalDLC.Storyline.Quests/SaveTheCrewmenQuest.cs:115-120` (camera teleport).
- `NAV/NavalDLC.Storyline.Quests/InquireAtOstican.cs:226` (intro video only plays if ActiveState is MapState, otherwise it stays pending).
- `NAV/NavalDLC.Storyline.CampaignBehaviors/NavalStorylineCampaignBehavior.cs:1166` builds `new MenuCallbackArgs(args.MapState, ...)`.

MapScreen / top-screen assumptions:
- `NGUI/NavalDLC.GauntletUI.Menu/GauntletNavalMenuTroopSelectionView.cs:87` (`ScreenManager.TopScreen is MapScreen` -> `SetIsInHideoutTroopManage(true)`), and `:95` / `:115` call `MapScreen.Instance.SetIsInHideoutTroopManage(false)` unconditionally. This is the naval-raid troop picker; it needs MapScreen.Instance non-null.
- `NVIEW/NavalDLC.View.Map.Managers/AnchorVisualManager.cs:81` (`MapScreen.Instance.CurrentVisualOfTooltip`).
- `NVIEW/NavalDLC.View/NavalDLCViewSubModule.cs:136` (adds `NavalMapAnchorTrackerView` only when a MapScreen is pushed).
- `NVIEW/NavalDLC.View/NavalDLCViewCheats.cs:34,70` (MapScreen.Instance camera).
- `NVIEW/NavalDLC.View.Map/NavalMapScreen.cs:17` (MapState screen; hotkey and nav-bar ticking only while it is the top screen).

Base-game naval paths using the state stack (OK while MapState stays below):
- `PlayerEncounter.cs:1040,1638` `GameStateManager.LastOrDefault<MapState>()` (battle simulation end).
- `PortStateHelper.*` and `GameStateManager.Current.PushState` push on top of whatever is active (works over a MissionState like InventoryState does). `GauntletPortScreen` builds its own scene and render layer, and enables and then disables the global loading window.
- `Mission.Current != null` gates: `FerryCampaignBehavior.cs:31` (hero can't die on a ferry *in a mission*), `NavalDLCSettlementAccessModel.cs:91/99` (storyline port access), `NavalDLCHelpers.cs:86/95` (`IsNavalRaidBattle` / `IsNavalBattle`), and the tutorials (`NGUI/.../Tutorial/Ship*Tutorial.cs`, `Mission.Current.IsNavalBattle`), which would fire if our world mission set `MissionTeamAIType = NavalBattle`.
