# The roads move: the campaign's parties on the built roads (R-125)

**Status 2026-11-23:** ON (`roads_move`=1, section 4b), built: routes (A), knots and keep right (B), the tier check (C), the ride counter and `warm:<days>` (D).
First ride pair done on MiniHy (section 4a). Branch `claude/r-125-road-parties`; censuses 1 and 2 (section 2).

## 1. The player moment

I ride the road out of Sargot at eight in the morning. A file of villagers with baskets and a cart comes the other way, strung out along
two hundred metres of road; further on a caravan's guards ride ahead of its mules; a lord's men stand aside at the bridge. They came from
somewhere and go somewhere, as the campaign sends them, and they keep to the road, not the field.

Pillar: people with routines; systems shown in the world. Slice milestone: traffic first (the user's "your way", 2026-11-22), then the
playable valley. It blocks nothing; the events on the roads (things-todo-wild) and S5's lanes lean on it. No movers are invented:
campaign parties only.

## 2. What is true today (measured)

The rule is already in: `roads_ai` (a party's campaign path follows the road graph), `march_route_going` (a road within 1.5 x the
off-road time, 2.0 x for caravans), `roads_ai_detour`, `party_road_snap` (the men are shown on the road when the campaign path's chords
cut its bends). Bandits keep off by design. Sources: `road_census.py` on S5's log of 43,765 land trips over 168 days (a trip's straight
line stands in for native's path) and retained runs.

| Within 60 m of a road, share of time | villagers | caravans | lords |
|---|---|---|---|
| rm89e1, walking straight | 25 % | 20 % | 25 % |
| rm89e1, today's rule | 60 % | 62 % | 43 % |
| shipped graph, same area, today's rule | 70 % | 92 % | 73 % |

Walking straight, the median party is 129-183 m from a road. What keeps parties off, in order of size:

1. **Trips under 1.5 km never take a road:** 39 % of villagers' time, 26-27 % of lords'.
2. **A window's graph stops at its rim (windows only):** 44 % of caravans', 38 % of lords', 8 % of villagers' time on rm89e1. The
   shipped graph has none. Run 20261122_214857: 277 trips considered, 54 routed.
3. **A trip joins at the nearest NODE, in a straight walk of up to 1.5 km**, not at the nearest road point.
4. **"Road too long":** 1-9 %. Leave it.
5. **Not a cause, a broken count:** rides in rm89 windows reported "0 on a road" because `road_tier_<window>.png` is empty there (S5,
   claude/s5-land-life-run7 fixes the builder) and the ride's counter asks it. Road speed and the bridge check are dead in windows too.

Two limits no rule of mine changes:

- **Few parties.** About 10 campaign parties (villagers 4.0, caravans 3.75, lords 2.3) are out within 3 km of Sargot at any moment. On
  the 41 km of road there, all ten would be one every 510 s at 8 m/s, averaged over every road.
  **Census 2 (2026-11-23), the proposed rule (joining at nodes, from 400 m):** 9.97 of those ten on roads in rm89e1 (9.69 in the shipped
  graph, same area) against 7.1 and 8.3 by today's rule. Traffic gathers: the busiest 2 km have one every 152 s, 5 km 194 s, 10 km 243 s.
  **S5's run 7 under this rule** (2026-11-23, offline, with window 1's lanes): share of journeys on a road, then of hours within 60 m of
  one: villagers 86 %, 93 %; caravans 85 %, 94 %; lords 80 %, 92 %. No road reaches the window's rim, so a party crossing it leaves the
  road there. The census files are in the shared notes, `r125_road_census`.
- **A new game is empty.** Villager trips in the log: 35 on day 0, 92, 118, 163, then about 210 a day from day 4. The first trip to or
  from Sargot leaves on day 3.4. At 46.6 real minutes a campaign day that is about 2.6 hours of play.

## 3. The design

One switch, `roads_move` (0). Off, everything is as today.

