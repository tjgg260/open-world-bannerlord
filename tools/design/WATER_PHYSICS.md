# Water from physics (R-133)

The user, 2026-11-29: "Could we have what water looks like coming from real water physics?", then "D": a full 2D
simulation baked in the builder, played back through our own river shader with foam where the simulation says. The study
and the price are in the side notes (`roadmap/WATER_SIM_STUDY.md`), the steps in `roadmap/BRIEF_WATER_D.md`. This file
says what is built and true now.

**Player moment:** "I stop on the bridge below Sargot. The current runs smooth and slow in the pool, quickens and wrinkles
through the narrows, breaks white over the weir, and the stones at the waterline are dark and wet."

## What is true today (before R-133)

- Our rivers use the native local water (`wat_canal_clear_2`). With `use_flowmap` its shader reads texture slot 14 at
  the mesh UV: rg is the direction, b the strength. `RiverFlow.cs` (planes, shipped ON) and `WaterRibbons.cs` (ribbons,
  at 0) use this already.
- **It draws no foam.** `compute_water_foam()` is never called, so the "foam power" argument does nothing
  (NATIVE_FINDINGS.md "Local water draws no foam").
- Speed and foam came from `rivers.line_flow`: `v = 0.25 + 12 sqrt(bed slope)`, and foam from the water's drop and speed.

## Step 1: ribbons drawn level under their banks (done, builder flag)

`water_field.py --ribbon-buried-level` (default off): a ribbon vertex whose ground stands at or over its section's W is
drawn at W, not at the field's lookup there. That lookup can be another water's level, so the sheet climbed the bank.
Only buried vertices move, so the gates read the same. On vc11, W1 goes from 115 findings and 17 fails to 31 and 6. The 6
left are planning defects (`SLOPED_RIVERS.md`, "Drawn heights"). Test: `tests/test_water_buried_level.py`.

## Step 3: 1D hydraulics (built, builder flag, not yet in a world build)

`tools/world/hydraulics.py`, pure numpy, tests in `tests/test_hydraulics.py`. Per centreline point of a sloped line:

| Quantity | How |
|---|---|
| Catchment area A | Hack's law on the mapped river length upstream, plus 1 km of unmapped head, summed at confluences (`catchment_area`). It is computed on the **full map's** network in `river_data.network_window` and carried through `crop()` as `ln['area']`, so a river the window cuts keeps its upstream area. |
| Discharge Q | `Q_SPEC` x A (0.010 m³/s per km², a temperate mean flow; one tuning knob). Never falls downstream. |
| Depth d | Manning's normal depth in a wide channel, n = 0.035, on the water surface's own slope with the falls taken out. |
| Speed v | Q / (w d): continuity holds exactly. |
| Froude Fr | v / sqrt(g d). |
| Bend banking | v² w / (g r): the outer bank's water over the inner's. |
| Real falls | A planned step is a fall when its drop is over 2 x the critical depth and over the depth below it. Its foot gets a hydraulic jump 6 x that depth long. |
| Foam | 0 at Fr 0.8, rising to 1 at Fr 1.5; 1 on a real fall and fading over its jump. |

Builder flag `--river-hydraulics` (with `--river-slope-reaches`; off = exactly as before):
- the ribbons' speed and foam columns come from the hydraulics instead of `rivers.line_flow`;
- `water_hydraulics_<scene>.tsv` is written beside the ribbons, with one row per sloped point: area, Q, width, depth,
  speed, Froude, slope, banking, foam, fall and jump. Step 4 (2D) starts from this file.

