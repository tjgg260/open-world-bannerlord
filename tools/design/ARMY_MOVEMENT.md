# How armies and parties move

User, 2026-11-01: "realism in how medieval armies and parties would have moved across the world... In formation, with scouts, and
baggage trains, and setting up camps etc".

Design and status, 2026-11-01. Read from the code and the v1.5.5 decompile. Nothing here has run in a game. Historical figures are from
the secondary sources at the end, and their quality varies; treat them as ranges, not facts. Paths are under `CalradiaWorldEngine/src`.

**The answer in short.**
1. A walking man can't cover a real day's march in a game day, and no setting fixes that: the ground covered in a game day depends only on
   the map's scale and native's speed number, not on the clock.
2. So distance is abstract and gait is real. **A day's march is one town spacing**, whatever the map's scale. That's how real market towns were spaced too.
3. Recommended: **parties halt at night everywhere, and march 1.3x faster by day**. The day stays 47 minutes (93 at 2x), a 100-man party walks 1.8 m/s, a
   300-man host 1.5 m/s, a day's march is 2.8 km at 1x and 5.6 km at 2x. War runs at 72 % of native's pace, which needs a few balance patches. **This changes the campaign, so
   it's the user's call. It isn't built.**
4. Built, default off, not yet run: the march order (`party_column`), with scouts and the train inside it, and proper camps (`party_camp`).
5. **User's decision, 2026-11-02: option B**, "I want strictly realistic option b for party speed": halt at night everywhere,
   today's walking speeds, no daytime make-up. War runs at about 55 % of native's pace, so B's balance patches come with it. Built
   when Stage 2 reaches item 1 (`GOAL_OPEN_WORLD.md`, order of work).

**The ground (R-89, 2026-11-14):** slope, forest, marsh, sand, snow, bridges as chokepoints, route choice on the real ground and
what each kind of party does differently: [ARMY_MOVEMENT_TERRAIN.md](ARMY_MOVEMENT_TERRAIN.md).

## 1. The core conflict

### The arithmetic

From `Gameplay/Pacing/RealTimePacing.cs:10-15` and the native speed model:
- A party moves `speed x 0.25 x T x S` metres a real second, with `T` the clock's scale and `S` the metres a map unit.
- A campaign day lasts `80 / T` real seconds.
- So **distance a game day = speed x 20 x S**. `T` cancels out.

`T` only trades walking speed against the length of the day. Pacing picks `T` so that a 100-man foot party (native speed 3.91) walks
`pacing_walk_speed` (1.4 m/s, profile `pacing_walk_speed=1.4`).

The brief's "about 48 minutes" is right for the 1x map (46.6 by the formula, 47 in the comments). **At 2x it isn't 48: the code doubles it to 93 minutes**, because `WalkScale` divides by `S`.
`BIGGER_MAP_PLAN.md` line 116 says it stays about 48, and its own section 7 says otherwise. The code and `CITIES_1200.md` 5.3 agree on growth. So the numbers below use 93.

| Party (native speed, by `4.6 x (200/(200+men))^0.4`) | Speed | m/s today | km a game day, 1x | km a game day, 2x |
|---|---|---|---|---|
| 20 men | 4.43 | 1.59 | 4.4 | 8.9 |
| 100 men | 3.91 | 1.40 | 3.9 | 7.8 |
| 300 men | 3.19 | 1.14 | 3.2 | 6.4 |
| 1,000 men (an army) | 2.25 | 0.81 | 2.2 | 4.5 |
| 2,000 men | 1.76 | 0.63 | 1.8 | 3.5 |
| 20 riders (+30 %) | 5.76 | 2.06 | 5.8 | 11.5 |
| 100 riders | 5.08 | 1.82 | 5.1 | 10.2 |

These are round the clock, less native's -25 % at night (`DefaultPartySpeedCalculatingModel`, `MovingAtNightEffect`), so a real day is about 10 % under them.

**The real thing:** a large body of foot about 13-19 km a day, up to 30 for a few days; small trained forces more; bad ground or weather as low as 8.

### Why this is less bad than it looks

Measured in the ground that matters, the game is already about right, because the map is compressed along with the clock:

| | Town spacing | A day's march | Spacings a day |
|---|---|---|---|
| Real, c. 1200 | 10-20 km (markets, `CITIES_1200.md`) | 15-30 km | 0.75-3 |
| Vanilla map | 60 map units | 78 map units | 1.3 |
| 1x | 3.0 km | 3.9 km | 1.3 |
| 2x | 6.0 km | 7.8 km | 1.3 |

