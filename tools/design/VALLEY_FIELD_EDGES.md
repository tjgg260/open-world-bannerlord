# Field edges (R-127 asset 6): hedged lanes

Builder flag `--lane-hedges`, off by default. Code: `tools/world/hedge_kit.py` (`rows`) and its use in
`build_native_scene.py` beside the tile trees. Tests: `tools/world/tests/test_hedge_kit.py`. Status: built and proven
offline (2026-11-28); not yet in any world build.

## The player moment

"I turn off the road into a lane and the fields close out behind hedges; through a gap I see the ploughmen, then the
hedge takes the view again until the hamlet." Pillar: land with a story (the lane is old enough to have grown its
hedges), and systems shown in the world (the land-growth run's lanes, made visible).

## What was wrong

- The land-growth run counts hedges on both sides of every lane and road it wears (`land_growth.hedge_km`) and its
  review pictures draw them. The built world has none: a lane is a brown line across open ground.
- KCD2 references 10 and 11: the way into a hamlet runs between hedges and fences.

## What the flag does

Native shrubs (flora kind `shrub__mix`: four shapes, seasonal, 7 detail levels) in a row on each side of every
land-growth lane and road:

- **where:** 0.6 m past the way's painted verge (3.6 m from a lane's centre line), a bush every 1.1-1.7 m, each 0.35 m
  off the line at most, at 0.50-0.80 of the kind's size;
- **runs with gateways:** 72 % of each side's length, on a 45 m wave; each side has its own gaps;
- **never:** within another way's verge (crossings and junctions stay open), within a settlement's radius, in a river,
  or on the run's water and settlement-ground classes;
- **how:** flora instances handed to `flora_cells.build` with the tile trees (after the tree cap, so no node's count
  cuts holes in a row). No entity per bush.

Needs `--land-growth` (for the lanes) and `--flora-cells-all`; without the cells the log says there are no hedges.

## Cut list (said plainly)

- **Parish-boundary hedges** and **wattle fences round garden closes.** The run holds both only on its 12.7 m raster;
  built from it they would stand in stair-steps, which the art bible forbids ("no grid edges"). They wait for a smooth
  boundary from the run.
- **Stone heaps at field corners**, and a made wattle fence (route C, carpentry): with the farmstead kit, asset 7.
- **Hedgerow trees.** The road corridor clears trees; a tree in the hedge every 40 m would need its own rule.

## Cost

- About 1.0 bush a metre of lane (both sides, gaps counted). The build log's "lane hedges:" line prints the count and
  the km. A guess for the valley: 10-20 km of lanes and roads, so 10,000-20,000 tree-flagged flora instances.
- The shapes are 780-1,550 triangles at top detail, with 7 detail levels.
- No new mesh or texture. **Not measured in game.**

## Proof so far (offline only)

- `python -I tools/world/tests/test_hedge_kit.py`: 8 tests. Two rows past the verge, never on the carriageway; runs
  with gateways, each side its own; the same lane gives the same hedge; only the run's lanes and roads (not tracks,
  footpaths, fords or the old roads); a crossing way keeps its passage; not at settlements, in water or where blocked;
  the rows follow a bend; the kind is native's seasonal, tree-flagged shrub.
- **The preview** (`tools/assets/flora/patch_data.py --lane-scene off|on --size 60`): a lane between pasture and
  meadow, the bushes planted by `hedge_kit.rows` itself. Sheet: `roadmap/assets/lane_hedges_sheet.jpg` (coordinator
  notes), beside KCD2 reference 10.
- The preview now draws foliage with an alpha test, as the engine does. Blending had thinned the shrub's fine sprigs to
  bare twigs (its leaf sheet is 5.5 % covered).

## Risks, and what retires each

- **Frames in a lane.** Up to some 150 bushes within 100 m of a rider. The R1 ride's windows on a lane leg; the dials
  are `STEP` and `RUN_SHARE`.
- **Size in game.** A tree-flagged kind is placed as a native flora object with its turn and size only under
  `--flora-trees-native`. As a cell piece it would stand unturned at full size (D125, S5 is fixing): hedges twice as
  high. Check that the build line carries the flag; one lane shot.
- **A hedge across a field gate, a farm yard or a hero spot.** The gaps are random, not placed at gates. The run's
  pieces and hero yards are not tested here (`flora_cells`' footprints test may already clear them). The first
  build's shots; if it fails, pass the footprints to `rows` as `blocked`.
- **`--flora-clear-roads`** clears cell flora within a way's carriageway plus a margin; the hedge stands 2.3 m past a
  lane's carriageway. A margin over 2 m would cut it. The log's count against the build's.
- **Riders pass through.** Native shrubs have no body. A hedge that does not stop a horse is weaker than it looks.

## Not checked

- Anything in game.
- The count on the valley's real lanes.
- Whether land-growth roads (rank 4) and the old T2 roads overlap, so a hedge would stand beside a highway's fringe.
- Winter and autumn looks (the kind has its own shapes for each).

## Round 2 (2026-11-28, the relay: "one grey-green bush copied in a row at one height")

The rule was rewritten (`hedge_kit.py`); the section "What the flag does" above describes round 1. Now:

- **Three families of native kinds**, each a different green and habit: grey-green shrubs (`shrub_a-d`), young beech
  (a fresher green), young aspen and broadleaf (a warmer, yellower green). A stretch of 20-60 m leans to one family
  (62 % of its bushes) with the others through it. Eleven kinds in all.
- **Height changes along the lane:** a slow wave lays the hedge low (about 1.3 m) for a stretch and lets it grow out
  (to 3.5 m) for another; each bush has its own size on top.
- **A standard tree** (a young beech or broadleaf, 5-8.6 m) every 30-80 m on each side.
- **No random gaps.** The hedge opens only at another way, at a farm's yard (the placed farms' yard discs), at a
  settlement, at water, and where the land beside it changes its use (one field ends, the next begins), at most one
  such gateway in 60 m of a side. The run has no gates of its own to read.
- **Colour:** a flora instance carries no tint (its record is a frame), so the hedge cannot be tinted as the meadow
  was. It is matched by its mix: leaf sheets of mean 80,83,64 / 95,96,64 / 98,89,53 beside the grass's 74,79,46.
- **Cost:** about 1.5 plants a metre of lane (was 1.0): a guess of 15,000-30,000 in the valley. Young trees are
  lighter than the shrubs. **Where to read the frames:** the R1 ride's windows on its lane legs; the build log's
  "lane hedges:" line gives the count to set beside them. I could not name the window number: the ride's route table
  is not in this tree.
- **Read of the new picture:** varied and no longer copies, but it reads as an overgrown hedgerow of saplings more
  than a laid hedge. Native has no dense hedge bush; a denser one is a scan for the asset pack.
- 11 offline tests (`tools/world/tests/test_hedge_kit.py`).
