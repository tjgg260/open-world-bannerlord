# The Sargot valley: people, roads and places (R-122, R-125)

S5, 2026-11-23. The order the user chose ("your way"): roads that move first, one playable valley, nature cut back, whole world last. Everything from the simulation, nothing placed by hand, no quotas.

**Player moment:** I ride out of Sargot's gate onto a road with people on it. A villager party with its carts comes the other way. I pass an alehouse because enough of them stop there, farms where the ground feeds someone, two houses left empty since the hard century. I ask, and the answer is true.

## The valley

Window metres x 1046-5283, y 2115-7467 on rm89 (22.7 km2): Sargot and V7's town, castles V1 and V7, 14 villages, nearly all Vlandian, two border villages of Battania. They sell wheat, flax, olives and iron. The villages that sell in Sargot: Etirfurd, Calioc, Castle V7's two.

## What is in it (run 7 on rm89e1's built ground and water, 23-11 01:10; a measurement)

| What | Valley | Why it is there |
|---|---|---|
| Farmsteads, cottages | 58, 123 | households the native village scenes have no house for (a scene shows 14, hearths differ), where a year's trips cost them least; 63 of the cottages are Sargot's own people outside its wall (its houses at 3 households each hold 204 of 267) |
| Left in the hard century | 51 sites | the last to settle at the peak (200) left; each has its year |
| Inns, alehouses | 3, 9 | the road's custom keeps them and the house they take it from |
| Watermills, windmills | 3, 6 | households in reach; the built window has few streams |
| Smithies, crosses | 2, 3 | households and shoeings in reach; where people died (no building for a smithy yet) |
| New ways | 0.7 km of lanes, 5 km of tracks, 31 km of paths | worn by the trips; the built roads carry nearly all of it |
| Land | 28 % arable, 13 % pasture, 11 % gardens (olives 7.7 %, vines 2.2 %), 14 % worked wood, 30 % rough | what each village makes |
| People at work | 199 in 38 gangs at 10:00 on the second day of summer | who works which furlong, by the year's operations and the hands each village has (`land_growth_labour.py`) |

Map: notes, folder r122_land_growth, run7/valley_map.png. Test files pass; the labour plan's too.

**Why Sargot's middle has no farmsteads:** Calioc (132 hearths, 6 households by the map's houses a hearth, 19 houses shown) and Etirfurd (101, 5 against 11) hold everybody inside; V6_4's and castle V1's the same question was not checked. Land near them is worked from the village. What a rider meets there is the work: see the labour plan.

**Wayside houses, a range:** 49 in the window; 25 to 75 as a house's living goes from one and a half times to two thirds, 39 to 60 as villagers spend half to twice.

## Which households work the land (the relay's check, 23-11 01:33)

The same valley under three rules. The scene is the fixed side (settlements keep their native look), so the rule whose people match what the player sees is the one.

| Rule | Households at work in the valley's villages | Hands | Outside | Idle land, window | People at work, summer 2, 10:00 | Longest gap with work (s): R1, castle_village_V1_1, V6_4, castle_village_V7_1 |
|---|---|---|---|---|---|---|
| hearths only (19 houses in Calioc, 6 lived in) | 237 | 475 | 59 + 118 | 807 ha | 152 | 132, 134, 130, 216 |
| **houses shown as a floor (every house lived in)** | **275** | **550** | **59 + 118** | **452 ha** | **199** | **112, 94, 94, 216** |
| houses weighted by hearths | 187 | 374 | 35 + 105 | 783 ha | 177 | 132, 134, 130, 316 |

Taken: the floor, because the player sees Calioc's 19 houses with smoke and hearths only leaves 13 of them empty, weighting 11. Where hearths are more than the houses shown, the extra live outside (as before). The land still has 452 ha idle in the window (the vintage 102, olives 75, vines 55, reaping 54): more land than hands, not a fault to fill.

Sargot at 2, 3, 4, 5 households a house: 131, 63, 0, 0 live outside. 3 is taken and soft.

## The ride with traffic and events (23-11 01:45)

r122_land_growth/ride_table/ (ridetable.py on things-to-do's road_table.py; run 7 as handed to window 1, rm89e1's roads, offline). Each place, settlement (60 m of its edge), gang (150 m), event person and party counts once a pass; parties are drawn along the road at the run's own journeys a day, over every fourth day of the season at 8, 12 and 17 h, as if everything were built. 8 m/s.

| R1, 10.1 km, 21 min | one thing every | longest gap s: places | + settlements | + work | + events | + parties | time in gaps over 90 s |
|---|---|---|---|---|---|---|---|
| spring | 17 s | 154 | 151 | 115 | 115 | 115 | 20 % |
| summer | 16 s | 154 | 151 | 126 | 126 | 124 | 19 % |
| autumn | 17 s | 154 | 151 | 132 | 132 | 130 | 28 % |
| winter | 18 s | 154 | 151 | 144 | 144 | 142 | 32 % |
| summer, 22:00 | 20 s | 154 | 151 | 151 | 151 | 149 | 36 % |