Market towns stood about a day's travel apart because that's what they were for. So "a day to the next town" is the rule worth keeping. A 3 km march standing for
20 km is the same honest compression as a 3 km gap standing for 15 km.

The rider's ratio also comes out right: a horse's trot of 6 m/s against a host's 1.8 is 3.3 to 1; a real rider's 48-64 km a day against 15-20 is about 3 to 1. Only the gallop is off, and it blows the horse.

### The options

Marching share: dawn to the evening halt is about 13 hours of 24, 0.55, varying with the season. Km are for a 100-man party.

| | Option | Night | Campaign speed | Clock | Foot gait, 100 / 300 / 1,000 men, m/s | Day, 1x / 2x | Km a day, 1x / 2x | Spacings a day | Campaign changes? |
|---|---|---|---|---|---|---|---|---|---|
| A | Today | March on (halts near the player only) | x1 | as now | 1.4 / 1.1 / 0.8 | 47 / 93 min | 3.5 / 7 (night penalty) | 1.2 | No. But armies march all night and no camps exist beyond the player's sight |
| B | Halt, no make-up | Halt | x1 | as now | 1.4 / 1.1 / 0.8 | 47 / 93 | 2.1 / 4.3 | 0.7 | War at 55 %. Heavy |
| **C** | **Halt, part make-up (recommended)** | **Halt** | **x1.3** | **as now** | **1.8 / 1.5 / 1.05** | **47 / 93** | **2.8 / 5.6** | **0.93** | **War at 72 %. Patches below** |
| D | Halt, full make-up | Halt | x1.8 | as now | 2.5 / 2.1 / 1.5 | 47 / 93 | 3.9 / 7.8 | 1.3 | None to speak of. But 2.5 m/s is past the walk-run change, so a small party jogs all day |
| E | Full make-up, slower clock | Halt | x1.8 | x0.56 | 1.4 / 1.1 / 0.8 | 84 / 167 min | 3.9 / 7.8 | 1.3 | Days hold, but a game day at 2x is near 3 hours, a season 58 hours. Too long |
| F | Two speeds | March on | Far: x4, near the player: x1 | as now | 1.4 near | 47 / 93 | 15+ far, 3.9 near | varies | A party's arrival depends on whether the player is near it; riding beside one, the map says one thing and the eyes another; catch-ups can't happen in view. Rejected |
| G | Real km on the ground | Halt | x5 | x0.2 | 1.4 | 4 h / 8 h a game day | 20 / 40 | 3-7 | A game day of 4 hours and war at 5x, on a map with towns 3 km apart. Real km need a map 5x bigger, which needs region scenes. Rejected |

**Why C:**
- **Seen = simulated stays true.** The project's rule: the column is at the campaign position. Options that let the two differ (F, and "catching up out of sight") break as soon as the player rides beside a column, and he can.
- **Gaits stay real, and for the right parties.** A large host at 1.05-1.5 m/s is about a real march. A small band at 2 m/s is brisk but a walk. 2,000 men at 0.8 m/s crawl, as a big column's average does.
- **The clock doesn't move.** The user has already played the 47-minute day.
- **One town a day.** 0.93 spacings at both scales: a host leaves after dawn and reaches the next town at dusk, and the player can see that happen.

**What C costs:** war runs at 72 % of native's pace per day. Section 6 has the effects and patches.

**If the user prefers no balance work,** D keeps the campaign exactly but small parties jog. A halfway, x1.5 (gait 2.1, 82 %), is a possible compromise. Each is one number.

### Pursuit

No real conflict, because a chase is minutes long and a march is days. `party_pursuit`'s 4.4 m/s on foot and 9 on horse are about 3x and 6.5x the march rate, but only within 4.5 joining radii (675 m at 1x, 1,350 m at 2x). A 5-minute chase moves a party about 1.3 km, which is nothing to the campaign.

Three things to change if C is built; under B, the user's choice, only the last two (B has no day factor):
- `PartyPursuit.ChaseSpeed` reads native's speed against `RealTimePacing.ReferenceSpeed` to scale for size and terrain. A factor of 1.3 in the speed model would push that share up and into its cap of 1.2, so the factor must be divided back out.
- A chase or flight is exempt from the night halt.
- A held party's `done` test already ends a halt when an enemy is within 6 map units; a chase should use the same.

