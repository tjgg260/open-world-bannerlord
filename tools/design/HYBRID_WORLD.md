# Hybrid world: native cores, our own countryside

Design, 2026-11-06. Branch `claude/hybrid-world`. Nothing here has been built or run. Figures are tagged [M] measured
(from the live world's tables), [E] estimated, [I] inferred.

**The ask (user, 2026-11-06).** Keep the native towns, castles and villages, but stop copying each native scene's
surroundings into the world. Design the land outside the walls ourselves. Do it as a fork: "let's do it so we can fork
but come back to this current approach if it doesn't work".

**The short version.**
1. **Keep the core** of every native scene: walls, buildings, props, inner navmesh, gates, spawns, siege spots, doors,
   interiors and arena. Cut away the rest: the scene's outer ground, its fields, its border banks and outer clutter.
2. **Author everything outside the core**: terrain, roads to the gates, fields with wattle fences, farmsteads, ponds,
   woods, rivers, and castles on their crags. Rules generate it; region one is hand-polished on top.
3. **One builder switch, `--hybrid`, with its own scene name and module.** Without it, the builder makes today's world
   byte for byte. The live world, DLL and settings are never touched.
4. **The pilot is Sargot's 3 km core** (24 places), built as a 9.8 km mini world in its own module. It is judged by
   screenshots of real places next to your reference shots and the live world.

## Why

Most of the world's pain came from treating each native scene's terrain and edges as sacred:
- seams and cliffs where a scene's ground met the world;
- settlement navmeshes not joined to the world (the zipper fix);
- buildings sunk in the 12.7 m terrain grid;
- ports relaxed onto islets;
- each scene's backdrop rings and outer meshes;
- `relax()` pushing settlements apart so that each whole scene fits.

The cores are what make a place Bannerlord. The outskirts are where native scenes fight each other and the campaign
map. The KCD look is mostly lighting, vegetation density and ground detail, and that is engine work either way. Lighting
was signed off on 2026-11-05.

## 1. What each native scene keeps

How much ground the world takes from each native scene today, against its core [M]
(`native_settlements_cwe_naval_g2.tsv`: column 7 is the core radius, column 8 the own-ground reach):

| Region-one place | Scene | Core radius | Own ground today | Native ground replaced by ours |
|---|---|---|---|---|
| Sargot (town_V1) | vlandia_town_e | 208 m | 268 m | ~40 % of 22 ha |
| Charas (town_V7) | vlandia_town_g | 165 m | 165 m | none: its own ground is already its core |
| Talivel Castle (castle_V7) | vlandia_castle_005a | 113 m | 399 m | ~90 % of 50 ha |
| Thractorae (castle_EW4) | empire_castle_004 | 111 m | 407 m | ~90 % of 52 ha |
| Veron (castle_EW5) | empire_siege_001 | 111 m | 268 m | ~80 % |
| Usanc (castle_V1) | vlandia_castle_d | 112 m | 223 m | ~75 % |
| Ab Comer (castle_B1) | battania_castle_a | 133 m | 232 m | ~65 % |
| 14 villages within 3 km | vlandia_village_b/e/i/k/l/m, battania_village(_d/_e), empire_village_r/s | 130 m | 174-350 m (median ~300) | ~80 % |

The siege apron (below) gives some of that back for castles and towns.

### The core, per kind
- **Town and castle.** The core holds:
  - the walled interior: the navmesh region the gates shut off (`settlements.walled_interior`, already computed);
  - every wall, tower and gatehouse piece by its real outline (`scene_boxes`);
  - the **siege apron**: the native siege-engine paths, ladder feet, deployment spots and the ram lane (the points
    `siege_ground.py` pins), plus 12 m. Sieges keep running on native data at the real walls;
  - a 40 m gate apron along the gate's axis.

  Per direction, the core edge is the furthest of these, and never further out than today's own ground.
- **Village.** The houses' cluster: buildings, barns, the well, notables' and villagers' spots within today's 130 m
  footprint (`VILLAGE_RADIUS`), plus 12 m. The native fields, vineyards and far farm props go. So do the field spots,
  for example 39 `sp_npc_farmer_digging` across Vlandian village scenes [M]. They are re-seated on our fields (section 3)
  or listed as dropped.
- **Hideout and port.** Unchanged in the pilot. A hideout is a camp in the wild already. Sargot has no port.
- **Always kept,** because it is all inside the core:
  - Sargot's interiors in their buildings: the tavern in its house, the hall re-laid in the keep, the dungeon pit by the
    stair (`interiors_in_buildings_cwe_naval_g2.tsv`);
  - the arena in the town's own ring;
  - wall levels (`--own-wall-levels`), the alley areas, workshops and people spots.

### How the rest is cut away
Every builder stage already asks one question, `Settlement.outer_at_scene()` ("how far does this settlement's own
ground reach this way?"). That includes:
- the props bake's inside test (`bake_entities._inside`);
- the fine heights;
- the ground painter and the flora cells;
- the siege-ground pins;
- the tile relief.

The hybrid answers it with the core edge instead of today's `outer_dir`. This is the same mixin trick `city_build.py`
uses to cut a town's own ground short of its districts, so no shared stage's code changes. In practice:
- **Props.** Native roots past the core edge are left out of the bake. The `FAR_BACKDROP` filter (outer meshes, editor
  planes, `_occ_*`) stays as it is. Border dressing past the core (cliff and rock meshes on the scene's border banks)
  goes with the ground it stood on.
- **Terrain.** Inside the core, the native ground at its level offset, as now. At the core edge, a 30 m ease into our
  ground (`fine_heights.EDGE`, inside the edge, exact edge offsets). Today's 60-600 m adaptive blend ring goes.
- **Ground paint and flora.** Native layers inside the core. The world's roles outside.
- **Navmesh: no change.** The authored navmesh is already cut at the core radius, and today's zipper (`settlement_nav`)
  joins it to the world grid. The island census still gates the build. The grid now meets our authored ground instead of
  the native scene's outer ground.
- **Placement.** `relax()` needs room only for the cores plus a ring, not whole scenes. So places stand nearer their
  campaign positions, and the castle villages near their castles.

### The edit layer: owning the copy (user, 2026-11-06)
We don't redraw the cores; we own the copy. Each core still comes from its native scene every build, so native's look
and wiring hold wherever we don't touch it. On top of it, a per-settlement edit file in the repo changes exactly what we
choose, and the fix survives every rebuild.

It lives in the same plan file, `tools/world/hybrid/<id>.json`, under `core_edits`, in the scene's own frame:

| Edit | Fields | Use |
|---|---|---|
| `remove` | `match` (prefab or name, regex), `at` (x, y), `r` (m) | a prop in the wrong place, a duplicate, outer clutter left inside the core |
| `move` | `match`, `at`, `r`, `to` (x, y[, z]), `yaw` | a sunk or floating building, a gate prop that blocks a path |
| `add` | `prefab`, `at` (x, y[, z]), `yaw`, `scale` | a moat bridge, a well, a missing fence run (native pieces first) |
| `ground` | `poly`, `level` or `dz`, `ease` (m) | re-level a patch: a dungeon pit, an arena floor, a sunk courtyard |
| `edge` | `dir` (deg), `reach` (m) | push the core's edge in or out in one direction |

How it works:
- **When.** The edits apply to the settlement's entity list and height grid when it is loaded, before any stage reads
  them. Every stage (bake, fine heights, paint, flora, siege ground) then sees the edited core.
- **Caching.** The file's digest joins the settlement's scene stamp, so an edit rebuilds only that settlement.
- **Safety.** An edit that matches nothing, or more pieces than it names, stops the build and names the edit. Spawn
  points, siege markers, passage doors and navmesh entities can't be removed or moved: those stay native's.
- **Reach.** The edits don't depend on `--hybrid`'s outskirts: the same file can fix a core in today's world later
  (`--core-edits`), once the hybrid proves it.

## 2. What we author outside the core

Campaign-map positions, heights, roads, rivers and forests stay the rough guide, and the campaign AI layer is unchanged
underneath. Everything is generated by rules per kind and culture. Each settlement can carry a plan file,
`tools/world/hybrid/<id>.json`, drawn in its own scene frame (as the city plans are), so it moves with the map: the same
plans serve today's 1x world and the 2x map. Region one's plans are polished by hand.

| Feature | Rule | Native pieces first | Reference |
|---|---|---|---|
| Terrain | Campaign heights plus the battle tiles' relief (`tile_relief`, `band_relief`) as now; shaped per place: crag, glacis, pond basins, fields eased to 4 degrees or less | - | all |
| Castle on its crag | The core's ground continued down its own slope, not eased into a ramp. Over 30 degrees it becomes rock faces and outcrops; meadow at the foot; a track zig-zags up to the gate | native rocks (`rock_new_*`, `terrain_rock_*`, `nord_mossy_*`), the approved Poly Haven rock set | 1 |
| Glacis | A 60-120 m meadow ring round town walls: grazing, the siege camp's ground. No fields or woods on the siege apron | meadow role, stones | 1 |
| Roads to the gates | Today's road network runs on to the gate apron; the last 300 m are worn, rutted and sunken | road decals, T3 ruts | 4, 6 |
| Tofts and crofts | Behind each village house, a garden plot 30-60 m deep inside a wattle fence | `fence_old_a1-a6` (woven), `fence_a/e/f`, `barn_fence_*`, beehives and straw from the village sets | 5 |
| Open fields | Three great fields per village, cut into strips 10-12 m wide and 50-200 m long, out to ~600 m. Crops change with the season (the countryside's crop calendar: `wheat_group_spring/summer/fall`, stubble). A plough, a haystack and a cart here and there | crop groups, `stand_straw_*`, `bd_straw_*`, `bd_plough_*`, `bd_hay_cart_*` | 5 |
| Farmsteads | 1-3 per village, on the tracks out: a house, a barn, a yard fence, a haystack. Lifted whole as blocks from the outer rings we cut away, so they keep native's hand dressing (the `city_blocks` extractor run on village scenes) | `european_village_barn_a/b`, the Vlandian village houses | 4, 5 |
| Village pond | At the lowest ground within 150 m of the core: a basin, water, reeds, stones, and a worn path from the centre | the water fill's planes, `flora_reed_a/b`, stone piles | 4 |
| Moat (switch) | Where a town or castle wall runs on flat ground: a wet ditch outside the siege apron's edge, with reeds; a timber bridge at the gate | water plane, reeds; duckweed has no native piece (see question 3) | 2 |
| Meadows, pasture | By water and on gentle slopes: folds and horse lines (countryside rules) | fences, troughs | 1 |
| Woods | The campaign's tree cover, at native forest density (as now), with edges, glades and hedgerow trees between fields | the forest roles, logs, stumps | 1, 4 |
| Rivers, mills, fords | As today's stages | as now | - |
| War camp | Unchanged: the runtime's visit camps (AiCamps) | native tents | 3 |
| Market street outside the gate | Not in the pilot. The road frontage is kept free for Sargot's faubourg (CITIES_1200 phase 4) | - | 6 |

**Asset rule.** Native first. Then the approved CC0 Poly Haven pilot set (rocks and two ground textures). Anything new,
such as duckweed or lily pads, needs your OK first.

## 3. Streaming and budgets
- **Streaming.** The authored props stream like the countryside's: cells of 256 m, `cwe_hy_<ix>_<iy>`, cut by
  `stream_settlements` as `tile_` units. The loader already takes any `tile_` unit, so the pilot needs no DLL change [I].
- **Entity budget.** Per settlement, at most the native roots we cut away, plus 20 %. So a ride costs no more entities
  than today.
- **Frames.** The agreed 30 fps limit. An on/off pair on R1 (the 4.3 km ring ride round Sargot) must show no loss
  against the twin. The perf lane's tree-cost lever is still the main open lead for R1 as a whole.
- **Memory and disk.** A 3 x 3-node mini world is ~0.15 GB on disk [M: CWEShadowS5 `cwe_naval_up1`]; the 9.8 km pilot
  ~0.3-0.5 GB [E]. Builder RAM is ~6-8 GB for a mini [E]. Builds check free disk when they start and refuse under 15 GB;
  they stop under 5 GB.
- **Lighting.** The five light switches stay as live has them. The baked-GI pilot regrids native's probe data for
  Sargot. Over ground we cut away, those probes would light our new ground with native's old surroundings. In the pilot,
  native probes stay inside the core only, and the world's own light takes over outside. The own-baker work (option 3)
  covers the outskirts later.

## 4. Switching back

| Layer | Hybrid | Today's approach |
|---|---|---|
| Builder | `--hybrid all\|<ids>\|region:<id>:<m>` (`hybrid_build.py`, plans in `tools/world/hybrid/`) | no `--hybrid`: not imported; same products, same cache keys, same bytes |
| Scene | its own name, e.g. `cwe_naval_hy1` (the `cwe_naval` prefix opens the naval world's gate) | `cwe_naval_g2`, untouched |
| Module | `Modules\CalradiaWorldEngineHybrid`: junctions to the live module's input folders, its own SceneObj, StreamPacks and DLL copy | `Modules\CalradiaWorldEngine` (live), `CalradiaWorldEngineMini` (region-one tests) |
| Runtime | no new switches for the pilot | - |

The cache stays shared. The hybrid adds its plan digest to a settlement's scene stamp, so its products sit beside
today's rather than replacing them. If it is adopted later, live switches by `world_scene.txt`, and switching back is
`world_scene.txt` set to `cwe_naval_g2` again.

**The proof that "off" is unchanged.** One mini window built twice, before and after the branch, without `--hybrid`, and
diffed (`world_hash2.py`).

## 5. The pilot: Sargot's 3 km core

**Scope.** The 24 places of REGION_SARGOT.md:
- towns: Sargot and Charas;
- castles: Talivel, Usanc, Veron, Ab Comer and Thractorae;
- the 15 villages;
- the two hideouts (unchanged).

**Steps.**
1. **Offline, no build.**
   - `hybrid_build` prepare and plan on Sargot's window through `preview_build.py` (writes nothing under Modules).
   - One plan map per place: core edge, fields, ponds, farmsteads, crags, roads, on the heights.
   - Measured per place: the native roots cut, the siege apron's reach, and the spots dropped or re-seated.
   - The maps come to you before any build.
2. **Mini build.**
   - 6 x 6 nodes of 1628 m (9.8 km) centred on Sargot (15779, 20706), with the live build's own flags plus
     `--hybrid region:town_V1:3000`, into `CalradiaWorldEngineHybrid` as `cwe_naval_hy1`.
   - A twin, `cwe_naval_hy0`, with the same window and no `--hybrid`.
   - Through the game queue's FIFO ticket [E: ~10 min each]. Then the offline gates: island census, nav integrity, float
     scan and the oddity gate.
3. **Screenshot set.**
   - In a game on the hybrid module (never Mini, never live), eye height, 10:00 and 17:00.
   - The same camera in the twin.
   - Real places only:

   | Spot | What it shows | Reference |
   |---|---|---|
   | Talivel Castle from the meadow below | castle on its crag | 1 |
   | Sargot's walls from the glacis | wall, apron, meadow, moat if on | 1, 2 |
   | Sargot's gate road, 300 m out | the worn road into the gate | 6 |
   | Echarfurd (village_V1_2) centre | core edge, tofts, wattle fences | 5 |
   | Echarfurd's pond and path | pond, reeds, worn path | 4 |
   | A farmstead on the Charas road | lifted native block | 4, 5 |
   | Open fields between two villages | strips, crops, fences | 5 |
   | Charas from the road at mid-way | the road, fields, woods | - |
   | Usanc Castle's approach | crag, track up, castle village | 1 |
   | A wood's edge north-east of Sargot | edge, glade, hedgerows | 4 |

4. **Your eye.** Then polish by your notes, one batch of world changes per build.

**Gates before you see anything.** No crash on load. Frames on R1 no worse than the twin. Nothing floating or sunk at
the ten spots. Siege spots still on the ground (the siege layer's own check). Interiors' doors where they were
(`door_drift.py`).

**Coordination.**
- Mini and live are not touched. The region-one coordinator's test pairs go on as they are.
- Builds and game runs take the shared queue's ticket.
- The pilot's world stays out of your playtests until you choose to see it.

### State, 2026-11-06 evening
- **Built (branch `claude/hybrid-world`).**
  - `--hybrid` / `--hybrid-maps` in the builder. `hybrid_build.prepare` cuts each settlement's own ground to its core,
    right after `set_surroundings`, and applies the edit layer (the bake reads the edits through a 3-line hook).
  - `hybrid_build.outskirts_xml`, the first slice: woven croft rings and plot dividers round village cores, and crag
    rock on steep ground round castle cores. It writes into countryside's cells, so it needs `--countryside`.
- **Step 1 done offline** (live placement, region one).
  - 24 places; 6,565 native roots fall past their cores. The plan maps are in the shared notes:
    `hybrid_cores_region1.jpg` and `.tsv`.
  - Core against today's own ground: villages 2.4-5.1 ha against 9-38 ha; castles 4.3-6.2 ha against 16-50 ha. Sargot
    keeps 15.0 of 21.8 ha (7 roots cut) and Charas all of it: towns barely change, since their own ground is already
    near their walls.
  - Risk 1 is settled: the siege points set a castle's edge in only 4-11 of its 180 directions.
  - Two fixes came out of the maps:
    - the wall pattern had caught plank walls, ramps, path barriers and market walls 300-400 m out;
    - village edges were stars round single houses; a circular closing now makes them hulls.
- **The croft budget.** At 45 m plots a village gets about 450 fence pieces, more than the native roots cut at most
  villages. Fences are light static meshes, so the R1 frame pair judges the cost, not the count.
- **Step 2 is ready, not run:** `tools/world/hybrid/pilot_sargot.ps1`. `-Setup` makes the module: input junctions, and
  its own ModuleData, bin, SubModule id and settings. Then `-Scene cwe_naval_hy0 -Twin` and `-Scene cwe_naval_hy1` run
  through the wrapper's queue ticket. The window is aligned on live's node grid, so its heights are live's samples.
### State, 2026-11-07 (the user: "Continue doing our region with the hybrid plan")
Order agreed with the region-one coordinator: step 2 (pilot, twin, gates); the navmesh obstacles; ponds, moats and
farmsteads; then the screenshot set, which you see first.

- **Step 2 builds, in the queue.** Two whole-map-only flags stopped the first windowed tries and are out of the pilot:
  - `--wilderness`: wild_build asserts the whole map's origin;
  - `--weight-lists-exact`: its list check trips on the window's level-10 nodes.
- **AI walking into rocks (`--nav-obstacles`, `nav_obstacles.py`).**
  - The cause: flora_bodies is on by default, so the flora cells' big rocks and trunks collide, but the world's grid
    navmesh has no holes there.
  - The fix: every solid thing the build places outside the settlements becomes a hole, gathered before the grid is
    built. That covers flora rocks (and trunks, optional), countryside props, and the hybrid's fences, crag rock, ponds
    and farmsteads.
  - Each quad touched is rebuilt from free rectangles on a 1 m raster. Faces take 3-64 corners, so edges join exactly;
    enclosed pockets are filled.
  - The synthetic check passes on 8 seeds.
  - Not cut within 40 m (plus a quad ring) of a settlement's footprint, where its zipper joins the grid. That leaves the
    croft fences round villages uncut until a settlement's navmesh footprint follows its core.
  - The walk test's `line:rock@<scene>` mode is the before/after: `hy0` against `hy0n`.
- **Village cores now never end inside the navmesh footprint (radius 130 m),** so no authored navmesh holes are left
  over removed props.
- **Ponds** (`claude/hybrid-world-dev`):
  - Placed on each village's lowest gentle ground 44-120 m past its core edge, off roads and cores.
  - Coarse vertices dipped and the water level marked, so the painter and the trees leave the pond bare.
  - The fine bowl and bank are carved through `PondWays`, so the square water plane never hangs over lower ground.
  - Reeds, stones, a footpath through a gap in the croft fence, and a navmesh obstacle.
  - Offline: 14 of 14 villages, `checks/hybrid_pond_check.py` passes.
- **Moats** (`--hybrid-moats`, off in the pilot):
  - The wall foot comes from native's WallSegments. Runs are kept where it is flat and clear of siege paths, ladder
    feet, the gate apron and other pieces; they are carved into the core's ground, and the authored navmesh faces over
    the water are left out.
  - Region one has none: Sargot's wall foot is sloped at all 17 points; Charas and the castles fail on slope or siege
    paths. A moat there means terracing native ground at the walls, a question for you.
- **Farmsteads.** The cut rings' native hut clusters (huts, doors, barrels, sacks, straw, benches) stay where the
  village scene had them, re-seated on our ground. The croft fences go round their yards. Offline: 59 farmsteads, 663
  pieces.
- **The screenshot set's tooling:**
  - `hybrid_features_<scene>.tsv` (ponds, croft views, crop strips, castle meadows, farmsteads);
  - `hybrid/shots_sargot.py`, which writes the ten cameras as the pair harness's spot files in the module, one identity
    frame, the same spots in the twin.
  - The wood's-edge spot became a second village's pond and crofts.
- **Next.**
  1. Step 2's gates.
  2. The rock walk before/after.
  3. A build with the dev branch's ponds, farmsteads and obstacles (`hy2`).
  4. The screenshot set on `hy2` and the twin.

### State, 2026-11-07 evening
- **Frames: the cut cores pay.** S2's R1 ring ride on both windows, same DLL and settings. Twin `hy0` (run
  20261107_190607): mean 21.9 ms, p95 34.6, 38 frames over 100 ms, worst 1552 ms. Hybrid `hy1` (run 20261107_184614):
  mean 20.1, p95 31.2, 14 over 100, worst 212. The twin's long hitches (600-1552 ms near villages) are gone. One pair: a
  repeat is queued. The window itself explains most of the gap to the whole map's 35 ms (Mini, build 70).
- **hy0n rebuilt** with triangles and quads only (the 5-32-corner faces crashed the engine's navmesh merge):
  755,340 faces (+41 % on the twin's 536,924; 220,152 of them fan triangles), every settlement joined, gates clean.
- **The outline cut** (`--nav-obstacles-cut outline`, the new default; `rects` = hy0n's). The idea is Recast's
  contour step, via the top session; the user: "pass the recast idea on". `nav_outline.py` traces each rebuilt quad's
  free cells on the 1 m lattice, simplifies the outlines on the free side only (holes may grow up to 0.9 m, never
  shrink), and triangulates the free ground (holes bridged, ears cut, pairs merged into convex quads). It runs on exact
  integer lattice points; points on quad borders are shared with neighbours. Synthetic check, 8 seeds: 1,082-1,194 new
  faces against 6,580-7,476 (6x fewer), files 4.8x smaller, 6 % more ground blocked, clearance 0.60 m or more
  everywhere; 4x and 8x density also pass. To prove on a build: `hy0o` (the twin + rocks and props, outline cut) and its
  rock walk.
- **Frames, repeated** (2026-11-08, the R1 repeat on hy5 against the twin): hy5 mean 18.3 ms, p95 28.4, 17 frames over
  100 ms, worst 640 ms (run 20261108_034409); twin 20.2 ms, p95 32.7, 47 frames over 100 ms, worst 3010 ms. Both pairs
  agree: about -1.9 ms mean and 60-65 % fewer frames over 100 ms. hy5 meets the 30 fps p95 on R1 in this window.
- **Water planes at eye level** (hy2-hy6, the probe and the coordinator's marker test): the ground is drawn at its
  data, but at eye height a water plane shows over banks up to 3 m above it, so the visible outline is the plane's own.
  Ponds are off by default (--hybrid-ponds). Strips over the ground under the water (hy6) are better, but still show
  a staircase and the 12.7 m grid's diamond shore. Rivers use the same planes: their shores likely show the same.
- **The screenshot set** (hy2 vs the twin, 11 spots at 10:00 and 17:00): the user, 2026-11-07, "Yeah everything looks
  good except for the weird square of water". So the direction is approved. The ponds were flat square sheets: terrain_ring
  is off live, so the game draws the coarse grid (12.7 m: 129 vertices a 1,628 m node; "6.36 m" here first was wrong), and
  the fine heights' bowl and bank never showed. That was not the whole cause: see "Water planes at eye level" below. Fix: the pond
  lives in the coarse grid. The vertices within r (6-9 m) dip 1.2 m under the water; the water planes are exactly the cells
  with a dipped corner (a few cell-aligned rectangles). Its level stands 0.3 m under the lowest other corner of those
  cells, so every outer plane edge runs between vertices over the water. The fine heights copy the coarse grid over the
  cells. Reeds and the footpath follow the real shore. Small grassy stone piles replace the two white boulders. The
  Talivel, Usanc and gate-road cameras are picked by line of sight over the terrain. checks/hybrid_pond_check.py: 14
  ponds, every outer plane edge at least 0.2 m over the water (coarse and fine), PASS.
- **Thread caps** (the user asked to prioritise them): `/maxThreadCount` 24, 16 and 12 never beat the default on R1. The
  default R1 rides measured 35.3 and 35.9 ms; 12 workers 38.1.

### Rock holes on hills: the grid's gap (2026-11-08)
**Finding: on hills the walker leaves the navmesh because the 32 m grid's faces sit too far below convex ground. The holes
don't cause it.**
- **Evidence.** Diagnostic walks on hy4 and hy0, DLL f7830cb3, runs 20261108_101803 and _102042, logging the engine face
  each 0.5 s. The engine drops a walker's face once he stands about 1.5 m above its plane (hy4: lost at +1.52 m, kept at
  +1.47). He was kept on a face while 2.4 m under it.
- **hy4.** Round the rock, a 30 m triangle runs from the hole's corner to the grid's corners, and the hill bulges 1.7 m
  over it. The walker turned back onto the face over and over: the "jitter".
- **hy0.** The plain grid also lost the face, for 3 s; there the walker walked on and found it again.
- **Not slope.** hy0 climbed the same 41-43 degree band, so a steep-cell block was ruled out.
- **Map-wide.** On the twin, 28.9 % of dry grid quads have ground over 1.5 m above their plane somewhere, so live AI on
  convex hills can lose the navmesh.
- **Fixing the grid is costly.** Splitting quads until the ground stays within 1 m over and 2 m under: about 813k faces on
  the window (11x the grid). A zero-face lift overshoots.
- **Status.** Passed to the coordinator as a map-wide navmesh item. The rock holes are proven on level ground (3.07 m
  clearance).
- **Final guard code.** df4c292b held nobody on the hill, and nothing crashed.
- **The engine's window (RE, verified).** An agent keeps his face while |z - plane| < 1.5 m, both ways, strictly
  (TaleWorlds.Native v1.5.6 0x3fce40; the 1.5f at 0xB2FDFC has 275 references). Off the window, the face update falls
  back to the face with the nearest edge in 2D, ignoring height. When that face is a neighbour, the agent steers back to
  it: the jitter.
- **Fix 1, faces round holes follow the ground** (`--nav-obstacles-fit 1.0,1.0`, pilot `-NavFit`). Each rebuilt quad
  is split into 16, 8 or 4 m squares, lattice points on the ground, until no face has ground more than 1 m over or under
  its plane. The neighbour ring stays whole.
  - hy7 = hy5 plus the fit: 75k faces round obstacles against 39k, navmesh 605k against 568k (+6 %).
  - Both walks pass with the patch off. Hill: 27 s, no face loss, 3.05 m from the rock. Level: 14 s, 3.00 m.
- **Fix 2, the engine patch** (`NavFaceWindowPatch`, battle_settings `nav_face_above_m` / `nav_face_below_m`,
  default 0 = off).
  - What it does: two cave hooks in agent-only code widen the window, in the world only. At 1.5/1.5 the caves do
    exactly what the original code does.
  - Coverage on the twin, share of dry quads where an agent on the ground leaves the window somewhere: stock 48 %,
    ±3 m 17.5 %, ±4 m 9.6 %.
  - Hill walks:

    | world | patch | result |
    |---|---|---|
    | hy4 | off | stalled |
    | hy4 | ±3 m | stalled: lost the face at +3.0 m over the 30 m triangle |
    | hy4 | ±4 m | PASS, no face loss, largest gap +3.27 m |
    | hy0 (plain grid, as live) | ±4 m | no face loss; at stock it was off for ~3 s |

  - The layered smokes on Mini at ±4 (bridge, interiors, siege, navalplay, navalbattle) and R4f on/off decide the
    default.

### Porting the rock fix to main's builder path (plan, 2026-11-08; not run)
The user's complaint ("AI walks into rocks") was about the live world, and the brief said both builder paths. Today the
holes, the outline cut and the fit exist only on `claude/hybrid-world-dev`. Main has no nav obstacle code.

**What moves** (about 1.4k lines; the hybrid's own code stays behind):
- `tools/world/nav_obstacles.py` (751 lines) and `tools/world/nav_outline.py` (307).
- `tools/world/checks/nav_obstacles_check.py` (253): the offline check, all three z modes.
- Hooks in `build_native_scene.py`: `--nav-obstacles`, `-cut`, `-z` and `-fit`, the prepare and bake calls.
  `grid_lookups` is already on main.
- Small helpers: `settlement_nav._add_face` (+5 lines), `bake_entities.known_prefabs` (+3), `countryside.xml(collect=)` (+7).
- The `hybrid` source, which needs hybrid_build: left out, or import-guarded.
- The walk test's line mode and face logging: already on `claude/nav-face-window`.

**Steps:**
1. **Port branch from origin/main, switch default off.** With no `--nav-obstacles`, the module isn't imported and the
   navmesh is byte for byte today's.
   - Prove it by building the twin window (cwe_naval_hy0 settings) on main and on main plus the port, flags off, and
     comparing the navmesh.bin hashes.
   - Run the offline check in all modes.
2. **A whole-map build into a scratch module.** Not CWEShadow, Mini or live; e.g. a new module with scene
   cwe_naval_g2n. Live's -Extra plus `--nav-obstacles rocks,props --nav-obstacles-fit 1.0,1.0`.
3. **Walks on it,** each on and off:
   - the two proven rocks in world coordinates (scene + 11396,16280):
     - hill `line:16688.8,18785.4,16667.4,18830.6:16678.1,18808.0,1.40`;
     - level `line:13609.9,18670.0,13646.4,18704.3:13628.1,18687.1,1.60`;
   - two more rocks in other biomes, one level and one steep, picked from the build's `nav_obstacles_<scene>.tsv`;
   - an R1 frame pair and R4f's path-query timing, for the navmesh's growth.
4. **Merge to main behind the switch.** Turning it on in live's flags is a separate call, after a playtest.

**Cost** (estimated from the twin window, scaled by navmesh faces whole/window = 5.25M / 537k = 9.8):

| | window, measured | whole map, estimated |
|---|---|---|
| Rebuilt quads (twin + rocks, props) | 2,646 + 5,957 neighbours | ~84k |
| Navmesh faces with outline + fit (8.3 faces per rebuilt quad, hy7) | +63k on 537k (+12 %) | 5.25M -> ~5.9M (+12 %); file 578 -> ~650 MB |
| Build time (obstacles planned 72-83 s; fit bake ~50 s) | +2 min | +~20 min on today's 48 |
| RAM | -- | the navmesh stage peaks at 10.9 GB today; ~12 GB expected, near the build RAM guard |
| Disk | -- | ~3-4 GB for a scratch whole-map world (scene 1.5 GB, packs 1.2 GB); builder cache shared |

- The window is Sargot's populated country, so other regions may hold fewer obstacles (sea, plain fields) or more
  (rocky battle tiles).
- The face-window patch helps here too. If it ships at ±4, the fit could run at 2.0 m and roughly halve the faces it
  adds; that needs pricing.

### Water planes at eye level (2026-11-08; for the river work)
**Finding: at eye height a full water plane draws over banks 0.3-3 m above it, and the ground is drawn at its data.** So the
outline you see from the ground is the plane's own edge, not the shoreline the terrain makes. Ponds are parked (off) for
region one (`--hybrid-ponds` opts in).

The planes: prefab `water_plane`, mesh `editor_plane_high` (a 1 m square, scaled), material `wat_canal_clear_2`, water body
"Clear Puddle". The rivers use the same prefab and material.

How it was pinned down (hy2-hy6, pond_2 and Echarfurd's pond):
1. **Symptom.** Through four builds each pond read as a sharp 25 m rectangle from the ground, in every shot at 10:00 and 17:00.
2. **The data is right.** At pond_2, hy4's terrain.bin has one vertex 1.20 m under the water and the ring round it +0.30 to
   +3.33 m over it (scratchpad pond_terrain.py).
3. **The probe** (`pondprobe:x,y,half,w`, AutoTestPondProbe, run 20261108_011943):
   - each plane sits at its written z (within 2 mm), flat, 25.44 m wide;
   - GetTerrainHeight and GetGroundHeight match the files exactly (middle -1.21, edges +0.29 to +3.32);
   - GetWaterLevelAtPosition returns the sea (26.9), so these planes are not registered water.
4. **Water type is not it.** Swapping the body to "Canal Clean" or "Muddy Puddle" in hy4's packs gave identical frames: the
   mesh material decides the look. The water shader (Shaders/Sources/water.rs) has no depth offset.
5. **It depends on the view angle.** From about 60 degrees down only the true under-water patch shows; from eye height
   the whole plane shows.
6. **The ground is drawn at its data** (the coordinator's marker test, `pondmarkers:x,y;...`, hy6, run 20261108_023812). Flag
   poles planted with their feet at GetTerrainHeight on the bank stand on the drawn ground in the low east view. So the
   terrain isn't drawn low. It is the water pass that shows a plane over higher banks (mechanism unknown).

**What this means for rivers and lakes.**
- Shaping the ground (bowl, bank, dipped vertices) changes only the view from above.
- Any plane that reaches under a bank shows as a flat sheet over it at grazing angles, so expect river shores built
  from wide planes to read the same way.
- Cut the planes to the waterline instead. The plane's edge must be the shore.

**Tried for ponds.** hy6 strips: 0.5 m rows covering only the ground under the water (`pond_strips`, 386 strips over 14
ponds). They are better, but show a staircase on diagonal shores. Round a small pond the 12.7 m grid's shore is a rounded
diamond.

**Next, if ponds come back:** finer rows (0.25 m) with ends trimmed to 0.1 m, and an outline smoothed just inside the true
shore. Or a shore-following mesh shared with the rivers.

Tools:
- the probe and markers: autotest arguments beside pair shots;
- `checks/hybrid_pond_check.py`: strip coverage and spill, offline.

Scene.GetEntities is flat (children included), so a probe must not also walk children.

## 6. Risks
1. **Siege apron reach.** Unmeasured. If the engine paths run far out (castles on hills), the core stays large and
   little is gained there. Step 1 measures it.
2. **Village cast.** Native villagers' field spots go. The re-seated spots need checking with the routines tests (they
   are on the region-one list).
3. **The baked-GI pilot** over cut-away ground (section 3).
4. **The campaign's sense of place.** `relax()` moves settlements less with smaller cores, so some move. The siege and
   visit tests at Sargot run on the mini once.
5. **Windowed world in play.** The runtime reads the origin from `native_scene_map_<scene>.txt`, so a mini world plays.
   Parties outside the window are off the ground; the pilot's checks stay inside it.

## 7. Decisions (user, 2026-11-06 evening)
1. **The pilot: go**, as above. Offline maps first, then two mini builds into the hybrid module. The live game is not
   touched.
2. **Village cores: the houses only.** We re-make the fields, vineyards and farm dressing round them.
3. **New features: yes to both.** A moat with reeds under walls on flat ground, and a pond in each village. A duckweed
   and lily-pad asset is to be found (the assets session, `ASSET_CATALOGUE.md`).
4. **The edit layer: yes.** Asked whether to rebuild the settlements fully as our own instead, the user took "own the
   copy, don't redraw it".
