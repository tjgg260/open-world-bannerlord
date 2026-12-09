# R-159 Road traffic: people travel the roads

- **Owner:** army-movement-build.
- **Branch:** `claude/r-159-road-traffic`, on `claude/valley-combined-1201`.
- **Source:** the relay, 12-01, from the user's "The world definitely feels empty" and "there isn't really a clear road
  system". The audit's items 9 and 10 (shared notes `roadmap/audit_1201/roads.md` ROA-1 and ROA-4, `alive.md` ALI-2 and
  ALI-8).
- **Switches:** `ai_road_warmstart` (part A), `villager_warmstart` (B1) and `road_traffic` (B2, LAND_MODEL's name), all 0
  until proven.
- **Where it sits in the land model** (shared notes `roadmap/LAND_MODEL.md`, the relay 12-01): the settlement ledger is the
  spine. Traffic is its step 9: it reads the ledger's `trips` and `ways`, after `pop_view` is on, with its own R1 frame pair.
  Part A (audit item 10) and B1 don't depend on the ledger, so they go now. B2 is built against the trips schema
  (`tools/world/ledger_schema.py`, R-140's branch) and proven once the ledger's ways carry lines. Step 11, recruits from
  homes, is this lane's too, and first on LAND_MODEL's cut list.

## Player moment
"I ride out of Sargot on the first morning of a new game. A lord's column is already on the road ahead, not cutting across
the wheat. Round the bend comes a file of villagers with a laden mule, bound for market. Further on a carter with logs
pulls aside to let me pass."

**Pillar:** people with routines, and systems shown in the world. The land simulation already says who goes where and
when; this puts them on the road, where the player sees the economy move.

**Slice milestone:** the vision's "daily routines and traffic round Sargot" (VISION_SARGOT_SLICE.md row 5). It blocks
R-152's boredom count: a ride with nothing on the road fails that count however good the rest is.

## What is true today (measured)
- **AI parties.** In the user's own session the first minutes logged "46 considered, 12 on roads ... 17 invalid (9 onto
  the road, 8 off it), 23 waiting for a leg". By the end of a long run it was 9,544 considered and 7,539 on roads (run
  20261201_163329, 79 %). The world comes right; the first quarter-hour, which a player judges, is mostly off road. The
  cause is in `RoadRouting.cs`:
  - a node pair's leg is built the first time a party asks for it, at 1-13 ms a leg on the main thread. So every party that
    paths at the load keeps native's path ("waiting"), and re-paths only once its leg is built;
  - the walk onto and off the road must be one straight walkable line. A party behind a stream or a village's fields is
    refused ("invalid").
- **Villager parties.** Native makes a village's villager party only when its storehouse is full
  (`VillagerCampaignBehavior.ThinkAboutSendingItemToTown`, an hourly 15 % roll). In a new game that takes days: the first
  villager trip to or from Sargot leaves on day 3.4, about 2.6 hours of play (ROAD_PARTIES.md). Run 20261201_163329 had
  0 village parties and 0 caravans on the move in the valley at the start, and 18 and 20 three days later.
  In 7 R1 rides, D105 counted 0 villager parties and 2 caravans in all.
- **Ordinary people.** The land simulation's trip table (`land_trips_<world>.tsv`, 2,648 rows) plans 1,074 run trips a day
  (kin 774, home 240, wood 34, castle 24). `LandTables.cs` reads it; nothing else uses it. `RoadLifeRules` (P3) has caps
  and tests but no runtime.

## Part A: AI parties take the road from the first minute (`ai_road_warmstart`)
1. **Legs built at the load.** When the road network is first taken (`RoadRouting.MainTick`), queue every pair of the
   graph's gate nodes (63 gates in vc14: 1,953 pairs), nearest pairs first. Each pair is built once and published both ways:
   the reversed leg is the same road, and `Walkable` samples the same points either way. While the loading screen is up the
   build runs at 8 ms a frame (through `WorldLoadGate`, or `MainTick` where there is no gate); after it, within the shipped
   1.5 ms a frame, behind the pairs parties ask for, which always come first. The parties that asked meanwhile re-path once their pair is built
   (`roads_ai_repath`, shipped).
2. **The walk onto and off the road follows native's own path** when the straight line isn't walkable. On the worker
   thread, as native's own `ComputePath` does, `GetPathBetweenAIFaces` gives the path from the party to the join point,
   and from the leave point to the target. Its points go before and after the road's. Its length counts in the time
   against native's way, so a long way round still keeps native's path. No allocation: one `NavigationPath` and one
   excluded-terrain array a thread. It is refused only when there is no such path or the points don't fit 126.
3. **The rules, game-free** (`RoadWarmRules`, xUnit): the gate pairs in build order, the reversed leg, and the splice's
   point budget and time.

