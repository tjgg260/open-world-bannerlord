# Battle-scene stamping: the Sargot countryside pilot (design, S5 with S1, 2026-10-26)

The user (14:50): *"I want our map to look like the battle maps, not like the campaign map."* The countryside's goal
moves from rules driven by the campaign map's data (tree cover, terrain types, slopes) to the look of the named native
battle scene at each place: its splat, its flora kinds and clusters, its props and its micro-relief, stitched between
the native scenes. The pilot covers 3 km round Sargot (town_V1, 15778, 20706). It is offline only until a build carries it.

## 0. What already stamps battle scenes, and what doesn't

The countryside is already laid out by battle tiles: `battle_tiles_naval.tsv` holds 5,895 placements, (x, y, angle,
scene, the scene's centre and half-size). Within 3 km of Sargot there are 92 tiles. The scenes are biome_012 (18), 020
(17), biome_034 (14), 003 (14), t (9), biome_030 (8), 025 (5), z (3), biome_044 (2), 011 (1) and 023 (1), each the
battle scene the campaign index names at that spot.

| Element | Today | Native-faithful? |
|---|---|---|
| Splat pattern | `tile_coverage`: each texel takes ONE tile of its region (noisy 25 m seams); the scene's own weights, rotated with the tile, sampled at 1.6 m | **yes**, pattern and proportions |
| Splat textures | converted to the 16-role palette (`convert`): 34 textures in the 11 scenes, **7** in the palette | **no**: substituted |
| Grass and plant kinds | role layers with pooled kinds; the density matched to native per patch | partly: **25 of 43** kinds |
| Hand-placed flora (`flora.bin`) | **not carried**; our world's flora.bin is empty | **no** |
| Props (rocks, cliffs, ruins, trees as entities) | `bake_entities.bake_tiles`, streamed per tile (`tile_<k>`) | **yes** |
| Micro-relief | `tile_relief.py`: the tile's 1 m heights high-passed at 12.7 m, clamped to **+-1.5 m** (agents stand on the coarse navmesh) | partly: shallow |
| Campaign overlays | 4c slope rock (24 deg; 16 on Mountain), 4d Mountain highland (now only above 10-18 deg), **4e forests from the campaign map's trees**, Mediterranean woods, beach band, roads | **no**: campaign-driven |

The gap is narrower than "rule-generated". The patterns are already the scenes' own; we lose the scenes' identity in four places:
1. the textures (16 slots, scene-wide);
2. the hand-placed flora;
3. the relief's depth;
4. the overlays laid on top.

The gate's rock excess (build 47: our rock above native's in 25 rows) is the relief gap showing. The tiles bring native's
rock textures from its cliffs, and our terrain renders those spots gentle. A dry run of a slope-kept rock rule over
build 47's weights fixed 9 rows but broke others (the gate went from 30 to 24 of 109), so it is held. The pilot's
relief fixes the cause instead.

## 1. The pilot: per place, the named battle scene

**(a) Overlays off inside the pilot (`--stamp-pilot town_V1,3000`; a painter mask, ROLE_VERSION bump).** Inside the
mask the painter keeps only:
- the tiles' ground;
- roads;
- the beach band;
- the sea floor;
- the settlements' own ground;
- rock on slopes above 35 deg only (cliffs our terrain really has).

Gone inside the mask:
- the campaign's forests (4e). The tiles bring the scene's own trees: its tree flora layers convert to trees_conifer / trees_broadleaf at the scene's density and shape;
- 4d (Mountain highland);
- the 24 deg slope rock;
- the Mediterranean share.

The mask's edge eases over 300 m (overlay strength 0 to 1), so the pilot meets the rest of the map without a seam.

**(b) Hand-placed flora (`flora.bin`) from the tiles.** Format, read from the native files (FLR2):
- u32 count;
- per instance: u32 name length, the kind name, a u32, then 20 floats. The floats are a 4x4 frame (the scaled side, forward and up rows, the origin at 12-14) and 4 more (1.0 in every file read).

