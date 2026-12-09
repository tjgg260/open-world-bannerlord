# Vanilla parity audit (2026-10-31)

How far the open world is from full gameplay parity with vanilla Bannerlord and War Sails, how to close the gap, and
what is cheap to add beyond it. Static audit of v1.5.5: vanilla's lists come from the game's own code; nothing was run
for this audit. Detail, with file:line evidence for every row: `parity_audit/campaign.md`, `settlements_player.md`,
`battles.md`, `naval.md` (367 rows, plus 378 vanilla menu options and 43 issue types judged separately).

## The answer

**The simulation is there. What's missing is delivery and proof.** No vanilla campaign behaviour is removed: wars,
economy, clans and AI lords all tick. Most gaps are vanilla features that reached the player through the campaign map's
screens, which the world doesn't show.

| Status | Rows | Meaning |
|---|---|---|
| PROVEN | 99 | Seen working in game, but most of that evidence is old (below) |
| BUILT-UNPROVEN | 86 | Code on and wired, never seen working |
| NATIVE-RUNS | 44 | Vanilla logic runs and needs nothing more |
| PARTIAL | 45 | Works in part |
| OFF | 41 | Built, switched off; 35 are ships, behind one missing file |
| MISSING | 32 | Absent |
| UI-ONLY | 12 | Through a menu or overlay, not physically |
| BROKEN | 6 | Fails when used |
| n/a | 2 | |

**Proof is the biggest risk:**
- 597 commits have touched `src/` since the last wide test round (2026-10-21), and those run folders are deleted.
- The realm layer (`phase4_fixes`, `phase4_build`, `vc6_realm`) went on after the last user playtest, with no run since.
- No user session has reached campaign day 2. The logged playtests were looks sessions, with no interior entered.
- No run completes any vanilla issue type. Trade and smithing are proven only as "the screen opens".
- No retained log shows a player battle played through to the end, and the 27 automated 3,000-man runs never finished.

**Docs that are wrong today:** the README's "Esc: save, load" (there's no manual save); STATE.md and
PLAYTEST_LIVING_WORLD.md describing sea features as live (no ship runs in play); GAMEPLAY_PLAN.md's "Issues and quests:
works". `campaign.md` section 8 lists more.

## The route to parity

Effort is lane time and my rough estimate. The test sweep will find more, so the later phases will move.

### Phase 1: the things every player hits (about 1 week; all small)

| Fix | Why | Size |
|---|---|---|
| Save and load in the Esc menu, plus a quicksave key | Only autosaves exist today (SaveService.QuickSave exists, tests only) | S |
| Hero combat XP in field, siege and sea fights | You never level from battles; only the arena gives it | S |
| Main party counts as moving | No travel XP, movement perks never fire, rest perks always do (one log line confirms first) | S |
| Status strip: date, season, denars, influence, food, morale | Nothing on screen shows them | S-M |
| Quest tracker bar and targets on the default map | ~~Vanilla's quest bar view can be added~~ (corrected 2026-10-31: `MissionGauntletQuestBarView` is a progress meter for a quest's own mission, shown only for an `IMissionProgressTracker` that nothing implements, not a tracker; vanilla tracks with markers). Built instead: a quest list under the status strip, rings on the traveller map, the "has a task" tag; targets drew only in the off map style | S-M |
| "Has a task" tag on quest givers | Stands in for vanilla's "!" marker | S |
| Controller bindings for T, M, H, Y, U, G, O | Keyboard-only today, and the user plays on a pad | S-M |
| Army parked in town no longer traps the player in a wait menu | One menu added to the hide list | S |
| Decree quests complete; Spy Party suspects spawn | One transpiler; one replay entry | S |
| Hidden-menu quest steps (Revenue Farming, Garrison Troops, hideout boss) | A settlement-menu key as a general fallback, then bridges | S each |
| Marriage offers and heir choice as pop-ups that show | Their native views live on the map screen | S |
| Manage town at the keep door for owners without a governor | Can't set projects otherwise | S |
| Burden and party state slow you | Wounded, prisoners and cargo have no effect | S-M |

### Phase 2: the proof sweep (about 1 week, plus what it finds)

Short focused runs, per the user's 15-minute rule. A campaign heartbeat first: one throwing tick handler stops daily
ticks silently, and nothing detects it (it happened on 10-18).

