# Hideouts as physical places: research for turn 5b

Static research, 2026-10-15. Nothing was launched or built. Sources:
- the decompiled 1.5.5 code (SandBox, TaleWorlds.CampaignSystem, TaleWorlds.MountAndBlade), plus NavalDLC,
  SandBox.View and the GauntletUI assemblies decompiled with ilspycmd;
- the 12 `_sv` hideout scenes' `scene.xscene`, `navmesh.bin` and `terrain.bin`;
- `NavalDLC/ModuleData/settlements.xml`;
- `tools/world`;
- the phase-0 worktree's gameplay code (`OpenWorldBattles`, `PartyPresence`, `Scouts`, `SettlementPresence`,
  `OpenWorldMenus`, `GameplayPatches`, `GameplayHost`).

The scratch analysis scripts and per-scene JSON dumps are in the session scratchpad (`hideouts_scenes/`,
`hideouts_build/`, `hideouts_stealth/`). They aren't in the repo.

## Verdicts

1. **There are 12 scenes, not 7.** `NavalDLC/ModuleData/settlements.xml` names the scene of each of the 99 spots
   (`hideout_center` location). Nothing is random.

   | Culture | Scene (spots) |
   |---|---|
   | steppe (20) | hideout_steppe_001_sv (15), hideout_steppe_002_sv (5) |
   | forest (19) | bandit_forest_sv (10), forest_hideout_004_sv (9) |
   | mountain (20) | mountain_hideout_002_sv (10), mountain_hideout_004_sv (10) |
   | desert (20) | desert_hideout_002_sv (10), desert_hideout_004_sv (10) |
   | sea raiders (20) | sea_bandit_a_sv (6), sea_bandit_b_sv (6), sea_bandit_c_sv (4), sea_bandit_d_sv (4) |

   `GAMEPLAY_PLAN.md`'s "7 scenes" should be corrected.
2. **No hideout needs the pocket approach.** Every scene's navmesh lies on or above its terrain: the lowest face is
   0.7 m below it, and no face is under the ground. The "cave" pieces are rock overhangs, gully walls and short
   passages built on the surface (`cave_corridor_*`, `cave_interior_*`, `cave_entry_a`), shaded by negative lights
   (`_dark_light`, `BlackPlaneGroup`). They stamp onto the world terrain like any settlement.
3. **Scene levels are not occupied versus abandoned.**
   - `level_2` is the assault layout and `level_1` is the stealth layout. `OpenHideoutBattleMission` loads
     `level_2`; `OpenHideoutAmbushMission` loads `level_1`.
   - Only spawn markers, the stealth set and some lit fires carry a level. Tents and loot are untagged.
   - The "abandoned" variant has to be derived by name: strip lit fires, light sources, loot and bedding, and keep
     the cold fire pits.
4. **The native attack flow can run in place.** It needs Harmony prefixes:
   - on `CampaignMission.OpenHideoutBattleMission` and `OpenHideoutAmbushMission`, the same pattern as Phase 0's
     `OpenConversationMission`;
   - on `HideoutCampaignBehavior`'s private troop trimming.

   `HideoutMissionController` and `HideoutAmbushMissionController` assume they own the mission (whole teams, global
   mission mode, scene-wide tag lookups, a new player agent), so **we port their state machines** into one
   `HideoutRaid` logic. The boss conversation's lines are kept by patching their two `GetMissionBehavior` checks.
   The aftermath goes through the native `HideoutEventComponent` and `PlayerEncounter` path that `OpenWorldBattles`
   already drives.
5. **Stealth is reusable at the agent level.**
   - The per-agent alarm AI can be attached to any agent at run time: `AlarmedBehaviorGroup`, `CautiousBehavior`,
     the `CanGetAlarmed` flag, and patrol points. War Sails' Quest 5 does exactly this inside a running mission.
   - Native already handles crouching, sneak-attack damage and corpse dragging.
   - Detection is line of sight times light, read from the engine, including scene point lights and torches. The
     managed side's only time input, though, is a binary `Scene.IsDayTime` (02:00-22:00).
   - Real darkness needs one of two hooks: a per-camp `StealthIndoorLightingArea` volume driven each tick (no
     Harmony), or a prefix on `AlarmedBehaviorGroup.GetVisualFactor`.
   - The ambush controller, `StealthAreaUsePoint.DisableAgentAIs` (which pauses every AI in the mission) and the
     cinematics must be ported.
6. **The build side is the bigger risk.** It comes down to ground detail: the world's height grid is 12.7 m, while
   hideouts are 1 m gullies and cliffs. Hideouts fit the settlement pipeline with a new `hideout` kind, a rotation
   rule, per-spot packs and a raid-entity layer.
   - Disk: +40-58 MB of packs. Navmesh: +13%.
   - Memory: about 15-55 MB per loaded camp, and only 1-2 are ever near.
7. **Effort:** builder about 5-7 sessions, plus one 45-minute whole-map build per iteration. Gameplay about 6-8
   sessions.
8. **Recommended approach** (the phased plan is in section 8):
   - Per-spot packs with an occupied and an abandoned prop variant, chosen at load time.
   - A `HideoutPresence` that mirrors the campaign state and shows the camp's bandits from their own rosters.
   - Assault in place first, stealth second.
   - Whole-army scaling, preferably from real nearby bandit parties.

---

## 1. The 12 scenes

### Size and shape

- **Nav** is the extent of the authored navmesh, which is the playable camp.
- **Camp** is the bounding box of the camp props.
- **>45°** is the share of the terrain steeper than 45°.

