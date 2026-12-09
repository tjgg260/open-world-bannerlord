# The grown land is filled with things to do (R-125)

things-todo-wild, 2026-11-22 (second version; the first, 9b7472d9, had quotas and a filler and is withdrawn). The user: "lets focus on that
organic world build ... to make the world actually filled with things to do and less empty", "i dont want to have to hand design the
world, i want you to organically design how the world would evolve and look based on a simulation", "i want the whole world fully built
out". Partner to `LAND_GROWTH_SIM.md` section 10 (S5 makes the world; this says what a player can do in it). Nothing here is built unless a
row says so.

## 0. The player moment, and the one idea

*I ride a lane anywhere in Calradia and come to a mill whose wheel is still. The miller says the race has silted up since the dry spring and
the farms below him are short of flour. I clear it with my hands in an afternoon. The wheel turns, three farms stop going to the next valley's
mill, and the miller names the place his grain came from. I ride there next.*

**The idea: what there is to do comes from the state of the place.** S5's run knows why each place is as it is (a dry stream, a grudge, a short
harvest, a plague, a moved stone). An event is that state, met by a person: it has no author but the simulation. One generator, the engine of
the wayside tales we already have, reads the state and offers what fits. There are no set pieces, no placed spectacles and no target count.

Pillars: land with a story, people with routines, systems shown in the world.

**The rule (R-122, the user):** nothing here is placed, moved or tuned to a quota. A quiet stretch is an honest quiet stretch; if a ride is
quiet, the question is which cause the world is missing, and that is S5's to add.

## 1. Measured today (a measurement, never a target)

`tools/design/things_to_do/ride_meetings.py log`, on six retained rides (20261122_155118, _161336, _162218, _172155, _175255, _185307): the
rider is told of something every 61-91 s, with a worst gap of 157 s. It is herbs, a berry patch or a tale, and field work on the one ride with
people on. **No place of the grown land is met.** The R1 ride goes in straight lines across fields, so roadside finds are met only where a line
crosses a road: section 6 adds a road ride. Within 3 km of Sargot the run's points reach 11 % of the 41.6 km of road; on a 10 km road
loop, offline, only four hand spots are met. LAND_GROWTH_SIM.md 10.1 reads the same result as: nobody in the model trades, travels or
keeps stock.

## 2. The event generator

**It is the tale engine (`Alive/Tales.cs`, `cwe_wayside_tales.xml`) with a place's state as its conditions.** That engine already has
stages, people, choices, skills, effects (gold, goods, xp, traits, crime, a village's hearth, a town's security), a journal, waiting days, a
person met again elsewhere, and what a place leaves behind. It picks, among the tales whose conditions hold, the one least told, then by a
stable hash: so a place's choice is the same on every machine and is not a roll. Two additions, behind `land_meetings` (0; built, section 11):

1. **Hooks at places.** A place becomes a `Wayside.Find` of its own kind (`Kind = "mill"`) that carries its row. A `<tale>` may name
   `place="mill"` and `when="flow<0.5"` instead of a find kind; `TalesBehavior.Fits` is the one method that decides, so the condition is
   added there. (`TaleFor` returns nothing for a find the plan gave no tale, so a place must count as having one.) Land events are a second
   file, `cwe_land_events.xml`, checked offline by `tools/check_tales.py`, which reads both books.
2. **State as tokens.** `{OWNER} {CAUSE} {YEAR} {LINK:market}` and the rest of the row can be said in journal lines and choices. What a person
   says stays name-free and under 160 letters (it may be voiced): a person says the *kind* of thing, the journal names it.