The player's wind is unchanged. At jog (3 m/s) he's caught by foot chasers (4.4) and outruns a marching host (1.8).

## 2. The march model

### Order of march

From the sources: scouts well forward and on the flanks; a vanguard; the main body by command; the baggage kept apart from the fighting line, moved inside the column if enemies are near (Maurice's *Strategikon*); a rearguard. Byzantine practice in particular gathered at fixed assembly bases on the road east (*aplekta*: Malagina, Dorylaion, Kaborkin, Koloneia, Kaisareia, Dazimon) and pitched a fortified camp on the march.

| Part | Who | Where, built in `party_column` |
|---|---|---|
| Scouts | Lightest riders, 1 to 60 men, at most 4; a caravan 1 | 170 m and 250 m ahead, 70 m ahead and 90 m out on each flank; drifting |
| Vanguard | Riders, or a tenth of the foot if no horse | Head |
| Command | Lord, heroes, banners | Behind the vanguard |
| Main body | Foot, then archers | Behind |
| Train | Pack animals, 1 to 25 men, at most 12 for a host | Between main body and rearguard |
| Rearguard | A quarter of the riders, or a tenth of the foot | Tail |

By kind: **a lord's host, patrol or caravan** marches like that (a caravan's train in its middle); **villagers** in a loose file with their mule behind; **bandits** in a knot, off the roads (`RoadRouting` skips them with the switch on), since their trade is not to be found on them.

### Speed

