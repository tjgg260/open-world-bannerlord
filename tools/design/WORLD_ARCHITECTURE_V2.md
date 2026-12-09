# World Architecture v2

User decision, 2026-10-19: all five parts. Owners: the world lane (build side, data, builder) and the performance lane
(runtime, engine). Fidelity rule: up close the world must look identical to native or better, and the skyline must
stay. Process: test runs are bundled, at most one queued at a time; small fixes ship as incremental re-cuts, not full
rebuilds.

## Where we are (2026-10-19)

| | today |
|---|---|
| frame | with TickGate (tick_gate_radius 400): countryside 17.7 ms, port ~26.6, gate ~26.5 (frameab); main-thread bound (GPU 60-70% at the gate). Targets: 12-14 / under 16.7 ms |
| main-thread waits | physics join 0x5B1036 15-24% (3-7 ms); render-prep joins and list clear ~20%; allocator lock in free 3-8% |
| per-frame entity passes | entity tick ~3.6 ms + list clear 0x1CC4A0 ~2 ms, over 217k-240k slots, all live |
| baked entities | 129k (build 20): battle tiles 69.5k, road decals + roadside 31.5k, far stand-ins 19.6k, water 8.6k |
| streamed | 568 settlements (packs, loaded within 2.5 km, 4 ms a frame on the main thread); interiors; flora near the camera |
| terrain | 16 x 16 nodes of 3,256 m, heights level 8 (12.7 m), weights level 9 (6.4 m texels), 1,900 of 2,048 slices |
| navmesh | 546 MB, 4.7 M faces (3.55 M of them settlements), baked whole-map |
| build | ~48 min end to end (builder ~40, then stream / interiors / sieges / gates ~8), mostly one core, 9-10 GB peak; machine has 24 cores, 32 GB |

## The five parts

### 1. Stream everything except terrain (build: world lane; runtime: performance lane)
Only what lies within 2-3 km of the player is in the scene. The skyline stays as stand-ins, and the whole-map navmesh
stays baked, so AI can path anywhere.
- **Step 1, done in code and tested crash-free one cut at a time:** `stream_settlements.py --road-stream --tile-stream
  --water-stream`, a ~3.5 min re-cut of the built world. Road decals go into their settlement's pack, each battle tile
  becomes its own streamed unit (`tile_<k>`), and water planes go to WaterStreamer. Build 20: 129k baked entities to
  about 21k. The combined test is queued. It needs a6df351 + 9f62540 + f8c845c on main before deployment.
- **Step 2 (build):** the far stand-ins (19.6k entities under 440 roots): drop the small pieces (stalls, sacks, tents,
  small houses: invisible at 2.5 km+). Roadside props (375) and wilderness buildings go into packs where their navmesh
  is already baked. Must stay baked: bridges (75 pieces), spawn and tactical entities.
- **Step 3 (runtime):** a fade-in for streamed units (no pop). `GameEntity.SetAlpha` on the unit's root, 0 to 1 over
  ~1 s, a few roots a frame, with `SetReadyToRender(false)` until the copy is complete, so a half-built unit never
  shows. The far stand-in hides when the alpha reaches 1. To check in game: whether every material honours the entity
  alpha (alpha-tested foliage and decals may pop instead); the fallback is a ramp in steps of 0.25. Cost: negligible.
- **Step 4 (build, for part 3):** far stand-ins without physics (far_models.py drops their bodies). Nothing walks into
  a map-icon model, and the real settlement replaces it near.
- **Gain:** the entity tick (~3.4 ms) is already taken by TickGate. What still scales with live slots: the list clear
  0x1CC4A0 (~2 ms at 235k), the flag pass 0x1CECA0 (~1.2 ms), the render-prep join spin and part of the allocator-lock
  wait. From ~240k to ~60k slots: ~2-4 ms more, measured after the cut world deploys (frameab countryside / gate / port,
  spotwalk). The cut also removes most static PhysX bodies (tiles, decals, water), which shrinks part 3's wait.
