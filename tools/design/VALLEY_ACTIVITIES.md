# Valley activities (R-125, the valley RPG brief, 2026-11-24)

The user, 2026-11-24: "keep developing and testing until the mod is absolutely brilliant with lots to do ... Think full medieval RPG and simulator."
Plan: `VALLEY_RPG_PLAN.md` (shared notes). This lane's part: hunting, fishing and foraging, places with a story, work for coin, travellers and
camping, in the user's valley (`CalradiaWorldEngineSim`, world `cwe_naval_rm89vc2`). Bar: something to do every 60-90 s of riding.

**Player moment:** I ride out of Sargot at dusk. A man on his doorstep with a hound looks at the tree line and tells me where the deer
come down. I go there, and a pack of wolves shows between the trunks as the light goes. Nothing placed by hand: the woods are S5's land use,
the doorstep is S5's cottage.  **Pillars:** land with a story, people with routines, the body as the interface.

## 1. The census (offline, no game): `tools/design/things_to_do/valley_census.py`

Roads out of Sargot (valley only), ridden at 8 m/s. Share of the road with the activity in reach, and the longest ride with none:

| road from Sargot to | km | woods | water | ruins (passes) | shrines | work gangs |
|---|---|---|---|---|---|---|
| castle_village_V7_2 | 1.1 | 0 % / 139 s | 0 % / 139 s | 9 % / 78 s (1) | 11 % / 79 s | 18 % / 114 s |
| village_V1_1 | 1.3 | 0 % / 158 s | 0 % / 158 s | 0 | 19 % / 93 s | 57 % / 48 s |
| castle_V1 | 1.7 | 0 % / 218 s | 0 % / 218 s | 0 | 13 % / 93 s | 68 % / 39 s |
| castle_V7 | 1.9 | 12 % / 207 s | 25 % / 183 s | 5 % / 154 s (1) | 6 % / 152 s | 17 % / 203 s |
| castle_village_V8_1 | 4.7 | 26 % / 206 s | 38 % / 183 s | 14 % / 204 s (8) | 5 % / 432 s | 33 % / 203 s |
| castle_village_V2_1 | 8.0 | 16 % / 678 s | 0 % / 1005 s | 3 % / 910 s (3) | 8 % / 288 s | 49 % / 256 s |
| **R1 loop** | 10.1 | **0 % / 1264 s** | **0 % / 1264 s** | 4 % / 514 s (6) | 11 % / 300 s (9) | 61 % / 101 s (10 gangs) |

(Full table over the 19 valley roads: run the census; woods reach 5 of 19 roads, water 3 of 19, ruins 11, shrines and work gangs all 19.)

**What it says.** Work gangs are the one activity the roads already run through (R1: 61 %, a gap of 101 s). Shrines are ok on short roads, thin on
long ones (R1: 300 s empty). Ruins are rare (R1: 4 %). **Woods and water are not on the roads at all** (R1: none in 21 minutes): hunting, fishing, foraging
and wolves are destinations, not wayside sights, and nothing told a rider they were there.

## 2. Why the woods were empty of game

`WildlifeLogic.TerrainAt` reads the campaign map's terrain face. Nature's woods are painted onto the ground (`nature_woods.py`), the faces under them
say plain, steppe or rural, so the planner picked hare and deer on the meadows and no boar (boar needs forest, swamp or night), and the hunting, foraging and
compass words found no forest. Wolves were abroad only at night (21-5).

## 3. The fixes, all behind switches (default 0; the valley build profile sets them 1)

| switch | what the player sees | proven |
|---|---|---|
| `wildlife_valley_woods` | the painted woods are forest: deer and boar in them, foraging there, hunting words find them; the hunters' and fishers' leads (section 3) point to them | offline: `LandWoodsTests`, `woods_table_test.py`; game: pending the daily activity run |
| `wildlife_wolves_dusk` | wolves from 19 h at dusk where trees close in (40 % woods within 100 m), a pack out stays till dawn | offline: `WolfHours` tests; game: pending (ForcedHour) |
| `wildlife_packs_come` | wolves come by themselves at night at all: since 0.1 the 200 m rule for game refused every pack spot (130-180 m) and every wolf of it, so a pack all but never came unforced (only by a pitched camp with the player 20 m or more beyond it); now a wolf may come in 120 m off out of view, and a pack closes when half its wolves are within 85 m (two wolves that never moved held one at 107 m) | offline: `PackRulesTests`; game: pending (`things_wolves`, `hunting` with it at 1; at 0 both are the off arm) |

