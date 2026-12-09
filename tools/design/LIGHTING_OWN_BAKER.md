# Map-wide lighting: our own probe baker and a window grid (feasibility, S2, 2026-10-31)

The user's decision (2026-10-27): map-wide lighting uses our own probe baker feeding the engine's existing PRT shader,
through the engine's single grid used as a window that follows the player. It must stay dynamic as buildings and assets
change. Per-town grid swaps are only a stopgap.

**Basis.** Static RE of TaleWorlds.Native.dll (stamp 0x6ac88eb2, v1.5.5) and the shipped Shaders/Sources. No game run.
"Read" means seen in the code. "Inferred" means not proven, with the experiment that settles it under Experiments.

## Verdict

| Question | Answer |
|---|---|
| 1. Move or refill the grid without a reload? | **Yes.** The box is read from the PRT object every frame, and the three buffers are plain pointers read every frame. The buffers are immutable, so we swap them whole rather than patch them. |
| 2. The visibility render? | **It can be skipped per probe**, by one index value in the data. It only stops light leaking through walls, for about 6 % of native's probes. |
| 3. Re-bake a local patch in game? | **Yes, plausibly 0.1-0.5 s on a worker for a building.** The bake is ours, in managed or native code. It needs our own ray-cast geometry, which is the biggest unknown. |
| 4. Largest grid, and outside it? | **About 524,000 active probes.** That is roughly 1 km at 4 m, or 512 m at native's 2 m, in about 40-55 MB. Outside the box the shader uses one fallback probe, not the envmap, so that probe must be a good open-sky one. |

**A correction that matters now.** PRT_BAKED_GI.md said an all-inactive fallback leaves the envmap ambient outside the
grid. The shader does not do that (see question 4). Our pilot's fallback is inactive, so with baked_gi=1 everything
outside Sargot's box most likely takes probe 0's light. baked_gi is still 0 by default on main. Keep it there until
experiment E1 has run and the fallback points at a real open-sky probe.

## 1. Moving and refilling the grid

**What holds the probes.** PRT object = scene+0x5A8.

| Object field | View field | Shader resource | Contents | Created by |
|---|---|---|---|---|
| +0x1D0 | +0xE7B8 | t87 g_prt_probe_data | u32 per cell, all dims_x x dims_y x dims_z cells: bits 0-18 colour index, 19-30 visibility index (0xFFF = no test), 31 active | 0x43CB70 |
| +0x1C8 | +0xE7A8 | t88 g_prt_color_buffer | 7 float4 per active probe (112 B): position, then six directions (rgb = bounce + static, w = sky visibility) | finalize 0x3862B0, from the CPU copy at +0x70, which it then frees |
| +0x1D8 | +0xE7B0 | t89 g_prt_visibility_data | 6 float4 uv scale/bias per tested probe | 0x517030 |
| +0x228 | +0xE7C0 | t56 depth atlas | see question 2 | 0x516CE0 |
| +0x230 | +0xE7C8 | t55 the pass's result | screen-sized RT, made lazily by 0x386580 | 0x386580 |

- **Read every frame.** The scene render (0x1A4380, at 0x1A5215) calls 0x386580 per view. It copies all five pointers to
  the view with reference counting, and rebuilds the constants g_prt_grid_info_1..5 from the object's fields: min +0x1F0,
  max +0x200, dims +0x1E4, spacing +0x210 / +0x214, fallback +0x238. So writing those fields moves the box on the next
  frame, with no reload.
- **The buffers are immutable (inferred from the flags).** 0x9E0F0 passes usage enum 1, which create_gpu_buffer (0x90AB0)
  maps to D3D11_USAGE_IMMUTABLE. Flags 0x41 give the SRV bind and the structured misc flag. So there is no sub-region
  update on them. The ways to change them:
  - **Swap (recommended).** Build the new contents and create a new buffer. Write the pointer between frames with
    AddRef/Release (vtable +0x28 / +0x38), as the loader itself does. The 67 ms we measured was the whole load including
    PNG decode. A swap has no decode.
  - **Our own DEFAULT or DYNAMIC buffers.** Same wrapper, usage 0 or 3. Then a partial update becomes possible (0x2C53C0
    routes a buffer update to the render thread when called off it). It is the second choice if swap sizes hurt.
- **No toroidal addressing.** The shader's index is plain z + dz (x + dx y), and shaders stay untouched. But the cell
  buffer is an indirection, so a window step only rewrites the cell buffer. The colour buffer can keep its probes if
  slots are managed as a pool.
- **Probe positions are absolute** (first float4), so colours stay valid when the box moves by whole cells.

