# Rivers for the open world (roadmap W0): survey and design

Status: 2026-10-15. Static research and design only. No game was run and no world was built. Measured offline from the
game data (v1.5.5 + War Sails), `TaleWorlds.Native.dll`, the decompiled managed code and the current build outputs
(`cells_naval_full` heights, `native_settlements_cwe_naval_full.tsv`, the harvested scenes). Scratch scripts are listed
in the appendix.

**Summary.**
- **Verdict on water above sea level.**
  - A scene has **one global water level**: `scene+0x4314`, from `water_level` in the scene file. No managed setter
    exists.
  - War Sails ships float on that level only. Their buoyancy query (`GetBulkWaterLevelAtVolumes`) reads the global
    level plus the wave renderer and nothing else.
  - The engine does have **local water bodies**: the `water_plane` prefab with the native `water_body` script and a
    non-global water material. They render at any height, tilted or stepped, and `GetWaterLevelAtPosition(...,
    checkWaterBodyEntities: true)` finds them with a physics ray. Native towns and battle scenes use them for rivers,
    canals and cascades above their global water.
  - Ships ignore local water bodies. **So a live ship can only sail where the river's water is the sea's water.**
- **Recommended approach: three kinds of water.**
  1. **Navigable reaches** at sea level (global water, 26.9 m). They run from each mouth up to a "head of navigation",
     with the valley lowered so the bed sits 4-6 m below the sea. War Sails ships sail, ground and embark there
     natively.
  2. **Upper reaches** as stepped local water planes. Flat pools with rapids, weirs and falls between them, built from
     native pieces (`water_plane` + `water_body`, `waterfall_a`, river sounds). They aren't navigable by live ships.
     Mirrored campaign fleets can still be shown there as kinematic visual ships.
  3. **Settlement water** as local planes at each settlement's own level. **117 placed settlements** have rivers,
     moats or harbours that are dry hollows today.
- **Geometry is native.**
  - `river_triangles.bin` is decoded here for the first time: the campaign's river mesh on a 1024² grid.
  - The navmesh River, NonNavigableRiver and UnderBridge faces give the semantics.
  - `Main_map/flowmap.dds` gives the flow. It maps 1:1 onto the world and points downstream on 95 % of river cells.
- **Cost.** About 9-11 days of Claude work. The terrain slice cost is about +60 (a reeds role), and a build takes
  about 5 min longer.
- **Decisions for the user are in section 9.4.** The main one is how far inland ships may sail, which sets how deeply
  valleys are lowered.

## 1. Today (measured on cwe_naval_full)

| measure | value |
|---|---|
| campaign River + UnderBridge faces in the world | 23.1 km² ; NonNavigableRiver 4.2 km² |
| band width of those faces (2 x distance to edge along the ridge) | River/UB p10/50/90 **140 / 191 / 267 m** (max 445); NonNav 89 / 140 / 191 m |
| height above sea under River/UB faces | 3 % below sea; p10 7, **p50 23**, p90 52 m (NonNav p50 43 m) |
| river cells joined to the sea along river cells (50 m grid) | 62 % (navigable faces 69 %); farthest 22.9 km inland, p50 5.1 km |
| bed (lowest ground in a 50 m cell) over sea, by distance inland | 0-1 km: -0.5; 1-2 km: 7.2; 2-4 km: 17.2; 4-8 km: 21.1; 8-12 km: 25.5; 12-16 km: 41.1; 16-25 km: 42.8 m (medians) |
| mean bed gradient to the mouth | p10 1.8, **p50 3.4**, p90 9.6 m/km. Real lowland rivers are 0.1-0.5 m/km. Our heights come from stitched battle tiles, which know nothing of rivers. |
| bridge sites | 49 bridge-entity sites (ROADS_DESIGN 2.1). The UnderBridge faces form 30 clusters at 400 m; the river band there is 135 / 178 / 270 m wide (p10/50/90, max 343). |
| placed settlements within footprint + 300 m of a river face | **79** (56 villages, 9 towns, 8 castles, 6 ports); 56 of them more than 1.5 km from the sea |
| placed settlements with their own water (>= 1 % of the central half below the scene's water level) more than 1.5 km from the sea | **117** (88 villages, 14 castles, 11 towns, 4 ports). Their rivers, moats and ponds are dry today. Examples: town_EW1 (empire_town_f, 56 % wet), town_N4, town_A7, castle_V7, castle_N6, and the War Sails `*_navalraid` river villages, 20-80 m above the sea. |

The builder levels a coastal settlement so its water meets the sea (`settlements.apply_terrain`, `world_sea`). Inland
settlements are levelled to the land around them, so their own water level is meaningless and their channels lie dry.

## 2. Water in Bannerlord scenes (the above-sea-level question)

### 2.1 What native scenes do

**River battle scenes (`river_bt_*_4x4km`, NavalDLC) use the global water plane in a carved channel.** Measured on
harvested heights, central 2 x 2 km:

| scene | water_level | material | strength / wind dep. | channel width p10/50/90 | depth p50 | bank slope 0-3 m above water p50 / p90 |
|---|---|---|---|---|---|---|
| aserai_01 | 27.0 | wat_naval_river_brown_g | 0.7 / 0 | 298 / 394 / 634 m | 10.4 m | 2° / 9° |
| aserai_02 | 39.5 | wat_naval_light_brown_river_g | 0.7 / 0 | 334 / 422 / 658 | 12.4 | 2 / 5 |
| empireEast_01 | -0.9 | wat_naval_river_green_g | 0.8 / 0 | 334 / 470 / 602 | 11.1 | 2 / 19 |
| empirewest_01 | -1.0 | wat_naval_river_green_g | 0.7 / 0 | 50 / 282 / 454 | 10.8 | 11 / 24 |
| nord_01 | 16.2 | wat_naval_river_dark_green_g | 0.6 / 0 | 14 / 166 / 322 | 10.0 | 2 / 9 |
| nord_02 | 25.0 | wat_naval_muddy_river_green_2_g | 0.6 / 0 | 98 / 250 / 406 | 12.4 | 2 / 7 |
| vlandia_01 | 28.2 | wat_naval_river_green_g | 0.8 / 0 | 162 / 306 / 446 | 10.8 | 2 / 9 |
| vlandia_02 | 33.0 | wat_naval_river_dark_green_g | 0.7 / 0 | 146 / 466 / 610 | 11.1 | 4 / 17 |

- Flat beds 10-12 m deep, broad shelves at the waterline, and a painted `flowmap.dds` along the channel.
- Their ground layers include a **Reeds** flora layer (`flora_water_juncus_a`, `flora_water_reed_mix`), Mud
  (`ground_nord_mud_a_d`), Coast (`gravel_a_d`), Flow and pebble Soil.

**River villages (the War Sails naval-raid scenes, where ships land) are smaller:**

| scene | water width p10/50/90 | depth p50 / p90 |
|---|---|---|
| vlandia_village_b_navalraid | 33 / 69 / 133 m | 4.4 / 6.2 m |
| empire_village_r_navalraid | 9 / 85 / 119 | 3.3 / 5.1 |
| khuzait_village_h_navalraid | 5 / 73 / 157 | 3.8 / 3.9 |
| aserai_village_m_navalraid | 78 / 115 / 163 | 6.3 / 22.9 |
| empire_village_003_navalraid | 15 / 41 / 101 | 4.1 / 12.9 |
| empire_village_x_navalraid | 53 / 177 / 323 | 13.0 / 18.0 |
| (towns) nord_town_b / aserai_town_d / empire_town_h | 149 / 151 / 61 (p50) | 12.5 / 4.5 / 4.3 |

**Settlement scenes.**
- 125 of 225 town, castle, village and shipyard scenes switch the global water on at their own level.
- Their materials include `wat_naval_*river*_g`, `wat_river_*_g`, `water_flowing_vlandia_village`, canal, lake and ditch
  water.

**Local water bodies exist and are used for water above the global level:**
- **Prefab.** `water_plane` (`Native/Prefabs/editor_contents.xml`):
  - physics `bo_editor_plane`, mesh `editor_plane_high`;
  - native script `water_body` with the variable `Water Prefab`.
- **Local materials.** `Native/ModuleData/water_prefabs.xml` lists the local (`IsGlobal="false"`) ones: Muddy Puddle,
  Clear Puddle, Canal Green, Canal Dark Green, Canal Clean and Main Map Sea. Scenes also override the mesh material
  (`wat_canal_clear_2`, `water_plane_vlandia_village_n`, `wat_puddle_clear`).
- **Every War Sails water prefab is global (`_g`)**, so the naval river looks exist only as global water.
- **Shipped uses:**

| scene | global water | local planes |
|---|---|---|
| khuzait_town_f | off | one plane of **1,652 x 484 m** at z 51.2 (a river or lake beside the town) |
| aserai_town_e | 2.4 | 2 planes at 29.5 |
| battle_terrain_biome_048 | 39.1 | 10 planes at 64.8-142 m, some **tilted up to 0.33 rad** (rapids) |
| battle_terrain_biome_089 | off | stepped planes at 2.0 / 6.9 / 11.7 / 16.2 / 21.1 m, tilted 0.1-0.15 rad: **a cascading river** |
| sea_bandit_d_sv | 360 | 11 canal planes from 355 to 444 m, tilts up to 0.94 rad |
| SandBox Main_map | off | 8 planes for its lakes |
| mp_siege_map_010, mp_skirmish_map_014, mp_sergeant_map_018 | | moats and ponds |

**Flowing-water look:**
- **Materials.** `Native/EmAssetPackages/water/water_materials` has `water_flowing`, `water_downslope_river`,
  `water_river`, `river_01`, `river_alt`, `water_flowing_vlandia_village` and `water_river_battle_terrain_016`.
- **Meshes.** `river_plane_a`-`e` (`natural_landscapes.xml`; e.g. `sturgia_village_l`, material `water_plane_bora`).
- **Falls.** `waterfall_a` / `waterfall_a_single` (`natural_rocks.xml`; physics `bo_waterfall_a`, with splash, dust
  and foam particle children; used in 7 scenes).
- **Sounds.**
  - ambient emitters with `event:/mission/ambient/detail/river_01`;
  - prefabs `detail_river_01_sound`, `detail_river_02_sound`, `lake_ambient_sound`, `detail_waves_lake_sound`.
- **Flow on global water** comes from the scene's `flowmap.dds`. Only scenes with rivers ship one (22 scenes, all
  512² G16R16F).