**A. The route (RoadRouting.TryRoad).** The path that is written stays the campaign's route and its timing; nothing is moved by hand.
- No 1,500 m floor (S5's run 7, 2026-11-22: settlements in the window stand 917 m apart, median nearest, so the floor keeps 65 % of
  villager and lord journeys off every road; only 1 % fail on slack). Trips from 200 m; the join distance allowed is a third of the trip,
  at least 100 m, for a trip under 1,500 m, and 1,500 m as today above it. The slack test is unchanged.
- Join and leave at the nearest road POINT: per end, the two nodes of its nearest segment are tried, each with the stretch along the
  segment, and the cheaper taken. A segment's 12 m polyline is cut when the graph loads (immutable), so a worker still allocates nothing.
- A trip that leaves the graph rides it as far as it goes: the road replaces native's path from the join up to the point where that
  path is last within 1.5 km of a road, then native's own points follow. Windows need no rim nodes for this. Rim nodes let it use the
  last stretch too.
- Slack and every guard (walkable legs, detours, islands, 128 points, no fleeing, chasing or sea party, bandits off) as they are.

**B. Shown on the road.** As today: `party_road_snap` and the column. Two changes:
- The anchor eases on and off at the existing 2.5 m an update, never in a jump; on no road it walks its path as today.
- **Strung out, not clumped:** a villager party of 12 or more walks in 3 to 5 knots, 30-50 m apart, along the road behind its head, within
  a 200 m length; a caravan keeps its column with the train trailing. No agents are added and the campaign party is one. Two
  columns meeting keep right (0.8 m) so they pass; holding the rear one back is cut for now.

**C. The road tier check.** When the graph loads, every eighth point must lie on the raster; under half, the raster is dropped and
`TierAt` uses its own fallback (the nearest road within 20 m), with one log line. So rm89e1 is measured rightly without a rebuild.
The shipped world's raster passes and nothing changes.

**D. The measure (test only).** The ride counts, by kind, every party whose shown men come within 300 m of the rider and within 60 m of
the ROAD LINE (the graph, not the raster), the first-seen time, the gap between meetings, and the distance to the road of every shown
anchor. A test word that lets the campaign run some days first gives a mature world, at the price of load time.

**Cost.** Path code runs on path requests, not per tick: today's is 0.5 ms a call at worst on the main thread; the census counted
277 in six minutes. The join search is two segment look-ups (100 m cells, 20 m to 1.5 km); budget 0.1 ms a request, 200 parties. Knots
and the gap rule add one look at the groups near the player twice a second: under 0.1 ms. The tier fallback costs only in a window.

**Cut list, in order:** holding up at gates beyond what `party_arrivals` does; resting at inns (that comes with `march_day`, R-111,
still waiting for its proof); the pass-after-60-s rule; a caravan's train of separate carts.

## 4. How we will know

1. Offline, xUnit: the join, the splice and the knots as game-free rules (the corner counts fit 128, no knot past 200 m, no
   backward step at the join, an unchanged route when the switch is off), and the tier check.
2. `road_census.py` with the proposed rule: share of time near a road before and after.
3. One on/off ride on rm89e1 with the ride counter (D) after some campaign days: met by kind within 60 m of the road line, seconds
   between meetings, shown anchors off a road, frames p95 / p99 / worst. Both arms the same world, same days, back to back.
4. The daily build's R1 frame check; the user's playtest for how it looks.

## 4a. The first ride pair (2026-11-23)

MiniHy (cwe_naval_hyw, the shipped world), DLL c26d666e both arms, `livingnew town_V1 warm:6`, ridden by road Sargot - village_V6_2 -
village_V1_1 - Sargot (11.4 km at 12 m/s, 15.8 min), gc 99, back to back, least free memory 3.4 GB in each (valid).