**The overlay (live, from the campaign, over the run's row):** war with the owner's realm, a siege or raid near, a looted village (its
linked farms), the season and the weather, the owner's market price, the player's own past acts there. It only adds conditions; it never
moves or adds a place. It is worked out once a game hour for the places near the player, not per check: today `RaidedNear` walks every
settlement at each question.

**One event at a place at a time;** an outcome writes an *overlay* that the world can show (the wheel turns, the field has a tent in it, a
farm's price falls), saved per place for the days it lasts. Nothing the simulation stated is changed. A place never offers a second event while
the first rests. **Whose idea an event is:** every one names the cause it needs. An event that fits no simulated state is not written.

**A thing the whole map needs:** the people in tales have names from one list of 24 (Oswin, Yusa, Temur ...) for every land. On a whole map they
come from the culture's own name lists (native `CultureObject`); one fix, with a test.

### 2.1 The first states (culture-neutral; each is a state, not a place)

| State (from the row or overlay) | Where it can be | What is there | Systems | What shows after |
|---|---|---|---|---|
| Short harvest (`harvest` low) | farmstead, hamlet | people gleaning, few sacks | lend a hand; give or sell grain; the market's price | their hearth, the price at their market for a while |
| Good harvest, hands short | farmstead, hamlet, field | more corn than men | work task, pay | a wagon on the road to the market (a trip) |
| Stream low (`flow` low) | mill | a still wheel, silted race | clear it (a work task with a place to stand) | the wheel turns; the grain goes back there |
| Grudge over a line (`grudge`) | boundary stone | a moved stone, two men at it | read it; tell either village; tell neither | `boundary` tale's outcome, both hearths |
| Ended by plague, levy, murrain, drought, flood or feud (`died`, `cause_code`) | deserted hamlet, farm, mill | what its cause left (a cross on the doors, tools dropped, a flood line) | search (Places), the quest stage "search the ruin", a night watch | what was found; a relative told of it |
| Starved or raided | hamlet, farm, field | looters at the crop | fight or frighten them, or share | hearth; bandits' regard |
| A death someone remembers | shrine, cross, grave | a mourner, some days | pray; hear whose | the mourner met again at their home (a link) |
| Law changed hands (`changed` year, owner now) | gallows | a placard under a new lord's arms | read, pray, search (a crime there) | law, regard |
| A trip under strain (wet road, broken axle, laden drover) | road, ford, inn | the carter or drover on it | talk, help, buy, rob, escort | the trip arrives, or doesn't |
| Toll raised, bridge out, ford flooded | toll, bridge, ford | a line of carts, or a detour | pay, talk, find the way | the trips reroute |
| Wolves or thieves about (wildlife, hideout, live) | wood, pasture, hamlet | a shepherd counting his flock | hunt, watch by night, escort | the flock back in the fold |
| News that travelled (a trip's home) | inn, crossroads | travellers' talk | hear; the town it speaks of | a lead |

These 12 are a start: **the number is what the run's causes make** (the relay, 2026-11-22). Each cause S5 adds gets an event, or is reported
as a cause without one (`check_land_points.py`); a state with no system to do is left out and said so. **Culture-neutral:** people are the culture's own troops,
pieces are S5's kit, and the words name no god, lord, town or land (names come by token). `check_tales.py` fails on any culture, realm or
god name in a line, and counts how many of the states each culture's rows can answer. A culture-only state is allowed if its line says why.

### 2.2 Leads (decided: spoken, pencilled, no markers)

A place's people know its `links` (its mill, market, shrine, kin, lord, the hamlet it came from): the place they would speak of. A lead is one
of those, said as a person would ("our grain goes to the wheel past the ford"), and the place is pencilled on the map. It comes from the row,
is at a built place 300 m to 4 km away, and is never offered twice. A place with no links has no lead.

### 2.3 Movers: the campaign's parties first, then the run's own trips

The user, 2026-11-22 (through the relay): vanilla already has trade. Villages make a named good (`village_type`), villagers carry it to their
bound settlement, caravans run between towns by price. So a meeting on the road is one of three things, and **the first two exist**:

| On the road | Is | Already shown by | Its talk |
|---|---|---|---|
| A village's villagers with their goods | a real `MobileParty` (`IsVillager`) | `PartyPresence` (below) | native's; nothing says what they carry |
| A caravan | a real `MobileParty` (`IsCaravan`) | `PartyPresence` | `caravan_talk`, our hub is on it (news, prices, way ...); nothing says what it carries or where it goes |
| A carter, drover, pilgrim, peddler, wood cart of a farm or hamlet | a **run trip**: no campaign party stands behind it | nothing yet: mine | by the place's state and links |

**What `PartyPresence` shows, so we don't double it** (read 2026-11-22, `party_presence=1`): every active campaign party that isn't at sea, in
a settlement or in a battle (lords, villagers, caravans, patrols, bandits): all its men within `party_full_radius` 350 m of the player or a scout,
a few to `party_thin_radius` 700 m, its number beyond. `PartyPacks` follows it with animals by its real cargo: a caravan's by weight
(`caravan_loads`, 1), a villager party one loaded mule over 30 weight (`village_donkeys`, 1). Inn travellers (`alive_inn_travellers`, 0), ambush
quarry and spilt goods already use the same parties.

**The rule against doubling:** a trip row says `src=campaign` or `src=run`. I never spawn a `campaign` row: it only tells what its people would
say. I spawn a `run` row within 250 m, and not where an active campaign party of that kind with the same ends is within 900 m. **A campaign
village's goods to its bound settlement is always campaign;** the run's own trips are the ones no `MobileParty` makes (farm to field, hamlet to
mill or market, pilgrim, drover, peddler, wood cart). Six people at most, dropped out of sight, deterministic by place and hour. No trip, no mover.

**What they say follows from what is made and where it goes:** the place's good and the bound settlement's price (native, `VillageType`,
`GetItemPrice`), the party's own `ItemRoster` and target, and the links. New question, "What are you carrying, and where?" (`ask_cargo`, 0):
caravans have our hub on `caravan_talk`; **villager parties have none of it, so their native token is read before anything is built.**

**What this replaces in time.** `Happenings` rolls scenes on a cooldown and `Wayside` spaces finds every 700 m: both are quotas and stay as
they are for the shipped world. On a world built from the run their scenes become trip-driven (pilgrims on pilgrimage trips, refugees from a
looted village, a broken wagon where a cart trip meets a bad road), and Wayside's planner is off where `land_places` exists
(`land_finds_from_state`, 0). Its tales move to the places and anchors.

**Built, off and uncompiled (11-22):** the table reader and the conditions an event may ask of a row (`Logic/LandPlaceTable.cs`, read by column
name, an unknown number never makes a condition true). Not built: the hook in the tale engine, the overlay, the events, the trips.

## 3. What a player does first at each kind of place

Systems are ours and on unless marked; "missing" is mine to build. `Told` is the metres at which a rider is told, the first time only.

| Place | First thing to do | Uses | Missing | Told |
|---|---|---|---|---|
| Farmstead, hamlet | work in the field, stock or yard; trade at its price | `WorkSiteTasks`, `field_work`, `pasture_flocks` | `field` and `pasture` have no words in `WorkSiteTasks` (it says "at work at the work"); the person at the door | 120 / 160 |
| Deserted hamlet | search by what ended it | `Places` ruin search, quest lines | the point as a Places row | 140 |
| Mill | clear the race, carry sacks, buy flour | `Millers`, work tasks | a `mill` work site; a reader of S5's mill anchors | 140 |
| Inn, relay, trading post | eat, sleep, hear, hire | R-88, `WildernessLife`, `TavernLife` | nothing: they read `wilderness_sites`, which S5 writes | 250 |
| Shrine, cross | pray; the five shrine tales | Wayside shrines (by S5's piece names) | nothing for the standing find; a death event | 60 |
| Boundary stone | read whose land it is (it names the place, so this is the lead) | tale `boundary` | the stone's reader | 45 |
| Gallows | read the law, pray, search | `society_law` | the reader; search is a crime | 120 |
| Ford, bridge, well | water the horse; what its cause did | `water_sources`, ambush | drink by the key; ambush sites' frame (section 7) | 60 |
| Fold, pasture | help the flock | `pasture_flocks` | `fold` / `pasture` words | 90 |
| Wood | hunt, gather, meet the gamekeeper | Wildlife, herbs, poaching | nothing | 60 |
| Crossroads, holloway | read the post; be heard or not | signposts, ambush banks | nothing for now | 40 |

## 4. The arbiter: what may be said, and when

`meetings_director` (0; built 11-22: `MeetingRules.cs`, game-free, and `MeetingDirector.cs`; not compiled, not run): every teller asks first. 40 s
between two tellings by day, 90 by night; a kind not straight after itself for 4 minutes; a much rarer thing need only wait 15 s; danger and talk
are never held back. **It only spaces what is already there: it places, spawns and wants nothing.** Off, the game is as it was.

## 5. What scales with the whole map

The window has 131 points in 95.6 km² (1.4 a km²). On a 52 km map at that rate that is about 3,700; the costs below allow for double.

| Cost | Scales with | How it stays small |
|---|---|---|
| Points (3,700-7,500 rows) | places on the map | about 400 B a row: 1.5-3 MB, read once, in a 512 m grid |
| Trips (about 4 a place: 15-30 k rows) | places | ~100 B a row: 2-3 MB, held by 2 km tile, only tiles within 2 km of the player decoded |
| Place tick | places **near the player** | once a second, the 9 nearest grid cells (about 12 places at most); no per-frame work |
| Shown people and props | places within 320 m | 8 people and 24 props at most, dropped past 380 m |
| Trip movers | trips on the road within 250 m | 6 people at most; one look a second |
| Saved | places the player changed | one small record each (hundreds at most), trimmed by age; tested like TollLedger |
| Worst main-thread step | one place coming into range | an event built over two frames, under 1 ms; the frame pair decides |

Nothing depends on the total: double the world and the tick is the same. The estimates are from the window's counts, not measured.

## 6. Offline checks, and how fun is measured

**`tools/check_land_points.py`, on the whole table, before any build (seconds):**
- ids unique and stable; every kind has a first act above; only built places;
- `links` and `grudge` resolve to ids in the table; `owner` and `owner2` are campaign settlements; `culture` is one of the game's;
- every `cause_code` is in S5's closed list and is answered by at least one event, or listed as unanswered;
- anchors on the navmesh, dry, clear of pieces (S5's check repeated on the file); each kind has an `approach` and a `use_*`;
- no row within 30 m of another of its own kind (a duplicate, not a spacing rule);
- a per-culture and per-region count of kinds and answered states, so a region with nothing says so before the build.

**`tools/check_tales.py` (built):** every event reachable, two ways through and an end, each `place=` condition as the C# reads it (the column names are
read out of `LandPlaceTable.cs`), a building asked to stand (`built>=1`), no lead that may not exist, no culture, realm or god name, lines under 160
letters. Proved on 14 broken copies, all caught. Not yet: that some row of the real table can satisfy each condition (`check_land_points.py`).

**Fun, measured on road rides in three regions** (`rideroads` at 8 m/s; R1 stays the straight frame line): one loop each in Vlandia (Sargot),
Battania or Sturgia, and the Aserai or Khuzait lands, about 10 km, read by `ride_meetings.py log`. Reported: meetings a minute, worst gap,
kinds, repeats, and which states the region offered. The 60-90 s is a measure to report; a quiet region is a cause to ask for.

## 7. Switches: what goes on, in order

| Order | Switch | Now | What it takes |
|---|---|---|---|
| done | `alive_places_load_fix`, `alive_hunters_range` | 1 | nothing (`places_load` PASS 20261116_224041; run 20261113_064420) |
| 1 | `alive_fishing_strike_key`, `alive_roadside_escort_walk`, `alive_hunters_stalk`, `alive_places_saddle` | 0 | one omnibus run: `things_gather` (pad strike), `roadside` (escort), `things_joinhunt`, `things_places`; the relay said go when the queue has room |
| 2 | `ambush_sites_frame` (new) | 0 | `AmbushSites` reads the map-metre road graph without the window's origin (29 sites on roads that aren't there, rm89d1); one line, offline test, with another's run |
| 3 | `land_meetings`, `land_finds_from_state`, `ambush_lurks`, `meetings_director` (built) | 0 | the valley's runs (section 11) |
| 3b | `land_trips`, `ask_cargo` (not built) | 0 | traffic on the roads, then S5's trips |
| 4 | `field_work`, `pasture_flocks` (people branch) | 0 | stay in (the relay, 2026-11-22, the settled part of claude/r-119-slice-people); castle and children stay out |
| hold | `ambush_lure_ahead`, `ambush_parties` | 0 | FAIL three times (20261116_035035, _155849, _174254); the owner first |
| no | `wildlife_hares`, `compass_marks`, `alive_tavern_yard` | 0 | the user's clips; not built; the town lane's |

## 8. The tables S5 writes (final, 2026-11-22)

Scene metres, facing 0 = +x, read by column name, empty = unknown. Ids are never reused and the same for the same run.
- `land_places_<scene>.tsv`: `id kind x y z facing use_x use_y radius built owner owner2 founder culture cause_code founded changed fate died households
  harvest stock flow makes grudge links roles road ref`. Only places that stand, and natural ground (ford, crossroads, holloway, pasture, wood).
  `links` is `role:id;...` (up to 6: market mill shrine kin lord pair deserted_of), `roles` is `role:from-to;...`, `died` is `n:why`, `makes` an item id,
  `grudge` a place id, `fate` is lived_in fallow deserted burnt ruined.
- `land_anchors_<scene>.tsv`: `point_id role x y z facing` (approach, work_1..n, sit_1..n, the kits' own).
- `land_causes.tsv`: `code | sentence` with `{FOUNDER} {YEAR} {OWNER} {LINK:market}`. `land_trips_<scene>.tsv`: `from to kind src per_day season
  hour_from hour_to goods people beasts path_ids`; `src=campaign` rows are real parties, never spawned by us.
- `wilderness_sites`: the run's inns, mills and work sites as rows of the 11 columns and kinds (windmill and watermill both kind `mill`), owner a campaign id.
- **What fills when (S5):** run 7: kind, place, cause_code, founded, owner, culture, makes, households, links market / mill, trips. Harvest, stock, died,
  grudge and changed fates come with animals, tenure and deaths. Anchors and use points with the kits (the first build that has them).

S5 took no placing ask (the rule). Where telling circles overlap, the arbiter chooses. Their trade preview (not in game, 1434cddc): 5 places within
60 m of the 10 km loop, longest gap 3.2 km; `ride_meetings.py plan` over it: 6 told in 1,262 s, worst gap 471 s (at 23 h: 5).

Names that must stay: `wilderness_sites`' 11 columns and kinds, the `custom_assets` names Wayside keys on, the work-site kinds (`fold`, not
`sheepfold`). Anchor roles are free: no code reads one today.

**Built, off and uncompiled:** the readers of all four files and the conditions an event may ask (`Logic/LandPlaceTable.cs`, `Logic/LandTables.cs`). A run
trip's departures are the same on every machine (a stable draw by trip, day and number); a row with no `src` is never spawned.

## 9. Costs, runs, risks

- **Days:** table reader and checks 1; the place hook in the tale engine 2; overlay and its save 1; the first states' events 1.5; leads 0.5; trips as
  movers 2 (after S5's file); `rideroads`, ambush frame, name lists and the arbiter's proof 1; runs and fixes 2. **About 11 days; the first
  three states work after about 4** (the first version's 6 had no state, overlay, whole-map or three-region work).
- **Game runs, about 5:** the omnibus, two for events, one frame pair on a window ride, one road ride; then three regions once a whole
  world exists.
- **Frames and memory:** section 5; under 10 MB and about 0.3 ms a window, checked by the pair.
- **Risk 1: S5's causes are late or thin.** Few states match and the land is honestly quiet. The offline check says so per region, in
  seconds. Retire: run `check_land_points.py` on each of their runs.
- **Risk 2: events read as a menu in disguise.** Retire: the first three go through our own window rides, shots and the offline checks
  before the next are written (the user tests the whole world once, at the end, and may play earlier); then on to the rest.
- **Risk 3: the tale engine's limit of 8 under way is too small for a whole map.** It counts tales begun, not places; check in the first run.
- **Cut list:** run trips as movers (the campaign's own parties stay); the wood and crossroads tellings; the gallows search.

## 10. Not checked (the whole map)

S5's columns and `cause_code` list (unseen); that the tale engine takes a place's row as described (its selection and conditions are read,
nothing tried); the memory and tick figures (estimates); the three region loops (no table yet); no C# of mine is compiled; nothing has run in
game.

## 11. The valley first (the user, 2026-11-22, "your way": traffic, then a playable Sargot valley, the whole world last)

**The player moment.** You ride out of Sargot. The keeper of the house by the road says who was robbed, when and which way, and pencils it on your
map. Where the wood closes in, a pedlar stands and won't go through alone. Further on, bandits may really be lying in wait. On the hill a woman
stands at the cross where her brother's cart went over.

**The three states, out of S5's run** (its trade preview, run 6's window; counts are a measurement):

| State | Within 3 km of Sargot | Within 5 km | Needs built | What it is |
|---|---|---|---|---|
| A lonely stretch worth robbing (`lurk`) | 17 | 38 | nothing | 6 to 103 worth robbing pass a day, out of earshot, in the wood |
| A wayside house its road keeps (`inn`, `alehouse`) | 4 + 7 | 9 + 21 | the kit | 16 to 39 drinkers a day, up to 4 lodgers |
| A cross where somebody died (`cross`) | 2 | 13 | the kit | a cart over on the hill (13 of 15), died on the road, robbed and killed |

**Events** (`ModuleData/cwe_land_events.xml`, ten, at least one for every cause in the preview): `land_company` and `land_robbed` (stretch); `land_cross_kin` and
`land_cross_old` (a cart over: 40 years between them), `land_cross_road`, `land_cross_wood`, `land_cross_water` (the other ways to die); `land_house`; `land_mill`
(150 households or more must use it); `land_smithy`. An event hangs on a row's own state, and a building must stand before anyone stands at it. With the run's last
year at 300, one of the preview's 15 crosses is within memory: deaths are drawn evenly over the 300 years though the traffic grew (said to S5; a cause of theirs).

**Who is there, and when** (`share`, Logic/LandPresence). Nobody stands at a place day and night. An event names the share of the time somebody is there, from its cause:
people who won't walk a lonely stretch alone wait for company, so whatever the traffic, somebody waits for about the share of lone walkers who are afraid (arrivals a day,
times the wait for the next passer): 0.2, and 0.5 within three days and 1.5 km of a real robbery. It is one draw a place, an event and a three-hour watch, by a stable hash, not a
roll: the same when the player rides off and back. A keeper or a smith is out of doors about 0.6 of the open hours; the dead man's people come one day in seven (0.15). These
are reasoned, not measured, and only the run's own numbers change them. An inn that the world's own sites give a keeper (`wilderness_sites`) keeps that keeper: he is asked "What's the road
like ahead?" and answers with the last real robbery or the nearest stretch, pencilled. Where a kit writes anchors (`land_anchors`), people stand at its `approach` (or `work_1`) and face as it says.

**"Robbed" is never made up.** `LandRobberies` keeps the campaign's own battles in which bandits beat a village's party or a caravan (12 days, 150 at
most, saved). Measured on S5's 168-day campaign log (scene metres = campaign x, y * 50 less the window's corner; S5, exact): bandits robbed **231** such parties
within 8 km of Sargot (192 villages', 39 caravans; 48 within 4 km), 1.4 a day. (An earlier note said 234, from a fitted conversion.) So on an average day a place has a real robbery within
1.5 km and five days at 18-25 % of places, within 3 km at about 56 %. Where they fall says nothing about a road: the log's parties go straight over the map,
so it gives how often, per stretch of country (S5's word too). It is run again when parties keep to the roads.

**A robbery that happens while you play** (the relay). It is news like anything that happens: a Knowledge fact, so the settlements and parties in sight of it know at
once, it travels with the campaign's own parties, and anyone who knows tells it when asked for news (a local one is told free). The player who hears has
the place pencilled on the map. And a robbery near the player has **its own place** for three days: someone robbed may stand at the nearest point of a built road
(within 600 m of where it was), made from the campaign's battle and nothing else, so it works in any world, with or without S5's table. Its goods lie there three days (`caravan_spill`, on), a band's fight near the player is fought in view (`OpenWorldBattles`), and the house,
the stretch and the news all speak of the same one.

**Bands at the stretches** (`ambush_lurks`): `AmbushSites` takes the run's stretches that are on a built road, busiest first, in place of any bank or
bend, for the player's lure (`ambushes`) and for parties (`ambush_parties`). Ten of the 49 are 262-1,198 m from a built road (trodden paths) and
are left out, said in the log. `ambush_parties` and `ambush_lure_ahead` failed three runs in November (20261116_035035, _155849, _174254): too few
sites, and a band's real walking pace. The stretches answer the first; the second is open. With `ambush_lurks`, `PartyAmbushes` takes each
quarry's own path (its corners still ahead) and the stretches on it, once a campaign hour, instead of a straight line to where it is bound. On a road route the
path is the road simplified to 128 points, so its own position can be about 100 m off the road (army-movement-build, read in the code): stretches within
100 m of the chords count, and the spring is at the road's anchor when the men are shown, else within 100 m. Off, as before.

**The old finds go off in the valley build** (`land_finds_from_state`): the berries, troughs, broken carts and traveller's stops that `Wayside` lays every 800 m are a placing
quota. Yes (the relay, 2026-11-22).

**Leads.** A choice pencils the place on the map (`pencil=`, or a stage of kind `seek`) and says where as a countryman would: "half an hour's walk to
the north-east". No marker. A lead is only to a place that stands; a lead that may not exist is never the only way on (the checker fails it).

**Which road.** R1 (Sargot, village_V6_2, village_V1_1) by road passes none of the 49 stretches and 5 of the preview's places; as if the kits stood, a rider would be told of one of the
land's people every 701 s. The road to village_EW1_1 (9.1 km) passes 20 places (6 stretches, 11 houses, 2 crosses): one every 216 s; to castle_village_B2_2 (5.6 km) one every 241 s. (`ride_meetings.py meet`,
ten days, five hours of setting out, with the shares above; without robberies, parties, work sites, herbs.) So the valley's ride for R-125 is **Sargot to village_EW1_1**; R1 stays the frame line. A quiet road
is a cause to ask S5 for, not a place to add.

**Runs, in order** (`-Naval`, the rm89 window, its own table or the preview through `landtable:`):

| Run | Word | Proves |
|---|---|---|
| 1 | `play:things_land`, `set:land_meetings=1 set:ambush_lurks=1 ...` | the table is read; a stretch's company on foot through it; crosses, a mill, a smithy and a house with the preview's `--built` table (the talk only); robberies kept over three days' rest; a robbed traveller only if one is near; **which states were blind** (parties and bands in the valley, on a road route or not) |
| 2 | a road ride (`rideroads`) with `meetings_director` and `land_finds_from_state` on, then ten days | meetings a minute from real states; bands at the stretches, and whether any springs |
| 3 | the valley ride on S5's build with the kits | the houses and crosses as a player sees them |

**Run 1, 2026-11-23 (20261123_001141, rm89e1, DLL 31008c01, table from S5's preview with everything marked built: the talk, not the picture).** Played end to end and unforced: `land_cross_kin`,
`land_cross_road`, `land_cross_wood`, `land_mill`, `land_smithy`, `land_robbed` (a real robbery near its stretch) and `land_house` (a real robbery 1,423 m off, pencilled "a quarter of an hour's walk
to the north-east", ridden to, found). Eleven real robberies in three days, three of them within 7 km. FAIL: `land_company` (the test went for a stretch while a nearer one in sight had the
tale: the test's, fixed) and `land_cross_old` (no firm ground to stand on at cross 8: the road's side is tried now). The innkeeper, presence, anchors and a robbery's own place came later. Parties: none worth
robbing on the move at the start, 21 village parties and 32 caravans after three days, 10 on a road route; 78 bands within 4 km of a stretch; 4 plans at stretches, 0 sprung (the bands were called off to
fight twice, a quarry was gone once, and once came by hours before its path said: corners it had passed still counted, cut by where it is now). Bands plan at stretches at all for the first time: 0 in 58 hours in November.

**Run 2, 2026-11-23 (20261123_010957, rm89e1, compiled 35109b43, S5's run 7 table with every building marked as standing).** Ten events came up and all ten played end to end, unforced: the pedlar
(walked 161 m through), two sorts of cross, a mill, a smithy, the harvest, a cottager, a house left, a robbed man and a house. (Not come up: the crosses of the road, the wood and the water, and a farm in spring.) FAIL on five rider hints: the arbiter was on and had told of another place
a moment before (the check asked for that one tale; it now accepts "held back"). 16 real robberies kept in three days; one 2,757 m off had its own place by the road, 52 m from where it was. 620 places read, none wrong.
Bands planned 13 times and sprang none. The plans' own log says why: 7 "waited 12 hours" for quarries 1,600 to 2,900 m off, 2 fighting, 2 quarries inside a settlement, 2 too late. Read in native
(MobileParty.ComputeNextMoveDistance: Speed x dt; Campaign.RealTick: one dt is 4,320 seconds): **a party covers Speed x 50 / 1.2 m in an hour, not Speed x 50**. Our plan read it 20 % too fast, and
the wait (12 h from the plan's start) was shorter than most approaches. Fixed: speeds right, and a quarry is only planned for if it will have come by within the wait (11 h). Not run yet.

**Run 3, 2026-11-23 (20261123_020632, rm89e1, compiled 61f12449, run 7 refreshed at 01:21, every building marked as standing): `things_land` PASS.** Eleven events played end to end, unforced: the pedlar,
three sorts of cross (kin, old, wood), a mill, a smithy, the harvest, a cottager, a house left, a robbed man and a house. Not come up: the crosses of the road and the water, and a farm's seed in spring. 11 real
robberies in three days; one 1.2 days old had its own place by the road, 322 m from where it was. Bands: 3 plans, 0 sprung, the third time. With the timing fixed two of three bands were in cover in time; one was seen
first by its quarry (a 12 % roll, as the rule should), one quarry went by 104 m off (the spring's reach on a road route is 100 m), one was still waiting when the run ended. Patching stopped there (the relay); the choice
is with the relay: spring from native's own encounters at the stretches, or drop the plan.

**Bands, from 2026-11-23: native's own encounter (the relay's choice).** An ambush is a battle native starts between a bandit band and a village party or caravan within 300 m of a lonely
stretch: the quarry is caught disorganized there, and the rest is native's and as before (the fight in place near the player, the robbery's news, its place). `StretchAmbushes`, under `ambush_lurks`.
The predicting planner (`ambush_parties`) is retired: it stays 0 and goes after the release (CLAUDE.md section 2). Where bands roam: the shipped `AmbushPatches` sent every band of a hideout to one of its
ambush sites; with the stretches as sites that is every band, which the relay ruled out. With `ambush_lurks_patrol` (0) a band takes a stretch only for a cause: the busiest stretch within native's own patrol
radius of its hideout (half a day's travel, DefaultMobilePartyAIModel), for the day, with the chance its traffic gives (`Logic/LandPatrol`: half at 50 passers a day, at most 0.6). Off: native's patrol round the hideout.
**The pair** (same DLL and world, `play:land_patrol`, eight days in camp): bandit battles on village parties and caravans over the whole map and at stretches, patrol off, on, off. It passes if the whole map's count
rises by no more than the two off arms differ: bandits rob where it pays, not more.

**The pair, 2026-11-23 (compiled 44cfc6ba, rm89e1, S5's run 7, eight campaign days in camp each, nothing forced; PASS each arm).**

| Arm | Run | Bandit battles on village parties and caravans, whole map | of them at a stretch | Robberies (bandits won), whole map | at a stretch | A band's hourly choice: took a stretch / left one in reach |
|---|---|---|---|---|---|---|
| patrol off | 20261123_022522 | 102 | 3 | 80 | 3 | 0 / 0 |
| patrol on | 20261123_023004 | 92 | 5 | 74 | 5 | 155 / 168 |
| patrol off | 20261123_023444 | 81 | 2 | 55 | 0 | 0 / 0 |

The relay's test: the whole map's count with patrol on (92 battles, 74 robberies) lies inside the two off arms' own spread (81 to 102, 55 to 80): bandits rob no more for it. At the stretches 5 against 2 and 3: the
right way, but too few in eight days to tell from chance. A band took a stretch in about half of its hourly choices when one was in reach (the traffic's chance), never every band. The stretches are 108 in one
window; the whole map is all of Calradia, so a stretch's share of the map's robberies stays small whatever bands do.

**What could sink it:** no band near a stretch, so nothing springs (run 2); people set on ground that isn't walkable (run 1); houses without a building
(they wait for the kit); a state that comes up too seldom to be met on a ride, which is a cause to ask S5 for, not a thing to add.

**Not checked:** nothing here has compiled or run in game. Whether a band can walk to each stretch; whether parties are on a road route in a window at all (one ride counted 54
of 277 trips routed; a trip that leaves the window is never considered). The preview's places will change in S5's run 7.
