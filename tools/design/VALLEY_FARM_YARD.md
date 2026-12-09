# Farmstead kit (R-127 asset 7): a farm with a yard

Builder flag `--land-growth-farm-yard`, off by default. Code: `land_growth_build.YARD_KITS`, `yard_why_not` and the yard
pass in `pieces()`, `settle()`; footprints in `FOOT`. Measuring tool: `tools/assets/prefab_shapes.py`. Tests: in
`tools/world/land_growth_build_test.py` ("farm yard"). Status: built and proven offline (2026-11-28); not yet in any
world build.

## The player moment

"The farm by the lane has a hay rick behind the house, split logs against the back wall with the axe still in the
block, a dung heap by the shed and a cart in front: somebody lives here." Pillar: people with routines (their work
left standing), land with a story.

## What was wrong

A living farmstead in vc11 is a house and two huts on bare grass. The kit's own comment: "barns, wells and carts wait
for the meshdump" (footprints came from an in-game mesh dump, a game run a piece).

## What the flag does

After a farm's house and huts are placed, each yard piece is tried **on its own**, in the kit's frame:

| Farm | Behind the house (uphill) | In front |
|---|---|---|
| Farmstead | hay rick (`bd_straw_a` at 1.5: 5 m across, 2.7 m high), woodpile (`bd_wood_heap_a`) at the back wall, chopping block (`bd_log_and_axe`), dung heap (`bd_manure_a`) by the shed, barrow (`bd_wheelbarrow_a`) | a small cart (`bd_cart_c`) |
| Cottage | small rick, woodpile, chopping block | barrow |

A piece is left out, alone, where its ground falls more than 0.35 m (a big piece a little more), is wet, by the sea,
within 3.5 m of a way, in a settlement's keep-out, by a hero spot, within 1.5 m of another farm's pieces or 0.5 m of
its own farm's. **No farm is lost to its yard:** the houses stand exactly where they stood with the flag off (tested).
On the final fine ground, a yard piece that fails goes alone, and a farm that goes takes its yard.

Each piece gets a navmesh obstacle and a small painted yard disc, as the houses do. Deserted farms get no yard.

## The measuring tool

`python -I tools/assets/prefab_shapes.py <prefab> ...` reads a prefab's meshes from the game's packs and prints its
footprint, lowest and highest vertex and triangle count. Its numbers for the house, the huts and the stone piles are
the same as the in-game mesh dump's, so **a new piece no longer needs a game run to be measured.** It also draws
prefabs in the offline preview (`patch_data.py --prefab-row a,b,c` and `--farm-scene off|on`).

## Cut list

- **The cart:** `bd_cart_a` rests tipped on its shafts and read as fallen in the picture; `bd_hay_cart_a` is 50,000
  triangles. The small upright `bd_cart_c` is used.
- **Well** (33,000 triangles, a shaft 0.6 m under its origin): one a hamlet, not one a farm; its own rule later.
- **Trough** (legs 0.5 m under its origin), **plough** (28,000 triangles), **skeps** (native has none), **a pen**
  (fence panels float or bury on a slope), **a wattle fence** and **field-corner stone heaps**: with the asset pack
  (route C, carpentry) or a fence rule that follows the ground.

## Cost

- Per farmstead at top detail: rick 418 triangles, woodpile 3,236, block 1,244, dung 4,361, barrow 6,280, cart 4,322:
  about 19,900 beside the house's 28,026. Six entities a farmstead, four a cottage; the build log's "land growth
  pieces" line counts "yard pieces placed" and each reason a piece was left out.
- Navmesh: one small obstacle a piece.
- No new mesh or texture. **Not measured in game.**

## Proof so far (offline only)

- `python -I tools/world/land_growth_build_test.py`: six "farm yard" checks. Off is as before; on, the same houses
  at the same places; 29 yard pieces at 5 farms on the test run; none in a house, a hut or another piece; clear of the
  ways; on ground that falls under the limit; each lies on its ground; a failing yard piece goes alone; a farm that
  goes takes its yard.
- **The preview:** sheet `roadmap/assets/farm_yard_sheet.jpg` (coordinator notes), beside KCD2 reference 11. The
  house, huts and yard pieces are the game's own meshes and textures.
- Read beside reference 11: the rick and the cart give the farm a life it lacked. The reference's yard is also bare
  trodden earth with fences, hens and tools; the earth is the painter's yard, the rest is on the cut list.

## Risks, and what retires each

- **A new prefab can crash the load.** D056: `shrub_d`'s prefab had physics with no shape and crashed rm89v5 at the
  start. Six prefabs are new to our baked group. One load of the first build with the flag; if it crashes, the
  pieces go inline one by one (`--land-growth-pieces-inline` exists for this).
- **A cart or rick across a farm's door or its path to the lane.** The layout keeps the front clear but for the cart,
  5 m to one side of the door. The first build's farm shot.
- **Pieces on a slope.** The limit is 0.35 m of fall; a rick on that leans 4 degrees. The inspector's floating and
  burying rules on the first build.
- **Farm workers' spots** (field work, R-115 crafts) may stand where a yard piece now is. Their own placement tests
  decide; to check against the land places table.

## Not checked

- Anything in game.
- The count on the valley's real run (186 sites in rm89c3).
- The yard pieces against the land places table (workers' spots).
- Autumn and winter: the rick and the heap look the same all year.

## Round 2 (2026-11-28, the relay: "the yard still reads as wild scrub")

- **The scrub was the preview's fault, not the build's.** The painter already lays a yard round every farm piece
  (`paint()`: no flora, trodden earth at 0.6 over short grass at 0.4); the first picture did not draw it. The preview
  now does. Each yard piece's own ring is 3 m (`YARD_RING`, was 1.5), so the rick, the heap and the cart stand on
  trodden earth that joins the house's.
- **The cart** moved to the gable end (11.5 m along the front, 15 m and more from the door).
- **Workers' spots, checked on vc11's tables** (`land_places`, `land_work`): farms and cottages have no use spots of
  their own (0 of 377). 73 work rows have their place's centre within 30 m of a farm, a few of them on the farm's own
  point: those are field, olive and garden work places 90 m across, and the game picks the workers' spots inside
  them. Each yard piece cuts the navmesh, so a spot snapped to the navmesh cannot be inside a rick. **Not checked:**
  whether the field-work code snaps its spots to the navmesh; one look at a farm with workers in the first build.
- **Not run:** the inspector over a plan. The plan does not hold the land-growth pieces on this branch (the
  inspector's `--stop-after-plan` is on its own branch). The placer's own tests stand in: no overlap, clear of the
  ways, fall under the limit, each piece on its ground.
- **Both grounds (D137 D, R-132 11-30):** `--yard-ground-agree M` (0 = off; 0.12 proposed) leaves out a yard piece where
  the fine and the coarse ground part by more than M under it (75th percentile): seated on the fine, it floats or sinks
  0.2-0.6 m on the coarse terrain drawn past the fine ring. On plan_noown_f7f7d441 at 0.12: 60 of 367 yard pieces go,
  among them every vc13 S1c / S2c yard row (bd_cart_c, bd_wheelbarrow_a, bd_manure_a x3). The farms stay.