- **Risks:**
  - pop-in at 2.5 km in clear weather (the fade, plus keeping the stand-ins);
  - streaming hitches on fast travel (part 4);
  - a world deployed before a branch has the runtime (no water or rocks for that branch's tests).

### 2. Finer ground near the player (data: world lane; runtime swap: performance lane)
- **Data:** fine heights per node at level 10 (1,025 a side, 3.2 m), from the same pipeline at 4x resolution.
  Settlement ground comes from the native scenes' 1 m terrain, rivers and moats are carved at 3.2 m, and roads are laid
  at 3.2 m. Written as `terrain_fine_<scene>/<x>_<y>.png` (u16).
- The base `terrain.bin` stays level 8 for the distance, or drops to 7 to save memory.
- **Runtime (performance lane):** TerrainLod.SetNode, measured 31 ms for a level-10 node (prep 4, heights commit 6,
  normals 1, physics fill 4, PhysX heightfield rebuild 15).
  - Spread over 5 frames, one stage a frame; the heights are resampled on a worker beforehand.
  - The PhysX heightfield one level coarser than the visual (level 9, ~4 ms instead of 15). Agents' feet and ground
    queries use the CPU height image, which gets the full level at once; ragdolls and missiles use the heightfield.
  - Ring: the player's node, its 8 neighbours, and 2 ahead when riding; demotion with hysteresis (one node beyond the
    ring). At most one swap at a time and one start per 0.5 s: at riding speed a 3.2 km node takes ~4.5 min to cross.
  - Agent-safe: no swap of a node with agents within ~20 m of a ridge or bank where coarse and fine differ by > 1 m
    (retry next second), until the fine navmesh exists.
  - Cost: no steady change; per swap 5 frames of 1-6 ms instead of one 31 ms frame. Memory ~18 MB per fine node,
    ~200 MB for an ~11-node ring.
- **Fixes at the cause:** the 12.7 m grid's pyramids, pits and steps, one-vertex river trenches, narrow moats under
  bridges, and props floating or sunk on ridges. The despike and slope-cone workarounds can then go.
- **Gain:** visual. Frame cost ~0 between swaps. Memory: fine heights only for the promoted ring.
- **Risks:**
  - The navmesh is baked from the coarse grid: walk surface and navmesh would differ by up to metres. So bake the
    navmesh from the fine heights (navmesh build cost: part 5).
  - A swap under walking agents (swap only nodes with no agent near their edge, or snap them).
  - The weights cannot stream: materials stay level 9.
  - Build memory: 16x the vertices, so per-node tiles in worker processes.

### 3. Physics only near the player (performance lane; stand-in bodies: world lane)
Measured cause: the main thread joins the physics step (0x5B1036) for 15-24% of every frame, 3-7 ms. The step's PhysX
work is the ABP broadphase (on workers) and the static scene-query AABB tree build (on the physics thread). Both are
sized by the static bodies of the whole-map scene and churned by streamed adds and removes, not by moving actors.
- **Runtime:** pieces get bodies only within a physics radius (~1.2 km, off beyond ~1.5 km). The loader already copies
  pieces without bodies and adds them later (PhysicsLaterStep); a gate decides by distance and takes them off again,
  budgeted like TickGate.
- **Far stand-ins:** no physics at all (a runtime switch now; the bodies dropped at build time later, part 1 step 4).
- **Engine, in place:** the PxSceneDesc qword at 0x374E5C (dynamicTreeRebuildRateHint 100) behind a switch, A/B'd after
  the gate. No broadphase-region patch: ABP has no region API to patch in place, and the body count is the lever.