### 2.2 What the engine does (TaleWorlds.Native.dll, v1.5.5 RVAs)

- **`Scene.GetWaterLevelAtPosition(pos, useWaterRenderer, checkWaterBodyEntities)`.** The thunk at `0x4BF4D0` calls
  `0x1B1EA0`:
  1. It starts from `level = scene+0x4314`, the one global water level.
  2. With `useWaterRenderer` and a water renderer present (`scene+0x628`), it adds the wave height at `pos`.
  3. With `checkWaterBodyEntities`, it casts a physics ray at `pos` through the physics world (`scene+0x2be0`,
     `+0x598`, vtable `+0x178`), filtered to **WaterBody** bodies (`BodyFlags.WaterBody = 0x100000`).
  4. If the ray hits, the result is `max(hit z, level)`.

  A local water body is therefore just a physics plane with that flag, plus a water-material mesh.
- **`Scene.GetBulkWaterLevelAtVolumes`.** The thunk at `0x4BF540` jumps to `0x1B22F0`, which uses the global level:
  - with the wave renderer active (`renderer+0x810698`), it spreads tasks (`0x2F8410` → sampler `0x2F7E70`) that add
    the wave height;
  - otherwise it applies the flat global level to every volume.
  - **There's no water-body query.**
- **War Sails.**
  - `NavalPhysics.FillWaterHeightQueryResultsIterative` (the ship's buoyancy) calls `GetBulkWaterLevelAtVolumes`.
  - Oars, wakes, flotsam, sinking, AI steering and deployment call `GetWaterLevelAtPosition(..., true, false)`: they
    **pass false for water bodies** at every call site but one. The exception is `NavalShipsLogic` (spawn height,
    around line 970), which passes true.
  - A ship spawned over a local plane is therefore put on it, then falls through to the bed.
- **Currents.** `GetWaterSpeedAtPosition` (`0x4BF4F0` → `0x1B2010`) is used only by `ShipWaterEffects` (spray and
  foam). Currents don't push ships.
- **No runtime level change.** `Scene.GetWaterLevel` reads `+0x4314`; there's no setter. `SetWaterStrength` is live.
  Writing `+0x4314` would move the whole sea, flooding every coast in view, so it can't serve a river.
- **`SetWaterSDFClipData` / `RegisterWaterSDFClip`** clip the global water inside ship hulls (per-entity SDF slots). They
  don't affect local planes.
- **The river generator (`0x3C9FA0`)** writes `/river_triangles.bin` and builds `water_body` / `snapped_water_body`
  entities and a `tri_meta_mesh` with `worldmap_river_mat`. It fails with "You must give a valid FlowMap texture and
  NormalMap texture to Generate rivers!". This is the campaign map's river tool, which explains the file (3.1).
- **Swimming.** `Agent.MovementMode` has Land / WaterSurface / WaterDiving (War Sails swimming). Whether its native
  check sees local water bodies is unverified (spike R1).

### 2.3 Answers

| question | answer |
|---|---|
| Can a scene have water at several heights? | **Yes, as local water bodies**, flat or tilted, at any height, as native scenes do. Only one **global** (simulated, wave-rendered, ship-floating) level exists. |
| Is there a flowing-water shader? | Yes: global water flows by the scene flowmap (river_bt scenes). The local materials `water_flowing`, `water_downslope_river`, `water_river` and `river_01` exist; whether each works on a local plane is spike R1. |
| Can War Sails' simulated water exist at several heights? | **No.** One level per scene, set at load. |
| Can ships float on a river plane above the sea? | **Not natively.** Buoyancy ignores water bodies, but the query can be offset by position, and the hull clip is in the water shader, keyed to world position: see 2.4 (2026-11-01), which replaces the earlier "likely reject". Live spike wanted. |
| So? | Navigable rivers must be at sea level, so they're carved near the coast. Inland rivers are stepped local planes: ships stop at a head of navigation, and mirrored fleets above it are kinematic visuals. |

### 2.4 Ships above the sea: spike R4 read again (S5, 2026-11-01, static only)

**Verdict: go for a live spike.** The earlier "likely reject" (2.3, R4) assumed the hull clip only works on the sea. The shader sources say otherwise, so it may not need replacing. If the spike passes, rivers can run at the land's own height, sloping gently like real ones, and the deep cuts go. Nothing here has run in game. All addresses are for stamp 0x6ac88eb2.

**The height query: a few native sites, not spread through the managed code**

| Path | What it does | What it would take |
|---|---|---|
| Buoyancy: `NavalPhysics.FillWaterHeightQueryResultsIterative` → `Scene.GetBulkWaterLevelAtVolumes` → `0x1B22F0` | The one managed call. Reads `+0x4314` once into `xmm3` at `0x1B2309`, for all of that ship's floaters, on both its wave and flat branches | One cave at `0x1B2309`: the level at the ship's frame origin (`r9`). **One level per ship per call**, so a step under a hull is one jump, not a tilt |
| The other 49 managed `GetWaterLevelAtPosition` calls (oars, wakes, spray, flotsam, AI, sinking) → `0x4BF4D0` → `0x1B1EA0` | `level = +0x4314`, plus the wave at that point, plus a water-body ray only when asked. Callers pass `false` for the ray | One cave at `0x1B1EDA`. Managed code needs no change |
| Copies of the same code in native | About 8 more sites have the same load then the same wave call: `0x2E9C30`, `0x2EB220`, `0x5F9F90`, `0x64CC40`, `0x6518E0`, `0x666030`, `0x6699D0`, `0x418840` | Same cave at each once they're traced. `Mission.GetWaterLevelAtPosition` is probably one of them (unconfirmed) |
| Direct comparisons | `0x65FC20`, `0x6642D0`, `0x664720` compare against `+0x4314`. They sit in the agent code's address range, so they may be the swim check (unconfirmed) | Needed for men overboard, not for floating |

**So yes, the query can be offset by position.** It can read a world-sized level table, filled by the builder and read from native code with no managed call, so worker threads are safe. Waves need one rule: where the table says "river", the query should drop or scale the sea's wave height, or the ship bobs on waves it isn't showing.

**The hull clip: it's in the shader, keyed to world position, not to the sea**

- `Shaders/Sources/water_surface_macro.rs:425-441`: for each of 16 slots, `sdf_frames[i]` turns the pixel's **world position** into hull space and samples `texture14`; inside the hull it draws the refraction instead of water. The test has no sea level in it, so it follows the ship at any height.
- Vertex stage, `water_surface_macro.rs:147-165`: with `PROJECTED_GRID` it builds the camera's grid at `g_world`'s z. **Without it, it's `mul(g_world, In.position)`: an ordinary mesh with an ordinary transform.**
- So the question is what a plain mesh entity does when it carries a global material (`wat_naval_river_green_g` and the others in `NavalDLC/ModuleData/water_prefabs.xml`) instead of today's `wat_canal_clear_2`, which uses the `watermap` family with no hull clip (`watermap.rsh` has no SDF).
- If that works, the clip comes free, and the same shader's foam and wake lookups may too, since `wake_*` are names in the same native renderer. I haven't traced how wakes are sampled.

**Not established by reading:**
- Whether the material's flags and the engine let a global-water material draw on a plain mesh, and whether it gets `PROJECTED_GRID` off. Materials are in binary packs I didn't decode.
- Whether `sdf_frames`, `texture14` and the wave textures are bound outside the sea's own pass. `RegisterWaterSDFClip` and the bind site weren't traced.
- GPU cost: this shader is tessellated and refracts, so it should only be used near the camera, with today's cheap planes beyond.

**If the material route fails, in order:**
1. **A plane that stops short of the hull.** Rebuild the tile under each ship with a hole just inside the hull outline, using the runtime mesh path (R5). At most 16 ships a fight. Practical, but the outline is an approximation.
2. **Our own shader on the plane.** The SDF block is short, but this means a shader we ship. I haven't checked how a module can add one.
3. **Moving the sea with the player (writing `+0x4314`).** Rejected as a main route: it lifts the sea for anyone who can see a coast, and only one level exists a frame.
4. **Floating the hull a little high.** A last resort: raises the ship by a few tenths of a metre so the deck clears the plane.

**What breaks at a change of level**

- **A step under a ship:** one level per ship means a sudden jump, and physics shows that as a lurch. So sailable reaches can't have weirs in them.
- **Instead, a surface that slopes.** Real rivers fall steadily. The table holds a smooth W(s) with a maximum gradient, and the water mesh is a tilted ribbon (R5). The ship's height follows it without a step. `rivers.plan`'s 344 weirs on the mini world's 56 km are too many, so sailable reaches need their own profile: no steps, a gradient limit, and only as much cut as that limit forces. How much that is comes from the whole-map run.
- **Two levels in one view:** the sea at its level, each river at its own. The sea's level doesn't change, and it's under the ground inland, so the rivers don't touch it. The join is at the mouth, where the slope reaches the sea.
- **Crossing a plane's seam:** tilted pieces must meet exactly (R5's ribbon, not rectangles).
- **Tilted water:** the vertex stage takes any transform, and displacement only moves z. Not seen yet.

