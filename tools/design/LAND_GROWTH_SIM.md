# The land grows organically: a settlement-history simulation (R-122)

S5, 2026-11-21. Asked by the user:
> "could we run a simulation in our world about how it would develop in terms of settlements and buildings and roads and then just build that rather than hand author stuff?"

then "like how would the world develop organically", then "yes set it up with S5".

It replaces the hand-made field belts and roads of R-121 weeks 3-4. Its crossroads and fords feed the hand hero-spot pass (things-todo-wild). Water work stays first.

## 1. What it is

An offline simulation, run by the builder before ground, flora and props, of a few centuries of land use on a grid over the land:
- It starts from what the world already has: terrain, rivers, sea, soil (the campaign's face types), climate, and the native settlements.
- Its final state is what the builder lays down: fields, pasture, woods, paths and roads, hedges, farmsteads and the small buildings and marks of a lived-in land.
- The native settlements are fixed seeds. The simulation never changes anything inside their own ground. The user (11-16): keep towns, castles and villages looking native; improve around them.

## 2. Inputs: data we already have

| Input | From | Used for |
|---|---|---|
| Heights (coarse 12.7 m, fine 3.2 m near the player) | the built world / the builder's H | slope, aspect, wetness, travel cost |
| Rivers: plan lines with width, bed, W, navigable or not, falls | the river plan (`--river-plan-dump`), water ribbons | water access, mills (falls), fords vs bridges |
| Sea, lakes, dry hollows | the water field (SEA / L / DRY), fill planes | water access, no fields under water |
| Soil and cover | the campaign's face types (Plain, RuralArea, Steppe, Forest, Swamp, Mountain, Snow, Desert) on the grid (`road_data.terrain_raster`) | soil score, starting woodland, wet ground |
| Settlements: kind, culture, own-ground radius, gate | `native_settlements_<scene>.tsv`, the builder's settlement objects | seeds, demand, culture |
| Today's roads (T1-T3, routed between settlements) | the builder's road segments (in the plan dump) | the trunk network; the simulation adds the minor network and ranks it by use |
| Climate | culture and latitude (R-104, ROADS_LOOK.md 7a / 7b) | which crops, pasture share |
| Real-world figures | the user's research (`countryside_research_1115`), ROADS_LOOK.md 7 | targets for spacing, field share and sizes |

## 3. The model

- **Grid:** cells of 8 m on a window (Sargot's rm89: 1,221² = 1.5 M cells) and 16 m on the whole map (52 km: 3,264² = 10.7 M). Travel and paths run on a 32 m graph.
- **Time:** 12 steps of 25 years (300 years), seeded RNG, so a given world gives the same land.

**Per cell, fixed:**
- slope;
- wetness: height above the nearest water and the flow it gathers;
- soil from the face type: Plain / RuralArea good, Steppe fair and dry, Forest good but wooded, Swamp wet, Mountain / Desert / Snow poor;
- distance to water;
- cover: wood or open.

**Per settlement:** households from its kind and culture (town > village > castle, ~40-60 for a village). These grow each step, and a hard century cuts them.

**Each step, each settlement claims the land it needs:**
1. **Demand:** about 10-15 ha a household, fallow included, then pasture and wood in proportion.
2. **Claim order by travel cost from the settlement** (walking time over slope, wet ground and rivers; least-effort, no straight lines), best score first:
   1. Gardens and orchards at the gate (< ~150 m).
   2. Arable strips on good, gentle (< 6°), well-drained soil. Strips run along the contour, long (~200 m), narrow (~10-20 m), grouped in furlongs.
   3. Pasture on 6-15° slopes and poorer ground. Wet meadow on low, wet ground by rivers.
   4. Managed wood (coppice, pigs) at the edge of the claim, on steep or poor ground, and on what was forest.
- **Neighbours compete:** a cell goes to whoever reaches it cheaper. Where two claims meet, that is the boundary between the two villages' lands.
- **Farmsteads and hamlets:** when a settlement's next good arable is more than ~1.5 km (an hour's walk) away, it founds a farmstead or hamlet on the best free site:
  - good soil;
  - near water;
  - > 600 m from others;
  - not in a dry hollow under the sea or a flood plain.
  It becomes a new, smaller seed.
- **A hard century** (one step, R-91): the weakest hamlets are abandoned. Their fields turn to rough pasture, then scrub, then young wood by the end.

**Trips wear paths.** Each step's trips run on the 32 m graph by least effort, with the cost lowered by the wear already there, so paths gather:
- village to its fields (many a day);
- village to the next villages;
- to its castle;
- to the market town;
- to the mill;
- hamlet to village.

The final wear ranks each edge:

| Rank | Kind (ROADS_LOOK.md) |
|---|---|
| footpath | |
| track | K5 twin ruts |
| lane | K4 rutted / mud on low ground; K3 under trees in woods |
| road | K2 cobbled near towns |

- Today's T1-T3 trunk roads stay as they are, with K1 for the imperial ones.
- **Holloways:** a lane on soft ground over a slope, worn for centuries, sinks 1-3 m between banks.

**Water:**
- **Mills:** one for each village cluster that has a stream falling within ~1.5 km. The site is the steepest short reach, a fall face where the river plan has one.
- **Fords and bridges:** where a ranked path meets a river. A ford where the river is non-navigable, narrow and shallow; a bridge where it is busy and wide, or navigable (river rules: low bridges, masts lowered).

**Marks of use:**
- **Inns:** on the trunk roads about a day's walk apart, and at crossroads by a town gate. In a 10 km window that means 0-2.
- **Shrines:** at crossroads of lanes and up, and at fords.
- **Gallows:** on a town's or castle's land boundary, beside its main road.
- **Boundary stones:** where a lane crosses the line between two villages' lands.

**Hedges and fences** follow the furlong and paddock edges and the parish boundaries, by culture:
- hedgerows in the north-west;
- dry-stone walls on stony uplands;
- wattle fences round gardens;
- none on open steppe.

## 4. Outputs to the builder (all behind switches, off by default)

| Output | Form | Builder stage |
|---|---|---|
| Land use | raster: garden, orchard, arable strip (with its direction and crop by R-104), pasture, wet meadow, managed wood, rough / scrub, wood, untouched | the ground palettes (new roles: ploughed, crop, meadow, pasture, scrub); near-tier flora strips (crops are grass-tier); orchard trees |
| Paths | polylines with rank and kind; holloway flags | the road builder (`roads`) as extra links; holloways sink the fine heights |
| Hedges, walls, fences | polylines by culture | rows of native flora / fence props, as the rim and field-edge pieces |
| Points | farmstead / hamlet (site, size, facing), mill, ford, bridge, inn, shrine, gallows, boundary stone | pre-made native pieces with their navmesh (the runtime navmesh prefabs), placed like the work sites; fords and bridges through the river builder |
| Hero-spot candidates | crossroads, fords, boundary stones, abandoned hamlets | things-todo-wild's hand pass |
| Report | spacing and land-share figures against the research, per culture | the gate's numbers |

## 5. Gates (no output ships without them)

- **Weirdness:**
  - fields on slopes > 8°;
  - paths steeper than 15 % without zig-zag;
  - fords where the river is deep or navigable;
  - buildings on water, steep ground or a road;
  - anything inside a settlement's own ground.
- **Jaggedness:** field and road edges against the 8 m grid (the shore gate's method); path kinks per km.
- **Spacing against the research:**
  - villages' lands 1-3 km across;
  - a farm or hamlet in each hour's walk;
  - the arable / pasture / wood shares in the research's range by culture.
- **Budget**, below.

## 6. Frame and memory budget

| What | In game |
|---|---|
| Ground paint, paths and holloways | 0: terrain layers and heights already there |
| Crop strips and pasture grass | the near flora tier (streamed round the player), as today's grass. A ride pair through farmland before it ships (perf rule) |
| Orchards and hedges | trees and bushes in the far / near trees; hedges are long, ~1 bush per 2-3 m |
| Farmsteads, mills, inns, shrines | pre-made native pieces: ~20-60 entities a farmstead, a few for a shrine |

- **Hedge cap:** the length is reported, and a per-node instance cap is set by the frame pair.
- **Building cap:** about one farmstead per km² of farmland, under a per-node cap, measured in a frame pair.
- **Builder:** a few minutes on the whole map at 16 m (numpy; paths by Dijkstra on the 32 m graph, ~2.6 M nodes); about 1-2 GB of arrays.
- **Size:** `land_growth.py` about 800-1,200 lines plus its offline tests; builder wiring about 200; palettes and pieces by faster-builds-2.

## 7. The trial on Sargot's window (cwe_naval_rm89), before any real build

1. Run the simulation offline on rm89's data: heights, the plan dump's rivers and roads, face types, settlements.
2. Draw it:
   - 2D maps: land use over hillshade, paths by rank, farmsteads and marks;
   - faster-builds-2's 3D preview with the land use draped, at the spots the KCD2 references match (fields round a village, a lane with hedges, a mill by a stream, a ford).
3. Report the gates' numbers.
4. Then a window build, a game tour, and the user's yes before the whole map.

## 8. Trial 1 on rm89 (2026-11-21)

`tools/world/land_growth.py` (simulation), `land_growth_draw.py` (pictures), `land_growth_test.py` (9 offline checks):

```
python -I tools/world/land_growth.py <rm89_plan.pkl> <Modules> <out>        # --reuse: redraw from the cached state
```

- **Grid:** the plan dump's 12.7 m cells (769²); paths on 25.4 m. Least-cost travel is numpy relaxation (scipy is not installed), one sub-window per settlement for the trips.
- **Run time:** 6 minutes in all: the simulation 5.5 min, the paths 30 s.

**What the first runs changed in the model:**
- **Households scaled to the land.** Our settlements are about 1 km apart and hold about 1 km² each, so a research-size village (40 households, ~360 ha of arable) cannot fit. A settlement now starts at half of what its own arable-grade ground feeds (village at most 12 households). It grows x1.1 every 25 years (x2.1 by year 200), so the land fills in the 2nd to 3rd century.
- **Hamlets come when the land is full:** more than 35 % of a village's or castle's arable demand unmet, or its arable more than ~1.7 km away. The site is the best free one: gentle, near water, more than 600 m from any settlement.
- **The infield clusters:** arable is claimed best ground first with a strong pull to the village (score minus cost-distance / 1.5 km).
- **Fields are whole furlongs in the pictures:** a ~230 m Voronoi block that is at least 40 % arable becomes all strips. Strips are 11-19 m wide along the contour, coloured by the village's three great fields (winter corn, spring corn, grazed fallow).
- **Hedges (north-west, open fields):** along lanes and up, on parish boundaries through farmland and round garden closes. Not round every strip, and never in a settlement's own ground or water.
- **Mills:** on the bank of the steepest reach within 1.5 km of a village, outside own ground, at least 1.2 km apart.

**Numbers (seed 7, 300 years):**

| Measure | Result |
|---|---|
| Settlements | 64 native seeds (no hideouts) |
| Hamlets | 25 founded across the centuries; 8 deserted in the hard century; 17 alive |
| Land share (outside water and own ground) | arable 21 %, pasture 17 %, wet meadow 2 %, managed wood 13 %, wood 3 %, scrub 2 %, common grazing / heath 40 %, gardens 0.7 % |
| Worn paths | footpath 163 km, track 76 km, lane 14.5 km, road 0.5 km |
| Holloway | 5.8 km |
| Points | 30 farmsteads, 6 mills, 8 bridges, 36 shrines, 2 inns, 7 gallows, 9 boundary stones |
| Village or hamlet to the nearest one | p10 609 m, median 818 m, p90 1,109 m |
| Arable on slopes > 8° | 0 cells |

**Against the research:**
- **Arable share is low:** 21 % against ~30-50 %. The window is hilly and arable-grade ground (< 6°, good soil) is scarce. The 40 % "common grazing / heath" is open ground no settlement needed.
- **Spacing is tight:** the median village or hamlet is 0.8 km from the next, against 1-3 km. That is our map's crowding, not the model.

**Outputs of the trial:**
- the land-use raster (`land_growth_landuse.npy` + `.json`);
- paths with rank and holloway metres (`land_growth_paths.json`);
- points and seeds (`land_growth.json`);
- 2 m drape tiles of six spots for the 3D preview (`lg_drape_*.png`, `drape_bounds.tsv` in window and map metres).

**Round 2 (the user's "doit", 11-21):**
- Arable goes up to 7.5° (lynchet ground) at score 0.3 or more: 32 % of the land.
- Hedges: lanes plus parish boundaries, 100 km, 2.8 km per km² of farmland. Garden closes are wattle fences (61 km), counted apart.

**Builder wiring, step 1** (`--land-growth DIR`, off by default; `land_growth_build.py`, `land_growth_fields.py`):
- The run must be of this window: same origin, cell size and shape, or the build stops.
- Lanes and roads join `road_segments` after `roads.build`, laid with `roads._lay` (lanes T3, roads T2). Tracks and footpaths join after the rivers with the countryside paths, not graded.
- Ground (`native_ground.LAND_GROWTH`, a step after the forests):
  - field furlongs become crop strips: `dry_grass` winter corn, `short_grass` spring corn, `meadow_grass` fallow and balks, `base_soil` just ploughed; no trees;
  - pasture becomes `short_grass`, wet meadow `meadow_grass`, gardens half soil and half grass;
  - the rest is untouched, settlements' own ground included.
- One furlong table (`land_growth_furlongs.npz`) serves the pictures and the painter.
- The run's digest is in every node's cache key.
- Not yet: hedges as bush rows, mill / shrine pieces, a ploughed / crop role of its own.

**Farm pieces, step 3** (`--land-growth-pieces`, off by default, with `--land-growth`; 11-22):
- Farmsteads at the run's farmstead points. Each living hamlet gets three farmstead tofts round its seed, each placed on its own: one 75 m kit fitted 4 of 23 hamlets.
- A toft: `european_village_house_a` along the contour, `hut_b` behind, `hut_c` at its end. All native Vlandian pieces with meshdump sizes (`land_growth_build.FOOT`).
  - Barns, storage and the other village houses wait for a meshdump: their world boxes are of scaled instances.
- A kit stands on the first spot within 40 m (and turn within 30°) where every piece passes all of these:
  - the prefab is in the game;
  - the ground is dry, above the sea and off a settlement's own ground;
  - the fall under the piece is shallower than its foundation (z0);
  - 3.5 m clear of every carriageway;
  - outside the navmesh cut's own keep-out (`nav_obstacles.keep_out_mask`, grown a quad), so its cut is always made;
  - 15 m from other sites and 70 m from R-121's hero spots.
- Baked static as `cwe_lg_farms`. Each piece's origin sits at the highest ground under it on the final ground (fine heights), so the foundation takes the fall.
- Before the navmesh cut, `settle()` checks every piece again on the final ground (the fine heights are written by then). A site with any piece whose fall is deeper than its foundation is left out whole: pieces, cuts and yards. On rm89c3, 4 farmhouses had falls of 2.50-2.95 m on the fine heights against 2.5 m (2.03-2.15 m on the plan's coarse ground).
- Navmesh: each footprint is a `nav_obstacles` obstacle (`prepare(extra=)`), cut on the 1 m lattice with triangles and quads only. This works on window builds; wild_build only runs on whole-map builds.
- The painter clears trees and crop from each piece's reach + 5 m and paints its yard as trodden soil and grass. The yards' hash is in the nodes' cache key.
- **Sargot window, round 5 with the hero spots (offline):** 171 pieces, 57 houses.
  - Placed: 18 of 34 farmsteads and 39 tofts at 20 of 23 hamlets.
  - Skipped, farmsteads: 14 in a settlement's keep-out, 2 too steep. Skipped, tofts: 15 too steep, 10 keep-out, 4 on a road, 1 next to another toft.
  - Cut on the window's 32 m grid: 246 quads rebuilt, 5274 faces (3-4 corners); none skipped, no piece under a face, at most two faces an edge.

**The people plan's data** (11-22, `--land-growth-work`, off by default; `land_growth_work.py`; the contract is SARGOT_PEOPLE.md section 10, agreed with things-todo-town):
- `native_worksites_<scene>.tsv`: after countryside's rows, one `field` row per crop furlong (crop `winter`, `spring`, `fallow`) and one `pasture` row per grazing furlong (`grass`): `kind x y z facing_deg village_id radius crop`, scene metres.
  - The point is the deepest in the painted crop. `land_growth_build.masks` is the painter's own split-out, so a row can't stand where nothing is painted (19 paint calls on the dump: equal arrays before and after the split).
  - The gate: ring in the crop, off carriageways, farm yards, hero yards and verges, tile trees (with `--land-growth-woods`) the settlements' keep-out and 40 m past each settlement's own-ground reach; centre, rings and resting place on the final navmesh, within 3 m of the centre's height and above the sea and the water. Else a smaller ring, else another point, else no row (counted in the log).
- `native_road_graph_<scene>.tsv`: a ninth column `rank`: the busiest path along at least half of the edge, never under the tier's floor (T1 road, T2 lane, T3 track).
- `native_land_paths_<scene>.tsv`: the run's own paths (`id rank from to polyline`, scene metres). `from` / `to` only where an end is within 150 m of a settlement's or living hamlet's seed (571 of 1,819 paths): the run keeps the worn network, not who walked it.
- On rm89c3 (read only, its own navmesh, fine heights and tile trees): 472 field and 837 pasture rows, 0 faults, none with a point in the built water field or planes (control: 522 of 522 sampled field-water points counted as wet), 65 s in all; 58 crop furlongs without a row, 56 of them with too little crop left. The lookup agrees with a brute-force point-in-polygon on 2,820 of 2,820 points. **The ranks say little more than the tier:** 1 of 197 edges is over its floor, because the run's own paths follow only 34 % of an edge on average.
- **rm89d1, the first build with it:** 1,305 rows (472 field, 833 pasture) in the module: 0 contract faults, none wet, nearest ring edge 43.6 m from own ground, no field row's ring nearer than 7.7 m to a built tile tree. 201 pasture rows have tile trees in the ring (2,972): the contract has no rule for that.
- The offline check on a built module now takes the tile trees, farm yards and water field from the module and every path rank, and checks the module's own rows first. Before, it left the trees, the yards and the footpaths out and only checked the rows it made itself: 1,312 rows on rm89d1, 468 of the built ones elsewhere. Now 1,305 / 472 / 833 and 1,269 rows the same.

**Fields stop at the woods** (11-22, `--land-growth-woods`, off by default; Relay-2 from rm89c3's tour: wheat between E2's and N3's pines):
- The trees in a window build are the battle tiles' own (their flora.bin and tree layers), which flora cells places after the ground painter. The run's land use and the painter's tree roles don't know them: on rm89c3, 24 % of the tile trees within 150 m of E2 and 46 % at N3 stood in crop, and only 45 % stood on the painter's tree cover.
- The builder now plans the same `tile_flora.plan` calls before the painter (`land_growth_build.tile_tree_points`, about 3 s for 41 tiles). Round E2, every tree rm89c3 built has a planned point within 1 m.
- The painter takes from the field everything within `CANOPY` 4 m of a tree (left to grazing, short grass) and paints a headland of tall grass `WOOD_EDGE` 4 m + up to 3 m (noise) past it (`land_growth_fields.woods`).
- The rm89lg dump with rm89c3's trees shows 0 tile trees in crop at E2 and N3 (265 and 132 before). E2's crop share went from 25 % to 12 % of a 300 m square and N3's from 53 % to 33 %. The scattered trees in N3's field leave grass rings in it (wood pasture).
- **rm89d1, whole window:** built tile trees on painted wheat 0 of 171,596; rm89c3, without it, 12,545 of 170,007 (read from the wheat's side mask at each built tree). Wheat covers 8.5 % of the window, 9.7 % before.

**Small crop islands left out** (11-22, `--land-growth-islands HA`, 0 = off by default; the relay: small yellow patches of real wheat in gaps between trees):
- Where the fields stop at the trees, the crop falls into pieces. On rm89d1 it has 2,280 pieces (4 m grid); 2,056 of them are under 0.2 ha.
- The switch leaves out the pieces under HA hectares that come within `ISLAND_TOUCH` 8 m of neither a larger piece nor a carriageway. Routed roads and land-growth lanes are roads; tracks, footpaths and fords are not. The ground goes back to what grows round it: grazing, common or wet meadow.
- The pieces are found once on the whole window (`land_growth_build.plan_islands`, the painter's own masks), before the painter, so no node decides alone. Their hash is in the nodes' cache key.
- **rm89d1 at 0.2 ha, offline:** 1,799 pieces go, 31.9 of 1,599 ha (2.0 % of the crop). At the painter's scale (2 m, six 1.6 km windows) 281 lone pieces become 84; what is left is slivers, the largest 0.013 ha. The furlong rows stay 472 field and 833 pasture, 0 faults, 48 of them elsewhere.
- Off: the same bytes painted and the same 1,305 rows (`land_growth_islands_test.py`). Not seen in game; the pictures (`land_growth_draw.py`) don't draw it.

**Hero-spot verges** (11-22; Relay-2 from rm89c2's tour: N1, N2, W3 and W4 stood in mid-wheat with a bare hole round them):
- The painter keeps a wayside green round each R-121 anchor: no crop within 25 m across the road and 1.6 x that along it (`land_growth_fields.verges`). The edge wanders out by up to 5 m with the angle and a 4 m hash.
- The green is short grass, worn to soil and grass within ~9 m of the anchor. Past it a 6-11 m headland of tall grass (`meadow_grass`) where the strips end, then the crop again.
- The anchors come from the run's `land_growth.json` `hero_spots` (`land_growth.py --hero-spots`), else from the build's `--hero-spots` table. Their hash is in the nodes' cache key. The pictures and drapes draw the same masks.
- **Painter dump (rm89lg 5c's painter, round 5's run):** wheat within 25 m was 57-80 % at N1, N2, W3 and W4, now 0 %. Bare soil there was 0-23 %, now 0 % (W4 7 %: the road's worn shoulder, painted after this step). The 25-40 m ring is now 4-7 % wheat and 24-39 % tall grass. Past 60 m nothing changes.

## 9. Open questions

- **Tuning:** household land per culture, the strip size, pasture against arable on steppe, how hard the hard century is.
- **Farm buildings:** a meshdump of the barns and other houses for more kits; the frame cost of the 171 pieces (a frame pair through farmland); farmsteads near villages sit in the navmesh keep-out (14 of 34) and are left out.
- **Trunk roads:** whether the simulation may re-route today's T3 roads by wear, or only add to them (proposal: add, and re-rank only).
- **Crowding:** our settlements are 2-5x denser than the research (ROADS_LOOK.md 7). Trial 1: lands ~1 km across, median spacing 0.8 km; households are scaled to the land (section 8).

## 10. The organic world build (2026-11-22): everything from a cause

The user, 2026-11-22: "i dont want to have to hand design the world, i want you to organically design how the world would evolve and look based on a simulation", and "make the world actually filled with things to do and less empty". The rule on R-122 (REQUESTS.md): nothing in the countryside is placed or tuned by hand or to a quota; a thing is where it is because of a cause the simulation can state; counts along a road are a measurement, never a target; a result that looks wrong is fixed in the model (a missing cause), not by moving the thing. The ten hand-placed landmarks give way to simulated ones. Settlements keep their native look; the user's pictures (kcd2_refs) say what the results should look like.

This replaces this section's first version of the same evening (7ca9aa0d), which had a road census with target counts as a gate, hedge shares by culture, and the older wilderness sites as fixed seeds. All three were quotas. Sargot window first (rm89), then region by region; every part behind a builder switch.

**Player moment:** I ride out of Sargot and in five minutes pass a working farm, a hedged lane, a mill on its stream, a shrine at the crossroads, a deserted hamlet with a story, an inn at day's end. None of it looks placed, because none of it was, and each is a place I can do something at (R-125).

### 10.1 Measured today (a measurement, not a target)

`ride_census.py`, run 6, what lies beside the built roads round Sargot, the ten hand spots not counted: within 60 m of the first 6.0 km of road 1 shrine; of 17.1 km 2 shrines; of 36.8 km 6 shrines, 3 farmsteads, 1 deserted hamlet. A farmstead's median distance to a road or lane is 164 m, a mill's 306 m, a deserted hamlet's 108 m.

**What that says about the model:** it knows soil, slope, water and walking cost, but no one in it trades, travels or keeps animals. So nothing in it has a reason to stand by a road. The causes below are what is missing; the census is read again after each, and whatever it then says is the answer.

### 10.2 The missing causes

| Cause to add | What follows from it (kinds) | What it reads |
|---|---|---|
| **Households live somewhere**: each holding's house stands where its daily trips cost least (fields, water, lane, neighbours), on ground it can build on | farmsteads and cottages drift to the lanes and water by themselves; hamlets take their shape from a lane, a green or a spring | holdings by household, the travel graph |
| **Surplus goes to market**: what a household does not eat is carted along the cheapest road in its season; a cart is worth more on a worn road | the trunk roads' real traffic; alehouses and inns where carts must stop for the night (a day's haul from the last bed), toll bars where a lord can charge, carriers' rests at fords | yields, the market towns, cart cost |
| **Travellers**: pilgrims, messengers, peddlers, levies, between settlements with a reason (market, shrine, castle, kin) | wayside crosses and shrines where many prayed for the same danger (fords, climbs, boundaries), wells and benches where the feet rest, ambush places where a few pass | trips, hazards (10.4) |
| **Animals**: stock by household and pasture; moved by season, folded at night, watered | folds, shepherds' huts, drove roads (wider verges), pounds at lane junctions, watering ponds, hedges and dead hedges where stock meets corn | pasture, stocking, arable |
| **Grain needs a mill**: grain trips go to the stream reach that repays a leat; a mill lives while its grain does; a dry upland with wind takes a windmill only when its culture builds them | watermills, windmills, mill tracks, weirs; a ruined one where its village died | stream fall, yields |
| **Fuel and timber**: a household's year of wood comes from the nearest wood by cost; a wood recovers or is worn out | coppice stands, wood yards, charcoal where a smith or a town burns it, clearings and scrub | wood, demand |
| **Tenure and law**: lords, abbeys and towns hold land; lines move when a holding is won, sold or fought over | boundary stones (older marker where the line is old; a moved one where it was disputed), gallows at the edge of a hold's jurisdiction beside the road its people use, burnt hedges | claims, the hard century, kingdoms |
| **Deaths and recoveries**: war, murrain, plague, drought, flood and the hard century each with who it struck | deserted hamlets with a cause, ruined mills, half-worked fields, chapels left, hidden hoards | household state, flood lines, herds |
| **Enclosure**: land is hedged when someone gains by it: stock against corn, a lord's sheep run, an orchard, a garden; older hedges are thicker | hedges, walls (stone where the plough turned it up), fences round closes, field gates, stiles | stock, stones, tenure, age |
| **Nature** (the user's pictures: wood floors, streams with boulders and roots, rock outcrops, still lakes with reeds, sandy tracks under pines, undercut banks, uprooted trees) | woods by age, soil and grazing (understorey, dead wood, clearings, ages), streams by flow, bed and banks, rock where the slope and geology show it, ponds where water gathers, marsh where it stands, flower meadows where cut late | climate, soil, relief, flow, stock and felling |
| **Roads by wear and upkeep** | cobbles near towns that pay, holloways where wheels cut soft ground, abandoned lines where traffic moved | wear, tolls, soil |

The order: trade and travel first (10.2a, built; it explains most of "nobody by the road"), then households by their trips, then paths worn by that traffic, animals, fuel, tenure and deaths, enclosure. Nature is water-rivers-2's lane since 2026-11-22: this run takes their brooks (a mill's fall, a household's water), woods by age and soil, and gives back who grazes, fells, ploughs and leaves which ground in which year.

### 10.2a Trade and travel: built 2026-11-22 (`land_growth.py --trade`, `land_growth_trade.py`, off by default, offline)

The user, 2026-11-22: "in vanilla we do have people trading ... theoretically there should be some good data for the simulation". So the trade is the campaign's own:

| What moves | Rule and source |
|---|---|
| People | the campaign's hearths and prosperity, on the one scale of the user's cities of 1200 (Sargot, prosperity 4500) |
| Each village's party | to the town it sells in (its own, or for a castle's village the nearest town of its kingdom); how often, how many and with how much goods from its village type, hearth level and store, as `DefaultVillageTypes`, `VillageProductionCalculatorModel`, `GetWarehouseCapacity`, `VillagerCampaignBehavior` and `GetIdealVillagerPartySize` give them (a wheat village of 300 hearths: 27 people every 3.3 days) |
| Caravans | two merchants a town, one caravan each; from town to town by worth over days on the way, no farther than five times the towns' mean gap, over the whole map's roads |
| Kin, church, hire; hamlets to their village; a castle's errands | households' own trips to the three nearest places |
| Firewood | the towns' need, from the nearest worked woods until used up |

Who can live off that: a wayside alehouse or inn opens only where its stretch of road keeps it and every house it takes custom from; a watermill where a leat has the power (a wing weir on a navigable river, never across it), a windmill on open high ground for a people that builds them; a smith by households and horses; a cross where somebody died (by traffic and danger); lonely wooded stretches where robbing pays are listed for R-125.

Run 6's window, measured (not a target): 29,452 people, 17 caravan journeys a day through it; passers a day on T1 roads median 30 (p90 119), T2 20, T3 12. 35 wayside houses live (12 with beds), 13 windmills, 3 watermills, 3 wayside smiths, 15 crosses, 49 lonely stretches. **R1 (10.1 km): 5 places within 60 m of the road, 0 in run 6**, longest gap 3.2 km (the road still has nobody living along it: the households cause).

Against the research: 67 of 83 settlements keep a house of their own, and the window has one house for about 290 people; England's 1577 count was one for 142, so this errs low, not high (a town counts once here). 36 smiths and 16 mills for 4026 households outside the towns (one for 112 and 252) against Domesday's one mill for 45: **the window has 1.4 km of streams; everything else is a navigable river**, so watermills wait for nature's brooks; 1156 households have no mill in reach. A third of the villagers' way and a seventh of the caravans' is off the built roads: the mismatch to look at first when the paths are re-worn.

Open: a logged campaign to check the rates (0.5 day and one run of about 20 minutes: each caravan's and villager party's trips, as a measured map of which roads are busy).

**Model gaps found by building:** every "could not stand" the builder reports is a cause the model lacked (buildable ground, flood, own ground, a road). It is fixed in the model and counted until zero.

### 10.3 Part 1: what each point becomes

Pieces are native or ours (`tools/assets/models`, with anchors `sp_*`, `use_*`, `passage_*`); the kit follows the owner's culture (window: Vlandia 29, Battania 19, Empire 16 of 64 seeds) and the household's means, crop and state. Nothing is chosen for variety; variety comes from different households. Sizes come from `native_boxes_cwe_world.tsv` and the meshdump (739 meshes); one meshdump run from the main menu (about 60 names, 3 minutes) closes barns, carts, wells, ricks, fences.

| Place | Pieces |
|---|---|
| Farmstead, cottage | V: `european_village_house_a..d, f`, barn `european_village_barn_a/b`, store `european_village_storage_a`, sheds `hut_a..c`; B: `pict_houses_c..h`, `battania_barn_b`, `battania_storage_wood_a..c`; E: `empire_village_house_a..d`, `empire_village_barn_a/a2`, `empire_house_shed_a`, `empire_house_storage_a`; yard: `bd_waterwell_a`, `bd_trough_a`, `bd_hay_cart_a/b`, `bd_plough_a..c`, `stand_straw_a/b`, `bd_wood_heap_a`, `cwe_beehives`, `cwe_olive_press` |
| Mill | `cwe_watermill_vlandia / empire`, `battania_watermill_*`, `cwe_windmill_vlandia`; leat and weir in the fine heights and water |
| Inn, alehouse, relay | `cwe_inn_vlandia / battania / empire`, `cwe_alehouse_vlandia`, `cwe_relay_empire`, with rails, troughs and carts |
| Shrine, cross, stone | `cwe_wayside_cross_vlandia`, `cwe_chapel_*`, `cwe_standing_stone_battania`, `cwe_milestone_empire`, `empire_statue_bust_place_a`, cairns, offerings |
| Gallows, toll, deserted ground | `gallows`, `cwe_toll_booth`, burnt and fallen houses, platforms and ridge-and-furrow in the fine heights, saplings, graves |
| Fold, pound, charcoal, wood yard, kiln | `cwe_charcoal_clamp`, `hut_*`, fences, `bd_wood_*`, stone piles |

Rules kept from the farm pieces (section 8): dry, gentle and foundation-deep on the final ground, off carriageways, settlements' own ground and the navmesh keep-out, navmesh cut, yards painted, trees and crop off. They are the **household's own buildable-ground test in the model**, so a place is sited right once; the builder's part A check (below) then only confirms it and reports a miss as a model gap.

Pieces move to streamed countryside cells (one static group `cwe_lg_farms`, 174 pieces on rm89d3, is always loaded today).

### 10.4 Part 2: hedges, fences and walls

By the enclosure cause: where corn meets stock, where a lord runs sheep, round gardens and orchards; a hedge older than a generation is thick with trees, a new one a dead hedge of wattle; walls where the fields are stony; none on the open common. Built as flora (`flora_shrub_a..d`, tree-flagged; a hedge is an instance every 2-3 m), fences as small pieces (`cwe_fence_wattle`, `barn_fence_*`, `cwe_fence_rail`, `cwe_fence_drystone`, `empire_garden_wall_*`). Length is an output, and the frame pair decides how much of it can be drawn, not the other way round. Run 6's drawing rules (lanes both sides, parish lines: 101 km) are replaced.

### 10.5 Part 3: the story layer

A state and a story are what happened to a household, with its step and its cause; the place shows it:

- **Deserted hamlet** (10 in run 6, the cause not saved today): who struck it (levy, murrain, plague, drought, flood, feud); platforms, grassed lane, the well fallen in, gone-wild hedges, saplings on tofts, furrows under the pasture.
- **Boundary stone:** two owners, the age of the line, a moved stone if it was contested.
- **Gallows:** the hold whose law it is, its state when the hold changed hands.
- **Old holloway, quiet inn, half-worked field:** traffic and hands that left.

### 10.6 Part 4: the point table

`native_land_points_<scene>.tsv` and `native_land_anchors_<scene>.tsv` as sent to things-todo-wild (waiting for their answer). New: columns `cause` (the sentence the simulation states for the place), `since` (the year of the run), `founder` (settlement id), `fate` (lived in, fallow, deserted, burnt) and `state_year`, so R-125's content can say why and since when. Written from what was really built, after the navmesh, with the contract rules and tests of `native_worksites`.

A place that is an inn, relay post, mill, tower or work site is also written as a row of `wilderness_sites_<scene>.tsv`, in scene metres: the game's own people and talks for those kinds (WildSites, TavernLife) then come from the run. Today's window file is the whole map's copy in map metres and shows nothing (found 2026-11-22).

### 10.7 What exists already, and what it is for now

- **Part A, built 2026-11-22 (9746ee7e):** our own buildings on a window build (`--wilderness`), in scene metres, checked for dry gentle ground off roads, cut from the navmesh, with yards, the game's sites file in its frame. The machinery is kept (it is how the run's places will be built). **The sites themselves are not used:** they come from `wilderness.py` with density settings ("medium", one inn per leg over 2.5 km), which is a quota, and fitting moved some of them up to 60 m. `--wilderness` stays off in the daily build.
- The 34 farmsteads' kit and gates (`--land-growth-pieces`), crops, woods margin, islands, rows: as built, all from the run.
- The ten hero spots are out of builds from rm89f1 on (relay, 2026-11-22; kept in the repo, switch off), with R-121's anchors and verges: the run's own `hero_spots` and `hero_yards` fields are left out by running it without `--hero-spots` / `--hero-yards`.
- Of the 76 older wilderness sites in the window the run has a reason for 4 (inn (7019,1139), old shrine (5545,2391), watermills (9674,2121) and (4243,6144)); with trade run 7 says which of those too.
- Window tables are in the frame the game reads since 0664ce9c (`window_tables.py`): wilderness_sites, interiors_in_buildings and river_flood had been read 11-16 km off.

### 10.8 Cost, and what is cut first

Days are estimates, offline first; builds are Sargot windows.

| Step | Days | Builds | Frames owed |
|---|---|---|---|
| 0. Window building machinery (part A) | done | 0 | with step 4 |
| 1. Meshdump run | 0.2 | 1 run of 3 min | none |
| 2a. Cause: trade and travel (10.2a) | done (1434cddc) | 0 | none |
| 2b. Households by their trips; paths re-worn by the traffic (run 7) | 2 | 0 | none (offline: census, maps) |
| 3. Causes: animals, fuel | 2 | 0 | none |
| 4. Kits for 2a-3's places, streamed cells, anchors, point and sites tables | 3-4 | 1 | the pair for the 174 pieces already built **first**, then the new ones |
| 5. Causes: tenure, deaths with the campaign's kingdoms and borders; states and stories | 3 | with 4 or 1 more | with 4 |
| 6. Enclosure: hedges and fences | 3 | 1 | its own pair |
| 7. Nature | water-rivers-2's | theirs | theirs |

Lake and pond edges and views: not a job yet. R1 has 101 points every 100 m; a town or castle over 600 m off is in sight from 90, water from none, and the visible land is 1.3 km2 (median, p90 1.8). The widest views: R1 at 1.1, 2.2, 4.6, 7.4 and 8.8 km. Light shafts and mist are noted as a need, not built.

Frame limits: +1.5 ms mean, +2 ms p90 / p95 a 360 m window. Memory is read at the pairs.

**Cut first, if frames or days run out:** whatever the pair says costs most, by kind, starting with loose yard props, then hedges away from lanes, then cottages' gardens. The model's causes are not cut; what the builder draws of its result is.

### 10.9 How a result is judged

1. The user's pictures beside the preview and the tour shots.
2. The census and the spacing statistics, read and reported, with the cause list that explains them. A gap or a crowd is first a question for the model.
3. The gates that are about faults, not amounts: the weirdness, jaggedness and budget gates of section 5, piece over piece, anchor off the navmesh, hedge on a carriageway or under water, a place the builder could not stand.
