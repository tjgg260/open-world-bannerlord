# Baked GI (prt_data.bin): format, loader, and what it takes for our world

**Lit comparisons need clouds held or off (2026-10-31).** On one camera in one load, with nothing else changed, sunlit pixels at hall_door swung down to 0.75 of
baseline while shaded pixels stayed at 0.98-1.05; field's ground median went 39 to 56 with the same shadow value. Cloud shadow is the likely cause (Load 5 tests it). Until
then treat every lit or whole-frame figure in this file as uncertain by that much, and compare shade for anything about ambient.

Offline read, 2026-10-25 (S2). TaleWorlds.Native.dll of 2026-10-10 (14,212,960 bytes), the shipped shader sources
(Shaders/Sources/prt_functions.rsh, diffuse_ambient_calculator.rs, ambient_functions.rsh) and the scenes' files. No game
run. Addresses are RVAs in TaleWorlds.Native.dll.

## What it is

PRT here is a light-probe grid, not spherical harmonics. Each native scene bakes one regular 3D grid of probes over its
area. Each active probe stores:

- its own world position (a float4), so probes need not sit at cell centres;
- six colours, one per axis direction (+X, +Y, -X, -Y, down, up), each with sky visibility in w;
- optionally a six-face depth cube in an atlas, used to stop light leaking through walls.

Per pixel, a half-resolution full-screen pass (diffuse_ambient_calculator.rs) finds the 8 probes around the position,
weights them trilinearly and by the normal, tests each against its depth cube, and blends their six colours by the
normal. The sky part is dynamic: the six `g_prt_sky_color_*` constants multiply the baked sky visibility, so the bake
works at any hour. The result replaces the plain ambient in the lighting (ambient_functions.rsh).

That is why native arcades, alleys and halls look right and ours look flat: our streamed copies have no grid, so they
get only the sky ambient and SSAO.

## File format (prt_data.bin, magic PRT3 or PRT4)

```
u32 header_size
char[4] "PRT3" | "PRT4"
u32 n_variants
n_variants x { u32 len; char name[len]; u32 offset }   names like "civilian level_1 ", "level_2 siege "
-- per variant, at header end + offset:
u32 block_size
u32 dims_x, dims_y, dims_z                                e.g. 330, 321, 60 (khuzait_town_f)
f32 spacing_x, spacing_y, spacing_z                       2.0, 2.0, 2.5 m
f32 min[3], max[3]                                        the grid box in scene metres
u32 32, u32 cells (= dims product)
u32 n; u8 active_mask[n]          1 bit a cell (LSB first): the active probes
u32 n; u8 visibility_mask[n]      1 bit a cell: active probes that get a visibility test (a subset)
u32 n; f32 positions[n]           n = 3 x active: each active probe's position, within half a cell of its centre
u32 bytes; PNG block 0            per z slice: 6 small + 3 large 16-bit greyscale PNGs, each PNG prefixed by its u32 length
f32 colour_scale                  e.g. 1.0 (an interior), 2.12 (empire_town_g)
u32 bytes; PNG block 1            per z slice: 18 small 16-bit greyscale PNGs
```

Read 2026-10-25 from battania_castle_keep_a_l2_interior and empire_town_g; the walk lands exactly on each variant's end.
The PNGs are only containers. Each holds dims_x x dims_y values, flattened in the order named below. A cell's shader
index is z + dz * (x + dx * y), as in get_global_probe_index.