**Effects, as far as I can read:** spray and foam particles use `GetWaterLevelAtPosition`, so the cave fixes their height. Rope, oars and flotsam the same. Currents don't push ships anyway (2.2). Underwater camera, men overboard and floating loot depend on the direct readers above. Campaign navigation is untouched.

**What it would take**

| Step | Work |
|---|---|
| Spike 1: material on a plain plane | No code beyond a scene or runtime entity. 10 minutes in the queue |
| Spike 2: level table and the two main caves | Small: same style as our other engine patches, behind a switch |
| Spike 3: a ship on it | Existing ship spawn test, one bridge-free straight, one bend |
| Then the builder | Sailable reaches get a smooth W(s), ribbon meshes and the level table, behind a flag |

**First test (R4a):** in the world, at a dry spot about 30 m above the sea, one plain `editor_plane_high` entity of about 200 x 200 m with `wat_naval_river_green_g`. Look from a low view. **Pass:** water draws with waves at that height, with no errors. **Then R4b:** the two caves, and a live ship placed on it: does it float, and is the inside of the hull dry? **Fail at R4a** goes to fallback 1 above. Both fit in the 15-minute queue.

## 3. River geometry (question 1)

### 3.1 Sources, decoded

**`NavalDLC/SceneObj/Main_map/river_triangles.bin`** (1,057,044 bytes, parsed exactly to the end):

```
u32 count (2,210)
per triangle: 3 x (i32 col, i32 row)        corners on a 1024 x 1024 grid
              u32 k                         grid points inside the triangle
              k x (i32 col, i32 row, 3 x f32 barycentric weights)
```

- **Grid.** Cell = 1040 / 1024 = 1.0156 map units = **50.8 m in the world**: the battle-index grid. Fitting against
  the navmesh gives scale 1.015 and offset +0.5 cell. Without the scale the overlap is 18 %; with it, 57 %.
- **Coverage.** It's the campaign map's **visible river mesh footprint**:
  - 41.1 km² in the world, 49,758 samples (18,658 distinct cells);
  - it covers 93 % of River/UB faces and 62 % of NonNav faces (99 % and 86 % within 38 m);
  - 34 % of it lies over other land: banks, and upper reaches that the navmesh leaves as land (e.g. the northern
    river above map y 66).
- **Width:** p10/50/90 64 / 242 / 394 m.

**`NavalDLC/SceneObj/Main_map/navmesh.bin`**
- Face types River (11), UnderBridge (25) and NonNavigableRiver (22) give the **semantics**: navigable, bridge,
  non-navigable/ford.
- Plus connectivity to the sea: 657 of 973 River faces in the sea component; one land-locked system of 321 faces at
  map x 825-939, y 141-435 (NAVAL_WISHLIST notes B.3).

**`NavalDLC/SceneObj/Main_map/flowmap.dds`**
- 512 x 512, D3DFMT 112 (G16R16F): two half floats per texel = flow (x, y) in map axes.
- It covers **exactly the 1040-unit map**, rows = +y, no flip: 101.6 m per texel in the world.
- 100 % of River texels have a flow over 2 (12 % of land texels). Flow on rivers is 5-9.
- The direction **points downstream**: the cosine with the downstream direction of our network has a mean of 0.88,
  over 0.5 on 95 % of cells.
- It also carries the sea currents. The campaign reads it as **wind** (`MapScene.GetWindAtPosition` ←
  `Scene.GetWindFlowMapData`, used by `NavalDLCMapWeatherModel.GetWindForPosition`).
- ROADS_DESIGN 2.1 lists it as "rivers' geometry"; it's the flow field, which happens to trace the rivers.

