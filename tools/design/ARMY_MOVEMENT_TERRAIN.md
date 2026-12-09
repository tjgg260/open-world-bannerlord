# How armies and parties move across the ground (R-89)

User, 2026-11-14: "I also want to make sure that armies move realistically - can you make a session to research how
armies and parties would move across the terrain". R-89 extends R-30 (option B, 2026-11-02).

Design, 2026-11-14. **Design complete, 2026-11-14:** every decision taken (D1-D11, section 5); building waits for the 1.5.7 port (build plan, section 6). Research and design only: nothing here is built, compiled or run. Native code was read from the
**1.5.7** assemblies installed on 11-14 (`DefaultPartySpeedCalculatingModel`, `DefaultPartyNavigationModel`,
`SandBox.MapScene`), and the campaign navmeshes were read offline (`tools/navmesh`). Paths are under
`CalradiaWorldEngine/src` unless they start with `tools/`.

This doc builds on [ARMY_MOVEMENT.md](ARMY_MOVEMENT.md) and doesn't repeat it. ARMY_MOVEMENT settles three things: the
clock and scale arithmetic, the march order (`party_column`), and camps (`party_camp`). Here the subject is the
**ground**: what slows a march, where it can cross, which way it goes, and how each kind of party differs.

## 1. For the user, in plain words

**What history says.**
- A large army with its baggage made about 13-24 km a day on reasonable ground. On a good road it went about twice as
  fast as across open country, and about three times as fast as through woods, hills or marsh with carts.
- Small mounted bands without carts made 40-70 km a day, for a few days at a time.
- The train set the pace: ox carts did about 16 km a day and stuck fast in mud.
- Armies set out at dawn and stopped in time to make camp before dark. Winter's short days and the spring floods, not
  rules, are what made a "campaigning season".
- Rivers were the hard part. Bridges and fords were where armies bunched, waited and got ambushed. The classic trap is to
  let the vanguard cross, then strike the rest (Stirling Bridge 1297). Passes worked the same way (Roncevaux 778,
  Myriokephalon 1176).
- Different travellers moved differently:
  - Caravans went road to road, a day's stage at a time, about 25-40 km.
  - Raiders went off the roads and often by night.
  - Nomad hosts rode with 3-5 horses a man and followed the grass.
  - Ships could make 200 km in a good day, but averaged about 50.

**What the game does today.**
- Native slows a party by **20 % in forest, 10 % in desert, 12.5 % while it snows and 25 % at night**. Nothing else
  about the ground matters.
- **Hills cost nothing.** Native has no slope at all.
- Native's paths are **shortest by distance**, so an AI army walks straight through a forest rather than round it on a
  road.
- On top of native, we have:
  - road bonuses: 6-20 %;
  - our road router, which puts parties on roads when the road is nearly as short;
  - mud after rain;
  - snowed-in passes.
- The War Sails map has **no fords at all**. Rivers are walls to campaign parties, so every river crossing on the
  campaign is one of the map's 37 bridge sites.

**What I propose.** Seven parts, each behind its own switch:
1. **The going:** what the ground does to speed, from a small map the world builder writes. It covers the climb, forest,
   marsh, sand, rock and lying snow. Each kind of party feels it differently: carts suffer most, small bands least.
2. **Roads first:** an army takes the road whenever the off-road way is slower, counting the ground, not just the
   distance. This needs about 3 % slack, where today's rule needs 15 %.
3. **Bridges as chokepoints:**
   - A host takes time to file across a narrow bridge.
   - In the world you can catch it half across.
   - Bandits learn to wait at bridges and passes.
4. **The march day:** exactly option B by the real sun, so seasons matter:
   - about 10 marching hours in winter and 17 in summer;
   - a host that pitches camp stops an hour before dark.
5. **Forced marches:** for chasing, fleeing or relieving a siege, an AI host may march into the night. It pays the next
   day with tired men and lost horses.
6. **Kinds of party:**
   - caravans keep to roads and stop at towns;
   - bandits keep off roads and move at night;
   - steppe hosts ride across country.
7. **The far tier:** the dust of a host on the march, seen from far off. This was already planned.
8. **Formations and scouts by danger** (added 11-14 at your question). Every source puts a screen of light horse round
   an army: in front, on the flanks and behind. The baggage moves inside when danger is near. A host in sight of the
   enemy marches slowly, closed up, foot on the threatened side (Richard at Arsuf, 1191). The march order we built
   (`party_column`) has scouts, vanguard and rearguard, but it is the same in friend's and foe's country. The design
   gives it three states:
   - open in friendly land;
   - closed in enemy land, with the train in the middle, flank riders, more scouts and a stronger rearguard;
   - a fighting march when the enemy is in sight.
   Armies on open ground spread into parallel columns that close up when danger comes. AI scouts also count off screen:
   a host without them is surprised more often.

**What it costs.** About 0.1 ms of worker time per campaign tick in all, and about 13 MB of memory at today's map scale.
Nothing extra is shown, and no agents are added.

**Your decisions, 2026-11-14:** "Yes to all decisions, except d3 I want resting if realistic and d4 I do want fords". So:
- D1, D2, D5, D6, D7, D8 and D9 are as recommended.
- **D3: rest.** Hosts halt at midday and take rest days, as often as the sources show (4.10).
- **D4: fords.** These go into the campaign at shallow river reaches, with depth, floods, risk and ambushes (4.11). The
  campaign-navmesh change and what it means for saves are set out plainly in 4.11.
- **One new trade-off for you (D10, section 5):**
  - With rest days and midday halts, a host's average day is further below history's 13-19 km than option B already
    put it. History's figures already include the rest days, and our clock is compressed.
  - War would run at about **37 % of native's pace** (about 31-35 % with D1's terrain), against B's 55 %.
  - It is built as you decided. D10 asks whether you want any make-up for it.

**Two more of your steers, 2026-11-14:**
- *"I'm struggling with this - when I see parties on the map it does look like they're marching slowly"*. Native's size
  rule gives 1,000 men 0.8 m/s and 2,000 men 0.6 m/s, a shuffle. Real soldiers walk about 1.2-1.4 m/s whatever the
  army's size.
  - So the design **separates the walk you see from the distance a day covers** (4.12). Everyone walks at a real gait.
  - A big host covers less ground a day through what really slowed hosts: the hours marched, halts and rest days,
    column length and breaking camp, carts, crossings and terrain.
  - The result is that every party covers about 0.35-0.45 town spacings a day, about 2-3 days a town, nearly whatever
    its size.
  - This answers D10 (section 5), and it's what I recommend.
- *"there should be different paces of March - walking, jogging, and really sprinting when you desperately need to
  catch someone, escape someone, or move urgently"*. There are three paces (4.13):
  - **walk**, the normal march;
  - **quick march**, a fast walk with spells of jogging, horses walking and trotting, costing tiredness, stragglers and
    lame horses over hours;
  - **all-out**, a run or gallop, for minutes, to catch or escape, then exhausted.
  AI parties choose by what they're doing. You set yours with a key. The men in the world really walk, jog and run at
  the pace.

The build plan, in order and by lane, is in section 6.

## 2. What history says

Figures are ranges, not facts. Sources are numbered in section 7, and **[weak]** marks a popular or second-hand source.

### 2.1 Rate by ground

| Ground | Figure | Source |
|---|---|---|
| Large foot host with a train, ordinary ground | 13-19 km a day (8-12 miles); about 19 km a day is "quite fast" | [1] |
| Same, real campaigns | Black Prince 1355: 975 km in 59 days, 16.5 km a day with rests and sacking. 1356: 182 km in 11 days, 16.5 km a day. Henry V 1415: about 420 km in 17 days, 25 km a day, mostly archers and little baggage | [2][3][4] |
| First Crusade, on old Roman roads | About 10 km a day overall, with stops **[weak]** | [5] |
| Roman legion, sustained | 26 km a day for four weeks; Vegetius's drill pace 20 Roman miles (30 km) in 5 summer hours | [6][7] |
| Experimental (Junkelmann) | Men with 45 kg packs crossed the Alps at 25 km a day | [8] |
| Paved road against dry dirt road | About 2.5-3 : 1 for a legion with its train **[weak]** | [9] |
| A walker on and off a path | Off a path, 0.6 of the path's speed (Tobler) | [10] |
| Slope, walkers | 1 hour per 5 km plus 1 hour per 600 m climbed (Naismith). Tobler: speed = 6·exp(−3.5·\|grade + 0.05\|) km/h, which gives 0.84 of flat at a 5 % climb, 0.59 at 15 % and 0.35 at 30 % | [10][11] |
| Terrain multipliers (Dupuy, modern, for formed bodies) | Flat mixed 0.9; rolling wooded 0.6; rugged bare 0.6; rugged wooded 0.4; open swamp 0.4; flat desert 0.95; dunes 0.3 **[weak, read second-hand]** | [12] |
| Weather multipliers (Dupuy) | Light rain or snow 0.8; heavy 0.6; with extreme heat or cold 0.5 **[weak]** | [12] |
| Wagons in mud | A loaded cart made 16-19 km a day on a good day and could be "hopelessly mired" after heavy rain **[weak]**. Civil War trains fell from 16-24 to 8-13 km a day **[weak]** | [13][12] |
| Mountains | Charlemagne's train was wrecked in the Pyrenees in 778, "a very difficult Pyrenean crossing" | [8] |

No medieval source I found gives a number for forest or marsh. The design uses Dupuy's multipliers, marked as a
placeholder, and the Tobler and Naismith rules for slope.

### 2.2 Foot, horse and baggage

| Who | Figure | Source |
|---|---|---|
| Mounted households, no train | 40-70 km a day for days. Harold, 1066: London to Yorkshire, about 300 km in 4 days (mounted household, "day and night"). Louis the German, 844: about 1,600 km in three months, which Flynn calls "almost unbelievably fast" with a train | [14][8] |
| Mongol hosts with 3-5 remounts each | About 22-27 km a day averaged over the 1230s western campaign; Hülegü about 15. A normal advance of 30-40 miles a day and bursts of 100+ km are claimed **[weak]** | [15][16] |
| Baggage trains | "Often moving at a very slow speed of around ten miles a day"; laden carts at 3 mph is "far more likely" than 4. Ox wagons 16-19 km a day, mule or horse wagons about 32 **[weak]** | [8][13] |
| Pack animals | A pony carried about 110 kg in panniers, about 40 km a day, in trains of 12-40. A mule carried about 115 kg for 40 km a day, sustained (US manual, 1914) | [17][18] |
| Wagons per men | Romans 1 mule per 6-8 men; 17th century 1 wagon per 8-15 men; Civil War rule 20 wagons per 1,000 | [1][12] |
| Column length | A 10,000-man army is about 8 km of road, and the tail starts 2-3 hours after the head. A 3,000-man brigade with wagons is 2.4 km; about 80 wagons a mile | [1] |
| Forced marches | 40 km in a day is a forced march; 56 km in a day "in some cases"; Vegetius's full step is 24 Roman miles (35 km). Black Prince 1356: his hardest day was 40 km, and the baggage was left behind four days later. Marches in 1355 "cost horses" | [1][7][3] |

### 2.3 Seasons and weather

- **The season** was set by grass and roads. Carolingian armies set off from the spring assembly [8].
- **Floods:**
  - In 841 the Seine was too high to cross, with bridges and boats gone.
  - In March 842, freezing floodwater stopped Charles the Bald [8].
  - In 1356 the Loire ran too deep and fast to ford, and with the bridges broken both English armies were stopped [3].
- **Winter:**
  - Rivers froze and could be crossed on foot (873-74) [8].
  - The Mongols waited for winter to cross Rus rivers and marshes on the ice (Ryazan fell in December 1237) [19].
  - An army caught by snow on the way home was in "dire" straits [8].
- **Day length** is the quiet driver. At this world's latitude (46°, `sun_latitude`), from civil dawn to civil dusk is
  9.8 hours at midwinter, 13.2 at the equinox and 17.0 at midsummer. That is our arithmetic.

### 2.4 Rivers, bridges, passes and route choice

- **Fords:**
  - Rule-of-thumb depths: knee to waist for foot (0.5-1.1 m), up to the saddle for horses (about 1.2 m), and axle-deep
    for carts (0.6-0.8 m) on a firm bed **[weak: no single source]**.
  - Blanchetaque (24 August 1346) was a tidal ford, knee-deep at low tide. The English waited hours for the ebb and
    crossed under fire **[weak, popular accounts]** [20].
- **Bridges:**
  - Stirling Bridge (11 September 1297) took two horsemen abreast. The whole English army needed "several hours" to
    cross, and Wallace struck when part of it was over **[weak]** [21].
  - Barbarossa drowned at the Saleph in 1190, a reminder that cold mountain water kills armoured men [22].
- **Defiles:**
  - At Roncevaux (778) the Basques struck the rearguard and baggage after the main body had passed (Einhard).
  - At Myriokephalon (1176) a column strung out with a huge train in a defile was hit in rear and flank.
  - At Kleidion (1014) a wall blocked the pass, and a flanking force over the mountain broke it.
  - Byzantine manuals (*De velitatione*) say to seize the heights and the pass exits, take local guides, and shadow an
    enemy column to strike it when it is slowed by plunder or a crossing [23].
- **Choosing the route:** surviving Roman roads first; valleys and rivers for water, forage and grazing; forest and marsh
  avoided, as slow and good for ambush; guides and itineraries (Vegetius 3.6; Byzantine stage lists) [23][24]. A host
  of about 10,000 with horses can't stay in one place more than a few days [24].

### 2.5 The march day and the order of march

