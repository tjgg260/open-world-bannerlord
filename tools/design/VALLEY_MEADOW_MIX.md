# Meadow mix (R-127 asset 1): a fuller meadow, a grazed pasture, flowers in drifts

Builder flag `--meadow-mix`, off by default. Code: `native_ground.MEADOW_MIX_OPT` and `FLOWER_DRIFTS`, and the drift
step in `land_growth_build.paint`. Tests: `tools/world/tests/test_meadow_mix.py`, `tools/world/land_growth_build_test.py`.
Preview tool: `tools/assets/flora/`. Status: built and proven offline (2026-11-28, two rounds); accepted by the relay
for the next combined build; not yet in any world build.

## The player moment

"I ride out of Sargot past the flocks. The pasture is a short green sward, cropped unevenly, with a few thistles. Past
the hedge the hay meadow stands knee-high in two greens, and across it lie drifts of yellow and white flowers, with
plain grass between." Pillar: land with a story. The grass shows who uses the ground: grazed here, mown there.

## What was wrong (vc11, read from the world's own `scene.xscene`)

- **The meadow** (`ng_meadow_grass`: hay meadow, wet meadow, fallow, balks, headlands) had one grass tone, no flower
  kind, and grass capped at 0.85. It carried 0.43 plants a m²: tufts on a flat green texture.
- **The pasture** (`ng_short_grass`: pasture, commons, verges, yards, olive ground) had **no grass blade at all**. Its
  flora was dark dry plants, stones, a shrub and the Sturgian green mix, 0.14 plants a m². This is the audit's
  "large flat lawns with no grass or flowers".

## What the mix does

Everything is native: TaleWorlds' own flora kinds, tinted and mixed the way its own layers do it. The survey of all
3,865 native layer entries is `tools/assets/flora/layer_flora.py`.

**Meadow**
- Grass in two tones, a deeper green for 55 % and a light yellow-green for 45 %, at 0.70-1.15 (native meadow
  `battle_terrain_021` runs to 1.20), and 1.9 times the grass count.
- A thin scatter of cow parsley, mallow, daisies, sage and poppies (densities 10, 9 and 8).

**Pasture**
- A short grazed sward: grass at 0.45-0.72 in a light and a darker tone (densities 50 and 38, 0.59 tufts a m²).
- The brown tussocks (`flora_dry_plant_f`) cut from 22 to 7 and the tall dark weed (`flora_dry_plant_i`, to 2.5 m)
  from 13 to 4.

