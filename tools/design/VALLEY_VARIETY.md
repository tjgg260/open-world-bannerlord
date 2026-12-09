# Variety (R-138): a world that never looks samey

The user, 2026-11-29: "Let's make far more assets of everything to ensure the world doesn't look samey". Brief:
`roadmap/BRIEF_VARIETY.md` (shared notes). Branch `claude/r-138-variety`, on the inspector's branch.
Status (2026-11-29): the score, its baseline and its gate in `wi pass` are done; the list of unused native pieces is done; farm variety,
hedge and puddle variety are built and proven in two plans (no score falls); all behind builder flags at off
(offline tests and two vc11 plans: no build, no game run yet). Branch claude/r-138-variety-fixes holds the 11-29 work.

## The player moment

"I ride for an hour through the valley. No two farmsteads are alike, no two crosses lean the same way, no hedge repeats.
A Vlandian hamlet looks nothing like a Battanian one, and the old farms look older than the new." Pillar: land with a
story.

## Step 0: the sameness score (done)

Code: `tools/world/inspector/sameness.py`; kinds `sameness_kinds.tsv`; pass marks `sameness_marks.tsv`; tests
`test_sameness.py` (38). It reads the inspector's tables of a built world or of a plan. No pictures.

```
cd tools/world/inspector
python -I wi.py sameness <module> <world> [--overlay <plan folder>] [--base sameness_baseline_<world>.tsv]
python -I wi.py rules <module> <world> --only U1,U2,U3
```

- **U1, copies in sight of each other, per kind.** Of every two pieces of a kind standing within 50 m, 200 m and 1 km of
  each other, the share that are copies: the same mesh at the same size (each axis; under 10 % apart is the same). Its
  inverse is the number of different looks a rider effectively sees together. Also: copies in the same pose (turned
  within 20 degrees, leaning within 3), and the share of pieces with a copy within 50 m. Score = 100 x (1 - the mean
  share over the three distances).
- **U2, the R1 ride.** The kits (land places with their pieces, settlements) within 150 m of the ride's line, per km:
  how many, how many different by their set of pieces, and the longest stretch with none.
- **U3, places like their neighbours.** A land place against its three nearest of its kind within 1.5 km, by its set of
  pieces, and the share with an identical neighbour.
- `--base`: a score may not fall by more than 0.5 against the baseline; a fall exits 1. This is the gate "the score
  must rise". A kind the plan does not hold at all, or holds too few of to judge, is printed `NOT JUDGED` and is not a
  fall: a plan's kit carries no own assets, so own assets and the inns and windmills built of them read as gone before
  (11-29).
- **`wi pass` enforces it on every plan** (the relay, 11-29: "no fall is accepted"): a world with
  `sameness_baseline_<world>.tsv` beside `prebuild.py` is measured on the plan (`plan_sameness.tsv` beside
  `plan_findings.tsv`) and any fall fails the PASS. `--no-sameness` skips it, `--sameness-base` names another baseline.
  It adds the score's 4-10 min to a pass on the valley.
- The marks (U1-U3) are not in the default rule list of `wi.py rules` or `wi pass`: today's valley misses 24 of them,
  and turning every pass red on them is the inspector owner's call. The gate is the baseline, not the marks.

## The R-127 kits against the baseline, and the relay's decision (11-29)

The R-127 kits' plan (road kit, bank kit, lane hedges, farm yard; `C:\Users\tjgg2\cwe_fb2\r127\same_vc11_r127plan.out`)
made farmsteads with an identical neighbour 47 % -> 8 % and cottages 73 % -> 32 %, but three scores fell: trees 96.2 -> 95.4,
other props 93.3 -> 88.7, hamlets 69.1 -> 63.9. The relay: no fall is accepted; every added piece raises or holds the score.

