# The world story: politics, chronicle, quests that arise

The user, 2026-11-01: "I want the storyline to be dynamic and emergent based on what happens in the world. New kingdoms,
pretenders, claimants, rivals to the throne. Basically you're just a small part in the world and what happens around
you leads to quests." This is section 6 of `GOAL_OPEN_WORLD.md`, and it replaces the fixed plots of
`STORYLINE_DESIGN.md`.

**Fact** means read from the code (v1.5.5 decompile, this repo, Bellum Civile v1.1.8's metadata). **Proposal** means my
design. **Nothing here has run in the game.** The spine in section 8 compiles and passes the offline save check.

**In short.** Vanilla does not make this story. No AI ever founds a kingdom, and nothing in vanilla is a claim. Rulers
almost never die inside a play session. Bellum Civile and Banner Kings can't start a campaign on v1.5.5
(`MOD_INTEGRATION.md`), so we build the politics ourselves, in original code, behind a swappable interface. Chronicle,
arising quests and physical reach sit on top and don't care who runs it. Pacing in hours of play is the central constraint:
a player should see a pretender, a contested throne or a new realm within their first 10 to 15 hours.

## 1. What vanilla's simulation does (fact)

Paths are under `decomp155_g2/CampaignSystem/TaleWorlds.CampaignSystem*`. Campaign clock: 7-day weeks, 3 weeks a season,
4 seasons, so a year is 84 days (`CampaignTime.cs:58-60`). At the player's pace a campaign day is 47 real minutes
(`RealTimePacing.cs`), so **a year is about 66 real hours, and a 25-hour play is about 32 days, 0.38 of a year**.

| Thing | What the code does | Evidence |
|---|---|---|
| A ruler dying | Old age only from 55: 0.3 x (age-55)/72 a year. At start the rulers are Lucon 62, Derthert 48, Unqid 44, Garios 43, Rhagaea 42, Caladog 39, Monchug 38, Raganvad 37, so **about 3 % a year for one of them and nothing for the rest** (the base map's eight; War Sails' own not read). Battle and execution add to that (not computed). | `DefaultHeroDeathProbabilityCalculationModel.cs:13-34`; `SandBox/ModuleData/lords.xml` |
| Succession | Inside the clan: `GetHeirApparents`, best score wins. The realm: a `KingSelectionKingdomDecision` among the 3 strongest clans; merit is clan strength plus 1-3 if the candidate is of the ruling clan. Blood plays no part beyond that bonus. An interim ruler is picked at random while it runs. One other clan: it just rules. None: the kingdom dies. | `KillCharacterAction.cs:60-92`; `KingSelectionKingdomDecision.cs:156-190`; `Clan.cs:1393-1411`; `ChangeClanLeaderAction.cs:16-22` |
| Claims | **None.** `DeclareWarAction.ApplyByClaimOnThrone` exists and nothing calls it. `Clan`, `Hero` and `Kingdom` hold no claim data. | `DeclareWarAction.cs:88`, grep of all decompiled assemblies |
| Rebellions | A town at loyalty 25 or below (50 on "high rebellion") with militia at least 1.4 x garrison and friendly lords, rolled daily at 25 % (50 %). A generated rebel clan takes the town, loyalty 100, full stocks, 50,000 gold. | `RebellionsCampaignBehavior.cs:118-133, 209-235`; `DefaultSettlementLoyaltyModel.cs:58-80` |
| What rebels become | After 30 days (60 on high) just an ordinary independent clan. With no settlement left, their heroes are killed or removed. **They never found a kingdom.** They can join one like any clan once the rebel flag clears. | `RebellionsCampaignBehavior.cs:168-207`; `DiplomaticBartersBehavior.cs:43` |
| New kingdoms | **The AI never founds one.** The only callers: the player's own route, a cheat, an advanced-start option. | `GovernorCampaignBehavior.cs:296`, `CampaignCheats.cs:1987`, `AdvancedStartWorldOptionsCampaignBehavior.cs:265` |
| Clans leaving | Considered a few % of days, then needs a positive score. The base is -466,667 x honour-reliability (0.1-0.9), shrunk by bad relations, plus up to +134,000 for them. By my arithmetic, ignoring the settlement-value terms, an honour-0 clan with no fief goes positive only near relation -75 with the ruler and peers together; one with fiefs needs worse; an honourable clan effectively never. | `DiplomaticBartersBehavior.cs:145-177`; `DefaultDiplomacyModel.cs:320-386`; `HeroHelper.cs:471` |
| Defection | 2 % of clan-days consider one random other realm; both sides' barter value must sum above 0. | `DiplomaticBartersBehavior.cs:77-97, 206-221`; `JoinKingdomAsClanBarterable.cs` |
| Expulsion | The decision exists; the AI's proposal behaviour does not propose it. | `ExpelClanFromKingdomDecision.cs`; `KingdomDecisionProposalBehavior.cs` |
| Mercenaries | Most clan-changes-realm news: minor clans hire and leave by score and by the ruler's debt. | `DiplomaticBartersBehavior.cs:135-151`; `ClanVariablesCampaignBehavior.cs:395-407` |
| A kingdom's end | When it has no settlements (not the player's): its clans are cut loose. A clan without a realm or land dies after 28 days. | `FactionDiscontinuationCampaignBehavior.cs:61-88, 119-140` |

