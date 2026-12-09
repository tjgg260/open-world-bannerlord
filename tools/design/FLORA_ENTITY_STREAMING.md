# Hand-placed flora as streamed entities: the map-wide plan (S5, 2026-10-27; after the Sargot polish)

## Why

The battle scenes' and settlements' hand-placed flora is what makes native ground look lived-in: rocks, brushwood,
shrubs, green mixes, and the settlements' own trees. In the Sargot pilot it rides in the world's `flora.bin`
(`--tile-flora`). Map-wide it doesn't fit there:
- **Size:** about **5.0 M** instances from the battle tiles and **2.9 M** on the settlements' own ground (a 1-in-10
  sample, 2026-10-26). That's ~0.8 GB of flora.bin.
- **Memory:** up to 3 KB an instance in the 64k load test.
- **The tree pass:** the engine's O(n²) per-bucket pass at load ran into tens of thousands of trees per kind and node
  in build 50.
- **No streaming:** the engine reads flora.bin once at load, and there is no known runtime path into its records.

The countryside props, crop stages and city clutter already stream as **merged, physics-free entities**: one entity a
cell, carrying `meta_mesh_component`s with position, rotation and scale. The perf lane confirmed on build 50 that a
flora kind's own meta mesh draws as an entity (`tree_aspen_summer`). So the hand-placed flora can stream the same way.

## What streams

- **Kinds:** every non-tree flora.bin kind (rocks, brushwood, shrubs, green mixes, flowers, crops). The trees too,
  which drops them out of the engine's tree pass entirely. An instance's u32 is its variation index. The variation
  name is its meta mesh: 87 % of placements have every variation name present as a package asset, and 100 % have
  their sub-meshes. The gaps are some spruce and pine variations, which stay in flora.bin or layer flora.
- **Seasons:** a flora kind has a variation set per season; an entity's meta mesh is fixed. Each cell holds one
  merged entity per season, tagged `cwe_flora_<season>`, and a small runtime switch shows the current one. This is
  the `CropCalendar` pattern, already built for the crop strips. Summer-only would be the cheap first step.

## Cells, radius and budget

Two tiers, so the small kinds don't load at shrub distances:

| Tier | Kinds | Cell | Stream in / out | Instances a cell (mean, 4,300/km²) |
|---|---|---|---|---|
| near | view ≤ 100 m: rocks, brushwood, green mixes, flowers | 128 m | 250 / 320 m | ~70 (towns' green ~300) |
| far | shrubs, trees, kinds seen to 5 km | 256 m | 800 / 950 m | ~120 |

- **Resident at once:** ~20 near cells (~1,500 components) and ~40 far cells (~5,000 components), about 6,500 in all
  against the 64-193k of a static flora.bin. Memory follows the radius, not the map.
- **Pop-in:** cells arrive at 250 m and 800 m, well beyond their kinds' own view distances (50-100 m, shrubs further).
  Nothing pops into sight. That's unlike the grass square, which popped because its 200 m edge sat near its 150 m view.
- **Per cell:** unpacked on the loader's worker; about 4 ms to adopt on the main thread (today's piece numbers). Riding
  at 12 m/s crosses a 128 m near cell about every 10 s, so roughly 1 near and 1 far cell a second, well inside the
  loader's budget.

## Builder

- `tile_flora.plan` / `plan_settlements` already produce the instances, kept by the props' rules and seated on the
  ground (fine heights first).
- A new writer, `tile_flora.cells()`, groups them by tier and cell instead of writing flora.bin. It emits
  `<game_entity name="cwe_fl_<tier>_<ix>_<iy>">` with `meta_mesh_component name=<variation> position=… rotation=…
  scale=…` (the merged-entity format countryside.py writes), one per season.
- `stream_settlements.py` cuts them into the packs like the other units: add `cwe_fl_` to its unit regex, the way the
  `cwe_cs_` countryside cells became `tile_c` units. The prewarm stub keeps one instance of each meta mesh.
- Pilot first (Sargot's 193k instances ≈ 1.6k cells), then map-wide. The xml and packs grow ~150 B an instance, so
  map-wide is ~1.2 GB before pack compression. Check the disk first (C: has ~30 GB free).

## Loader

- `NativeSettlementLoader` takes any `tile_` id as a unit of its own. Add two unit kinds, `flora_n` and `flora_f`, with
  their own in/out radii in battle_settings (`flora_cells_near_m`, `flora_cells_far_m`; 0 = off, so the switch is
  there), as the city district cells have theirs.
- No physics bodies, so cells skip the collision check and the navmesh. Adoption is the merged-entity path the crop
  stages use.
- The season switch: `CropCalendar.Scan` on each piece's `cwe_flora_<season>` tags.

## Steps and estimate

1. Builder: cells for the Sargot pilot, summer only, behind `--flora-cells`, with flora.bin keeping only what can't be
   an entity. ½ day.
2. Loader: the two unit kinds, their radii and switches. ½ day.
3. Perf-lane run at Sargot: load, frame times at the gate and riding 2 km, resident components, adoption ms. Then the
   four seasons.
4. Map-wide: all tiles and settlements, after a pack-size and disk check.

What it replaces: the static tile and settlement flora.bin for anything an entity can carry, and with it the
tree-pass risk (`--tree-cap` stays as the fallback).

## Step 4 as built (S5, 2026-10-31): `--flora-cells-all`, `flora_cells.py`, `FloraRegions.cs`

The pilot's road doesn't scale (the estimate on 7.96 M instances), so map-wide differs from the plan above in three ways:

- **Region files, no manifest rows.** `StreamPacks/<world>_flora/r_<x>_<y>.fpk`, one per 1,024 m: an index, then deflated scenes.
  `FloraRegions.cs` reads an index on a worker as the player comes near, and only cells within their removal radius are units in
  `_settlements` (a few dozen). About 25,000 manifest units would have lengthened the loader's unit walk about 6x.
- **One season in memory.** A cell has scene `n` (37 % of the instances look the same all year) and `s0`-`s3` (native order: summer,
  autumn, winter, spring). Only `n` and the current season's are unpacked and loaded. When the scene's season changes (`SeasonSwitch`,
  behind its fade; checked every second) the resident cells are removed and come back in the new season. Tagged per-season entities
  under the `CropCalendar` switch would hold 1.85x the components.
- **The builder spools to disk.** Batches of 100 tiles, 36 bytes an instance by region, then a per-region writer: nothing passes
  through the scene xml or `stream_settlements`. Prewarm: `SceneObj/<world>_flprewarm<k>`, read for the load's season only, so a
  season's first use after a switch is not prewarmed.

Also: a variation with no meta mesh falls back to the kind's first that has one (so `flora.bin` stays nearly empty and out of the tree
pass), `debug_flora` is dropped, and positions are written to 1 cm. The switch is the pilot's `flora_cells`. A world built without the
flag has no `_flora` folder and runs as before. Hand-placed trees and rocks in cells had no physics, as in the pilot; step 5 below adds them round the player.