| Fall | Cause (measured) | Fix |
|---|---|---|
| trees 96.2 -> 95.4 | the lane hedges' 15,000 bushes: 7 meshes (two kinds drew another's mesh), one size step at a stretch | 11 bush meshes and 6 standards; each bush its own height-to-width (0.86-1.16) and lean (up to 4 degrees): the tree record carries both (`FloraTrees.cs`). Copies within 50 m on a test lane 1.6 % -> 0.6 % |
| other props 93.3 -> 88.7 | 170 puddles of three meshes at few sizes (puddles_c 159 copies) | a wheel line also takes a round pool drawn long, the two lines of a hollow never one size, round pools are ovals: 24 looks -> 71; on test ways 89.9 -> 97.5 |
| hamlets 69.1 -> 63.9 | the farm yard: every farm's yard the same six pieces (wood heap, chopping block, barrow, rick, cart, dung heap), so every hamlet's 80 m set shares them (`cwe_fb2\r138\hamlets.py`: 1,631 -> 2,307 pieces, the six new ones 677 of them) | `--land-growth-farm-variety` assembles each yard by its farm's standing, cause and age (pieces by chance, picked among kinds) |

### Today's valley (rm89vc11 as built; `sameness_baseline_cwe_naval_rm89vc11.tsv`)

| Kind | Pieces | Copies among pairs within 50 m / 200 m / 1 km | Score | Most copied |
|---|---|---|---|---|
| fence and wall | 19,534 | 97 % / 91 % / 81 % | 10.5 | `fence_old_a5`, 16,689 copies |
| vine and crop | 69,255 | 42 % / 33 % / 29 % | 65.4 | the garden crops |
| building | 1,354 | 22 % / 34 % / 28 % | 72.2 | `hut_b` 447, `hut_a` 318, `european_village_house_a` 114 |
| ground plant | 319,317 | 26 % / 21 % / 21 % | 77.5 | `flora_green_k`, `flora_grass_a_small` |
| fallen wood | 54,602 | 24 % / 22 % / 17 % | 79.1 | three beech branches |
| reed | 62,895 | 20 % / 20 % / 20 % | 80.0 | |
| own asset | 121 | - / 12 % / 20 % | 83.7 | |
| yard goods | 4,189 | 21 % / 14 % / 10 % | 85.2 | `bd_sack_c` |
| rock | 242,577 | 11 % / 11 % / 10 % | 89.5 | |
| tree | 143,769 | 4 % / 4 % / 3 % | 96.2 | |
| bush | 39,349 | 3 % / 2 % / 1 % | 98.1 | |
| native settlement pieces (no mark) | 146,676 | 2 % / 2 % / 1 % | 98.3 | |

- **The ride:** 5,258 m gate to gate, 24 kits (4.6 a km), 12 different (2.3 a km), half of them repeats; longest
  stretch with none 1,028 m.
- **Places:** 73 % of cottages, 47 % of farmsteads, 84 % of alehouses and every windmill have an identical neighbour.
- 24 marks missed (U1 9, U2 1, U3 14). 36 of 71 settlements share their native scene with another (native; no mark).

## Step 1: what we already have (the list: done)