- **The day** [23][24]:
  - Out at or before dawn.
  - A midday halt to water the horses.
  - Camp early to mid afternoon, to forage and set the watch before dark.
  - **Rest days, real campaigns:**
    - **Black Prince 1355**, the way out: about **one rest day for every two marching days**, at about 21 km a marching
      day. The way back: **19 marching days and 5 halts in 24 days**, about **one rest in four or five**, at about
      24 km a marching day. He rested at captured towns and when the weather was fine [2][49].
    - **Richard I, Acre to Arsuf, 1191:** about 100 km in 17 days, **resting on seven of them**, under constant attack
      in the August heat [50].
    - **First Crusade:** Nicaea to Antioch, about 1,200 km in nearly four months, about 10 km a day with all stops [50].
  - **What triggered a rest:** a hard stretch behind them; sacking or foraging a place; waiting for a flood to fall
    (Flynn's 841-842 cases) [8]; harassment, heat and the wounded (Arsuf). No source I reached gives Sunday rests for
    armies as a rule.
  - **The midday halt:** Vegetius's march is "5 summer hours" [7]. At Arsuf Richard marched **only in the mornings**,
    halting at water [25]. Camel caravans in heat rested through the day and went by night [27].
  - A big camp takes 1-2 hours or more to pitch **[weak]**.
- **The order:**
  - Scouts ahead, then vanguard, main body, baggage and rearguard, with flank guards on open sides.
  - Under threat the order closes up, and the baggage moves inside or to the safe side. At Arsuf (1191) the baggage went
    seaward, the foot landward, with the Templars leading and the Hospitallers at the rear [25].
  - The Strategikon keeps the baggage apart and puts it in the middle when enemies are near [26].

ARMY_MOVEMENT section 2 already builds this order (`party_column`).

### 2.6 Kinds of party

| Kind | Figure | Source |
|---|---|---|
| Pack trains and carters | 15-25 miles (24-40 km) a day carrying 135-180 kg, on short good stretches; about 16 km a day on long trips. Ponies about 40 km a day **[weak]** | [17][12] |
| Camel caravans | 3-5 km/h for 8-14 hours, **at night in hot weather**; loads about 160 kg on long hot journeys. About 32-48 km a day. Caravanserais about 32-48 km apart, a day's stage **[weak]** | [27][28][29] |
| Pilgrims and walkers | Sigeric, 990: Rome to Canterbury in 79-80 stages of about 20 km. Roman walkers about 25 km a day | [30][31] |
| Messengers | English king's messengers on foot about 50-55 km a day. One horse 32-40 km a day, with changes 48-64 **[weak]**. Roman couriers about 75 km a day. The Mongol yam had stations every 40-48 km, with claims of 200-300 km a day **[weak]** | [32][33][31][34] |
| Raiders | Border reivers rode by night on hill ponies by pathless ways, autumn to spring, and lay up by day. 100-130 km in a day is plausible, more is exaggerated **[weak]**. Magyars were all mounted with no train | [35][36] |
| Ships | Skuldelev 1 replica: best day about 200 km, but its whole 189 nm trip averaged about 50 km a day | [37] |
| River boats | Towed barges 15-17 km a day; the Rhine downstream 50-60. Dugouts about 20 km upstream and 40 downstream. Wagon haulage cost over 10 times as much as river | [38][39] |
| Rus river route | Seven Dnieper rapids passed by portage: boats unloaded and walked, the last carried about 10 km, under threat of Pecheneg attack | [40] |

### 2.7 Formations of march and scouts

**The screen.** Every source puts a screen of light troops round the army, in front, on the flanks and behind, and
keeps it out all the time in hostile country.
- **Distances, Strategikon of Maurice** [41]:
  - XII.B.19: light infantry with a small cavalry unit about **1 mile** ahead, and cavalry patrols to the front and
    rear.
  - IX.3: patrols out in all directions, relieved at intervals, and spaced so that an enemy slipping past one meets the
    next.
  - XI: against steppe enemies, scouts "at some distance from all four sides".
  - I.3, I.9: quartering parties ride **a day ahead** for water and forage.
- **Flank and rear guards** (Strategikon XII, the mixed formations): about **1,000-1,200 men on each flank** and
  **about 500 in a square at the rear**, for an army of several thousand. Medieval armies kept the same three parts:
  vanguard, main body and rearguard. Crécy had the Prince, the King and Northampton; Hattin had Raymond, the King, and
  Balian with Joscelin [42][43].

**The order changes with danger** (Strategikon IX.3, XII.B.18) [41]:

| Danger | Order |
|---|---|
| Friendly or quiet country | Baggage trails the army; the column is loose |
| Enemy near | Baggage moves **into the middle**, light troops on all four sides of it, especially the rear; horses led in the centre |
| Battle likely | Wagons a **full bowshot** behind the foot, leaving room for the foot to form line |
| In sight and harassed: the fighting march | **Arsuf, 1191** [25]: twelve corps of about 100 knights. Templars at the head, Hospitallers with the Turcopoles at the rear. Foot on the landward flank, crossbowmen outermost and taking turns on the exposed side. Baggage on the seaward side, the fleet alongside. Short marches, mornings only, halts at water. A picked squadron rode up and down the column |

**Several columns.**
- **Dorylaeum, 1097:** the crusaders split into two columns about 5 km apart "to simplify supplies", and the Turks hit
  Bohemond's alone at dawn [44].
- **Hungary, 1241:** the Mongols came in three columns (Kaidu north, Batu and Subutai centre, Kadan south) that
  converged by mid-April [16][45].
- **1356:** an English chevauchée moved in three divisions across a broad band of country [3] **[weak on the width]**.
- Rule: split to feed and to move fast; converge to fight. Failing to converge in time is the classic loss.

**When scouting failed.**
- **Myriokephalon, 1176:** the vanguard didn't clear the heights. The column was about 10 miles long with about 3,000
  wagons [46] **[weak]**.
- **Poitiers, 1356:** the French lost track of the English, and a French rearguard of about 700 men-at-arms was caught
  without helmets. The English had scouts watching King John [47] **[weak]**.
- **Dorylaeum, 1097:** Bohemond saw Turkish scouts shadowing him, but had no forward screen of his own [44].

**Camps** (Strategikon XII.22, IX.3) [41]:
- Wagons in a ring, then a ditch 5-6 ft wide and 7-8 ft deep, then caltrops; gates guarded by the nearest unit.
- 300-400 ft clear inside the wagons, so arrows can't reach the tents.
- Nobody passes between the evening dismissal and reveille.
- Cavalry patrols at night.
- When the enemy is near: outposts a short way out, kept apart and moved often, and the horses kept inside, not
  grazing.
- No source I reached gives picket distances in km.

**Not found:** men abreast on the march, the Praecepta's hollow square (McGeer [48]: infantry in a hollow square with
the baggage inside, from secondary summaries only), Turcopole or hobelar numbers, Mongol screen distances, and
signalling.

## 3. What we do today, and the gaps

### 3.1 Native 1.5.7 (read on 11-14)

`DefaultPartySpeedCalculatingModel.CalculateFinalSpeed`, land parties:

| Effect | Factor | Note |
|---|---|---|
| Forest face | −20 % | Eased by the ForestKin perk (≥ 75 % on foot) and the Battanian feat |
| Water, River, UnderBridge, Bridge and Fording faces | −30 %, labelled "Fording" | Only on those face types |
| Desert and Dune faces | −10 % | Not for Aserai (feat), and eased by DesertBorn |
| Plain and Steppe faces | 0 | The Pathfinder perk bonus |
| Snowing or blizzard at the position | −12.5 % | **Only while it falls**: no lying snow. Sturgian feat |
| Night | −25 % | NightRunner and DayTraveler perks |
| Base speed (`CalculateLandBaseSpeed`) | Size, cavalry +30 % share, mounted foot +15 %, cargo, herd −40 %, wounded, prisoners, morale | When the map is Wet, the cavalry and mounted-foot bonuses lose 30 % |

`SandBox.MapScene.GetPathBetweenAIFaces` takes excluded face ids, one global cost multiplier and a land-to-sea switch
cost. **There is no per-terrain cost.** Paths are shortest by distance over the walkable faces.

`DefaultPartyNavigationModel`: land parties walk Plain, Desert, Snow, Forest, Steppe, Swamp, Dune, Bridge, Fording and
Beach. **There is no slope anywhere in the campaign.**

**The War Sails navmesh, counted offline on 11-14** (`NavalDLC/SceneObj/Main_map/navmesh.bin`; map units², km² at
50 m a unit):

| Face type | Area | Note |
|---|---|---|
| Plain | 351 km² | |
| Mountain | 296 km² | A wall |
| Forest | 121 km² | |
| Desert | 93 km² | |
| Steppe | 80 km² | |
| River | 22 km² | A wall to land parties |
| RuralArea | 9 km² | |
| NonNavigableRiver | 4.3 km² | A wall |
| UnderBridge | 1.4 km², 75 faces | The 37 bridge sites |
| Fording, Swamp, Dune, Snow, Bridge | **none** | |

**How native handles crossings, saves and its caches** (read 11-14 in the 1.5.7 code; this governs fords):
- **A face's terrain type is its navmesh group id.** `MapScene.GetFaceTerrainType` returns `PathFaceRecord.FaceGroupIndex`.
  At map load, `MapScene.DisableUnwalkableNavigationMeshes` calls `Scene.SetAbilityOfFacesWithId(type, false)` for every
  invalid type. That switches whole groups on and off, never single faces. The path calls' `excludedFaceIds` are group
  ids too.
- **Saves don't hold faces or paths.**
  - A party's position, its target and its move point are each a `CampaignVec2`: a point plus an on-land flag.
  - The face is looked up from the point when it is needed (`CampaignVec2.Face`).
  - `MobileParty.Path` is not saved. After a load each party re-paths (`ComputePathAfterLoad`).
- **Settlement distances come from a shipped cache.** The files are
  `NavalDLC/ModuleData/DistanceCaches/settlements_distance_cache_{Default,Naval,All}.bin`, 3-5 MB each. They hold
  distances between every pair of settlements, neighbour lists, and **the closest settlement to every navmesh face, by
  face index**.
  - `NavigationCache.Deserialize` reads the scene and navmesh CRCs **and ignores them**.
  - Native can rebuild the cache itself: `GenerateCacheData` then `Serialize`.

SandBox's own map has 62 Fording faces, but War Sails replaced them with bridges. So:
- on the shipped map, **campaign parties cross rivers only at bridges**;
- **no native marsh, dune or lying-snow ground exists**;
- the parties walk on a bridge's deck face, which is Plain or Desert, so native's −30 % "Fording" probably never applies
  to them (**not checked in a game**);
- in the shipped world (`hyw`), the road graph has **139 bridge segments, 120 pass segments and 7 ford segments**. The
  fords are on T3 tracks, over NonNavigableRiver bands up to 40 m wide, and are the player's only today
  (ROADS_DESIGN 5.4).

### 3.2 Ours

| Piece | Where | State |
|---|---|---|
| Road speed: T1 +20 %, T2 +12 %, T3 +6 % (a village track's grows with the keeper's Roads and Paths); forest's −20 % cancelled on a road | `Gameplay/Roads/RoadSpeed.cs` | On (`roads_speed=1`) |
| AI on roads: Dijkstra on the road graph, taken if its time ≤ native path's length × 1.15 | `Gameplay/Roads/RoadRouting.cs` | On (`roads_ai=1`, `roads_ai_slack=1.15`). **Native's side of the comparison is plain distance**, with no forest or slope counted |
| Mud: −10 % or −20 %, lingering after rain, halved on roads, forest and steppe | `Gameplay/Weather/WeatherEffects.cs` | On (`weather_effects=1`) |
| Snowed-in pass: −40 %, blizzard −60 %, on road segments flagged `pass` | same | On (`pass_snow=1`) |
| Road graph flags: `bridge`, `pass`, `ferry`, `ford` (T3 tracks, the player's only) | `RoadNetwork.Segment`, `tools/world/roads.py` | Data in the world |
| Road tier raster, 25 m cells, read lock-free by workers | `RoadNetwork.TierAt` | **The model for this doc's going raster** |
| The player's mount off road: held to 85 % in forest or on slopes over 15° | `RoadMountCap` | On |
| Night halt (option B), march order, camps | ARMY_MOVEMENT 5 | `march_day` not built; `party_column` and `party_camp` built, off |
| March order as built (`party_column`) | `Party/PartyPresence.Column.cs` | Scouts (1 per 60 men, at most 4, riders only; a caravan 1) at 170 m and 250 m ahead and 70 m ahead and 90 m out on each flank; then vanguard, command, foot, archers, the train, rearguard. 4 abreast on a road, up to 6 off it; 7 m between parts. A man out of place catches up at 3.2 m/s at least. **Laid out the same whatever the danger** |
| Native scouting | `DefaultMapVisibilityModel` (1.5.7) | A party's spotting range is 12 map units by day and 6 at night (600 m and 300 m at 1x), raised by the scout's Scouting skill and perks. A party in forest is 30 % harder to see |
| Ambushes and spotting in the world | `Ambush/Ambushes.cs`, `Detection.cs`, `AmbushSites.cs` | Bandits lie in wait at banks and blind bends near their hideouts. Spotting, both ways, by distance, light, line of sight, posture, group size and alertness: scouts and sentries are alert, men marching are not. Spotted first, the surprise is lost |

### 3.3 The gaps

1. **No slope.** A host climbs a 20 % hill as fast as it crosses a meadow. History and Tobler say it climbs at half the
   speed.
2. **No marsh, sand or lying snow** on the shipped map, because the face types aren't there. Our builder knows the ground
   (its roles, flora and heights), but the campaign never reads it.
3. **Route choice by distance.** An AI army takes the forest shortcut. RoadRouting's 1.15 slack rescues some trips, but
   it still compares the road's time against a ground-blind distance.
4. **Bridges are free.** A 2,000-man army files over a two-abreast bridge as if it were a point. Nothing makes a crossing
   an opportunity.
5. **Every kind of party feels ground alike.** Native's only differences are cavalry and perks. Carts (which don't exist
   yet), small bands and camels are all treated the same.
6. **Season shows only as snowfall.** Day length will matter once `march_day` is built by the real sun (section 4.4).
7. **No forced march** for the AI, and none at a cost for anyone.
8. **The march order ignores danger.** A host in enemy country, or with horse archers in sight, marches as it does at
   home: train at the back, no flank guards, the same few scouts.
9. **AI scouts are for show.** Off screen, a lord with twenty riders and one with none notice an enemy alike.
10. **An army is one long file.** ArmyColumn puts members one behind another, even across open steppe.

## 4. The design

**Rules this design keeps:**
- **Option B** (R-30): halt at night everywhere, today's walking speeds, and war at about 55 % of native's pace with B's
  balance patches.
- **Seen = simulated:** the column is at the campaign position, and there is no second speed near the player
  (ARMY_MOVEMENT 1, option F rejected).
- **Distance is abstract and gait is real:** a day's march is about one town spacing, whatever the map's scale.
- **The frame budget:** every per-tick piece runs in the campaign's existing parallel speed postfix. It allocates
  nothing, takes no locks, and reads only immutable data published by the main thread (the `RoadNetwork.Published`
  pattern).

**A crossing costs game hours equal to historical hours.** The compressed clock plus real column lengths can't be
reconciled exactly: a 1,000-man column that is really 1 km long would take 12 real minutes, which is 6 game hours, to
pass a point. So the campaign charges a crossing what it cost historically, in game hours. In the world, the shown column
crosses at its own pace and closes up after. This is the same compression ARMY_MOVEMENT accepted for column length.

### 4.1 The going (`march_going`)

**Data:** a **going raster** written by the world builder beside `road_tier_<scene>.png`. It has 25 m cells in map
metres (50 m at 2x) and two layers:
- `going_ground_<scene>.png`, 8 bits a cell, the ground class:
  - 0 open (meadow, field, steppe, beach);
  - 1 forest, from the campaign's Forest faces and our forest roles;
  - 2 marsh;
  - 3 sand sea / dunes;
  - 4 rock / scree;
  - 5 settlement;
  - plus 2 bits: lying snow in winter (above the snow line) and lying snow in autumn and spring.
- `going_grade_<scene>.png`, two signed bytes a cell: the height gradient (dh/dx, dh/dy × 100, clamped to ±127), taken
  from heights smoothed over 100 m, so a party's grade isn't noise.
- The builder already has all of it: the heights, the roles (`native_ground.py`: sand, forest floor, rock, the swamp
  group) and the campaign face types (`road_data.terrain_raster`).
- **Marsh is the hole.** The world has no marsh mask, only the swamp group's palette. The proposal is to mark as marsh
  any cell in a swamp-group region that is within 2 m above its river or lake water and under 2 % grade. That's S5's
  builder, so I'll ask through the coordinator.
- **Size:** 2,080² cells at 1x is 4.3 MB of ground and 8.7 MB of grade, about 13 MB in all. At 2x, with 50 m cells, the
  same. It is read with `System.Drawing`, as the tier raster is.

**Rule:** a postfix beside `RoadSpeed.SpeedPostfix` on `CalculateFinalSpeed`, one factor:

```
f = clamp( Π_i (1 − k_kind,i · (1 − g_i)) , 0.25, 1.10 )
```

- `g_i` is each effect's factor for a foot host;
- `k` is the party's sensitivity to that effect (the table after this one);
- the effects are the ground, the slope along the party's heading, and lying snow.

Mud stays in `WeatherEffects` (built), with its sensitivity for carts added. On a road the road is the ground: the ground
class is ignored, the slope is the road's own (the builder's roads hold a sustained grade), and lying snow is trodden.

| Effect | Native today | g, foot host | Basis |
|---|---|---|---|
| Open ground | 1.0 | 1.0 | The baseline both share |
| Forest (off road) | 0.8 | **0.8**, kept | Native's; Dupuy wooded 0.6 for rough wooded ground |
| Marsh | none on this map | **0.5** | Dupuy open swamp 0.4 |
| Sand sea / dunes | 0.9 (Desert faces) | **0.65** dunes; 0.9 flat desert, kept | Dupuy dunes 0.3 is for vehicles; men and beasts do better |
| Rock / scree | 1.0 | **0.7** | Dupuy rugged bare 0.6 |
| Climbing, grade g along the heading | 1.0 | **Tobler's ratio**: 0.84 at 5 %, 0.70 at 10 %, 0.59 at 15 %, 0.50 at 20 %, 0.35 at 30 % | [10][11] |
| Descending | 1.0 | **min(1, Tobler)**: 1.0 down to −10 %, 0.70 at −20 % | A column doesn't run downhill; carts brake |
| Lying snow, off road | 0.875 only while snowing | **0.75**; 0.9 on a road | Dupuy light snow 0.8 |
| Snowing now | 0.875 | 0.875, kept | Native's |
| Mud | Built: 0.9 / 0.8 | Built | [12][13] |

**Sensitivity `k` by kind** (1.0 = feels it as a foot host):

