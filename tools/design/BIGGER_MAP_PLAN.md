# Bigger map: terrain streaming and the walking map (research and plan)

Research only, 2026-10-17. Nothing here was run in game. This answers the GAMEPLAY_PLAN wishlist item "Bigger map:
stream terrain and the walking map" (user, 2026-10-14) under a new constraint from the coordinator: **no new native
code caves or call-site detours** (that work was stopped by a safety check).

**Sources:**
- `tools/re/terrain_node_notes.md` (static RE of the terrain node, stamp 0x6ac88eb2);
- the memory notes on terrain scale limits, whole-map runtime findings, native ground and streaming leaks;
- `src/TerrainLod.cs`, `NodeCapPatch.cs`, `FloraStream.cs`, `NavmeshImportPatch.cs`, `NativeSettlementLoader.cs`;
- `tools/world/build_native_scene.py`;
- the shipped `cwe_naval_full` scene (read from its xscene and file sizes).

## 1. Where we are

**The whole War Sails map (`cwe_naval_full`)** is 52 km square, as read from the shipped scene:

| item | today |
|---|---|
| terrain nodes | 16 x 16 of 3,256 m (the node cap is patched to 32 x 32; the code allows 64) |
| heights | level 8 everywhere: 257² vertices a node, **12.7 m spacing**, 16.9 M vertices |
| ground weights | level 9: 513 px a node, **6.4 m material texels**; 16 roles; **1,900 slices** used of the D3D11 cap of 2,048 |
| `terrain.bin` | 202 MB |
| `navmesh.bin` | 546 MB, about 4.7 M faces, of which the baked settlement navmesh is about 3.55 M |
| flora | short-view grass streamed around the camera (FloraStream); trees on a 300 k far budget |
| settlements | 469, streamed from packs within 2.5 km (NativeSettlementLoader) |
| memory | about 17-18 GB private at peak; 2,000-man battle 26-31 ms a frame |

**Limits:**
- **Weight slices:** the sum over nodes of the layers each one uses must be ≤ 2,048, because all weight masks are one
  Texture2DArray.
- **Heights:** at most level 10 (1,025²) a node.
- **Positions:** clamped to [-100, 200,000] m, already patched (XmlPoolPatch).
- **PhysX heightfield samples are int16** of `height / heightScale`, **truncated and not clamped**. If heightScale is
  0.01, heights wrap past ±327 m. Today's terrain tops out at 318 m (terrain_node_notes 7.2).
- **The engine prepares every flora instance of the whole terrain at load.** FloraStream's patch confines grass to a
  moving rect; trees are budgeted.

**What scales with area and what doesn't:**
- **Flat** (budgeted or streamed): settlements (same count), flora, roads and rivers near the player, parties, battles.
- **Grows with area:** terrain heights (GPU height and normal textures, the PhysX heightfields), the weight slices
  (capped), and the countryside part of the navmesh.

GAMEPLAY_PLAN's estimate of 22-25 GB at 2x assumed everything grows. With the budgets above, only the terrain and the
countryside navmesh grow (section 3).

**Resident cost per height vertex after load:** about 17 B. The engine frees the CPU copies after load
(terrain_node_notes 7.1). What stays:
- the GPU R16 height and normal textures with mips, about 8 B;
- two PhysX heightfields, about 8 B;
- the 1-byte material index.

The load peak adds about 29 B a vertex for a moment.

## 2. What "no new caves or detours" leaves

Every approach below is classed by what it touches in the engine:

| class | meaning | examples |
|---|---|---|
| **D** data | only what the builder writes: scene, terrain.bin, navmesh.bin, packs | node size, levels, layer packing, navmesh density |
| **M** managed | the public TaleWorlds API and our C# | missions, scenes, entities, Scene.Read into a scratch scene |
| **C** existing native calls | calling engine functions that already exist (by RVA) and writing their documented fields; **no code patched** | TerrainLod (node height swap, verified 2026-10-12) |
| **X** new caves or detours | excluded | ring-buffer node re-origin, weight-slice reallocation |

The patches already shipped (NodeCapPatch, XmlPoolPatch, FloraStream, NavmeshImportPatch, OcclusionLeakPatch) stay as
they are. Nothing below needs a new one.

## 3. Approaches

### A. One scene, built bigger: data only (class D)