| `alive_foraging_sight` (0) | a rider is told of a forage patch from 40 m (within 75 degrees of his look, a clear line to it), "Wild greens off to your left, some 30 paces away", not only within 14 m: a patch is laid 80-125 m off anywhere round him, so a straight ride met one about once in nine (vc7 20261125_091805: 17 laid, none told). `Logic/ForageSight`, `Gathering.Tend` | offline: `ForageSightTests`; game: `things_gather` / `things_road` with it pinned on, pending |
| `alive_places_land_lookouts` | the land's lookouts: the summits a road passes (the highest ground within 300 m, 30 m over the lowest within 700 m, a road within 150 m, the country open to 1.4 km and more), read from the world's own heights, become lookout places: pointed out to a rider who passes, found at the top (the country round sketched on his map), a cairn of native stones raised on each while the player is within 320 m. The valley's builder table held 15 shrines and no lookout, so `things_places` found none | offline: `lookouts_table_test.py` (synthetic hills), `LookoutRulesTests`; the valley's 9 summits listed from vc6's heights (below); game: `things_places` PASS vc7 20261125_091805 (9 read, a cairn of 4 `stone_pile_b` heaps raised, told at 169 m, found, 2 places sketched); **1 in the profile since 11-25** (README off line `alive_places_land_lookouts=0`), as is `alive_places_saddle` |

Data: `land_lookouts_<scene>.tsv` (the lookouts): `python -I tools/design/things_to_do/lookouts_table.py <heights npz> <native_road_graph_<scene>.tsv> <out> --sites <wilderness_sites_<scene>.tsv> --assets <custom_assets_<scene>.tsv> --places <land_places_<scene>.tsv> --settlements <native_settlements_<scene>.tsv>`,
written at the daily build beside `land_woods_<scene>.tsv`; the heights are the window build's (`<scene>_heights.npz`: H, cx0, cy0, sp). vc6's table: 9 lookouts (sight 1.6-2.1 km, 66-136 m from a road).

Data: `land_woods_<scene>.tsv` in the world's data folder (the module's `WorldData.Root`), written from S5's land use:
`python -I tools/design/things_to_do/woods_table.py <land_growth_landuse.npy> <land_growth_landuse.json> <out>`. Cell 25.4 m, 385 x 385 for the valley, 16,171 closed
cells (11 %). **Use the land use the world was built from:** the valley worlds (vc1-vc3) come from S5's run7_w2 (`cwe_fb2\runs\run7_w2`), not run8_w1; a table
from the wrong run differs in 0.7 % of cells (first made from run8_w1 by mistake, caught by faster-builds-2; the census numbers were the same on both). The
daily build writes the table at the cut-off for the world it builds. Without the file nothing changes; the DLL logs `wildlife: the woods of <scene>: ...` when it loads one. Test word `landwoods:<file>` names another.

**Leads (R-125 lead system):** nobody on the road knew the woods or the water were there, so people at S5's cottages, farms and hamlets say so, and the
chosen answer pencils the place on the map:

- `land_hunter` (cottage, farmstead, hamlet with woods within 900 m): where the good ground is (pencils the nearest stand), a haunch of meat, whose wood it is.
- `land_fisher` (cottage, hamlet with water within 350 m): where they fish (pencils the water; Fishing finds the pitch 70-140 m ahead), a string of fish.
- a `ruin` choice in `land_hamlet` and `land_cross_old`: "an old house nobody went back to" (pencils the nearest deserted place).
- the place conditions `woods<=N` and `water<=N` are metres to the nearest painted woods and water, known in play; the choice conditions are `near:wood:N`, `near:water:N`, `near:ruin:N`.

## 4. Gaps and the plan (cut list in order)