- The average (one thing every 13 to 48 s on 19 roads) is inside the bar; the spacing is not even: the farms stand together, and 5 to 48 % of a ride is in gaps over 90 s. Work fills gaps most, events and parties least (R1: 5.6 people, 2.9 parties a ride).
- 'Longest gap 112 s' and '94 s' for R1 were two good summer days, not the season: 126 s is the summer's, 151 s the worst day's.
- Longest gap over 150 s in summer, most days: castle_village_V2_1 only (its 297 s is road outside the valley). castle_village_V8_1 lies on the line (141 s, 152 at the worst), and with castle_V7, castle_village_V7_1, V6_4, V6_2, V6_1 and R1 has days at 150 to 160.

**What the game shows of these columns (23-11 10:50).** Places, settlements, events and parties: yes (the built pieces and wild buildings,
the settlements, R-125's land meetings, the campaign's parties). **Work: not as counted here.** No game code reads land_work: the game
opens land_places, land_causes and land_trips only. The field workers in the game are R-119's field_work and pasture_flocks (switches 0 in
shipping, on in the valley builds) over native_worksites' furlong rows. They staff the 4 furlongs nearest the player, 6 people each, when
WorkCalendar's hour share times FieldRules' crop share by season says so, not by the land_work plan. So the '+ work' column (and the labour
change below) is what the land would show once field_work follows land_work, and the gaps the player meets today are nearer the
'+ settlements' column plus whatever of those 4 furlongs lies within 150 m of the road.

Labour, for the second window (claude/s5-land-work-days): a village ploughs with the teams it yokes (one to four households, three people a team) and a garden is tended daily, instead of every hand on one operation until it is done. R1 in summer 126 -> 102 s; spring 115 -> 129; autumn 132 -> 126; winter unchanged. Idle land 452 -> 688 ha (165 ploughing and sowing, 136 fallow: the teams are the limit; soft).

## Roads that move

- The campaign's own parties take the built roads by the game's rule (army-movement-build). What the run adds: the trips, measured (168 logged days), and the lanes they ask for.
- Lanes were never in the road graph: now they are edges with junctions and gates at both ends (`--land-growth-graph`), on the tier raster too.
- D067, the graph and the paint agree (with `--graph-roads`, off; things-todo-wild 12-01, branch claude/d067-graph-roads-joins). An edge
  was [node] + the whole lane + [node], so a node behind the lane's end gave a join that ran back along the lane (parties walked a 36 m
  zigzag), and a gate up to 320 m away a straight chord beside the gate's own road; `--graph-roads` then painted those chords, a second
  road 4-40 m beside the lane (vc13: 28 stretches, 3.3 km on the offline replay). Now each join leaves the lane at its point nearest the
  node, a lane whose joins meet folds out (6 on vc13), a gate join takes the gate's own road where it passes 10 m nearer (21 on vc13), and
  the painter paints only the gaps of an edge, never a stretch that lies beside a painted way (that way is the parties' road). Replay on
  vc13: 50 lane edges, 42 stretches painted (2.9 km), 34 beside a way left to it (0.9 km, was 1.8), 0 doubled. The plan and the build print
  the count and stop on a doubled road (`graph_roads.paint_plan`).
- A window had no road speed at all (the raster was empty): fixed for rm89f1 (5f06e493).

## Builds and what you see when

| When (est) | Build | What is new to see |
|---|---|---|
| 23-11 | none | the trip table, run 7's maps, this page |
| 25-11 | valley window 1 | roads with lanes as edges and road speed, run 7's fields, vines and olives, farmsteads and cottages; parties walk the roads (with army-movement-build's switch) |
| 28-11 | valley window 2 | the run's inns, alehouses, mills, windmills and crosses built, the places table; things-todo-wild's events hang on it |
| 01-12 | frame pairs | farm pieces, then the new buildings; pieces in streamed cells |
| 03-12 | valley window 3 | deserted sites as ground, the smithies, wells, carts and barns (after a 3-minute mesh run), nature's brooks if their first set is in |
| 06-12 | on CalradiaWorldEngineSim | the valley to ride (integration builds it) |

My days: run 7 and tables done tonight (1), builder wiring (2; places, lanes and tables written, not built), kits after the mesh run (2), streamed cells (2), fixing what the builds show (3).

**Overrun rule:** half over an estimate, I stop and say so.

## Cut from the valley

Hedges off the lanes, garden fences, tenure (boundary stones, gallows), other cultures' kits, the whole-map run.

## What decides it

1. The user rides it.
2. Frames: +1.5 ms mean, +2 ms p90 / p95 at a spot, each kind by its own pair. The farm pieces' pair ran once (20261122_232306) and is void: the machine guard's memory line, and a lever that hid nothing. A lever that finds the pieces by place is written, not compiled.
3. Every place has a cause; every place the builder cannot stand is a gap of the model and is counted.
4. Census on rides out of Sargot (a measurement), longest gap at 8 m/s with the run's places within 60 m, then with gangs at work within 150 m added (summer, 08:00 to 17:00): R1 305 -> 238 to 305 s; castle_village_V1_1 235 -> 94; village_V7_1 235 -> 120; castle_village_B1_2 276 -> 124; town_V7 235 -> 94; village_V6_4 163 -> 121; castle V7 221 (no field by its road); castle_village_V7_1 298 -> 286. At most 22 people of the field stand within 500 m of a point on those rides; the runtime caps 24. Traffic and events join the table when the census is in.

## Not checked

Anything in game; the road census and how often parties are met (army-movement-build's, not in yet); the rates behind the wayside houses (the answer moved from 20 to 103 over the evening as causes were corrected); a build with any of the new switches.
