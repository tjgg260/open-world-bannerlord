# No direct sun in Sargot's market (S2, 2026-10-27; offline, engine stamp 0x6ac88eb2)

**Lit comparisons need clouds held or off (2026-10-31).** On one camera in one load, with nothing else changed, sunlit pixels at hall_door swung down to 0.75 of
baseline while shaded pixels stayed at 0.98-1.05; field's ground median went 39 to 56 with the same shadow value. Cloud shadow is the likely cause (Load 5 tests it). Until
then treat every lit or whole-frame figure in this file as uncertain by that much, and compare shade for anything about ambient.

**Found (perf lane, build 54, 2026-10-27): the interior pockets above the town take its sun.** With `interiors=0`
(the perf lane's switch, 1629ba79) the market gets its sun back: as is, ground luma 59 -> 67 with a sunlit half and a
hard wall shadow; at pairsun 0,70, 59 -> 92 with the whole square sunlit. The field spot has sun either way. The cloud
levers and the static-map suspect are cleared. The fix (the coordinator routes it): the pockets must not cast sun
shadow on the town while hidden. For example, no shadow casting on their entities until entered, or parking them where
their shadow falls on nothing (over the sea, as the nav-grid note already wants). Which part casts (the interior
meshes, the stealth floors rebuilt as mesh tiles, or their bodies) is still to find.

## The symptom
- Every world shot of town_V1 market at 9:00 has no direct sun: no cast shadows, not even on the tower top.
  - Build 50 (v7), 51 (v9) and 53 (the PRT test's B and D), with native's photo presets on (v7, v9) and off (53).
- Native's shot has a sunlit lawn and hard shadows.
- The world's countryside at 9:00 (town_V1@field) does have sun and tree shadows. road_in (the village by the road) is
  flat lit, as the market is.
- It is most of the market's lit gap against native: lit luma 33 against 78 with the grid (shadowed 29 against 22).
  Without the grid, lit 79 matched only because the envmap fill lit everything alike (shadowed 82).

## Ruled out
- **The sun's direction.** The pair harness forces native's sun turned by Sargot's theta. Native's .sun:
  (0.819, -0.120, 0.561), elevation 34.1, bearing 98.3 in the scene. Turned by 100.466 that is bearing 357.9 in the
  world, which the shot record shows.
  - The engine's fields agree: altitude 88.22, angle 55.88, rotation 270 through 0x14C000's formula
    (WorldClock.FromEngineSunFields) give elevation 34.1, bearing 357.9. The .atmo diff's "sun altitude 88 against 35"
    is the same direction in a different encoding.
- **Terrain toward the sun.** The world's fine heights (terrain_fine_cwe_naval_full) from the market camera (15863.2,
  20630.7, 90.1) along bearing 357.9 out to 2 km: never above -0.4 degrees, against the sun's 34.1.
- ~~**Interior pockets.**~~ WRONG, see "Found" below: they ARE the cause. The geometry argument (400 / 600 / 800 m up,
  shadows 590-1190 m away at 34 degrees) assumed small, hidden casters.
- **Scene properties.** No shadow or sun property differs between the world's xscene and vlandia_town_e's. The only
  differences are water, physics bounds, wind and the PRT values.
- **Backdrop rings.** The native scenes' outermesh_* rings are filtered out at build (settlements.FAR_BACKDROP).

## What the shader does with the sun (Shaders/Sources/shadow_functions.rsh)
- **compute_sun_amount_from_cascades** takes the dynamic cascades (per frame, from the live sun) for pixels inside
  them.
  - The static map (g_sun_view_proj, baked) only comes in for the far cascades: min(dynamic, static) past cascade
    2.5, a blend from 1.5 to 2.5.
  - Outside the cascades, or with g_use_dynamic_shadows false, it is the static map alone.
  - Then: contact shadows, and `sun_amount *= compute_cloud_shadow_at(position)` for every pixel.
  - The terrain has its own path (compute_terrain_sun_amount_for_texture).
- **So a stale static bake cannot darken the near market** while dynamic shadows are on: the walls and the tower are
  in the near cascades. It would matter only if g_use_dynamic_shadows were false in our world.
- **compute_cloud_shadow_at** (lines 632-650):
  - cloud = saturate((tex(uv) - 0.5) * contrast + 1 - amount). uv is world xy * 0.01 * scale * 0.6 plus the wind times
    speed and time.
  - It is faded out with height: lerp toward 1 by saturate((z - begin) / (end - begin)).
  - Block fields (SkyLevers.CloudShadows, RE'd): amount +0x2F0, contrast +0x2F4, begin height +0x2F8, end height
    +0x2FC, scale +0x300, speed +0x304. tools/pairs/diff_atmo.py's labels for these are shifted.
- **The pairs' values:**
  - Native's 9:00 photo preset (and the world with atmo_photo_presets=1): amount 0.6, contrast 3, heights 0-1000, scale
    0.3, speed 0.25. That is hard-edged cloud shadow: full shade where the texture is under 0.37.
  - The world on the culture curves (the build 53 test's D): amount 0.26, contrast 0.8, scale 0.55, speed 0.12, from
    our CloudShadows lever. A soft dimming down to 0.34.
- **The height fade differs.** Native's Sargot sits at z 312-392 in its scene, so 31-39 % of the cloud shadow is faded
  out there. Ours sits at z 53-133 in the world, 5-13 % faded. With the same preset the world's town takes nearly the
  full cloud shadow, and its xy (and the time) put it on another part of the cloud texture.
- So cloud shadow is now the first suspect for "no direct sun anywhere in town". The field's sun is a lit patch;
  road_in's flat light is a shaded one.

## Suspects left
1. **Cloud shadow** (above). Diagnostic: atmo_cloud_shadow_amount=0 (BattleSettings, -1 = as the sky gives). It
   writes amount 0 over the sky's after every curve evaluation.
2. **Dynamic shadows off in our world** (g_use_dynamic_shadows), which would leave the stale static bake from the
   load-time sun for every pixel. In the test's run D the world loaded with the sun at elevation 42.9, bearing 113; the
   shot's sun was 34.1 from bearing 357.9.
   - The static-shadow pass is armed in the open world (scene+0x82B, set by the scene's init 0x19E210). Render setup
     0x1B8750 runs it every frame (0x3F2A10: it marks the entities for the static view, then draws through 0x274820).
   - Where g_use_dynamic_shadows comes from is not traced yet.
3. Something in the world shading the whole town that native's scene does not have (a stand-in, a far shell, a large
   prop). Least likely now: the tower top is dark too.

## The run that splits them (one load, market_9, atmo_photo_presets=1)
- As is.
- atmo_cloud_shadow_amount=0. Sun comes back: cloud shadow. The fix is then the height fade or the amount in towns.
- pairsun:178,34 and pairsun:0,70 (the sun from the south, and high). Sun in some of them: something blocks one side.
- None of them: dynamic shadows or the static map; next, load the world at the shot's hour.

## Diagnostics ready (not run)
- `pairsun:B,E` (AutoTestPair, 41c1adf5): the world half's sun at bearing B, elevation E.
  - market_9 with pairsun:358,34 (as now), 178,34 (from the south) and 0,70 (high) tells "blocked from one side" from
    "no sun anywhere in town".
  - The same with the world loaded at the shot's hour tells "stale bake" from the rest.
- `atmo_cloud_shadow_amount` (BattleSettings, SkyLevers.CloudShadows): the cloud shadow amount forced; 0 = none.

## The fix, ready as a switch (off until the sun split confirms cloud shadow)
- `cloud_shadow_town_height` (BattleSettings, 0 default; SkyLevers.CloudShadows.TownHeights).
  - Inside a settlement's ring the cloud shadow's begin and end heights (block +0x2F8 / +0x2FC) move by the
    settlement's dz (world z - native scene z), eased in over atmo_native_fade_m outside the ring.
  - The ring is weighed from the camera, as the native-rule atmosphere does.
  - So the town fades its cloud shadow as its native scene does: Sargot's dz -259.46 gives 0-1000 -> -259-741, a 35 %
    fade at z 90, native's at z 350.
  - It runs after the amounts at each curve evaluation. Heights nobody rewrote since its last write have its offset
    taken off first, so nothing accumulates.
- **Where dz comes from:**
  - New builds: column 16 of native_settlements_<world>.tsv (build_native_scene.add_scene_look writes t.dz).
  - A world built before that: the pair harness's pair_frames.tsv (AutoTestPair.Frames), so the pair runs can test it
    without a rebuild. In the status line, "heights ... (no settlement ring; N levels known)" with N 0 means neither
    source had it.
- **To test once the split says cloud shadow:** market_9 with atmo_photo_presets=1 and cloud_shadow_town_height=1,
  against 0. The world's status line shows "heights 0-1000 moved -259 m by town_V1's level (weight 1.00)".

## The sun split on build 54 (perf lane, 2026-10-27 11:16-11:19; presets on; one load, market_9)

| Shot | Seconds after World ready | Cloud shadow (status line) | Whole luma |
|---|---|---|---|
| as is (native's sun, 34.1 from world north) | 159 | the photo preset's own (0.60) | 72 |
| atmo_cloud_shadow_amount=0 | 193 | forced to 0.00 | 72 |
| cloud_shadow_town_height=1 | 227 | 0.60, heights moved -259 m by town_V1's level | 72 |
| pairsun 178,34 (from the south) | 261 | - | 75 |
| pairsun 0,70 (high) | 295 | - | 72 |

- Sky, shadowed and lit luma were identical (94 / 62 / 59) in the first three shots and in 0,70. 178,34 lit only a faint
  patch at the far end of the street. Every shot is flat, with no cast shadows.
- The native half's .png was from 26 Oct at the old spot, so the native masks don't match this view. The world shots
  compare with each other.
- **Ruled out:** cloud shadow (amount 0 changes nothing), the height fade (the fix changes nothing), and moving clouds
  (the first shot is the same as the later ones).
- **The scene's indoor byte** (scene+0x36F8 = block+0x308) is 0 in both the world's and native's dumps (the build 53
  test's D). Not an indoor scene.
- **What the result says:** the town's shading does not depend on the sun's direction (34 from the north, 70 high, 34
  from the south: the same luma). Only N.L changes, which is the faint patch.
  - So the town is not shaded by the live sun's cascades. Its sun amount comes from something fixed.
  - The leading suspect is now the static-only path: compute_sun_amount_from_cascades falls back to the baked static map
    (g_sun_view_proj, from the load-time sun) when g_use_dynamic_shadows is false or the pixel is outside the cascades.
  - A static map over a 52 km world (texels of metres, a long depth range) could read "shadow" everywhere, and it would
    not move with a forced sun.
  - Second: a cover over the whole town at every angle. The perf lane suspects the interior pockets, loaded above
    Sargot before the shots. By geometry they are too small and too high to shade the whole market at 70 degrees, but a
    pockets-off shot is cheap.
- **Next, after the reset (2026-10-31 12:00):**
  1. Offline: where g_use_dynamic_shadows and the cascade count or extent come from (the shader constant's writer), and
     log them at runtime with the static map's extent.
  2. One load: market_9 with the world loaded at the shot's hour, so the static bake is from the same sun, plus a shot
     with interiors off.
  3. cloud_shadow_town_height stays off: it changes nothing here.


## The lit gap after the pockets fix (build 56, baked_gi=1; offline ranking, 2026-10-27)
cloud_shadow_town_height moved lit only 0.71 -> 0.73 (market 0.76 -> 0.88, main_street 0.61 -> 0.62, hall_door 0.76 -> 0.75), so it stays off. From the sheet (b56_townh.jpg):
1. **Top: the sun's azimuth against the town differs between the halves.** At hall_door the world casts the tower's long diagonal shadow across the left wall, which native has fully lit. Same buildings, same elevation, different shadows: the forced sun does not hit the town from native's side. The pair turns native's .sun by +theta (bearing 98.3 -> 357.9 at market). If the sign or the vector's frame is wrong, the right world bearing is 98.3 + 100.47 = 198.8.
   - Test after the reset: hall_door and market with sun=198.8,34.1 against the default. Whichever reproduces native's shadow edges settles it, and lit should follow.
2. **main_street is not a valid pair.** The native half shows another framing (a tree trunk in front, grass), so its lit 0.61 says nothing. Drop it from the means until its native camera is fixed.
3. **Market's material.** Native's lit pixels are sunlit grass, ours dirt. With townh it is 0.88 already.

**Sun azimuth candidate closed (perf lane, build 56):** sun=198.8,34.1 puts hall_door's front in shade and lit falls to 0.33 (default 0.84, two-spot mean), so the harness's bearing stands. Market's lit varies 52-67 between identical shots, so judge lit at hall_door (0.75 of native, repeats within 1).
