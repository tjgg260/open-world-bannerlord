# Roads for the open world: survey and design

Status: 2026-10-14 research and design. **2026-10-15: R0-R2 implemented** (`road_data.py`, `roads.py`, `native_ground.py`
road roles; see "Implementation status" at the end); not yet built into a world or tested in game. The world is
`cwe_naval_full`: the War Sails campaign map at 50x (about 52 km across), land from `cells_naval_full`, 469
settlements as their native scenes. Everything below was measured offline from the game data and the current build
outputs. The scratch scripts are listed in the appendix.

**Summary.**
- **The native map has no road network to copy.** No road layer, no road splines, no road meshes, no road terrain
  type, and no road logic in the campaign code. The `decal_path_*` decals on the map look like roads, but they are
  street dressing around the settlement icons.
- **The native data does give the road graph's skeleton.** It has:
  - the game's own list of neighbouring fortifications (258 pairs, from the settlement distance cache);
  - the river crossings (49 bridge sites on the War Sails map);
  - the face types that say where campaign parties may walk. Mountains and rivers are walls to them.
- **Recommendation.** Route a tiered network over the campaign's walkable mask, so that roads run where the campaign
  parties actually walk:
  - links from the native neighbour graph plus village-to-bound links;
  - crossings at the native bridge sites;
  - routes joining where they converge.
- **How it looks.** Each road gets two layers:
  - a soft wear corridor in the terrain (the weight texels are 6.4 m);
  - a crisp, culture-specific surface near the player from streamed decals and meshes, with native props alongside.
- **Two decisions for the user are in section 9:** rivers, and how much roads should change the campaign.

## 1. Today's roads (measured on cwe_naval_full)

`tools/world/roads.py`:
- **Network:** a minimum spanning tree plus each settlement's 2 nearest neighbours, edges under 3,500 m.
- **Routing:** A* on a 32 m grid; cost 1 + 40·slope², impassable above 24°, below the sea + 0.5 m and inside any
  settlement's footprint.
- **Laying:** one style (half-width 3.5 m, shoulder 7 m, cut at most 1 m), painted with `yol` (`ground_roads_a_d`).

`RoadStreamer.cs` dresses every polyline with `floor_dirt_d`/`floor_dirt_a` pairs every 3 m, in 256 m cells within
600 m of the player.

| measure | value |
|---|---|
| links planned / routed | 612 / 354 (**42 % found no route**) |
| road length | 532 km, median road 1.18 km |
| settlements with no road at all | **175 of 469** (37 %); the road graph has 189 components (largest 167 settlements) |
| native fortification neighbour pairs joined directly | **6 of 258** (87 reachable within 4 road hops) |
| pathological detours | 3 roads of 30-32 km between settlements under 3.5 km apart (around water) |
| length over campaign Mountain faces | 19 % (campaign parties can't walk there) |
| length over campaign River / NonNavigableRiver faces | 3 %, with no bridge |

Root causes:
- **The links are wrong.** Nearest-neighbour links ignore the campaign's real connectivity, and the 3,500 m cap drops
  most fortification links: the native neighbour path lengths have a median of 2.9 km and a maximum of 7.6 km.
- **The routing doesn't know the campaign's walls.** Mountain and river faces don't block it, and there are no bridge
  sites.
- **The cost is isotropic.** Slope magnitude can't produce switchbacks, so steep links fail.
- **Footprints and the sea block the end cells.**
- **One style everywhere.**

## 2. What the native game provides

### 2.1 The campaign map (both `SandBox` and `NavalDLC` `SceneObj/Main_map`)

| looked for | found |
|---|---|
| road terrain layer | none. Layers: SandBox `default, flora_forest, rock, grass, dirt, dirt2, forest2, river`; NavalDLC `default, default_1, rock, grass, dirt, dirt2, forest`. The visible map surface is a baked virtual texture (`TileSets/WorldMap.gts`, 3.2 GB for NavalDLC) with no reader, and `terrain.bin` WGHT is empty. |
| road splines / scripts | none. SandBox's 20 `<path>` splines are rivers and seas (`river_generator`, `path_converger`); NavalDLC has none. No `RoadStart`/`RoadPoint` scripts. |
| road decals | 1,196 `decal_path_a/b`, `khu_path_*` decals in NavalDLC (materials `decal_empire_path_a/b`, `decal_battania_path_a/b`, `decal_khuzait_path_a/b`). **They are not roads.** All are children of settlement icons, a median 1.5 map units (75 m in the world) from the settlement and at most 7.6 units away. Each is about 0.4 units across. |
| road terrain type | none. `TerrainType` has Bridge = 17, but no face of either map uses it. |
| road code | none. "Road" appears only in the RoadTolls policy, the "Roads and Paths" building and incident text. |
| **bridges** | **146 bridge entities in 49 sites** in NavalDLC (`map_bridge_a`-`e`, `_ase`/`_khu`/`_emp`, `stone_bridge`, `emp_bridge_g`, `flat_bridge`); 117 of them stand out on rivers. In the navmesh they are **UnderBridge (25) faces** with a Plain/Desert deck face stacked about 0.3 units above. That gives 75 faces, clustering into 29 sites at a 4-unit radius and 37 at a finer one. (SandBox encodes its 59 crossings as Fording faces.) |
| **walkable mask** | `NavalDLC/SceneObj/Main_map/navmesh.bin`, 20,848 faces. `DefaultPartyNavigationModel` lets land parties walk only on Plain, Desert, Snow, Forest, Steppe, Swamp, Dune, Bridge, Fording and Beach. **Mountain, River and NonNavigableRiver are walls to campaign parties.** RuralArea is missing from that list too, but it covers only 9 km² of field patches beside villages, so the router treats it as open. NavalDLC's `NavalPartyNavigationModel` adds the sea types for naval travel only. |
| **neighbour graph** | `NavalDLC/ModuleData/DistanceCaches/settlements_distance_cache_Default.bin` (format: `NavigationCache.Serialize`) has 144,991 navmesh path distances between settlement pairs and **258 unique fortification neighbour pairs**. A pair counts as neighbours when no other fortification is closer to any point of the path between them (`SandBoxNavigationCache.CheckBeingNeighbor`). `_All.bin` (land + sea) has 310 pairs. |
| rivers' geometry | `NavalDLC/SceneObj/Main_map/river_triangles.bin` (1.06 MB) and `flowmap.dds`. Not decoded; useful only if rivers are carved (section 9). |

**What the neighbour graph looks like:**
- 133 towns and castles, median degree 4 (maximum 9).
- 159 castle-town, 73 castle-castle and 26 town-town pairs.
- 221 pairs are within one culture and 37 cross a border.
- Path lengths: median 2.87 km, p90 4.99 km, maximum 7.57 km.
- The path is a median 1.07x the straight distance (p90 1.37).

**Campaign speed factors** (`DefaultPartySpeedCalculatingModel.CalculateFinalSpeed`), which a road bonus would sit
beside:
- Forest -20 % (reduced by the ForestKin perk and the Battanian feat).
- Water/River/UnderBridge/Bridge/Fording -30 %, labelled "Fording".
- Desert/Dune -10 % (none with the Aserai feat).
- Snow weather -12.5 %.
- Night -25 %.
- Plain and Steppe get only the Pathfinder perk.

**The "Roads and Paths" building.** Every town (`building_settlement_roads_and_paths`) and castle
(`building_castle_roads_and_paths`) has it at level 0-3. Natively it adds village production (+5/10/15 %) and hearths
(+0.1/0.2/0.3 a day). At campaign start in the War Sails data, levels are spread 0-3 across every culture (for
example, Empire castles: 12 at 0, 8 at 1, 3 at 2, 2 at 3). This is the natural native knob for how well a lord's
roads are kept (section 7.6).

### 2.2 Rivers are not in the world

Sampling the whole-map heights (`HN_0_0_4097_12.71875_1791928401.npy`, 12.7 m) under the campaign face types:

| face type | texels | below the sea plane | height above sea (median) | slope p50 / p90 |
|---|---:|---:|---:|---|
| River | 135,409 | 3 % | 23 m | 5.8° / 13.6° |
| NonNavigableRiver | 25,858 | 0 % | 43 m | 7.4° / 16.1° |
| UnderBridge | 7,332 | 10 % | 19 m | 5.2° / 11.2° |
| Mountain | 1,800,793 | 6 % | 55 m | 7.1° / 17.0° (4 % over 24°) |
| Plain | 2,197,105 | 1 % | 36 m | 4.7° / 14.7° |

**The campaign's rivers are dry land in the world.** No water and no channel: they're valleys at most. Campaign
"Mountain" faces are also mostly walkable hills in the world (p50 slope 7°).

So:
- **Bridges and fords have nothing to cross until rivers exist** (decision 1).
- **A walker following a campaign party never crosses a "river" except at a bridge site.** It never climbs a
  "Mountain" face either, even though both are walkable in the world. Roads routed on the campaign mask therefore
  line up with where parties really go.

## 3. Settlements, cultures and terrain

War Sails `settlements.xml`, with the world's placement (`native_settlements_cwe_naval_full.tsv`: 57 towns, 76
castles, 307 villages, 29 port scenes = 469):