1. **Work for coin** (`WorkSiteTasks`, `alive_work_tasks` = 1 in the profile): S5's gangs are WorkSites of kind field, so the 'lend a hand for a day labourer's coin' already reaches them (on foot, use key on a worker; a rider is told to get down). Fixed here: a field gang was told as 'at work at the work'; it is now 'the fields' (0411dc30). Open: the valley run has not shown the hand-lending on a field gang yet (the word `things_worksite` covers it: told from the saddle, a hand lent, produce bought); pasture flocks are not WorkLife places, so no hand there.
2. **Camping** (`camp_pitch`, `camp_life`, the T key; test `camp` PASS 20261101_091048): exists and works anywhere; wolves roll twice as often at a pitched camp, and with the dusk switch from 19 h among trees. Nothing new built; a player learns of it only from the tutorial/hint, which is a question for the town lane.
3. **Shrines on long roads** (R1: 300 s empty): `land_cross_*` events; more shrines are the model's call (S5), not placed by hand.
4. **Fishing on the road:** water is off the roads; the fisher lead is the only way a rider learns of it.

## 5. Not checked

The vc7 tips (b2a5f406) built clean. `alive_places_land_lookouts`: whether the native stone heaps (`stone_pile_*`, scaled 0.55-1.35) read as a cairn from the saddle, and whether the summit is one a horse can climb,
have not been looked at by a person (a picture is owed). The pencilled leads and the dusk wolves wait for the daily valley activity run. Three of six wolves never moved (vc7 20261125_094441): the log says orders dropped off
the navmesh, 112 of them, so the three given the widest offsets from the cluster's point were ordered to ground the navmesh does not hold, every 0.4 s; the fix (`wildlife_packs_come`: the order goes on to a point a quarter, half or three quarters
of the way back to the beast, `PackRules.Fallback`) is unproven: "sent to a point nearer the beast" in the same log line counts it.
`things_road`'s worst gap between signs (3.3 min against the bar's 3.0) is the land's own density, not a defect: no finds are put to fill a gap (the user, 11-22), and a land place is told of only while it has a tale on offer
(`Tales.HookFor`), so a stretch with no tale on offer at that hour is quiet (the vc6 ride: nothing from the shrine at 2.1 min to the farmstead at 5.4). More tales for the kinds that tell none now (deserted houses 103 of 124,
cottages 123 of 265, farmsteads 57 of 112, stretches 95 of 108) is S5's and the town lane's writing, not a switch; it stays open.

## 6. Runs

- **20261124_163320** (faster-builds-2, rm89vc3, tree claude/valley-activity-1124 26287963 = 1cc746ee + town 66c536b4; `set:wildlife_valley_woods=1 set:wildlife_wolves_dusk=1`):
  the woods table loaded (16,171 of 148,225 cells); `play:hunting` found a wild forest in the valley (6 deer), boar strike, kill, butcher, gamekeeper and poaching ok.
  FAIL "running at them": the test's scripted hunter got no nearer than 47 m in 10 s (its spot in dense woods), so the deer never alerted (-1 m, empty verb).
  FAIL "a pack of 4 by a fire": the pack circled at 78-89 m for 60 s, the same FAIL as 20261108_140846.
  **CRASH** 16:32:49.526 Native+0x5EDEC9, 2 ms after "no fire: the wolves go in", as the test kills a wolf with its own blow, 190 ms after its bite. The crashing thread is a native
  frame-move worker with CLR frames; the agent read is a horse-animated agent not in Mission.AllAgents. Not seen on MiniHy (11-08: wolf shooting and skinning ok). Cause open.
  `things_hunt`, `things_wolves`, `things_land` never ran. Re-run asked: same tree + `set:wildlife_strike_guard=1`, words things_hunt, things_land, things_wolves, hunting last.
  **Cause (decompiled 1.5.6, not yet proven by a run):** native's CommonAIComponent.OnTickParallel fades a riderless mount that may rout (Mission.CanAgentRout, then
  our Scouts.CanRout, which says yes to any riderless mount outside the camera's view cone) from inside Mission.AgentTickMT, the parallel tick that walks
  Mission.AllAgents by index; an unseen agent goes at once, so a deleted agent is still ticked. Our animals are riderless mounts (SpawnMonster). Which mount
  it was, the dump does not say. **Fix:** `rout_mounts_on_main` (0; native told no, Scouts' main tick fades the same mounts by native's own test, Logic/LooseMountRule
  and its tests) and `crash_managed_frames` (0; the crash file names the managed caller). claude/valley-rpg-wild ef26cd52; re-run asked of faster-builds-2 with both at 1.