Measured (dry run over all 5,895 tiles into scratch, the settlements not included, 2026-10-31): 5.06 M instances, 12.95 M components in 65,172
scenes, 1.84 GB of xml, **0.32 GB** in 1,224 region files; 8,917 near and 10,648 far cells; 287 instances with no meta mesh in any season
(dead spruces, one pine: flora.bin); peak RAM 1.6 GB, 11 min at idle priority beside a running game. Resident (summer, tiles): mean 34 units and
8,000 components, p95 56 and 32,000, worst spot 62 and 83,000. With the settlements' 2.9 M instances, about 0.45 GB of packs and about 0.3 GB of spool.
A season change reloads the resident cells: 34-56 cells at the pilot's 8-10 ms each, 0.3-0.5 s of loading paced by the stream budget, behind the fade.

## Step 5 as built (S5, 2026-10-31): `flora_bodies`, `FloraBodies.cs`

The user's decision: tree and rock collision only within sight. DLL only: it reads the cells of a world built with `--flora-cells-all`, so
build 57 needs no rebuild. Off by default (`flora_bodies=0`: no spot read, no entity, the unpack as before). Nothing here has run in game.

- **Which instances.** A mesh with a `body_name` in `flora_kinds.xml` keeps that native shape (trees only; bushes and grass have none). Native's
  flora rocks have no body at all, so `rock_new_*` from a bounding radius of `flora_bodies_rock_min_m` (1 m; 630 of 8,040 such rocks) get a
  cooked six-sided dome. Saplings without a body stay without one, as in native.