| | off 20261123_164248 | on 20261123_171312 |
|---|---|---|
| trips on roads (whole map, from the warm-up) | 1,561 of 3,507 | 14,451 of 22,109 (14,003 by roads_move, 12,145 under 1.5 km) |
| parties met within 300 m | 7 | 9 |
| of them within 60 m of a road line | 5 | 8 |
| met on the road, mean gap / longest | 4, 78 s / 111 s | 8, 86 s / 370 s |
| of them not bandits | 4 (Zenon and Pelisor caravans, Villagers of Mot, Jaculan patrol) | 5 (Helmold and Edwain caravans, Villagers of Calioc and of Mot, Armund) |
| frames mean / p95 / p99 / worst, over 100 ms | 20.8 / 30.6 / 40.7 / 131, 5 | 20.3 / 29.9 / 40.2 / 267, 6 |

- At the rider, little difference: without bandits 4 / 5 parties met on a road (3 of the on arm's 8 are looters). The whole-map gain is real
  but mostly off this loop. Both arms meet nothing between 2.8 and 7.2 km (the V6_2 - V1_1 stretch): the 370 s gap is that hole, and the
  bunch at 2,753 m is two looter bands closing on Villagers of Mot (native AI), not a convoy. Leg building cannot make convoys: a party
  whose leg is not built keeps native's path and native's time.
- No frame cost. The long frames are not road code (Signposts 242 ms, NativeSettlementLoader, untraced native, in both arms). Road
  routing's main thread: re-paths worst 14.2 ms a frame, leg builds worst 14.5 ms.
- Refused by roads_move: 1,138 walks onto the road and 545 off it on unwalkable ground (native kept), 9 over the 128 points.
- Two void tries before (20261123_141122, _141657, out of memory). The first showed the warm-up left every party on native's path (no
  road main tick on the map), fixed in c26d666e (test only).

## 4b. The valley window pair and the shots (2026-11-23); ON

Hybrid, `cwe_naval_rm89v4`, DLL 17a64649 in every arm, the same words as 4a, gc 99, GPU limit 140 W, back to back, least free memory
9.8 GB (valid).

| | off 20261123_174649 | on 20261123_180637 |
|---|---|---|
| parties met within 300 m | 4 | 12 |
| of them within 60 m of a road line | 4 | 8 |
| of them not bandits | 3 (Derthert, Urien's caravan, Villagers of Mot) | 5 (Borun's caravan, Unthery, Villagers of Mot, Calioc, Echarfurd) |
| met on the road, mean gap / longest | 318 s / 424 s | 231 s / 316 s |
| frames mean / p95 / p99 / worst, over 100 ms | 17.8 / 21.0 / 30.0 / 252, 3 | 17.8 / 21.3 / 30.5 / 134, 1 |
| road routing: considered, on roads, refused as unwalkable | 802, 407, 71 | 2,168, 861, 694 |

- No convoys in either arm. The pairs met together are a native-path caravan and native-path villagers at 3,112 m (shots arm), and
  two caravans on road routes at 748 / 797 m that are bound for different towns (town_V1, town_EW1). Native timing in both cases,
  not leg building.
