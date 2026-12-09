# Day/night, sun, seasons and weather without stutter (static RE, 2026-10-15)

TaleWorlds.Native.dll v1.5.5, image stamp 0x6ac88eb2. Static analysis only: the game was not launched. Every cost is
marked **measured** (an earlier in-game number, with its source), **static** (read from the code) or **estimate**.

Builds on NATIVE_FINDINGS.md ("Atmosphere, time of day, weather, seasons"), battle_deadlock_notes.md ("Day/night"),
`LivingWorld.cs` (CampaignTicker), `InteriorLighting.cs`, `FloraStream.cs`, tools/design/WISHLIST_WORLD.md and
NATIVE_GROUND_DESIGN.md section 8.

Clock: one campaign day is 48 real minutes, so the sun's hour angle turns 0.125 degrees per real second. A season is 21
days (16.8 real hours) and a year is 84 days.

---

## 0. Summary

**Corrections to earlier notes. Read these first.**
1. **The render copy only happens when the atmosphere version changes.** The live block is `scene+0x33F0..0x3740`, and
   its last field (block+0x350) is the version at `+0x3740`. The copy routine `0x196190` copies that field too, into
   the render copy's `+0x3AA0`. Render setup `0x1B9E60` skips the copy when `[+0x3AA0] == [+0x3740]` (`je` at
   `0x1BA2C1`). battle_deadlock_notes says `+0x3AA0` "is only ever set to -1", so the copy always runs. That is wrong:
   fieldref missed the struct copy. Consequence: after `SetFrameForAtmosphere` with the version restored (today's
   `CampaignTicker` and `InteriorLighting`), the renderer should **not** see the new values until something else bumps
   the version. The `spot_h02/08/17/22` screenshots (13 Oct) do differ in brightness (mean 38, 95, 102, 30), but the
   test path (forced hour, screenshots) may have bumped the version or reloaded. **Spike S0 settles this before
   anything else is built.** Section 1.3 gives the fix: poke `+0x3AA0` so the copy runs without touching the version
   the envmap probe compares.
2. **SetSeason's "parallel pass over every entity" is a pass over terrain layers.** It runs BuildFlora `0x3E8E00` per
   layer. Entity seasonal materials (`mesh_seasonal_material`) are chosen only when an entity initialises (section 5).
3. **`SetRainDensity` can start rain.** It clears dirty bit 4 (`and [+0x3700], ~0x14`). The next render copy then
   runs RecreateWeather `0x1C3440`. What blocked it was the version restore (no copy), not a missing native call
   (section 6).
4. **`SetFrameForAtmosphere` ignores both its `cameraElevation` and `forceLoadTextures` arguments.** Its elevation
   curves read `scene+0x708` x 1/314 (static, `0x62C63C`). `DayNightEyeHeight = 30` does nothing.
5. **The world has one global envmap probe**, `envmap_prop` (ReflectionCapturer, IsGlobal) at (276.5, 262.6, 9.4),
   in the south-west corner. On each refresh it renders six faces of the whole 52 km world, with a **50,000 m far
   plane** (`0x380BFC`). That is the ~270 ms.

**Cheap and live (per frame or a few Hz):**
- sun direction, colour and intensity;
- sky brightness, fog, ambient;
- exposure, middle grey, bloom;
- winter (snow-cover) factor, dryness;
- rain and snow density;
- colour-grade blend;
- shadow cascade radius;
- wind;
- point-light visibility.

All of these are block writes. They are free on the CPU (microseconds) and show once the render copy runs.

**Expensive, and how to hide each:**

| Cost | Size | How to hide it |
|---|---|---|
| Envmap/IBL refresh | measured ~270 ms over two frames | Patch the far plane, move the probe to the player, refresh only at dawn/dusk or hidden moments; or turn it off and use sky-only reflections |
| Native re-season | estimate 3-8 s | Only during a rest, sleep, time skip or load, behind a fade. The flora re-chunk alone is measured at 2-3 s |
| Weather object rebuild | estimate 1-10 ms | Fine live; pre-warm once on the load screen |
| First use of a texture (skybox, colour grade, winter flora meshes and textures) | estimate 5-50 ms each | Pre-warm on the load screen or during the rest |
| Terrain shader compile on re-season | unknown, possibly seconds the first time | Cached on disk after that; warm all four seasons once per install |

**Design:** a `WorldClock` (pure maths) and an `AtmosphereDirector` that owns the live atmosphere block.
- Each frame: the solar model's sun, curves sampled at a "light-level hour", our night darkening.
- Then: version put back, the render copy forced through `+0x3AA0`, and the dirty bits masked so that only the cheap
  recomputes run.
- Medium work is time-sliced at 2-10 Hz.
- Heavy work runs only at hidden transitions.

Budget: under 0.2 ms CPU per frame expected (0.5 ms cap); no frame over 50 ms outside fades.

**Spikes needed first (next game turn):**
- **S0:** render-copy semantics and the forced copy;
- **S1:** solar sun, the shadows agree, the sky glow agrees;
- **S2:** envmap refresh cost with the far-plane patch and the probe moved;
- **S3:** static shadows with a moving sun;
- **S4:** season switch timing (split path and native SetSeason);
- **S5:** weather start and stop;
- then the 24-hour time-lapse soak.

Section 8 has the details.

---

## 1. How the engine does it (corrected model)

### 1.1 Live block, version, render copy, dirty bits

| What | Where | Notes |
|---|---|---|
| Live atmosphere block | `scene+0x33F0`, 0x350 bytes | Same order as the atmosphere XML values; every `Scene.Set*` writes here |
| Version | `+0x3740` (block+0x350) | Each setter does `inc`; it is also the last field the copy copies |
| Live dirty flags | `+0x3700` (block+0x310) | Setters **clear** bits; nothing in the engine sets them again in the live block |
| Render copy | `+0x3750` (copy of the block) | Made by `0x196190` in render setup `0x1B9E60`, **only if** `[+0x3AA0] != [+0x3740]` |
| Copy version | `+0x3AA0` (copy+0x350) | -1 at scene creation (`0x19F726`, `0x1AF7BA`), so the first frame always copies |
| Copy flags | `+0x3A60` (copy+0x310) | Read by `0x1C35A0` right after the copy; that function sets bits in the copy as it finishes work |

After the copy, `0x1C35A0` runs the work for each dirty bit that is clear in the copy:

| Bit | Cleared by (live) | Work on the next copy (static) | Cost |
|---|---|---|---|
| 0 (0x01) | first curve, SetSkyBrightness, SetSkyRotation, SetSunSize | `0x1C1130`: sun/sky parameters (reads north angle) | estimate under 20 µs |
| 1 (0x02) | SetSunAngleAltitude, SetSun, SetSkyRotation, sun curves, lightning | `0x14C000` sun direction into `+0x425C`, then `0x1A1640` | static: three sincos, under 5 µs |
| 2 (0x04) | almost every setter (fog, sun, exposure, colour grade, SetFrameForAtmosphere) | sun-light-on flag `+0x4258`, `+0x4254` | about 1 µs |
| 3 (0x08) | 4 curves in `0x421330` (skybox texture/rotation) | `0x1C13C0`: **skybox entity and material rebuild** (`"__skybox__"`), then `0x1A1640` | estimate 0.05-0.3 ms, plus a texture load the first time a skybox is used |
| 4 (0x10) | SetRainDensity, SetForcedSnow, SetSeason (when changed), **Mission init `0x5AD81D`** | **RecreateWeather `0x1C3440`**: destroy and recreate the rain or snow object | estimate 1-10 ms (prefabs, sound) |

Consequence for our mission: Mission init clears bit 4 (`and [+0x3700], 0xFFFFFFEB`, when `PlayingInCampaignMode`).
From then on, **every** render copy recreates the weather object, and every copy after a curve evaluation rebuilds
the skybox.
- Native battles barely notice: their version never changes after load, so the copy happens once.
- The campaign map copies every frame, but its weather bit is never cleared there.
- **The director must own the live flags**: set the bits it does not want redone (`[+0x3700] |= mask`) before each
  copy (section 7).

### 1.2 Environment map (IBL and reflections): what triggers the ~270 ms

- Probe loop `0x37E290`, at `0x37F195`. When a probe has finished (state `[probe+0x4C] == 0x18`) and
  `[probe+0x130] != live version [+0x3740]`, it restarts at state 0 (only if byte `+0x36F9` is set, see below).
  - The probe compares the **live** version, not the copy version.
  - So restoring the live version prevents the refresh even when the copy is forced through `+0x3AA0`.
- Step function `0x382540`: a 25-state machine (0..0x18).
  - Sky-scatter cube faces: `0x37FDA0`, "scatter environment reflection X+...", six jobs counted with `lock xadd` at
    `+0x16A60`.
  - Then scene faces: `0x380560`, "environment reflection X+...", called twice, at `0x382E4E` and `0x3831D2`.
  - Then prefilter into `envmap_16f_1` / `envmap_16f_2`.
  - Then spherical harmonics: `0x385A40`, "calculate_sh_of_cubemap" (it calls `0x14C000` for the sun).
  - Then the blended envmap: `0x383740`, "blended_envmap_16f_2", `rglRender_context::handle_blended_envmap`. The
    new envmap is blended in rather than popped.
- **Far plane:** each scene face is rendered by `0x2AF340(camera, face, pos, far, ...)`.
  - The far value is a `movss xmm1,[rip+...]` at **`0x380BFC`** (`F3 0F 10 0D 8C D7 7A 00` → 50,000.0 at `0xB2E390`).
  - The other branch uses 1,000.0 (`0x380DE8` → `0xB2E2F4`).
  - Pointing `0x380BFC`'s displacement at `0xB2E2F4` (new disp32 `0x007AD6F0`), or at a cave constant of 1,500-3,000
    m, cuts the refresh to roughly the cost of the scene within that radius.