| culture | towns | castles | villages | ports in data | centre (km) | extent x / y (km) | ground around settlements (campaign faces, 0.5-1.5 km ring) |
|---|---:|---:|---:|---:|---|---|---|
| empire | 19 | 25 | 97 | 41 | (30.4, 20.2) | 17-41 / 12-30 | Plain 49 %, Mountain 21, Forest 16, coast 9 |
| aserai | 8 | 9 | 40 | 14 | (29.1, 8.7) | 17-43 / 4-15 | Desert 38 %, Mountain 23, Plain 14, coast 9, Steppe 6 |
| khuzait | 6 | 9 | 35 | 7 | (43.5, 24.8) | 41-47 / 16-33 | Steppe 60 %, Plain 12, Mountain 10, Forest 6 |
| vlandia | 8 | 8 | 36 | 14 | (13.2, 24.3) | 10-16 / 19-31 | Plain 40 %, Mountain 28, Forest 14, coast 14 |
| battania | 5 | 8 | 33 | 3 | (19.2, 25.2) | 16-24 / 22-29 | Plain 41 %, **Mountain 40**, Forest 15 |
| sturgia | 7 | 8 | 32 | 12 | (30.1, 31.4) | 19-40 / 27-36 | Plain 33 %, Mountain 31, Forest 18, coast 16 |
| nord | 4 | 9 | 34 | 26 | (31.6, 39.1) | 8-46 / 34-44 | Plain 44 %, Mountain 22, coast 17, Forest 10 |

There are also 99 hideouts (desert, forest, mountain, steppe bandits and sea raiders, 19-20 each). They aren't in the
world yet (`settlements.py` leaves them out), but their positions are known for ambush placement.

**What connects to what:**
- **Villages:** each is bound to a town (157) or a castle (150). The village-to-bound distance has a median of 1.22
  km, p10 0.82 km, p90 1.98 km and maximum 3.36 km. 21 of 307 straight lines cross a campaign river, and 63 are
  more than 30 % over Mountain faces.
- **Towns:** nearest town at a median of 2.98 km (p90 4.44 km, maximum 9.27 km).
- **Castles:** nearest town at a median of 2.11 km (maximum 5.78 km).
- **Ports:** 117 settlements have a port position; 29 port (shipyard) scenes are placed in the world.
- **Village economies:** wheat 59, fishermen 23, cattle 17, lumber 17, sheep 17, clay 17, vineyards 16 and others.
  They suggest what to dress tracks with: log piles on lumber tracks, nets and boats on fishermen's tracks, field
  fences on farms.

**A routing experiment** (`route_sim.py`):
- The 258 neighbour links plus 307 village links, routed over the campaign walkable mask at 100 m. Cost: forest x1.4,
  desert x1.15, slope term, Mountain faces x6 (soft), rivers impassable except at UnderBridge, a reuse discount of x0.6
  on cells an earlier road took, trunk links routed first.
- **Every link routes.** With Mountain strictly impassable, 5 village links fail: villages walled in by mountain
  faces.
- **Routes converge strongly.** 1,449 km of routes collapse to **about 650 km of distinct road**: 461 km trunk and
  189 km of village-only track. Without the reuse discount it's 851 km.
- Detours: median 1.17x straight, p90 1.59x.
- 23 bridge sites are used, and only 7 km runs over Mountain faces.

Per culture (same experiment; "steep" is the 100 m terrain slope under the road):

| culture | trunk km | village-only km | ground under the road | within ~300 m of Mountain faces | steep > 8 % / > 12 % |
|---|---:|---:|---|---:|---|
| empire | 186 | 53 | Plain 88 %, Forest 10 % | 63 % | 10 % / 4 % |
| nord | 59 | 28 | Plain 90 %, Forest 6, Mountain 3 | 70 % | 14 % / 6 % |
| aserai | 52 | 32 | Desert 63 %, Plain 21, Steppe 10 | 66 % | 15 % / 9 % |
| khuzait | 44 | 23 | Steppe 74 %, Plain 19 | 36 % | 7 % / 3 % |
| sturgia | 41 | 23 | Plain 74 %, Forest 22 | 77 % | 16 % / 9 % |
| battania | 41 | 12 | Plain 83 %, Forest 14 | 87 % | **21 % / 10 %** |
| vlandia | 37 | 18 | Plain 83 %, Forest 12 | 67 % | 13 % / 5 % |

Battania, Sturgia and Aserai need switchbacks and cuts most; Khuzait roads are almost flat.

## 4. Native assets to build roads from

From a survey of every settlement and battle scene's layers and entities, and the Prefabs XML (`layers.json`,
`ents.json`, `prefabdefs.json` in the scratchpad). Every `X_d` texture comes with `X_n` and `X_h`. Prefab names were
checked against the Prefabs XML.

### 4.1 Road surface textures the settlements use (terrain layers)

| culture | paved / cobble | dirt road / track | mud / wear |
|---|---|---|---|
| Empire | `ground_roads_c_d` (`roman_road`, 7 scenes, physics `stone`); `ground_roads_e_d` (`main road`, 5); `empire_road_floor_a_d` (+ `_dirt1_d`/`_dirt2_d`, 10); `ground_roads_b_d` | `ground_roads_a_d` (`road`/`yol`, 16); `ground_path` | `ground_road_mud_a_d` (12); `manure_d`; winter `snow_a_footprint_d` (19) |
| Vlandia | `ground_roads_b_d` (`cobblestone`); `ground_floor_a_d` (5); `ground_roads_c_d` | `ground_roads_a_d` (9); `ground_pebbles_a_d` (`path_stones`); `ground_road_dirt_a_d` | `ground_road_mud_a_d` (`mud`/`roadmud`, 9); `ground_wood_dirt` (straw) |
| Battania | `pict_floor_stone_d` (`road_stone`) | `ground_roads_a_d` (6); `ground_path` | `ground_road_mud_a_d`; `ground_mud_b_d`/`_c_d` (`Puddles`) |
| Sturgia | `ground_roads_b_d` (`Stone_Path`); `floor_2_d`; `pict_floor_stone_d` | `ground_roads_a_d` (11); `ground_path`; `ground_earth` | `snow_a_footprint_d` (`winter_roads`, 6); `ground_mud_b_d` |
| Nord | `nord_stone_floor_a_d` (`stone_road`, nord_town_a) | `ground_roads_a_d`; `ground_path_d` | `ground_nord_mud_a_d`; `ground_road_mud_a_d` (5) |
| Aserai | `floor_2_d` (`sokak_tas`, 6); `ground_floor_b_d` | `ground_roads_a_d` (`yol`, 16) or `ground_pebbles_a_d` (15); `desert_floor_b` (20); `ground_earth` | `ground_road_mud_a_d` (2) |
| Khuzait | `floor_2_d` (`stone_road`) | `ground_roads_a_d` (16); `desert_floor_b` (`yellow`, 16); `ground_pebbles_a_d` (12) | `ground_road_mud_a_d` (3) |

