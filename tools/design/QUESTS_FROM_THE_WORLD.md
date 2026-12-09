# Quests the world makes around you (R-126)

**The user, 2026-11-24:** "I want something revolutionary - a world that creates quests around you dynamically with no two
playthroughs the same". Then: "Let's leave ai out for now". So there is no language model: every line is a template over
recorded facts. The knowledge/writing split stays (WISHLIST_SOCIETY_WAR D.7), so a later layer remains possible.

- **Owner of this design:** medieval-research (the relay, 2026-11-24).
- **Branch:** `claude/r-126-world-quests`, from origin/main 37a56800.
- **Status:** designed. Docs and an offline census only; no game run.
- **Read for it:**
  - WORLD_STORY.md section 5 and the code on main: five arising quests built (`ArisingTemplates.cs`, `ArisingQuest.cs`);
  - LIVING_LAND.md (valley-combined-1125): the land's events, leads, robberies and presence;
  - WISHLIST_SOCIETY_WAR section 0 and D.4 (`KnowledgeQuery`);
  - MEDIEVAL_ROADMAP and the R-62 decisions, which are not reopened here;
  - S5's 168-day campaign log, and six fresh campaigns in the retained runs.

## 0. The moment

*I ride out of Sargot on my second morning. A carter sits by the road beside a broken crate. Looters took his mule at the
holloway an hour ago, and he can't go home to Rodetan without it. The keeper of the house up the road saw which way they
went. I can go after them, buy the mule back, or tell the castle's captain, who will want the band more than the mule. If I
ride on, the carter walks home, and Rodetan's next load to market is late. In a friend's campaign, nobody was robbed at the
holloway that week. Their second morning started with a widow at a door in Sargot: her husband had died on the hill road,
and his debt to a miller was due.*

## 1. What the census says (measured, not a target)

Tool: `tools/design/world_quests/census.py` (`python -I census.py <campaign_log.tsv> <settlements.xml> town_V1 3,5,8 2.6`).
- One map unit is 50 scene metres (S5's exact conversion, LIVING_LAND 11).
- It reproduces LIVING_LAND's own count exactly: 192 villager parties and 39 caravans robbed within 8 km in 168 days,
  and 48 within 4 km. So the conversion and the event reading are right.

**Pace.** At real pace a campaign day lasts 46.6 minutes (run 20261124_121020, `pacing:` line;
`world_story_days_per_play_hour` 1.3). So **a player's first two hours are about 2.6 campaign days**, and ten minutes is
0.21 days.

### 1.1 Causes near Sargot per in-game week (S5's campaign, 24 weeks, run of 2026-11-22)

| Cause (what the log records) | ≤ 3 km a week | ≤ 5 km | ≤ 8 km | ≤ 8 km: weeks with one |
|---|---|---|---|---|
| Villagers robbed by bandits | 0.50 | 3.25 | 8.00 | 24 of 24 |
| A lord's party beaten in war | 0.25 | 1.00 | 3.96 | 15 |
| Village raided (raider-days) | 0.50 | 0.92 | 2.50 | 12 |
| Caravan robbed by bandits | 0.04 | 0.50 | 1.62 | 24 |
| Villagers beaten by a lord at war | 0.12 | 0.21 | 1.12 | 14 |
| Village looted | 0.21 | 0.46 | 0.75 | 11 |
| Patrol beaten by bandits | 0 | 0.04 | 0.67 | 11 |
| Caravan beaten by a lord at war | 0 | 0.08 | 0.50 | 9 |
| Siege laid | 0 | 0.04 | 0.25 | 5 |
| Fief changed hands | 0 | 0 | 0.08 | 1 |
| **All campaign causes** | **~1.9** | **~6.6** | **~20** | |

- **Sargot without bread:** its food stock was 0 at the day-21 and day-42 snapshots, and 34 at day 63. At day 21, 15
  towns of the map stood at 0: native's opening famine. (Snapshots are every 21 days, so this is a lower bound.)
- **Peace for Vlandia:** twice in 168 days. There was no new war: native's opening war lasts.

**Two hours of play as windows of 2.6 days** (after day 21; 56 windows):

| Radius | Causes in a window (mean, max) | Windows with none | Two windows share |
|---|---|---|---|
| 3 km | 0.4, 3 | 38 of 56 | 1 % |
| 5 km | 1.8, 7 | 12 of 56 | 1 % |
| 8 km | 5.7, 16 | 1 of 56 | 3 % |

The share is the Jaccard overlap over cause and place.

**The first 2.6 days of that campaign:**
- within 3 km, three raid-days, all from the opening war;
- within 8 km, two robberies, two battles of the war, and six raid-days.

### 1.2 Six fresh campaigns, start to start

Each run started a new campaign at Sargot, Summer 1084, day 1, and reached day 2 to 14. The runs were 20261123_190804,
_205538, 20261124_121020, _135514, _170731 and _194505. Compared from their `chronicle:` and `world story: a job arises`
lines:

**What differs:**
- Which towns grow restive: a different set every run. Only Charas, Makeb and Diathma come up twice.
- Whose name rises in the Western Empire: Saratis of Sorados in three runs, Vipon of Maneolis in three.
- The giver's name: Nortos the Chandler, Gavalon the Turner, Rhovarion the Miller and others.
- The robberies, in the three runs with land meetings on: 9, 2 and 12 parties, of different villages, by different bands
  (mostly looters). Rodetan, Druimmor and Diantogmail recur, each in two of the three.

**What is the same:**
- "How big is the host of Battania" at Lageta: in **6 of 6**.
- A sealed letter from Ocs Hall to Pravend about a claim on Vlandia: in **5 of 6** (Romund in four, Morcon in one).
- Grain for Lageta or Sargot: in 3 of the 3 runs that got far enough.

**So today two campaigns differ in names and in small events, not in their quests.** There are three reasons, all read in
the code:
1. **Native's start is the same.** It has the same wars, the same armies, and the same towns running out of food by day 21.
2. **The director goes nearest first.** It picks the opening nearest the player, with a repeat penalty
   (`ArisingTemplates.Daily`, line 477), and the giver by role, merchant before artisan (line 174). The player starts at
   Sargot, so the same openings win.
3. **Our "stable" draws are the same in every campaign.** `LandPresence.Here` hashes `place|event|watch` and
   `Tales.Hash` hashes find and tale id; neither includes a campaign. S5's land is the same for every campaign on one world
   build. So the same person stands at the same cross at the same campaign hour, in every playthrough.
   Native gives each campaign its own saved id (`Campaign.UniqueGameId`, set by `MiscHelper.GenerateCampaignId(12)`), and
   nothing of ours uses it.

### 1.3 What that means for the design

- **The variety is there, at 8 km, and it is local.** A two-hour window holds about 5.7 campaign causes within 8 km, and two
  windows share 3 %. Within 3 km, two windows in three are empty. So causes must reach the player as news, brought by people
  who really know (Knowledge), not only by riding past.
- **The first ten minutes can't wait for the campaign.** 0.21 days holds about 0.3 campaign causes within 8 km. The first
  offer has to come from what already stands at the start, chosen per campaign:
  - the land's history (S5's crosses, deserted hamlets, mills, debts of the dead);
  - native's starting state (the opening war's raids on the first morning, notables' native issues);
  - the realm's openings.