| Data | Where | Order | Decode (PRT3) | Meaning |
|---|---|---|---|---|
| Sky visibility, 6 directions | block 0, the 6 small PNGs of each slice | y fastest, then x, then z | v / 10000 | per direction +X, +Y, -X, -Y, down, up: the w of the six probe colours (down ~0, up largest outdoors) |
| Sun transfer, 6 directions x 4 coefficients x RGB | block 0, the 3 large PNGs of each slice (dx*6 by dy*4: one 4 x 6 tile a cell; R, G, B) | the tile at (row y, column x) | v / 10000 - 2 (signed; 20000 = 0) | precomputed radiance transfer: rows are spherical-harmonic L0, L1y, L1z, L1x of the sun direction, columns the six directions. Row 1 is + at +Y and - at -Y, row 3 + at +X and - at -X. The engine turns the sun into bounce light at runtime |
| Static colour, 6 directions x RGB | block 1, 18 PNGs a slice (direction-major: dir0 R, G, B, dir1 R, ...) | z fastest (the shader's cell order) | v / 2000 (the colour scale x 2000 is the stored maximum) | light that does not follow the sun (torches, emissive), mostly 0 outdoors |

Loader functions: 0x43CB70 builds the colour buffer (7 float4, 112 bytes, a probe); 0x43D370 reads block 0 (offset and
scale chosen by a flag at ctx+0x10: PRT3 40000 / 10000, PRT4 3999 / 999; range -2..4; width dx*6); 0x43E090 reads block 1
(the colour scale x 2000 as the 16-bit maximum).

No depth cubes are stored: the walk ends at the variant's end and the visibility-tested probes have no data of their own.
The shader defines the six face projections (plus_x_view_proj ... minus_z_view_proj, near 0.01) used to render them, so
the engine renders the depth atlas itself after a load, around each visibility-tested probe (an inference: not yet
followed into the renderer).

The loader (0x43BEE0) checks the magic at 0x43C0E7 (PRT3) and 0x43C1B1 (PRT4). It reads the variant table, compares
each name with a target string, then seeks to the matching variant and reads only that one. Variants: towns carry six
(civilian and siege at levels 1-3), castles three, others one (often named "").

GPU form, from the shader: one packed u32 per cell (19-bit colour index, 12-bit visibility index, active and occluded
bits); 7 float4 per active probe (position plus six colours); 6 uv scale/bias float4 per probe with a depth cube; one
depth atlas texture. The grid box and dimensions go in `g_prt_grid_info_1..5`, plus the fallback probe index.

## The engine side

- **One grid per scene.** The constant buffer holds a single axis-aligned box and dimensions. There is no rotation and
  no second grid.
- **Outside the box, everything uses one probe.** A pixel outside the grid takes the fallback probe
  (`prt_fallback_probe_index`, a scene attribute; khuzait_town_f: 128, 108, 18). The countryside seen from inside a town
  would take that probe's light while the town's grid is loaded. Native towns do the same with their own terrain.
- **Load at scene start:** the scene's load state machine (0x1C4920, stage counter scene+0x2AA8) calls release 0x384B50,
  then load 0x1B6790, then finalize 0x3862B0, all on scene+0x5A8.
- **Runtime reload exists.** The scene tick (0x1B71F0) compares config+0xC40 (`lighting_quality`, mapped at 0x10C6B4)
  with its applied copy +0xC44. When they differ it runs the same release, load and finalize. When lighting_quality is
  0 it disables PRT (0x386200). That is the path the options menu takes mid-mission, so a reload between frames is a
  supported engine operation.
- **0x1B6790** checks scene+0x790 (set at scene creation, 0x19F639) and lighting_quality > 0. It reads the scene attribute
  `use_base_gi` (0x4BB80 on scene+0x409E8). Without it, it fills the target name from the scene's level tags
  (0x1C6BF0 on scene+0x98BE8). Then it allocates a 48 MB block (never passed on) and calls the loader with the container at
  scene+0x994B8.
- **Our mission opens with SceneLevels = ""** (LivingWorld.cs). Which variant name that gives was wrongly assumed to be ""
  here; see "B4.4 after v9" below (the name comes from the active level mask over the scene's level table).
- **The file is read from the scene's own folder:** SceneObj/<scene>/prt_data.bin.

## Our world's problem: rotation

Each settlement is placed with an arbitrary rotation theta, chosen to match the map's gate direction (settlements.py
place). The engine's grid is axis-aligned in the world. So a settlement's grid must be re-gridded into world axes:

- Probe positions: transform them (rotate, translate, plus dz). Free, since they are stored explicitly.
- Cells: a new axis-aligned grid over the rotated box at the same spacing. Each new cell takes the source probe whose
  cell contains its centre mapped back. At 45 degrees this is up to 2x the cells.
- Directions: in every per-direction quantity (sky visibility, static colour, the transfer columns), up and down stay
  and the four horizontal ones are re-projected by theta between the two nearest source axes.
- Transfer: besides the column re-projection, rotate each column's L1 x and y coefficients by theta about z (L0 and L1z
  stay). All of it is linear.
