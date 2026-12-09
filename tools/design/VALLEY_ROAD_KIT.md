# Road kit (R-127 asset 4): a road with an edge and a wet hollow

Builder flag `--road-kit`, off by default. Code: `tools/world/road_kit.py` (`fringe`, `hollows`, `seat`, `puddles`,
`xml`, `add`), the role `native_ground.ROAD_VERGE`, and their use in `native_ground` step 4f and in
`build_native_scene.py` after the tile bake. Tests: `tools/world/tests/test_road_kit.py`. Status: built and proven
offline (2026-11-28); not yet in any world build; the relay has the picture and decides on the puddles.

## The player moment

"The road I ride runs between ragged walls of tall grass and cow parsley, and where it dips there is standing water in
the wheel lines." Pillar: land with a story (a road that carts use and rain falls on).

## What was wrong (vc11, referee run 20261128_191715, `pair_hero@w_d067b_road_12`)

- The road is a flat grey band with a ruler's edge against a mown lawn. S5's verge keeps short grass only, on purpose,
  so tracks and footpaths read (D067).
- Nothing lies on it: no rut, no puddle. The rut decals drew as planks and were cut for 0.2 (D079); native's
  `decal_puddle_a` draws nothing in a built world.

## What the kit does

1. **Verge fringe.** An extra flora role `road_verge` on the free flat host slot `road` (as the wheat, the flower
   drifts and the wood margin ride theirs). Tall seeding grass in a yellowed and a green tone, the meadow's dark clumps,
   cow parsley, brown dock and tall herbs. It grows in broken runs (60 % of the length, 9 m noise) from the outer half
   of the road's worn margin to 1 m past the verge, about 3 m a side. Roads and highways only: tracks and footpaths keep
   their short verge.
2. **Puddles.** Native's own puddle meshes, prefabs `puddles_a/b/c` (material `puddles`; a plain mesh entity, used in
   571 native scenes). **Not decals.** They lie only:
   - in a hollow of the road's own profile: the lowest point within 16 m each way, both rims at least 12 cm higher;
   - at most one wet place per 55 m of way;
   - where the ground is flat under the whole mesh within 5 cm and under 3 degrees, tilted to it, 2 cm over it;
   - not within 15 m of a settlement, not at a river, a ford or a bridge, not on a footpath or a pebble bed.
   A hollow holds one or two long pools on the wheel lines (2.9-4.1 m by 0.9-1.2 m) and, on a road, every other time
   a round one. A track gets wheel-line pools only.

Needs `--road-paint-tiers` and `--flora-side-masks` for the fringe; without them the puddles alone, and the log says so.

## What it does not do

- **No ruts.** Lengthwise ruts need a working decal (S5's run-time rut texture, D079 option B) or a strip mesh of our
  own in the 0.3 asset pack. The first picture tried the long puddle drawn out to a 5 m rut: the texture's rim smeared
  and it read as a sliver, so the rule keeps each puddle within 1.8 times its own shape.
- **No change to the road's surface.** Ref 01's dark trodden mud is S5's `--road-surface`.

## Cost

- Fringe: sum of density squared 4,573 (the meadow mix is 4,355; the wheat the R1 ride crosses is 4,900), on about
  60 % of two 3 m bands along roads and highways. The grass is `flora_grass_a`'s light summer mesh (97 triangles).
- Puddles: 1-3 entities of 7 triangles each a wet hollow; a guess of a few hundred over the valley. The build log's
  "road kit:" line prints the real count and what was left out.
- No new mesh or texture. **Not measured in game.**

## Proof so far (offline only)

- `python -I tools/world/tests/test_road_kit.py`: 14 tests. A dip is one hollow, a slope or a level road none; puddles
  lie in the hollow on the wheel lines, the same every time; every corner of a tilted puddle stands on the ground
  (turned as the builder reads `rotation_euler`); none on bumpy or steep ground, at a settlement, river, ford, bridge
  or footpath; tracks get wheel lines only; the fringe never stands on the carriageway, in water or past its band; its
  kinds are native streamed kinds.
- `tools/world/tests/test_wood_edge.py` holds every extra role, this one included, to streamed kinds.
- **The preview** (`tools/assets/flora/patch_data.py --road-scene off|on [--road-tex T]`): a road through meadow with a
  hollow 16 m ahead, the fringe and puddles laid by the rule's own functions. Sheet:
  `roadmap/assets/road_kit_sheet.jpg` (coordinator notes), beside KCD2 reference 01.
- Read beside reference 01: the fringe gives the road its ragged edge. The puddles in the preview are shape and place
  only; the sheet's panel 5 shows the texture the mesh draws.

## Risks, and what retires each

- **The puddle's look on our terrain.** Its material is `modulate` with alpha blend: proven in native scenes, not on
  our ground. The first build's road shots (`d067b_road`, `valley_sargot_from_road`); if it reads wrong, the fringe
  stays and the puddles go (they are one call in the builder).
- **The fringe hides a road's edge from far off.** It is 3 m from the centre line at its nearest and broken; the same
  shots answer it.
- **Frames along a road.** The R1 ride's windows on the road legs.
- **A fringe kind in a rock or a settlement.** The role's mask is cleared by the settlement and water steps like
  every flora role; an extra's mask is proven for streamed kinds.
- **D125** (the engine drops the turn and size of flora-cell pieces) does not touch either part: the fringe is layer
  flora, the puddles are entities with a transform.

## Not checked

- Anything in game.
- The count of wet hollows and puddles on the valley's real roads (the build log prints it).
- The world inspector on a built world with the flag (its floating rule should list no puddle).
- Whether a road's hollow often coincides with a stream the river test does not see (a brook without a water plane).
- Seasons: the puddles lie in every season, summer droughts and frost included.

## Round 2 (2026-11-28, the relay's decision: A, with the flag split)

- **Flags:** `--road-kit-fringe` and `--road-kit-puddles`; `--road-kit` is both. A bad puddle look can be dropped
  without touching the fringe.
- **New rules:** no puddle within 9 m of another way's centre line (where ways meet); on a track the pools are
  narrower (0.8-0.95 m) and closer in, so their rim stays inside the 1.3 m carriageway; a track gets no round pool.
- **Checked on vc11's real roads and fine ground** (`python -I tools/world/road_kit_check.py <module> <scene>`: the
  rule run as the builder would, then every puddle checked again on a finer net): **167 puddles in 108 wet hollows on
  234 km of ways** (3 on highways, 44 on roads, 120 on tracks). Worst: floats 0.061 m (limit 0.10), buried 0.020 m
  (limit 0.06), tilt 2.93 degrees (limit 3), every rim inside its carriageway by 0.03 m or more, none on a ford or a
  bridge. Findings: 0. Left out by the rule: 64 hollows at settlements, 52 where ways meet, 167 puddles on ground not
  flat under them.
- **This is not the inspector's plan pass.** The builder's `--stop-after-plan` is on the inspector's branch, not on
  this one, and a plan does not hold the roads' pieces. The check reads the built world's own tables instead. It does
  not read the rivers' water: the builder's river test runs only in a build (the check prints 0 "at a river").
- **Where to judge the look:** the tour shot `valley_sargot_from_road_12` (camera 4769, 4809). vc11's nearest wet
  hollow is 17 m from it at 4753, 4800: one round pool and two wheel-line pools. The worry to settle there: the native
  mesh's texture is a pale muddy pool with a rim of stones, which may read as a dry mud patch, not as water.