- **One more template doesn't fix it.** Today the same cause always gives the same quest. Quests built from parts let one
  cause give a different quest by giver, want and obstacle. A per-campaign salt makes the choice differ between campaigns
  and stay the same within one, through saves and loads.
- **A second long log.** Only one exists (S5's, 2026-11-22). The six fresh runs answer the first-two-hours question. For
  how much the weekly counts vary between campaigns, the cheapest source is **one `campaignlog:1` run**:
  - the word is `livingnew town_V1 1 12 campaignlog:1`, `CampaignLogTest` on `claude/s5-campaign-log`;
  - it runs on the campaign map only, with no open world: about one queue slot;
  - book it through coordinator-3, on a tree that has the test word compiled in.

## 2. The model: a quest is built from parts

A **world quest** is six parts, chosen in this order. Each part says which facts it needs. If the facts aren't there, there
is no quest.

1. **The cause.** One recorded fact with an id, from one of:
   - a Knowledge fact or chronicle line;
   - a battle (`MapEvent`), as `LandRobberies` keeps them;
   - a row of S5's land table, or its live overlay;
   - a native state (food stock, a village's state, a notable's issue);
   - an R-62 ledger entry (a feud, a debt, a captive, a widow).
   Nothing is invented and nothing is staged. Robberies come only from real battles (LIVING_LAND), and feuds never stage
   killings (R-62 decision 3).
2. **The giver.** A real person touched by the cause who **knows** it: `KnowledgeQuery` must give known or partial, and
   partial gives a vaguer lead. They are found by the cause's links:
   - the robbed party's headman or merchant;
   - the dead man's kin (the widow, the son), or the debtor's creditor;
   - the raided village's headman;
   - the miller whose race silted, or the shepherd whose fold was hit;
   - the notable of the hungry town.
3. **The want.** What the giver needs (section 3.2).
4. **The obstacle.** What stands in the way (section 3.3). It is read from the world: the band is a real party, the flood is
   the real weather, the law is the real lord's.
5. **The ways through.** One to three (two or three where the world gives them), each ending in a **native consequence**: a battle, gold moved, relation, crime,
   goods moved, a work task done, a ledger entry (section 3.4).
6. **If nobody comes.** What the world does on its own. It reuses `ArisingQuest.Reconcile`: the matter settles without
   the player, unpaid and unblamed. The consequence already in play takes its course:
   - the band moves on;
   - the town is fed by caravans;
   - the debt defaults (R-62 `DebtRules`);
   - the feud's heat stays.
   It adds no new damage, and nothing S5's simulation stated is changed (LIVING_LAND 2, overlays only).

**The combiner** is pure logic, so it is tested offline: `Sim/QuestParts.cs`, with no TaleWorlds types.
- Its call: `Compose(cause, candidates, salt)` gives a plan (giver, want, obstacle, ways, ignore), or nothing.
- Compatibility is a table:
  - cause → wants it allows;
  - want × obstacle → whether they fit;
  - obstacle → ways it allows.
  In phase 1 the tables are code in `Sim/QuestParts.cs`, tested by xUnit; a data file (`ModuleData/cwe_world_quests.xml`, checked by an extended `tools/check_tales.py`) can follow when other lanes add parts.
- **The salt** is `Campaign.UniqueGameId` plus the cause's id. It picks among the compatible plans, so the same campaign
  gives the same answer after a reload, and a new campaign usually gives a different one.

**The shell is the one we have, with two doors.**
- **Door A, a native issue on a notable:** today's `ArisingIssue` / `ArisingQuest`. It shows as "has a task", on the notice
  boards and in the scroll, and the job's rumour travels as news.
- **Door B, a person at a place, through the tale engine:** for givers who aren't notables (the robbed carter, the widow,
  the shepherd), using `Alive/Tales.cs` stages, its journal and pencilled leads, as LIVING_LAND's land events do.