Battle scenes with road layers:
- `yol` = `ground_roads_a_d` in battle_terrain_017/018/019/027/006.
- `yol` = `ground_pebbles_a_d` in battle_terrain_012/014/015/022/025/y and biome_067.
- `mud` = `ground_road_mud_a_d` in battle_terrain_011/016/021/t/f, biome_131 and nord_battle_terrain_c/e/r.
- `ground_road_dirt_a_d` in battle_terrain_p/s/v.

Our palette (`NATIVE_GROUND_DESIGN.md` 3.2) has:
- slot 7 `road` = `ground_roads_a_d`;
- slot 3 `pebbles_flow` = `ground_pebbles_a_d`, the Aserai/Khuzait `yol`;
- slot 5 `earth_steppe` = `desert_floor_b`, the Khuzait "yellow" road;
- slot 4 `sand`.

Mud textures fold into `base_soil`. There is no paved texture in the palette.

### 4.2 Meshes, decals and engine road tools

- **Paving (Empire only):**
  - `empire_road_floor_a`, `empire_road_floor_a_small`, `empire_road_plaza_a` (`archhitecture_empire.xml`, stone
    collision);
  - kerbs `empire_road_sidewalk_a` (3,225 uses) plus `_corner_1/2/3`, `_damaged`;
  - generic kerb `sidewalk_stone_a` (Empire 254 uses, Vlandia 54, Nord 30).
  - No other culture has street-paving meshes; they use terrain layers.
- **Dirt dressing:** `floor_dirt_a/b/c/d` and `puddles_a/b/c` (`building_details.xml`). `floor_dirt_a/d` is what
  RoadStreamer uses today.
- **Decal materials (road-like):** `road_01`, `road_mud_02` (textures `road_mud_01_decal_d`, `road_mud_02_decal_d`),
  `puddle_decal_a`, `muddy_hoofprint_decal`, `ashes_decal`.
  - Decal prefabs: `_decal_snow_footprint`, `_decal_snow_footprint_objects`, `decal_puddle_a`, `_decal_moss_a`,
    `_decal_straw_ground`.
  - The map's `decal_*_path_*` materials are made for map scale.
- **Engine road tools:**
  - `road_generator` lays decal roads along a spline. It writes `road_part` children whose `decal_component` holds
    `path_node0..2`, `boundary_p0..3`, `path_cumulative_distances` and `road_start_phase`. It is used in
    `Native/SceneObj/mp_battle_map_001` (`road_mud_02`, width 2, 159 parts) and `SandBox/SceneObj/mountain_hideout_002`
    (`road_01`, width 3).
  - `road_instance` (`Native/Prefabs/scene_prop_prefabs.xml`) builds a mesh road along a path, with optional
    road/terrain alignment and 3 mesh variations. Its default material is `road_tool_brick_road`, whose existence was
    not verified, and it is unused in shipped scenes.
  - The managed API exposes `Decal.CreateDecal`, `SetMaterial`, `SetFrame`, `OverrideRoadBoundaryP0/P1`,
    `SetVectorArgument`, `CheckAndRegisterToDecalSet` and `GameEntity.AddComponent`. No managed code calls them, so
    runtime road decals are a spike.
- **Bridges:**
  - `stone_bridge`, `stone_bridge_wide` (+ `_extension`, `stone_bridge_end`), `bd_village_bridge` (timber),
    `rock_cliff_bridge_a` (`props_archhitectural.xml`, `natural_rocks.xml`);
  - `stone_bridge_battania` (`pict_floor_stone` material; used in Battania and Nord towns);
  - Roman modular `empire_bridge_a/b/c_part_a/b/c` + `_connection_a/b/c`, and `emp_bridge_g`;
  - `european_castle_bridge_a_new`.
  - `stone_bridge_wide` stands in 6 battle biomes. **There is no ford prefab.**
- **Roadside:**
  - wells `bd_waterwell_a/b`, `arabian_waterwell_a` (Aserai 21 uses, Khuzait 12), `empire_street_quad_well`;
  - shrines and statues `empire_house_shrine_a`, `empire_obelisk_a/b`, `empire_statue_*`, `bd_battania_statue_*`,
    `bd_battania_landmark_statue_*`, `bd_sturgia_statue`, `nord_statue_a` (NavalDLC);
  - towers `empire_tower_a`, `empire_tower_large_a`, `khuzait_tower_tent_a`, `arabian_tower_tent_a`;
  - carts `bd_cart_a/b/c`, `bd_hay_cart_a/b`, `bd_cartbroken_a-d`, `bd_cart_wheel_a/b`, `bd_wheelbarrow_a`,
    `olive_cart_a`;
  - camp `burning_campfire`, `fire_stones_bonfire`, `bd_trough_a`, `bd_barrel_*`, `crate_a/b/c`, `bd_wood_heap_*`,
    `log_pine_*`, `bd_straw_*`;
  - lamps `nord_street_lamp_aa/ab/ba/bb`;
  - inns `module_aserai_caravanserai_*`, `nord_tavern_set_a`, `sign_tavern`;
  - tents `tent_aserai_a-d`, `khuzait_tent_a/b`, `tent_vlandia_a/b/c`, `sturgia_village_tent_a/b`, `tents_pict_*`,
    `cargo_tent`.
- **Fences:**
  - generic `fence_a-h`, `fence_old_a1-6/b1-7/c1-4`, `barn_fence_a-e`, `stonewall_2a1/...`;
  - Empire `fence_empire_a/b/c`, `empire_garden_wall_*`;
  - Aserai `fence_adobe_a/b/c`;
  - Battania `battania_stonewall_part_*`;
  - Sturgia `sturgia_grandbazaar_stone_fence_*`;
  - Khuzait `khuzait_arena_fence_*`;
  - Vlandia `european_castle_wall_fence_a/b`;
  - Nord `nord_stonewall_a`, `nord_stone_barricade`.
- **Missing natively:** signposts, milestones and waystones, field watchtowers for Vlandia, Sturgia, Battania and Nord,
  fords, wagons. Stand-ins are given in section 6.

## 5. Design: the road hierarchy

### 5.1 Principles

1. **Run where campaign parties walk.** Route on the campaign walkable mask (2.1, 2.2):
   - Mountain faces get a high soft cost, not a wall, so mountain-locked villages still get a track.
   - Rivers can be crossed only at native bridge sites (plus ford candidates for T3).
   - Then walkers that follow campaign positions (`LivingWorld` / `PartyMirror`) stay on or near roads, and
     section 7.2 can put them exactly on the road.
2. **Native connectivity.** Trunk links are the 258 native neighbour pairs. Villages link to their bound settlement.
   Ports link to their town. No invented long-distance links.
3. **Convergence.** Roads are routed in tier order with a discount on cells already used. Shared stretches become one
   road at the higher tier.