- Depth cubes: none to rotate. The engine renders them from the geometry around each visibility-tested probe, so in our
  world it renders them from our own pieces (they must be loaded when the grid loads, which they are inside the ring).

## Sizes (one variant per scene, from the files)

| Kind | Scenes with PRT | One variant, median | One variant, max | Packed grid at 4 B a cell, median / max |
|---|---|---|---|---|
| Town | 49 | 19.5 MB | 53 MB (nord_town_c) | 12 / 99 MB |
| Castle | 24 | 10.3 MB | 25.6 MB | 4.7 / 21.7 MB |
| Village | 6 | 22.7 MB | 31.6 MB | 18.7 / 36.9 MB |
| Interior | 21 | 1.0 MB | 2.4 MB | 0.4 / 1.2 MB |

Only 6 village scenes have PRT, so most villages have none in native either. All 176 files total 8.9 GB with every
variant.

Ours, one settlement at a time:

- **VRAM:** about 30-100 MB, up to about 200 MB for the biggest Nord town at a bad angle (2x cells after re-gridding).
- **RAM:** the variant's own size while loading (a heap buffer), plus a 48 MB block the load allocates and frees.
- **Disk:** about 2-3 GB for every town and castle, one variant each. Settlements sharing a scene still need their own
  copy, because their rotations differ.

## What it would take

1. **Read the rest of the block (offline): done 2026-10-25** (the table above). Left open: how the renderer turns the sun
   into colour each frame, and the depth-atlas render; neither changes what the builder writes.
2. **Builder stage (offline):** per settlement, take the variant our world shows (the builder's civilian level), re-grid
   it into world axes as above, and write it as a named variant into a prt_data.bin in our scene's folder. About 2-3
   days, plus disk.
3. **Runtime (main thread, between frames):** on entering a settlement's ring, select its variant and reload. On leaving
   the ring, disable PRT so the countryside keeps today's ambient instead of the fallback probe.
   - Selecting the variant: find a supported way to set the target name. The candidates are the scene's level tags via
     Scene.SetUpgradeLevelVisibility, which must not hide our streamed pieces, or the `use_base_gi` path. That needs a
     read of 0x1C6BF0 and scene+0x98BE8.
   - Reloading: bump config+0xC44 so the engine's own reload runs in its scene tick, or call release, load and finalize
     at the same point.
   - The fallback probe index is per variant. Find where 0x1BEB60 stores it and set it per settlement.
   - Behind a switch (`baked_gi`), byte-checked, in place in data only.
4. **Interiors:** the interior pockets could swap to their own scene's grid while the player is inside. The grids are
   about 1 MB and the change is large for halls and taverns.

## Risks

- **Load hitch:** reading 20-50 MB and building GPU buffers on the main thread, about 100-500 ms estimated. Hide it at
  the ring edge, while the stand-in is still up. Warm the file in the OS cache from a worker thread first.
- **Render-thread safety:** low if we use the engine's own lighting-quality reload path, which runs in the scene tick.
  Unknown if we call the three functions ourselves.
- **Fallback probe:** while a grid is loaded, everything outside the box takes one probe's light. It matches native
  inside the town. It is wrong if the grid stays loaded out in the countryside, hence unloading at the ring.
- **Edge mismatch:** our terrain is blended at the settlement edge, so edge probes may float or sit buried. Inside the
  walls the ground is the native one.
- **GPU cost:** a half-resolution full-screen pass with up to 8 probes a pixel, estimated 0.3-1 ms at 2560x1600. Native
  towns already pay it.
- **The depth atlas** is rendered by the engine (inferred). If it renders at load from whatever geometry is in, a grid
  loaded before the settlement's pieces would get wrong occlusion: load it only once the pieces are all in.

## B4.4: costed plan, Sargot pilot (2026-10-27; not started, waiting on v6)

**When it applies.** v6 shows our town still brighter than native while the atmosphere blocks match (diff_atmo clean).
Baked GI only darkens what the sky can't see: arcades, alleys, under eaves, wall bases, interiors seen through doors.
If v6's gap is in the open sky and sunlit walls too, baked GI is not the lever. Split v6's luma by shadow and lit pixels
before starting.

**Step 0, a cheap check first (one native launch, about 10 min):**
- Shoot native's town half once with PRT off: lighting_quality 0 for that launch, which unloads PRT through the engine's
  own path (0x386200).
- If native then reads close to our world, baked GI is the gap. If native barely changes, stop here.
- The perf lane would set and restore the option.

**Sargot's file.** vlandia_town_e/prt_data.bin is PRT4: 6 variants (civilian and siege at levels 1-3), about 7.7 MB
each, 44 MB in all.

**Steps:**

| Step | What | Where | Estimate |
|---|---|---|---|
| 1 | RE the rest: the variant name (0x1C6BF0, scene+0x98BE8 level tags, or use_base_gi), where 0x1BEB60 keeps the fallback probe, and whether a reload through config+0xC44 runs from a script | offline, static | 0.5-1 day |
| 2 | Builder: Sargot's civilian variant at the level we build, re-gridded into world axes (probe positions transformed; cells re-sampled; the four horizontal directions and the transfer's L1 x/y rotated by theta), written as one variant named "" into our scene folder's prt_data.bin; a decoder check that the round trip matches | offline, Python | 1.5-2 days |
| 3 | Runtime `baked_gi` (off): on entering Sargot's ring (stand-in still up, file warmed from a worker), load through the engine's reload; set the fallback probe; on leaving the ring, unload, and the countryside keeps today's ambient | C#, byte-checked, in place | 1 day |
| 4 | One perf-lane run: town pairs with presets and baked_gi on, the frame time inside the ring, and the load hitch at the ring edge | about 30 min | - |