Not yet done in step 3, said plainly:
- The level W is still the planner's (bed + 1 m pool depth, staircase). The physical depth d is computed and written,
  but it doesn't move W. Moving it changes carving, so first count how many km of water would stand under 0.4 m
  (the study's risk 2).
- Banking is computed but not drawn. Drawing it needs a left and right W per section (the ribbon format, the field's
  triangles and `WaterRibbons.cs`). W1 must then allow tilt that matches the banking ± 3 cm.
- The planner's fall rule (`is_fall`) still decides where fall faces are drawn. The hydraulics only marks which of them
  are real falls.
- Foam still does not show on screen until step 5 (our own river shader).

## Step 4: the 2D bake (built, run by hand, not yet in a world build)

`tools/world/swe2d.py` (the solver) and `tools/world/water_bake.py` (the bake), pure numpy. Tests:
`tests/test_swe2d.py` (a lake at rest over a rough bed with islands and walls, Ritter's dam break, a Manning flume,
conservation in a sloshing basin) and `tests/test_water_bake.py` (a 400 m channel with a 1.5 m weir).

The solver is a textbook explicit finite volume: HLL fluxes, the hydrostatic reconstruction of Audusse et al. (well
balanced: still water stays still over any bed; wet/dry fronts need no special case), semi-implicit Manning friction,
CFL 0.45. Velocities in water under 2 cm are desingularised (Kurganov and Petrova) and every speed is capped at 8 m/s, so
a wet edge's film can't drag the time step down (reach 0 ran at dt 0.013 s without it). It works on the corridor's cells
only (a river is ~10 % of its bounding box: 7 ms a step on vc11's biggest reach, against 165 ms on the whole box). Walls
are the corridor's edge. Water enters over an 8 m apron above the reach's head at 2 m/s at most, and leaves through a
sponge held at the last section's level. The sponge lies past the last section, on ground the builder never carved, so
each sponge cell is floored at the last quad's lowest bed at its offset across the channel (banks kept). Test: `TailSill`.
On vc11 reach 0 the uncarved ground there stood at the drawn level, with only a narrow low gap. An open outlet with a slow
stage was tried first (`swe2d.Grid.open_outlet`) and made it worse: +2.67 m against +1.75 m on the plain bake.
**End caps are not channel (fixed 2026-11-30).** Reach 0's tail pool stood +1.05 to +1.09 m over its W even with the
floor. Its control was the last section pair: a bed ~2 m over the pool's, Froude 0.88, a ~0.9 m fall into the sponge. That
last section is the ribbon's **end cap**: water_slopes draws the ribbon on past its last (or before its first) carved
point to where the ground stands over the water, at the same line point k and the same W. It closes the river on its bank
(reach 0's tail cap: 32 m out, over ground rising from 3 m under the water to its level), so the builder must not carve
it, and the bake must not treat it as channel. `water_bake.core` drops a cap at either end (same k and line, same W, no
fall); the apron and the sponge lie over the caps. On vc11 every reach has both. With the caps out, reach 0's tail stands
+0.10 to +0.21 m over W (`bake_rc3`), and its p90 is +0.44 m, against +1.08 m.
Two control rules were tried first and reverted, since they did worse on the throat test (+0.33 and +0.42 m, against
+0.08 m): the level's extra fall per pair over tol, and Froude 0.5 or more below a backwater.

**The flow file joins by place, not line point (water_flow v2, 2026-11-30).** v1 keyed rows by (reach, k). A fall's face
and foot share k, and so does an end cap with its neighbour: 15 of vc11's 350 sections took another section's row. v2
keys by (reach, i), i being the section's place in its reach in the ribbon file (0 at the head; the caps have no row).
`WaterFlowBake` refuses a v1 file (`OldKeys`), and `WaterRibbons` then logs and runs without the bake.

**The re-carve guard (2026-11-30).** It keeps only the lowerings the water answered. A section pair whose need (its level
over W, or its water on the ribbon's edge) fell by less than 0.2 x its mean lowering has its vertices put back, unless a
pair that answered shares them. The reach is then baked once more. The undo stands only if that bake's worst level is
within 5 cm of the loop's, and its worst section discharge misses Q by at most 2 points more. Lowerings can answer
together (the throat test). And an undo can push water out of the drawn width: vc11 reach 1 went from 5.1 to 10.0 % off Q
when its 31 vertices were undone. Test: `RecarveGuard`.

Roughness per cell: Manning's n 0.035 on gentle beds, and Jarrett's steep-stream
law n = 0.32 S^0.38 (up to 0.10) on steep ones. The two meet at about 0.3 %. With one smooth n, the 2-3 % reaches ran at
4-7 m/s.

Per reach, the bake:
1. rasterises the ribbon's quads at 2 m and reads the built (carved) bed from terrain.bin;
2. starts at the planner's levels and settles (at least 600 s simulated, at most 2400 s, or earlier when max |dη/dt| stays
   under 0.1 mm/s for 300 steps), then **averages 1200 s**: everything below is of the time-averaged flow. A hydraulic
   jump under a fall oscillates for as long as the river runs (the relay, 2026-11-29: steady is judged on the mean);
3. derives, per cell: depth, velocity, Froude number, strain rate, white water, eddies and wet banks;
4. samples the ribbon's 5 vertices per section and packs, per vertex, the vertex colour the river shader reads:
   r = 0.5 + 0.5 × (flow along the river), g = 0.5 − 0.5 × (flow across it), b = strength, a = white water.

| Output | How |
|---|---|
| White water | Froude 0.8 → 1.5, strain rate 0.6 → 1.5 /s away from the banks, and **the plunge**: water arriving over a bed drop of 0.3 → 1 m from the cell above, or 0.8 → 1.5 m over the 8 m above (a carved fall spreads its drop). (The shallow-water equations carry no falling sheet: a weir's energy is lost in the step without a fast cell to show it, so the drop itself is the source.) **Plunge pools:** under every planned fall of 1 m or more, the face and the pool below it are white across the whole wetted width (the falling sheet lands across the channel), for 6 × the pool's depth and at least 8 m. The foam is then carried down the flow, fading over 24 m. |
| Eddies | moving water (over 5 cm/s) flowing against its reach |
| Wet banks | dry cells whose ground is within 15 cm of the nearest water's level and within 3 m of it. Baked into `water_bake_<scene>.npz` only: drawing them still needs a ground slot or decals (open question). |
| Discharge | **from the drawn width (default):** bankfull hydraulic geometry, w ≈ 4.5 √Q (Leopold and Maddock), on the reach's median drawn width. **`--q-from catchment`:** step 3's catchment Q. See the valley numbers below for why the default is the width. |

Files: `water_flow_<scene>.tsv` (one row per section: 5 colours, speeds, foams, depths), `water_bake_<scene>_gates.txt`
and `water_bake_<scene>.npz` (the rasters, for the previewer).

    python -I tools/world/water_bake.py <module> <scene> --out <dir> [--ribbons file] [--q-from width|catchment] [--recarve N]

**carve → simulate → re-carve (`--recarve N`, the relay 2026-11-29: "don't accept less than bankfull").** Per reach: bake,
then lower every channel vertex of the coarse height grid (its own height under the drawn W) in a section pair whose 2D
mean level stands more than 5 cm over its drawn W, or which presses water on the ribbon's edge. The lowering is 1.5 × the
excess: the level answers a deeper bed at about 0.65 to 1. At most 1 m a pass and 3 m in all, never on a fall's face. Then
bake again from the last mean level, up to N passes. Only the bed changes: the drawn level W stays, so drawn equals played
(W10) still holds. The lowerings go to `water_recarve_<scene>.tsv`. The builder applies them with **`--river-recarve
<tsv>`** right after the carve and the bank rule, never on locked vertices (settlements, roads), and refuses a file made for
another grid. `--recarve` also writes the flow of the re-carved bed, which is the bed the next build will have. Test: a
synthetic 0.6 m riffle backs the water up 0.64 m, and four passes bring it back under 10 cm.

**The rules on the bake (W13-W18).** They are in `water_bake.gates`, in the inspector's Result shape, so the inspector
(R-132, not on main yet) can call them as they are:

| Rule | Check |
|---|---|
| W13 steady and conserved | **on the time average:** each wet cell's mean level over the window's second half against its first, under 1 mm/s (a fail); the oscillation (the level's standard deviation, p99 and max) is reported, not failed. Each section's discharge of the mean flow within 2 % of Q (fail over 10 %); sections on a fall's face are skipped (a line across the step is not a discharge) |
| W14 plausible speed | off the falls: section mean 0.1-4 m/s (a finding), any cell over 4 m/s (a fail). **On a fall's face and in its pool:** the water may be as fast as a free fall of its drop from the speed above it, √(v_top² + 2 g drop) + 1 m/s (a 5.5 m fall lands at 10.4 m/s); a cell over that bound fails. The solver caps every speed at 8 m/s. |
| W15 runs downhill | 95 % of the moving water flows downstream (cos over 0.5); eddies counted |
| W16 foam where physics says | every wet foot vertex of every fall of 1 m or more is white (with the section below it: the jump); no calm white water (Froude under 0.3, strain under 0.2) further than 24 m from a source |
| W17 no spills | no water 5 cm deep against the ribbon's edge: there the bank is missing and the water would run on |
| W18 wet banks | no wet-bank cell 1 m or more above the water |

In game: `WaterRibbons` reads `water_flow_<scene>.tsv` with **`water_ribbons_flow=1`** (default 0). Each chunk's speed
(its material band and wave speed) comes from the simulated water. The vertex colours carry the bake. Native's shader
reads only the vertex alpha, so the alpha stays 255 for it (`WaterFlowBake.Vertex`): the native look is unchanged.
xUnit: `WaterFlowBakeTests`.

### The valley (vc11), 2026-11-29, offline in no-game slots

Logs: `cwe_fb2/r133/bake_work_slot.log` in the user profile (first pass, both discharge modes) and `bake_work2_slot.log`
(after the fixes above, width mode). 4 reaches, 4.17 km, 350 sections; 64k active cells at 2 m.

| | catchment Q (0.01-0.07 m³/s) | width Q (61-106 m³/s), after the fixes |
|---|---|---|
| Time, memory | 497 s, 108 MB | 880 s, 117 MB (whole map, scaled by cells: ~1-2 h, under 1 GB per reach at a time) |
| Centre depth p50 | 0-2.7 m (pools only, still) | 1.9-4.7 m |
| Centre speed p50 | 0.00-0.04 m/s | 0.7-2.2 m/s |
| Under 0.4 m deep | **2.64 of 4.17 km** | 0.04 km |
| W13 steady, conserved | fail: thin films, not steady, sections 20-99 % off | fail: no reach under 1 mm/s everywhere (6-24 mm/s at the falls' jumps); sections within 4-9 % |
| W14 speed | pass (but 184 sections under 0.1 m/s) | 7 sections over 4 m/s; cells over 4 m/s on the fall faces |
| W15 downstream | pass (99.6-100 %) | pass (98.6-99.5 %, eddies 0.3-0.8 %) |
| W16 foam | 0 % white; falls dry | 2.7-8.8 % of the wet area white; 4 of the 9 big falls whiten 1 of 2 foot vertices (fail) |
| W17 spills | 3 findings | 4 findings; **reach 0 presses 852 cells, up to 2.4 m deep, on its ribbon's edge at (3715, 6159)** |
| W18 wet banks | pass, 13,800 m² | pass, 6,100 m² |

What it says, plainly:
- **The catchment law gives brooks, not this river.** The mapped network is short, so Hack's law sees a few km². In a
  40 m carved bed that water is a film. The default is therefore the drawn width's bankfull flow.
- **At bankfull, the drawn levels and the physics disagree.** The steep reaches run 0.8-1.5 m under their drawn
  level, as rapids at 2 m/s: the staircase pools are deeper than moving water would be. Reach 0 backs up about 1.8 m
  over its drawn level and presses on its ribbon's edge near (3715, 6159): the drawn channel can't carry its own median
  width's bankfull flow there. Either the flow is less than bankfull (the knob: `--q-scale`), or the carve must open
  there. This is the study's "carve → simulate → re-carve" loop, which isn't built.
- **Not converged by the strict rule.** The max |dη/dt| stays 6-24 mm/s at the hydraulic jumps under the falls, which
  move as real jumps do. The flow between them is steady (the discharge holds within 4-9 %). W13 should judge the jumps
  apart from the rest: the next change to the rule.

## Step 5: our own river shader (generated, compiled offline, wired on the shared hooks; not run)

`tools/water/make_river_shader.py` makes `cwe_river_water.rs` from the **installed** `water.rs`, `watermap.rsh` and
`water_shared_functions.rsh`. The repo holds only four marked patches, never TaleWorlds' text. Each patch's anchor must
occur exactly once, or the generator stops (a game update that moves them shows up here, not in a game run). **Every patch
acts only on a baked vertex.** A pure-white vertex colour is what every native water mesh has, and there the shader is
native's. A baked colour is never pure white: its flow is a unit vector, so r and g can't both be 1 (xUnit
`RiverShaderRulesTests`). So the shader is safe on any native mesh it reaches, for instance the river planes, which share
the ribbons' material flags.

| Patch | What (on a baked vertex) |
|---|---|
| P1 | with `use_flowmap`, the flow vector is the vertex colour (the bake), not texture slot 14 (still read on a white vertex). The decode after it is native's, so the detail normals move as native moves them, now per vertex. |
| P2 | the flowing detail normals' weight rises with the strength: fast water looks rougher. |
| P3 | white water where the vertex alpha says. It is broken up by the detail normal map's height carried along the same flow, lit by the water's own light, with the specular dimmed under it. |
| P4 | output alpha 1 (native writes the vertex alpha, which now carries foam). |

`--check` compiles it with the game's d3dcompiler and the engine's own run-time defines (OWN_SKY.md run 1). On
2026-11-29: **water.rs, 12 of 12 permutations OK** (use_flowmap, with or without depth, caustics and refraction, both
vertex declarations). The vertex shader is byte-size equal to native's. The pixel shader is about 1.8 KB larger, and binds
texture14 as native's does (the white-mesh path). `water_shader.rs` and the `watermap*.rs` entries don't compile even
natively with the engine's defines, so the river material's shader is `water.rs`. The game probe confirms that.

**The run-time hand-over (`WaterRiverShader.cs`, switch `water_river_shader`, default 0).** It sits on the shared hooks
(`ShaderCompileHook` / `ShaderCreateFail`, main e0bbacb4) and **only with `shader_hooks_shared=1`**. At 0, the sky's V1
hook holds the import slot alone (coordinator-3, 2026-11-29), so the river entry doesn't install, says why in the log, and
the ribbons stay native.
- **Match:** a run-time compile of `water.rs` (that name exactly) with every define in `water_river_shader_defines` on
  (`USE_FLOWMAP` by default) gets `Shaders/cwe_river_water.rs` under native's path (`RiverShaderRules.Claims`, xUnit).
- **The pack:** the shader pack holds the ribbons' permutation, so no compile comes. vc13 run 2 (20261130_220208) drew
  native's shader for that reason: "0 compiles ours", the list empty, and no water.rs file in the run-time cache. The
  entry's create target fails the pack's ribbon pixel shader once (`water_river_shader_pack`, "size:checksum", DLL-only
  like `sky_own_pack_ps`), so the engine compiles from source and the hook hands it ours.
  - **The list is computed, not probed** (`RiverShaderRules.PackSums`, the setting's default). The pack is native's source
    compiled with flags 0 and reflection-stripped. `tools/water/river_pack_proof.py` proves it by reproducing two known
    pack creates byte for byte: the sky's 5032:d2dce717, and run 2's probed still-plane create 12292:c7a98656, which also
    proves wat_canal_clear_2's flags (use_depth, use_caustics, use_refraction, use_water_displacement). It then checks
    that the ribbons' permutation (those flags plus use_flowmap; VDECL_BUMP 12768:0a548881, VDECL_REGULAR
    12396:979924980; depth flipping changes neither) equals the list, and that ours compiles and differs (16 checks).
  - **Armed until the first draw:** the engine creates a pixel shader when it is first drawn, i.e. when a ribbon is first in
    view, which can be minutes after the first mesh (run 2's 17 s probe never saw it). So the target stays armed from
    the first ribbon mesh until its one hit or world close, with water.rs's input signature as a guard. An armed target
    costs one size compare per other create.
  - `water_river_shader_probe=1` instead logs every pixel create for 5 s after the loading screen goes down. Nothing is
    failed then, so a probe run always draws native's shader.
- **Colours:** with the entry installed, `WaterRibbons.OwnShader` is set and the ribbons get the bake's colours (alpha =
  foam). If our compile never comes, native's shader reads only that alpha, which showed nothing on this material in the
  D036 run.
- **Cache:** the entry's own checksum list (`river_shader_cache.txt`) takes out only its own `.sacx` files at the next
  install. A cached native compile of the same permutation would not be taken out (no signature rule yet).
  `river_pack_proof.py` reads the cache (read only) and warns of one. On 11-30 there was none.
- **Packaging:** the csproj generates `cwe_river_water.rs` into `<module>\Shaders` after each build, from the game it builds
  against. If generation fails (no python, the sources moved), the file is missing and the entry logs it. `stage_alpha.py`
  lists it in the deployed names. *For the relay:* the release zip would then carry a shader derived from TaleWorlds'
  `water.rs`, as any shader mod does.

## Ships on the perched rivers (lanes built offline, 2026-11-29; not run)

**What the player gets:** a ship launched on the valley river can be rowed along its deep pools. It is warned before a
fall ("Falls ahead at ...: no ship passes them"), and can haul the ship past it.

**Why there were none:** War Sails' ships float on the one sea level. Our water field (`water_field_query`, shipped on)
already hands both native water-level loads the ribbon's own level: ships' buoyancy (cave B) and the point query (cave A).
So a hull over a ribbon should float at the river's height. The R4b run proved the same hooks on 1.5.6: a hull 10.7 m over
the sea (ship70_5_r4b_hooks, 11-05). But `ship_lanes.py` keeps a lane only where the bed is 2 m under the **sea**, so the
valley has no lanes, and `RiverShips` / `RiverLanes` have nothing to steer by.

**`tools/world/river_lanes.py`** writes lanes from the ribbons and the 2D bake (`water_flow_`), in `ship_lanes.py`'s file
format. Use `--merge` to append them to the sea lanes. Tests: `tools/world/tests/test_river_lanes.py`, 5 OK.
- A section is sailable where the bake's centre depth is at least the draught plus 0.5 m and the ribbon is at least 15 m wide.
- **The draught, 1.2 m,** is the liburna's, read from its prefab buoyancy volumes (`NavalDLC_whiteboxShips_visuals.xml`:
  457 columns 0.6 m square, keel 2.99 m under the hull origin). At its 50-60 t that floats at 1.05-1.19 m. The other hulls'
  volumes are generated inside the binary packs, so this is an estimate until the probe measures one. Nodes under 2.5 m are
  `shallow` (only `can_navigate_shallow_water` hulls; 38 of 48 hulls are).
- **No lane crosses a planned fall or rapids** (a surface steeper than 1 % between two sections). One level is read per
  hull, at its origin. The field's bilinear level follows a gentle slope as the hull moves, but a fall is a jump, and on a
  steep surface the hull floats flat while the drawn water tilts past it. Each break is `head_fall`. `RiverLanes` reads
  that flag (`HeadFall`, part of `Head`), and `RiverShips` warns of the falls.
- The other rules:
  - runs under 150 m are dropped (no room to turn a hull);
  - a tributary's end within 60 m of another lane, at a level within 0.3 m, joins it;
  - an end within 0.5 m over the sea is a mouth.

**On vc11 (bake_rc):** 2.38 km in 4 lanes, from 12 km of ribbon. 70 shorter runs were dropped: 124 of 346 section steps
are steeper than 1 % (83 over 2 %), a step-pool mountain river. The lanes:

| Reach | Sections | Length | Depth | Width | Ends |
|---|---|---|---|---|---|
| 0 | 54-139 | 1,090 m | 2.2-7.5 m | 53-69 m | the tail pool, below a fall |
| 0 | 15-41 | 319 m | | | between a fall and a riffle |
| 2 | 21-63 | 523 m | | | between two falls |
| 3 | 2-39 | 452 m | | | from the head to a fall |

There are no mouths: the valley's rivers leave the window above the sea.

**In the world build:** `world_build_full_world.ps1 -RiverLanes` (off by default) runs `river_lanes.py --merge` after
`ship_lanes.py`, so the sea lanes stay. A build runs before any bake, so its depth is still water: the ribbon's W over the
built bed at the bake's 5 points across each section. A later run with the bake's `water_flow_` file replaces those nodes,
since every perched node is flagged `river` and `--merge` drops them first. On vc11 the two agree:

| Depth from | Lanes | Runs | Heads at falls | Heads at shallows | Shallow nodes |
|---|---|---|---|---|---|
| Still water | 2.37 km | 4 | 6 | 2 | 0 |
| The bake | 2.38 km | 4 | 5 | 3 | 7 |

**Not done:**
- No world has been built with `-RiverLanes` yet.
- The current push is still `RiverShips`' constant 1.1 m/s, not the bake's speeds.
- The deck clip waits for the probe's deck shot (the relay, 2026-11-29).
- The 11-05 bug where a ship boarded from the shore wouldn't move under the pilot is not looked at.

## The game runs this needs (for the relay to batch; none run)

All on `-Naval -Module CalradiaWorldEngineMiniHy` with the vc11 world. Runs 3-5 need **`shader_hooks_shared=1`**. The
shared path has never run in game, so each of those runs must also show **the own sky still compiling under it**: "sky
shader hook: installed ... shared" and "our sky compiled" in the log, and a sky shot.
1. **Ribbons first (risk 1):** `water_ribbons=1`. Test words: the R1 ride past the Sargot bridge, a shot from the bridge
   deck downstream and one upstream. Proves: "water ribbons: N sections in M chunks" in the log, ribbons visible in the
   shots, no rgl errors.
2. **The flow arm, same load:** `water_ribbons_flow=1` with `water_flow_cwe_naval_rm89vc11.tsv` from the bake. The log line
   "the 2D bake covers N of 350 sections"; shots the same as arm 1 except the speed bands. Native ignores the colours, so
   the pair (1 against 2) shows the colours change nothing on native's shader.
3. **Shader probe:** `shader_hooks_shared=1 water_river_shader=1 water_river_shader_probe=1`. The log shows "river shader
   hook: installed ... shared with sky", then either "our river water compiled (main_ps)" (the permutation was missing from
   the pack: done) or the probe's create lines (the pack holds it: the lines name `water_river_shader_pack`). Plus the
   sky lines above.
4. **The shader on:** the same, without the probe, with `water_river_shader_pack` from run 3 if it was needed. Shots from
   the bridge: the flow visible per vertex, white water under the weir and nowhere calm, the river planes elsewhere
   unchanged.
5. **Frame pair:** R1, same DLL and world, `-GcHighMemPercent 99`, the same GPU power limit, back to back, one variable:
   `water_river_shader` 0/1 (both arms `shader_hooks_shared=1`). Read the frames per 360 m window (p95, p99, worst) on the
   two windows that hold the Sargot river; expect +0.1-0.3 ms over the river pixels. Plus the bridge shot pair for the
   store-page check.
6. **The re-carved world (world build, the relay books it):** `--river-recarve water_recarve_cwe_naval_rm89vc11.tsv` with the
   bake's flags, then the bake again on the built world: W13-W18 on what the game will have.