- Both doors share `Reconcile`, and both write `world quest: <id> from <cause kind> <cause id>, day <d>` to the log. That
  line is the done-when's "traceable to a real event".

**Shown in the world, not in a menu.** The cause is where it happened:
- a robbery has its own place by the road for three days, with its spilt goods (`caravan_spill`);
- a raided village has its leftovers;
- the hungry town has its mood line and refugees;
- a death has a mourner at the cross, or a widow at the door;
- a host shows as dust on the road and real parties;
- wolves show as a shepherd counting his flock.

First contact is always a person at a place, or a lead pencilled on the map without a marker. The scroll entry comes after
the talk. There are no pop-ups.

**The director** (`ArisingTemplates.Daily`, at most one a day, within `world_story_quest_cap` 4 and the gap) orders openings
by:
- salience, R-62's `StorySalience`: your own fief, your kin, what you heard, your friends, your realm;
- then distance;
- then the salt, instead of distance alone.

Door B's offers are told through LIVING_LAND's arbiter (what may be said, and when), so the two never talk over each other.

**Cost per frame.** The combiner runs on a cause's event and in the daily or hourly pass, never per frame. It allocates
nothing in steady state, and keeps a 0.2 ms budget for each cause.

## 3. The parts catalogue for the valley

States:
- **proven:** a run id shows it in the world;
- **built:** code exists, behind its switch;
- **missing:** to build.

### 3.1 Causes (15)

| # | Cause | Data source | Today | Owner |
|---|---|---|---|---|
| C1 | A party robbed on the road | `LandRobberies` (real bandit wins, 12 days, saved); census 0.54 a week ≤ 3 km, 9.6 ≤ 8 km | proven (`things_land` PASS, 20261123_020632) | wild |
| C2 | A party beaten in the war near you | native `MapEvent` (a lord's win over villagers, a caravan or a patrol); 1.6 a week ≤ 8 km | missing (`LandRobberies` keeps bandit wins only) | wild |
| C3 | A village raided or looted | native raid and loot; the village's `Looted` / `BeingRaided` state | built as a world event (`VillageRaided`: a Knowledge fact and the town's mood); no quest | medieval-research |
| C4 | A town without bread | native food stock 0 (Sargot on days 21 to 42) | built; the grain job is offered in 3 of 3 runs that got far enough | medieval-research |
| C5 | A lord dead in battle, executed or murdered | `WorldEvents` (Witness to a death) | built | medieval-research |
| C6 | A claim whispered or declared | the claim layer (`world_story_claims` = 1) | built; the letter job is offered in 5 of 6 fresh runs | medieval-research |
| C7 | A host mustered near | `ArmyMustered` (Count a host) | built; the muster job is offered in 6 of 6 fresh runs | medieval-research |
| C8 | A feud, blood money, a debt due, a ransom, a widow | R-62 ledgers (`FeudRules`, `DebtRules`, `CaptiveRules`, `MarriageRules`) | built on `claude/r-62-emergent-story`, not merged; its soak waits on the world's freed-agent fix | medieval-research |
| C9 | A siege near; a town's terms | native siege; R-62 `SiegeTermsRules` | built on the R-62 branch | medieval-research |
| C10 | A short harvest, or hunger in the land | S5's `harvest` column; R-91's famine | S5: "comes with animals"; R-91 building | S5, town (R-91) |
| C11 | A deserted hamlet's cause (plague, levy, murrain, drought, flood, feud) | S5's `cause_code`, `fate`, `died` | built (`land_left`, run 20261123_020632) | S5, wild |
| C12 | A death someone remembers (a cross) | S5's `died`; `land_cross_*` | proven for kin, old and wood (020632); road and water not yet met | wild |
| C13 | Work short of hands (harvest, vines, olives) | S5's work rings; `field_work` (0); vine plots (vc5); `WorkSiteTasks` | built at 0; vine work in vc5 | wild, S5 |
| C14 | Wolves at the flock; game and poaching | `wildlife_wolves`, `wildlife_poaching` (on); `pasture_flocks` (0) | hunt PASS (20261124_194505); wolves FAIL (packs never come; fix `wildlife_packs_come` at 0, HOTFIX row 60) | wild |
| C15 | Weather at a ford or a road: flood, storm, snow | `weather_live` = 1 (live weather) | missing as a cause; the weather is live, nothing reads it as one | wild, with S2 / R-97 |

The market day is not a cause but a setting: `market_days` = 1 on main, `alive_contests_market` (0) on the town lane's
branch. It is where givers stand and goods change hands, and an obstacle (W6) may fall on it. Notables' native issues are
also causes. They are random per campaign, which is the one source that already differs at the start. Door A takes them as
they are; the combiner adds only their "if nobody comes".

### 3.2 Wants (10)