- **Gain:** ~3-5 ms in the countryside, partly delivered by part 1 (the tiles' bodies leave with them). The queued
  frameab "far physics" A/B gives the number and a body census.
- **Risk:** AI far from the player walking through un-bodied props (it runs on the navmesh, which has them as holes);
  ships and missiles beyond 1.2 km (none in practice).

### 4. Town and pack loading off the main thread (performance lane)
- Today a settlement's pieces (~12 xml / ~50 engine entities each) are read and copied on the main thread within a
  4 ms budget: 5.8 ms a piece median (p90 8.5 ms; 125 settlement loads, 21k pieces). The slow pieces (up to 32 ms) do
  not follow entity count: first-visit resource loads and per-read overhead drive them.
- RE answer: the engine's scene read and entity creation are main-thread only (thread-local allocator, unlocked scene
  entity lists).
  - Off the main thread go: pack unzip and file reads (the next pieces' bytes read ahead), row parsing, prepared rows,
    resource warm-up lists.
  - On the main thread stay: the scratch-scene read and the copy.
- Runtime only: read-ahead and parsing on workers, first-visit resources warmed ahead, and a strict budget (a piece is
  read only when the frame has headroom). Piece size stays as it is: smaller pieces would only add reads. Bodies
  already come later.
- **Gain:** the loader under 4 ms on any frame; the worst streaming frames from 50-150 ms to about 10 ms. A settlement
  takes ~2x longer to fill in, well inside the 2.5 km lead (~200 s at riding speed).

### 5. Incremental, multi-core builder (world lane)
- A stage graph with cached outputs keyed by a content hash of each stage's inputs: code version, parameters and
  upstream artefacts.
- Stages: heights and stitching, settlement ground, rivers and roads, water fill, native ground, bake, navmesh,
  stream / interiors / sieges / gates, entity cuts.
- A change reruns only the stages downstream of it. Example: a water_fill rule reruns water fill, bake and stream, not
  heights, ground or navmesh.
- Per-settlement and per-node work (ground stamping ~20 min, outer-mesh ground, scene conversion, bake ~3 min, ground
  painting ~6 min) runs in a process pool: 6-8 workers within 32 GB.
- **Builds into a staging folder and swaps at the end.** Today the wrapper copies the world aside and restores it on
  failure (7f55913), because the builder rewrites the deployed world in place.
- **Gain:** a full build from ~48 to an estimated 12-15 min; a typical fix 3-8 min instead of a full build. It is also
  what makes part 2's 4x heights affordable.
- **Risks:**
  - cache keys that miss an input (stale output): hash the code of each stage's modules, plus a manual "clean";
  - RAM with parallel workers (cap the workers by free RAM).
- **Status (2026-10-21): per-settlement products cached** (tools/world/build_cache.py). Each product is keyed by a
  content hash of its stage's code and its own inputs (the settlement's scene files, its placement and level offset,
  the grids round it, what its neighbours changed there); a build reuses every product whose key it finds:
  - `settlement_nav`: its authored faces and bridge strip, kept free of the mesh's numbering (nav_products.py) and
    replayed in bulk; the grid changes neighbours hand on (shared hole edges) are part of the key;
  - `ground_window` (its own ground converted to roles), `ground_rank` and `ground_node` (per terrain node: the
    heights, tiles, settlement windows and roads that reach it);
  - `settlement_bake` (its props, clutter lift, off-ground list; the ground and water cells its props read are checked
    on reuse), `settlement_props`, `stream_pieces`, `siege_layer`, `interiors` (all of them: they read no world);
  - `kept_faces` and `port_hole` (the grid's hole round each settlement).
  Global steps run every time: heights, placement and stamping, roads (their own cache), rivers and water, the terrain
  nodes, navmesh assembly, ground allocation, scene writing, gates. The navmesh is built right after the terrain is
  final and checked at once (edge integrity, island census: gate_scan.integrity / island_census), so a bad build
  stops minutes in. CWE_BUILD_CACHE=off (or --no-build-cache) builds everything: the A/B. Identity checks build into
  a shadow module (Modules/CWEShadow, wrapper -ModuleDir) and compare every world file with the deployed world.

## Order

1. **Part 1, step 1 now:** the cut world. Combined test, then the runtime on main, then deploy, then one bundled
   re-profile (frameab countryside / gate / port, spotwalkall).
2. **Part 3's runtime right after the re-profile (performance lane)**, the largest measured wait and runtime-only (the
   physics gate in PhysicsLaterStep, stand-ins without physics), **with part 5 in parallel (world lane):** the builder
   speed-up pays for every later step.
3. **Part 4** (performance lane, runtime only).
4. **Part 1, steps 2-4:** far stand-in trim, pack moves, stand-ins without bodies (world); fade-in (performance).
5. **Part 2:** fine-height data once the builder is incremental (world); the TerrainLod ring (performance).

Each step: one bundled test run (after-snaps at the playtest spots with the float and water checks, plus a frame A/B by
the performance lane), merged to main through the coordinator. Background measurements: side-session-notes
world_arch_v2_engine_parts.md and perf_tickgate_2026-10-19.md.