| Scene | Terrain | Height range | >45° | Nav extent, faces | Camp props | Entities (real / top) | Shape |
|---|---|---|---|---|---|---|---|
| desert_hideout_002_sv | 800×800 m (8×8 nodes of 100 m) | 86-213 m | 9% | 275×429 m, 5,326 | 526×518 m | 1,267 / 984 | Wadi with cliff walls (71 cliff meshes sunk into the ground). Rock-overhang "cave" passages at ground level; walkable faces up to 9 m above the terrain. |
| desert_hideout_004_sv | 1400×1400 m (7×7 nodes of 200 m) | −42 to 288 m | 6% | 288×250 m, 2,756 | 259×222 m | 1,649 / 1,324 | Ruined walls (122 ruin pieces). Aserai caravanserai ceiling pieces. 26 `_dark_light` for shade under roofs. |
| forest_hideout_004_sv | 1400×1400 m | 105-283 m | 3% | 321×345 m, 2,548 | 257×334 m | 1,563 / 1,063 | Ruined Battanian fort on a slope. Platforms, fences, fish smokers, a pond (water 153 m). |
| bandit_forest_sv | 1200×1200 m | 0-141 m | 1% | 289×267 m, 5,488 | 165×159 m | 913 / 667 | Gentle clearing with 145 StealthBox cover volumes. |
| hideout_steppe_001_sv | 300×300 m (3×3 nodes of 100 m) | 0-62 m | 10% | 209×187 m, 2,280 | 163×186 m | 1,649 / 1,276 | Stream gully with a rock hollow (`reverb_caves`, `int_cave_ambient_sound`; cave floor meshes up to 13 m above the terrain). Has 3 `sp_npc_sleep` spots. |
| hideout_steppe_002_sv | 800×900 m | 0-171 m | 11% | 301×589 m, 17,834 | 188×359 m | 1,233 / 978 | Long canyon (199 `rock_desert_cliff_d` sunk into the ground). The biggest navmesh. |
| mountain_hideout_002_sv | 800×800 m | 0-270 m | **38%** | 306×342 m, 10,735 | 205×216 m | 1,371 / 1,001 | Cliffs. Ledges and structures up to 23 m above the terrain. Water at 21 m. |
| mountain_hideout_004_sv | 800×800 m | 0-322 m | 9% | 359×292 m, 3,959 | 311×164 m | 1,283 / 1,052 | Camp on a high plateau (z 214-259) among desert cliffs. |
| sea_bandit_a_sv | 525×525 m (3×3 nodes of 175 m) | −1.5 to 45 m | 5% | 223×351 m, 4,474 | 263×231 m | 2,045 / 1,802 | Sea cove at sea level, ringed by cave rock (about 700 cave pieces). Ships. |
| sea_bandit_b_sv | 600×600 m | 18-148 m | 11% | 201×231 m, 2,992 | 156×202 m | 2,018 / 1,471 | Cliff-top camp, water at 31 m. |
| sea_bandit_c_sv | 700×700 m | 33-135 m | 9% | 294×256 m, 3,455 | 397×243 m | **6,165** / 3,024 | Fortified harbour (2,633 built pieces: fences, platforms, piers). Water at 58 m. |
| sea_bandit_d_sv | 1400×1400 m | 348-652 m | 14% | 378×262 m, 2,689 | (whole scene) | **6,055** / 3,482 | Big harbour, water at 360 m. |

Scene-level notes:
- Every scene's terrain is level 7 (129 samples per node), except bandit_forest (mixed levels) and sea_bandit_b
  (level 8). That is 0.8-1.6 m between samples, against the world's 12.7 m.
- Each sea scene's water height must map to the world's sea level. Its `dz` is the scene's water level, not the
  ground median. The builder's coastal case already does this for coastal towns.
- sea_bandit_c and d are town-sized in entity count.

### Spawn points and authored gameplay entities

These are the same in all 12 scenes; counts are per scene.

**Player**
- 2 `sp_player` (`spawnpoint_player`): one at `level_1` (the stealth approach) and one at `level_2` (assault start).
- `sp_hideout_group_attacker` and `sp_attacker_*`: where the player's men gather.

**Boss**
- 1 `hideout_boss_fight` entity (`HideoutBossFightBehavior`, all levels).
- Its settings are InnerRadius 1.5-2, OuterRadius 6-6.5, WalkDistance 4, plus preview icons.
- It sits by a `HideoutSpawnPointGroup` (Defender), which is where the boss and bodyguards appear.

**Assault layout (`level_2`)**
- 3-10 `CommonAreaMarker` areas (indices 0-3, radius 5-35 m).
- 3 `PatrolArea` (2 points each).
- About 25 `AnimationPoint` and about 26 `UsablePlace` spots:
  - standing, lookout, eating, drunk idle, argue sets;
  - `sp_sit_on_the_ground`, `sp_guard`, `sp_npc_combat_training`.
- `HideoutMissionController` fills the area markers' standing points. Once fewer than 4 bandits are left, it
  fills patrol areas instead.

**Stealth layout (`level_1`, some scenes "all")**
- 1 `StealthAreaUsePoint`: the signal point. Using it calls your troops in, with `CinematicBurningArrow`,
  `ArrowBarrel`, a `camera_instance` and `hideout_ambush_cutscene_*` tags.
- 3 `StealthAreaMarker` (radius 12-45 m). Each has a `reinforcement_ally_group_spawn_point_tag` child and a
  `wait_point_tag` child.
- 46-67 `PatrolPoint`s under about 35 `DynamicPatrolAreaParent`s:
  - `SpawnGroupTag=stealth_agent_forced` (23-29 per scene) are always filled;
  - `stealth_agent` (10-18) are filled up to population/8;
  - waits, loop actions and `torch` tags (9-19 torch-carrying routes).
- **Sleeping:**
  - patrol points with `IsInfiniteWaitPoint` and nap loops (`act_dungeon_guardian_sit_and_nap_cycle`);
  - in steppe_001 and sea_c, also animation points with `act_dungeon_prisoner_sleep`.
  - There is no sleep state in code. Nappers still see; only their head bone narrows the view cone.
- 25-145 `StealthBox` cover volumes. bandit_forest has 145.
- **No `StealthIndoorLightingArea` in any scene.**

**Barriers**
- 3-20 `barrier_builder` paths (Agent Only, AI limiter) close off the playable area.
- In the world they would make the camp enterable one way only, so drop them. The world has its own edges.

**Reading the counts**
- Most markers are **prefab instances**: `stealth_box` carries StealthBox, `hideout_boss_fight` carries
  HideoutBossFightBehavior, and `stealth_area_use_point` contains the whole stealth set. Their scripts only appear
  after expanding the prefabs from the Native, SandBox and NavalDLC `Prefabs/*.xml`. A raw xscene scan misses them,
  and the builder must expand them too.
- The `stealth_area_use_point` prefab contains a **visible lit campfire with logs and a glow**, so it is a camp prop
  as well.

**Approach distance**, the 2D distance from each `sp_player` to the boss:

| Scene | Stealth approach | Assault approach |
|---|---|---|
| desert_002 | 72 m | 86 m |
| desert_004 | 267 m | 253 m |
| forest_004 | 318 m | 294 m |
| steppe_001 | 108 m | 144 m |
| steppe_002 | 384 m | 284 m |
| mountain_002 | 174 m (from the clifftop) | 102 m |
| mountain_004 | 341 m | 233 m |
| bandit_forest | 163 m | 164 m |
| sea_a | 47 m | 76 m |
| sea_b | 125 m | 144 m |
| sea_c | 212 m | 87 m |
| sea_d | 343 m | 281 m |

These distances set the camp's "outer ring" (section 3).

**What War Sails added** in each `_sv` scene, compared with the old one:
- the `level_1` stealth set;
- the dynamic patrol network (0 → 46-70 points);
- StealthBoxes;
- `level_2` markers rebuilt under `Assault_spawn`;
- `torch` tags on patrol routes.

Bosses moved in three scenes. desert_002 and mountain_002 were re-dressed.

**Base-only entities: an open question.**
- Some entities carry only the `base` mask:
  - the old common areas, chairs and their use points;
  - **the sub-parts of `torch_long_d` (stick, flame, light)**;
  - 376-1,028 navmesh faces in desert_002, steppe_001, bandit_forest and sea_a.
- `settlements.variant_filter` would drop them for both `level_1` and `level_2`, leaving the long torches unlit.
- **The first harvest must check whether the engine always loads `base`.** It very likely does, since `base` is
  bit 1.

### Occupied-only versus structural

The classification is by prefab name and covers all 12 scenes. Counts are for forest_hideout_004_sv; the other
scenes have the same categories.