Build the whole map at 1.5x or 2x scale with the builder's existing knobs, plus three small builder features.

1. **Bigger nodes.** Use `--node-size 6512` (2x) or `4884` (1.5x), keeping 16 x 16 nodes, so the slice budget stays
   where it is today.
2. **Per-node height levels.** These are verified to mix at load with no seams (terrain_node_notes, 2026-10-12, via
   `mix_levels.py`):
   - level 9 (12.7 m at 2x, the same spacing as today) on land with relief;
   - level 7-8 on flat land;
   - level 4-5 on open sea and seabed, a large share of the War Sails map (step 0 counts it).
   The builder needs one rule ("height complexity → level") and the per-node `<texture_levels>` it already writes.
3. **Countryside navmesh by need.** The `--navmesh-quad` grid is 16 m everywhere today.
   - Keep 16 m within 300 m of settlements, roads, rivers and battle tiles, and on slopes.
   - Use 32 m on open flat land, merging coplanar quads.
   - Settlement navmesh is unchanged (same count).
4. **Ground weights:** keep level 9 (12.7 m texels at 2x) or go to level 10 (6.4 m, 1 MB a slice). See
   experiment W1, and section 4 for the visual answer near the player.

**Estimated memory at 2x (104 km), resident:**
- **Heights:** 67 M vertices at level 9 everywhere is about 1.15 GB. With per-node levels (sea and flat nodes lower),
  about 0.6 GB, against about 0.3 GB today.
- **Weights:** 1,900 slices at level 9 is 0.5 GB (as today); at level 10 it is 1.9 GB, which is VRAM — check the
  laptop's GPU.
- **Navmesh:** countryside about 1.2 M faces × 4 (area) ÷ 4 (coarsening) ≈ 1.2 M, plus settlements 3.55 M. Roughly
  today's 0.55 GB.
- **Everything else is flat.**
- **Total: about 18.5-19.5 GB private** with level-9 weights, against 17-18 GB today. Section 5's step 0 must confirm
  the breakdown before anyone builds.

**At 3x (156 km):** nodes of 9.8 km.
- Level-10 heights give 9.5 m spacing; even mixed that is about 2.5 GB.
- Weights at 9.5 m texels need level 10 to look acceptable: 1.9 GB.
- That is about 21-22 GB: too tight on 32 GB with 2,000-man battles. 3x needs approach C.

**Risks:**
- **Coarser ground material at 2x if the weights stay at level 9.** Native battle scenes are about 1.6 m; today is
  6.4 m; 12.7 m reads as blurry transitions at your feet. Mitigations in section 4.
- **Load time:** PhysX cooks 4x the heightfield samples, roughly +1-2 minutes over today's load (unmeasured).
- **Builder RAM and time:**
  - Whole-map heights are 6 GB and 16 minutes; a full build is 11 GB and about 45 minutes today. At 4x area that is
    24-44 GB, past the laptop.
  - The height and ground passes must work per node, streaming their input. This is the biggest piece of work.
- **Vertical scale:** keep heights at 1x (mountains wider, not taller) unless heightScale is confirmed larger
  (experiment H1). Doubling them would wrap past ±327 m.
- **Gameplay scale:** at walking pace a campaign day stays about 48 real minutes, but every journey takes twice as many
  days. Decide the scale after a real ride across today's map (GAMEPLAY_PLAN's design catch).
- **Coordinates:** `LivingWorld.Scale` (50 → 100 m a map unit) is read through one property, but metre radii written as
  constants assume today's scale. Audit them.

**Effort:** 8-12 days.
- Per-node builder passes and RAM: 4-5 days.
- Per-node height levels: 1 day.
- Navmesh by need: 1-2 days.
- Heights at 2x with synthesized detail between campaign-map samples: 2 days.
- Two build and measure cycles: 2 days.

### B. Height streaming inside one scene (class C: existing engine functions)

Build every node coarse (level 6-7: 25-50 m spacing at 2x). Promote the nodes near the player to level 9-10 at runtime
with **TerrainLod**, which already exists:
- **Measured 2026-10-12:** a level-5 node promoted to level 10 in about 31 ms (the heightfield rebuild was 15 ms), and
  went back down in 2 ms.
- **No new patch:** it calls the engine's own editor commit paths (`0x431240`, `0x41a5a0`) and the physics record
  functions (`0x418e00`, `0x4196e0`), and writes their documented fields.