- **Probe position:** `envmap_prop` sits at the world's south-west corner (`cwe_naval_full/scene.xscene`, tag
  `envmap_probe`).
  - Its reflections show that corner.
  - Moving it to the player before a refresh (`SetGlobalFrame` on the tagged entity) makes them local.
  - Whether the probe re-reads its frame on each refresh is spike S2.
- **Render-envmap flag:** byte `+0x36F9` (block+0x309) is gated in four places (`0x37F1A3`, `0x3825BC`, `0x382629`,
  `0x38265C`). The atmosphere has `do_not_render_envmap` (false in `cwe_naval_full/atmosphere.xml`).
  - Best reading: `+0x36F9` = render envmap = NOT do_not_render_envmap.
  - With it set to 0, version changes never restart the probe, and the step function drops the probe's render
    (`0x382665..0x3826A9`).
  - That would leave sky-only reflections, the way the map seems to work. **Unverified (S2).**
- Byte `+0x2B18`: skip one envmap step (it is cleared after one skip, `0x3825EC`). This is the native "not this
  frame".

### 1.3 The forced copy (fixes correction 1)

Per frame, after all block writes:
1. Put back the live version: `[+0x3740] = v0`. The envmap does not refresh.
2. `[+0x3A60]`-to-be: set the live flag bits we do not want redone (`[+0x3700] |= keep`; normally 0x18 = skybox and
   weather).
3. Write `[+0x3AA0] = -1`. That is the engine's own "dirty" value, and render setup copies on its next pass.

Cost: one 0x354-byte copy plus a few string assigns in `0x196190`. Static estimate: under 10 µs.

Risk: low. These are main-thread writes of fields the engine itself writes from the main thread. The render thread
reads the copy only after render setup.

If S0 shows the copy already happens every frame (meaning something else bumps the version), the poke is harmless.

### 1.4 How native missions and the campaign map interpolate

- **Native missions** sample once:
  - Mission init `0x5ACBB0` installs `0x5AE520` (AtmosphereOnCampaign plus its `InterpolatedAtmosphereName`) or
    `0x5AE830`.
  - Both call ApplyAtmosphere `0x1A19E0` with the season.
  - The interpolated atmosphere is evaluated at the record's hour and dropped.
- **Campaign map:**
  - `MapScreen.TickVisuals` (SandBox.View) sets `MapScene.TimeOfDay = CampaignTime.Now.CurrentHourInDay`, then
    `MBMapScene.SetSeasonTimeFactor(GetSeasonTimeFactorOfCampaignTime(...))` (`+0x3430`), then `MBMapScene.TickVisuals`.
  - The scene script `MapColorGradeManager` (TaleWorlds.MountAndBlade.View) runs each frame (`OnTick`):
    - `MBMapScene.SetFrameForAtmosphere(scene, TimeOfDay*10, camera z, false)`;
    - `MBMapScene.SetTerrainDynamicParams((lerp(0.55,-0.1,seasonFactor), 0.65, 0))` (map-terrain snow; map only);
    - `ApplyColorGrade`: a 512x512 grid of colour-grade ids under the camera; `worldmap_colorgrade_night` from 22:00 to
      02:00; a rain grade below 50 m. Each change is faded with `Scene.SetColorGradeBlend(a, b, alpha)` over 1 s.
  - The map also calls `DisableStaticShadows(true)` at load (`SandBox/MapScene.Load`). Its sun moves every frame.
- **Interpolated atmosphere internals:**
  - `MBMapScene.LoadAtmosphereData` `0x62B830` allocates `rglInterpolated_atmosphere` (0xEA0 bytes, ctor `0x41FB40`)
    at `+0x3748`.
  - It loads the hard-coded "campaign_map" through `0x424680`. The name is a `lea r8,[rip+X]` at **`0x62B8D1`**
    (`4C 8D 05 B8 8E 4F 00`, string `0xB24790`).
  - The loader tries `"Atmospheres/Interpolated/" + name + ".xml"` first, then
    `"$BASE/Modules/Native/Atmospheres/Interpolated/"`.
  - `SetFrameForAtmosphere` `0x62C510`:
    - stores the frame (`interp+0xE1C`) and TOD (`+0x341C` = frame x 0.1);
    - evaluates 40 curves into the live block (`0x421330`; each `inc`s the version and clears a dirty bit; 24 small
      heap allocations for names);
    - blends the precomputed scattermaps (`0x423F00` → `0x383740`, "blended_scattermap_16f_2"). The curve
      `Misc#envmap_positions` indexes 24 slots across the twilight band, 0-2.3 h and 21.7-24 h;
    - sets the FMOD "Daytime" parameter;
    - applies the elevation modifiers from `scene+0x708`.
  - A debug global float at `0xD066A8` (-1) overrides the hour when it is 0 or more.
  - **The null dereference**: `+0x3748` is read without a check. `LivingWorld` already calls `LoadAtmosphereData`
    first, which is the safe equivalent. Also guard with `ReadIntPtr(scene+0x3748) != 0` (1 µs).
  - Static cost of one call: estimate 30-80 µs CPU, plus a small GPU blend.

### 1.5 What the campaign_map curves say (Modules/Native/Atmospheres/Interpolated/campaign_map.xml)

| Curve | Value |
|---|---|
| `Sun#sun_altitude` | 0 at 02:00 → 90 at 12:00 → 0 at 22:00; at night 0 → 89 → 0 (the moon) |
| `Sun#sun_angle` | 55 in the morning, -55 in the afternoon |
| `Sky#sun_rotation` | 90 in the morning, 270 in the afternoon |

With the formula in 2.3, that is an **equinox sun at latitude 55 N all year**:
- it rises due east at 02:00;
- it culminates due south at 35 degrees at 12:00;
- it sets due west at 22:00.

The main map scenes (SandBox and NavalDLC `Main_map`) have `north_angle` 0, so the campaign map's own sun already
treats map +Y as north.

Other curves:
- `Sun#sun_intesity`: 8200 at noon, 10 at 02:00 and 22:00, 1-2 at night.
- `Sky#sky_brightness`: 659 at noon, 0.5 at midnight.
- `Postfx#min/max/target_exposure` at night: -6, -1, -3, with `middle_grey` 0.2. Eye adaptation lifts the night, which
  is why native night reads bright.
- `Sky#skybox_texture` switches at 3, 4, 5, 6, 6.9, 8, 10, 11, 13, 14, 16, 17.1, 18, 19, 20 and 21 h. Each one is
  a bit-3 skybox rebuild, and a texture load the first time.
- `Postfx#colorgrade_texture` switches 19 ↔ 36 at 02:00 and 22:00.

---

## 2. The sun (first-class requirement: the player finds north by it)

### 2.1 World north

- **North is world +Y.**
  - `LivingWorld.MapToScene` is `scene = map x 50 - (cx0, cy0)`: no rotation, no mirror.
  - `tools/world/map_prototype/calradia_travellers_map.json` and `calradia_map_prototype.json`: `north_up: true`,
    `py = map_rect.y + (1 - y/world) x h`. Image up is world +Y, which is "Septentrio" in `traveller.py`.
  - `render_map.py`: "x east, y north".
- **East is +X, up is +Z** (right-handed: east x north = up).
- The scene's `north_angle` (xscene `environment_properties`, read into `scene+0x43C8`, getter `GetNorthAngle`
  `0x4C8E60`) is **0.000** in `cwe_naval_full`.
- The engine's sun azimuth (section 2.3) is a **compass bearing measured clockwise from +Y**. No offset is needed.
- Native uses the same convention for map patches (`Mission.GetPatchSceneEncounterDirection` rotates by
  `GetNorthRotation`).

### 2.2 Solar model (WorldClock)

- Inputs:
  - hour `h` = `CampaignTime.Now.ToHours % 24`;
  - year progress `y` = `ToSeasons % 4`: 0 = start of spring, 1 summer, 2 autumn, 3 winter;
  - latitude `phi`.
- Seasons are treated as meteorological, so the solstices fall in mid-season:
  - **declination** `delta = 23.44 deg x sin(2 pi (y - 0.5) / 4)`;
  - equinoxes at y = 0.5 (mid-spring) and 2.5 (mid-autumn);
  - summer solstice at 1.5, winter solstice at 3.5. This lines up with native snow and dryness, which peak
    mid-winter and mid-summer.
- Hour angle `H = 15 deg x (h - 12)`. Solar noon is 12:00; there is no equation of time.
- Sun vector `s` = (E, N, U):
  - `U = sin phi sin delta + cos phi cos delta cos H`
  - `E = -cos delta sin H`
  - `N = cos phi sin delta - sin phi cos delta cos H`
- **Latitude: 46 N** (default; a constant in `world_settings`).
  - Calradia reads as Mediterranean / Black Sea / Balkan, with War Sails' Nord coasts in the north.
  - 46 N gives long summer evenings and short, low winter days without polar extremes.
  - Option, flavour only: vary latitude with world Y, 40 N at the south edge to 56 N at the north edge, so Nord's
    winters are darker. It only changes the sun.

Results (computed):

| Latitude | Date | Day length (real min) | Sunrise | Noon elevation | Sunrise bearing |
|---|---|---|---|---|---|
| 46 N | summer solstice | 15.6 h (31 min) | 04:13 | 67.4 | 55 (NE) |
| 46 N | equinox | 12.0 h (24 min) | 06:00 | 44.0 | 90 (E) |
| 46 N | winter solstice | 8.4 h (17 min) | 07:46 | 20.6 | 125 (SE) |
| 40 N / 56 N | winter solstice | 9.2 / 6.7 h | 07:25 / 08:40 | 26.6 / 10.6 | 121 / 135 |