**Flower drifts** (round 2, the relay's eye: "drifts, many of one kind together, mostly yellow and white, with gaps")
- An extra role, `flower_drifts`, built the way the corn strips' wheat is: its meshes ride a flat slot's layer
  (`grass_flat`) and its coverage is that slot's flora side mask.
- Kinds: `valley_plant_b_only` (a low yellow and orange cluster) at 30, `artemis_white` (white; 42 native layers,
  median density 16) at 26, the valley flower mix at 14 and cow parsley at 14.
- Not `artemis_yellow`, native's one pure yellow kind: its view distance is 5,000 m with no fade, which the builder and
  the engine treat as a far kind. An extra role is proven for streamed kinds only (`test_wood_edge.py` holds that).
  A yellow kind of our own (the same mesh at a 150 m view) is a follow-up; it needs one build to prove.
- `land_growth_build.paint` lays a drift where a slow noise is high: 30 % of meadow ground at a 30 m wavelength, 14 %
  of pasture at 22 m. A drift is a place on the map, 15-40 m across.
- Needs `--land-growth` and `--flora-side-masks` (the valley build has both). Without them the mix builds without
  drifts and says so.

**Colour** (round 2: "ours is a dull grey-green, the reference a fresh yellow-green")
- It is the textures' hue, not their brightness, and not mainly the preview's light. The grass atlas's own mean is
  74, 79, 46 sRGB; reference 10's meadow is 75, 81, 35. Equally bright, less blue.
- Every native green flora texture is as grey: green over blue is 1.6-1.9, the reference 2.3. The brightest native
  grass texture is `grass_terrain_a_d` (75, 93, 49), a Sturgian kind.
- So the fresh green is a tint: the light tone cuts blue to 0.74, which gives 74, 79, 34. Native does the same on its
  own layers (`grass_b` at 0.774, 1.000, 0.632). `tools/assets/flora/grass_colour.py` prints these figures.
- What the engine's light and shader add on top is not known offline.

The mix changes what grows where a role is painted. It does not change how much land the painter gives the role: the
palette takes each role's flora vector from the role without the mix.

## Cost

The engine places 150 × density² plants a km², so cost goes with the sum of density²:

| Ground | Today | With the mix | Inside a drift | Average with drifts |
|---|---|---|---|---|
| Meadow | 2,705 | 4,355 | 6,323 | 4,945 |
| Pasture | 945 | 4,365 | 6,333 | 4,641 |
| Corn strip (wheat, for scale) | 4,900 | 4,900 | | |

- On average both grounds come up to a corn strip's count, which the R1 ride crosses inside the frame bar today. Inside
  a drift the count is 1.3 times a corn strip's.
- The added grass is `flora_grass_a_non_shadow`, whose summer mesh is its light one (97 triangles).
- No new texture or mesh. One more flora side-mask plane on the nodes that hold drifts (the wheat's is the precedent);
  its size was not measured.
- **Not measured in game.** The user's rule (11-03): lusher grass is fine if it costs no frames, and grass tests are
  frame tests first. The first build with the flag reads the R1 windows over pasture and meadow. If they fail, the
  dials are `mesh_count_scale`, the pasture's two densities, and the drift shares.

## Proof so far (offline only)

- `python -I tools/world/tests/test_meadow_mix.py`: 8 tests. The layers come out as designed from the game's own
  scenes with vc11's switches; the counts above; two seeds for two tones; the drifts hold only their three kinds; every
  season keeps to the 15-mesh cap; the flag is in the palette key and the world's flags file.
- `python -I tools/world/land_growth_build_test.py`: drifts lie only on meadow and pasture sward (14 % of it in the
  test run), and every other plane is as without the role.
- **The preview** (`patch_data.py --mix --drifts meadow|pasture`, then `patch_render.py`): a 60 m square of each
  role, scattered by the engine's count rule with the game's own meshes and textures, drawn in Blender from 1.7 m.
  - Sheets in the coordinator's shared notes: `roadmap/assets/meadow_mix_sheet2.jpg` (round 2) and
    `meadow_mix_sheet.jpg` (round 1). Each shows today, the mix, and KCD2 reference 10.
  - Calibration: today's pasture in the preview matches the flat green ground behind the wheat in the game shot
    `Hybrid\screens\grasspop_003_c.png`.
- Read beside reference 10: the meadow now has drifts of yellow and white in a two-tone sward. The pasture reads as
  grazed turf, though ground still shows between tufts at this budget. Both are still plainer than the reference.

## How to build with it

Add `--meadow-mix` to the valley build line. It is a palette-key change, so terrain palettes and flora masks rebuild.
To turn it off, drop the flag and rebuild.

## Risks, and what retires each

- **Frames on pasture and meadow:** the first combined build's R1 windows.
- **The preview is not the engine:** no grass shader, wind, light or fog, and a uniform scatter where the engine has
  its own pattern. The first build's eye-height shots at a pasture and a meadow, beside the sheet.
- **Two flora masks on one texel** (the sward's and the drift's): the wheat rides bare soil, so this stacking is new.
  The first build's shot of a drift shows it.
- **`short_grass` is map-wide:** outside the valley it is also the Nord ground. The flag is for valley builds until the
  whole map is looked at.
- **Seasons:** each kind brings its own fall and winter meshes. Only summer was drawn.

## Not checked

- Anything in game: look, frames, the stream's rebuild time with the larger records.
- The world inspector: its rules judge a built world, and none was built.
- Spring, fall and winter.
- Drifts on ground the land-growth run does not paint (native-converted meadow gets none).
- `colony_radius` is left at 0: the engine's rule for it is only partly known.