| Kind (read from the roster) | Forest | Marsh | Dunes | Rock | Slope | Snow | Mud | Why |
|---|---|---|---|---|---|---|---|---|
| Foot host | 1 | 1 | 1 | 1 | 1 | 1 | 1 | Baseline |
| Mounted (≥ 50 % riders, no carts) | 1.3 | 1.5 | 1 | 1.3 | 0.8 | 1 | 1 | Riders in woods and bog are worse; horses climb well. Native's Wet penalty on the cavalry bonus stays |
| With carts (`party_column_train` carts, when built: ARMY_MOVEMENT 5 item 4) | 1.5 | 1.6 | 1.5 | 1.5 | 1.3 | 1.2 | 2.0 | The train sets the pace and bogs in mud [8][13] |
| Small band (< 40 men, no carts) | 0.7 | 0.7 | 0.7 | 0.7 | 0.8 | 0.8 | 0.7 | No column to wait on; goes where hosts can't |
| Camel caravan (Aserai caravan) | 1 | 1.5 | **0.3** | 1 | 1 | 1 | 1 | Camels on sand [27] |
| Khuzait host on steppe | n/a | 1 | 1 | 1 | 1 | 1 | 1 | Native's Khuzait cavalry bonus already covers it |

Native's perks and feats (ForestKin, Battanian forest, Aserai desert, Sturgian snow) **keep working**: the postfix only
adds what native lacks. For forest it does not replace native's −20 %. It multiplies only the extra
`(k − 1) · 0.2` for mounted and carts.

**Checks against history, our arithmetic.** A 300-man foot host makes a day's march on open ground under option B.
- **On a T1 road:** ×1.2. History says a road gives 2-3 times open country. We give 1.2 times on the road, and 0.5-0.8
  times off it on bad ground, which is a 1.5-2.4 : 1 spread.
- **Up a long 10 % valley climb:** ×0.7, so a pass takes the day it took.
- **Through forest with carts:** 1 − 1.5 × 0.2 = 0.7.
- **Marsh with carts:** 1 − 1.6 × 0.5 = 0.2, clamped to 0.25. In effect "go round", which the router then does (4.2).

**Cost per tick:** two raster byte reads, a dot product of the grade with the party's heading, and a few multiplies.
Under 100 ns a party. For about 1,500 land parties a campaign tick, that's about 0.15 ms of worker time, spread over the
parallel tick, and none on the main thread. It allocates nothing. The heading is read from the party's path (next corner
minus position).

**Offline tests (xUnit, `CalradiaWorldEngine.Tests`):**
1. `GoingFactor`:
   - open, flat, any kind = 1.0;
   - each table row's value;
   - the clamp at 0.25 and 1.10;
   - roads ignore the ground class and use the road's grade;
   - native's forest isn't counted twice.
2. Tobler's ratio matches the formula at −30 % to +30 %, and falls as the climb rises.
3. Kind is read from rosters: fixture rosters give foot, mounted, small, camel and carts.
4. Rasters: a fixture PNG round-trips; reading outside the map gives open and flat; the grade's sign convention is
   north-east positive.

A builder gate (`going_gate.py`) checks the census: share of cells by class; marsh under 3 % of land; no marsh on a road;
every road cell's grade within its tier's limit.

### 4.2 Roads first (`march_route_going`)

Change one line of RoadRouting's rule. Today it compares the road route's time with **native path length / 1.0**. Instead
it compares with **native path time on the going**: the native path is sampled every 50 m, and each sample's length is
divided by the going factor at that point (the same function as 4.1).
- With ground counted, the slack can drop from 1.15 to **1.03** (a decision). That is about what a commander's habit
  costs.
- When the road is quicker on the real ground, the host takes it.
- When the off-road way is genuinely quicker (open steppe, a meadow shortcut), it doesn't.

**Off-road detours** come in one later step, not in this one. Native's distance-only path still cuts through a marsh
when there is no road near. A second postfix can make a cheap correction: if a native path crosses more than 300 m of
going below 0.5 (marsh, scree), add those faces to `excludedFaceIds` and ask again once. Native's path call already takes
that list. **Not built, not costed; flagged in 5.**

**Steppe and raiders:** Khuzait parties on Steppe faces and bandits (already `RoadRouting` skips them) keep native paths.

**Cost:** paths are computed rarely, a few a second at most across the map. Each sample is a raster read, and a 10 km
path is 200 samples. It runs in the existing postfix on the worker and allocates nothing.

**Offline tests and census:**
- Unit: the time along a polyline on a fixture raster; the route choice at slack 1.03 against 1.15 on fixed cases (road
  through a valley against a forest shortcut).
- **Census, in Python on the built world, before any game:** for every pair of settlements within 3 town spacings, the
  road route's time against the straight native-like path's time on the going.
  - Report the share taking the road, at slack 1.15 blind against 1.03 with the going.
  - Report the change in mean trip time.
  - **This census is also the calibration in decision D1.**

### 4.3 Bridges and passes as chokepoints (`march_crossings`)

**Where:**
- **Bridges:** `RoadNetwork.Segment.IsBridge` (the 37 War Sails sites), plus the UnderBridge faces (75), which mark a
  site even where no road crosses.
- **Passes:** `IsPass` segments.
- **Fords:** none on the War Sails campaign today (3.1). You chose to have them (D4): 4.11.

**The crossing cost** in game hours = historical hours:
- It is charged as a **halt on the far side** while the tail closes up. This is what real hosts did: re-form after a
  crossing.
- A halt is the party holding position for that time (as `AiCamps` holds, for minutes, not hours).
- No speed factor is used, so a party passing a bridge mid-tick isn't missed.

| | Foot | Riders | Carts |
|---|---|---|---|
| Throughput, men an hour (each abreast lane: 2.2 m ranks at 1.3 m/s, about 0.6 ranks a second) | 2,100 a lane | 1,000 a lane | 240 a lane (one cart each 15 s) |
| Lanes on a bridge | T1 road: 4; T2: 3; T3 or old bridge: 2 | Half the foot's | 1 |
| Halt = extra time over the open road's 4 lanes | `men × (1/thr_bridge − 1/thr_road)` + carts / 240 | | |

**Examples, our arithmetic:**
- 300 foot on a 2-lane bridge: +2 game minutes.
- A 1,000-man army with 25 carts: +7 minutes, +6 minutes more for the carts.
- A 10,000-man host at Stirling (2 lanes, 3,000 of them riders): about 2.5 hours, the same order as the "several hours"
  of [21].
- So for our party sizes the halt is small on the campaign. A crossing matters as a place (the ambush hook), not as lost
  time.

**A pass** has no halt. Its going is its slope, and the snowed-in rule is built.

**The ambush hook.** It needs no new combat code:
1. **In the world, near the player:**
   - The shown column (`party_column`) narrows to the bridge's lanes, so it stretches. The head waits on the far bank;
     the tail is still on the near side or on the deck.
   - A fight takes the men as they stand (`OpenWorldBattles.AdoptPresent`). An ambush at a bridge therefore really does
     catch a host split by the water.
   - Deploying takes the time it takes (ARMY_MOVEMENT 3).
   - The tail closes up after: a man out of his place walks up at 3.2 m/s at least (`ColumnCatchPace` in
     `PartyPresence.Column.cs`).
2. **Off screen (`march_crossings_sim`, its own switch):**
   - Applies when a party is attacked while astride a crossing (the halt is running, or it is on a bridge segment) by an
     enemy that **took the initiative**: native's `MapEvent` attacker, not a meeting engagement.
   - The defenders' simulated strike power is scaled by the share of the host across, a third to two-thirds by elapsed
     halt time. This is a postfix on `DefaultCombatSimulationModel.SimulateHit` for the defending side.
   - It is the auto-resolve's only change.
3. **Bandits and raiders learn the sites (`march_lurk`):**
   - A bandit party idle near its hideout picks, once a game day, a lurk point within its patrol radius: 150-300 m off
     the far end of a bridge, or inside a pass segment, on a road its prey uses.
   - It waits there half the day.
   - Native already springs on what passes near (`Ambushes`). This only puts the bandits where history puts them.
   - The player hears of it from scouts (`Scouts.cs`) and sees it in tracks (FIELDCRAFT 2).

**Cost:**
- The halt check is a segment flag read in the speed postfix: once a party enters a bridge segment, it is written into a
  lock-free per-party slot (the `RouteSet` pattern), and the halt is applied on the main thread at the hourly tick.
- The lurk choice is a daily per-bandit tick on the main thread: about 300 bandit parties, each a nearest-node query.
  That is under 1 ms a game day, spread over the day.

**Offline tests:**
- The halt formula's rows above, including Stirling's.
- A party on a bridge segment is flagged once per crossing, not per tick.
- The simulation's scale stays within [1/3, 2/3] and is 1 when not astride.
- A lurk point is on the far side of the bridge relative to the road's busier end (fixture graph).

### 4.4 The march day (`march_day`, R-30's build, by the sun)

ARMY_MOVEMENT 5 item 1 already specifies `march_day`: a postfix, ×1 by day and near 0 at night, not while chasing or
fleeing. This doc fixes **when night is:** the shared `Darkness.IsDark` (sun below −6°, `WorldClock`, by season and
latitude), not a fixed clock hour.

| At 46° (`sun_latitude`) | Civil day | Marching (B: until dark) | Marching, a host that camps (stops 1 h before dark) |
|---|---|---|---|
| Midwinter | 9.8 h | 9.8 h (0.41 of the day) | 8.8 h |
| Equinox | 13.2 h | 13.2 h (0.55) | 12.2 h |
| Midsummer | 17.0 h | 17.0 h (0.71) | 16.0 h |

- **The mean over the year is 0.55**, which is exactly B's figure. So B's balance patches stand.
- The season comes for free: **winter marches are 40 % shorter than summer's**. The campaigning season emerges from the
  sun, with no rule needed.
- `party_camp` already pitches from early evening. That should become **an hour before dark** by the same sun, not the
  routine clock's evening.
- **Midday halts and rest days:** you chose them (D3). They are in 4.10, with what they do to the pace.

**Offline tests:** the marching window by date at 46° matches a table; `IsDark` against the sun's altitude; chases and
flights are exempt.

### 4.5 Forced marches (`march_forced`)

History: hosts marched into the night or past 35-40 km a day when they had to, and paid in horses and stragglers [1][3].
- **When:** an AI party may march on past dark for up to 3 hours if it is:
  - chasing (`EngageParty`) or fleeing;
  - going to a besieged friendly settlement (relief);
  - in an army whose leader is behind its gathering time.
  Native's −25 % night penalty applies.
- **The cost**, next day:
  - **−15 % speed** (tired men), shown as "Forced march" in the speed tooltip;
  - **1 % of riders' mounts lost** and **1 % of the foot left behind**, as wounded. Native's roster calls, once, at
    dawn.
  - Two forced nights running double it.
- **The player:** his own fatigue already exists (`Gameplay/Survival`). Nothing changes for him.
- **Cost:** a per-party byte (tired and nights) in the existing save JSON pattern; checked hourly on the main thread for
  parties that marched past dark.

**Offline tests:** who may force; the window is at most 3 h; the cost rows; two nights double; it resets after a rested
night.

### 4.6 What each kind of party does

| Kind | Route | Day | Ground | Crossings |
|---|---|---|---|---|
| Lord's host, army | Roads first (4.2) | B; camps 1 h before dark | Foot, mounted or carts by roster | Halts at bridges; the march order closes up near enemies (built) |
| Caravan | **Road only where a road reaches** (slack 1.5, not 1.03): merchants kept to the roads [17] | B. **Stages:** if a village or town on its route can be reached before dark, it stops there for the night instead of camping (Sigeric's stages, caravanserais [29][30]) | Mule train; **Aserai camel caravans** use the camel row | Halt as foot |
| Aserai caravan in summer desert | Roads | **Decision D5:** by night and rests through midday (history [27]), or B like everyone | Camel | |
| Villagers | Native's short hops; `MarketSteer` out at dawn (ARMY_MOVEMENT 6) | B | Small band | n/a |
| Bandits, raiders | Off road (built); lurk at bridges and passes (4.3) | **Decision D2:** keep marching at night with native's −25 % (reivers, history [35]), or halt as B says | Small band, so least slowed | Their trade |
| Khuzait hosts | Native paths on steppe (no roads to speak of); roads elsewhere | B | Mounted; native's Khuzait bonus | Halt as riders |
| Messengers, lone lords (≤ 20 men, mounted) | Roads first | B | Small band | Negligible halt |
| Ships (War Sails) | Native's sea model | **Decision D6:** sail on at night on open sea, put in at night on coastal sea (history [37]), or never halt at sea (native) | n/a | n/a |

The per-kind differences are mostly lookups in the 4.1 table and one routing number. The caravan "stage" choice is an
hourly main-thread check for caravans within 2 hours of dark: a nearest-settlement query on the road graph.

### 4.7 What's seen (ties to ARMY_MOVEMENT 3)

- **Near (under 700 m):** the column shows the ground. It narrows on bridges and in passes, and slows visibly uphill,
  because its campaign position does, and the walkers follow it. No new agents.
- **Far (over 700 m), ARMY_MOVEMENT 5 item 3:** dust over a marching host by day, more on dry ground and none after rain
  (the `WeatherEffects.Mud` state), and standards. Unchanged, still to build.

### 4.8 Formations and scouts by danger (`march_order_threat`, `march_scouts_ai`, `march_broad_front`)

**The scale of the screen.** The map is compressed about 5-7 times: a 3 km town gap stands for 15-20 km. A Strategikon
screen 1 mile out (1.5 km) compresses to **220-320 m at 1x**, and 450-640 m at 2x.
- So the built scout places (170-250 m) are already about right at 1x, and sit inside the full tier's 350 m, where men
  are shown.
- At 2x the forward scouts go out to the edge of what's shown. Beyond 350 m only a few representatives are drawn.
- The quartering party "a day ahead" is the next town, which a host's harbinger reaches first. It is not shown.

**Three states**, picked for each party once a game hour on the main thread, and when a hostile party first comes within
spotting range:

| State | When | The column in the world (`party_column`) | The campaign |
|---|---|---|---|
| **Open** | Own or allied land, no hostile party within 2 × spotting range | As built: train behind the main body, scouts as built | Nothing |
| **Closed** | Enemy land (the nearest town or castle belongs to a faction at war), or a hostile party within 2 × spotting range | Gaps between parts halved. **Train to the middle**, between command and foot. **Flank riders:** a third of the riders, at most 12, in two files 40 m out each side. Rearguard: a quarter of the riders plus a tenth of the foot. **Scouts doubled** (2 per 60 men, at most 8), forward ones at 250-320 m | Spotting bonus (below) |
| **Fighting march** | A hostile party within spotting range that hasn't engaged, a party of 80+ with foot, not fleeing | Off the road onto open ground beside it where the ground allows (going ≥ 0.8). **6-8 abreast.** Foot on the side facing the threat, ranged men outermost. Riders and train on the far side. A picked troop (the lord's household) rides along the column | **Speed × 0.8:** short, slow marches as at Arsuf. Decision D8 |

- The state is a byte per party, written on the main thread and read by the column's lay-out. The lay-out already
  re-runs when something changes (`Reconcile`), so a state change costs one re-lay of the party's men.
- **No agents are added:** the same men take other places.
- A change of state moves men up to the column's length, at the catch-up pace (3.2 m/s), so a host visibly closes up
  when it crosses a border or sights the enemy.

