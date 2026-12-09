# Things to do: status (2026-11-01; the wild and road rows re-checked 2026-11-12)

**2026-11-12, things-todo-wild:** the rows for hunting, wolves, contracts, hunters, fishing, herbs, camps, travellers, looting,
road ambushes and places below are re-checked against main a2b19a53 (0.1 as released) and the 622 run folders kept in
`%TEMP%\cwe_runs`. Every proof named is on the old whole-map world `cwe_naval_g2` (Mini); nothing of these rows has run on
the shipped `cwe_naval_hyw` yet. The other rows are as written on 11-01.

**What players got differs from the shipping profile** (the relay's audit, 11-13; checked in the released module's
battle_settings.txt): the 0.1 zip turns ON `alive_foraging_saddle`, `alive_fishing_saddle`, `wildlife_open_game`, `alive_wayside`,
`alive_roadside_hold`, `alive_work_tasks` and `alive_wayside_tales`, though the profile below says 0 for each. Where a row says
"off", read "off in the profile, on for players". MiniHy carries the same settings. Also found by the audit, in 0.1:
**no ruin, shrine or lookout is ever found in a new campaign** (Places reads the wrong file before the world exists:
`alive_places_load_fix`, off), AI hunters freeze on a herd 160-300 m off (`alive_hunters_range`), a pad can't land a fish
(`alive_fishing_strike_key`), and escorted refugees stop at the first junction (`alive_roadside_escort_walk`).

For `GOAL_OPEN_WORLD.md` section 3. Written from the code on main (a9a09cd3), the world data of the live module, and every
retained log. No game was run for this.

**In short:** everything is switched on and most of it has code that reads as complete, but almost nothing has been done
by a player. Only 10 test words have a retained PASS. All but one date from 2026-10-24, and those force their key step.
Four of the eight activities on the goal's checklist have no retained run at all: hunting wild game, herbs, contests and
bandit camps. Neither has looting, which follows every fight. Riding between two towns, a player meets too little at
present, and two of the commonest things can't be met from the saddle.

## First runs on the shipped world (cwe_naval_hyw, MiniHy = the players' settings), 2026-11-13

Run **20261113_015007** (branch 3c220952; `things_gather`, `things_camp`, `things_wolves`; no step forced):
- **Bandit camp, end to end:** hideout_mountain_8, 3.3 km off, 16 men: spotted walking in by its smoke at 360 m; the ring started the
  visit; standing in its middle started the raid; the player's men won it by themselves in 184 s; native's aftermath; the camp cleared
  (20 -> 0 men). **Looting:** the native loot laid on 5 bodies, the player's men stripped bodies, a body searched by the use key (the
  native loot screen), 136 denars of purses paid. The word FAILED only on its last count: goods +3 against +2 expected; the third piece
  was the player's own fallen man's kit (loot_own_fallen), which the count left out. Test fixed (dc823865); a rerun gives the PASS.
- **Herbs from the saddle:** a rider told of a patch, down, gathered by the use key: 4 portions, Scouting XP. **Fishing on foot:** the
  point at the bank, "Fish" through its prompt, a bite as it came, a fish by the key. **A wayside shrine** told of and used by the key
  (+1 morale). The word FAILED on the fisher's pitch: 52 looks, no ray met water. The test rode without turning the camera, and the
  look ahead follows the camera; fixed in the test (dc823865).
- **Wolves:** no pack came in five minutes of wild night with the switch on, and the log said nothing. The reasons are now counted
  (Wolves.PackReport) for the next run. Until then: not one natural pack in any log, on either world.
- Toll ledger (HOTFIX row 11): run **20261113_013007**, see coordinator_to_lanes.md.

Run **20261113_040756** (`things_ambush` and `_off`, `ambush_lure_ahead` and `battle_rout_ends_encounter` on for the word): **void.** The
10 ambush sites were found (by 8 of 99 hideouts), but no bandit band was within 400 m of any of them (nearest 445 m), so no fight
happened. The word now camps up to two days for a band to reach a site by itself. The battle-menu fix (HOTFIX row 4) has its own pair,
`routend` / `routend_off`, using G3's broken-army fight (6fed79fb).

Run **20261113_064420** (`things_places`, `things_road`, `questlines`; `alive_places_load_fix=1`, `alive_hunters_range=1`):
- **Places load (HOTFIX row 23):** 219 in the table, 129 stand in this world (88 shrines, 41 lookouts). A standing stone near Sargot was
  found on riding over and prayed at through its prompt (morale 0 -> 3). A tower near Veron Castle was found, and 2 more places were
  sketched on the map. The word FAILED on the telling: neither place was pointed out from the saddle at 134 m. The sight line aimed at
  the place's middle, which is inside the tower. It now aims at the near face and the top (6fed79fb), and the result line says why
  (`SightReport`).
- **AI hunters (HOTFIX row 24):** 4 hunting parties, 1 drive line in all, each home within 1-3 min. As shipped (run 20261113_015007):
  2 parties, 28 drive lines. The freeze is gone; the parties still caught nothing (0 beasts in both runs). Making them hunt well is
  `alive_hunters_stalk` (unproven).
- **The road (`things_road`):** a wounded man by himself 7.1 min into the ride, near Charas, tended through the talk. FAILED on the
  sign gap (7.1 min with nothing; the hero rode on foot after the places word) and on a "forced" `KillAgentCheat`, which was the game
  killing its own wounded man. The guard now counts only calls made from test code (6fed79fb).
