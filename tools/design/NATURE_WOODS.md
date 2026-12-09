# Dense woods (R-122, `--nature-woods`)

The user, 2026-11-23: "i want dense forest as long as we stay over 30 fps".

## The player moment
You ride out of Sargot's fields, and past the last pasture the ground goes rough, then closes into a real wood. You see trunks
behind trunks, spruce on the steep slopes, beech and birch on the flat, and fern and litter under the canopy. The wood edge
thins out where the flocks graze.

## What it does
- **Where:** S5's land-growth run (`--land-growth`) says where. The run's `wood` (forest that no village took) becomes a closed
  stand. Its edge thins over 8-50 m from worked land. Its `rough` and `scrub` commons grow from open (40 m from worked land, as
  far as the flocks graze) to closed (200 m).
- **Never on:** fields, verges, heads, yards, ruins, roads (the road clear mask), water, managed wood, or slopes over 35°.
  No quotas and no hand placing.
- **How:** through the terrain painter's own tree layers (`trees_conifer`, `trees_broadleaf`), not prefabs, so it adds no scene
  prefab instances (D056).
  - The engine plants 1.5 × density² instances a hectare for each mesh. At full mask that is about 778 conifer and 280
    broadleaf stems a hectare.
  - The masks act as 0/1, so a stand's density is the share of its 6 m clump squares that are on.
  - Conifer share: 0.2 to 0.85 by slope (6-24°), plus 120 m noise, and raised where the target needs more stems than broadleaf
    alone gives.
  - Forest floor goes under the canopy, with bare patches.
- **Order (a trap):** under `--stamp-all --tile-trees` the painter zeroes its tree layers map-wide after land growth's own paint.
  This step runs after that line and after the roads. Towns, hybrid bands, inland water and the sea guard still clear it
  afterwards.
- **Target:** `--nature-woods-target` sets the stems a hectare in a closed stand; the default is 450. Native's wooded battle
  scenes have a median of 396 by the same law; ours were 40-70 before this.

## Code and checks
- `tools/world/nature_woods.py` holds the stand raster (`stems`, `config`, `report`), the masks (`masks`, `allowed`) and the
  paint step (`paint`). Its call is in `native_ground.py` before the "4g. Settlements" step. The flags are in
  `build_native_scene.py`.
- `python -I tools/world/nature_woods_test.py` runs 25 checks on a synthetic run: never on worked land, roads or water; edges
  thin out; the clump-square density holds; conifer and broadleaf stay independent.
- The build log line `--nature-woods <digest> target 450 ...` gives stems for the whole window and for the valley box.
- The far budget (`--far-budget-trees`) counts painter trees, so check the log line "far-view trees and shrubs". It reads
  0.97 M in rm89nw1, under the 1.1 M cap, so nothing is thinned.

## Proof (rm89nw1, 2026-11-23; v5b's build line + `--nature-woods`, tree 81fc087e, v5b's DLL)
- **Counts at 450:** the window has 1,781 ha of wood (650 closed) and 467 k stems. The valley box has 433 ha (104 closed) and
  98 k stems. The scene prefab count is unchanged from rm89v5b.
- **R1 noon ride 20261123_201455:**
  - p95 29.2 ms overall. In 360 m windows p95 is 24.4-35.6 ms; only window 1 is over 33.3 (leaving Sargot, 461 men walking,
    settlement reads).
  - The ride passes no stand within about 150 m. Where its path follows the road-parties rides on the v5b world (20261123_192610),
    window means are +0.2 to +1.0 ms (different DLL, so not a pair).
  - None of the 7 frames over 100 ms is flora:
    - settlement loads;
    - tile_c10_5's deferred bodies (D055; the pack is byte for byte v5b's);
    - one native frame 147 m from the nearest stand;
    - SeaRaiderCamps.
- **frameab 20261123_205538 at the four stands:** means 18.9 / 19.6 / 25.4 / 20.6 ms; the heaviest is NE of Chornad.
- **Shots** at eye height, W of Fenon Etir, NNE of Savinth, NE of Chornad and SE of Hongard, read as woods: trunks in depth,
  saplings, undergrowth and rocks. For store shots the camera must stand clear of saplings.
- **Decision (the relay, 11-23):** 450 goes into the 25 Nov combined valley build. 300 is the fallback if the 26 Nov big test
  shows a slow frame inside a stand.

## Not checked
- A same-DLL pair, with and without woods.
- The forest ride's p95 inside the stands (its re-run was pending when this was written).
- Memory with and without woods (R1 private memory was 14.9-15.2 GB).
- Dusk and night views.
- The whole map.