`python -I tools/world/variety_catalogue.py --kit <a world's instances.tsv>` writes `tools/world/variety_catalogue.tsv`:
471 native prefabs of eleven countryside families, each measured offline (footprint, foundation, height, triangles),
with its culture, whether it has a body, and its hazards (D056's physics with no shape, scripts, lights).
**280 of them the valley never places outside a settlement:** 39 of 53 houses, 15 of 19 barns, 92 of 109 fence and
wall pieces, 50 of 97 rocks, 38 of 76 logs, 22 of 24 markers, every mill.

Not listed yet: the 49 own buildings (R-134 has its own audit and rule) and Artem's assets.

## Steps 1-4 for farms: `--land-growth-farm-variety` (built, off)

Code: `tools/world/farm_variety.py`, used by `land_growth_build.pieces()`. Tests: `tests/test_farm_variety.py` (13) and
six "farm variety" checks in `land_growth_build_test.py`. Needs `--land-growth-pieces`; the yard needs
`--land-growth-farm-yard`.

Without the flag every farmstead is one Vlandian house and two huts, and every cottage two huts, whatever its people.
With it a farm is assembled by rule from the simulation's own facts:

| Fact of the run | What it decides |
|---|---|
| The culture of the farm's village | The house, barn and sheds: Vlandian timber houses, Battanian round and long houses, Imperial farmhouses (Sturgian, Aserai and Khuzait sets are in the table for the whole map) |
| Cause (holder, carter, cottager, gardener) and the claim in hectares | The house's size: a holder with 2 ha settled 60 years has the big house; under 0.9 ha a small one; a carter a small house and a cart; a cottager a hut |
| Its neighbours within 400 m | Of the candidates, the house they use least; when all are about, one of the next size |
| Its age | Outbuildings: a holder's barn at once, a second building after 60 years, a third after 120; a broken cart in an old yard |
| Its own id | Which slot each outbuilding takes round the house (behind, either gable end, across the yard), mirrored or not, a small turn, a hut's size (0.92-1.08); which rick, wood heap, goods and where |

On the valley's real run (run7_w2, 400 farms; the choice only, no ground): **19 different houses in use, 398 of 400
farms different by their pieces** (today: 2 kits). 161 farms still share their house with a farm within 150 m, mostly
cottagers' huts (two or three to choose from).

Every piece is a native prefab of one mesh with a body and no hazard in the catalogue. Houses are never scaled (doors).

## The plan (vc11, the four R-127 kits + farm variety, 2026-11-29)

Slot work `C:\Users\tjgg2\cwe_fb2\r138\r138_slot.ps1` (13.9 min, no game): `r138_slot.txt`, `same_vc11_r138plan.out`.

| Measure | Built vc11 | R-127 kits' plan | R-138 plan 1 |
|---|---|---|---|
| hamlets (U3 score) | 69.1 | 63.9 | **76.0** |
| farmsteads with an identical neighbour | 47 % | 8 % | **0 %** (106 of 106 different) |
| cottages with an identical neighbour | 73 % | 32 % | **0.4 %** (219 of 235 different) |
| buildings (U1 score) | 72.2 | 72.0 | **90.3** |
| the ride: different kits a km | 2.3 | 2.9 | **4.2** (22 of 22 different) |
| trees | 96.2 | 95.4 | 95.7 (held within 0.5: see below) |
| other props | 93.3 | 88.7 | 92.7 (fell: see below) |

- **Farms that find ground:** farmsteads 105 placed (R-127 plan 112), cottages 231 (271). Too steep: farmsteads 14 (9),
  cottages 30 (1). The bigger houses need flatter ground, as the risk said: 47 fewer farms. Not yet judged.
- **S1, S2, S4 on `cwe_lg_farms`:** 548 findings, 0 fail (`rules_farms.tsv`).
- **The last two falls were the inspector's, not the land's:**
  - *trees:* the plan wrote its hedges as cell pieces (`TREES_NATIVE` is set only by the flora build, which a plan stops
    before), which the inspector draws unturned at size 1: 2,430 `tree_high_summer_7` of one look and one pose. A build under
    `--flora-trees-native` writes them as tree records. Fixed: `write_extra(trees_native=)`.
  - *other props:* farm variety's barn `european_village_storage_a` (23) had no kind (the building pattern lacked
    `storage`). As a building: other props 94.8, buildings 90.5 (same plan, re-scored).

### Plan 2: both fixes, through `wi pass` (2026-11-29, `r138_slot2.ps1`, 31.6 min, no game)

**The sameness gate held: no score fell** (`plan2\plan_sameness.tsv`; own assets, inns and windmills NOT JUDGED: the plan's
kit holds none).