**Plan:**
- Fine heights per node in a side file (`terrain_fine_<scene>/`, u16 PNGs at level 10).
- A `TerrainStreamer` mission logic:
  - a ring of promoted nodes: the player's node and its 8 neighbours, plus 2 ahead along the heading when riding fast;
  - at most one swap per 0.5 s, on the main thread, never during the first seconds of a battle;
  - demotion with hysteresis.
- Heights become memory-flat whatever the map size.

**Gains:** spacing near the player goes from 12.7 m to 3.2-6.4 m (better than today); far nodes cost almost nothing.

**Limits:**
- **The weights cannot stream.** Slices are fixed-size, the CPU weight images are freed after load, and which layers a
  node uses is baked into the shader headers. B therefore improves heights, not ground materials.
- **The static navmesh does not follow height changes.** Bake it from the fine heights, so that it is right where agents
  walk (near the player, where nodes are promoted). Far away the coarse render surface and the fine navmesh disagree by
  a few metres, where nobody walks.
- **Flora:** grass already streams with the camera; trees placed at load sit on the fine heights.

**Risks:**
- **Hitches:** about 31 ms a swap. Fast-horse riding (up to 48 m/s) crosses a 6.5 km node in about 2 minutes, which is
  enough time.
- **A swap under walking agents.** The PhysX heightfield is replaced; agents standing on it may drop a step. Swap only
  nodes with no agent within about 30 m of their edge, or teleport-snap agents on the node.
- **It relies on this build's RVAs** (stamp-checked, as today).
- **The D3D11 Map and the PhysX actor swap must not overlap the render and physics threads.** This was unverified in RE
  (terrain_node_notes, section 4 risks); the 2026-10-12 runs did not crash.

**Effort:** 6-8 days.
- The streamer: 3 days.
- Fine-height packs from the builder: 1-2 days.
- Agent-safe swaps: 1 day.
- A ride soak: 1-2 days.

### C. Region scenes with a hand-off (class M)

Split the map into regional scenes, each built like today's whole map. For example, 2 x 2 regions of about 60 km for
a 104 km map.
- **The regions overlap by 6-8 km**, and every settlement in the overlap is in both.
- **They share world coordinates:** each scene sits at its offset.
- **The hand-off:** when the player crosses the midline of an overlap (with hysteresis), the open world ends this
  mission and opens the neighbour's at the same world position.
  - Everything that matters already rebuilds from the campaign: parties, people, settlements, interiors and the
    player's column.
  - What crosses over is the player agent's state: horse, health, wielded items and camera. It is captured and restored,
    as `OpenWorldPlayer` respawn already does.

**Gains:**
- **Any size:** memory is bounded by one region.
- **Every region can have the best ground:** native-like 1.6-3 m texels, level-10 heights and 7+ layers per node.
- **No engine risk at all.**

**Costs:**
- **A loading screen at each crossing**: today's whole-map load (about 1-2 minutes) for a region of the same size, or
  less for smaller regions.
