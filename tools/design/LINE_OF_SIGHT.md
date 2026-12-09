# Realistic line of sight (R-92)

**Asked:** 2026-11-14, the user: "I want a realistic line of sight mode".
**Owner:** fieldcraft lane. **Status:** decided 2026-11-14 (section 10: D1 a, D2 b, D3 a, D4 a, D5 a, D6 a, D7 a,
D8 a); building on `claude/r-92-line-of-sight`. No game run has been made, and every switch is default 0.
**Neighbours:** R-89 (`ARMY_MOVEMENT_TERRAIN.md`: the going raster, `march_scouts_ai`, the surprise rule), FIELDCRAFT
(tracking, scouts' trail reports), `Ambush/Detection.cs` (spotting inside a battle), the knowledge layer.

## 1. What changes for the player

With the mode on, you and every party know only what could really have been seen or heard.

- **Your eyes stay as they are.** Men near you are already real men in the world, so a hill or a wood already hides
  them from your eyes. What changes is everything the game *tells* you.
- **The map (precise style).** A party is marked live only while you or your scouts can see it. When it drops out of
  sight, the mark becomes a last-known mark: where it was, which way it was heading, about how many men, and how long
  ago ("seen 3 h ago, heading north-east, about 120 men"). The mark fades over a day, as today. A party that is heard
  but not seen gets a vague circle with no name ("hoofbeats").
- **Warnings.** "X approaching, 0.8 km off!" is given only for a party you see or hear. Today it is given for every
  hostile party within 1 km, behind a hill or not.
- **Scouts.** They report what they can really see from where they stand, through the same rules. Today they see a
  fixed 450 m all round. On a crest they see further than you do, so they see things first. Optionally (D8) they ride
  up to the best crest near their place.
- **Far sightings.** Beyond 700 m, parties are not drawn in the world. When one comes into sight out there, you get a
  quiet line: "A column on the ridge to the north, about 2 km: riders, a hundred or more." It also gets a map mark.
- **Hideouts.** A camp is spotted only if you or a scout can see its smoke by day or its fires by night. Following
  a bandit trail to its end also spots it (FIELDCRAFT tracking).
- **Lookouts and witnesses.** From a lookout, only the lords in sight become sightings. Parties learn of an event
  (a battle, a raid) only if they could see it: its dust or smoke rises above low cover.
- **AI parties (D2).** They act only on parties they see or hear. You can slip past a patrol behind a ridge, or in a
  forest at night, and an AI column can be surprised. That works both ways.
- **Battles (D3).** No change is proposed. In battle you already see with your own eyes, and ambush spotting already
  uses `Detection`.

## 2. Today

| What decides "seen" | Where | Rule today |
|---|---|---|
| Map marks of parties (precise style) | `WorldMap/WorldMapView.UpdateSeen` | Any party within `TravelFamiliarityBehavior.SightMetres` (1,500 m). No terrain. |
| The danger warning | `WorldMapView.WarnOfDanger` | Any hostile party within 1 km. No terrain. |
| Explored map cells | `TravelFamiliarityBehavior.Explore` | A 1,500 m circle. |
| Our scouts | `Party/Scouts.Sight` | The nearest party within `SightRange = 450f`. No line of sight (checked in code). |
| Lookouts | `Alive/PlacesMore.LookFacts` | Lords within 2 km, the first 6. No terrain. |
| Witnessing a fact | `Knowledge/KnowledgeBehavior.Add` | Parties within native `SeeingRange`; settlements within 25 map units. |
| Hideout spotting | `Hideouts/HideoutPatches.SpottingRollPrefix` | Native's hourly roll, 1 − d²/R², which gives a rumour. No terrain. |
| Native "visible" flag | `DefaultMapVisibilityModel.GetMobilePartyVisibilityAndInspectedState` | Distance against the spotting range, and forest −30 % for the target. No terrain. |
| Native AI threats and targets | `DefaultMobilePartyAIModel.GetBestInitiativeBehavior` | Every party within 3 × the encounter-joining radius (`MobileParty.FindNextLocatable`). No sight at all, not even the spotting range. |
| Spotting in a battle | `Ambush/Detection` | Distance, light, a scene ray cast, posture, group size, Scouting. Used by ambushes, siege infiltration and witnesses. |

Things that already tune the spotting range: fog (`Weather/ModelPatches.SpottingPostfix`), torches
(`Night/Torches.SpottingPostfix`), and R-89's `march_scouts_ai` once it is built. The night light model
(`World/NightLight`) gives the darkness and the moon: 0.08 for a moonless night, up to 0.25 under a full moon.

## 3. The model

### 3.1 Data: the sight raster

`sight_<scene>.bin`, written by `tools/world/sight_raster.py` (standalone, or as the builder's stage `build_native_scene.py
--sight-raster` after the scene is written) from a finished world build's own outputs, so it needs
**no world build** of its own (built 11-14 for `cwe_naval_hyw` in about a minute):
- **Header:** "CWSI", version 1, width, height, cell size (50 m), origin (0, 0), height scale (0.1 m), height base.
- **Heights:** u16, the builder's cached terrain grid (`wild_H_<scene>_<terrain.bin stamp>_s12.npz`, exactly
  `terrain.bin` at 12.7 m) averaged over each cell. Sea cells (below the water level and joined to the map's edge) are
  held at the water level, so a ship's mast stands on the water.
- **Cover:** u8 a cell.
  - 0-200: tree density 0-1. The painted tree layers' trees per km² (`native_flora_stream_<scene>.txt`, 256 m cells)
    plus the hand-placed trees of the flora packs, over 30,000 trees a km² (300 a hectare) as dense wood. On the shipped
    world that makes 9 % of land dense wood (≥ 0.8) and 20 % woodland (≥ 0.3), close to the campaign map's Forest faces
    (13 % of land); 4,000 a km² had made 56 % of land "forest". Cells a road runs through are cleared to 0.
  - 201-255: built ground, height = value − 200 m: each town's and castle's edge ring (`hybrid_features_<scene>.tsv`)
    with houses (8 m) inside and the wall (12 m towns, 15 m castles) on the ring; villages 4 m inside. No shipped file
    holds real wall heights, so these are the design's figures.
- **Size:** 1,042² cells of 50 m over the 52 km world: **3.1 MB** on disk and in RAM. It is read once at mission start
  on a background task, from the running module's folder, else the world data folder. Until it is ready, the mode
  answers as today.
- **Gates** (the script exits 1): no holes in the heights, woodland between 1 and 70 % of land, walls for at least 90 %
  of towns and castles, the file's size.
- **Its own gate, `tools/world/sight_gate.py`** (seconds; the builder stage runs it after the map is made), on a written
  map:
  - the header and size;
  - **not stale:** `sight_<scene>.txt` beside the map names the `terrain.bin` stamp it was made from, and a rebuilt
    world with an old map fails;
  - heights within 0.5 m of the terrain grid at 400 cells (sea cells held at the water level are skipped);
  - the cover ranges and the woodland share;
  - built ground at the centres of 90 % of towns and castles.
  - Proven on planted faults on 11-14: a stale stamp, heights 5 m low and heights 5 m high each fail, and the clean map
    passes (worst 0.05 m, 133 of 133 centres built).
- **R-89:** its going raster needs the same heights and forest; its builder can reuse `load_heights()` and
  `tree_density()`.

### 3.2 One question: can A see B?

```
R      = native spotting range of A's party, at day base, in metres   (fog, torches, skills, perks, scouts kept)
       x light(darkness, moon)        1 by day; 0.5 under a full moon, 0.3 moonless; twilight ramps
       x weather                      rain 0.8, snow 0.7 (fog is already in R)
       x vantage                      1 + min(0.5, max(0, eyeZ - targetGroundZ) / 250 m)
       x size(B)                      native's 1.1 - 0.5 e^(-n/200)
       x 0.7 if B stands in forest    native's own forest rule, kept
T      = forest thinning along the ray (3.3)
seen   = terrain and walls clear to B's top  AND  score = R x T / d >= 1
```

- **Day base.** Native halves the range at night with a switch at a fixed hour. We take its number back to the day
  base (× 12 / `GetPartySeeingRangeBase`) and use our own light, so dusk is gradual.
- **Heard** (no sight needed, rough position ±100 m, no count): riders within 150 m, a host of 200+ within 300 m, a
  fight within 600 m.
- **Hysteresis:** sight is gained at score ≥ 1.0. It is lost below 0.85, or when the ray is blocked, two checks in a
  row. No flicker at the edge.

### 3.3 The ray

- A 2D march from the eye to the target, a step every half cell (25 m), heights read bilinear. This is the classic
  horizon test: keep the steepest slope seen so far. The target is visible if the slope to its top is steeper.
- **Each end stands on its local high ground:** the higher of its own ground and the ground half a cell toward the
  other end. The 50 m map averages a sharp crest with its reverse slope, so a man on the crest used to sink about 4 m
  below the crest cell beside him and was hidden. `SightTests.Crest_TargetOnTopIsSeen_BehindTheCrestIsNot` caught it in
  the shared slot (ea417701); fixed in the code, not the test. The same both ways, so symmetry holds.
- **Walls:** a built cell adds its height to the ground.
- **Forest:** while the ray runs below the canopy (ground + 15 m), each step thins it: `T ×= exp(−density × 25 / 50)`.
  - 50 m of dense wood gives T = 0.37; 100 m gives 0.14.
  - So you see a party at a wood's edge, not deep inside it.
  - A watcher in the wood sees out only from near its edge.
  - A road through a wood is a clear lane.
- **Eye heights:** on foot 1.7 m, mounted 2.5 m, sentries on town walls 14 m, castle keeps 18 m, a lookout tower
  +15 m.
- **Target tops:**
  - men on foot 1.8 m, riders 2.6 m, a lord's banner 5 m;
  - **dust** 15 m for 60+ riders or 300+ men on the move, by day, on dry ground, not in forest;
  - camp **smoke** 25 m by day; a camp's **fires** at night are seen at day light;
  - a ship's mast 18 m.
- **Cost:** at most 240 steps (6 km), stopping early once blocked or once T falls below 0.35. That is about 1-3 µs
  (estimated). Arrays only and no allocation, so it is safe on any thread.
- **Near the player:** for the player's own eyes within the full tier (350 m), one scene ray (`Detection.LineOfSight`)
  confirms. The raster can't see a house or a hedge; the scene can. Where they disagree, the scene wins. At most
  4 casts a second, on the main thread.
- **Not modelled:** the earth's curve. The map is compressed 5-7 times, so a real horizon would be wrong here.

### 3.4 Last-known positions

- For the player: one record a party, holding where it was, its heading, a rough count (the same rounding as the
  tracking reads, sharper with Scouting), and the time.
- A new sighting replaces the record. The map and the "ask the scout" key (H) read these records. That is the
  existing `_seen` table of `WorldMapView`, extended.
- For AI parties (D2 c only): the last-known point of the target they lost.
- **No new save data in the first version.** The records live for the mission, as the map's marks do today, so 0.1
  and 1.5.7 saves are untouched. Under `news_physical`, the player's sightings also become knowledge facts, which are
  saved already.

### 3.5 Who watches for the player

- the player;
- each of the player's scouts (`Scouts` agents);
- a lookout or tower the player stands on;
- at night, the player's camp sentries (`Camp`).

Each target is checked from its two best watchers: the nearest and the highest.

## 4. Where it plugs in

| Use | Hook | Switch |
|---|---|---|
| Map marks, last-known, heard circles | `WorldMapView.UpdateSeen` / marks | `line_of_sight` |
| Danger warning | `WorldMapView.WarnOfDanger` | `line_of_sight` |
| Scout reports, H answers | `Scouts.Sight`: the model replaces the 450 m circle | `line_of_sight` |
| Scouts take a crest | `Scouts` places: the best of the centre and 8 points within 150 m, at each re-target (every 5 s); 9 height reads, no ray | `line_of_sight_crest` (D8) |
| Far sighting lines | the player's sight check, for a party first seen beyond 700 m, at most one line a minute | `line_of_sight` |
| Lookouts | `PlacesMore.LookFacts` | `line_of_sight` |
| Witnessing facts | `KnowledgeBehavior.Add`, party and settlement loops (rare events) | `line_of_sight` |
| Hideouts | `HideoutPatches.SpottingRollPrefix`: the roll only counts with sight of the smoke or fires; following a trail to the camp spots it | `line_of_sight` |
| Native "visible" flag | not built (D1 a): native's flag is untouched | none |
| AI initiative and flight | transpiler in `GetBestInitiativeBehavior`: each `FindNextLocatable` call becomes `Sight.NextSeen(ref data, party)`, which skips parties it can't see or hear. A target it already engaged stays while within 1.5 × R | `line_of_sight_ai` (D2) |
| R-89 surprise (`march_crossings_sim`) | "the defender spotted the attacker first" = `Sight.Sees(defender, attacker)` | R-89's switch |

**API for other lanes:**
- `Sight.Sees(MobileParty a, MobileParty b)` and `Sight.SeesPoint(Vec3 eye, Vec3 top)`;
- `Sight.PlayerKnows(MobileParty p, out LastKnown k)`.

The rules sit in two TaleWorlds-free files, `SightRaster.cs` and `SightRules.cs`, so the xUnit project compiles them.

## 5. Cost budget

| Part | Work | Budget |
|---|---|---|
| The player's sight | Every 0.5 s: parties within reach (native's locator, no allocation), at most 64; 2 rays each, at most 16 targets a frame | ≤ 0.05 ms a frame, main thread |
| Scene rays near the player | ≤ 4 casts a second | ≤ 0.02 ms a frame |
| Scouts' crest | 9 height reads a scout every 5 s | negligible |
| AI (D2) | A pair cache (4,096 slots of 16 B, kept 10 s real). A miss costs one ray. At most 300 rays a frame across threads; past that, the cache's answer or "seen within 0.5 R" | ≤ 0.2 ms a frame CPU over all threads |
| Memory | Raster 3.1 MB; caches ~0.1 MB | ~3.2 MB |

- No LINQ, no allocation and no settings parsing in the checks. Settings are read once per mission.
- The raster loads off the main thread.
- A frame pair (R1 ride, per 360 m window, p95/p99/worst) is needed for `line_of_sight` and for `line_of_sight_ai`
  before either ships.

## 6. Switches (all default 0)

| Key | What it does |
|---|---|
| `line_of_sight` | The player's knowledge: the map, warnings, scouts, far lines, lookouts, witnesses and hideouts follow sight. |
| `line_of_sight_ai` | AI parties act only on parties they see or hear (D2). |
| `line_of_sight_crest` | Scouts ride to the best crest near their place (D8). |

The tunables are constants in `SightRules`, not switches: forest 50 m, vantage 250 m / +50 %, dust 60 riders,
hysteresis 0.85.

## 7. Tests

**xUnit (`tools/tests/CalradiaWorldEngine.Tests/SightTests.cs`, fixture rasters built in the test):**
1. Flat open ground: seen if and only if d ≤ R.
2. A 40 m hill between the two: blocked. Raise the eye 60 m: seen.
3. A target on a crest against the sky is seen. 10 m behind the crest it is not (the reverse slope).
4. Forest: 40 m of dense wood between is seen; 200 m is not. A target one cell into the wood is seen only within
   0.37 × 0.7 R. A road lane through the wood is clear.
5. Walls: a wall cell between blocks. An eye on the wall (14 m) sees out.
6. Light: day 1, full moon 0.5, moonless 0.3; twilight is monotonic.
7. Dust: 200 riders behind a 6 m rise are seen by day on dry ground. In rain, or at night, they are not.
8. Hysteresis: a score that wobbles around 1.0 gives one gain and one loss, not a flicker.
9. Hearing: riders at 140 m are heard behind a hill; at 160 m they are not.
10. Symmetry: with equal eyes and tops, A sees B exactly when B sees A (terrain only).
11. Raster IO: a fixture round-trips. Outside the map is open and flat, and doesn't crash. Bilinear reads are exact at
    cell centres.
12. Bounds: a 6 km ray takes at most 240 steps; a blocked ray stops early (step counts, not timings).
13. Last-known: a record is replaced on a new sighting, ages, and its rough count matches the tracking rounding.

Also (built): the pair cache, the scouts' crest, and a test of the builder's real file (env `CWE_SIGHT_MAP`) that
checks a known place and measures the ray's cost on real ground.

**Game run (`play:sight`, `-Naval -Module CalradiaWorldEngineMiniHy`; `Tests/AutoTestSight.cs`; an omnibus word, about 3 minutes):**
it pins `line_of_sight` and `line_of_sight_crest` on and puts them back. The sight map must be in the module folder first (copy
`sight_cwe_naval_hyw.bin` into MiniHy). **O1 (run 20261115_092233) failed it, and the cause was the word, not the feature:**
the day range at this world's scale is about 600 m times the party's size factor, so all ten parties within 1.5 km were out of
*range* (nearest 690 m), none came closer in 180 s, and the player had no riders, so "0 scouts sent" and nothing was compared.
The sight logic itself ran (4,107 checks, 8.3 ms of main thread in all, 0.0053 ms a frame). The word now:
1. **Table:** for each party within 1.5 km, its distance, the range the rules give the player, whether the map's line is clear,
   and whether the book marks it. Check: nothing is marked that the rules hide (past 1.15 x its range, or behind ground or woods).
2. **Walk:** the player walks (teleport steps of 3 m every half second, as the trail word follows prints; disclosed) toward the
   nearest party that is out of range. Checks: it is not marked while out of range, and is marked once in range with a clear
   line (distance and range logged); or, if the map's line to it is blocked, it stays unmarked (the hidden case, logged with
   the distances). If no party is out of range the transition is reported as not observed.
3. **Scouts:** six riders join (a player could recruit them), the scouts go out for 45 s. Check: scouts were sent. Reported, not
   required: how many sightings were first a scout's (it needs a party lying ahead). Not proven yet: "a scout on a crest sees it first".
- The light at the start and end: a dusk inside the run shows the range shrink (start hour in the run's mode).
- Main-thread cost ≤ 0.05 ms a frame.
- `play:sight_off` pins the switches off: must fail.

**Result, O4 (run 20261116_035035, MiniHy, `sight` PASS):** the day range 600 m; of 11 parties within 1.5 km, 1 in range and clear
(Looters at 39 m, marked) and 10 out of range, none marked; "nothing is marked that the rules hide: 0 wrong". The player walked
483 m toward Endry of the Brotherhood's Party: it was first marked at 332 m of its 455 m range, not before ("not marked while out
of its range"). 4 scouts went out for 45 s (36 crest places, 0 sightings: no party lay ahead). Main-thread cost 0.0075 ms a
frame over 6,022 frames. **Not observed in the game:** a party in range behind ground or woods staying unmarked (none of the 11
was; the terrain blocking is proven only by the offline tests and the real-map ray cost), and a scout seeing a party first.
**The R1 frame pair (2026-11-16, MiniHy, the R1 ride `ridetour:0,12 rideroute:town_V1,village_V6_2,village_V1_1,town_V1 realpace`,
one DLL built once, gc 99, the sight map in MiniHy written and gated in a slot):** ON `set:line_of_sight=1`, run 20261116_061840;
OFF `set:line_of_sight=0`, run 20261116_074021. The ON arm ran first, so any warm-up favours the OFF arm: the conservative side.

| | frames | mean | p50 | p90 | p95 | p99 | worst | over 33 ms | over 50 ms | over 100 ms |
|---|---|---|---|---|---|---|---|---|---|---|
| ON | 17,501 | 20.3 | 18.5 | 26.4 | 32.0 | 43.8 | 272 | 774 | 84 | 7 |
| OFF | 17,391 | 20.5 | 18.8 | 26.6 | 31.5 | 42.0 | 211 | 694 | 64 | 7 |

- **Reading:** no sustained cost (mean -0.2 ms), the tail within what two runs of the same ride differ by (S2's run
  20261116_044705 on the same route: p95 32.8, p99 44.5, 838 frames over 33 ms; this pair's OFF arm had 694). Eleven windows of 360 m:
  the ON arm was worse in five and better in six on the frames over 33 ms. Frames over 100 ms equal (7 and 7). The ON arm's worst
  frame (272 ms, 06:12:34) was a loader frame (NativeSettlementLoader; no SightLogic time in its list). The sight logic itself
  measured 0.0075 ms a frame in `play:sight`. The ON arm logged 11 sight lines; the OFF arm none.
- **Caveats, said plainly:** the arms were not adjacent (older tickets ran between them, 06:18 to 07:30); the enforced GPU limit
  was 113.4 W (110.0-121.5) for ON and 114.1 W (110.0-131.8) for OFF, SM clock 1923 and 1851 MHz, so ON had a little more headroom;
  p99 is +1.8 ms (4 %) and frames over 50 ms +20 in 17,000, both inside the run-to-run spread but not a proof of zero.
- **Result:** `line_of_sight` and `line_of_sight_crest` are **shipped ON** (code default and profile 1, README row with the off
  line `line_of_sight=0`). `line_of_sight_ai` stays 0: it has had no game run and no behaviour pair.
- **The sight map for players:** generated data, not committed. It is written into the world's data folder by `build_native_scene.py
  --sight-raster` (the coordinator is adding it to the water rebuild and the release build's world list) or, for an existing world,
  `python -I tools/world/sight_raster.py --module <world data module> --out <that folder>` (a minute; `sight_gate.py` checks it).
  Without the file the mode answers as without the mode.
- `line_of_sight_ai`'s transpiler is put in at load when the key is on, or in any test run (autotest.txt present). In a
  player's game at 0 nothing is patched, so the README's off line stays a true off. Once in, it reads the key when used
  (`SightAi.On`, refreshed each mission tick), so in a test run a word's Pin or a `set:` turns it on or off; at 0 the
  search takes native's path. SettingsLoadTime needs a kind for "fixed at load for players, switchable in a test run"
  (asked of the unit-tests lane, 11-15). The word logs
  the AI's counters (checks, rays, hidden, heard). A behaviour pair (a patrol passing a hidden player) is still to write.

Frame pair: an R1 ride (`ridetour`) with `set:line_of_sight=1 set:line_of_sight_ai=1` against both 0, per 360 m
window. Pictures of real, named places go to the user before any default changes.

## 8. Build plan and effort

| Step | Effort |
|---|---|
| Builder: `tools/world/sight_raster.py` from the build's outputs, with its census gates (no world build) | done 11-14 |
| `SightRaster` / `SightRules` and the xUnit tests | 1.5 days |
| The player's side: map, warnings, scouts, H, far lines, lookouts, witnesses, hideouts | 2 days |
| AI: transpiler, pair cache, hysteresis (D2 b) | 1.5 days |
| `play:sight` and frame pairs | about 3 runs |
| **Total** | **about 6.5-7 days** (D1 a and D2 b, as decided) |

## 9. What not to do

- No engine ray casts for distant parties. The scene isn't loaded far out, and they run on the main thread only.
- No hiding of men in the world. Your eyes are already real.
- No per-agent sight in battles. `Detection` already handles ambushes there.
- No changes to G3's `OpenWorldBattles` or `FieldTeamAI`.
- No real-world sight ranges (D6).
- Native's forest rule is not counted twice: −30 % applies for a target standing in forest, and the ray's thinning
  only for wood *between* the two.
- No new save data in the first version.

## 10. Decisions for the user

**Taken 2026-11-14.** The user, through the relay: "Recommended for all". The relay put the recommended options to
them with D1 as (a). So: **D1 (a)** our own displays only, and native's "visible" flag is untouched (no
`line_of_sight_native` switch, the hook below is not built); **D2 (b)**; **D3 (a)**; **D4 (a)**, the builder's
map, shared with R-89; **D5 (a)**; **D6 (a)**; **D7 (a)**; **D8 (a)**.

**D1. What the mode hides from you.**
- **(a) Recommended.** Our own displays only: map marks, warnings, scout reports, lookouts, hideout spotting and
  witnesses. Part of the 2 days above; no risk to native code.
- (b) (a), plus native's own "visible" flag. Native quests and AI read it. +1 day and a quest audit. Risk: a quest
  that waits for a party to be "visible" could stall.

**D2. AI parties.**
- (a) Unchanged: they see by a plain radius, through hills.
- **(b) Recommended.** They act only on parties they see or hear, with hysteresis, so they can be surprised and you
  can slip by. +1.5 days, ≤ 0.2 ms a frame. Risk: a transpiler on a native method, and more AI-on-AI battles, because
  parties stop fleeing armies they can't see.
- (c) (b), plus searching: an AI that loses sight rides to the last-known point and looks. +2 days.

**D3. Battles.**
- **(a) Recommended.** No change: your eyes are real, and ambushes already use `Detection`.
- (b) Hide the enemy count on the battle bar until their men are seen. +1 day, with G3.
- (c) Enemy team AI ignores formations it hasn't seen. G3's area; +3-4 days, and a frame risk with 2,000 men.

**D4. Terrain data.**
- **(a) Recommended.** A builder sight raster: ~13 MB of RAM and one world build, shared with R-89's going raster.
  Offline tests are possible.
- (b) The scene's own heights at runtime: no build, but main thread only, and unproven far from the player. No offline
  tests.

**D5. Parties seen beyond the 700 m drawn tier.**
- **(a) Recommended.** A map mark and a quiet line ("a column on the ridge to the north, about 2 km"). Inside the
  estimate above.
- (b) Also draw distant stand-ins, banners and a dust plume, where the eye would see them. New rendering work:
  +3 days, plus frames and memory to measure.

**D6. Sight ranges.**
- **(a) Recommended.** Native's spotting range is the cap: 1.2 km by day at 2x before skills, and fog, torches and
  scouts already tune it. Hills, forest, walls and night take away; height adds up to +50 %.
- (b) Real-world ranges: a man at 3-5 km, an army's dust at 10 km and more. Out of scale on a map compressed 5-7
  times, and more rays.

**D7. Players' switch.**
- **(a) Recommended.** A `battle_settings` line only, off until proven; then your yes to ship it on.
- (b) Also a toggle in the Esc campaign options panel. +0.5 day.

**D8. Scouts climb.**
- **(a) Recommended.** Scouts ride to the best crest within 150 m of their place, checked every 30 s. +0.5 day,
  negligible cost.
- (b) They keep their column places.

## 11. Not checked

Settled since the design (11-14): native's AI search runs in `Campaign.PartiesThink`, a plain loop on the campaign's
thread (1.5.6 code); `MobileParty.SeeingRange` calls the visibility model each time; the tree density and its
calibration (3.1); the moon values (`NightLight.Light` code, not only its comments); D1 (a) leaves `IsVisible` alone, so
who reads it no longer matters here.

- **The native code was read in the 1.5.6 decompile only:** `GetBestInitiativeBehavior` and its `FindNextLocatable`
  calls, `GetPartySeeingRangeBase`, `PartyBase.NumberOfMenWithHorse`. harmonycheck on 1.5.7 is queued (a no-game slot);
  the transpiler logs how many calls it replaced, and a 0 is reported as a patch failure.
- How often the AI search runs per real second under `realpace` (the AI counters in `play:sight` will say).
- The real wall heights of the native cores (the design's 12 / 15 / 8 / 4 m are used).
- The ray's cost on the real map: the xUnit test measures it in the queued slot.
- **"The party list":** I found no on-screen party list in our mission. I took it to mean the map marks, warnings,
  scout reports and H answers.
- Compile, xUnit and harmonycheck: queued in one no-game slot; no game run yet.
