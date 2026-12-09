# R-121 light: the Sargot slice's light and air (weeks 1-2)

Owner: the light lane (branch `claude/r-121-slice-light`). Pillar: **light and air** (VISION_SARGOT_SLICE.md). Earlier
light work this builds on: LIGHTING_OWN_BAKER.md, the light-2 status (shared notes `light2\LIGHT2_STATUS.md`), memory
lighting-own-baker, light-shipped-world, native-light-and-pairs, countryside-lighting-verdict.

## Player moments
1. **Sargot at noon (the baker):** I walk into Sargot's market at noon. The shade under the eaves is soft and takes colour
   from the walls; the street has depth, not the flat grey of a lit-nowhere world.
2. **Golden hour:** at half past six I come over the rise. The low sun turns Sargot's walls amber, the fields throw long
   shadows, and the sky behind the towers is warm, not midday blue.
3. **Valley mist at dawn:** at six the river valley below Sargot is full of white mist, the town's roofs standing above it.
   By nine it has burned off.
4. **Chimney smoke:** thin smoke rises from Sargot's and the villages' chimneys and leans with the wind. From a distance it
   tells me people live there.
5. **Truly dark nights:** at midnight, away from town, I see little beyond the moonlit road. Sargot's torches and windows
   are warm pools, and my own torch matters.

## State on 2026-11-22
- **The shipped light is on:** baked_gi, light_window (+ sky, sun, fill worker), light_tiles, light_native_probes,
  atmo_photo_presets, night_dark, torches, cloud_shadows, sky_own=5. On the shipped world (hyw) Sargot's core is lit by
  native's own probes, to the digit (light-2, 11-13).
- **The slice window has no light at all.** rm89 (and rm89g, rm89g2, rm89lg) are window builds, which drop
  `--prt-pilot`. So they carry no prt_data.bin: "baked GI ON: not loaded, no prt_data.bin in ...cwe_naval_rm89lg" (run
  20261121_203536), and the light window, its tiles and native's store never start (no "prt window" or "probe tiles" line).
  **Every slice shot so far is under the no-GI fallback** (the "flat, no depth" the user saw on 11-01 and 11-04).
- **Fix, offline:**
  - `tools/world/window_light.py` writes a window's Sargot grid (prt_data.bin, prt_window.bin, prt_pilot.txt) from its
    parent's, shifted by the window origin. On rm89 from hw4 it is exact: box shifted by (-11396, -16280, 0), 0 values
    differing in 1.13 M cells, the same 8,349,940 bytes.
  - The builder's proxy and native-store stages run on the window as they are (window-local throughout). On rm89 into a
    scratch module (11-22, no game, nothing written to the Hybrid module):
    - `settlement_frames.py`: 67 frames, every one equal to hw4's shifted by the origin (0.000 m, 0.0000 deg, dz 0.000).
      4 failed: ports with no centre scene.
    - `prt_native_store.py`: 21 settlements, 1.54 M probes, 955 blocks, 0.21 GB, 31 s. hw4's store holds the whole map at
      1.9 GB.
    - `proxy_stage.py`: 108 MB in 45 s.
  - So the window build's note that `--prt-pilot` "only works on the whole map" is wrong. Keeping it costs a window build
    about 80 s and 0.32 GB.