- **How often:**
  - At walking pace (a day's march is about 3.9 km at 2x) a 50 km region is many campaign days: hours of real play
    between crossings.
  - On a fast horse it is every 20-30 minutes.
- **No battle, siege or conversation can span a crossing.** The crossing waits until the player is clear: battles are
  fought where they start, and the overlap is wide enough for any battle.
- **It breaks the "one native scene" goal** (open-world native engine goal). It is a fallback, or the path beyond 2-3x.

**C2, preloaded hand-off (research spike first).**
- We already `Scene.Read` settlement pieces into scratch scenes while playing. If a fully read neighbour scene could be
  handed to the next mission, a crossing would be a short fade (agents and behaviours re-initialise) instead of a load.
- Mission creation reads its scene by name inside native mission init. Whether a pre-read `Scene` object can be adopted
  is unknown.
- Spike: 2-3 days, class M or C. If that needs a patch, C2 is out and C stays a loading screen.

**Effort:**
- C: 8-11 days. The region split and overlap in the builder: 3-4 days. The hand-off manager with state carry and
  crossing rules: 4-5 days. Load-time work (smaller regions, OS file-cache warm-up of the next region's files while
  riding toward it): 1-2 days.
- C2: +2-3 days for the spike, plus 3-4 days if it works.

### D. World shift / ring-buffer terrain (class X: rejected)

**The idea:** keep a 16 x 16 terrain window, refill nodes that fall behind with terrain ahead, and shift every entity and
agent by one node.

**Why it is rejected:**
- Re-origining a node: render frame, physics record origin and the hash key.
- Refilling its ground weights in fixed slices, and changing its layer set (shader headers).
- Shifting the static navmesh.
- Each of these needs new engine code or untested writes into structures the RE has not mapped.
- Moving thousands of streamed entities, PhysX actors, water and particles every few kilometres is its own hitch and
  crash source.
- **Precision is not a reason for it at these sizes.** float32 at 104 km is 7.8 mm and at 200 km 15.6 mm, which is fine
  for agents and animation. Rebasing only matters beyond the patched 200 km.

**Effort:** 25-40 days, high risk.

### E. Two scenes rendered at once: far backdrop (class M/C: deferred)

**The idea:** render a coarse "far" scene behind the playable one through a second scene view (as the doorway portal
views do) to show distant land beyond the terrain's edge.

**Why it is deferred:**
- Only useful if the playable terrain is smaller than the map, which A and B avoid.
- The portal work found live render-target views crash-prone.
- Revisit only for vistas beyond the map edge.

### F. Smarter layer packing (class D: part of A)

The slice cap counts (node, used layer) pairs. At 2x with 16 x 16 nodes the count is today's (about 1,900), so packing
is not the binding limit. The binding limit is texel size. Ways to buy headroom and detail:
- **Sea and seabed nodes on 1-2 layers.** The War Sails map has a lot of open water (step 0 counts the nodes); each sea
  node moved from about 7 layers to 2 frees 5 slices for land.
- **Merge roles that differ only in tint** (two grasses of one region) on far, flat nodes. Keep all roles near
  settlements and roads.
- **Experiment W1: mixed weight levels.** The xscene carries a `weightmap_levels` value per node and per layer, and the
  CPU images keep their own PNG size. Does the GPU array take mixed sizes (resampled, or allocated at the maximum)?
  - If it does: land nodes at level 10 and sea nodes at level 7, at no extra slices, for less memory than all-10.
  - The answer is one build plus a texarray trace.
- **Experiment W2: seasons.** Do the per-season `layer_is_used_mask_*` add slices for other seasons, or only the
  loaded one? If they add slices, a season-specific build frees slices.

## 4. Ground detail near the player (any approach)

A and B leave ground materials at 6.4-12.7 m texels. Native battle scenes reach about 1.6 m with painted detail. Near
the player, detail comes from what already streams, not from terrain weights:
- **Battle-tile props and decals** (the native scenes' own scatter) within about 300 m;
- **RoadStreamer surface meshes** (roads R3);
- **FloraStream grass** at native density.

This is the WILDERNESS / NATIVE_GROUND line of work, and it scales with the player's surroundings, not the map.

## 5. Plan

| step | what | class | days | gate |
|---|---|---|---|---|
| 0 | **Measure today's memory by part**: load `cwe_naval_full` with the 2 s private-bytes sampler; record the terrain (texarray trace, GPU textures), navmesh, PhysX and flora shares; read heightScale at runtime (H1) | M | 1 | the breakdown backs section 3's arithmetic |
| 1 | Builder per node: height and ground passes stream their input; per-node height levels; sea nodes on 1-2 layers | D | 5-6 | `cwe_naval_full` rebuilt identically in less RAM |
| 2 | W1 and W2 experiments (weight-level mixing, season slices) | D | 1 | decides weight levels for step 3 |
| 3 | **1.5x build** (78 km, 4.9 km nodes), navmesh by need; soak ride and a 2,000-man battle | D | 3 | ≤ 19 GB private, load ≤ today + 1 minute, frames as today |
| 4 | **2x build** (104 km) if the user wants it after riding 1.5x | D | 2 | ≤ 20 GB, no new hitches |
| 5 | **B, height streaming**, if the ground near the player looks too coarse at 2x | C | 6-8 | swaps under 40 ms, no agent falls, flat memory over a lap |
| 6 | C or C2 only if the user wants 3x or more, or native-grade ground everywhere | M | 8-14 | crossings as decided with the user |

**Total to a measured 2x on one scene:** about 12-13 days (steps 0-4). Add 6-8 days for B, and 8-14 more for C if ever.

**Decisions for the user:**
1. **Scale:** 1.5x or 2x? At walking pace a day stays about 48 minutes, so every journey takes 1.5-2x the days.
2. **Is a loading screen at region crossings acceptable** (C), if 3x or more is wanted? Otherwise 2-2.5x on one scene is
   the ceiling.
3. **Vertical scale:** mountains only wider (recommended), or taller too (needs H1)?

## 6. Recommendation

**Go with A, data only, after step 0's measurement:**
- grow the map to 1.5x and then 2x on the one scene we have, with bigger nodes, per-node height levels, sea nodes on
  1-2 layers and a navmesh by need;
- expect about 18.5-19.5 GB at 2x, with no engine change at all;
- the real work is a per-node builder that fits in the laptop's RAM.

**Add B (TerrainLod height streaming, existing calls only)** if the ground near the player looks too coarse at 2x. It
keeps heights memory-flat whatever the size.

**Reject D** and defer E.

**Keep C (region scenes)** as the only route past about 2.5x, and decide it with the user: it trades "one native scene"
for any size.

## 7. Scale audit for cwe_naval_x15 (S5, 2026-10-24)

The 1.5x world is the same 16 x 16 nodes at 4,884 m (78 km square), its cells built at 75 m a campaign map unit
(build_stitched_world --scale 75; world_meta_cells_<dir>.txt 'scale'). Everything that places campaign data in the
world must read that scale; everything native-sized (settlements, roads' widths, a quarry's ring, fence pitch) stays in
real metres.

**Builder, fixed on claude/s5-countryside-a146af:**
- native_ground.RegionMaps took its scale from world_meta_naval.txt (50) and cached without it: every campaign forest,
  terrain type and battle-scene region would sit at 2/3 of its true position at 1.5x. Now `RegionMaps.load(...,
  scale=)` with a cache per scale; `build_ground(map_scale=)`, the countryside and ground_stats (the scene's own
  native_scene_map scale) pass it. Unchanged at 50.
- build_native_scene's `river_data.network` and `road_data.bridge_sites` calls and wilderness.py (hideouts x 50, the
  terrain raster, bridges and rivers) took no scale: fixed by S1 on claude/s1-build38b (the cells' world_meta scale;
  bridge_sites' cache key carries it).
- tile_relief.py: the high-pass wavelength was today's 12.7 m grid; now the world's own coarse spacing (9.5 m).
- Already scale-correct: roads.py (scale passed through, hideouts and terrain raster), river_mask and terrain_raster
  caches (scale in the key), the road-tier raster (world metres on both sides), countryside.py (real metres throughout).

**Runtime:**
- Pacing scales by itself: `RealTimePacing.WalkScale` divides the walking speed by the metres a map unit, so at 75 m a
  unit a 100-man party still walks 1.4 m/s and a campaign day lasts about 70 real minutes (47 today). Every rate keeps
  its native ratio to travel; a journey takes the same campaign days and 1.5x the real minutes.
- C# thresholds in map units (Jobs, AskDialogue, Couriers, TownEvents, Law) are campaign-relative ("bandits near this
  town on the map") and correctly stretch with the world; thresholds in world metres (radii, streaming, party tiers) are
  real distances and correctly stay. Three tests hard-coded 50 (FrameBudgetAb, AutoTestIndoors, AutoTestKnowledge):
  fixed to LivingWorld's scale.

**Results (S1's cwe_naval_x15 builds, 2026-10-25; 16 x 16 nodes of 4,884 m at 257 vertices, 19.1 m spacing):**
- Pass 1 (builder only) found one more scale fault: each campaign map tree stood for a fixed 5,000 m2 of forest smoothed
  over a fixed 75 m, so with the trees spread over 2.25x the land the forests came out a third thinner (forest floor
  1.7 % against build 41's 2.7 %, conifers 2.2 against 3.1). RegionMaps now scales both with the map (identical cover at
  50 and 75, default world unchanged; S5 3e5ae5d).
- Step 4 (the full build): forest floor 3.0 %, conifers 3.4 %, base soil 50.8 % (build 41: 2.7, 3.1, 50.9); roads
  1,256 km, 467 of 469 settlements connected; 233 work sites, 90 scenery sites, the farmland; 95,977 countryside props in
  3,867 streamed units, busiest 1 km square 530; navmesh censuses clean.