| # | Want | Needs | Fits causes |
|---|---|---|---|
| W1 | Get it back: the goods, a beast, a body | what the winner carries (its `ItemRoster`) | C1, C2, C3, C14 |
| W2 | Make them pay: the band, the raider | the band is a live party | C1, C3, C8 |
| W3 | Warn: carry word ahead of a host or a band | a place in its path | C1, C2, C7, C15 |
| W4 | Bring: grain, a letter, a ransom, a dowry | the goods or gold, a recipient who knows | C4, C6, C8, C10 |
| W5 | See me through: escort a carter or pedlar past a stretch | a lonely stretch on his way (LIVING_LAND `lurk`) | C1, C12, C15 |
| W6 | Find out: who did it, why the hamlet emptied, where the band camps | a fact someone holds; a place to search | C5, C11, C12, C1 |
| W7 | Mend: clear the race, the fence, the ford's crossing | a work task with a place to stand | C10, C13, C15 |
| W8 | Watch: the fold by night, the field at harvest | a time window; wildlife or a band near | C13, C14 |
| W9 | Settle it: a feud, a debt, a boundary | an R-62 ledger entry; S5's `grudge` | C8, C11 |
| W10 | Witness: count the host, ask how the lord died | the facts are out there to be had | C5, C7 |

### 3.3 Obstacles (10)