4. **Two layers of look.**
   - Far: a soft wear corridor painted in the terrain, visible from a distance and at low LOD. Weight texels are
     6.4 m and heights are spaced 12.7 m, so the terrain can't hold a crisp 4 m road.
   - Near (within about 600 m): crisp surfaces, edges and props per culture and tier, streamed.
5. **Native assets only** (section 4), with stand-ins built from native pieces where nothing exists.

### 5.2 Tiers

The widths are real metres in the world (the settlements are native size). Gradients are the maximum sustained grade
along the road; steeper ground gets switchbacks (5.5).

| tier | what it links | carriageway | worked corridor (flattened) | max grade | max cut/fill | min curve radius | far layer (terrain) | near surface |
|---|---|---|---|---|---|---|---|---|
| **T1 highway** (Empire *via*) | Empire town-town and Empire town-castle neighbour pairs; cross-border pairs with an Empire town; the approaches to Empire ports | 5 m paved + 1 m gravel margins | 11 m | 8 % | 2.5 m (embankment, *agger* 0.3-0.6 m) | 60 m | `road_paved` (new slot, `ground_roads_c_d`) core + `road` margins | paving within 1.5 km of a town, on bridges and at junctions; elsewhere decals over `road_paved`; kerbs (6) |
| **T2 trade road** | other neighbour pairs (town-town, town-castle, castle-castle); port approaches | 4 m | 9 m | 10 % | 1.5 m | 30 m | `road` | culture decal + dirt or mud patches, ruts |
| **T3 village track** | village to bound settlement; village loops (5.4) | 2.5-3 m, two ruts with a grassy crown | 5 m | 14 % | 0.5 m (follows the land) | 12 m | `road` at 0.5 weight | ruts (`floor_dirt_*`), puddles, fences at fields |
| **T4 caravan route** | T2/T3 links whose ground is ≥ 50 % Desert or Steppe (Aserai, Khuzait) | braided: 2-4 tracks of 1.2 m over a 15-40 m band | none | 12 % | 0 | 20 m | `pebbles_flow` (Aserai) / `earth_steppe` (Khuzait) streaks | hoofprint decals, cairns, wells, waystations, caravanserai |
| **T5 mountain pass** | any tier where ≥ 20 % of the link is within 300 m of Mountain faces and steep | tier width - 1 m | tier corridor - 2 m | tier grade + 4 % (≤ 18 %) | 2 m uphill cut, retaining wall downhill | 8 m hairpins | `road` + `rock` cut faces | retaining `stonewall_*`, cairns, a shrine at the col, a watchtower over the pass |
| **T6 forest path** (Battania; deep forest elsewhere) | T3 links whose ground is ≥ 40 % map forest, in Battania also T2 | 2 m | 3 m | 14 % | 0.3 m | 10 m, plus a 15-30 m meander | `road` at 0.4, no tree clearing beyond 4 m | leaf/moss decals (`_decal_moss_a`), fallen logs (`log_pine_*`), standing stones |
| **corduroy / wet** (Sturgia, Nord, Vlandian marsh) | T2/T3 segments over wet ground (5.4) | as tier | as tier | - | fill 0.3 m | - | `base_soil` (mud) | `log_pine_*` laid across every 0.4 m (as 4 m chunk meshes), `puddles_*` |
| **winter** | every tier in Sturgia/Nord, and the others in winter | as tier | - | - | - | - | the road layers' winter variant `snow_a_footprint_d` (`winter_roads` in Sturgian towns) | `_decal_snow_footprint`, fewer puddles |
| **harbour approach** | town gate to its port scene | T1 (Empire), T2 elsewhere | as tier | 8 % | 1.5 m | 20 m | as tier | Nord: `nord_street_lamp_*`, `cargo_tent`, crates and barrels; south: stone kerbs, `olive_cart_a` |

A T3 track between two settlements of a castle whose Roads and Paths level is ≥ 2 is laid as a T2 but kept 3.5 m wide
(7.6).

### 5.3 Culture variants (near surface and edges)

| culture | T1/T2 surface | edges and furniture | crossing | flavour |
|---|---|---|---|---|
| Empire | `empire_road_floor_a`/`_small` paving near towns and on bridges; elsewhere `road_paved` + decal `road_01` | `empire_road_sidewalk_a` kerbs on T1 near towns; `fence_empire_a/b/c`; milestones (6) | `empire_bridge_*` modular, `emp_bridge_g`, `stone_bridge_wide` | `empire_house_shrine_a` at junctions, `empire_tower_a` at borders and passes |
| Vlandia | decal `road_mud_02`, `ground_road_mud_a_d` feel; cobbles only as `sidewalk_stone_a` edging at town approaches | `fence_a-h`, `barn_fence_*` along fields, `european_castle_wall_fence_a/b` near castles | `stone_bridge`, `european_castle_bridge_a_new`; `bd_village_bridge` on tracks | carts, hay carts, `puddles_*` |
| Battania | T6 paths; near towns `pict_floor_stone` look via `stone_bridge_battania` and stone edging | `battania_stonewall_part_*` | `stone_bridge_battania`, `bd_village_bridge` | `bd_battania_landmark_statue_*` as standing stones at forks and passes |
| Sturgia | dirt + corduroy over wet ground; winter roads | `fence_old_*`, `sturgia_grandbazaar_stone_fence_*` near towns | `bd_village_bridge`, `stone_bridge_battania` | `bd_sturgia_statue` at junctions; `log_pine_*` stacks |
| Nord | dirt over rock; corduroy in bogs; harbour boardwalk look at ports | `nord_stonewall_a`, `nord_stone_barricade` | `stone_bridge_battania` (used in Nord towns), `bd_village_bridge` | `nord_statue_a`, `nord_street_lamp_*` at harbours, `nord_tavern_set_a` inns |
| Aserai | T4 caravan routes; `floor_2_d` stone near towns (layer); hoofprints | `fence_adobe_a/b/c` near villages | `stone_bridge_wide` | `arabian_waterwell_a` oases, `module_aserai_caravanserai_*`, `tent_aserai_*`, `arabian_tower_tent_a` |
| Khuzait | T4 braided steppe tracks (`earth_steppe`) | none (open steppe); `khuzait_arena_fence_*` at camps | `stone_bridge_wide` (rare) | cairns (rock stand-ins), `khuzait_tent_a/b`, `khuzait_tower_tent_a`, `arabian_waterwell_a` |

### 5.4 Crossings

- **Bridges:** the 49 native bridge sites, using the map's bridge entity positions and orientation.
  - Each crossing of a "river" by a trunk road is forced to the nearest site within 1.5 km. Otherwise the river is a
    wall, as for campaign parties.
  - Bridge type by tier and culture: T1 Empire gets the `empire_bridge_*` modular set; T1/T2 elsewhere get
    `stone_bridge_wide` (+ `_extension` pieces to span), Battania/Nord/Sturgia get `stone_bridge_battania`; T3 gets
    `bd_village_bridge`.
  - The span is measured across the river face band. With no water (decision 1), it is a dry gully bridge, so it
    should wait for rivers.
- **Fords:** T3/T6 links may cross NonNavigableRiver faces where the band is ≤ 40 m wide (cost x8 instead of
  impassable). There is no native ford prefab, so a ford is composed from:
  - `pebbles_flow` painted across the bed;
  - `puddles_*` and `puddle_decal_a`;
  - flat rocks (`natural_rocks.xml` small rocks) as stepping stones.
  - Campaign parties can't use fords (NonNavigableRiver is a wall to them), so fords are for the player and for
    local walkers only.
