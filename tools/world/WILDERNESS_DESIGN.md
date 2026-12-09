# Life in the wilderness: research and design

Status: 2026-10-14, research and plan only. Nothing here has been built or run in game.

**Goal (user).** Today the land between settlements is empty. The user wants it to hold what was really there in a
medieval period: temporary camps, forts and watchtowers, inns and taverns, trading posts. Everything must fit the
user's decisions in [GAMEPLAY_PLAN.md](../../GAMEPLAY_PLAN.md):
- physical first;
- no loading screens and no visible teleports;
- real-time travel;
- real-size parties.

**Inputs:**
- Map data: War Sails `settlements.xml`, the DLC's `Main_map` navmesh (terrain types), whole-map heights in
  `cells_naval_full/`, and the world's own tables (`native_settlements_cwe_naval_full.tsv`,
  `native_roads_cwe_naval_full.tsv`).
- The vanilla prefab and scene library: Native, SandBoxCore, SandBox, StoryMode, CustomBattle, Multiplayer and
  NavalDLC. That is 6,315 prefabs and 571 scenes.
- The decompiled v1.5.5 campaign code.
- Web sources, cited inline.

Analysis scripts and outputs are in the scratchpad of session dd3c9811: `wild/` holds the map statistics, candidate
spots, passes and border hilltops; `assets_survey/` holds a prefab index and query scripts.

**Roads.** This design is aligned with [ROADS_DESIGN.md](ROADS_DESIGN.md), written at the same time. Roadside things
belong to the road network. The split:

| roads design owns (placed by `roads.py` v2 / `road_props.py`) | this design owns (placed by `wilderness.py`) |
|---|---|
| the network and its tiers (T1 highway ... T6 forest path), about 650 km | inns, caravanserais and relay posts as *places*: buildings, navmesh, cast, rest and trade. They sit on the road graph's waystation nodes |
| bridges at the 49 native bridge sites, fords and ferries (R4) | forts, the tower lines along frontiers and coasts, and the beacon chains: garrison, ownership, tolls, signals. Pass and border towers sit on the roads' T5 cols and border crossings |
| on-road dressing: milestones (~130), cairns and waystones (~250), signposts (~450), junction shrines (~120), wells and troughs (~60), fences, carts | everything off the road: mills, working sites, shielings, lodges, hermitages, ruins, hill landmarks (standing stones, ovoo, holy wells, kurgans) |
| ambush sites, patrol points on roads, the road speed bonus, routing | campgrounds and dynamic camps (armies, lords, caravans, refugees, fairs) |

- The roads design's "waystation / caravanserai / inn" row (~25, on links over 5 km) and its ~40 "field watchtowers"
  are the same objects as this design's inns and towers.
  - `roads.py` v2 emits their sites as nodes in `native_road_nodes_<scene>.tsv` (kinds `waystation`, `pass`,
    `border`, `bridge`).
  - `wilderness.py` decides which become what, and builds and owns them. No feature is placed twice.
- `wilderness.py` runs after the road graph exists.
  - Until then, the old `native_roads_cwe_naval_full.tsv` is only good for statistics: 354 short links, 532 km,
    189 pieces, 37 % of settlements with no road.
  - The figures below use the native neighbour graph that both designs share.

---

## 0. Summary

- **Scale is the key fact.** A campaign day's march is ~4 km of world (1.4 m/s for 47 real minutes). Towns are a
  median 3.0 km apart and any two settlements ~1 km. So historical spacings must be compressed. Each feature follows
  the clock it served:
  - **travellers' features** (inns, relay posts) follow the *day*: one per ~3-4 km of main road;
  - **land features** (mills, shielings, mines, logging) follow the *village*: one per producing village;
  - **watch features** (towers, beacons) follow *sight*: 1.5-3 km apart, which is what the streaming and draw
    distance show anyway.
- **About 780 features at "medium" density**, about 0.55 per km² of land, plus ~130 campgrounds. On-road dressing
  (milestones, cairns, signposts, junction shrines, wells, bridges) is the roads design's, not counted here.
  - ~215 small: hill landmarks (standing stones, ovoo, holy wells, kurgans), beacon pyres, shielings, toll points;
  - ~460 medium: towers, relay posts, mills, working sites, ruins, lodges, hermitages;
  - ~105 large: inns, caravanserais, trading posts, forts;
  - campgrounds: painted ground that stays empty until a camp is pitched.
- **Budget: ≤ ~1,400 extra entities within 2.5 km** of the player and **≤ +0.3-0.5 GB private** in total.
  - The largest fixed cost is baked navmesh for the large features, ~0.2 GB.
  - Everything else streams like the settlements: packs within 2.5 km, prop rows read lazily.
  - Runtime navmesh import is not an option on the whole map: 150-400 ms per attach.
- **Assets.** Native assets cover camps, tents per culture, fires, ruins, stone towers, market stalls, village houses,
  mills (Sturgia, Battania), wells, bridges and docks. There are two ready-made inns: the Nord tavern set and the
  Aserai caravanserai kit. **Missing:**
  - wooden watchtowers and beacon baskets (kitbash);
  - wayside crosses, chapels, idols, ovoo, milestones and standing stones (partly kitbash, else custom art);
  - beehives, charcoal clamps, mine mouths, toll booths and ferries;
  - non-Battanian watermills. Watermills also need rivers with water, which the world does not have yet
    (ROADS_DESIGN 2.2).
- **Campaign.** Most living features ride on campaign state that already exists:
  - army gathering and holding;
  - siege camps;
  - village `Looted` state;
  - tournaments;
  - hideout `IsInfested`;
  - garrisons, the town's market and tavern cast.

  **Forts and towers should be world-only objects owned by the nearest castle**, not new Settlements (section 5).
  Inns borrow the nearest town's tavern logic.
- **Phases.**
  - A: static scenery. World builder, ~4-6 session-days.
  - B: inns and trading posts. Builder ~2 days plus gameplay ~5 days.
  - C: dynamic camps. Builder ~1 day plus gameplay ~6 days.
  - D: forts, beacons and tolls. Builder ~2 days plus gameplay ~7 days.

  Thirteen decisions for the user end the doc (section 9).

---

## 1. Scale: what "a day apart" means in this world

Measured on the War Sails map as the world uses it (DLC positions x 50 m):