**How much political change per game year?** No measurement exists; no retained run has passed campaign day 2. From the
code: **0 AI kingdoms founded, 0 claims, one ruler dying of age about every 30 years at the start**, plus what battles,
sieges and starved conquests produce. So the world's turnover is wars, towns and mercenaries, not thrones. `story:soak`
counts all of it by year (section 9), and that number should replace this paragraph.

**Must be added for the user's goal:** someone who claims a throne, and a road from a claim to a new realm: section 3.

## 2. The politics engine is swappable (proposal, resting on fact)

The world story sees politics through two small interfaces (`Gameplay/WorldStory/WorldEvents.cs`):

- `IWorldEventSource`: `NativeWorldEvents` always; `BellumWorldEvents` if a working build is ever loaded (reflection only, no reference).
- `IWorldPolitics`: `Contests()` and `Nudge()`. Three engines: vanilla (a council vote, rebels holding a town); `ClaimPolitics`
  (section 3, `world_story_claims`); Bellum, which would take over and switch the claim layer off.

Fact from `MOD_INTEGRATION.md`: `Kingdom.CreateKingdom` alone fires no `KingdomCreatedEvent`; only `KingdomManager.CreateKingdom`
does (`KingdomManager.cs:162`). The claim layer uses the `KingdomManager` route. `NativeWorldEvents` also compares `Kingdom.All`
daily, so a realm made any other way still gets its one `KingdomRose`.

## 3. The claim layer (built, behind `world_story_claims`, default off; never run)

Original code. `ClaimData.cs`, `ClaimLayer.cs`, `ClaimActions.cs`, `TheRival.cs`.

### Pacing: targets in hours of play

A year is 84 days, about 66 real hours; old age starts at 55; a 25-hour play is 0.38 of a year. So crises come from pressure, not the
calendar, and the calendar isn't accelerated. All of these are tunable, and `story:soak` reports against them. These first values are
my estimate, not measured: a pressured realm's claim should come into the open around hour 9 and be pressed around hour 13.

| Target | Setting | Value |
|---|---|---|
| What an hour of play is, in campaign days (47 real minutes a day is 1.28; rests add) | `world_story_days_per_play_hour` | 1.3 |
| No crisis before | `world_story_earliest_crisis_hours` | 4 |
| First crisis by (a claim said openly, a ruler dead, a contested throne, a rising, a new realm) | `world_story_first_crisis_hours` | 12 |
| Then one about every | `world_story_crisis_gap_hours` | 8 |
| Rulers fallen by wounds, plot or illness, whole map, per 100 hours | `world_story_ruler_falls_per_100h` | 3 |
| Ripening a day under moderate pressure | `world_story_ripen_per_day` | 4 |