- **The slowest element sets the pace.** Real: oxen-drawn wagons about 16 miles a day at best, horses and mules keep up with foot. Native's speed already falls with size, cargo over capacity (up to -40 %), wounded, prisoners and herd, so the model has the shape. Baggage isn't separate, and needn't be.
- **Column length** is `ceil(men / width) x rank` + gaps (2.2 m a foot rank, 3.6 m a rider's; built in `PartyPresence.Column.cs`):

| Men, foot | 4 abreast (T1 highway) | Passes a point at 1.5 m/s | 2 abreast (T3 track) | Passes a point |
|---|---|---|---|---|
| 100 | 55 m | 40 s | 110 m | 75 s |
| 300 | 165 m | 2 min | 330 m | 4 min |
| 1,000 | 550 m | 6 min | 1.1 km | 12 min |
| 2,000 | 1.1 km | 12 min | 2.2 km | 25 min |

Check: Engels has 71,000 men ten abreast as 27 km with followers and animals, 3.8 m a rank, and the Roman figure is that doubling a column cuts its daily march (the tail starts when the head is near done). So real columns need a road wide enough or they're slower. Here a 2,000-man track column fills most of a 3 km town gap at 1x: this is the compression showing. At 2x, a third of it. Armies are many blocks, not one party (ArmyColumn), so the real case is a few of these.

### Terrain, weather, season

What exists: road speed T1 +20 %, T2 +12 %, T3 +6 % and forest's -20 % cancelled on a road (`Gameplay/Roads/RoadSpeed.cs`); mud, passes, floods (`ModelPatches.cs`, see audit row E31); native's snow -12.5 %; `roads_ai` puts a party on a road within `roads_ai_slack` x native's time. The road is a median 1.7-2.0 x the straight line (`AI_BEHAVIOUR_STATUS.md`), and the census in `play:roadsnap` says how many trips take it.

What's missing:
- **Chokepoints.** `RoadNetwork.Segment` has `IsBridge` and `IsPass`, and no ford flag; there's no ford prefab (`ROADS_DESIGN.md`). A column could narrow to 2 abreast on a bridge segment (small, not built), and take the delay as the tail bunches. A crossing delay on the campaign needs a speed factor on those segments. **Ford positions are S5's data: asking through the coordinator if this goes ahead.**
- **Mud for a train:** carts bog, mules less so. The train has no carts yet (below).

### Camps and time of day

Real armies stopped in time to make camp before dark, so 13 hours from dawn to the halt is generous if anything. That's the recommendation's 0.55.

### Musters

Native already has it: an army's leader goes to a point 0.1-0.2 x the town spacing from a gate and holds (`Army.cs:91-93,729`) until enough have come. That's about 300-600 m at 1x, so it's in the world and could be seen. Today it stands as the march column, in one long line (`AI_BEHAVIOUR_STATUS.md` row 5). To do: a muster that looks like one, blocks in a field and a camp, reusing `party_camp`'s lay-out. Not built, next in line.

### Supply

Native: food per day, by men (`DefaultMobilePartyFoodConsumptionModel`); AI parties buy in settlements (`PartiesBuyFoodCampaignBehavior`). Fatigue, water, fodder and foraging are the player's only (`Gameplay/Survival/Survival.cs`, decision D7).

Real: fodder is about half of all supply, and armies lived off the land along a strip, so they couldn't stay long and wrecked what they crossed. Not built. Worth having later: a host passing marks the land (`Gameplay/WarMarks`), and a village on the route loses a little prosperity and food, as foraging. It needs the march rule first.

### Small parties

| Kind | Moves how | Status |
|---|---|---|
| Caravan | Road, day only, guards front and rear | Built with the switches (camps only near the player) |
| Villagers | Short road trips | Loose file built; their hours are native's, plus `MarketSteer` |
| Bandits | Off road, at night too | Off road built; night march is what they do today |
| Patrols | Round a point | Native's move, march order applies |
| Couriers, lone lords | Fast, native speed for few men | No change |

## 3. What's visible

Budget: 12 ms of main thread per 1,000 **fighters** (`tools/re/mega_battles.md`) is the fighting number. Walkers cost less and have a cap, `world_walkers=1500`, and `party_spawn_ms=3`, with `RetargetPerUpdate=250` new paths each half second.

| Distance from the player | Shown | Cost | Status |
|---|---|---|---|
| Under 350 m (`party_full_radius`) | Every man of a party, by party | Agents, up to the cap, nearest party first | Exists; `party_column` gives it order, adding no agents |
| 350-700 m (`party_thin_radius`) | 3-10 men: leader first, heroes | A few agents | Exists |
| 700 m and on | Nothing | None | **Missing.** Cheap: a dust plume at a host's head by day and its standards, as props or a particle at the party's position. Needs someone to pick a prefab and look at it. Not built |

A 2,000-man army is many parties, each with its own distance, so an army near the player already thins by block. One party's tier goes by its head's distance, so a 330 m track column can be half out of its tier at the tail. Acceptable below 400 men.

**The frame budget for this work:** `party_column` adds 0 men and up to 40 pack animals (the existing `PartyPacks.Cap`), and the cost is path requests as men sort themselves out, through the same budget of 250 an update. `party_camp` adds 0 men; per camp up to 16 tents, 4 fires, 16 bedrolls and a pot, in at 4 props a frame across all camps; at most 6 camps; so at most 24 fire lights, against `TownLights.LightBudget` of 48 elsewhere. Both tests measure frames on and off, and fail over +3 ms.

**On the way to battle.** A fight takes the men as they stand (`OpenWorldBattles.AdoptPresent`, within 200 m of the centre, `AdoptRange`). So a column gives these for free:
- **Deploying takes time**, as the column has to form up (with `enemy_formations` on, the formation forms from where its men are).
- **An ambush hits strung-out men**, since `Ambushes` springs on what's near. The tail of a long column past 200 m fades rather than comes up the road; with `battle_deployment` on it comes up, from up to 700 m.
- **Given warning, a column forms up** (`battle_deployment`, `Gameplay/Battle/FieldDeployment.cs`): the stand-off, or a window of its own, is the time, and men walk to their lines from where the column has them. An ambush gets none.
- **Scouts give warning.** The player's own (`Gameplay/Party/Scouts.cs`, key Y) ride ahead, sight parties and bring back who and where. They exist, are on, and only go when sent. AI scouts are visible but have no effect on the campaign's decisions: native already has its own spotting.

## 4. AI camps: exists, on, missing

| Piece | Code | State |
|---|---|---|
| Who halts | `Gameplay/Camp/AiCamps.cs:62-102`: lords of 20+ on a journey, within 25 map units of the player, at most 6, at dark | On (`camp_ai=1`), never proven |
| Old camp | `AiCamps.cs:183-198`: up to 6 tents on a ring, a fire and pot, slope only | On. Tents can land on a road or a rock; its men stand by in their march column; packed in view when the lord rides |
| New camp | `Gameplay/Camp/AiCamps.Sites.cs`: `party_camp` | **Built, off** |
| Baggage, player | `Gameplay/Baggage/BaggageTrain.cs`: animals, drivers, followers, wagons, cut off, raided | On. Player only |
| Baggage, AI | `Gameplay/Party/PartyPacks.cs`: animals behind a column, world cap 40 | On, at most 4 for a lord; with `party_column_train` up to 12, inside the column. **No carts or drivers yet** (`CartRig` is the player's; a cart per host is a next step) |
| Scouts, player | `Gameplay/Party/Scouts.cs` | On, by key |
| Scouts, AI | `party_column_scouts` | **Built, off** |
| Fatigue, water, fodder | `Gameplay/Survival` | On, player only |

`party_camp` as built:
- **Pitched before dark:** a host halts from 18:00 (`RoutineClock` evening), not at full dark. Caravans too.
- **Nothing collides:** a spot is taken if it's under 12 degrees, on navmesh, 8.5 m off any road, outside a settlement, and a ray down meets only the ground. It tries seven sites round the halt, so the camp stands beside the road. **Trees are the hole:** they have bodies only with `flora_bodies` on (80 m round the player), and nothing else lists where they stand, so without it a tent can stand in a tree. If it shows, S5 could expose a tree query, via the coordinator.
- **Sentries:** the party's own men, 1 in 20, at least 2, on a ring facing out, a torch after dark. The rest walk to the fires and sit.
- **Struck at dawn:** the men go back to the column and the props go when out of view, or after 3 minutes.
- **Nothing pops:** each prop goes in only while its spot is out of the camera's view.
- **Relight:** every prop goes through `ProbeTiles.Place` and `Unplace`, S2's hook, as the old camp's did. Tents have proxies only if the builder's table lists them: unknown objects are logged once by name and add no shade.

Only near the player, because `camp_ai` only holds near him. Under the recommendation every party would halt, and a camp is simply drawn when one's in range. Until then a party the player finds after dark halts when he comes within 1.25 km (25 map units), which is odd only for that moment, and the tents go up out of his view.

## 5. Not built, in the order to build

1. **`march_day`, option B (the user's choice, 2026-11-02):** a postfix beside `RoadSpeed.SpeedPostfix` on `CalculateFinalSpeed` (it already runs on the parallel tick): x1 by day (no make-up), near 0 at night, not in a chase or flight. Every other party halts, as B's row says. No holds, so AI keeps thinking at night and no party is frozen in a save. Near the player `camp_ai` still holds, so men stop and pitch. With section 6's patches at B's factor, and the hunger and thirst deaths (`WISHLIST_WORLD.md` D7) in the same soak, because they meet: B's trips need about 80 % more food.
2. Muster as a camp. **Built with 2b, off (`party_visit_camps`), not run:** an army leader holding while it waits for its members
   (`Army.IsWaitingForArmyMembers`) camps where he holds, his members in the same camp, numbered together.
2b. **Settlement visits (user, 2026-11-04):** "when an AI party arrives at a town or castle or village, the companions and hero
   characters should enter but the army should make a camp outside". Same code as the muster: a `party_camp` site beside a
   settlement. As planned (defaults, the user may change them):
   - **Who goes in:** a lord party's or army's heroes (the lord, companions, family) ride through the gate to the keep (town,
     castle) or the square (village). The men make camp in a field outside the gate. A short stop (food, a recruit, passing
     through) gets no tents: men rest by the road, horses on a picket line. Tents go up if the stay runs into evening, or past
     4 game hours.
   - **Caravans and villagers still go in:** their business is the market (`party_arrivals` as built).
   - **The campaign doesn't change:** the party is still in the settlement for food, recruits and a siege. Only what the world
     shows changes, so saves and balance aren't touched. Men left to a garrison walk in; recruits walk out to the camp.
   - **An enemy near:** the camp breaks and the men go inside the walls, as the campaign already counts them for a siege.
   - **Leaving:** the heroes come out of the gate, the camp is struck, the column forms (`party_column`).
   - Frames: the same budget as `party_camp` (at most 6 camps near the player, props in at 4 a frame, +3 ms limit).
   - **Built 2026-11-04, off (`party_visit_camps`, `party_visit_rest_hours=4`), not run.** `Gameplay/Camp/AiCamps.Visits.cs` (who
     camps, where, rest or camp, the enemy rule, the muster), `Gameplay/Party/PartyPresence.Visits.cs` (the heroes and men left to a
     garrison walk in to the lord's hall door or the square; recruits come out by the gate; out again, those still about are the
     party's own). Works without `party_camp` (visits and musters only). Test: `play:visitcamps`, `play:visitcamps_off` (must fail).
     Not done: mounted men sit in camp on their horses (as the night camps do), and the keep is the hall door's outside.
3. Far tier: dust and standards.
4. Carts and drivers in a host's train.
5. Bridges narrow a column; fords when S5 has the data.
6. Foraging marks on the land.

## 6. The campaign AI

**Can it plan with this? Mostly it doesn't need to.** Native's AI scores by **distance, not time**: `AiMilitaryBehavior` and `Army.cs` don't read a party's speed at all, and `DefaultMobilePartyAIModel` reads it only for its engage decision (which `PursuitAi` already patches). So it doesn't get confused by a slower march. It only arrives later.

Effects of option B, the user's choice (55 %: every trip takes about 1.8 x the days). C's figures, the earlier recommendation, in brackets (72 %, 1.39 x):

| Effect | Size | Patch |
|---|---|---|
| Food per km: native's food is per day | +80 % a trip (C: +39 %) | Probably none: armies forage badly, that's the point. **But with D7's deaths a starving army now loses men**, so the soak counts deaths by hunger and thirst per day; if hosts die on ordinary marches, foraging on the way is the fix, not less realism |
| Army cohesion: -2 a day (`DefaultArmyManagementCalculationModel.CalculateDailyCohesionChange`) | Armies go 45 % less far before they break (C: 28 %) | Postfix to -1.1 a day (C: -1.45) |
| Relief of a siege: same distances, longer walk; preparation stays by days | Sieges more often finish before help comes | Siege prep slower, tuned by soak: C's first guess was x1.2, B starts at x1.5 |
| Gathering: `IsWaitingForArmyMembers` times out by hours | Fewer men have arrived | Extend by 1.8 (C: 1.39) |
| Caravan profit per day | -45 % or so (C: -28 %) | Probably nothing: prices adjust. The soak's clan gold says |
| Villagers' market trips | Native's short hops: they leave, arrive by dusk | `MarketSteer` sets out at 19 h: move to dawn |
| Pace of war: raids, conquests a season | About -45 % (C: -28 %) | That's the wanted change. Seasons feel longer |
| Player's relative speed | He doesn't change, so +80 % against the world (C: +39 %) | Fine, and he has a horse |
| Quest timers (issues give days, escort walking) | More get tighter than under C | Check against the list of issue types |

**Proof:** a soak of two runs, on and off, to campaign day 30 at a test scale, logging per day: towns changing hands, armies formed and their days alive, fights, starving parties, mean gold of clans. Then decide.

## 7. Sources

Mostly secondary and uneven; the column and rate figures need checking against the books if they come to matter.
- [ACOUP, "How Fast Do Armies Move?"](https://acoup.blog/2019/10/06/new-acquisitions-how-fast-do-armies-move/): 8-12 miles a day for a large body of foot.
- [ARMA forum discussion](https://www.thearma.org/forum/viewtopic.php?p=36730): 10-15 miles a day, about 5 on bad ground. Forum, weak.
- [Speculative Faith, on beasts](https://lorehaven.com/speculativefaith/speculative-fiction-writers-guide-to-war-part-20-transportation-beastly-power/): oxen set the pace at about 16 miles. Weak.
- [Wikipedia, Aplekton](https://www.wikipedia.org/wiki/Aplekton): assembly bases, Basil I's list. Primary text: Haldon's edition of Constantine Porphyrogenitus, *Three Treatises on Imperial Military Expeditions*.
- [Wikipedia, Strategikon of Maurice](https://www.wikipedia.org/wiki/Strategikon_of_Maurice): baggage apart from the lines, moved into the column under threat.
- [Haldon's *Warfare, State and Society in the Byzantine World*](https://abcofwar.uni-mainz.de/?p=444), a review; marching formations pp. 154-66. Not read directly.
- [Engels on column length, via a reader's review](https://www.goodreads.com/book/show/208006): 65,000 foot and 6,000 horse ten abreast, 16.65 miles. Second-hand.
- [Brueggeman, "Attacking the marching column"](https://www.karwansaraypublishers.com/blogs/gary-brueggemans-the-roman-army-ancient-warfare/attacking-the-marching-column): a longer column makes less of a day's march.
- [ACOUP on logistics, notes](https://underwaterowlbear.github.io/2024/08/02/acoup-logistics.html): 6.6-mile column, 20,000 men; fodder's share from a forum, weak.
