# Our own sky panoramas (spike, 2026-11-06)

The user asked (2026-11-06) whether the open world can show a sky of our own, and whether it would look right next to
native's. This page is the answer so far. Engine: TaleWorlds.Native.dll stamp 0x6aeb01c6 (v1.5.6), running build RVAs.

## 1. How native picks and draws the sky (read from the engine, 2026-11-06)

**Data.** Each atmosphere names its sky in `skybox_background_texture_name` and its sun disc in
`skybox_sun_texture_name`, with `skybox_panaroma_type` and `skybox_rotation` (Modules/Native/Atmospheres/*.xml). The
mission presets the world shows (TOD_photo_*, NATIVE_MISSION_ATMOSPHERE.md) use photo skies such as
`photo_sky_cloudy_noon3` (11:00-13:00), type 0. Native ships three kinds:

| `skybox_panaroma_type` | Shader path (skybox.rsh `ps_skybox_shading`) | Native users |
|---|---|---|
| 0 | the texture is the **upper hemisphere** only: v = 0 at the zenith, 1 at the horizon (times `1 - arg2.z`); below the horizon repeats the horizon row | all TOD / photo / culture skies (78 files) |
| 1 | `use_360_panaroma`: a full **equirectangular 360** (u = (atan2(y', x') + pi) / 2pi, v = acos(z) / pi) | `ibl_*`, `inventory`, `prefab_atmosphere`: **goegap_4k, eilenriede_park_4k, pond_bridge_night_4k = Poly Haven HDRIs** |
| 2 | `use_cubemap`: a cube texture (slot 5) | the `conv_*` conversation skies (45 files) |

So native itself already draws Poly Haven 360 HDRIs as skyboxes (type 1). The format we would bring is one the engine
ships with.

**The shader.** Colour = texture (no gamma step) x `g_sky_brightness` (the block's sky brightness, 120 at 11:00), plus the
sun disc from the sun texture (slot 4) drawn at the live sun direction (`g_sun_direction`), then the advanced fog
(`apply_advanced_fog_sky`). The skybox rotation is mesh vector argument 2 .x (degrees about the vertical). The panorama
itself carries no sun: the engine draws the disc where the light really is. A panorama with a sun of its own would show
two.

**The rebuild (bit 3 of the atmosphere block's dirty flags; running build 0x1C12E0, canon 0x1C13C0).**
1. Makes the scene's `__skybox__` entity once (scene+0x40AE0), with the `skybox` mesh.
2. Each rebuild: the `skybox` material from the material library, **copied** (0x2500D0).
3. Sets texture slot 0 (slot 5 for a cubemap) to the **texture pointer** at scene+0x3458 (block+0x68), and slot 4 to the
   sun texture pointer at scene+0x3480 (block+0x90). The names are resolved to pointers earlier, by the curve
   evaluator / atmosphere loader; the rebuild itself never looks a name up.
4. Adds the shader flag `use_360_panaroma` (type 1) or `use_cubemap` (type 2) by the type at scene+0x36FC (block+0x30C);
   `bluenoise` into slot 8.
5. Puts the material on the skybox mesh (vtable +0x128), then 0x1C1050 sets the mesh's frame (skybox distance and height)
   and vector arguments (arg2 = rotation block+0x98 + north angle, noise block+0xC0, crop block+0x2DC, envmap flag).

**What that means for a texture of ours.** The managed API reaches all of it with no engine patch:
`Scene.GetSkyboxMesh()` -> `Mesh.GetMaterial()` -> `Material.CreateCopy()`, `SetTexture(DiffuseMap, ours)`,
`AddMaterialShaderFlag("use_360_panaroma")`, `Mesh.SetMaterial(copy)`. The texture goes in **by pointer** (a Texture we
loaded or created), never by name, so whether a runtime texture is findable by name does not matter. The catch: every
rebuild (a curve keyframe's sky change, a weather change) puts a fresh copy of native's material back, so ours must be
re-applied after each one.

## 2. Spike plan (step 2)

`Gameplay/World/OwnSky.cs`, switch `sky_own` (default 0), variants shot at one eye and hour with the pair harness's
`set=` words (`id:spot:hour:tag:set=sky_own=N`):
- `sky_own=4` + `sky_own_name=photo_sky_cloudy_noon3`: native's own texture through our route (must equal native's).
- `sky_own=4` + `sky_own_name=goegap_4k`: native's shipped Poly Haven HDRI as a 360 sky in the world.
- `sky_own=1`: a procedural sky made in C# at load (RGBA8, `Texture.CreateFromByteArray`), sun glow at the live sun.
- `sky_own=2` + `sky_own_file`: our own DDS (float16 and RGBA8) through `Texture.LoadTextureFromPath`.
- `sky_own_probe=1`: logs the skybox mesh, material and texture slots, and saves native's sky textures to disk
  (`Texture.SaveToFile`) for their size, format and brightness scale.

Status: spike run 1 queued (world half, town_V1@field at 12:00, eight variants from one eye).

## 3. What the user wants: a living sky like Kingdom Come 2 (user, 2026-11-06: "it shouldn't be a static picture")

Native's sky is a still photo per hour (a type-0 texture swapped at curve keyframes), and the static HDRIs above are the
same kind of thing. The target is instead:
1. **Sky colour from physics**: Rayleigh and Mie scattering at the live solar sun (WorldClock), so dawn, noon, dusk
   and twilight come out of one model, changing continuously, with the engine's aerial-perspective fog on top
   (`apply_advanced_fog_sky`).
2. **Clouds that live**: they drift with the campaign wind, form and thin out with the weather (clear, scattered,
   broken, overcast, rain), and are lit by the sun: bright tops, dark bases, a silver lining near the sun, gold at sunset.
3. **Shadows that belong to them**: the ground's cloud shadows (shadow_functions.rsh `compute_cloud_shadow_at`)
   sample the engine's global `global_cloud_shadow_texture` at uv = world.xy x 0.01 x scale x 0.6 +
   normalize(-wind) x speed x g_time_var x 0.07 x scale. Clouds drawn from that same field with that same scroll put
   each shadow under its own cloud.
4. **One light**: the same model gives the sun colour, the ambient and the environment probe, so the ground is lit by
   the sky it is under.

**How the engine can draw it.** Its sky is one texture lookup with no volumetric clouds (skybox.rsh; the parametric
variant `ps_skybox_shading_parametric` is disabled in the shipped source: it returns a constant colour). The map's cloud
shaders (world_map_clouds.rs) are sun-lit billboards. Two routes:
- **A (the Kingdom Come way): a sky shader of our own on the GPU.** TaleWorlds.Native.dll imports
  `D3DCompileFromFile` (d3dcompiler_47): the engine compiles shaders from source files at run time, which is how the
  terrain shaders are built at first launch. A skybox shader of ours would do the scattering and ray-march a cloud
  layer every frame, animated by time and wind, at no main-thread cost. To find out (offline RE, no game run): who
  calls D3DCompileFromFile, how a shader name maps to its source file and permutation, and whether a material can be
  given a shader compiled from a file of ours (in our module, not the game's folder). Then the engine's per-frame sky
  constants (sun, time g_time_var, wind) are already in the shared headers.
- **B (fallback): a panorama made on the CPU and streamed.** A worker thread renders the scattering sky and 2D
  clouds into the skybox texture 2-4 times a second through the route spike run 1 tests. At ~6 px per degree the
  drift per update stays under a pixel. Costs part of a core and a texture upload per update; the clouds are flat
  (no parallax) and lit by a simple model.

**Route A, first RE (2026-11-06, running build 6aeb01c6):**
- `D3DCompileFromFile` is called from one place, 0x934C0 (profiles vs/ps/gs/hs/ds/cs_5_0; logs "Shader %s could not
  be compiled"). That function is also in a vtable (pointer at 0xAECAC0): a compiler object's method.
- Its callers: 0x1DE210 (twice), and six per-stage functions (0x1F90E0, 0x1F9F20, 0x1FAD60, 0x1FBBA0, 0x1FC9E0,
  0x1FF960) called from 0x1DD920.
- 0x1DE210 builds `$BASE/Shaders/Sources/fallback.rs` (entries `main_vs`, `main_ps`) and logs "rglShader_manager:
  CreateVertexShader failed for cached bytecode, will fallback to runtime compile" (and the pixel-shader twin). So the
  shader manager compiles a `.rs` source from `$BASE/Shaders/Sources` when cached bytecode is missing or fails.
- Next: read 0x1DD920 (the general path: how a shader name and its flag permutation become a source path, and when the
  cache is skipped). The aim is a skybox shader compiled from a file in our module, by redirecting `$BASE` for that one
  shader or giving a material a shader that exists only as our source. Never by editing the game's own Sources.

- **The general path (0x2C3CE0, ~70 callers: a shader permutation by name and flags).** A hash lookup on the
  permutation; on a miss in the cache it logs **"Missing shader from sack: %s"** and, when run-time compiling is allowed
  (`[rsi+0x18] == 2` or the compiler object at `[0xDA4298]` set), calls 0x1DD920. That builds
  `$BASE/` + `Shaders/Sources/` + name + `.rs` and compiles `main_vs`, `main_hs`, `main_ds`, `main_gs`, `main_ps` and
  `main_cs` as present. Shader names come from the asset packages ("Unable to find shader %s for material %s, using
  default shader"), not from the Sources folder, so a new name needs the editor. A new permutation of `skybox` needs nothing.
- **The door (user chose route A, 2026-11-06):** our sky material carries `use_cubemap` + `use_360_panaroma`. Native
  never uses that pair (type 1 or type 2, never both), so the permutation is always missing from the sack and the engine
  compiles `skybox.rs`. `SkyShaderHook` swaps TaleWorlds.Native.dll's import slot for `D3DCompileFromFile` (the IAT is
  data; nothing in the engine's code changes). When the file is `skybox.rs` and both defines are on, it compiles our
  `Shaders/cwe_sky.rs` with `D3DCompile` under native's path, so `#include "definitions.rsh"` and the rest resolve to the
  game's own headers. It writes nothing to the game folder. It is installed at sky_own=5's first use and removed when the
  world closes (AtmosphereDirector.EndScene -> OwnSky.End). Every compile is logged (file, entry, target, defines), the
  first 60 and every one of ours.
- **cwe_sky.rs v1** (tools/sky/shaders; `tools/sky/compile_check.py` compiles it offline with the game's
  d3dcompiler_47.dll: vs 8.7 KB, ps 23 KB, no errors; native skybox.rs is the control and needs
  `VERTEX_DECLARATION=il_regular`):
  - The sky is single scattering (Rayleigh + Mie; 16 view steps, 6 light steps) at `g_sun_direction`, scaled by the sun's
    intensity.
  - The clouds are a layer H up. Its density at a point is `1 - compute_cloud_shadow_at` at the ground point the sun
    projects it to: the same texture, scale, wind scroll and `g_time_var`, so each cloud's shadow is the engine's own
    shadow under it, and the weather's cloud-shadow amount and contrast are the cover. The clouds are lit by two sunward
    density samples and a Henyey-Greenstein silver lining.
  - Native's sun disc is drawn, hidden behind cloud.
  - At night it fades to native's own sky texture (the stars).
  - Native's haze goes on top.
  - The parameters (sky gain, cloud gain, cloud height) are in a 1x1 texture in slot 1, because the engine rewrites the
    mesh's vector arguments itself.
- **Open questions for run 1:** whether the shipping game really compiles at run time (look for "Missing shader from
  sack: skybox" in rgl_log and the hook's lines in cwe_log); whether the engine keeps run-time compiled bytecode on disk
  (if it does, an edited cwe_sky.rs would need that cache entry cleared); the gains; and how the cloud-shadow texture looks
  as sky clouds (its tile is 1 / (0.006 x scale) m: 617 m at the photo preset's scale 0.27, so repetition toward the
  horizon may need a larger scale or a low-frequency modulation).

### Run 1 (20261107_005219, CalradiaWorldEngineSky, town_V1@field at 12:00, native's sun 42.8 / 101)

Saved logs: %TEMP%\cwe_runs\20261107_005219_livingnew_town_V1_1_12_worldtown_pair_town_V1_field_field_12_nat_*. Shots:
CWEShadow\screens\pair_town_V1@field_field{,_sun}_12_<tag>_world.png. The world eye at this spot stands among trees, so
the sky shows only in the gaps; field_sun looks up past them.
- **Every texture route works.** Native's photo sky through our material copy is identical to native's. `goegap_4k`
  (native's Poly Haven HDRI) draws as a 360 sky. Our DDS loads in both RGBA16F (HDR) and RGBA8. Runtime RGBA8
  (`CreateFromByteArray`) works in linear and sRGB-encoded form. The converted Poly Haven skies (k48, sunflowers) look
  like real skies, and sunflowers' glow follows the engine's sun (`sky_own_follow_sun`). No rebuild took our material off
  during a shot.
- **Route A works in the shipping game.** The hook saw 20 compiles, 4 of them ours, 0 failed. The engine compiled
  `../../Shaders/Sources/skybox.rs` with our marker as two permutations: with and without `USE_DEPTH_BUFFER_FLIPPING`,
  probably the main view and another render pass. The engine's real defines: `USE_DIRECTX11=1 RGL_USE_VIRTUAL_TEXTURING=1
  SHADER_MODEL_5=1 <stage>=1 USE_DEPTH_BUFFER_FLIPPING=1 SYSTEM_MEDIUM_QUALITY_SHADERS=1 USE_360_PANAROMA=1 USE_CUBEMAP=1
  VERTEX_DECLARATION=VDECL_REGULAR`. The engine also compiles many native permutations at run time (pbr_*, particles).
- **The engine caches run-time compiles on disk:** `ProgramData\...\Shaders\CoreShaders\D3D11\<n><v|p|c>.sacx` holds raw
  DXBC with no source hash, indexed by `shader_mapping.bin`, whose header lists the module set. Ours was `38720p.sacx`,
  the only skybox-like cache entry that binds `global_cloud_shadow_texture`. So the hook now records each compile's DXBC
  checksum in `sky_shader_cache.txt`, and at the next install deletes exactly those files. Run 2 tests whether the engine
  recompiles a missing entry cleanly.
- **The shader sky v1 looks** physically blue and lights the ground through the environment probe: the ground under it
  is brighter than under native's sky. But it was too bright (90th percentile clipped at 255 against native's 196) and
  pale. Its clouds were small regular flecks, a "mackerel sky": the cloud-shadow texture repeats every 617 m at the photo
  preset's scale 0.27, and they were flat white.
- **The texture dump failed:** native's sky textures are streamed (they report MemorySize 0, and SaveToFile wrote
  nothing). Not needed: the shots compare looks directly.
- **v2 (run 2):**
  - Brightness and colour: sky gain 2.5; Mie 10e-6 for clearer air.
  - Cloud field (cloud size and drift): while our sky is on, the cloud field's scale goes to 0.09 (1.85 km tiles) and
    its speed to 0.5 (about 6 m/s drift). These are written into the cloud-shadow fields, so the ground shadows keep
    matching.
  - Cloud detail: fbm detail eats into the cloud edges.
  - Cloud shading: darker bases.

### Run 2 (20261107_010552, town_V1@hill_view hill_sky / hill_south, 12:00 and 18:30, the clock's sun)

- **The cache clean-up works.** At install the hook took v1's `38720p.sacx` out of the engine's cache, the engine
  compiled v2 (2 compiles, 0 failed: one bytecode for both depth-flip permutations), and the hook was removed at exit.
- **The sky lives.** Two shots of our sky about 16 s apart show the clouds moved.
- **v2's look:** a deep blue sky with white cumulus shaded from the sun (against v1's pale white). At 18:30 the scattering
  gives a warm, pale-gold sky low toward the sun, with no hand-made sunset texture.
- **The spot was wrong for a sky pair:** today's CWEShadow world has forest round the hill_view eye (6.6 m clear when it
  was chosen on 2026-10-31), so the sky shows only in gaps. Run 3 uses the coast (`coast_sky`, `coast_south`).

### Run 3 (20261107_011441, town_V1@coast coast_sky / coast_south: open sky over the sea; the clock's sun)

- **12:00:** our sky's colour and horizon haze read right next to native's (the same aerial perspective over the sea and
  far shore). Our clouds are wrong: many small fragments repeated to the horizon, where native's photo has big soft
  layered cumulus. The scale override did reach the engine (the director logs the preset's 0.27 before our per-frame
  write), so the cause is the cloud-shadow texture's own fine blobs (~185 m apart at scale 0.09), shredded further by the
  erosion.
- **07:00:** ours and native's are nearly identical: a hazy morning, with no cloud cover in that preset.
- **18:30:** ours gives a physically plausible twilight (gold horizon, darker zenith) but leans green-teal mid-sky (no
  ozone). Native shows a dramatic pink-lit cloud deck.
- **Motion:** two noon shots 15 s apart show the clouds have moved.
- **v3 (run 4):**
  - Twilight colour: ozone absorption.
  - Cloud softness: clouds start exactly where their shadows start (t = 0.5 + amount / contrast) but thicken over a
    ramp twice as wide; erosion 0.35 at 450 m (was 0.9 at 180 m).
  - Horizon: distant clouds fade into the haze (exp(-t / 30 km)).
  - Cloud size: scale 0.025 (4x bigger features), with 0.04 as a variant.

### Run 4 (20261107_012345, coast, v3) and where the sky stands (stopped at 100 % weekly usage, 2026-11-07 01:25)

- **Clouds:** v3 reads as a natural fair-weather sky: soft, wispy, scattered clouds that drift. Scale 0.04 is busier than
  0.025; 0.025 is the better of the two. But next to native's noon ("Cloudy": big, dense, layered cumulus) ours are far
  too sparse and thin. The softer ramp also halved the cover.
- **Dusk:** 18:30 still has a greenish middle band, so ozone was not the cause. Suspects: the engine's haze
  (`apply_advanced_fog_sky`, with the hour's fog colour) blending yellow over a dim blue, or the hour's colour grade. Test
  ours with the haze off at dusk.
- **Next (in order):**
  1. **Volumetric cumulus:** ray-march a slab (base about 1.2 km, top 1.2 + 1.5 km x cover). The density is the 2D
     coverage (the shadow field, as now) x a height profile (flat base, rounded top) x 3D fbm detail eroding the edges,
     drifting with the wind. Light it with 4-6 steps toward the sun (Beer and powder), plus ambient from the scattered
     sky at the zenith and the horizon. This is what makes native-photo-like volume and a Kingdom Come sky. Skip pixels
     where the coverage is 0; the GPU has headroom (the main thread sets the frame).
  2. **Cover from the weather:** cover as dense as native's "Cloudy" when the preset's cloud_shadow_amount is high.
     Keep the shadow edge where it is (the shadows must still sit under the clouds).
  3. **Dusk:** fix the green band; light the clouds by the sun transmitted at their height (pink and gold undersides
     at sunset, as native's deck).
  4. **Night:** check the moon light and the stars blend (`day` from the sun intensity).
  5. **The pair against native's own scene** at the coast (a -BattleNative half on battle_terrain_020 at 12 and 18:30),
     then the user's eyes.
- **How to run:**
  - Module copy `CalradiaWorldEngineSky` (Mini's files, SceneObj junctioned to CWEShadow).
  - `run_autotest.ps1 -Naval -Module CalradiaWorldEngineSky -Mode "livingnew town_V1 1 12 worldtown
    pair:town_V1@coast:coast_sky:12:nat;town_V1@coast:coast_sky:12:shader:set=sky_own=5;... pairdwell:10
    set:sky_own_probe=1"`.
  - Shots land in CWEShadow\screens. Check the shader offline first with `python -I tools/sky/compile_check.py
    tools/sky/shaders/cwe_sky.rs` plus the engine's defines (above).

### Runs 5-7 (2026-11-07 afternoon, after the weekly reset): volumetric clouds

- **v4 (run 20261107_122329):** the first clouds with volume and light. A 1.5 km slab ray-marched in 28 steps, 4 toward
  the sun, with hashed 3D noise. Bright tops, blue-grey bases. But they drew as streaky vertical columns, and the frame
  rose from ~24-27 ms to ~29-36 ms with the sky in view (10 s log averages, shot stalls included: rough).
- **v5 (run 20261107_123406):** the shape comes from a 64^3 tiling Perlin-Worley / Worley volume (CloudNoise.cs, made
  in C# in 0.87 s, a 528 x 528 atlas in slot 2), with the cloud-shadow field as the weather map; 24 + 3 steps;
  ps 79 -> 32 KB. Still columns: every cloud filled the whole slab over a ~0.7 km footprint (tall thin towers). A fine
  diagonal stripe came from the interleaved-gradient jitter, with no TAA to hide it.
- **v6 (run 7):**
  - Shape: tops rise with the cover; the cover narrows with height (domes); a 0.9 km slab; 1.2 km base noise.
  - Jitter: blue noise from the engine's own slot-8 `bluenoise`, which native's sky uses.
  - Perf: frameab group `own sky` for a clean frame A/B (`frameab_only:own_sky frameab_reps:3`).
- **Motion (the user asked 2026-11-07):** measured between two v4 shots 22 s apart, the clouds shifted 21 px high in the
  frame and 6 px low (the parallax of a layer moving through the air), along the engine's wind: the same formula moves the
  ground shadows. A bug was found and fixed:
  - **The bug:** the engine places the field at speed x g_time_var, so changing the speed jumps the whole sky by the
    change x the time so far. A per-frame wind-following speed slid the clouds with every gust.
  - **The fix:** the drift is now set once from the wind when our sky goes on (1.6 x the ground wind, aloft) and held.
  - **Open:** a drift that follows the wind needs the offset integrated in C# (speed = integral / g_time_var, which
    needs g_time_var's source). Do clouds speed up in a time skip? g_time_var may be real time.
  - **Frame by frame:** not watched yet; only stills so far.

- **Run 7 (20261107_124302), v6:**
  - Motion: drift steady and coherent. Three shots at 0 / 21 / 40 s: the big cloud moves steadily along the wind (held
    11.5 m/s = 1.6 x 7.2 m/s ground wind) and keeps its shape while evolving slowly (tools/design: motion strip sent to
    the user).
  - Shape: tops were pointed "flames", because linear narrowing makes cones.
- **Run 8 (20261107_125128), v7: the first convincing sky.** Fair-weather cumulus with flat bases, round sunlit tops,
  soft grey undersides, and correct perspective toward the horizon.
  - Width: cloud scale 0.012 (clouds about twice as wide).
  - Height: tops at 12-67 % of a 0.9 km slab.
  - Domes: h^2 narrowing.
  - Cores: denser.
  - Left against native: cover. Native's "Cloudy" noon (amount 0.75, contrast 5) draws as only ~15 % cover with us.
    Cover controls `sky_own_cloud_amount` / `_contrast` were added (written into the field, so the ground shadows follow);
    run 9 tries 0.9 / 3 and 1 / 2, plus 07:00 and 18:30.

- **Run 9 (20261107_130038), cover and hours (own_sky_v7_cover.jpg, own_sky_v7_hours.jpg):**
  - Noon cover: cover 1.0 / 2 is the closest to native's "Cloudy" noon (many cumulus layering to the horizon). Ours is
    softer than native's photo (less crisp cauliflower detail, lighter bases).
  - Fair weather: 0.9 / 3 makes a fair-weather sky.
  - 07:00: hazy, clouds faint in the haze, as native.
  - 18:30: dark cumulus lit warm from below over a glowing horizon (the undersides a little muddy-brown where native
    has pink highlights).
  - Default from here: the hour's own preset values mapped to ours (amount x 1.33, contrast x 0.4), so a clear dawn
    stays clear and Cloudy noon draws as 1 / 2.
- **Frame cost: none measurable (runs 10 and 11).**
  - **Run 11 (20261107_131549):** `frameab_only:own_sky frameab_reps:3 frameab_hold frameab_hour:12
    frameab_settle:30`, at the coast eye (world 16877, 18349), noon "Cloudy" cover on screen.
  - **Heading 240, alternating:** ours 16.9 / native 17.2 / ours 17.2 / native 17.4 / ours 17.3 ms mean (193-362
    frames each; p90 18.3-18.9). The renderer ran at 181-187 fps either way.
  - **Heading 190:** too few frames were timed (flora rebuilding).
  - **Why it is free:** the frame is main-thread bound and the volumetric sky fits in the GPU's spare time.
  - **Run 10:** without frameab_hold the campaign ran at +9 h a 30 s (noisy), but agreed: 18.6 vs 18.7 ms.

- **Run 12 (20261107_132524), v8:**
  - Noon (own_sky_v8_hours.jpg): the best yet. Crisp cumulus with sunlit tops and grey shaded parts layering to the
    horizon, cover close to native's.
  - 18:30: no clouds at all. Native's 18:30 preset carries no cloud-shadow amount, though its photo is a deck, and
    cover followed it.
  - 19:30: brown-grey. After sunset the director's light is the moon, and the sky scattered from it.
  - 23:00: identical to native's: below the night threshold ours hands over to native's night texture.
- **Run 13 (20261107_133212):** a time-lapse of one fixed view, `blinkshots:30:2`. 30 frames over 83 s
  (own_sky_timelapse_frames.jpg; the GIF was sent to the user). The clouds carry steadily along the wind at 13.4 m/s
  and slowly change shape, with no jumps.
  - The user said in a run they "see the sky changing very suddenly like a new picture". That was the pair harness: it
    flips native/ours, jumps the hour, turns the camera and re-renders the probe between shots. Real clouds at 1.5-2 km
    and 12 m/s creep ~0.35 deg/s overhead, barely visible over 10 s.
- **v9 (run 14):** for the evening.
  - Twilight: the sky scatters from the real sun (the director's solar sun, via a 2x1 parameter texture) at a reference
    power of 1000, so twilight is right after the engine's light becomes the moon.
  - Night: day/night blends by the real sun's height (night below ~-9 deg).
  - Clouds: stay lit by the engine's own light (moonlit at night, consistent with their shadows).
  - Cover floor: `sky_own_cover_min` 0.5.

- **Run 14 (20261107_134xxx), v9: a coherent day** (own_sky_v9_day.jpg).
  - 12:00: crisp cumulus.
  - 07:00: a hazy blue morning with thin, warm-lit clouds.
  - 18:30: golden hour, gold-lit cumulus in a blue sky; the green band is gone.
  - 19:30: sunset, a pink-orange horizon under gold-lit clouds, consistent with the engine's warm, low ground light.
  - 20:30: dark twilight with a faint glow (as native's; ours a little greyer).
  - 23:00: deep blue night, as native's.
- **For the user to see it in play (2026-11-07):**
  - The shortcut `Play Sargot (own sky).lnk` (main checkout root) runs `explore.ps1 -New -Start town_V1 -Naval
    -QuickStart -Module CalradiaWorldEngineSky`.
  - The copy's battle_settings.txt has `sky_own=5` (that copy only).
  - Tests on that copy must now set `set=sky_own=0` for native's sky.

Next for the look:
1. Noon: crisper cauliflower detail and darker bases (v8 did much of it).
2. Sunset: undersides lit pink and gold by the horizon (native's deck).
3. Night: the moon and stars blend.

Next for motion:
1. A drift that follows the wind, without jumps (integrate the offset; needs g_time_var's source).
2. Time skips.

Plan (2026-11-06): A first (its RE is offline); B if A's compile path turns out tied to terrain. Done: A works. The four Poly Haven skies (CC0,
downloaded 2026-11-06 with the user's yes, in C:\Users\tjgg2\cwe_asset_sources\polyhaven\hdri) are the reference for
what a real sky looks like at a given sun, and a cloud source for B.

**v1.5.7 (2026-11-14, Native 6af2ff4c):** the pack's skybox use_cubemap + use_360 pixel shader is unchanged (5032:d2dce717a22c94032e035b6903e567c6); the create site matches once, holder +0x1D78 as in 1.5.6. Found offline with scratchpad skyfs/sky157_checks.sh (sky_native_ties.py, skybox_ref.py, sack_find.py, skybox_match.py, compile_check_any.py).

### Load cost and its two fixes (light-4, 2026-11-27, R-121; both switches 0, batch 4)
- **The cost:** probes 20261126_224359 and 20261127_002756 (vc8, hangms:400) showed three frames of about 1-1.7 s on
  every world load. All three fall under the loading screen, which drops as the last compile ends.
  1. CloudNoise.Atlas on the main thread: 650-763 ms.
  2. and 3. The engine compiling cwe_sky.rs main_ps twice, with and without USE_DEPTH_BUFFER_FLIPPING: 1.4-1.7 s each on
     a worker thread, which the main thread waits on.
  The compiles come back on every load because the hook takes our .sacx out of the engine's cache at each world close
  (the 11-12 ruling: nothing of ours is left in the user's game cache).
- **sky_own_shader_cache:** the hook keeps each permutation's DXBC in our own module folder,
  `ShaderCache\cwe_sky_<prefix>_<perm>.dxbc`, and hands that file back as an ID3DBlob (D3DCreateBlob) in place of a
  compile. It never writes to the game's shader cache. The engine still files the blob in its own cache, as it does after
  a compile, and that copy goes at world close as before.
  - The prefix is a hash of cwe_sky.rs plus the PE build stamps of TaleWorlds.Native.dll and d3dcompiler_47.dll, so an
    edited source or a game update compiles afresh. Files under any other prefix are deleted at install.
  - The perm is a hash of every define, the entry, the target and both flags.
  - Rules: SkyShaderCacheRules; tests: SkyShaderCacheRulesTests.
  - Batch 3 proved the hit: 20261127_071234, the second load, took both passes from the cache ("our sky from our module's
    cache ... not compiled" twice, the same bytecode checksum as compiled). The gate's "both passes compiled" text counted
    hand-overs, not compiles; it now says how many came from the cache.
  - **The twin pass:** the engine asks for the environment probe's pass (the main list without USE_DEPTH_BUFFER_FLIPPING)
    6-13 s after the main view's. On the fresh world of 20261127_065429 it came 2.6 s after the gate had let the loading
    screen go, so its 1.4 s compile was a visible 1,595 ms frame (06:47:35). On a cache miss of the main pass the hook
    now compiles the twin too, on the same worker thread under the loading screen, and keeps it, so the engine's own ask
    is a hit. The twin's key follows SkyShaderCacheRules.Twin (tested on the two real lists of 071234).
- **sky_own_noise_file:** the atlas ships as `RuntimeAssets/sky/cwe_cloud_noise.dds` (uncompressed RGBA8, 528 x 528) and
  is read in place of being made. A missing file, or one that is not our layout, makes the atlas as before.
  CloudNoiseFileTests byte-compares the shipped file with CloudNoise.Atlas(). After changing CloudNoise, rewrite the file
  by running that test once with CWE_WRITE_CLOUD_NOISE=1.
