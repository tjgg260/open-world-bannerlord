# Bank and pond kit (R-127 asset 5): reed beds at the water's edge

Builder flag `--bank-kit`, off by default. Code: `tools/world/bank_kit.py` (`reed_band`), the role
`native_ground.BANK_REEDS`, and its use in `native_ground` step 4h. Tests: `tools/world/tests/test_bank_kit.py`.
Status: built and proven offline (2026-11-28); not yet in any world build.

## The player moment

"I come down to the river and the bank is a wall of reed taller than my horse's shoulder, plumes moving over the
water; I ride along it to the gap where the cattle drink." Pillar: land with a story (water you have to find your way
to).

## What was wrong (vc11, referee run 20261128_191715, `pair_hero@w_river_bend_s_12`)

- The lawn runs to the water and stops at a bare line. `countryside.py` puts one reed or stone pile every 12 m a
  side: a lone plume, not a bed.
- KCD2 references 03, 14 and 15: the pond's edge is reed, sedge and tall grass, with gaps.

## What the kit does

An extra flora role `bank_reeds` on the last free flat host slot, `settlement` (as the wheat, the flower drifts, the
wood margin and the road fringe ride theirs). The painter's inland-water step lays it where `reed_band` says:

- **in the shallows**, to 0.35 m of water; deeper water stays open;
- **on the low bank**, 4.5 m from the water's edge, where the ground is under 0.9 m over the water;
- **in beds with gaps:** 58 % of the edge, on a 16 m noise;
- not on a slope over 28 degrees, not on a settlement's own ground (its moat and quay stay native), not in a road's
  corridor (fords and bridge heads), not on the sea's beach.

Kinds: native's streamed reeds `flora_reed_a/c/d/e/f` (view 100 m, fading out), with tall sedge-green grass and the
meadow's dark clumps between. `countryside.py`'s lone reeds and bank stones stay.

**Not used:** native's own water plants (`flora_water_typha_a` bulrush, `_juncus_*` rush, `_rumex_a` dock,
`flora_water_reed_mix`) and `flora_reed_b`. They are far kinds (view 500-5,000 m, no fade) and an extra role is proven
for streamed kinds only. No lily pads: native has no such kind. No bank-mud decals (D079).

## Cost

- Sum of density squared 9,744: 1.5 clumps a m², twice a corn strip's. A bed is a strip, not a field: about 7 clumps
  a metre of bank, some 1,100 inside the reeds' 100 m view along a river with beds on both banks. The first picture, at
  4,688, was a thin scatter and not a bed.
- No new mesh or texture. **Not measured in game.**
- This takes the last free flat host slot. A further extra role needs a slot freed (the valley build may not use
  `dry_meadow` on `sand` or `nord_dry` on `earth_steppe`).

## Proof so far (offline only)

- `python -I tools/world/tests/test_bank_kit.py`: 6 tests. Reeds stand in the shallows and on the low bank only; open
  water stays open; a steep or a high bank carries none; beds have gaps; no water, no reeds; the role is an extra on
  its own host slot, off by default; reeds lead the mix.
- `tools/world/tests/test_wood_edge.py` holds every extra role, this one included, to streamed kinds.
- **The preview** (`tools/assets/flora/patch_data.py --bank-scene off|on`): a meadow falling into still water, the bed
  laid by `reed_band` itself. Sheet: `roadmap/assets/bank_kit_sheet.jpg` (coordinator notes), beside KCD2 references
  14 and 15.
- Read beside reference 15: the bed gives the wall of reed and plume. The reference's reeds are greener; native's
  mix has brown stems among them. The pond itself (still water, lilies, a plank stage) is not this kit.

## Risks, and what retires each

- **Frames along a river.** The R1 ride's windows by the Sargot river legs; the dials are the role's densities and
  `SHARE`.
- **The water raster is coarse (12.7 m).** The painter reads the water level from it, so a bed may sit a texel or two
  off a narrow brook's real edge, or miss it. The first build's `river_bend` shots.
- **Reeds through a bridge's deck or a mill's race.** Kept out of road corridors and settlements; other props on the
  water are not tested. The inspector's flora rules on the first build.
- **A reed bed hides the water from the road.** Wanted in places; the gaps (42 %) are the answer. The same shots.

## Not checked

- Anything in game.
- How many metres of the valley's banks take a bed (no build has run the mask).
- Winter: `flora_reed_a`'s winter variation is a snow tuft; the others keep their reeds.
- Whether the engine grows an extra role's flora on ground under a water plane (native grows none under its water;
  the shallows half of the bed depends on it; the dry-bank half does not).

## Round 2 (2026-11-28, the relay: "not one even wall")

- A slow field (38 m) along the edge now makes the bed deep and solid in places (to 4.5 m of bank, wading into the
  shallows) and a thin straggle of clumps in others (1.2 m of bank, half of it clumps, no wading). The reeds' sizes
  run wider (0.6-1.75 of the kind), so the top line is ragged. Never more than the even bed: the same limits hold
  (tested).
- "No reed on a dry high bank, none in mid-channel" is held by the rule and its tests (0.9 m over the water at most,
  0.35 m of water at most). **It was not run on vc11's real water:** the painter's water raster is a build-time
  product, and the inspector's plan does not hold the paint or the flora.