| # | Obstacle | Read from | Today |
|---|---|---|---|
| O1 | A band at a stretch | a real bandit party; `ambush_lurks` | built (native's own encounters at the stretches, 11-23 pair PASS) |
| O2 | The clock: the goods spoil, the debt falls due, the host moves | `CampaignTime`; the ledger's due date | built |
| O3 | Wolves | wildlife packs | built; packs not proven (C14) |
| O4 | Water and weather: a ford in flood, a storm | live weather; `water_sources` | missing |
| O5 | The lord's law: the robbers are a lord's men, the raider is at war with no crime | crime (`society_law`), war | built |
| O6 | A rival who gains: another notable buys the letter or the grain | the letter-seller pattern (`ArisingQuest`) | built |
| O7 | A price or a debt | `DebtRules`, gold | built on the R-62 branch |
| O8 | A lie: the rumour is wrong | Knowledge `truth` (distorted or false) | built in Knowledge; never a quest's obstacle yet |
| O9 | Distrust: a stranger isn't told the whole of it | relation, renown ("a hired rider nobody could name") | built |
| O10 | Hands: it needs more men or more days | work task length; companions | built (`WorkSiteTasks`) |

### 3.4 Ways through and their native consequences

| Way | Native consequence | Today |
|---|---|---|
| Fight | a real battle (`OpenWorldBattles`); the goods come back from the band's roster | built |
| Pay | `GiveGoldAction` (buy back, a toll, blood money) | built |
| Talk | persuasion or a skill check (the tale engine's checks); relation | built |
| Work | a work task; the tale's work stage | built |
| By night or unseen | roguery; crime if seen | built |
| Report it | the castle's captain or the lord: relation with him; the band hunted by native's own patrol | missing (the report has no listener) |
| Sell out or take a cut | gold, relation down with the giver, crime (the letter-seller pattern) | built |
| Carry or deliver | goods moved; `Reconcile` sees the matter settled | built |

**How many parts are enough.** In two hours a player can hear of about 5.7 campaign causes within 8 km, plus the standing
ones. Two campaigns share 3 % of their causes, but nearly all their realm openings. With these tables, a cause has three or
four compatible (want, obstacle) pairs.
- **Realm causes:** two campaigns that share one get the same quest about a third of the time, against every time today.
- **Local causes:** they almost never share the cause.

That is enough to pass "different quests from different causes", with the C2, C15 and Report rows still missing. Each part
added later widens the choice, and each cause S5 adds gets its parts or is reported as a cause without a quest. The same
rule applies as LIVING_LAND's: no state, no quest.

## 4. The rules

- **No cause, no quest.** The combiner returns nothing without a recorded fact, and a test proves it.
- **No staging.** A quest never makes its own cause.
- **The giver knows.** If nobody near the player knows of a cause, it reaches the player as news first, or not at all.
- **The salt.** Every draw that picks among true things uses `Campaign.UniqueGameId`:
  - `LandPresence.Here`;
  - `Tales`' tie-break;
  - the director's tie-break;
  - the combiner.
  It never makes something true; it picks which true thing is spoken of, and by whom.
- **Ignored is not failed.** No failure screen. The world settles it, and the chronicle may tell of it.
- **Text:** spoken lines are name-free and under 160 letters, so they can be voiced; names go in the journal. No culture,
  realm or god names in shared lines (`check_tales.py`).
- **Native first:** every consequence is a native action or one of our ledgers. There are no new currencies.

## 5. Build plan

| Piece | Lane | Days | Switch (0 while built) |
|---|---|---|---|
| `Sim/QuestParts.cs`: the combiner, the part tables as data, the salt; xUnit | medieval-research | 3 | `world_quests` |
| The director: salience, distance, then salt; the five templates' wants become parts; Door A | medieval-research | 1 | `world_quests` |
| R-62 causes (C8, C9) as parts, after the R-62 branch merges | medieval-research | 1 | `world_quests` |
| The salt in `LandPresence.Here` and `Tales` | wild | 0.5 | `world_quests_salt` |
| Land causes as facts with ids: C2 (war losses kept like robberies), C13, C14, C15; Door B for place quests | wild | 4 | `world_quests_land` |
| Givers in Sargot: the widow at the door, the robbed man's kin; world quests on the board and in tavern rumours; the "report it" listener (the captain, with R-118 B5) | town | 4 | `world_quests_people` |
| S5: no new work. The planned columns (`harvest`, `died`, `grudge`) feed C10 to C12 when they fill | S5 | 0 | none |

**Offline tests (rung 2, before any run).**
- `QuestPartsTests` (xUnit, pure):
  - no cause or a missing fact gives no plan;
  - the same salt gives the same plan; different salts give different plans for at least 60 % of causes with three or
    more compatible pairs;
  - every plan has at least one way (two or three where the facts give them), and one "if nobody comes";
  - every cause kind the census finds has at least one want, or is listed as a cause without a quest.
- **A replay test:** the six fresh campaigns' recorded causes (a fixture TSV taken from their run logs), composed with two
  salts. Two campaigns' first 2.6 days share at most a third of their (cause, want) pairs. Today they share about two of
  their two or three jobs.
- `check_tales.py`, extended over `cwe_world_quests.xml`: name-free spoken lines, every part's facts known.

**Done when** (the draft's):
- in two fresh campaigns on the valley, the first two hours give different quests from different causes, each traceable
  to a real event by its `world quest:` line;
- something is offered within 10 minutes of play;
- no frame is over 100 ms;
- the user's playtest.

**Cost.**
- **Lane time:** about 14 lane-days over three lanes: about five calendar days in parallel, plus the R-62 merge.
- **Runs:** none per feature (the user's 11-23 rule: plan, build, then one big test). The proof rides the next combined
  valley test as two arms, two fresh campaigns on the same DLL and world. Each arm is a 15-minute real-pace ride from
  Sargot's gate on the valley road, then 2.6 days' rest in camp, reading the `world quest:` lines: **two queue slots**.
  Resting is what a player can do, so nothing is forced.
- **Optional third run:** the `campaignlog:1` run (section 1.3), for the weekly spread between campaigns.

**Order.**
1. The combiner and its tests, the salt and the director, all offline.
2. The land's causes and Door B, alongside the town's givers.
3. The R-62 causes once that branch merges.
4. One combined build and the two-arm test, then the user's ride.

## 5a. Phase 1, built (2026-11-24, medieval-research; every switch 0)

The relay's order: phase 1 is built by medieval-research alone, so the valley lanes keep their fixes. Phase 2 (wild's land
causes; town's givers and the "report it" listener) starts after the first-hour activity results.

**The salt** (`world_quests_salt`, 0): `QuestSalt.Now` is the campaign's `UniqueGameId`, read once per campaign (a weak
reference, so a load gets the new campaign's id), and empty when off. It reaches:
- the director's order (`Sim/QuestDirectorRules`: each distance scaled by 1 ± 0.5 per campaign and opening; unsalted, it is
  main's order exactly, a stable sort over the same float sums);
- every cast: the giver, the from-town and the to-town, drawn from the first four in today's order and favouring the front
  (`Sim/WorldSalt.PickAmong`; unsalted, the first);
- the parts' order;
- the wayside tales: `TaleBook.Pick`, `TaleFor`'s tie-break, `NameOf`, and Wayside's land-tale choice (the salt goes first in
  the hashed text; unsalted, the hash is the old one).
- **Not on main, so not done here:** `LandPresence.Here` on the wild lane's branch. Its one line is
  `Unit(WorldStory.QuestSalt.Prefix + place + "|" + ev + "|" + watch)`.
- **Save and load,** read in native: `UniqueGameId` is `[SaveableProperty(80)]` on `Campaign`, set only in
  `OnNewGameCreatedInternal`. So a loaded campaign keeps its id and a new campaign makes a new one. Nothing of ours saves the
  salt.

**The parts and the director** (`world_quests`, 0):
- `Sim/QuestParts.cs`: 10 cause kinds, 11 wants, their ways and obstacles, and what the world does if nobody comes. The R-62
  kinds (feud, captive) wait for the `r62` fact, so they come in once that branch merges.
- **New causes,** from `NativeWorldEvents.OnBattleEnded` (`MapEventEnded`, cheap checks first, the player's own fights
  left out):
  - `PartyRobbed`: bandits beat a village's carts or a caravan;
  - `PartyBeatenInWar`: a lord at war beat them;
  - plus `VillageRaided`, which now carries the raider's party.
  Each is an opening only within `world_quests_km` (8) of the player, and is offered hourly, half a day apart
  (`world_quests_local_gap_days`), within the same cap of 4.
- **The old causes keep their daily pace.** A host can now come as "warn the next village" as well as "count it".
- **Four new shells** on `ArisingQuest`:
  - **recover:** bring back N loads of the village's own produce; take them from the band or buy them;
  - **hunt:** beat the band (the player's battle win over that very party), or ask the nearest headman where it holes up,
    which shows the hideout on the map (native's `Settlement.IsVisible`) and pays half;
  - **warn:** carry word to the next village in the raider's way;
  - **relief:** grain at cost for a burned village.
- Each offer logs `world quest: <shell> (<cause>:<want> (<obstacle>; <ways>)) from <cause> <id>, day <d>, <m> m from the
  player`.

**The offline proof** (`tools/tests`):
- `WorldQuestsTests`: the salt, the order and the parts, including "no cause, no quest" and "the old causes give the old
  quests unsalted".
- `WorldQuestsReplayTests`: six fresh campaigns' real causes (`Fixtures/r126_fresh_campaigns.tsv`, from their run logs by
  `fresh_runs_fixture.py`) are replayed through the director over the first three campaign days, each with its own salt.
  Numbers from a Python mirror of the same rules, before the slot ran the C#:

| Replay of six campaigns (15 pairs) | Offers two campaigns share | Pairs with exactly the same offers |
|---|---|---|
| Today (no salt, old causes) | 53 % | 6 |
| Phase 1, causes as recorded | 26 % | 3 (the runs that recorded no cause near the player) |
| Phase 1, plus one census window each for the 3 runs whose robberies went unlogged | 10 % | 0 |

**Not in phase 1:**
- KnowledgeQuery for "the giver knows": the giver is the robbed village's own headman, who knows.
- Door B (people at places).
- Weather and work as causes.
- The "report it" listener.
- Name-free spoken lines for voicing: the new lines carry tokens, as the old ones do.

## 5b. Phase 2: near you, soon, one at a time (2026-11-25, medieval-research; every switch 0)

**Why.** Phase 1 rode the vc6 valley test as two fresh campaigns (tree 79422385, world `cwe_naval_rm89vc6`). The salt
differed (`BaY5Z97Qryxe` against `qVSnUrEb9yiM`), but the bar failed three ways:
- **Too slow.** L1 (run 20261125_005648, the valley roads at real pace, about 25 minutes): no offer at all. At real pace that
  is half a campaign day, and no robbery, war loss or raid happened within 8 km in it.
- **Bunched.** L2 (run 20261125_014037) offered four jobs in 36 s (01:36:59 to 01:37:35). They came while the player rested
  in camp and three campaign days passed in under a minute: the gaps are campaign hours, not play time.
- **Far, one shell.** All four came 5.3 to 7.9 km off, and three were warn. They filled the cap of four, so the one robbery
  2.6 km away (Verecsand's carts, 01:37:42) was never offered.

**What the logs show is already there.** Real bandit bands come within 700 m of the player 4.3 minutes into L1 (looters,
00:37:47) and 43 s into L2 (looters at 122 m). They are causes that exist now, not events still to come.

**The player moments.**
- *Five minutes out of Sargot's gate I hear from a carter that the headman of the next village is asking for men. Looters
  have been at his road. The village is pencilled on my map, and the headman pays if I see them gone, or warn the village
  past them.*
- *In Sargot's square the clothier whose caravan was robbed on the east road wants the men who did it.*
- *I saw three looters by the ford. At the next village I tell the headman, and he says that's who has been at his carts,
  and asks if I'll deal with them. If he can't use me, he thanks me, and the village knows.*

Pillars: people with routines (the givers are the settlements' own notables), and systems shown in the world (every job is
a real band, a real looted village or a real robbery).

### The change, whole

**1. Causes near you, true now** (`world_quests_near`, 0). Each campaign hour, within `world_quests_near_km` (3) of the
player:
- **A band by a village or a town:** an active bandit party of three or more men, not already fighting. It is within
  Knowledge's witness range (`WitnessSettlementRange`, 25 map units, 1.25 km on the shipped world) of a settlement at peace
  with the player that has a free notable. That place has seen them, so its notable knows. The cause is `band:<party>`.
  Its wants are **hunt**, or **warn** the next village in their way. With a camp, hunt can also mean finding it. Next to a
  town, the giver is a town notable, merchants first: that is Sargot's giver for the roads round it.
- **A looted village:** native `VillageStates.Looted` within reach, the same cause as a raid (`raided`, id
  `looted:<village>`). Its want is **relief**.
- **Robberies, war losses and raids** (phase 1) count as near within 3 km. Beyond that they are far, out to the 8 km of
  `world_quests_km`.
- **A robbed caravan's own merchant gives the job:** `CaravanPartyComponent.Owner`, when he is a free notable in a town at
  peace with you. His job is hunt; the village goods' recover stays the headman's.
- **S5's land places, as where:** a band within 400 m of a lonely stretch (`lurk`, from the wayside's plan,
  `Wayside.Planned`) holds that stretch. When you hear of the job, the stretch is pencilled too ("where the trees close
  in"). Without `land_meetings` there are no lurk finds and nothing changes. No code of the wild lane is called: the plan is
  read through `Wayside.Find.Kind` and position, which are on main.
- **The word reaches you.** When a job is offered and its giver's place is within reach, the rumour of it is yours, as
  heard from passers-by (`KnowledgeBehavior.PlayerLearn`). One yellow line says where. The giver's place, and the stretch
  if there is one, are pencilled on your map (`TravelFamiliarityBehavior.AddPin`). It never shows a marker.
- **What you heard comes first.** A local opening within 1.25 km of something you know of (a Knowledge fact of bandits,
  a raid or a battle, at most three days old) sorts before one you don't. That fact may have come from a countryman at a
  land event, an innkeeper or the ask hub. This is how the land's events and the wayside's leads lead to jobs.

**2. Pacing** (`world_quests_pacing`, 0). One rule for both the daily and the hourly pass:
- **Space:** after any offer, the next waits `world_quests_space_minutes` (5) of real play *and*
  `world_quests_space_hours` (3) campaign hours. Both must pass. A rest that skips three days in a minute gives one offer,
  not four. Real time is the session's clock; it starts again at each load, and nothing of it is saved.
- **The first comes at once:** a session's first offer waits for nothing but a cause, at the next campaign hour (about two
  minutes of play).
- **Near before far:** a near opening always sorts before a far one. Then come distance, the salt and the repeat penalty,
  as today.
- **Slots kept for near:** two of the cap's slots are kept for causes within 3 km. A far or realm offer (the daily pass)
  takes only the others: with the cap of 4, it needs fewer than two jobs standing. So a far burst can't block the robbery
  up the road.
- **One kind, two jobs:** at most two standing jobs of one cause kind (two bands, then something else).
- **Shells take turns:** the last shell offered, by either pass, goes to the back of the next cause's plans.

**3. Report it** (`world_quests_report`, 0). The listener the catalogue was missing (section 3.4).
- Each campaign hour, the bandit parties within the player's witness range (25 map units) are kept as **seen**, with the
  hour. They are saved in `StoryData.Seen` and forgotten after three days.
- **Talking to a notable** at peace with you, a player line appears when you have seen a band still in the field within
  3 km of their place, and haven't told this place of it: *"I saw armed men on the road, not far from here."*
  - If the notable is free and a slot is open, the job is theirs at once: a hunt, or a warn by the same parts, with this
    notable as the giver. *"Then you know where to look. See them gone, and it's worth your while."* The log line ends
    `(reported)`. Spacing doesn't apply: you asked. The cap does.
  - Otherwise: *"We'll keep the carts in, then. My thanks."* Relation +1 with the notable, once per band and place. The
    place now holds a Knowledge fact of the band, so its people know.
- Native first: the job is a native issue on the notable (Door A), so it shows on the notice board and under "has a task";
  the relation goes through `ChangeRelationAction`.

**Cut, with reasons:**
- Door B, for people at places who aren't notables. Its words and stages are the wild lane's tale engine, and the land
  events already speak there.
- A town patrol sent after a reported band: it would steer native AI, so it is risky and untested.
- Escort past a stretch: there is no escort mechanic in the open world.
- The R-62 causes: that branch isn't merged.

**Cost.** No per-frame work. The hourly scan walks `MobileParty.All` and `Settlement.All` once with plain loops, at most
a few hundred distance checks after the bandit filter, estimated under 1 ms an hour. The report line's condition reads
only the saved seen list. Memory: a few hundred bytes of saved state.

**Proof (offline, before any run):** `WorldQuestsPacingTests` (the rules, pure: `Sim/QuestPacing.cs`), and
`WorldQuestsVc6ReplayTests`. The replay plays both vc6 arms' recorded causes (`Fixtures/r126_vc6_arms.tsv`, from the two
logs by `tools/design/world_quests/vc6_arms_fixture.py`) through phase 1's rules and through phase 2's. Phase 1's must give
what the game gave (L1 none; L2 four in under 40 s, all over 5 km), or the replay is wrong. It does: the same four, in
the same order and the same shells.

| Arm | Phase 1, replayed (as the game ran it) | Phase 2, replayed |
|---|---|---|
| L1, 19.8 min of road riding | none | warn, from a band of looters 699 m off, at 5.8 min |
| L2, 23.6 min, a 3-day rest at 20 min | relief at 20.1 min, then warn at 20.2, 20.3 and 20.7 (5.3 to 7.9 km); the 2.6 km robbery never offered (cap full) | hunt, from looters 122 m off, at 1.9 min; warn, from mountain bandits 299 m off, at 7.7 min; hunt, from the 2.6 km robbery, at 20.8 min |

- Both arms: an offer within 10 minutes; none within 5 minutes of another; every offer within 3 km; shells take turns;
  the two arms' offers differ. The same campaign replays the same.
- **This is a floor.** The log names bands within 700 m only, while the game's scan reaches 3 km. Looted villages, what
  the player heard and reports aren't in the logs. A village with a free notable in sight of each band is taken as yes.
  L1's one offer in 20 minutes is the worst case: one band of looters, seen seven times.

**Done when** (the next combined valley test, the same two arms): an offer within 10 minutes in each; no two within
5 minutes; every offer within 3 km while a near cause exists; different causes in the two campaigns; no frame over 100 ms.
- **Arm settings:** `set:world_quests=1 set:world_quests_salt=1 set:world_quests_near=1 set:world_quests_pacing=1
  set:world_quests_report=1`, fresh campaign, the same words as vc6's L1 and L2.
- **Lines to read:**
  - `world quest: ... at <m> min of play`: each offer, with its distance, and `(reported)` when the player told of it;
  - `world quests: near you now`: every 6 campaign hours, the bands in sight of a place, the looted villages, the near and
    far openings, and how many jobs stand;
  - `world quests: the player hears of it on the road`: the word reaching the player.
- No test word forces a step: the causes are the campaign's, and the report line needs a talk the run doesn't make.

**vc7 result (2026-11-25, batch 1, build b2a5f406, faster-builds-2): PASS on the bar, both arms, no crash.**

| Arm | Run | Offers (distance, minutes of play) |
|---|---|---|
| L1 (salt LTKbihoT1Lgf) | 20261125_091805 | hunt 1,739 m at 1.8 (Stenalf of Chornad); warn 504 m at 7.6 (Funder of Usanc, to Vesin) |
| L2 (salt nyu59CysuUtY) | 20261125_094441 | hunt 1,066 m at 1.7 (Nerric of Hongard); warn 1,035 m at 7.6 (Malbert of Verecsand, to Hongard); recover 1,902 m at 20.3 |

- The game beat the replay's floor: the first offer came at 1.7 to 1.8 minutes (the replay said 5.8 and 1.9), because its
  scan sees bands out to 3 km. `near you now` found 3 to 14 bands in sight of a place each time it wrote.
- Gaps were 5.8 minutes or more. L2's camp rest gave one offer, not four.
- Frames: L2's worst in play was 61 ms. L1's two over 100 ms (444 and 499 ms, 09:17:43 and :50) were the camp fight's end
  screen and autosave (world systems in them: 2 ms at most). L2's 1.3 s frame at 09:40:58 was the camp rest's autosave.
- **Not proven:** a job taken and finished (no one took them), and the report line spoken. The next check is the word
  `play:things_worldquest` (`AutoTestThingsWorldQuest.cs`), after `things_road` in a fresh-campaign arm with the five
  switches set. It waits up to 12 minutes for a hunt or a warning to come up by itself and takes it from its giver in a
  real talk. A hunt: the player is set down by the band and his own men fight it, with no strike-down; the quest must
  hear of the win by itself and pay when the giver is told. A warning: the job's own line to the one warned, paid. Then a
  band seen on the road is told to a notable near it. The ride between places is a step, as in the other job words.
  Risk: a party too small to beat the band fails the hunt honestly.

## 5c. The first offer's stall (2026-12-01, R-126 lane; world_quests_warm, 0)

**What the player saw:** in vc13 R1 (20261130_230642, cwe_log 4427-4431) the game hitched for 109 ms the moment the first job of the
session arose near them. campaign.Tick took 86 ms, 70 of them between the end of NearNow and "a job arises" (choosing, QuestParts.Compose,
TryCast, IssueManager.CreateNewIssue). Runs 3 and 4 offered with no long frame, so the cost is the first call: the offer's code compiled
(JIT) and its classes set up on the frame that needs them.

**The change:** `WorldStory/WorldQuestsWarm` (a world mission view, present whenever world_quests is on, idle at 0) compiles every
non-generic method of the offer's types with RuntimeHelpers.PrepareMethod: WorldStory and WorldStory.Sim (with their nested lambda
classes), JobIssueBase, KnowledgeBehavior, TravelFamiliarityBehavior, native IssueManager and IssueBase. It works a little a frame inside a
budget (`Sim/QuestWarmRules`): the load hold's budget (clamped to 1-50 ms) while the loading screen is up, `world_quests_warm_ms` (2;
0.25-4) after, at least one method a frame so it always ends. Then it runs QuestParts.Compose once for every cause kind with every fact
known (pure). Until it is done, Hourly and Daily hold their offer (the opening stays; the next hour tries); a warm-up that never started
(no world mission) never holds one. With the key at 0 the view looks the key up about once a second, so a set: word turns it on late.

**Proof so far:** offline only. QuestWarmRulesTests: the budget under and after the loading screen, a step stops at its budget, runs at
least one item, finishes when none is left, the offer waits only while a started warm-up is unfinished, and the dry run composes every
cause kind. Compile in a no-game slot.

**Native's part (decompiled 1.5.6, 12-01):** IssueManager.CreateNewIssue has no lazy statics or caches: it calls the issue's
start delegate (ours), names it, AfterCreation (ours), Hero.OnIssueCreatedForHero (one assignment), AddTrackedObject, and
CampaignEventDispatcher.OnNewIssueCreated, which fans out to every event receiver and every listener on
CampaignEvents.OnNewIssueCreatedEvent, in any assembly. IssueBase's constructor makes a dummy roster and a list and adds one
listener. On a loaded save no issue has been created this session, so those listeners are cold: the warm-up reads them by
reflection (the receivers array, MbEvent's listener list) and compiles them too. So no first-time setup is left that compiling
cannot reach, and the split-over-frames fallback is not built.

**vc14's timers (run 20261201_161229, 16:08:00; the run void later on memory, this frame before it):** one 99 ms frame, campaign.Tick
82 ms, of it WorldQuests.offer 60 ms, .scan 7 ms, .choose 4 ms. So the cost is Offer itself (compose, cast, the issue made, the
rumour, the pins), all in the warm-up's type list. The bar for the pair: the first .offer well under 20 ms.

**Risk:** if the pair still shows most of .offer's 60 ms (data built on first use inside a listener or our own code, which
compiling does not run), the next lever is spreading the offer over frames (choose and cast on the hour, the issue made the next
frame). The run that
retires it: one pair, world_quests_warm 0 / 1, same DLL and world, reading the first offer's WorldQuests.offer time and the frame over
100 ms count.

## 6. Not checked

- Phase 1 and 2's offers ran in vc7 (5b); taking, doing and finishing a job did not. Phase 1's sizes are estimates.
- The census is one campaign (S5's). Its parties went straight over the map, not along roads, so where a robbery falls says
  nothing about a road (LIVING_LAND 11).
- The six fresh runs reached day 2 to 14 under test words, mostly resting in camp, not riding at real pace. Robberies were
  logged only in the three with land meetings on.
- Whether the opening war's raids near Sargot fall on the same villages in every campaign. S5's log has three raid-days
  within 3 km in the first 2.6 days; the fresh runs don't log raids.
- Notables' native issues at the start: random per campaign by native's code, but not counted. No log lists them.
- Whether `Campaign.UniqueGameId` survives every save and load path we use, including the R-106 story mode. It is native's
  and saved (`Campaign`, 1.5.7), but not read back by us.
- The settlement positions are from the installed War Sails `settlements.xml` (1.5.7). S5's log is from the same install;
  it matches LIVING_LAND's figures.