### 3.2 Building the river network (`river_data.py`, new)

1. **Mask** at 12.7 m (the height grid):
   - `M = navmesh River | UB | NonNav` ∪ `river_triangles` footprint (scale 1040/1024, +0.5 cell);
   - each texel labelled navigable (River/UB), non-navigable (NonNav, or triangles only) or bridge (UB);
   - sea texels (CoastalSea/OpenSea) as sinks.
2. **Centrelines.**
   - Distance transform of `M`, then its ridge (medial axis).
   - Thin to one-pixel lines, trace into polylines at junctions, and drop spurs under 150 m.
   - Smooth with Chaikin, then resample at 10 m.
3. **Width** at each centreline point = 2 x the distance to the mask edge (the campaign band, `w_band`). The channel
   width is chosen from it in 4.2.
4. **Flow and order.**
   - Sample the flowmap along each polyline and orient it downstream (majority vote of the flow · tangent).
   - Breadth-first distance to the sea along the network gives `s` (distance from the mouth) per point, and
     Strahler order from the junctions.
   - The land-locked system gets its outlet at its lowest point and is never navigable.
5. **Continuity to the sea.** A mouth is the last point of a sea-joined line:
   - extend it 200-400 m into the sea along the flow, so the channel opens into deep water;
   - where a navigable line stops short of the sea (map gaps, 3 % of river texels lie under the sea), join it along the
     steepest descent of the bed field to the nearest sea texel;
   - NonNav lines join their parent river at the nearest centreline point.
6. **Reaches.** Split each river at:
   - junctions;
   - bridge sites (49 entity sites, ROADS R0 reader);
   - settlement anchors (5.3);
   - the head of navigation (4.1).

**Output:** `native_rivers_<scene>.tsv`: one reach per line with id, river id, kind (navigable / upper / ford / bridge),
downstream reach, `s0`, `s1`, and points `x, y, w_band, w_channel, bed z, water z, flow x, flow y`. Plus a preview PNG.

## 4. Water plan

### 4.1 Navigable reaches (global water, sea level)

The channel is navigable from the mouth up to the **head of navigation**: the first point where keeping the bed at
`sea - D` would mean lowering the valley floor by more than a budget X, or (decision 4) the first bridge. The minimax
path of the bed from the sea, over navigable faces only, gives:

| X (max valley lowering) | share of navigable river cells reached | approx. centreline km | farthest inland | cut to bed sea-5 m p50 / p90 | settlements beside it | UB sites on it |
|---:|---:|---:|---:|---|---|---:|
| 6 m | 9 % | ~12 km | 4.6 km | 5.6 / 9.6 m | 10 (7 villages, 2 castles, 1 port) | 8 |
| 10 m | 15 % | ~19 km | 5.4 km | 8.5 / 13.7 m | 14 (+1 town, 2 ports) | 9 |
| **15 m** | **20 %** | **~26 km** | **6.6 km** | **10.9 / 17.4 m** | **16 (2 towns, 2 castles, 10 villages, 2 ports)** | **10** |
| 25 m | 41 % | ~53 km | 11.5 km | 19.1 / 27.3 m | 33 (4 towns, 23 villages, 4 ports) | 18 |
| 40 m | 52 % | ~67 km | 13.6 km | 21.9 / 35.3 m | 40 | |
| unlimited | 69 % | ~88 km | 22.9 km | 26.0 / 52.6 m | 50 | 27 |

- **Recommended: X ≈ 15 m.** It gives estuaries a few km deep with lowered valleys, a cut of about 11 m median, and
  ships reaching 16 river settlements.
- Beyond 25 m the valleys become canyons 20-50 m deep through the stitched relief. That's natural in Nord fjords but
  not in Vlandia or the Empire.
- **The water** is the scene's global sea plane (`wat_naval_sea_g`, 26.9 m).
- **Its look** is the sea's: one material per scene. Two mitigations:
  - the flowmap (4.4) makes it flow downstream;
  - `SetWaterStrength`, which is live, can calm the waves while the player is on a river reach (river_bt scenes use
    0.6-0.8, wind dependency 0).
- **Campaign mismatch.** Campaign fleets sail up to about 22 km inland. Above the head of navigation, the world shows
  mirrored fleets as kinematic visual ships on the local planes (7.3).

### 4.2 Channel size

| kind | water width | centre depth | from |
|---|---|---|---|
| navigable reach | `clamp(0.6 · w_band, 50, 150 m)`; up to `w_band` in the last 1 km (estuary) | 4-6 m (bed sea-5 m), so at least 2 m over at least 30 m of width | native river villages: 41-180 m wide, 3.3-6.3 m deep; ships need 15 m, 30-40 m to pass |
| upper reach (River faces) | `clamp(0.4 · w_band, 25, 80 m)` | 1.5-3 m | navalraid and river_bt shapes, scaled down inland |
| NonNav stream | 10-30 m | 0.5-1.2 m | |
| ford (on a NonNav or upper reach, where a T3/T6 road crosses, ROADS 5.4) | 15-25 m strip | at most 0.5 m | |
| bridge site | narrowed to 25-60 m over 150 m (rivers narrow at crossings) so 1-3 native spans reach | as reach | 5.4 |

The rest of the campaign band, beyond the channel, becomes floodplain: meadow, reeds and mud. So the map's 190 m bands
stay visible as valleys, not as 190 m of water.

### 4.3 Upper reaches (stepped local planes)

- **Water surface.** `W(s)` per river, non-increasing downstream. It starts from the smoothed bed profile and is fitted
  by pooling:
  - each **pool** is a flat stretch whose W sits 1.5-3 m above its lowest bed;
  - a **step** goes where the bed drops more than about 1.5 m within 100 m, or every 400-1,000 m (p50 gradient 3.4 m/km
    gives a 1.5-3 m step every 0.5-1 km).
  - Settlement anchors fix W at their location (5.3). Conflicts are resolved by isotonic regression along the river,
    which changes the fewest anchors.
- **Steps:**

| drop | treatment |
|---|---|
| under 1 m | tilted plane (rapid), 1-3°, as biome_048/089 |
| 1-3 m | weir: the next pool's plane ends in a short tilted plane, plus a line of `natural_rocks` boulders and white water. Particles copied from the `waterfall_a` children. |
| over 3 m | `waterfall_a` (or `_single`, scaled to the drop), splash and dust, with a sound emitter |

- **Planes.**
  - One `water_plane` (scaled rectangle) per straight stretch. Bends are split so planes don't overlap in open water
    (overlapping transparent planes double-blend; spike R1).
  - Edges are buried under the banks: the bank top is at least W + 0.5 m wherever the rectangle runs past the channel
    (checked offline).
  - If rectangles can't follow tight meanders, a runtime ribbon mesh per reach (`Mesh.CreateMesh` + `AddFaceCorner` /
    `AddFace` under `LockEditDataWrite`, with a water material) plus one WaterBody plane for queries (spike R5).
- **Material.** A module prefab `cwe_river_water` = `water_plane` with `Water Prefab` "Canal Green" or "Canal Clean"
  (or a flowing material, depending on R1), tinted per culture:
  - north: dark green;
  - Empire and Vlandia: green;
  - Aserai and Khuzait: brown, as their river_bt scenes.
- **Placed by the builder** as baked static entities (as bridges and settlement pieces are): a few hundred in all.

### 4.4 The flowmap

Copy `NavalDLC/SceneObj/Main_map/flowmap.dds` into the world's scene folder:
- it's 1 MB and already in world coordinates;
- it carries river flow and sea currents (spike R2: does the global water flow by it, and does
  `GetWaterSpeedAtPosition` return it).

Optional later: repaint river texels from our centrelines, so carved navigable channels flow exactly along their
course (101.6 m texels are coarse for a 50-150 m channel).

