# Native-like ground for the open world: survey and design

Status: 2026-10-13. Sections 1-5 are the survey and design. They are implemented in `native_ground.py`, `ground_stats.py`
and `build_native_scene.py --ground native` (the default with `--naval`). Section 6 lists where the implementation
differs from the design, and the measured results.

**Problem.** Outside the settlements, `build_native_scene.py` paints the countryside with the layers of its template,
battle_terrain_001. Its slot 0 layer `grass` carries `flora_grass_a_non_shadow` (density 25, the large 2.5 m
grass blade). Slot 0 grows its flora everywhere, whatever its weight (in-game note in
[[world-build-pitfalls]]). The result is the large grass blade over all land: beaches, rock and roads too, and
probably the shallow sea floor. A grassy coastal view costs 59 ms of GPU at foliage_quality 4 and 14 ms at quality 1.
The far-band cap (FloraPatch, commit 48b98a2) gave nothing, so the cost is the near-field grass.

**The two root causes found here:**
1. **Slot 0 carries grass.** battle_terrain_001 is the only one of the 40 native scenes surveyed whose slot 0 has
   flora meshes. In every other native scene, slot 0 is a flora-free base: soil, earth, desert floor or nord ground.
2. **The ground is computed at the height-grid spacing, not at the weight-map resolution.** For cwe_naval_world
   (16x16 nodes of 3256 m, heightmap_level 8 = 257 verts), `maps[...]` are 12.7 m grids. The writer then upsamples
   each node to weightmap level 10 (1025 px) with `Image.BOX`. Ground detail in the world is therefore 12.7 m. Native
   scenes paint at 0.78-1.56 m, and their grass/bare patches are 12-125 m wide (median about 30 m). A 12.7 m grid
   cannot carry them. "Same level of detail" needs per-node painting at 1025 px, which is 3.2 m on 3256 m nodes or
   2.3 m on 2.4 km nodes.

## 1. How native battle scenes compose their ground

The survey script is
`C:\Users\tjgg2\AppData\Local\Temp\claude\C--Users-tjgg2-Openworldbannerlord\179718f5-8696-4a6f-8c0d-ee736ec145fe\scratchpad\native_ground_stats.py`.
It is read-only and uses `ground_layers.scene_ground` with its cache redirected to the scratchpad. It reads each
scene's `<layers>` (summer variant, `is_flora_layer`, meshes with density and colony settings) and the WGHT weight
maps. It assembles them with the orientation fitted against the harvested heights and restricts the stats to the
playable area (the bounding box of the scene navmesh). Mesh costs come from `flora_kinds.xml` in Native, SandBoxCore
and NavalDLC: `view_distance`, and the summer variations' `density_multiplier` and `bb_radius`.

Raw output: scratchpad `survey.txt` and `native_ground_stats.json`. Aggregation: `agg.py`. Map shares: `scene_map.py`.

### How a native scene is built

- **Layers.** Scenes have 6-14 layers. Of these, 5-9 textured ground layers are in use, plus 0-3 flora layers. A flora
  layer has `is_flora_layer="true"` and usually the `editor_grid_8` texture. It is a flora mask painted independently
  of the ground textures.
- **Slot 0** is a flora-free base material in 39 of 40 scenes. The exception is battle_terrain_001, our template.
- **Flora placement** follows one of two patterns. Either it rides on a textured grass layer (`Grass`, `fora`,
  `grass` in 085, 021, 029, 011, nord_e, biome_022, 044), or it sits on a separate flora layer (`3d_grass`,
  `flora_layer_grass_*`, `ground_flora` in 020, 030, 031, p, nord_f/g/h/k, 092).
- **Typical layers:**
  - a grass texture (ground_grass_b/c/d, ground_grass_soil_a): 25-85 % coverage;
  - soil, earth or ground2: 10-35 %;
  - a "flow" layer (soil or pebbles along drainage): 6-40 %;
  - rock or cliff: 3-25 %;
  - gravel, sand or beach: a few %;
  - road or mud: under 6 %.
- **Large grass (flora_grass_a/b, bb 2.5 m)** appears only in green Plain scenes and three Nord ones. Everywhere else
  the grass is `flora_dry_plant_f` (bb 1.2 m, `is_grass`), at density 30-85, with dry plants i, j, m, b and small
  rocks.
- **Colonies** (`colony_radius` 2-200, `colony_threshold` 0.05-0.6) cluster flora further inside the painted areas.
- **Weights are nearly binary.** For the flora-bearing layers, coverage above 0.5 is close to the mean coverage.
  Artists paint crisp patches rather than mid-grey washes.

### Per-scene numbers (playable area)

How to read the columns:
- **share** is the fraction of the War Sails map's battle-index cells that belong to the scene (open sea is 32 %).
- **big** is the density of the large-blade grass, weighted by coverage.
- **small** is the same for all short-view flora (view distance up to 300 m: grass, dry plants, flowers, small rocks).
- **overdraw** is density x bb_radius², a proxy for screen area.
- **dense / bare** are the shares of the area whose small-flora density is above 20 or below 5.
- **patch** is the width of the dense patches (4 x area / boundary).

| scene | terrain | share % | big | small | overdraw | dense % | bare % | patch m |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| battle_terrain_biome_085 | Plain | 5.63 | 20.5 | 58.8 | 174 | 75 | 4 | 27 |
| nord_battle_terrain_f | Plain (Nord) | 5.52 | 0 | 40.3 | 55 | 72 | 17 | 13 |
| battle_terrain_012 | Steppe | 3.94 | 0 | 64.7 | 83 | 71 | 16 | 12 |
| nord_battle_terrain_g | Plain (Nord) | 3.89 | 27.7 | 74.0 | 230 | 88 | 5 | 26 |
| battle_terrain_biome_089 | Steppe | 3.25 | 0 | 32.9 | 31 | 37 | 42 | 31 |
| battle_terrain_022 | Desert | 2.84 | 0 | 19.0 | 15 | 22 | 71 | 3 |
| nord_battle_terrain_h | Plain (Nord) | 2.55 | 0 | 50.5 | 72 | 49 | 44 | 13 |
| battle_terrain_020 | Plain, water/mountain | 2.53 | 31.5 | 54.1 | 214 | 76 | 22 | 112 |
| battle_terrain_029 | Plain, water | 2.15 | 33.4 | 60.2 | 218 | 69 | 25 | 18 |
| battle_terrain_biome_044 | Steppe | 2.07 | 0 | 40.6 | 59 | 71 | 25 | 75 |
| battle_terrain_031 | Plain, canyon | 1.82 | 52.0 | 78.9 | 340 | 94 | 4 | 48 |
| battle_terrain_001 (template) | Plain, forest high | 1.59 | 54.2 | 115.0 | 374 | 88 | 2 | 80 |
| nord_battle_terrain_e | Plain (Nord) | 1.23 | 0 | 108.6 | 148 | 76 | 17 | 32 |
| battle_terrain_021 | Plain, water | 1.13 | 33.7 | 62.5 | 221 | 60 | 37 | 26 |
| nord_battle_terrain_k | Plain (Nord) | 1.08 | 22.6 | 61.7 | 192 | 84 | 9 | 40 |
| battle_terrain_biome_022 | Plain | 1.04 | 22.4 | 73.4 | 169 | 86 | 10 | 44 |
| nord_battle_terrain_r | Plain (Nord) | 1.00 | 0.6 | 3.9 | 7 | 1 | 78 | - |
| battle_terrain_p | Plain, water | 0.94 | 31.8 | 31.8 | 195 | 61 | 35 | 27 |
| battle_terrain_L | Plain | 0.94 | 15.1 | 85.6 | 162 | 79 | 13 | 62 |
| battle_terrain_030 | Plain, river | 0.81 | 29.1 | 40.3 | 193 | 64 | 30 | 21 |
| battle_terrain_a | Plain | 0.72 | 23.2 | 34.8 | 150 | 55 | 38 | 15 |
| battle_terrain_biome_083 | Steppe | 0.69 | 0 | 27.3 | 49 | 50 | 39 | 30 |
| battle_terrain_011 | Plain, river | 0.68 | 31.7 | 54.3 | 205 | 58 | 39 | 46 |
| battle_terrain_d | Desert | 0.66 | 0 | 0.8 | 1 | 1 | 99 | - |
| battle_terrain_biome_094 | Steppe | 0.62 | 0 | 109.9 | 124 | 89 | 8 | 125 |
| battle_terrain_014 | Steppe | 0.60 | 0 | 35.9 | 53 | 59 | 28 | 7 |
| battle_terrain_biome_144 | Plain | 0.56 | 17.0 | 63.9 | 175 | 66 | 22 | 30 |
| battle_terrain_biome_067 | Desert | 0.49 | 0 | 19.0 | 15 | 22 | 71 | 3 |
| battle_terrain_003 | Plain | 0.41 | 70.4 | 159.0 | 495 | 96 | 2 | 124 |
| battle_terrain_004 | Plain, forest high | 0.34 | 42.8 | 112.4 | 318 | 77 | 20 | 30 |
| battle_terrain_009 / _g | Desert | 0.41 | 0 | 0 | 0 | 0 | 100 | - |
| battle_terrain_biome_087b / 093b / 092 / 046 | Swamp | 0.74 | 0 | 44-124 | 55-150 | 59-78 | 10-26 | 33-235 |
| nord_battle_terrain_n | Plain (Nord) | 0.65 | 42.6 | 95.3 | 281 | 71 | 23 | 14 |
| battle_terrain_coastal_01 / _07 / caspian_sea_02 | naval coast | - | 0 | 0 | 0 | 0 | 100 | - |
| **current world** (slot 0 grass d25 + forest noise on about 14 %) | | | **32.2** | **43.0** | **206** | ~100 | ~0 | - |