The noon sun is always due south (phi > 23.44). It rises east of north-east in summer and south-east in winter.

### 2.3 Driving the engine sun

- **Engine formula** (static, `0x14C000`, used for the render sun `+0x425C`, by `GetSunDirection` `0x4C8E10` and by
  the SH pass).
  - Inputs:
    - `alt` = block+0x9C (`+0x348C`);
    - `ang` = block+0xA0 (`+0x3490`);
    - `rot` = block+0xAC (`+0x349C`, the `Sky#sun_rotation` field);
    - north `N0` = `+0x43C8`;
    - `theta = rot + N0`.
  - Vector toward the sun:
    - `s_x = sin(alt) sin(ang) cos(theta) + cos(alt) sin(theta)`
    - `s_y = -sin(alt) sin(ang) sin(theta) + cos(alt) cos(theta)`
    - `s_z = sin(alt) cos(ang)`
  - The stored `+0x425C` is `-s`, the direction light travels.
  - So `alt` is the position along a great-circle arc that starts at the horizon point with bearing `theta`. `ang`
    tilts the arc away from the zenith. `alt` is not elevation.
- **Inverse** (with `N0 = 0`, following the curves' 90/270 convention so that `alt` stays at 90 or less):
  - if `E >= 0`: `rot = 90`, `alt = acos(E)`, `ang = atan2(-N, U)`;
  - else: `rot = 270`, `alt = acos(-E)`, `ang = atan2(N, U)`.
  - This represents any direction exactly, including below the horizon (`|ang| > 90`) and the moon.
  - At solar noon the fields flip, but the vector is continuous; the native curve flips at 12:00 too.
- **Sky rotation:**
  - `SetSkyRotation` (`0x4C24F0`) writes `+0x349C` (the sun's `rot`) and `+0x3704`, and clears bits 0-2.
  - It must **not** be used to spin the sky: it moves the sun's basis.
  - The skybox's own rotation is block+0xB0 (`+0x34A0`) plus block+0x314 (`+0x3704`) (best reading of `0x421330`'s
    stores).
- **How to write it each update:**
  1. Write `+0x348C/+0x3490/+0x349C` directly, or call `Scene.SetSunAngleAltitude(ang, alt)` (`0x4C25E0`, which clears
     bits 1 and 2) and write rot.
  2. Clear live bit 1.
  3. Restore the version.
  4. Force the copy (1.3).
  - The disc (the skybox sun from the direction), the shadows (`+0x425C`), the SH ambient on the next refresh, and
    `GetSunDirection` then all agree, because they all come from the same three fields.
  - Changing the sun this way **does not** touch the envmap: the live version stays put.
  - Cost: three float writes, two flag ops and one copy, under 10 µs (static).
- **Do not use `SetSunDirection` (`0x4C2710`).**
  - It writes `+0x425C` directly with no version bump, which looks attractive.
  - But any copy with bit 1 clear recomputes `+0x425C` from the fields and overwrites it, and `GetSunDirection` and
    the SH pass would disagree.
  - Keep it as a fallback only.
- **Sky gradient agreement:**
  - The sky glow comes from scattermaps the interpolated atmosphere blends (`0x423F00`), keyed by curve frame. Their
    sun follows campaign_map's equinox E-S-W path.
  - Driving the curves at a light-level hour (2.5) keeps the brightness and colour right. The glow's azimuth can be off
    by up to ~35 degrees at a summer sunrise (true NE, glow E).
  - Fixes:
    - (a) our own interpolated XML whose sun curves follow the season, swapped at season changes;
    - (b) the time-sliced envmap refresh, which re-renders the scatter cube (`0x37FDA0`) for the true sun. Its scene
      faces are the expensive part, not the sky faces.
  - S1 decides whether the mismatch is visible.

### 2.4 Shadows

- Cascaded sun shadows are rendered every frame from `+0x425C`.
  - A slowly rotating light makes the shadow texels swim on edges: the light-space grid rotates a little every frame.
  - **Quantise** the direction to 0.05 degree steps, about 2.5 updates per real second at our pace.
  - Between steps shadows are rock-still. Each step moves a shadow 20 m away by ~1.7 cm, under a near-cascade texel.
  - Tunable from 0.02 to 0.2 degrees. S1 checks shimmer at several values.
- **Static shadows:** `scene+0x2BA0` (DisableStaticShadows `0x4C8C80`).
  - The terrain keeps a baked shadow texture (`terrain+0x168`, render setup `0x1BA5F0`).
  - The campaign map turns it off because its sun moves.
  - Mission init turns it off only for `DoNotUseLoadingScreen` (record+0x430 → `0x5AD738`).
  - With a moving sun, a baked terrain shadow from the load-time sun would be wrong. Call
    `Mission.Scene.DisableStaticShadows(true)` at mission start, before the first frame.
  - Expected GPU cost: +0.5-2 ms (estimate), because static casters move into the dynamic cascades. **S3 measures it**
    against a refresh-at-pauses alternative.
- `Scene.SetDynamicShadowmapCascadesRadiusMultiplier` (`0x4C24C0`, `+0x2AA4`, no version bump) is live.
  - Widen it slightly at low sun (long shadows), e.g. 1.0 at noon to 1.3 at 10 degrees elevation.
  - Fade shadow opacity below ~3 degrees elevation (curve `Sun#sun_shadow_opacity`, block field) to hide grazing-angle
    acne.

### 2.5 Light-level hour: colours follow the real sun, not the clock

- Sample the curves at the campaign_map hour whose sun has the **same elevation** as ours.
  - campaign_map's elevation is `e(h) = asin(sin(alt_curve(h)) x cos 55)`, at most 35 degrees at 12:00.
  - Map our elevation onto morning or afternoon hours, and clamp to 12:00 above 35 degrees.
  - Twilight and night (our elevation from -18 to 0 degrees) map to 21.8-24 h and 0-2.2 h of the curve.
- Then overwrite the sun fields with the solar vector.
- Dawn colours, exposure, sky brightness, "Daytime" ambience and the twilight scattermaps then arrive at 04:13 in
  summer and 07:46 in winter, not at the fixed 02:00 and 22:00.
- Cost: one table lookup.
- The shared gameplay "dark" flag (WISHLIST decision D1) should come from the same elevation (e.g. below -6 degrees,
  civil twilight). Native gameplay night is still 22:00-02:00 (`DefaultCampaignTimeModel`). Changing that is D1's
  call, not this document's.

### 2.6 Night orientation: moon and stars

- **No star field in the engine.**
  - The DLL strings have no star or moon sky objects, only `lens_flare_star_texture`.
  - Night is a skybox texture (curve index 73) plus the sun light with a moon texture (`Sun#sun_texture_name` 0/1 in
    the battle curves).
- **Moon (cheap, native):** after sunset, point the same directional light at the moon.
  - Phase cycle 28 days (3 per 84-day year).
  - Moon hour angle = sun's + phase x 360 degrees (it transits 0.86 h later each day).
  - Declination ~ `23.44 sin(lambda_sun + phase x 2 pi)` (a full moon rides high in winter).
  - Intensity = curve night intensity x illuminated fraction (new moon ≈ 0). Use the moon texture.
  - The moon rises in the east, crosses the south and sets in the west, so it orients the player like the sun.
  - Limit: one directional light, so the moon only lights the scene while the sun is below about -6 degrees. A
    daytime moon is not possible without a mesh.
- **Pole star (cheap, needs one small asset):**
  - A single star sprite (a billboard mesh with an unlit additive material) kept 5 km from the camera at bearing 0
    degrees and elevation `phi` (46 degrees). Set its frame every few frames; cost ~1 µs.
  - It does not move, which is what the traveller's map promises ("the star that does not move").
  - Fog must not hide it: use a material with fog off, or put it inside the skybox distance (6,000 m in
    `atmosphere.xml`). Check visually in S1.
- **Star wheel (optional, risky):**
  - A star-dome mesh (an inward sphere with a star texture) rotated about the polar axis, tilted `phi` from the zenith
    toward north, at 360 degrees per 47.87 real minutes (the sidereal day).
  - The skybox can only spin about the vertical, so it cannot do this.
  - Needs an asset and a sky-depth material. Verdict: after the pole star, if the night sky looks empty.
  - First check in S1 whether skybox 73 already shows stars.

### 2.7 Is the motion visible and smooth?

- 0.125 degrees per real second: 7.5 degrees (~15 sun diameters) a minute.
  - A shadow at dawn visibly turns within a minute.
  - Over 30 s of standing still it is noticeable but not distracting.
- The day lasts 17-31 real minutes depending on season (24 at the equinox), not the 30-40 assumed.
- 0.05-degree steps every ~0.4 s are below perception for the disc. Shadows step 1-2 cm, invisible at gameplay
  distances (S1).
- Curve sampling at 4 Hz is smooth: 0.008 game hours per step.

### 2.8 Agreement with the maps and the compass

- `traveller.py` furniture puts the full sun at Meridies (south, noon), the rising sun at Oriens (east), the setting
  sun at Occidens (west), and the pole star at Septentrio, labelled "the star that does not move". The model matches:
  noon is always due south, sunrise and sunset are east and west at the equinoxes and swing to NE/NW in summer and
  SE/SW in winter.
- A compass item points along world +Y; `render_map.py`'s compass already does.
- If map labels say "where it rises", keep them east-ish; do not promise due east outside the equinoxes.

---

## 3. Day/night quality: what is needed beyond the sun

| Element | Lever (native / managed) | Cost | Verdict |
|---|---|---|---|
| Sun intensity and colour | curves `Sun#sun_intesity`, colour via `SetSun(color, alt, ang, int)` `0x4C2570`; or write the block | µs | Curves at the light-level hour, x a weather factor |
| Ambient | `SetFogAmbientColor` `0x4C2460`, `Sun#minimum_ambient`, `SetEnvironmentMultiplier` (IBL scale) | µs | Live. Night ambient is a darkening knob (2.5, 3.1) |
| Fog colour and density | `SetFog` `0x4C23C0`, `SetFogAdvanced` `0x4C2410`, curves | µs | Live. Weather and valley fog (section 6) multiply on top |
| Sky brightness and gradient | `Sky#sky_brightness`, `SetSkyBrightness` `0x4C2520`, scattermap blend `0x423F00` | 30-80 µs per `SetFrameForAtmosphere` | Sample at 4 Hz |
| Envmap and SH ambient | probe state machine (1.2) | **measured ~270 ms** per refresh as built | Refresh only when hidden (dawn, dusk, door, menu, rest), with the far-plane patch and the probe at the player. Between refreshes scale it with `SetEnvironmentMultiplier(true, k(elevation))` so night reflections are not daylit |
| Precomputed probes | scatter cube: 24 twilight slots, native (`Misc#envmap_positions`) | GPU blend | Already used. Scene-geometry probes cannot be precomputed per hour (one probe, one double buffer) |
| Exposure and tonemapping | `SetMin/Max/TargetExposure` `0x4C2AF0/B10/B30`, `SetMiddleGray` `0x4C2B50`, bloom `0x4C2B70/B90` | µs | Night: cap `max_exposure` (e.g. -3.5 instead of -1), `middle_grey` 0.08-0.1, so eye adaptation cannot lift the night to dusk |
| Colour grade | `SetColorGradeBlend(a, b, alpha)` `0x4C4FB0` (two texture lookups by name, version +2), `SetSceneColorGrade` | ~10-20 µs per call | Blend day ↔ dusk ↔ night grades over ~1 real minute at 4 Hz. Pre-warm the textures |
| Night darkness | sky brightness 0.05-0.2, sun (moon) intensity x phase, minimum ambient 0.03-0.1, exposure cap | µs | Post-modulate the curve outputs in C# (no file, no patch). Later, our own `cwe_open_world.xml` through the name patch at `0x62B8D1` (only if the first loader path takes module files: S1) |
| Stars and moon | 2.6 | µs | Moon via the sun light; pole-star sprite |
| Local lights | `Light.SetVisibility`, child `SetVisibilityExcludeParents` (what `LightCycle.SetVisibility` does), `Light.ShadowEnabled`, `SetShadowType` | ~2-5 µs per toggle (managed → native) | See below |
| Interiors | `InteriorLighting` snapshot/restore of the block | measured 0.02-1.6 ms apply, 0-0.15 ms restore | The director pauses while indoors and rewrites the current hour on exit. **InteriorLighting also restores the version, so it too needs the forced copy (correction 1)** |

**Local lights.**
- Native `torch_wall_a` (`Native/Prefabs/lighting.xml`): a point light with intensity 120, radius 8 m, flicker
  0.3/0.6, static shadow (`shadow="1"`, `shadow_radius` 4), a particle fire, and `LightCycle`.
- Of the 52 lights in `lighting.xml`: 28 static shadow, 4 dynamic, 20 none.
- Lighting is tiled (`point_light_tiles`).
- An unshadowed small point light: estimate 0.01-0.03 ms GPU.
- A static-shadow cube for each newly shown light: estimate 0.1-0.5 ms once.
- Fire particles: estimate 0.01-0.05 ms each.
- **The once-at-load problem:** `LightCycle.OnInit` deletes the children and the script when unlit (time of day
  06:00-20:00 and not indoor). Fix it as `InteriorLighting.PatchLightCycle` does: the prefix sets `alwaysBurn` for
  every streamed piece, not only indoor ones.
- Then a `LightSwitcher` indexes each light and its fire children per streamed settlement.
  - It toggles them at dusk and dawn by the elevation flag, nearest first, 16 a frame.
  - It keeps at most **48 lit point lights** within ~120 m. Only the 8 nearest keep shadows; the rest get
    `ShadowEnabled=false`.
  - It keeps at most ~150 visible fire particle systems. Beyond those, lights are hidden.
  - Visibility toggles do not touch the atmosphere version.
  - `torch_wall_a_cycleoff` (3,450 in the world, WISHLIST) stays dark. Window glows follow the same scheme where they
    are `LightCycle` children.
- Budget: ≤0.05 ms CPU per frame (time-sliced), ≤1.5 ms GPU at a lit town gate (estimate; S6).

---

## 4. Stutter sources, and how to avoid each

| Source | Trigger | Cost | Amortise over frames? | Pre-warm on load screen? | Hide in rest/wait? | Plan |
|---|---|---|---|---|---|---|
| Envmap refresh (scene faces x6, prefilter, SH) | live version ≠ probe version, with `+0x36F9` set | **measured ~270 ms over two frames** | Not without a state-machine patch: faces are six parallel jobs in one step. Far-plane patch `0x380BFC` (50 km → 1-3 km) should cut it to tens of ms (S2) | Yes: one refresh at load is free | Yes | Version restored every frame. Deliberate refresh by letting one bump through, at: dawn and dusk (elevation crossing +5 and -5 degrees), a door transition, menus and conversations, rests. Probe moved to the player first |
| Sky scatter cube | part of the refresh | small (sky only) | Yes, natively (state machine) | Native 24-slot twilight set | n/a | Free with the scattermap blend |
| Skybox rebuild (bit 3) | `Sky#skybox_texture` keyframe crossed | estimate 0.05-0.3 ms, plus a texture load (5-40 ms) the first time | n/a | **Yes**: during the load screen, step `SetFrameForAtmosphere` through the 16 keyframe hours with forced copies, so every skybox texture pages in | — | The director clears bit 3 only on the frame a keyframe is crossed |
| Colour-grade textures | first `SetColorGradeBlend` with a new name | estimate 5-30 ms | — | **Yes**: `Texture.GetFromResource(name).PreloadTexture(false)` + `SetTextureAsAlwaysValid()` for the 3-6 grades in use | — | Pre-warm |
| Shader recompile on atmosphere change | none found: atmosphere setters only write constants | — | — | — | — | Not a risk for day/night |
| Terrain shader compile on season change | terrain season virtual `0x427090` → `0x450EC0` → `0x4538C0` (GenerateTerrainShaderHeaders / CompileTerrainShaders, gated by global `0xD9A110`) | **unknown**. A whole-map compile at load is measured at minutes for 14 M trees; per-season cost unmeasured | No | **Offline**: one warm run per season fills `C:\ProgramData\Mount and Blade II Bannerlord\Shaders\` / `SceneObj/cwe_naval_full/ShaderCache` | Yes | Our winter used-masks equal summer's on all 256 nodes, so permutations may be identical. S4 measures |
| Seasonal texture streaming | winter or autumn layer textures, winter flora meshes | estimate 5-50 ms per texture or mesh on first sight | Partly (preload a few per frame) | Not at load (season unknown until later) | **Yes**: preload during the rest that switches the season (`MetaMesh.PreloadForRendering`, `Texture.PreloadTexture`) | Preload behind the rest's fade |
| Flora regeneration | season switch | near tier **measured 28-76 ms over 3-7 frames** (FloraStream); `0x3E49A0` re-chunk of every manager **measured 2-3 s**; far trees estimate 0.5-3 s | Near tier yes (existing 6 ms budget); far trees per record only | — | Far trees: yes | 5.4 |
| Shadow cascade rebuild | moving sun | none extra: cascades are per frame anyway | — | — | — | Quantised steps. Static shadows off (S3) |
| Weather object rebuild | bit 4 clear on a copy | estimate 1-10 ms (prefabs, sounds) | — | **Yes**: create rain once in the load screen (prefab and particle textures page in), then clear | Optional | Section 6 |
| Lights first shown | static shadow cube render, particle textures | estimate 0.1-0.5 ms each | Yes (16 a frame) | Particle textures yes | — | `LightSwitcher` |

---

## 5. Seasons

### 5.1 What changes natively

- **Season field `+0x342C`** (native order 0 summer, 1 autumn, 2 winter, 3 spring; managed → native through table
  `0xB2E810` = {3,0,1,2}).
- **Quirk:** in winter with clear weather, `GetAtmosphereModel` reports *autumn* for the first half and *spring* for
  the second (`GetSeasonRainAndSnowDataForOpeningMission`). Native missions look wintery only while it snows. Our
  world should decide winter from snow history, not the instant weather event.
- **Terrain layers.** Each layer has summer, fall, winter and spring entries (textures, flags, flora meshes) and
  per-node `layer_is_used_mask_<season>`. In `cwe_naval_full`, read from scene.xscene:
  - winter textures: only `ng_earth_steppe` → `snow_b_d` and `ng_forest_floor` → `snow`;
  - autumn textures: `ng_settlement`, `ng_forest_floor`, `ng_meadow_grass`;
  - the other entries inherit summer;
  - winter used-masks equal summer's on all 256 nodes.
  - So most of the winter look comes from the **winter time factor** (snow-cover shader) and the flora.
- **Flora.** `flora_kinds.xml` (Native) has 355 kinds, each with `seasonal_kind` summer, fall, winter and spring.
  - 192 change mesh in winter, e.g. `tree_high_summer` → `tree_high_winter` (leafless), `tree_acacia_*_winter`,
    `tree_olive_winter`, grass → dry plants, `wheats_green` → `flora_snow_a`.
  - Tree kinds have `generate_billboard_atlas`, so far billboards are per seasonal mesh.
- **Entity seasonal materials.** Native script `mesh_seasonal_material` (vtable `0xB09D30`; `FallMaterial`,
  `WinterMaterial`, `SpringMaterial`) picks its material from `+0x342C` when it initialises (`0x3B7200`). A live
  SetSeason does not revisit it; pieces streamed in afterwards pick up the new season. `not_affected_by_season` opts
  out.
- **Snow cover:** `SetWinterTimeFactor` `0x4C2360` (`+0x3420`, value only) and `SetDrynessFactor` `0x4C2380`
  (`+0x3424`). Native model: winter factor `SplitLerp(0, 0.75, 0, ...)` over winter, peak 0.75; dryness rises through
  summer, stays at 1 in autumn, falls through winter. Live and cheap.
- **Vista textures:** `vista_diffuse_winter_name` (outer meshes; probably at load only).
- **Water freezing:** no native support found (no freeze or ice strings beyond animation). Out of scope.
- **Atmosphere presets per season:** native picks interpolated `semi_snowy` or `dense_snowy` in winter; otherwise
  `semicloudy_<culture>`, `wet`, `semi_rainy` or `dense_rainy`. Our director applies these as modifiers (fog, sky,
  exposure, colour grade) over the base curves, rather than reloading the interpolated object.

### 5.2 SetSeason `0x1C2830`: what it really does (static)

```
SetSeason(scene, s):
  changed = (+0x342C != s); if changed: clear bit 4 of +0x3700        // weather recreate (snow vs rain)
  inc version; +0x342C = s
  terrain = [scene+0x994F0]; terrain->vfunc[+0x20]()                   // 0x427090, ALWAYS (even if unchanged)
  if !changed: return
  flora = [scene+0x710] (created if null: 0x3E3380)
  if flora+0x2328 job: wait (0x44DD0)
  0x3E49A0(flora)                       // re-chunk EVERY flora manager: measured 2-3 s on the whole map
  parallel_for(layers = (+0x99498 - +0x99490)/8, grain 16):
      BuildFlora 0x3E8E00(flora, terrain, layer, allSeasons=false)
        -> 0x3EF310 drop the layer's tree groups (flora+0x88)
        -> 0x3E87F0 gather the season's records, parallel build (job 0x3F0AE0 -> per-record 0x3E6950)
  0x3E8950(flora, terrain, s, byte +0x2C4C)   // tree groups 0x3EEC70 / 0x3EEED0 / 0x3EF700 (proximity pass)
  inc [scene+0x2B9C]                     // flora generation counter
```

Terrain season virtual `0x427090` (terrain vtable `0xB10710`):
- `0x4285A0`: per-layer seasonal material objects, 0x158 bytes each;
- `0x441AA0` for each terrain node;
- `0x450EC0`: terrain mesh-blend setup, with **terrain shader header generation and compile** (`0x4538C0`, disk
  cache);
- `0x455650` (`terrain_mesh_blend_layer_indices`, parallel) or `0x455430`.

Cost estimate in our world, with FloraStream's patches active:

| Part | Cost |
|---|---|
| `0x3E49A0` | measured 2-3 s |
| Near grass, in the 500 m rect | ~50-100 ms |
| Far trees | 324 k placed map-wide (tree kinds ignore the rect), est 0.5-3 s |
| Tree groups and proximity pass | est 0.2-2 s |
| Terrain | est 50 ms, or seconds if shaders compile |
| **Total** | **3-8 s** (estimate). All of it blocks the main thread (`parallel_for` waits) |

Memory:
- Only the current season's records are built at load. `BuildFlora` runs only `c == season`.
- The old season's instances stay after a switch: near tier ~0.4 GB (measured flat cost of the near tier), far trees
  ~20-30 MB.
- Rendering must filter by season (otherwise native would show both).
- Textures and meshes for the new season page in on first use: estimate +0.1-0.3 GB while in winter (WISHLIST
  estimate). They are released only by the engine's own policy.

### 5.3 Gradual season, heavy switch hidden

**Continuous and live** (each campaign hour, tweened per frame):
- winter factor and dryness from the native formulas, driven by our snow-history state (snow lies after snowfall,
  melts over days);
- the colour grade (autumn warm, winter cold);
- fog and humidity;
- sun declination (section 2);
- winter or autumn flora tint is not available live (no flora colour parameter found).

**Discrete switch** ("engine season"):
- From summer to autumn and autumn to winter, near the season boundary, and only during a hidden moment:
  - a rest or wait in a settlement or camp (`CampRest`);
  - sleep;
  - a time skip;
  - a load (a load applies the season natively anyway).
- Behind a fade of at least 1 s.

**Split path** (preferred, our own sequence; each step measured in S4):
1. `+0x342C = s` (version restored).
2. Terrain only: call `terrain->vfunc[+0x20]` (`0x427090`) on `[scene+0x994F0]`.
3. Near flora: `FloraStream` already reads the season in `Plan` (`flora + (season + 0x10C) x 0x20`), so re-plan all
   layers. 28-76 ms over frames.
4. Empty the old season's near records: build them with an off-map 1 m rect. Cheap; frees ~0.4 GB.
5. Far trees: either keep them in the load-time season (only beyond the 800 m near tier; snow cover still applies),
   or, during a long rest, call the native `SetSeason` (`0x1C2830`) behind the fade for the full rebuild.
6. Weather: bit 4 cleared, so the next copy turns rain into snow in winter.
7. Preload the new season's flora meshes and layer textures before the fade-in.

**Native path:** `SetSeason` alone, through a function pointer (`void(IntPtr scene, int season)`, main thread,
`module + 0x1C2830`), behind the fade. It is simpler, but it pays the 2-3 s re-chunk and the far-tree rebuild every
time.

Verdict: the split path for live play (steps 1-4 and 6-7 fit a 1-2 s fade), with the native path's far-tree rebuild
only when a rest is long enough (over 5 s of real fade time).

### 5.4 Interaction with flora budgets and FloraStream

- The engine builds only the current season at load. The flora budgets (near x0.26-native, far 300 k) hold per
  season.
- `FloraStream`'s patches (rect as given, no RNG walk, chunk reset only for rebuilt managers) do not cover the
  engine's own `0x3E49A0` call inside `SetSeason`. That call stays at 2-3 s.
- A FloraStream rebuild during a re-season must be serialised: it is the same flora object, and its mutex is at
  `+0x2110`.
- Never call `0x3EF310` alone at runtime (memory note). `SetSeason` is safe because `0x3E8950` re-adds the groups.

---

## 6. Weather: rain, snow and fog live

- **Start or stop rain:**
  - `SetRainDensity(d)` (`0x4C2830`: `inc` version, `+0x3518 = d`, clears bits 2 and 4).
  - Then force the copy (1.3).
  - Render setup runs RecreateWeather `0x1C3440`. It destroys `+0x2BA8` and creates:
    - `Weather_snowy` if the **live** rain density > 0.1 and the **live** season == 2;
    - `Weather_rainy` if the rain density > 0.1 otherwise;
    - else the empty `Weather`.
  - The object's init (`vfunc+8`: rainy `0x1C59C0`, snowy `0x1C64F0`) creates `rain_prefab_entity` /
    `snow_prefab_entity`, the light prefab, and the `_rain` / `_snowstorm` ambience.
  - Then set live bit 4 again, so later copies do not recreate it.
  - Fade rain in and out with density alone (the rainy tick `0x1C5EE0` reads density every frame): no rebuild.
  - Rebuild only when the type changes: none ↔ rain ↔ snow.
  - Cost: estimate 1-10 ms on that frame. Pre-warm by creating rain once during the load screen.
- **Snow outside native winter** (cold late autumn, early spring): RecreateWeather tests the live season.
  - Options:
    - (a) set `+0x342C = 2` for the one tick of the copy, restored at the start of the next tick, before
      `FloraStream` and the settlement streamer run;
    - (b) patch the `cmp dword [rbx+0x342C], 2` at `0x1C34D8` to read our own flag.
  - (a) needs no patch. Its risk is a streamed `mesh_seasonal_material` initialising inside that one tick.
- **Lightning:** `Weather_rainy` changes sun intensity in the copy and clears bit 1 (`0x1C5E83`). It coexists with the
  director; the director must not fight it during a storm.
- **Fog:** `SetFog` / `SetFogAdvanced`, live, µs. Valley and coast fog events multiply the base fog density.
- **Particle budget:** rain and snow follow the camera (native prefabs).
  - Estimate 0.3-1 ms GPU for heavy rain.
  - Cap density at 0.8 when more than ~1,000 agents are on screen.
- **Wind:** `SetGlobalWindVelocity` `0x4CA720` writes the wind object (`+0x40AD8`), not the block, so no version
  change. `NavalWorldLogic` already calls it.

---

## 7. Design: WorldClock and AtmosphereDirector

```
WorldClock (pure C#, no engine calls; ~5 µs)
  hour, yearProgress y, season (managed + native index), declination, latitude(y_world)
  sunVec (E,N,U), elevation, moonVec, moonPhase, lightLevelHour (2.5), darkLevel (D1)
  events: dawn/dusk (elev crosses ±5°, -6°), skybox keyframe crossed, colour-grade change,
          weather type change, season boundary, envmap-refresh-due

AtmosphereDirector : MissionBehavior (replaces the day/night block in CampaignTicker; runs last in OnMissionTick)
  OnMissionStart / load screen:
    LoadAtmosphereData(scene) (guard +0x3748), DisableStaticShadows(true) (pending S3)
    pre-warm: step the curves through all keyframe hours with forced copies; preload colour grades;
              create and clear rain once; one envmap refresh (with the probe at the player)
  Every frame (Tier A, target < 0.1 ms):
    if indoors (InteriorLighting.Active): only keep the forced copy; return
    v0 = [+0x3740]
    every 0.25 s: SetFrameForAtmosphere(scene, lightLevelHour*10, 0, false)   // curves + scattermaps
    write sun fields from the quantised sunVec (or moonVec at night); post-modulate night (exposure cap,
      sky brightness, ambient, moon intensity x phase); weather multipliers (fog, sun, sky)
    [+0x3700]: clear bits 0-2 if the sun moved; set bit 3 unless a skybox keyframe was crossed this frame;
               set bit 4 unless a weather type change is pending
    [+0x3740] = v0  (unless an envmap refresh is due and hidden: then leave v0+n)
    [+0x3AA0] = -1  (forced copy)
  Tier B (time-sliced, 2-10 Hz):
    colour-grade blend step; winter/dryness tween; rain/snow density fade; fog events; cascade multiplier;
    LightSwitcher (16 toggles a frame); envmap multiplier k(elevation); probe re-position (before refresh)
  Tier C (only at hidden transitions):
    envmap refresh: dusk/dawn, door transition, menu/conversation open, rest; never more than once per 2 game hours
    weather type change: allowed live (≤10 ms) or deferred to a camera cut if S5 shows > 20 ms
    season switch: rest/sleep/skip/load, behind a fade (5.3)
```

**Integration:**
- `CampaignTicker`'s day/night code becomes a call into the director.
- `InteriorLighting` keeps its snapshot and restore, plus the forced copy.
- `FloraStream` gets "re-plan all for the season" and "empty records".
- `NavalWorldLogic` keeps the wind.
- `GameplayHost` hooks rest and sleep (`CampRest`).

**Per-frame CPU budget** (main thread, estimates; target under 0.5 ms):

| Item | Cost |
|---|---|
| Clock and maths | 0.005 ms |
| Curves at 4 Hz, averaged per frame | 0.01-0.02 ms |
| Block writes, flags, version, poke | <0.005 ms |
| Render copy and cheap recomputes (in the engine, bits 0-2) | 0.01-0.03 ms |
| Colour-grade blend steps (only while blending) | 0.01-0.02 ms |
| Weather and fog fades | 0.005 ms |
| LightSwitcher | 0.02-0.05 ms |
| **Total** | **~0.07-0.13 ms**, worst ~0.2 ms |

GPU: +0.5-2 ms if static shadows go off (S3), plus up to 1.5 ms of lights at a lit gate (S6).

**Stutter budget:**
- No frame over 50 ms in play.
- Allowed only behind a fade or a load: envmap refresh (unless S2 brings it under 30 ms), season switch, first-use
  loads that the pre-warm missed.
- Skybox and colour-grade switches must stay under 5 ms after pre-warm.
- A weather rebuild must stay under 20 ms.

---

## 8. Test plan for the next game turn (all unattended; close the game on a crash)

| Spike | What | Pass |
|---|---|---|
| **S0 render copy** | `livingnew town_EN1 60` (time scale x60), day/night as today, 3 real minutes. Log per frame: `[+0x3740]`, `[+0x3AA0]`, `[+0x3700]`, `[+0x2BA8]` (weather object pointer: does it change?), `GetSunDirection`, `[+0x425C]`, frame ms. Repeat with the forced copy (1.3), with and without the bit-3/bit-4 masking | Answer: does the sky move with the version restored? With the poke: the sun moves every frame, no frame over 50 ms, weather object unchanged, no envmap refresh |
| **S1 solar sun** | Forced day of year (solstices and equinox) x hours 05, 09, 12, 15, 19, 23. Log model `s` against `GetSunDirection` (must equal `-s` to 1e-3). Screenshots facing N, E, S and W. A vertical pole near the player: shadow bearing = sun bearing + 180. Sun step size 0.02/0.05/0.2 degrees: shimmer screenshots at dawn. Is skybox 73 starry? Does the pole-star sprite show through fog? | Directions agree. The noon sun is due south. Shadows point north at noon. No visible shimmer at 0.05 |
| **S2 envmap** | At the spot: let one version bump through (baseline ~270 ms), then with far-plane patch values 1,000 / 2,000 / 3,000 m, then with the probe moved to the player, then `+0x36F9 = 0`. Frame times for 5 s after each, plus reflection screenshots | The refresh cost for each setting. Pick a setting under 30 ms, or "hidden only" |
| **S3 static shadows** | Moving sun x60. `DisableStaticShadows(true)` against default: GPU and frame ms, terrain self-shadow screenshots at 08:00 and 17:00 after loading at noon | Cost of turning it off. Whether the default bakes go stale |
| **S4 season switch** | (a) split path steps 1-4 timed separately (Stopwatch around each), (b) native `SetSeason` timed, at summer → winter and back. Private bytes before and after, and 60 s later. Frames over 50 ms in the next 30 s. Terrain shader cache directory size before and after. Screenshots (leafless near trees, snowy steppe) | Each part's cost, memory delta, no crash. Decide split versus native |
| **S5 weather** | Clear → rain (`SetRainDensity` + bit 4 + forced copy) → heavy → clear → snow (winter) → clear. Weather-object pointer, frame ms on the switch frames, sounds | Rain starts and stops live. The switch frame is under 20 ms |
| **S6 lights** | A town at 22:00 with a `LightSwitcher` prototype: 48 lights, 8 shadowed, 150 fires. GPU and CPU ms against lights off | Under 1.5 ms GPU, under 0.05 ms CPU |
| **Soak** | 24-hour time-lapse: time scale x4 (a day in 12 real minutes), then one full x1 day (48 minutes), riding a fixed route. Log every 10 s: frame ms average and worst, count over 50 ms, private bytes, envmap refreshes, skybox switches, weather rebuilds. One screenshot per game hour | No frame over 50 ms outside deliberate refreshes. Memory drift no more than the known ~0.6 GB / 20 min from streaming |
| **20:29 crash** | Before dusk work: run with the hour forced to 20.40-20.60 and the hang sampler and crash probe armed. Static reading found nothing at 20.48 h in campaign_map (the nearest switches are skybox 20:00 and 21:00) | Reproduce or rule out |

---

## 9. Lever table

| # | Lever | Native (RVA / offset) | Managed API | Cost | Risk | Verdict |
|---|---|---|---|---|---|---|
| 1 | Forced render copy | `+0x3AA0 = -1` (copy at `0x1B9E60`, `je 0x1BA2C1`) | `Marshal.WriteInt32` | <10 µs | Low | **Yes**, after S0 |
| 2 | Version restore (no envmap) | `+0x3740` compared by probe `0x37F195` | Marshal | — | Low | Yes (already used) |
| 3 | Dirty-bit masking | `+0x3700` bits 0-4 (`0x1C35A0`) | Marshal | — | Medium (semantics read statically) | Yes, after S0 |
| 4 | Curves | `SetFrameForAtmosphere 0x62C510`, `LoadAtmosphereData 0x62B830` | `MBMapScene.*` | 30-80 µs per call | Low (guard `+0x3748`) | Yes, at 4 Hz, light-level hour |
| 5 | Own curve file | name `lea r8` at `0x62B8D1` → "campaign_map" `0xB24790` | patch + `LoadAtmosphereData` | once | Medium (loader path) | Later; post-modulate first |
| 6 | Sun fields | `+0x348C/+0x3490/+0x349C`, dir `0x14C000` → `+0x425C`, north `+0x43C8` | `SetSunAngleAltitude 0x4C25E0` or Marshal | µs | Low | **Yes** (solar model) |
| 7 | Sun direction direct | `SetSunDirection 0x4C2710` (no version bump) | `Scene.SetSunDirection` | µs | Overwritten by copies | Fallback only |
| 8 | Sky rotation | `SetSkyRotation 0x4C24F0` writes the sun's `+0x349C` | `Scene.SetSkyRotation` | µs | **Moves the sun** | Do not use for stars |
| 9 | Exposure, bloom, middle grey | `0x4C2AF0/B10/B30/B50/B70/B90` | `Scene.Set*` | µs | Low | Yes (night cap) |
| 10 | Colour-grade blend | `SetColorGradeBlend 0x4C4FB0` (`+0x3560/68/70`) | `Scene.SetColorGradeBlend` | 10-20 µs | Texture first use | Yes, pre-warmed |
| 11 | Envmap multiplier | `SetEnvironmentMultiplier` | `Scene.SetEnvironmentMultiplier` | µs | Low | Yes (night IBL) |
| 12 | Envmap far plane | `0x380BFC` disp32 → `0xB2E2F4` (1,000 m) or a cave | patch | — (refresh cheaper) | Medium (reflections lose far terrain) | S2 |
| 13 | Probe to the player | entity tag `envmap_probe` | `GameEntity.SetGlobalFrame` | µs | Medium (probe may cache its frame) | S2 |
| 14 | Envmap off | `+0x36F9` (block+0x309) | Marshal | — | Medium | S2 |
| 15 | Static shadows off | `DisableStaticShadows 0x4C8C80` (`+0x2BA0`) | `Scene.DisableStaticShadows` | GPU +0.5-2 ms (estimate) | Low | S3 |
| 16 | Cascade radius | `0x4C24C0` (`+0x2AA4`, no bump) | `Scene.SetDynamicShadowmapCascadesRadiusMultiplier` | µs | Low | Yes |
| 17 | Winter and dryness | `0x4C2360` / `0x4C2380` | `Scene.SetWinterTimeFactor` / `SetDrynessFactor` | µs | Low | **Yes**, continuous |
| 18 | Season field + terrain | `+0x342C`, `terrain->vfunc[+0x20] 0x427090` | Marshal + function pointer | est 50 ms-seconds (shader compile) | Medium | S4, behind a fade |
| 19 | Native re-season | `SetSeason 0x1C2830` | function pointer | est 3-8 s | Medium-high | Rests only |
| 20 | Near flora re-season | FloraStream `Plan`/`BuildRecord` (`0x3E6950`) | existing | measured 28-76 ms over frames | Low | Yes |
| 21 | Rain/snow start | `SetRainDensity 0x4C2830` (clears bit 4) → `0x1C3440` on copy | `Scene.SetRainDensity` | est 1-10 ms | Low-medium | **Yes**, S5 |
| 22 | Snow off-season | season `+0x342C` for one tick, or patch `0x1C34D8` | Marshal / patch | — | Medium | After S5 |
| 23 | Fog | `0x4C23C0/0x4C2410/0x4C2460` | `Scene.SetFog*` | µs | Low | Yes |
| 24 | Lights | `LightCycle.OnInit` prefix (`alwaysBurn`), `Light.SetVisibility`, `ShadowEnabled` | Harmony + `Light` | µs per toggle; GPU per light | Low | Yes (≤48 lit, 8 shadowed) |
| 25 | Moon | the sun light at night + phase | lever 6 | µs | Low | Yes |
| 26 | Pole star | billboard entity | `GameEntity` | µs | Low (asset) | Yes |
| 27 | Star dome | mesh about the polar axis | `GameEntity` | µs | Medium (asset, material) | Later |
| 28 | Pre-warm | `Texture.GetFromResource().PreloadTexture`, `MetaMesh.PreloadForRendering` | managed | load screen | Low | Yes |

---

## 10. Open questions

1. S0: are block values reaching the renderer today with the version restored? (correction 1)
2. The exact names of block offsets `0xB0` and `0x314` (skybox rotation). The global-string initialisers for
   `0x421330`'s curve names were not resolved.
3. `+0x36F9`'s polarity: the four branches read both ways statically.
4. Whether the probe re-reads its entity frame on each refresh.
5. The terrain shader compile cost per season, and whether winter needs new permutations at all (the masks are
   equal).
6. Whether `"Atmospheres/Interpolated/<name>.xml"` (the loader's first path) finds module files.
7. The 20:29 crash.

---

## 11. Implementation (roadmap turn E1, 2026-10-15; compile-checked only, nothing run in game yet)

Code is in `CalradiaWorldEngine/src/Gameplay/World/`. Every switch is in `battle_settings.txt` and **off by default**,
so behaviour is unchanged until the spikes below decide. The tests turn switches on for their own run only
(`BattleSettings.Override`).

| File | What it does |
|---|---|
| `WorldClock.cs` | The section 2.2 solar model: 46 N, north = +Y, noon due south, seasonal declination. Moon: 28-day phases, transits later as the phase grows, rides high in winter when full. The light-level hour (2.5). Darkness 0..1 by the sun's depth (-2 to -12 degrees), and the shared "dark" flag below -6 degrees (D1). The engine sun-field inverse (2.3) and its forward formula for tests. Direction quantising (2.4). Native's winter-factor and dryness curves. Checked offline against section 2.2's table: sunrise 04:13 / 06:00 / 07:46, day 15.6 / 12.0 / 8.4 h, noon 67.4 / 44.0 / 20.6, rise bearing 55 / 90 / 125. Inverse round-trip error 5e-15. |
| `AtmosphereBlock.cs` | Block, version, flags and copy offsets (section 1.1). `Commit`: put back the version, set the bits to keep, force the copy with `+0x3AA0 = -1` (1.3). `ForceCopy`, `Dirty`. `WriteSun`: the three sun fields plus dirty bits 1 and 2. The curves guard (`+0x3748`). |
| `AtmosphereDirector.cs` | The section 7 director. **Tier A**, each frame: solar or moon light, quantised, then commit. **Tier B**, 4 Hz: curves at the light-level hour, then night darkening (exposure cap, middle grey, sky brightness, ambient; the moon lifts it). **Tier B**, 2 Hz: winter factor and dryness, cascade radius by sun height, environment multiplier by darkness, pole star. **Tier C**: environment refresh on request (dawn and dusk when `envmap_refresh=1`; at most once per two game hours; probe moved to the player when `envmap_follow=1`), weather bit let through until a copy has run, skybox bit only when a keyframe is crossed. Pre-warms the 16 skybox keyframes, one a frame, in the first frames. Indoors it only keeps the copy forced. |
| `EnvmapPatch.cs` | `0x380BFC`: the far-plane load is re-pointed at our own float (stamp and byte checked), so it can be changed live (`SetFar`). Also finds the probe (`envmap_probe`) and moves it. |
| `SeasonSwitch.cs` | **Split path**, one timed step a frame: season field (weather bit cleared), then the terrain virtual (`[[scene+0x994F0]]+0x20` with `edx` = season), then `FloraStream.ReplanAll`, then `FloraStream.EmptySeason(old)`. **Native path**: `SetSeason 0x1C2830` through a function pointer (prologue checked), version put back. Reports private bytes before and after. |
| `WorldWeather.cs` | Clear, rain or snow plus density. A type change lets the weather bit through once; a density change sets the bit back at once. Snow outside native winter is refused for now (section 6, option (a) or (b) after S5). |
| `NightLight.cs` | Harmony prefix on `MBAgentVisuals.GetVisualStrengthOfAgentVisual`: Native's two day/night light pairs (0.7/1, 0.2/0.15) become the model's (ambient 0.7 → 0.2 by darkness; sun-moon 1 → 0.08 moonless, up to 0.25 under a high full moon). `StealthIndoorLightingArea` pairs pass through untouched. Plus `Scene.IsDayTime` in the open world = not dark (sun above -6 degrees). Only while the director runs. |
| `SkyMarkers.cs` | Pole-star sprite: a camera-facing quad 5 km out at bearing 0 and elevation = latitude, shown when darkness > 0.5. Material from `pole_star_material`, else the default material, additive, with `lens_flare_star_texture`. |
| `WorldAtmosphere.cs` | Wiring: `EnvmapPatch` at module load; director, night light and test at open-world mission start. |
| `DayNightTest.cs` | The spikes (below). Results in `daynight_result.txt`; shots in `screens\dn_*.png`. Frame statistics exclude screenshot stalls. |

Other changes:
- `CampaignTicker` stands aside when the director runs. With `atmo_forced_copy=1` its existing curve path also forces
  the copy (the S0 fix without the director).
- `InteriorLighting` forces the copy after its own version restores, when either switch is on.
- `FloraStream` gains `ReplanAll`, `EmptySeason(nativeSeason)` (an off-map rect while each record builds) and
  `Pending`.
- `AutoTestLiving` waits while `DayNightTest.Running`.

Switches:
- `atmo_director`
- `atmo_forced_copy`
- `atmo_keep_bits` (0x18)
- `sun_latitude` (46)
- `sun_step` (0.05)
- `night_dark` (1)
- `night_stealth` (1)
- `moon` (1)
- `pole_star`, `pole_star_material`
- `envmap_far` (m; module load)
- `envmap_follow`
- `envmap_refresh`
- `static_shadows_off`
- `season_path` (1 split, 2 native)

Not built yet, on purpose (each waits for its spike):
- the `LightSwitcher` (S6 measures the budget first);
- the `LightCycle` `alwaysBurn` prefix for every streamed piece;
- colour-grade blending and its pre-warm (the grade names are not mined yet);
- snow outside winter;
- our own interpolated curve file (the `0x62B8D1` name patch);
- the rest/sleep hook that calls `SeasonSwitch` behind a fade (`GameplayHost`/`CampRest`).

### What each spike decides (runs; `-Naval`, the module copy of the day)

| Mode | Run | Decides |
|---|---|---|
| `dn:s0` | `livingnew town_EN1 60 dn:s0` (~3 min of phases) | Does the renderer see the block with the version restored (does `+0x425C` move in phase A)? Does the forced copy fix it (B)? Does keeping bits 3 and 4 stop the weather object being rebuilt (C against B)? Answers whether `atmo_forced_copy=1` becomes the default even without the director. |
| `dn:s1` | `livingnew town_EN1 1 12 dn:s1` | The solar sun reaches the engine: written vector against `GetSunDirection` and `+0x425C`. Noon due south. Shadows north at noon (shots). The step size against shimmer (0.02 / 0.05 / 0.2 at dawn). Does skybox 73 show stars? Does the pole star show through fog? New and full moon. The north angle. Sets `sun_step` and the night targets (`NightMaxExposure`…). |
| `dn:s2` | `livingnew town_EN1 1 12 dn:s2` | Refresh cost at 50 km / 3,000 / 2,000 / 1,000 m, with the probe at the player, and with `+0x36F9` flipped (polarity, open question 3). Does the moved probe show local reflections (open question 4)? Picks `envmap_far`, `envmap_follow`, `envmap_refresh` (under 30 ms: refresh in play; otherwise hidden moments only). |
| `dn:s3` | `livingnew town_EN1 60 12 dn:s3` | GPU cost of `DisableStaticShadows` with the moving sun. Whether the load-time bake goes stale (08:00 and 17:00 shots). Sets `static_shadows_off`. |
| `dn:s4` | `livingnew town_EN1 1 12 dn:s4` | Each split step's cost, against native `SetSeason`, summer → winter → summer. Hitches in the 30 s after. Memory at +30 s and +60 s. Shader-cache growth (open question 5). Leafless trees and snow cover (shots). Sets `season_path`. |
| `dn:s5` | `livingnew town_EN1 1 12 dn:s5` | Rain, heavy rain (density only, no rebuild), clear, snow in winter, clear: does each type change recreate the object exactly once, and are the switch frames under 20 ms? |
| `dn:s6` | `livingnew town_EN1 1 22 dn:s6` | Light cost at a lit town: as streamed, all off, 48 lit / 8 shadowed, all lit and shadowed. Sets the `LightSwitcher` budget (≤1.5 ms GPU target). |
| `dn:soak` | `livingnew town_EN1 4 dn:soak soak75`, `-TimeoutSeconds 5400` | A day at x4, then a day at x1, gliding the soak route; weather cycles every 3 game hours. Every 10 s: frame stats, private bytes, refreshes, skybox switches, weather rebuilds. A shot each game hour. Pass: no frame over 50 ms outside deliberate refreshes; memory drift within the known streaming drift. |
| `dn:dusk` | `livingnew town_EN1 1 dn:dusk` | The 20:29 crash: the hour swept 20.30-20.70. Reproduces it or rules it out (open question 7). |

### Gameplay night follows the real sun (`night_follows_sun=1`, user decision 2026-10-15)

`Gameplay/World/CampaignNight.cs`. "Dark" is the sun below civil twilight (-6 degrees), from the same `WorldClock`.

**Where Native's night comes from.** One place: the static ints `CampaignTime.SunRise` and `SunSet`.
- They are 2 and 22, copied from `DefaultCampaignTimeModel` at campaign start (`CampaignTime` line 181).
- `CampaignTime.IsDayTime` = `floor(hour)` in `[SunRise, SunSet)`. `IsNightTime` and `Campaign.IsNight` negate it.

**Their readers, all covered:**
- **Campaign:**
  - party speed (`DefaultPartySpeedCalculatingModel`);
  - spotting (`DefaultMapVisibilityModel`, `NavalDLCMapVisibilityModel`, NightRunner/NightRaider);
  - tracks (`DefaultMapTrackModel`);
  - bandit spawning (`BanditSpawnCampaignBehavior`);
  - `MobileParty` AI;
  - shops shut (`LocationComplex`);
  - encounter menus, the poachers issue;
  - `DefaultPartyImpairmentModel`;
  - the hideout attack window (`DefaultHideoutModel` reads `SunSet`/`SunRise` directly);
  - the map weather model's light curve.
- **Missions:**
  - `SandboxAgentStatCalculateModel` night stats;
  - who is out, and torches (`MissionAgentHandler`, `TownCenter`/`Village` controllers, townsfolk, villagers, tavern
    staff, workshops).

**What the switch does:**
1. **Statics:** every 5 real seconds, `SunRise`/`SunSet` are set to today's civil dawn and dusk, rounded to the hour.
   That moves every reader, inlined or not. At 46 N:

   | Date | Day | Civil dawn / dusk | Night |
   |---|---|---|---|
   | Summer solstice | 03:00-21:00 | 3.48 / 20.52 | 7.0 h |
   | Equinox | 05:00-19:00 | 5.42 / 18.58 | 10.8 h |
   | Winter solstice | 07:00-17:00 | 7.10 / 16.90 | 14.2 h |
2. **Exact minute:** prefixes on `CampaignTime.IsDayTime`/`IsNightTime` and `Campaign.IsNight`, wherever they are not
   inlined. Cached once per game minute: party speed asks once per party per tick.
3. **Scene.IsDayTime** is floor(scene time of day) in `[2, 22)`, hard-coded and not built on the statics. Its readers
   are `AgentStatCalculateModel` (mounts at night), `CustomBattleAgentStatCalculateModel` and `AlarmedBehaviorGroup`
   (stealth).
   - In campaign missions a prefix answers the campaign's dark flag.
   - In the open world `NightLight`'s prefix answers first (the director's sky). Both use `__runOriginal` (Harmony
     2.4.2), so the earlier answer stands.

**Not covered** (visual, not gameplay): `LightCycle`'s own 06:00/20:00 torch rule. That belongs to the later
`LightSwitcher`.

**Balance effect for the user to know:**
- Night grows from Native's 4 h (8 real minutes of a 48-minute day) to 7-14 h (14-28 minutes).
- Native spawns looters and bandits only at night, so bandit spawning rises roughly 2-3.5x.
- Parties spend more of the day at night speed (-25%) and night spotting range.
- If either feels off, the bandit spawn rate or the night speed penalty can be scaled per hour of night (a model
  postfix). Not done here.

**Bandit rescale** (`night_bandit_rescale`, default 1; acts only with `night_follows_sun=1`).
`Gameplay/World/NightBandits.cs`.
- Native spawns bandits in `BanditSpawnCampaignBehavior.HourlyTickClan`, every night hour, as a refill toward a cap:
  - looters: `SpawnLooters(clan, 0.07)`;
  - other bandits: `SpawnBanditsAroundHideout(clan, 0.1)`;
  - each spawns `RoundRandomized((cap - parties) x ratio)` parties.
- No game model holds those ratios; `BanditDensityModel` only sets the caps. So a Harmony prefix replaces
  `HourlyTickClan` with the same body, each ratio x **4 h / tonight's length** (civil dusk to dawn, so the scale runs
  0.57 in summer down to 0.28 in winter).
- The whole method is replaced rather than the two private spawners, which the JIT may inline.
- While spawns are far below the caps, the daily total matches Native's 4-hour refill. Near the caps, the cap rules in
  both cases.
- **Daily counts** are logged: night length, scale, looter and bandit parties spawned per night (closed at noon).
- **`dn:soak`** turns `night_follows_sun` on and records each day's counts. `dn:soak nightnative` keeps Native's night
  and records the same counts at scale 1 (the baseline).

**Test:** `dn:s1` turns the switch on and logs each forced hour's gameplay-night window and `Scene.IsDayTime`.

### Spike results (2026-10-15, module copy `CalradiaWorldEngineE1`, `cwe_naval_full`)

**S0** (`livingnew town_EN1 30 dn:s0`), 40 s per phase at x30:

| Phase | Render sun (`+0x425C`) moved | Weather object | Frames |
|---|---|---|---|
| A: as today (version restored) | **0 of 1,081 frames** (`GetSunDirection`, the live fields, moved on all of them) | — | median 35.7 ms, 56 over 50 ms |
| B: forced copy, no masking | every frame | **recreated on 1,093 of 1,115 frames** | worst 659 ms |
| C: forced copy, bits 3 and 4 kept | every frame | **0 rebuilds** | median 28.1 ms, 7 over 50 ms |

- **Correction 1 is confirmed:** the day/night that shipped before E1 never reached the screen.
- The copy-version counter in the log is unreliable: it samples after the renderer has already reset the value.
  The weather rebuild count shows the copies happened.
- Test setup note: at x60 a looter conversation held campaign time in the first run. The tests now make the main
  party ignored by other parties.

**S1** (`livingnew town_EN1 1 12 dn:s1`):
- **The written sun agrees with the engine in all 18 season × hour checks:** dot = -1.0000 against both
  `GetSunDirection` and `+0x425C`. Both hold the direction the light travels.
- Noon bearing 180 at all three dates; noon elevation 67.4 / 44.0 / 20.6.
- Sunrise bearing 63 (summer, 05:00) and 139 (winter, 09:00).
- Shadows point north at noon. The north angle is 0.
- Shimmer phases: no frame over 50 ms at 0.02 / 0.05 / 0.2 degrees. `sun_step` stays 0.05; compare the shots before
  changing it.
- The night skybox already has stars. Full moon: disc high in the south (elevation 41.8), stealth light 0.25. New
  moon: stealth light 0.08.
- The **pole-star sprite is not visible** among the stars (default material and lens-flare texture), so `pole_star`
  stays 0.
- Director cost: **0.03-0.04 ms a frame**; worst 7 ms on curve frames.

**Smoke** (`livingnew town_EN1 1`, defaults on), two game days at the test's map speed:
- the sun goes east → south (bearing 188 at 12:15) → west;
- the moon lights before dawn;
- 9 skybox crossings a day, 0 weather rebuilds;
- clean exit;
- the long frames (972 ms and 1,016 ms) are the autotest's 60 s and 120 s screenshot stalls.

**Defaults now on:**
- `atmo_director=1` (forced copy with keep bits 0x18, solar sun, moon, night darkening, stealth light);
- `night_follows_sun=1` with `night_bandit_rescale=1`.

Night 1 of the smoke run: 8.0 h dark, scale 0.50, 30 looter and 20 bandit parties.

**Still off:**
- `envmap_far`, `envmap_follow`, `envmap_refresh` (S2);
- `static_shadows_off` (S3);
- `season_path` (S4);
- `pole_star`.

**S2 envmap** (`livingnew town_EN1 1 12 dn:s2`, run 20261024_163542, session S2 light and render):
- a deliberate refresh is one frame of ~200 ms whatever the far plane: worst 355 ms at the engine's 50 km, 206 / 218 /
  225 ms at 3000 / 2000 / 1000 m, 213 ms with the probe moved to the player (the move works: `MoveProbe` true, the
  probe re-reads its frame);
- `+0x36F9` (block+0x309) set to 1 stops refreshes (worst 67 ms, the quiet baseline): 1 = do not render the envmap;
- decided: `envmap_refresh=1` = hidden moments only (door crossings, camp broken; once per two game hours),
  `envmap_dawn_dusk=0`, `envmap_follow=1`, `envmap_far=2000`.
- 2026-12-01 (vc14 15b): `envmap_settlement` and `envmap_dawn_dusk` retired. Holding their refreshes for a screen
  closed over the world (pair run 20261201_203652) proved the hold but not the moment: a close already stalls ~340 ms
  (look_qa D120) and the refresh made it ~550 ms. Refreshes stay at doors and camp only.

**S3 static shadows (decided 2026-10-25, not by a run):** `DisableStaticShadows` must NOT be called on the open world.
It sets byte `scene+0x441` (0x4C8C80), which stops the filler 0x3F2390 from fetching the static-shadow context into
`scene+0x388+0x80` (0x3F26ED); the pass 0x3F2A10 still runs whenever `scene+0x82B` (armed by the scene init 0x19E210) is
set and the vector at `scene+0x870` has entries, and writes through the null context (Native+0x3F2A91, run
20261025_090038). The campaign map has no armed pass. `static_shadows_off` stays 0 and is refused on an armed scene
(AtmosphereBlock.TryDisableStaticShadows). Terrain shadows stay as baked at load.

S4-S6 and the soak have not run yet.