- **light-2's open items (shipped world):**
  - The market and main street read 0.71-0.75x native at 18:00. It is not the probes (native's to the digit). Our sky at
    18:00 is 1.2-3x native's and lowers the exposure; next suspect, the preset's fog in-scatter (B3, never run).
  - The sun-height cap (`atmo_sun_height_cap_deg`, off) is not a default: the streets go darker, because native's 13:00 sun
    stands in the world's north.
  - Cloud shadows are deeper in our towns than in native's: the shader fades them by absolute height, and our towns stand
    ~260 m lower. `cloud_shadow_town_height` (off) is untested.

## Plan and costs (producer's estimate)
| # | Item | Work | Game runs | Frame / memory | Days |
|---|---|---|---|---|---|
| 1 | **Window light on the slice** (critical path: every slice look judgment depends on it) | install the three files on the rebuilt rm89 (or the window build line keeps `--prt-pilot town_V1`); a check in the window build that fails a window with no prt_data.bin | 1 (packed with 2, 3, 5's baselines) | as shipped; the window's store ~0.2 GB instead of 1.9 GB | 0.5 |
| 2 | **Golden hour** 17:00-19:30 | pair at 18:30 against native's Sargot and kcd2_refs 11; levers: the sky's dusk radiance and warmth (own sky; the hybrid lane's v16 never reached main), the fog in-scatter (B3) | 2 | none (atmosphere values) | 2 |
| 3 | **Valley mist at dawn** | extend sea_fog's "morning mist on water" over the river valley round Sargot: dense, low (high falloff), from dawn, gone by ~9, by season and weather | 1-2 | none (fog values) | 1.5 |
| 4 | **Chimney smoke** | native `prt_smoke_flue_short` / `_tall` (no native scene places them) on the chimney tops of houses within ~300 m, streamed near only, capped; a data step finds the chimney tops per house prefab | 2 | budget 0.3 ms main thread, emitters capped | 3 |
| 5 | **Truly dark nights** | night_dark is on; tune against native at 23:00 and a night reference (kcd2_refs has none: a decision) | 1 | none | 1 |

The weekly side-by-side: Sargot at noon, dusk and night against native's own Sargot and the KCD2 shots.

**Order:** 1, then one packed run that proves 1 and takes the baselines for 2, 3 and 5. Then 3 and 2 (fog and sky values:
same-load variants), then 4 (new entities: its own frame check), then 5.
**Cut list, if time runs short:**
- smoke for Sargot only (no villages);
- mist in summer dawns only;
- the sun cap stays off.

## Risks and the check that retires each
- **A window rebuild that moves Sargot** (another level or origin) would leave the grid off. `window_light.py` refuses
  unless the pilot's row moved by exactly the origin, at the same level; run 1 reads "prt window: ON" and dumps the probes.
- **Light pairs are invalid unless both halves log the hour's sun** (native-light-and-pairs). Every pair names its sun
  and GPU limit.
- **Fog is one height fog for the scene.** Valley mist must not fog the hills: it is anchored at the river's height with a
  high falloff. Checked from the hill road above the valley, not only from inside it.
- **Smoke's particle cost at 2,000 fighters:** emitters near only, capped, and dropped in big battles (as AnimLife's
  `anim_battle_agents`); frame pair on R1.

## Correction (2026-11-22): the first window_light.py mis-lit four windows
- **What I got wrong.** 36ca6867 copied the grid files but never set `gi_data_exists=false` in the window's scene, the one
  xscene edit `prt_regrid.install` makes. The files were exact (and still are: rm89c3's grid, window, pilot and proxies are
  byte-identical to the scratch copies); the world was not "lit like the shipped one", as I had reported.
- **Effect:** in rm89c, c2, c3 and w1 the engine loaded the grid itself with the template's prt_multiplier 0.70 and fallback
  (28, 8, 27) where our load sets 1.00 and (18, 199, 3). Runs 20261122_013426 and 20261122_025708: "LOADED by the engine at scene
  load ... prt_multiplier 0.70". Shipped-world run 20261121_170950: "LOADED by our load ... 1.00". Looks judged on those worlds
  before 09:46 were at 0.70.
- **"gi_data_exists 1" in the log is not proof of anything:** the unlit rm89lg printed it too. Read the NEXT line (loaded by
  whom, multiplier, fallback), "prt window: ON" and "native store".
- **Fixed:** 2fc997d7 sets the property (scene.xscene and .baked; the engine reads the first, stream_settlements.py rebuilds it
  from the second) and adds `--check`, which passes hw4 and fails the bad worlds; test_window_light.py, 9 checks. rm89c3 was
  patched by faster-builds-2 at 09:46 and passes; rm89c, rm89c2 and rm89w1 still fail. A patch to a built world changes the files
  the terrain shader stamp binds, so its next load is shader-cold.
- **Not shown:** that 0.70 is the dark noon ground of 025708. Its E1 picture has no shadows at all, which also fits a cloud's
  shadow. Run L1 separates them.

## The dark noon ground: cause, levers and the recommended default (light lane 4, 2026-11-22; runs L2-L5 on rm89d1)

**What the player gets.** Today, at noon under a bright sky, the fields lie in dusk light: no shadow under a cart, grass the colour of mud.
With the fix the same fields are sunlit, with crisp shadows, and now and then a cloud's shade slides over for a quarter of a minute.

**Cause.** The shader multiplies every pixel's sun by saturate((t - 0.5) x contrast + 1 - amount), t from the engine's cloud_shadows texture (mean 0.686).
Native's noon preset is amount 0.75 / contrast 5. Our own sky (sky_own=5, OwnSky.CloudField, 69abdc1e, 11-07) overwrites those two fields with 0.9975 / 2 so
that its DRAWN clouds look like native's. The log's "photo preset's own (0.75 ...)" is read before that write. "Keeping native's 0.75" (the RELAY's
decision) never took effect: the ground never had it.

**Letters.** A = as shipped (preset switch 0). B = `sky_own_shadow_preset=1` (the ground keeps the preset's own numbers; same drawn sky). F = B with
`sky_own_shadow_floor=0.25` (a cloud leaves at least a quarter of the sun). C = 2, a test (no cloud shadow at all). Ground = lower half, median luma.
Every figure's shot has its own .atmo proof (A 0.9975 / 2, B 0.75 / 5, F heights -25000..75000, C 0).

| Run | Spot, hour | A | B | F | C | Native | Note |
|---|---|---|---|---|---|---|---|
| L2 20261122_122226 | N1 near 12 | 42 and 67 | 80 | - | 99 | - | C / A 2.33; sky luma 1.00 |
| L2 | W1 near 12 | 52 and 33 | 68 | - | 84 | meadow lit 90 | same material as native's meadow (ground_grass_a_d) |
| L2 | W4 near 12 | 47 | **33** | - | 84 | - | B darker than A: a cloud core was overhead |
| L2 | E3 near 12 | 47 | 93 | - | 93 | - | C / A 1.97 |
| L2 | E1 ride 12 | 45 | 85 | - | - | - | |
| L2 | N1 near 10:00 | 53 | 80 | - | - | - | |
| L2 | Sargot seam000 13:00 | 65 | 81.5 | - | 81.5 | 78 | same camera, native's own ground |
| L2 / L4 20261122_125023 / L3 20261122_123847 | N1, scene second 28 (same cloud, core) | 42.3 (L2) | 42.3 (L4) | 56.1 (L3) | - | tree shade 28-32 | F / B 1.33 (predicted 1.25-1.4) |
| L3, L4 | N3 near, core | - | 40.9 and 40.9 | 76 (not the same second) | - | - | right direction; not a clean pair |
| L3 20261122_123847 | seam000 18:00 | 29 | - | 37 | - | 56 | native's 18:00 sun stands elsewhere |
| L3 | N1 ride 18:00 | 29 | - | 35 | - | - | |

**How well it explains the shots.** The formula with nothing free (wind and clock from the log) gives r 0.954 over L2's 18 hero shots: sun under 0.1 -> ground 36,
0.25-0.5 -> 53, full -> 88. 28 older noon shots of three runs: r 0.74, p 0.0005. L3 from scene second 230 on does not follow it (r 0.13; 0.76 if its clock ran 15 s
late, fitted afterwards), so L3's W4 and late N1 rows are not used as evidence.

**Ruled out.** Albedo (painted ground 0.062-0.102 at all 24 spots, dark or bright; native's layers 0.05-0.11). Ambient (our sunless ground 32-42, native's tree
shade 28-32). Exposure / tonemap (the sky's luma does not move between A and C; a sky 36 % dimmer does not move the ground, L4).

**How often a place is still dark** (computed from the texture, our 13.9 km pattern drifting 12.5 m/s, ground at 55 m; NOT measured over time in a run):

| Hours | | Mean sun | Time under 0.15 of the sun (ground ~36, "black") | Under 0.35 (ground ~55 or less) | Full sun (over 0.9) |
|---|---|---|---|---|---|
| 11-13 | A | 0.41 | 10.3 % | 34 % | 0 % |
| | B | 0.88 | 3.1 % | 6.2 % | 74 % |
| | F | 0.90 | **0 %** | 3.5 % | 75 % |
| 10, 14 | A / B / F | 0.34 / 0.72 / 0.78 | 12.3 / 7.4 / **0** % | 48 / 15 / 8 % | 0 / 40 / 43 % |
| 9, 15 | A / B / F | 0.46 / 0.87 / 0.89 | 1.2 / 0.9 / **0** % | 18 / 3 / 1 % | 0 / 63 / 66 % |
| 7-8, 16-18 | A / B / F | 0.74 / 1 / 1 | 0 % | 0.3 / 0 / 0 % | 6 / 100 / 100 % |

At noon a pass under 0.35 comes about every 8 min with B (median 18 s, one in ten over 68 s) and every 12 min with F (median 14 s, one in ten over 56 s).
So the kilometre-wide shadow does not disappear; with F it never goes below a quarter of the sun.

**Recommended default: `sky_own_shadow_preset=1` with `sky_own_shadow_floor=0.25`.** B alone leaves 3-7 % of midday time at the same black ground this defect
was filed for (W4, 33). The floor takes that to zero and costs a little drama. 0.25 sits under native's own 0.34 at Sargot (its scene stands at z 340, where the
shader's height fade leaves that much). Cost: no frame cost expected (one more texel read in the sky shader, two more floats written); one run-time compile of the
sky shader the first time after an update, as for every sky change. Both stay 0 in the profile until the relay says otherwise.

**Does it change the shipped 0.1.x world? Yes, if it ships on.** v0.1-alpha, 0.1.1, 0.1.2 and 0.1.3 all have sky_own=5, atmo_photo_presets=1 and the same gains
(1.33 / 0.4 / minimum 0.5), and the same write (checked in each tag's source and profile). So every released version has had this since 0.1. A player would see
every outdoor day from 9 to 15 become about twice as bright on the ground, sharp shadows return, and 16-18 and 7-8 gain the missing quarter of the sun; the
drawn sky does not change. It is a whole-world look change, so it belongs in a release's playtest, not a silent hotfix. Today's players can get most of it now
with three lines in battle_settings.txt: sky_own_cover_gain=1, sky_own_contrast_gain=1, sky_own_cover_min=0 (fewer clouds drawn: about 15 % cover, run
20261107_125128; not run as a set).

**Side results.** `atmo_cloud_shadow_amount=0` never meant "no shadow" with sky_own on (it became 0.5 / 2). W4's near-black strip (D033) = native's ploughed
soil (albedo 0.030) under a core. W1's dark band behind the gallows is NOT a cloud shadow (there with C, L2-L4), does not move with the sun (90, 180, 270, L3) and
did not change with set:interiors=0 (L4; whether that removes the pockets was not proven): open, D033. Parked as they are, per the relay: hearth_smoke=0 (cause found
offline, SMOKE_OFFLINE.md in the shared notes: the test cameras hid most emitters, and at the one open spot the campfire, a library effect_ref, draws flame and smoke at
145 m while four inline-effect prefabs draw nothing; a library effect is proposed), sky_own_dusk_match=0 (18:00 main street's sky 239 -> 184, blown
0.37 -> 0.015, ground and noon unchanged, L5 20261122_130201; the drawn clouds then look too white).

## L6: the missing proof (2026-11-22; branch 6bb0913e / ef3bf060, world rm89d1)
**Same cloud, same camera, off / on** (run 20261122_141320, 12 of 12 shots; sky_own_cloud_speed=0.00001 froze the field, every proof field right; A2 repeats A to 0.1):

| Spot | Texture | A | B | F | A2 | Read |
|---|---|---|---|---|---|---|
| N1 near (under a core) | 0.436 | 42.3 | 42.3 | 56.1 | 42.2 | the floor: F / B 1.33; B alone leaves it as dark as shipped |
| W4 near | 0.698 | 55.5 | 83.8 | 84.0 | 55.5 | B / A 1.51; the floor changes nothing in the sun |
| E3 near | 0.752 | 69.6 | 92.7 | 92.8 | 69.5 | B / A 1.33 |

All nine predictions of L6_PREDICTIONS.md met. Every "not checked" of the floor (one spot, two runs) is closed by it.

**R1 ride, 12 windows of 360 m, realpace, 9:00-12:24, -GcHighMemPercent 99** (arms: main 694f440b + the window line only 20261122_153208, off 20261122_143513, on = preset 1 +
floor 0.25 20261122_145440; other lanes' runs stood between them; the campaigns diverge, so men by the road differ):

| | mean | p95 | p99 | worst | over 100 ms |
|---|---|---|---|---|---|
| main, windows 1-10 (frame-weighted mean; mean of the windows' p95 / p99) | 19.07 | 24.5 | 34.0 | 84 | 0 |
| off, 1-10 | 18.61 | 25.2 | 35.4 | 128 | 1 |
| on, 1-10 | 18.81 | 24.1 | 33.2 | 71 | 0 |
| main / off / on, window 11 | 20.2 / 18.6 / 21.5 | 24.6 / 22.7 / 29.7 | 38.2 / 35.0 / 39.7 | 43 / 79 / 71 | 0 / 0 / 0 |
| main / off / on, window 12 (into Sargot) | 26.3 / 19.8 / 24.1 | 49.6 / 26.5 / 42.4 | 71.2 / 32.9 / 56.9 | 379 / 42 / 107 | 4 / 0 / 1 |

- **Off matches main:** per window the off arm is 1.1 ms under main on average (p95 -1.5), no window worse than main by more than 1.4 ms mean.
- **On costs nothing measurable:** against main -0.3 ms mean (window by window -2.2 to +1.3), p95 -0.5. Windows 11-12 are noisy in every arm; main is the worst of the three there.
- **Not mine, for whoever owns R1:** main alone has frames over 100 ms at 4127, 4129, 4140 m and one of 379 ms at 4262 m (riding into Sargot).
- **Shader:** cwe_sky.rs v16 is compiled at run time from the module's Shaders folder (2 compiles per session in each arm); no pack holds our compiled sky, so nothing is stale. A release
  package must take cwe_sky.rs from the same build as the DLL (the csproj copies it).

## L7: library smoke and the dusk glow fix (run 20261122_163333, rm89d1, branch claude/r-121-slice-light-5 b5e40201, 14 of 14 shots, clouds frozen)
**Dusk (sky_own_dusk_match=1, v17): all ten pass rules met, A2 repeats A, noon untouched.**

| | A (0) | B (1) |
|---|---|---|
| N1 ride 18:00: sky median / brightest 2 % | 215.5 / 253.1 (255, 255, 239) | 137.8 / 216.2 (235, 216, 171) |
| main street 18:00: blown share of the sky | 0.384 | 0.002 (native 0.00) |
| N1 ride 19:00: sky / brightest 2 % | 140.0 / 190.5 | 106.6 / 153.7 |
| N1 ride 12:00: sky / ground | 167.9 / 62.0 | 168.7 / 62.0 |
| ground at 18:00 (N1 / main street), 19:00 | 34.7 / 21.1, 20.8 | 34.7 / 21.1, 20.7 |

Beside kcd2_refs 11 it is better, not there: the sky and warm clouds now read as evening, but our land at 18:00 is a dark orange-brown (34.7; native's main street 29 against our 21), where
the reference keeps green shade and sunlit trees. That is the ground's light at dusk, not the sky. Not a store-page shot.

**Smoke: two library effects are seen at 6 of 6 marks (the control burning_campfire, and battleground_smoke_mid); psys_burnt_wood_smoke at 0 of 6 (diff 1-2.5: drawn, far too thin).**
Looked at close: battleground_smoke_mid is a dense blue-white puff from a point, steam from a kettle, not hearth smoke; the campfire's own smoke (grey, wispy, leaning) is right but brings
a burning fire on the thatch. So the path works and the look doesn't: no store-page shot, the switch stays 0. Next (not run): psys_burnt_wood_smoke with
ParticleSystem.SetRuntimeEmissionRateMultiplier (about 6x), or the campfire effect by name (psys_game_campfire) with its fire emitters off. Then a frame pair.
**Not checked:** smoke in motion, at dusk or in wind; its frame cost; dusk match at 17:00, 20:00, dawn, rain, winter; the dusk match on the shipped world.

## L9: the dusk land, and smoke's last try (run 20261122_170341, rm89d1, fc45fe1d, 22 of 22 shots, clouds frozen, no engine error)
**What browns and darkens the land at 18:00 (offline, then this run).** Nothing of ours: the block is native's to the digit and native's own meadow goes as brown (R:G:B 2.15:1:0.05 at
18:00 against 0.76:1:0.18 at 13:00; ours 2.5). Its sunset presets hold the sun at (1, 0.45, 0.08), and at 350 of 1000 a 12-degree sun gives flat ground about a fifth of noon's. The
levers act as built (the dumps: sun colour (1, 0.717, 0.370), intensity 350 / 700, the window's sky colours changed), so this is proof of the cause, not only a model.

Levers: A off; S = `atmo_dusk_sun` 1; K = S + `atmo_dusk_sky` 1; G = K + `atmo_dusk_sun_gain` 2. All with the dusk match and noon's shadow fix.

| 18:00 | A | S | K | G | KCD2 ref 11 |
|---|---|---|---|---|---|
| N1 ride R:G / luma | 2.79 / 35.4 | 1.80 / 40.0 | 1.36 / 39.1 | 1.59 / 55.0 | sunlit field 1.22 / 110, shade 0.37 / 33 |
| V72 village | 3.16 / 18.3 | - | 1.49 / 20.1 | 1.66 / 27.5 | |
| main street R:G / luma / blown sky | 3.08 / 20.2 / 0.002 | - | 1.54 / 23.2 / 0.017 | 1.92 / 33.6 / **0.137** | native main street luma 29 |
| seam000 | 2.55 / 36.5 | - | - | 1.32 / 64.9 | native 56 (a slope facing its sun) |

**Rules: 6 of 9 passed.** Passed: noon control, A2 = A (drift 0), G's luma, the sky under S and K, 17:00, 19:00 never redder (2.10 -> 1.54). **Failed:** S's R:G (1.80, predicted 1.9-2.3), K's R:G (1.36,
predicted 1.5-2.0: the levers are stronger on colour than my model), G's blown sky in Sargot (0.137 against 0.05).
**Read, by eye beside ref 11:** K gives the fields a believable green evening. But it takes the amber out of Sargot (the shaft by the tower, the walls), which is the pillar's own
player moment ("the low sun turns Sargot's walls amber"). G burns the sky by the sun. So: none is recommended at 1, none is ready for the user.
**Recommendation:** all at 0. If the relay wants to go on, one value between (S + K at 0.5, gain 1.3) in ONE small run with both spots, the fields judged by R:G <= 2.0 and Sargot's street by
R:G >= 2.0 (it must keep its amber). That is a taste call (golden, native, against green, KCD2) that the user should make with a pair, and no pair here is fit to show.

**Smoke: PARKED (the relay's rule).** psys_burnt_wood_smoke at 6x is seen at 3 of 6 marks (just, 6x rule) but reads as small cyan-white puffs, not thin grey smoke; its 12x shot showed the same
emitters (the live rate reaches only new fires, so 12x is void). `hearth_smoke` stays 0; a frame pair was not run.
**Not checked:** the dusk levers in rain, winter, at dawn, or in Sargot's town light by night torches; K at 0.5; the frame cost of the levers (none expected: 6 floats at 4 Hz, one table blend).

## L11: the dusk land at a midpoint (run 20261122_184030, rm89d1, DLL 3f9e7661 = main, 12 of 12 shots, clouds frozen, no engine error)
B = `atmo_dusk_sun` 0.5, `atmo_dusk_sky` 0.5, `atmo_dusk_sun_gain` 1.3 (an effective 1.15 at weight 0.5: the .atmo reads 402, not the 455 I predicted; the gain is scaled by the lever's
own weight, my prediction missed it). A = all three at 0. Both with the dusk match and noon's shadow fix.

| 18:00 | A: luma / R:G | B: luma / R:G | A2 | Rule |
|---|---|---|---|---|
| N1 near | 29.7 / 2.64 | 32.5 / **2.05** | 29.7 / 2.64 | R:G passes (<= 2.2); luma 41-54 FAILS |
| E3 near | 21.1 / 2.10 | 21.8 / 1.44 | 21.1 / 2.10 | R:G down 31 %, passes |
| W4 near | 21.3 / 2.26 | 23.3 / 1.67 | 21.6 / 2.44 | R:G down 26 % passes; A2 drifts by 0.18 in R:G, FAILS its own drift rule |
| main street | 20.2 / 3.08 | 23.6 / **2.28** | 20.2 / 3.08 | keeps its amber (>= 2.0) and 0.019 blown sky: passes |

**8 of 10 rules passed.** What it shows: the midpoint keeps Sargot's amber (2.28) and takes the orange off the fields, without burning the sky. What it does not do: make the land lighter.
Shade still reads 21-23 (ref 11: shade 33, sunlit field 110): colour was one half of the gap, the shade's brightness is the other, and the sun's strength is not the lever for it
(it burns the sky: L9's G). N1 near's luma rule was set on N1 ride's base (35), a mistake of mine: it was 29.7.
**Not recommended as a default.** The colour levers can be used as `set:` words in slice runs if the relay wants them (0.5 / 0.5 / 1.3); all stay 0 in the profile.
**Next lever, offline first (not run):** the ambient floor (block 0xA8, `atmo_min_ambient_scale`, 0.75 at 18:00 against 1.0 at noon): it floors the shade's luminance without touching the sun, the
sky or the exposure, so it is the one native field that could lift shade from 21 towards 33. To read first: ambient_functions.rsh get_ambient_term_with_skyaccess, for what it does to a probe-lit pixel.
**Not checked:** 17:00, 19:00, dawn, rain, winter, the shipped world, a frame pair for the levers; the cause of W4's A2 drift.

## The ambient floor, offline: it cannot lift the dusk land (no run; 2026-11-22)
**Code.** ambient_functions.rsh (get_ambient_term_with_skyaccess, get_ambient_terms): the ambient L is the envmap or, with the light window, the PRT grid's colour; then `ambient = colour / L *
max(L, g_minimum_ambient)`. Block 0xA8 (0.75 at 18:00, 1.0 at noon, 0.0-0.3 at night). It only raises a pixel whose own ambient luminance is under the floor; above it, nothing changes.
**Our numbers at 18:00** (the light window's sky colours, the shot's .txt): luminance 10.5, 15.6, 30.0, 14.7, 13.2 per direction (mean 16.8), against a floor of 0.75. Noon: 67-128. So
outdoors it never binds; it could only in a place seeing under about 5 % of the sky (a house, a cave mouth, the foot of a wood).

| Spot | Prediction, 0.75 -> 1.0 (scale 1.33) | Against ref 11 |
|---|---|---|
| N1 near, E3, W4, main street, 18:00 | no change (within 0.3 luma); the floor is 14-40x under their ambient | shade stays 21-33, ref 33 / sunlit 110 |
| 12:00, same spots | no change (noon ambient 67-128) | - |
| the floor that would give shade 33 | about 13-35 (17-47x native), i.e. (33 / 21)^2.2 = 2.7 x the shade's own ambient | it would set ALL shade to one value: alleys, interiors, caves, under trees, and at noon wherever the sky is mostly hidden |

**Verdict: the floor fails offline, by 14-40x. No run was spent on it** (the prediction is a zero; CLAUDE.md section 1).
**The one idea left, NOT tried:** a small exposure lift at dusk (target -6.5, e.g. 0.5 stop = x1.41 on the land) with `sky_own_dusk_match` taking the sky back down by the same factor, so the
land lightens and our sky does not burn. Its risk is the sun's glow and bloom by the tower (no lever compensates those). It is the only term that scales the land as a whole.
**The dusk line stops here** (the relay's word). The 18:00 land goes to the wishlist, D048 in DEFECTS.md.

**The user's choice (2026-11-22, "B, B", two pictures):** noon `sky_own_shadow_preset` 1 with `sky_own_shadow_floor` 0.25 (run 20261122_141320) and dusk `sky_own_dusk_match` 1
(run 20261122_163333) are ON in the daily Sargot build (REQUESTS.md, R-121); main's profile keeps 0 until the next release. The 18:00 land stays on the wishlist (D048).

**Relay's decisions (11-22 13:0x):** preset 1 and floor 0.25 as `set:` words in slice runs; DLL default stays 0, no hotfix: a release playtest with the user's eye.
Dusk parked at 0. D033's bands stay with S5 / hybrid.

**Why the drawn clouds look white under the dusk match (offline, cwe_sky.rs).** The match scales only the sky gain. Each cloud's light has three parts: the sun
(sunC, from the engine's light, 350 at 18:00 against 1000: already right), and the zenith and horizon glow (zen x 2.2, glow x 1.4), both from sky_power fixed at 1000.
So the sky dims to 0.35 while the two glows stay at full, with the exposure 1.5 stops open: the brightest 2 % of the sky reads (255, 254, 229) at 18:00. Fix: the dusk
factor on sky_power itself (one line in the shader, one parameter already carried), so sky, zenith and glow dim together; the sun part keeps the warm edge. Noon is
unchanged (factor 1). Built as v17, run L7 above.

## Built
- `sky_own_shadow_preset`, `sky_own_shadow_floor` (above), `hearth_smoke` (HearthSmoke.cs; 0): smoke over the roof ridges of Vlandia's houses. None of native's
  twelve Vlandian house meshes has a chimney (checked mesh by mesh), so it seeps at the ridge, as through a thatch; native's prt_smoke_flue_tall, at most 16
  houses within 400 m, by the hour, none in big battles. Run L3 looks at it; a frame pair before it can be 1.
- `baked_gi_pilot` and `baked_gi_multiplier` (07abbc6e, 0acb21ef; both default 0, live). The first gives a grid the engine loaded
  the pilot's multiplier and fallback; the second holds the multiplier at a value, a test lever (0.7 = the old light). Compile 0
  errors, profile 988/0, not yet run.
- `valley_mist` (af714c57, default 0; Gameplay/World/SeaFog + SceneLook.MistOffset). The shader's fog is a true height
  fog (atmosphere_functions.rsh compute_volumetric_fog_amount integrates exp(-falloff (z - offset)) along each view ray).
  So at dawn the fog's height offset moves to the valley floor + `valley_mist_top_m` (8) with falloff 15 and density 25:
  thick in the valley, clear on the hills.
  - The floor is the lowest ground or water surface on rings 200 / 500 / 1000 m round the player.
  - It needs relief of 8 m or more, still air (`valley_mist_wind` 4 m/s), and a roll per 3 km and day
    (`valley_mist_chance` 0.6; x1.3 in spring and autumn).
  - It builds from 1.5 h before sunrise, is thickest 0.5 h after, and is gone 3.5 h after.
  - Values to set from L1's dawn shots.

## Runs
- **L1, run 20261122_103830** (rm89c3, cut short by its timeout at 10:37:42: 10 of 32 shots; sized at ~25 min, each shot took 243 s,
  the harness's whole wait for `hero@w`, which never streams). First check passed: "our load ran", multiplier 1.00, fallback
  (18, 199, 3). No engine error; world_scene.txt restored.
- **L1b, run 20261122_105033** (rm89c3, 8 of 8 shots in 10 min: most 24 s, two at 124 s because `town_V1@map` waited for a town 3 km off).
  First check passed.
- **Verdict on the very dark noon ground (E1, W1, N2 in 20261122_025708), corrected after L1c:**
  - **(Superseded by L2 above.) Cloud shadow is there, and how much it changes is not settled.** The run log says "cloud shadows: the photo preset's own (0.75, scale 0.270, speed 0.1500)":
    the preset sets the amount, and forcing it to 0 brightens E1. E1 read 42.2 (L1, 09:58), 42.2 and 43.2 (L1c, 11:0x), but faster-builds-2 found E3_near sunlit in
    run 20261122_025708 and dim in 20261122_113804 (rm89d1, light right, 1.00) at the same hour, so the pattern varies between runs. I called it "a passing cloud",
    then "not a passing cloud"; neither follows from the shots I have. The dark ground stays in rm89d1, with the light data right.
  - **The shadow is what makes it dark:** with the amount forced to 0 (atmo_cloud_shadow_amount=0) E1's ground goes 42 -> 88, W1's 42 -> 71. That lever
    also thins the drawn sky, so the figures are not shadow alone.
  - **Light data (the 0.70 multiplier): real, smaller.** Clouds off, same sky: ground -12 % (E1), -20 % (W1).
  - **cloud_shadow_max does not act with atmo_photo_presets on:** SkyLevers.Amounts returns early when CultureAtmospheres.PhotoActive. L1c's cmax05 /
    cmax0 (42.2, 42.3 against 42.2) tested a switch that cannot act. The preset's amount has no lever of ours to soften it; light-2's height effect
    (ours ~0.92 of a cloud's shadow, native's ~0.66) stays the only measured difference.
  - **W1 has a second fault:** the far ground behind the gallows stays near black in every variant; filed under D033 (look-qa) at the relay's word.
  - **Exposure: not shown, not excluded.**
  - **N1 at 06 and 19: cloud0 changes nothing (+0.4 %, +0.5 %); the sun is 12 and 2 degrees up.** No native shot for it.
- **L1c, run 20261122_111539** (rm89c3, 9 of 9 shots, 0 "not ready", 7.5 min). First check passed. The harness fix holds.
- **Sargot against native at 13:00 (clouds off, native's cloud state unknown), lower half:** main street mean 44 against 54 (0.82x), market
  62 against 56 (1.11x). Not a pass, not a defect by itself; the street's gap is the sun's bearing (light-2).
- **Dawn mist: still not visible (L1c).** It was on (valley mist 0.14-0.27, offset 9.9) and nothing in the picture changed at 5.5 h; the bright
  differences against 'off' are leaves and clouds. Nothing overwrites it: SeaFog.Apply runs after the photo presets. The likely cause is the hour: at 5.5 h (sun 7
  degrees) the fog's colour is close to the dark scene's. The dawn curve peaks half an hour after sunrise, when there is no light to show it; it should peak when
  the sun is up. Not changed yet.
- **Sargot against native at 18:00, lower half (ours / native):** main street 1.15x, market 1.08x; our sky 1.7x native's on main street (own sky).

  The frame row is rm89's recovered frame. The river mouth uses a map-metres frame (tx, ty = -origin).
