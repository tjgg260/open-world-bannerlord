# Cities of 1200: bigger, realistic towns in the one world

Design only, 2026-10-25. Nothing here has been built or run.

**The ask (user, 2026-10-25 ~00:05):** Epicrotea "didn't really feel that big". The Empire is Rome, and native towns
are too small for the main menu's triumph. Much bigger towns and a bigger map, now that we stream. "I want it to be
realistic to Europe in 1200". Read first: VISION.md, STATE.md, PLAN_LOOKS_FIDELITY_KCD2.md, BIGGER_MAP_PLAN.md.
Section 1 is web research with each source inline ("derived" = our arithmetic, "est." = a scholar's estimate);
section 2 is measured from the builder's own data.

**The short answer.**
1. **A native town's walled core is about 4 ha** (~300 m across): the size of a real **citadel** (Novgorod's detinets
   12 ha, Thessaloniki's acropolis 16 ha) or a real **market town**. A real **regional city** was 55-145 ha, 13-35x more.
2. **Each native town stays as the old walled core.** Round it we build what 1200 had, from native pieces: the lower
   town, the posad, the medina, the bourg and the suburbs.
3. **Epicrotea first**, on today's world, where it has room to grow to about 1.1 km across. **Then Diathma**, the
   Northern Empire's capital, with a Mese-style avenue and the triumph.
4. **The map.** Native towns are 3.0 km apart; real market towns were 10-20 km apart. **2x** is the most one scene holds,
   and gives a realistic day's ride and village spacing. Full realism (3.3-6.7x) needs region scenes and loading screens.
5. **60 fps first.** Epicrotea runs at 41-47 fps against native's 70-74. A bigger city must be judged at 60.

---

## 1. Realism c. 1200

### 1.1 Settlements by culture and tier

A blank cell means no figure was found. Typical density was 125 people a hectare (Russell 1985); Paris works out at
about 200 (derived).

| Culture (analogue) | Tier | Example c. 1200 | People | Walled ha | Circuit km | Source |
|---|---|---|---|---|---|---|
| Empire (Byzantium) | great city | Constantinople | 150,000-250,000; up to ~400,000 with transients in 1204 | ~1,400 | ~19.8 (land 5.7, Golden Horn 5.6, Marmara 8.5; derived) | Chandler 1987, Morris 2010; WP 'Walls of Constantinople' citing ODB |
| | great/regional | Thessaloniki | est. up to 150,000 (likely high) | acropolis 16 | ~8 | Mango, via Byzantine Legacy |
| | regional | Nicaea | | ~145 | 4.97 | UNESCO tentative list; WP 'Nicaea' |
| | provincial kastron + lower town | Amorion | | 65 (upper + lower city) | lower wall ~3 | Metropolitan Museum (Amorium project) |
| Vlandia (Norman/French West) | great city | Paris (Philip II's wall, 1190-1215) | 25,000 (1180) to 50,000 (1220) | 253 | 5.1-5.4 | Bairoch 1988; WP 'Wall of Philip II Augustus' |
| | regional | London | 20,000-40,000 | ~130 (Roman wall) | 3.2 | Britannica; WP 'London Wall' |
| | regional | Rouen | ~30,000 | | | Gauthiez, via The Medieval Review |
| | county town | Winchester / York | ~10,000 (Winchester, early 14th c.) | 56 / 106 | | Keene 1985; RCHM via British History Online |
| | market town | an English small borough | 300-2,000 | ~2-16 (derived from density) | | Dyer, via Cambridge journals |
| | village | Domesday vill; Wharram Percy | 50-150; 30 houses (1368) | | | Bedfordshire Archives; Historic England |
| | castle | Dover | | outer curtain ~13 | | English Heritage |
| Sturgia (Kievan Rus') | great city | Kiev | 36,000-50,000 | City of Vladimir ~12; Yaroslav's city over 60; upper city 80-98 | Yaroslav's rampart 3.5 | Gorskaya 1994; Chandler 1987; Encyclopedia of Ukraine |
| | great city | Novgorod | up to 35,000 | detinets 12.1 (545 x 240 m); town ~329 | detinets 1.4-1.5 | Gorskaya 1994; Kovalev 2002 |
| | regional | Chernigov / Vladimir | up to ~25,000 (uncited) | 350 (13th c.) / 36 | ~2.5 (Vladimir) | WP; Vorotnikova and Nedelin 2013 |
| | small town (gorod) | typical | under 1,000 | fortified at least 2.5-3, plus an open posad | | Tikhomirov 1956; Kuza 1989 |
| Aserai (Arab) | great city | Cairo + Fustat | 200,000-250,000 (Cairo) | Fatimid palaces 9 + 4.5 | Saladin's planned wall 20 (unfinished) | Chandler, Morris via WP; Raymond 1993 |
| | regional | Damascus | 15,000 (Russell; too low) to 50,000+ | 86-120 | 4.5 | Russell 1985; UNESCO |
| | regional | Aleppo / Jerusalem | 14,000 / 10,000 | 112 / 80 | | Russell 1985 |
| Khuzait (steppe) | caravan city | Otrar | 5,000-7,000 (later) | citadel + shahristan 20, in a ~200 ha settlement | | UNESCO/Aachen report via WP |
| | caravan city | Samarkand (Afrasiab) | | ~220 | | Grenet 2004 |
| | capital | Karakorum (walled 1235) | | ~133, about 40 % empty | | Bemmann et al., Antiquity 2021 |
| | camp | Batu's ordo | | spread "like a great city" over 3-4 leagues | | Rubruck, trans. Rockhill 1900 |
| Battania (Gaelic/Welsh) | port town | Dublin | ~4,500 (c. 1170) | Viking walled town ~12 | | Killeen 2011; Simms |
| | royal court | Llys Rhosyr | | enclosure ~0.55 (derived); hall 11 x 17 m | | Coflein |
| | farmstead | ringfort | one household | 20-60 m across | | Stout 1997 |
| Nord (Scandinavia) | largest town | Bergen (c. 1270) | ~7,000 | | | Univ. of Bergen |
| | towns | Trondheim, Oslo / Lund | ~3,000 each / 3,000-7,000 | Lund 84 | Visby 3.4-3.6 (wall begun 1270s) | Univ. of Bergen; medieval.eu 2016; Falck 1994 |
| | overall | Scandinavia | only a handful of towns ever passed 5,000 | | | Helle, Cambridge History of Scandinavia 2003 |

**The pattern.** Almost every town of 1200 was a **small fortified core plus a much larger lower town or suburb**:
kastron and lower town (Amorion), detinets and posad (Novgorod; Kiev's Podil), citadel and shahristan in a wide rabad
(Otrar), castle, old town and faubourgs (Rouen; Paris, whose wall took in its suburbs). Middle Byzantine towns shrank
into kastra; the texts call them kastra, not poleis (Ousterhout, Smarthistory). Souqs graded the trades outward from the
great mosque: perfumers and booksellers beside it, leather workers further out, houses beyond (the Marçais model;
Raymond and Abu-Lughod 1987 criticise it, but it is a fair game layout).

### 1.2 Spacing and a day's travel

| Item | Value | Source |
|---|---|---|
| English chartered markets | 169 (1100), 356 (1200), 1,746 (1300) | Letters, Gazetteer of Markets and Fairs 2003 |
| Area per market | 366 km² (1200), 75 km² (1300) | Letters 2003 |
| Market spacing | ~20 km (1200), ~9 km (1300), if evenly spread | derived |
| Legal rule | rival markets at least 6⅔ miles (10.7 km) apart: a day for going, trading and coming back | Bracton, c. 1250 |
| Villages | about one per 10 km², 3-4 km apart | derived from Domesday's ~13,400 places (Darby 1977) |
| Regional cities, straight line | Ghent-Bruges 45 km; Constantinople-Nicaea 90; London-Winchester 95; Paris-Rouen 110; Kiev-Chernigov 125 | map measurement |
| On foot | up to ~48 km a day, 8-10 hours walking | Boyer, Speculum 1951 |
| Riding | 48-64 km a day; more is not sustainable | Boyer 1951 |
| Urgent messenger, fresh horses | 84-90 km a day | Boyer 1951 |
| Army on the march | 13-19 km a day is fast; baggage trains slower | Devereaux, ACOUP 2019 |
| Heavy cart | one 1297 case: ~8 km a day (London-Ipswich in 18 days) | Stevenson, medievalists.net 2025 |

### 1.3 Triumphs and processions

| Topic | What happened | Source |
|---|---|---|
| Period | Byzantine triumphs ran until the second half of the 12th century. There was no fixed *via triumphalis*. | McCormick 1986; Mango, DOP 54, 2000 |
| Classic route | In at the Golden Gate; up the Mese past the Forum of Arkadios, the Forum Bovis and the Forum of Theodosius (tetrapylon arch); through the Forum of Constantine to the Milion; then the Augustaion, Hagia Sophia and the Chalke gate. About 6 km. | WP 'Mese'; length a map estimate |
| Setting | The Mese was ~25 m wide and colonnaded with shops. The Milion to the Forum of Constantine was ~600 m. The Hippodrome was ~450 x 130 m. | WP 'Mese'; WP 'Hippodrome' (est.) |
| 831, Theophilos | The city was decked "like a bridal chamber": silks, silver candelabra, flowers. Children in flower crowns met him. | Book of Ceremonies appendix, ed. Haldon 1990 |
| 1133, John II | Streets hung with purple, gold-embroidered cloths and icons, and wooden stands on both sides. A silver, jewelled chariot carried the Virgin's icon, drawn by four white horses. The emperor walked ahead with a cross. Then Hagia Sophia and the palace. | Choniates, trans. Magoulias 1984 |
| 1167, Manuel I | In order: the icon chariot, the captives, senators and kin, the emperor on horseback, the general. Two- and three-storey stands, crowded rooftops. A thanksgiving, then Hippodrome races. | Choniates; Kinnamos |
| Length | One day, with games after. | Choniates; Book of Ceremonies |
| 1214, Philip Augustus after Bouvines | Roads strewn with boughs and flowers, houses hung with cloth, bells. Peasants lined the road with their tools. The count of Flanders was paraded in chains. Paris feasted for seven days. | William the Breton, via Duby 1990 |
| Rus' and Islam | Kiev's and Vladimir's Golden Gates were the ceremonial entries. Saladin entered Jerusalem on 2 October 1187. | ru.WP; History Hit |

**For the game,** all in one day: decorated streets, stands and rooftop crowds; a holy image in front, then captives
and spoils; the ruler and the army; a thanksgiving, then games.

---

## 2. Native towns today, measured

**Method.** Walled area is the convex hull of the walkable ground the gates shut off: the builder's own
`walled_interior` region (settlements.py, siege variant) from the shared cache C:\Users\tjgg2\cwe_world_cache
(`*.src.pkl`, `*.nav.pkl`); the wall line adds a little. Spacing is from the placed positions in
Modules\CalradiaWorldEngine\native_settlements_cwe_naval_full.tsv. 56 of 57 towns (Hargard's gates do not split its
navmesh).

| Measure | Native today | Real c. 1200 | Native as a share |
|---|---|---|---|
| Walled area, median (range) | 4.2 ha (2.2 Zeonica to 12.6 Varnovapol) | market town 2-16; citadel 12-20; regional city 56-145; great city 250-1,400 | about a market town; 1/3-1/5 of a great citadel; 1/13-1/35 of a regional city; 1/60-1/330 of a great city |
| Wall circuit, median (range) | 809 m (561-1,347) | regional 3-5 km; Constantinople 19.8 km | 1/4-1/6 of a regional city's |
| Across | 288 m | regional city 0.8-1.4 km | 1/3-1/5 |
| Whole native scene (navmesh hull) | 16 ha | n/a | the fields round the walls, not town |
| People spots per town | 232 (65-904); 154 people seen at once in empire_town_g | market town 300-2,000; regional 10,000-40,000 | |
| Town to nearest town | 3.0 km median (1.8-9.3) | market towns 10-20 km; regional cities 45-125 km | 3.3-6.7x too close for market towns; 15-40x for cities |
| Area per town | ~29 km² (57 towns on ~40 x 41 km; derived) | 366 km² per market in 1200 | 13x denser |
| Village to nearest village | 1.0 km median | 3-4 km | about 3x too close |
| Village to nearest town or castle | 1.1 km median | | villages hug their towns, where suburbs would stand |
| Town to nearest castle | 1.9 km median | | |

**Walled area by culture**, ha (median, range) and circuit (m):

| Empire (19) | Vlandia (8) | Sturgia (7) | Aserai (8) | Khuzait (6) | Battania (5) | Nord (3) |
|---|---|---|---|---|---|---|
| 4.6 (2.2-7.5); 561-1,060 | 4.0 (2.9-8.3); 634-1,114 | 5.0 (2.8-12.6); 646-1,347 | 3.0 (2.6-4.3); 625-812 | 4.4 (3.0-6.7); 648-949 | 4.6 (3.6-7.1); 739-1,085 | 7.9 (3.6-8.5); 728-1,320 |

**Epicrotea** (town_EN1, empire_town_g): a walled core of 3.5 ha, 708 m circuit, 245 m across; 3,234 root entities
(civilian variant), ~650 of them buildings, walls and stairs; 268 people spots, all inside; ~6,400 navmesh faces inside,
13,478 in its whole siege navmesh; 574 streamed pieces in a 2.6 MB pack. Nearest: Diathma at 3.06 km, villages at
0.99 and 1.11 km, a castle at 1.19 km.

**What this means.** Native towns are not too small to be real: each is a real citadel or market town. What they lack
is everything 1200 had outside the citadel. And the map is too dense for real cities: its villages stand where a
city's suburbs would be.

**Room each town has to grow.** This is the radius it could reach before touching its nearest neighbour's ground plus
the 150 m blend ring the builder keeps (derived from the same table).

| Map scale | Median free radius | Epicrotea | Diathma | Zeonica | Lycaron | Marunath (the tightest) |
|---|---|---|---|---|---|---|
| 1x (today) | 547 m | 582 | 1,005 | 653 | 571 | 199 |
| 1.5x (cwe_naval_x15) | 1,051 m | 1,075 | 1,726 | 1,230 | 1,064 | 475 |
| 2x | 1,531 m | 1,569 | 2,446 | 1,807 | 1,556 | 751 |
| 3x | 2,541 m | 2,555 | 3,888 | 2,960 | 2,541 | 1,304 |

**The main menu scene.** In this game version Native\SceneObj\main_menu_a holds one baked, vertex-animated mesh
(`intro_scene`, VertexAnimator keys 0-299), the prefab `battania_castle_corner_mainmenu`, fires and lights. The parade is
a film set, not pieces we can copy: we build the street from the Empire set, and the menu is the target for the shot
(street width, crowd density, camera).

---

## 3. Targets per culture and tier

### 3.1 Which towns are which

**Capitals** are each kingdom's `initial_home_settlement` (SandBox spkingdoms.xml). Nord's points at castle_EN2, a
TODO_DESIGN_NAVAL placeholder in NavalDLC kingdoms.xml; its ruler's clan sits at Hvalvik, taken as Nord's capital.
**Tier rule:** the 9 capitals are great cities; other towns with prosperity of 4,000 or more (NavalDLC settlements.xml)
are regional cities; the rest are market towns.

| Tier | Towns |
|---|---|
| Great city / capital (9) | Diathma (N. Empire), Zeonica (W. Empire), Lycaron (S. Empire), Varcheg (Sturgia), Quyaz (Aserai), Sargot (Vlandia), Marunath (Battania), Makeb (Khuzait), Hvalvik (Nord) |
| Regional city (16) | Ortysia 5,600, Lageta 5,200, Vostrum 5,100, **Epicrotea 5,100**, Rhotae, Danustica, Saneopa, Poros, Amitatys, Syronea (Empire); Razih, Sanala, Husn Fulq (Aserai); Ocs Hall, Jaculan (Vlandia); Dunglanys (Battania) |
| Market town (32) | all the others, including every Sturgian, Khuzait and Nord town that is not a capital |

### 3.2 Targets

Area is the whole city, core included; "x core" is that area over the native walled core. People are those visible at
once near the player at a busy hour (native shows 154 in Epicrotea). Sizes stay below real cities on purpose: the right
shape at a playable size.

| Culture | Tier | What it is in 1200 | Target area / across | x core | Districts to build | People |
|---|---|---|---|---|---|---|
| Empire | great (Diathma, Zeonica, Lycaron) | Nicaea-class walled city; Constantinople's Mese in small | 100-150 ha / 1.1-1.4 km | 20-60 (Zeonica's core is 2.2 ha) | kastron (native); walled lower city with an outer wall, a gate and an arch; a Mese of 25 m by 700-900 m through 2 fora; a harbour quarter; hippodrome; aqueduct; garden suburbs | 250 (triumph 600-900) |
| | regional (Epicrotea, Ortysia, ...) | kastron + lower town (Amorion, 65 ha) | 40-60 ha / 0.7-0.9 km | ~10-15 | kastron (native); unwalled lower town with a main street and a forum; workshop quarter; harbour quarter if coastal; suburbs of villas and gardens along the roads | 200 |
| | market | kastron + small lower town | 15-25 ha / 450-550 m | 4-6 | one street of houses and shops outside the gate; gardens | 150 |
| Vlandia | great (Sargot) | Rouen/London, 130 ha | 80-120 ha / 1.0-1.2 km | 17-25 | castle and old town (native); walled bourg; faubourgs along the roads; market square; mill leat | 250 |
| | regional (Ocs Hall, Jaculan) | county town (Winchester 56, York 106) | 40-60 ha | 5-18 | bourg with a market place; faubourg; quay if coastal | 200 |
| | market | market town | 12-20 ha | 3-5 | one street and a market place | 150 |
| Sturgia | great (Varcheg) | Kiev's upper city, 60-98 ha, plus Podil | 80-120 ha | ~10 (Varcheg's core is 9.3 ha) | detinets (native); posad behind an earth-and-timber rampart; an unwalled riverside lower town (podil) with wharves | 250 |
| | market | gorod: 2.5-3 ha fortified + posad | 15-30 ha | 3-6 | posad of timber yards and houses outside the gate; palisaded | 150 |
| Aserai | great (Quyaz) | Damascus, 86-120 ha | 80-120 ha | 20-35 | citadel (native); walled medina; a souq spine from the gate to a central court; caravanserai at the gate; gardens (ghouta) outside | 250 |
| | regional (Razih, Sanala, Husn Fulq) | Aleppo-class, smaller | 40-60 ha | 13-20 | medina and souq; caravanserai | 200 |
| | market | | 15-25 ha | 5-8 | souq street and caravanserai | 150 |
| Khuzait | great (Makeb) | Otrar: 20 ha citadel + shahristan in ~200 ha | 60-100 ha, mostly open | 15-25 | citadel (native); shahristan; an open rabad of yards; caravanserais; the khan's camp of tents outside | 200 |
| | market | caravan town | 15-30 ha | 4-7 | rabad, a caravanserai and a tent camp | 120 |
| Battania | capital (Marunath) | Dublin 12 ha; a royal llys | 15-25 ha | 4-7 | keep it native; add an unwalled huddle and ringfort farms around it | 150 |
| | regional/market | no real towns: hillforts, a Norse port | native size + 5-15 ha | 2-4 | ringforts, a cattle fair ground, a quay at coastal towns | 120-150 |
| Nord | capital (Hvalvik) | Bergen ~7,000; Lund 84 ha | 30-50 ha | 4-6 | town (native); a wharf of warehouses on the water; an unwalled strip along the shore | 200 |
| | market | Trondheim, ~3,000 | 15-25 ha | 2-7 | wharf and shore strip | 150 |

**Fit against the room in section 2.** At 1x almost every regional and market target fits (a 40-60 ha city needs a
360-440 m radius; the median room is 547 m). Most great cities fit at 1x only at the low end and reach full size at 1.5x:
Sargot, Quyaz, Varcheg and Makeb have 480-590 m against a 440-620 m radius; Zeonica and Lycaron 570-650 m against
560-690 m. Diathma fits in full even at 1x (1,005 m). Marunath has 199 m, one reason Battania stays small.

**What 1200 had that native lacks:** churches and mosques, which dominated every skyline (Calradia has none; its only
shrine is `empire_house_shrine_a`; decision 2); earth-and-timber ramparts (no earthwork piece, so palisades are
kitbashed from `castle_plank_wall_*` and fences); quays and warehouses (only `mi_port_pier_1-3`, plus the NavalDLC
shipyard and Nord town-house sets).

---

## 4. How we build it

### 4.1 The rule

The native town stays exactly as it is: its scene, navmesh, siege data, spots and interiors become the old core.
Everything new lies outside its walls, made of native pieces the builder places. No editor import is needed: these are
the prefabs and meshes the native scenes already use, copied the way the builder already copies them.

### 4.2 Native pieces to build from

Counts are root entities in the harvested town scenes of that culture (Modules\CalradiaWorldEngine\harvest), or prefab
ids in Modules\*\Prefabs.

| Need | Empire | Other cultures |
|---|---|---|
| Houses | 65 house types in 19 scenes: `empire_house_a-d`, `roman_houses_a-c`, `roman_house_big_a`, multi-storey `empire_house_tower_a1-h1` (insula-like), `empire_house_bridge_*` (over-street houses), `empire_house_bay_window_*`, `empire_village_house_*` | Vlandia `european_city_house_a-g` (44 types); Sturgia `sturgia_town_house_a-g`, `sturgia_house_*` (47); Aserai `arabian_house_new_a-e`, `aserai_village_house_*` (34); Khuzait `khuzait_house_a-g`, `khuzait_village_house_*` (30); Battania `pict_houses_*`, `pict_town_house_*` (52); Nord `nord_house_*` and stilt platforms (92) |
| Cheap back rows | `empire_house_fake_a-e` (used in 14 of 19 scenes) | `arabian_house_fake_a`, `fake_pict_houses_*`, `fake_pict_town_house_*` |
| Workshops | `workshop_1-3` and `sp_player_workshop_*` spots, `shop_prop_merchant*` sets (smithing, pottery, bakery, weavery), `blacksmith_props`, `bd_smithy_anvil`, `empire_street_pottery_*` | the same sets; `battania_watermill`, `battania_windmill`, `sturgia_windmill_a`; `nord_workshop_set_a-c`, `nord_blacksmith_set_a-b` |
| Markets and forums | `empire_road_plaza_a`, `empire_road_floor_*`, `empire_grandbazaar_*` (17 modular pieces: shops, corridors, gates), `empire_street_tent_01-06`, `empire_market_fountain`, `empire_street_fountain_a-e`, `roman_awning_a` | `*_grandbazaar_*` for every culture (Aserai, Battania, Khuzait, Vlandia 15-18 pieces each; Sturgia 7, Nord 8); `module_aserai_caravanserai_*` (9: arches, ceiling, columns) |
| Temple stand-ins | `empire_house_shrine_a` (in 18 scenes); the domed `empire_keep_d_*` as a basilica-like hall | none |
| Monuments | `empire_triumphal_arch_a` (in 13 scenes), `empire_column_a-d`, `empire_obelisk_a-b`, `empire_statue_chariot`, `empire_statue_horse`, `empire_statue_bust_*`, `empire_statue_plinth_*`, `empire_aqueduct` + `_end_reservoir`, the `empire_hippodrome_*` set (36 pieces, in 7 scenes), `empire_arena_*` | `bd_battania_landmark_statue_*`, `bd_sturgia_statue`, `nord_statue_a`; arena sets per culture |
| Walls | `empire_wall_a-d`, `empire_wall_tower_a-e` (+ corners, roofs), `empire_gatehouse_a-c`, `empire_tower_large_a`, the `empire_castle_wall_*_l1-l3` sets | each culture's `*_castle_wall_*` and `*_castle_tower_round_*` (l1-l3), `european_city_gatehouse_a`, `module_wall_stone_vlandia_*`, `castle_plank_wall_*` for palisades |
| Streets and gardens | `empire_garden_wall_*`, `empire_garden_door_*`, `empire_garden_sidewalk_*`, `empire_retaining_wall_a`, `fence_empire_a-c`, `empire_bridge_*` | `fence_*`, `fence_adobe_*`, `barn_fence_*`, `*_grandbazaar_stone_fence_*` |
| Triumph dressing | `carpet_empire_a-d_hang_a/b` (hanging carpets), `generic_flag_vertical_*_hanged`, `dragon_banner_large`, `flag_pole_big_sergeant_*`, stands from `empire_arena_stand_a` and `empire_hippodrome_grandstand_*`, carts `bd_cart_a-c` and spoils `bd_cart_heap_*`; animations `act_cheer_1`, `act_taunt_cheer_2-4` | the same, with `bd_tapestry_vlandia`, `_sturgia` and `_battania` |
| Interiors for houses | `empire_house_a-d_interior` | `vlandia_city_house_*_interior`, `battania_town_house_*_interior_*`, `arabian_house_new_*_interior_*`, `khuzait_house_a_interior` |

### 4.3 Blocks, not single houses

Native density comes from hand-dressed clusters: a house, its stairs, sheds and stall props, its people spots and the
authored navmesh between them. Single houses on a grid would look procedural. A new **block extractor** cuts blocks
out of the walled interiors of the other native town scenes of the same culture: a polygon in the source scene's
frame, the root entities inside it (no walls, keeps, gates or siege props), their spots, and the authored navmesh faces
clipped at the polygon. The 19 Empire scenes give roughly 60-100 blocks of 30-80 m; a 45 ha lower town needs 12-20,
plus streets. Blocks are rotated and mirrored, and never repeat within 300 m.

### 4.4 The district plan file, one per town

`tools/world/cities/<settlement_id>.json` is drawn in the town scene's own frame, so it turns with the town as it is
placed. It holds:
- `tier`, `culture` and `core` (the native scene, kept whole);
- `districts`: outline polygons with a kind (lower town, posad, medina, harbour, suburb, gardens), a block palette
  (source scenes and block ids) and a density;
- `streets`: centrelines with a width (Mese 25 m, main street 8-12 m, lanes 3-5 m) and a surface (paved pieces or road
  decals);
- `landmarks`: a prefab and a position for each (forum, column, arch, fountain, hippodrome, aqueduct line,
  caravanserai);
- `outer_wall`: a polyline, gates and the piece set, where 1200 had one;
- `clear_zones`: the siege approach sectors, the native siege-engine paths, the ladder feet and a glacis (section 4.6);
- `crowd`: the tier's people budget per district, and the hours;
- `triumph` (capitals only): the route waypoints, the stand positions and the dressing sets.

### 4.5 What the builder does with it (World builder lane)

1. **Placement.** The plan's outline becomes the town's extent, so `relax()` and `set_surroundings()` keep neighbours
   clear; `OUTER_CAP['town']` (700 m today) becomes per plan; villages inside the outline move out along their road.
2. **Ground.** The outline joins the settlement's levelled ground. Streets are painter strips plus native road pieces
   (`empire_road_floor_*` on the Mese, road decals elsewhere).
3. **Props.** Blocks along the streets, gaps filled with fake houses, garden walls and sheds, then the landmarks and the
   outer wall, all seated on the same ground as the core's props (the fine heights, STATE.md Phase 0 item 2).
4. **Navmesh.** One settlement navmesh: the core's authored faces, each block's authored faces, and generated street
   faces on a 2 m grid (`wild_build.Obstacle`'s fine cells), joined by `settlement_nav`'s zipper strips. The outer loop
   is zipped to the world grid as today, and `gate_scan.island_census` gates the build. The core keeps its face ids
   (native's "inside the castle" id % 10 == 1); district faces are id 0.
5. **Spots.** Block spots (sp_npc_*, stalls, workshop points, WorkPoints) go into native_spots_<world>.tsv with a
   district tag.
6. **Streaming.** Districts are cut into 64-128 m cells, each its own stream unit like the battle tiles
   (`tile_c<ix>_<iy>`). Far shells (stream_settlements.py, 2026-10-25) put each city's walls, towers and tallest houses
   on the skyline.
7. **Cache.** One build_cache Stage per city, keyed by the plan's hash, the source scenes' stamps and the code digest:
   editing one plan rebuilds only that city.

### 4.5.1 The builder as built (Phase 1, S5, 2026-10-25)

The tools in tools/world, run by `build_native_scene --cities all|<ids>` (off unless passed):

| Tool | What it does |
|---|---|
| `city_extent.py` | The measuring script in section 2: walled hull, area, circuit, width, room before neighbours. |
| `city_blocks.py` | Block extractor. Clusters the houses of a culture's walled interiors into blocks with their roots, spots and authored navmesh. Cached per culture: Empire gives 219 blocks from 19 scenes, median 38 x 25 m. |
| `city_plan.py` | The plan format of 4.4, loading and checks. |
| `cities/town_EN1.json` | Epicrotea's plan: radius 430 m, six districts, seven streets, four landmarks, six villas. The whole city hull is 41.6 ha and 0.79 km across. |
| `city_place.py` | The placer. It puts street fronts on both sides of every street, then walled garden plots, back rows with fake-house fillers, villas and landmarks. It refuses water, steep ground, the glacis, clear zones, plazas and repeats within 300 m. Epicrotea gets 95 blocks (63 on fronts), 9 gardens and villas, and 26 singles. |
| `city_nav.py` | The city navmesh, described below. |
| `city_build.py` | The build stages: prepare, layout, navmesh, restore, xml. |

How the stages hook in:
- **Prepare** runs after the settlements are loaded. It sets `st.city_radius`. `relax()` then keeps every neighbour except ports that far out, so villages inside the outline move and their offsets are recorded as usual. The countryside treats the radius as the town's own ground, and the tile relief is faded over it.
- **Layout** runs after the countryside plan, on the world's heights and water. The world's roads count as streets. The town's own ground (`outer_at_scene`) ends where the districts and the plan's streets begin. There the native roots are left out of the town's bake, and the fine heights and paint ease to the world's. The coarse heights are flattened under every footprint.
- **The city navmesh** replaces the town's own before the world grid is cut. It is the core's authored faces inside the town's own radius, with every scripted id unchanged, plus a 2.5 m district grid out to the city radius. Inside a block, the grid is walkable only where the block's source navmesh was, so houses are holes. Fillers, villas, landmarks and garden walls are solid, with one door per garden. A zipper joins the core's cut arcs at its footprint circle to the grid's inner edge. The stock zipper took the largest boundary loop, which round Epicrotea is the wall line, so it joined the interior to the outside. The town's radius is the city's until the navmesh checks pass, then it goes back.
- **Props** are one group per 128 m cell, `cwe_cy_<town>_c<ix>_<iy>`, in the town's own frame. Each block is a group entity holding its native roots unchanged. Small props (barrels, sacks, stalls, carts, laundry) are tagged `cwe_clutter`. The cells stream as the loader's city units, `city_<town>_c<ix>_<iy>`, with the radii the performance lane set. Each block keeps one occlusion body: its own native one, or `bo_occ_<house>` on its first house where native has that body. Props carry none.
- **People files**, per CITIES_PEOPLE_CONTRACT.md:
  - The blocks' spots go to `native_city_spots_<world>.tsv`, in native_spots rows with the district as a tenth column. `settlement_spots.py` appends them to `native_spots_<world>.tsv`.
  - `native_districts_<world>.tsv` gives each district as discs 70 m apart, with its crowd weight and hours.
  - `native_house_doors_<world>.tsv` places house_2 on the widest street and house_3 on a lane.
- **Runtime switches:** `city_districts` (the loader's, default 1) and `city_districts_at`, a list of towns where empty means every city.

bake_entities, settlement_nav and tile_relief are untouched. stream_settlements and settlement_spots grew a few lines, so their caches rerun once: the stream pieces, and the interiors when they rebuild. The plan's digest and the layout's digest join the town's `scene_stamp`, so only that town's products rebuild.

Offline checks on Epicrotea, with the scene's own ground standing in for the world:

| Check | Result |
|---|---|
| City navmesh faces | 64,518 (57,098 district cells, 7,108 core, 312 zipper) |
| Edge faults | 0 |
| Faces in the main piece | 99.6 % |
| Walled interior | 3,963 faces, same as native, so siege AI's "inside the castle" test holds |
| City edge zipped to a 32 m world grid | 1,351 strip faces |
| Props | 31 cells, 4,885 entities (810 tagged clutter), no unknown prefabs |
| People files | 614 spots, 45 district discs, 2 house doors |

Known risks for the first build:
1. **Strips over the lake.** The world bake's stock zipper can lay strip triangles over water: 162 of the 1,351 offline. An island town's shore is far from the world grid's hole. Native Epicrotea has the same at a smaller size. A water test in `settlement_nav`'s strip, as ports already have, would end it for every settlement, at the cost of one navmesh cache rebuild.
2. **Coarse block heights.** A block's height comes from the coarse world ground. The fine heights ease to the world's inside the districts, so blocks should sit, but the first build's float probe is the check.
3. **Layout and the bake cache.** The settlement bake's cache key sees the layout only through the scene stamp, which the layout's digest joins.

### 4.5.2 Diathma's plan (S5, 2026-10-25)

`cities/town_EN2.json` draws Diathma as Constantinople c. 1200, round the native kastron on its headland (empire_town_q). Its radius is 620 m, and the town has about 1,005 m of room before a neighbour's ground. The land and water come from the deployed world, because the town's own ground reaches only 202 m. The scene's own coast beyond that is not what the world has. `city_map.py` draws a town's scene and world for planning.

- **The land wall** runs on an arc 580 m out, from the south-western shore to the north-eastern one: 103 pieces and 24 towers. It has three gatehouses where the world's roads cross: the Golden Gate on the south road, the gate of the Regia on the east road, and a south-east gate. The aqueduct crossing leaves an opening.
- **The Mese** runs from the Golden Gate north to the kastron gate along the south road. A triumphal arch stands before the gate. On the way it passes the Forum Tauri (fountain, column, the Arch of Theodosius over the street) and the Forum of Constantine (column, equestrian statue).
- **The Strategion.** The ground before the kastron's south walls is the native siege field: deployment spots, both siege-tower lanes, the ram lane and the camp. It stays open as a clear zone, so sieges run unchanged at the old walls.
- **Districts:**
  - the Mese quarter and Psamathia (lower town);
  - the Harbour of Theodosius on the west coast;
  - the Regia (workshops) along the east road;
  - the palace quarter (gardens);
  - the eastern suburb with villas;
  - the Neorion on the lagoon's south shore, by the port;
  - south-east gardens.
- **The hippodrome** stands on the flattest 102 x 205 m site east (5.5 m of relief). Its footprint is flattened and solid in the navmesh.
- **The aqueduct of Valens** comes from the south-east hills to a cistern at the Mese. Its pieces sit at one height, like native piers.
- **The triumph avenue** is found on the city navmesh. It runs from the arch before the Golden Gate through both fora and the kastron to the keep's door: 827 m in 74 rows. `native_triumph_<world>.tsv` carries it, so the triumph moves from the Epicrotea stand-in to Diathma.

New plan parts, used by Diathma:

| Part | What it does |
|---|---|
| `walls` | A line with a piece, a pitch, towers, gates and a keep-off width. Each stretch between openings is filled from both ends, so the wall meets every gatehouse. |
| `aqueducts` | A line with a span and a sink depth. |
| Landmark `footprint` and `offset` | Turn a landmark into a clear zone, flattened and solid. |
| `solid: false` | Arches, gatehouses and aqueducts are walked through. |
| `triumph` | Route points with kinds, the keep's door and the half width. |

Offline on the world's ground:

| Check | Result |
|---|---|
| Layout | 113 blocks (76 on fronts), 16 gardens and villas, 21 fillers |
| City navmesh | 94,570 faces, 0 edge faults, 99.8 % in one piece |
| Walled interior | Still separate at the gates |
| Props | 41 cells, 5,836 entities |
| People files | 594 spots, 45 district discs, 2 house doors, 74 triumph rows |

Built shares by district:

| District | Built share |
|---|---|
| Mese quarter | 30 % |
| Psamathia | 37 % |
| Regia | 35 % |
| Neorion | 29 % |
| Eastern suburb | 26 % |
| Harbour of Theodosius | 25 % |
| Palace quarter | 13 % |
| South-east gardens | 3 % |

Build both with `--cities town_EN1,town_EN2`, or `all`.

### 4.6 People, interiors, sieges and the triumph (Towns/people lane)

- **People.** The Townsfolk bubble spawns by district within ~150 m of the player, up to the tier's budget. Work spots
  keep their native animations. Markets open in the morning; workshops close at dusk.
- **Interiors.** The native tavern, hall and prison stay at the core. Each lower town gets 2-4 enterable houses from the
  native house interiors (section 4.2), as pockets loaded on demand.
- **Sieges stay at the old walls,** where native siege data exists; attackers usually took the outer town before the
  citadel anyway (Kiev, 1240). The plan's `clear_zones` keep a 40-60 m glacis free of buildings along the walls, on the
  native engine paths (siege_ground's pinned paths) and at the ladder feet. The camp stands beyond, or in the cleared
  lower town. Outer walls are scenery with open gates in phases 1-4 (decision 4).
- **The triumph** (Diathma first, phase 3) runs on the procession code that already works in towns (HolyDayLife's
  procession, TownHours, TownEvents, Festivals):
  1. **Trigger.** The kingdom's army returns to its capital after a won field battle or a taken town, or the player,
     leading it, asks for one.
  2. **Next morning.** Dressing goes up along the Mese: hanging carpets, flags, stands at the fora, people on the roofs.
  3. **The column** enters by the outer "Golden Gate" (an empire gatehouse with the triumphal arch before it), in
     Choniates' order: a cart with the standard and holy image behind white horses; the campaign's real prisoners in
     chains; spoils carts; notables on foot; the ruler on horseback; the general; the troops in formation.
  4. **The route.** The crowd acclaims (`act_cheer_1`, `act_taunt_cheer_*`) and bells ring. The column passes two fora (a
     column and statue, then the arch and obelisk) to the kastron's gate. A thanksgiving at the keep and a feast in the
     hall follow; races at the hippodrome come the next day.
  5. **Timing and agents.** About 800 m at walking pace takes 11-15 real minutes. The player marches in it, watches it,
     or is paraded as a captive. 200-400 marchers; spectators only in a ~250 m window round the head of the column,
     spawned ahead and removed behind.

---

## 5. Cost and risk

### 5.1 Frame budget (Performance lane)

The performance session's district-streaming plan (stream units of 300-600 pieces, full within ~350 m, a merged
prop-free shell to 1.5 km, a merged skyline beyond, one low-poly occluder per block) is section 5.2 of
PLAN_LOOKS_FIDELITY_KCD2.md; its numbers: a city streamed whole at x3 costs ~10 s of loading, +3.3 GB and ~10 ms GPU,
at x10 ~32 s, +11 GB and 30 ms+, so district streaming is required, not optional.

**Where we start** (STATE.md, Max preset): native empire_town_g 13.5-14.2 ms (70-74 fps); ours at native's crowd
21.5-24.4 ms (41-47 fps), of which our own systems take 7.07 ms. Streamed pieces cost +3.7 ms at the market as render
objects went from 3,839 to 7,388 (to be re-taken after the frameab fix).

**The rule:** a city adds at most **1.5 ms GPU and 1 ms CPU** over its core alone, at the same spot, hour and crowd.
That is possible because the core reaches 60 first (phase 0), most of a big city is hidden behind its own houses, far
districts are drawn as shells, and people stay in a bubble.

| Lever | What it does | Status |
|---|---|---|
| District cells | full pieces only within ~250 m and in sight; cells beyond unload | new; same code path as battle tiles |
| Far shells | the largest pieces at their lowest LOD, no physics or scripts, from 250 m to several km | built (Looks lane, 2026-10-25); extend to districts |
| Fake-house back rows | native facade-only houses where no one walks | native pieces |
| Occlusion | houses and walls hide the streets behind them. The bake drops the native scenes' editor occluders (`_occ_*`, via `FAR_BACKDROP`) today | **spike:** does the engine's culler use them in our mission? One build and one frameab |
| Render-object cap | visible render objects in the city at or under the core-only count (~7.4k at the market) | per-frame cell budget |
| Instancing | a small house set repeated, no per-entity colour changes | native rule; keep it |
| Physics | district bodies only within ~150 m; the 25-bodies-a-piece cap stays | stream setting |
| People | a ~150 m bubble, tier budget 150-250. Fighters cost ~12 ms per 1,000 on the main thread; civilians are not measured yet | measure in the pilot |
| Interiors | pockets on demand only | built |
| Triumph | 60 fps with up to ~400 live agents; above that the crowd window shrinks | decision 3 |

**Memory and the navmesh.** Epicrotea's core carries ~1,800 navmesh faces a hectare (6,400 on 3.5 ha). At that
density the targets add ~3-4 M faces, taking the world navmesh from 4.7 M to ~8 M (+70 %). That is ~0.4 GB more on disk
and likely as much resident (measure it), and the engine's whole-navmesh scans slow (AttachNavigationMeshFaces is
30-60 ms at 3.55 M faces today). Memory today is 18.2 GB private, against a 22 GB target with battles.

### 5.2 Build size and disk

Rates: about 118 bytes per navmesh face on disk (553 MB / 4.7 M faces), and a 2.6 MB pack per native town.

| Item | Per great city | All 57 at target, per world |
|---|---|---|
| Piece packs (references to native meshes, no new geometry) | ~25-40 MB | ~0.6-0.9 GB |
| Navmesh | ~20-25 MB | ~0.4-0.5 GB |
| Spots, far shells, plan | ~2 MB | ~0.1 GB |
| Builder cache stages | ~60-100 MB | ~2-4 GB, on top of the 28 GB cache |

C: had **50.6 GB free** on 2026-10-25 and a world build needs ~30 GB, so builds stay one at a time. The 1x and 1.5x
worlds each carry their own city data. A full build gains an estimated 2-5 minutes; editing one city costs a few.

### 5.3 Map scale against the engine

Assumed: native horse speed (a ~12 m/s gallop or a ~6 m/s mixed trot); land ~40 km across today; a campaign day of ~47
real minutes at 1x, growing with the scale (RealTimePacing, BIGGER_MAP_PLAN section 7).

| Scale | Map / node | Town to town (median) | Village to town | City room (median) | Town to town ride (gallop / trot) | Across the land | A campaign day's ride (gallop) | Engine and memory (BIGGER_MAP_PLAN) |
|---|---|---|---|---|---|---|---|---|
| 1x | 52 km / 3,256 m | 3.0 km | 1.1 km | 550 m | 4 / 8 min | 55 / 110 min | ~34 km | today; 17-18 GB |
| 1.5x | 78 km / 4,884 m | 4.5 km | 1.6 km | 1,050 m | 6 / 13 min | 1.4 / 2.8 h | ~50 km | being built (cwe_naval_x15); ~18.5 GB est. |
| 2x | 104 km / 6,512 m | 6.0 km | 2.2 km | 1,530 m | 8 / 17 min | 1.9 / 3.7 h | ~68 km | one scene, data only; ~18.5-19.5 GB est.; ground texels 12.7 m (the ring and plates cover the near view) |
| 3x | 156 km / 9,768 m | 9.0 km | 3.3 km | 2,540 m | 12.5 / 25 min | 2.8 / 5.6 h | ~100 km | one scene is ~21-22 GB, too tight beside 2,000-man battles; at 32 x 32 nodes the 2,048 slices allow only 2 layers a node. Region scenes with loading screens are the real route |
| real 1200 | | 10-20 km (markets) | 3-4 km | | | | 48-64 km (Boyer 1951) | |

**Reading it.** The realistic day's ride arrives between 1.5x and 2x (50-68 km a campaign day, against Boyer's
48-64). Village spacing becomes real at 2-3x. Market-town spacing becomes real only at 3.3-6.7x, past what one scene
holds, and city spacing (45-125 km) is out of reach in any single scene. Kingdom Come compresses its geography too.

**Recommendation:** grow to **2x** on one scene. Keep "towns 6 km apart" as the honest compression, and fill the land
between towns with the KCD2 life (VISION.md) rather than with more distance.

---

## 6. The phased plan

| Phase | What the user sees | Work | Lanes | Gate (the user's eye first) |
|---|---|---|---|---|
| 0. The core at 60 | Epicrotea as it is, at 60 fps at native's crowd | the open 7-11 ms (PLAN_LOOKS 5.1): stream-in, far trees, stand-ins, pieces' GPU | Performance | the pair at the gate and the market at 60 fps, or at native's fps |
| 1. Epicrotea pilot (1x world) | Riding in from Marathea: garden walls and villas 500 m out, then a lower town of tower houses, shops and sheds, a forum with a fountain and column, the workshop street, the harbour quarter by the sea gate, then the native walls as the old kastron. About 45 ha, 0.75 km across, 200 people at noon. | plan format; block extractor; placer; street navmesh and zipper; spots; district cells; this doc's measuring script moved into tools/world (`city_extent.py`) | World builder (lead); Towns/people (crowds, spots, 2 house interiors); Performance (cell budget, occlusion spike) | navmesh census joined; nothing floating or sunk at 10 pair spots; at most +1.5 ms GPU and +1 ms CPU over the core alone; a siege at the old walls still opens |
| 2. The Empire's towns | Every Empire town is a city: 10 regional cities of 40-60 ha, the market towns at 15-25 ha, each from its own blocks | plans from templates per tier (hand-tuned for the 10 regionals); villages moved out of outlines; roads run into the suburbs; garden and field rings | World builder; Countryside builder | a ride through 4 Empire towns with no frame over 33 ms and no repeated block within 300 m |
| 3. Diathma, the capital and the triumph | A walled city ~1.2 km across: an outer gate and arch, the Mese through two fora, the harbour linked to its port 430 m away, a hippodrome, an aqueduct from the hills. After a won campaign, the triumph with stands, hangings, captives, the ruler and the army. | outer wall pieces; Mese and fora; hippodrome placement; the triumph event on the procession code; the spectator window | World builder; Towns/people; Performance (event budget) | the user watches one triumph and marches in one; 60 fps with up to 400 agents |
| 4. The other cultures | Varcheg's posad and podil; Quyaz's medina and souq; Sargot's bourg and faubourgs; Hvalvik's wharf; Makeb's rabad and the khan's camp; Battanian ringforts round small towns | the same tool with culture palettes; palisades kitbashed; caravanserais from the module set | World builder; Towns/people | one town of each culture judged beside its native scene |
| 5. Map scale | The same cities with real room: villages 1.6-2.2 km out, towns 4.5-6 km apart, a day's ride of 50-68 km; Zeonica and Lycaron at full size | ship cwe_naval_x15 with the city plans, then the 2x build (BIGGER_MAP_PLAN steps 3-4) | Countryside builder (lead); World builder; Performance (memory) | at most 19-20 GB private; load within today's + 1 minute; a playtest ride between two capitals |

**Order.** Phase 0 and the offline half of phase 1 (the tools and the plan) run together. Phase 1 ships only after
phase 0's gate. Phase 5 can start once phase 2 ships, since cwe_naval_x15 is already being built.

**Feature switches** (the "build without testing" rule): `city_districts`, `city_districts_at=<ids>`, `triumph`,
`triumph_crowd_max`. Off restores today's towns exactly.

---

## 7. Decisions for the user

1. **Map scale.** 2x on one scene (recommended), or 3x and more with region scenes and loading screens (section 5.3).
2. **Churches and mosques.** (a) Keep Calradia religion-neutral, with shrines and the domed keep as the "temple"; or
   (b) add our own churches, mosques and minarets per culture once the editor import works (a chapel blockout exists in
   tools/design/new_assets).
3. **The triumph's frame rule.** Hold 60 fps by capping live agents near 400, or allow 45-50 fps for those 15 minutes
   with a 900-person crowd.
4. **Outer walls.** Scenery with open gates (phases 1-4), or later a second siege at the outer ring as in 1200: the outer
   town first, the citadel last.

**Decided (user, 2026-10-25 ~01:00):** go, in the phased order with the 60 fps gate first; map scale **2x on one
seamless scene**; **our own churches, mosques and minarets** per culture as new assets once the editor import works
(shrines stand in until then); the triumph holds **60 fps with about 400 people** (triumph_crowd_max=400). Outer walls:
scenery with open gates in phases 1-4 (the recommendation; not asked). The performance session may run short unattended
measuring runs for the gate (~10 min each, never while the user plays); every other lane stays on no game runs.
