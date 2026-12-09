# Battle mods in the open world (mod compatibility, workstream 5)

Owner: siege-works-2 (12-06). Plan: the relay's `MOD_COMPAT_PLAN.md` item 5. Switches: `battle_mod_gate` and `battle_mod_sas_role`,
both ON. Code: `Gameplay/Compat/BattleModGate.cs`, `Gameplay/Compat/SasRole.cs`; rules `BattleModGateRules`, `SasRoleRules` with
xUnit (`BattleModGateRulesTests`, `SasRoleRulesTests`, 60 cases, green).

**Player moment:** I ride through Sargot with RBM, RTS Camera, battle shouts and a reinforcement mod all loaded. In the streets
and fields nothing of theirs ticks, no stance bars, no shouts, no free camera hotkeys over the crowd. When the bandits come over the
rise and the fight starts, all of it wakes up at once: RBM's formations, the shouts, the mini map.

## The problem

Our whole world is one mission. Every mod that adds a `MissionBehavior` in `OnMissionBehaviorInitialize` (RBM adds 24, SiegeAIFix 16,
RTS Camera 12) gets it in our mission too, and its per-frame hooks run all day over townsfolk and walking parties: RBM's AI logic over
formations that do not exist, a battle mini map with nothing to map, shouts with nobody to shout at, and a reinforcement system waiting
for a battle that our own code runs. Their cost and their odd side effects are ours. Where a mod's Harmony patches act on fighting
agents only (RBM's blow and missile patches), they stay as they are: they do nothing without a fight.

## The gate

- **What:** a mission logic (`BattleModGate`) in the world mission. Every 2 s it reads the mission's behaviours. For a type the list names
  it patches the per-frame hooks the type itself declares (`OnMissionTick`, `OnPreDisplayMissionTick`, `OnMissionScreenTick`; also those of
  a mod's own base classes) with one prefix that returns false while the gate is closed. Nothing else of the mod is touched: its
  `AfterStart`, its `OnEndMission`, its menus and key hints, its Harmony patches.
- **Open when:** an in-place fight is on (any battle in `OpenWorldBattles`, an assault or lord's hall fight, a hideout raid, a sea
  fight, the arena's pocket tournament or practice), and for 4 s after (a mod's end-of-fight tick). Where the answer is unknown, the gate
  is open: the mod runs as it would without us.
- **By type name:** `BattleModGateRules.DefaultTypes` is the list: exact full names, or `Ns.*`, `*Suffix`, `*Part*`. Nested types are
  written `Outer/Inner`. Ours (`CalradiaWorldEngine*`) and the game's (`TaleWorlds*`, `SandBox*`, `StoryMode*`, `NavalDLC*`) are never
  gated, whatever the list says. A bare `*` gates nothing.
- **Players' line:** `battle_mod_gate_extra=` in `battle_settings.txt` adds entries (a type name, `Ns.*`; `Name+events` also gates its
  per-agent hooks); `-Ns.*` drops a default. `battle_mod_gate=0` is the one-line off switch.
- **Cost:** one static bool read per gated hook call; nothing while the gate is open. A closed gate saves the hooks' own work: in the
  world, that is the whole of RBM's 24 behaviours.
- **Not gated on purpose:** the per-agent hooks (`OnAgentBuild`, `OnAgentRemoved`, `OnAgentHit`...). Skipping a build leaves a mod's own
  bookkeeping short of an agent that later fights in our battle (party men are built before the fight and become fighters), and
  skipping a removal can leave stale entries. They can be gated per entry with `+events` for a mod known to cope.

## What is gated, and what is left running

Read from the installed modules' DLLs with Cecil (`tools/modscan_missions`, never loads or runs mod code): 119 modules add mission
behaviours; 36 have entries in the list (112 of 472 behaviours). Full table: shared notes `WS5_BATTLE_MODS_TABLE.md`; raw rows
`WS5_scan_behaviours_and_patches.tsv`. Every default entry was matched against the scan: each names at least one real type.

| Gated (battle logic) | Mods |
|---|---|
| AI, combat, stance, status bars, siege archers | RBM (all 24 behaviours) |
| Camera and orders | RTS Camera (view and logic types), RTS Camera Command System, Auto Battle Formation, Formation Filter, Troop Formations |
| Battle AI | Cavalry Charge AI, Cavalry Cycle Logic, Flanking Horse Archers, Malfoy's no-circular-tactics and battle speed, Knocked Down Heroes, Better Bandits' battle tactics, Chaos Battle |
| Sieges | Siege AI Fix (all 16), Enhanced Siege Morale, Siege Rangefinder |
| HUD, shouts, sounds | Battle Mini Map (view), All Heroes Are Visible, More Battle Shouts, War Cry/War Horn, AI Influence Battle Shout, Realistic Combat/Battle Sounds, Yet Another Cheer |
| Reinforcements | Reinforcement System, Dynamic Reinforcements |
| Weapons that tick every frame | Better Pikes, Breakable Polearms, Perfect Fire Arrows, Artem's Cinematic Charges and Combat |
| Battle tools of mixed mods | Bannerlord Plus (battle acceleration, battle value, catapult trajectory, arrow cleanup, guard), Proven Steel's battle logic, Lipotty squires |

**Left running** (world-wide by design, or not battle logic): AI Influence and its add-ons, Fourberie and Machination (stealth, clubs,
councils: world), Homesteads, Guilds, Hunts, Tournaments XPanded, Arena Overhaul, Walk With Me, Alive Scenes, Small Talk (brawls),
Lord of Duels and Molochs Duels (duels happen in town), Enlisted, Enlistment and Serve as Soldier (career: world and battle), Better
Horses (horse call is a world action), Retinues, Jack of All Trades, Distinguished Service, Practical Holsters, Hair Addons, Dismemberment
Plus, More Blood, Realistic Blood, Weather, music, the MCM and shared-library settings and menu views. The RTS Camera shared-library
views (`MissionSharedLibrary.*`, `MissionLibrary.*`) stay: they only add menus and key hints.

Mods in the audit but not installed here, or installed as DLL-less data, are not in the list; their names are not known. Add them with
`battle_mod_gate_extra` once their types are read (the scanner takes a minute for the whole Modules folder).

## The three checks

**1. RBM's `MissileHitCallback` against our missile code: compatible, read.** RBM patches `Mission.MissileHitCallback` three ways:
a prefix that always returns true (never skips the original), a transpiler that swaps the one `DecideMissileWeaponFlags` call for its
shield-aware copy, and a postfix. Ours is one postfix (`WallBreaches.HitPostfix`, stone damage to siege walls), bound by parameter name
to `collisionData`, `missilePosition`, `attacker`, `hitEntity`. So the original always runs, our postfix runs after it, and the
transpiler changes nothing it reads. One branch deserves a run: for an arrow stopped by a shield on the back, RBM's prefix replaces
`collisionData` with a rebuilt struct; our check reads `MissileHasPhysics` from that struct. A stone against a wall never takes that
branch (it needs a victim), so wall damage is unaffected. Warbandlord also patches this method (transpilers, a prefix and a postfix: its overlap is with RBM, not with us).

**2. Serve as Soldier's player-role patches against our in-place battles: they never fire, so we hold the soldier ourselves (fixed).**
SaS keeps a common soldier out of command with a postfix on `AssignPlayerRoleInTeamMissionController.AfterStart` (takes the role off the
team) and one on `BattleInitializationModel.CanPlayerSideDeployWithOrderOfBattle` (no order-of-battle deployment). Our fights build neither
(no match in our source), so the patches are never reached. With SaS replacing our Enlist (`enlist=0`), `EnlistBehavior.Serving` is false,
and `PartyOrders.TakeCommand` made the SaS soldier general of his lord's whole army in our fights: the very thing R-112's decision D3
forbids. `SasRole.CommonSoldier` asks SaS itself, through the test of its own patch (`EnlistRules.IsEnlisted && !IsOfficer`, read by
reflection, 2 reads a second, false when SaS is absent or changed), and `EnlistInLine.Holds` now holds that soldier in the line exactly
as our own recruit: no role, a formation of his kind. Off line: `battle_mod_sas_role=0`. SaS's own `SoldierMission` behaviour (kill
and score counting for its XP) stays running: it must see our fights' kills, and in the world it only listens.