1. A 300-man field battle to the finish: victory, loot, prisoners, XP, and a player order given.
2. A `play:economy` soak: three waited days, one buy, one sell, one craft; assert that gold, prices and stock moved.
3. The realm loop: an offer, a vote, joining an army, town management, forced with test hooks (time scale makes them rare).
4. Sieges: `siegecampaign` on two towns through walls, hall, town's fate and a second assault.
5. Hideouts, raids, alleys, prison break, quest scenes, street fights (the last run failed 4 of 14 checks).
6. One complete vanilla quest of each kind.
7. The season switch, which has never run.

The words that do this are under "Proof tests" below.

### Phase 3: field battles (about 2-3 weeks)

The largest felt gap. Design in `parity_audit/battles.md` section 3.

- **Enemy formations, general and tactics (L).** Enemies fight as individuals today, and 12 looters stood idle at 20 m
  for 40 s in one logged run. Copy NavalFight.InstallTeamAI / SiegeAssault.Begin. Traps: teams have fixed sides, the field
  has no flee positions, reserves must stay out of formations until woken, and path-searching behaviours are suspects on
  a 3.5 M-face navmesh. Measure 1,000 v 1,000 on and off first.
- Deployment and order of battle (M); the stand-off can become the deployment window.
- Battle HUD and results: troop bar, formation markers, kill feed, scoreboard, end panel (M).
- Prove and finish the order bar; target enemy formations; a real retreat order (S-M).
- Morale, routing and army-level retreat (S-M); lords and companions as captains (M); auto-resolve and surrender (S).

**Status 2026-11-01:** all of it built, each behind its own switch, default off, **none run**: `enemy_formations`, `fight_close_in`, `battle_deployment`, `battle_hud`,
`battle_orders`, `battle_morale`, `battle_captains`, `battle_choices`. Test words and launch lines: `parity_audit/battles.md` section 7. Left out on purpose: native's order-of-battle panel (the same section).

### Phase 4: sieges (about 1-2 weeks)

The least reliable system: walls taken in 3 of 6 runs on 10-19, ladders trickle, the second assault crashed when last
seen, the town's-fate menus never seen end to end. Then siege deployment, and visible, joinable AI sieges (M-L).

### Phase 5: realm and people (about 1 week)

Votes and offers arriving in time rather than behind U + click (S-M); death and heirs handled (M; old age or execution
can freeze the campaign today); workshops with workers (M); entering settlements while in an army (M); retirement (M);
tracking skill (M); campaign difficulty options (S).

**Status 2026-11-01:** parked by the user's plan change (stage 1 first). Built, each behind its own switch, default off, **none run**: `realm_tidings`, `death_fixes`, `workshop_workers`, `army_visits`, `retirement_place`, `party_tracks`, `campaign_options_menu`. Test words: `play:tidings`, `deathheir`, `deathjudged`, `deathcaptor`, `deathgameover`, `workers`, `armyvisit`, `retire`, `retireend`, `tracks`, `campaignoptions` (`Gameplay/Tests/AutoTestRealmPeople.cs`).

The freeze: family_popups (10-31) ended the invisible pop-up's clock lock. What's left, from reading the code: dying inside a settlement's area, SettlementPresence walks the dying hero in again under the heir's list; after the hand-over that visit's menu shows over the world with time held, and its Leave throws (no settlement holds the new main party). `death_fixes` stops it.

### Phase 6: War Sails (about 3 weeks)

**Sailing is off in the build the user plays.** `NavalWorld.Enabled` needs `naval_world.txt` in the module folder, and
it isn't there; `-Naval` only selects the map. Only the harbourmaster and port menus run. About 14 systems were written
without ever running, and the last sea battle and embark runs (10-21) failed.

1. Open the gate in a test first, fix first-contact bugs, and only then open it for the user. Until then "set sail"
   likely strands the party at sea with no ship (read from the code).
2. Fleet screen at sea, wave sounds, raft state when the last ship sinks, port workers (S each). Built behind the gate 2026-11-01, not run; the test words and first-contact list are in `parity_audit/naval.md` section 7.
3. The DLC's order UI, ship markers and capture view (M).
4. Other ships visible and following, more crew (M); sea autopilot (M); AI ships that avoid the coast (M-L).
5. Sea wrecks, regional wind, decks awash in swell.