- Road main thread worst 4.4 ms a frame in the on arm (16.2 ms in the shots arm, which also took screenshots).
- Eye-height shots, 20261123_184042 (`meetshots`, test only): one of five frames its party well (Friduna's caravan, meet_02), and
  that caravan rides through the wheat beside the road, not on it. Three miss the party (the aim or the shown place is off) and
  one is taken from inside a bush. Logged as D059 (the column in the crop) and D060 (the shot aim).
- ON in the profile since 2026-11-23 (relay: "then ON with a README off line"); README off line `roads_move=0`.
- **D059 fix (with roads_move):** on a road, a column's files are as many as the road's painted width holds (half-widths from
  native_ground.py: tier 1 3.5 m, tier 2 2.0, tier 3 1.4; 0.5 m inside the edge): riders 3 / 2 / 1 abreast, men on foot 4 / 3 / 2,
  so a narrow road strings the column out. Every man's place across the road, keeping right included, is held inside that room
  (RoadKnots.Files / Side, xUnit RoadKnotsTests). Off the road the column is as before.
- **D059, the builder's end (S5, 2026-11-23, with --land-growth-garths):** crop strips stop at a way's tier half-width + 1.5 m
  from its centre line (T1 5.0, T2 3.5, T3 2.9 m), the verge painted short grass with tall grass at the crop's edge
  (claude/s5-land-work-days 17751423; claude/s5-garths-on-v5b b76010c5, built next as rm89v5g). Share of road length with crop
  inside that reach on rm89v5b, before / after: T1 48.8 / 0 %, T2 38.3 / 0 %, T3 39.5 / 0 %, the run's own tracks 34.2 / 0 %.
- **D059, the two ends checked against each other (2026-11-24, offline, xUnit RoadVergeTests):** the game's half-widths are read
  from roads.py TIERS and native_ground.py ROAD_STRIPS and must agree; every file a column can lay, keeping right included, has
  its outer edge inside the painted half-width, 1.6-2.1 m short of the verge's reach. Two holes closed in
  RoadNetwork.BehindAlongRoad: (a) the column took its width from the head's way only, so a host whose tail ran from a highway
  onto a track was laid for the highway (outer file 2.75 m out, past a track's 2.9 m verge less a texel): the tier is now the
  narrowest way the column reaches onto (RoadKnots.Narrowest); (b) the line dropped the leftover at each vertex and cut the
  corner by up to 1 m: it is now resampled a metre apart exactly on the centre line (RoadKnots.Resample), a chord at most
  0.35 m inside a right-angle bend. The bound holds while the crop's paint is no coarser than about 2 m a texel (a crop texel
  just outside the reach paints half its diagonal nearer). rm89v5g's weight map is level 8 on 1,628 m nodes, 6.36 m a texel:
  the crop's flora does follow that map (S5, 11-24: field_wheat rides base_soil's side mask at the weight size; the road surface
  thins only the native flora roles). S5's fix, --land-growth-verge-texel (claude/s5-garths-on-v5b a47a3dd1, in the 25 Nov
  combined build): the verge is tested on each texel's whole square, so the reach grows by half the texel's diagonal (+4.5 m at
  6.36 m) and no crop texel's square comes inside a way's half-width + 1.5 m.
  Not yet seen in game.
- **D060 fix (test only):** meetshots turns the rider's look as well as the camera (the ride sets the look every tick), aims at the
  party's shown men within 120 m, and waits up to 60 frames for three of them.

## 5. Decisions for the relay / the user

- **D1, how many meetings.** Campaign parties alone give about one every 8-10 minutes on the roads near Sargot (average over roads; the
  busiest roads are in census 2), not every 60-90 s. Options: (a) accept it, with the stringing out making each one last; (b) S5's
  own trips as movers, which the relay has ruled out for now; (c) speed up the campaign clock near the player (a lever, not a feature).
  Recommended: (a) now, and look again after the valley build.
- **D2, a new game's first hours.** Villagers are nearly absent for the first campaign days. Options: (a) leave it native; (b) run the
  campaign some days before the world opens on a new game (changes the starting state a little; costs load time). Recommended:
  (a), noted for the playtest, until the user asks for more.

## 6. Risks

- The campaign navmesh decides whether a join or a short lane may be walked; it can't be read offline. Each refusal keeps native's path
  and is counted by reason in the log, so the first run names them.
- A shorter minimum trip adds routed requests; a campaign with thousands of them must still fit its worker budget.
- Roads in water: S5's road_water_gate.py finds three runs on rm89e1 with no crossing, none in the valley (edge 74 beside its bridge deck,
  edge 156 at most 1.5 m deep, edge 89). Men on a routed party would walk there; the data is the fix, not the route.
- The straight line stands in for native's path in the census, so today's and the proposed shares are both estimates.

Not checked: anything in game; native's real paths; the cost figures above (estimates); whether rm89e1's lanes are walkable ground.