**How tension builds.** A claim's ripeness rises daily by `ripen x (0.35 + stress) x (0.5 + strength) x urgency`:
- **Stress** is the realm's real trouble: towns lost, houses leaving, hungry and restive towns, a captive or newly dead ruler, wars on
  two fronts, weak against its enemies, lords who dislike the ruler, a realm too large to keep happy. `Tension` is a slow gauge of it, per realm.
- **Urgency** is the drama clock: 1 until half the target has gone by, then rising. It speeds what's already building; a calm realm still ripens slowly.
- **Stages, each seen before the next:** whispered at 25 (a rumour, a street's mood, letters) / declared at 55 (openly, by the criers) / pressed at 85, 3 days later at least.

**Rulers fall to more than age:** wounds after losing ground, a plot by a low-honour claimant (rumour first where it can be), an illness told
days before it kills (a quarter recover). Weighted to realms under stress. Never the player; a plot never in the player's realm.

### Who and why

| Kind | Who | Comes from |
|---|---|---|
| Blood | An adult of the ruling house, not its head (founds a cadet house if pressed) | Seeded every 5 days |
| Marriage | Head of a house married into the ruling house | Seeded, and on a royal marriage |
| Conquest | A house holding more fiefs than the ruler's | Seeded |
| Elected rival | The strongest other house; the strongest loser of a vote | Seeded, and on a succession |
| Deposed line | The house that lost the throne by vote or coup; a fallen realm's survivors, on the taker | On the event |
| Bastard, false heir | **A real hero**, made with `HeroCreator.CreateSpecialHero` and left `NotSpawned` until they step out | Some realms; also half of native risings' leaders, as false heirs |

At most 2 live claims a realm. Saved by id, so a dead claimant's claim passes to their house's next head, weaker, or ends.

### What it does (native actions only)

Lords lean by `ClaimSides.Lean`: relation to claimant against relation to ruler, honour (an oath), calculation (with the likely winner), interest (a landless house, a ruler
hoarding fiefs), kin, stress, the claim's strength. Over `world_story_side_threshold` they side with the claimant. Then by share of the realm's strength:

- **Half or more: a coup.** `ChangeRulingClanAction`. The old house gets a Deposed claim.
- **12 % or more, with land: secession, a civil war.** `ApplyByLeaveWithRebellionAgainstKingdom`, `KingdomManager.CreateKingdom`, peace with everyone but the old realm, supporters by `ApplyByJoinToKingdomByDefection`, held 21 days. `DeclareWarAction.ApplyByClaimOnThrone` if not at war already: the first caller it has ever had.
- **Hidden heir, a restive town: a rising.** The heir's agents wear down the unhappiest town's loyalty; then native's `StartRebellionEvent`, and the heir takes over the rebel clan. Held 5 days, it proclaims a realm. Native's own risings can do the same.
- **Less: it fails.** The ruler remembers, and the claim goes quiet for 14 days. A declared claim nobody acts on in 30 days loses its moment.

**The war**, daily: one lord every 2 days may change sides by the same lean. It ends when the old realm's last lords swear to the new; the new realm's lords go back; either realm has gone (native's end); or, at `world_story_war_max_days`, a peace, and the split stands.

### Limits

Claims in open war at once: `world_story_pretenders_max` 2. One per realm. 8 days between presses. No split below 3 fiefs. Realms: at most the start plus `world_story_realms_extra` 3; at `world_story_realms_floor` 5, no merging away. A settled realm of 2 fiefs or fewer folds into another after 30 days, faster at the ceiling. A realm with no land has a clan walk out after 3 days, which sets off native's own end (`FactionDiscontinuationCampaignBehavior.cs:55-58`). Overstretch is a stress term. Every step runs in its own guard: **a throw in a daily listener stops campaign time** (`MOD_INTEGRATION.md`, "What a throw does").

### The player's part

Nobody needs you. You can: tell a claimant you'd stand with them, or a ruler you'd see it stopped (once a claim, a little ripeness and relation); carry a letter, or sell it (`Nudge`: relations and ripeness); swear a birth true or false (strength and ripeness); join a side by native's own vassal or mercenary talk; win fights in the war (relation with that side, and a line in the chronicle).

**The rival.** One named lord, chosen near the player for calculation and ability, not rank. Every 7.5 days, by real gains: a name (renown), friends (influence, gold), a castle from the ruler's own, and then a claim of his own. All told in the chronicle and as rumours; "Who's the coming man?" asks about him. He can die, and in time there's another.

## 4. Chronicle (built)

`Chronicle.cs`: a saved ledger, `ChronicleEntry`, written from every event of weight 1 or 2. Each line is a template filled
from the event and **from what the ledger already holds**: a reign's length, "the second time it has changed hands",
"the peace had held 2 seasons", a rising "hungry not a month before" or after a sack. So history explains itself, and
two campaigns differ because their events differ. Examples of what the templates write (not output from a run):

> Spring 1085, day 4: Derthert of Vlandia fell in battle at the hands of Caladog. The reign had lasted 3 seasons. The realm was at war with Battania at the time.
> Summer 1085, day 19: Sargot rose against Vlandia and opened its gates to Aldric. It had gone hungry not a month before, and no one had come.

**Where it's read:** a book (key `world_story_book_key`, and "Read the chronicle" in the camp menu for a pad), showing what
the player has heard plus what has become common knowledge (21 days for a realm's news, 63 for a region's). News page and
town rumours, through the knowledge facts below. What NPCs say, in section 6.

## 5. Arising quests (four built, the rest proposal)

`ArisingTemplates.cs`, `ArisingQuest.cs`. **The player is a hired hand:** givers are townsmen and headmen, and the people
who matter don't know the player's name (the chronicle says "a hired rider nobody could name afterwards" until renown
150). An event opens an `Opening`, which lapses by itself if nobody comes. Once a day the director turns at most one into
a native issue on a notable (cap `world_story_quest_cap`, gap `world_story_quest_gap_days`), nearest the player first, so
it shows in the "has a task" tag, the notice boards and the scroll. A rumour of the job starts in that town and
travels as news.

**It survives the world moving.** `ArisingQuest.Reconcile` runs hourly: the matter settled or the town fed ends it, unpaid
and unblamed; a dead target or giver passes to someone else there, or ends it; a town changing hands notes it and goes on;
the quest's dialogue is rebuilt, not duplicated, which the existing quest lines get wrong (`STORYLINE_DESIGN.md` section 1).
Time running out only logs. The interiors aren't walk-in, so everything is a talk or a place.

| Template | Trigger | Giver, target | Way through | Ends early when | State |
|---|---|---|---|---|---|
| **Carry a letter** | Vote opened, rising, defection, a claim whispered or declared | Merchant or gang leader, to a notable of another town in the realm | Deliver (+5 challenger with the local lord) or **sell it to another notable in the sender's town** (-5, double pay, -15 with the giver). This is "whether to back a pretender" | Contest over, realm gone | Built |
| **Grain for a hungry town** | Town's stocks at 0 | Merchant or artisan there | Bring N grain: stocks up, loyalty +2 | Fed by others | Built |
| **Count a host** | An army forms | Notable of a town at war with it, within 300 map units | Ride within 20 map units (1 km), report | Army disperses before it's seen | Built |
| **Witness to a death** | Ruler or clan head killed in battle, executed or murdered | Notable of the realm, to the headman nearest where it happened | Ask, report; the answer is written from how it really happened | Nobody left there | Built |
| **Witness to a birth** | Bastard or false-heir claim whispered | Notable of the realm, to a headman nearby | Ask; then swear it true to the giver (strength +0.15, ripeness +10) or a lie to another notable (the reverse) | Claim over | Built |
| Smuggle into a besieged town | Starving and under siege | Notable outside, a contact inside | Pass the camp at night | Siege ends | Later |
| Escort a deposed child | Ruling clan lost the throne, or a realm fell, with a child in it | Household retainer | Walk the road to a kinsman's fief, hunted (needs a hero travelling with the player) | Child taken, or safe elsewhere | Later |
| Back the rising | Native rising holding a town | Its gang leader | Money or arms, or tell the old lord | Town retaken | Later |
| Spy in the muster | Army forms, player's realm threatened | Own lord's man | Walk through their camp, disguised (`SiegeInfiltration` pattern) | Army gone | Later |
| **The factor** (A's grain man) | A town starved twice in a year | A merchant with stock | Expose, deal, or take a cut | Town fed for a season | Later |
| **The pledge** (B's hostage) | Peace after a long war between neighbours | Border notable | See a child across the border; a real exchange at a ford | War resumes | Later |
| **The charter** (C's) | Village raided three times, its town restive | Headman | Carry copies by night; the town's loyalty moves | Town retaken or quiet | Later |

`STORYLINE_DESIGN.md` section 5's fifteen side quests fit the same shell and need a trigger each: The Last Courier on a
courier killed, Down Tools on a town's unpaid project, Gallows Morning on `ExecutionsBehavior`.

From `origin/claude/intelligent-fermat-qji33e` (never ran; take files, don't merge): `Stories/Templates*.cs` for wording ideas and
the grain cart in `StoriesPresence`; `Court/` for heralds and lobbying. Not its director: ours is the event-driven one.

**Quests from parts (R-126 phase 1, `world_quests` and `world_quests_salt`, both 0; QUESTS_FROM_THE_WORLD.md 5a).** A robbery, a battle of the war
or a raid within 8 km of the player opens a job of its own (get back what was taken, hunt the band, warn the next village, grain for a burned
village), offered hourly half a day apart; every opening is put together from parts (`Sim/QuestParts`) in the campaign's salted order, and
the director, the casting and the wayside tales draw with the campaign's own id. Off, everything here is as described above.

**Near you, soon, one at a time (R-126 phase 2, `world_quests_near`, `world_quests_pacing`, `world_quests_report`, all 0;
QUESTS_FROM_THE_WORLD.md 5b).**
- Each campaign hour, causes true now within 3 km become openings:
  - a bandit band in sight of a village or town with a free notable;
  - a looted village;
  - a band at one of S5's lonely stretches, which is pencilled on the map.
- A robbed caravan's own merchant gives its job.
- Word of a near job reaches the player on the road, and the giver's place is pencilled on the map.
- Offers are spaced in both minutes of play and campaign hours. Near comes before far, and two slots are kept for near.
- The player can tell a notable of a band they saw, and get the job there and then.

## 6. How it reaches the player, and what's said (built unless marked)

Nothing is told that nobody near the player could know. News travels at the pace of real parties.

- **Rumours by proximity:** each chronicle line is a knowledge fact (native's own log fact when native logged the same
  thing, so nothing is told twice). `KnowledgeBehavior` carries it with real parties and diffuses it at caravan pace; the
  player hears it on entering a town, by asking, or from a rider if it's their realm. Existing layer; proven only in part.
- **Heralds:** rulers' deaths, votes, risings, captures and civil wars go to the realm's criers (`ProclamationsBehavior`,
  which already cries wars, peaces, new rulers, new realms, fallen towns). A herald with banner men at the gate: later.
- **A town's mood:** `WorldReach.Mood` reads the ledger and the town (rebel-held, no bread, sacked, besieged, new
  masters, restive, mourning, host near; villages raided). One line on walking in; an answer to a new question.
- **Refugees:** the roadside director's refugee scene now also fires around a sacked town, and they don't walk back into it
  (two lines in `Alive/Happenings.cs`). Hungry-town refugees: later, their dialogue says "burned village".
- **Armies on the road:** a line when a host is 1-3.5 km away ("Dust on the road, half a day's ride north-east: the host of
  Battania, some 400 men"), and a journal entry. The men are already real parties (`AI_BEHAVIOUR_STATUS.md` rows 1, 5).
  A pretender's banner men as a talkable roadside scene: later.

**Dialogue.** In the ask menu ("I have some questions..."): "How do people take things here?" and "What do people still talk
about?", which tells two older chronicle lines and marks them heard from that speaker.

**Fixed versus templated (fact, counted from the code):** 173 lines, 2,054 words, 14.7 words a quest line. 138 lines (80 %) have
tokens; 35 are fixed. Of the 23 lines an NPC speaks in a quest, 14 have names in them and 9 don't. Chronicle, book and logs are
read, never spoken. **For voice:** fixed clips can hold only the 9 and the mood lines without tokens; anything else needs a
line rewritten without its name ("the man you're looking for") or synthesis. Names should stay in subtitles and the scroll
either way. Every line has a stable id, so that choice stays open and nothing needs rewriting to translate.

## 7. Saves (built)

The chronicle is one JSON string in chunks on `WorldStoryBehavior`, written whatever the switch says. The behaviour and the
save definer (`WorldStoryTypeDefiner`, base 3_146_000) are registered whatever the switch says, so:
- **A save made on, loaded off:** the chronicle rides along unread; the issues go at the native daily check; a quest in hand
  closes itself at its next hourly tick with a log line. Kingdoms and clans are native objects either way.
- **A corrupt chronicle** starts a new one with one log line, never a failed load.
- **Claims, the same way:** all JSON by string id, in the same store. Off: the layer stops and its data waits. What it already made stays: realms and clans are native objects, so a pretender's realm is an ordinary kingdom at war, and a hidden heir stays unspawned and harmless.
- **Removing the module** from a save with a quest in progress has the same risk as the existing Jobs quests.

## 8. What's built, and the plan

`Gameplay/WorldStory/`, behind `world_story` and `world_story_claims` (both default 0): events, sources, chronicle, book, reach, director, five templates, the claim layer, the rival, test words. One-line hooks in `GameplayHost`, `QuestScribe`, `Happenings`, `AutoTestLiving`.

| Step | What | Size | Test |
|---|---|---|---|
| 0 | Spine | done, unrun | `story:quests,save` |
| 1 | Claim layer | done, unrun | `story:claims` |
| 2 | Two 168-day soaks read, a vanilla baseline; tune against the targets; put real numbers in section 1 | 1-2 days | `story:soak`, read back: do the two differ, and does each make sense? |
| 3 | Walk one quest of each template and the talk lines through real conversation; a player run | 1-2 days | New `story:talk`; playtest |
| 4 | Quests "later" above, a few at a time | 1-2 days each | Per template in `story:quests` |
| 5 | Herald at the gate, banner men on the road, hungry-town refugees | 3-5 days | Screenshots on a test run, then playtest |
| 6 | A working Bellum build, if the author makes one | gate first | `MOD_INTEGRATION.md` section 6 |
| 7 | Voice, after the separate look at it | unknown | Section 6's rule |

## 9. Tests (requests; nothing has run)

- `story:soak` (`claims=0` for vanilla's politics alone): runs campaign time inside the world mission by extra campaign steps a frame. Logs the chronicle, a count of each event per
  year, and pass or fail: no step threw, daily and hourly ticks kept coming, at least 3 realms, none above 60 % of the fortifications, at least one line per 10 days, at least one job offered. With claims on, it reports
  the targets: when the first whisper, declaration, press, contested throne and new realm came in hours of play, crises per 10 hours, gaps, kinds, outcomes, rulers fallen, realms min and max, tension, the rival; and fails on a miss. Time runs far above the player's pace, and that's fine for what
  the numbers do. It says nothing about frames or about what the world looks like.
- `story:claims`: each thing a claim can do, forced, then checked against the campaign: whispered and declared, secession and its realm (at war with the old only, told once), a peace, a fold into a larger realm, a coup, a hidden heir's rising and realm and fall, a ruler's illness and the throne opened, the rival's steps, the ceiling.
- `story:quests`: each template offered, taken and finished through its consequences, with the world pulled out from
  under it: a town fed, a target killed, a town changing hands, a real native rebellion started and its clan destroyed.
  Dialogue isn't walked.
- `story:save`: a save with a chronicle and a quest, loaded with the switch off. Makes and deletes its own save.

## What I'd worry about

- **The pacing numbers are arithmetic, not measurement.** The first soak will move them.
- **Native AI with realms it wasn't written for:** cadet houses, a rebel clan founding a realm, a ruler moved out from under an army. Read from the code, never run.
- **A job can sit where no one goes.** Nearest-first helps; the first playtest will show whether four standing jobs is right.
- **A world this busy may be too busy,** or read as noise. Two soaks read back will tell; every number above is a setting.