Plan:
- A tile contributes the instances inside its playable area. Each is turned with the tile, kept only where this tile wins the texel (`tile_coverage`'s assignment, as `bake_tiles` keeps props), dropped on roads, settlement ground, water and beach, and re-seated on our ground at its native height above ground.
- Expected count: biome_012 has 2.2k instances in 0.74 km2 (mostly ground_rocks_group and ground_rock); 020 has 15.3k in 1.1 km2 (brushwood, rocks_small, flora_green mixes, shrub__mix, dry leaves); t has 0.8k (rocks, shrubs, birch); biome_030 has 2.6k (rocks, 417 spruce). Over the pilot's 28 km2 that is about **100-150k instances** (Main_map holds 69k map trees).
- The writer goes in the builder, written beside the scene (`flora.bin`).
- **Risks.** Load and streaming: are flora.bin instances prepared at load like layer flora, and does FloraStream's square apply? Kinds with a 5 km view (shrub__mix, dry_leafs_mix_a, rock_new_green) would all be placed at load. One perf-lane load decides (memory, load time, frame); fall back to dropping the 5 km kinds or capping their view (`flora_edge_fade` already caps streamed kinds).

**(c) Native ground plates for the countryside, near the player (S2's decal runtime).** This is the only way past 16
texture slots: the scene's own textures, composited by its own weights.
- Bake per tile placement, not per scene, because the alpha must follow the tile's assignment and seams: `ground_plates.Ground.render` on the tile's scene, in the tile's rotated frame.
- Alpha = the tile's share of the texel (the assignment map eased over 8 m, so neighbouring tiles' plates cross-fade on the same noisy seams as the terrain), times (1 - settlement ring), times 0 on roads and water. The grass rule from 679e1f7f applies too: the plate eases out where native grass covers its own soil.
- Size: 28 km2 at 8 px/m (the runtime's 512 px cap for 64 m plates) is about **6,900 plates, about 2.4 GB**; at 4 px/m about 0.6 GB. Pilot only. Map-wide, 1,400 km2 of land would be about 120 GB: not shippable, so the map-wide version needs a runtime that draws one baked plate per scene, placed per tile with a separate low-resolution alpha mask (S2's shader samples the mask at the diffuse's coordinates today, so that is a shader change).
- Up close, a plate at 8 px/m is softer than native's tiled textures (about 200 px/m). The pairs will show whether the trade is right; native textures' detail maps are not in the composite.

**(d) Micro-relief (S1).**
- `tile_relief`'s high-pass is already the scene's own detail, but it is clamped to +-1.5 m because agents walk the coarse navmesh. The terrain ring now uploads, so the fine heights show near the player.
- Inside the pilot, raise the clamp to the scene's own range (the high-pass residual's 1st-99th percentile per scene, likely 3-6 m on 003 and z) once the near navmesh follows the fine grid (S1's Phase 0). Until then agents float or sink by up to the clamp.
- With real banks and outcrops, native's rock textures land on real slopes again: the gate's rock excess goes away at its source.

**(e) Tree species from the scenes.** Today the conversion sends a native tree layer to the conifer or broadleaf role by kind. Add trees_dry for olive and umbrella-pine kinds, so the Empire's own scenes (empire_village_007 and others) bring their own Mediterranean trees, and the Mediterranean overlay can go map-wide.

## 2. Borders

- **Between tiles of one scene, and between scenes:** unchanged. One tile per texel, by Gaussian weight times a 25 m per-tile noise, so whole native patches meet along irregular seams, never averaged into grey. Scenes meet where the region key changes (the battle index cell, jittered +-90 m with fBm). Plates cross-fade over 8 m along the same seams. flora.bin instances and props follow the assignment exactly (no doubles, no gaps).
- **Into the settlement rings:** as today, the painter blends the settlement's own ground into the tiles over its blend ring (T). Tile plates take alpha x T and settlement plates x (1 - T) over the ring, so the two plate sets cross-fade where the ground does. flora.bin instances: none on own ground; over the ring kept with probability T.
- **Into the rest of the map:** the pilot mask's 300 m ease (overlays back to full strength). The tile plates end at 3 km with a 100 m alpha fade.

## 3. What our limits allow, and what doesn't fit

- **16 terrain layers, scene-wide.** The world's slots cannot carry the scenes' own textures or grass kinds (34 textures and 43 kinds in Sargot's 11 scenes alone). Patterns and proportions fit (the roles); texture identity fits only as plates near the player; grass kinds stay pooled (25 of 43 shared). The 18 missing kinds are mostly trees (poplar and pine variants) and plants (flora_dry_plant_b/c/e, flora_green_i/k, flora_plant_c/g, flora_shrub_b). Trees could ride in flora.bin as instances if a scene's tree layers were converted to instances: a follow-up.
- **2,048 weight slices** (1,900 budget): the pilot changes no slot count; nodes keep folding as now. Dropping the overlays frees a few node-roles, not a layer.
- **Disk:** the pilot's plates are 0.6-2.4 GB. Map-wide per-placement plates don't fit; per-scene plates with alpha masks would (96 scenes x about 90 MB, about 9 GB), but need S2's shader change.
- **Memory and load:** flora.bin at about 150k instances in the pilot is close to Main_map's scale. Map-wide at native density (5,895 tiles) would be several million: only with streaming (FloraStream-style) or a near tier.
- **Navmesh:** relief beyond +-1.5 m needs the near navmesh rebuilt from the fine grid (S1 Phase 0).

## 4. Estimate, and which build

| Step | Who | Work | Build |
|---|---|---|---|
| (a) pilot mask, overlays off, cliff-only rock | S5 | ~2 h | 49 (48 is the plate re-bake) |
| (e) trees_dry from native olive and pine kinds | S5 | ~1 h | 49 |
| (b) flora.bin from the tiles, pilot only | S5 | ~5 h + one perf-lane load | 49 if the load test fits, else 50 |
| (c) tile plates, pilot, 4-8 px/m | S5 builder, S2 runtime check (plate count, per-tick budget) | ~1 day | 50 |
| (d) relief clamp raised in the pilot | S1 (navmesh first) | S1's estimate | with Phase 0 |
| gate per place (each tile's window against its own scene, aligned) | S5 | ~3 h | 49 |

The Sargot pairs (ours against biome_012, 003 and 034 at the same spots) are the before; the same spots after 49 and 50
are the after.

## 5. The runtime for step (c) (S2, 2026-10-26; GroundPlates.cs, compiled, not run)

**What the shipped decal shader can and cannot do** (Shaders/Sources/deferred_decal.rsh):
- The texture coordinate is the decal box's own (object x,y to 0..1) times the mesh vector argument's scale plus its
  offset. A native layer texture can be tiled at native scale.
- The mask (`use_mask_texture`: Diffuse2Map's alpha) is sampled at that same coordinate. A tiled layer under an untiled
  mask is not possible, which is the limit section 1 (c) names.
- An untiled composite and an untiled mask over the same box are possible. So the map-wide form needs no shader change
  if the composite is the scene's (shared by every placement) and the mask is the placement's.

**Manifest rows** (ground_plates_<scene>.tsv, the existing columns):
- Pilot, per placement (1 (c) as written): `tile:<placement id>  composite  <file>  cx  cy  zmin  zmax  yaw  sx  sy`.
  A `tile:` id streams by distance from the player (ground_plates_tile_radius 400 m, out at +100 m), not with a
  settlement.
- Map-wide, per scene: `tile:<placement id>  masked  <scene composite>  cx  cy  zmin  zmax  yaw  sx  sy  <placement mask>
  <su,sv,ou,ov>`.
  - The composite is the scene's ground over the placement's box (the same file for every placement of the scene that
    uses the same region).
  - The mask is the placement's alpha: assignment x (1 - settlement ring) x roads and water. At 256 x 256 BC4 it is
    64 KB.
  - Column 12 is the row's sub-rectangle of both, so a placement splits into the usual 64 m plates that share one
    composite and one mask. Texture u = ou + su x plate u, v = ov + sv x plate v; the image's row 0 is the box's +y edge,
    as now.
  - Materials are cached per composite and mask pair; textures are released when no row near the player uses them.

**Runtime budget, pilot:**

| Item | Estimate |
|---|---|
| Plates within 400 m, 64 m plates | about 150 |
| Video memory at 8 px/m (512 px BC3 with mips, ~350 KB each) | about 53 MB |
| Video memory at 4 px/m | about 13 MB |
| Plates needed riding at 12 m/s across an 800 m front | about 2-3 a second |
| Plates made at ground_plates_per_tick 4 a 0.5 s tick | 8 a second |

- No per-frame cost beyond the decals' fill; the plates' own frameab group ("plates") prices it.
- Map-wide masked form: each scene's composite at 8 px/m over a 1 km box is about 43 MB BC1 with mips. 2-4 scenes in
  reach is 90-170 MB of video memory; masks are about 64 KB each.

**The runtime check, build 50:** dn:ringground-style, unattended.
- Ride the road_in, field and forest_edge spots of SARGOT_ROUTE.md with the pilot's rows.
- Log TileInWorld, Created/Removed and the textures in memory every 2 s; there is no PASS unless no tile plate is
  missing within 400 m after 10 s at a spot.
- Shots for the pair against the battle scene.

## 6. Sargot's gate colour and the 16 slots (S5, 2026-10-26; the coordinator's decision recorded)

**The question.** With the plates eased (S1's 1096d280), Sargot's gate shows our terrain: natural grass and a soft path,
but cooler and greener than native's warm, worn ground. Could a slot carry Sargot's own ground texture?

**What is under the gate** (build 47, within 60 m):
- meadow_grass 54 %: texture ground_grass_c_d, mean RGB 66/74/33;
- the settlement role 46 %: the path, ground_soil_b_d.

It is not grass_flat. Native's ground there is ground_grass_a_d (115/116/80) under dense, tall grass. That grass is
vlandia_town_e's own flora.bin (2,986 instances: 2,920 flora_green__mix, 20 pines), which no build step carried
before 08c447b3. Part of the warmth is the light (S2).

**Slot usage** (build 47's map-wide coverage, sea included):

| Role | Coverage |
|---|---|
| base_soil | 53.4 % |
| meadow_grass | 10.0 % |
| flora_boost | 9.0 % |
| dry_grass | 7.7 % |
| short_grass | 6.5 % |
| sand | 6.0 % |
| grass_flat | 5.2 % |
| rock | 3.9 % |
| earth_steppe | 3.5 % |
| trees_conifer | 3.1 % |
| forest_floor | 2.8 % |
| trees_broadleaf | 1.4 % |
| road | 0.5 % |
| settlement | 0.5 % |
| trees_dry | 0.2 % |
| **road_paved** | **0.0 %** |

Roads are drawn by decals, and inside towns the plates cover paving, so road_paved is the slot that can be freed.

**Who would use a freed slot** (the settlements' own ground, 559 of 568 with a cached census, 36.8 km2):
- ground_grass_a_d is the base layer of only **19 settlements** (under 0.9 km2), and none of the 11 battle scenes round Sargot uses it. A slot for it helps those 19 towns and villages and nothing else.
- The most-substituted settlement greens are ground_grass_b_d (3.1 km2, 8.5 %) and ground_grass_c_d (2.2 km2, 5.9 %). Both are palette textures already (short_grass, meadow_grass), but only on flora roles.

**Decision** (coordinator, 2026-10-26):
- **(a) Build 49:** no slot change. --tile-flora carries Sargot's own tall grass and pines, if the perf lane's load test passes (judged against about 200k instances: tiles plus settlements). The gate is re-shot.
- **(b) Build 50, only if 49's pairs still read cool:**
  - free road_paved: aliased to road, as pebbles became base_soil;
  - give the slot a flat town_grass role from vlandia_town_e's own ground_grass_a_d layer, so every native layer with that texture keeps it exactly;
  - bump ROLE_VERSION (a full repaint);
  - no extra slices.
  - The per-place gate is unchanged (no Sargot battle scene uses the texture).
  - Not started before 49's pairs.
- **No runtime palette swap (S2)** is needed. One would pay off only for per-culture countryside textures, which 16 scene-wide slots cannot give.

## 7. Map-wide: build 54's `--stamp-all` (S5, 2026-10-27)

The coordinator relayed: the whole map in one go, so build 54 rolls the pilot's ground rules out everywhere (ROLE_VERSION 25).

**Flags** (build_native_scene):
- `--stamp-all`: the overlay strength is 0 on every region, so there is no Mountain highland (4d) and the slope rock starts at 35 deg (rock only on cliffs).
  - The tile flora, tile trees and tile plates stay inside the `--stamp-pilot` places (town_V1:3000 by default).
  - The pilot's 300 m ease now matters only for the tile trees and the forests.
  - The painter writes `stamp_all 1` (and `stamp_forests 1`) to native_stamp_pilots.txt, and the region gate reads it.
- **The campaign forests are kept by default**, together with their Mediterranean woods, outside the pilots. The battle index names an open scene for most of them:
  - campaign woods cover 249 km2 (17 % of the land);
  - only 17 % of the wooded cells lie in a region whose scene has trees on 15 % or more of its ground, and half lie where the scene has under 5 %;
  - dropping them would erase most of the map's woods.
  - `--stamp-all-no-forests` gives the pilot's literal rule (no campaign forests or their floor props anywhere).
- `--stamp-all-rock DEG` sets the slope rock's start outside the pilots (default 35, the pilot's value; the campaign rule was 24, and 16 on Mountain). See the rock risk below.

**What it changes.** The overlays never painted the gate's core cells (gentle, open, off Mountain), so the ground there is the same as in 52. The look changes on about 5 % of the land:
- the Mountain hillsides above MTN_HILL (10-18 deg), which were short grass and pebbles;
- the ridges, where rock is gone below 35 deg:
  - Mountain land at 16-35 deg: 36 km2;
  - other land at 24-35 deg: 23 km2;
  - (slopes from the world's 12.7 m heights);
- the Mountain woods, which keep their forest floor.

Of the land, 223 km2 is open Mountain land, 84 % of it under 16 deg. Most of it was already painted from the tiles in 52; the gate just did not count it.

**Stay as they are** (the stamp never applies there):
- the sea and sea floor, and the beach band (no tiles at sea; sand on desert and steppe coasts, soil or pebbles elsewhere);
- settlements' own ground and rings, roads, and inland water (4f-4h paint on top);
- deserts and snow: no campaign overlay ever painted there apart from Mountain highland on their hills, so nothing needs excluding. The Nordic tiles bring their own ground, and winter comes from the layers' seasonal textures.

**Region borders.**
1. Scene-to-scene seams are unchanged: one tile per texel, on the ±90 m jittered region key. They now also run up hillsides, where the 4d rule's uniform short grass used to hide them. For example, biome_030 (short grass, dense 100 %) beside 020 (meadow, 40 % soil) shows a density and colour step along the noisy seam.
2. The Sargot pilot's edge disappears from the ground. Only the tile trees and the campaign forests still ease over 300 m there, as in 52.
3. The 4d rule's noisy MTN_HILL edge (pebbles against tiles) is gone, so there are fewer seams on Mountain land.
4. Forest edges are unchanged (the 45 m thinning band).
5. **Rock:**
   - Ridges lose their rock band below 35 deg.
   - The tiles' own cliff-rock patches (native rock textures that land on our gentle relief) are no longer framed by slope rock.
   - Screenshot a mountain range (Sturgia's south, Vlandia's west) in the build check.
   - If the ridges read too green, rebuild with `--stamp-all-rock 28`: rock stays on 28-35 deg (about 15 km2) and the pilot is unchanged.

**Expected gate.** This is an estimate, not a painted dry run.
- The cells the gate already counted keep their ground, so the score moves only through the cells that join:
  - about 9 new core rows, from regions whose only open land is Mountain: biome_022, nord_l, biome_027, biome_106, biome_028, 028, biome_058, biome_087b, biome_057;
  - 11 existing rows that more than double (all failing in 50 but one);
  - 47 km2 of Mountain woods joining the forest rows with their forest floor.
- The stamp-alone conversion, each core scene against itself on its own sub-24 deg ground without the roles check, is the ceiling: **43 of 65** (scratchpad stampall_eval.log).
- The world's core rows reach about two thirds of it: 28 of those 43 also pass in build 50 without the roles check, 22 with it.
- Expected for 54:
  - core rows: about 24-28 of about 74;
  - forest rows: about 9-11 of 48;
  - **total: about 33-39 of about 122**;
  - against 52's 31/114, or about 34 expected for 53's v24. The pass rate barely moves.
- The gate's lever is elsewhere. Of the 15 rows that pass stamp-alone but fail in the world, **11 show rock on gentle ground**: world 7-22 % against native 1-9 %. That is section 0's relief gap: the tiles' cliff textures land on our flat ground, with a density loss to match.

**Pilot-only in 54, and why** (S1's cost questions, 2026-10-27):
- **Tile flora, tile trees and town trees.** Sargot's 348k instances over 28 km2 would be about 18M map-wide.
  - Even streamed as flora cells, scene-XML components would be about 3 GB of text to parse.
  - Map-wide needs a binary per-cell format read on demand, and a density cap of about 1-2k a km2 (1.5-3M instances).
- **Tile plates.** S2's masked rows (a per-scene composite under a per-placement mask) need no shader change; section 3's note is out of date.
  - The cost is about 9 GB at 8 px/m, or 2.3 GB at 4 px/m, plus a plate-count check.
- **`--town-blades-all`** (optional in 54) gives every settlement's native blades the town_blades mask, with the tree layers out in the pilots only.
  - It is a ground pass with no instances.
  - It costs up to about 90 more level-9 slices: 130 nodes hold settlement ground, and 42 already carry the slot through --big-tier.