### 4.5 Lakes

- The War Sails navmesh has no Lake or Water faces. Its inland waters are sea faces, already at sea level and watered
  today.
- Lakes in W0 are therefore only settlement ponds and moats (5.3), plus optional pools on the land-locked river system.

## 5. Carving (question 2)

### 5.1 Profiles

- **Bed along the river.**
  - Navigable: `bed = sea - 5 m`, rising to `sea - 3 m` near the head of navigation.
  - Upper: `bed = W - depth(kind)`.
  - Mouths deepen to `sea - 8 m` over the last 300 m, so ships clear the bar.
- **Cross-section** (distance x from the centreline, half-width h = w_channel / 2):
  - **channel** (|x| ≤ h): `z = bed + (W - bed) · (|x|/h)^2.5`. A flat-ish bed with shelving sides, as the native
    flat beds with 2° shelves.
  - **bank** (h < |x| ≤ h + b, b = 6-20 m by culture and slope): it rises to `W + bank_h`, with `bank_h` 0.8-2.5 m
    (higher on the outside of bends).
  - **floodplain** (out to the band edge `w_band/2 + 40 m`): `W + bank_h + 0.2-1.5 m` of noise. Along navigable
    reaches it's the lowered valley floor.
  - **valley wall** (out to `+ L`, L = `max(150 m, 4 x cut)`): a cosine blend from the carved surface back to the
    original terrain, slope-limited to 18° (rock above 24°, as today).
- **Grid resolution.**
  - The height grid is 12.7 m, so a channel under about 38 m (3 vertices) can't be carved crisply.
  - The water width is set by where W meets the bank, not by the grid. A narrow stream is a 2-3 vertex trough with W
    0.5 m above its bottom vertex: the triangle intersection draws a crisp narrow water edge.
  - Stream beds get `pebbles_flow` and boulders; the near tier gets rocks.
- **Smoothing.**
  - The centreline is smoothed with Chaikin, and bend radius ≥ 2 x the channel width.
  - The bed is smoothed along s (window 200 m) after anchoring.
  - Final heights in the corridor are smoothed with a 3x3 box only outside the channel, so banks keep their shape.

### 5.2 Order in `build_native_scene.py`

Today: heights → settlements (with `lock`) → slope limit → roads → ground → navmesh. The new order:
1. Heights from cells, as today.
2. **River plan** (`rivers.plan`): network, W profile, heads of navigation, anchors from candidate settlement levels.
3. **Settlements**, with `world_sea` generalised to `world_water` = W at the anchor (5.3).
4. **River carve** (`rivers.carve`) on everything outside `lock`: channel, banks, floodplain and valley blend.
   Settlement footprints are never touched.