| Keep (structural) | Strip or swap for "abandoned" |
|---|---|
| Terrain, rocks and cliffs, `cave_*`, flora | **Fire and light (56):** `torch_long_d2`, `torch_candle_*_fire`, `burning_campfire*`, `fire_light`, `smoked_fire_with_light`, `battleground_fire_smoke_vertical`, `torch_wall_a` |
| Ruins (`ruinous_*`), stone walls | **Loot and containers (157):** `merchandise_*`, barrels, sacks, `bd_*heap*`, crates, carts. Keep a few broken ones. |
| Built structures (273): fences, platforms, ramps, palisades, huts. These make up a camp's bones. | **Bedding (48):** `bd_straw_*`, `bed_ground_*` |
| Cold fire pits (11): `ashes_*`, `fire_stones_*`, `burned_wood_*`. Keep these, and swap each lit fire for one. | **Food and kitchen (54), weapons and armour on display (10)** |
| Banners and cloth: keep a few torn ones as remnants | **Tents (8):** `*_tent_*`, `awning_*`. Strip them, or keep collapsed or torn ones. |
| | **Marker-only entities:** spawn, patrol and stealth points are not shipped in the visual pack (see the raid layer, section 2) |

- **Total camp props to strip:**
  - original 7, in table order: 442, 673, 534, 292, 388, 421 and 350;
  - bandit_forest 300, sea_a 449, sea_b 282, sea_c 1,357, sea_d 1,505.
- **Two exceptions to the lists above:**
  - `fire_stones_bonfire` is lit in its prefab: swap it for the unlit `fire_stones_battania`, `_desert` or `_steppe`.
  - Keep the platforms and ramps even in the abandoned camp: the navmesh is baked over them.
- **Static ships:** the sea scenes' ships (`ship_a`, `ship_e`, shipyards, piers) are static props, not War Sails
  ship entities. sea_d also has 20 WaveFloater and 15 water_body scripts.
- Camp props are mostly **not grouped under parents**: 85-100% are top-level in the original 7, and about 70% in
  sea_c and sea_d. In forest_004, 429 of the 534 camp entities are top-level;
  the only parents are fish smokers, platforms and torches. So the split must be made per entity by name.
- Lights: forest_004 has 35 `torch_light`, 10+10 candle flames, 5 `fire_light`, 4 `smoked_fire_with_light`,
  1 `campfire_light` and 37 `LightCycle` scripts. `LightCycle` turns torches on at night, through the hook our
  `InteriorLighting` already patches.
- An occupied camp is lit at night. An abandoned one is dark. **That matters for stealth (section 4) and for
  spotting at night (section 6).**

### Caves and interiors

- None are underground. `desert_hideout_002_sv` and `hideout_steppe_001_sv` have walk-through rock passages, and
  `sea_bandit_a_sv` a cove ringed by rock. All are built on the terrain and walkable from the outside navmesh. No
  `is_indoors` scene and no navmesh island below the ground.
- The darkness under the overhangs comes from negative lights (`_dark_light` × 2-26, `_dark_ambient_light`,
  `_negative_light`). They are cheap and ship with the pack.
- The negative lights also lower the native visibility value (section 4), so sentries see less well under an
  overhang.

---

## 2. Placement and the builder

### Where the 99 spots are

- **Use the War Sails positions.** SandBox's `settlements.xml` has the same ids, but War Sails moved them (median
  212 map units). Only `NavalDLC/ModuleData/settlements.xml` is valid. World position = map position × 50
  (`native_scene_map_cwe_naval_full.txt`: scale 50, origin 0).