- **Ferries:** Nord fjords and coastal gaps. The campaign uses sea travel for these (`_All` cache, 52 extra land+sea
  neighbour pairs). Ferries are a jetty pair (shipyard dock pieces from the port scenes) with a waiting boat prop. The
  crossing itself belongs to the naval workstream (Phase 3 of the gameplay plan). Mark them in the graph now; build
  them later.
- **Wet ground (corduroy):** cells within 150 m of River or NonNavigableRiver faces, or in concave lowland (negative
  Laplacian of the heights, mean slope < 3°, height < sea + 6 m), in Sturgia, Nord and western Vlandia.

### 5.5 Network generation (`roads.py` v2)

**Nodes.**
- Each settlement's road end: just outside its gate (`gate_world`, as today).
- Each port scene's land side.
- Bridge sites, as both ends of the deck.
- Later, hideout approaches.
- Junctions are created where routes merge or split.

**Links, in this order:**
1. T1 and T2 trunk: the 258 native neighbour pairs from the distance cache, read with the format in 2.1. Order by
   tier, then by path length, shortest first.
2. Harbour approaches: the town and its port.
3. T3: village to bound settlement (307).
4. Optional village loops: for each village, a link to the nearest other village or town of the same culture
   within 1.5 km, if the route is under 1.6x the graph distance already there. At most 1 per village, about 20 % of
   them. These are the real-world "back lanes".

**Cost field.** One 16 m grid over the land, plus a 100 m copy for the coarse pass:
- **Ground:** Plain 1.0, Steppe 1.0, Desert 1.15, Forest 1.4 (1.15 for T6), RuralArea 0.95 near villages (field
  edges).
- **Campaign walls:**
  - Mountain faces x6 (soft); a link is flagged T5 if its path uses them.
  - River and NonNavigableRiver are impassable, except bridge decks (open) and ford candidates (x8, T3/T6 only).
  - Sea, and anything below the sea + 0.5 m, is impassable.
- **Settlements:** footprints are impassable, with a 60 m funnel opened at the gate. That fixes today's blocked end
  cells.
- **Directional grade.** For a step of length l with rise dh, g = |dh|/l and the cost is
  `l · c_ground · (1 + 4·(g/g_max)^4)`, impassable above 2·g_max. g_max is per tier (5.2).
  - Use a 16-neighbour stencil (the 8 plus knight moves) so gentle diagonals exist.
  - This is what makes **switchbacks** appear on their own: a road climbing a 20 % face zigzags at about 10 %.
- **Border:** where the nearest-settlement culture changes along a step, x1.3, except on native cross-culture
  neighbour links.
- **Wetness:** x1.2 for T1/T2, which keeps highways on the drier valley sides.
- **Reuse:** cells already on a road of the same or higher tier cost x0.6 (measured: 1,449 km becomes 650 km).
  Lower-tier links reuse higher-tier roads; the reverse doesn't happen.

**Routing in two passes**, because Python A* on a 16 m grid of the whole map (3,250²) is too slow:
1. A coarse A* at 100 m, measured at 8 s for all 565 links.
2. A fine A* at 16 m inside a 500 m-wide corridor around the coarse path, so each search covers a few hundred
   thousand cells.

**Graph assembly.**
- Mark the cells each route uses, with the tier and route id.
- Where two routes share consecutive cells, they become one segment at the higher tier. Split polylines at the merge
  and split points, which become junctions.
- **No parallel duplicates.** If two segments run within 40 m of each other for over 200 m without sharing cells (a
  grid artefact), reroute the lower-tier one with reuse x0.3 so it snaps on, or drop it if the graph distance rises by
  less than 15 %.
- **Junction clean-up:** merge junctions closer than 30 m, and make T-junctions meet at 60-90° by moving the joining
  road's last 40 m.

**Shape.**
- Chaikin smoothing (3 rounds), then a curvature limit per tier (min radius in 5.2). Hairpins are allowed only on
  T5 and get a flat 12 m landing.
- Resample to 4 m.
- T6 adds a low-frequency meander (amplitude 3-8 m, wavelength 60-120 m) where the cost allows it.
- T4 splits into 2-4 braids: offsets of ±4-15 m drifting with noise, merging at wells and waystations.

**Profile.**
- Heights along the road: smooth the terrain profile per tier (window T1 150 m, T2 80 m, T3 40 m), clamp to the grade
  limit by forward-backward passes, and clamp to max cut/fill.
- Write the profile into the height grid over the worked corridor:
  - full weight on the carriageway;
  - a cosine fade to the corridor edge;
  - an extra 1.5x corridor of slope blending for T1/T2 embankments and cuts.
- At 12.7 m height spacing this mostly sets the grade and removes cross-slope; the crisp road bed comes from near
  surfaces. Cuts deeper than 1.5 m paint `rock` on the cut face, and T5 cuts get a retaining wall line (6) on the
  downhill side.

**Outputs.** They replace `native_roads_<scene>.tsv`; the old file is kept as a plain polyline export so
`AutoTestRoad` keeps working.
- **`native_road_graph_<scene>.tsv`:** one segment per line: `id, tier, culture, surface, flags (bridge, ford,
  corduroy, pass, braid k), from_node, to_node, polyline x,y,z`.
- **`native_road_nodes_<scene>.tsv`:** nodes, with kind (gate, junction, bridge, port, waystation) and the signpost
  destinations (7.4).
- **`road_tier_<scene>.png`:** the tier raster in **map coordinates** at 0.5 map units (25 m), for the campaign-side
  lookups in section 7.
- **`native_road_props_<scene>.tsv`:** the dressing (section 6), placed by the builder so it's deterministic.

### 5.6 Terrain painting and the slice budget

- **Roles.** `road` (slot 7) stays. Add **`road_paved`** (`ground_roads_c_d`, the Empire `roman_road`, physics
  `stone`) by merging `nord_rock` into `rock`, which frees slot 2. `NATIVE_GROUND_DESIGN.md` section 6 already lists
  that merge. The other surfaces reuse existing roles: T4 uses `pebbles_flow` or `earth_steppe`, wet uses
  `base_soil`, T5 cut faces use `rock`.
- **Weights at 6.4 m texels** (weight level 9):
  - T1 core 1.0 over its 5 m plus margins at 0.6;
  - T2 0.8;
  - T3 0.5 with noise thinning, so tracks look trodden, not painted;
  - T4 braids 0.4-0.6 per braid;
  - T6 0.4.
  - Flora roles are cut to 0 on the carriageway and 30 % on the margins. Trees are cleared to 4 m (T6) to 8 m
    (T1/T2) from the edge.
- **Slices.**
  - The build uses about 1,644 slices, against a budget of 1,900 and the D3D11 hard cap of 2,048.
  - The road role is already present in most land nodes.
  - `road_paved` adds 1 slice per node with T1: the Empire spans about 7 x 6 nodes of 3.26 km, so ≤ 40 slices.
  - Corridor ground roles are mostly present already.
  - Expected total about 1,690. The allocator keeps road roles at top priority (a road must never fold into
    `base_soil`, which the current classifier does for mud, 4.1).
- **Seasons.** The copied layer XML carries the native seasonal variants; set the road layer's winter material to
  `snow_a_footprint_d` (as `winter_roads` in Sturgian towns).

## 6. Roadside dressing

Placed by the builder (deterministic, `native_road_props_<scene>.tsv`) and streamed with the road cells.

**Stand-ins for missing natives (all to be checked in game):**
- **Milestone:** `empire_obelisk_a` at 0.18 scale (about a 1.2 m stone).
- **Waystone or cairn:** a small rock from `natural_rocks.xml`, or `bd_battania_landmark_statue_*` at reduced scale
  in Battania.
- **Signpost:** a post (a `fence_old_*` upright or a `log_pine_*` piece) carrying 1-3 `shop_sign_*` boards turned
  towards the branches, assembled as one prefab-like group at runtime.