5. Slope limit (as today; it already skips `lock`). Channel banks are under its 50° limit.
6. Roads. The router treats the channel as a wall except at bridges and fords (ROADS 5.5 cost field: "River and
   NonNavigableRiver are impassable" now means the carved channel).
7. Ground (5.4), navmesh (6.1), entities (water planes, falls, bridges, sounds, flowmap).

The H cache key must include the river plan's hash. River carving adds about 3-6 min to the 60 min whole build.

### 5.3 Settlements on rivers (keeping their terrain intact)

The settlement's own ground inside its footprint stays exactly as harvested: `lock`, as today. Rivers adapt to it.

- **Settlements with their own water** (the scene's water level `sw` cuts its own ground; 285 placed, 117 of them
  inland):
  - On a navigable reach, or on the coast: `dz = sea - sw`, the existing coastal rule. The valley lowering meets the
    settlement's level.
  - On an upper reach or away from rivers: `dz` stays land-matched (as today), and the settlement gets **local water
    planes at `sw + dz`**:
    - one rectangle per connected wet region of the scene (from the harvested heights: the wet mask's oriented
      bounding boxes), kept inside the footprint;
    - its original material when that is a local one; else a river or lake local material by the scene's culture.

    That level becomes the river's anchor W at that point, so the world river passes through at the same height.
    **This alone fixes the 117 dry settlements** and doesn't need the river network (phase V2a).
  - **Inlet and outlet.** Where the scene's wet mask crosses the footprint edge, those points (after rotation and dz)
    become fixed points of the centreline. The world river is bent through them with a smooth detour of at most 600 m.
    Inside the footprint the scene's own channel carries the water: no carving.
  - Optional (decision 5): rotate river scenes within ±60° so their channel axis follows the world river. That moves
    the gate away from the campaign gate direction, so it's off by default.
- **Settlements without water beside a river** (e.g. village_EN3_3 on empire_village_t): the centreline is pushed out
  to at least `radius + 40 m` from the centre, and the blend ring keeps the settlement's edge. A village 20-80 m above a
  lowered river stands on a bluff, as river towns do.
- **Ports.** Six placed port scenes lie beside rivers (town_V3_port, town_ES3_port, town_EW1_port, town_EW6_port,
  town_N4_port, town_A7_port):
  - on navigable reaches they get `dz = sea - sw`, so their docks float (NAVAL_OPEN_WORLD section 2 asks for this);
  - above the head of navigation (e.g. town_EW6_port, 74 m above the sea today) their docks get a local plane and
    moored visual ships only.
- **Stitched battle tiles.**
  - Outside the corridor the relief is untouched.
  - Inside the corridor the carve replaces the tile relief. The tile's own ground weights are overwritten by the
    river roles (5.4) across the channel and banks, and blended across the floodplain.
  - Option for later: sample the culture's river_bt scene as a "river tile". Its bank micro-relief and ground weights
    are laid along our centreline in channel coordinates (s, x), the native way of getting real-looking banks.

### 5.4 Ground roles and slices

| zone | roles (NATIVE_GROUND_DESIGN 3.2 palette) | flora |
|---|---|---|
| under water, deeper than 1 m | base_soil (mud) | none |
| bed under 1 m and stream beds | pebbles_flow (the native "Flow" layer) | small rocks only |
| waterline ±1 m | sand (south) or pebbles_flow (north), mud as base_soil | none |
| bank and floodplain | short_grass / meadow_grass by region, plus a **new `reeds` flora role** (river_bt_nord_01 `Reeds`: `flora_water_juncus_a`, `flora_water_reed_mix`) in a 2-10 m band above W on slack water, inner bends and pools | reeds, native density in the near tier |
| valley walls over 24° | rock (as today) | none |

- **Slots.** All 16 are in use; ROADS wants one for `road_paved` by folding `nord_rock` into `rock`.
  - `reeds` needs one more. Fold `sand` into `earth_steppe`; NATIVE_GROUND section 5 already lists that fold. Beach
    sand then uses `earth_steppe` or `pebbles_flow`.
- **Slices.** 60 of the 154 land nodes are touched by rivers, so reeds add at most **+60 slices** (pebbles_flow and
  base_soil are already present in most nodes). The budget becomes 1,644 + about 46 (roads) + 60 = about 1,750 of
  1,900.
- **Flora.**
  - Flora is set to 0 under W and on the waterline band (the existing sea-floor rule, now against the W map).
  - Trees are cleared 5 m beyond the bank, except riverside willow and alder kinds where the map forest has broadleaf.
  - Reeds go in the far budget at the usual square-root scaling, and the near tier (FloraStream) gives native density.

## 6. Navigation (question 4)

### 6.1 Navmesh around rivers

- **Grid navmesh.**
  - `grid_heights` keeps a face when `NH > sea + 0.3`. That generalises to `NH > W(x, y) + 0.3`, with W the
    water-surface map: sea level on navigable reaches, the local plane height elsewhere.
  - The channel becomes a hole, and the banks keep faces down to the waterline.
- **Fords.** At ford sites the rule becomes `NH > W - 0.6`: faces across the 15-25 m strip, 0.3-0.5 m under water,
  with their **own face id** from a reserved range. That allows disabling them for floods (7.4).
  - **Never use id 1.** Our settlement navmesh keeps id 1 on about 2.0 M faces (NATIVE_GROUND 8), and War Sails uses id
    1 for ship-lane faces (6.4).
  - Spike R6: do agents and horses walk in 0.5 m of water, or switch to swimming?
- **Walkers and parties.**
  - Campaign parties never cross River or NonNav faces except at UnderBridge (Bridge and Fording faces don't exist on
    the War Sails map).
  - Walkers following campaign positions will path to bridges, like the parties. Our planned path distance is the only
    trusted measure (memory note: navmesh findings).
  - Fords are for the player and local walkers only (ROADS 5.4).
- **In water.** Agents knocked into a navigable reach are in global water, where War Sails swimming applies. In local
  planes it's unverified (spike R1).

### 6.2 Bridges (with ROADS_DESIGN 5.4 and R4)

- **Sites.** The 49 native bridge-entity sites, at their positions and orientation (ROADS R0 reader).
- **Span.** Each site's channel is narrowed to 25-60 m (4.2), so it takes 1-3 spans:
  - `stone_bridge_wide` + `_extension` + `stone_bridge_end`;
  - `empire_bridge_*` modular for Empire T1;
  - `stone_bridge_battania` for Battania, Nord and Sturgia;
  - `bd_village_bridge` for T3.
  - Measuring the span length of each prefab is V5's first task (mesh bounds or one in-game look).
- **Deck navmesh** like settlement bridges:
  - a strip of faces at deck height with 8-12 m ramps, joined to the grid navmesh at both banks with the existing
    stitching (`settlement_nav`);
  - own id range;
  - the channel faces under it are already holes.
- **Baking.** Baked as static groups with physics (bridges need collision and navmesh), streamed with
  `NativeSettlementLoader` ShowRadius as ROADS section 8 says.
- **On navigable reaches**, 10 of the 30 UnderBridge clusters at X = 15 m, ships meet the bridge (decision 4):
  - native stone bridges give 4-7 m of clearance and masts are taller, so live ships stop;
  - the campaign lets fleets pass under (UnderBridge is naval-valid).

### 6.3 Fords

- **Sites.** ROADS 5.4: T3/T6 links cross NonNav faces where the band is ≤ 40 m. Add NonNav reaches whose W profile
  is under 1 m deep.
- **Build.** Bed raised to `W - 0.4 m` over the strip, painted `pebbles_flow`, with flat stepping stones
  (`natural_rocks` small rocks) and `puddle` decals at the edges. Ford navmesh faces as in 6.1. The local plane spans
  the ford (the water stays continuous).

### 6.4 Ships on navigable reaches

**Status (2026-10-17, S5, branch `claude/river-ships`): written and compiled, not yet run.**
- `tools/world/ship_lanes.py` builds the lanes from the carved world: river centrelines where the bed is at least
  2 m under the sea and the water at least 15 m wide, joined, and kept only if they reach a mouth.
  - It writes `native_ship_lanes_<scene>.tsv`.
  - Offline on cwe_naval_full: 13.5 km of lane (0.5 km shallow), 33 mouths, 20 heads of navigation (2 at bridges,
    18 where the bed rises).
- Runtime: `Gameplay/Naval/RiverLanes` and `RiverShips`, behind `battle_settings.txt` `river_ships=1`; test
  `play:riverships`.
  - A* routing over the lanes; the mirror's AI fleets steer along them.
  - The current (a force towards 1.1 m/s downstream mid-channel).
  - Calm water (strength 0.7) while on a river.
  - The river pilot (Ctrl+R) steers along the lane to the head or the mouth.
  - Warnings at heads of navigation, with Ctrl+B to go ashore and Ctrl+G to portage.
  - Embarking on a river bank puts the ship on the lane, heading downstream.
- Not yet: kinematic visual ships above the heads (7.3), campaign gating of deep hulls (decision 3).

- **Native sea path-finding can't be used as is.**
  - `NavalShipsLogic.SeaPathfindingEnabled` is set only in naval battles and raids. It also calls
    `Scene.SetAbilityOfFacesWithId(1, false)`.
  - `AIShipController` then finds paths over **id-1 faces** (`SetAbilityOfFacesWithId(1, true)`,
    `GetNearestNavigationMeshForPosition`, `GetPathBetweenAIFaces`).
  - In our world, id 1 is the settlement navmesh. Enabling it would disable or route ships over about 2 M settlement
    faces.
  - War Sails `TeamAINavalComponent` also infers "river battle" from `GetNavmeshFaceCountBetweenTwoIds(1, 1) > 0`,
    which is always true in our world (relevant to naval battles in place).
- **Instead: ship lanes.**
  - The builder writes each navigable reach's centreline, with the channel width, as a lane graph
    (`native_ship_lanes_<scene>.tsv`).
  - A C# A* over it gives waypoints. `AIShipController.SetTargetPosition` is fed one waypoint at a time (the spike
    already drives ships with targets and `PlayerShipController.SetInput`).
  - About 50 lane nodes per 10 km; queries are well under 1 ms.

## 7. Gameplay hooks (question 5)

All of these sit behind `battle_settings.txt` switches, like the road hooks.

### 7.1 River speed and current
- **Campaign.** War Sails already gives River faces +50 % naval speed (`NavalDLCPartySpeedCalculationModel` :218). Land
  parties get -30 % "Fording" on river-type faces.
- **World.**
  - Native currents don't move ships (2.2), so we add the current. Each fixed tick a `MissionLogic` pushes ships on a
    navigable reach along the lane tangent (flowmap direction) with a force that gives 0.5-1.5 m/s of drift (strongest
    mid-channel, weaker in pools).
  - The managed force API on dynamic bodies needs a check: `GameEntity` apply-force calls, or a `NavalPhysics` field.
  - Sailing upstream is slow, downstream fast, which also favours oars in rivers.

### 7.2 Shallow-hull ships
- **Draft is physical.** A hull deeper than the reach grounds on the carved bed.
- **Depth tiers:**
  - navigable reaches deeper than 4 m: every hull;
  - the last 1-2 km below the head of navigation, about 2.5 m: only `CanNavigateShallowWater` hulls;
  - storyline hulls are excluded by id, as NAVAL_WISHLIST 1.2 says.
- **Campaign-side gating** of deep hulls on River faces (a wrapped navigation model) would change native fleet travel,
  so it's decision 3.
- War Sails' own shallow-hull term (+6.6 % on River/Coastal/UB) stays as it is.

### 7.3 Ships above the head of navigation
- **Mirrored campaign fleets** (PartyMirror) on River faces above the head are drawn as **kinematic visual ships**
  (`VisualShipFactory.CreateVisualShip`, no physics; NAVAL_WISHLIST 1.4):
  - set each tick on the local plane's height;
  - pitched on rapids;
  - faded through bridges and falls.
- **The player** can't take a live ship above the head. Options there (decision 2):
  - stop (beach the ship);
  - portage the ship past the step (NAVAL_WISHLIST portage, on a drag track beside the weir);
  - spike R4 (Harmony buoyancy offset).

### 7.4 Floods (WISHLIST_WORLD, Seasons)
- Spring rains raise the **local planes** 0.5-1.5 m for a few days. That's a frame change per plane (`SetFrame`).
- Ford faces are disabled with `SetAbilityOfFacesWithId(ford id range, false)`, and the campaign postfix blocks
  fording (WISHLIST_WORLD).
- The flood-plain flora stays.
- **Navigable reaches can't flood:** the global level is fixed. Estuaries are tidal in reality, so that is acceptable.
- The builder records each reach's flood level: `W + 0.5-1.5 m`, clamped below the floodplain top on settlement
  anchors, so floods never reach a town's streets unless that's wanted.