| fact | value |
|---|---|
| world | 52 km square; land 1,434 km² (heights above sea), of which the campaign navmesh calls 951 km² walkable: Plain 360, Mountain 288 (a wall to campaign parties, but walkable hills in the world), Forest 120, Desert 95, Steppe 81, River 25, RuralArea 9 |
| settlements | 440 towns, castles and villages, plus 29 port scenes (469 streamed): 57 towns, 76 castles, 307 villages; 99 hideouts on 12 scenes (5 bandit kinds, ~20 each) |
| nearest neighbour, any settlement | median 970 m (p10 820, p90 1,270) |
| nearest town or castle to a town or castle | median 1.86 km (p10 1.2, p90 2.7) |
| nearest town to a town | median 3.0 km (p10 2.3, p90 4.5) |
| legs between neighbouring towns and castles | the game's own neighbour graph (ROADS_DESIGN 2.1): 258 pairs; path median 2.87 km, p90 4.99 km, max 7.57 km; 37 cross a culture border. They merge into ~461 km of trunk road plus 189 km of village tracks. (My straight-line Gabriel graph agrees: 221 land legs, median 2.5 km, 54 crossing a *kingdom* border, since the three Empire kingdoms border each other) |
| rivers and mountains in the world | the campaign's rivers are **dry valleys** in the world, and its Mountain faces are mostly walkable hills, p50 slope 7° (ROADS_DESIGN 2.2). Campaign parties still treat both as walls; 49 native bridge sites are the crossings |
| walkable land farther than 500 m / 1 km / 1.5 km / 2.5 km from any settlement | 635 / 271 / 150 / 61 km² |
| a campaign day | 47 real minutes; a 100-man foot party walks 1.4 m/s = **~3.9 km a day**; lords average 2.1 km a day; caravans 1.9 m/s |
| the player | runs 4-5 m/s on foot, 10+ m/s on horseback; 3 km between towns is ~11 min on foot, ~5 min riding |
| what is drawn and loaded | settlements stream in within 2.5 km and out beyond 3.2 km; baked props are drawn within 1.8 km (the engine's 131,072-item draw list); flora near tier 500 m |

**Compression.**
- History puts day stages 25-43 km apart; the world's day is ~4 km. That is a factor of ~7 by *time*.
- History puts markets ≥ 10.7 km apart (Bracton's rule); the world's towns are 3 km apart. That is a factor of ~3.5
  by *settlement spacing*.
- Villages here are ~1 km apart. Domesday England had about one place per 10 km², ~3 km apart.

So a feature is placed by what it served, not by its historical kilometres:

| feature serves | spacing rule in the world | historical rule it stands for |
|---|---|---|
| travellers (inn, mansio, caravanserai, yam, relay post) | one per trunk stretch of over ~3 km between fortifications (after the road merge), so ~3-4 km of main road between stops; prefer a bridge site, pass or border | one day's stage (25-43 km), half-stages (12-20 km) |
| the land (mill, shieling, mine, logging, charcoal) | one or two per producing village, 300-900 m out | one mill per ~50 households; one seter per farm |
| watching (towers, beacons) | 1.5-3 km apart on a frontier, road or coast; line of sight within the draw distance | burgi every 1-1.5 km, turrets every 500 m on a wall; beacon chains 10-100 km |
| devotion and landmarks (shrines, crosses, cairns, milestones) | on roads: junctions, cols, every Roman mile on Empire T1 (the roads design's dressing); off roads: hilltops and springs | Roman milestone every 1.48 km; ovoo on passes |
| defence (forts) | one per frontier crossing or pass, a few per kingdom | motte-and-bailey at crossings; kleisoura per pass |

---

## 2. Historical research (500-1300 AD)

Each entry gives spacing, siting, size, who was there and what happened. Figures marked (est.) are estimates the
sources did not confirm.

### 2.1 Empire: late Roman and Byzantine
- **Mansiones and mutationes (cursus publicus).**
  - A mansio was an overnight inn with stables. A mutatio was a horse change only.
  - Mansiones stood about 25-30 km apart: one ox-cart day ([Mansio](https://en.wikipedia.org/wiki/Mansio)).
  - The Bordeaux pilgrim (333 AD) found, between Caesarea and Jerusalem, a stop every ~21 km and a mansio every
    ~43 km ([Itinerarium Burdigalense](https://avande1.sites.luc.edu/jerusalem/sources/bordeauxJerus.htm)).
  - Spacing was irregular in practice.
  - Staff: innkeeper, grooms, officials. Travellers ate, slept and changed horses there; the state post ran through
    them.
- **Pandocheia and xenodocheia.**
  - Pandocheia were state or private roadside inns, still being founded on main routes in the 7th century.
  - Xenodocheia were church and monastery hostels for pilgrims, the poor and the sick
    ([Xenodochium](https://en.wikipedia.org/wiki/Xenodochium)).
- **Milestones.** One every Roman mile (1.48 km), naming the distance to the next city.
- **Burgi (Valentinian I, 364-375).**
  - Two-storey stone towers, 8-16 m square and 10-12 m tall, on border rivers *and* main roads. Used to watch, as
    forward posts and for signals ([Burgus](https://en.wikipedia.org/wiki/Burgus)).
  - Spacing: ~70 between Brigetio and Aquincum, i.e. one every 1-1.5 km.
  - A handful of men each (est.).
  - Hadrian's Wall for comparison: a milecastle every mile with 20-30 men, and turrets every ~500 m
    ([Milecastle](https://en.wikipedia.org/wiki/Milecastle)).
- **Kleisourai.**
  - Fortified mountain passes and the districts guarding them, under a kleisourarches, on the Taurus frontier. In
    front of them lay a near-empty no-man's-land.
  - The Arab side mirrored them with the thughur fort chain
    ([Kleisoura](https://en.wikipedia.org/wiki/Kleisoura_(Byzantine_district)),
    [Al-Awasim](https://en.wikipedia.org/wiki/Al-Awasim)).
- **Beacon chain (Leo the Mathematician, 9th century).**
  - 9 hilltop stations over ~720 km, from Loulon at the Cilician Gates to Constantinople: 56-97 km apart.
  - A message took about an hour. Twelve preset messages, chosen by the hour of lighting, were read with
    synchronised water clocks ([Byzantine beacon system](https://en.wikipedia.org/wiki/Byzantine_beacon_system)).
- **Aplekta.**
  - Fortified assembly camps with depots on the main military road: Malagina, Dorylaion, Kaborkin, Koloneia,
    Kaisareia, Dazimon. Thematic armies joined the emperor there in turn as he marched east
    ([Three Treatises](https://en.wikipedia.org/wiki/Three_Treatises_on_Imperial_Military_Expeditions)).
- **Marching camps.**
  - Roman camps for one night were 11-13.5 ha for a legion with auxiliaries
    ([Castra](https://penelope.uchicago.edu/Thayer/E/Roman/Texts/secondary/SMIGRA*/Castra.html)).
  - Byzantine camps used ditched fossata and caltrops, scaled to the army (De Castrametatione).
- **Tolls.** Kommerkiarioi and paraphylakes collected at straits and passes: Abydos, Hieron
  ([Dumbarton Oaks seal](https://doaks.org/resources/seals/byzantine-seals/BZS.1951.31.5.2628/)).

### 2.2 Vlandia: Norman and Frankish
- **Motte-and-bailey.**
  - About 700 were built in England and Wales between 1066 and 1087
    ([History Hit](https://www.historyhit.com/the-motte-and-bailey-castles-that-william-the-conqueror-brought-to-britain/)).
  - The motte was 8-24 m high and up to ~90 m across, with a palisaded bailey and ditch.
  - Sited at crossings, manors and towns. Many were short-lived.
  - Garrison: a lord, a few knights and retainers.
- **Manors and mills.**
  - Domesday names 13,418 places and at least 5,624 watermills, about one per 50 households
    ([Historic England](https://cms.historicengland.org.uk/images-books/publications/iha-mills/heag212-mills)).
  - Mills sat on streams with a millpond and weir, and often paid rent in eels.
  - Windmills: the first is dated 1185; ~4,000 by 1300, on exposed ridges
    ([Mills Archive](https://millsarchive.org/2019/09/13/technical-descriptions-of-english-windmills/2)).
- **Markets and fairs.**
  - Bracton: a rival market within 6⅔ miles (10.7 km) was a nuisance, a third of a 20-mile day
    ([Cambridge](https://core-cms.cambridgecore.org/core/journals/legal-studies/article/markets-and-the-common-law/35EF471AF8D76D15347ADD043243EEC6)).
  - Champagne fairs: six a year in four towns, 2-7 weeks each ([Champagne fairs](https://en.wikipedia.org/wiki/Champagne_fairs)).
- **Inns and alehouses.**
  - Commercial inns were rare before 1300; monasteries hosted travellers.
  - Alehouses, marked by a leafy alestake, far outnumbered inns: 27 alehouses to 9 inns in Winchester in 1410
    ([Hampshire Studies](https://www.hantsfieldclub.org.uk/publications/hampshirestudies/digital/2020s/vol75a/6-roberts-75a.pdf)).
- **Bridges.** About 370 pontage (bridge-toll) grants between 1228 and the 1440s. Fords and ferries filled the gaps
  ([Pontage](https://en.wikipedia.org/wiki/Pontage)).
- **Granges and forests.**
  - Cistercian granges lay within a day (~24 km) of the abbey; Fountains had 39
    ([Monastic grange](https://en.wikipedia.org/wiki/Monastic_grange)).
  - Royal forests covered up to a third of southern England. They held hunting lodges, charcoal clamps, iron
    workings and road tolls ([Royal forest](https://en.wikipedia.org/wiki/Royal_forest)).
- **Salt.** Droitwich in 1086 had 5 royal brine wells producing over 1,000 t a year.

### 2.3 Sturgia (Rus) and the Nords (Viking)
- **Pogosts.** Olga (947) set up tribute-and-trade stations along the Msta and Luga rivers. They were small fortified
  posts of the prince's agents and became local centres ([Olga](https://en.wikipedia.org/wiki/Olga_of_Kiev)).
- **Trading posts.** They sat where cargo had to be unloaded:
  - Staraya Ladoga, below the Volkhov rapids;
  - Gnezdovo (~16 ha, 3,500+ barrows);
  - Hedeby (~24 ha, ~1,500 people);
  - Birka (~7 ha).

  ([Staraya Ladoga](https://en.wikipedia.org/wiki/Staraya_Ladoga), [Gnezdovo](https://en.wikipedia.org/wiki/Gnezdovo)).
- **Portages.** About 7 Dnieper rapids. Crews unloaded and waded or carried the boats past the worst
  ([Dnieper rapids](https://en.wikipedia.org/wiki/Dnieper_rapids)).
- **Longphorts.** Fortified ship camps in Ireland from 841 (Dublin, Annagassan): a bank along a river ~1 km long, with
  an inner fort ~80 x 35 m ([Annagassan](https://en.wikipedia.org/wiki/Annagassan)).
- **Ring forts (Trelleborg type, c. 975-981).** 120-136 m rings with 16 longhouses; Aggersborg 240 m with 48. Sited at
  road and water junctions ([Viking ring fortress](https://en.wikipedia.org/wiki/Viking_ring_fortress)).
- **Beacons (vardar).**
  - Hill fires each in sight of the next, from Håkon the Good (10th century). A war signal ran the length of Norway in
    ~7 days.
  - Law: 3 guards per beacon, chosen for good eyes and feet; lit on sighting 3+ warships; a guard hut with four doors
    ([Landslov: veter](https://landslovjubileet.uib.no/en/landevernsbolken/veter)).
- **Seters / shielings.** Summer dairy huts in the hills, June to September, sometimes in small hamlets. One or more
  per farm ([Springer 2026](https://link.springer.com/article/10.1007/s00334-026-01107-5)).
- **Things.** Assembly sites where land routes and waterways met ([Thing](https://en.wikipedia.org/wiki/Thing_(assembly))).

### 2.4 Battania: Celtic and Pictish
- **Ringforts (raths, cashels).**
  - ~45,000 in Ireland, 25-50 m across, mostly 600-900 AD.
  - Each was an enclosed farmstead for one family and its cattle; two or three banks meant rank
    ([Clare Library](https://clarelibrary.ie/eolas/coclare/archaeology/ringforts.htm)).
- **Crannogs.** ~1,200 in Ireland and ~400 in Scotland: lake islets 10-30 m across, elite households, 6th-7th century
  ([Crannog](https://en.wikipedia.org/wiki/Crannog)).
- **Hillforts reused.**
  - Dunadd: crag fort and royal seat with imported goods ([Dunadd](https://en.wikipedia.org/wiki/Dunadd)).
  - Dinas Powys: a 0.08 ha core inside four banks ([Dinas Powys](https://en.wikipedia.org/wiki/Dinas_Powys_hillfort)).
- **Brochs.** ~500 Iron Age towers in Scotland, ruins by this period ([Mousa](https://www.historicenvironment.scot/visit-a-place/places/mousa-broch/history/)).
- **Stones and wells.** ~350 Pictish symbol stones ([Pictish stone](https://en.wikipedia.org/wiki/Pictish_stone)).
  ~3,000 holy wells in Ireland ([Heritage Council](https://www.heritagecouncil.ie/content/files/Holy-Wells-of-Ireland.pdf)).
- **Monasteries and round towers.** Round towers (9th-12th century) were refuges as well as belfries during raids.

### 2.5 Aserai: Arab
- **Caravanserais and khans.**
  - One camel day, ~30-40 km, apart.
  - Seljuk Anatolia had ~30 before 1243, ~35-70 m square, with a keeper and guards
    ([Archnet](https://archnet.org/sites/4147)).
- **Darb Zubaydah (Kufa to Mecca, Abbasid).**
  - 27 main stations ~50 km apart and 58 rest stops between them.
  - Stations had forts ~35 m square, wells, cisterns and round reservoirs up to 54 m across, plus road markers and
    beacons ([Zubaydah Trail](https://en.wikipedia.org/wiki/Zubaydah_Trail)).
- **Ribats.**
  - Fortified posts of volunteer garrisons on the coast and frontier. Sousse (821): 38 m square with a 27 m signal
    tower.
  - Spaced within signalling distance ([Ribat of Sousse](https://en.wikipedia.org/wiki/Ribat_of_Sousse)). The popular
    claim that signals ran from Ceuta to Alexandria in one night is unverified.
- **Qusur (Umayyad desert palaces).** Qasr Kharana is ~35 m square, where tracks meet, probably a meeting place with
  Bedouin leaders ([AramcoWorld](https://archive.aramcoworld.com/issue/199005/qasr.kharranah.htm)).
- **Oases and wells.** They set every route. Stations exist because of water.

### 2.6 Khuzait: steppe and Mongol
- **Yam relay stations.**
  - 32-64 km apart. Minor posts kept 20-50 horses; Marco Polo claims up to 400 at major ones.
  - Riders covered 200-300 km a day ([Yam](https://en.wikipedia.org/wiki/Yam_(route))).
- **Ordos and camps.**
  - Rubruck (1253) saw tents on carts up to 30 ft wide, and Batu's camp spread over 15-20 km.
  - Camps moved south in winter and north in summer ([Rubruck](https://depts.washington.edu/silkroad/texts/rubruck.html)).
- **Ovoo.** Cairns of stones or branches on passes and hilltops. Travellers circle them three times and add a stone.
- **Kurgans and balbals.** Burial mounds, and lines of Turkic stone figures (552-840 AD) at graves.

### 2.7 Across cultures
- **Watch and signal spacing.**
  - Linear frontiers: 0.5-1.5 km.
  - Strategic beacon chains: 10-100 km.
  - Siting is line of sight from height, at roads, passes, river crossings and coasts.
- **Inns at crossings.** Fords, bridges and ferries concentrated traffic, tolls and lodging. Bridges carried pontage.
- **Fairs.** Periodic and seasonal, outside towns or at crossings and shrines, lasting days to weeks. They drew
  merchants, entertainers and tournaments.
- **Refuge.**
  - Burhs: Alfred's 33, so that no farm was more than 32 km from one ([Burh](https://en.wikipedia.org/wiki/Burh)).
  - Refuge castles (Fliehburgen) stood empty in peace ([Refuge castle](https://en.wikipedia.org/wiki/Refuge_castle)).
  - During raids (Magyars, 955; Vikings) peasants crowded into walled towns, round towers and hillforts, or fled to the
    woods. Villages were burned.
- **Pilgrim hospices.** At passes and stages, e.g. the Great St Bernard (~1050, 2,469 m), run by canons
  ([hospice](https://en.wikipedia.org/wiki/Great_St_Bernard_Hospice)).
- **Working countryside.**
  - Watermills on streams; windmills on ridges.
  - Charcoal clamps (turf-covered stacks) deep in woods, with burners living in huts on site for weeks.
  - Logging camps.
  - Quarries and mines with spoil heaps.
  - Salt pans and brine wells.
  - Fish weirs.
  - Summer shielings.
  - Hunting lodges in royal forests.
- **Ruins.**
  - Roman forts reused as burhs, churches and quarries for stone (spolia).
  - 2,263 deserted medieval villages listed in England, mostly after 1350 ([Beresford](https://dmv.hull.ac.uk/)).

---

## 3. Mapped onto Calradia

### 3.1 The map, by culture
World metres, x east and y north. Land per culture is the land whose nearest town or castle is of that culture, on
the campaign's walkable land.

| culture | centre (towns + castles) | towns / castles / villages | land km² | ports | what the land is |
|---|---|---|---|---|---|
| Empire (3 kingdoms) | 30.4k, 20.3k | 19 / 25 / 97 | 249 | 41 | the core: most roads (268 of 532 km) and most river crossings (66 of 93); internal triple frontier |
| Aserai | 29.4k, 8.9k | 8 / 9 / 40 | 195 | 14 | south: desert (95 km²) and dry steppe; 4 of the 12 road passes |
| Nord | 31.8k, 39.1k | 4 / 9 / 34 | 190 | 26 | far north: fjord coast, nord ground |
| Khuzait | 43.4k, 25.0k | 6 / 9 / 35 | 100 | 7 | east: steppe (81 km²) |
| Sturgia | 29.9k, 31.3k | 7 / 8 / 32 | 96 | 12 | north-centre: conifer forest, rivers |
| Vlandia | 13.4k, 24.6k | 8 / 8 / 36 | 71 | 14 | west: green plain, farmland |
| Battania | 19.2k, 25.4k | 5 / 8 / 33 | 50 | 3 | west-centre: forest and the highest road pass (+117 m at 21.6k, 24.5k) |

**Frontiers** (kingdom of the nearest town or castle; 54 of 221 town and castle legs cross one):

| frontier | legs | character |
|---|---|---|
| Empire N / S / W (imperial civil war) | 17 | the old *limes* runs inside the Empire: burgi, ruined forts, milestones |
| Battania / Vlandia | 7 | motte-and-bailey against hillfort, forest edge |
| Battania / Western Empire | 6 | hillforts against burgi |
| Empire / Sturgia | 4 legs, 19 road crossings | the northern march: towers, pogosts, beacon line |
| Aserai / Southern Empire | 4 | desert frontier: ribats, qusur, wells |
| Khuzait / Nord, Khuzait / Empire, Khuzait / Sturgia | 3 + 3 + 1 | the steppe edge: yam posts, ovoo, watchtowers against raiders |
| Vlandia / Western Empire | 3 | |
| Sturgia / Nord, Sturgia / Battania | 1 + 2 | |

**Other siting data:**
- **Crossings.** The 49 native bridge sites, which the roads design uses. Today's fragmentary roads cross campaign
  river faces 93 times: 66 in the Empire, 11 Vlandia, 7 Battania, 4 Sturgia, 4 Khuzait, 1 Aserai.
  - Rivers have no water in the world yet (ROADS_DESIGN decision 1). Until they do, **watermills, fish weirs,
    crannogs and ferry landings wait**. Mills are windmills or animal mills.
- **Passes.** 12 road summits on today's roads rise more than 40 m above both ends: Battania 2 (the highest, +117 m at
  21.6k, 24.5k), Empire 4, Aserai 4, Sturgia 2.
  - The roads design's T5 tier (≥ 20 % of a link near Mountain faces and steep) is the authoritative pass list. Its
    cols get a pass tower, plus a pilgrim hostel or kleisoura fort where the pass is on a trunk road.
  - The world's relief is mild: land 28-244 m.
- **Hilltops.** 159 have ≥ 30 m prominence within a ~2.3 km window; 40 of them lie within 1.5 km of a kingdom border.
  These are the beacon and tower candidates.
- **Coast.** About 270 km of coastline and 117 settlements with ports.
- **Hideouts.** The 99 hideouts sit a median 840 m from a road (p10 170 m) and 710 m from a settlement (p10 410 m), on
  Plain 40, Forest 27, Desert 17 and Steppe 15.
- **Village production.** This drives the working sites:

  | village type | count |
  |---|---|
  | wheat | 59 |
  | fisherman | 23 |
  | cattle | 17 |
  | lumberjack | 17 |
  | sheep | 17 |
  | clay | 17 |
  | vineyard | 16 |
  | flax | 14 |
  | salt | 12 |
  | iron | 12 |
  | swine | 12 |
  | olive | 12 |
  | silk | 9 |
  | trapper | 9 |
  | date | 8 |
  | silver | 7 |
  | whaler | 7 |
  | walrus | 6 |
  | horse ranches | 33 |

Candidate spots are written out to scratchpad `wild/`:
- `candidate_spots.tsv`: crossings, mountain stretches and border crossings on roads;
- `passes.tsv`;
- `border_hilltops.tsv`.

### 3.2 Feature list per culture
Counts are for "medium" density (decision 1). Cultural variants share siting rules; only the look and the name change.

| feature | Empire | Vlandia | Battania | Sturgia | Nord | Aserai | Khuzait | count | siting rule |
|---|---|---|---|---|---|---|---|---|---|
| **Inn / way station** (large) | mansio / pandocheion: walled yard, stable, bath house | coaching inn; monastery guesthouse | hall-inn by a ford | posting house at a pogost | tavern hall at a landing | caravanserai / khan | yam station: post house and horse lines | 60-70 | on the road graph's `waystation` nodes: one per trunk stretch of over ~3 km between fortifications, at a bridge site or pass if there is one, else the midpoint; ≥ 700 m from any settlement |
| **Relay post / alehouse** (medium) | mutatio (stable, trough) | alestake alehouse | — | — | — | well station / rest stop | minor yam (horses, felt tent) | ~40 | half-stages on long legs (over 3.5 km) and main roads without an inn |
| **Trading post** (large) | border customs post | fairground | — | pogost with tribute store | beach market / portage | oasis market | steppe market with yurts | 15-20 | cross-culture border legs (Khuzait/Empire, Aserai/Empire, Sturgia/Nord), river mouths, portages (where a river road meets the coast), oases |
| **Fort** (large, garrisoned) | burgus fort / kleisoura | motte-and-bailey | hillfort | log-walled pogost fort | ring fort / longphort | ribat | — (steppe uses mobile camps) | 20-25 | one per frontier crossing on a main road or per pass; ≥ 1.2 km from a castle |
| **Watchtower** (medium) | burgus (stone) | timber tower on a mound | stone tower on a crag (broch-like) | timber tower | timber tower by the shore | ribat signal tower | wooden lookout | 100-130 (including the roads design's ~40 pass and border towers) | frontier lines every 1.5-3 km; coast near ports every ~2-3 km (Nord, Sturgia, Empire); each pass; in line of sight of the next tower or beacon |
| **Beacon** (small, on a hill) | fire tower (Leo's chain) | — | hill fire | — | varða: pyre + guard hut | tower fire | — | 40-60 | hilltops chaining each frontier tower back to its castle, 1.5-3 km hops |
| **Campground** (fixed, often empty) | aplekton by the walls | muster field | — | — | longphort beach | caravan halt | ordo ground | ~130 | one outside each town and castle (army gathering) plus crossroads; flat, dry, by water, off the road |
| **Mill** (medium) | watermill | watermill; windmill on ridges | watermill | windmill | — | animal mill (`bd_stone_mill`) | — | 80-100 | wheat and flax villages, within 600 m. Windmills on ridges and animal mills now; watermills on river faces once rivers have water (ROADS_DESIGN decision 1) |
| **Working site** (medium) | quarry, olive press, vineyard huts | charcoal, logging | logging, peat | logging, charcoal, tar | fish drying, whaling | salt pans, date groves | horse herders' camp | ~120 | per village type: lumberjack → logging (+ charcoal in forest); iron, silver, clay → mine or quarry with spoil heap; salt → salt works; sheep, cattle → fold or shieling; trapper → hunters' camp; fisherman, whaler, walrus → fish huts and racks on the shore |
| **Shieling / herders' camp** (small) | — | — | booley huts | — | seter | Bedouin tents | yurts with herds | ~40 | uplands and steppe 0.8-2 km from sheep, cattle and horse villages |
| **Hunting lodge** (medium) | — | royal forest lodge | — | boyar's lodge | — | — | — | 15-20 | big forest blocks (map tree raster) within 2 km of a castle or town |
| **Hill landmark** (small, off the road) | old shrine, tomb | — | standing stone, holy well | wooden idol | rune stone | — | ovoo on hilltops; kurgan with balbals | ~100 | hilltops and springs away from roads. On-road shrines, crosses, cairns, milestones and wells are road dressing (ROADS_DESIGN 6: ~120 shrines, ~250 cairns, ~130 milestones, ~60 wells) |
| **Hermitage / pilgrim hostel** (medium) | xenodocheion, monastery cell | hermitage | island cell | skete | — | zawiya | — | 15-20 | remote land over 1.5 km from any settlement (150 km² of it); hostels at the 12 passes |
| **Ruin** (medium) | old imperial fort, villa, aqueduct stretch | burnt motte | broch, abandoned rath | burnt stockade | — | abandoned qasr | kurgan with balbals | 50-70 | all cultures, more inside today's Empire frontiers and on old frontier lines; on hills and at old crossings; not on today's roads (except milestones) |
| **Toll point** (on a road object) | customs post at a border bridge or pass | toll bridge | — | toll at a portage or bridge | — | toll at a well or pass | — | ~25 | the roads design builds the bridges (49 sites); this design adds a barrier, a hut and a guard where a bridge or pass is within ~1 km of a fort or castle, or on a border crossing |

Bandit hideouts (99) are a separate plan (Phase 4 "Hideouts as walk-in raids"). This design only adds:
- abandoned camp remains at hideout spots that are not infested;
- that a hideout spot stays ≥ 500 m from any wilderness feature.

### 3.3 Siting algorithm (builder, `tools/world/wilderness.py`, new)
Inputs:
- settlements (position, culture, kingdom, outer radius, village type);
- the heights grid;
- campaign terrain types;
- the map tree raster (`native_ground`);
- roads and crossings from the roads session;
- hideouts;
- coast.

Steps, in order, each with a fixed seed so rebuilds are stable:
1. **Road graph.** `native_road_graph_<scene>.tsv` and `native_road_nodes_<scene>.tsv` from `roads.py` v2: segments
   with tier, culture and flags (bridge, pass, braid), and nodes (gate, junction, bridge, port, waystation). Trunk
   stretches are merged between fortification gates, each marked if it crosses a kingdom border.
2. **Inns and relay posts** on `waystation` nodes, or new nodes the roads builder adds on request: one per trunk
   stretch over ~3 km, plus relay posts on stretches over ~5 km. Score: bridge site (+3), pass col (+2), border (+2),
   flatness. At least 700 m from a settlement's outer radius, on the road's verge (the yard opens onto the road).
3. **Forts and trading posts**: frontier legs and passes; one per frontier crossing cluster (crossings within 2 km
   merge).
4. **Towers and beacons**: frontier and coast polylines are sampled every 1.5-3 km. Each sample snaps to the highest
   point within 400 m, then is checked for line of sight to the previous one on the heights grid (target height
   10-15 m). Beacons then chain each frontier tower to its owning castle over hilltops (Dijkstra over hilltops with
   hops ≤ 3 km).
5. **Village satellites** (mills, working sites, shielings): placed per village by type, 300-900 m out, towards water,
   forest or slope as the type asks, outside the village's outer radius.
6. **Hill landmarks**: hilltops and springs away from roads (on-road shrines, cairns and milestones are the roads
   design's).
7. **Ruins and hermitages**: remote land, hills, old frontier lines.
8. **Global checks**:
   - minimum distances: large features 1 km apart; road-dressing props (`native_road_props`) count as obstacles;
   - none on sea, river or forest-interior faces unless the kind asks for it. Mountain faces are allowed only for
    towers, beacons and ruins: they are walkable hills in the world, but campaign parties never go there, so garrisons
    and camps must not;
  - none within 30 m of a road's carriageway, except roadside kinds (inn yards, toll points);
   - slope under the footprint ≤ 12°;
   - no overlap with hideout spots, settlement outer radii, battle-tile props or other features.

Output: `native_wild_<world>.tsv`, one row per feature: id, kind, culture, owner settlement (nearest castle or town of
the kingdom, for ownership in section 5), template, frame, footprint radius and flags. The props and navmesh are baked
and streamed like a settlement's (section 6).

---

## 4. Native assets

Paths are under `Modules\`. Bracketed numbers count how many vanilla scenes use a prefab. Prefab files are mostly
`Native\Prefabs\archhitecture_<culture>.xml` (TaleWorlds' spelling), `lighting.xml`, `props_particles.xml`,
`props_archhitectural.xml`, `building_details.xml` and `siege_barricades.xml`. Nord files are
`NavalDLC\Prefabs\architecture_nord.xml` and `nord_village_houses.xml`; market sets are in
`SandBox\Prefabs\merchant_sets.xml`.

**Two ways to build a feature:**
- **Cut-outs from native scenes** (preferred, "faithful native"). The settlement pipeline already harvests a scene's
  props, ground and authored navmesh and clips them to a footprint. The same code clips a region of any vanilla scene:
  - a farmstead or mill from a village scene;
  - a camp from `bandit_forest_sv`;
  - the Aserai villa from `villa_singular_c`;
  - the palisaded war camp from `naval_storyline_act_3_quest_5`;
  - a ruined keep from `battle_terrain_biome_034`.

  The artists' composition and navmesh come with it.
- **Kitbash templates** for what no scene holds (watchtowers, beacons, shrines, milestones). These are small XML
  assemblies of native prefabs in the repo (`tools/world/wild_templates/`). They get collision and a navmesh hole cut
  under walls, plus a small authored navmesh where walkable (tower stairs are not walkable: decor).

### 4.1 By feature

| feature | native prefabs | scene cut-out sources | gap |
|---|---|---|---|
| **Camps** | tents by culture: Vlandia/Empire `tent_vlandia_a/b/c` [80-109]; Aserai `tent_aserai_a-d` [43-52]; Battania `tents_pict_a-e`; Sturgia `sturgia_village_tent_a/b`, `village_tent_c/d/e` [53-60]; Khuzait `khuzait_tent_a/b` [25-28] (round, probably yurts; check in game); fires `burning_campfire` [132], `burning_campfire_big` [118], `fire_stones_bonfire`, `fire_stones_<culture>`; bedding `bed_convolute_a-i`, `bed_ground_*`, `mat_fur_*`; cooking `cooking_pot`, `kitchen_cauldron`, `bd_roasting_spit_a/b`; `weapon_rack_<culture>_a`, `spear_rack`, `arrow_barrel`; banners `flag_pole_big_sergeant_A-F`, `bd_banner_b`; carts `bd_cart_a-c`, `bd_hay_cart_*`; `bd_trough_a`; goods `bd_barrel_a`, `bd_sack_*`, `crate_*`; ready assemblies `caravan_scattered_goods_prop` (22 x 12 m), `villager_scattered_goods_prop` | town and castle siege levels (the besieger camp is tents + `burning_campfire_big` + sack heaps + broken carts, no prefab of its own); `bandit_forest_sv` (165 m camp); `naval_storyline_act_3_quest_5` (palisade + 50 tents); StoryMode `training_field` | Nord campaign tents (only cargo tents); picket lines / hitching rails (fences stand in) |
| **Forts** | palisade `sturgia_castle_log_a/b`, stakes `battania_castle_keep_wood_stake_a-e`, plank walls `castle_plank_wall_a-c`; stone `<culture>_castle_tower_round_a_l1-3` (~14 m), `<culture>_castle_gatehouse_a_l1-3` (~23 x 14 m), `<culture>_castle_wall_*`; `empire_tower_a`, `empire_tower_large_a`; `battania_stonewall_part_a-n`; barricades `siege_barricade_*` | smallest castles `nord_castle_b` (57 x 88 m), `khuzait_castle_siege_001`, `vlandia_castle_a`; `naval_storyline_act_3_quest_5` (log fort) | motte earthwork (terrain stamp + palisade kitbash); Trelleborg ring rampart (terrain stamp) |
| **Watchtowers** | stone: `<culture>_castle_tower_round_a_l1`, `empire_tower_a`; timber: kitbash from `wooden_platform_a/b/c`, `*_plank_f_column`, `wooden_platform_ladder_a`, `wooden_platform_fence_*`, `castle_scaffold_*`, `nord_house_platform_*` | `river_bt_nord_01_4x4km` (ruined castle tower) | **no standalone timber watchtower** (kitbash) |
| **Beacons and signal fires** | `outdoor_fire_large` (sparks, fire and smoke; unused), `light_house_flame`, `nord_fire_stand` [9], `burning_campfire_big`; distant smoke `battleground_smoke_big/_mid/_far` [36-40], `battleground_fire_smoke_vertical`; particles `outdoor_smoke_large`, `psys_flue_smoke_tall`, `psys_blaze_vertical_1` (`Native\ModuleData\particle_systems*.xml`) | — | fire basket on a pole; log-cone pyre (kitbash from `log_pine_*` + `bd_wood_heap_*`) |
| **Inns, taverns** | `nord_tavern_set_a` (NavalDLC, 21 x 29 m, 668 parts, unused); Aserai caravanserai kit `module_aserai_caravanserai_*`; tavern markers `sign_tavern` [60] + `_barrier_passage_tavern` (the door that leads to an interior); rural houses `empire_village_house_a-d`, `european_village_house_a-f`, `aserai_village_house_a-c`, `pict_houses_b-m`, `sturgia_village_house_a-g`, `khuzait_village_house_*`, `nord_village_house_a-d`, `hut_a-d`; barns `*_village_barn_*`, `battania_barn_a` (29 x 15 m) | StoryMode `villa_singular_c` (Aserai walled villa = caravanserai); the tavern *interiors* are the 8 culture tavern scenes the interiors pockets already stream | a culture-specific "coaching inn" exterior for Empire, Vlandia, Battania, Sturgia and Khuzait (use a large village house + barn + `sign_tavern` + yard fence) |
| **Trading posts** | `merchant_stand_market` (6.4 x 7.3 m), `merchant_stand_pottery/_weapon/_mix/_armor`, `merchant_stand_armorer`; awnings `awning_*`, `arab_awning_*`, `roman_awning_a`, `khuzait_grandbazaar_awning_a`, `empire_street_tent_01-06`, `aserai_street_tent_a`, `battania_street_tent_a`; goods `shop_prop_merchant*` (~140), `merchandise_*`, `market_*` | town market squares (cut-outs of a market corner) | — |
| **Mills** | `sturgia_windmill_a` + `sturgia_windmill_fan_a_open`; `battania_windmill`; `battania_watermill` (unused, with a rotating `WindMill` script and splash particles), `battania_watermill_base/_mill`; `bd_stone_mill` (Aserai) | Battania and Sturgia village scenes | **watermills for Empire and Vlandia** (Battania's stands in); Vlandian post windmill |
| **Working sites** | quarry `stone_pile_a-k`, `stone_pile_desert_*`, `nord_rock_pile_*`, `bd_pickaxe_*`; logging `bd_log_and_axe`, `bd_wood_heap_a-f`, `log_pine_*`, `log_beech_*`, `battania_storage_wood_*`, `lumberjack_axe`, spawn `sp_npc_villager_lumberjack`; smithing `blacksmith_props`, `bd_smithy_anvil`; fishing `hut_c_fishing`, `hut_b_fishing`, `fishnet_a-e`, `port_a/b`, `fish_smoker_a`, `fishing_boat`; wells `bd_waterwell_a/b`, `arabian_waterwell_a`; pens from `barn_fence_*`, `fence_*`; animals from `sp_sheep`, `sp_cow`, `sp_chicken` | village scenes of the matching type; `forest_hideout_004_sv` (timber stilts, watermill base) | **mine entrance** (cave rock kits may serve), **charcoal clamp**, **beehives**, **salt pans** (only `merchandise_salt`) |
| **Shrines, landmarks** | `empire_house_shrine_a` [29] (the only shrine), `empire_obelisk_a/b` (milestone stand-in), `empire_column_a-d`, `empire_statue_*`; Battania `bd_battania_landmark_statue_a/b` (+ moss / foundation variants), `battania_stone_a/b/c` (standing stones?); `bd_sturgia_statue` (idol, indoor), `nord_statue_a`; `gallows` | — | **wayside cross, chapel, mosque or zawiya, Norse or Slavic idol, rune stone, ovoo, Roman milestone**: custom art, or kitbash (stone piles + `flagpole_a` for ovoo; obelisk for a milestone) |
| **Ruins** | `ruinous_castle_tower_a`, `_gate_house_a`, `_building_a`, `_wall_a/b/c`, `_small_wall_a/b`, `_floor_a-d`, `_stone_heap_a/b`; Battania `ruinous_battania_castle_*`; `european_castle_wall_a_damaged_heap_*`, `european_castle_bridge_a_destroyed`; burnt houses `pict_houses_b/e/m_burned`; `debris_<culture>_l*` | `battania_town_c` (360 ruin pieces), `battle_terrain_biome_034` (Empire keep ruins), `_092` (walls, broken bridge), `_114` (Khuzait wall ruins), `desert_hideout_004`; the `*_raid` / `*_navalraid` village variants (burnt villages) | kurgans and balbals (terrain mound + stones) |
| **Bridges, fords** | `stone_bridge`, `stone_bridge_wide` (+ `_extension`, `_end`), `stone_bridge_battania`, `emp_bridge_g`, `empire_bridge_a/b/c_part_*`; `bd_village_bridge` (timber) [31]; `port_a/b` jetties | — | ferry raft and rope, toll booth or barrier (kitbash from fences and a hut) |

### 4.2 Custom art: what it would buy
The native set builds **every feature type** at an acceptable level with kitbashing, except the religious markers.
Custom meshes would add the most at these, in order:
1. wayside cross and small chapel (Vlandia), Orthodox roadside chapel (Sturgia), roadside zawiya or domed tomb
   (Aserai);
2. timber watchtower and beacon basket (all cultures; kitbash first);
3. ovoo, rune stone, Roman milestone;
4. a watermill for Empire and Vlandia;
5. charcoal clamp, beehives, mine mouth.

Decision 6 asks whether custom art is in scope at all.

---

## 5. Living vs static: what drives each feature

From the decompiled v1.5.5 campaign code. Paths are under `decomp155\` in session 179718f5's scratchpad:
`TWCS\` is TaleWorlds.CampaignSystem and `SB\` is SandBox.

**Three facts shape everything:**
1. **No party ever camps or stops for the night natively.**
   - Night only slows land parties by 25 % (`DefaultPartySpeedCalculatingModel`).
   - Parties stand still in the field only through `AiBehavior.Hold`, `PatrolAroundPoint`, an army gathering or a
     siege.
   - Caravans stop only in towns, for ~3 hours (`CaravansCampaignBehavior.HourlyTickParty`).
2. **A mod-added Settlement is invisible to the AI.**
   - `Settlement.OwnerClan` only resolves for Town, Village and Hideout.
   - `AiVisitSettlementBehavior` and every military target need a fortification or village.
   - A `CustomSettlementComponent` settlement (the way `retirement_retreat` is made) has no owner and is never visited,
     raided or besieged.
   - Adding any Settlement to a running save needs the PlayerSettlement mod's trick: load the XML under a switched
     loading type, then force a save and reload so `Campaign._towns/_castles` and the locators rebuild.
3. **Tavern and trade logic is reachable without a Settlement.**
   - Tavern staff come from `Culture.Tavernkeeper/TavernWench/Musician/RansomBroker`. The private `Create*`
     factories in `SB\...\TavernEmployeesCampaignBehavior.cs` are ~6 lines each.
   - Trade opens with any roster: `InventoryScreenHelper.OpenScreenAsTrade(ItemRoster, SettlementComponent)`, priced
     from the nearest town's `MarketData` when the player is in no settlement.

### 5.1 Static, built in (world builder)
Towers, forts, inns, trading posts, mills, working sites, shrines, ruins, bridges and campgrounds are all **world-only
objects**: rows in `native_wild_<world>.tsv` with an **owner settlement**.
- Forts, towers, beacons and tolls are owned by the nearest castle or town of the same kingdom.
- Inns and trading posts by the nearest town.
- Working sites and mills by their village.

They follow the owner at runtime: banner, culture of the cast, owner clan. When the owner changes hands, so do they.
None is a campaign Settlement.

### 5.2 Driven by campaign state

| feature | campaign state that drives it | object | new save data |
|---|---|---|---|
| **Army camp** | `Kingdom.Armies`; `Army.IsWaitingForArmyMembers()`; leader `DefaultBehavior == Hold` near `Army.AiBehaviorObject`. The AI parks the leader 0.1-0.2 x the average town distance from the gate, then 3-6 map units (150-300 m) round it (`Army.MoveLeaderToGatheringLocationIfNeeded`). It waits up to 3 campaign days (~2.3 real hours) for 90 % of its strength. Events `ArmyCreated`, `ArmyGathered`, `ArmyDispersed` | tents pitched at the gathering settlement's **campground**, which the builder puts exactly where the AI parks: 150-400 m outside each town and castle gate | none: derived each poll |
| **Lord's halt** | party `!IsMoving && CurrentSettlement == null && MapEvent == null` with `DefaultBehavior` `Hold` / `PatrolAroundPoint` / `DefendSettlement`, standing still for over ~1 campaign hour | a *bivouac* (fires, bedrolls, banner; no tents, nothing to bump into) wherever it stands; full tents if it stands on a campground | none |
| **Siege camp** | `SiegeEvent.BesiegerCamp` | Phase 2 siege layers (the scene's own besieger camp) | none |
| **Caravan night camp** | nothing native (decision 4). Option: a `CaravanNightHalt` behaviour holds caravans (`SetMoveModeHold`) at night at the next inn or caravanserai on their way | caravan tents at the inn yard | none (derived from the clock) |
| **Refugee camp** | `CampaignEvents.VillageLooted` / `VillageBecomeNormal`; `Village.VillageState == Looted` lasts ~8-17 campaign days (`VillageHealCampaignBehavior`), i.e. 6-13 real hours; `Village.Bound` | villagers walk (cosmetic agents) from the looted village to the bound castle or town and camp on its campground; the looted village can show its native `*_raid` / `*_navalraid` scene variant | none: rebuilt from village states on load |
| **Fair** | `TournamentStarted` / `TournamentFinished` / `TournamentCancelled`; `Town.HasTournament` (a tournament lasts up to 15 days, ending early from day 10) | stalls, tents and crowd on the town's campground; a trading post (5.4) on the town's market | none: rebuilt from `Town.HasTournament` |
| **Bandit camp** | `Hideout.IsInfested` (≥ 2 bandit parties inside), `OnHideoutSpotted`, `OnHideoutDeactivated` | the hideout camp (Phase 4 plan); an empty hideout spot shows abandoned remains | none |
| **Working site / mill life** | owning village's `VillageState` and the clock | villagers working by day (`sp_npc_villager_lumberjack` and similar); abandoned and smokeless while the village is Looted | none |

### 5.3 Inns
- **The native constraint.** Location templates give `tavern` to towns only (`location_complex_templates.xml`), and
  `TavernEmployeesCampaignBehavior` returns unless `settlement.IsTown && location == "tavern"`.
- **A world-only inn with its own cast, using the owner town's data** (recommended):
  - **Cast:** keeper, maid, musician and ransom broker made from the owner town's culture characters, with native
    occupations, at the inn's interior spots. Their native entry lines check only the occupation, so the dialogue
    works.
  - **What breaks without `Settlement.CurrentSettlement`:** ~6 conditions that read
    `CurrentSettlement.OwnerClan` / `.Culture`:
    - clan info;
    - ransom broker start;
    - the maid's food offer;
    - `FindCompanionWithType`;
    - the keeper's quest list (`GetIssuesInSettlement`).

    A Harmony prefix gives each the inn's owner town as the context, through one helper.
  - **Mercenaries:** `RecruitmentCampaignBehavior` needs `PlayerEncounter.EncounterSettlement.IsTown`. Add one inn
    dialogue line that uses `GetMercenaryData(ownerTown)` (public), so the inn is the town's hiring hall and shares its
    pool.
  - **Wanderers:** a small `SyncData` map moves 0-1 of the owner town's wanderers to the inn (they otherwise stand in
    the town's tavern). This is decision 9.
  - **News:** there is no native "what's the news" line. Build one from `Campaign.Current.LogEntryHistory` (wars,
    battles, raids, deaths) and `TradeRumorsCampaignBehavior` (prices in nearby towns). Real inns were exactly where
    such news travelled.
  - **Rest:** the existing `cwe_camp` wait (a day in 20 s) with the inn's bonus.
    - Natively only a fortification heals faster: +10 troops / +8 heroes a day (`DefaultPartyHealingModel`).
    - So use a `PartyHealingModel` wrapper that adds the same while resting in an inn.
    - A round of drinks gives `RecentEventsMorale += 2`, as the town tavern does.
- **Rejected: borrowing the full town visit** (`SettlementPresence` with the owner town while in the inn). It would
  make every native line work unmodified, but:
  - the campaign would count the player as inside a town 2-3 km away (trapped as a defender if it is besieged);
  - the town's tavern cast would appear in two places.

### 5.4 Trading posts
- **Recommended: `OpenScreenAsTrade(roster, ownerTown.Town)` on a *view* of the owner town's market.**
  - The gold is the town's, and every trade writes back to the town's roster. The post is the town's branch office: no
    save data, no parallel economy.
  - A culture filter makes each post feel distinct: furs, fish and walrus ivory at Nord beach markets; horses and
    hides at Khuzait steppe markets; salt, dates and spice at Aserai oasis markets.
  - A border post between two kingdoms can price from the cheaper of the two neighbouring towns.
- **Alternative: a stationary trader party.**
  - Made with `CustomPartyComponent.CreateCustomPartyWithPartyTemplate`, held with `SetMoveModeHold` and
    `Ai.SetDoNotMakeNewDecisions(true)`.
  - It has its own `ItemRoster` and `PartyTradeGold`, and caravan trade (`OpenTradeWithCaravanOrAlleyParty`) works on
    any MobileParty. It is saved natively.
  - Its stock must be refilled by our own code.
- **Village trade at working sites** (optional): mines, mills and fish huts can open the owning village's own market,
  `OpenScreenAsTrade(village.ItemRoster, village)`, which is what the native village "Buy products" option does.

### 5.5 Forts, towers and tolls
- **Not real Settlements.** As a custom component the AI ignores them anyway, and as a castle-type Town they would be
  full castles with economy, siege data, a save/reload to add, and a settlement list the campaign was never balanced
  for.
- **Ownership:** the owner castle's `OwnerClan` / `MapFaction` (banners, hostility). It changes when the castle
  changes hands.
- **Garrison:**
  - **Towers**: 2-4 watchmen shown from the castle garrison's troop types (cosmetic, no save).
  - **Forts**: a real held party, so it fights as a normal encounter in an in-place battle and is saved natively.
    Created with `CustomPartyComponent.CreateCustomPartyWithTroopRoster(pos, roster, homeSettlement: castle, ...,
    owner: castle.Owner)`, kept with `SetMoveModeHold()` and `Ai.SetDoNotMakeNewDecisions(true)`. Its men are drawn
    from the castle's `GarrisonParty` at creation and topped up from it weekly.
  - Alternative: a count slice of the castle garrison (no party), with a `SyncData` dictionary.
- **Patrols:** base game `PatrolPartyComponent.CreatePatrolParty` allows one land patrol per settlement, and only for
  towns with a Guard House. Fort patrols are better as a second held `CustomPartyComponent` party walking the tower
  line (`SetMovePatrolAroundPoint` on the fort).
- **Capture:**
  - Defeating a fort's party leaves the fort burnt and empty (ruin props) for N days, or until the owner castle
    changes hands.
  - The owner kingdom then re-garrisons it.
  - The fort is never a separate prize, unless decision 3 says otherwise.
- **Tolls:** `Town.TradeTaxAccumulated` is the native hook, paid out daily as tariff income
  (`DefaultClanFinanceModel.CalculateTownIncomeFromTariffs`). Native precedents are the Tollgates perk and the
  Road Tolls policy.
  - The player pays at the barrier: `GiveGoldAction` plus `ownerTown.TradeTaxAccumulated += amount`. Refusing means
    fighting the gate guard, or a crime rating hit.
  - AI caravans passing within the gate radius (`HourlyTickPartyEvent`) pay from `PartyTradeGold` (decision 5).
  - Save data: a "last tolled" map so a party pays once per passage.

### 5.6 Signal fires
- Native threat data is not enough: `Settlement.NearbyLandThreatIntensity` **excludes parties in an army**, and
  `LastAttackerParty` is only set once a fight or siege starts.
- So an hourly scan:
  - loop `Kingdom.All` → `Armies` (few objects), at war with the fort's faction (`MapFaction.IsAtWarWith`), within
    ~2-3 km of a frontier tower;
  - for large lone lords, `MobileParty.StartFindingLocatablesAroundPosition(towerPos, r)` / `FindNextLocatable` (a grid
    search; r = 40 map units = 2 km).
- **Fire state** is derived each scan (no save):
  - the first tower lights;
  - each hop along the beacon chain lights after a short delay (30-60 real seconds, visible from the next hill);
  - the chain ends at the owner castle;
  - fires go out a campaign day after the threat leaves.
- **Effect:** a notice to the player if they are in or near the owner kingdom. A gameplay effect (garrison stands to,
  villagers flee early, nearby lords react) is decision 7.

### 5.7 Ruins
Static. Two uses:
- **Loot:** an interaction on a cache gives a small random roster, once per N days per ruin (save data: a cooldown
  map).
- **Quests:** no native issue targets a ruin. Native wild-place quests use hideouts or spawned parties. A ruin quest
  is a mod quest (a `QuestBase` with a trackable marker party at the ruin), so it is new campaign data (decision 10).

### 5.8 New save data, in total
One campaign behaviour, `WildernessBehavior` (`SyncData`):
- fort parties' ids and burnt-until times;
- the toll "last paid" map;
- wanderers at inns;
- ruin loot cooldowns;
- later, mod quests.

Feature ids come from the builder and must stay stable across rebuilds. The siting uses fixed seeds, and a rebuild
keeps the ids of features that did not move.

Everything else (camps, fairs, refugees, beacons, bandit camps, site life) is derived from campaign state each poll and
rebuilt on load.

---

## 6. Performance and memory budget

**Where we stand.**
- cwe_naval_full peaks at 16.9-18.1 GB private and ~12.4 GB working set.
- The laptop leaves the game ~17 GB of RAM, because background use is 13-15 GB.
- A 20-minute soak drifts +0.6 GB from settlement streaming.
- So the wilderness gets little headroom: a **target of +0.3 GB, ceiling +0.5 GB private**, both resident and streamed
  near the player.

**Measured unit costs:**

| item | cost | source |
|---|---|---|
| an agent | 0.35-0.42 MB private | NATIVE_FINDINGS, 10k-agent runs |
| baked navmesh | ~0.42 KB a face (3.55M faces = +1.5 GB) | whole-map findings |
| runtime navmesh attach | 150-400 ms per call on the whole map; import ~1 s | whole-map findings: **must be baked at build time** |
| `SetAbilityOfFacesWithId` | walks all 3.5M faces: 20-40 ms a call | gate commit d964e09 |
| an interior (tavern, hall, dungeon) | a town's three: 38-65 MB | interiors reruns |
| prop rows | 766k rows parse to ~0.6 GB, so they are read per settlement and dropped on unload | NativeSettlementLoader |
| settlement props | median 1,231 entities (min 464, max 7,543) | native_props tsv |
| draw list | 131,072 items, hence settlements drawn within 1.8 km only | NativeSettlementLoader |
| streaming | 4 ms a frame, ≤ 3 piece removals a frame, in at 2.5 km, out at 3.2 km | NativeSettlementLoader |
| an agent spawned off the navmesh | whole-world nearest-face search (~26 s) | whole-map findings |

**What the player has around them today.**
- 440 settlements on 1,434 km² is 0.31 per km².
- A 2.5 km circle (19.6 km²) holds ~6 settlements and ~7,000-9,000 props.
- Wilderness content should stay **within ~15-20 % of that: ≤ ~1,400 entities in the circle**.

**Density per km² and size classes:**

| class | examples | entities each | navmesh | map count (medium) | per km² of land | in a 2.5 km circle | entities in circle |
|---|---|---|---|---|---|---|---|
| small | hill landmark, beacon pyre, shieling, toll point | 1-20 | none (collision only; off the path) | ~215 | 0.15 | ~3 | ~40 |
| medium | tower, relay post, mill, working site, ruin, hermitage, lodge | 30-150 (~70 average) | holes cut into the ground navmesh; ≤ 300 faces of their own | ~460 | 0.32 | ~6 | ~440 |
| large | inn, caravanserai, trading post, fort | 200-600 | authored or clipped, 2-8k faces | ~105 | 0.07 | ~1.4 | ~570 |
| campground | outside each town and castle, crossroads | 0 while empty | the ground navmesh, re-id'd: one face id for the tent slots | ~130 | 0.09 | ~2 | 0 |
| dynamic camp | army, lord, caravan, refugee, fair | 50-300 (tent cap) | none new: a campground toggles its face id | 1-3 near the player | — | 1-2 | ~300 |
| **total** | | | | **~780 + 130 grounds** | **0.55** | | **~1,350** |

On top of the roads design's own cap: ≤ 250 live road props and ≤ 6,000 live road meshes within 600 m (ROADS_DESIGN
8). Together they stay under ~20 % of what the settlements around the player already draw.

**Memory estimate:**
- **Baked navmesh**: ~105 large x ~4k faces + ~460 x ~200 ≈ 0.5M faces ≈ **+0.2 GB resident**. This is the largest
  fixed cost.
  - Keep large features ≤ ~120 map-wide, or simplify their navmesh. Large features have no inner floors: interiors are
    pockets.
- **Streamed entities**: ~1,400 near the player at ~10-15 KB each (the interiors' figure, unique meshes included) ≈
  **15-20 MB**.
  - Meshes are mostly the village, castle and camp prefabs the neighbouring settlements already load.
  - Custom art adds ~5-20 MB of textures per asset family, only while near.
- **Prop rows**: ~75k rows map-wide (+10 % over settlements), read per feature and dropped on unload, like settlements.
- **Agents**:
  - inn 6-15;
  - trading post 4-8;
  - fort 10-30 (the garrison shown);
  - tower 2-4;
  - working sites 1-4.

  Cap wilderness NPCs at ~60 within 500 m: ~25 MB. Camps use the parties' own men (turn 3c's real-size budget), not
  new agents.
- **Landmarks seen from afar**: towers and lit beacons need far stand-ins, as settlements have (`Far` map models).
  - ~170 resident low-poly entities map-wide, a few MB.
  - A beacon's fire and smoke column is a particle system shown within ~3 km, and only while lit.
- **Flora**: footprints are painted as base / road ground at build, so no grass grows through floors and the near
  tier needs no change.
  - Dynamic camps only go on campgrounds, which are pre-painted (trampled earth). This avoids grass through tents,
    which nothing at runtime could clear.

**Total: +0.25-0.3 GB at medium density.**
- "Rich" density (1.5x small and medium, the same large count) adds ~+0.03 GB and ~+400 entities near the player.
- More large features cost the most, through navmesh.

**Frame time.**
- Streaming a feature is a settlement piece of 10-50 entities: the same 4 ms budget, nearest first. Settlements keep
  priority.
- A dynamic camp's pitch or strike is spread over frames (≤ 50 entities a frame, deferred physics as settlements do).
- Its one `SetAbilityOfFacesWithId` call (20-40 ms) is made when the player is over 600 m away, or at a natural pause.

---

## 7. Phased plan

Effort is in session-days of Claude work, plus the in-game test hours that queue for the one game. "World builder" is
the ground session's line of work (offline Python, a world rebuild of ~45-60 min, then streaming tests).
"Gameplay" is a `src/Gameplay/<Feature>` session with Harmony and play tests.

### Phase A: static scenery (world builder), ~4-6 days
- `wilderness.py`: siting (section 3.3), deterministic, with an offline gate.
  - The gate reports counts per kind and culture, spacing, slope, overlaps, and distance to roads and settlements.
  - It writes a preview PNG over the map.
- Template kit: kitbash XMLs (towers, beacons, hill landmarks, mills, working sites, ruins, relay posts, toll points)
  and the cut-out harvester for scene regions. Cut-outs reuse `settlements.py`'s footprint code with a centre and
  radius instead of a whole scene.
- Bake:
  - props into the stream packs as pseudo-settlements (`wild_<n>`);
  - navmesh holes and small navmeshes into the world navmesh;
  - ground paint under each footprint;
  - terrain levelled for pads (≤ 1 m cut, like roads);
  - far stand-ins for towers.
- Runtime: `NativeSettlementLoader` already streams any id in the stream tsv. Wild ids need no visit
  (`SettlementPresence` skips them).
- Test:
  - a ride soak over 30 km past ~40 features: frame spikes, memory drift, stream budget;
  - screenshots per culture;
  - navmesh checks: agents walk round towers and mills, and none spawn off the navmesh.
- Best done in the **same rebuild as the roads**, because roadside features need the road network. Or right after it.
- **Done when** the soak shows ≤ +0.3 GB, no frame over 100 ms from features, and the gate passes.

### Phase B: inns and trading posts (builder ~2 days, gameplay ~5 days)
- **Builder**:
  - inn and trading-post templates per culture, with a yard navmesh, a `_barrier_passage_tavern` door row and spawn
    spots (`sp_tavern_*`, `npc_common`, merchant spots);
  - inn interiors map to the culture's tavern interior scene in the interiors manifest (`L` rows for `wild_<n>`).
- **Gameplay** (the interiors session knows pockets, doors and the cast):
  - `WildPlaces`: a registry of features with their owner settlement.
  - Inn visit (section 5): the cast from the owner town's tavern logic, rest (the native wait, a day in 20 s), rumours,
    mercenaries, wanderers. Trading post: the owner's market, through the native trade screen.
  - `play:inn` test: walk in, talk to the keeper, rest a night, hire a mercenary, trade at a post.
- **Done when** `play:inn` passes, interiors frame budgets hold, and the inn cast never duplicates the town's.

### Phase C: dynamic campaign-driven camps (builder ~1 day, gameplay ~6 days)
- **Builder**: campgrounds, ~130 (one outside each town and castle plus crossroads). Each is painted earth with a
  navmesh face id for the tent slots, and a slot layout per size (tents, fires, horse lines, banner).
- **Gameplay**: `CampDirector`.
  - It polls campaign state every 2 s, as `CampaignSiegeSync` does, and pitches or strikes camps near the player
    (within ~2.5 km) for:
    - gathering armies;
    - holding lord parties;
    - caravans at night (decision 4);
    - refugees after a village is looted;
    - fairs during tournaments.
  - The men come from turn 3c's real-size parties. The camp only adds tents, fires and idle animations at the slots.
  - Besieger camps stay Phase 2's siege layers.
- `play:camps` test: force an army to gather at a town and check the camp pitches, the men idle in it, and it strikes
  when the army leaves. Then loot a village and see refugees reach the town; then a tournament and its fair.
- **Done when** `play:camps` passes, a pitch is spread under the stream budget, and no camp agent is off the navmesh.

### Phase D: garrisoned forts, signal fires and tolls (builder ~2 days, gameplay ~7 days)
- **Builder**:
  - fort templates (motte, burgus fort, hillfort, log fort, ring fort, ribat) with authored navmesh, gates
    (`CastleGate` passage faces like settlements), walls and spawn spots;
  - the beacon chain graph (`native_wild` rows with links);
  - toll points at bridges and fort gates.
- **Gameplay** (the sieges session, which knows gates, garrisons and in-place fights):
  - `FrontierBehavior`, a campaign behaviour with `SyncData` for fort state: garrison count, last lit, toll tally.
    - Forts follow their owner castle's kingdom.
    - The garrison is shown from the owner castle's garrison roster, or from a small detachment the behaviour keeps.
    - Patrols walk the beacon and tower line.
  - Beacons light when a hostile army comes within range (section 5); the fire chain runs hop by hop to the castle at
    walking-visible speed.
  - Tolls: an interaction at the barrier ("Pay toll" or refuse). Refusing is a crime or a fight with the gate guards,
    as in native town gates. The money goes to the owner town (decision 5).
  - Capture: taking a fort is an in-place battle against its shown garrison. Ownership follows the castle, unless
    decision 3 makes forts real settlements.
- `play:frontier` test: an enemy army approaches; the beacon chain lights to the castle; the castle's garrison reacts
  (decision 7); the player pays a toll and refuses one.
- **Done when** `play:frontier` passes and save and load keep fort state.

**Built (S5, 2026-10-26; runtime, behind switches):**
- `Gameplay/Wilderness/Frontier.cs` (`FrontierBehavior`, saved as JSON "cwe_frontier"):
  - `frontier_forts`: each fort gets a garrison party of 12, a `CustomPartyComponent` party drawn from its owner castle's or town's garrison (a third left at home). It is held in place with no decisions of its own and topped up weekly. When the owner changes hands, it goes back to its old garrison. Beaten, the fort stands burnt for 7 days. WildernessLife then shows embers and no stand-ins; while a party holds it, PartyPresence shows that party's men.
  - `frontier_patrols`: a 5-man party patrolling round each held fort.
  - `caravan_tolls`: an AI caravan within 160 m of a toll point or a road fort pays 3 % of its trade gold (5-80 denars) once a day. It goes to the owner town's tariff, or to the castle's lord. The owner's own clan and its enemies pass free.
- `Gameplay/Wilderness/BeaconChain.cs` (`beacon_chain`): beacons, towers and forts are signal stations. Each one's next hop is the nearest same-owner station within 3.5 km and nearer the castle. An army at war within 2.5 km lights a station, and each hop follows 30-60 real seconds later, up to the castle. The player hears of it in the owner's realm. Fires show within 5 km and go out a campaign day after the threat leaves. WildernessLife's single beacons step aside.
- Not yet: the fort templates with authored navmesh and gates (builder), the toll interaction's refusal as a fight, and the garrison's reaction (decision 7).

### Order and sessions

| phase | session | when |
|---|---|---|
| A | world builder (ground session) | with or right after the roads rebuild |
| B | interiors session (pockets, doors, cast) | after turn 3b (seamless doors): inn doors should be seamless from the start |
| C | Phase 0 session (real-size parties, turn 3c) | after 3c: camps are where real-size parties stand still |
| D | sieges session | after turn 4 (sieges): forts reuse gates, garrisons and in-place fights |

---

## 8. Risks
- **Navmesh fixed cost.** Large features add ~0.5M baked faces; more large features than ~150 pushes memory.
  Mitigation: simple yard navmeshes, interiors as pockets.
- **Roads not final.** Every roadside rule waits for the roads session. Siting runs again after each road change,
  with stable ids where possible so saves keep fort state.
- **Dynamic camps on fixed grounds look staged** when an army holds away from any campground.
  - Fallback: a "bivouac" of fires and bedrolls only (no tents, nothing agents bump into) wherever the army stands.
  - Grass will poke through bedrolls there.
- **The inn cast borrowed from a town.** Native logic gives a wanderer one location. If the inn shows the owner
  town's wanderers, they must not also stand in that town's tavern. Section 5 picks the split.
- **Far visibility.** A beacon lit 3 km away needs a far particle or emissive stand-in. Particles beyond the stream
  radius are untested in this world.
- **The anachronism mix** (Vlandian windmills, the Nord tavern set) is a taste call. The siting rules make each
  culture's mix easy to change.
- **Caravan night halts change the economy.** Caravans would trade about a third less per day.

---

## 9. Decisions for the user

**Status (2026-10-17, branch `claude/wilderness`).**

*Generator (part a): written and run offline.* `tools/world/wilderness.py` reads the built world (road graph, nodes,
settlements, terrain.bin heights at about 25 m), the campaign data (cultures, owners and their kingdoms, village types,
terrain, bridges, hideouts) and the sea level. It writes `wilderness_sites_<world>.tsv`, a gate report and a preview
PNG. The world session bakes the scenery in a later build.

On cwe_naval_full it produced 729 sites in 11 s, gate PASS:

| kind | count |
|---|---|
| inns | 60 |
| relay posts | 39 |
| trading posts | 15 |
| forts | 17 |
| towers | 46 |
| beacons | 5 |
| campgrounds | 131 |
| mills | 62 |
| working sites | 114 |
| shielings | 58 |
| hill landmarks | 100 |
| ruins | 60 |
| hermitages | 18 |
| tolls | 4 |

Towers and beacons fall short of the medium targets. Frontier crossings are few (25), and most towers sit within a
beacon hop of their castle. Tolls wait for the roads' bridges and toll points.

*Gameplay (part b): written and compiled, not yet run.* Code in `Gameplay/Wilderness`; `battle_settings.txt`
`wilderness=1` (default 0); test `play:wilderness`.
- **People:** every site is lived in from its owner's culture and garrison.
  - Inns: keeper, maid, musician and travellers. They offer rest (the camp rest, with the inn's bed mending 10 wounded
    men), a round of drinks, news from the road (the knowledge layer, merged in from `claude/knowledge-dialogue`) and
    the owner town's mercenaries.
  - Trading posts: the owner town's market.
  - Tolls: paid into the owner's trade tax; refusing is a crime.
  - Forts and towers: watchmen.
  - Mills, working sites and hermitages: workers by day only, and none while their village is looted.
- **Camps that come and go** on campgrounds: an army gathering, a fair during a tournament, refugees from a looted
  village.
- **Beacons** light with an enemy army near.
- **Ruins** hold a cache every 10 days.
- **News:** parties passing an inn trade news with its owner town.
- **Until phase A bakes the scenery,** each site is marked by native props placed at runtime.

*Taken (the recommended options):*
- density medium (1);
- one inn per leg over 2.5 km (2);
- forts and towers as world-only objects owned by the nearest castle (3);
- caravans keep native and don't halt at night (4);
- tolls for the player only, a flat fee of 5 plus 1 per 10 men (5);
- kitbash only (6);
- signal fires as a warning only (7);
- refugees visual only (8);
- the inn has its own cast on the owner town's data, sharing the town's mercenary pool, with no wanderers yet (9);
- ruins as loot caches only (10);
- forts player-facing only (11);
- the doc's culture mixes (12).

*Not yet:*
- forts as real held parties that fight;
- patrols;
- AI caravans paying tolls;
- inn interiors and wanderers;
- the beacon chain lighting hop by hop.

1. **Density.**
   - Sparse: ~450 features, only inns, forts, towers and landmarks.
   - **Medium: ~780 plus 130 campgrounds, about 0.55 per km² (recommended).** +0.25-0.3 GB, ~1,350 entities near the
     player.
   - Rich: ~1,100 features (+400 entities near the player).
2. **Inn spacing.**
   - **One per town or castle leg over ~2.5 km: ~65 (recommended)**, which is one a day's march.
   - Main roads only: ~35.
3. **Forts and towers: world-only objects owned by the nearest castle (recommended)** or real Settlements.
   - Real ones are either invisible to the AI (custom component) or full castles (castle-type Town).
   - Adding them to a save needs a forced save and reload.
4. **Caravans at night.**
   - Keep native: caravans never stop, and only armies and lords camp.
   - Or caravans halt at inns and caravanserais at night. This is realistic and fills the inns, but caravans trade
     about a third less per day.
5. **Tolls.** Player only, or AI caravans too (caravan profit moves to castle income)? And the rate: a flat fee, or a
   share of the cargo value?
6. **Custom art.**
   - **Kitbash native prefabs only (recommended to start).**
   - Or also make or commission meshes for the religious markers (cross, chapel, zawiya, idol, ovoo, milestone),
     timber watchtowers and beacon baskets, Empire and Vlandia watermills, charcoal clamps, beehives and mine mouths.
7. **Signal fires.**
   - **Warning only: a notice plus the visible chain (recommended first).**
   - Or a gameplay effect: castle garrisons stand to, villagers flee early, nearby lords react. That means AI changes.
8. **Refugees.**
   - **Visual only: walkers and a camp at the castle while the village is looted (recommended).**
   - Or a campaign effect: hearths move to the town.
9. **Inn scope.**
   - **Own cast using the owner town's data (recommended).**
   - Should inns share the town's mercenary pool? Should a town's wanderer sometimes wait at an inn instead of the
     tavern?
10. **Ruins.**
    - **Loot caches only (simple).**
    - Or mod quests at ruins (new campaign data, a later phase).
11. **Forts and the AI.**
    - **Player-facing only (recommended).** The AI ignores forts, and a garrison fights only when attacked.
    - Or AI armies treat forts as objectives. That is new AI work.
12. **Culture mixes.**
    - Are these acceptable: windmills in Vlandia and Sturgia, the Battanian watermill used for the Empire, the Nord
      tavern set as the Nord inn, `khuzait_tent_a/b` as yurts?
    - Should historical analogues be followed strictly (e.g. no inns in Battania, only hall-hospitality at
      ringforts)?
13. **Order.** Run Phase A in the roads rebuild (recommended, one rebuild instead of two). Then where do B-D go in the
    execution order: after the current turns (3b, 3c, 4, 5) or earlier?
