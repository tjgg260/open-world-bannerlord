# Looks at 60: making the world look incredible without losing the frame

The user, 2026-10-25: "How do we make the world look as incredible as possible while maintaining performance". Written by
the Looks lane (S2) from code, engine reads and the measurements on main; no game runs went into it. The performance lane
prices every lever with the run named in its row before it ships on.

## The rule

At Epicrotea the renderer alone runs at 82-124 fps at Max (frame A/B of 2026-10-25, STATE.md). The frame misses 60 on
the **main thread**: 4-5 ms over at the gate, 6-8 ms at the market, mostly engine-side (141k entity slots walked a frame,
the PhysX step, agents). So:

- **Spend the GPU, save the main thread.** A lever that adds pixels, shader work or GPU-instanced geometry is cheap here.
- **Avoid levers that add per-frame CPU work.** That means entities, physics bodies, scripts and agents, or anything walked each frame.
- **Rebuild costs count as main thread.** That covers flora record rebuilds, streaming reads and texture creation. They must be spread under the frame
  governor (FrameGovernor), as everything streamed already is.
- **GPU headroom is not unlimited at the gate.** The one measured GPU-bound case was the streamed grass (-5 ms when emptied,
  2026-10-20). Grass is a town-edge cost, so the grass budget goes to forests and fields, not to town squares.

Cost classes used below. Main thread: **0** (nothing per frame), **R** (rebuilds only, governed), **E** (adds entities,
bodies or ticks: avoid). GPU: **0**, **low** (under 0.5 ms), **mid** (0.5-2 ms), **high** (over 2 ms or unknown).

## The ranked plan

Ranked by what the player sees per unit of cost, for the two bars: native town fidelity, and the Kingdom Come 2
countryside. **ON** = built and on in the shipping profile; **DATA** = built, waits for builder data; **NEW** = to build.