### 7.5 Embarking on rivers (NAVAL_WISHLIST 2)
- The campaign side works already (River faces are naval-valid; 863 of them border land).
- The world-side physical check becomes concrete:
  - land within 30 m whose ground is ≤ 25° and at most 1.5 m above W;
  - water at least 2 m deep 10-20 m out, from `GetWaterLevelAtPosition(p, true, true)` against the terrain height;
  - only on navigable reaches.
- Upper reaches allow "boats at hand" only with portage (decision 2).

### 7.6 Other hooks the rivers unlock
- Water sources for horses, camps and troughs (WISHLIST_WORLD).
- River sound beds (`river_01` emitters every 150-250 m along the channel, falls at steps).
- Fishing-village dressing (nets, boats; the 23 fishermen villages).
- Fog in river valleys at dawn (WISHLIST_WORLD weather).
- Later, river battles in place on navigable reaches (the river_bt equivalents).

## 8. Cost (question 6)

| item | cost | budget and notes |
|---|---|---|
| terrain heights | no new memory (same grid) | the H cache is rebuilt once |
| weight slices | +60 (reeds), maybe +60 (a separate river-mud role if `base_soil` looks wrong) | about 1,750-1,810 of the 1,900 target (D3D11 hard cap 2,048) |
| global water | unchanged (already present) | navigable reaches add only visible water area |
| local water planes | about 200-400 baked entities for about 130 km of upper reaches (a step every 0.5-1 km) + about 250 settlement planes. Each is a shared mesh with a material instance, KBs of memory. | draw cost is transparent water shading per covered pixel; expect 10-40 live within 2 km, an estimated 0.3-1 ms GPU when a river fills the view (measure, spike R1) |
| WaterBody physics planes | static, one per plane | only touched by `checkWaterBodyEntities` rays; none per frame unless asked |
| flowmap | 1 MB texture | |
| reeds and bank flora | far budget square-root scaling; near tier as other roles | about 0.05-0.07 GB per million instances (NATIVE_GROUND 6) |
| falls, rapids, sounds | about 150 `waterfall_a` and particle groups, about 600 sound emitters | stream particles and sounds within 600 m (as RoadStreamer) |
| navmesh | channels remove grid faces; bridges and fords add about 49 x 40 + 150 x 30 faces | |
| ship lanes | about 1,000 nodes | under 1 ms per query |
| build time | +3-6 min (plan about 1 min, carve about 2-4 min at 12.7 m with numpy, planes and entities under 1 min) | whole build 60 min |
| draw items (131,072 pool, world-build-pitfalls) | planes, falls and emitters stay under 1 % | |

## 9. Plan (question 7)

### 9.1 Phases (ground session, builder first)

Effort is Claude working time. Each in-game run (10-20 min) comes on top, one game at a time.

| phase | work | files | effort |
|---|---|---|---|
| **V0 data** | Readers: `river_triangles.bin` (format in 3.1), navmesh river faces, flowmap; network, widths, flow orientation, `s`, components, mouths; preview PNG | new `tools/world/river_data.py`; `native_ground.py` (TerrainType raster shared with ROADS R0) | 0.5 day |
| **V1 water plan** | Heads of navigation (X), W profiles, pooling and steps, settlement anchors (isotonic), ford and bridge sites (49 entity sites from ROADS R0), reach TSV, `world_check.py rivers` gate | new `tools/world/rivers.py`; `world_check.py` | 1 day |
| **V2a settlement water** (independent quick win) | Local planes at `sw + dz` from each scene's wet mask, for the 117 inland settlements, plus coastal-rule ports on navigable reaches. Module prefab `cwe_river_water`. | `settlements.py` (wet regions from the harvest), `bake_entities.py`, module `Prefabs/` | 0.5 day + 1 build |
| **V2b carve** | Cross-section carve outside `lock`; navigable lowering; `world_water` anchoring in `settlements.apply_terrain`; inlet and outlet routing; build-order change | `rivers.py`, `build_native_scene.py`, `settlements.py` | 1.5 days |
| **V3 ground** | River roles; `reeds` role (fold sand); flora cut under W; allocator priority | `native_ground.py`, `ground_layers.py` | 0.5-1 day |
| **V4 water entities** | Upper-reach planes (rectangles, or ribbons after R5), rapids and falls, sound emitters, flowmap copy | `rivers.py`, `bake_entities.py` | 1 day |
| **V5 crossings** (= ROADS R4) | Bridge spans and deck navmesh at the 49 sites; fords; navmesh dry rule with W and ford ids | `roads.py`, `settlement_nav.py`, `build_native_scene.py` (`grid_heights`) | 1.5 days |
| **V6 runtime** | Ship lanes and AI waypointing; current force; depth tiers; kinematic visual fleets above the head; floods (plane frames, ford ids); river embark check | `src/Gameplay/Naval/RiverLanes.cs`, `RiverWater.cs` (new); NavalWorldLogic hook | 2 days |
| **Spikes R1-R6** | Below; R1/R2 before V4, R3 before V6, R6 before V5 | `AutoTest*` | 1 day + 6 runs |
| **V7 tests** | Below | `world_check.py`, AutoTest | 0.5-1 day |

**Total about 9.5-11 days.** Order:
1. V0 → V1 → **V2a** (one build: the 117 settlements get water);
2. spikes R1, R2, R6;
3. V2b → V3 → V4 → V5 (one build);
4. R3 → V6 → V7.

ROADS R1 (network) can run in parallel. It needs only the bridge sites, which V1 fixes, and its router reads the
channel mask from V1.

### 9.2 Spikes (one small in-game run each)

| spike | question | pass |
|---|---|---|
| R1 local water in our world | A `cwe_river_water` plane 30 m above the sea in cwe_naval_full: does it render with Canal or flowing materials? What does `GetWaterLevelAtPosition(p, true, true)` return? Do agents walk or swim (`MovementMode`)? Overlap look of two coplanar planes; GPU ms when the plane fills the view. | renders; query returns the plane z; GPU under 1 ms |
| R2 flowmap | Copy `Main_map/flowmap.dds` into the scene folder: does the sea and channel water show flow, and does `GetWaterSpeedAtPosition` change along a river mouth? | visible downstream flow; the speed vector follows the river |
| R3 ship in a carved channel | Spawn a live ship (spike path) in a 60-100 m channel at sea level: buoyancy, grounding on a 2.5 m reach, turning in 40 m, the AI ship following lane waypoints, a current force | no grounding at 4-6 m depth; ships turn in 40 m |
| R4 ship on a local plane | See 2.4. R4a: a plain plane with a global water material above the sea. R4b: native caves on the level query and a live ship on it | R4a: water with waves at that height. R4b: floats stable, hull dry |
| R5 ribbon water mesh | `Mesh.CreateMesh` ribbon along a meander with a local water material and a WaterBody plane | renders like the prefab plane; no seams |
| R6 ford | Agents and horses cross 0.4 m of global water and of local-plane water on ford faces | walk; no swim switch; formation keeps its shape |

### 9.3 Tests

- **`world_check.py rivers`** (offline, gate before any game run):
  - every navigable reach joins the sea;
  - W non-increasing downstream;
  - navigable centre depth ≥ 4 m and ≥ 2 m over ≥ 30 m width;
  - upper-reach depths per kind;
  - fords ≤ 0.6 m;
  - **settlement heights inside every `lock` unchanged** (hash per footprint);
  - each plane's rectangle edges buried (terrain ≥ W + 0.3 m wherever the plane is not over the channel);
  - each of the 49 bridge sites has a crossing;
  - slices ≤ 1,900;
  - previews: river map over terrain, per-reach long profiles, three cross-sections.
