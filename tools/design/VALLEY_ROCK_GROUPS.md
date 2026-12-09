# Rock groups (R-127 asset 3): rocks that sit in the land

Builder flag `--tile-rock-rule`, off by default. Code: `bake_entities.tile_rock_fate`, `rock_companions`, and their
use in `bake_tiles`; the shape table `tools/world/rock_shapes.tsv` (made by `tools/assets/rock_shapes.py`). Tests:
`tools/world/tests/test_tile_rocks.py`. Status: built and proven offline (2026-11-28); not yet in any world build.

## The player moment

"The rocks I pass are half in the turf, with smaller stones at their foot, and they stand in the rough and the woods.
The pastures and fields are clear of them." Pillar: land with a story (the plough and the scythe took the stones off
the worked land long ago).

## What was wrong (vc11, from the world inspector's `rock_query.py`)

- The audit's house-sized boulder is a **settlement's cliff rock** on pasture. S5's `--boulder-rule` (da697b17, off by
  default) already handles those: it is not part of this flag, and the next build should carry both.
- The rest are **battle-tile rocks**. `bake_tiles` carries a native battle scene's rocks onto our ground at their native
  height, with no rule for our land. In vc11, outside the settlements and over 0.8 m:
  - 914 rocks; 431 stand on ground under 8 degrees;
  - 764 have no other rock within 8 m;
  - they are buried 3-30 % of their height, and the Nord mossy rocks sit on the ground;
  - 146 are `rock_new_a`, native's pale desert sandstone, in a Vlandian valley.

## What the rule does

For a tile prop whose name is in `rock_shapes.tsv` (26 native rocks: each mesh's lowest and highest vertex and reach):

1. **Cause.** It goes where the land-growth run's land is worked: arable, pasture, meadow, garden, a settlement's own
   ground. It stays in woods, rough and scrub.
2. **Seat.** A rock that stays is lowered until 30-40 % of its height lies under the lowest ground at its contact
   ring. It is never raised, and never lowered more than 2.5 m.
3. **Of the place.** The three desert sandstone rocks take a grey rock's place, size for size.
4. **Group.** A rock over 1.5 m with no other rock within 8 m gets 2-4 small stones 1.5-3.5 m from it, 40 % buried.

Without `--land-growth` the rule still seats and groups, and says that nothing was taken off worked land.

## Cost

- Fewer entities where rocks go, more where companions come: 2-4 small rock entities for each lone big rock. In vc11,
  229 rocks are over 1.5 m, alone and on ground under 8 degrees, so the order is a few hundred to about 900 small
  entities against the tile props' 31,000. The build log's "battle tile props" line prints the real counts
  (`rocks_off_worked_land`, `rocks_seated`, `rocks_desert_to_grey`, `rocks_lone_grouped`, `rock_companions`).
- No new mesh or texture.
- **Not measured in game.**

## Proof so far (offline only)

- `python -I tools/world/tests/test_tile_rocks.py`: 12 tests. Worked land drops a rock; flat and sloped ground seat it
  30-40 % deep; never raised; the sink limit; the desert swap; companions only for a lone big rock, the same every
  time; and `bake_tiles` on a made-up tile: off is as before, on seats, swaps and groups, companions stand by their rock
  in the world frame, and a cart is untouched.
- **The preview** (`patch_data.py --rock-scene off|on`): three tile rocks on rough grazed ground, seated by the rule's
  own functions. Sheet: `roadmap/assets/rock_groups_sheet.jpg` in the coordinator's notes, beside KCD2 reference 06.
- Read beside reference 06: the rocks now sit in the ground with stones at their foot. The reference's rocks are also
  wrapped in tall grass, bushes and moss; that part comes from the meadow and wood-edge kits, not this rule.

## Risks, and what retires each

- **How many rocks go:** not counted on the real run. The first build's log line; if the valley loses too many, narrow
  the worked classes (keep pasture's).
- **Rocks on roads:** `bake_tiles` has no road test, today or with the rule. Not made worse; a follow-up.
- **A rock on a native crag our ground lacks** sinks its 2.5 m and may still float: the inspector's S1 rule lists it.
- **Navmesh:** rocks that go leave their baked obstacle faces if the navmesh is baked from the old list. To check in
  the first build.

## Not checked

- Anything in game.
- The world inspector on a built world; `rock_query.py` gives the before and after.
- The count of rocks that go, and of companions, on the valley's real land-growth run.
- Whether a tile prop's scale is ever non-uniform (the rule reads the z scale).