**AI scouts off screen (`march_scouts_ai`).** Riders out as scouts make a host harder to surprise, as history says.
- **Who:** lord, patrol and caravan parties with riders, in the closed state. Bandits use their one forward man.
- **Spotting:** the party's spotting range × (1 + 0.25 per scout pair, at most + 50 %), in the existing
  `GetPartySpottingRange` postfix (fog and torches already live there). Fewer by night (native's 6 against 12 already
  halves it), in fog (built), and against a party in forest (native's −30 %).
- **Surprise:** an AI-on-AI attack counts as having **the initiative** (needed by `march_crossings_sim`, 4.3) only if
  the defender failed to spot the attacker first. The chance it spots in time is 1 − e^(−range / 200 m), with range
  being its spotting range as above. That is native's own visibility curve in `GetPartySpottingRatioForMainPartySeeingRange`.
  - A host with scouts in the open is seldom surprised.
  - A scoutless column at night in forest usually is.
- **Gate first:** whether native's AI reads `SeeingRange` for its own decisions (engage, flee, avoid) is **not checked**.
  If it doesn't, the bonus does nothing until a patch makes it count. Read `MobilePartyAi` and
  `DefaultMobilePartyAIModel` before building.

**Several columns (`march_broad_front`).** An army of three or more parties, off the road on open ground (Plain or
Steppe faces, going ≥ 0.9), marches as **two or three parallel columns 150-400 m apart**: Dorylaeum's 5 km compressed,
the Mongols' tens of km likewise.
- They close to one file at a road, a bridge, a pass, in the closed state's fighting march, or when the leader is within
  2 town spacings of his target.
- **Khuzait armies** take the broad front whenever they are on steppe.
- **Campaign:** none. Members of a native army are attached to the leader and have no position of their own, so their
  shown blocks (ArmyColumn) can stand side by side at no campaign cost. A fight adopts the men as they stand: a column
  400 m out comes up only with `battle_deployment` (700 m). That is the Dorylaeum lesson, and it holds as is.

**Camps by danger** (extends `party_camp`, which already posts 1 sentry in 20 on a ring with torches):
- In the closed state:
  - two mounted vedettes 120-160 m out on the road both ways, relieved every 2 game hours;
  - horses on the picket line inside the sentry ring, not grazing;
  - the train parked as an outer ring where the site is flat.
- **At dawn:** the scouts ride out before the camp is struck, and the tents come down after they're out. This is shown
  only; the campaign doesn't wait.

**Small parties:**
- **Caravans:** one outrider (built), two in the closed state, and the guards close up round the animals.
- **Bandits:** a loose knot (built), with one man forward in the closed state. They are not shown going on to a
  fighting march: they flee or fight.
- **Villagers:** no change.

**Cost:**
- **Hourly state pick:** for each party, a nearest-hostile query on native's own party locator, plus the owner of the
  nearest town. It runs on the main thread in batches of 100 a frame, so the campaign's roughly 1,500 parties take about
  15 frames each game hour, under 0.1 ms a frame (an estimate).
- **Spotting:** the postfix adds a multiply.
- **Lay-out:** only for shown parties, only on a change.
- **Agents and memory:** none added; one byte a party.

**Offline tests:**
1. The state picker's table: own or enemy land, hostile at 0.5, 1.5 and 3 × spotting, size 50 or 200, fleeing.
2. The lay-out per state:
   - the order of parts;
   - the train's place;
   - flank-rider count and offsets;
   - scout count and distances, with the 1x and 2x compression rule;
   - fighting-march width and side.
3. The surprise chance at 0, 200 and 600 m; the spotting cap of +50 %.
4. Broad-front offsets for 3 and 6 members, and the conditions that close them to one file.

**In the packed run (`play:going`), three more questions:**
- a host crossing into enemy land changes state, logged with the train's new place;
- a fighting march logged near a hostile party, if one passes (unforced: only if it happens);
- the frame pair covers the re-lays.

### 4.9 Switches, order, and the test run

All default 0, in `BattleSettings.cs` and `battle_settings.shipping.txt`, owner R-89:

| Switch | Needs | What |
|---|---|---|
| `march_going` | The going rasters in the world | 4.1 |
| `march_route_going` (+ `roads_ai_slack_going=1.03`) | `march_going`, `roads_ai` | 4.2 |
| `march_crossings` | `roads_speed` | 4.3 halts |
| `march_crossings_sim` | `march_crossings` | 4.3 auto-resolve |
| `march_lurk` | `march_crossings` | 4.3 bandits at bridges |
| `march_day` | (R-30) | 4.4 |
| `march_forced` | `march_day` | 4.5 |
| `march_caravan_stages` | `march_day` | 4.6 |
| `march_order_threat` | `party_column` | 4.8: open, closed and fighting march |
| `march_scouts_ai` | | 4.8: spotting and surprise off screen (after the gate) |
| `march_broad_front` | `party_column` | 4.8: armies in parallel columns on open ground |
| `march_midday` | `march_day` | 4.10: midday halt |
| `march_rest_days` | `march_day` | 4.10: rest days, buying and foraging on them |
| `march_pace_measured` (a value, default 0.55) | | 4.10: the pace B's patches scale by, from the soak |
| `march_fords` | the RE gate passed; `fords_<scene>.tsv` in the world | 4.11: fords on the campaign, floods, the save fix |
| `march_gait_world` | `party_column` | 4.12, the world part: men at the kind's gait, walk-and-halt spells, the leash, the accordion halts |
| `march_gait` | `march_day`, `march_gait_world` | 4.12, the campaign part: the speed by kind, with size moved into the day's friction |
| `march_paces` | `march_gait`, `party_pursuit` | 4.13: walk, quick march and all-out, tiredness, the player's key |

**The ladder (CLAUDE.md 1):**
1. Builder: the going rasters, `going_gate.py`, and the census. All offline; the census is the calibration (D1).
2. xUnit for every rule in 4.1-4.11, as listed under each part.
3. `tools/harmonycheck` for the new targets: `CalculateFinalSpeed` (existing), `SimulateHit`, and `MobileParty`'s path
   hook (existing).
4. Compile into `scratch`.
5. **One packed game run** (`play:going`, about 15 min, `-Naval -Module CalradiaWorldEngineMiniHy`), with the
   frame-pair arm the same DLL and world with the switches off. It answers:
   1. A host's logged going factor on a known climb and on a forest stretch matches the table, from the speed tooltip
      line.
   2. RoadRouting's report: roads taken, against the off arm.
   3. A bridge halt logged with its men and minutes.
   4. A bandit lurk point chosen at a bridge, and its distance.
   5. The frame pair, R1 per 360 m window: p95, p99 and worst, on and off.

   Unforced: the run doesn't place parties. It reads what passes, so it rides along Sargot's T1 road and its bridge.
6. **The soak** in ARMY_MOVEMENT 6 (campaign day 30, on and off) takes these switches with `march_day`. It reads the
   balance numbers there, plus D1's mean trip time.
7. Your playtest checklist, for what needs an eye:
   - a host crossing a bridge in view;
   - a climb;
   - a caravan stopping at a village for the night;
   - bandits at a bridge;
   - a host closing up as it enters enemy land.

### 4.10 Rest: midday halts and rest days (`march_midday`, `march_rest_days`; D3, your choice)

**Who:** lord hosts and armies. Their army members rest with their leader.
- Caravans rest in towns (their stages, 4.6).
- Villagers, bandits and lone riders don't take rest days. Bandits rest by day anyway (D2).

**The midday halt (`march_midday`):**

| Case | Halt | Basis |
|---|---|---|
| A host (100+ men), normal day | **1 hour** at local noon, by the sun: water the horses, eat | Vegetius's 5 summer hours; Arsuf's morning marches [7][25] |
| A host in summer heat (summer, on Desert, Dune or Steppe faces, or at the hottest end of the latitude table) | **3 hours**, 11:00-14:00 | Arsuf in August; camel caravans [25][27] |
| A host in winter | None: the day is short already | Our choice |
| Chasing, fleeing, relief (as `march_forced`) | None | |

- In the world, the column halts where it stands. Men sit or stand by the road, and riders dismount and water at any
  water within 100 m. **No camp is pitched.** It uses the same hold as `AiCamps`, for an hour, with no props.
- It costs 1 of a host's roughly 12 marching hours, so **−8 % pace** (3 hours in summer heat: −25 % on those days).

**Rest days (`march_rest_days`).** A host that has marched for N days in a row rests a day in camp. N comes from the
sources (2.5):

| Condition, checked each evening when the host camps | Rest after | Source |
|---|---|---|
| Ordinary march in its own or allied land | **4** marching days | Black Prince's return, 1 in 4-5 [49] |
| Enemy land, or a hard stretch: a forced march in the last two days, food under 3 days, under 50 % healthy, or morale under 30 | **2** marching days | Black Prince's way out, 1 in 2 [49]; Arsuf, 7 in 17 [50] |
| A ford in spate on its way and no bridge within half a day (4.11) | It rests (waits) **until the ford falls**, at most 2 days | Flynn, 841-842 [8] |
| A storm or heavy rain at dawn, with carts (once carts exist) | It stays in camp that day, which counts as the rest | Wagons "hopelessly mired" [13] |
| **Never** while chasing, fleeing, relieving a siege, or in an army whose leader is behind its gathering time | | |

**A rest day:**
- **Camp stays up:** `party_camp` keeps its tents and fires through the day. Men sit, mend and water horses. The
  player can ride into a resting camp by day.
- **What rest buys** (native levers, small):
  - the `march_forced` tiredness clears;
  - morale +2;
  - the wounded heal as on a settlement day (native's healing model is party-wide, so this is a postfix on the daily
    heal rate, rest days only).
- **Food and the land:**
  - In friendly land, a host within one town spacing of a village of its own faction **buys food from it** at the
    village's market price, the same native transaction as `PartiesBuyFoodCampaignBehavior`. The village loses that
    stock.
  - In enemy land it **forages**: the village's food and prosperity fall a little, and the land gets a foraging mark.
    This is ARMY_MOVEMENT 5's item 6 and the medieval roadmap's D2.
  - Rest days are when real hosts foraged, and with your D7 hunger deaths it matters.

**The pace (our arithmetic for a typical host, before D1's terrain):**

| | Marching hours a day (year mean at 46°) | Days on the march | Pace against B | War against native |
|---|---|---|---|---|
| B as decided (halt at dark; a camping host stops an hour before) | 12.2 | all | 1.00 | **55 %** |
| + midday halt (1 h; 3 h on hot summer days) | about 11.0 | all | 0.90 | 50 % |
| + rest days (1 in 5 at home; 1 in 3 in enemy land; a campaign mixes both, about 1 in 4) | 11.0 | 0.75 | **0.68** | **37 %** |
| + D1's terrain (5-15 %, to be measured) | | | 0.58-0.65 | **31-35 %** |

**What that means against history (please read; this is D10):**
- History's 13-19 km a day for a host **already includes** its rest days and halts. For example, the Black Prince's
  16.5 km a day includes his rests, and he made 21-24 km on each marching day.
- Our day is compressed. A game day at 1x is 47 real minutes, so a host walks about 26 real minutes of it at a real
  gait.
- Under B, a 300-man host covers about 0.6 town spacings a day: about **10 km a day** at the 15-20 km a town spacing
  stands for. A 1,000-man host covers about 7 km.
- With rest days and midday halts on top, they cover **about 7 and 5 km**.
- **So the rhythm becomes realistic, and the distance a host covers in a day moves further below history's.** Nothing
  within "today's walking speeds" can close that, because the gap comes from the compressed clock that B accepted.
- D10 lists the ways to go.

**B's balance patches, rescaled to the measured pace.** Every patch reads one number, the measured pace `P` from the
soak (`march_pace_measured`, profile), instead of a hand-set constant:

| Patch | Native | B (P = 0.55) | B + rest (P ≈ 0.37) | Rule |
|---|---|---|---|---|
| Army cohesion a day | −2 | −1.1 | **−0.74** | −2 × P |
| Food per trip | ×1 | +80 % | **+170 %**, eased by the rest-day buying and foraging above | follows: 1 / P |
| Siege preparation | ×1 | ×1.5 (first guess) | **×2.1** (first guess) | 1 + 0.625 × (1/P − 1); tuned by the soak |
| Gathering timeout (`IsWaitingForArmyMembers`) | ×1 | ×1.8 | **×2.7** | 1 / P |
| Caravan profit a day | ×1 | −45 % | about −50 % (caravans don't take rest days) | not patched; prices adjust |
| Villagers' market trips | | dawn start | dawn start | none |
| Quest timers (issue days, escorts) | | check | **check, many will be tight** | list of issue types; scale escort timers by 1 / P |

**Cost:**
- The midday halt and the rest-day decision are checked once a game hour, on the main thread, for held and marching
  hosts: a few dozen at most.
- Rest days hold a party the way `AiCamps` already does.
- Per party: a byte for marching days, and one for tiredness (shared with `march_forced`).
- Saved in the existing JSON pattern.

**Offline tests:**
1. The midday window by date and ground.
2. The rest-day table:
   - N = 4 / 2 by condition;
   - never while chasing, fleeing or relieving;
   - ford waits are capped at 2 days;
   - a storm day with carts counts as the rest.
3. Counters across save and load.
4. The patch functions at P = 0.55 and 0.37, matching the table.
5. A 60-day synthetic march (fixed conditions) giving a pace of 0.68 ± 0.03.

### 4.11 Fords (`march_fords`; D4, your choice)

**Where fords go.** On the world's rivers, everywhere a ship can't sail. Never on a reach a ship can (R-32: "if on the
campaign map a bit of river is sailable it should be sailable on ours"). If a boat can float there, it's too deep to
wade, and a ship lane must never have a ford's gravel bar in it. Real exceptions such as tidal Blanchetaque are rare
enough to leave out.

| Test, at a candidate point | Rule | Data |
|---|---|---|
| River type | A **NonNavigableRiver** band: 327 faces, 4.3 km² on the War Sails map. **Never a River face** (those are sailable) | Campaign navmesh |
| Width | Campaign band ≤ 40 m (the road builder's rule); the world's water ≤ 60 m | Navmesh; `rivers.py` plan |
| Bed | A gentle reach (bed slope under 0.5 %), outside any carved navigation channel | `river_data` network, plan heights |
| Banks | Bank top ≤ 2 m above the water within 25 m on both sides; approaches ≤ 10 % grade | Builder heights |
| Use | Where a road or track meets the river (today's 7 ford segments first), or where crossing here saves a land trip of more than 1.5 km to the nearest bridge | Road graph; a path census |
| Spacing | At least 1 km from another ford and 300 m from a bridge; at most one per 3 km of river | |

- **The world, built by S5's builder:**
  - The bed is raised to a **gravel bar 20-30 m wide**, with water **0.6-0.9 m** deep over it (knee to thigh: foot and
    horses wade, carts at the axle; section 2.4).
  - It is dressed from native pieces, as ROADS_DESIGN 5.4 plans: `pebbles_flow` across the bed, puddle decals, flat
    stepping stones.
  - The track runs down both banks.
  - The water plane stays the river's own. A ford over sea level is above the sea, so agents wade on the carved bed and
    the sea-level swim check doesn't touch them (the known gap in the river notes works for us here).
- **Census before any game:** how many fords; their widths, depths and bank heights; spacing; none on a River face;
  none in a ship lane (`ford_gate.py`).

**Crossing speed:**
- **On the campaign:** a ford's faces are typed Fording, so native's own **−30 % "Fording"** applies in the water.
- The same far-bank halt as a bridge (4.3), with the ford's lanes and gait:

| | Foot | Riders | Carts |
|---|---|---|---|
| Lanes | ford width / 3 m (7-10) | width / 5 m | 1-2 |
| Gait in the water | 0.6 m/s (from 1.3) | 1.0 m/s | 1 cart each 30 s |

- So a ford is **wider but slower** than a bridge:
  - about the same for foot;
  - easier for riders;
  - **slow for carts**: 25 carts take about 12 minutes.
- In routing (4.2), a party with carts counts a ford at its cart sensitivity (k = 1.6). **Hosts with trains prefer
  bridges, and light parties prefer fords.** This is what history shows.

**Floods and risk:**

| State | When | Campaign | World |
|---|---|---|---|
| Fordable | Otherwise | As above | Knee to thigh |
| **In spate** | The first half of spring (snowmelt; a whole spring for rivers rising in Mountain or Snow regions), or heavy rain, storm or blizzard within the last 36 hours at the ford (the `WeatherEffects.Mud` memory) | **Closed for ordinary travel:** a host reaching it waits (4.10, at most 2 days), or re-paths by a bridge if that saves time. **A party chasing or fleeing may force it:** 1 % of its foot and 3 % of its carts' cargo lost, and its wounded share up 5 % | The same water: the planes are static. **Not shown as a flood**, a known gap |
| Frozen | Deep winter, Snow regions, after 5+ days of snow at the ford | As fordable, without the −30 % | Not shown (ice is a later look) |

**Choosing a ford or a bridge:**
- **Off road:** native's pathfinder takes a ford whenever it is shorter, once the faces are walkable.
- **On roads:** the road graph gets a segment for every ford (the builder writes them, flagged `ford`, T3). RoadRouting's
  Dijkstra charges a ford its halt and its −30 %, and **leaves it out while it is in spate**. Because the router writes
  the path, a host on the roads never walks up to a flooded ford.
- **Off-road paths through a flooded ford:** the party arrives and waits, as real ones did. A re-path at most once an
  hour, by the router, looks for a bridge.

**Ambushes at fords.** These ride on 4.3, with fords counted as crossings:
- Halts on the far bank: as for bridges.
- `march_crossings_sim`: astride a ford, the defenders' share is lower, as the crossing is slower. A third, never more
  than half, is across.
- `march_lurk`: bandits wait 150-300 m off the far bank of fords as of bridges.
- **In the world:** a fight takes the men as they stand, some in the water. Whether agents fight normally in 0.7 m of
  water off the naval mission is **not checked**: a test case in the run.
- **Later (not in this design):** lords holding a crossing against an enemy host. Blanchetaque and Stirling show it, but
  it is campaign AI of its own.

**The campaign navmesh change: how it works, what it means for saves, and what's risky.**

*What has to change.* NonNavigableRiver is a disabled group (3.1). A ford needs the chosen river faces in a walkable
group: **Fording (6)**, which native lets land parties walk, and which already carries native's −30 %.

*How (recommended): retype in memory, before native disables groups.*
- A Harmony prefix on `MapScene.DisableUnwalkableNavigationMeshes` writes the group id of the chosen faces from 22 to 6
  in the engine's loaded navmesh, then lets native disable the unwalkable groups as usual.
- **No file of the game is touched.** The War Sails `navmesh.bin` stays as shipped. We never edit the user's install,
  and Steam's file check would undo it anyway.
- **Face count and every face index stay the same.** Only one id per chosen face changes.
- The list of faces comes from the builder: `fords_<scene>.tsv`, with face index, its centre for a check, and the two
  bank points.
- At load, each face's centre is checked against the list. On any mismatch (a War Sails update that changed the map),
  **fords are left off for the session** and the log says so.
- **A whole face becomes a ford.** NonNavigableRiver faces average about 40 m × 300 m, so a ford can be longer along
  the river than a real one. The builder picks the shortest faces, and rejects faces longer than 150 m along the river.
  If too few remain, see "the risky part".

*What it means for saves (from the 1.5.7 code, 3.1):*
- **An old save, fords on:** safe.
  - Saves hold points, not faces or paths. Every party re-paths after load (`ComputePathAfterLoad`).
  - Some re-path through fords.
  - No saved party can be standing in a river face, since it was a wall when saved.
- **A save made with fords, loaded with fords off** (switched off, or a later build moved a ford): **unsafe without a
  fix.**
  - A party saved standing in a ford, or heading for a point in one, would be on a disabled face.
  - Native then fails "Path finding target is not valid", and the party can freeze.
  - **The fix (part of this switch, not optional):**
    - The mod saves the ford set's hash in its campaign data.
    - On load, before the first tick, if the current ford set differs (or fords are off), every land party whose
      position or move target is on a face that is no longer a ford is moved to that ford's nearer bank point, and its
      target is reset so it re-paths.
    - The same runs when the player's own party is in a ford.
  - This needs the bank points, so they are kept in `fords_<scene>.tsv` even when fords are off.
- **The distance cache:**
  - It is stale with fords: native's settlement-to-settlement distances don't know the shortcuts. **That isn't a
    crash.** AI scores rate trips across a ford a little long, and the parties' real paths still use the ford.
  - Its per-face table stays valid, because no index changed.
  - Fix in phase 2: rebuild the cache with native's own `GenerateCacheData` and `Serialize` against the retyped mesh, and
    ship it in our module's `ModuleData/DistanceCaches`.
  - The cache is read at each start and load, never saved, so swapping it is save-safe.
  - **Which module's cache file native loads when two have one is not checked.**
- **Switching the mod off entirely** (a save loaded without our module): native's own mesh, fords walls again. This is
  the same risk as fords off, and **we can't run a fix then**. A party saved in a ford would load on a wall face.
  - Mitigation: `march_fords` doesn't let an AI party end its hour standing on a ford face. A party halting for the
    night or a rest steps on to the bank first.
  - So at any save the only party that can be in a ford is one crossing at that moment: at most a few, for a few game
    minutes.
  - **Still a small, real risk for anyone who removes the mod.** The README's uninstall note says: save with no party at
    a ford, or accept that a crossing party may stick until it is next attacked or re-targeted.

*The risky part, said plainly:*
1. **Writing a face's group id in the engine's memory is new reverse engineering.** It needs the face struct's layout in
   `Native.dll` for 1.5.7. It also needs to know **whether the engine caches group or connectivity data at load** (for
   `DoesPathExistBetweenFaces`, or per-group face lists). If it does, those must be rebuilt too, or paths will be wrong.
   - A bad write can crash at map load.
   - Until that RE is done, **the risk is high**. It belongs to the engine lane, with the same stamp-check discipline as
     our other engine patches (an unknown `Native.dll` stamp means fords off).
2. **Long faces mean long fords.** If the shortest-face rule leaves too few fords, the alternative is to split faces,
   which changes the face count and every later index. That breaks the distance cache's per-face table, until it is
   rebuilt, and needs a navmesh we load ourselves. **I don't recommend it**; I'd go with fewer fords.
3. **Removing the mod with a party mid-ford** (above): small, can't be fully fixed.
4. **Other mods** that ship their own distance caches or read the navmesh may disagree with ours. This is out of our
   hands, and mod compatibility is parked (R-74).

*Fallback if the RE says no:* "virtual fords".
- The navmesh is left alone. At a ford, the road router writes a path with its own points across the river.
- **Whether native's mover will walk a party across disabled faces on a written path is not checked**, and I'd expect
  it not to.
- So the fallback is only a candidate, to test in the same RE.

**Offline tests and gates:**
1. `ford_gate.py`, the builder's census above:
   - no ford on a River face or in a ship lane;
   - depth 0.6-0.9 m;
   - banks;
   - spacing;
   - face length ≤ 150 m.
2. xUnit:
   - the spate rules by season, weather memory and region;
   - the ford halt;
   - routing (carts prefer bridges, light parties prefer fords, a ford in spate is excluded);
   - **the load fix:** fixture parties standing in and targeting a ford with the set changed or off, moved to the right
     bank, targets reset;
   - the hash round-trips;
   - no AI party ends an hour on a ford face.
3. RE gate (engine lane): the face struct and caches documented in `NATIVE_FINDINGS.md`; a scratch load that retypes one
   face and logs `GetFaceTerrainType` and `DoesPathExistBetweenFaces` across it.

**Game runs, after the offline gates:**
- **The save-compatibility pair** (most important):
  1. Load a **0.1 save** with fords on. Check for no fatal or assert in `rgl_log_errors`, and that parties re-path,
     with a count of paths using fords.
  2. Save mid-crossing (unforced: wait for a party to be in a ford), then load that save with **fords off**. The load fix
     must move it, and nothing must freeze within 2 game hours.
- In `play:going`:
  - a party observed crossing a ford (log line with its halt);
  - one in spate (weather forced only for this question: `set:` weather, and say so in the result);
  - a fight in ford water if one happens.

### 4.12 The walk you see, separated from the distance a day covers (`march_gait`; your steer, 11-14)

**Why.** Native's base speed falls with size (`4.6 × (200 / (200 + men))^0.4`). Through the pacing scale that becomes
the walk you see:

| Men | 20 | 100 | 300 | 1,000 | 2,000 |
|---|---|---|---|---|---|
| Native's gait | 1.6 m/s | 1.4 | 1.14 | **0.8** | **0.63** |

- Real soldiers don't walk slower because more of them are marching. A column walks at about 1.2-1.4 m/s (Vegetius's
  ordinary step is about 5 km/h [7]).
- What history says big hosts lost was **time**:
  - the tail starts hours after the head (10,000 men: 2-3 hours [1]);
  - striking and pitching a big camp;
  - carts setting the pace;
  - crossings;
  - rest days.
- The size rule turns all of that into a slow shuffle, which looks wrong. You noticed it.

**The rule.** The campaign speed of a land party is set from **its kind's gait**, not its size:

| Kind | Gait | Basis |
|---|---|---|
| Foot, or any host with foot (more than 10 % on foot): a mixed host keeps together at the foot's pace | **1.3 m/s** | The ordinary step [7] |
| A host with carts (once carts exist) | **1.0 m/s**: the train sets the pace | Laden carts at about 3 mph at best [8] |
| All mounted, horses walking | **1.7 m/s** | A horse's walk, about 6 km/h |
| Camel caravan | 1.2 m/s | 3-5 km/h [27] |

- **Kept:** native's other modifiers (cargo, overburden, herd, wounded, prisoners, morale), and ours (terrain, mud,
  roads).
  - They are the "slowest element" in the right form: drovers with a herd, litters for the wounded.
- **Changed:** a postfix on `DefaultPartySpeedCalculatingModel.CalculateBaseSpeed` replaces the size term with the
  kind's gait, converted to native units through `RealTimePacing`:
  - foot 1.3 m/s = native 3.63;
  - for mixed hosts, native's cavalry and mounted-footmen factors are taken out.
  - It is one factor in the tooltip: "March pace".

**Where size goes instead: friction in the day.** The day's marching hours lose:
- **Breaking and making camp:** 0.25 h under 100 men; 0.5 h for 100-299; 1 h for 300 or more [24].
- **The column:** its tail starts after the head. At 4,200 foot an hour on a 4-lane road, that is men / 4,200 hours:
  1,000 men 15 min, 5,000 men 1.2 h. An army counts its total.
- Plus the halts and rest days of 4.10, the crossings of 4.3 and 4.11, and the terrain of 4.1.

**In the world: how the walk is drawn (`march_gait_world`).** You confirmed, 2026-11-14: *"I mean watching parties
walk in the world"*. So the fix that matters is the agents' walk. It comes in two parts that can ship separately:
- **The world part** (`march_gait_world`) changes only what the men do. The campaign speed is untouched.
- **The campaign part** (`march_gait`, above) changes the campaign speed.
- The world part alone fixes the shuffle. With the campaign part as well, the halts it needs become rare (see the end of
  this section).

*Today:*
- The shown party's anchor (its head, at the campaign position) moves at the campaign speed converted to m/s.
- Each man in his place walks at that pace (`ColumnLimit` in `PartyPresence.Column.cs`: in place, "the party's pace").
- So a 1,000-man host's men all walk at 0.8 m/s, a 2,000-man host's at 0.63. That's the shuffle.

*The rule: men always walk at the kind's gait, and the column walks and halts.*
- **Walk speed of the men:** the kind's gait: foot 1.3 m/s; horses walking 1.7; a mixed host at the foot's 1.3; carts
  1.0. Each man varies by ±5 % (a seed per man), so the column doesn't move like a block.
  - If the campaign speed is above the gait (a small fast band: 20 men at 1.59 m/s), the men walk at the campaign speed,
    up to 1.8. That is a brisk walk; it is kept today, and changes only with the campaign part.
- **The anchor moves in spells:** walk at the gait for `t_walk`, then halt for `t_halt`, with
  `t_walk / (t_walk + t_halt) = v_campaign / v_gait`.

  | Party (campaign speed, B) | Walking share | Spells (real time) |
  |---|---|---|
  | 300 men (1.14 m/s) | 88 % | walk about 4 min, halt about 30-35 s, lengthened to 45 s by merging spells |
  | 1,000 men (0.80) | 62 % | walk 3 min, halt about 1 min 50 s |
  | 2,000 men (0.63) | 48 % | walk 2.5 min, halt about 2 min 40 s |

  - **A halt is at least 45 real seconds.** A shorter one looks like a stumble. Spells merge until it is that long.
  - Each party has its own phase, so hosts in view don't stop in step.
- **Seen = simulated, within a bound:**
  - The anchor tracks the campaign position on average. The gap at any moment is at most
    `(v_gait − v_campaign) × t_walk / 2`: 30-50 m for these spells.
  - The anchor is held to that leash: a walk spell ends early if the anchor gets more than 50 m ahead, and a halt ends
    early if it falls more than 50 m behind.
  - 50 m is small against the shown tier (350 m) and a fight's adopt range (200 m), so a fight still finds the men
    where the campaign says.
- **The halt ripples down the column like an accordion**, as real columns do:
  - The head stops first. The ranks behind close up to halt spacing (ranks 1.5 m instead of 2.2 m) at their walk,
    then stop.
  - On the move, the head steps off first and the tail follows as the column stretches back to march spacing.
  - That uses the lay-out already built: each man's slot is "metres behind the head". A halt shortens the rank spacing,
    and the existing catch-up rule moves the men (`ColumnLimit`).
- **During a halt:** men stand at ease. A few, about 1 in 8, use native idle actions (lean, adjust kit, drink from a
  flask, if suitable native actions exist). Riders stay mounted, and pack animals stop.
- **Real slowing is shown as a slower walk, not a halt:**
  - a climb (Tobler: 1.3 m/s down to 0.6 on a steep climb, read from the going raster near the head);
  - mud (the `WeatherEffects` share);
  - wading a ford (0.6).
- **Other paces (4.13):**
  - Quick march and all-out have no halts: men move at the pace.
  - Midday halts and camps (4.10) are ordinary halts, with men sitting down.

*What changes when the campaign part is on too:*
- With `march_gait`, the campaign speed of a host is about its gait. Halts appear only when cargo, wounded, a herd or
  prisoners slow it.
- That is the realistic case: halts behind a slow element. Most hosts then walk without stopping, and the day's lost
  time is out of sight: the late start, the long camp, the midday rest.
- **The world part alone** keeps B's campaign exactly as it is: no balance change, no soak needed. It's the fastest
  answer to what you see. But a 2,000-man host spends about half its time standing.

*Cost:*
- One spell timer and phase per shown party (a few dozen floats).
- The halt spacing is a lay-out change only when a halt starts or ends, which the lay-out already redoes on change.
- No agents added. Animations are native's: walk, idle, sit.

*Offline tests:*
1. The duty cycle's average equals the campaign speed within 1 % over 10 minutes, for 0.3-1.3 m/s.
2. The leash: the gap is never over 50 m, including after a speed change mid-spell.
3. Halts are at least 45 s, and spells merge.
4. Phases are spread across parties (no two in step by default).
5. No halts when the campaign speed is at or above the gait, or at quick or all-out pace.
6. Per-man variation stays within ±5 %.
7. The accordion: the halt spacing is reached and the tail stops last.

*In the packed run:*
- the mean speed of walking men in a shown 1,000-man host is 1.25-1.35 m/s, against 0.8 today (logged);
- the anchor's gap to the campaign position is at most 50 m (logged per second);
- the frame pair.

*Your eye:* a big host passing on a road: does it march, and do its halts look like a column's halts?

**The arithmetic** (our figures; 1x, a game day 47 min, so a game hour is about 118 real seconds; a town spacing is 3 km;
B's camping host marches 12.2 h a day; D3's midday halt about 1.2 h; rest-day shares from 4.10: 1 under 100 men, 6/7 for
100-299, 3/4 for 300 or more):

| Men in the party (or army) | Native today, m/s | B: distance a day against native | B + rest (D3), gait as today | **Separated gait + rest (D3)** | Town spacings a day: B | **Separated + rest** |
|---|---|---|---|---|---|---|
| 20 | 1.59 | 0.51 | 0.51 | **0.41** | 0.76 | **0.61** |
| 100 | 1.40 | 0.51 | 0.39 | **0.35** | 0.67 | **0.46** |
| 300 | 1.14 | 0.51 | 0.34 | **0.35** | 0.55 | **0.38** |
| 1,000 | 0.80 | 0.51 | 0.34 | **0.49** | 0.38 | **0.37** |
| 2,000 | 0.63 | 0.51 | 0.34 | **0.61** | 0.30 | **0.36** |
| 5,000 (an army) | 0.45 | 0.51 | 0.34 | **about 0.8** | 0.2 | **about 0.34** |

What the table shows:
- **Ground a day becomes nearly flat with size:** 0.34-0.46 town spacings, so 2-3 days a town for any host, and a
  small band faster (0.6).
  - History has small groups at 15-20 miles a day against big hosts' 8-12 [1]: a ratio of about 0.6.
  - Ours from 100 to 5,000 men is 0.74. The size effect is smaller than history's for very large hosts. Our parties are
    smaller than history's big hosts, and carts (when built) will add the train's effect.
- **War's pace against native depends on who carries it:**
  - lord parties (100-300) at about **35 %**;
  - armies (1,000-5,000) at about **50-80 %**, since native crawled them;
  - a mix comes to the **45-50 %** the relay estimated.
  - With D1's terrain, multiply by about 0.9.
- **The one-day-a-town rule (ARMY_MOVEMENT) can't hold** with a real walk and real rest on this clock. A game day
  holds only about 26 real minutes of walking.
  - B already gave it up for anything above about 100 men.
  - The only lever that would bring it back without faster walking is a **slower clock** (ARMY_MOVEMENT's option E: a
    longer game day). It isn't recommended: a 1x day would last about 1.5 hours.
- **B's balance patches** read the measured pace by role, not one number:
  - `P_army` (soak: about 0.55-0.65) for army cohesion (−2 × P_army a day) and siege preparation;
  - `P_party` (about 0.35-0.4) for the gathering timeout (×1/P_party) and quest timers;
  - `P_caravan` for nothing, as prices adjust.
  - **Compared with rest on B's gaits, the patches get gentler for armies**, because separating the gait speeds big
    hosts up.

**Interactions:**
- `PartyPursuit.ChaseSpeed` reads native's speed against `RealTimePacing.ReferenceSpeed`. With the separated gait, that
  share is near 1 for everyone, so chases are set by the paces (4.13) instead.
- `PartyBurden`, the player's party slowing the player, reads `CalculateBaseSpeed`. It now sees the kind's gait, so a
  big foot party no longer drags you to a crawl, only to its walk.
- ARMY_MOVEMENT's column-length table assumed 1.5 m/s for passing times. At 1.3 m/s they are about 15 % longer. No
  change in the code.
- **"On the map":** you confirmed the world, the men walking (2026-11-14). The world part above is what fixes it. The M
  map's icons move at the campaign speed and change only with the campaign part.

**Cost:**
- One multiply in a postfix that already runs.
- The friction hours ride on `march_day`'s hourly check.
- Stop-start is a duty cycle on the shown party's anchor speed (`PartyPresence`), one float a party.

**Offline tests:**
- The gait by kind from fixture rosters (mixed → foot, all riders → 1.7, carts → 1.0).
- The size term removed, and native's other factors kept, checked factor by factor against an `ExplainedNumber` built
  the native way.
- The friction hours.
- The duty cycle's average equals the campaign speed within 1 % over a spell.
- The table above reproduced (P per size).

### 4.13 Paces: walk, quick march, all-out (`march_paces`; your steer, 11-14)

**History:**
- **The walk** is the march: about 5 km/h, the day's 13-24 km [1][7].
- **The quick march, the forced march:**
  - Vegetius's "full step" is **24 Roman miles in 5 summer hours**, about 7 km/h, 2.0 m/s [7]. A fast walk, not a
    run: no one jogs in mail for a day.
  - Forced marches went faster and longer: **40 km a day, 56 "in some cases"** [1]. Black Prince's hardest day was
    40 km, and **the baggage was left behind** [3].
  - Edward III marched through the night to Blanchetaque [20].
  - **Mounted:** Harold rode about 300 km in 4 days [14]. Reivers rode by night at a walk and trot [35]. Mongols kept
    pace with 3-5 remounts a man [15].
  - **The cost** was horses and men:
    - the 1355 marches "cost horses" [2];
    - the infantry ceiling is about 40 km for a few days [1];
    - stragglers fall out, and the column strings out.
- **All-out**, the pursuit and the flight:
  - a run lasts minutes for men in kit;
  - a horse's gallop lasts a few km before it is blown **[recall]**;
  - most of a battle's dead fell in the rout, to pursuers **[general knowledge, not checked]**;
  - the Mongols' feigned flight drew pursuers out until their horses tired [45].

**The paces:**

| Pace | Foot | Horse | Carts | How long | What it costs |
|---|---|---|---|---|---|
| **Walk** (march) | 1.3 m/s | walk 1.7 | 1.0 | The day's marching hours (4.4) | Nothing beyond the day |
| **Quick march** | **2.0 average**: fast walk at 1.8 with jogging spells at 2.8 (1 minute in 5) | **2.6 average**: walk 1.7, then trot 3.5, half and half | **1.2 at most**. Carts can't keep up: a host on quick march **leaves its train**, which follows at its own pace (AI: only when fleeing or relieving; the player chooses) | Up to 6 game hours a day; with `march_forced`, into the night up to 3 hours | **Tiredness** builds one level an hour after the 2nd hour. From level 3: **stragglers** at 0.5 % of foot an hour (they fall out as wounded and rejoin over the next day) and **lame horses** at 0.5 % of mounts an hour (lost from the roster). Food +25 % that day. Next day −15 % until a night's sleep; −30 % after two quick days |
| **All-out** (run, gallop) | **4.4 m/s** run (= `party_pursuit`'s foot speed) | **9 m/s** gallop (= `party_pursuit`'s horse) | none: carts are left | **Foot about 3 real minutes, horses about 2** (about 1.5 and 1 game hours at 1x), then exhausted | **Exhausted:** walk only, at ×0.7, for 1 game hour; horses blown (the existing `World/MountLimit` blown canter) for 2. In a fight within that hour, morale −10 and native's disorganised flag. Repeated within 6 hours: lame horses at 2 % |

**The look.** The men really move at the pace. Their movement is driven by the party's anchor speed, and Bannerlord's
agents pick walk, jog or run animations from speed:
- **Quick march:** the column walks fast with jog spells moving down it.
- **All-out:** a run or a gallop. The column breaks into a stream (no ranks above 3.5 m/s); `ColumnCatchPace` is
  already 3.2.
- **Exhausted men** walk slowly, and some stop and bend over: a native idle, if one fits; to check.

**How AI parties choose** (an hourly main-thread decision for parties with a target; all-out is checked each tick, but
only within `party_pursuit`'s radius):

| Situation | Pace |
|---|---|
| Ordinary travel, patrol, caravan, villagers | Walk |
| **Chasing** a party within 2 town spacings that is walking away, or **fleeing** a stronger one within 2 × spotting range | Quick march, if tiredness is under 3 and morale over 30 |
| **Relieving** a besieged friendly settlement (army or lord), or late for a muster | Quick march by day, plus `march_forced`'s night hours (leaving the train) |
| **Racing to a crossing:** an army whose route crosses a bridge, ford or pass that an enemy army is also within 1 town spacing of | Quick march to the crossing, then walk |
| Chasing or fleeing **within `party_pursuit`'s radius** (4.5 joining radii) | **All-out**, until contact, escape (out of radius), or exhaustion |
| Exhausted, or tiredness 4 or more | Walk, whatever the reason. A pursued party that can't run fights or surrenders, as native decides |
| Bandits | Quick march to flee; all-out only to flee or to spring an ambush |
| Caravans | Quick march to flee only; all-out never (mules) |

**The player's pace:**
- **A key cycles the party's pace:** walk, quick, all-out (alongside the order keys of `PartyOrders`; the binding is
  `CweMapKeys`, in the same style, and the key is chosen when built).
- The status strip shows the pace and the party's tiredness.
- **Your own movement stays yours.** You walk, run or ride as you like.
  - The party's men follow at the party's pace. If you ride ahead of a walking column, it doesn't speed up.
  - `PartyBurden` then holds your mount to the party's pace while you lead it, as it does today. Set the pace to quick
    and the burden lifts to the quick pace.
- **Your own tiredness** is `Gameplay/Survival` (on): quick and all-out add to it at the same rates as for your men.
- **Leaving the train** on quick march is your choice. A prompt says so, and the baggage train (`baggage_train`, yours
  only) follows at its pace and can be cut off, as built.

**Ties to what exists:**
- **`party_pursuit`:** its speeds (4.4 and 9) become the all-out pace. What it lacked was a limit and a cost, and
  exhaustion adds both.
  - Its rule that engaging or fleeing parties move at what their men can do stays. It now reads the pace.
- **`march_forced` (4.5):** a forced march is quick march plus night hours. The two share one tiredness counter (4.10's
  byte), and 4.5's next-day −15 % is the same tiredness.
- **Rest days (4.10)** clear tiredness. Two hard days bring the rest day forward (the "hard stretch" rule).
- **Fieldcraft:**
  - quick march spends more food (+25 %);
  - stragglers and lame horses are native roster changes;
  - all-out drops nothing from the supplies by itself, but a train left behind can't refill quivers (`army_supplies`'
    refill from the rear) until it catches up;
  - **tracks** already carry the party's speed (native's track records it, and Scouting 75 reads "the pace"), so a
    quick-marching party's prints say so.
- **Ambushes and crossings:** a party racing to a crossing arrives tired. A tired host's fight starts with native's
  disorganised flag (above).
- **Off screen:** the same paces apply to the campaign speed. All-out off screen is limited to the same game-hour
  budget, and only within the pursuit radius, so a chase can't run for days.

**Cost:**
- A pace byte and a tiredness byte a party (shared with 4.5 and 4.10).
- The hourly choice on the main thread for parties with a target.
- The all-out check rides `party_pursuit`'s existing radius test.
- No agents added. The shown men's speed follows the anchor, as now.

**Offline tests:**
1. The pace table: speeds; the jog and trot duty cycles average to 2.0 and 2.6.
2. Tiredness: build, stragglers and lame-horse rates, recovery by sleep and rest day, caps.
3. The AI choice table, case by case, including "exhausted overrides".
4. All-out time limits in game hours at 1x and 2x.
5. Carts limit quick to 1.2 unless the train is left.
6. The player key cycles and the burden follows.

**In the packed run:**
- a chase seen in the world, with its pace changes logged: walk, then quick, then all-out, then exhausted;
- the stop-start of a big slow party;
- the frame pair.

**Your checklist:**
- does the walk look right for a big host;
- does the quick march read as urgent;
- does the run feel desperate and short.

### 4.14 As built: `march_gait_world` and `march_paces` (2026-11-14, the first stage)

Both switches are in `BattleSettings.cs` and the shipping profile at 0. The rules are one game-free file,
`Gameplay/Party/MarchRules.cs`, with the xUnit suite `MarchRulesTests` (the tests listed under 4.12 and 4.13). The game
side is `PartyPresence.Gait.cs` (the walk you see) and `MarchPaces.cs` (the paces). The test word is `play:marchgait`
(`AutoTestMarchGait.cs`; `marchgait_off` holds both switches off and must fail).

**Neither needs `party_column`, `march_gait` or `party_pursuit`** (4.9's table said they would): the accordion works on
the plain ranks too, a pace's speed takes the host's size out by itself, and `party_pursuit` stands down while
`march_paces` is on (its speeds are the all-out pace).

**Where the build differs from 4.12, and why:**

| 4.12 said | Built | Why |
|---|---|---|
| The head is within 50 m of the campaign position, ahead or behind | The head is **never ahead** of the campaign position, and at most 50 m behind (a halt ends at 45 m) | No ground is known ahead of the campaign position: a head walking on past it could leave the road or walk into a river. Behind it, the head walks the way the campaign position has come |
| Spells for any host slower than its gait (300 men at 1.14 m/s: walk 4 min, halt 45 s) | Spells only for a host the campaign moves **under 1.0 m/s** (about 480 men and up by day). A faster one simply walks at the campaign's speed (300 men: 1.14 m/s, no halts) | A 45 m halt must last 45 s, so the campaign speed must be under 1.0. A walk within 15 % of the gait still reads as that gait |
| A 1,000-man host: walk 3 min, halt 1 min 50 s | Walk about 1 min 30 s, halt about 55 s (the same shares: 62 % walking) | The one-sided leash halves the swing |
| Mud and fords shown as a slower walk | Only the **climb** (Tobler, from the scene's heights 12 m ahead of the head) | Mud is already in the campaign speed; fords are not built |
| 1 man in 8 idles in a halt (lean, drink) | Not built: men stand | Native idle actions for walkers not looked up yet |
| An army's parties | An army's attached parties keep their **leader's** spells, so its blocks halt as one | Separate phases would run one block into the next |

**How the men move (new):** a man in a place that moves aims 9 m ahead of it and keeps station by his speed (a little
faster behind it, slower ahead, never above a brisk 1.8 m/s walk), so he walks without arriving and stopping. Today
each man walks to his place, stops, and starts again: that stop-and-go is part of the "slow march" look. A man in a place
that stands stops where he is. Each man's own pace varies by 5 %.

**Where the build differs from 4.13, and why:**

| 4.13 said | Built | Why |
|---|---|---|
| Paces ride on `march_gait`'s campaign speed | A pace's campaign speed is **the pace's m/s times the party's burden** (native's speed with its size and cavalry terms taken out: cargo, wounded, herd, ground, night, roads and weather stay). At a walk, native's speed is untouched | `march_gait` is not built; a quick march must not be the shuffle times 1.5 |
| An hourly AI choice, all-out checked each tick | A slice of 80 parties is looked at twice a second, and those at a pace every time (main thread): a chase steps out within about 5 s | The hour is too slow for a chase the player watches; the slice costs a few field reads |
| Relief, muster, racing to a crossing | Relief (a lord defending a besieged settlement, by day) and muster (an army member more than 2 town spacings from its leader) are read from native's behaviour. **Racing to a crossing is not** | It needs the crossings data (step 4) |
| Lame horses are lost from the roster | A spare mount from the baggage goes first; with none, **a rider falls out** (wounded) | AI troops' horses are not items |
| Food +25 % on a quick day; the train left behind; night hours | Not built | They belong with `march_forced`, carts and the food model |
| The status strip shows pace and tiredness | A message on each key press and on each cost | The strip is the quest strip today |
| A night's sleep clears tiredness | **Six game hours without quick march or all-out, halted** (marching at a walk counts half) | `march_day` is not built, so AI parties do not sleep at night yet |
| The player's men follow at the party's pace | Built: while their formation follows the player they are held to the walk (1.3 m/s; riders-only 1.7), the jog or trot of a quick march, or nothing all-out. A man far behind is caught up out of sight only past 250 m | So riding off from a walking column leaves it behind, as 4.13 says |
| Your own tiredness in `Gameplay/Survival` | Not tied in | Left for the second stage |

**Per-tick paths touched** (for the frame pair): `PartyPresence.UpdateGroups` and `Follow` (twice a second), the
campaign's `CalculateFinalSpeed` postfix (a dictionary look-up on an empty table when no party is at a pace), and
`MarchPacesLogic` (twice a second).

### 4.15 As built: everything that needs no game run (2026-11-14, the second stage)

You said (11-14): "I want us to build everything we can that doesn't need a test in game". So every rule of 4.1-4.11 is
now code with xUnit tests, and the campaign parts that only need native's speed model are wired behind switches at 0.
**None of it has run in a game.**

**Rules, game-free, each with its test class** (`tools/tests/CalradiaWorldEngine.Tests/MarchCampaignRulesTests.cs`):

| File (`Gameplay/Party/`) | Covers | Tests |
|---|---|---|
| `MarchGoing.cs`, `GoingRaster.cs` | 4.1, 4.2: the going factor by ground, slope, snow and kind; the clamp; roads; native's forest and desert not counted twice; a path's time; the road choice at slack 1.03 | `MarchGoingTests` |
| `MarchDay.cs` | 4.4-4.6, 4.10, 4.12: the sun's window at 46 degrees; who marches when (D2, D5, D6); the midday halt; rest days; forced marches; a caravan's stages; the day's friction; the campaign gait; B's patches by the measured pace; the 60-day march (0.68) | `MarchDayTests` |
| `MarchCrossings.cs` | 4.3, 4.11: bridge and ford halts (Stirling: 2.3 h); charged once a crossing; caught astride; lurk points; spate and frost; a ford or a bridge by kind; the ford set's hash; the load fix; no party ends its hour in a ford | `MarchCrossingsTests` |
| `MarchOrder.cs` | 4.8: the three march states; the lay-out in each; scouts' spotting and the surprise chance; the broad front | `MarchOrderTests` |

**The builder's going raster** (`tools/world/going_raster.py`, gate `going_gate.py`): an offline stage on a finished
build's outputs, on the same 50 m grid as R-92's sight map (it imports R-92's `sight_raster.py`), written as
`going_<scene>.bin` ("CWGO" v1: a ground byte and two grade bytes a cell; 3.1 MB). Run on `cwe_naval_hyw` 11-14, gate
passed: open 64 % of land, forest 19 %, rock 15 %, settlement 2 %; grade p50 6 %, p90 14 %.
- **Dunes and marsh are empty** on this world: the War Sails campaign map has no Dune or Swamp faces, and the built
  outputs hold no ground-role raster. Marsh still needs S5's swamp mask (4.1).
- **Rock is the campaign's Mountain, Canyon and Cliff faces** (which land parties cannot walk anyway) plus cells steeper
  than 45 %. Painted scree is not read.
- **The snow bits are empty**: no snow line is defined anywhere, and the placeholders (250 m and 450 m above the water)
  are above this world's highest land (234 m). A snow line is a decision still to take.
- The file is generated data: not committed. For shipping it sits beside the road files in the world data module.

**Wired behind switches** (`Gameplay/Party/MarchCampaign.cs`: two postfixes on native's speed model reading a snapshot the
main thread swaps whole, and a saved campaign behaviour):

| Switch | Built | Left out |
|---|---|---|
| `march_going` | The factor of 4.1 from the raster, by kind, on and off the road | Carts (none exist); mud's cart sensitivity |
| `march_day` | Halt at night by the real sun; chases and flights exempt; bandits move (D2); desert caravans in summer (D5); a lord's host stops an hour before dark | Ships (D6: the sea model is separate); B's balance patches |
| `march_midday` | 1 h at noon for a lord's host of 100+, 3 h in summer on desert, dune or steppe ground, none in winter or when urgent | Men sitting down in the world |
| `march_rest_days` | The evening's decision (4 days at home, 2 in enemy land or on a hard stretch; never when urgent), the day held, morale +2, saved | Healing, buying food, foraging; the camp kept up by day; ford waits; storm days |
| `march_forced` | Up to 3 h past dark for a chase, a flight, a relief or a late muster; next day 85 % and 1 % losses, two nights double | Shared counter with `march_paces`' tiredness (they are separate for now) |
| `march_gait` | Native's size term replaced by the kind's gait | The camp and column friction hours; the patches by role |
| `march_route_going` | RoadRouting compares the road's time with the native path's time on the going (sampled every 50 m; with no raster, its length x 1.27), at slack 1.5 for a host and 2.0 for a caravan (4.16) | The road leg's own grades (its time is its length and tier bonus, as before); off-road detours round marsh |
| `roads_ai_detour` | A road stretch off walkable campaign ground is passed by native's own way round (4.16) | |
| `march_crossings` | A party over a bridge segment halts on the far side for 4.3's halt (by its foot, its riders and the bridge's lanes); not when chasing or fleeing; halts under a game minute are skipped | Carts; passes (no halt by design); the column narrowing in the world |
| `march_crossings_sim` | In an auto-resolved battle a defender astride a bridge, attacked by a party it failed to spot (native's visibility curve on its spotting range, one roll a battle), strikes at a third (on the bridge) or a half (closing up) of its strength | The share by elapsed halt time (two fixed shares instead); "attacker" is read as the battle's attacking side, not a meeting engagement test |

**Offline proof, 2026-11-14 22:25** (the coordinator's shared no-game slot, commit 9e570388): compile 0 errors;
harmonycheck and harmonycheck --saves exit 0; xUnit 129 passed, 0 failed.

**The player's own sprint (R-99, `move_sprint`)** sits beside the paces without touching them: the paces are the
party's, the sprint is the player's body. A man of his held to the party's pace cannot sprint past it.

**Rules only, not wired**, and why:
- `march_fords`: the engine RE (retyping navmesh faces in memory) is not done; it is the engine lane's.
- `march_lurk`, `march_caravan_stages`: each gives an AI party an order (wait at a point; stay the night in a town).
  Orders to native's AI need a game run to see what native does with them.
- `march_order_threat`, `march_broad_front`: lay-outs of the shown column, on top of `party_column`, which has not passed
  its own run yet.
- `march_scouts_ai`: **the gate is answered: no.** Native's AI (`MobilePartyAi`, `DefaultMobilePartyAIModel`, read
  11-14 on 1.5.7) never reads a party's spotting range (`SeeingRange`), so a spotting bonus for scouts would change
  nothing the AI does. The surprise rule is used where we decide ourselves: `march_crossings_sim`.

**Decisions applied overnight under the user's 11-14 instruction** ("keep building everything and don't wait for me to
make decisions, just do what you recommend"):

| Decision | Applied | Why |
|---|---|---|
| What counts as rock in the going raster | The campaign's Mountain, Canyon and Cliff faces, plus any cell steeper than 45 % | The built outputs hold no ground-role raster; those faces are where the rock is, and land parties cannot walk most of them anyway, so the campaign effect is small |
| The snow line for lying snow | **None: the snow bits stay empty** | Seasons are parked by your word, no snow line is defined anywhere, and this world's land tops out at 234 m above the water. It is a choice to take when seasons come back |
| Marsh | Empty until S5 writes a swamp mask | As 4.1 says |
| Scouts off screen (D9) | Not wired (the gate above) | D9 was "yes, once the gate shows native's AI reads spotting range". It does not |
| The player's sprint (R-99) | `move_sprint` and `move_sprint_ai` go to 1 in the profile once the combined run shows no crash, with the README off line `move_sprint=0` | CLAUDE.md 2: what is built ships on |
| The pace key | **[** (`OpenBraces`) | Free in every key table and in our own polled keys (the key census of run 20261114_223703; xUnit). N, the first pick, is polled by the free camera's orders |

### 4.16 Do parties keep to the road? What was found, and the fix (2026-11-14 night)

You asked (11-14): "Do we have a proper realistic road and path system and does the ai use them?" As shipped in 0.1:
**the road system is there, and the AI mostly did not use it.**

**Measured.**
- **In a game** (run `20261114_234110`, MiniHy, 1.5.7, 19 minutes): 325 trips considered a road; of the 82 that got an
  answer, **10 took the road**, 45 found the road "longer than native's path x 1.15", and 26 had a road route the mod
  refused as unwalkable. A 1,414-man host sent from Sargot's road to the next town (Charas) took no road and marched
  47 m beside it.
- **Offline, on the whole road graph** (`tools/world/road_route_census.py`, 19,861 pairs of settlement gates 1.5-9 km
  apart on `cwe_naval_hyw`; the straight line stands for native's path, so these are floors for the road):

| | Road taken, of trips that have a road |
|---|---|
| As shipped: road time within 1.15 x the bare distance | **4 %** |
| Blind, slack 1.5 | 43 % |
| On the going, slack 1.03 (this doc's first figure, D7) | 20 % |
| On the going, slack 1.5 | **77 %** |
| On the going, slack 2.0 | **92 %** |

**Why.**
1. **Roads wind, and the rule compared them with a ground-blind distance.** A road route takes 1.56 x the straight line
   (median; 1.23 x at the best tenth). The country between is not free either: the straight way takes 1.27 x its length
   on the going (forest, slopes). So on real ground the road is only 1.21 x the cross-country way, but the rule saw 1.56
   and allowed 1.15.
2. **A fifth of the road segments cross ground the campaign map calls unwalkable**: 293 of 1,419 (47 km of 886 km), most
   of it pass roads over the campaign's Mountain faces, some through villages' RuralArea faces. One such stretch made the
   whole route invalid.
3. Not a cause: road legs waiting to be built. They are built within seconds and the party paths again.

**The fix** (both switches 0 until a run passes; they ship on):
- **`march_route_going`, the realistic road choice.** A party takes the road when its time is within **1.5 x** the time of
  its native path on the going (a caravan **2.0 x**). In a world with no going raster the path's length x 1.27 stands for
  its time. A host keeps to the road unless the country really is much shorter; a caravan keeps to it wherever one
  reaches. Bandits stay off the roads, as before.
- **`roads_ai_detour`.** Where the road itself crosses unwalkable campaign ground, the party leaves it by native's own
  path and rejoins it where it is walkable again, instead of not taking the road at all.
- Road routes the mod still refuses are now logged with their reason.

**D7 is revised by this** (applied overnight under your 11-14 instruction): the slack is 1.5 for hosts and 2.0 for
caravans, not 1.03 and 1.5. At 1.03 a host would have taken the road on a fifth of its trips; armies marched by road.

**Proof to come:** `play:marchgait` now measures the choice over 160 trips, as shipped and with both switches on, and sends
its host from Sargot with them on, with a picture.

## 5. Decisions

**Your answers, 2026-11-14:** "Yes to all decisions, except d3 I want resting if realistic and d4 I do want fords". D1,
D2 and D5-D9 are as recommended; D3 is option (b), designed in 4.10; D4 is option (b), designed in 4.11. Your two later
steers (the slow-looking march, and paces) are designed in 4.12 and 4.13. D10 is open again, with a new recommendation,
and D11 is new.

**Your answers to D10 and D11, 2026-11-14:** "Yes to both". D10 is (d): real walking speeds separated from the day's
distance, the world part first, then the campaign part; war at about 45-50 % of native's pace. D11 is (a): three paces
(walk, quick march, all-out) for everyone, AI included.


| # | Decision | Options | Recommendation | Cost |
|---|---|---|---|---|
| D1 | Does the ground make war slower overall? | (a) **Yes, realistically**: terrain adds what it adds (I estimate 5-15 % more days per trip; the census says), and B's balance patches scale to the measured pace. (b) **Neutral**: rescale so the mean trip time is unchanged, and the ground only changes which routes are fast | **(a)**. It's the strictly realistic choice, and B's patches already scale with pace | (a): war a bit slower than 55 %, perhaps 47-52 %. (b): one number from the census |
| D2 | Bandits and raiders at night | (a) **Keep moving at night** (native −25 %), as raiders did. (b) Halt like everyone (B as worded) | **(a)**. History is clear that raiders used the night, and it makes night roads dangerous | (a) breaks B's "everywhere" for one kind |
| D3 (**you: (b), rest**) | Midday halts and rest days for hosts | (a) **None** (B as is). (b) A midday hour and a rest day in six | **(a)**. (b) is real, but costs another 15-25 % of war's pace on top of B | (b): war at about 40 % of native |
| D4 (**you: (b), fords**) | Fords | (a) **Bridges only**, as the War Sails map has it. (b) Add fords to the campaign navmesh at shallow river reaches (the roads builder's 40 m `ford` candidates), with depth from the river data and closed in flood (spring) | **(a) now; (b) later**, if you want fords. Editing native's campaign navmesh touches every save's paths: S5's data, and an engine and saves question | (b): a navmesh-edit project and a flood calendar |
| D5 | Desert caravans in summer | (a) **March by night, rest at midday** (camel caravans did). (b) B like everyone | **(a)**, as a small exception for one kind | A per-kind schedule, small |
| D6 | Ships at night | (a) **Sail on at night on open sea; anchor or beach at night on coastal sea.** (b) Native: never halt at sea | **(a)** | Small. Native's sea speed model is separate, so it's one postfix |
| D7 | Slack for roads | 1.03 with the ground counted, against today's 1.15 blind | **1.03**, after the census | None |
| D8 | Should the fighting march slow the campaign? | (a) **Yes, × 0.8 while an enemy is in sight** (Arsuf: short, slow, closed-up marches). (b) Shown only | **(a)**. It's what made a fighting march costly, and it lasts only while the enemy is in sight | A host shadowed by horse archers loses about a fifth of that stretch |
| D9 | Should AI scouts count off screen? | (a) **Yes**: spotting + up to 50 %, and surprise depends on scouts, light and forest. (b) Shown only, as today | **(a)**, once the gate in 4.8 shows native's AI reads spotting range | Small. It makes ambushes (yours and bandits') work better against scoutless parties |
| **D10 (you: (d), 11-14)** | How fast does a host cover ground, and what do you see? You confirmed you mean the men walking in the world. With realistic rest (D3) on B's gaits, big hosts' men shuffle (0.6-0.8 m/s) and cover about 5-7 km a day | (a) Keep B's gaits with rest: war at about 34-39 %; the shuffle stays. (b) Lighter rest: about 45 %; the shuffle stays. (c) Rest plus option C's × 1.3 make-up: about 48 %; big hosts still shuffle. **(d) Separate the walk from the day, in two steps (4.12):** first the **world part**: men always walk at a real gait (foot 1.3 m/s, horses 1.7, carts 1.0), and a slow host walks and halts like a real column, with the campaign untouched. Then the **campaign part**: campaign speed by kind, with size, camp, halts, rest, crossings and terrain taking the time. Every host covers 0.35-0.45 town spacings a day; war at about 45-50 % overall | **(d), in that order.** The world part alone fixes what you see, with no balance risk, and can ship first. The campaign part makes the halts rare (only behind a slow element) and is the more realistic model. It changes B's wording "today's walking speeds" to "real walking speeds" | World part: small, a world-side change only. Campaign part: one postfix, and patches read the pace per role. One day a town is given up for every host (B had already given it up above about 100 men) |
| **D11 (you: (a), 11-14)** | March paces (4.13) | (a) **Three paces for everyone**: walk; quick march (a fast walk with jog spells; horses walk and trot; tiredness, stragglers, lame horses; trains left behind); all-out (run or gallop for minutes, then exhausted). AI chooses by situation; you set yours with a key. (b) Paces for the player only, AI as today | **(a)**. Chases, flights and relief races then look and cost what they did, and `party_pursuit` gets the limit it lacked | Small: two bytes a party, an hourly choice |

## 6. Build plan

After the 1.5.7 port lands (R-64), and only with the queue open. The lanes are named by their work; the relay assigns
sessions and models (CLAUDE.md 10). Each step is behind its switches, and climbs the ladder: offline, compile, one packed
run.

| Step | Parts | Lane | Model | Needs | Tests |
|---|---|---|---|---|---|
| 0 | `MarchRules`: one plain C# class with no game types (the going factor, Tobler, sensitivities, the halt formula, the day window, rest-day rules, spate rules, patch functions of P, threat states), with its xUnit suite | Party movement (G3 / things-todo) | Sonnet | Nothing: it can start now, offline | xUnit as listed under 4.1-4.11 |
| 1 | `march_day` (R-30) + `march_midday` + `march_rest_days` + B's patches scaled by P, and the hunger deaths (D7 of WISHLIST_WORLD) in the same soak | Party movement | Sonnet | Step 0 | The ARMY_MOVEMENT soak (30 campaign days, on and off): the measured P goes into the profile |
| 2 | The going rasters (`going_ground`, `going_grade`), the marsh rule, `going_gate.py` and the route census | World builder (S5) | Opus | A world build slot (booked with the coordinator) | `going_gate.py`; the census: D1's measured slowdown, and D7's slack check |
| 3 | `march_going` + `march_route_going` | Party movement | Sonnet | Steps 0 and 2 | `play:going` questions 1, 2 and 5 |
| 4 | `march_crossings` + `march_lurk` | Party movement | Sonnet | Step 3 | `play:going` 3, 4 |
| 4b | `march_crossings_sim` (`SimulateHit` postfix), and the in-world checks of a fight at a crossing | Battle side (G3) | Sonnet | Step 4 | xUnit; one auto-resolve census in the soak |
| 5 | `march_order_threat` + `march_broad_front` + camps by danger | Party movement | Sonnet | `party_column` proven first (its own `play:marchcolumn`) | `play:going` plus formation questions; frame pair |
| 6 | The `march_scouts_ai` gate: read whether native AI uses `SeeingRange`; then the switch | Party movement (reading); engine lane if a patch is needed | Sonnet, Opus for any engine patch | Step 0 | xUnit; the soak's surprise counts |
| 7a | Ford sites, beds and dressing; `fords_<scene>.tsv`; ford segments in the road graph; `ford_gate.py` | World builder (S5) | Opus | Step 2's world build (same slot if it can) | `ford_gate.py` |
| 7b | **RE:** retyping faces in memory, and the caches native keeps (4.11's risky part 1) | Engine lane (port-157's successor) | Opus, high | 1.5.7 `Native.dll` stamped | The RE gate in 4.11 |
| 7c | `march_fords`: spate, routing, the save fix, the hash | Party movement | Sonnet | 7a, 7b | xUnit; **the save-compatibility pair**; `play:going` ford questions |
| 7d | The distance cache rebuilt for the retyped mesh, shipped in our module | Engine lane | Opus | 7c proven | Load an old save and a new campaign with it; compare AI distances against the stale cache |
| 1a | `march_gait_world` (4.12, the world part): men at a real gait, walk-and-halt spells, the leash, the accordion. Campaign untouched, so it **can go first and ship on its own** | Party movement (PartyPresence) | Sonnet | `party_column` proven (`play:marchcolumn`), as halts use its lay-out; step 0's duty-cycle rules | xUnit; packed run: walking men's mean speed, anchor gap ≤ 50 m, frame pair; your look at a big host |
| 1b | `march_gait` (4.12, the campaign part), if you choose D10 (d): with step 1, as it changes the pace P the patches read | Party movement | Sonnet | Steps 0 and 1a | xUnit; in step 1's soak |
| 8 | `march_forced` + `march_paces` (4.13: the player's key, AI choice, tiredness, all-out limits) + `march_caravan_stages` + D2's night raiders + D5's desert caravans + D6's ships at night | Party movement (+ naval lane for D6) | Sonnet | Steps 1 and 1b; `party_pursuit` proven | xUnit; the soak; a chase in `play:going` |
| 9 | The far tier: dust and standards (ARMY_MOVEMENT 5 item 3) | Looks lane (S1/S2) | Sonnet | Any | Shots, and your eye |

**The order's reasons:**
- **Step 1 first, with 1b.** It is R-30's long-standing build, it sets P, and everything else scales by P. The gait
  change goes in the same soak, because it changes P for armies most.
- **The fords' RE (7b) can run in parallel** with steps 1-5, because it is the riskiest unknown. If it fails, 7c falls
  back to the "virtual ford" test or waits, and nothing else is blocked.
- **The world builder's work (2 and 7a) goes into one world build** where the coordinator can book it (≥ 18 GB to
  claim).
- **One packed run (`play:going`) per step that reaches the game, not one per switch.** The soak is shared with
  ARMY_MOVEMENT's.

**Your playtest checklist, at the end:**
- a host on the march crossing a bridge and a ford in view;
- a climb;
- a midday halt;
- a rest-day camp by day;
- a host closing up as it enters enemy land;
- a caravan stopping at a village for the night;
- bandits waiting at a crossing;
- a flooded ford in spring;
- a big host's walk, which should not shuffle;
- a quick march and an all-out chase.

## 7. Sources

Quality varies. Most of the book-length authorities (Bachrach, Haldon, Harari, Prestwich, Roth, Engels, Verbruggen) were
reached only through the pages below, and those pages are marked. Any figure that comes to matter for balance needs a
check against the book.

1. ACOUP (Bret Devereaux), "How Fast Do Armies Move?", https://acoup.blog/2019/10/06/new-acquisitions-how-fast-do-armies-move/. It uses US Army FM 21-18 and Civil War figures.
2. D. Madden, *The Black Prince and the Grande Chevauchée of 1355*, conclusion, https://www.cambridge.org/core/books/black-prince-and-the-grande-chevauchee-of-1355/conclusion/A6D55AD80CA1D218F4EF13F50C8C2953
3. Wikipedia, "Black Prince's chevauchée of 1356", https://en.wikipedia.org/wiki/Black_Prince%27s_chevauch%C3%A9e_of_1356 (a lead; it cites Sumption and others).
4. Wikipedia, "Battle of Agincourt", https://en.wikipedia.org/wiki/Battle_of_Agincourt (citing Mortimer 2009, pp. 436-7); The National Archives, https://www.nationalarchives.gov.uk/agincourt/campaign-and-battle/
5. Taylor & Francis chapter summary, First Crusade march rates, https://www.taylorfrancis.com/books/9781351921473/chapters/10.4324/9781315250243-12 **[weak: summary only]**
6. WarHistory.org, "Logistic systems before 1850", https://warhistory.org/2017/04/01/logistic-systems-before-1850/
7. Vegetius, *Epitoma rei militaris* 1.9 (the march pace), 1.21-25 and 3.8 (camps), 3.6 (itineraries); summary at https://imperiumromanum.pl/en/article/how-did-the-romans-march/
8. M. Flynn, PhD dissertation (University of Minnesota, under Bachrach), on Carolingian campaigns, https://conservancy.umn.edu/server/api/core/bitstreams/8b5a2171-7633-48be-bd95-930605f1bb85/content. It cites Junkelmann 1986 and Roth 1999. Figures cited: p. 335, fn. 227, 514, 887, 1003-4.
9. Popular quote via a search summary, paved against dirt road **[weak, unverified]**.
10. Wikipedia, "Tobler's hiking function", https://en.wikipedia.org/wiki/Tobler%27s_hiking_function; Wood et al., arXiv 2303.16065, https://arxiv.org/pdf/2303.16065; Internet Archaeology 36, https://intarch.ac.uk/journal/issue36/5/5-1-4.html
11. Wikipedia, "Naismith's rule", https://en.wikipedia.org/wiki/Naismith%27s_rule
12. Wargame design appendix D (Dupuy, *Numbers, Predictions and War*, 1979; van Creveld; Engels; Roth; May), https://lerugray.github.io/wargame-design-book/appendix_d_march_rates.html **[weak: second-hand]**
13. HistoryRise, "Logistics of supplying medieval armies during the Hundred Years War", https://historyrise.com/article/logistics-of-supplying-medieval-armies-during-the-hundred-years-war/ **[weak]**; Altierra, transport speeds, https://altierra.guidesite.co.uk/index.php/Transport_speeds **[weak]**
14. Wikipedia, "Battle of Stamford Bridge", https://en.wikipedia.org/wiki/Battle_of_Stamford_Bridge; English Heritage, https://www.english-heritage.org.uk/visit/inspire-me/blog/blog-posts/battle-1066/
15. Kings and Generals transcript on Mongol logistics, https://rosetta.to/u/kingsandgenerals/how-genghis-khan-supplied-his-army-mongol-logistics-documentary **[weak]**
16. Britannica, "Battle of Mohi", https://www.britannica.com/event/Battle-of-Mohi
17. Wikipedia, "Packhorse", https://en.wikipedia.org/wiki/Packhorse; Florilegium, "On the road", https://florilegium.org/files/TRAVEL/On-the-Road-art.html **[weak]**
18. Horse & Rider, pack loads (US Army 1914 manual), https://horseandrider.com/gear/how-ease-burden/
19. Wikipedia, "Siege of Ryazan", https://en.wikipedia.org/wiki/Siege_of_Ryazan
20. Wikipedia, "Blanchetaque", https://en.wikipedia.org/wiki/Blanchetaque; Wikipedia, "Crécy campaign", https://en.wikipedia.org/wiki/Cr%C3%A9cy_campaign (citing Sumption, Rogers 2000, Harari 1999)
21. Wikipedia, "Battle of Stirling Bridge", https://en.wikipedia.org/wiki/Battle_of_Stirling_Bridge; National Wallace Monument, https://www.nationalwallacemonument.com/the-battle-of-stirling-bridge/ **[weak on the timing]**
22. G. A. Loud (trans.), *The Crusade of Frederick Barbarossa* (Ashgate 2010). The cause of death is uncertain **[not read]**.
23. G. T. Dennis, *Three Byzantine Military Treatises* (1985), *De velitatione*; Einhard, *Vita Karoli* 9; J. Haldon, *Warfare, State and Society in the Byzantine World* (1999), pp. 154-66 **[not read directly]**
24. M. Prestwich, *Armies and Warfare in the Middle Ages* (1996), logistics chapters **[not read directly]**
25. Wikipedia, "Battle of Arsuf", https://en.wikipedia.org/wiki/Battle_of_Arsuf; Medievalists.net, https://www.medievalists.net/2013/05/the-battle-of-arsuf-7-september-1191/
26. Wikipedia, "Strategikon of Maurice", https://en.wikipedia.org/wiki/Strategikon_of_Maurice; the text is G. T. Dennis (trans.), *Maurice's Strategikon* (1984) **[not read directly]**
27. Britannica, "Caravan (desert transport)", https://www.britannica.com/topic/caravan-desert-transport
28. World History Encyclopedia, "The Trans-Saharan trade routes", https://www.worldhistory.org/article/1344/the-trans-saharan-trade-routes/
29. Everything Everywhere, "Caravanserais", https://everything-everywhere.com/caravanserais/ **[weak]**
30. Wikipedia, "Via Francigena" (Sigeric's itinerary), https://en.wikipedia.org/wiki/Via_Francigena
31. A. M. Ramsay, "The speed of the Roman imperial post", *JRS* 1925, https://www.cambridge.org/core/journals/journal-of-roman-studies/article/speed-of-the-roman-imperial-post/76A89AF688E28F402333A032CC1AA40A (abstract)
32. Hall, on English royal travel and messengers (summarising M. C. Hill's list of king's messengers), https://gwern.net/doc/technology/2026-hall.pdf
33. Florilegium, "Messengers", https://florilegium.org/files/COMMERCE/Messengers-art.html **[weak]**
34. Wikipedia, "Yam (route)", https://en.wikipedia.org/wiki/Yam_(route); Wikipedia, "Barid", https://en.wikipedia.org/wiki/Barid
35. Brewminate, "The Reivers", https://brewminate.com/the-reivers-raids-along-the-medieval-and-early-modern-anglo-scottish-border/; Historic UK, https://www.historic-uk.com/HistoryUK/HistoryofScotland/The-Border-Reivers/ **[weak]**
36. Swiss National Museum blog, the Magyars at St Gall, https://blog.nationalmuseum.ch/en/2022/11/when-the-magyar-invaded-st-gall/ **[weak]**
37. Viking Ship Museum, Roskilde, sailing trials, https://www.vikingeskibsmuseet.dk/en/professions/boatyard/experimental-archaeological-research/sailing-trials/trial-voyages
38. Internet Archaeology 36, travel rates (Drennan; Kunow 1980), https://intarch.ac.uk/journal/issue36/5/5-4.html
39. Pursuit (University of Melbourne), "All rivers lead to Rome", https://pursuit.unimelb.edu.au/articles/all-rivers-lead-to-rome
40. Constantine Porphyrogenitus, *De Administrando Imperio* ch. 9, via Encyclopedia.com, "Route from the Varangians to the Greeks", https://www.encyclopedia.com/history/encyclopedias-almanacs-transcripts-and-maps/route-greeks
41. *Maurice's Strategikon*, trans. G. T. Dennis (1984), full text at archive.org (https://archive.org/details/maurices-strategikon.-handbook-of-byzantine-military-strategy-by-maurice-dennis-): I.3, I.9, IX.3, XI, XII.B.18-19, XII.22. Read through a summarising fetch; page numbers not taken, wording to re-check. Its "rear guard fifteen or twenty miles behind" was dropped as a likely mis-reading.
42. Wikipedia, "Battle of Crécy", https://en.wikipedia.org/wiki/Battle_of_Cr%C3%A9cy **[weak]**
43. Wikipedia, "Battle of Hattin", https://en.wikipedia.org/wiki/Battle_of_Hattin **[weak]**
44. Wikipedia, "Battle of Dorylaeum (1097)", https://en.wikipedia.org/wiki/Battle_of_Dorylaeum_(1097) **[weak]**
45. Country Studies, Mongolia, http://countrystudies.us/mongolia/15.htm; Wikipedia, "Mongol military tactics and organization", https://en.wikipedia.org/wiki/Mongol_military_tactics_and_organization **[weak]**
46. Wikipedia, "Battle of Myriokephalon", https://en.wikipedia.org/wiki/Battle_of_Myriokephalon **[weak]**
47. Wikipedia, "Battle of Poitiers", https://en.wikipedia.org/wiki/Battle_of_Poitiers **[weak]**
48. E. McGeer, *Sowing the Dragon's Teeth: Byzantine Warfare in the Tenth Century* (1995), *Praecepta Militaria* **[not read]**
49. D. Madden, *The Black Prince and the Grande Chevauchée of 1355*, chapter "Return to Bordeaux: a test of endurance", https://resolve.cambridge.org/core/books/black-prince-and-the-grande-chevauchee-of-1355/return-to-bordeaux-a-test-of-endurance/1D25CD73C29FC9949980CFD956D9323C; review by M. Raven, De Re Militari, https://deremilitari.org/2019/05/mollie-m-madden-the-black-prince-and-the-grande-chevauchee-of-1355-matt-raven/. Rest ratios from chapter summaries; Madden's Appendix 1 itinerary not read.
50. Medievalists.net, "It's too hot! I'm hungry! The challenges of going on crusade", https://www.medievalists.net/2015/01/hot-im-hungry-challenges-going-crusade/ (Acre-Arsuf: seven rest days in 17; First Crusade pace) **[secondary]**

## Not checked

- No game run, compile or harmonycheck. The game is mid-update to 1.5.7 and the queue is held.
- **The build of 4.14** (2026-11-14): see REQUESTS.md R-89 for its proof status. Not looked at: whether N is free of
  native's mission keys; idle actions for a halt; how riders look at 1.3 m/s; the player's men under orders other than
  "follow"; a save and load with tired parties in a game (the packing is unit-tested).
- Native's −30 % "Fording" was read in the code. **Whether it ever applies to a party on a War Sails bridge deck** (a
  Plain or Desert face over the UnderBridge face) wasn't checked in a game.
- The navmesh census used my own reading of the face-type field (`ints[2] & 255`, as `road_data.terrain_raster` does).
  Areas are 2D polygon areas in map units².
- The 0.1 ms cost per tick is an estimate from the operation count, not a measurement. Section 4.9's run measures it.
- Whether native's AI reads a party's spotting range (`SeeingRange`) for its own decisions. `march_scouts_ai` depends on it
  (the gate in 4.8).
- The march-formation numbers (flank riders, gaps, widths, the 0.8 fighting-march pace) are design choices fitted to
  the sources' shapes, not sourced figures. No source I reached gives men abreast, picket distances or scout distances
  in km beyond the Strategikon's "1 mile".
- The Strategikon was read through a summarising fetch: its wording and numbers need checking against Dennis's book.
- **Fords and saves:**
  - Whether the engine caches group or connectivity data at load, and the face struct's layout. That is the RE in
    4.11, not done.
  - Whether native's mover follows a written path across disabled faces (the fallback).
  - Which module's distance cache native loads when two ship one.
  - Whether agents fight normally in 0.7 m of water in our mission.
  - The NonNavigableRiver faces' lengths along the river: the 40 m × 300 m mean is my arithmetic from count and area,
    not measured per face.
- **Saves:** read in the 1.5.7 code (saveable fields of `MobileParty` and `CampaignVec2`, `ComputePathAfterLoad`).
  Nothing was loaded in a game.
- **Rest days:** the rest ratios are from chapter summaries (Madden) and a secondary article (Arsuf). The midday-halt
  lengths, the rest triggers and their thresholds, and what a rest day buys are my design choices. The 0.68 and 37 %
  figures are arithmetic, not measured.
- The 7-10 km a day "against history" comparison uses ARMY_MOVEMENT's speed table and a 15-20 km town spacing. It is
  arithmetic, not measured.
- **Gait and paces:**
  - The 4.12 table is arithmetic. The friction hours (camp 0.25-1 h, column men / 4,200 per hour) are my design figures
    from ACOUP's column numbers.
  - The jog and trot duty cycles, the tiredness rates (0.5 % stragglers and lame horses an hour), and the all-out limits
    (3 and 2 real minutes) are design choices, not sourced.
  - The gallop's few km and "most dead fell in the rout" are from general knowledge, not checked.
  - Whether Bannerlord's agents pick jog and run animations smoothly from the anchor speed in our column code, and
    whether a fitting "exhausted" idle exists: not checked.
  - The user confirmed they meant the world (11-14).
  - The spell lengths, the 45 s minimum halt, the 50 m leash and the halt spacing are design choices.
  - Whether native has idle actions for men at a halt (lean, drink) usable by our walkers is not checked.
  - Whether horses look right walking at 1.3 m/s in a mixed host is not checked.
- The marsh rule (4.1) is a proposal for S5. The builder has no marsh mask today.
- The k sensitivities and the ground factors for marsh, rock and dunes are design judgements on Dupuy's modern
  multipliers, not medieval figures.
- The crossing throughputs are our arithmetic from rank spacing and gait. Only Stirling's "several hours" checks them,
  and that is a weak source.
- Book sources (Bachrach, Haldon, Harari, Prestwich, Roth, Engels, Verbruggen, the Strategikon) weren't read directly.
  Their figures are second-hand.
- D1's 5-15 % estimate is a guess until the census runs.