**Gate (one ride):** the share of considered trips on roads in the first 10 minutes of the R1 ride is 60 % or more (today
26 %), with "waiting" under 10 %. The minute log line gains "pre-built N of M pairs".
**Cost:** 1 lane-day; xUnit, slot compile, one ride. **Frames:** none after the load. The worst build was 12.7 ms, under
the loading screen or within the shipped budget. **Memory:** about 2,000 legs of up to 125 corners each: under 5 MB.

## Part B: traffic on the roads
### B1. A new game opens with villagers on the road (`villager_warmstart`)
On a new game's first campaign tick, for each village within the world's window, native's own steps run once:
`CreateVillagerParty(village)` when the village has no villager party and enough hearth for one, then
`LoadAndSendVillagerParty`, which sends it to the trade-bound town with a share of the village's goods. That's the same
call native makes when the storehouse fills. Departures are spread over the first six game hours by a stable draw for each
village, so they don't all leave at once. Half the villages instead start their party part-way along the road to their
town, at a stable fraction from 0.2 to 0.8, out of the player's sight. Native's economy, roll and cooldown
(`_villageLastVillagerSendTime`) carry on as before from there.
- **Reflection:** the two private methods, read once into delegates at session start. If either is missing the warm start
  is off and logged; nothing else changes.
- **Not on a loaded game:** a save already has its parties.

### B2. Walkers from the ledger's trips (`road_traffic`, LAND_MODEL step 9: the larger piece)
**What B2 is:** the runtime of SARGOT_PEOPLE.md P3 (`road_life`), whose design the user approved on 11-22 and whose rules
are already built and tested (`RoadLifeRules`: groups a stretch holds by rank, distance to the town, day phase and market
day; kind and size by a seeded roll). The ledger's trips add what P3 lacked: which ways ordinary people actually use, and
where each group is going. The caps are LAND_MODEL's: 4 groups and 20 people near the player.

**Three facts that shape it (read 12-01):**
- **The schema.** `trips`: `tid from to purpose who per_day season hours goods people beasts ways src settlement travel_h`;
  `ways`: `wid rank polyline ...` (scene metres, "x,y;x,y"). Both are read by column name (`TrafficTrips`), so new columns
  break nothing. `src=campaign` rows are real parties (PartyPresence shows them) and are skipped.