- **20261124_194505** (faster-builds-2, rm89vc3, tree f4f303bf = 3492f5e3 + town b4618d98; the valley switches, `rout_mounts_on_main=1`, `crash_managed_frames=1`): no crash, not void.
  Native asked 1,063 times whether a riderless mount may rout and was told no each time; nothing was faded on the main tick (one crash in 240 runs before: one clean run is
  not proof; MiniHy with loose horses next). `hunting`: the deer heard a running hunter at 63 m and fled (59 -> 95 m; the herd's ground 21 % woods, the hunter 3.4 m/s:
  163320's FAIL was his 2.2 m/s walk in dense woods, a walker heard at half the range); the fire pack circled at 55-62 m and went (closest 35 m). FAIL "no fire: the wolves
  go in": two of four wolves never left their spawn (146, 142 m for 75 s), the middle stayed at 107 m, and the pack waited for it to come within 85 m. `things_hunt` PASS
  (deer and boar by arrow, butchered). FAIL `things_wolves`: the 200 m rule refused all 12 spot tries ("in view"), and play:hunting's pack left its 10 min pause over most of
  the word's five minutes. FAIL `things_land`: land_company's walker crossed the far side 1.4 s after the test checked (the world's stretch, not a regression: the tale's
  code is the same as in 20261124_121020's PASS). Fixes: `wildlife_packs_come` (0), the test's pause cleared and the walker given time and 25 m past the far side.
  A 1,312 ms frame at 19:42:51 when the campaign day rolled (managed heap 0.6 -> 1.05 GB): not this lane's; to the coordinator.
- **20261125_005648 and 20261125_014037** (faster-builds-2, vc6; the vc7 tip 8ede399e fixes): PASS `things_camp` and `hunting` (Artem's deer, boar and wolf; "a pack came by itself": 6 wolves at 138 m, so `wildlife_packs_come` works).
  FAIL `things_hunt` and `things_wolves`: the arrows were aimed straight at the chest with no drop (30 arrows at deer 25-34 m off, none hit; a boar was hit only from 1-6 m): a native arrow falls 1.1 m at 30 m and 9.7 m at 90 m. `Logic/ArrowAim`.
  `things_wolves` also failed "forced steps: ClearPackCooldownForTest" (a word's own forced pack paused the night's: a pack a test sets no longer does, `PackRules.Pauses`). `things_gather`: held back by the director's rule (a kind not
  twice within 240 s: things_road's last herb 38 s before), the ride goes on to the patch he is told of. `things_road`: six rolls at 0.35 all lost on the dice (7.5 % of rides; `Happenings.MissOdds`). `things_land`: land_left's place lay in
  Talivel's reach, the ride in entered the village (places clear of villages first). `things_places`: no lookout in the valley table (`alive_places_land_lookouts`).
- **20261125_091805 and 20261125_094441** (faster-builds-2, vc7 b2a5f406, no crash, not void): PASS `things_places` (the land's lookout told at 169 m, found, 2 places sketched), `things_camp`, `hunting`,
  `things_hunt` (deer 1 of 6 arrows, boar 3 of 3: the aimed arrows work), `things_land`. FAIL `things_gather`: 417 s of spiral at a canter, 17 patches laid, none passed within the 14 m a patch is told of from (a patch is laid 80-125 m off, so a
  straight ride has about one chance in nine of passing the one it lays; 0 questions held back by the director): a game fault, not the word's (Relay 11-25): `alive_foraging_sight` (0) tells him of a patch from 40 m, in the cone of his look and
  in clear sight, which side and how far, and the word stays a plain ride. FAIL `things_wolves`: 22 arrows, 3 hits on two wolves (23, 26, 25 of 60 hp), and the pack runs on its third hit, so a kill is three on ONE wolf: the word keeps to
  its mark. The 23-26 is native's own damage model for an animal (decompiled 1.5.6): missile magnitude = (relative speed / launch speed)^2 x arrow + bow damage, then x 0.8 for a body, arm or leg hit of a non-human (1.2 for head or neck), so a
  wolf running away takes less than one running in; the boar's 29/48/54 are body, head and speed. assets-hunt: the data is as set (wolf 60, boar 100, deer 31), a chest-height aim (1.0, not 0.6) is used now; three wolves never moved (above). FAIL `things_road` on one check, the 3 min bar (worst 3.3 min between signs at 2.1 to 5.4 min; the odds check
  now passes: 4 rolls lost, 17.9 %); the places a rider is told of from the saddle were not counted as signs, and `alive_places_saddle` was not on for the word: both now. `alive_places_saddle` and `alive_places_land_lookouts` go to 1 in the profile.
- **20261126_205141 and 20261126_211845** (faster-builds-2, vc8, batch 2): PASS `things_road` (worst gap 2.7 min), `things_wolves` (hp 40, chest-height aim), `things_worldquest`; `things_gather`'s foraging check PASS with `alive_foraging_sight`
  (told 39 m off, "Healing herbs off to your right, some 40 paces away", 1 of 1 from sight range; the switch is 1 in the profile since); `things_hunt`'s aim at the chest centre hit 2 of 8 deer and 4 of 8 boar arrows.
  FAIL `things_places`: the cairn lay by the standing stone at Ab Comer and was told of from the stone, so the ride at it found it already heard of (a test-word bookkeeping fault: it now chooses a place not yet
  heard of and stops when THAT place is told). FAIL `things_gather` "used by the key (cottage)": the first find told was a land place with a tale, whose key starts the tale (the word takes a plain find now,
  `Land == null`, 360 s). FAIL `things_hunt` "deer butchered": the key returned "" while the boar's and the wolf's worked; unexplained: the word presses again after 10 s and prints the state (`ButcherState`). FAIL
  `things_camp` (hideout_forest_15): the raid began, then 300 s with nobody killed or fled, 42 against 26. Not a stalled reserve (the brief's guess): "standing+reserve 42+0 vs 26+0" at the start, every
  defender stood (21 taken where they stood, 5 spawned at the camp's points); the "1+25" line is the NEXT battle, after the campaign ended this one. The cause read from the log: the test's own jumps (1200 m out,
  then 500) left the player's column where it was first shown, about a kilometre back, and he walked into the camp alone (immortal; the enemy's 122 hits "on men outside every fight" were most likely on him, not shown); vc7's mountain_8 raid took 254 s the same way
  and passed in time. The word now waits at 500 m for the men to come up by their own walk and prints how far they were when the raid began; `battle_stall_watch` (1, log only) says "battles: STALL" with each
  side's centre, spread, targets and movement when nobody has fallen for 30 s, or a reserve has not moved for 30 s while it has room.
- **Column hurries (Relay design call 11-26, after the vc8 raid):** `column_hurries_to_fight` (0): in the player's fight, or with one within 300 m of him, his men drop the march's
  pace (no PaceHold; in his fight every man of his side past 60 m has his speed limit lifted: native's run and gallop under the charge); most of them past 1.5 km when his fight
  opens: "Your men are far behind." (`Logic/ColumnHurry`). Proof asked of batch 3: `things_camp` (the word's wait, records how far the men were when the raid began) and
  `things_camp_ride` (a plain canter in from 700 m, with the switch; three in four men within 60 m inside 60 s), with `things_camp_ride_off` as the off arm. Caveat on the vc8 cause:
  PartyPresence catches up a marching man more than 90 m behind the player to his rear when nobody sees it, so the column may not have been far back; the new lines decide it.
- **The camp waits for the column (11-27, replaces the two fixes above; shared notes roadmap/CAMP_FIGHT_PLAN.md):** `camp_waits_for_column` (0). `column_hurries_to_fight`
  and `column_rallies_to_player` are removed: both sped the men up after the fight had begun (batch 4 vc10 20261127_165423 FAIL; batch 5's rally pass, 20261127_184711, came from
  reserves created beside him, "5 sent to you, 0 reached you"), and neither ever shipped on. The camp's own causes (its middle, the sentries, the alarm running out) now go
  through `HideoutPresence.HoldTurn` from `HideoutRaid.Begin` and hold (`Logic/CampTurn`) until three in four of his men are within 60 m of him or not yet in the world; those
  come in at his side as the raid's reserves only where he cannot see them (`PartyPresence.Hidden`; counted in view / unseen either way). While it holds, the nearest three
  of its men shout (native's yell; no AI state is set: Cautious + SetLookAgent crashed both start loads, 20261128_045216 / _050307), and he is told the gap every 15 s; a weak party (under a third of the camp) is told the odds and that he
  can still ride out; a party of nobody is never turned on. His blow, his missile (`you struck first (a missile)`) or the signal starts it at once. Inside the camp's ring his
  men drop the march's pace. Words: `things_camp_hold` (40 men) and `things_camp_hold_start` (the new game's party), the player mortal, one camp named by `hideout:<id>` and
  emptied and filled natively in every arm; their `_off` arms hold the switch off. `things_camp_ride` and `things_camp_rally` are gone; `things_camp_ride_off` stays as the
  plain ride at the shipping settings (the off arm for `things_camp_stall`).
- **The stall rule and blows on the player (11-27, the vc8 raid read again):** why nothing broke the 300 s stall. KeepFightGoing's backstop (no blow for 40 s: everyone idle is walked to the
  nearest enemy, wherever he is; 40 s more: the weaker side leaves) never fired: no "no blow struck" line. A hit on the player by a man of his fight counts as the fight going
  (`NoteBlowOnPlayer`, so that a man alone under blows is not told his attackers "fled"), and the camp struck the immortal, passive player 122 times in 300 s, so the clock never ran
  out while his 42 men never fought. A hideout raid has no field AI (native counts it a hideout battle, not a field battle), so the backstop is the 40 s one and the close-in walks
  only men within 150 m of an enemy. `fight_stall_men_clock` (0, `Logic/StallRule`): the close-in reads blows between the fight's men only (not the player's on them, nor theirs on
  him); the end still reads every blow, so no "they fled" while he is struck. It skips men already in reach of their enemy, and probes the first three men walked for a way to
  the enemy (stall probe: navmesh island, path exists or NONE). Off, the rule is as it was (tests: on and off agree whenever no blow fell on the player). Batch 3 word:
  `things_camp_stall` (the plain ride-in, the hurry held off, the switch on: the fight ends and the camp is cleared), its off arm `things_camp_ride_off`; every camp word now
  records the close-ins, the blows on the player and where his men are at the end. Not the stall's cause: "25 of 26 in reserve" (the "1+25" line is a second raid that began
  1 s before the world closed, when the word, failed, still stood the player in the camp's middle).
- **The camp holds its posts (11-27, Relay: "you own hideout_posts"):** `hideout_posts` (1 since 0.1) never posted anyone. `HideoutDefence.PostMen` reads the camp's people
  3 s into the raid, after `HideoutPresence.TakeMen` has emptied that list into the fight ("0 melee men hold the passes and 0 archers the raised spots" in vc7's two raids and
  vc8's); and `OpenWorldBattles.Post` takes only the fight's men, so the old list could not have worked since the camp's men were first adopted. The player's moment: up the
  path, two bandits stand in the gap with spears and arrows come from the platform. `hideout_posts_roll` (0, `Logic/PostRoll`): `TakeMen` writes each man it hands to the
  fight on the camp's roll (whichever runs first: tests of the order), `PostMen` hands the posts out from it (only men the fight holds), the roll is cleared as the raid ends;
  a posted man is not walked off his post by KeepFightGoing's close-in or the stall rule; and the player within 15 m releases him as one of his men does (the player is no
  fighter of the battle, so the release never saw him). Batch 3 word: `things_camp_posts` (things_camp with the switch; more than 0 men posted, the raid still won and the camp
  cleared); its off arm is `things_camp`, whose record now says "the camp's posts N men".
- **Batch 3 (vc9, faster-builds-2, 11-27; rm89\BATCH3_VC9_RESULTS.md), the wild words read:** PASS `things_camp_posts` (L1 20261127_074415: "25 men sent to the passes and
  the raised spots" at hideout_mountain_2, the raid won in 238 s, the camp cleared; off arm `things_camp` L2 20261127_080808: "the camp's posts 0 men"): **`hideout_posts_roll` is 1 in the
  profile since** (README off line `hideout_posts_roll=0`). PASS `things_gather`, `things_hunt`, `things_wolves`. The camp pairs did NOT prove their switches, though they read as
  passes: in `things_camp_ride` (L4 20261127_084111, first camp word of the load) the player's men were not in the world at the ride ("your men (none shown)") and were spawned
  beside him when the fight began, so "100 % within 60 m after 0 s" says nothing of `column_hurries_to_fight`; its off arm had 12 men still standing 2.6-3.3 km back where the word
  before had ended (the word's jump to the next camp left them), the battle watch's "spread 286 m". `things_camp_stall` passed with 0 close-ins: the stall rule never ran (the camp
  broke on morale at 119 s with 104 of his men against 29 -- the test army was ADDED to each word, 31, 65, 104). FAIL `things_camp` (shipping switches): the word's own jump from where
  the smoke was seen (370 m) into the ring and the middle began the raid "with your men 386 m off"; they came on in a 3 m block at 2.85 m/s (two STALL lines' centres) while their
  formations charged -- TakeMen lifts the march's speed limit as the fight takes them, so that pace is native's movement under the order, not ours (the batch 4 record says) -- and
  the camp struck the immortal player 602 times, so the old stall rule never fired; 300 s out, 15 killed. FAIL `things_places`: the cairn lk_1 was never told -- the word's line, 60 m
  to one side on a bearing from where the word began, ran up the hill's far flank 45-63 m below the top; vc9's heights hide the top from all 18 of its checks (the game's "line
  blocked 18", offline with the ray test that is now lookouts_table.py's `told_from_road`), and from its own road it is seen 162 m out. FAIL `things_worldquest` (R-126's word, our FindPerson): the giver Vorard of
  Usanc never came -- no "settlements: entered" and no "people: visit to" line: FindPerson stood the player at Usanc's map position, ~70 m from its visit circle's centre (a village's
  circle is 65 m), so the visit that brings its people out never began; vc8's pick, Echarfurd, entered. The settlement table's row is the same in vc8 and vc9.
- **Batch 4 intake (wild, 11-27):** the camp words made fair (no switch: test words): (1) the jump to a camp stands for the ride and his men ride it with him -- men of the word before
  more than 300 m off are sent off unseen and the party is shown again at him (`MenWithHim`, `PartyPresence.TestDismissPlayerMen` as play:livery does), then up to 90 s for all to
  stand within 60 m; (2) the army is topped up to twice the camp, not added; (3) no jumps up the approach: `things_camp` walks in at a trot (4 m/s) holding while his men are more
  than 45 m behind, `things_camp_ride` canters in (8 m/s) without holding, both through the ring into the middle; (4) records: "15 s into the fight: N of your M men moving, at
  v m/s, the fastest w; their orders" and "blows between the men N (the first at t s)" (`OpenWorldBattles.MenBlows`, the stall clock's own count). The pairs then mean something:
  `things_camp_ride` / `_ride_off` for `column_hurries_to_fight`, `things_camp_stall` / `_ride_off` for `fight_stall_men_clock` -- launch L4 WITHOUT set:fight_stall_men_clock (batch 3
  set it at launch, so its off arm had it on; the stall word pins it itself). FindPerson stands the player at the settlement's visit-circle middle (`SettlementPresence.CentreOf`)
  and, when the person is not found, says whether the visit began. `lookouts_table.py` v2: a summit is a lookout only if a rider's eye on the road passing nearest sees the game's
  mark over its top or near face from 50 m of road 56-170 m out (a guard: all 9 of vc9's pass it), and writes where he is told and where the road passes; `things_places` rides that
  road (`RoadNetwork.BehindAlongRoad`, or the chord, `LookoutRules.ChordRide`). Tests: lookouts_table_test.py 25 checks, LookoutRulesTests (+5), PostRollTests (the default 1).
- **Batch 4 `things_places` (vc10 run 20261127_155651), and the fix for batch 5:** the road ride works now: lk_2 told at 169 m "ahead", found at the top.
  FAIL "from the lookout: 0 more places sketched on the map (2 places within 1.5 km)". The reveal ran ("places: lookout lk_2: 0 places pencilled"); the radius and the ids are
  right. But `Places.Look` pencils only the wilderness table's places, and the valley has 24 of them (15 crosses, 9 summits). lk_2's 1.5 km held two: lp_cross_9, at 1183 m, which
  the same word had just found, and lk_3, at 1269 m, which it was told of on the way to it. So there was nothing to sketch, and the check counted known places as if they could be.
  The fix is `alive_places_lookout_land` (0, `Logic/LookoutView`): the top also sketches the land simulation's inns, alehouses, hamlets, mills and windmills (deserted hamlets
  too) within 1.5 km. A place counts if the sight map's ray reaches its roof or sails from the true summit (the map's 50 m cells sit 4-21 m under it, so that is added to the eye).
  The nearest of each kind comes first, then the nearest others, at most six, told in one line ("From up here you make out an inn to the east, two hamlets to the north and
  south-west...") and pencilled on the map as dots, saved with the heard places. Offline on vc10: 3 to 12 seen from each of the nine summits (lk_2: 8). `things_places` now
  counts what the top can still tell before it is found, and with the switch on it needs the land's places. Pair for batch 5: `things_places` with `set:alive_places_lookout_land=0` / `=1`.
  Tests: LookoutViewTests (12).