**What the reload did that a swap skips.** PNG decode, the CPU job over all probes, and the visibility queue.

## 2. The visibility render

- **What it computes.** For each flagged probe, a dedicated view ("rglPrt_scene_loading_visibility_renderer", 0x517D20)
  draws real scene depth into six 16 x 16 tiles of one atlas of 192 x 128 tiles (3072 x 2048). That is 24,576 faces, or
  4096 probes, which matches the 12-bit index. It runs a batch a frame from the scene render, at any load stage from 2,
  while scene+0x99501 is set. Our runs: 2088-2600 probes in 1-2 s.
- **What it is for.** check_visibility_with_probe only: a depth compare that sets a probe's weight to 0 or leaves it, so
  a probe behind a wall does not light the pixel. The colours do not depend on it.
- **Partial or skipped.** Per probe, by the data. Index 0xFFF means no test, and the atlas is never sampled for that
  probe. Native flags only 3799 of Sargot's 62,034 (6 %). The rest rely on the active mask, the probe's own position,
  and N.L toward the probe. So **a window can start with no visibility at all**, and then needs no atlas and no render.
  The code handles a null visibility object (0x1A4D46, 0x1C4C73).
- **Replaced by precomputed data.** Possible later. Hardware z from the shader's fixed projections (near 0.01) can be
  computed from ray distances, at 1536 rays per tested probe. It needs an updatable atlas and is only worth it for
  walls that leak. Test without it first (E4).
- **Limit.** The render is a load-time pass and we should not depend on it per step. It draws what is streamed in at
  that moment.

## 3. Re-baking a patch in game

**What the data is (read: 0x43D880, 0x43E090, the shader).** Per active probe and each of six directions (+X, +Y, -X,
-Y, down, up):

- **w (sky visibility).** Native's numbers fit a cosine-weighted visible-sky fraction (up 1.03 at most, sideways 0.61,
  down about 0, on vlandia_town_e). The shader adds `g_prt_sky_color_d x w` live, so **sky colour and day/night need no
  re-bake**. The sky colours follow each envmap render (FETCHSKY, 0x384FC0). **Correction (E1):** that makes them
  only as live as the envmap, and shipping refreshes it rarely (doors and camp only; envmap_settlement and envmap_dawn_dusk were retired 2026-12-01), so they are not live in play. E1 also
  left the fill near zero at 9:00 on open ground while 18:00 matched baked_gi=0; cause open, E1b below.
- **Sun transfer T[d][k][rgb], k = SH L0, L1y, L1z, L1x.** **The bounce is frozen at load:**
  `rgb[d] = static[d] + 2 x multiplier x sum_k max(0, T[d][k] x SH[k])`. The SH is object +0x90, copied from +0x338 once by
  0x384B50 before the load. The engine never updates the colours after that. Native's missions hold their sun still; our
  sun moves, so **the window must recompute this itself**. That is about 72 multiply-adds a probe: 100k probes is about
  7 M, a few ms on a worker. Then swap the colour buffer every few degrees of sun.
- **Static colour[d][rgb].** Torches and emissives. Nonzero on 65 % of Sargot's probes, but small outdoors.
- **Position.** Within half a cell of the centre, moved out of geometry. **Active:** not inside geometry.

**What our baker computes for one probe.**
1. Cast cosine-distributed rays per direction. Misses add to w.
2. At hits, shade by albedo and the hit's sun visibility, projected on the four SH terms, to get T.
3. Add static lights by distance and visibility.

Native's file is ground truth: bake vlandia_town_e's geometry and compare with its 62,034 probes per term. That is the
calibration, and it needs no game run. The SH's exact source (+0x338's writer) is unresolved, so calibrate T's scale
against native as well.

**Cost (estimates, not measured).** 64 rays per direction is about 400 rays. With one sun-visibility step at each hit
it is about 1-2 k rays a probe. At 1-3 M rays/s per core for a managed BVH, or 5-10 M/s for SIMD native code, that is
0.1-2 ms a probe. So:

| Job | Probes | On one worker |
|---|---|---|
| A new building (30 x 30 x 20 m at 4 m) | about 300 | 0.05-0.5 s |
| Open-ground tile (64 x 64 m, 3 layers, heightfield only) | about 770 | 40-80 ms |

Then upload between frames by swap. No main-thread stall but the pointer write.

**Geometry is the main unknown.** Scene.RayCast is physics, and main-thread only as far as we know. Options:
- Heightfield from the fine terrain files, plus our own BVH of proxies. Native props are already listed with frames in
  native_props_<world>.tsv.
- Proxies from harvested collision or simplified visual meshes at build time, and boxes from GameEntity bounds for
  anything spawned at runtime. Real buildings need more than boxes. How far proxies get is a calibration question.