| Score | Built vc11 | Plan 2 |
|---|---|---|
| trees | 96.2 | **96.3** (pose 99.8 -> 99.8) |
| other props | 93.3 | **94.8** |
| buildings | 72.2 | **90.5** |
| bushes / yard goods | 98.1 / 85.2 | 98.2 / 85.7 |
| hamlets / farmsteads / cottages | 69.1 / 40.7 / 21.6 | **76.0 / 86.3 / 86.7** |
| alehouses / crosses / mills / lurks / deserted | 29.8 / 49.0 / 66.7 / 90.3 / 32.4 | 100 / 100 / 75.0 / 92.1 / 37.5 |
| the ride | 50.0 | **100** |
| fences, ground plants, fallen wood, reeds, rocks, crops | 10.5 / 77.5 / 79.1 / 80.0 / 89.5 / 65.4 | the same (not touched yet) |

**`wi pass` failed on its other rules, not on sameness:** 367 findings new against the build (58 fixed); 33 of them fail.
Not caused by the variety work; shown now because the plan's hedges are tree records, as a build writes them:
- W8t (25): one stretch of lane hedge stands 5.1 m under the sea level at about (9470-9500, 1991-2003) (`plan_hedges/r_9_1`):
  `hedge_kit.rows`' water test sees rivers only, not the sea.
- S1c (5): puddles 1 m over the COARSE ground (the fine ground holds them: S1 passes them).
- S1 (2): a puddle seated on `map_icons_production_lumberjack_c`, a map-icon prop that floats 5.5 m over the road.
- R2 (1): a `hut_b` in the carriageway of way g224 at (4039, 4454).
- The rest are `finding`s (S6 86, S4 80, S1c/S2c 55 each, R2 37: the hedges and farm pieces judged for the first time).

## Persistent Bannerlord's farm pieces: `--land-growth-pb-pieces <roles>` (built, off; 2026-11-29)

**The player moment:** I ride past an old farm and see its cow shed behind the yard with its pen of split rails, a little
hen house in its run at the gable end, a handcart left by the wall, sacks of grain and a basket of cabbages at the back
door. The next farm keeps wool and hides instead. Pillar: land with a story (a farm shows what it lives on).

