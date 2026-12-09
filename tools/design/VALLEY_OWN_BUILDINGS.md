# Our own buildings in the countryside (R-134)

The player moment: riding the valley, you pass a chapel at the edge of a hamlet that has grown to nine households, see a
church tower over the largest, smell a charcoal clamp in a village's wood, look up at a castle's watchtower and its beacon on
the high ground, pay at the booth before a town's great bridge, glimpse an abbey on quiet ground off the road, and pass a
watch tower where outlaws lurk. Every one stands on a level yard, not sunk into the slope. Pillars: land with a story,
systems shown in the world.

Settlements keep their native look: these stand only outside them. Nothing is placed by hand. All 49 of our buildings now
have a cause somewhere (the valley or the whole map).

## The valley: what places a building, and why
The land run's own inns, alehouses, mills and crosses were already built (`--land-growth-places`, `land_growth_places.py`).
`--land-growth-own-buildings` (off by default; needs `--land-growth-places`) adds `land_growth_own.py`:

| Building | Cause | Rule |
|---|---|---|
| chapel (Vlandia, Empire, Sturgia), holy well and its keeper's clochan (Battania), shrine (Khuzait), qubba (Aserai) | a grown hamlet | 9 households or more; at the hamlet's edge, 35 m past its outermost house, towards its mother village |
| church (Vlandia, Empire, Sturgia, Nord) | the largest hamlet of a parish | 15 households or more and no other church within 2.5 km; it takes the chapel's place |
| charcoal clamp | a village fells its wood (`land_work` kind wood) | one a village, at its first wood site |
| watchtower (the castle's culture) | a castle | the highest ground 500 to 1,500 m out, if 10 m or more over the mean of that country; one tower a hill (400 m), the nearer castle holds it |
| toll booth | a town's great bridge | the longest highway or trade-road bridge within 3 km of the town; 14 m beyond the town-side end, 7 m off the road |
| abbey (Vlandia, Empire) | a town endows it | 1.5 to 3.5 km out, 300 m off every carriageway, 800 m from every settlement, the levellest such ground; 3 km between abbeys |
| bath house | a mansio keeps a bath | 24 m behind every Imperial inn of the run, away from its road |
| beacon pyre | a castle signals its town | the highest ground on the line between them (the middle half), 8 m over the line's mean, 600 m from any tower or beacon |
| motte and bailey (motte, timber keep, palisade, gate) | a manor far from its lord's castle | the Vlandian village farthest from any castle (over 2 km): its old motte on the highest ground 300 to 900 m out; one |
| watchtower_a | outlaws lurk on a road (`land_places` kind lurk) | the road point with 6 or more lurks within 600 m; 25 m off the road on their side; 2 km apart and from the castles' towers; up to 3 |
| olive press | a village with 20 or more olive plots | at its plot nearest the village |

Chapels and churches lie east-west with the door to the west. Each site then goes through `wild_build.plan` as the run's own
do: fitted to the ground within its search, off roads and water, clear of settlements and other buildings, cut from the
navmesh, its yard painted and kept clear of trees; a site that cannot stand is left out and counted. `own_buildings_<scene>.tsv`
in the module lists every site with its cause and whether it stands.

Site kinds are the game's existing ones (hermitage, working_site, tower, toll, beacon, fort, landmark), so Places, talk and
sounds already know them. A parish church is a `hermitage` for now (the game calls it a shrine); a `church` kind of its own
needs C# (Places, talk).

## The levelled yard (`--own-yards`, off by default)
`own_yards.py`, on the final fine heights right after `--native-seat`, for every one of our buildings in a window
(wild_build's polys, the run's own inns and alehouses included):
- the pad's level is the highest drawn ground under the footprint, so no wall is buried; the footprint and 2 m round it are
  filled to it (fill only, never cut); a fall over 3 m is listed and left;
- past the yard the fill eases down a 14 degree cosine bank (native_seat's), to the lowest ground it reaches, and fades out by
  two runs where the land falls away steeper; nothing is filled in water or by the sea;
- the coarse heights are raised where the fine ground rose (the game's GetTerrainHeight reads them), and every asset row in a
  yard gets `auto+dz` so CustomAssets' lowest-coarse-ground rule puts its base on the pad (a keep keeps its own lift on its motte).
- a watermill (`lp_mill_N`) gets no yard: it is set into its bank with its wheel on the river, where wild_build seats it (a yard
  lifted the wheel side 1.5 m over the water); O1 allows its bank side up to 3 m in the ground. A yard that would reach water
  under its footprint is left too.
Census: `own_yards_<scene>.tsv`. A plan writes `terrain_coarse_plan_<scene>.npy` so the inspector seats `auto` rows on the
plan's own coarse heights.

## The whole map (`wilderness.py`, `worship`)
Run after every other stage, so no earlier site moves (on HyMap's inputs the 670 sites today's code makes stand byte for byte):
- a parish church for a village of Vlandia, the Empire, Sturgia or Nord, 450 m out on its way to its town, one in 3.5 km (38);
- an Aserai town's musalla, the Friday mosque outside its walls with its minaret, 900 m past its edge (8);
- a saint's qubba on an Aserai village's high ground within 600 m (3); a Khuzait spirit shrine within 800 m (1);
- a Nord town's or castle's varda on its highest ground within 1.5 km (2).

## The inspector: O1
`inspector/ours.py`, for every one of the 49 (kinds.tsv `ours_building`): the yard (its uphill side sunk over 0.3 m, a fail over
1 m, or 0.5 m of fall under it), another of ours within 1 m (a keep on its motte exempt), a placed tree or a native piece
through it. S1, S2, W8, R2 and S4 judge them as before.

## Proof
Valley plan 8 (2026-11-29, commit 012362fb, rm89vc11 on the land run `cwe_fb2\runs\run7_w2`, no game; results
`cwe_fb2\a8\ob_plan.txt`, census `own_buildings_cwe_naval_rm89vc11.tsv`):
- 47 of 51 sites stand: church 2/3, chapel 8/8, clamp 7/8, tower 8/8, toll 3/3, abbey 4/4, bath 2/3, beacon 5/5, motte 1/1,
  watch 2/3, press 5/5. Left, each with its cause: church_hamlet_24 and clamp_35_31_wood too steep, bath lp_inn_11 outside the
  window, one watch.
- Yards: 101 levelled, 3 watermills set into their banks; 604 coarse vertices raised; 101 asset rows seated on their pads.
- O1: 108 judged, **0 fail**, 13 findings (seven sinks of 0.3-0.6 m, three mills in their banks 1.4-2.4 m, three "trees
  through it" from the flora the plan reuses: a real build gives the flora our footprints to clear).
- The whole pass against the vc11 build: 36 new, 86 fixed, **no new fail**. The new findings are S8 (eleven of our towers,
  abbeys and beacons over 80 m from a road: they stand on high ground by cause), S1/S1c 0.3-0.7 m and S2 stone piles. The
  plan's 5 fails are R2 native huts and tents in a carriageway, already in the build.

Build line: add `--land-growth-own-buildings --own-yards` to the valley build (with `--land-growth-places` and the land run's
`--land-growth` inputs); both default off.

## Not done yet
- Step 3, the quality pass on the models (even texture repeats, straight clean walls): the carpentry kit
  (`claude/r-127-wayside-carpentry`) has the pieces to reuse. Needs looks checked in the previewer; cut from this round.
- A `church` site kind (C#), and the whole-map sites have not been through a whole-map plan.
- People and horse spots round our buildings are S5's seating.

Audit: `roadmap/OWN_BUILDINGS_AUDIT.md` (shared notes). Tests: `tools/world/tests/test_land_growth_own.py`,
`test_own_yards.py`, `test_wilderness_worship.py`, `tools/world/inspector/test_ours.py`.