**3. Our siege and raid starts against Bellum Civile and Diplomacy: no overlap found, read.** Our starts go through native calls:
`EncounterManager.StartSettlementEncounter` (visits, raids, the siege by word), `StartPartyEncounter` (joining and raid defence),
`SiegeEventManager.StartSiegeEvent`. In the scan neither Bellum nor Diplomacy patches any of these, nor `PlayerEncounter`, `StartBattleAction`,
`BesiegeSettlementAction`, `RaidEventComponent` or `MapEvent`. Bellum patches the war, peace and kingdom actions
(`DeclareWarAction`, `MakePeaceAction`, `DestroyKingdomAction`, `ChangeKingdomAction`) and the siege aftermath (`SiegeAftermathRelationMemoryPatch`,
`SiegeGarrisonOwnershipPatch`), which run after our start in native's own stages. Diplomacy's scan shows equipment patches only
(it works through models and events). **Other installed mods do patch the entry points we call** with skip-capable prefixes, and
they decide whether a start "takes": Enlisted (`EncounterManager` and `EncounterGameMenuBehavior` prefixes), Harvest and Production
(`EncounterManager`, empty settlements), Homesteads (`EncounterManager`, `PlayerEncounter`), Bannerlord Plus (`VillageRaidOrderPatch`), and the
cheat tool's `VillagesNeverRaided` on `StartBattleAction.ApplyStartRaid`. None of them is Bellum or Diplomacy. Their effect on our starts
is a run question (the visit and siege-by-word words with each loaded).