**Weighted by map area** (the surveyed scenes cover 53.5 % of the map, about 77 % of the land), native ground has:
- **big blades 15.5** against 32 today: **-52 %**;
- **all small flora 55.8** against 43: **+30 %**, mostly cheap dry plants;
- **overdraw proxy 141** against 206: **-32 %**.

By group:

| group (map share) | overdraw | change | big blades |
|---|---:|---:|---|
| Nord, 7 scenes (15.9 %) | 123 | -40 % | -69 % |
| Green Plain, 15 scenes (21.3 %) | 224 | +9 % | |
| Steppe, 6 scenes (11.2 %) | 62 | -70 % | |
| Desert | about 15 | -93 % | |
| Beaches, rock, sea floor, roads | 0 | -100 % | |

The green Plain group is as heavy as today or slightly heavier. Native meadows are not cheaper than the current world,
they are only more varied.

Units are the engine's own density numbers, so only the ratios mean anything. Grass `view_distance` is 150 m for
every kind, so these per-area ratios stand for the instance count around the player.

## 2. Terrain type per map position: available data

| source | what it gives | resolution | offline? |
|---|---|---|---|
| `export_naval/battle_index.bin` (+ `_meta.txt`; written by TerrainExporter via `MBMapScene.GetBattleSceneIndexMap`) | byte 0 = battle scene index (to `map_indices` in SandBox and NavalDLC `sp_battle_scenes.xml`, with `terrain`, `forest_density` and `TerrainTypes`); byte 1 = patch coordinates inside that scene (x low nibble, y high nibble, /15) | 1024² over 1040 map units = about 51 m in the world | yes, already used by `build_stitched_world.py` (`regions_naval.tsv`, `battle_tiles_naval.tsv`) |
| `NavalDLC/SceneObj/Main_map/navmesh.bin` (NMG9, 20,848 faces) | `face['ints'][2]` = `TaleWorlds.Core.TerrainType`. Area shares: OpenSea 23.5 %, Plain 21.9, Mountain 18.4, CoastalSea 15.6, Forest 7.5, Desert 5.8, Steppe 5.0, River 1.4, RuralArea 0.5, NonNavigableRiver 0.3, UnderBridge 0.1 | faces of tens of map units | yes: `nmg.read(rnm.read(p), prefixed=False)`, verified |
| `NavalDLC/SceneObj/Main_map/flora.bin` (FLR2: u32 size, u32 count, then per record u32 len + name + u32 1 + 20 floats; position = floats 12-14 in map units) | the campaign map's 69,485 trees: map_spruce_mix 48,956 (north, y 385-904), worldmap_tree_beech_01 19,508 (centre), worldmap_tree_acacia_01 943 (south). 20 % of 500 m cells have trees, 10 % have 20 or more. **These are the map's forests and their species.** | point data | yes, parsed exactly (record end = file length) |
| `Main_map/terrain.bin` | WGHT is **empty** (the map's look is a virtual texture, `TileSets/WorldMap.gts`). MIDX = 4 x 4096² index images (about 12.7 m) with 4-5 values per season (17/53/3/34/70 in summer). This is probably a material or physics index. Not decoded; not needed. | 12.7 m | partially |
| `export_naval/terrain_ground.bin` | all zeros: the naval export was sampled (`ExportSampled`) | - | useless |

TerrainType enum values, from TaleWorlds.Core.dll by reflection: Plain 1, Desert 2, Snow 3, Forest 4, Steppe 5,
Fording 6, Mountain 7, Lake 8, Water 10, River 11, Canyon 13, RuralArea 14, Swamp 15, Dune 16, Bridge 17,
CoastalSea 18, OpenSea 19, Beach 20, Cliff 21, NonNavigableRiver 22, LandRestriction 23, SeaRestriction 24,
UnderBridge 25.

**Conclusion.** The battle index is the right primary key, because it names the very battle scene the game would load
at each spot, and therefore its exact ground recipe. Two layers go on top of it:
- the navmesh terrain types: Mountain gives a rocky recipe, Forest and RuralArea give forest and farm edges, River
  gives banks;
- the map tree raster from flora.bin: forests and their species, replacing today's sine-noise `forest`.

No new in-game export is needed.

## 3. Design

### 3.1 Engine budgets the design must fit

- **16 layer slots per scene** (WGHT has 16 slots per node; the masks are 16 bits). The palette is shared by the
  wilderness, settlements, roads and the sea floor. This is the tightest constraint.
- **Sum over nodes of used layers ≤ 2048** (one D3D11 texture array, [[terrain-scale-limits]]). All-sea nodes need
  only 1. The current cwe_naval_world (16x16) has 122 one-layer nodes and 134 with 3: 524 slices, well under the cap.
  Estimates for other grids, from the campaign heights (land share 54 %):
  - **16x16:** 61-122 all-sea nodes, so 9-13 layers per land node.
  - **22x22:** 129+ all-sea nodes, so **≥4-5 per land node, more if the allocation follows need**.
  - **32x32:** only 2-3 per land node.

  So spend slices per node by need, through an allocator, not with a flat `--max-layers`. Keep about 150 slices of
  margin; the budget target is 1900.
- **Weight-map resolution.** 1025 px per node. At 2.4 km nodes that is 2.3 m, against native 0.8-1.6 m. Native
  patches (12-125 m) survive; the finest flow lines soften. Painting must happen **at this resolution, per node**.
  A full-map array at 1025 px per node is 16k-22k² per layer, too big to hold.

### 3.2 Global palette: 16 slots by role, not by texture

Every native layer is classified into a role. The classifier uses its diffuse texture, `physics_material`, and its
meshes: big-blade grass, dry plants, trees, rocks. Each role gets one slot whose `<layer>` XML (all four seasons and
the meshes) is copied from a representative native scene. Slot order sets the compositing:

| slot | role | texture (source layer) | flora meshes (summer) |
|---|---|---|---|
| 0 | base_soil | ground_soil_a_d (biome_085 `default`) | **none** (slot 0 must stay flora-free) |
| 1 | rock | rock_cliff_b_d / rock_k_d | none |
| 2 | nord_rock | nord_terrain_rock_bc (nord_f `detailed_rock`) | none |
| 3 | pebbles_flow | ground_pebbles_a_d (biome_094 `flow`) | ground_rock d20 (bb 0.3) |
| 4 | sand | desert_floor_a / desert_floor_c_d | none |
| 5 | earth_steppe | desert_floor_b / ground_earth (012 `steppe`) | none |
| 6 | mud_wet | ground_mud_b_d (river banks, swamp) | brushwood d10 |
| 7 | road | yol (battle_terrain_018) | none |
| 8 | forest_floor | ground_forest_b_d | understory: flora_fern_a/b, flora_green_j, shrub (from battle_terrain_L `trees`) |
| 9 | trees_conifer (flora layer, editor_grid_8) | - | flora_tree_spruce_mix / pines (nord_n `tree`) |
| 10 | trees_broadleaf (flora layer) | - | tree_high__mix / beech / poplar (029 `tree`) |
| 11 | short_grass | ground_grass_b_d (nord_g `ground_grass`) | flora_dry_plant_f d40-50, dry_plant_i d15, nord_small_rock_01 d8 (Nord, Sturgia, swamp) |
| 12 | meadow_grass | ground_grass_c_d (021/011 `fora`) | flora_grass_a_non_shadow d40-55, grass_b d15, flora_plant__mix d20, flora_green__mix d30 (green Plain) |
| 13 | dry_grass | ground_drygrass_a_d / dry_grass (biome_083 `dryglass_blend`) | flora_dry_plant_f d45, dry_plant_b d20, dry_plant_j d15 (Steppe) |
| 14-15 | settlement extras | the two settlement textures with the most area not covered by a role above (today: ground2, nord_ground_02_bc or grass_stone) | none |

Flora-bearing roles (8, 11, 12, 13) sit above the flat ones. Their raw weight then equals their coverage, so the open
question of whether flora follows raw weight or coverage does not matter (see risks). The scene's
`layer_is_used_mask_winter` and seasonal variants come along with the copied XML.

Settlement grounds map onto the same palette: by texture first, then by role. The builder reports, per settlement,
the share of its own-ground area whose texture was substituted, so faithfulness regressions show up.

### 3.3 Recipes and painting per region (per node, at weight resolution)

For each node, at 1025² texels:

1. **Region key per texel.** Sample the battle index at 51 m. To keep borders from being straight cell edges,
   jitter the lookup position by fBm noise (amplitude 60-120 m, wavelength about 200 m). The result is a noisy
   region border without averaging.
2. **Native sample (primary).** Inside a region, sample that battle scene's **own weight maps**. This is the existing
   battle-tile machinery: `battle_tiles_naval.tsv` from `build_stitched_world --tiles`, rotated copies of the
   playable area 600 m apart. These tiles also supplied the relief, so the weights follow the hills they were painted
   for: flow in gullies, rock on cliffs. Two changes:
   - Map each native layer to its role, **including flora layers**. Scale its weight by
     `native_density / role_density` so the instance density matches the scene's. Clamp to [0, 1] and keep crisp
     masks: rescale by thinning a patch mask with noise, not by turning it into a grey wash.
   - **Pick the nearest tile, don't average.** Today's `exp(-12 d²/D²)` blend averages two patch patterns over about
     23 % of the land: a band about 70 m wide on every tile edge. The averaged weights are uniform mid-greys, the
     "mush" that is neither native patchy nor bare. Instead, choose per texel the tile with the largest
     `w_i · (1 + 0.6·n_i)`, where n_i is a per-tile noise field with about a 25 m wavelength. Then smooth only the
     non-flora ground roles over 2 texels to hide texture seams.

   The battle index's patch byte (x, y / 15) can choose which part of the scene a tile samples. That spreads the
   samples over the whole playable area and cuts visible repeats.
3. **Overlays**, applied in this order:
   - **Sea floor** (H < sea - 1): base_soil or rock only, flora 0. This removes underwater grass.
   - **Beach band** (0-3 m above the sea, or campaign CoastalSea faces within 150 m): pebbles in the north (Nord,
     Sturgia scenes), sand in the south. Flora 0, like the native coastal scenes (0 flora on beaches).
   - **Slope.** Rock as today (24-38° ramp). On Nord ground, nord_rock instead. Remove flora above 35°.
   - **Campaign Mountain faces:** shift towards rock and pebbles. Short_grass only, at density × 0.5.
   - **Forest** from the map tree raster. Splat the 69k map trees as Gaussians at the 50x scale (each map tree about
     25 m radius), smooth to about 150 m, and threshold with fBm (patch width 60-120 m) so forests have glades.
     Spruce goes to trees_conifer, beech to trees_broadleaf, acacia to sparse trees_broadleaf with dry_grass.
     forest_floor goes under it. Keep native tile tree layers too; take the max.
   - **Roads.** R from `roads.build`, resampled to weight resolution. It subtracts from every other role.
   - **Settlements.** As in `ground_layers.apply` (coverage blend over the blend ring), now at weight resolution and
     with roles.
4. **Fallback recipe** for regions whose scene has no harvested ground, or for gaps between tiles: synthesise from the
   group's stats.
   - Two-octave value noise at the group's patch width: 30 m Plain, 15 m Nord, 12 m Steppe. Threshold it to the
     group's dense-area target: 75 % Plain, 70 % Nord, 55 % Steppe, 10-20 % Desert edge.
   - Bias the threshold by concavity (the Laplacian of H): flow roles in hollows, grass on flats.
   - Ground coverage targets: grass texture 35-65 %, soil 15-30 %, flow 6-20 %, rock 3-10 %.
5. **Back to weights.** Normalise the coverage to 1 per texel and convert with `to_weights`.
6. **Allocate layers per node.**
   - Every node gets slot 0.
   - The other roles are ranked by `coverage + 10 × flora share`, so flora-bearing roles are not dropped in favour of
     a large flat role.
   - Each node keeps as many as the global budget gives it. The allocator walks nodes by land area until
     sum ≤ `--slice-budget` (default 1900). Dropped roles fold into their nearest kept role (pebbles into base, sand
     into earth_steppe, nord_rock into rock, dry_grass into short_grass), not a blind renormalisation.

**Blending at region borders.** The noisy region key (step 1) mixes whole native patches from both recipes over a
100-250 m band. That matches how native scenes mix their own patches. Only the textured flat roles get the 2-texel
smoothing. Flora masks never average, so no mid-grey zones appear.

### 3.4 Expected effect near the player

Within the 150 m grass view distance, taking the current world as slot 0 grass d25 on all land plus forest noise
(bb 2.5 m blades):

| view | big-blade grass | all small flora | overdraw proxy |
|---|---|---|---|
| map average (land) | -52 % | +30 % (dry plants, bb about 1.1 m) | -32 % |
| Nord coast (Gretysfjord type; nord_f/g/h/e/k/r/n) | -69 % | about +10 % | -40 %, plus 0 on the beach/rock/sea-floor band |
| green Plain meadow (085, 020, 029, 021, ...) | about -10 % to +60 % per scene | +40 % | **+9 % (no saving)** |
| Steppe | -100 % | +10 % | -70 % |
| Desert | -100 % | -60 % | -93 % |

If the 59 → 14 ms difference is mostly near grass, a Nord coastal view should save roughly 15-20 ms at
foliage_quality 4 (to about 40-45 ms). Steppe and desert views fall towards the quality-1 cost. **Meadows will cost
what native meadows cost.** Native ground alone will not make quality 4 smooth everywhere, because native battle
scenes at quality 4 are not cheap either. Measure a native reference view (custom battle on nord_battle_terrain_f and
on battle_terrain_029, same camera height) to know the target. Keep `--flora-scale` (below) as the knob to trade
density against frame time.

## 4. Code changes

### New: `tools/world/native_ground.py` (keeps `build_native_scene.py` readable)

- `ROLES`: ordered list of `(slot role, source scene, source layer, mesh override or None)`, plus
  `role_of(layer_block) -> role`. The classifier works from texture name patterns (grass_b/c/d/soil, soil/earth,
  pebbles/gravel, desert_floor, rock/cliff, nord rock, mud, forest, road), physics material, and mesh kinds (big
  blade = bb ≥ 2 m with view ≤ 300 m, dry plant, tree = view 5000). It needs the `flora_kinds.xml` table: view, mult,
  bb.
- `palette_xml(modules, settlement_textures) -> (xml_blocks, names)`: copies the source `<layer>` blocks, renames
  them, applies mesh overrides, and appends the two settlement-extra slots.
- `RegionMaps`:
  - battle index (scene id raster plus patch byte), from `M/export_naval/battle_index.bin`;
  - campaign terrain-type raster: rasterise Main_map navmesh faces (`ints[2]`) at 25 m world;
  - map-tree density rasters per species, from Main_map `flora.bin` (FLR2 parser).

  All in world metres (scale = meta `scale`), with `sample(x, y)` methods.
- `SceneRoleGround`: for one battle scene, wraps `ground_layers.scene_ground(..., keep_flora=True)` and returns
  role-coverage arrays (float16) plus per-role density scales. Cached in `.cache/<scene>.roles.pkl`.
- `paint_node(x0, y0, size, res, ctx) -> {role: float32[res, res]}`: steps 1-5 of §3.3. `ctx` holds the H sampler
  (bilinear on the existing H grid, for slope, concavity and sea), R (roads), towns, tiles, RegionMaps and the noise
  seeds.
- `allocate(node_cov, budget) -> {node: [roles]}`: step 6, with the fold table.
- `stats(node_cov, region_of_node)`: the survey metrics per region (role coverage, small/big density, overdraw,
  dense/bare share, patch width), printed and written to `native_ground_<scene>.tsv`.

### `build_native_scene.py`

- New args:
  - `--ground {legacy,native}` (default native with `--naval`);
  - `--slice-budget 1900` (replaces `--max-layers` in native mode);
  - `--flora-scale 1.0` (multiplies flora-bearing role weights through noise thinning, for performance A/B);
  - `--ground-preview x0,y0,size` (writes a false-colour role map plus a flora-density PNG of that window).
- Lines 504-543: the ground layers. In native mode, skip the H-resolution `maps` entirely. Build the palette with
  `native_ground.palette_xml` and replace the template's `<layers>` block with it. The template stays the source of
  atmosphere and everything else.
- Lines 545-584: the cap and the WGHT writer. Loop over nodes: `cov = paint_node(...)`, then
  `allocate` (two passes: a cheap first pass at 129 px to rank roles and budget slices, then the full-resolution pass
  to write), then `to_weights`, then uint8 at `wverts` with no upsampling. Store the transpose exactly as today.
  Memory per node is about 1025² x 14 x 4 B = 60 MB. It can run in parallel (multiprocessing, 4 workers) to stay
  within a 5-10 min build.
- Lines 594-615: the node XML uses the allocator's masks. The winter mask is unchanged.
- Legacy mode, quick win usable now: strip `<meshes>` from slot 0 `grass` (all seasons). Paint a native-like
  `short_grass` / `meadow_grass` flora layer from noise (§3.3 step 4) instead of slot 0's implicit everywhere-grass.
  Set flora to 0 on `wet` and on the beach band.

### `ground_layers.py`

- `scene_ground(..., keep_flora=False)`: with `keep_flora=True`, stop dropping `editor_grid_8` layers (line 128
  currently zeroes them). `_layer_blocks` also returns the summer meshes.
- `apply(...)` tile branch (lines 276-333): keep it for legacy mode. In native mode, split it into
  `tile_coverage(window, res, tiles, roles)`:
  - nearest-tile selection with noise, not Gaussian averaging;
  - roles instead of texture slots;
  - no exclusion of flora layers. Today a flora layer with a real texture (for example `3d_grass` on ground_earth) is
    painted as **ground_earth texture**, which is wrong.
- Settlement branch (lines 334-361): make it callable per window at weight resolution
  (`settlement_coverage(window, res, town)`), with texture-to-slot mapping, then role fallback. It returns the
  substitution share.
- `TILE_K` blending stays for heights in `build_stitched_world.py`, which is unchanged.

### Data needed (all present offline)

- `export_naval/battle_index.bin` + meta;
- `battle_tiles_naval.tsv`, regenerated for the **whole map**: the current file has 1,229 tiles, a pilot window; the
  whole land needs about 4,700;
- `harvest/<scene>/heights.bin` for orientation (all battle scenes are harvested);
- NavalDLC `Main_map/navmesh.bin` and `flora.bin`;
- `flora_kinds.xml` from Native, SandBoxCore and NavalDLC;
- the native scene XMLs for the palette layer blocks.

### Validation

1. **Offline stats gate** (`native_ground.stats`, run at the end of every build). For each region with at least 1 km²
   of land, compare against its native scene's survey numbers:
   - role coverage within ±25 % relative;
   - small-flora density and big-blade density within ±25 %;
   - dense and bare shares within ±10 points;
   - patch width within ×0.5-2.

   Hard checks: slot 0 has no meshes; slices ≤ budget; flora 0 below sea - 1 m and in the beach band. Print the worst
   regions. The survey script in the scratchpad is the reference implementation of these metrics. Move it into
   `tools/world/ground_stats.py` so it also runs on built worlds: it reads WGHT from the written `terrain.bin` with
   the same code, so it checks what the engine reads.
2. **Offline previews.** Render false-colour role maps and flora-density heatmaps for three windows, beside the native
   scene's own maps at the same scale:
   - Gretysfjord coast (Nord + beach);
   - a Vlandian/Empire meadow (085/029);
   - an Aserai edge (022/089).
3. **In game, once.** A tiny flora semantics scene, built from the template:
   - four 200 m strips with a weight ramp from 0 to 1 for a flora-bearing layer (one at slot 0, one under a covering
     layer, one at the top, one with `colony_radius` set);
   - screenshots at foliage 4.

   This settles raw weight versus coverage and the `weight_offset` ramp, both unverified (static RE got as far as the
   parser `0x3ee670`: record +4 density (clamped 0-2000), +8 seed, +0xc colony_radius, +0x10 colony_threshold,
   +0x14 weight_offset; the consumer was not found).
4. **In game, A/B.** The fixed-view test `livingnew ... spot:x,y,lx,ly` at the 59 ms coastal spot, a meadow spot and a
   Nord inland spot, at foliage_quality 4 and 1, legacy against native ground. Add a native reference: a custom battle
   in nord_battle_terrain_f and battle_terrain_029 with the same camera height. Watch VRAM (more weight slices) and
   the first-load terrain shader compile time (more distinct node masks).

## 5. Risks

- **Flora weight semantics are unverified.** Flora may follow raw weight or coverage, and `weight_offset` may be a
  threshold or a ramp. Mitigation: crisp masks, flora roles on top of the slot order, and validation test 3.
- **The "slot 0 grows everywhere" rule comes from one in-game observation.** It agrees with the native convention
  (39/40 scenes keep slot 0 flora-free), so a flora-free slot 0 is safe either way.
- **16 slots are shared with settlements.** Settlement ground textures outside the palette get substituted by role,
  which can cost faithfulness inside towns. The substitution share is reported; if it is high, give settlements more
  of slots 14-15 and merge wilderness roles (nord_rock into rock, sand into earth_steppe).
- **Slice budget at 22x22 and up.** Border nodes need the union of 2-3 recipes. The allocator folds roles, so
  expect small visual losses at region borders in dense nodes. Each extra slice is a 1024² weight texture: VRAM
  grows with slices (524 today to about 1900). The slice texture format is unknown, so measure VRAM.
- **Terrain shader permutations.** Each distinct node layer mask compiles a terrain shader, cached per scene. More
  roles per node means more permutations, so first-load compile time and cache size grow. Keep allocator outputs
  canonical (sorted role sets; avoid singletons that differ by one rare role).
- **Meadows stay expensive.** Native green Plain ground is as heavy as today's. If quality 4 must be smooth there, it
  needs `--flora-scale` below 1 or a lower foliage quality. "Same detail as native" and "cheaper than native" pull
  against each other in those regions.
- **Trees.** Map forests at 50x scale plus native tile tree layers put many v5000 trees in view. Tree cost is a
  separate budget: count instances in the stats, start with the native densities, and measure.
- **Tile repetition.** About 4,700 tiles from about 98 scenes. Random rotation, patch-byte offsets and the
  noisy-Voronoi choice reduce repeats, but large single-scene regions (biome_085: 5.6 % of the map) may show
  recognisable patterns from the air.
- **Build cost.** Per-node painting at 1025² for 256-484 nodes, plus role caches for about 98 scenes (each
  `scene_ground` takes a few seconds and up to 0.2 GB) should fit in 5-10 min with 4 workers. Keep only one scene
  ground in memory per worker, as `apply` does today.

## 6. Implementation notes and results (2026-10-13)

### Where the implementation differs from the design

- **Palette.** `mud_wet` is gone (mud textures map to base_soil). Its slot holds `flora_boost`: a flora layer (a mask
  outside the texture blend) of dry plants, +60 density. Any flora role can be boosted, so every role has a dense tier.
  Slot 15 is a single settlement extra (the most-used settlement texture without a role; today grass_a_d), not two.
  Role densities sit near the lower quartile of the native layers they stand for; the boost covers the rest. See the
  comment above `ROLES` for the quartiles.
- **Conversion keeps the native shape.** A flora role covers exactly what the native flora-bearing layers cover,
  soft edges included. Only the density ratio inside that shape is made crisp: noise thins it, or adds flora_boost.
  Thinning the whole patch to match density turned native partial-coverage ground bare (085: bare 30 % against 3 %).
- **Tiles sample across the playable area.** `build_stitched_world.py --tile-spread 150` gives each tile a fixed random
  sampling centre inside its scene's playable area. The tile file carries it, so heights, ground and tile props agree.
  Centre-only tiles gave a region the look of its scene's middle (biome_089: small flora 23 against 35).
- **The whole-map heights did not exist.** `cells_naval/` covers only the 18 km pilot window around Gretysfjord, and
  the builder reads missing cells as height 0, i.e. sea. cwe_naval_world is about 95 % sea (143 km² of land).
  `build_stitched_world.py --naval --heights-only --tiles --tile-spread 150 --cells-dir cells_naval_full` writes the
  whole map (165,649 cells, 16 min, 6 GB); `build_native_scene.py --cells-dir cells_naval_full` reads it.
- **The gate compares like with like.** Native scenes are measured at the world's texel (3.2 m) and below 24°. The
  world is gated on its native-sampled core: wilderness land above the beach band, below 24°, off campaign Mountain
  faces, outside map forests. Each region's overlay share is reported, not gated. Roles under 10 % of a region are
  compared in absolute points (±3).

### Builds

| scene | heights | land | terrain.bin | slices | build |
|---|---|---|---|---|---|
| cwe_naval_ground | cells_naval (pilot window only, as cwe_naval_world) | 143 km² | 186 MB | 1772 | 20 min, 9.3 GB peak |
| cwe_naval_ground_full | cells_naval_full (whole map) | 1,444 km² (53 %) | 483 MB | 1900 (387 node-roles folded) | 60 min with roads, 11.2 GB peak |

Both: no slot 0 meshes; flora on 0.00 % of the sea floor and 0.3-0.9 % of the beach band (wilderness only). Tile props
come from `battle_tiles_naval_pilot.tsv` (as cwe_naval_world), so an A/B differs in ground only.

### Offline gate, cwe_naval_ground_full (world / native, native-sampled core)

| region | core km² | small flora | big blades | dense % | bare % | patch m | result |
|---|---:|---|---|---|---|---|---|
| battle_terrain_biome_085 (Vlandia/Empire plain) | 121.9 | 55.2 / 59.5 | 18.9 / 20.8 | 84 / 87 | 6 / 2 | 55 / 68 | PASS |
| nord_battle_terrain_g | 86.4 | 75.0 / 77.3 | 31.7 / 28.5 | 83 / 90 | 12 / 4 | 36 / 54 | PASS |
| battle_terrain_012 (steppe) | 81.5 | 60.7 / 68.1 | 0.1 / 0 | 77 / 76 | 11 / 13 | 32 / 33 | PASS |
| battle_terrain_biome_089 (steppe) | 77.4 | 28.3 / 34.8 | 0 / 0 | 54 / 64 | 18 / 12 | 28 / 44 | fail: dense (-10.5 pt), boost 11/15 % |
| battle_terrain_022 (Aserai desert) | 71.4 | 18.2 / 20.3 | 0 / 0 | 25 / 27 | 69 / 68 | 7 / 7 | PASS |
| nord_battle_terrain_f | 40.0 | 42.0 / 43.3 | 0.1 / 0 | 74 / 77 | 19 / 16 | 24 / 26 | PASS |
| battle_terrain_biome_067 (desert) | 12.9 | 18.1 / 20.3 | 0 / 0 | 25 / 27 | 69 / 68 | 7 / 7 | PASS |
| battle_terrain_029 (Empire meadow) | 10.7 | 61.0 / 63.0 | 27.9 / 35.0 | 69 / 71 | 24 / 22 | 32 / 32 | PASS |
| battle_terrain_014 (steppe) | 10.6 | 35.7 / 35.9 | 0.2 / 0 | 59 / 59 | 27 / 28 | 15 / 15 | PASS |
| battle_terrain_020 | 10.0 | 67.4 / 54.8 | 36.0 / 31.9 | 74 / 76 | 25 / 22 | 50 / 141 | fail: patch, sand |

8 of the 10 regions with at least 10 km² of core pass (435 of 532 km²), and 22 of all 65 regions with 1 km² or more.
The small regions fail mostly on single role shares and on patch width. Native big-blade layers above the meadow
role's 60 (nord_n: 85) are capped. Full table: `native_ground_<scene>.tsv` in the module folder.

Previews (`ground_stats.py world ... --preview name=x,y,size`, module folder, `ground_preview_<scene>_<name>.png`):
Gretysfjord coast 24760,36945; Empire meadow (029) 28792,13253; Aserai edge (desert 010/022 against plain 085)
36714,1269, all 3 km.

### Known costs and follow-ups

- **Settlement ground textures.** Most settlement ground is drawn with a role texture (80 % of the area, by final
  texture) because one slot is left for settlements. Merging nord_rock into rock and sand into earth_steppe would free
  two more settlement slots (ground2, plowed_field_a_d are the next largest).
- **Tile edges.** Scene role caches keep 80 m beyond the playable area. Spread tiles can sample past it, which gives a
  few clamped-edge streaks. A 250 m margin would remove them.
- **Fallback seams.** Where a region has no tile within ~525 m, the fallback recipe takes over along a straight edge.
- **In game, not yet measured.** Flora weight semantics (validation 3) and the A/B (validation 4). The A/B scene is
  chosen per run with `world_scene.txt` in the module folder (LivingWorld.ResolveScene).

### Memory: the whole map needs flora budgets (2026-10-14)

cwe_naval_full at native density did not load: it ran out of memory at over 35 GB private, against ~19 GB for
cwe_naval_world. The engine prepares every flora instance of the whole terrain when the scene loads. That includes
the short-view grass, not only the trees (the rgl_log has 'Placed tree count, N, kind' lines for the far-view kinds).
What was measured (livingnew town_EN1 1, private bytes sampled every 2 s; the existing build was rewritten in place):

| run | weights | grass density | trees/shrubs density | peak private | peak working set | result |
|---|---|---|---|---|---|---|
| native | 1024² | x1 | x1 | >37.5 GB | - | out of memory (14.3 M trees/shrubs placed) |
| E1 | 512² | x1 | x0.1 | 34.7 GB | 17.6 GB | out of memory (a 5 GiB request in the terrain shader compile) |
| E2 | 512² | x0.1 | x0.1 | 16.6 GB | 11.1 GB | done |
| E3 | 512² | x0.3 | x0.1 | 18.35 GB | 12.9 GB | done |
| E4 | 1024² | x0.1 | x0.1 | 18.2 GB | 13.0 GB | done |
| **built, budgets** | **512²** | **x0.26 (22 M)** | **x0.143 (324 k placed)** | **18.07 GB** | **12.36 GB** | **done** |

- Instances grow with the **square** of a mesh's density: about 150 per km² of visible weight per density² for every
  kind measured. Density x0.1 placed 1 % of the trees.
- Grass costs ~0.066 GB per million instances; native density over the whole map would be ~327 M.
- 1024² weights cost ~1 byte per texel: +1.56 GB for 1,644 slices over 512².
- The rest (world, settlements, navmesh 4.7M faces) is ~16.4 GB.

So `build_native_scene.py` has `--near-flora-budget` (short-view instances) and `--far-flora-budget` (trees, shrubs).
They scale densities by sqrt(budget / expected). Density is the cheap lever: memory goes with its square, while the
visible amount goes linearly. The factors are written to `native_flora_budget_<scene>.txt`, and the gate compares
patterns at native scale. The whole-map world uses `--weight-level 9 --near-flora-budget 22000000
--far-flora-budget 300000`: grass at 26 % of native density, trees and shrubs at 14 % (300 k, against cwe_naval_world's
49 k), and 6.4 m weight texels. The pattern gate is unchanged at that resolution: 8 of the 10 largest regions pass.
Native density near the player would need runtime flora streaming, which the engine does not expose.

Follow-up measurements (same day):
- **Native trees everywhere** (E5: 14.0 M placed, grass x0.26, 512² weights): memory stays cheap, about +0.6-0.9 GB
  (~0.05-0.07 GB per million instances, 15.98 GB peak before the stall). But the load never finishes: the game sat
  in the terrain shader compile with 7 cores busy until the 25 min timeout. Whole-map tree counts are a load-time
  problem first. 324 k loads normally.
- **Native trees near settlements and roads only:** 71 % of the tree area lies within 600 m of a settlement or 150 m
  of a road; within 300 m / 60 m it is still 43 % (about 6.4 M native-density trees). That is not affordable as static
  flora, so it waits for the near tier of section 7.
- **Grass against cwe_naval_world:** by the same formula cwe_naval_world holds about 59 M short-view instances
  (38 M of them flora_grass_a on its slot 0), on 307 km² of land. The cost per instance is the same. The new world
  is larger because it has 4.7x the land and denser native recipes (327 M at native density). Slot-0 grass is not
  placed under the sea: over the whole terrain it would be 255 M, more than the memory allows.
- **Same test, both worlds:** at the spot test, cwe_naval_world peaked at 20.24 GB private and 14.9 GB working set.
  cwe_naval_full (budgets) peaked at 18.07 GB and 12.36 GB in livingnew.

## 7. Follow-up design: native-density flora only near the player (implemented: section 8)

The budgets in section 6 are a stopgap. The goal is native-scene detail near the player and level of detail by
distance, within 32 GB. Native density is cheap where it matters: at about 0.23 M short-view instances per km² of land
(327 M over 1,444 km²), a 400 m ring around the player holds about 0.12 M. The engine only fails because it prepares
the flora of all 1,444 km² when the scene loads.

### Two tiers

- **Far tier (exists):** the budgeted whole-map flora of section 6. It gives the distant look (trees, sparse grass)
  and stays resident.
- **Near tier (new):** the same roles at native density, but only for terrain cells within R of the player. R is about
  400 m: grass view distance is 150 m, and the density-LOD table ends at 320 m (see the flora RE notes in
  `tools/re/battle_deadlock_notes.md`, "Flora cost"). The tier is generated as cells come into R and freed when they
  leave R + 100 m, a few cells per frame, like the settlement pieces.

### How (in order of preference)

1. **Per-cell generation in the engine** (best fit). Patch the load-time terrain flora generator so it only fills a
   focus set of cells. Then call the same generator for one cell at runtime, as TerrainLod already calls the editor's
   commit paths for heights. The near tier uses separate flora-layer slots (masks such as flora_boost) so the far tier
   can stay as built.
2. **Per-node layer swap:** keep near-tier mask slots in every node, all zero at load (no instances). For nodes
   entering R, write the native weights into those slots (CPU image +0x720, GPU slice) and regenerate that node's
   flora. This reuses the TerrainLod node-swap sequence (`tools/re/terrain_node_notes.md` sections 4 and 6). The cost
   is reserved weight slices for every node (see the slice budget).
3. **Entities** (no RE, like RoadStreamer): only usable for near trees and shrubs (thousands), not for grass (each
   entity costs far more than a flora instance).

### Static RE needed (TaleWorlds.Native.dll, stamp 0x6ac88eb2)

1. **The terrain flora generator**, below the terrain flora init `0x3E49A0` / `0x3E3380`:
   - how it walks nodes and cells;
   - what it reads: the CPU weight images, each layer's meshes, densities and seeds, and colony settings;
   - where it writes: each cell's instance list at `cell+0xF8..0x100`;
   - which allocator it uses: the engine heap is thread-local.
   Then find the per-cell inner function to call.
2. **The big pool.** A run with full grass died on a single 5 GiB request during the terrain shader compile, so some
   flora storage is one block sized for the whole terrain. Find its size formula, then shrink or bypass it.
3. **Thread safety.** The per-frame cull `0x3E5523` walks the cell lists on worker threads (via `0x3F0E00`). Runtime
   writes must happen between frames on the main thread, or swap list pointers atomically.
4. **Weight source after load.** The engine frees CPU copies after load (terrain_node_notes 7.1), so the generator
   must read from the in-memory terrain.bin stream (`terrain+0x1c20`) or from data the mod supplies.
5. **Freeing.** Release a cell's instances (and their GPU buffers, if any) without leaking. The settlement-piece
   streaming found engine-side leaks (memory note "streaming-leaks"), so measure with repeated cycles.
6. **For option 2 only:** whether a layer bit can be set in a node's used mask at runtime, and how the weight
   texture-array slice for it is allocated (arrays are sized at load).

### Validation

- Memory (the memrun sampler): the near tier must add under ~0.5 GB, and staying in one place must not grow memory.
- A glide soak across the map: no growth over 30 minutes, and no stalls above the streaming budget.
- Fixed-view frame time (`spot:`) at native density near the player against a native battle scene (same camera height).
- Screenshots of the same spot: native battle scene, the near tier, the far tier.

## 8. Near tier: implementation and results (2026-10-14)

Built with `build_native_scene.py --flora-stream` (cwe_naval_full, the default War Sails world since 8de63a4). The world
loads with a 1 m flora rect and native grass densities; trees and shrubs keep the far budget map-wide. At runtime
`FloraStream.cs` moves the scene's flora rect (scene+0x33DC) to a 500 m square around the camera every 100 m and
rebuilds the short-view records of layers 9-15 with the engine's per-record build (0x3E6950), under a 6 ms frame
budget. Trees and shrubs get a near tier too: the builder clones every tree-flagged mesh as `cwe_near_<kind>` at
native density (ModuleData/flora_kinds.xml: same kind, tree flag kept, `fading_out`, 800 m view).

### What the static RE found (TaleWorlds.Native.dll, stamp 0x6ac88eb2)

The section 7 plan was "patch the generator to fill a focus set, then drive its per-cell path at runtime". The
generator already skips cells by the flora rect, so the focus set is the rect; but five things made it unusable away
from the origin. All patches apply only while a streaming world is open (FloraStream.PrepareFor .. OnEndMission).

| Trap | Where | Effect | Fix |
|---|---|---|---|
| Rect stretched to the origin | 0x3E707B | a 500 m rect 40 km out built 40 km of grass (2-3 s, +13 GB) | rect as given (14-byte patch) |
| Skipped cells still step the RNG once per would-be candidate | 0x3E8695 (rect / unpainted node), 0x3E8617 (zero weight) | every record walked every candidate of the whole map: 4 s for density 40 | skips jump to the next cell; a code cave at the cell start (0x3E7251) seeds ebx/edi per cell from r14d (the engine's per-cell state) and the record's density term |
| Post-load free | 0x426900 frees node height images (+0x828) and weights (+0x720) | first runtime rebuild crashed (null image at 0x2CB3B1) | its node loop is skipped for the streaming scene's load |
| Cache reset | 0x3E49A0 re-chunks every flora manager on the map | 2-3 s per call | reset only the rebuilt managers (0x3E2280 under the +0x2110 mutex) |
| Tree kinds ignore the rect | 0x3E7297 | near-tree clones placed map-wide | tree kinds under 2000 m view follow the rect (cave) |

Two more facts: the kind parser reads `view_distance` only for kinds flagged `fading_out` (0x20000000; else 5000 m,
0x2F0279); without it the clones grew map-wide and the load hung in the tree proximity pass (0x3EF1E8, O(n^2) per
3 km bucket). And BuildFlora's layer-group drop (0x3EF310) must not run at runtime: the groups at flora+0x88 are copies
of the tree instances made once at load (0x3E8950 -> 0x3EEC70); nothing re-adds them.

### Results (cwe_naval_full, 16x16 nodes, 52 km)

- Rebuild of the near tier (27 records: grass, plants, near trees and shrubs): 28-76 ms in all, over 3-7 frames, at
  most 15.8-18.2 ms in one frame (was 27-68 s before the patches).
- Load: about 48 s from opening the world to the first frame; peak private 16.9-17.1 GB (the stopgap build: 18.1 GB).
- Ground tint against nord_battle_terrain_f (the scene the wilderness spot samples), noon: hue 56 against 53 degrees
  (the old world 78); saturation lower (0.24 against 0.37) from the open world's hazy atmosphere, not the layer.
- Screenshot set (same spot, 32000,46250 looking at 32300,46400): `ground_near_tier_set.jpg` in the module folder.
- 20-minute soak (riding at 10 m/s past 79 settlements, 87 km route): about 110 rebuilds, none over 50 ms in a frame
  (most 20.5 ms); FloraStream 0.05-0.15 ms per frame on average; frames 11-18 ms. Memory from 2 to 21 min: 16.95 ->
  17.58 GB with the near tier, 16.53 -> 17.19 GB with it off (disable_behaviors flora) -- the same +0.6 GB drift, from
  settlement streaming; the near tier itself is a flat ~0.4 GB.
- Bake fixes in the same build (town_EN1, tagcheck, against cwe_naval_world): outer_gate 0 -> 1, sp_* 565 -> 640,
  navmesh sample points on inside-the-castle faces (id % 10 == 1) 0 -> 523 of 2041; 143,358 prefab tags copied,
  1,976,471 of 3,373,560 settlement faces keep id 1.
- Regression on the new default: play:all 15/15 PASS, interiors 17 INSIDE / 17 OUTSIDE, encounter big2000 battle ran
  to the end with reserves (2,587 fallen).


## 9. Rocks on the flora layers (S5, 2026-10-25, offline reading)

The question: can photo-scanned rocks ride the terrain's flora layers instead of being entities? The answer is yes, for most of them.

**How a layer places meshes.** Each `<layer>` season block has a `<meshes>` list. Each `<mesh>` there names a flora kind and gives:
- a density, and a seed;
- a colony radius and threshold, which cluster the instances;
- a minimum and maximum size, an albedo multiplier, and a weight offset against the layer's weight map.

A flora kind (ModuleData/flora_kinds.xml, every module's file is read) holds its variations. Each variation has a mesh and its LOD chain (`name`, `name.lod2`, ...), a `bb_radius`, and an optional `body_name` for collision. Its flags include align_with_ground, align_with_slope, point_up, fading_out, no_lods, tree and use_scale_for_grid_size.

**Native already does it.** These rock kinds have no bodies:

| Kind | Size and view |
|---|---|
| `rocks_small` | 60 m view |
| `valley_ground_rock_a` | 50 m view |
| `ground_rocks_group` | 50 m view |
| `rock_new_green` | about 1 m radius, seen to 5 km |
| `nord_small_rock_01` (War Sails) | flagged `rock` |

battle_terrain_z's forest grass carries `rock_new_green` at 15 and `rocks_small` at 30. Our forest floor role takes only three of that layer's meshes, so the world has no flora rocks today. Adding the native rock kinds to the forest floor and the dry ground roles is a quick win before any import.

**The engine's two placement paths**, as our world runs it:
1. **Non-tree kinds** exist only inside the scene's flora rect plus 75 m. FloraStream moves that rect round the camera, a square of flora_stream_radius: 300 m in the full build. FloraStream rebuilds the records of the layers listed in `native_flora_stream_<scene>.txt`.
   - These are the right path for small and medium rocks: no entities, no main-thread cost per rock, faded by the kind's view distance (150-300 m).
   - The rock layer must be in that layers list, or its rocks never appear.
2. **Tree-flagged kinds** that see 2,000 m or more are placed over the whole terrain at load and drawn to their view distance. Trees also carry `body_name` collision, which is how native gives trees collision without an entity each.
   - Big rocks of 3-10 m, which have to show from afar and block movement, can take this path: a kind flagged `tree` with a view of 2,000 m or more, a simple `body_name`, fading_out and use_scale_for_grid_size.
   - Their count must stay small. The engine's map-wide tree pass is O(n²) at load (0x3EF1E8), which hung the load when near clones went map-wide on 10-14.
   - Collision on a tree-flagged rock is untested. Stock trees already carry bodies map-wide in our world, so the cost is of a kind already paid, but it needs one measuring run.

**Placement only round Seonon and Epicrotea.** A new mask role, `rocks`, like `flora_boost`: a flora layer outside the texture blend, painted per node only inside the pilot areas.
- Only the nodes there pay its weight slices. The whole-map plan's limit is 22 x 22 nodes and 4 layers, under the 2,048-slice cap.
- Its `<meshes>` carries the scanned kinds, at most 15 a season, the engine's limit, like every layer here.
- Density follows the ground: more on steep and rocky ground and on forest edges, none on roads, fields or settlement ground. Colony radius clusters them.

**What the import has to give the builder (G3):**
- one flora kind per rock set, with its LODs named `name`, `name.lod1`, ...;
- each variation's `bb_radius`;
- for big rocks only, a convex body `bo_<name>`;
- each set's size class: small, medium (non-tree, view 150-300 m) or big (tree-flagged, view 2,000 m or more).

The builder then writes the kinds into ModuleData/flora_kinds.xml, as `write_near_kinds` does for the near trees, and adds the `rocks` mask role. Rocks that must sit exactly in one place, such as against a building, a quarry face or a ford, stay entities. Those are physics-free where possible, and a few dozen at most per settlement.

**The pilot as built (coordinator, 2026-10-25): entities, not flora.** The ground palette and native's rock flora stay as they are, so the user can judge scans against native side by side. `rock_pilot.py` (`build_native_scene --rock-pilot <flora_rocks.tsv>`) places G3's rocks round Seonon's forest loop (600 m either side of Andurn, Mag Arba, Seonon and Swenryn, forest ground) and on Epicrotea's dry hills (450-2,200 m out, slopes over 4 degrees, outside the woods):
- **Small and medium rocks** are merged: one physics-free entity per 512 m countryside cell, each rock a meta mesh component with its own position, rotation in radians and scale, LODs from the meta mesh.
- **The two bodied boulders** are at most 30 static prefab entities per area.

None of them go on roads, paths, work sites, farm plots, settlement ground or water. The groups `cwe_rk_<ix>_<iy>` stream as units `tile_k*`, and the runtime switch `rock_pilot` (default 1) leaves them out at 0. A synthetic offline test put about 2,200 rocks into 48 merged entities, with 43 boulders.

The table needs two more columns after the import: `meta_mesh` (the pack's name, defaulting to the variation) and `prefab` (for the bodied boulders). If the user likes the scans, the map-wide step replaces native's kinds in forest_floor and dry_grass in a later build.

## 10. Undergrowth and species (LOOKS_AT_60 rows 4-5, S5, 2026-10-25; ROLE_VERSION 12)

Native pieces only. The amounts match the native Battanian forest scenes' floors (biome_046, 044, 026, 034, z, L).

- **forest_floor**, 15 meshes a season, the engine's cap. The two flora_green_b entries merge into one, and plant_g (density 3) goes. New: fern_b 8, leaf litter (dry_leafs_mix_a) 25 and fallen beech branches 10. These join fern_a 12, brushwood 13 and the native rocks.
- **meadow_grass**, the field edges: bracken (fern_a) 3, tall dry weeds (dry_plant__mix_big_volume) 6 and brushwood 2. All are non-tree kinds. The tree-flagged shrubs stay out, because those are placed map-wide at load.
- **short_grass**, the north: the Sturgian green mix 15 and fern_b 3.
- **Trees.** More species per role at the role's old total, because the map-wide tree pass at load is O(n²) per bucket:

| Role | Total | Mix |
|---|---|---|
| Conifer | 41 | spruce mix 20, spruce forest 7, aspen 6, pines 5, young spruce 3 |
| Broadleaf | 31 | beech 8, high mix 6, poplar 7, birch 5, aspen 3, young poplar 2 |

The tree roles are scene-wide: all 16 layer slots are used. So a species shows wherever its role does. Regional species, such as olive, cypress and palms, would need a slot of their own.
- **Fallen logs: withdrawn the same day.** The countryside already places native's fallen logs on forest ground, with their collision bodies: pine or beech by the map's species (countryside FOREST_SHARES, 38,445 at 2x). It also places stumps, mossy or plain rocks and brushwood. My first check missed native's `<physics shape=...>` form, so I took the logs for walk-through. The withdrawn stage, `deadwood.py` (`--deadwood`), doubled the countryside's logs without their bodies, so it is gone, with its `forest_logs` switch and tile_l units. The near-props radius stays for the rock pilot's tile_k units.
- **The painter's density measure** leaves out ground litter (dry_leafs_, _branches) as it does the rocks. Litter thickens the floor without thinning its plants. The new ferns and plant mixes count, so the grass roles gain variety at native density.

## 11. Mediterranean woods and the pebbles fold (coordinator, 2026-10-25; ROLE_VERSION 13)

`pebbles` folds into `base_soil`, so `Palette.slot['pebbles']` is base_soil's slot. Every rule that painted pebbles now paints base soil: north beaches, hollows over 1.5 m, mountain flats, caravan-route streaks, ford beds, and the recipes' pebble share. The ford stepping stones are entities and stay.

The freed slot holds `trees_dry`, the Mediterranean woods, from native pieces only:
- the Empire villages' umbrella / Aleppo-type pine (tree_high__mix_pine 8);
- olive (flora_tree_olive_mix 8 and tree_olive__mix 4);
- pines mix 2.

That's 22 trees a unit: open woods, below the conifer (41) and broadleaf (31) they replace, so the map-wide tree count at load goes down. Native has no cypress kind. The War Sails campaign map marks no palms, so there are no oases for native's palm prefabs.

`RegionMaps.med` holds the Mediterranean share on a 250 m grid, blurred over 1.5 km. It is computed from each spot's nearest settlement:
- Empire land, ramping in between map y 380 and 330 (the south);
- the Empire's coasts south of map y 520, within 3.5 km of the campaign's sea (full within 1.5 km);
- the Aserai coast.

Inside forest, where the land is that Mediterranean, or where the map trees are acacia, trees_dry replaces conifer and broadleaf, and dry plants replace the forest floor beneath, like maquis.

| Measure | Result |
|---|---|
| Share of the land | 10.8 % |
| Empire settlements inside | 50 % |
| Southern Empire towns | ES1-3, ES5, ES7 |
| Western Empire coasts | EW2-4 |
| Diathma | 0.74 |
| Aserai settlements inside | 61 % |
| Battanian, Vlandian, Sturgian, Khuzait and Nord settlements inside | 0 % |

**The Empire highways' tree line** (PLAN_LOOKS_FIDELITY_KCD2 4.4, built earlier): a 3 m band either side of each Empire T1 road. On the Mediterranean stretches, `RegionMaps.med` above 0.5, it now plants umbrella pines from trees_dry, as a Roman road was lined. Elsewhere it keeps poplar and beech.

**The crop calendar's builder half** (countryside.py `CROP_CALENDAR`, for build 45): each crop strip carries native's wheat patches for three stages: wheat_group_spring, _summer and _fall. Each stage is one merged, physics-free entity a field, tagged cwe_crop_spring / _summer / _ripe, and the stubble decals are tagged cwe_crop_bare. `Gameplay/World/CropCalendar.cs` shows the season's: spring young, early summer growing, late summer ripe, autumn and winter stubble. A 3-strip field has 180 patches a stage. stream_settlements' prewarm stubs now keep each meta mesh of a merged entity once, so the crop stages and the other merged entities don't each become a copy in the prewarm scene.

## 12. Sargot polish: the countryside within 3 km (coordinator, 2026-10-26; ROLE_VERSION 18)

Sargot (town_V1, Vlandia, scene 15778, 20706, on Right Whale Bay). The campaign names these battle scenes within 3 km: biome_012 20 %, biome_034 17 %, 020 16 %, 003 15 %, t 11 %, biome_030 8 %, then 025, z, 011. All are in the green "plain" group. The terrain is Plain 47 %, Mountain 25 %, Forest 20 % and coastal sea 5 %. The map's trees are broadleaf 0.26 and conifer 0.04, and nothing there is Nordic. The table compares build 46's ground with native, read from the deployed terrain.bin, outside the town ring and the inland water:

| scene | ours: dense / bare | native: dense / bare | where our bare ground is |
|---|---|---|---|
| 003 | 71 / 26 % | 95 / 3 % | campaign Mountain faces 91 % |
| biome_030 | 74 / 26 % | 100 / 0 % | Mountain 70 % |
| t | 65 / 34 % | 55 / 43 % | Mountain 64 % (fine overall) |
| biome_012 | 58 / 38 % | 76 / 0 % | open ground 45 %, wooded 44 % |
| biome_034 | 38 / 53 % | 49 / 39 % | open 42 %, Mountain 29 %; rock 14 % against 1 % |

**What differed, and the fixes (v18):**
- **The campaign Mountain rule was Battania-first.** Section 4d makes Mountain ground short grass at half density, with pebble patches and rock from 16 deg. It ran on every Mountain face, but those faces are mostly gentle hills: median slope 6-7 deg, 93 % under 16 deg, and only about 20 m higher than Plain land. They make up about a third of the map's land and a quarter of Sargot's. The native scenes the campaign names there are lush. 4d now runs only on mountainsides, above a noisy 10-18 deg (`MTN_HILL`). The steep rock (16-30 deg on Mountain) is unchanged.
- **The Mediterranean share leaked into Vlandia.** The share near Sargot was 0.14: trees_dry (olive and umbrella pine) and maquis under the woods. It came from the Empire's border settlements across the bay (castle_EW5, castle_village_EW4_2) through the Empire coast term. `RegionMaps.med` now fades to 0 within 4-6 km (x scale/50) of any town or castle that is not Empire or Aserai (`MED_KEEP`). Sargot's share is now 0. The Mediterranean share above 0.5 drops from 14.4 % to 10.9 % of the map.

**Measured and left as they are:**
- **biome_012's "bare 0 %" is mostly a counting artifact.** 54 % of its playable area is a grass-stone texture whose only flora is brushwood at 13, and 16 % is soil with small rocks at 35. Both count as small flora, but neither is grass. The conversion makes that ground short-grass patches over grass_flat at the same mean density. I tried a short-grass role at 40 instead of 60: biome_012 went from 36 to 22 % bare, but the uniform-60 scenes (Nord f, biome_030) turned into patches of 40 and 100. I reverted it.
- **Fields, fences and benches** are already Vlandian (fence_a, vlandia_bench_a, the wayside cross). **The beach band** is sand where the ground is not Nordic, which matches 020's shore sand.
- **The rock role in biome_034 (14 % against 1 %)** comes from slope rock on Mountain hills and steep banks. Section 4c is unchanged; watch it on the photo route.

**Sargot's own ground (coordinator, from S1's build 46 check: town_V1 100 % substituted).**
- **No layer slots to spare.** The terrain's layers are scene-wide (16, all roles), so no node can carry a settlement's own layers. The native look rides on the plates (ground_plates).
- **What 100 % means here.** vlandia_town_e's ground is 96.5 % one layer, `ground_grass_a_d`, which no palette role has. It becomes grass_flat (`ground_grass_soil_a_d`). The two are close in tone: mean RGB 115/116/80 against 129/125/87, the same green-ness (about 17). So the change is the texture's pattern, not its colour. The settlement census also shows `ground_grass_a_d` is the base of only 19 of 568 settlements, so retexturing grass_flat map-wide for it is not worth it.
- **The gap was the plates' reach.** Plates stop FADE (24 m) past the radius: 232 m for town_V1. Its own ground runs to 268 m, and the 36 m between showed the role palette. `ground_plates_pool.FULL_OWN` (town_V1) now bakes those settlements' plates over the whole own ground, easing out over EDGE (12.7 m) at the outer edge, about 280 m. Under that edge the terrain is the converted own ground, blending into the countryside over the next 50 m (the blend ring). Only town_V1's plates re-bake: its cache key carries the override, and ground_plates.py is untouched.

**Villages read as beige discs (coordinator, from S1's Stathymos plate mosaic, village_EN1_2 / empire_village_k).**
- **Our terrain does carry the village's grass.** The built terrain over its own ground is meadow 60 %, short grass 26 % and flora_boost 57 %: small flora 116 a unit, against native's 129.
- **The disc is the plate.** Native paints the soil UNDER its grass: the meadow layer cayir_cimen (70 % of the own ground) is ground_forest_b_d, beige, under grass at 154 a unit. A plate draws that soil and no grass, so beyond the streamed grass's reach the village showed beige against green country.
- **The plates now ease out over native grass ground** (`ground_plates.GRASS_MIN` 30, `GRASS_CUT` 0.85). Grass ground is a layer whose own small flora, crops left out, is at least GRASS_MIN a unit, or a grass flora layer by its raw weight. There the terrain's flora roles show, with their green textures and grass; soil, paths, yards and fields keep the plate. Stathymos: grass 71 % of the own ground, plate alpha 0.40 on average there. vlandia_town_e: 7 %, so Sargot's plates are nearly unchanged. Plates now read the scene ground with its flora layers (keep_flora). This edits ground_plates.py, so every settlement's plates bake again once.
- **Ploughed fields** (plowed_field_a_d, lum 58) now take the settlement role's dark soil (ground_soil_b_d, lum 94), not base_soil (lum 173). Past the plates' fade, Stathymos's fields had turned pale.