**Terrain under the spots** (from War Sails' `Main_map/navmesh.bin` faces):

| Terrain | Spots |
|---|---|
| Plain | 40 |
| Forest | 27 |
| Desert | 17 |
| Steppe | 15 |

All spots are on passable ground. The 300 m ring around them is 37% mountain faces: mountain hideouts sit at the
foot of mountains. Median height is 44 m, and median relief within 300 m is 43 m.

**Distance to settlements**
- Nearest settlement centre: minimum 61 m, median 714 m.
- 5 spots sit inside a village's own ground: hideout_mountain_2, forest_15, steppe_11, forest_9 and seaside_9.
  **3 of those 5 were caused by `relax()` moving villages onto them.**
- hideout_forest_16 is 13 m from castle_EN3's edge, inside the 60 m siege-layer margin.
- 32 spots are within 300 m of a settlement edge.

**Other placement facts**
- **Water:** none is below sea level. 19 have sea within 400 m, and 4 are more than 30% sea in their footprint
  (seaside_5, 6, 7 and 11).
- **Spacing between hideouts:** minimum 854 m, median 2.2 km. At most about 2 are within loading range at once.
- **Roads:** 6 spots are within 100 m of a road, 17 within 250 m.
- **Terrain nodes:** the spots fall in 76 of the 256 world nodes, at most 3 per node.
- **Rotation:** none in the data. `gate_rotation` is 0 or 2π for every spot, and there is no gate position.

### Today's pipeline

Hideouts are skipped implicitly:
- `settlements.py:346-352`: `_kind()` returns only town, castle or village.
- `settlements.py:412` then skips any spot with no kind.
- No hideout scene has been harvested (`CalradiaWorldEngine/harvest/` has none).

The settlement path, which hideouts would reuse:
- **Placement:** `build_native_scene.py:494-540`:
  - `load`, `relax`, then the overlap drop;
  - `set_surroundings` (own-ground radius per direction, capped by kind; reach up to the neighbour);
  - `apply_terrain` (scene terrain + dz inside, faded edge mismatch outside, lock mask);
  - `limit_slopes`.
- **Entity bake:** `bake_entities.py:194-250`. Root entities go under a parent frame `cwe_set_<id>`. It strips
  `PatrolArea`, `AnimationPoint`, `UsablePlace`, `Chair` and similar scripts, and drops path and
  `barrier_builder` entities.
- **Packs:** `stream_settlements.py:67`. Pieces of about 12 entities on a 24 m grid, written to
  `StreamPacks/<world>/<id>.pack`.
- **Loader:** `NativeSettlementLoader.cs`:
  - loads at 900 m, unloads at 1,300 m, 400 props per frame;
  - `ReadAndCopy(..., MatrixFrame? place)` already supports placing one pack at several frames, which
    `InteriorLoader` uses for shared packs.
- **Navmesh:** `settlement_nav.py` bakes the authored faces into the world's static navmesh (level mask −1), with
  a bridge strip.
- **Already safe:** `SettlementPresence.cs:83` already ignores non-town, castle and village kinds.

### What must change (builder)

| # | Change | Effort (sessions) |
|---|---|---|
| B1 | Harvest the 12 scenes: heights, entities, summary. Either in game (`run_autotest -Mode harvest ... -Naval`) or offline from `terrain.bin` (the analysis script already decodes it). | 0.5 |
| B2 | A `hideout` kind in `settlements.py`: read the `hideout_center` scene; `OUTER_CAP['hideout']` ≈ 250-350 m (navmesh r95 is 139-456 m); radius from the navmesh, not people; add the kind to the sort dict at `build_native_scene.py:510`, **which otherwise raises a KeyError**. | 0.5 |
| B3 | Placement: hideouts as fixed anchors in `relax()` so villages stop landing on them; stamp them in a second pass behind the lock so settlement ground doesn't change; exclude them from settlements' reach. Move the 2 genuine overlaps (forest_16 by castle_EN3; the village one not caused by relax) a few hundred metres, as the DLC did. | 0.5 |
| B4 | Rotation rule: try 24-36 angles and keep the least border-ring mismatch with the world terrain, with the stealth and assault approaches (`sp_player` level_1 and level_2) facing open, downhill or road-side ground. Write the angle to the settlements tsv. | 0.5 |
| B5 | **Ground detail (the real risk).** At 12.7 m, gullies smooth out and cliff and overhang props float or clip. This is the same problem as the planned floating-ruins fix. Options: an `InteriorFloor`-style 1 m ground mesh with collision per camp (a shared per-scene `.floor`, world stamped about 0.5 m lower under it); or finer node detail (see `terrain_node_notes.md`; level 10 is still about 3.2 m). Ground must reuse existing paint roles: the weight-slice budget is full (1,900 of 1,900). | 1-2 |
| B6 | Prop variants: an explicit hideout variant filter (the current fallback would wrongly pick `level_3` in steppe_001, bandit_forest and sea_a) plus a name-based "abandoned" set (the table above). Write a variant letter per `native_props` row (O, A, or both) so the loader picks the set at load time. No live swap: state changes only out of sight. Drop the barrier walls. | 1 |
| B7 | **Raid layer**, like `siege_layer.py`: the stripped mission entities per camp, loaded only while a raid or sneak is on: PatrolPoint and DynamicPatrolAreaParent, CommonAreaMarker, PatrolArea, AnimationPoint and UsablePlace, StealthAreaMarker and its children, StealthAreaUsePoint, StealthBox, `hideout_boss_fight` and HideoutSpawnPointGroup, `sp_player`, ArrowBarrel and the cutscene tags. Both levels go in with their level tag, and the code filters by mode. | 1-1.5 |
| B8 | Navmesh per spot (rotation and dz differ). Face groups are all 0, so there are no gates. The bridge joins walkable border edges only, because hideout navmesh edges run along cliff bases. | 0.5 |
| B9 | Exclusions elsewhere: not road-network nodes (but obstacles); no far model; a separate `native_hideout_spots` file, not townsfolk. | 0.5 |

**Per-spot packs versus shared packs:**
- Per-spot packs need no loader change and keep per-direction clipping by neighbours and terrain. Recommended.
- Shared packs (12) need a local-origin cut like `stream_interiors.cut_scene` plus a `place` frame per spot. They
  only pay off with a fixed, neighbour-independent radius, and they save disk space only.

### Memory and pack cost

| Item | Now | With hideouts |
|---|---|---|
| Packs (`StreamPacks/cwe_naval_full`) | 469 packs, 363 MB | Per-spot: about +40-58 MB (+11-16%). Shared: about +7-9 MB. |
| Memory per loaded camp | Village median 13 MB, castle 55, town 36 | About 15-55 MB per camp (sea_c and sea_d at the top), 1-2 loaded. Same for shared and per-spot packs. |
| Prewarm (every distinct resource) | +1.7 GB | New cave, rock, tent and ship meshes: guess +50-200 MB. **Measure it.** |
| Baked navmesh | 3.55 M faces, 524 MB | +456k faces after clipping (+13%, about +65 MB) |
| `native_props` rows | 766k | +150-190k (+25-30 MB, parsed on demand) |
| Terrain | 16×16 nodes, level 8 | No extra nodes or height memory. A 1 m floor mesh per loaded camp: 1-4 MB. |

---

## 3. The native attack flow, run in place

### Native chain

1. **Map arrival.** The party reaches the hideout. `EncounterManager.StartSettlementEncounter` creates a
   `HideoutEncounter`. `DefaultEncounterGameMenuModel` returns `hideout_place`.
2. **`hideout_place` init** (`HideoutCampaignBehavior.cs:318`): describe the camp, then
   `PlayerEncounter.EnterSettlement()`. Entering fires `SettlementEntered`. `BanditSpawnCampaignBehavior.
   CheckForSpawningBanditBoss` then creates the **boss party** (culture boss party template, 4-6 men, AI off) if
   the hideout is visible.
3. **Menu options:**
   - **Sneak in:** night only, from 22:00 (`SunSet`) to 02:00 (`SunRise`); needs at least 25 healthy men; troop
     select up to 40.
   - **Assault:** day only; needs at least 8 men; troop select up to 15, plus `SmallUnitTactics`.
   - **Wait** until nightfall or morning.
   - **Send troops:** an auto-resolve with a success chance of 0.3 + (Tactics + Roguery) / (325 + both).
   - Every option is blocked while `NextPossibleAttackTime` is in the future (10 days after a failed attempt), or
     while the hero is wounded.
   - NavalDLC doesn't override `HideoutModel`. Its `NavalDLCBanditDensityModel` passes the troop limits straight
     through.
4. **`OnTroopRosterManageDone`** (`:643`):
   - `ArrangeHideoutTroopCountsForMission()` trims or pads the bandits. It **removes** troops from the bandit
     rosters above a cap of 11·(2+p) + 1+5·(1+p), where p is player progress (about 28-44 men), and pads up to
     10 below that.
   - `SetNextPossibleAttackTime`.
   - `PlayerEncounter.Start/SetupFields` if needed, then `StartBattle()`. This creates a `HideoutEventComponent`
     MapEvent with the settlement party and all bandit and boss parties as defenders.
   - Assault only: `AdjustTroopCountForHideoutAssault` pads to 25 bandits.
   - Then `CampaignMission.OpenHideoutBattleMission(scene)` or `OpenHideoutAmbushMission(scene)`.
5. **`HideoutMissionController`** (assault):
   - Phase 1: about 80% of the bandits, capped at 11·(2+p), spawn at area-marker standing points, unalarmed, with
     `CanGetAlarmed` and an `AlarmedBehaviorGroup`. The player's men spawn alarmed.
   - Phase 1 is cleared when every defender is down.
   - After a 4 s cutscene, `HideoutCinematicController` fades out, teleports the player and boss into the
     `hideout_boss_fight` ring, and spawns the boss and remaining men there.
   - Then a conversation with the boss (`HideoutConversationsCampaignBehavior`): "settle this one-on-one".
     - **Duel:** both sides' other men go to `Team.Invalid`, held in place and watching.
     - **All-in:** a team-wide charge.
6. **Results:**
   - The controller's `OnEndMission` and `CheckBattleResolved` set `MapEvent.SetOverrideWinner`; a lost duel counts
     as a defeat.
   - Back on the map, `hideout_place` init runs `PlayerEncounter.Update()`, and `HideoutEventComponent` takes over:
     - victory: `OnHideoutCleared`. All parties leave, `IsVisible = false`, and `OnHideoutBattleCompleted` fires.
     - `BattleState.None`: the `hideout_after_defeated_and_saved` menu.
     - In both cases: loot (plus a night bonus in `OnCollectLootItems`), renown, and relations with notables within
       half a day (`SetCleanHideoutRelations`).
   - Hero prisoners in a hideout open `CampaignMission.OpenConversationMission`, which Phase 0 already prefixes.

### What we add, what needs Harmony

**Kept native** (they already work in the world mission or need only context):
- `HideoutCampaignBehavior`'s menus; `OpenWorldMenus` can show `hideout_place` over the world.
- `HideoutEventComponent` and the whole `PlayerEncounter` aftermath.
- `CampaignMissionComponent`, which gives every agent a `CampaignAgentComponent`, so `CreateAgentNavigator()` works.
- `MissionConversationLogic`; `BattleAgentLogic` (XP and kill reporting) as `OpenWorldBattles` uses it.
- `AgentVictoryLogic` for cheers; the sneak-attack damage models; native crouch.

**Harmony** (each a no-op outside the open world, as `GameplayPatches` does):
| Target | Patch | Why |
|---|---|---|
| `CampaignMission.OpenHideoutBattleMission` / `OpenHideoutAmbushMission` (static, so they also catch NavalDLC's mission manager) | Prefix: start `HideoutRaid` in the world and return a dummy or null `IMission` | They push a new mission |
| `HideoutCampaignBehavior.ArrangeHideoutTroopCountsForMission` (private) | Prefix: skip, or pad only | It deletes bandits from their rosters. With the whole army, every man in camp fights. |
| `HideoutConversationsCampaignBehavior.bandit_hideout_start_defender_on_condition`, `..._start_duel_fight_on_consequence`, `..._continue_battle_on_consequence` | Prefix: true when `HideoutRaid` is in its talk phase; queue our `StartDuel` / `StartAllIn` on `ConversationEndOneShot` | They check `GetMissionBehavior<HideoutMissionController / HideoutAmbushMissionController>` |
| `Mission.EndMission` | Already prefixed (Phase 0, item 4) | The stealth fail counter calls it |
| `StealthAreaUsePoint.DisableAgentAIs` (if the native use point is used) | Prefix: pause only this camp's agents, or none | It pauses **every AI agent in the mission** |

The game-menu path also opens the native **troop selection screen**. For "the whole army may come", the troop
limits must go: either a prefix on `BanditDensityModel.GetMaximumTroopCountForHideoutMission` (return the party
size), or no menu at all (see below).

### `HideoutRaid`: a port, not a reuse

Hazards in the native controllers (line numbers from the decompiled 1.5.5 sources):
- `HideoutMissionController.InitializeMission` sets `MissionMode.Stealth` for the whole world. It collects
  `CommonAreaMarker` and `PatrolArea` objects from **all** active mission objects (99 camps' worth if the raid layer
  were always loaded). It calls `Mission.OnInitialSpawnCompleted`.
- `SpawnTroops` spawns the player's side with `SpawnTroop`. In the world those men already walk with the player
  (`PartyPresence`) and must be adopted instead.
- `StartBossFightDuelModeInternal` and `OnInitialFadeOutOver` toggle
  `PlayerTeam.SetIsEnemyOf(_enemyTeam, false)`. That is a truce with **every** bandit in the world on the shared
  enemy team.
- `SelectBossAgent` scans all `Mission.Agents`. `SetWatchStateOfAIAgents` alarms every AI agent in the mission.
- `HideoutCinematicController.OnBehaviorInitialize`: `Scene.FindEntityWithTag("hideout_boss_fight")` returns the
  first of 99. Its fade and teleport break the user's "no teleport anywhere" rule.
- `IsSideDepleted` counts by supplier, so world agents are invisible to it.
- Ambush: `HideoutAmbushMissionController.AfterStart` spawns a **new** main agent, spawns location characters
  scene-wide, swaps the player into stealth equipment, and forces `DoesMissionRequireCivilianEquipment`.
- `ChangeHideoutMissionModeToBattle` orders a team-wide charge and alarms every `PlayerEnemyTeam` agent.
- `OnStealthMissionCounterFailed` calls `SetNextMenu` and then `EndMission`.

So `HideoutRaid` is a `MissionLogic` port of both state machines (about 600-800 lines), scoped to one camp. It is
like `PocketTournamentFight` in the tournament plan:
- **The camp's agents** are the bandits `HideoutPresence` already shows (section 7), each with a
  `PartyGroupAgentOrigin` from the MapEvent's own supplier (`PartyGroupTroopSupplier(ev, Defender)`), as
  `OpenWorldBattles.NewBattle` does with `Native` set.
- **Teams:** the raid's own attacker and defender teams, as `OpenWorldBattles` makes per battle. No global truce:
  the duel's bystanders are set to `Team.Invalid` individually, as native does, but only the raid's agents.
- **Scope:** `CommonAreaMarker`, `PatrolArea`, `StealthArea*` and `hideout_boss_fight` are taken only from the
  camp's raid layer (the entities under its `cwe_set_<id>` frame). Same idea as the planned `SiegeScope`.
- **Phases (assault):**
  1. Approach: bandits at their spots, unalarmed.
  2. Fight: on alarm or the first blow, the native alarm AI turns them. Our men charge on the player's order.
  3. Clear.
  4. Boss: the boss and bodyguards **walk out** from the HideoutSpawnPointGroup (spawned out of view, behind the
     boss tent) to the `hideout_boss_fight` ring. No fade. The player is called by a bark when within about 30 m.
  5. The native conversation.
  6. Duel or all-in.
  7. Result.
- **Results:** at the end, `MapEvent.SetOverrideWinner` as native does, then the `OpenWorldBattles` native
  aftermath route:
  - `PlayerEncounter.CampaignBattleResult`, then `PlayerEncounter.Update()`;
  - `HideoutEventComponent.UpdatePlayerEncounterState`, then `TryHandlePlayerEncounterEnd` (cleared, or
    `hideout_after_defeated_and_saved`);
  - loot and renown through the same path, and the `hideout_place` menu leave option to close.
- **`OpenWorldBattles` must ignore the raid's MapEvent.** Today `StartBattles` would see a hostile MapEvent with
  the menu up and fight it as a field battle. Add `ev.IsHideoutBattle && HideoutRaid.Owns(ev)` to the skip
  (`OpenWorldConversations.EncounterInNativeHands` is the natural place).

### Starting the raid without a menu (physical first)

Recommended:
1. **The camp's outer ring.** Walking within about 120 m of an infested, spotted camp starts the settlement
   encounter, as `SettlementPresence` does for towns. That is `EncounterManager.StartSettlementEncounter`: the
   menu stays unseen, `PlayerEncounter.EnterSettlement` runs, and the boss party spawns. Nothing else happens yet.
2. **The attack starts physically:** the player orders a charge (F-keys, `PartyOrders`), draws and attacks inside
   the camp, or a bandit is alarmed. `HideoutRaid` then runs `OnTroopRosterManageDone`'s steps itself, minus the
   trim and the troop screen:
   - `SetNextPossibleAttackTime`;
   - `PlayerEncounter.StartBattle()` and `Update()`;
   - pad to `NumberOfMinimumBanditTroopsInHideoutMission`.
3. **Walking away** before blows are struck takes the menu's leave option.
4. **The native day/night menu rule is dropped.** Night is just darker and day is just lighter (section 4).

**Stealth mode:** the player starts sneaking (crouch, Z) inside the outer ring with the camp unalarmed. `HideoutRaid`
attaches the stealth AI to the sentries and enters its stealth phase.

---

## 4. Stealth

Native ambush flow (`HideoutAmbushMissionController`):
1. The player sneaks in alone, crouched; his men wait at the reinforcement points.
2. Sentries stand on the `stealth_agent_forced` patrol points, plus `stealth_agent` points up to population/8.
3. The player kills the sentries of a StealthAreaMarker. That marker's `StealthAreaUsePoint` (the signal fire and
   arrow) then enables.
4. Using it calls the men in: they crouch-walk to the wait points. After 10 s, battle mode: every bandit is alarmed
   and both sides charge.
5. Then the boss, as in the assault.

If enemies stay alarmed for 15 s in a row (`StealthFailCounterMissionLogic`), the bandits are warned and slip away:
the `hideout_after_found_by_sentries` menu and a 10-day cooldown. A clear without being seen gives Roguery XP
(`OnHideoutClearedAsGhost`). Extra loot comes only at night.

### How detection works

Perception is managed C# over a native line-of-sight and illumination call.

**Alarm state** is native: `Agent.AIStateFlags` (None, Cautious, PatrollingCautious, Alarmed), set through
`SetAIAlarmState`. Native AI acts on it, and `OnAgentAlarmedStateChanged` reports changes back.

**`AlarmedBehaviorGroup.UpdateAgentAlarmState`** (`SandBox/.../AlarmedBehaviorGroup.cs:79-198`) runs for agents with
`CanGetAlarmed` and loops over **all** `Mission.AllAgents`.

**Sight:**
- An elliptical view cone of about ±85° horizontally and ±51° vertically around the head bone.
- Strength ∝ 575 / (5 + 1.1·d²).
- Multipliers:
  - mounted or very close: ×15;
  - crouched: ×0.8 standing still, ×0.9 moving;
  - target alarmed, or a corpse: ×1.45;
  - equipment stealth bonus;
  - × native `MBAgentVisuals.GetVisualStrengthOfAgentVisual`.
- The native value is line of sight (3 rays) × min(1, the sum of):
  - ambient light;
  - sun or moon light, with a shadow ray;
  - **the scene's point lights**, each with a line-of-sight check and falloff;
  - **lights on wielded items**, so torches light whoever carries them and those near them.
- A target counts above 0.3: about 42 m in full light, about 25 m in open night light.

**Sound:**
- Only moving targets: 125·speed/max.
- Walking ×0.7, crouch-run ×0.25, **crouch-walk silent**.
- Water ×4; Roguery and armour reduce it.

**Alarm thresholds:**
- AlarmFactor ≥ 1: cautious. ≥ 2 with sight: alarmed.
- It decays after 2 s without a stimulus.
- It is scaled by `DifficultyModel.GetStealthDifficultyMultiplier`.

**Alarm spread:**
- Alarmed friends are themselves stimuli.
- Alarmed agents yell every about 10 s (`AddSoundAlarmFactorToAgents`, about 11 m).
- Melee clashes (about 17 m) and missile impacts or near-misses add more.

**Takedowns:** no special action.
- `SandboxAgentApplyDamageModel.CanWeaponDealSneakAttack`: melee or a throwing knife against a calm target, or one
  hit from behind and not fully alarmed.
- `GetSneakAttackMultiplier`: Roguery, and +200% for daggers.
- `CorpseDraggingMissionLogic` lets a crouched player hide bodies.

**Crouch:** native in any mission. GameKey 15 (Z) toggles the main agent's `Crouch` scripted flag; AI uses
`SetCrouchMode`.

### Reusable in our world

| Part | Verdict | Notes |
|---|---|---|
| Per-agent stealth AI: `CanGetAlarmed` + `CreateAgentNavigator().AddBehaviorGroup<AlarmedBehaviorGroup>().AddBehavior<CautiousBehavior>()`, or `BehaviorSets.StealthAgentBehaviors` (patrol + cautious + fight) | **As is**, at run time | War Sails' `Quest5SetPieceBattleMissionController` does this inside a running mission. `HideoutMissionController.cs:197` does it for supplier-spawned troops. |
| Sneak attacks, crouch, `CorpseDraggingMissionLogic` | **As is** | Add corpse dragging to the world's behaviours. |
| Scene scripts: `PatrolPoint`, `DynamicPatrolAreaParent`, `StealthBox`, `StealthAreaMarker` | **As is, from the raid layer** | If spawned after mission start, call `StealthAreaMarker.AfterMissionStart` yourself, or its spawn and wait points stay null. |
| `StealthAreaMissionLogic`, `StealthFailCounterMissionLogic`, `StealthPatrolPointMissionLogic` | **Scoping patches** | Global scans: `IsInCombat` is any alarmed agent anywhere. `EndMission` goes through Phase 0's prefix. `StealthPatrolPointMissionLogic` registers global events and spawns cover cows for every patrol parent in the world. Either filter to the camp or port the 50-100 needed lines into `HideoutRaid` (recommended). |
| UI: `MissionAgentAlarmStateView`, `MissionStealthFailCounter`, `StealthNameMarkerProvider`, `MusicStealthMissionView` | **Add and remove while in a camp** (`MissionScreen.AddMissionView`) | `MissionAgentAlarmStateVM.RefreshTargets` walks all agents per `OnAgentBuild`, which is quadratic at world spawn. Only add it while sneaking. |
| `HideoutAmbushMissionController`, `StealthAreaUsePoint.DisableAgentAIs`, both hideout cinematic controllers and their views | **Port** | See section 3. |
| `OpenHideoutAmbushMission`, `MissionCombatantsLogic`, `BattleEndLogic`, boundary placers, `MissionLocationLogic`, `StealthZone`, `DisguiseMissionLogic` | **Not needed** | |

**Performance:** each `CanGetAlarmed` agent loops over all agents every tick, with native calls per pair.
`AlarmedBehaviorGroup` is also added to townsfolk by `BehaviorSets`. Its constructor scans the whole scene for
`StealthIndoorLightingArea` and `StealthBox`. Two fixes:
- Without Harmony: set `CanGetAlarmed` only on the sentries of the camp the player is in (the Tick check at
  line 394 skips the rest).
- With Harmony: prefix the loop with a nearby-agent list (about 60 m; 170 m for mounted targets).

**`MissionMode.Stealth`** is mission-wide: it changes `FollowAgentBehavior` and `LocationComplex` behaviour for the
whole world. Don't set it. The ported logic doesn't need it.

### Night and real darkness

- The managed code's only time input is `Scene.IsDayTime`: `TimeOfDay` in [2, 22).
  - By day: ambient 0.7, sun 1.0. By night: 0.2 and 0.15.
  - That is binary, with no dusk. Under the E1 realistic sun, stealth "night" would still begin at 22:00.
- Torches and camp fires already work natively: scene point lights and held lights.
  - An **occupied camp's lit fires make sentries see you near them**.
  - **A torch you carry gives you away.**
- Hook options, in order of preference:
  1. **No Harmony:** wrap each camp in a `StealthIndoorLightingArea`. It is a `VolumeBox` with public
     `AmbientLightStrength` and `SunMoonLightStrength`, which `GetVisualFactor` (lines 275-283) uses for the target's
     position. Write both every tick from the WorldClock's sun height, moon and cloud model. The area must exist
     before sentries are created, because each group's constructor caches the list.
  2. **Prefix on `AlarmedBehaviorGroup.GetVisualFactor`:** reimplement it with our light values. Torches stay
     native.
  3. **Coarse:** `GetEquipmentStealthBonus` or `GetStealthDifficultyMultiplier`.
- Depends on E1 (the WorldClock and AtmosphereDirector). Until then, use option 1 with `CampaignTime`'s hour mapped
  to a smooth curve.

---

## 5. Whole-army scaling

**Native numbers**
- Bandit party template: 2-45 men per stack; the boss party is 4-6. A hideout holds 2-3 parties plus the boss
  party, so about 20-80 men.
- The mission fights at most 11·(2+p) men in phase 1 plus 1+5·(1+p) in the boss fight (28 early, 44 late), at
  least 10. Assault pads to 25.
- The player brings 15 (assault) or 40 (sneak).

So a native raid is about 15 against 30. With a 200-man army, the camp falls in a minute, and the bandits who
"died" were never in danger.

| Option | How | Realism | Cost |
|---|---|---|---|
| **A. Every man in camp fights** | Skip the trim. All bandit and boss parties' men spawn at their spots. | Truthful | Free. Still small: 20-80 men. |
| **B. Pull in nearby parties of the clan** | `BanditDensityModel` keeps up to 3 parties *around* each hideout (home settlement = this hideout). On alarm, `HideoutRaid` orders the clan's parties within about 2-4 km of the camp to return (`SetMoveGoToSettlement`). `PartyPresence` already walks them in at real size, and they join the MapEvent as defenders. | High: they physically come back from raiding | About 0.5 session; reuses native AI and `PartyPresence` |
| **C. Scale with the attacker, capped** | Before the battle, add men to the hideout parties' rosters with `AddToCounts`, as native `AdjustTroopCountForHideoutAssault` pads to 25: defenders = clamp(0.35 × attackers, native, 120). | Abstract: the bigger army "finds" a bigger camp | Trivial; but the men appear from nowhere unless added out of sight, before the player arrives |
| **D. Fortified positions** | Use the scene's own platforms, ramps and palisades: archers on `wooden_platform_*` and ArrowBarrel spots, defenders holding the `CommonAreaMarker` choke points with `PatrolArea`s. The barrier paths mark the authored approaches, which can become stake lines in the world. | High: hideouts are chosen for defensibility | About 1 session, AI orders only |
| **E. Bandits slip away from a huge army** | If an army larger than N× the camp comes within sight of the sentries and they aren't surprised, they flee: native `hideout_after_found_by_sentries` and a cooldown. The camp empties out of sight; the parties leave as mobile parties the scouts can chase. | Very high: a medieval band wouldn't stand against 200 | About 0.5 session |

**Recommendation:** A + B + D, with E as the "too big to surprise" rule and C only as a capped safety net.

What the player experiences:
- A big army means a fight with the whole clan, or a camp found empty.
- A small band or a stealth approach means the camp is caught as it is.

C is a user decision: it adds men who don't exist in the campaign before the fight. B and E keep the campaign
truthful.

---

## 6. Discovery

- **The spotted flag is `Settlement.IsVisible`.** There is no `IsSpotted`. `Hideout.OnInit` and `OnHideoutIsEmpty`
  clear it; the map icon and the attack menu depend on it.
- **Native spotting already ticks in our world.** `HideoutCampaignBehavior.HourlyTickSettlement` runs for infested,
  unseen hideouts:
  - range R = `MainParty.SeeingRange` × 1.2 (× Rumour Network);
  - seeing range: 12 map units by day, 6 at night, plus the scouting skill (`TrackingSpottingDistance`) and perks,
    capped at 60;
  - each hour, chance = 1 − d²/R². On success: `IsVisible = true` and `OnHideoutSpotted` (Scouting XP, a
    notification).
  - At scale 50, R is about **720 m by day and about 360 m at night**.
  - It works as long as `MainParty.Position` follows the player, which LivingWorld does. It ignores line of sight.
- Also native: a bandit party that is seen entering an unseen infested hideout reveals it (`BanditSpawn...
  OnSettlementEntered`).

**Making it physical.** `HideoutPresence` runs a 1 s check per nearby infested camp:
- **Sight:** a ray from the player's eye, and from each scout (`Scouts.NearestScout`), to 2-3 points of the camp:
  the fire, the tents, and smoke by day or fire glow at night. Each check is one `Scene.RayCastForClosestEntityOrTerrain`.
- **Ranges:** within about 300 m by day with smoke, about 150 m at night with lit fires; an abandoned camp is never
  "spotted".
- **On a hit:** `IsVisible = true` and `CampaignEventDispatcher.Instance.OnHideoutSpotted(MainParty, hideout.Party)`
  (Scouting XP, notification).
- **Proximity:** walking within about 60 m spots it regardless.
- **The scout reports it** in the existing way: "a camp, so far, that way".
- **Whether to keep the native hourly roll:** decision D3. Keep it as "rumours and tracks", or suppress it with a
  prefix on `HourlyTickSettlement` so spotting is purely physical.
- **Map marker:** the M map (turn 3d) draws spotted hideouts from `IsVisible`, as the native map does. Cleared camps
  lose the flag natively (`OnHideoutCleared`).

---

## 7. Infestation and its changes out of sight

**Native state**
- `Hideout.IsInfested` is derived: at least 2 bandit parties inside (`NumberOfMinimumBanditPartiesInAHideoutToInfestIt`).
  It can flip from true to false when one of 2 parties walks out to raid.
- **Activation:** `FillANewHideoutWithBandits` → `AddBanditToHideout` × 2 → `EnterSettlementAction`. The only
  event is `CampaignEvents.SettlementEntered` with a bandit party and a hideout. There is no "activated" event.
- **Clearing or emptying:**
  - `CampaignEvents.OnHideoutDeactivatedEvent` (`Hideout.OnHideoutIsEmpty`: last party left or removed);
  - `OnHideoutBattleCompletedEvent` (winner, end state);
  - `HideoutEventComponent.OnHideoutCleared` (parties leave, flag cleared).
- **Boss party:** created when any party enters a *visible* hideout, including the player.

**`HideoutPresence`**, a MissionLogic like `SettlementPresence` or `CaptivityPresence`:
- **Physical state per spot:** Occupied when there are bandit parties inside, Abandoned when there are none.
  - Use "parties inside > 0", not `IsInfested`, so a camp with one party at home still has people.
  - Hysteresis: the state may only change while the spot is out of sight.
- **Out of sight** means beyond the loader's unload radius (1,300 m), or out of the view cone beyond about 400 m.
  When the desired state differs from the loaded variant, the change waits until then; the loader drops the pack
  and reloads it with the other prop variant.
  - Same rule as `PartyPresence`'s no-popping.
  - Inside the view, a camp emptied by battle or a raid stays dressed until you leave.
- **Hooks:**
  - `CampaignEvents.SettlementEntered` (bandit party into a hideout) and `OnHideoutDeactivatedEvent` mark the spot
    dirty.
  - `OnHideoutBattleCompletedEvent` sets the after-raid look: fires out, corpses kept until unload.
  - On load: a full sweep over `Hideout.All`.
  - No Harmony needed.
- **People:**
  - When a camp is loaded and occupied, spawn its parties' real men from their rosters. For each `MobileParty` in
    `settlement.Parties`, `PartyPresence` skips them today ("not shown in a settlement").
  - Spots: the `level_2` animation and common-area points by day; the sleep and nap points plus fewer sentries at
    night.
  - Spawn through `PartyPresence`'s budget and no-popping rule, so a raid adopts the men already there, as battles
    adopt walkers.
  - Day/night selection matches `LocationCharacters`' `IsDayTime` style in `SettlementPeople`.
  - The boss party's men stay at the boss tent.
- **Tests and debug:** a console command to infest or clear a given spot, for testing.

---

## 8. Plan

### Builder (ground session; goes in the next world rebuild with the floating-ruins fix)

| Phase | Work | Sessions |
|---|---|---|
| H-B1 | Harvest the 12 scenes; `hideout` kind; anchors in `relax`; second-pass stamping; fix the 2 genuine overlaps | 1.5 |
| H-B2 | Rotation rule; navmesh per spot with border-only bridges | 1 |
| H-B3 | Prop variants (O and A rows, variant letter in `native_props`), barrier strip, per-spot packs | 1 |
| H-B4 | Ground detail: 1 m floor mesh per camp, or finer nodes. Visual check of all 12 scenes at 3 spots each (`check_*.png`). | 1-2 |
| H-B5 | Raid layer (mission entities per camp, both levels) and `native_hideout_spots_<world>.tsv` | 1 |
| | **Total** | **5.5-6.5**, plus a 45-minute whole-map build per iteration |

### Gameplay (gameplay session, after the build)

| Phase | Work | Sessions |
|---|---|---|
| H-G1 | `HideoutPresence`: state mirror, out-of-sight swaps, bandits from rosters at their spots (`PartyPresence` hand-off), boss at his tent | 1.5 |
| H-G2 | Discovery: line of sight and proximity, scouts, `OnHideoutSpotted`, spotting rule (D3) | 0.5 |
| H-G3 | `HideoutRaid` assault: settlement encounter at the outer ring; the menu-less start; scoped area markers; native alarm AI; boss walk-out; conversation patches; duel and all-in; native aftermath; `OpenWorldBattles` skip; the opener prefixes | 2 |
| H-G4 | Whole-army scaling: no trim; clan parties recalled (B); defensive positions (D); "too big to surprise" (E); C if chosen | 1 |
| H-G5 | Stealth: sentries from the patrol points with the stealth AI (scoped `CanGetAlarmed`); signal point and call-in; fail counter scoped (bandits slip away); camp `StealthIndoorLightingArea` driven by the clock; alarm-state view and music while sneaking; ghost XP | 2-2.5 |
| H-G6 | `play:hideout` test and fixes | 0.5 |
| | **Total** | **7.5-8** |

### In-game test: `livingnew <spot> 1 play:hideout`

Each step writes PASS or FAIL lines to `autotest_result.txt`, as in `AutoTestPlay`.

1. **Load:** teleport near an infested spot of each culture (5 runs, or all 12 scenes in one run with a
   `hideout_scene=` argument).
   - The camp pack loads with the occupied variant.
   - The bandits stand at spots; their count equals the healthy men in their parties (± the boss party).
   - Measure: worst frame under 50 ms on load; memory delta per camp.
2. **Discovery:** walk to 250 m with line of sight. `IsVisible` becomes true within 2 s, and the notification fires.
   An unseen spot behind a ridge stays hidden at 250 m.
3. **Abandoned state:** clear a spot by console while far away. Return: the abandoned variant, no people, cold fire
   pits. Re-infest it while the player stands at 200 m looking at it: no change until the player leaves.
4. **Assault (200-man army):** walk in and order a charge.
   - The encounter and MapEvent are a `HideoutEventComponent`; `OpenWorldBattles` doesn't take it.
   - All camp bandits fight; recalled clan parties arrive (log their distances).
   - After the phase-1 clear, the boss walks out, the conversation opens, and the duel is chosen.
   - Win: `OnHideoutBattleCompleted(Victory)`, loot screen, renown, relations, hideout cleared and invisible,
     parties gone; the camp swaps to abandoned only after unloading.
5. **Duel lost:** a scripted defeat. The result is `hideout_after_defeated_and_saved`, and the player respawns
   (`OpenWorldBattles` respawn path).
6. **All-in:** "I don't fight duels with brigands": a team-wide charge of the raid teams only. A field battle
   elsewhere is unaffected; check that no world-wide truce happened.
7. **Stealth, night (WorldClock at 23:00):**
   - Crouch in. Sentries patrol, and nappers sit.
   - Sneak-kill one from behind (damage multiplier applied, no alarm).
   - Use the signal point: the men arrive, then battle mode, boss.
   - A second run: stand by a lit fire. The sentry turns cautious, then alarmed; 15 s later "bandits slipped away",
     the cooldown is set, and the camp empties out of sight.
8. **Day versus night detection:** the same approach path at 12:00 and 00:00. Log the distance at which the first
   sentry turns cautious; night must be shorter (with the lighting-area hook).
9. **Performance:** frame cost of the stealth AI with one camp active, and with a 10k-agent world. Only the camp's
   sentries may tick `AlarmedBehaviorGroup`.
10. **Save and load** in the middle of a camp visit, and after clearing it.

### Decisions for the user

- **D1. Scaling.** A + B + D + E (truthful: real men only, the clan comes back, a huge army finds an empty camp), or
  also C (camps grow with the attacker, capped at about 120)?
- **D2. The native day/night rule** (assault by day only, sneak at night only). Drop it (recommended: darkness
  simply changes detection), or keep it as a soft rule (bandits more alert by day)?
- **D3. Spotting.** Physical only (line of sight, proximity, scouts), or also keep the native hourly roll within
  720 m by day and 360 m by night, as "rumours and tracks"?
- **D4. The boss.** Walk-out with no cutscene (recommended, in keeping with "no loading or teleport anywhere"), or
  keep the native fade-and-place cinematic?
- **D5. Stealth call-in.** Keep the native signal point (kill a marker's sentries, light the signal, your men come),
  or a free form (sneak as far as you like, then order the attack yourself)? Both reuse the same AI.
- **D6. Abandoned look.** Tents removed, or left collapsed or torn? Loot all gone, or a few broken crates and cold
  pits? The builder's name lists support either.
- **D7. Sea-raider camps.** 20 spots use the harbour scenes; sea_c and sea_d are town-sized. Their ships are static
  props in the scenes, and the default is to keep them that way. Should they later become real War Sails ships the
  raiders can sail off in (the 4 s spawn hitch is still open)?
- **D8. The `send_troops` option.** It is a menu auto-resolve. Keep it as an order to your captain (your men attack
  while you wait), or drop it?