- **First built with radius 200 m, cap 500 (see "after build 57's ride" below for the change)** (`flora_bodies_radius_m`, `flora_bodies_budget`), off again at 15 % further out. Census by the same table on a dry run of
  every 12th tile (points within 100 m of a tile's centre; n + summer; the settlements' own ground not counted):

  | radius | trunks mean | p90 | p99 | max | rocks max |
  |---|---|---|---|---|---|
  | 100 m | 3 | 6 | 52 | 268 | 15 |
  | 150 m | 7 | 16 | 135 | 390 | 35 |
  | 200 m | 12 | 24 | 226 | 680 | 46 |

  Hand-placed trunks are few (4 % of components: 32 a tile; the forests are the engine's own trees, which carry their bodies already). So 200 m costs
  little where sight is long, and in the thickest wood the cap shortens the reach (about 170 m at the worst sample), where trunks hide what lies beyond.
  Body count is the cost PhysX pays (WORLD_ARCHITECTURE_V2 part 3); per-body cost is unmeasured until the check.
- **Churn.** Worst density 5,400 a km2 at a gallop of 12 m/s: about 30 adds and 30 removes a second, against 3 a frame. Usual ground: under 1 a second.
- **Budget.** After the loader's step, from its slice: `flora_bodies_per_frame` (3) within `flora_bodies_budget_ms` (1). Nothing on a frame that read or
  removed a piece or follows a long one, unless the next body is within 40 m (then 1) or the queue has waited 8 frames.
- **Safety.** A body waits while any agent is within 3 m of the spot (plus a rock's radius): it never appears on the player. Bodies stand only where
  the cell's meshes are in the world (`Complete`, not `Removing`, the same season's list), so no invisible walls; they go first when a cell leaves.
- **Shapes** are loaded on the loading screen, so no first use reads the disk in play. Scale goes in 0.2 steps because the engine's preload takes a scale and
  may cache a body per scale. Whether `AddPhysics` honours the frame's scale was not read from the engine: the first six bodies log their physics box.
- **Known limit.** The navmesh has no holes for these trunks, so AI near the player meets them as it does native flora bodies, and AI beyond the radius
  walks through them. The check says whether anyone sticks. No `BodyOwnerFlora` flag: the engine may expect a flora record behind a body so flagged.

## Kinds short of a meta mesh (S5, 2026-10-31, offline against build 57)

`Resolver.meshes` takes the variation's meta mesh, else the kind's first that exists, else `SIBLING`; its source and `SIBLING` are in the fingerprint, so a change replans the tiles and rewrites the regions.

- **No mesh in any season, carried by `flora.bin` (571, the engine draws them):** `flora_tree_spruce_06_dead` 316, `flora_tree_spruce_05_dead` 202, `tree_high_t_pine` 53.
- **Summer, autumn and spring missing, winter only (about 17,700 together):** `flora_tree_spruce_01` (fixed by `SIBLING`: `tree_spruce_2`), `tree_high_q_pine`, `tree_high_u_pine` (their one mesh is also `tree_spruce`; up to 1,496 and 3,040 from the settlements' flora.bin; fixed the same way).
- **Winter missing (about 300):** `flora_tree_spruce_young_01`, `tree_high_o_pine_sprout_a` (`tree_spruce_winter_5` has no meta mesh; `SIBLING`: `tree_spruce_winter_6`).
- **Collapsed onto a sibling, nothing lost:** `tree_spruce`, `tree_spruce_5`, `tree_spruce_6`, `tree_spruce_winter_5` in the mix and forest kinds.
- **Never placed:** the campaign map's kinds (`map_spruce_b`, `map_spruce_c`, `main_map_forest_mix`, `worldmap_tree_*`).

## Step 5 after build 57's ride (S5, 2026-10-31, offline)

Radius 80 m, cap 200 now; off until the next check. The perf lane's ride, on against off (one run each):

- **Standing frames did not change with 500 bodies live, so the cost follows churn, not the count.** 6,206 adds and 6,007 removes in 4,263 m. The census above missed this: its dry run had no `extra`, the pilot's tree layers, so the ground round Sargot is far denser than it says.
- **The long frames are the settlements' own physics, on this run only:** deferred bodies 4,958 ms in all (worst 1,792), against 54 ms off; slow pieces 5,218 ms against 1,832, in `copyfrom` with one body. Why flora bodies slow them is not proven. The body's own adds are 0.07 ms; `e.Remove` was not timed and now is.
- **The physics boxes:** `AddPhysics` honours the frame's scale (`bo_tree_spruce_3` 9.41 m tall at 1.0, 11.29 m at 1.2). The negative widths come from `ComputeGlobalPhysicsBoundingBoxMinMax` on a turned frame: min and max are turned, not re-sorted.
- **585 live against 500:** the cap only limited adds, and the keep ring is 1.32x the area. The reach now comes from 3/4 of the cap.

## Seasons: why grass and far trees go after a live change (S5, 2026-10-31, static RE, not run)

`0x1B6300` (`cmp rax, rdx; jne` at `0x1B6303`, in the scene's terrain set-up, called once a scene) files a layer's records in `flora + (season + 0x10C) * 0x20` only for the scene's current season. Native never changes season in a loaded scene, so that's harmless there. For us the other three lists stay empty: `ReplanAll` queues 0, and native `SetSeason` drops the layers' tree groups (`0x3EF310`) and builds nothing, which is also why it took 107 ms and not the estimated 3-8 s. Layer trees and grass come back only in the load season. Cells (their own seasons) and the terrain are not affected.

`flora_all_seasons=1` nops that `jne` for the world's load, so all four lists exist and `BuildFlora` still builds only the current one. To check: the "near flora re-plan (N records queued)" line, the private bytes at load (each record makes a 0x170-byte manager; its other memory is unmeasured) and the time of the native call, now doing real work.

## Season flora cost and body churn (S5, 2026-11-01, static RE and build 57's logs, the new code not run)

**Load with `flora_all_seasons=1`:** first frame 48.3 s against 27.5 s, almost all between `LightCycle.OnInit` and the portal doors patch (19.2 s against 1.4 s), with GPU memory flat. One run, which also lost 30 s before the patch is written. Filing is only small allocations and load builds only the current season, so the cause is not located. `flora_lazy_seasons=1` files a season's list when a switch to it starts (`SeasonFlora.File`, the block at `0x1B6309`), so a normal load pays nothing. If the cost comes from something that reads the filled lists, it may show at the first switch instead. `flora_all_seasons` stays as it was; a list already filled is left alone.

**SetSeason's 10 s:** not `0x3EF310`, the terrain or the first chunk drop (70-200 ms with empty lists), not the streamed records (about 90 ms for 57). That leaves the 18-19 far records a season, the chunk drop after each record, and the tree groups. Winter took 4.5 s against 10.4-11.2 s with almost the same count. `season_path=3` (`SeasonFlora.Build`) does the same work a stage a frame and logs ms per layer. The new season's managers stay fenced from the gather (`+0x160`) until their layer is built. A layer is still one unsplittable block, and the trees are missing between stages, so it needs the cover.

**Body churn:** at 80 m, 3,344 adds and 3,336 removes cost 1.4 s directly, against about 15-20 s lost on the route. The long frames are the settlements' own work: deferred bodies 54 ms off, 1,713 ms at 80 m, 4,958 ms at 200 m; `copyfrom` 234, 1,350, 2,069 ms. The cause is unproven. Hysteresis doesn't help a straight ride, as what enters the ring also leaves it (adds per metre = 2 x radius x density). `flora_bodies_hold=1`: no add or remove while the loader works on a settlement or has deferred bodies queued, but for an add within 40 m.

## The season switch's 10 s is tree thinning (S5, 2026-11-01, perf lane on 4884f32a plus static RE; the fix not run)

Back to summer on `season_path=3`: layers 0.8-132 ms each, then `flora tree groups` 10,019.6 ms. `0x3E8950` with the scene's flag at `+0x2C4C` on files every tree of the season in a 16 x 16 grid over the whole map (`0x3EEC70`), then each standing tree removes the others within its own 3D radius among its cell and the 8 round it (`0x3EEED0`, `0x3EF0B0`, two passes on the parallel-for). On our map the cells are about 2 km, so each tree tests about 9/256 of all the trees. With the flag off the call only appends each manager's `+0xA8` trees to `+0x80`. The load runs the same call (`0x1B65BE`) for the load season. That the flag is on is inferred from the 10 s; the new log line shows it.

`season_thin_fast=1` (path 3 only): `SeasonFlora.TreeThin` copies positions and radii on the main thread, does the same sweep in native's order on a worker with a grid the size of the largest radius, compacts the managers' `+0xA8` and `+0xD0` lists on the main thread, and calls `0x3E8950` with the flag off.

**Lazy filing, unsolved:** on 4884f32a `SeasonFlora.File` found no records in any layer's set for the other seasons, though the same vectors filled the lists at load under `flora_all_seasons=1`. The only code found that empties `+0x360` is the set's destructor (`0x214560`). The filing line now logs a census. `flora_all_seasons=1` with `season_path=3` doesn't depend on it. The +20 s at load under the nop was one noisy run, and first frames since have ranged from 2.3 to 48 s, so it needs a repeat.

**Hold, narrowed:** on 4884f32a it held 10,300 of 10,748 frames, because flora cells and tiles go through the same loader. It now waits only for settlements and city cells and their deferred bodies.

**The load's own thinning (`season_thin_fast=2`, not run):** the load's call at `0x1B65BE` passes the flag from `+0x2C4C`, which the scene's constructor sets to 1, so it should thin at every load. The whole window from opening the mission to `LightCycle.OnInit` is 15.9-18.7 s, so about 10 s of it is plausible but not measured. The call site now jumps to `SeasonFlora.LoadGroups`, which does the same thinning, blocking as the native call does, then calls native with the flag off. It's armed for the streamed world only, from `PrepareFor` to `OnEndMission`. Other scenes loaded in that time take the same route, and their results match native's apart from the races.

## The switch's video memory spike (S5, 2026-11-01, from the perf lane's 5 s samples plus static RE; `season_gpu_log=1` will measure it)

**It's the terrain, not the flora, as far as the samples show.** It also appears with no flora built: `gpu_cycle` (`flora_all_seasons` off), switch at 03:52:41, SetSeason 75 ms, +840 MB. On `season_path=3` (`lazy`), the peak was +820 MB at 03:02:19, within a second of the terrain stage, and 6,041 MB during the 10 s tree groups that followed, about 130 MB over settled. `SetSeason` passes the terrain stage to `0x450EC0`, whose `0x4538C0` builds new texture arrays list by list (`0x453A60`, objects of 0x3C0 bytes), and waits for them, so the new set exists before the old can go. I haven't located where the old set is freed, or proved the spike is the whole set twice.

**What the staged build does:** it should cut the spike's length, not its height. The native call holds the main thread for its whole length, so the old set appears to stay until it returns: on `gpu_cycle_all` the peak lasted 5-15 s. Staged, frames run between stages, and the peak lasted one 5 s sample at most. With the tree groups at 1 s or less, even the native order would shorten it.

**The settled +450 MB:** before the first switch the two runs differ by about 100 MB (5,750-5,850 against 5,650-5,770). The gap grows with cycling: 6,508 against 6,070 MB by the third round. So it's mostly the other seasons' flora resources, which stay once built. Off also grows about 400 MB, and a load in a single season settles at 5,622-5,716 MB.

**Per-tile textures:** if the spike is the arrays twice, more array slices raise it about twice as fast as they raise the settled figure.

## The stepped path lost the whole-map trees (S5, 2026-11-01, perf lane's `a_thin` plus static RE; fix confirmed in `s_fix`)

`a_thin` (`season_path=3`, `season_thin_fast=1`) has no tree line at valley_edge after any switch. **The thinning isn't the cause:** `lazy`'s last switch, back to summer, ran native's own thinning for 10,019.6 ms on the same path, and its valley_edge shot has lost the same trees. `fa` (`season_path=2`) has them.

**The cause, from the code:** `0x3E6600` makes a manager's cells and chunks once, from what `+0x80` holds at that moment: it skips a manager whose `+0x54` is set, and only the chunk drop `0x3E2280` clears that. It doesn't read the fence byte `+0x160`; only the gather does (`0x3E535E`). Trees reach `+0x80` only at the tree groups (`0x3E8950`). Native has no frame between the layers and the groups, so the chunks are made after them. The stepped path has frames there, so chunks made without the trees stay. Records built later drop their own manager's chunks, which is why the near pines and grass survive.

**The fix:** the tree groups stage calls the chunk drop `0x3E49A0` again before anything opens. What launches `0x3E6600` (through `0x3F0D1B`) wasn't traced.

**So `a_thin`'s numbers leave out the trees' chunks.** Its one 351 ms long frame and settled video memory are without them. The first frames after the groups now make them for about 400,000 trees, so the frame cost and memory need measuring again.

**The spike, from `a_thin`'s `season_gpu_log`:** 3,992-4,036 MB at the start, 4,662-4,849 MB at +200-400 ms, settled about 4,290. The stage lines drop from 4,752 to 4,347 MB within about 60 ms, 0.4 s after the terrain stage. So on this path it's about 650-850 MB for under half a second, before any flora, and the trees' chunks come after it.

**Measured with the fix (`s_fix`, a_thin's settings, one run, no crash):** the valley_edge tree line is back in all four seasons, in the same positions. Long frames after the groups: 311 and 316 ms on the first switch only, under 3 ms of that in our systems, none over 300 ms on the later three. Tree groups 3.6-8.4 ms; the switch is over at 9.7-16.8 s. Video memory (process): 4,023-4,143 MB at the start, most 4,768-4,897 MB at +300-500 ms, settled 4,407-4,528 MB, so roughly 120-240 MB more than `a_thin`'s settled 4,290 MB. Budget 7,180 MB.
# Hand-placed flora as streamed entities: the map-wide plan (S5, 2026-10-27; after the Sargot polish)

## Why

The battle scenes' and settlements' hand-placed flora is what makes native ground look lived-in: rocks, brushwood,
shrubs, green mixes, and the settlements' own trees. In the Sargot pilot it rides in the world's `flora.bin`
(`--tile-flora`). Map-wide it doesn't fit there:
- **Size:** about **5.0 M** instances from the battle tiles and **2.9 M** on the settlements' own ground (a 1-in-10
  sample, 2026-10-26). That's ~0.8 GB of flora.bin.
- **Memory:** up to 3 KB an instance in the 64k load test.
- **The tree pass:** the engine's O(n²) per-bucket pass at load ran into tens of thousands of trees per kind and node
  in build 50.
- **No streaming:** the engine reads flora.bin once at load, and there is no known runtime path into its records.

The countryside props, crop stages and city clutter already stream as **merged, physics-free entities**: one entity a
cell, carrying `meta_mesh_component`s with position, rotation and scale. The perf lane confirmed on build 50 that a
flora kind's own meta mesh draws as an entity (`tree_aspen_summer`). So the hand-placed flora can stream the same way.

## What streams

- **Kinds:** every non-tree flora.bin kind (rocks, brushwood, shrubs, green mixes, flowers, crops). The trees too,
  which drops them out of the engine's tree pass entirely. An instance's u32 is its variation index. The variation
  name is its meta mesh: 87 % of placements have every variation name present as a package asset, and 100 % have
  their sub-meshes. The gaps are some spruce and pine variations, which stay in flora.bin or layer flora.
- **Seasons:** a flora kind has a variation set per season; an entity's meta mesh is fixed. Each cell holds one
  merged entity per season, tagged `cwe_flora_<season>`, and a small runtime switch shows the current one. This is
  the `CropCalendar` pattern, already built for the crop strips. Summer-only would be the cheap first step.

## Cells, radius and budget

Two tiers, so the small kinds don't load at shrub distances:

| Tier | Kinds | Cell | Stream in / out | Instances a cell (mean, 4,300/km²) |
|---|---|---|---|---|
| near | view ≤ 100 m: rocks, brushwood, green mixes, flowers | 128 m | 250 / 320 m | ~70 (towns' green ~300) |
| far | shrubs, trees, kinds seen to 5 km | 256 m | 800 / 950 m | ~120 |

- **Resident at once:** ~20 near cells (~1,500 components) and ~40 far cells (~5,000 components), about 6,500 in all
  against the 64-193k of a static flora.bin. Memory follows the radius, not the map.
- **Pop-in:** cells arrive at 250 m and 800 m, well beyond their kinds' own view distances (50-100 m, shrubs further).
  Nothing pops into sight. That's unlike the grass square, which popped because its 200 m edge sat near its 150 m view.
- **Per cell:** unpacked on the loader's worker; about 4 ms to adopt on the main thread (today's piece numbers). Riding
  at 12 m/s crosses a 128 m near cell about every 10 s, so roughly 1 near and 1 far cell a second, well inside the
  loader's budget.

## Builder

- `tile_flora.plan` / `plan_settlements` already produce the instances, kept by the props' rules and seated on the
  ground (fine heights first).
- A new writer, `tile_flora.cells()`, groups them by tier and cell instead of writing flora.bin. It emits
  `<game_entity name="cwe_fl_<tier>_<ix>_<iy>">` with `meta_mesh_component name=<variation> position=… rotation=…
  scale=…` (the merged-entity format countryside.py writes), one per season.
- `stream_settlements.py` cuts them into the packs like the other units: add `cwe_fl_` to its unit regex, the way the
  `cwe_cs_` countryside cells became `tile_c` units. The prewarm stub keeps one instance of each meta mesh.
- Pilot first (Sargot's 193k instances ≈ 1.6k cells), then map-wide. The xml and packs grow ~150 B an instance, so
  map-wide is ~1.2 GB before pack compression. Check the disk first (C: has ~30 GB free).

## Loader

- `NativeSettlementLoader` takes any `tile_` id as a unit of its own. Add two unit kinds, `flora_n` and `flora_f`, with
  their own in/out radii in battle_settings (`flora_cells_near_m`, `flora_cells_far_m`; 0 = off, so the switch is
  there), as the city district cells have theirs.
- No physics bodies, so cells skip the collision check and the navmesh. Adoption is the merged-entity path the crop
  stages use.
- The season switch: `CropCalendar.Scan` on each piece's `cwe_flora_<season>` tags.

## Steps and estimate

1. Builder: cells for the Sargot pilot, summer only, behind `--flora-cells`, with flora.bin keeping only what can't be
   an entity. ½ day.
2. Loader: the two unit kinds, their radii and switches. ½ day.
3. Perf-lane run at Sargot: load, frame times at the gate and riding 2 km, resident components, adoption ms. Then the
   four seasons.
4. Map-wide: all tiles and settlements, after a pack-size and disk check.

What it replaces: the static tile and settlement flora.bin for anything an entity can carry, and with it the
tree-pass risk (`--tree-cap` stays as the fallback).

## Step 4 as built (S5, 2026-10-31): `--flora-cells-all`, `flora_cells.py`, `FloraRegions.cs`

The pilot's road doesn't scale (the estimate on 7.96 M instances), so map-wide differs from the plan above in three ways:

- **Region files, no manifest rows.** `StreamPacks/<world>_flora/r_<x>_<y>.fpk`, one per 1,024 m: an index, then deflated scenes.
  `FloraRegions.cs` reads an index on a worker as the player comes near, and only cells within their removal radius are units in
  `_settlements` (a few dozen). About 25,000 manifest units would have lengthened the loader's unit walk about 6x.
- **One season in memory.** A cell has scene `n` (37 % of the instances look the same all year) and `s0`-`s3` (native order: summer,
  autumn, winter, spring). Only `n` and the current season's are unpacked and loaded. When the scene's season changes (`SeasonSwitch`,
  behind its fade; checked every second) the resident cells are removed and come back in the new season. Tagged per-season entities
  under the `CropCalendar` switch would hold 1.85x the components.
- **The builder spools to disk.** Batches of 100 tiles, 36 bytes an instance by region, then a per-region writer: nothing passes
  through the scene xml or `stream_settlements`. Prewarm: `SceneObj/<world>_flprewarm<k>`, read for the load's season only, so a
  season's first use after a switch is not prewarmed.

Also: a variation with no meta mesh falls back to the kind's first that has one (so `flora.bin` stays nearly empty and out of the tree
pass), `debug_flora` is dropped, and positions are written to 1 cm. The switch is the pilot's `flora_cells`. A world built without the
flag has no `_flora` folder and runs as before. Hand-placed trees and rocks in cells had no physics, as in the pilot; step 5 below adds them round the player.

Measured (dry run over all 5,895 tiles into scratch, the settlements not included, 2026-10-31): 5.06 M instances, 12.95 M components in 65,172
scenes, 1.84 GB of xml, **0.32 GB** in 1,224 region files; 8,917 near and 10,648 far cells; 287 instances with no meta mesh in any season
(dead spruces, one pine: flora.bin); peak RAM 1.6 GB, 11 min at idle priority beside a running game. Resident (summer, tiles): mean 34 units and
8,000 components, p95 56 and 32,000, worst spot 62 and 83,000. With the settlements' 2.9 M instances, about 0.45 GB of packs and about 0.3 GB of spool.
A season change reloads the resident cells: 34-56 cells at the pilot's 8-10 ms each, 0.3-0.5 s of loading paced by the stream budget, behind the fade.

## Step 5 as built (S5, 2026-10-31): `flora_bodies`, `FloraBodies.cs`

The user's decision: tree and rock collision only within sight. DLL only: it reads the cells of a world built with `--flora-cells-all`, so
build 57 needs no rebuild. Off by default (`flora_bodies=0`: no spot read, no entity, the unpack as before). Nothing here has run in game.

- **Which instances.** A mesh with a `body_name` in `flora_kinds.xml` keeps that native shape (trees only; bushes and grass have none). Native's
  flora rocks have no body at all, so `rock_new_*` from a bounding radius of `flora_bodies_rock_min_m` (1 m; 630 of 8,040 such rocks) get a
  cooked six-sided dome. Saplings without a body stay without one, as in native.
- **First built with radius 200 m, cap 500 (see "after build 57's ride" below for the change)** (`flora_bodies_radius_m`, `flora_bodies_budget`), off again at 15 % further out. Census by the same table on a dry run of
  every 12th tile (points within 100 m of a tile's centre; n + summer; the settlements' own ground not counted):

  | radius | trunks mean | p90 | p99 | max | rocks max |
  |---|---|---|---|---|---|
  | 100 m | 3 | 6 | 52 | 268 | 15 |
  | 150 m | 7 | 16 | 135 | 390 | 35 |
  | 200 m | 12 | 24 | 226 | 680 | 46 |

  Hand-placed trunks are few (4 % of components: 32 a tile; the forests are the engine's own trees, which carry their bodies already). So 200 m costs
  little where sight is long, and in the thickest wood the cap shortens the reach (about 170 m at the worst sample), where trunks hide what lies beyond.
  Body count is the cost PhysX pays (WORLD_ARCHITECTURE_V2 part 3); per-body cost is unmeasured until the check.
- **Churn.** Worst density 5,400 a km2 at a gallop of 12 m/s: about 30 adds and 30 removes a second, against 3 a frame. Usual ground: under 1 a second.
- **Budget.** After the loader's step, from its slice: `flora_bodies_per_frame` (3) within `flora_bodies_budget_ms` (1). Nothing on a frame that read or
  removed a piece or follows a long one, unless the next body is within 40 m (then 1) or the queue has waited 8 frames.
- **Safety.** A body waits while any agent is within 3 m of the spot (plus a rock's radius): it never appears on the player. Bodies stand only where
  the cell's meshes are in the world (`Complete`, not `Removing`, the same season's list), so no invisible walls; they go first when a cell leaves.
- **Shapes** are loaded on the loading screen, so no first use reads the disk in play. Scale goes in 0.2 steps because the engine's preload takes a scale and
  may cache a body per scale. Whether `AddPhysics` honours the frame's scale was not read from the engine: the first six bodies log their physics box.
- **Known limit.** The navmesh has no holes for these trunks, so AI near the player meets them as it does native flora bodies, and AI beyond the radius
  walks through them. The check says whether anyone sticks. No `BodyOwnerFlora` flag: the engine may expect a flora record behind a body so flagged.

## Kinds short of a meta mesh (S5, 2026-10-31, offline against build 57)

`Resolver.meshes` takes the variation's meta mesh, else the kind's first that exists, else `SIBLING`; its source and `SIBLING` are in the fingerprint, so a change replans the tiles and rewrites the regions.

- **No mesh in any season, carried by `flora.bin` (571, the engine draws them):** `flora_tree_spruce_06_dead` 316, `flora_tree_spruce_05_dead` 202, `tree_high_t_pine` 53.
- **Summer, autumn and spring missing, winter only (about 17,700 together):** `flora_tree_spruce_01` (fixed by `SIBLING`: `tree_spruce_2`), `tree_high_q_pine`, `tree_high_u_pine` (their one mesh is also `tree_spruce`; up to 1,496 and 3,040 from the settlements' flora.bin; fixed the same way).
- **Winter missing (about 300):** `flora_tree_spruce_young_01`, `tree_high_o_pine_sprout_a` (`tree_spruce_winter_5` has no meta mesh; `SIBLING`: `tree_spruce_winter_6`).
- **Collapsed onto a sibling, nothing lost:** `tree_spruce`, `tree_spruce_5`, `tree_spruce_6`, `tree_spruce_winter_5` in the mix and forest kinds.
- **Never placed:** the campaign map's kinds (`map_spruce_b`, `map_spruce_c`, `main_map_forest_mix`, `worldmap_tree_*`).

## Step 5 after build 57's ride (S5, 2026-10-31, offline)

Radius 80 m, cap 200 now; off until the next check. The perf lane's ride, on against off (one run each):

- **Standing frames did not change with 500 bodies live, so the cost follows churn, not the count.** 6,206 adds and 6,007 removes in 4,263 m. The census above missed this: its dry run had no `extra`, the pilot's tree layers, so the ground round Sargot is far denser than it says.
- **The long frames are the settlements' own physics, on this run only:** deferred bodies 4,958 ms in all (worst 1,792), against 54 ms off; slow pieces 5,218 ms against 1,832, in `copyfrom` with one body. Why flora bodies slow them is not proven. The body's own adds are 0.07 ms; `e.Remove` was not timed and now is.
- **The physics boxes:** `AddPhysics` honours the frame's scale (`bo_tree_spruce_3` 9.41 m tall at 1.0, 11.29 m at 1.2). The negative widths come from `ComputeGlobalPhysicsBoundingBoxMinMax` on a turned frame: min and max are turned, not re-sorted.
- **585 live against 500:** the cap only limited adds, and the keep ring is 1.32x the area. The reach now comes from 3/4 of the cap.

## Seasons: why grass and far trees go after a live change (S5, 2026-10-31, static RE, not run)

`0x1B6300` (`cmp rax, rdx; jne` at `0x1B6303`, in the scene's terrain set-up, called once a scene) files a layer's records in `flora + (season + 0x10C) * 0x20` only for the scene's current season. Native never changes season in a loaded scene, so that's harmless there. For us the other three lists stay empty: `ReplanAll` queues 0, and native `SetSeason` drops the layers' tree groups (`0x3EF310`) and builds nothing, which is also why it took 107 ms and not the estimated 3-8 s. Layer trees and grass come back only in the load season. Cells (their own seasons) and the terrain are not affected.

`flora_all_seasons=1` nops that `jne` for the world's load, so all four lists exist and `BuildFlora` still builds only the current one. To check: the "near flora re-plan (N records queued)" line, the private bytes at load (each record makes a 0x170-byte manager; its other memory is unmeasured) and the time of the native call, now doing real work.

## Season flora cost and body churn (S5, 2026-11-01, static RE and build 57's logs, the new code not run)

**Load with `flora_all_seasons=1`:** first frame 48.3 s against 27.5 s, almost all between `LightCycle.OnInit` and the portal doors patch (19.2 s against 1.4 s), with GPU memory flat. One run, which also lost 30 s before the patch is written. Filing is only small allocations and load builds only the current season, so the cause is not located. `flora_lazy_seasons=1` files a season's list when a switch to it starts (`SeasonFlora.File`, the block at `0x1B6309`), so a normal load pays nothing. If the cost comes from something that reads the filled lists, it may show at the first switch instead. `flora_all_seasons` stays as it was; a list already filled is left alone.

**SetSeason's 10 s:** not `0x3EF310`, the terrain or the first chunk drop (70-200 ms with empty lists), not the streamed records (about 90 ms for 57). That leaves the 18-19 far records a season, the chunk drop after each record, and the tree groups. Winter took 4.5 s against 10.4-11.2 s with almost the same count. `season_path=3` (`SeasonFlora.Build`) does the same work a stage a frame and logs ms per layer. The new season's managers stay fenced from the gather (`+0x160`) until their layer is built. A layer is still one unsplittable block, and the trees are missing between stages, so it needs the cover.

**Body churn:** at 80 m, 3,344 adds and 3,336 removes cost 1.4 s directly, against about 15-20 s lost on the route. The long frames are the settlements' own work: deferred bodies 54 ms off, 1,713 ms at 80 m, 4,958 ms at 200 m; `copyfrom` 234, 1,350, 2,069 ms. The cause is unproven. Hysteresis doesn't help a straight ride, as what enters the ring also leaves it (adds per metre = 2 x radius x density). `flora_bodies_hold=1`: no add or remove while the loader works on a settlement or has deferred bodies queued, but for an add within 40 m.

## The season switch's 10 s is tree thinning (S5, 2026-11-01, perf lane on 4884f32a plus static RE; the fix not run)

Back to summer on `season_path=3`: layers 0.8-132 ms each, then `flora tree groups` 10,019.6 ms. `0x3E8950` with the scene's flag at `+0x2C4C` on files every tree of the season in a 16 x 16 grid over the whole map (`0x3EEC70`), then each standing tree removes the others within its own 3D radius among its cell and the 8 round it (`0x3EEED0`, `0x3EF0B0`, two passes on the parallel-for). On our map the cells are about 2 km, so each tree tests about 9/256 of all the trees. With the flag off the call only appends each manager's `+0xA8` trees to `+0x80`. The load runs the same call (`0x1B65BE`) for the load season. That the flag is on is inferred from the 10 s; the new log line shows it.

`season_thin_fast=1` (path 3 only): `SeasonFlora.TreeThin` copies positions and radii on the main thread, does the same sweep in native's order on a worker with a grid the size of the largest radius, compacts the managers' `+0xA8` and `+0xD0` lists on the main thread, and calls `0x3E8950` with the flag off.

**Lazy filing, unsolved:** on 4884f32a `SeasonFlora.File` found no records in any layer's set for the other seasons, though the same vectors filled the lists at load under `flora_all_seasons=1`. The only code found that empties `+0x360` is the set's destructor (`0x214560`). The filing line now logs a census. `flora_all_seasons=1` with `season_path=3` doesn't depend on it. The +20 s at load under the nop was one noisy run, and first frames since have ranged from 2.3 to 48 s, so it needs a repeat.

**Hold, narrowed:** on 4884f32a it held 10,300 of 10,748 frames, because flora cells and tiles go through the same loader. It now waits only for settlements and city cells and their deferred bodies.

**The load's own thinning (`season_thin_fast=2`, not run):** the load's call at `0x1B65BE` passes the flag from `+0x2C4C`, which the scene's constructor sets to 1, so it should thin at every load. The whole window from opening the mission to `LightCycle.OnInit` is 15.9-18.7 s, so about 10 s of it is plausible but not measured. The call site now jumps to `SeasonFlora.LoadGroups`, which does the same thinning, blocking as the native call does, then calls native with the flag off. It's armed for the streamed world only, from `PrepareFor` to `OnEndMission`. Other scenes loaded in that time take the same route, and their results match native's apart from the races.

## The switch's video memory spike (S5, 2026-11-01, from the perf lane's 5 s samples plus static RE; `season_gpu_log=1` will measure it)

**It's the terrain, not the flora, as far as the samples show.** It also appears with no flora built: `gpu_cycle` (`flora_all_seasons` off), switch at 03:52:41, SetSeason 75 ms, +840 MB. On `season_path=3` (`lazy`), the peak was +820 MB at 03:02:19, within a second of the terrain stage, and 6,041 MB during the 10 s tree groups that followed, about 130 MB over settled. `SetSeason` passes the terrain stage to `0x450EC0`, whose `0x4538C0` builds new texture arrays list by list (`0x453A60`, objects of 0x3C0 bytes), and waits for them, so the new set exists before the old can go. I haven't located where the old set is freed, or proved the spike is the whole set twice.

**What the staged build does:** it should cut the spike's length, not its height. The native call holds the main thread for its whole length, so the old set appears to stay until it returns: on `gpu_cycle_all` the peak lasted 5-15 s. Staged, frames run between stages, and the peak lasted one 5 s sample at most. With the tree groups at 1 s or less, even the native order would shorten it.

**The settled +450 MB:** before the first switch the two runs differ by about 100 MB (5,750-5,850 against 5,650-5,770). The gap grows with cycling: 6,508 against 6,070 MB by the third round. So it's mostly the other seasons' flora resources, which stay once built. Off also grows about 400 MB, and a load in a single season settles at 5,622-5,716 MB.

**Per-tile textures:** if the spike is the arrays twice, more array slices raise it about twice as fast as they raise the settled figure.

## The stepped path lost the whole-map trees (S5, 2026-11-01, perf lane's `a_thin` plus static RE; fix confirmed in `s_fix`)

`a_thin` (`season_path=3`, `season_thin_fast=1`) has no tree line at valley_edge after any switch. **The thinning isn't the cause:** `lazy`'s last switch, back to summer, ran native's own thinning for 10,019.6 ms on the same path, and its valley_edge shot has lost the same trees. `fa` (`season_path=2`) has them.

**The cause, from the code:** `0x3E6600` makes a manager's cells and chunks once, from what `+0x80` holds at that moment: it skips a manager whose `+0x54` is set, and only the chunk drop `0x3E2280` clears that. It doesn't read the fence byte `+0x160`; only the gather does (`0x3E535E`). Trees reach `+0x80` only at the tree groups (`0x3E8950`). Native has no frame between the layers and the groups, so the chunks are made after them. The stepped path has frames there, so chunks made without the trees stay. Records built later drop their own manager's chunks, which is why the near pines and grass survive.

**The fix:** the tree groups stage calls the chunk drop `0x3E49A0` again before anything opens. What launches `0x3E6600` (through `0x3F0D1B`) wasn't traced.

**So `a_thin`'s numbers leave out the trees' chunks.** Its one 351 ms long frame and settled video memory are without them. The first frames after the groups now make them for about 400,000 trees, so the frame cost and memory need measuring again.

**The spike, from `a_thin`'s `season_gpu_log`:** 3,992-4,036 MB at the start, 4,662-4,849 MB at +200-400 ms, settled about 4,290. The stage lines drop from 4,752 to 4,347 MB within about 60 ms, 0.4 s after the terrain stage. So on this path it's about 650-850 MB for under half a second, before any flora, and the trees' chunks come after it.

**Measured with the fix (`s_fix`, a_thin's settings, one run, no crash):** the valley_edge tree line is back in all four seasons, in the same positions. Long frames after the groups: 311 and 316 ms on the first switch only, under 3 ms of that in our systems, none over 300 ms on the later three. Tree groups 3.6-8.4 ms; the switch is over at 9.7-16.8 s. Video memory (process): 4,023-4,143 MB at the start, most 4,768-4,897 MB at +300-500 ms, settled 4,407-4,528 MB, so roughly 120-240 MB more than `a_thin`'s settled 4,290 MB. Budget 7,180 MB.

**`flora_lazy_seasons` retired (2026-11-01).** It filed 0 records on every switch, as the layers' sets hold none by then, and it existed only to avoid a load cost for `flora_all_seasons` that later runs didn't show: 33.4-33.9 s against 34.4 s. `SeasonFlora.File` and `Census` are gone; git history has them.