- **Geometry today.** In the 0a ledger (`ledger_adapt.py` over vc14) the trips still name the old ways: `r<n>` is road
  graph edge n, number for number (`land_growth_tables.py:67`; the ledger's own `g<n>` rows are the same edges with lines),
  and `p<n>` rows have no line yet. A walker walks every way of its trip that has a line, using the ledger's own polyline
  first and the road graph's edge for r/g ids. Once step 3's one ways table gives every way a line, footpaths and lanes
  carry walkers with no code change.
- **Time.** A campaign day is about 47 real minutes, so 774 kin trips a day is 17 a real minute over the window. Shown one
  for one at walking pace, that would be about 900 groups on 111 km of road. So the table is used as weights (which ways,
  which trips, which way round), and P3's densities and LAND_MODEL's caps set how many are shown.

1. **Reader:** the ledger's `trips.tsv` and `ways.tsv` in `ModuleData/cwe/ledger_<world>/`, else `land_trips_<world>.tsv`
   read into the same shape (kind to purpose, run to ledger). The trips not from the campaign, in season, whose hours hold
   the current hour. Each trip's ways are chained into one oriented polyline, each turned to meet the end of the one
   before. Trips with no way that has a line are skipped.
2. **Spawner:**
   - **how many:** for each way within 600 m of the player that carries a trip this hour, `RoadLifeRules.ExpectedGroups`
     for its metres within 600 m (rank from the ledger's word, else the graph tier; its distance to the nearest town; the
     day phase; the town's market day), summed unrounded, then rounded once and capped at 4 groups and 20 people
     (`RoadTrafficRules.WantedOf`). Run 20261202_193334 (void, low memory) rounded each way on its own and found 0 towns,
     because `RoadNetwork.InBounds` is empty until the network's joins are prepared. Every way counted as far from a town
     and wanted under half a group, so no walker came all ride. Fixed 12-02: the sum is rounded once, and the towns are
     bounded by the roads' own points;
   - **which:** a way by that weight, then a trip along it by `per_day`, by `RoadLifeRules.Seed(way, n, day, hour)`, so a
     reload shows the same road;
   - **where:** on the trip's polyline, 400-700 m from the player along it, at a point `AlivePeople.Hidden` passes, facing
     the trip's way. One group is spawned per 2 s tick at most;
   - walked along the polyline by scripted moves to a point about 20 m ahead (as GateTraffic walks its arrivals), at 1.2 m/s
     (1.0 with a beast); the others follow the leader 1.5-2.5 m behind;
   - dropped when it is more than 700 m away, or past its polyline's end, and out of sight. One still in view after 3
     minutes is dropped anyway, and counted as a defect line.
3. **No doubling:** campaign journeys (`src=campaign`: market, caravan, lord) are never walked, so a walker and a campaign
   party are never the same journey.
4. **Looks, all native** (`AlivePeople.Spawn` with the culture of the trip's start, `Settlement.Find`, else the nearest
   town's), by the ledger's `purpose`:
   - garrison and levy: the messenger, one man on foot (mounted is a follow-up: a horse needs its own walk);
   - wood and mill: the carter, a man with a mule (`Mission.SpawnMonster` as GateTraffic does);
   - pilgrim: pilgrims; field, grazing, water and work: baskets;
   - kin, home, church and the rest: `RoadLifeRules.KindFor` (carter, pedlar, basket, pilgrims; never the messenger);
   - a trip with `beasts` above 0: a mule behind the group.
5. **Talk:** the existing hub's road lines (ask_cargo, "What are you carrying, and where?"); no new menus.
6. **Rules, game-free** (xUnit `RoadTrafficRulesTests`): `TrafficTrips` reads both tables by column name, hours, purposes,
   ranks and way ids; `RoadTrafficRules` chains the ways and does the weighted picks, the spawn distance along a polyline,
   the group's kind and the caps.
7. **What waits for the ledger's runtime** (LAND_MODEL step 7, `LedgerIndex` and `LedgerLive`): walkers that leave the
   `from` building's door and go in at the `to` building (today they appear and go out of sight, LAND_MODEL's other
   allowed way), and `per_day` × occupancy, so a raided village sends fewer. Both slot into `Direct` and `Spawn` without
   changing the reader.

**Pacing bar:** on the R1 ride a person, cart or party is met every 60-90 s, and no two of a kind in a row.

## Test (unforced)
No new test word: the R1 ride already is the player's first minutes, and both parts log themselves.
- **The line:** `livingnew town_V1 1 8 ridetour:0,12 rideroute:town_V1,village_V6_2,village_V1_1,town_V1 ridemeet realpace`,
  Same DLL, same world, back to back, both `-GcHighMemPercent 99`.
  - **Now (the warm start pair):** `ai_road_warmstart` and `villager_warmstart` both 0 against both 1, as one variable: the
    world's first hour. `road_traffic` stays 0 in both arms.
  - **Step 9 (the traffic pair):** `road_traffic` 0 against 1, with `pop_view=1` and the warm start on in both arms, on a
    world whose ledger ways carry lines.
- **Part A, from the `roads:` minute line:**
  - the share on roads at 5, 10 and 20 minutes;
  - waiting and invalid;
  - "warm start: N of 1953 gate pairs gone through (... when the screen went)" and "walked onto or off the road by native's
    path";
  - frames per 360 m window.
- **Part B1, from `villager warm start:` lines:**
  - the villages sent and on the road;
  - "hour N of the new game -- M villager parties on the move in this world", hourly for 12 game hours in both arms;
  - the ride's ridemeet tally of villager parties met.
  Gate: at least 6 villager parties on the move in the world within the first game hour (off arm: expect about 0).
- **Part B2, from `road traffic:` lines** (the same R1 ride):
  - the trips read and walkable at load, and the towns found (it shouts NONE if 0);
  - each spawn (kind, way, distance);
  - once a minute, the groups showing against wanted, spawned, dropped and "still in view".
  Gate: a group met on every leg of the R1 ride by day, 0 dropped in view, and the frame windows within budget against
  the off arm. Then R-152's boredom ride, and shots from eye height of a walker group on the Sargot road.

## Cost and budget
- A: 1 day.
- B1: 0.5 day.
- B2: 3.5 days (rules and xUnit 1, runtime 1.5, the ride and frame pair 1).
- **Frames:** A none after the load; B1 a few more campaign parties (native's own cost); B2 about 20 walking agents, about
  0.25 ms (12 ms per 1,000 agents), the cap +1 ms mean.

## Risks
- **Pre-building at the load lengthens it.** 1,953 pairs at about 1-3 ms is 2-6 s of build. It runs inside the load hold's
  own budget and cap, never holding the screen by itself. *Retired by:* the ride's "pre-built N of M at release" line.
- **`GetPathBetweenAIFaces` on a worker.** Native's ComputePath already calls it there, in the same parallel tick, and our
  postfix runs on that thread. *Retired by:* the ride, with no fault line.
- **Warm-start villagers empty a village's goods early.** It's the same share native moves when the storehouse fills, once.
  *Retired by:* a 3-day long run's prosperity line against the off arm.
- **Walkers and campaign parties on the same road look doubled.** Handled by the 900 m rule above.

## Cut list
- Market-day crowds (RoadLifeRules' market extra): after B2.
- Carts as moving props: only if a native cart walks with an agent cleanly; otherwise a mule with a pack.