**Total:** about 3-4 days for Sargot. Map-wide afterwards adds the builder stage for every town and castle (about
2-3 GB of disk, one variant each) and the ring logic per settlement.

**Risks** (detailed above): a 100-500 ms load hitch to hide at the ring edge; one grid per scene (the countryside takes
the fallback probe while it is loaded, hence the unload at the ring); edge probes on blended ground; the depth atlas is
rendered by the engine from whatever geometry is in, so load only once Sargot's pieces are all in.

## Why our towns are brighter and cooler than native's (the v6-v8 pairs, 2026-10-27)

- **The shadow fill.** The shader (ambient_functions.rsh, get_ambient_term_with_skyaccess) takes the environment
  map's ambient, but wherever a PRT grid exists it uses the grid's probe colour instead. That colour carries baked sky
  visibility: an alley or an arcade gets only the sky it can actually see. Our world has no grid, so every shadowed
  pixel gets the full, unoccluded envmap ambient.
  - v6/v7: our town shadows 2.57x native's, lit areas 1.26x.
  - v7: moving and refreshing the envmap probe at the eye changed nothing.
  - v8a: scaling the envmap ambient to 0.4 in towns took shadows to 1.35x but lit areas to 0.74x. A uniform scale
    can't match a per-place occlusion.
- **The warmth.** Native's probes also store sun transfer: the spherical-harmonic coefficients block (see the table
  above) turns the current sun into bounce light at runtime. At 18:00 the low orange sun on walls and ground throws warm
  light back into native's shadows. Our envmap ambient is the sky's light only, so our shadows stay neutral (R/B 1.04-1.13
  against native's 1.85 over the day, 2.66 at 18:00). The sun's own colour, the fog fill and the colour grade already
  match native in the block, so the warmth comes from this bounce.
- **pairprt:0** (the probes' multiplier at 0) made native darker, not brighter: zeroing the colour keeps the probe, so
  the ambient drops to the minimum-ambient floor rather than falling back to the envmap. Read that way it supports the
  grid as the cause.

## B4.4 RE, 2026-10-27 (half a day, offline)

- **Load gates** (0x1B6790), all three needed:
  - scene+0x790 ≠ 0. The scene constructor sets it unconditionally (0x19F639), so our world qualifies.
  - The global config's lighting_quality > 0: config pointer at Native+0xD9E1F0, field +0xC40, registered at
    0x10C6B4. This is the player's own option, and native needs it too.
  - scene+0x2C50 == 0: an unknown flag; read it at runtime.
- **The variant name.**
  - Unless the scene has the attribute "use_base_gi" (0x4BB80 on scene+0x409E8), 0x1C6BF0 turns the scene's active
    level tags (a 32-level mask, scene+0x98BE8) into the list of target names the loader 0x43BEE0 matches against the
    variant table.
  - Rather than depend on the exact match rule, the pilot file carries the same grid under every name native towns use
    ("civilian level_1 " ... "level_3 siege ") and "". The runtime logs which variant loaded.
- **The fallback probe** sits at scene+0x784 / +0x788 / +0x78C, three ints. The constructor sets them to -1, and
  0x1BEB60 overwrites them from the xscene's prt_fallback_probe_index; ours says 28, 8, 27.
  - Outside the grid's box the shader samples around the fallback probe (prt_functions.rsh). If all of those probes
    are inactive, total_weight stays near 0 and the result's alpha is 0.
  - The offscreen sample then counts the pixel as outside, and the envmap ambient applies, exactly as today.
  - So with the fallback at an inactive sky corner of Sargot's grid, the countryside keeps today's light. One
    settlement's grid can stay loaded all game, with no unload at the ring.
- **Reload.**
  - The engine's own path is in the scene tick 0x1B71F0: when the PRT object scene+0x5A8 exists and config+0xC44 ≠
    +0xC40, it bumps the atmosphere version, then releases (0x384B50), loads (0x1B6790) and finalizes (0x3862B0), or
    disables (0x386200) when quality is 0.
  - No writer of +0xC44 was found, so triggering it from outside risks a reload every frame.
  - The pilot needs no reload: Sargot's grid loads with the scene. Map-wide (one grid at a time) needs our own call of
    the three functions at the ring edge, as a separate step.
- **The file:** SceneObj/cwe_naval_full/prt_data.bin.
- **Still open, all for the runtime step:**
  - scene+0x2C50's meaning.
  - Which variant loads with our world's level tags.
  - Whether the engine renders the visibility depth atlas once at load, when Sargot's pieces may not be streamed yet.
    That would only risk light leaks between probes: the baked sky visibility itself comes from the file.

## B4.4 after v9 (2026-10-27): what 51 did, the variant name, and a true off

All offline: TaleWorlds.Native.dll (stamp 0x6ac88eb2) and the shader sources (Shaders/Sources).

- **gi_data_exists alone cannot darken anything.**
  - scene+0x790 has one reader, the load 0x1B6790 (every byte access to +0x790 in the image). The shader never sees it.
  - The world's xscene never had the property (the template has none), so the constructor's 1 (0x19F639) applied in
    every build. Build 50 and 52 also tried a load at scene load and found no file.
  - The PRT screen pass (0xD8A10, from the deferred pass 0xBBE20) runs only when the view's PRT buffer is set
    (view+0xE7A8). 0x386580 copies it from the PRT object's +0x1C8, which only the finalize (0x3862B0) creates, and only
    for a parsed grid (prt+0x60, the probe count, > 0).
  - The pilot's other two properties need a grid too. prt_multiplier (scene+0x77C) only scales the sky colours
    0x386580 copies for the PRT pass and the grid samples. The fallback index is only used when sampling the grid. With
    no grid, 0x386580 releases the view's PRT buffers (view+0xE7A8 null, then +0xE7C8 released).
  - 52 settles it: the perf lane's 52 (v23's repaint kept, the pilot's file and three properties dropped) is back to
    50's brightness (market_9 world luma 90.6 against 90.2). So 51's darkness came with the pilot. Since none of the
    three properties reaches the shader without a grid, **51's grid most likely did load**, after BakedGi's one-shot
    check at the director's start (06:36:22.8, 4 s before World ready). The scene's load state machine loads PRT at
    stage 5 (0x1C4920), which can run after our mission starts. That fits v9's off run: shadowed luma 23 against
    native's 22 at market_9, a PRT-like occlusion, and lit pixels darker too (29 against 49), since the probe ambient
    replaced the envmap's in lit pixels as well.
  - It also needs 51's "" name to have matched, i.e. a base-only mask at mission start (next point). The test's start
    line prints the mask: 0x1 confirms this story. Its run D (the engine's own load, baked_gi=1) shows the late load
    directly.
- **The 48 MB buffer is not a limit.**
  - The 0x3000000 block 0x1B6790 allocates is never passed to the loader.
  - The loader (0x43BEE0) reads the matched variant into a heap buffer of the variant's own size (0x725AA0 ->
    0x715FE0), through an async read it waits on.
  - Build 51's variant was 8.4 MB anyway. The 58 MB file was seven copies of it.
- **The variant name: 51's could match only a base-only mask.**
  - 0x1B6790 builds the name from the scene's active levels. 0x1C6BF0 takes the names in the scene's level table (32
    slots, scene+0x98BF0) whose bit is in the active mask (scene+0x98BE8, 1 = base after the constructor's 0x1C6860).
    0x386FF0 sorts them, leaves out "base" and appends each with a trailing space. The loader takes the first variant
    with exactly that name ("" only matches "").
  - Our world's table is base, level_1, level_2, level_3 (masks 1, 2, 4, 8; no civilian, no siege). So the name can
    only be one of 8: "", "level_1 ", ..., "level_1 level_2 level_3 ".
  - Build 51's names ("civilian level_1 " ... "level_3 siege ", "") matched only masks 0 and 1. The mask our mission
    opens with (SceneLevels "") is not proven offline. The constructor's is base only (1), and 52's result says it
    stayed so. The runtime now logs it and the name it gives.
  - Fix (prt_regrid.level_targets): one copy of the grid under every name the scene's table can give. Offsets may
    repeat, since the loader seeks by offset. Checked for all 16 masks: every one matches, and the file is 8.4 MB.
- **A true off: the engine never loads it.**
  - The builder's stage now writes gi_data_exists=false into the xscene, and nothing else there. 447 native scenes use
    that value, and the reader (0x71CCE0) parses it as a bool.
  - The fallback probe and native Sargot's prt_multiplier go in prt_pilot.txt beside prt_data.bin, so the xscene keeps
    the template's 0.7 and 28, 8, 27.
  - baked_gi=0 is then the pilot-less world exactly: no load attempt, no PRT object grid. BakedGi only logs.
  - An older world with gi_data_exists true still gets the watch: the engine's disable once a grid is seen.
- **baked_gi=1: the engine's own reload, from our side.**
  - Once the load stage (scene+0x2AA8) is 6 or more (the engine's PRT step at stage 5 has passed), or 60 s after the
    director's start, BakedGi runs the following on the main thread:
    1. It sets the fallback probe and multiplier from prt_pilot.txt.
    2. It sets scene+0x790 to 1 and bumps the atmosphere version (scene+0x3740).
    3. It calls 0x384B50(prt), 0x1B6790(scene) and 0x3862B0(prt).
  - That is what the scene tick does when the player changes lighting quality mid-mission (0x1B71F0), and what the load
    state machine does at stage 5 (0x1C4920).
  - All three functions' first 15 bytes and the stamp are checked. Also lighting_quality > 0, scene+0x2C50 == 0, and
    the file carrying the name the mask gives.
  - The probes' visibility is then rendered over the next frames: the scene render 0x1A4380 runs 0x517D20 on the CPU
    object's queue (prt+0x3C8 -> +0x18..+0x20) at any stage from 2, while scene+0x99501 is set.
  - BakedGi logs the load's milliseconds, the queue length and when it empties. The pair harness waits for it
    (BakedGi.Busy).
- **Still open, for the test run:** the mask at mission start; the load hitch (8.4 MB, PNG decode, on the main
  thread); how long the visibility render takes and what it costs a frame; whether Sargot's geometry is streamed in
  when it renders (light leaks between probes if not; the baked sky visibility itself comes from the file).
- **The test (perf lane):** a scratch copy of the deployed world's scene folder, no world build. Steps in the
  coordinator's notes folder, s2_prt_pilot_test/README.md: A (52 as is), B (pilot files and gi_data_exists=false,
  baked_gi=0; must equal A), C (the same with baked_gi=1).

### The test on build 53 (perf lane, 2026-10-27; DLL 797a66d6 with 1c20e732)

- **D** (the kit's file, the original xscene, baked_gi=1): the start line read load stage 0, level mask 0x1, variant
  "". Then "grid LOADED by the engine at scene load, variant ''", load stage 7, after 1.0 s, and the visibility done
  0.5 s later.
  - So 51's story is confirmed: a base-only mask, the "" name matched, and the engine loaded the grid after the
    director's start.
  - The look at market_9 (native/world luma): whole 55/46, shadowed 22/29, lit 78/33. Dark, like 51; prt_multiplier
    was the template's 0.70.
- **B** (gi_data_exists=false, baked_gi=0): "gi_data_exists false, the engine loads no grid". Luma 55/91, shadowed
  22/82, lit 78/79: 52's look. The off is proven. (A crashed at world load in physics, Native+0x361FF6, outside this
  code, so B was compared with 52's earlier run.)
- **C** (gi off, baked_gi=1): "not loaded, no prt_data.bin in $BASE/Modules/...". Our managed file check did not
  resolve the engine's "$BASE" prefix, so our load never ran. Fixed: BakedGi.EnginePath resolves it as
  PhotoAtmosphere.ScenePath does. C needs a rerun.
- **What the shots show beyond the grid:** neither world shot at market_9 has any direct sun: no cast shadows, not
  even on the tower top. Native's has a sunlit lawn and hard shadows. The world's countryside at 9:00 (the field spot)
  does have sun and tree shadows.
  - The forced sun is right: native's 34.1 degrees elevation, bearing 98.3 in the scene, turned by theta 100.466 to
    bearing 357.9 in the world (the .sun file and the shot's record agree).
  - So the town is shaded from that sun by something native's scene does not have. That, not the grid, is most of the
    lit gap (78 against 33; and against 79 without the grid, which is the envmap fill, not sun). It is the next item
    for the town's look.

### Run C on build 54 with the town's sun back (perf lane, 2026-10-27 12:20; 0ccf9d57 merged with main, presets on)
- **Our load works:** "our load ran in 67 ms at stage 7, 0.5 s after the start". Then "grid LOADED by our load ...,
  variant ''; 2088 probes' visibility to render ... prt_multiplier 1.00, fallback (158, 221, 31)". The visibility
  rendered 1.0 s after.
- **Luma at market_9 against a fresh native half, native / world:**
  - B (off): whole 52/81, sky 75/101, shadowed 21/65, lit 68/78.
  - C (on): whole 52/47, sky 75/71, shadowed 21/24, lit 68/47.
  - R/B 1.11 against native's 1.04.
- **The grid does not cut the direct sun.**
  - In the shader the grid's sky visibility feeds only the ambient terms and the (disabled) fog factor.
  - C keeps B's diagonal wall shadow and sunlit right side, under a darker fill.
  - Per pixel, C/B is 0.66 on B's brightest ground pixels against 0.46 on its dark ones: the sun term stays, the fill
    drops.
- **The remaining "lit" gap is mostly the ground.** native's lit pixels here are sunlit grass, ours dirt (the market's
  ground roles). In the bottom half C reads 36-42 against native's 42-48, about 0.87x. That is the ground's matter,
  not the light's.
- **Verdict:** with the sun back, the grid gives native's shadow fill (1.13x, from 3.08x) at a 67 ms load hitch and a
  1 s visibility render. Ready for the build stage, the coordinator's call. baked_gi=0 stays the look without the grid,
  exactly.

### Why C's lit ground reads darker (offline, 2026-10-27; the coordinator's question)
- **It is the camera's exposure, not the grid on the sun.**
  - The sky, which the grid cannot touch (skybox material, no ambient), is darker in C too: sky luma 101 in B, 71 in C
    (native 75). That is 0.45x in linear light.
  - On the same dirt, the direct-sun term (sunlit minus shaded, in linear light; B's brightest and darkest quarters of
    the foreground dirt, the grass clump and HUD left out) is 0.119 in B and 0.043 in C: 0.36x, about the same scale.
  - The whole frame scaled down: an exposure change.
  - The two runs' atmosphere blocks are identical in every real field (diff_atmo B against C: only pointer-like
    garbage differs), exposure settings included. So what differs is the engine's live adapted exposure.
- **C's exposure is about native's** (sky 71 against 75). B's was about 1.4x higher.
  - So at native's exposure, our lit market reads 47 against native's 68, and native's lit pixels here are sunlit
    grass against our dirt. The remaining lit gap is the ground's material.
  - Why the grid moves the adapted exposure down when the scene gets darker is open. An auto-exposure that meters the
    ambient or envmap rather than the frame would do it.
- **The coordinator's three candidates, checked:**
  - **The transfer rotation under theta.** prt_regrid rotates the L1 (x, y) coefficients as a vector, x' = c x - s y,
    y' = s x + c y, and re-projects the four horizontal directions (world j at 90 j = scene 90 j - theta). That is
    right. It only steers the sun's bounce, part of the ambient, never the direct term.
  - **Visibility rendered with the pockets present.** It sets the probe-to-probe leak weights only. They are local
    probe neighbourhoods, and the pockets are 400 m up.
  - **The multiplier.** 1.0 is native Sargot's. It scales the probes' sky light only.
  - None of them touches the direct sun. The shader's sun_amount (shadows times cloud shadow) never meets the grid.
    With the grid, the envmap specular is scaled by the grid's ambient over the envmap's
    (get_blended_env_map_multiple_sample), which dims reflections, not sun.
- **Next, after the reset:** log the live adapted exposure per shot (the engine's current exposure value beside the
  block's settings) for B and C to confirm. Then decide whether the pairs should compare at a held exposure.

### Build 56 with baked_gi=1 (perf lane, 2026-10-27; the builder's own --prt-pilot stage)
- **The load:** "our load ran in 67 ms at stage 7, 0.5 s after the start", then "grid LOADED ... 2600 probes' visibility
  to render ... prt_multiplier 1.00, fallback (158, 221, 31)", then the visibility rendered in 2.0 s.
- **The multiplier question:** the live prt_pilot.txt says `multiplier 1.000`, as the stage writes it. The 0.700 S1 saw
  is the xscene's own prt_multiplier, the template's, left unchanged on purpose so baked_gi=0 is the old state exactly.
  The runtime applies the sidecar's 1.0 when it loads the grid. No bug.
- **Luma against native, native/world (whole / sky / shadowed / lit):**
  - market: 52/50, 75/73, 21/25, 68/52;
  - main_street: 93/91, 163/171, 24/37, 111/68;
  - hall_door: 79/74, 88/94, 39/39, 122/93.
  - Means world/native: whole 0.96, shadowed 1.21, lit 0.71.
- **Reading:** the skies match now (exposure about native's), and the shadow fill is near native's. Lit is 0.61-0.76 at
  all three spots, so it is not only the market's dirt: our direct sun lands weaker.
  - **First candidate: cloud shadow's height fade.** At native's 9:00 preset (amount 0.6, contrast 3), native's town at
    z 312-392 keeps 31-39 % of the fade and ours at 53-133 only 5-13 %. Our sun under the same clouds is dimmed more.
  - cloud_shadow_town_height (SUN_SHADOW.md, off) was made for exactly that. Its only test ran while the pockets still
    shaded the town, so it could show nothing then.
  - **Next, after the reset:** the three town pairs with cloud_shadow_town_height=1 against 0 (baked_gi=1, presets on).

### Corrections from the own-baker RE (2026-10-31; tools/design/LIGHTING_OWN_BAKER.md has the evidence)
- **Outside the grid, the envmap does NOT apply.** The notes above ("the fallback's neighbourhood has no active probe, so
  the envmap ambient applies", also in BakedGi.cs and prt_regrid.py) are wrong. With no active neighbour the shader reads
  the fallback cell's colour index anyway; an inactive cell's value is 0, so probe 0. Alpha stays above zero. Offline
  reading, not yet shot: E1 in that file. Keep baked_gi=0 until then.
- **The bounce is frozen at load.** The colours are transfer x SH (object +0x90, copied by 0x384B50 before the load). Only
  the sky term is live. A moving sun needs our own recompute.
- **The 48 MB block is used:** the loader's scratch arena at ctx+0xA0 (0x43CEA1), not "never passed". The variant buffer
  itself is still its own heap allocation.