### Total

About 9-11 weeks one after the other, less with lanes in parallel. Phases 1 and 2 give the most per day: after them the
game is playable and honest about what works.

The storyline, tutorial and War Sails storyline stay out, as decided (sandbox only). War Sails' story is story-mode-only
in vanilla too.

## Proof tests

Phase 2 as test words (`Gameplay/Tests/AutoTestProof.cs`, `AutoTestProofIssues.cs`, the `proof` flag of `siegecampaign`). A row
flips to PROVEN only when a retained run of its word passes, by whoever reads that run. **None of these has been run yet, and
no row has been flipped.** Written against the v1.5.5 decompile; expect first-contact bugs in the tests as well as in the game.

Every check is one log line, in `autotest_result.txt` and `cwe_log.txt` (`autotest: `): `ok` or `FAIL`, then `PASS <word>` or `FAIL
<word>`, `ALL PASS` or `SOME FAILED`, `AUTOTEST DONE`. Runner: `tools/run_autotest.ps1 -Mode "<line>" -TimeoutSeconds 1000`, against
a module copy built from the branch. `realpace` holds pacing on for a whole play run now (AutoTestPlay's constructor used to turn it off).

| Batch | Launch line (after `livingnew town_EN1 1`, unless shown) | Reads | Audit rows it can flip |
|---|---|---|---|
| A | `play:heartbeat,proofbattle realpace` | `HEARTBEAT` lines; hard checks on the order, the end, loot, prisoners, XP, renown | campaign E1, L1; battles F5, F28, and "a player battle to the end" |
| B | `play:proofeconomy,proofstreets realpace` | gold, prices and stock moved over 3 waited days; buy, sell, forge, refine; alley and prison break by menus | campaign E10 (town market), E25, E26, Q16, Q17; settlements R12, R25; battles T4 |
| C | `play:proofrealm realpace` | offer, vote, army, keep-door management | campaign R3, R6, R18, R26, E20, P29; settlements R24, R51, R63, R64 |
| D1 | `livingnew town_EN1 1 siegecampaign proof hall att300 garrison80 militia30 secs420 realpace` | `PROOF siege town_EN1: ...` | campaign R10; battles S1, S11, S17, and phase 4's second assault |
| D2 | the same with `town_V1` | `PROOF siege town_V1: ...` | the same, a second town |
| E1 | `play:hideout,hideoutboss realpace` (existing) | checks as they are | battles H4, campaign Q27 |
| E2 | `play:raid realpace` (existing) | checks as they are | campaign E23, E24; battles S21, S22; settlements R35, R36, R37 |
| E3 | `play:questscenes,townfight realpace` (existing) | checks as they are | campaign Q10, Q11, Q30; battles T4 |
| F1 | `livingnew town_ES7 1 play:sail_embark realpace`, module copy, `-RunFiles sail_gate.txt=1` | buy, board, leave port, under sail at the real wind | naval rows 3, 6, 9, 10, 11 |
| F2 | the same with `play:sail_cross` | another port, docked, party whole, food | naval rows 16, 43 |
| F3 | the same with `play:sail_fight` | engage, boarding, sinking, loot | naval rows 25-27, 32, 33 |
| F4 | the same with `play:sail_saveload,sail_raft` | save and load at sea; the last ship lost | naval row 21 |
| F1 | `play:issuesgoods realpace` | `ISSUE <class> [<kind>] accept talk\|hook: quest Success` | campaign Q5's main path, and the table below |
| F2 | `play:issuestravel,issuesscene realpace` | as F1; `NOHOOK` lines are reasons, not failures | the table below; campaign Q6, Q11 (decree, Spy Party) |
| F3 | `play:issuesfight realpace` | as F1 | the table below |
| F4 | `play:issuesrealm realpace` | as F1 | the table below |
| F5 | `play:issuesalt realpace` | `ISSUE <class> [alternative] ...: SentTroopsFinishedQuest` or `...FailedQuest` | campaign Q5 |
| G | `play:proofbridges realpace` | `ISSUE <class> [bridge]: quest Success` | campaign Q12, Q13; appendix rows Revenue Farming, Garrison Troops, Offload Stolen Goods |
| H | `play:questlines realpace` | `LINE <id> ...` | campaign Q15 |

The season switch (phase 2's item 7) has its own word already (`pair season=N`); it isn't repeated here.

### Issue types: which word completes which

Commonest first within each frequency (the types' own `GetFrequency`). "Hook" is what the test does for the player; the end is always the
quest's own talk, map event or listener, unless the row says otherwise. Every type with an alternative solution is also in `issuesalt`.

| Issue | Frequency | Word | The hook, and how it ends |
|---|---|---|---|
| ArmyNeedsSupplies | very common | issuesrealm | an army made for a lord, goods given; his talk |
| EscortMerchantCaravan | very common | none | **No hook**, below; alternative only |
| GangLeaderNeedsRecruits | very common | issuesgoods | looters given; talk and native's party screen |
| GangLeaderNeedsSpecialWeapons | very common | issuesgoods | the crafting orders reported done by event; talk. The forge is `proofeconomy`'s |
| HeadmanNeedsToDeliverAHerd | very common | issuestravel | none; talk to the target |
| HeadmanVillageNeedsDraughtAnimals | very common | issuesgoods | animals given; talk |
| LandLordNeedsManualLaborers | very common | issuesgoods | prisoners given; talk and party screen |
| LandLordTheArtOfTheTrade | very common | issuesgoods | none; a real sale on the trade screen, then the talk |
| LandlordTrainingForRetainers | very common | issuestravel | the borrowed men made trained; the quest's check and its pop-up |
| LordNeedsHorses | very common | issuesgoods | mounts given; talk |
| MerchantNeedsHelpWithOutlaws | very common | issuesfight | bandits brought and counted valid, struck down; the destroyed-party event |
| NearbyBanditBase | very common | issuesfight | the camp filled and raided, its men struck down; native's hideout event |
| RaidAnEnemyTerritory | very common | issuesrealm | three raids counted by reflection; talk. The raid is `raid`'s |
| RevenueFarming | very common | proofbridges | none; headman, native's wait and event menus, keep door |
| ScoutEnemyGarrisons | very common | issuesrealm | one scouted for real, two set done; the quest's hour |
| TheConquestOfSettlement | very common | issuesrealm | the quest's siege listener called; a real one is `siegecampaign`'s |
| VillageNeedsTools | very common | issuesgoods | tools given; talk |
| ArtisanCantSellProducts | common | issuestravel | none; talk to the target |
| ArtisanOverpricedGoods | common | issuesgoods, issuesscene | goods given; talk. Also the decree, on a town given to the player |
| CapturedByBountyHunters | common | issuesfight | the camp raided |
| CaravanAmbush | common | issuesfight | the ambushers brought and struck down |
| ExtortionByDeserters | common | issuesfight | the deserters spawned, brought and struck down |
| GangLeaderNeedsToOffloadStolenGoods | common | proofbridges | camp walked into; the boss's talk, then the merchant's |
| GangLeaderNeedsWeapons | common | issuesgoods | weapons given inside the town; talk. The gate is `questscenes`' |
| HeadmanNeedsGrain | common | issuesgoods | grain given; talk |
| LadysKnightOut | common | none | **No hook**, below |
| LandlordNeedsAccessToVillageCommons | common | issuesfight | the rival herders spawned, brought and struck down |
| LordNeedsGarrisonTroops | common | proofbridges | troops given; keep door, the commander's talk |
| LordsNeedsTutor | common | issuestravel | the pupil's skills raised, the end flag set; his closing talk |
| MerchantArmyOfPoachers | common | issuesfight | the poachers brought and struck down, not by its night menu |
| RivalGangMovingIn | common | none | **No hook**, below; alternative only |
| RuralNotableInnAndOut | common | issuestravel | the host's talk out of doors, paying the 1000 |
| BettingFraud | rare | none | **No hook**, below |
| FamilyFeud | rare | none | **No hook**, below; alternative only |
| LandLordCompanyOfTrouble | rare | issuesfight | the company brought and struck down |
| LesserNobleRevolt | rare | issuesfight | the band spawned, brought and struck down |
| LordWantsRivalCaptured | rare | issuesrealm | the rival made the party's prisoner; talk |
| NotableWantsDaughterFound | rare | none | **No hook**, below; alternative only |
| ProdigalSon | rare | none | **No hook**, below; alternative only |
| SmugglersIssue | rare | issuesfight | the smugglers brought and struck down |
| SnareTheWealthy | rare | none | **No hook**, below; alternative only |
| TheSpyParty | rare | issuesscene | the clues set known; suspects, the spy's talk, the duel conceded |
| VillageNeedsCraftingMaterials | rare | issuesgoods | materials given; talk |

**What a hook can't honestly complete, and why:**
- **EscortMerchantCaravan:** the caravan has to walk town to town with the player in sight for days, which is hours at real pace. Moving it by hook proves only vanilla's counter.
- **LadysKnightOut, BettingFraud:** they end on real tournament rounds (one, and five thrown on command). Firing the event runs only vanilla's listener, and five tournaments don't fit a batch. `tournament` proves one tournament.
- **FamilyFeud, NotableWantsDaughterFound, ProdigalSon, SnareTheWealthy, RivalGangMovingIn:** scenes of agents walking, multi-person talks, a persuasion's dice or a house interior. A hook would skip the part that can break. `questscenes` proves the machinery under them, not these quests; a player's playtest or a later driver has to prove them.

Other limits, so nobody reads more into a pass than is there: a hook's goods skip the buying; RaidAnEnemyTerritory, TheConquestOfSettlement and LandlordTrainingForRetainers prove the quest's end, not the deed; the forced issue skips how often it would appear in play.

## Decisions for the user

1. **Lift the feature freeze** for phases 1-3? The looks-first freeze of 2026-10-26 still stands.
2. **Pursuit.** AI parties walk 1.4-2.1 m/s and you ride at 10+, so nothing catches a rider who doesn't stop. Danger comes
   only from ambushes. Open since 10-14.
3. **Dying.** You can't die in a fight (softened, undocumented). Keep, or add native's option?
4. **Long journeys.** No time skip while travelling, by decision. Keep, with ride-to-waypoint as the relief?

## Cheap additions beyond parity

Each reuses code the auditors read. S under a day, M days.

| Addition | Reuses | Size |
|---|---|---|
| Weather, mud and night affect all fighters (rain dulls bows, mud slows both sides) | BattleFatigue stat hook, WeatherEffects.Mud | S |
| Battle chronicle: who fell and the field's name in the news page and letters | Battle-end listeners, NewsPage, BattleSites | S |
| Ask a "reeve" about any town's prosperity, food, security and garrison | Household.Report, AskDialogue | S |
| Council lines that open the kingdom screen on a war or policy | NativeCalls.OpenKingdom | S |
| Notice boards that also list castle and lord issues | NoticeBoards | S |
| Steward's daily note on workshop income | Household dialogue, ClanFinanceModel | S |
| Political map: owner colours, sieges, raids and seen parties on M | `map_style=1` exists, off | S-M |
| Champion duel decides a sally-out, raid or stand-off | StandAllBut, EndPlayerFightNow, Parley duel | S-M |
| Banner bearers for every enemy formation (after phase 3) | PartyPresence.CoverBanners | S-M |
| Ride-to-waypoint along the roads, hands free at normal pace | Map waypoint pin, CaptivityPresence's agent driving, RoadNetwork | M |
| Scouting shows a nearby party's last day of tracks | WorldMapView's seen record, Places trails | M |
| Caravans and lords visibly arriving and unloading at gates | PartyPresence | M |
| More orders by letter to clan parties (guard, raid, wait) | Couriers | M |
| Real engines and visible bombardment in your siege camp | SiegeLayer, WallBreaches.WallTarget | M |
| Blacksmithing mini-game (user's idea): heat, hammer, quench, grind; performance sets quality | Native anvil animations, vanilla crafting; not cheap: about 2 weeks | L |
| Politics in person: feasts, lobbying, councils, ceremonies | Unmerged branch `claude/intelligent-fermat-qji33e`, 664dff74: 4,959 lines, written uncompiled on 10-15 | M review, L integrate |

## What was checked

- Auditors worked from the code; each detailed file separates verified from inferred.
- The coordinator personally confirmed the sailing gate (NavalWorld.cs:38, the file absent, zero `naval:` log lines) and
  that only the player's team gets formations (OpenWorldBattles.cs:1117, TeamAI only under Naval and Sieges).
- Save and combat XP were each found independently by two auditors; the rest of the rows weren't independently checked.
- Effort figures are estimates. Performance of enemy formation AI at scale has no measurement yet.