**Storing the whole map does not work.** About 1600 km2 of land at 4 m and 2-3 layers is about 250 M probes, about 30 GB.
So open ground is baked on demand when a tile enters the window, and cached. Settlements can reuse native's own bakes
(prt_regrid) where they exist, and ours for everything new.

**Dynamic.** A building appearing or changing invalidates the tiles its box touches, plus a margin. They re-bake on the
worker and enter at the next swap. Colour, active mask and positions all update together, because a swap replaces them
as a unit.

## 4. Grid limits and outside the window

- **Limits (read).**
  - Colour index 19 bits: 524,287 active probes, 58.7 MB at most.
  - Visibility index 12 bits: 4095 tested probes.
  - The cell count is an int index; the largest native grid seen is 330 x 321 x 60. Spacing is free per grid (xy
    shared, z apart).
  - The file loader's 48 MB scratch arena (ctx+0xA0, 0x43CEA1; earlier notes wrongly called it unused) limits only the
    file path, not ours.
- **Options.** Assuming native's 7.7 % active share, which is a dense town and so a worst case:

| Window | Spacing | Cells | Cell buffer | Active (worst) | Colours | Total |
|---|---|---|---|---|---|---|
| 512 m, 160 m tall | 2 / 2 / 2.5 m | 256 x 256 x 64 | 17 MB | 320 k | 36 MB | **53 MB** |
| 1024 m, 192 m tall | 4 / 4 / 4 m | 256 x 256 x 48 | 13 MB | 240 k | 27 MB | **40 MB** |

  The 1 km at 4 m window is the recommended start. Height range is the catch: the box is flat, so hills eat layers. Empty
  cells cost only 4 B each.
- **Outside the box (read, get_ambient_from_prt_grid).**
  - The pixel samples around the fallback probe index.
  - With no active neighbour, it reads the fallback cell's colour index regardless of its active bit. An inactive cell's
    packed value is 0, so that means **probe 0**.
  - Alpha stays above zero, so the deferred path uses it, not the envmap.
  - So with any grid loaded the whole visible world takes grid light. The envmap fills only where the pass wrote nothing.
- **The design consequence.** Make the fallback a real open-sky probe: w up about 1, sideways about 0.5, down 0, rgb the
  ground's bounce. Far ambient then is live sky colour with no occlusion, which is close to today's envmap fill and
  follows day and night. Inside the window the open ground matches it, so the edge should not show on open ground. A
  town entering the window will visibly darken in its shadows at the edge, which is the price of one grid.

## What default-on for the whole-map build still needs (2026-11-01)

Default-on means baked_gi, atmo_photo_presets, light_window, light_tiles and light_native_probes all 1, in the accessors and battle_settings.shipping.txt (all 0 today). Provisional until perf's forest pair, camp rerun and shots are in. No new features: what was built is what ships or stays off.

**Proof that's owed (perf lane):**
1. Forest pair and canopy shots: the shade number against native. The canopy crash at the last try is unexplained; if it repeats, this needs another route.
2. Camp rerun: the rebaked and placed log lines show a tent darkening its probes.
3. Town shots with native's probes on and off, for leaks at walls: only Sargot's probes have visibility tests.
4. A ride into a dense town with the store on: its frames. The store's ride so far was one each way.
5. All five switches on together, whole-map ride, save, load, exit, at real pace, with frame and memory against the same ride off. Not run yet as a set.