| # | Lever | What the player sees | Main / GPU | Needs | Measuring run (performance lane) | Status |
|---|---|---|---|---|---|---|
| 1 | Native ground plates in every settlement | Each town's own paving, dirt and straw lying on the terrain, as in the native scene | 0 (R: 4 plates / 0.5 s, DDS loaded by the engine) / low | build 43 data (deployed); switch `ground_plates` | frameab pair at the gate and market, plates hidden vs shown (Ctrl+Shift+G does the same live); private memory over a 20 min ride | ON (build 43) |
| 2 | Culture light curves, scene look, skybox crossfade | Each culture's own light and sky; each town's own fog start and colour grade; clouds that never jump | 0 / 0 | switches `atmo_cultures`, `scene_look`, `skybox_fade_s` | none needed (block writes at 4 Hz, 0.06-0.15 ms measured); the user's eyes on the Epicrotea pairs | ON |
| 3 | Cloud shadows over the countryside | Cloud shadows drifting over fields and forests, the KCD2 look | 0 / low-mid | runtime: write the CloudShadow block fields (amount, scale, speed; block+0x2F0..0x304, written by the curves but 0 in every semicloudy file); confirm the field order with one dump run | frameab pair, cloud shadows 0 vs 0.5 at the hill and in the countryside | ON (c90ad4c6: `cloud_shadows`; field order read statically, no dump needed; frameab "cloud shadows full") |
| 4 | Undergrowth on the flora layers: ferns, bushes, fallen logs, small rocks | Forest floors that are full, not bare ground between trunks | R (near-tier record rebuilds, already budgeted at 6 ms, about 25-75 ms per 100 m moved, spread over frames) / mid | build: extra meshes on the forest-floor and field-edge roles (at most 15 per layer per season, the engine's limit); native kinds first (rock_new_green, rocks_small, valley_ground_rock_a, ground_rocks_group, ferns and shrubs of battle_terrain_* forests) | frameab "flora" group and a ridetour through the Battanian loop: worst rebuild frame, GPU at the forest edge | NEW (S5 builder, NATIVE_GROUND_DESIGN 9) |
| 5 | More species per biome | Battanian oak and birch woods, Empire olive and cypress, Sturgian pine and spruce, Aserai palms at oases | 0 (whole-map tree kinds are placed at load) / low-mid | build: more tree kinds per role from native battle scenes' flora; the near tier clones them (`cwe_near_<kind>`) | the load time (the map-wide tree pass is O(n^2) per 3 km bucket at load, 0x3EF1E8) and frameab "far trees off" vs on | NEW (S5) |
| 6 | Wind and weather together | Grass, trees, banners and sails moving harder in storms and rain fronts, calm at dawn | 0 / 0 (vertex shader) | runtime: the director scales the global wind by the campaign weather and the hour (`SetGlobalWindVelocity`), under SeaWeather's storm wind and SceneLook's town wind | none (one call at 1 Hz); eyes | ON (c90ad4c6: `weather_wind`, `wind_gust`, `wind_strength_max`; frameab "storm wind") |
| 7 | Sea fog, morning mist, snow in any season | Mist on rivers and the sea at dawn, banks at sea, real snow in an autumn cold snap with snow settling | 0 / 0-low (fog is a shader term; snow is native's particle weather) | switches `sea_fog`, `snow_any_season` | frameab pair in heavy snow vs clear (particles, est. 0.3-1 ms GPU) | ON |
| 8 | God rays and light shafts | Sun shafts through forest canopies and town arches at a low sun | 0 / low-mid | config `postfx_sunshafts=1` (on in the user's config); runtime: the curves carry `Sun#sun_shafts_intesity`, and Scene.SetSunShaftStrength can lift them at a low sun through forest | frameab pair, shaft strength curve vs x2 at 07:00 in the Battanian forest | ON (c90ad4c6: `sun_shafts_forest`, `sun_shaft_boost=2`; frameab "sun shafts boosted" with frameab_hour:7) |
| 9 | Far shells on the skyline | A town or castle seen from 3-8 km is its own walls, towers and keep, not the map model | R (one chunk a frame, governed, no bodies, no ticks) / low-mid | build 43 data (deployed); switch `far_shells`; budget 1500 xml entities | frameab group "far stand-ins" vs shells, and a ridetour for chunk-read hitches | ON (build 43) |
| 10 | Photo-scanned ground in the plates' composites | Paving and dirt with photographic detail inside settlements | 0 / 0 (the plate is one texture either way) | build: ground_plates.py composites from scanned textures where a native layer has a scanned match (G3's Poly Haven pilot: forest_leaves_02, dry_ground_rocks) | none beyond row 1's; the user's eyes on a pair | TRIED, NOT SHIPPED (2026-10-25, offline): a 2-3 m scan in a 16 px/m plate tiles as a visible grid; at native tiling its scale is wrong. Scans go to row 11 (terrain layers) instead, low frequencies flattened first. Notes: side-session-notes S2_plate_scans |
| 11 | Photo-scanned terrain layer textures | The open ground between settlements with scanned detail | 0 / 0-low (same layer count; a texture swap costs no weight slice) | assets: editor import of scanned textures as terrain materials (G3's editor pipeline); build: point the roles' layers at them | frameab pair at a countryside spot, before and after; load time | NEW (G3 import + S1) |
| 12 | CC0 scanned rocks (G3's pilot) | Real boulders and moss rocks in Battanian forests and Empire dry hills | 0 for small and medium (flora layers, no entities); E-light for the few big ones (a tree-flagged kind with a body: bodies placed map-wide at load) / low-mid | assets: G3's pilot (5 rocks, make_rock.py, flora_rocks.tsv; waits for the user's yes to download); build: S5 writes the kinds and a `rocks` mask role | frameab "flora" pair in the pilot areas; the load time with the big-rock kind | NEW (pilot ready, download pending) |
| 13 | Shadow cascades wider at a low sun | Long evening shadows reaching across a field instead of ending at the cascade's edge | E-light (more shadow casters culled on the main thread) / mid | runtime: the director's 1.3x multiplier at a low sun, today held at native by `perf_native_shadow_cascades=1` | frameab group "shadows", 1.0 vs 1.3 at 18:00 at the gate | built, held off by the performance lane |
| 14 | Night town light | Torches and braziers lit after dusk; native's night exposure | 0 (16 toggles a frame at dusk and dawn) / low (lights) | switch `light_switcher`; the exposure re-tune waits for a 22:00 native pair | frameab pair at 22:00, all torches on vs off (est. under 1.5 ms GPU) | ON (torches); the exposure waits for eyes |
| 15 | Water and rivers | Rivers with banks and fords, lakes and sea at native water quality | 0 / mid (water planes drawn within 1,500 m) | on: `water_draw_radius`, rivers carved into the fine heights, the naval sea; new: river flow and foam need the native river materials' flow parameters read first | frameab group "water" at a river crossing | ON; flow and foam BUILT for build 45 (builder: per-plane direction, speed, foam; runtime `river_flow`, ON) |
| 16 | Far forests and mountain silhouettes | Forests and ridges that stay on the horizon from every hill | 0 / low (native's 5 km tree view is kept: measured free) | on: `far_trees_view_m=0` (native 5 km); new: the world edge's backdrop (the outer mesh rings) re-checked against the bigger map | frameab "far trees off / 1500" (done: no cost); a hill pair | ON; the edge is NEW (S1) |
| 17 | Grass radius back to 300 m | Grass reaching further at the town edge | R (bigger rebuilds) / high at towns (the one measured GPU cost) | switch `flora_radius` 200 -> 300 | frameab "flora radius" (done: 200 vs 300 looked identical in a pair) | leave at 200 |
| 18 | Resolution scale over 100 (supersampling) | Sharper foliage and fences at distance, less shimmer | 0 / high (pixels squared) | config only; the options UI stops at 100 (NativeNumericOptionData); whether the engine accepts more from engine_config.txt is unknown | the renderer-alone fps at 120 and 150, then the gate pair | NEW (one test decides) |
| 19 | Native baked light (PRT probe grids) in towns, castles and interiors | Arcades, alleys, gatehouses and halls lit as in the native scene, with bounce light and dark corners, instead of flat sky ambient | R (one settlement's grid loaded at its ring: 20-50 MB read and GPU build, about 100-500 ms, hidden behind the stand-in) / mid (a half-res pass, est. 0.3-1 ms; native towns pay it) | RE done (tools/re/PRT_BAKED_GI.md): one axis-aligned grid per scene, the engine reloads it at runtime (its lighting-quality path), variants are seek-read by name. Format read 2026-10-25 (masks, positions, sky visibility, sun transfer as SH L1 per direction, static colours; the engine renders the depth cubes itself; tools/re/prt_read.py). To build: a builder stage re-gridding each settlement's variant into world axes for its rotation, written as named variants in our scene's prt_data.bin (2-3 d, about 2-3 GB on disk); runtime: select the variant and reload at the ring, disable outside (the out-of-grid fallback probe would light the whole countryside); switch `baked_gi`. VRAM one grid at a time: 30-100 MB, up to about 200 MB worst case | frameab pair in an Epicrotea alley and at the hall door, PRT off vs on; the reload's worst frame on a ride through the ring | NEW (the biggest "not identical up close" item) |

## Notes per area

**Lighting and atmosphere (rows 2, 3, 7, 8, 14).**
- **What is on:** the culture curves, the scene look, the skybox crossfade, sea fog, snow in any season, the pole star and the torches. All of it is block writes on the main thread at 4 Hz and costs nothing measurable (the director averaged 0.06-0.15 ms in runs 154704 and 163027).
- **Cloud shadows (row 3):** the cheapest new lever. The engine has the fields; the interpolated files just keep them at 0.
- **Night exposure:** it waits for the 22:00 native pair.
- **Static shadows that follow the hour:** not available. DisableStaticShadows crashes our scene: its static-shadow pass is armed and loses its context (DAYNIGHT_SEASONS, S3). The terrain's own shadows stay as baked at load; the object shadows follow the sun.

**Vegetation (rows 4, 5, 6, 12, 17).**
- **The route:** the terrain's flora layers, not entities. Flora instances are GPU-instanced and do not count as entities. They only cost a main-thread rebuild when the near tier moves (FloraStream, budgeted).
- **Variety:** comes from more meshes per layer, up to the engine's 15 per layer per season. More layers would hit the D3D11 2,048-slice weight array: nodes x layers, which leaves the whole map at about 22 x 22 nodes with 4 layers.
- **Rocks:** small and medium ones go on the layers too. Only a few big ones get a tree-flagged kind with a body.
- **Grass:** stays at 200 m near towns, since grass is the one thing that was GPU-bound at the gate.

**Ground (rows 1, 10, 11).**
- **Inside settlements:** the plates carry the native ground. They are baked composites, so scanned textures can enter them in the builder at no runtime cost.
- **Between settlements:** the ground is the terrain's 4 layers. Swapping a layer's texture for a scanned one costs no slice and almost no GPU, but it needs the editor import.
- **Plate limits:** the plate shader writes a flat normal, so slopes under a plate shade as level. It also cannot tile a native layer under a mask. Both are in GroundPlates.cs.
- **Hideouts (build 45):** the 99 hideout scenes get plates like villages, at 8 texels a metre (about 5 MB each, 0.5 GB in all), switched in build_native_scene.py (`--no-plates-hideouts` to drop) so the settlements' cached plates are not rebaked. The runtime needs nothing new: hideouts stream as settlements.
- **Battle tiles: not plated.** A tile's ground already reaches the terrain through native ground (the role palette painted from the same tiles, at native tiling). Plates for all 5,895 tiles cost too much and would look worse: a tile covers about 600 x 600 m, so even 8 texels a metre over only its 160 m core is about 10 GB, and a plate under 16 texels a metre draws blurrier than the native-tiled terrain under it (the reason settlement plates fade out at their edge). The way to native ground in battles is the terrain itself: more palette slots per node, or the masked-layer route if the decal shader ever takes a mask at its own tiling.

**Far views (rows 9, 16).**
- **On:** far shells and native's 5 km trees.
- **Open:** the world edge's backdrop, especially for the bigger map.

**Water (row 15).** Water quality is already at the top setting. Native flow, read 2026-10-26: the plane water shader (water_shared_functions.rsh) takes a flow map in texture slot 14 at the mesh's texture coordinate when its material has `use_flowmap` (rg direction with x negated, b strength x4; argument2 = detail scale, detail speed, flow-map frequency, foam power), and War Sails' river scenes put a 512 x 512 G16R16F flowmap.dds in their scene folder for the global water's flow materials (foam there comes from the flow's curl). No shipped plane material has the flag, so RiverFlow.cs adds it to a copy at runtime; foam and speed are baked into the planes' arguments by the builder either way. The sea is not touched: its material has no flow map, and giving the global water one would change every sea in view.

**Sky and clouds (rows 2, 3).**
- **What exists:** the engine's sky is skybox textures chosen by the curves (9 to 16 switches a day, by file), plus cloud shadows and sun shafts. It has no volumetric clouds; that is a fact, not a gap we can fill.
- **What we do:** the crossfade hides the texture switches, and cloud shadows (row 3) add motion.

## Native graphics options: already at Max, little past it

The user's engine_config.txt (OneDrive\Documents\Mount and Blade II Bannerlord\Configs) holds every quality option at its
highest index. The index counts come from TaleWorlds.Engine NativeSelectionOptionData.GetOptionsLimit, decompiled:

| Option | User's value | Levels | | Option | User's value | Levels |
|---|---|---|---|---|---|---|
| foliage_quality | 4 | 5 | | shadowmap_resolution | 3 | 4 |
| environment_detail | 4 | 5 | | shadowmap_type | 2 | 3 |
| decal_quality | 4 | 5 | | lighting_quality | 2 | 3 |
| character_detail | 4 | 5 | | terrain_quality | 2 | 3 |
| texture_quality | 2 | 3 | | water_quality | 2 | 3 |
| texture_budget | 3 | 4 | | shader_quality | 2 | 3 |
| texture_filtering | 5 | 6 | | particle_quality / detail | 2 / 2 | 3 / 3 |
| antialiasing_technique | 5 | 6 | | postfx_ssr_quality | 1 | 2 |

Also on: tessellation, SSR, sunshafts, SSSSS (subsurface scattering), bloom, depth of field, cloth, flora sway, GPU particles. Off: motion blur, streaks, lens flares, chromatic aberration and the vignettes; those are taste, not quality. resolution_scale is 100, the UI's maximum.

So "past Max" cannot come from the options. It comes from the runtime multipliers we own:
- **Grass:** its far bands (FloraPatch `grass_far_distance`).
- **Trees and flora:** their view distances (flora_kinds `view_distance`).
- **Shadows:** the cascade radius (row 13).
- **Reflections:** the environment probe's far plane and its refresh at hidden moments (`envmap_far`, `envmap_refresh`, on).
- **Supersampling:** possibly a resolution scale over 100 (row 18). One test tells whether the engine accepts it.

## Order of work

1. **Now, no build:** rows 3, 6 and 8 (cloud shadows, wind with the weather, shaft boost). These are runtime switches in the Looks lane, priced by three frameab pairs.
2. **The next builder rounds:** rows 4 and 5 (undergrowth and species, S5), then 10 and 12 once the user says yes to the Poly Haven pilot download.
3. **Editor rounds:** row 11 (G3).
4. **Eyes only:** the night exposure (row 14) and the plates and shells of build 43 (rows 1 and 9).
5. **Tests that decide:** rows 13 and 18 are one test each.
6. **Not to do:** grass to 300 m at towns, anything that adds entities per tree or per rock, and volumetric clouds (the engine has none).