**4. Our 0.2.1 siege crash fixes with RBM's AI: no patch collision found.** The fixes are on `claude/release-0.2.1`, not on main:
`siege_proximity_managed` (a prefix on `Mission.ProximityMapMaxSearchRadius` that makes native's proximity-map searches take their managed
loop in our mission), `siege_fades_safe` (our own `SafeFade` instead of `Agent.FadeOut(false, true)` for riders), `loot_screens_take_all`.
No installed mod patches `Mission.ProximityMapMaxSearchRadius`, `AgentProximityMap` or `Agent.FadeOut`. Limitless replaces
`Mission.GetNearbyAgentsAux` and its siblings with its own managed spatial hash, which never touches the native map our fix routes
around. RBM's siege patches (`RangedSiegeWeapon.ShootProjectileAux` and `GetTargetReleaseAngle`, `TacticComponent.StopUsingAllRangedSiegeWeapons`,
`BehaviorUseSiegeMachines.TickOccasionally`) touch other methods. The gate keeps RBM's AI running through an assault (`FightRunning` opens it),
so the fixes meet the same RBM as before.

**Found on the way, for the owners:**
- Limitless patches `Formation.OnUnitAddedOrRemoved`, `SetMovementOrder` and `Formation.Tick`, and our `FormationRecache` prefixes
  `Formation.OnUnitAddedOrRemoved` and `OnBatchUnitRemovalEnd`: two skip-capable prefixes on one method. Not in this workstream's list;
  worth a priority check when `formation_recache_once` and Limitless are both on.
- RTS Camera's own audit verdict is "alternative"; the gate makes it safe to load (its view and logic types tick in fights only), but the
  camera it gives is not tested against our free camera (`FreeCameraOrders`).

## Risks and the next check

- **A gated mod that needs a tick outside a fight** (a mod used for something in town): gated types are battle logic by the names read;
  a miss is one entry in `battle_mod_gate_extra` with a leading `-`.
- **A battle our registry does not know** (a fight the mod needs but we do not count as one): the gate stays closed. Names the registry:
  every in-place fight in `OpenWorldBattles`, the siege and hideout fights, sea fights, arena. A fist fight or duel is not a battle
  to the gate; RBM's stance logic is closed there.
- **Patching a mod's hook at run time** is Harmony on a method of another mod; the gate logs each type (`battle mod gate: <type>: N hooks`)
  and any failure, and a failure leaves the hook running.
- **Next run word:** a world run with RBM loaded, counting `battle mod gate:` lines, `BattleModGate.Skipped` in the world (non-zero) and in a
  fight (the count stops growing), and one R1 frame check against the same set with `battle_mod_gate=0`.

## Not checked

- No game run, so none of this has been seen working: the gate's patches, the 4 s linger, the open and close timing on a real fight, RBM
  behaving in a fight after being gated in the world.
- Compile, harmonycheck and the whole xUnit suite ran in the slot on 69180847 (scratch module, no game up): build exit 0, xUnit 3,266 of 3,266 green (the 60 new cases among them), harmonycheck 0 patches threw and 0 on a null target; its one entry error is `NavalPlayTest.PatchDrive` (a test-only entry that logs before its sink exists), the same in the D165 and R-146 slots, not ours.
- Only the 152 installed modules were read; the other archives (D: was offline) are not.
- Harmony patches declared by attribute and the common `AccessTools.Method(typeof(T), "Name")` shape were read; patches built from a
  `TargetMethods` list or a computed name were not resolved (Bellum's kingdom patches are of that kind).
- What `SoldierMission` does with a fight's events, beyond its hook names.
- Whether Enlisted, Harvest and Production or Homesteads change our visit and siege starts in play.