**Work (S2), only if the proof asks for it or the default can't ship without it:**
6. Store as a build step: done (tools/world/prt_native_stage.py, last in build_native_scene.py on --prt-pilot; --no-prt-store skips it). It re-stamps in seconds if frames, wall levels and lattice are unchanged, otherwise rebuilds (652 s for build 59 with a game running). Not yet run inside a build.
7. Where the store lives: done for the store. The stage writes it into the module beside native_settlements_<world>.tsv (the runtime's first place to look) and moves a cached copy in on the first build. 2.3 GB in the module. The proxy table is written into the module by every build since proxy_stage.
8. Disk cache for baked tiles: optional. A return ride rebakes, which costs time ahead of the rider, not frames. Drop it unless a ride shows open sky.

**Far view under the photo presets (2026-11-02, s2_countryside_light README):** the skybox swap lands every load (skybox_swap_sure, H1-J2), and the white line at the far horizon is gone with the sky fogged at 9000 m (L2). Defaults for the presets: fog height 250 m, fog and scatter x0.5. Still open: far ground paler than native's long view; the 0.33 scales (G) were clearer.

**The user's calls:**
9. The look, side by side with native: light_tile_canopy_pass (forest too dark or not). Shade colour: ours is bluer than native (E1c), not fixed.

**Known and accepted unless the user says otherwise:**
- Removed objects still shade: a breached wall or burned house, until static-object removal exists.
- Inside a town, light round a placed object is on 4 m steps instead of native's 2 m.
- Bounce uses flat albedo per region, so no colour bleed.
- A town darkens in its shadows as it enters the window: the price of one grid. Colour steps where native meets baked are not judged yet.

**Rough size:** items 6-7 are about a day. The rest is runs and the user's eye.

## Recommended design

1. **Window manager (C#, off by a switch).** A box of 1024 m at 4 m, snapped to 64 m steps, centred on the player. z range
   from the terrain in the window.
2. **Tile store.** 64 m tiles holding sparse probes (position, w, T, static). Sources: on-demand bake, cache, native
   regrid in settlements.
3. **Worker loop.**
   - Fill missing tiles.
   - Rebuild the cell buffer when the step changes.
   - Rebuild colours when tiles or the sun change (T x SH, live).
4. **Swap between frames.** Pointers +0x1C8 / +0x1D0, box fields, fallback. The first grid comes from loading a small
   file through the engine's own path (BakedGi), which creates the object's state. Visibility off (0xFFF).
5. **Baker.** Rays over heightfield plus proxy BVH, calibrated against native's file offline. Local invalidation for new
   buildings.

## Experiments for the perf lane, in order

- **E1b result (Load 4).** Sky colours never changed after load, across 13 refreshes and at 18:00: the fetch runs at load only, so the runtime must write +0x244 itself. The step is clean on shaded pixels (0.98-1.05 of baseline); only sunlit pixels moved (down to 0.75), and probes light only ambient. Judge steps on shade.
- **E1c result (Load 5; display values, shade / lit on the same ground).** The step is clean with clouds off: hall_door c8 and c1 are within
  0.2 of c0 (c0c's 9.5 is a townsperson walking through the frame). Gain: the open-sky fill does **not** need raising at 9:00. Our tree shadow at
  w x 1 reads 0.59-0.60; native reads 0.70-0.74 (hill_view, tree shadow on meadow) and at most 0.51-0.65 (tuft shadows at field, forest_edge, road_in,
  whose blocks are part lit); w x 3 and 4 read 0.86-0.89 and gi0 0.92, flatter than any native sample. gi0 was the wrong bar: it is over-filled.
  One field shot (f200) has cloud shadow on the lit box, because the field shots kept clouds on. Colour: per channel, native's shade/lit is near
  neutral (hill_view 0.68, 0.71, 0.65; field 0.64, 0.64, 0.77); ours is 0.45, 0.62, 0.82, so our shade is too blue or our sun too warm. A
  flat up-facing surface takes the up colour, so bounce in the probes will not cure this; the sky colours or the sun colour must. 18:00: the sky
  colours stayed at the 9:00 values (one string for the whole load), and our field reads 82, 82, 47 against native's lit 42, 32, 4 and shade
  21, 18, 4: about twice too bright and far too blue. **So the runtime's job for far ambient is the sky colours per hour, not a w gain.**
  Native halves may use another atmosphere than the photo preset: read it in Load 6's notes before trusting these as same-preset.
- **E1d result (Load 6).** Corrects E1c's "no gain": the world's sky colours are one fixed set at every hour (up 60.5, 79.7, 99.6), about native's noon
  x 0.8, against native's up 104.6, 160.2, 206.5 at 9:00, 68.6, 84.7, 113.9 at 12:00 and 17.0, 12.2, 12.3 at 18:00. So 9:00's fill is about 2x low, which is
  where hill_view's 0.70-0.74 sits on the gain sweep, and 18:00's about 5x high. Native's set is the same across four battle scenes (field-battle
  atmosphere, prt_multiplier 1.000), the sideways faces turning with the sun's bearing. Native's ambient is at least as blue as ours, so the blue shade
  in E1c is not the sky colours: the sun's colour or the ground materials, re-measured with the table in.
- **E3b result (Load 6).** Six steps with no shot near: create 0.02-0.91 ms, fill 1.8-2.7 ms, worst frames 46-83 ms against 64-74 ms in the same scene without
  isolating steps. No visible hitch; the 5 ms bar is not provable at this noise. PrtWindow logs each swap's window against the 3 s before it.
- **E1d, Load 7.** Native's 15:00 equals 9:00 and 6:00 equals 18:00, sky colours and sun alike. The object's SH (+0x338) is not live: the world's stays at its load's sun, 1000 x (1, 0.908, 0.805) at about 20 degrees, whatever the hour. Its formula, exact to four figures over six native hours: L0 = 0.26627 x intensity (scene+0x34A0) x colour (scene+0x34B4), L1y = -sqrt(3) y L0, L1z = sqrt(3) z L0, L1x = -sqrt(3) x L0, (x, y, z) toward the sun. The world's sun intensity and colour equal native's at 9:00 and 18:00, so E1c's blue shade is neither the sun nor the sky colours: the ground materials are what is left, to re-measure with the table in.
- **Step 3, first calibration (vlandia_town_e, civilian level_2; tools/baker; no game run).** 3,000 of native's 62,034 probes, 256 rays a direction, 32 sun directions, flat albedo, so T is judged after one fitted scale per term. w up: correlation and mean error. T down L0: correlation and RMS / native's RMS.

  | Geometry | Triangles | w up | w side | T down L0 | T up L0 |
  |---|---|---|---|---|---|
  | Full meshes (reference) | 15.9 M | 0.962, 0.045 | 0.964, 0.025 | 0.915, 0.18 | 0.814, 0.32 |
  | Coarsest LOD | 1.16 M | 0.965, 0.047 | 0.965, 0.025 | 0.920, 0.18 | 0.796, 0.34 |
  | Physics bodies | 525 k | 0.924, 0.067 | 0.922, 0.034 | 0.879, 0.23 | 0.702, 0.41 |
  | Occlusion bodies | 412 k | 0.885, 0.085 | 0.908, 0.040 | 0.864, 0.23 | 0.679, 0.41 |
  | Bounding boxes | 41 k | 0.574, 0.291 | 0.607, 0.117 | 0.620, 0.60 | 0.124, 0.80 |
  | Terrain only (64 rays) | 3.3 M | -0.007, 0.376 | 0.141, 0.233 | not read | 0.192, 0.93 |

  The coarsest LOD is the proxy: level with the full meshes at about 1/14 of the triangles. Bounding boxes fail, so "boxes from entity bounds" is out for real buildings. The residual is real, not noise (64 to 256 rays moved correlation 0.958 to 0.962): 13 % of probes are off by over 0.1 in w up, mostly ours too open, so native sees occluders the reference lacks; flora.bin's the first suspect. The fitted T scale is about 0.28 for side and down, about 0.5 for up. Cost at 64 rays, 16 suns: about 2,600 rays a probe, 0.4-0.8 M rays/s on 2 threads against 1-1.6 on open ground, so 3-13 ms a probe a thread, above the design's estimate of 0.1-2 ms.
- **Step 3, second pass (64 rays, 16 suns unless said).** Coarsest LOD, w up correlation and mean error: vlandia_town_e 0.961, 0.053; khuzait_city_a 0.763, 0.091; bandit_forest_sv 0.006, 0.421.
  - **Forest: fails, and the buildings are not why.** Our bake leaves most probes fully open (mean 0.86 against native's 0.57). The trees are the first-order term. The layer trees placed as the builder does (random spots at the engine's density, opaque) overshoot to 0.14, so neither placement nor opacity is right yet. Battle terrains I checked have no prt_data.bin, so this hideout is the closest native truth for wooded ground.
  - **Khuzait: mostly good, with a bad subset.** 7.6 % of probes are off by over 0.3, nearly all native shut and ours open, low in the scene (z 11-19), in clusters. Cause open. The rest of the joint table sits on the diagonal (1003 of 1201 at 0.5-0.9, 1035 of 1099 at 0.9 up).
  - **Flora is not town_e's residual:** its flora.bin moved w up from 0.961 to 0.952.
  - **T needs materials:** the fitted scale for T down is 0.28 at town_e, 0.78 at Khuzait, 0.15 at the forest, and Khuzait's T down correlation is 0.45. A flat albedo cannot hold across scenes.
  - **Cheaper bake:** 36 rays, 8 suns, about 840 rays a probe, costs little: town_e w up 0.956, T down L0 0.873 (from 0.911). About 1-2 ms a probe a thread, back in the design's range.
- **Step 3, third pass.**
  - **Khuzait's subset is native all-zero probes.** 8.7 % of its probes read under 0.02 in all six directions, and half of those are open to us, with or without every level's geometry, at full detail or as bodies. Without them: w up 0.916, 0.055; side 0.919, 0.036. At town_e the same class is 5.2 % and none is open to us (w up 0.946 without them), so it is this older PRT3 scene's data or something missing near its rocks and walls. Cause not found. It is not a proxy error, since full meshes do no better.
  - **Trees fit in distribution, not probe by probe.** A let-through chance per card (`--soft`) on the layer trees: at 0.975 the forest's w up has mean 0.525, quartiles 0.33 / 0.55 / 0.75 (native 0.569, 0.41 / 0.58 / 0.73), side 0.214 (0.204). Correlation stays at 0.30-0.45 at any setting, because native's actual tree positions are not known here, and the low tail is too low (p5 0.00 against 0.19). The value stands in for the placement density too, so it may not carry to the world's flora cells. Treat it as a starting point to judge by eye.
  - **T's weight.** Against the sky term a wall in shade takes about a fifth of its ambient from bounce at 9:00 (T side L0 0.024 x 2 x 160 = 7.7, sky about 140 x 0.23 = 32). So flat albedo per region is a small brightness error; colour bleed is what full materials would add.
- **Proxies for build 57 (2026-11-01):** 280.5 MB, 3,544 meshes, 7.04 M triangles, 477,550 of 849,517 prop rows placed in 17,061 tiles, about 2.5 minutes offline. Left out: 113,475 rows with no proxy (markers, spawn points, decals, barriers, and water planes and the backdrop mountain on purpose), 170,625 under 1.5 m, 87,867 siege-only. The stage now takes mesh rows as well as prefab rows: 25,191 peace rows that include keeps and houses. It is also a builder stage under --prt-pilot, and a failure there costs tiles their proxies, not the world. The busiest gather (tile plus margin) is about 6.2 M triangles before trees, roughly 220 MB of floats on the worker: watch bake time and the working set there. Layer trees are 32 triangles at the coarsest LOD, so even a dense 320 m gather (about 7,800 trees at the table's top value) adds about 250 k.
- **Tile store's first run (2026-11-01, build 57, pair run, no ride):** no crash. Mean bake 1.70 s, woods 0.8-1.2 s, Sargot's heavy tiles 5-7 s; main-thread heights 0.3 ms. 12 m/s needs 1.31 tiles/s and gets 0.6-0.9, so nearest-first holds about 100-150 m, not 224 m (calculated). The swap frame costs +11.6 ms median against the 5 ms bar; no steady frame cost (gate 26.9 vs 26.8 ms, market 36.9 vs 38.1 ms). No in-game native forest number yet. Next: direction-biased queue, swap fill off the main thread, native probes per settlement, callers for Add/Remove, disk cache. The whole map as a pre-bake is out: about 660 k tiles, 13 days.
- **Step 2 of that list (compiled, not run):**
  - light_tile_lead=8: the queue picks the tile nearest a point up to 8 s or 120 m ahead of the camera, so the steady disc sits ahead of the rider instead of round them.
  - A finished bake now starts the next one in the same frame. Before, every bake waited for the next 2 Hz poll, on average 0.25 s lost per tile. Up to 4 empty tiles go per call.
  - light_window_fill_worker=1: the colour and cell blocks fill on a worker, and the two engine buffer calls land a frame apart.
  - The colour array is reused instead of 20 MB of large-object heap per swap.
  - The log now says how far ahead is baked at speed.
- **Native's probes for every settlement (light_native_probes=0; tools/world/prt_native_store.py; store built offline, not run in game).**
  - 203 settlements, 18,861,921 probes, 11,629 blocks in 11,610 tiles: 2.30 GB, 122 B a probe, 7.5 minutes on one thread. Everything with a prt_data.bin that the world places except Sargot, whose probes stay in prt_window.bin. Each at its own wall level, or the file's one "" variant for villages and hideouts.
  - Each settlement snaps to the window's lattice. Sargot put through the same path against prt_window.bin: 61,913 of 61,921 probes land on the same cell, median position error 1 mm, w mean error 0.00005. All 11,629 blocks inflate to the right size in the right tile, values in range. 179 native probes stand over 16 m from any cell; the tool now drops them, this file still has them.
  - A scene's T is multiplied by its prt_multiplier (0.4-1.1), because the runtime's colours use the world's one.
  - In game they load as tiles within 384 m of the camera on a square, go past 448 m, and win their cells over baked ones. Densest 13 x 13 tiles anywhere: 298,775 probes, 118 MB managed. Over 524,287 the farthest tiles wait, and the log says so once.
  - Not tested, to watch: leaks at walls, because only prt_window.bin's settlement has visibility tests (E4 saw none at two views). Tiles can hold up to 12 MB, large-object heap on each read. Frames on a ride into a dense town. Colour steps where native meets baked at a settlement's edge.
  - Stamped with a hash of native_settlements_<world>.tsv: after a world build that changes it, the file isn't used and the log says to run the tool. No builder stage yet, because 7.5 minutes shouldn't be added before the store is proven in game.
  - Stored in %USERPROFILE%\cwe_world_cache\prt_native, the runtime's second place to look after the module's data folder. A release has to carry it in the module.
- **Things placed in play relight (ProbeTiles.Place and Unplace; compiled, not run).**
  - Callers: ConstructionSites' scaffolds, PlayerCamp, AiCamps, SiegeCampVisible. All no-ops under light_tiles=0.
  - A change marks the tiles within its radius + 32 m stale. They keep showing until the new bake lands, so nothing flashes open. A change during a bake marks the result stale again.
  - Native's probes stand aside inside the object's radius + 2 m: they don't know it's there. The baked lattice shows through. So inside a town the light there is 4 m steps, not 2 m. They stand aside only once every tile under the object has a bake that knows it: a hole over nothing reads open sky.
  - The log says what each rebake changed (`tile (x, y) rebaked, N placed: D probes darker, L lighter`) and when the placed count moves. Sky seen doesn't change with the hour, so this proves a tent's shade where shots across a rest can't.
  - Proxies needed a table entry: tents and barricades had one; castle_scaffold_a_00..03 are new, in a table written to the cache folder with PLACED_IN_PLAY (3,548 meshes). The live module's table still lacks them until it's copied in; until then scaffolds log "no proxy" and add no shade.
  - Not covered: things removed from the static world. A breached wall and a burned house still shade in a bake, because the table's placements have no off switch. WallBreaches and Scars aren't hooked.
- **Ride check of step 2 (2026-11-01, town_V1 ridetour, 4,263 m at 12 m/s, tiles on against off): passes.**
  - Swap: last frame before a swap is +1.3 ms over the base, the same as the neighbouring frames, first frame after 0 (was +11.6). Main-thread share of a fill about 0.3 ms.
  - Baked ahead at 10+ m/s: 160-224 m in all 34 readings. 353 bakes, mean 987 ms, 256 tiles.
  - Private +1,282 MB (limit +2 GB). Frames -4.8 %, one ride each, so a steady cost isn't proven or ruled out.
  - Long frames all NativeSettlementLoader. Save and load clean.
  - Exit: the 22-45 s stall under Native+0x5CD42C is not the tiles'. Rides from before the tiles (ride, bride, bride80b) hit the same stack and the runner's 45 s limit too. Cause (2026-11-01, Gameplay/World/WorldExit.cs): a quit with the world up never ends the mission, so the scene clears with every agent still there, entities x live agents, about 0.1 s a man walking at the quit; switches exit_skip_agent_notify and quit_skip_scene_clear. To the main menu is another route, 7-8 s.
- **light_tile_skip_native (0 = off; ridden once at 70, not judged by eye):** a tile whose cell columns are at least this % held by native probes isn't baked. Native reaches 42 tiles at Sargot, 14 of them at 70% or more, including both heavy tiles the first run logged (71% and 96%). The ride skipped only (244,325), so it says nothing about the saving: the route leaves Sargot's centre straight away. Sargot's busiest tile on it, (243,326), isn't in the skip list and bakes in about 1.4 s. Cost at 70: the 30% of columns without a native probe stay empty there, so compare hall_door and the market by eye before making it the default.
- **Tile store (ProbeTiles.cs, proxy_stage.py; light_tiles=0; compiled and run once; proxies made for 57).**
  - Tiles of 64 m. Probes on every second cell of the 2 m grid, 4 layers from the ground, so a pixel's 8 cells always hold one; lighting steps of 4 m may show, to judge in game. Native's probes win their cells, and a tile with nothing near it and gentle ground stays empty and reads the open-sky probe.
  - Bake geometry: terrain sampled on the main thread (timed in the log), coarsest-LOD proxies from a build-time table, objects registered in play, and trees at random spots at the world's own tree_km2. Trees' real positions are in the engine's flora managers, so forest shade is right on average only.
  - **Objects with no coarsest LOD.** ProbeTiles.Add takes a meta mesh or prefab name from the table. No entry: the object adds no shade, its name is logged once, and the builder adds it to the table next build. Boxes failed the calibration (w up 0.574), so none stands in. A runtime object therefore needs its asset in a pack the table reads: native's, or ours with authored LODs. A missing large object shows as light where its shade should be, which is the safer failure than a wrong dark box.
  - Not done: a disk cache (a tile bakes again on return), hand-placed flora-cell trees, material colour, tuning the 4 m lattice.
- **Check load result (23e6b22e, clouds off at the shots; display values).** Passed: on, off and back on cleanly (hall_door 80.8, 73.7 off, 80.7), restored at exit and through a reload, sky values follow the hour. Against native at field: 9:00 shade / lit 0.75 (native tree shadow 0.70-0.74); 18:00 grass 48, 31, 10, median luma 29 (native 41, 31, 4, 31), shade / lit 0.72 (native 0.44-0.61, so a little over-filled); 21:00 grass 14, 13, 6, luma 6 / 13 / 20 at p5 / p50 / p95 (native 10, 12, 6, luma 6 / 11 / 17), so the dark night is native's. Still open: 9:00 shade / lit per channel 0.61, 0.78, 0.90 against native's 0.64-0.68, 0.64-0.71, 0.65-0.77, blue high; no swap stands above its neighbours, but the 5 ms bar is unproven at this noise, and box_edge was one view, not a crossing.
- **E4 and E5 results.** Whole luma hall_door / market: baseline 73.9 / 47.1; E4 (no visibility tests) 74.1 / 47.9, no leak seen beside walls at these two views only; E5 (256 x 256 x 48, 3.1 M cells) 74.1 / 48.1, load 150 ms against 69, no more memory, frames perhaps +1-2 ms, near noise. So a window-size grid is affordable, and dropping the visibility render looks possible, but two views do not clear leaks: check more walls before a window without it. The runtime keeps the file's visibility for now.
- **Runtime (Gameplay/World/PrtWindow.cs, tools/world/prt_window.py; light_window=0).** Colour slot 0 is the open-sky probe, which inactive cells read
  through the shader's fallback branch, so the fallback corner is simply the kept-empty cell (1, 1, 1). Sky colours come from a table, not a w gain.
- **E3b (light_test_step_cycle n; same load).** Load 5's steps to 8 and 1 logged worst frames of 279 and 292 ms against 54 and 38 for the steps
  back, none separated from the harness's moves. This steps every 6 s with nothing else going on. Bar as E3: no frame above its neighbours by 5 ms.
- **E1c (light_test_flat n; one load).** Open-sky w x n % at field: what gain outside the box matches baked_gi=0.
- **E1b (light_test_sky_log, light_test_sky_hold; one load).** After E1's result. field:9, field:18, field:9, then field:9 holding
  the brightest colours. Colours near 0 at 9:00 and the hold restores the fill: the path is sound and the fetch is the fault, so the runtime
  writes +0x244 itself. Colours fine or the hold does nothing: the pass or w is at fault, and the far-ambient design needs rethinking.
- **E1 (no code; the kit, one load).** baked_gi=1 at Sargot's field or hill_view spots outside the box. Expect a flat
  ambient different from baked_gi=0, confirming the fallback reading.
- **E2 (small code).** After the grid loads, add 64 m (whole cells) to +0x1F0 and +0x200 at a key or timer. Expect the
  shot's light to shift with no hitch. Confirms the box is live, and that nothing cached it.
- **E3 (small code).** Time creating and swapping a colour buffer of 5, 25 and 60 MB, on the main thread and on a worker
  (0x9E0F0's thread branch at 0x9E266 is unread). This decides whether steps can hitch. If the wrapper is main-thread
  only, the fallback is our own ID3D11Device::CreateBuffer (device at ctx+0x1D78, vtable +0x18, read) with the wrapper's
  layout still to read.
- **E4 (no code; a file).** prt_regrid with an empty visibility mask at market_9 against Sargot's flagged file. Shows
  the leak cost of no visibility, and that no render runs.
- **E5 (no code; a file).** A 256 x 256 x 48 grid through the loader, for shader cost at full size (the pass is full-screen
  and walks 8 probes a pixel, so it should not grow with grid size).

## Unknowns and risks

- **Proxy geometry quality** against native's real-mesh bakes: the largest risk to "amazing", and it decides the baker's
  real cost.
- **Swap thread-safety and upload hitch** (E3).
- **Height range** in steep land.
- **Forest and flora.** Native's probes see baked props, and the world has far more trees. Treating flora as occluders in
  rays is untried.
- **Colour from the sun.** The max(0, ...) per term and +0x338's writer are read but not fully explained. Calibrate.
- **The pass's existing cost** is unmeasured on our world with the whole screen inside the box.

## Rough estimate (lane-days, with the perf lane's runs)

| Step | Days |
|---|---|
| Fallback fix, E1-E5 | 1 |
| Window runtime with native regrid data around Sargot | 3 |
| Offline baker and calibration against native | 4 |
| Runtime baker, tile store, geometry proxies | 5-7 |
| Live sun recompute, local invalidation | 2 |
| Map-wide tuning against the pairs | 3 |
| **Total** | **about 3 weeks** |

Useful checkpoints come early: after step 2 Sargot gets the moving window with native's light and a live sun, and the
town no longer depends on the load-time sun.