- **Field watchtower:**
  - `empire_tower_a` (Empire);
  - `arabian_tower_tent_a` (Aserai);
  - `khuzait_tower_tent_a` (Khuzait);
  - for Vlandia, Sturgia, Battania and Nord, a castle wall tower piece from that culture's castle prefab file (the
    survey's next step).

**Placement rules and density** (per km of road, by tier; network about 650 km):

| item | rule | T1 | T2 | T3 | T4 | T5 | T6 | whole map |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| milestone (Empire) | every 1,480 m (a Roman mile), alternating sides, facing the road | 0.68 | - | - | - | - | - | about 130 |
| cairn or waystone | every 0.8-1.5 km where there's no tree cover; every hairpin on T5 | - | 0.2 | - | 0.9 | 1.5 | - | about 250 |
| signpost | every junction of 3+ roads at T3 or above, and every gate end | junctions | | | | | | about 450 |
| shrine / statue | 1 in 3 junctions of T2+; every col (T5 high point) | | | | | | | about 120 |
| well / trough | T4 every 4-6 km (oasis: well + palms from the map's acacia areas + `tent_aserai_*`); T1/T2 links > 4 km at mid-way | | | | | | | about 60 |
| waystation / caravanserai / inn | links > 5 km (only 10 % of trunk links): Aserai `module_aserai_caravanserai_*`, Nord `nord_tavern_set_a`, elsewhere a culture village house + `sign_tavern` + trough | | | | | | | about 25 |
| watchtower | top of each T5 pass and each cross-border T1/T2 within 500 m of the border | | | | | | | about 40 |
| fences / walls | T3 through RuralArea or within 400 m of a village: 30-60 % of both sides; stone walls on T5 downhill | | | 0.5 km | | 0.3 km | | about 120 km of fence |
| carts / wrecks | carts at village ends; `bd_cartbroken_*` at ambush sites (7.3) | 0.3 | 0.5 | 0.5 | 0.2 | 0.3 | 0.3 | about 280 |
| ruts, puddles, hoofprints | surface dressing, not props: see the runtime budget below | | | | | | | streamed |

Totals: about 1,300 placed props plus about 120 km of fence pieces. Fence pieces are 3-4 m, so about 35,000 pieces;
they're batched as multi-mesh chunks (8).

## 7. Gameplay hooks

All are behind `battle_settings.txt` switches (`roads_speed`, `roads_ai`, `roads_bandits`, `roads_patrols`), off
until their test passes, as with `pacing=1`.

### 7.1 Travel speed

- **Campaign parties.** A Harmony postfix on `DefaultPartySpeedCalculatingModel.CalculateFinalSpeed`. Check that
  `NavalDLCPartySpeedCalculationModel` wraps it, or patch both.
  - It looks up the party's map position in `road_tier_<scene>.png`: an array in memory, 2,080², 4 MB.
  - Bonus: T1 +20 %, T2 +12 %, T3/T6 +6 %, T4 +4 % (named "Road" in the tooltip).
  - On a road, the forest -20 % is cancelled.
  - The pacing model (GAMEPLAY_PLAN Phase 1 item 9) keeps native campaign-day rates. Party speed rises only on roads,
    so expect +5-15 % km per day for parties that use them (decision 2).
- **The player.** The main party's position follows the player's agent, so the campaign bonus doesn't apply to it.
  Make roads matter physically instead:
  - Off road, a mounted agent's maximum speed is capped at 85 % in forest or on slopes over 15°
    (`Agent.SetMaximumSpeedLimit`).
  - On roads there is no cap.
  - The escort column (`EscortColumn`) follows the road when the player is on one, so a 200-man party stays a tidy
    column instead of spreading over hillsides.

### 7.2 AI parties on the roads (visible use)

The walkers follow campaign positions (`LivingWorld.cs` around line 485: each agent heads for a slot behind the
party's campaign position). So the reliable way to see parties on roads is to **make the campaign path follow the
roads**:
- A Harmony postfix on the private `MobileParty.ComputePath(CampaignVec2, NavigationType, bool)`. For land parties,
  when both the party and the target are within 1.5 km of the road graph:
  1. Run Dijkstra on the road graph: about 1,000 nodes in C#, under 1 ms.
  2. Use the road route if its time (with the bonus) is ≤ the native path's time x 1.15.
  3. Replace `Path.PathPoints`/`Size` with the gate → road → gate corners. Douglas-Peucker in map units, ≤ 120
     corners; `NavigationPath` holds 128.
  4. Validate every corner with `MapSceneWrapper.GetFaceIndex` and keep the native path if any is invalid. Corners
     are valid by construction, since roads are routed on the walkable mask.
- **Fleeing and chasing parties keep the native path** (`!IsFleeing()` is already passed in).
- **Caravans and villagers** then ride the trade roads and village tracks. Lords' armies use roads when they're not
  much longer.
- **Without the patch** (decision 2a), walkers stay near roads only where the native path happens to run along them.

### 7.3 Bandits and ambushes

- **Ambush sites** (builder, in `native_road_nodes`): T2-T6 cells where the road passes within 30 m of forest or a
  bank over 3 m high, at least 1.5 km from any settlement and within 6 km of a hideout of the matching type. Forest
  bandits get forest sites, mountain bandits passes, desert/steppe bandits T4 routes, sea raiders coastal roads.
  About 5-8 per hideout cluster.
- **Patrol points.** A Harmony postfix on `AiLandBanditPatrollingBehavior.AiHourlyTick` moves the patrol centre to the
  nearest ambush site within the native radius, so bandit parties loiter beside roads.
- **The ambush itself.** When the player (or a caravan) passes an ambush site with a bandit party within 300 m, start
  the encounter in place (`OpenWorldBattles`), with the bandits' agents placed at the cover edge. Dressing at the
  site: `bd_cartbroken_*`, scattered `crate_*`/`bd_barrel_*`, a cold `fire_stones_bonfire`.
- **Built 2026-10-17 (code only: compiled, not yet run; branch `claude/ambushes`, battle_settings `ambushes`, off by
  default; test `play:ambushes`).** In `src/Gameplay/Ambush/`:
  - **`AmbushSites`:** found at the world's start from `native_road_graph_<scene>.tsv` and the scene terrain, until the
    builder writes them. Road points every 50 m that are:
    - 1.5 km clear of towns, castles and villages;
    - within 6 km of a hideout;
    - below a bank of at least 3 m within 20-40 m, or at a 35-degree bend.

    The best 8 per hideout, at least 1 km apart. Forest isn't scored yet: trees far from the player are only the
    near tier's.
  - **`AmbushPatches`:** postfix on `AiLandBanditPatrollingBehavior.AiHourlyTick`. Roaming bandits get a
    `PatrolAroundPoint` around one of their hideout's sites, scored 0.3 (native's hideout patrol: at most 0.25).
  - **`Ambushes`:** a bandit party within 400 m of a site with the player within 900 m is parked there.
    - `SetMoveGoToPoint`, then hold and `SetDoNotMakeNewDecisions`. Released after 12 h or when the player is gone.
    - Its walkers crouch at the cover edge with `NoAttack`, and `PartyPresence` leaves them where they are.
    - The player within 30 m springs it: `StartPartyEncounter`, talk skipped, the player's party disorganized, the
      surprise shock.
    - If spotted first by the player, the column or the scouts (`Detection`), a warning comes and the surprise is lost.
  - **The player's ambush:** the ambush key (`ambush_key`, O) has the column take cover facing the road, crouched,
    with a concealment grade from the kill zone 40 m ahead.
    - It springs when a party at war walks within 35 m, on the key, or (with no surprise) when the target spots the men.
    - The target is disorganized, then shocked: morale -30 + 3 x tier near the contact, 10% of tier-1 men panic, and a
      1-6 s staggered reaction. The fight is in place.
  - **Sites are dressed** within 450 m of the player.
  - **Not yet:**
    - forest density in sites and detection, beyond ray casts that hit trees;
    - lords' ambushes;
    - off-screen ambushes with a simulation edge;
    - saving a party's waiting state (a load releases it);
    - triggers placed on the ground or at crossings;
    - horses led away for a mounted ambush.

### 7.4 Signposts and navigation

- Each signpost node carries up to 3 branches: `direction → settlement id, road km`. The next fortification along each
  branch comes from the graph's shortest paths.
- **In world:** look at a signpost to get an `InteractionHub` prompt ("Read: Ortysia 2.4 km, Lycaron 3.1 km").
- **The planned navigation UI** uses the same graph: pick a destination and a compass ribbon follows the road
  network, junction by junction. The graph file is the only data it needs.

### 7.5 Patrols

Native patrol parties (`PatrolPartiesCampaignBehavior`, from the Guard House building) patrol around their
settlement. A postfix on its patrol-point choice picks points on T1/T2 roads within the native radius. With 7.2 they
walk the roads between those points, and they meet bandits loitering at ambush sites natively.

### 7.6 Roads and Paths building

- The builder lays each fortification's village tracks by its campaign-start level:
  - 0: T3 ruts;
  - 1: T3 + ditches/fences;
  - 2: T3 laid as gravel (`pebbles_flow` margins), 3.5 m;
  - 3: the last 400 m paved (Empire) or cobble-edged.
- **At runtime:** when the level changes (`CampaignEvents.OnBuildingLevelChangedEvent`), the road props and surfaces of
  those tracks switch tier (streamed dressing only; the terrain stays as built). The speed lookup reads the live
  level.
- This turns a native building with only abstract effects into something visible.

## 8. Performance and memory

| item | today | design | budget |
|---|---|---|---|
| network | 532 km, 354 polylines | about 650 km in about 900 segments | - |
| near surface | 2 `floor_dirt` entities every 3 m: about 355 k over the map; 1,300-2,700 live within 600 m | **chunked**: one entity per 32 m of road carrying 8-24 meshes or decals (`GameEntity.AddMultiMesh` repeatedly, or one decal per chunk via the road decal API, spike R3a) | ≤ 200 live road entities, ≤ 6,000 live meshes; 150 placements/frame as now |
| props | none | about 1,300 placed + fence chunks, same 256 m cells | ≤ 250 live props within 600 m; watchtowers and bridges shown from 1.5 km (far set) |
| bridges | none | 49 sites, ≤ 6 pieces each | baked into the scene: they need collision and navmesh, so stream them as settlement-like groups (`NativeSettlementLoader` ShowRadius) |
| terrain slices | about 1,644 | about 1,690 (`road_paved` ≤ +40) | 1,900 target, 2,048 hard |
| campaign lookup | - | `road_tier` raster 2,080² bytes = 4 MB; road graph about 1,000 nodes | < 0.05 ms per speed query; ComputePath patch < 1 ms per call |
| build time | 60 min whole build | + about 5 min (coarse 8 s, fine corridors about 2-4 min, graph and props about 1 min) | - |

- **Navmesh.** Walking on roads needs nothing new: the world's grid navmesh covers the land. Bridges add their own
  navmesh faces (like settlement bridge prefabs, `cwe_b_*`). When rivers exist, the river channel faces under them
  must be cut.
- **Draw items.** The engine's per-frame draw-item pool (131,072 items, [[world-build-pitfalls]]) is already under
  pressure from settlements. Chunking roads into multi-mesh entities and capping live meshes at 6,000 keeps roads
  under 5 % of it.
- **Flora.** Clearing flora under the corridor helps grass costs slightly, and the near tier rebuilds as usual.

## 9. Decisions for the user

1. **Rivers.** The campaign's rivers are dry valleys in the world (2.2). That leaves the 49 native bridges and any
   fords with nothing to cross.
   - **(a)** Add rivers first, as their own engine workstream: carve channels along River and NonNavigableRiver faces
     using `river_triangles.bin` and the flowmap, plus water. Roads then get real bridges and fords.
   - **(b) Recommended.** Build roads now with crossings **fixed at the native bridge sites**, so nothing reroutes
     later. Show bridges only where the terrain already has a gully, and add the rest when rivers arrive.
2. **How much roads change the campaign.**
   - **(a) Native-faithful.** Roads are scenery. No speed change and no AI routing: campaign travel times stay
     exactly native. Walkers are on roads only where the native path happens to follow one, often 100-500 m off.
   - **(b) Recommended: gameplay roads.** Parties get the road speed bonus (7.1) and the ComputePath road routing
     (7.2), so you see caravans, villagers and armies on the roads, and roads matter for travel and ambushes. Travel
     on roads is faster than native: about +5-15 % km a day on the busy routes. The bonuses are switches in
     `battle_settings.txt`.

## 10. Phases

Effort is Claude working time; game time for each test is extra (one game at a time, 10-20 min per run).

| phase | work | files | effort |
|---|---|---|---|
| **R0 data** | Readers for the distance cache (neighbour pairs, path lengths), bridge entities and UnderBridge decks (positions, orientation), and the full TerrainType raster (add 22-25 to `native_ground.TERRAIN`); export a map-coordinate mask | new `tools/world/road_data.py`; `native_ground.py` (enum) | 0.5 day |
| **R1 network** | Tiered links; cost field with directional grade and the 16-neighbour stencil; coarse + corridor A*; reuse and merging; parallel and junction clean-up; smoothing, braids, meanders; per-tier profile; graph, node and tier-raster outputs; a preview PNG per culture | `roads.py` (rewrite, keeping `build()`'s signature for `build_native_scene.py`); new `road_graph.py` | 2 days |
| **R2 terrain** | `road_paved` role (fold `nord_rock`), per-tier weights, flora clearing, winter variant, road roles first in the slice allocator; one whole-map build | `native_ground.py`, `ground_layers.py`, `build_native_scene.py` | 1 day + 1 build (60 min) + 1 in-game look |
| **R3a spike: road decals** | `Decal.CreateDecal` + `road_01`/`road_mud_02` + `OverrideRoadBoundaryP0/P1` on a 32 m chunk; does it draw, conform and batch? Fallback: mesh chunks | `RoadStreamer.cs` (test path), `AutoTestRoad.cs` | 0.5 day + 2 runs |
| **R3b runtime surfaces** | RoadStreamer v2: reads the graph; per-tier and per-culture chunk recipes (paving, kerbs, ruts, puddles, corduroy, braids, snow); multi-mesh chunks; live caps | `RoadStreamer.cs` | 1.5 days |
| **R4 crossings** | Bridges at native sites (type by tier and culture, span pieces, navmesh); fords and ferries marked; depends on decision 1 | `roads.py`, `build_native_scene.py` (bake like settlement bridges), `NativeSettlementLoader.cs` | 1.5 days (bridges over gullies only); rivers are a separate workstream |
| **R5 dressing** | Prop catalogue per culture (section 6, with stand-ins verified in game), deterministic placement, streaming with the road cells, far set for towers and bridges | `road_props.py` (new), `RoadStreamer.cs` | 1.5 days |
| **R6a speed** | Speed postfix, the tier raster in C#, the off-road mount cap, escort column on roads | `src/Gameplay/Roads/RoadSpeed.cs` (new), `GameplayPatches.cs` registration | 0.5 day |
| **R6b AI routing** | ComputePath postfix, road-graph Dijkstra, corner validation, fallbacks | `src/Gameplay/Roads/RoadRouting.cs` | 1.5 days |
| **R6c bandits and patrols** | Ambush sites, patrol-point postfixes, in-place ambush encounter | `src/Gameplay/Roads/RoadAmbush.cs`, `OpenWorldBattles.cs` hook | 1 day |
| **R6d signposts and building** | Signpost prompt via `InteractionHub`; Roads and Paths level hook | `src/Gameplay/Roads/Signposts.cs` | 0.5 day |
| **R7 tests** | Below | `world_check.py`, `AutoTestRoad.cs`, `Gameplay/Tests` | 1 day |

Total about 12-13 days. Order: R0 → R1 → R2 → R3a → R3b → R7 (offline and ride) → R5 → R6a/b → R6c/d → R4 (after
decision 1).

### Tests

- **`world_check.py roads` (offline, gate before any game run):**
  - every settlement is connected; every neighbour pair has a road route ≤ 1.6x its native path length;
  - no segment over campaign River faces except at bridge sites;
  - per-tier grade histogram within limits;
  - no parallel duplicates (the 40 m / 200 m rule);
  - slice count ≤ 1,900;
  - km per tier and culture against section 3 (±20 %);
  - a PNG of the network over the map.
- **`roadview` (exists):** extend it to sample 3 points per tier and culture and record screenshots, the ground
  offset of the surface and navmesh presence.
- **`rideroad:<from>,<to>[,laps]` soak (new, extends `AutoTestNative`'s ride):**
  - the agent rides the graph's route between two settlements at 10 m/s;
  - it logs frame times, road entities and meshes live, RoadStreamer placements per frame, props live, private
    memory per lap, and surface misses (a chunk with no ground under it);
  - and takes screenshots at junctions, bridges and passes.
  - Pass: no frame over 50 ms from roads, live caps held, memory flat across laps (± 0.2 GB).
  - Two standard routes: Empire T1 (town_EN1 to its farthest Empire neighbour) and an Aserai caravan route.
- **`play:roads` (gameplay harness):**
  - 50 moving land parties over 20 s: share of time on a road (target ≥ 60 % for caravans and villagers);
  - speed on and off road against the model;
  - ComputePath fallbacks counted;
  - a bandit at an ambush site starts an encounter;
  - a signpost prompt lists the right destinations.

## 11. Risks

- **Decal API at runtime (R3a).** If road decals can't be created or batched from managed code, chunks fall back to
  meshes: `floor_dirt_*`, paving and corduroy logs. Those are tilted per piece and can float on bends, so keep the
  pieces ≤ 4 m.
- **The 12.7 m height grid.** Road beds can't be sharper than the grid. Cuts read as soft dips; meshes and decals
  carry the crisp edge. Finer heights near the player (TerrainLod promotion) would need road-shaped fine heights from
  the builder: out of scope.
- **Stand-in props** (milestones, signposts, towers) may look wrong at scale. Each gets an in-game look before it's
  placed map-wide.
- **ComputePath patch.** It runs for every party, so it must be cheap and must fall back silently. Saves keep the
  native `NavigationPath` serialization (the corners are plain `Vec2`s).
- **Village tracks over campaign Mountain** (5 villages) are walkable in the world, but campaign villagers can't use
  them. Their walkers keep the native path.

## Appendix: scratch scripts (session scratchpad, `roads/` and root)

- `roads/stats.py`: settlement and terrain statistics; today's roads over terrain.
- `roads/ub.py`, `ub2.py`: UnderBridge sites and the deck faces stacked over them.
- `roads/cache.py`: distance-cache reader (neighbour pairs, path lengths). Writes `neighbours.json`.
- `roads/cover.py`: today's roads against the neighbour graph (components, isolated settlements).
- `roads/rivers.py`: whole-map heights under campaign face types (writes `T_12m.npy`).
- `roads/route_sim.py`, `percult.py`: the routing experiment and per-culture figures.
- `navaldecomp/`: NavalDLC.dll decompiled (`NavalPartyNavigationModel`, `NavalDLCPartySpeedCalculationModel`).
- Root: `layers.json`, `ents.json`, `prefabdefs.json` (asset survey); `xs.py`, `dec.py`, `nm*.py`, `dc.py` (map
  scene, decals, navmesh and distance-cache surveys).

## Implementation status (2026-10-15): R0-R2

- **R0** `tools/world/road_data.py`: distance cache (258 neighbour pairs, median path 2.87 km), the War Sails
  settlement table (bound villages, ports, cultures), 99 hideouts, the campaign terrain raster at any resolution
  (cached), 48 bridge sites (map bridge entities, parent frames applied, 100 m clusters).
- **R1** `tools/world/roads.py` (rewrite; `build()` keeps its place in `build_native_scene.py`, now with the module
  paths): links, cost field, coarse + corridor A*, merging into one graph, Chaikin + 4 m resampling, per-tier laying
  and the four outputs, as in 5.5. Differences from the design:
  - grades are measured on heights smoothed over a 3x3 window (~38 m): cell-to-cell micro relief on plain land already
    reaches a highway's 8 %, and routing on raw heights made roads wind (1.58x straight);
  - the world's land wins over the campaign's sea and lakes (coastal settlements stand on their scenes' own ground);
    with `--road-coast-aware` (D149, 12-01; held until its plan gate), not on campaign sea outside the settlements' own
    ground: rivers.coast_fix lowers that to the sea - 1.5 m after the roads, so a road routed on a ring's lifted edge ended
    under the sea (village_V6_3's track, 380 m to its south gate in vc11 and vc13, 405 m in the vc14 plan);
  - a link whose only route crosses water is a **ferry** (recorded, not laid): 12 port scenes stand offshore on their
    own patch of land at the War Sails port positions, plus 5 island villages and one castle-town pair;
  - border (x1.3 within 120 m of a culture border, by nearest fortification, except native cross-border links) and
    wetness (x1.2 within 150 m of campaign rivers, T1/T2) are in;
  - not yet: village loops, the parallel-duplicate and junction clean-ups, T4 braids, T6 meanders, curvature limits
    (R1 follow-ups; braids and meanders belong with the near surfaces, R3).
- **R2** `native_ground.py`: `road_paved` (`empire_town_a` `roman_road`, `ground_roads_c_d`) in `nord_rock`'s slot
  (`nord_rock` folds into `rock`); per-tier strips (T1 paved 5 m core in gravel margins, T2 4 m road, T3 thinned
  tracks, caravan routes on `pebbles` / `earth_steppe`); flora off the carriageway, trees cleared to 5.5-11.5 m from
  the centre line; road roles always kept by the slice allocator; in winter both road roles take the towns'
  trodden-snow textures (`snow_a_footprint_d`, from `battania_castle_a`'s `snow_printx` layer).
- **User decisions (2026-10-15):** crossings fixed at the native bridge sites, bridges come with rivers; parties get the
  road speed bonus and follow roads behind a switch (R6).

**Offline run** (cwe_naval_full layout and built heights, `roads.build` as the builder calls it):

| measure | value |
|---|---|
| links routed | 576 of 594 (84 T1, 190 T2, 302 T3); 18 ferries |
| settlements connected | 452 of 469 (the 17 others are offshore ports and island villages) |
| network | 943 km in 1,178 segments: T1 232 km, T2 410 km, T3 301 km |
| route / native path (trunk) | median 1.36x, p90 2.04x |
| grade over 40 m (laid) | T1 p90 5.3 %, T2 7.8 %, T3 13.1 % (p99 12.6 / 17.9 / 29.1 %) |
| crossings | 50 links over bridge decks, 2 fords, 21 passes, 99 caravan routes |
| time | 4-10 min (routing and laying) |

