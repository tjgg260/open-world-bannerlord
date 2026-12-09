# Countryside status: what build 57 really has (S5, 2026-11-01, offline)

Measured from build 57's deployed tables, scene file and build log, not from the design docs. No game run. To repeat it on any build:

```bash
python -I tools/world/countryside_status.py <module dir> cwe_naval_full <modules dir> <out dir> <build log>
```

- **Raw output:** [countryside_status_b57.txt](countryside_status_b57.txt)
- **Map:** [countryside_status_map.png](countryside_status_map.png), with every feature below on it. North is up.
- **World size:** build 57 is the 1x world, 16 x 16 nodes of 3,256 m. The campaign map's faces cover 1,605 km2.

![Build 57's countryside](countryside_status_map.png)

## The short version

**The countryside has plenty of things on it, but rivers are the big gap.** Only 72 of 171 km of inland river has water, and a road crosses a river about once every 32 km. A typical ride between two towns (6.7 km, 9 minutes) won't cross one at all. That also holds back the bridges, fords, mills and reeds, which all depend on rivers. Roads and forest density are close to the target.

## What's there

### Roads

| Class | Segments | km | In map Forest | Nothing within 150 m |
|---|---|---:|---:|---:|
| T1 main road | 415 | 233 | 13 % | 61 % |
| T2 | 647 | 421 | 9 % | 53 % |
| T3 village track | 419 | 282 | 12 % | 34 % |
| **All** | **1,481** | **937** | | |

- **Connections:** 465 of 469 settlements are on the network, and 9 of 594 links failed to route.
- **No footpath class:** T3 is the lowest class in the road table. The build also painted 234 footpaths from village gates to work sites, but their length isn't in any table.
- **Forest tracks:** only 20 segments are flagged as forest tracks.
- **Surface:** 119,772 road decals cover the whole network.

### Signposts and milestones

- **Signposts:** spawned at runtime by `Signposts.cs` (`roads_signposts=1`), at up to 1,261 junctions and gates, with at most 40 live. The builder's own signpost table has 0 rows, and there are 7 `cwe_signpost` assets at inns and ferries. I haven't seen the posts in a ride; the log only shows their prefabs were found.
- **Milestones:** 125, on T1 only.

### Rivers

| | Figure |
|---|---|
| Campaign map's river area | 48.8 km2 |
| River lines made from it | 459 lines, 183 km |
| Lines with water on the centre line | 73 km (40 %) |
| Inland only (over 500 m from the sea) | 72 of 171 km (42 %) |
| River area covered by water | 19 % |
| Water bodies kept by the water fill | 1,938 |
| Water bodies dropped (rim over 3 m below their level) | 2,186 |

- **Dry beds:** those dropped bodies leave the rest as carved dry beds, the orange lines on the map.
- **Sea mouths:** this tool has no heights, so a mouth lying under the sea plane counts as dry unless it's within about 500 m of the map's sea. That's why I quote the inland figure.

### Crossings

There are 29 places where a road centre line crosses a river centre line. The build, testing its planned channels instead, printed 32 crossings with 25 bridged.

| Class | Bridge | Ford | Neither, water there | Neither, dry bed |
|---|---:|---:|---:|---:|
| T1 | 5 | 0 | 1 | 0 |
| T2 | 16 | 0 | 1 | 1 |
| T3 | 2 | 2 | 0 | 1 |
| **All** | **23** | **2** | **2** | **2** |

- **Crossings with neither:** (26493,25076) T1 wet, (22551,24199) T2 wet, (22504,24098) T2 dry, (24608,26341) T3 dry.
- **Bridges:** 79 stone pieces plus 9 native pieces, in 29 places. All 25 built bridges are `stone_bridge_wide`, none timber, even on T3. 28 of the campaign map's 48 bridge sites have a bridge within 300 m.
- **Fords:** the build made 20, with 476 stones. 16 cross settlement water rather than a river line, so they aren't in the table above. The 7 segments tagged `ford` in the road table get nothing built.
- **Roads in water:** 14.9 km of road has a water plane on its centre line. Without heights I can't say how much of that is under water and how much is a causeway or deck above it.

### Mills, quarries, mines and work camps

| Feature | Count | Note |
|---|---:|---|
| Mills | 11 sites, 10 as assets | For 307 villages: 7 watermill assets, 1 windmill, 2 animal mills |
| Watermills with water within 60 m | 3 of 7 | The other 4 stand by dry beds or too far from water |
| Quarries | **0** | No village type produces stone. The layout, placement rule and worker spots exist, unused |
| Mines | 18 sites, 12 mine mouths | |
| Clay pits | 17 | |
| All work sites | 232 | fold 46, fish 35, horses 27, olive 20, mine 18, clay 17, lumber 16, charcoal 16, vines 16, salt 12, hunters 9 |

- **Seen from the road:** work sites are a median 286 m from a road. 32 % are within 150 m and 53 % within 300 m.
- **Mills from the road:** 6 to 731 m, and only two are within 150 m.
- **People working:** `WorkLife` puts people at work sites at runtime. A comment in `WorkSites.cs` says most kinds were "Not tested in game", and I haven't checked them in a run.

### Forest

| | Figure |
|---|---|
| Campaign Forest terrain | 121 km2 |
| Map tree cover over 0.5 | 170 km2 in 255 patches |
| Largest patches at that cover | 7.0, 6.0, 5.8 km2 |
| Map tree cover over 0.25 | 236 km2; largest 27.1 km2 |
| Tree density against native forest (area-weighted index) | 14.7 against 16.5 |
| Forest area passing the full forest gate | 24 %, from 51 regions |
| Near trees in map Forest, 10th/50th/90th percentile per km2 | 812 / 20,957 / 55,925 |
| Map Forest cells with under 2,000 trees per km2 | 13 % |

- **Density is close:** about 89 % of native. Tree density fails the gate in 13 of 51 regions. The commoner failures are its other checks: `big` 33, `dense` 23, `bare` 19, `patch` 16.
- **Trees outside the map's forests:** 45 % of cells over 2,000 trees per km2 have map cover under 0.1. `--stamp-all` puts each battle scene's own trees everywhere, so this is expected.
- **Trunks have no collision:** `flora_bodies=0` in the shipping profile, so a rider passes through near trees unless that's turned on. It's built and needs no world build, but the design doc lists it as not run in game when written.

### The longest stretches of road with nothing beside it

"Something" means, within 150 m of the road: a roadside asset, ruin, shieling, hermitage, work site, bridge or ford, or a settlement within 400 m. Fences, milestones, farm props and forest-floor props don't count. I timed rides at 12 m/s.

| | Length | Longest empty stretch: median | p90 | Max |
|---|---:|---:|---:|---:|
| 87 town to town rides | median 6.7 km (9 min) | 1.3 km | 2.5 km | 7.5 km |
| 261 town and castle rides | median 4.2 km | 1.0 km (1.4 min) | 2.5 km (3.4 min) | 7.5 km (10.4 min) |

- **Worst ride:** castle_N5 to town_N2 has 7.5 km empty in 9.4 km. town_N2 is on the worst stretch in all of its rides, so the north is the thin part.
- **Longest empty run in one segment:** 4.9 km, T2 segment 617, from (29342,42086).
- **These figures flatter the ride a little:** 134 scenery rows count as stops but the build made only 90 scenery sites. The other way, 30 viewpoints and 189 wayside farm spots aren't in any table, so they aren't counted.
- **A stop isn't always something to do:** most of these are things to look at. Activities are checked separately in section 3 of the goal.

## Builder options

**In the build-57 command:**

- **Wrapper switches:** `-Stream -Default -Hideouts -Water -Rivers -Roadside -RoadDecals`
- **Extra options:**
  - **Countryside and water:** `--wilderness`, `--water-fill`, `--custom-assets`, `--countryside all`
  - **Ground shape:** `--tile-relief 1.5`, `--fine-extra`, `--band-relief all`, `--band-relief-skip ports:500,bridges:150`, `--smooth-spokes`, `--ring-edge-exact`, `--fine-edge-inside`, `--own-wall-levels all`
  - **Ground and flora:** `--stamp-all`, `--weight-level-nodes`, `--node-max-layers 16`, `--normal-level-nodes`, `--tile-flora`, `--tile-trees`, `--big-tier`, `--far-flora-budget 1800000`, `--flora-cells-all`
  - **Other:** `--ground-workers 3`, `--prt-pilot town_V1`, `--mem-profile`
- **Stale input:** `wilderness_sites_cwe_naval_full.tsv` dates from 2026-10-24, so `wilderness.py` didn't run for this build. Its mills and sites were chosen before later river and water changes.

**Exist but off, and relevant to the countryside:**

| Option | What it does |
|---|---|
| `--cities` | The big towns round native cores |
| `--rock-pilot` | The rock assets (`rock_pilot=0` is also set live) |
| `--ground-plates`, `--tile-plates` | Ground plates (`ground_plates=0` live) |
| `--flora-side-masks`, `--ground-palettes` | Per-tile ground textures (S1's lane) |
| `--stamp-all-no-forests` | Leaves out the campaign forests; correct to leave off |
| `--no-river-flow` | Turns river flow off; correct to leave out |

**Off at runtime:** `flora_bodies=0`.

## The gaps, ranked by how much they'd change a ride between two towns

"Whole map" means the change has to land in a full world build, so it should go in S1's terrain rebuild. Effort is one session's builder work, not counting that build: small is under a day, medium is 1-2 days, large is several days.

| # | Gap | What changes on the ride | Effort | Whole map? |
|---|---|---|---|---|
| 1 | **Water in the rivers we already have.** 99 km of inland river is dry, because 2,186 bodies are dropped | Rivers you can see and hear. Banks and reeds follow the water, and 4 of the 7 watermills stop being beside nothing | Medium | Yes (carving changes heights and navmesh) |
| 2 | **Streams the campaign map doesn't draw**, from the terrain's own drainage: fords, small timber bridges and reeds where they meet roads | Takes a road crossing from one per 32 km to one every few km. **The biggest single change**, and the biggest risk: it carves ground across the map | Large | Yes |
| 3 | **Fill the empty road.** Re-run `wilderness.py` on current data with a rule capping an empty stretch at about 1.5 km, using the existing wayside kinds, starting with T1 and the north | p90 empty stretch falls from 3.5 to about 2 minutes, and the worst 10-minute stretches go | Small | Assets alone are data only; countryside props are whole map |
| 4 | **Work you can see from the road.** Prefer spots within 150 m of a road (47 % are over 300 m away), and add quarries (0 now) with their existing layout | People working beside the road instead of over a hill. Needs a run confirming the workers actually work | Small to medium | Yes (props are in the packs) |
| 5 | **More mills, placed on real water and near roads.** Watermills wherever item 1 gives water near a village, plus windmills on Vlandian and Empire plains | Landmarks you steer by. 11 for 307 villages is very few | Small, after item 1 | Data only if runtime assets are enough |
| 6 | **A lowest road class:** footpaths and forest tracks between villages and into the woods, in the road table so signposts and AI can use them | The hierarchy reads properly, and there's a reason to leave the road. Forest has few tracks now | Medium | Yes |
| 7 | **Trunks that stop you:** `flora_bodies` on | Forests become places rather than scenery. Little change for a rider staying on the road | Small: a test, no build | No |
| 8 | **Bridge variety and the 4 bare crossings:** timber bridges on T3 and small T2 streams, a ford or bridge at the 4 crossings | Small alone, more once item 2 adds crossings | Small | Yes |
| 9 | **Scenery worth stopping for:** place lookouts by data, and check that the plan's 88 falls and 67 rapids are actually visible. Only 30 viewpoints now | A reason to stop. Needs a look in game before planning more | Medium | Yes |

**Left off the list:** forest size and density. Density is about 89 % of native, and the patch sizes come from the campaign map. Forests could be joined up later, but that departs from the map.

**My recommendation for S1's rebuild:** items 1, 3, 4, 5 and 8, each behind a flag and tested on the mini world first. Item 2 is the one that would really change the ride, so I'd prototype it on the mini world next, and only add it to that build if the mini world's gates pass. Item 7 can go to perf now.

## What this doesn't measure

- **Anything seen in game:** this is all tables and logs.
- **Heights:** `terrain.bin` needs about 6 GB free, which doesn't fit beside a running game.
- **What the countryside props look like from a road:** their positions are inside the packs.
- **Footpath length.**
- **Whether wet crossings are deep:** the 2 wet crossings with neither could be shallow.
- **Horse speed:** 12 m/s is an assumption from the perf lane's ride pace, so the minutes are approximate.

## Builder work for the coming whole-map build (S5, 2026-11-01)

**All of this is off by default and hasn't run in game.** It's been tested on the 5 x 5 mini world (`cwe_mini5` in `CWEShadowS5`) unless marked otherwise.

![Mini world: build 57's rules on the left, the flags on the right](countryside_mini_water_sites.png)

Blue is water, purple a mill, yellow a working site, white other roadside sites. Left: build 57's rules and the 2026-10-24 sites table. Right: the flags below and the re-run table.

| Item | Flags | Mini result, off to on |
|---|---|---|
| 1 Water | `--river-pools --water-fill-drop 10 --water-fill-river-levee 12 --water-fill-banks` | River line with water within 25 m: 27 to 42 of 56 km (49 % to 76 %). Water planes 3,677 to 2,986. Water bodies left out 1,049 to 103 |
| 3 Sites | `wilderness.py` re-run on current data | Gate passes; 679 data rows without `--mills-more` |
| 4 Work sites | `--countryside-road-sites --countryside-quarries` | Quarries 0 to 14, for 16 towns. With the flags, 85 % of work sites are within 150 m of a road and the median distance is 103 m (the off figure wasn't logged on the mini; on build 57's whole map it's 32 % and 286 m) |
| 5 Mills | `wilderness.py --mills-more`, `--mills-on-water` | Mills in the mini's window 6 to 22; whole map 14 to 50 sites (the first figure without `--mills-more`). **`--mills-on-water` isn't tested**: `wild_build` won't run on a windowed world |
| 8 Bridges | `--bridges-every` | Bridged crossings 3 to 6 of 10, including the first 2 timber bridges |

**Gates:** the navmesh island census gave 0 settlements cut off on the mini with the flags on. The coast gate only means anything on the whole map, so it's still to run. The river plan's gate (W never rises downstream) reads 0.

**What it costs on the mini:**
- **Ground:** the fill lowers 12,437 vertices instead of 1,324 (p90 8.0 m, max 10.8 m), and raises 443 instead of 246.
- **Navmesh:** 1,218,068 faces against 1,218,195, about the same; 1,057 grid points under deep water against 1,024.
- **Levels:** where a level came down, the median drop is 5.8 m, against 0.9 m. That means deeper channels, so banks need a look in a shot.

**One fix applies with the flags off:** `rivers.plan` now takes the world's origin. It ignored it, so every mini before this one planned all its rivers at one level. The whole map's origin is 0, so its plan doesn't change.

**Whole map, build 59 (`cwe_naval_g2`, 1628 m nodes, 2026-11-02, from its tables and logs; not seen in game for these items):**

| Item | Mini, flags on | Build 59 | Build 57 (whole map) |
|---|---|---|---|
| River line with water within 25 m | 42 of 56 km (76 %) | 125 of 183 km (68 %); 43 of 54.5 km (80 %) in the mini's window | 79 of 183 km (43 %) |
| Inland, water on the centre line | not measured | 117 of 171 km (68 %) | 72 of 171 km (42 %) |
| Water bodies left out | 103 | 314 of 1,240 | 2,186 of 4,124 |
| Quarries | 14 for 16 towns | 52 for 57 towns | 0 |
| Work sites within 150 m of a road | 85 % | 86 % | 32 % |
| Crossings bridged | 6 of 10, 2 timber | 27 of 32, 0 timber | 25 of 32, 0 timber |
| Mills | 22 sites in the window | 50 sites, 46 built: 35 windmills, 8 watermills, 3 animal mills | 14 sites |

- **Dry river:** 49 of the 58 km still dry are on the map's navigable-class lines (61 % wet, against 84 % on stream-class lines). Some of that is mouths under the sea plane, which this count treats as dry.
- **Timber:** 42 m was too tight. Only two crossings were candidates (off-site T2 or T3, short), and the T2's two pieces stand 21.2 m apart, so its span is about 42.4 m. The limit is now 60 m, which by recount gives 2-3 timber bridges. More need streams (item 2).
- **Mills:** the status tool's "40 of 50" leaves out the 6 Sturgian windmills, which are native pieces. Left out: 1 watermill with no water in reach, and 3 windmills.
- **Crossings with no bridge or ford:** all four roads are dry on the heights; the status tool's "water there" came from planes hidden under the ground or close by. Three have a river that stops either side of the road (no channel on a settlement's own ground), and T1 (21750,20217) has water 60 m off.
- **Road under water (`road_water_check.py`):** of about 20 km of road with a plane over it, 18.1 km has the ground above the plane. 1.47 km off bridge decks is really wet (build 57 1.32 km), 0.85 km of it over 0.8 m, up to 4.6 m. `--road-water-cap` and `--water-sea-whole-body` are for this; neither has run on real data yet.

**Still to check:**
- **Looks:** none of this has been seen in game. Timber bridges use a chain of `bd_village_bridge` pieces and could look wrong. Empire windmills use the Vlandian model.
- **Whole-map figures:** the 76 % and the plane count are from the mini window only.
- **River flow:** the mini logs 0 planes flowing with the flags on or off, so flow is untested on pools until the whole map runs. Build 57 had 9,431 of 10,111.
- **Order of steps:** `wilderness.py` needs a built world's roads, so the whole-map build should run it on the latest tables first, as this one did. Its sites can't reflect the new water, which is why `--mills-on-water` re-checks them.