- **Pieces** (`tools/world/pb_pieces.py`, R-139's rows): PB's prefabs are native meshes put together. 17 are copied into
  our own module as `cwe_pb_*` (`CalradiaWorldEngine/Prefabs/cwe_pb_farm.xml`, generated, never hand-edited): the
  cattle shed (hut_c and its fence_old_c pen, two depths), the hen run (hut_a at half size in a fence_old_b run), the
  handcart (`winery_wine_cart_small_empty`), and 14 produce props (shop props: wool, wool bales, grain and flour sacks,
  hides, apples, cabbages, leeks, melons, olives, grapes, a log pile, a board stack). The copy drops PB's VolumeBox
  triggers, the invisible barriers in the pens' gates, dynamic flags and PB's tags. No .tpac and no script, so a world
  needs nothing from the PB module, and no name can shadow a native one (`check_pb_module.py` 0 problems).
- **Roles, each its own switch:** `sheds` (an old holder's, 60 % of those 60 years or older, behind the yard), `hens`
  (half the farmsteads, a third of the cottages, beyond the barrow's gable end), `handcart` (half the barrows), `goods`
  (the back wall's goods drawn from the culture's produce as well as native's barrels and sacks); `all` for every role.
  Each PB shed or hen run is drawn 0.92-1.08 of its size by the site.
- **Yard pieces, never kit pieces:** each is tried on its own by the placer, so a PB piece never costs a farm. A PB piece is
  rigid (its pen cannot bend to the ground): seated on the mean ground under it, it stands only where the fall under it
  is 0.6 m or less (`land_growth_build.PB_FALL`), so each side sinks or floats about half that, under the inspector's
  0.3 m S1 line. Goods and the handcart stand on their base (a 0.03 m sink). Back-wall goods stand their own reach +
  0.8 m (`farm_variety.GOODS_GAP`) behind the wall, spaced by reach, clear of the placer's 0.5 m gap from their house.
- **Cut** (cut list): PB's paddock (35 x 38 m of `fence_f`) and drystone fold (21 m of tilted wall). Rigid, they float on
  any slope; a fence that follows the ground is a run of native pieces (next step 2). PB's town buildings (church,
  stables, winery, tannery, warehouse, monastery), markets with many parts, keeps and trees: town-scale or native tree
  meshes the flora already draws; not countryside variety.
- **Off is as before:** with no role named every farm is the same as plan 2 (test).
- **Results (offline, vc11 plan with the four R-127 kits, farm variety and `all`):**
  - Plan 3 (0aebaa7d: rigid pieces on the highest ground, 0.3 m): 6 PB pieces placed (2 sheds, 3 hen runs, 1
    handcart, no goods); back-wall goods fell inside their own house's gap (546 yard pieces, native goods too).
  - Plan 4 (22b62ee4, `r138_slot4.ps1`): 197 PB pieces: 44 handcarts, 12 hen runs, 3 cattle sheds and 138 goods (boards 23,
    cabbages 20, the rest 1-11 each). Yard pieces left on their own farm 546 -> 353. Sameness held against the baseline;
    against plan 2 every score holds or rises: farmsteads 86.3 -> 88.8, cottages 86.7 -> 88.1, hamlets 76.0 -> 78.9,
    other props 94.8 -> 96.2, lurks 92.1 -> 93.5, buildings 90.5 -> 91.0, fences 10.5 -> 10.9, yard goods 85.7 -> 85.8.
  - Inspector: no failing finding on a PB piece; 6 findings (not fails) on `cwe_pb_boards` (S1c 28-39 % of the base over
    0.3 m on the coarse ground, S2c 57-62 % under it). `wi pass` still FAILs (545 fails, plan 2 280): +265 on settlement
    pieces in villages V2/V6/V7, towns V2/V3/V6 and castle village EW4 (S1/S1c/S2/S2c), from the R-132 rules merged in with
    the combined tree (cd5f5581 S2 by depth, 6766669c, b065752d), not from these switches; 3 native `hut_c` farm huts 2.6-3.2
    m buried (S2, the same depth rule; at (6774,1563), (8080,2970), (6629,8028)); one farm site at road g222/g224 as in plan 2.
  - Next: cattle sheds rarely find 0.6 m of fall in the valley (3 placed); a shed cut into the slope, or PB's
    shed on a native stone plinth, is the next step. `cwe_pb_boards` gets the coarse-ground settle (`settle(coarse=)`).

## Farm houses with a door: `--farm-open-houses` (D155 / D156, built, off; 2026-12-01)

The player moment: you ride up to a farm, see its door under the porch, and a worn path leads you from the lane to it.

**D155:** in the user's 12-01 playtest, a farm's house had no door, and its gate opened onto a dark wall. The Vlandian long houses
`european_village_house_a` and `_f` are shells: their ground floor is a stone wall with a gate passage and no room behind it. The
relay decided that a farmstead the player can ride up to must be a house with a real door. With the switch on:
- no farm takes those two (`farm_variety.WALLED`);
- the plain kit's house becomes `european_village_house_b`;
- farm variety's Vlandian houses are the open ones (`OPEN_VLANDIA`): big b; mid b and d; small c and d.

Other cultures are unchanged.

**D156:** the garth path used to start at 0.8 of the garth's radius, facing the nearest way, so it often ended in the weeds short of
the house. With the switch on, each dwelling's path:
- starts at its house's door (`farm_variety.DOORS`, measured from the packs' lod0 and checked on renders);
- runs `PATH_ROUND` (3 m) out from the wall;
- goes round the house by one or two corners when the way lies behind it (`land_growth_build.door_path`);
- for a house with no measured door (the huts), starts at its wall facing the way.

The path mask already clears grass, bushes and crops and paints worn soil.

**D157** (a barn's thatch blurred and stretched close up) is not the mesh. Every Vlandian piece's thatch has the same texture
density, about one repeat per 8.7 m (`thatched_roof_b`, 0.11-0.12 UV per metre on house_a/b/c/d/f, barn_a/b and storage_a). In
the picture the blurred roof is seen at a grazing angle, and the sharp one beside it is not: that points to the texture's mip at
grazing angles, or to the texture streaming out. A close shot with the texture-streaming state logged decides between them; the
builder can't fix either.

Tests: `tests/test_open_houses.py` (7). Proof: an on/off plan pair on the batch line (`wi pass` and the sameness score), then the
batch's tour.
## Cost

- **Memory:** no new mesh or texture enters the game. A farm's house is of its own village's culture, so its textures
  are the ones that village already loads. Not measured.
- **Triangles:** a cottage's main piece goes from a hut (2,666) to, for a carter, a small house (19,000-29,000 at top
  detail; all have detail levels). Mean house 20,800 triangles over the 400 farms. **Frames not measured.**
- **Build:** the choice is instant; the placer tries the same spots as before.
- **PB pieces:** no new mesh in the game, but the shop props (wool, sacks, baskets) and the wine cart are town meshes: in
  the countryside their meshes and textures load where no town scene had them. Triangles: a cattle shed 52-63 k, a hen
  run 17 k, a produce prop 1-6 k (top detail). Memory and frames not measured: the first build's frame check.

## Risks, and what retires each

- **A new prefab crashes the load** (D056). About 30 prefabs are new to the baked farm group. One load of the first
  build; `--land-growth-pieces-inline` exists to split them.
- **Fewer farms find ground.** A bigger house needs flatter ground (a foundation counts for 2.5 m of fall at most). The
  plan's log line "land growth pieces" gives placed against skipped; compare with the flag off.
- **No hearth smoke on the new houses.** `HearthSmoke.cs` knows the ridge of the five Vlandian village houses only.
  Battanian and Imperial farms would stand cold. Their ridge points can be read from the meshes offline.
- **A yard piece before a door.** The door's side of the new houses is not known to the rule; the yard keeps to the
  back wall and the gable ends. The first build's farm shots.
- **Workers' spots and yards** as for the farm yard (VALLEY_FARM_YARD.md).
- **The score counts sets of pieces, not how a farm looks.** Two farms of different pieces can still read alike from
  the road. The pictures of the first build decide.

## Next, cheapest first

1. **Prove it in a plan:** vc11's builder line with the four R-127 kits and `--land-growth-farm-variety`, then `wi kit`,
   `wi sameness --base` and S1, S2, S4 on `cwe_lg_farms` (slot work `C:\Users\tjgg2\cwe_fb2\r138\r138_slot.ps1`; results
   below under "The plan").
2. **Fences** (score 10.5, the worst kind): the croft rings and field fences lay one panel (`hybrid_build.run`,
   `countryside.FENCE`). Mix the same-pitch native panels (`fence_old_a4` with `a5`), flip and lean each, leave a gap or a
   fallen panel by age. Native has two wattle panels of that pitch, so the 50 m mark (three panels mixed) needs a third:
   a carpentry piece.
3. **Own assets and alehouses, inns, windmills** (84-100 % with an identical neighbour): R-134's rule and the 49 own
   buildings; a cross's lean and its stones.
4. **Hearth smoke** for the new houses.
5. **Ground plants, fallen wood, yard goods:** a second look. Their turn and size are dropped by the engine (D125), and
   the score will show the fix.
6. **Tint, wear and moss by age:** the inspector holds no tint yet; the placer writes none.
7. **New meshes** where a kind still misses its mark: within the 11-28 rules (CC0, scans for rocks and plants,
   carpentry by hand).

## Not checked

- Anything in a plan, a build or a game.
- The sameness score with farm variety on (step 1 above).
- Frames and memory.
- The ride's line is gate to gate in straight legs (5,258 m); the ridden R1 is 4,391 m.
- Colour: two pieces of one mesh and different tint count as copies.
- The kinds table sorts by name; a piece in the wrong kind moves a score a little.