- **`riverride:<river>`** soak (extends `AutoTestNative`'s ride):
  - ride the banks of one Vlandian, one Empire and one Nord river, mouth to source, at 10 m/s;
  - log frame time, live planes, emitters and particles, and memory per lap;
  - screenshots at the mouth, the head of navigation, a weir, a fall, a bridge, a ford and a river village;
  - pass: no frame over 50 ms from rivers, memory flat across laps (±0.2 GB).
- **`shipriver`:**
  - from a mouth, sail the player's ship to the head of navigation;
  - an AI ship follows the lanes to a river port;
  - log depth under the keel, groundings and lane hand-offs.
- **`play:rivers`** (gameplay harness):
  - a walker party crosses at a bridge and at a ford;
  - a flood disables the ford and the party re-paths to the bridge;
  - the embark prompt appears on a navigable bank and not on an upper reach.
- **Regression:** play:all, interiors, big2000.

### 9.4 Decisions for the user

1. **How far inland ships sail (the lowering budget X, 4.1).**
   - (a) X ≈ 6-10 m: short estuaries (up to about 5 km), shallow cuts of about 6-9 m.
   - **(b) Recommended: X ≈ 15 m.** Ships reach about 6.6 km inland and 16 river settlements; cuts are about 11 m
     median, 17 m at p90.
   - (c) X ≈ 25 m: 11.5 km, 33 settlements, but 19-27 m deep valleys through the stitched relief.

   Native campaign fleets go up to about 22 km. Beyond the head they're shown as kinematic visuals.
2. **What the player can do above the head of navigation.**
   - **(a) Recommended:** the ship stops; beach it or portage past the step (NAVAL_WISHLIST portage).
   - (b) Pursue spike R4 (ships float on local planes with a Harmony offset), accepting the visual defects.
3. **Deep hulls on rivers in the campaign.**
   - **(a) Recommended:** native, so every hull may use River faces. In the world, physics decides: they ground on
     shallow reaches.
   - (b) Gate deep hulls off rivers in the campaign too: a wrapped navigation model, which changes native fleet routes.
4. **Bridges on navigable reaches** (about 10 of 30 UnderBridge clusters at X = 15 m).
   - **(a) Recommended:** the first bridge is also a head of navigation (as London Bridge was). Live ships stop there,
     and mirrored fleets fade through.
   - (b) Ferries instead of bridges below the head (roads cross by ferry).
   - (c) Compose high bridges from native pieces (an art check; may not exist).
5. **River width.**
   - **(a) Recommended:** channels of 50-150 m (navigable) and 25-80 m (upper) inside the campaign's 140-270 m band,
     the rest floodplain, as native river villages.
   - (b) Water filling the whole band, as river_bt scenes: faithful to map scale but very wide inland.
   - Optional: rotate river settlements to align their channel with the world river (5.3; moves gates).

6. **Minor streams (decided 2026-10-15, user: "Just big rivers for now": NOT built; big rivers only. Revisit after the playtest.)** The network is the campaign
   map's own rivers: about 8 systems, 183 km of centreline over 2,700 km². That is right for the big rivers of a
   compressed subcontinent, but the regions Calradia borrows from (Balkans, Anatolia, Rhine-Loire, the north) have a
   stream in every valley, and the world has none. Option: a minor-streams tier from the terrain's own drainage (flow
   accumulation on the height grid). Density by culture: dense creeks for Vlandia, Battania, Sturgia and the Empire;
   few slow streams for the Khuzait; dry wadis for the Aserai. 3-15 m wide, fordable, carved and watered like the upper
   reaches. Cost: about +1-2 days and more water entities. Not built until decided.

## 10. Risks

- **Local planes in our world (R1).** Material look, overlap and transparency sorting with the global sea at the head
  of navigation. Mitigation: put the head at a weir, so the step and foam hide the seam.
- **Global water look in rivers.** One material, `wat_naval_sea_g`. Mitigations: calm it with `SetWaterStrength`
  near rivers, and copy the flowmap. A per-region material swap would need native RE.
- **Lowering valleys moves terrain under battle tiles and next to settlements.** Settlement footprints are locked and
  the blend ring absorbs the edge, but bluffs up to 20-30 m appear next to navigable reaches at X ≥ 15 m.
- **12.7 m height grid.** Streams under about 38 m are troughs, not crisp channels. Water width comes from W, and
  rocks and decals carry the edges.
- **Ship id-1 conflict.** Any code path that turns on War Sails sea path-finding in our world (naval battles in place)
  must first move settlement faces off id 1, or never enable it (6.4).
- **Fords and swimming (R6).** If agents switch to swimming in 0.4 m of water, raise the ford beds to W - 0.2 m and
  make the ford navmesh slightly above the water.
- **Flowmap resolution.** 101.6 m texels against 50-150 m channels: flow direction is right, cross-profile flow is
  not. Repaint river texels later if R2 shows artefacts.
- **The land-locked river system** (321 faces) has no sea outlet. It's all upper reaches. Campaign AI might "embark"
  there (NAVAL_WISHLIST 2.4); the world shows kinematic ships only.

## Appendix A: data formats and engine addresses

- **`river_triangles.bin`**: 3.1. Grid cell 1040/1024 map units, +0.5 cell offset. The world position of grid
  point (c, r) is `((c + 0.5) · 1040/1024 · 50, (r + 0.5) · 1040/1024 · 50)` m.
- **`flowmap.dds`**:
  - 128-byte DDS header, then 512 x 512 x (f16 x, f16 y), row-major, row 0 at map y = 0;
  - texel (u, v) covers world `[u, u+1] x [v, v+1] · 52,000/512` m;
  - the same format in every river scene (22 shipped).
- **TaleWorlds.Native.dll v1.5.5 RVAs** (engine registry ids from `tools/re/engregmap.py`):

| function | RVA |
|---|---|
| `Scene.get_water_level_at_position` (id 985) | `0x4BF4D0` → `0x1B1EA0` |
| `get_bulk_water_level_at_volumes` (id 896) | `0x4BF540` → `0x1B22F0` (tasks `0x2F8410`, sampler `0x2F7E70`) |
| `get_water_speed_at_position` (id 986) | `0x4BF4F0` → `0x1B2010` |
| `get_water_level` (id 984) | `0x4BF4C0` |
| `get_water_strength` | reads `scene+0x4318` |
| `set_water_strength` | `0x1B25C0` |
| river generator | `0x3C9FA0` |
| water prefab XML reader | `0x2FDC80` |
| `Water Prefab` script variable users | `0x185DA0`, `0x3DCAF0`, `0x3DCE80` |

- **Fields:** global water level `scene+0x4314`; water renderer `scene+0x628`; physics world `scene+0x2be0` → `+0x598`.
  `BodyFlags.WaterBody = 0x100000`.

## Appendix B: scratch scripts (session scratchpad `rivers/`)

- `rt.py`, `rt2.py`, `fit.py`, `fit2.py`, `orient.py`, `viz.py`: decoding `river_triangles.bin`, fitting its grid,
  overlay (`overlay.png`).
- `fm.py`, `fmfit.py`, `fmdir.py`: flowmap decoding, fit to the map, downstream check.
- `geo.py`: face-type raster (`T12.npy`), areas, widths, heights.
- `prof.py`: network distance to the sea and profiles. `reach.py`: navigable reach against lowering budget, bridge
  sites.
- `rbt.py`, `swid.py`: river_bt and river-settlement channel widths and depths from the harvested heights.
- `sett.py`, `wet.py`: settlements beside rivers; inland settlements with their own water. `settle_water.txt`: water
  settings of all settlement scenes.
- `nd.py`, `strx.py`, `fs.py`: native disassembly and string cross-references (water level queries, river generator).