- `questlines` (the town lane's): the tribute's "clear" stage never counted, though its fights were won normally (no rout); the third
  was a hideout battle, which the clear kind skips by design. The town lane took the count (a38b9f1e: a log line for each win, and a fix
  behind `alive_quest_lines_clear_at_start`); its run waits for 1.5.7.

## What counts as proof here

Searched: all 409 run folders in `%TEMP%\cwe_runs` (2026-10-24 to 2026-11-01), the `playtest_logs` in the repo, and the logs in
`Modules\CalradiaWorldEngine`, `CalradiaWorldEnginePairs` and `CWEBisect`. `VANILLA_PARITY_AUDIT.md` says the old run
folders are deleted. That's true before 2026-10-24; these are newer, and run ids below can be opened there.

- **Test** is a `PASS <word>` line in a run's `autotest_result.txt`, with its run id. Those runs force steps (see "Forced"),
  and all but `camp` are 549-597 commits to `src/` old.
- **Unforced** is what a log shows happening outside that activity's test: in the ride tours, perf runs and playtests.

## Switches

Every switch in the table is on in the accessor default and in `battle_settings.shipping.txt`, except `wildlife_hares=0`.
The live `battle_settings.txt` overrides seven keys (`rock_pilot`, `ground_plates`, `flora_tree_radius`, `flora_tree_budget`,
`flora_cell_overlap`, `flora_radius`, `terrain_ring`), none of them an activity's.

## The activities

| Activity | Switches | Test word | Retained proof | How a player finds it | Density | Missing to finish it |
|---|---|---|---|---|---|---|
| **Hunting: deer, boar, butchering** | `wildlife`, `wildlife_max=36`, `wildlife_poaching`; `wildlife_open_game` (off) | `things_hunt` (unforced), `hunting` | **Unforced: `things_hunt` PASS 20261108_093021** (g2): deer and boar that came by themselves, killed with arrows in the air, butchered by the use key; meat, hides, Scouting and Bow XP. `hunting` FAIL 20261108_140846 only at its wolves step | Herds are seen from the saddle (spawned 200-600 m off, out of view); on foot within 2.5 m of a body, [F] | 256 m cells. Forest 52 % deer or boar, up to about 9 groups within 600 m (cap 36 animals). Plain 10 % deer by day, none at night. Steppe: wild horses only. Mountain: **nothing huntable** | The same word on the shipped world (hyw). `wildlife_open_game` on once it has run there |
| **Wolves** | `wildlife_wolves`, `wildlife_pack_reach` | `things_wolves` (unforced), `hunting` step 6 | **None.** `hunting` FAIL 20261108_140846: the pack came, "0 bites"; `wildlife_pack_reach` (a pack only where a walk reaches the player) came after that run and has not run. `things_wolves` has never run (queued 11-12, run A) | They come for you: at night, in the wild, more at a camp | A roll every 20 s of wild night, 1 in 5 (more at a camp, in winter); six men about or a fire hold them off | A run. No howl (no native sound) |
| **Hunting contracts** | `jobs_hunting` | `things_huntjob` (unforced; written 11-12, not run) | **None** | A headman's native issue line; the boards list village issues | Villages (307) | A run: the contract by talk, the cull or the feast's meat hunted, told and paid |
| **AI hunters, joining a hunt** | `alive_hunters`, `ask_hunt`; `alive_hunters_stalk` (off) | `things_joinhunt` (+`_off`; written 11-12, not run) | Unforced: hunts come out by themselves (466 in the runs of 11-07 to 11-12) but **took 15 beasts in all**: they run at game that hears them at 65 m and outruns them, and a herd seen 160-300 m off is picked and dropped twice a second. Joining: **never** | Seen working the land; "[F] Ask to join the hunt". With `alive_hunters_stalk` a hunt within 110 m says who it is | By day, near the player: a roll every 90 s, 2 in 5 | `alive_hunters_stalk` proven (the party waits back with the hounds, one man goes in low and shoots), then on: without it a joined hunt almost never pays |
| **Fishing** | `alive_fishing`, `alive_fishing_shore`; `alive_fishing_saddle` (off) | `things_gather` (unforced), `fishing` | Unforced, on foot: the point by the bank, "Fish" through its prompt, a bite as it came, a fish by the key (`things_gather` 20261108_154613, g2). That run **FAILED its rider's step**: the pitch had been laid and told of two minutes before (log 15:32:01, 15:32:27) and a cell's pitch never came back once dropped. Fixed 11-12 (it stands again where it stood); not run | On foot within 10 m of water, a prompt. With `alive_fishing_saddle`: a fisher's pitch on the bank 70-140 m ahead of a rider, who is told within 45 m | Any bank; 35 "fish" work sites show villagers at it | `things_gather` PASS with the fix, then `alive_fishing_saddle` on |
| **Chopping block (R-137)** | `alive_woodchop` (off), `alive_woodchop_hit_at`, `alive_chop_hand_blows` (off; 11-30: blows from the hand's downswings, as vc13 run 20261130_223601 counted one a pass of the ~80 s clip) | `things_woodchop` (+`_off`; written 11-29, not run) | **None** | Native's log and axe with a wood heap, laid unseen by a village yard; told within 25 m on foot; "Split firewood" at native's lumberjack point | One block a village within 300 m of the player | A run. Open: whether native's villager axe loop plays on the player's agent (the word fails if not) |
| **Felling a tree (R-137)** | `tree_felling` (off; needs `flora_cells_trees_native`) | `fell_tree` (+`_off`; written 11-29, not run) | **None** | Facing one of our own cell trees on foot within 2.6 m: "Fell the tree". Painter trees are never offered | The cell trees (182,277 on vc11); how many stand by the lanes is counted by the word | A run. The look of the beech stump under a pine (shots) |
| **Herbs, foraging** | `alive_foraging` (needs `fatigue`); `alive_foraging_saddle` (off) | `things_gather` (unforced) | Unforced: a rider told of a patch, down, gathered by the use key: 4 portions, Scouting XP (`things_gather` 20261108_154613, g2; `things_road` 20261108_092040 told of 5 patches in 11 min) | With `alive_foraging_saddle` patches are laid for a rider as a clump of 5 and he is told within 14 m. Shipped 0.1: on foot only | 55 % of 128 m cells before terrain; about 30 per km². At most 6 at once. None in desert or snow | The whole word PASS (its fishing step failed), then `alive_foraging_saddle` on |
| **Odd jobs** (`Jobs`, `JobsMore`) | `alive_jobs` and its `_bounty`, `_gate_curfew`, `_gate_traffic`, `_hideout`, `_escort_ambush`, `_courier_seal` | `jobs` | Test: PASS 20261024_155146. Forced: `DeliverForTest`, `Count(1)`, `Tick()` loops; taken without a talk. Unforced: none | A notable's native issue line ("I heard you may need some help"), and the boards | One kind a notable, in 57 towns; how many are open at once isn't measured | One real job end to end, by talk. Bounty, gate traffic and escort success have never run |
| **Notice boards** | `alive_jobs`, `alive_jobs_boards_more`, `alive_notice_weekly` | `jobs`, last step | Test: PASS 20261024_155146. Unforced: boards are placed (live log); **never read** | By each town's gate, inside the wall, placed at 400 m; a shop sign stands in; "[F] Read the notices" | 57 towns; none in villages or castles | The prompt used for real, not `nb.Read()` |
| **Work sites** (`WorkSites`) | `alive_work` | `worksites` | Test: **none**. Unforced: sites load (232) | Villagers working by the road | 232 sites, plus 118 wilderness working sites | **Nothing to do there**: I found no job or task offered at a site. Scenery only |
| **Contests** | `alive_contests`, `_joust`, `_bets`, `_deeds`, `_announce`, `_wind`, `_odds` | `contests` (not the joust) | Test: **none**. Unforced: herald placed in 5 runs; no contest played | A herald outside the gate, a proclamation, the boards | Only a town holding a native tournament, within 1.5 km of it; not on demand | A run. The test scores hits by `ScoreHitForTest` |
| **Arm wrestling** | `alive_tavern_armwrestle` | **none** | **None** | A tavern patron's "Care to arm-wrestle?" | Town taverns with contest seats | A test word, a run |
| **Fist fights, brawls** | `alive_tavern`, `town_fights`, `alive_tavern_group_brawl` | `brawl`, `townfight` | Test: `brawl` PASS 20261024_170624 (after a FAIL at 155146). **`townfight` FAIL** 20261024_204359, not rerun | Answer a patron wrongly | Town taverns | Rerun `townfight`; a brawl won in a real run |
| **Bandit camps** (`Hideouts`, `WildSites`) | `hideouts`, `hideout_stealth`, `_posts`, `_recall`, `_handoffs`, `_signal`, `_ghost`, `_alarm` | `things_camp` (unforced), `hideout`, `hideoutorders`, `hideoutboss` | Test: `hideout` PASS 20261107_164512 and `hideoutboss` PASS 20261107_192339, 20261108_180145 (g2; both force their steps). **Unforced: none**: `things_camp` has never run (queued 11-12, run A) | Smoke seen at 350 m by day, 250 m at night (a column over the trees since 11-07); rumours as a ring on the map; asking | 99 spots. Within 350 m of only 24 of 70 town routes | A raid to the end: camp cleared, gold and loot gained |
| **Travellers** (`Happenings`) | `alive_encounters=1`, `alive_roadside_*`; `alive_roadside_hold` (off) | `things_road` (unforced), `roadside` | **Unforced: `things_road` PASS 20261108_092040** (g2, `alive_roadside_hold`, `alive_wayside` and the two saddle switches on): pilgrims built by themselves 5.1 min into an 11 min ride, 551 m off and out of view; alms given in a real talk, gold 1000 -> 980; a sign for the rider every 1.3 min at worst. Its off twin (0.1's settings): a broken wagon at 5.0 min, then nothing for 5 min. `roadside` PASS 20261107_220948 (kinds forced) | On the road ahead | One scene in an 11 min ride at the shipping rate (cooldown 360 s) | The same on the shipped world, then `alive_roadside_hold` and `alive_wayside` on. Kinds other than pilgrims and the wagon have not been met unforced |
| **Incidents** (`PhysicalIncidents`) | `alive_incidents`, `alive_incidents_more` | `incidents` | Test: PASS 20261024_144438. Unforced: **none outside the two test runs** | Staged 220-320 m ahead, or shown over the world | As native raises them; not measured | One unforced incident in a long ride |
| **Looting** (`claude/s6-things-to-do-ad9c1b`, merged: 99133362) | `physical_loot`, `loot_purses`, `loot_own_fallen`; `battle_rout_ends_encounter` (off) | `things_camp`, `things_ambush` (unforced; neither run), `looting` | Test: **none**. Unforced: fields are laid after won fights ("1 enemy fallen ... held on the field", 72 denars held for purses, 20261109_205858); **nothing searched or brought in** in any log | After a won fight: walk to a body, the use key; 400 m on, the men bring in the rest | Every fight won | A run, purses included. A won fight whose survivors ran leaves the encounter's menu up (see road ambushes) |
| **Survival** | `fatigue`, `water_wells`, `water_sources` | `survival` | Test: **none**. Unforced: "horse is blown" in 42 runs | Messages; [F] at wells and troughs | Always on; wells in settlements | A run |
| **Camping** | `camp_pitch`, `camp_life` | `camp` | Test: PASS 20261101_091048 (the only recent one) | The T key (`PLAYTEST_WORLD.md`) | Anywhere | Wolves at a camp, a threat breaking it |
| **Campfire talk** | `campfire` | `campfire` | **None** | The camp menu | With companions | A run |

## Also found under `src/Gameplay/`

| Activity | Switch | Test word | Proof | Note |
|---|---|---|---|---|
| Places: ruins, shrines, lookouts | `alive_places`, `_trails`, `_pilgrimage`, `_ask`; `alive_places_saddle` (off) | `things_places` (+`_off`; unforced, written 11-12, not run), `discover` | PASS 20261024_155146 (forced); found only in that run | 221 places. Found within 40, 20 or 15 m, so a rider usually passes them unseen. With `alive_places_saddle` one that stands in this world within 170 m (shrines 110 m), the way the rider looks, is pointed out and pencilled on the map |
| Wilderness: inns, trading posts, tolls | `wilderness`, `alive_tavern_inns` | `wilderness` | None | 59 inns, 14 trading posts, 3 tolls |
| Taverns: music, board game | `alive_tavern` | `tavern` | PASS 20261024_194607 | |
| Taverns: dice, a round, dancing, bard | `alive_tavern_dice`, `_drink`, `_dancing`, `_bard` | none | None | |
| Written quest lines | `alive_quest_lines` | none | None | Native issue line |
| Road ambushes | `ambushes`; `battle_rout_ends_encounter`, `ambush_lure_ahead` (off) | `things_ambush` (+`_off`; unforced, written 11-12, not run), `ambushes` | `ambushes` FAIL 20261109_205858: the band lay in wait, was spotted at 57 m, sprang; the player's men won (2 killed, 1 wounded, 11 ran), then the encounter stayed open: native keeps a battle going while the beaten side has a healthy man unless the result says the enemy retreated (184 of 221 results in the logs of 11-05 to 11-12 end in that menu). A defender's ways on were another fight, "Try to get away" or surrender. **And an ordinary ride rarely meets one:** a band is lured only when the player is within 900 m of a site and the band within 400 m of it; at a band's 1.6 m/s that is up to 250 s to cover, against 112 s for a rider at a canter. `ambush_lure_ahead` lures ahead (2.2 km) a band that can be in cover first | Both ways. 11 road sites by 9 of 99 hideouts; 12 of 351 bands patrol one |
| Tournament, arena practice | none (native rules) | `tournament`, `arenawatch` | None | In the arena pocket |
| Weddings, funerals, crier, executions | `alive_events`, `town_events` | `townevents`, `lifeevents` | None | |
| Riding with a patrol, a guide | `ask_hunt`, `ask_guide` | none | None | |
| Crime | `society_law` | `crime` | PASS 20261024_204359 | Poaching runs through it |

## Towns and villages: re-checked 2026-11-13 (things-todo-town)

Against main a2b19a53 (the 0.1 release) and the runs below. **"As shipped" means the package's battle_settings.txt laid over the
embedded profile** (the coordinator, 12-12 23:33): interiors_in_buildings=1, so Sargot's tavern, hall, dungeon and arena stand in their
own buildings and are open; in every other town the tavern, hall and dungeon are shut (interiors_closed=1). Fixes are on
claude/things-todo-town-aee142, each behind a switch that is off; the runs that prove them are named as they land. Runs on Mini
played g2; from 11-13 the shipped world (hyw) is played on CalradiaWorldEngineMiniHy.

| Activity | As shipped, a player... | Latest runs | Found wrong | Fix (switch, off) and its word |
|---|---|---|---|---|
| **Notice boards** | reads one by each town's gate: "[F] Read the notices" works in all 8 towns tried; 1-5 notices each, ours and native's | 20261112_234926 (g2): read through the prompt in 8 towns | Our courier's letter came up in none of them (22 notices: 2 hunting contracts, 1 bounty, the rest native) | things_jobs now walks first to towns whose board has a courier's letter, and logs our jobs over the map |
| **Odd jobs** (courier, bandits, gate, escort, bounty) | takes one in a notable's talk ("What's the work?", "I'll do it.") | 20261112_234926: things_jobs FAIL before the talk (no courier near). 20261107_223109: jobs PASS, forced | **Gate duty is offered only with no bandit band within 5 km of the town**, next to never, so the shift and its travellers (alive_jobs_gate_traffic) aren't met. Gate duty's post, the notice board and the contest field go by the campaign's GatePosition, **112 m outside Sargot's real gate** in the shipped world (the relay's audit) | alive_jobs_courier_ring: a courier job tracks the receiver's town, so its ring shows on the map. alive_jobs_gate_share: a town's artisan offers the shift whatever roams near. alive_real_gate: the post, the board and the field by the world's own gate. alive_jobs_gate_traffic_unseen: the travellers come and go out of sight, the turned-back ones up the road (NPC audit 41; they popped in at 110 m and vanished 20 m off). things_gate (board, talk, travellers by talk, the campaign's own hours; with the switch, none came or faded in view) |
| **Work sites** | lends a hand at a village's work site (the package sets alive_work_tasks=1 and workshop_workers=1; the embedded profile keeps both off) | 20261112_234423 (g2): things_worksite told from the saddle, "Lend a hand" by its prompt, paid 8 denars, 135 Athletics xp, an iron ore and the village's regard. 20261113_071417 (hyw): the same on foot (told at 66 m, paid 8 denars, +135 xp, 1 iron ore); its Buy was never tried, the test reading the prompt with its key-glyph tag (fixed: PromptText) | -- | none; the word reruns on hyw in run E |
| **Contests** (archery, race, wrestling, joust) | meets the herald only near a town holding a native tournament, and nothing says where one is | 20261112_234423: things_contest FAIL. The herald came by himself, the archery started from his talk and ended by itself | **The archery can't be scored: its boards have no DestructableComponent** ("0 targets with a DestructableComponent of 5"), so the player scores 0 however he shoots. Festivals offer nothing to do | alive_contests_pots (native's tournament pots); alive_contests_feast (contests on a town's feast day); alive_contests_far_notice (a board names the nearest contests and the way); alive_contests_field_hours (NPC audit 43: the field keeps 07-20 h and comes and goes out of sight, riders not spawned on the herald, riders and wrestlers walk off); alive_contests_joust_teams (the joust's knight had no team: no foe for native AI to strike, and the player's lance hits were an assault seen by the crowd, +2 crime); alive_contests_race_flags (each flag passed, the place and the way to the next said on screen; no race on foot). things_contest, things_feast |
| **Taverns** | in Sargot, walks in by the real door. **Elsewhere the door is shut and nobody before it takes a patron's lines**: no drinks, rumours, dice, arm-wrestling, insult brawl or bard | 20261113_004405, _010025 (MiniHy as shipped), _010517 (the hotfix): things_tavern + bardsong in Sargot's room. **20261113_071417** (as shipped): the room's floor now at its street door (-0.08 m; the table fault gone in today's data); a drink, a rumour, dice for ten, arm-wrestling won by the attack key, an insult brawl fought and won, all through talk and keys. The word failed on the brawl's aftermath: the fight carried the player out across the door, the room's cast faded with it and the brawl counted as won (+1 renown) | As shipped, **"Sing of my deeds" throws** when the newest deed is a finished quest, help on the road, a contest or a crime (the bard has verses for fights only). Not a crash: SystemGuard catches it and **turns all of TavernExtras (drinks, rumours, dice, the bard) off for the session** with a red line (_010025); with the hotfix branch's fallback verse the song is sung (_010517; HOTFIX row 10). The musicians playing on the room's music points are spawned by the tavern, not the town's cast, so they offer no Talk (30 of the room's 35 others do). Sargot's room floor stood 2.9 m above its street door (90.6 vs 87.7; HOTFIX row 2) until today's data (_071417: -0.08 m). **Leaving the room mid-brawl wins the brawl** (_071417). The round is clickable at 15 denars whatever it costs. An inn's board-game host can't be spoken to | alive_tavern_yard (a drinkers' table before a shut door, the patrons' lines there; the tavern's own host takes the board); alive_tavern_fixes (the bard's verses, the round's price, the inn's host, Talk on the tavern's own musicians); closing_drunks_unseen (NPC audit 44: the closing-time drunks no longer appear out of thin air at the shut door); fist_fights_gone_break_up (a fighter faded with the room, not beaten, breaks the fight up). things_tavern (its brawl now 6 m in from the door), all three ways a tavern stands; bardsong; things_unseen |
| **Fist fights, town fights** | starts a brawl by insulting a patron (Sargot only, as above); a town fight by striking anyone | 20261112_234926 (g2), **20261113_004930 and _071417 (hyw, MiniHy as shipped): townfight PASS** (the word itself forces the blows) | "He runs" was checked 1 s after the blow (1.9 m in _004405): now waits up to 3 s | rerun in run E |
| **Arena** | enters by the arena door; practice and tournaments are native's | run E (queued): things_arena | Sargot's rooms-in-buildings table may stand the arena's pieces 2.785 m high (the coordinator's 12-12 23:33 note) | things_arena logs every piece's and fighter's height over the floor. **Leaving a practice mid-fight** (Ctrl+E, the pocket's doorway, off Sargot's ring) left it running: the opponents and the player's own stashed body fell 400 m into the town, or chased him through Sargot's streets (NPC audit 13): arena_leave_forfeit, things_arena's leave step. Pocket arenas' stands hold rows of plain white stand-in figures (NPC audit 34): arena_hide_standins |
| **Properties** | buys or rents a house at its door | -- | The servant (so the chest, bed and letters) appears only when the house is next filled: the first visit finds an empty house. Your hall's household (steward, captain, chaplain, scribe) stays inside a shut hall, so its lines can't be had outside Sargot (the relay's audit) | house_servant_at_once. hall_household_outside (the household before the shut door, as the hall's heroes are). things_house (the door's prompt, in, the servant, the chest, out) |
| **Quest lines** | takes them in a notable's talk; the J scroll | 20261110_200155: questlines FAIL | **The "Bring 6 fish" stall there was the test's staging**, not the game: one cheat volley left 2 of 12 looters, the results panel stood its 90 s, the game reopened the fight on the remnant and the test's aftermath chose Leave. A "search the ruin" stage can't be met on a ruin searched in the 10 days before. In a new 0.1 campaign the fetch / pray stages get no place at all (HOTFIX row 23, things-todo-wild's alive_places_load_fix). After a won fight whose survivors run, the fight never counts (row 4, battle_rout_ends_encounter) | Test: FightParty closes the results panel between rounds. alive_quest_lines_fetch_again. questlines rerun, with the wild lane's two fixes from its tree |
| **Companions' banter, campfire, quest scroll** | hears banter on the march; sits at the campfire from the camp menu; reads J | none retained | Their words force their key step (Say / Begin / the screen pushed) | unforced words not written yet |
| **Finding work, wells** | a notable with work shows "(has a task)" beside his name in the prompt; a town well gives a drink by the use key | -- | No word covered either (the relay's audit, rows 1 and 24) | things_tag (a hero with an open issue shows the tag, one without shows none), things_well (a drink by the use key through simulated input, a second press refused) |

## Sargot's valley (rm89vc*), 2026-11-24 (things-todo-town; VALLEY_RPG_PLAN items 1-2)

Read from the Sim module's own data (CalradiaWorldEngineSim, world cwe_naval_rm89vc2) and the code; **no game run yet**. Branch
`claude/r-125-town-valley-leads`.

| What a player meets in Sargot | Found | Fix (switch, default) |
|---|---|---|
| **The tavern** | **Shut.** `interiors_in_buildings_cwe_naval_rm89vc2.tsv` lists only town_V1's lordshall, prison and arena: `tools/world/rooms_off.tsv` drops the tavern row (D021, 16 Nov). With `interiors_closed=1` a room with no row has no pocket and a shut door (`Interiors.IsClosedRoom`, Interiors.cs:70-75), and `alive_tavern_yard=0` stands nothing before it. So no drinks, dice, arm-wrestling, bard, brawl or rumours. The door frame exists (native_interiors: town_V1 tavern at 4344.6, 4370.3) | `alive_tavern_yard=1` (built, never run in a game; HOTFIX row 6): `things_tavern` is its first proof. Or the v3 fit's row for Sargot, behind `interiors_extra_rows` (0; INTERIORS_IN_BUILDINGS.md, last section): never seen in game |
| **Rumours** | A patron tells only what the Knowledge book holds for the town (news), never a place | `tavern_place_rumours` (0): a place of S5's table that stands, by its village, the way from the town, pencilled on the map. `Logic/PlaceRumours.cs` (rules, 13 xUnit tests), `Alive/ValleyLeads.cs`. Inside the window: 3 inns, 8 alehouses, 4 crosses, 22 hamlets, 51 empty holdings, 30 lonely stretches, 2 mills, 3 windmills (S5's valley counts) |
| **The notice board** | Names whom to ask for, not how far or which way; no word of any place | `board_places` (0): the way to each giver, up to three sheets about places, a sheet pencilled when taken. Test word `things_board` |
| **Places outside the valley** | S5's table covers the whole map; a window build plays x 1046-5283, y 2115-7467, so a rumour could name an inn nobody can reach | `valley_window` (empty): the clip, from the setting or the table's `# window=` header; set it in the Sim module's battle_settings.txt |
| **Houses** | Sargot's `house_1..3` have no door in native_interiors_cwe_naval_rm89vc2.tsv (`nan`; 6 of 30 houses in the world) so `HouseDoorHandler` finds nothing to buy or rent | the world builder's (not mine); `house_servant_at_once` is moot until it does |
| **Courier job** | town_V7 stands 37 map units (1.85 km) from Sargot, inside the 30-160 window of `CourierTarget`: a letter is offered | `alive_jobs_courier_ring` (0) tracks the town on the map |

Words for the daily valley run: `things_board` (new), `things_tavern` (its rumour step now asks for a place), with
`set:tavern_place_rumours=1 set:board_places=1 set:alive_tavern_yard=1 set:valley_window=1046,2115,5283,7467`.

**First valley runs (vc3), 24 Nov:** `things_board` PASS (20261124_163320 and _201538: the way to each giver, three place sheets each a standing row of S5's table 0.9-1.8 km
away, the sheet pencilled on the map). `things_feast`: the market-day contests, the herald, the far notice on the next town's board (`alive_contests_far_notice`) and the wager
pass; **0 arrow hits, 0 pots broken** (the pots do have their component, 5 of 5) -- the test now follows each arrow and prints where it ended against its mark.
`things_tavern` FAIL twice: no ground for the drinkers' table before the shut door. Run 201538 read why: the door opens on the town's own tavern forecourt, mesh ground the navmesh
covers only in patches (S5: ~94 faces, 5 standing places; INTERIORS_IN_BUILDINGS.md, last section); the table is now found by a ray onto the floor, with a thin-ray last
try, unproven in a game.

**vc6 runs, 25 Nov (20261125_020713 and _021319, tree 79422385 + the yard switches):**
- **The yard works.** The planned table row was read (`yard_tables_cwe_naval_rm89vc6.tsv`): the drinkers' table stands 7 m from the door with 3 of 3 drinkers, the room floor reads -0.08 m from
  the door (34 patrons with `interiors_extra_rows=1`), the drink, the rumour, dice, arm-wrestling (the bout ends by itself), the barmaid's round and the bard all pass. The log proves the height theory:
  "navmesh asked at +0.3 yes, -0.3 yes, +1.0 yes, +1.5 no" and "13 places before the shut tavern door (four heights; 1.5 m up it would give 5)" -- `SettlementPeople.Yard`'s +1.5 m query was the cause
  (HOTFIX_0_1_1.md row 62). 13 is still short of 25: `yard_place_heights` now also looks on a closer grid (vc7).
- **The way to the place** ("the patron said the way there") failed in the test only: the rumour's answer is a reply that ends the talk, with no options, and `RealTalk` did not keep such a line
  (it kept only the greeting). It keeps them now; the game said the right thing (the sheet is the table's, "half an hour's walk to the south-west of Sargot", pencilled on the map).
- **Fist fight: blows land 0** (health 100 -> 100, 400 -> 400): as read from the game, an immortal fighter takes no health off from a blow; `fist_fights_damage` (74f3f54a) is the fix, in vc7.
- **Archery: 0 hits, and the arrows' own trace says why.** Each arrow flew the aimed line through the pot's position at the pot's origin height (the last place seen is on the line from the
  archer's eye through the pot, and its height matches a drag-free arc at 71 m/s to 4 cm) and on 7 m past, then into the ground: nothing was hit. The prefab seats the pot's origin on top of its post (+0.954 m) and
  the pot's mesh is most likely above that point, so the origin is its foot (not yet read from the engine; the new log lines will say), and the test aimed at the origin with a hand's breadth of spread. `alive_contests_pot_centre` (vc7) aims at and scores from the middle of
  the pot's physics box, and logs each pot's body, flags and a ray from the eye to its foot and its middle, so a run that still misses says whether there is a body at all.
  (things_hunt's misses in the wild lane may be the same mistake: arrows aimed at the feet.)

**The room's brawl, batches 1-4 (Sargot's tavern room, fist_fights_ai_fight):** the brawl starts, the player's blows land and the watch breaks it
up, but no townsman has landed a blow on the player in a room: 0 in 20261124_213543, 20261125_021319, 20261126_212939, 20261127_081859 and
20261127_164407. In the yard, on the town's navmesh, two landed (20261125_095515). Batch 4's per-fighter line: two of the four got up from their
benches and fought (47 guards, 8 swings), none of the 8 reached the player, and the other two never moved. Read from the log: up from a bench
they stand off the room's navmesh, where the engine's AI cannot step in, and the crowd's watchdog (UsablePoints) put one at her spot 18 m away
after 5 s (its 8 m search reads the street's height under the room). Batch 5 (switch 0 until it passes): a fighter off the navmesh steps onto
the nearest of it on his floor, the watchdogs leave fighters alone, the test's player squares up instead of being put along his look across the
tables, and the line names each fighter's navmesh and the blows of his that reached. Cut lever for 0.2: `tavern_brawl_room_cut=1` offers no
brawl inside while `fist_fights_ai_fight` is 0 (the yard's stays).

### Rooms inside the valley's inns (R-88, relay 25 Nov; `claude/r-88-inn-rooms`, `inn_rooms` 0; design and gates in ROADSIDE_INNS.md)
- **Phase 1, built offline, not run:** rooms for the coaching inns (lp_inn_3, lp_inn_6 by Wayhyll, lp_inn_9; lp_inn_4 stays shut, 1.67 m headroom) and the
  alehouse lp_alehouse_4. Word `play:things_innroom` (set:inn_rooms=1). The room gates are xUnit over the shipped table; the house model's own inside is gate 7.
- **Phase 2, surveyed, not built:** the hall-inn (5 inns) has full-width slabs inside its model (a stone base top at 1.1 m, a wall band 1.1-2.7 m, thatch seen
  through), so its floor stands at 1.15 m under 1.55 m of wall and it needs a headroom rule that follows the roof. The mansio (2 inns) is an outside-only shell
  over a slab at 0.05 m: a full lining, as the alehouse has.

## How often a rider meets something

`things_to_do/route_density.py` takes the game's road route between each town and its two nearest (70 routes; median 6.7 km, 14 min
at a canter of 8 m/s). The gap is the **empty stretch**: riding with nothing in reach (150 m; a settlement 400 m). It counts what S5
says is really built (`custom_assets`, settlements), not the wilderness rows, of which only 90 of the 134 ruins, shielings and
hermitages stand. It measures placement, not whether a site works.

| Counted | Empty stretch: median, p90, worst | Routes with nothing | Routes with a stretch over 3 min |
|---|---|---|---|
| Built stops: inns, relays, trading posts, tolls, wells, towers, keeps | 6.4, 15.8, 76.6 min | 29 of 70 | 70 |
| + shrines (crosses, idols, stones, chapels, usable only with `alive_wayside`) | 2.4, 11.9, 60.9 min | 15 | 66 |
| + villages, castles and towns | 0.9, 4.9, 17.2 min | 0 | 40 |
| **+ wayside finds (the bar)** | **1.1, 1.8, 2.1 min** | **0** | **0** |

**On the shipped world (`cwe_naval_hyw`, 2026-11-13, the same script on HyMap's tables):** 70 routes joined by road, median 6.9 km
(14 min at a canter). As 0.1 ships (`alive_wayside` off): built stops alone leave 24 routes with nothing, empty stretch median 6.3 min,
worst 61.6; with shrines and settlements, median 1.0 min, p90 3.6, worst 18.6, and **34 of 70 routes have a stretch over 3 minutes**.
With `alive_wayside` on (655 finds, 263 of them with a tale): **none over 3 minutes**; what a rider is told of comes every 1.2 min
(median), 2.4 at worst. So turning `alive_wayside` on is what closes the gap; its proof (`things_road`, PASS on g2 20261108_092040) is
to be repeated on hyw. Hideouts: 40 of 99 occupied at the start, near only 1 of 70 routes.

The director adds little on top. Its cooldown is 6 real minutes, then 0.35 a road kilometre. At 8 m/s that's 2.9 km + 2.9 km,
**about 12 minutes a scene**, not the 5-8 its comment says (an estimate from the code; no run has ridden long enough to measure
it). The ride tours are 2.4 km, too short to show it.

**So "something to do every few minutes" isn't met today:** 40 of the 70 routes have over 3 minutes with nothing in reach, the worst
17 minutes, and most of what is in reach is a settlement. On the planned 2x map the gaps would about double unless sites
are added. What could fill them (herbs, fishing, game) mostly needs the player already off the horse.

## Bugs and gaps found on the way

1. **Scenes built in the player's face.** `Happenings.Look` adds 600-900 m along the current road, but `Build` clamps that to the
   road piece, and pieces average about 630 m (1,487 segments, 938 km). Near a piece's end the scene lands beside the player:
   35 and 36 m in the two unforced scenes on record. The in-view check only counts this; it doesn't stop it.
2. **Herbs can't be met from the saddle** (`Gathering.Busy` stops patches being built while mounted), and fishing gives a rider no sign.
3. **Hares off wastes wildlife rolls:** those cells stay empty. Hares themselves wait on clips, which are the user's decision.
4. **Tests force the middle of each activity**, so even the PASSes don't show a player can do it.

## Fixes and the density bar (switches off until their runs pass)

| Fix | Switch | What it does |
|---|---|---|
| Roadside scene clamp | `alive_roadside_hold` | The point ahead is walked over the road's junctions (`RoadLines.Walk`). Under 220 m from the player, the scene waits and the roll is tried again in 5 s |
| Director's rate | `alive_encounters_cooldown` (360) | Real seconds between scenes, to tune once a ride has measured it. Each roll is now logged (`happenings: roll ...`) |
| Herbs from the saddle | `alive_foraging_saddle` | Patches are also laid for a rider, as a clump of 5, and a rider within 14 m is told to get down |
| Fishing from the saddle | `alive_fishing_saddle` | A fisher's pitch (native drying rack and net) on the bank 110 m ahead of a rider; within 45 m he is told he can fish |
| Game in the open | `wildlife_open_game` | Hares' empty rolls go to small groups of deer and boar; not on a village's fields or in the desert |
| Wayside finds | `alive_wayside` | See below |

**Why hares stay off:** the 2026-10-24 crash was an agent on native's `hare` action set, which 1.5.5 ships commented out. That
crash can't recur (`AnimalAssets.NotSpawnable`), but the reason they're off still holds: none of the nine hare clips is in any
package of the game, native's set and item are both commented out, and `cwe_hare` needs ten clips of our own, which are not
native assets (`tools/assets/animals/hare/README.md`). `wildlife_hares` stays 0 unless the user decides on clips.

**The bar:** a rider can see and stop for something at least every 3 minutes at a canter, with no route of the 70 at zero. **Met on
the measure above, at runtime, with no world build** (`alive_wayside`): 187 finds beside the road (a broken cart to search, a
traveller's stop to look through, a trough to drink at, berries to pick), and the builder's own crosses, idols, stones, chapels
and zawiyas made places to pause at, with no new props, where `Places` doesn't already have them. Finds keep 20 m from road nodes, 30 m
from anything built and out of settlements (S5). The plan is worked out from the world's tables when the world starts, so a
rebuilt world needs nothing: `Wayside.Plan`, with the same rule in `route_density.py`.

| Layer | Who | What it adds |
|---|---|---|
| Stops, shrines, settlements | Already built | Median empty stretch 0.9 min, worst 17.2; 40 routes over 3 min |
| Wayside finds and usable shrines | Runtime, this lane | Worst 2.1 min; none over 3; none at zero |
| Herb clumps, fishing pitches, game in open country, the director | Runtime, this lane | Rolled in play, on top of the bar. Not in the measure |
| Countryside features | S5, builder | Rivers, fords, mills, quarries, work sites, viewpoints, scenery (`COUNTRYSIDE_STATUS.md`). A new usable kind in `custom_assets` goes in `Wayside.Covers` and `STOPS` here, and the plan drops finds near it |

Limits: water and steep ground are only known in the game, which tries the other side and a little along, then drops the find
(logged; `things_road` checks the count). Finds are props with a small reward: they meet the bar's wording, but a richer
countryside is what makes stopping worthwhile. Some builder pieces are in no table (119 junction landmarks, 260 village wells, 189
wayside markers), so a find could land by one; keeping clear of road nodes avoids most (S5).

## Wayside tales: finds that lead somewhere

The bar above is met by props, which meets its wording and not its point. So (coordinator, 2026-11-01): **at least one road find in
four leads to something.** `alive_wayside_tales` (off) adds small human stories to the finds, written as data in
`ModuleData/cwe_wayside_tales.xml`; `tools/check_tales.py` checks that file offline (stages reachable, every way can end, two ways
and two outcomes at least, a result that shows). Engine: `Alive/Tales.cs`. Each shows in the J screen through a thin native quest. They leave
political quests to the story work.

| Tale | Hangs off | Ways through | What shows afterwards |
|---|---|---|---|
| `axle`: a carter stuck in the mud | Cart | Mend it; haul his load to town, then hand it over or sell it as yours; buy him out; rob him | He's on the road later: thanks and the way to a camp, or a grudge and what he told the watch. The merchant's and town's regard; the cart gone or wrecked |
| `courier`: a dead rider's letters | Traveller's stop (a body) | Deliver; read first, then press the merchant; sell to the gang; bury him | A rumour told back to you, different for each way. Relation up or down; a cairn where you buried him |
| `traveller`: an old woman at a trough | Trough | Walk her to her son's village, at her pace; give a coin; rob her; leave her on the road | The village's regard or anger; a cairn at the trough if you robbed her |
| `poachers`: tracks from a cold camp | Traveller's stop, near an occupied camp | Follow them and raid the real camp; tell the headman; take their meat; leave it | **The real hideout is gone**, the village thanks you; or he comes asking who brought it on them |
| `shrines`: an old man's three prayers | The builder's shrines | Pray at three for him, then learn what he sells: take a cut, keep quiet, or expose him; see through him early; refuse | He's met again selling relics. The village's regard, Honor or Mercy |
| `runaway`: a girl with one bag | Trough | Let her go; pay her way; tell the headman which way, or lie to him | Met again at the gate of **another town**, with a dyer's hands, and pays you back if you paid her |
| `boundary`: a bank of brambles | Berries (not winter) | Side with one village or the other, or tell them to share; days later it's a feud; carry word between the two headmen, or let it burn | **Both villages' hearths** up or down |
| `letter`: a letter to read | Berries | Read it and tell the truth, or say he's well; send for the headman | Met again in the village: the coat given away, or the place kept at the table. No fight, no coin |
| `bell`: a bell in the ditch | Traveller's stop | Haul it home; say where it lies | The village's hearth, a deed told. No fight, no coin |
| `sick`: a family with the fever | Cart | Tend them; leave grain; speak for them to the headman, who turned them off | Met again: one buried, the rest working for bread; or the cart left standing |
| `vow`: barefoot to the shrine | The builder's shrines | Bind the feet; send for a mule; hold them to it | Met again at the village, in shoes. No fight, no coin |
| `foundling`: a basket at the shrine | The builder's shrines | Carry it to the village, with grain or your word; pass it on | The mother asks after it, days on. No fight, no coin |
| `deserter`: a boy in a soldier's coat | Traveller's stop, **the realm at war** | Send him home; take him on; hand him to the watch | His mother at the town gate; a man in the party; the town's security and its regard |
| `ashes`: what's left of a farm | Burned props, **a village looted within 5 km** | Seed grain; set your men to rebuild; take the farmer along; ask which way they went | **The looted village's hearth**, a roof when you pass again, or the camp marked |
| `reapers`: a field going over | Traveller's stop, **autumn** | Your men reap; buy what's standing; send word | The village's hearth; sheaves left at the find |
| `lambing`: a ewe in trouble | Berries, **spring** | Pull the lambs, with Medicine or without | One lamb or two; the village's regard |
| `water`: a dispute at the water | Trough, **Aserai** | Judge by the old count; judge for the thirsty; dig a second water | Sung about, not kindly in every verse; or the hearth up |
| `rag`: a rag for a standing stone | The builder's shrines, **Battania** | Carry it over the hills to the next village; tie it here | Met again by the stones. No fight, no coin |
| `sled`: a sled in the snow | Cart, **winter, Sturgia and the Nords** | Thaw him; strip his furs; send word from town | Eight fingers at the town gate, the town's trade; or a crime |
| `mare`: a mare gone from the herd | Any stop, **Khuzait** | Watch for her, and days on a man's selling her: buy her back, lean on him, or tell them; pay the herder off | Regard, renown |
| `tithe`: a tithe cart off the road | A cart, **Vlandia** | Look away; take a fifth; inform | The reeve asks days on. The village's hearth up or down, the town's security |
| `veteran`: a name for the stone | The builder's shrines, **Empire** | Pay for the names; talk the mason round; sit and hear them | Met again, one spelled wrong. The town's loyalty |

**Twenty-two tales.** Eleven have no fight and no coin. Six belong to a land. Six turn on the season, a war or a raid. Seventeen run over days, eight
meeting someone again in another place or going to another village's headman. Fifteen change a place's numbers. Three of them echo
`STORYLINE_DESIGN.md` section 5's side-quest ideas, 3, 7 and 11 (`courier`, `shrines`, `boundary`): if the world story builds those, one of the two should go. None is
political, and the world story's four quests (a letter for a pretender, grain for a hungry town, counting a host, a witness) aren't repeated.

**Holding the share.** The plan gives a tale to 30 % of finds (`route_density.py` counts by tale: every one has 2 or more). A land's own get their
finds first (3 each), since Khuzait has no troughs on its roads and Vlandia no carts, and half of all finds are the builder's shrines, which
is why there are three general shrine tales. Then, in play:
- A told tale comes round in **another form**: another hook, another opening, sometimes another person. Every tale has two.
- It rests 4 days while it has a telling not yet heard, 12 once both are.
- A find whose own tale can't be told now (season, war, resting, running) **tells another of its kind**, the least told. It isn't left plain.
- A find where a tale ended shows what it left for 20 days, then another tale can come to it.
- 8 under way at most.

The real share is in the log on rides, every 8 finds and saved through the game: `wayside: share on rides: 12 of 40 finds told of led somewhere (30 %), 1 plain though a
tale was planned; this game ...`. Nothing has run: the arithmetic above says it should hold, the log will say whether it does.

**When the world moves under a tale** (`TalesBehavior.Reconcile`, each hour; the claim layer's crises are ordinary native changes here). Nothing fails the player for it.

| What happens | Under a tale |
|---|---|
| A lord or ruler dies; a coup, a new realm | Nothing to reconcile: no tale names a lord or waits on one. Tales wait only on merchants, gang leaders, headmen, and on people of their own, and `check_tales.py` allows no other `who` |
| A town changes hands (siege, rising, secession, gift) | Notables stay, so it goes on. If the tale still has business there, the journal says who holds it now and whether they're at war with you. A crime the old watch knew of is dropped |
| A town under siege, or a raid under way at a gate | New tales send you to the next open town. A gate meeting holds off, and the person isn't there, until it's over or the tale lapses. A notable inside waits the same way |
| A village raided (the game has no razing: looted is the worst, and its people have gone) | If the tale still has business there it's **over, told so, unblamed**: outcome `overtaken`, journal closed. New tales go to the next open village. `ashes` began on a burned village, so only a new raid ends it |
| A notable the tale waits on dies | The next notable there takes it, and the journal says so; nobody there, it's over. A quest's own giver can't die while it runs (native), so usually that's a town's gang leader or merchant |

Not covered: a tale's lines don't mention who rules, so they don't change with it. `things_overtaken` tests a notable's death, a village looted and a town changing hands; a siege isn't set up there, so the held gate meeting is untested.

**Lines may be voiced.** What someone says holds no names and no tokens and stays under 160 letters; `check_tales.py` fails it otherwise. Names are on
the journal line, the player's own lines and the nameplate. People are now named on the agent, so the focus prompt and the talk's title show the
name, not "Villager".

Test words: `things_tales`, `2`, `3` (the first five), `4` to `8` (one way through each of the rest, world states set up by native means; a season
can't be waited for, so that alone is set), `things_again` (a tale ends, its find goes to another, 4 days on the other form with the other person, 20 days on the
first find tells again), `things_share` (a ride, nothing taken), `things_overtaken` (the table above). Same no-shortcut rule. Not yet seen: the props by eye, a person waiting at a gate.

## The five picks

The most play per day: met without seeking, repeatable, and paying. Each gets a test word that goes start to finish under
`realpace`, asserting the outcome, in batches under 15 minutes through the perf lane.

| # | Pick | Why | Test: start to finish, and what it asserts |
|---|---|---|---|
| 1 | **Travellers and incidents** | Comes to the player on every ride; the checklist's "travellers" | Ride a real road at speed until the director builds one. Assert it's over 200 m away and out of view, then a talk and a choice change gold, food, crime or a troop. All eight kinds forced once. Fixes: bug 1, then the rate behind a switch |
| 2 | **Hunting** | The KCD2 loop, everywhere there's forest | Deer stalked and killed with a real arrow; carcass; [F]; assert the animal dead, meat and hides in the goods, Scouting and Bow XP. Boar charge, wolves by night, a hunting contract paid. Fix: bug 3's empty rolls, with native animals |
| 3 | **Odd jobs from the board** | The money loop, in every town; covers the checklist's "odd jobs" and "notice boards" | Read the board through its prompt, walk to the giver, take the job in the talk, do it, report; assert the quest is finished and gold changed. Courier and bandit clearing first, then gate duty and the rest |
| 4 | **Bandit camps, with their looting** | The biggest payoff and the least proof: no raid in any log | Find a camp by its smoke, raid it, win; assert the camp cleared, then search a body and lead a horse; assert the goods and gold rose by native's loot. Then the boss duel |
| 5 | **Herbs and fishing** | Fills the gaps between stops, cheapest to fix | Dismount at a patch seen from the saddle, gather; assert food or wounded healed, and XP. Fish at a bank with a real bite wait; assert fish in the goods. Fix: bug 2, behind a switch |

Next in line: contests (only during a tournament), then arm wrestling and the `townfight` rerun.

## The test words (`Tests/AutoTestThings.cs`; `RunThings` in `AutoTestHideout.cs`)

Each runs alone, under 15 minutes, as `livingnew town_EN1 1 9 play:<word> realpace`, and switches on only the new switches it tests.

| Word | Start to finish | Fails if |
|---|---|---|
| `things_road` | 11 min at a canter on the town roads; the first scene the director builds is met and a choice taken in a real talk | No scene came by itself; one was under 200 m or in view; the choice had no effect; 3 min passed with no sign to a rider |
| `things_hunt` | Forest at dawn; deer, then boar, as they come; real arrows in flight; the use key at the body | The kill wasn't by missile; no meat, hides or XP |
| `things_jobs` | Boards read through their prompt until a courier's job has come up by itself; the giver found, the job taken in a talk; the letter handed over in a talk | No job came up in 8 towns; a person can't be found; the quest isn't finished or no gold came |
| `things_camp` | A camp occupied by itself; spotted walking in; the ring, then its middle, starts the raid; the men win unaided; native's aftermath; a body searched with the key; the rest brought in | Not spotted; no raid; not won in 5 min; not cleared; goods don't add up to the field's count |
| `things_gather` | From the saddle: a patch, a fisher's pitch, a wayside find; down, then the key, or a bite as it comes | A rider isn't told; nothing is gained |
| `things_woodchop` | A canter at a village from 380 m out: the block laid unseen on the way in; down, told, "Split firewood" by the prompt; a short go ended by the use key, then six bundles hands off (four paid, two carried, spent, a second go refused); a camp made out in the fields burns the carried wood; 1 km off the block goes | The block wasn't there when he arrived; the loop doesn't play on the player; the pay, carry or morale is wrong |
| `fell_tree` | The cell trees counted (by the roads too, and a ray at a trunk); facing the nearest on foot, "Fell the tree" by the prompt, the blows as they come; the fall, the stump, 1.5 km off and back, a save and reload | No prompt; the tree comes back after the stream-back or the reload; a fell frame over 100 ms; the stump floats or is buried |

**A word can't pass by forcing a step:** `ShortcutGuard` counts every call while it runs to any `...ForTest` method, `Fishing.BiteNow`,
`Happenings.Force` and native's `KillAgentCheat`, and the word fails if there is one. They may set the stage: put the player near
the place, set the hour, give men for the raid, keep the player alive in it, and carry him along a road at a canter as the ride
tours do (the horse's gait isn't what's tested). Arrows are native missiles launched from the player
(`Mission.AddCustomMissile`), since aiming the camera by simulated mouse isn't reliable unattended; flight, collision and damage are native's.
Not covered yet: wolves, a hunting contract, kinds of scene other than the one the ride meets, jobs other than the courier's.

Native assets only: the Poly Haven pilot covers rocks, not animals, so hares stay off unless the user decides on clips.
