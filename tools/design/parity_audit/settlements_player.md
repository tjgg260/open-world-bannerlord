# Settlements, roads and screens: what the player does, against vanilla (audit, 2026-10-31)

Scope: towns, castles, villages, the road, every screen. Read-only audit of `C:\Users\tjgg2\Openworldbannerlord` (main working tree), the v1.5.5 + War Sails install, and the retained run logs. Nothing was run, edited or committed.

## Bottom line (blunt)

- The architecture is sound and unusually complete: the native campaign and its menus run inside the mission, the hub menus (town, castle, village) stay unseen while you walk, and each vanilla button has a physical or overlay replacement. No vanilla town/castle/village button is left without an owner except the 10 listed under MISSING (quest steps that live only in hidden menus).
- The evidence is old. Of 40 main-table rows marked PROVEN, only 9 rest on something I could open (the 2026-10-24 retained runs and the user's logged playtests). The other 31 cite runs of 2026-10-19..21 on the integration branch; those run folders are gone (`%TEMP%\cwe_runs` starts at 2026-10-24 13:51). 597 commits have touched `src/` since 2026-10-21 18:00.
- Three large switches went on at 2026-10-24 23:49 (`4d41905f`: phase4_fixes, phase4_build, vc6_realm) and `quest_scenes` a little before, all after the user's last playtest and with no test run since. Everything the clan, kingdom, army, notice, town-management and gate code does is therefore BUILT-UNPROVEN, not proven. The live module log of the evening runs of 2026-10-27 (565-key profile, 21:26 to 21:41) shows "World ready: 155 world systems running, nothing stopped": the systems load; it says nothing about behaviour.
- The user's logged playtests (`playtest_logs/`, 2026-10-24) were visual: 15 settlement entries (Epicrotea 12, Seonon 2, Stathymos 1), 13 exits, no interior entered. No logged user session has traded, recruited, fought a raid, rested, been captured or used a clan/kingdom screen in the current build.
- Real gaps a player meets every session: no manual save or load, no gamepad access to the mod's own keys (rest, map, scouts, notices), no campaign status strip, no quest tracker. See "Ranked gaps".

## Method and evidence tags

1. Vanilla list built from the game: ilspycmd over `TaleWorlds.CampaignSystem.dll`, `SandBox.dll`, `NavalDLC.dll`, `StoryMode.dll` (v1.5.5). 170 game menus (185 AddGameMenu calls) and 373 literal options extracted with a script, plus 5 options whose text is built at run time found by grep: 378 options in total (the 2026-10-19 audit counted 185 menus and 394 options; my regex misses a few dynamically named ones). Every one is judged in Appendix A.
2. For each, the mod's route was read in code (`CalradiaWorldEngine/src`), the shipping switch checked in `CalradiaWorldEngine/battle_settings.shipping.txt` (569 keys today, 565 in the last logged run; the live `Modules\CalradiaWorldEngineattle_settings.txt` differs from it only in rock_pilot, ground_plates, flora_tree_radius and flora_tree_budget: none gameplay; only one Gameplay-touching commit, a lighting one, landed after the last logged run), and test evidence looked for.
3. Evidence tags: **V** = verified by me this session (code read, decompile read, or a retained log opened); **C** = cited from `GAMEPLAY_PLAN.md` ("GP:line") or a commit message, the run folder no longer exists, so not re-verifiable; **I** = inferred.
4. Retained runs (verified): `%TEMP%\cwe_runs\20261024_*` (play:tavern, brawl, jobs, discover, crime/recognition/townfight, roadside, incidents, wildlife, fishing, people:behaviours/outdoors/indoors) and `playtest_logs/playtest_20261024_*`. Their only FAILs: roadside (first try; passed on rerun), brawl (first try), people:behaviours (two tries), townfight (R31).

## Counts

Main table (92 rows, one per player action): PROVEN 40, BUILT-UNPROVEN 27, NATIVE-RUNS 4, UI-ONLY 2, PARTIAL 8, MISSING 6, BROKEN 2, OFF 3.

All 378 vanilla menu options (Appendix A): PROVEN 69, BUILT-UNPROVEN 181, NATIVE-RUNS 57, UI-ONLY 8, PARTIAL 9, MISSING 10, n/a 44. ("n/a" = developer cheats and story-mode-only menus, not in a sandbox game. 13 of the PROVEN options are just walking in or out for Leave/Back buttons.)

## Main table

Effort: S under a day, M days, L a week or more. "GP" = `GAMEPLAY_PLAN.md`.

### 1. Getting in and out of towns, castles and villages

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R01 | Enter a town, castle or village | The party reaches it; native visit; hub menu town/castle/village | Walk into its area: SettlementPresence starts the native visit (StartSettlementEncounter) with the hub menu kept hidden; time keeps running | PROVEN | V: playtest_logs/playtest_20261024_1402_cwe_log.txt (6 enter/leave pairs, 14:06:06 "entered Epicrotea on foot ... menu town (unseen)"); playtest_20261024_1610_ (village Stathymos 16:24:00); SettlementPresence.cs:201. C: play:settlement (A), GP:116 | Refused silently while the settlement is under siege, a raided village, or you are in an army or captive (SettlementPresence.cs:162): an army member can never walk into a town | S |
| R02 | Leave ("Leave") | Hub menu leave option | Walk out beyond the area x1.25; the hub menu's own leave option runs (SettlementPresence.Leave) | PROVEN | V: same logs (14:06:28 "left Epicrotea on foot -- encounter closed, menu none") | none | - |
| R03 | Castle gate: request entry, pay the bribe | castle_outside > castle_guard "Request entry" > castle_enter_bribe pay/back | Walking up is the request (GateRequest): granted if the keep would admit you, else an inquiry "Pay the N denar bribe / Leave"; auto-pay only when castle_bribe_auto=1 | UI-ONLY | V: SettlementPresence.cs:253-300; BattleSettings.cs:564 (castle_bribe_auto defaults to 1 only under test). No test asserts GateRequests or GateBribes (grep) | A pop-up where the hall guards use dialogue (R06); acceptable, but never run by a human | S |
| R04 | Closed or hostile fortification: approach the gates, scout the keep, besiege, request a meeting, leave | town_outside / castle_outside / town_guard / castle_guard / request_meeting* | Within 60 m of the gate of a fortification of a faction at war, the use key "Approach the gates" starts the native encounter; the native outside menus show over the world (RealmBridges) | BUILT-UNPROVEN | V: RealmBridges.cs:54-110; vc6_realm default 1 since 4d41905f (2026-10-24 23:49, after the last user playtest). C: play:realm census only (GP:138 "pending (B)") | Only for realms at war (Near(): IsAtWarWith). A gate closed for crime or rebellion at peace gives no menu: Enter() refuses and ends the visit silently. The siege itself is the siege lane's | S |
| R05 | Disguise and sneak in | town_disguise_yourself > "Set up contact" / "quick sneak N%" / "take a walk disguised"; sneak caught/succeeded menus | Replaced by Society/Law: a refused gate lets you through if you wear no war gear and the native DisguiseDetectionModel roll passes; seen through = +10 crime and an arrest; disguise ends 600 m out | PARTIAL | V: retained run 20261024_204359 (play:recognition PASS: refused at the gate, disguised pass chance 100% through, 600 m out disguise over, seen through crime 0->10); Law.cs:1-40 | No contact set-up, no quick-sneak percentage, no "walk around disguised" choice (the vanilla menus are bypassed); rules differ from vanilla by design | M |
| R06 | Guards at the lord's hall and dungeon door: bribe | town_keep_bribe / castle bribe menus | Two guards bar the doorway; walking into them starts the guard's native talk, the bribe is a dialogue answer (DoorGuardTalk, 17 lines); rules are native SettlementAccessModel (InteriorAccess) | BUILT-UNPROVEN | V: InteriorAccess.cs:16-31; DoorGuardTalk.cs header (written after the user's 2026-10-21 "the bribe should be a dialogue"). C: interiors 24/24 doors entered (GP:98, F) but with access granted | No recorded run with a barred door since the dialogue was written (inferred from git history) | S |
| R07 | A besieged or raided settlement | join the defence, break in, sally out (siege menus) | Visit refused while under siege; the siege lane builds sally-out and defence from inside (siege_sally_in_place=1, siege_defend_from_inside=1) | PARTIAL | V: SettlementPresence.cs:162; shipping switches. C: GP:177-178 "missing" (10-19) | Other auditor's lane; listed so it is not lost | L |

### 2. Rooms, people and services inside towns and castles

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R08 | Lord's hall / keep; talk to the ruler, lords, notables | town_keep > lord's hall mission | Seamless interior doors (portal pockets above the town); native cast; "Talk" prompt (TalkHandler) | PROVEN | V: retained 20261024_212511 and _201131 (people:indoors PASS: every room entered through its door). C: interiors 24/24 (F), people:lord (P1) GP:117 | Live-view doorway crashes the engine (portal.txt live_view off); doorways show stills (cosmetic) | S |
| R09 | Dungeon: enter, talk to prisoners | town_prison / castle_prison | Dungeon door; native prisoners in the pocket; Talk | PROVEN | V: indoors PASS 20261024_212511 (prison room). C: people:prison (P1) GP:118 | none | - |
| R10 | Keep: manage garrison, donate troops, open stash | town_keep / castle options | Use key at the lord's hall door opens a multi-select pop-up with the native options; each opens the native party/inventory screen (RealmBridges.KeepOptions) | UI-ONLY | V: RealmBridges.cs:133-190. C: play:realm keep census 35/35 opens each screen and asserts PartyState/InventoryState (20261021_000724; AutoTestRealm.cs:97-112; GP:120) | Acceptable (a screen in vanilla too). Conditions are re-implemented, not native's: "donate prisoners" is also offered in your own fief, no dungeon-limit tooltip. Only the census used it, nobody played it | S |
| R11 | Prisoners: donate to / manage in the dungeon | town_keep_dungeon / castle_dungeon options | Dungeon guard's talk lines (PrisonTalk) and the keep pop-up open native OpenScreenAsDonatePrisoners / AsManagePrisoners | PROVEN | V: PrisonTalk.cs:48-51. C: GP:120 (census 20261021_000724) | none known | - |
| R12 | Stage a prison break | town_prison_break > start_prison_break > mission > result menus | Dungeon guard's option runs the native option (NativeMenuAction.Run) and the break is fought in the dungeon pocket (WorldPrisonBreak) | BUILT-UNPROVEN | V: WorldPrisonBreak.cs:676-679; quest_scenes=1 in the profile (battle_settings.shipping.txt:692; first added in 7002ef5c, 2026-10-24 21:59). C: GP:119 "pending (B)"; run B went void when a quest mission replaced the world (fixed 919db1b) and was not re-run | Never seen working in a clean run | S |
| R13 | Tavern: keeper, rumours, hire companions, hire mercenaries | town_backstreet > tavern mission; recruit_mercenaries | Tavern door; native cast (keeper, wanderers, mercenaries); native lines | PROVEN | V: play:tavern PASS 20261024_194607. C: people:tavern (GP:123), people:companion 20261021_141742, people:mercenary 20261021_114800 (GP:124) | none known | - |
| R14 | Board games and gambling | host > MissionBoardGameLogic | Board-game pocket with host and gambler chairs; native logic and view added to the world | PROVEN | V: 20261024_194607: "a game of Tablut started with Game Host", "the host forfeits: Win" (GP:125 "missing" predates it) | none known | - |
| R15 | Arena: practice fight | town_arena > mno_enter_practice_fight | Arena master's line; ArenaPractice controller in the arena pocket (ArenaPatches) | BUILT-UNPROVEN | C: GP:121 "fixed (Towns, cd7d690), re-run pending (B)"; the T runs predate the fix. V: ArenaPatches.cs | No passing run since the arena master was restored | S |
| R16 | Arena: join the tournament, bet | join_tournament > menu_town_tournament_join | Arena master's line; PocketTournament runs native TournamentBehavior (brackets, bets, prize) in the arena pocket | BUILT-UNPROVEN | C: GP:121; commit 292c3e73 smoke fixes (10-19). V: PocketTournament.cs:1-60 | As R15 | S |
| R17 | Arena: watch the tournament, leaderboard | mno_tournament_event_watch / mno_see_tournament_leaderboard | Arena master's lines (ArenaTalk): native watch with the player a spectator; leaderboard as his answer | PROVEN | V: ArenaTalk.cs:37-60. C: play:arenawatch 20261021_051953 (GP:122) | none known | - |
| R18 | Recruit troops from notables | town/village recruit_volunteers popup | Notable's dialogue gets a "recruit" line; at its end the native recruitment popup opens over the world | PROVEN | V: Recruitment.cs:24-145. C: people:recruit (P1, GP:129) | Village version: see R34 | - |
| R19 | Trade (market) | town trade option: whole market | Category merchants of the native cast open the native trade screen (TradersCampaignBehavior) | PROVEN | C: people:trade passed in P1; failed in E because an alley thug spoke first, fixed 0d27c6ca; no confirming run named (GP:128 still says broken) | Stale table row; re-confirm | S |
| R20 | Smithy: craft, smelt, refine | town_smithy | Blacksmith's line opens the native crafting screen | PROVEN | C: "smith pass" in run 20261020_193730 (merge 384c10c7); GP:127 still says broken (stale) | none known | - |
| R21 | Ransom prisoners | town_backstreet sell_all / sell_some | Ransom broker NPC; native broker talk and screen | PROVEN | C: people:ransom 20261021_151608 (GP:126) | none known | - |
| R22 | Workshops: buy from the owner | notable conversation | Owner notable's native line | PROVEN | C: people:workshop 20261021_151608 (GP:130) | none known | - |
| R23 | Workshops: own, foreman, warehouse | manage_warehouse option; shop workers | Foreman in town by day (Properties); warehouse by his line | BUILT-UNPROVEN | C: GP:130 "re-run pending / untested". V: PropertiesBehavior.cs header | Warehouse never exercised | S |
| R24 | Manage town or castle (projects, governor, taxes) | manage_production > MenuTownManagementView | Governor/steward line (KingdomCourt) shows the hidden visit menu and opens the native overlay (TownManagement) | BUILT-UNPROVEN | V: TownManagement.cs:1-86 ("not yet smoke-tested"); phase4_build on since 4d41905f. C: GP:134 pending (D) | Only reachable through the governor line in a fief of yours | S |
| R25 | Alleys: go to alley, manage troops, confront rival, abandon | manage_alley and children | At an alley, a prompt runs the native option (NativeMenuAction.Run); fights in place (WorldAlleys) | BUILT-UNPROVEN | V: WorldAlleys.cs:319-322. C: GP:131 "pending (B)", void run | Never seen in a clean run | S |
| R26 | Port: fleet, shipyard, repair, trade, set sail | port_menu | Harbourmaster at the quay opens War Sails' port menu (Naval/Harbour) | BUILT-UNPROVEN | C: play:port 20261021_094951 (GP:188). V: quays moved afterwards (d5ee637d, 10-24) | Naval lane's; shipyard screen "to confirm" per GP:188 | S |
| R27 | Wait here for some time (town, castle, village) | town_wait / village_wait; wait menu | T key: CampRest switches to native town_wait_menus / village_wait_menus; time skips at the wait's speed | PROVEN | V: CampRest.cs:81-110. C: play:waits 20261021_074217 (GP:132-133, 145) | Keyboard only (R94) | - |
| R28 | Return to army | town_return_to_army / castle_ / village_ | ArmyMembership (phase4) | BUILT-UNPROVEN | V: ArmyMembership.cs. C: GP:158 pending (D) | An army member cannot walk into a settlement at all (R01) | M |
| R29 | Quest and issue steps that live only in the hidden hub menus: Revenue Farming ("Hand over the revenue" in town/castle, "Collect revenue" in village), Lord Needs Garrison Troops ("Talk to the garrison commander"), Gang Leader Needs to Offload Stolen Goods ("talk_to_boss" in the hideout menu) | Menu buttons flagged as quest options on town, town_guard, castle_guard, village, hideout_place | Nothing exposes them: SettlementPresence keeps the hub menu unseen, the mod calls only the options it knows by id (NativeMenuAction callers: alley, prison break, ferry) | MISSING | V: decompile (RevenueFarmingIssueBehavior.cs:860-862, LordNeedsGarrisonTroopsIssueQuestBehavior.cs:676-678, GangLeaderNeedsToOffload...cs:601); grep of src for revenue, garrison_commander, talk_to_boss: no reference; OpenWorldMenus.cs:139 hides the menu | These issues can be accepted from a notable and then cannot be finished (inferred from the missing bridge; not seen in game) | S each; M for a generic bridge |
| R30 | Crime: witnesses, guards, arrest, fines, judgement | town_caught_by_guards / town_inside_criminal / surrender menus | Society/Law: witnessed crime, a guard walks up and speaks (pay / yield / resist), native judgement menu, contraband, bounty hunters | PROVEN | V: retained 20261024_204359 (crime PASS: arrest options pay/yield/resist, fine paid, contraband confiscated, bounty 2100 and hunters; the townfight step of the same run reached the native judgement menu town_inside_criminal and its six options) | none known | - |
| R31 | Street fights: townsfolk flee, guards intervene | native town mission guard AI | Law + town fights in the world | BROKEN | V: retained 20261024_204359 (townfight FAIL: "he runs (0 fled)", "a guard comes to arrest the player ()", "crime with Battania 2 -> 4", "the crime stays"); not re-run | Witnesses do not flee and guards do not arrest in the street (as of 10-24 20:43) | M |
| R32 | Take, do and hand in issues and quests; notice board | notable conversation; quests screen | Notables' native lines; written notice board at the gate (alive_jobs); quest scroll J | PROVEN | V: play:jobs PASS 20261024_155146 (courier, bandit clearing, gate duty, notice taken and pinned). C: people:quest 20261020_013503 (GP:197) | Steps that sit in hidden menus: R29 | - |

### 3. Villages

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R34 | Recruit troops in a village | village recruit_volunteers | Notable's line + native popup (the town version is proven) | BUILT-UNPROVEN | C: GP:143 "pending (B)" | Village notable path not run | S |
| R35 | Buy products | village trade | Unarmed, "Buy products" on a passer-by opens the native trade screen on the village's goods (VillageHandler) | BUILT-UNPROVEN | V: RaidHandlers.cs:27-60. C: GP:143 pending (B) | Only on townsfolk the mod spawns (IsPasserBy), not on a named seller | S |
| R36 | Hostile action: raid, force volunteers, force supplies | village hostile_action > village_hostile_action > raid menus | Weapon drawn at any villager: "Threaten the village" runs the native option; the raid is walked (RaidPresence), volunteers fall in behind you | BUILT-UNPROVEN | V: RaidHandlers.cs:27-60; RaidPresence.cs:151. C: GP:144 pending (B); play:raid fixes 10-21 (1b7fb85b, 3e162d8a) show it ran but no pass is recorded | Any drawn weapon on any villager offers the threat (easy to trigger by accident, inferred) | S |
| R37 | Defend a village from raiders | encounter join_encounter | Prompt on a raider (DefendHandler) joins on the village's side | BUILT-UNPROVEN | V: RaidHandlers.cs:82-101. C: GP:154 says "already worked" | No recorded pass | S |
| R38 | Wait in a village | village_wait | T key (R27) | PROVEN | C: play:waits 20261021_074217 | none | - |
| R39 | Ferry between villages | village ferry_target | Ferry.cs runs the native option from the ferry man (NativeMenuAction.Run) | BUILT-UNPROVEN | V: Ferry.cs:212, 371. C: GP:146 "missing" (10-19), built since (naval_ferry=1) | Naval lane's | S |

### 4. Meeting parties on the road (map encounters)

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R41 | A hostile party engages you: talk, then fight | encounter menu, map conversation, battle mission | Native map conversation with the leader spawned in front of you, then the fight in place (OpenWorldBattles), native aftermath | PROVEN | C: play:aftermath, play:simulation (A, GP:151). User playtest 2026-10-16 round 1 (looter talk then fight; controls were lost afterwards, fixed, GP:2286) | none known | - |
| R42 | Attack / send troops (simulate) | encounter attack / str_order_attack | Fight in place; "Send troops" runs native BattleSimulation with the scoreboard over the world (SimulationView) | PROVEN | C: play:simulation (A, GP:155) | none known | - |
| R43 | Surrender | encounter surrender | Native lord meeting line "Don't attack! We surrender." | PROVEN | C: play:surrender 20261021_000724 (GP:156) | The encounter-menu surrender only for a beaten side (knocked down) | - |
| R44 | Leave soldiers behind ("Try to get away") / flee | encounter leave_soldiers_behind; escaping a battle | Ride clear of every enemy for 8 s (160 m) while your men fight: native acceptance, losses and baggage (LeaveBehind) | PROVEN | V: OpenWorldBattles.cs:40-41; LeaveBehind.cs:22. C: play:getaway 20261021_094951 (GP:157) | none known | - |
| R45 | Talk to a lord or party leader in the field | encounter_meeting / talk | TalkHandler on a lord walking with his party; map conversations in front of you | PROVEN | C: play:talk, play:interact (A, GP:193) | none known | - |
| R46 | Meet or attack a party at will | ride into it | "Hail" / "Confront" at one of its men, a blow at a hostile one (PartyHail) | PROVEN | V: PartyHail.cs:59. C: play:hail 20261021_074217 (GP:153) | Only parties inside the shown radius (350 m full size, party_full_radius) can be met | - |
| R47 | Join another party's battle | join_encounter | "Join the battle" at a fighter (JoinBattleHandler) | PROVEN | C: play:hail 20261021_074217 (GP:154) | none known | - |
| R48 | Trade with a caravan | caravan leader conversation "I'm interested in trading" > OpenTradeWithCaravanOrAlleyParty | Hail the caravan (R46) and use the native line | BUILT-UNPROVEN | V: decompile CaravansCampaignBehavior.cs:1498, 2011; PartyHail.cs. No test names it | Only if the caravan has a hero leader (native condition) | S |
| R49 | Bandits' demands, pay to pass, ask the way | map conversations | The native conversation, unchanged | NATIVE-RUNS | I: the conversation view is proven (R41, R45); individual lines are not | none known | - |
| R50 | After a won fight: prisoners, loot, captured lords, release | encounter aftermath menus and screens | Native aftermath over the world; optional physical purses and kit (loot_purses, loot_own_fallen) | PROVEN | C: play:aftermath, simulation (A, GP:151); physical loot "pending (B)" (GP:152) | Purses/kit are newer and unseen | S |
| R51 | Armies: create, call, join, lead, leave, follow | army_encounter, army_wait, G key | Army key G, call line, talk, ArmyMembership, ArmyColumn, overlay (phase4) | BUILT-UNPROVEN | V: KingdomClan/*.cs; phase4_build on since 4d41905f. C: GP:158 pending (D) | In an army you cannot enter a settlement (R01) | M |

### 5. Conversation, persuasion, barter

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R53 | Lord conversations: mercenary contract, vassal oath, leave the kingdom | LordConversationsCampaignBehavior | Native lines in field meetings and the hall | BUILT-UNPROVEN | C: GP:196 pending (D); play:vassal ran 10-17 (58967054) | none known | S (test) |
| R54 | Persuasion mini-game | ConversationManager.StartPersuasion UI | Native persuasion on the proven conversation view; also used by the mod's ask_persuade | BUILT-UNPROVEN | V: AskPersuade.cs header. No run | none known | S (test) |
| R55 | Barter | barter screen | Native, from a lord's "I have a proposal..." | PROVEN | C: play:barter 20261021_051953 (GP:194) | none | - |
| R56 | Courtship and marriage | RomanceCampaignBehavior | Native lines on the world conversation + barter | BUILT-UNPROVEN | C: GP:195 pending (D); AutoTestKingdom "courtship" | none known | S (test) |
| R57 | Extra talk: ask, rumours, bribe/threaten an answer | beyond vanilla | AskDialogue, AskPersuade, GreetNames, BeggarTalk | BUILT-UNPROVEN | V: Knowledge/*.cs; no run found for the ask and persuade lines | Beyond parity | - |

### 6. Screens

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R60 | Inventory I, Party P, Character C | map-bar keys | Native screens over the world (Mission.Is*WindowAccessible, MissionSingleplayerViewHandler) | PROVEN | V: OpenWorldCampaignContext.cs:44-52. C: play:screens, play:keys (10-20/21, GP:199) | Time stops while a screen is open (mission paused), inferred | - |
| R61 | Party screen: upgrade troops, recruit prisoners | party screen | Native screen | PROVEN | C: play:partyscreen 20261021_000724 (GP:200) | none | - |
| R62 | Clan L and Kingdom K screens (view) | map-bar keys | Native | PROVEN | C: play:screens, play:kingdom (A, GP:199) | Actions inside them: R63 | - |
| R63 | Clan and kingdom actions: votes, policies, war/peace proposals, governors, clan parties, companion roles, rename, disband caravan, create kingdom | screens (greyed "disabled while in a mission" in a mission) | KingdomLayer hides CampaignMission.Current for the two checks; decisions the map screen would show are shown by the layer | BUILT-UNPROVEN | V: KingdomLayer.cs header; phase4_fixes/phase4_build/vc6_realm turned on at 4d41905f (2026-10-24 23:49, no testing since). C: GP:204-205 untested / pending | If a fix fails the screens open but the buttons stay greyed (inferred from the audit); the whole mid-game loop depends on it | M (test pass) |
| R64 | Notifications and offers: marriage, mercenary, vassal, army calls, votes (map notification panel) | MapNotificationVM on the map screen | NoticeView on key U (phase4_build); couriers bring offers in person | BUILT-UNPROVEN | V: NoticeView.cs header ("not yet smoke-tested"); live log 2026-10-27 21:41 "World ready: 155 systems, nothing stopped" includes NoticeView | Unseen offers expire; AI marriage offers auto-decline in 2 days (GP audit) | S (test) |
| R65 | Quests J | quests screen | Written scroll (CweQuestScroll) on the same view model; "Follow" toggles tracking | PROVEN | C: play:questscroll, play:keys (J with the scroll, 10-21). V: QuestScrollPatch.cs | none | - |
| R66 | Encyclopedia N | encyclopedia screen | Native screen | PARTIAL | C: play:keyn probe added after "an 11.3 s frame and a ~460 MB burst" on N (fb1a5ccf, 10-21); no commit resolves it | Pressing N may freeze for seconds (not re-measured) | M |
| R67 | World map M and navigation | full live campaign map, click to travel | Hand-drawn traveller sheet (map_style=0): your route, visited places, pins; the precise map (your arrow, parties, tracked quest targets, waypoint) is switched off | PARTIAL | V: WorldMapView.cs:30-50, 623-660; map_style=0 in battle_settings.shipping.txt | No click-to-travel (you walk), no live parties or objectives by default; by design (physical-first) | S (switch) / M |
| R67b | Precise world map: your arrow, settlements by owner, live parties, tracked quest targets, waypoint | the campaign map itself | Built (WorldMapView style 1, fog of war, pins, waypoint) but map_style=0 in the shipping profile | OFF | V: WorldMapView.cs:30-50, 415, 530, 623-660; battle_settings.shipping.txt map_style=0 | Turning it on would also give quest markers (R68) for free; it was described as "not a GPS" by design (PLAYER_README.md:65) | S |
| R67c | Pause the world while the map is open | map is a paused screen | The map is a layer over the running world; map_pause=1 would pause it | OFF | V: battle_settings.shipping.txt map_pause=0; WorldMapView.cs:38 (a hostile within 1 km is announced over it) | By decision (warn, do not pause) | - |
| R67d | War Sails story pop-ups after character creation ("Call of the Oceans", "Troubled Waters") | story pop-ups | Skipped: story_popups=0 (sandbox only, no story mode) | OFF | V: battle_settings.shipping.txt story_popups=0; GP:1104 | By decision | - |
| R68 | Quest tracking: tracker bar, objective markers | MissionGauntletQuestBarView in missions, map markers | None in the world; tracked targets drawn only by the precise map (off) | MISSING | V: GameplayHost.cs:344-368 (view list has no quest bar); decompile lists SandBox.GauntletUI MissionGauntletQuestBarView; grep: no QuestBar | Quests give no on-screen reminder where to go | S |
| R69 | Campaign status: gold, influence, food, morale, party size, date and time | map bar | Nothing persistent; P shows food and morale, I shows gold, the sky shows the hour | MISSING | V: no map-bar view (ArmyManagementView.cs:22 "the world has no map bar"); grep for a status HUD: none; no design note found | You cannot see denars, days of food or the date without opening screens | M |
| R70 | Name markers over people (quest givers, notables) | MissionGauntletNameMarkerView | Left out on purpose ("no name markers", GameplayHost.cs:343); strangers are anonymous until met (Heraldry) | MISSING | V: GameplayHost.cs:343; Society/Heraldry.cs | Finding the right notable is by walking and reading prompts | M |
| R71 | Escape menu: options, photo mode, exit | Esc menu | Native mission escape menu (Return, Options, Photo Mode, Exit to Main Menu) | PARTIAL | V: GameplayHost.cs:350; decompile MissionGauntletSingleplayerEscapeMenu.GetEscapeMenuItems (lines 86-160) | No Save, Save As or Load entries (R72) | S |
| R71b | Options screen | Esc > Options | Native options handler (MissionGauntletOptionsUIHandler) is in the view list | NATIVE-RUNS | V: GameplayHost.cs:351 (view created); open-world log line "mission views ... MissionGauntletOptionsUIHandler". I: no test opened it | none known | - |
| R72 | Save and load by hand | Esc > Save / Save As / Load; quicksave | Autosave only; SaveService.SaveAs/QuickSave exist but nothing player-facing calls them (tests only) | MISSING | V: grep SaveAs/QuickSave callers (SaveService.cs:43,57; AutoTestPlay.cs:870,1090,1097); the escape menu has no save entry; PLAYER_README.md:72 claims "Esc: save, load" (wrong for this build) | You cannot save before quitting or before a risky fight; loading means Exit to Main Menu | S |
| R73 | Autosave, loading a world save | timer autosave; load | Autosave at natural pauses (timer, entering a settlement, resting) and a load that reopens the world in place | PROVEN | V: SaveService.cs:105-175; test autosave made and deleted in 20261024_194607. C: play:save, saveload (A, GP:201) | Never during a fight or with a menu open (by design) | - |
| R74 | New campaign and character creation | sandbox start | Native creation, then the world opens (NewCampaignStart) | BUILT-UNPROVEN | C: GP:2392-2408 play:chargen driven creation passes; "playing playnew by hand: not checked yet". V: tools/finish_creation.ps1 exists because free-play creation sticks | Hand-made creation unproven | S (test) |
| R75 | Banner editor B, photo mode | keys / escape menu | Native | NATIVE-RUNS | I: B bound by MissionSingleplayerViewHandler (GP:1729) | none | - |

### 7. Party management, time and waiting

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R76 | Morale, wages, food, starvation, healing | campaign daily/hourly ticks | The campaign ticks inside the mission (campaign_tick_every=2); models are native | NATIVE-RUNS | V: user playtest logs ("campaign: Summer 1 ... ticks, 1416 active parties"); BaggagePatches/Survival add a cut-off train and fatigue (BUILT-UNPROVEN) | Mod additions unproven | - |
| R77 | Party speed: size, wounded, prisoners, burden, cavalry ratio, herd | party speed model on the map | Your agent walks at its own speed; only roads, mud, flood, pass snow and a blown horse change it | PARTIAL | V: MountLimit.Set callers (RoadSpeed.cs:147, MudWorld.cs:49, Survival.cs:324, RiverFloods.cs:289); no code ties MainParty.Speed to the agent | A 300-man army with 80 wounded marches exactly like a lone rider | S |
| R78 | Time speed: pause, play, fast forward | map time buttons / space | Real time (a campaign day = 46.6 min at 1.4 m/s walking pace); the only skip is a wait menu (T); no pause outside menus, conversations and screens | PARTIAL | V: RealTimePacing.cs:108; OpenWorldCampaignContext.cs:124-140; pacing=1, map_pause=0 | By decision (real-time); long marches cost real minutes | - |
| R79 | Caravans: create | merchant/artisan conversation | Native line; the caravan walks out as a shown party | PROVEN | C: people:caravan 20261021_114800 (GP:203) | Disband is a clan-screen action (R63) | - |
| R80 | Prisoners walking behind your column | party screen only | Chained single file behind the column (prisoner_column) | PROVEN | C: permanence test 10-16 "6 prisoners chained behind the column" (GP:2318). V: PartyPresence.Prisoners.cs says "untested in game" for the 10-15 version | Beyond parity | - |

### 8. Captivity

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R81 | You are taken prisoner | captivity menus; dungeon | CaptivityPresence leads you behind the captor or puts you in the dungeon; native menus over the world | PROVEN | C: play:defeat, play:captivity (A, GP:159). V: CaptivityPresence.cs:24-62 | none known | - |
| R82 | Escape, ransom out, be released | menu_captivity_end_* menus | Native menus | BUILT-UNPROVEN | C: GP:160 "Ransomed from captivity: untested" | Only the way in is proven | S (test) |

### 9. Hideouts as a player action

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R83 | Attack the camp (sneak in / assault) | hideout_place | Walk into the camp ring; fight in place | PROVEN | C: play:hideout 20261020_012511 (GP:166) | Stealth extras (signal, alarm, ghost) are newer and unseen | - |
| R84 | Send troops to clear the camp | hideout send_troops | "Send the men in (N%)" at one of your men; native result menus | PROVEN | C: play:hideoutorders 20261021_074217 (GP:167) | none | - |
| R85 | Wait for nightfall or morning | hideout wait | T in the ring | PROVEN | C: play:hideoutorders (GP:168) | none | - |
| R86 | The boss: talk, duel or all-in | boss conversation | Boss walks out once the camp is down (HideoutBoss) | PROVEN | C: play:hideoutboss 20261021_094951 (GP:169) | none | - |

### 10. Camps and rest

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R88 | Make camp, rest until dawn, break camp | wait menus | T: native camp wait menu of ours (cwe_camp), broken by a hostile within 400 m | PROVEN | C: play:pacing camp steps (A, GP:202). V: CampRest.cs:81-110, 190-230 | Keyboard only (R94) | - |
| R89 | Tents, fires, companions at the fire | beyond vanilla | PlayerCamp, Campfire | BUILT-UNPROVEN | C: play:camp void (GP:202). V: PlayerCamp.cs header | Beyond parity | - |

### 11. Tracking and scouting

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R90 | Tracking skill: party tracks on the map | map tracks by Scouting | None (animal tracks only) | MISSING | V: grep PartyTrackingModel/tracks in src: wildlife and place trails only | No way to read where a party went | M |
| R91 | Scouts (Y) | beyond vanilla (Scouting perks) | Riders ride ahead and report | BROKEN | C: GP:161 "broken in A" (10-19); Scouts.cs touched since only for thread safety (git log); no passing run found | Last recorded result is a failure | M |

### 12. Keys and gamepad

| ID | Action | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| R93 | Native keys: I P C L K J N B Esc | map bar / mission keys | Native bindings through MissionSingleplayerViewHandler | PROVEN | C: play:keys through the real key path (SimInput, 10-20/21) | none | - |
| R94 | The mod's own keys: T rest/wait, M map, H where am I, Y scouts, O ambush, U notices, G army, Home torch, Page Up camera, F fishing | n/a | Keyboard only; only the single-order pad (ControllerLOption) and arm-wrestling use controller keys | PARTIAL | V: grep InputKey.Controller (3 hits); CampRest.cs:31; CweMapKeys.cs:22-23; SingleOrders.cs:75. HotKey accepts a key list (decompile) | A controller player cannot rest, wait in town, open the map, send scouts or open notices | S-M |
| R95 | Controller focus and cursor after menus | native | Menu layers removed with the menu so the scene regains focus (OpenWorldMenus.RemoveMenuLayers) | BUILT-UNPROVEN | V: OpenWorldMenus.cs:207-235 (playtest 2026-10-16 bug). C: play:controls exists; GP:2268 "controller orders cannot be selected" | No pad run since the fix is on file | S (test) |

## Ranked gaps (how often a player meets them)

| Rank | Gap | Rows | Met | Effort |
|---|---|---|---|---|
| 1 | No manual save or load. The Esc menu is the native mission one (Return, Options, Photo Mode, Exit to Main Menu); autosave runs only at natural pauses; the README's "Esc: save, load" is wrong for this build | R72, R71 | every session | S |
| 2 | A controller player cannot rest or wait in town (T), open the map (M), send scouts (Y), open notices (U), call the army (G) or ambush (O): all keyboard reads | R94, R27, R88 | every session on a pad (the user's own playtest notes show pad use) | S-M |
| 3 | No campaign status strip: denars, influence, days of food, morale, party size, date. Only screens show them | R69 | constantly | M |
| 4 | No quest tracker and no objective markers; tracked targets are drawn only by the precise map, which is off | R68, R67b | every quest | S |
| 5 | The proven set is stale and the newest switches were never run: 597 commits since 2026-10-21, phase4_fixes/phase4_build/vc6_realm/quest_scenes on untested. A full regression pass of the "pending (B/C/D)" rows is the gap, not any one feature | all BUILT-UNPROVEN rows | always (it decides whether the rest works) | M |
| 6 | Mid-game realm loop unproven: clan/kingdom actions, notifications and offers, armies, town management, return to army | R63, R64, R51, R24, R28 | from the first fief or lord onward | M |
| 7 | Player speed ignores the party: wounded, prisoners, cargo weight, army size and cavalry ratio never change how fast you move | R77 | every long march | S-M |
| 8 | Quest dead ends: Revenue Farming, Lord Needs Garrison Troops and the hideout-boss issue can be accepted and then not finished (their last steps are buttons in hidden menus) | R29 | each time those issues are offered | S each, M for a generic bridge |
| 9 | Village raids, forced recruits, alleys, prison breaks and quest scenes are built and never seen clean | R34-R37, R25, R12 | raiders and gang-quest players | M (test pass) |
| 10 | Street fights: townsfolk do not flee and guards do not arrest (last run FAIL). Scouts (Y) BROKEN in the last recorded run. N may stall for seconds | R31, R91, R66 | brawlers, scout users, anyone opening the encyclopedia | M |
| 11 | An army member cannot walk into any settlement (SettlementPresence.cs:162) | R01, R28, R51 | whenever you join an army | M |
| 12 | Tracking skill: no party tracks anywhere | R90 | scouting-build players | M |
| 13 | Disguise lacks the vanilla contact / quick-sneak / walk-around choices | R05 | rare | M |
| 14 | Name markers for quest givers are left out on purpose | R70 | every town visit | M |
| 15 | No time pause or fast forward while travelling (a decision: real time) | R78 | every trip | - |

## Cheap additions (beyond parity, each reuses code I read)

| # | Addition | Reuses (read) | Effort | Basis |
|---|---|---|---|---|
| 1 | Save / Save As in the Esc menu (and "Quicksave" on a key) | SaveService.Blocker/SaveAs/QuickSave (SaveService.cs:26-62) already decide when a save is legal; add entries by a Harmony postfix on MissionGauntletSingleplayerEscapeMenu.GetEscapeMenuItems (decompile: items are EscapeMenuItemVM lines 86-160); the mod patches this way throughout (GameplayHost.ApplyPatches) | S | V code, I that the patch applies |
| 2 | A "settlement menu" key that shows the hidden hub menu over the world, a parity fallback for every unbridged button (R29 and anything unlisted) | OpenWorldMenus.cs:139 already shows the hidden visit menu while `TownManagement.ShowsVisitMenu` is set, and TownManagement.cs:26-86 shows how the native overlay is opened and the menu hidden again; add one flag the key sets | S (the path itself is "not yet smoke-tested") | V code, I behaviour |
| 3 | Quest tracker bar (and name markers on a key held) | Native `MissionGauntletQuestBarView` and `MissionGauntletNameMarkerView` exist in SandBox.GauntletUI (listed by ilspycmd; CORRECTION 2026-10-31, read from the decompile: the quest bar is a 550 px progress meter for a quest's own mission, driven by `IMissionProgressTracker`, which nothing in the sandbox or the world implements -- it is not a tracker and would be an empty layer; the name marker view reads `CampaignUIHelper.GetQuestStateOfHero`, which the "has a task" tag now uses); add to `CampaignWorldViews` (GameplayHost.cs:344-368). Name markers were left out as unsafe on a 50 km world, so cap them by range; the tracked pins come free with map_style=1 | S (bar), M (markers) | V list, I safety |
| 4 | Controller bindings for T, M, H, Y, U, G, O | `CweMapKeys` already registers HotKeys and `HotKey` takes a list of keys incl. controller keys (decompile); `SingleOrders.cs:75` already keeps a pad key; move CampRest's `Input.IsKeyPressed(T)` (CampRest.cs:31) onto a HotKey, which also puts it in Options > Keys | S-M | V code, I UX |
| 5 | Stride from party speed: wounded, prisoners, cargo and army size slow you like the party speed model | `World.MountLimit.Set(target, reason, factor)` with the MudWorld pattern (MudWorld.cs:49) fed by `MobileParty.MainParty.Speed` against `RealTimePacing.ReferenceSpeed` (RealTimePacing.cs:51-58) | S-M | V code, I tuning |
| 6 | Bridge the three dead-end quest steps one by one | `NativeMenuAction.Run/Available` as WorldAlleys.cs:322 and WorldPrisonBreak.cs:679 do; bind to the gate steward, the garrison commander (hall cast) and the camp boss | S each | V code |
| 7 | Ride-to-waypoint on the road network | The map already stores a waypoint pin (TravelFamiliarityBehavior.SetWaypoint, WorldMapView.cs:415), CaptivityPresence already drives your agent under AI control (CaptivityPresence.cs:62), RoadNetwork has the paths; ride the road at normal pace (no time skip) so a 20-minute trip needs no hands | M | I |
| 8 | Party tracks for Scouting | WorldMapView keeps a record of parties seen (`_seen`, WorldMapView.cs:57) and the mod already lays tracks and trails for wildlife and places (Alive/Places.cs Trail); show a nearby party's last day of path to a character with enough Scouting | M | I |

## What I verified and what I inferred

Verified (read or opened): SettlementPresence, OpenWorldMenus/OpenWorldMenuView, NativeMenuAction/Option, RealmBridges, InteriorAccess/DoorHandler, CampRest, RealTimePacing, SaveService, GameplayHost (views and patches), OpenWorldCampaignContext, PartyHail, VillageHandler, TownManagement, CaptivityPresence, MudWorld/MountLimit callers, WorldMapView header and tracked-target code, every `src` summary comment of the dirs People, Interiors, Arena, Realm, Pacing, Camp, Party, Battle, Hideouts, Raids, Society, Quests, QuestScroll, KingdomClan, WorldMap, Knowledge, Weather, Survival; the decompiled vanilla menus and the vanilla conditions for keep, prisoners, manage town, stash, garrison, garrison-commander, revenue farming and caravan trade; the 2026-10-24 retained runs and playtest logs; the live module log; the shipping profile.

Inferred or not checked: whether any "BUILT-UNPROVEN" row works (by definition); that the three quest dead ends are really unfinishable in play (no bridge exists and the native buttons sit in menus the mod hides, but I did not play it); that a screen open pauses the campaign; that the Esc-menu patch would apply cleanly; the effort estimates; naval and siege rows are only wiring-level (other auditors own them).

## Appendix A: every vanilla menu judged (155 menus with options, 378 options)

Status per menu; "mixed" lists option=status. "N" statuses are native menus shown by the generic hosting (OpenWorldMenuView), which is proven by the menus that did run (encounter, captivity, hideout, aftermath), not by these menus themselves. Dev cheats and story-mode-only menus are n/a.

| Menu | Options | Status | Route / note |
|---|---|---|---|
| `alley_fight_lost` | 1 | BUILT-UNPROVEN | WorldAlleys (quest_scenes): alley fought in place; result menu native |
| `alley_fight_won` | 1 | BUILT-UNPROVEN | WorldAlleys |
| `army_dispersed` | 1 | BUILT-UNPROVEN | native menu over the world; AutoTestKingdom, no passing run found |
| `army_encounter` | 5 | BUILT-UNPROVEN | PartyHail -> StartPartyEncounter shows it (play:armycall pending D) |
| `army_left_settlement_due_to_war_declaration` | 1 | NATIVE-RUNS | native, generic hosting |
| `army_of_poachers_village` | 3 | BUILT-UNPROVEN | quest menu shown on arrival (SettlementPresence.Enter questMenu; quest_scenes) |
| `army_wait_at_settlement` | 2 | NATIVE-RUNS | native, generic hosting |
| `army_wait` | 2 | BUILT-UNPROVEN | ArmyMembership hides it while attached; leash = Leave Army (phase4) |
| `battle_wreckage_encounter_blocking` | 1 | NATIVE-RUNS | naval lane |
| `battle_wreckage_investigate_wait_menu` | 1 | NATIVE-RUNS | naval lane |
| `battle_wreckage_recover_troops_decision` | 2 | NATIVE-RUNS | naval lane |
| `battle_wreckage_remains` | 1 | NATIVE-RUNS | naval lane |
| `battle_wreckage_results_menu` | 1 | NATIVE-RUNS | naval lane |
| `battle_wreckage` | 2 | NATIVE-RUNS | War Sails wreckage; naval lane |
| `besiegers_lift_the_blockade` | 1 | NATIVE-RUNS | native, generic hosting |
| `break_in_debrief_menu` | 1 | BUILT-UNPROVEN | siege lane (SiegePatches) |
| `break_in_menu` | 2 | BUILT-UNPROVEN | siege lane |
| `break_out_debrief_menu` | 1 | BUILT-UNPROVEN | siege lane |
| `break_out_menu` | 2 | BUILT-UNPROVEN | siege lane |
| `castle_dungeon` | 6 | mixed: town_prison_leave_prisoners=PROVEN, town_prison_manage_prisoners=PROVEN, town_prison=PROVEN, town_prison_cheat=n/a, town_keep_dungeon_back=PROVEN, town_prison_break=BUILT-UNPROVEN | see main table |
| `castle_enemy_keep` | 2 | BUILT-UNPROVEN | reached by native flows; NativeMenuAction.Tick returns to the visit |
| `castle_enter_bribe` | 2 | UI-ONLY | SettlementPresence.GateRequest: InquiryData pay/leave (auto-pay only in tests) |
| `castle_guard` | 3 | mixed: request_shelter=BUILT-UNPROVEN, request_meeting_commander=BUILT-UNPROVEN, talk_to_steward_for_revenue_castle=MISSING | see main table |
| `castle_outside` | 4 | BUILT-UNPROVEN | RealmBridges / GateRequest |
| `castle` | 15 | mixed: castle_prison=PROVEN, castle_prison_cheat=n/a, manage_garrison=UI-ONLY, manage_production=BUILT-UNPROVEN, open_stash=UI-ONLY, leave_troops_to_garrison=UI-ONLY, take_a_walk_around_the_castle=PROVEN, castle_lords_hall=PROVEN, castle_lords_hall_cheat=n/a, town_wait=PROVEN, disembark=BUILT-UNPROVEN, leave_set_sail=BUILT-UNPROVEN, castle_return_to_army=BUILT-UNPROVEN, leave=PROVEN, leave_at_sea=BUILT-UNPROVEN | see main table |
| `continue_siege_after_attack` | 3 | BUILT-UNPROVEN | siege lane |
| `defeat_the_captors_after_fight` | 1 | NATIVE-RUNS | native |
| `defeated_and_taken_prisoner` | 1 | PROVEN | play:defeat / play:captivity (A, cited) |
| `disguise_first_time` | 1 | PARTIAL | replaced by Society/Law disguise by gear (no contact set-up) |
| `disguise_not_first_time` | 2 | PARTIAL | replaced by Society/Law disguise |
| `encounter_interrupted_raid_started` | 1 | NATIVE-RUNS | native |
| `encounter_interrupted_siege_preparations` | 3 | NATIVE-RUNS | native |
| `encounter_interrupted` | 3 | NATIVE-RUNS | native, generic hosting |
| `encounter` | 13 | mixed: continue_preparations=BUILT-UNPROVEN, village_raid_action=BUILT-UNPROVEN, village_force_volunteer_action=BUILT-UNPROVEN, village_force_supplies_action=BUILT-UNPROVEN, attack=PROVEN, capture_the_enemy=NATIVE-RUNS, str_order_attack=PROVEN, leave_soldiers_behind=PROVEN, surrender=PROVEN, leave=NATIVE-RUNS, abandon_army=BUILT-UNPROVEN, go_back_to_settlement=NATIVE-RUNS, attack_naval=n/a | see main table |
| `force_supplies_no_resist` | 2 | BUILT-UNPROVEN | RaidPresence (vc2_raids) |
| `force_supplies_resist` | 2 | BUILT-UNPROVEN | RaidPresence |
| `force_supplies_village` | 1 | BUILT-UNPROVEN | RaidPresence |
| `force_volunteers_no_resist` | 2 | BUILT-UNPROVEN | RaidPresence + VolunteersFallIn |
| `force_volunteers_resist` | 2 | BUILT-UNPROVEN | RaidPresence |
| `force_volunteers_village` | 1 | BUILT-UNPROVEN | RaidPresence |
| `fortification_crime_rating` | 1 | NATIVE-RUNS | native |
| `game_menu_army_talk_to_other_members` | 1 | BUILT-UNPROVEN | army lane (D) |
| `hideout_after_defeated_and_saved` | 1 | NATIVE-RUNS | native |
| `hideout_after_found_by_sentries` | 1 | NATIVE-RUNS | native |
| `hideout_after_wait` | 4 | PROVEN | cited |
| `hideout_place` | 5 | PROVEN | walk into the camp (play:hideout cited) |
| `hideout_send_troops_result_failure` | 1 | PROVEN | HideoutOrders (cited) |
| `hideout_send_troops_result_success` | 1 | PROVEN | HideoutOrders (cited) |
| `hideout_send_troops_wait` | 1 | PROVEN | HideoutOrders (cited) |
| `hideout_wait` | 1 | PROVEN | HideoutOrders (cited) |
| `hostile_action_end_by_peace` | 1 | NATIVE-RUNS | native |
| `join_encounter` | 4 | PROVEN | JoinBattleHandler (play:hail 20261021_074217, cited) |
| `join_sally_out` | 2 | BUILT-UNPROVEN | siege lane (SallyInPlace) |
| `join_siege_event` | 4 | BUILT-UNPROVEN | siege lane |
| `manage_alley_abandon_are_you_sure` | 2 | BUILT-UNPROVEN | WorldAlleys |
| `manage_alley` | 5 | BUILT-UNPROVEN | WorldAlleys (NativeMenuAction.Run at the alley) |
| `menu_captivity_castle_remain` | 1 | NATIVE-RUNS | CaptivityPresence puts the player in the dungeon; native menu |
| `menu_captivity_castle_taken_prisoner` | 2 | mixed: mno_sneak_caught_surrender=NATIVE-RUNS, cheat_continue=n/a | see main table |
| `menu_captivity_end_by_ally_party_saved` | 1 | NATIVE-RUNS | native |
| `menu_captivity_end_by_party_removed` | 1 | NATIVE-RUNS | native |
| `menu_captivity_end_exchanged_with_prisoner` | 1 | NATIVE-RUNS | native |
| `menu_captivity_end_no_more_enemies` | 1 | NATIVE-RUNS | native |
| `menu_captivity_end_prison_escape` | 1 | NATIVE-RUNS | native; escape untested |
| `menu_captivity_end_propose_ransom_in_prison` | 2 | NATIVE-RUNS | native; ransom untested (GAMEPLAY_PLAN.md:160) |
| `menu_captivity_end_propose_ransom_wilderness` | 2 | NATIVE-RUNS | native; ransom untested |
| `menu_captivity_end_wilderness_escape` | 1 | NATIVE-RUNS | native |
| `menu_captivity_transfer_to_town` | 1 | NATIVE-RUNS | native |
| `menu_castle_entry_denied` | 1 | NATIVE-RUNS | native |
| `menu_castle_entry_granted` | 1 | NATIVE-RUNS | native |
| `menu_escape_captivity_during_battle` | 1 | NATIVE-RUNS | native |
| `menu_player_kicked_out_from_army_navigation_incapability` | 1 | BUILT-UNPROVEN | army lane (D) |
| `menu_released_after_battle` | 1 | NATIVE-RUNS | native |
| `menu_settlement_taken_player_army_member` | 1 | BUILT-UNPROVEN | SiegeAftermath |
| `menu_settlement_taken_player_leader` | 3 | BUILT-UNPROVEN | SiegeAftermath (siege lane) |
| `menu_settlement_taken_player_participant` | 1 | BUILT-UNPROVEN | SiegeAftermath |
| `menu_siege_safe_passage_accepted` | 1 | BUILT-UNPROVEN | siege lane |
| `menu_siege_strategies_break_siege` | 2 | BUILT-UNPROVEN | siege lane |
| `menu_siege_strategies` | 10 | BUILT-UNPROVEN | siege lane (sally/ambush/assault/parley) |
| `menu_sneak_into_town_caught` | 1 | PARTIAL | replaced by Society/Law (seen through: crime + arrest) |
| `menu_sneak_into_town_succeeded` | 1 | PARTIAL | replaced by Society/Law |
| `menu_story_mode_welcome` | 1 | n/a | story mode only |
| `menu_town_tournament_join_betting_fraud` | 2 | BUILT-UNPROVEN | ArenaPatches |
| `menu_town_tournament_join` | 2 | BUILT-UNPROVEN | ArenaPatches shows it over the arena pocket |
| `naval_castle_outside` | 3 | BUILT-UNPROVEN | naval lane (blockade) |
| `naval_encounter_disengaged` | 1 | NATIVE-RUNS | naval lane |
| `naval_storyline_after_port_fight` | 3 | n/a | War Sails storyline only |
| `naval_storyline_encounter_blocking` | 1 | n/a | storyline only |
| `naval_storyline_encounter` | 2 | n/a | storyline only |
| `naval_storyline_exit` | 2 | n/a | storyline only |
| `naval_storyline_finalize_menu` | 1 | n/a | storyline only |
| `naval_storyline_join_encounter` | 3 | n/a | storyline only |
| `naval_storyline_outside_town` | 2 | n/a | storyline only |
| `naval_storyline_port_fight` | 1 | n/a | storyline only |
| `naval_storyline_virtualport` | 6 | n/a | storyline only |
| `naval_town_outside` | 4 | BUILT-UNPROVEN | naval lane (blockade); contact_gunnar is storyline |
| `player_blockade_got_attacked` | 2 | BUILT-UNPROVEN | naval lane |
| `player_ferry_state_end` | 1 | BUILT-UNPROVEN | Ferry.cs ends it with NativeMenuAction.Run |
| `player_raft_state_after_prisoner` | 1 | NATIVE-RUNS | naval lane |
| `player_raft_state_end` | 1 | NATIVE-RUNS | naval lane |
| `player_raft_state` | 1 | NATIVE-RUNS | naval lane |
| `port_menu` | 10 | BUILT-UNPROVEN | Harbour |
| `port_wait_menu` | 1 | BUILT-UNPROVEN | naval lane |
| `prison_break_cool_down` | 1 | BUILT-UNPROVEN | WorldPrisonBreak |
| `raid_interrupted` | 1 | NATIVE-RUNS | native |
| `raid_occupied` | 1 | NATIVE-RUNS | native |
| `raid_village_no_resist` | 2 | BUILT-UNPROVEN | RaidPresence |
| `raid_village_resist` | 2 | BUILT-UNPROVEN | RaidPresence |
| `raiding_village` | 3 | BUILT-UNPROVEN | RaidPresence hides it and walks the raid; wait key = raid wait |
| `request_meeting_parley` | 3 | BUILT-UNPROVEN | native; Society/Parley adds field parley |
| `request_meeting_with_besiegers` | 3 | BUILT-UNPROVEN | siege lane |
| `request_meeting` | 3 | BUILT-UNPROVEN | native, reached from town_guard / castle_guard |
| `retirement_after_player_knockedout` | 2 | NATIVE-RUNS | native, rare |
| `retirement_place` | 2 | NATIVE-RUNS | native, rare |
| `rival_gang_quest_wait_duration_is_over` | 2 | BUILT-UNPROVEN | quest menu; CombatMissionWithDialogue stand-in (WorldCombatDialogue) |
| `settlement_player_run_away_when_disguise` | 1 | PARTIAL | replaced by Society/Law |
| `settlement_player_unconscious_when_disguise_contact_not_set` | 1 | PARTIAL | replaced by Society/Law |
| `settlement_player_unconscious_when_disguise_contact_set` | 1 | PARTIAL | replaced by Society/Law |
| `settlement_player_unconscious` | 1 | NATIVE-RUNS | native |
| `settlement_prison_break_fail_player_unconscious` | 1 | BUILT-UNPROVEN | WorldPrisonBreak |
| `settlement_prison_break_fail_prisoner_unconscious` | 1 | BUILT-UNPROVEN | WorldPrisonBreak |
| `settlement_prison_break_success` | 1 | BUILT-UNPROVEN | WorldPrisonBreak |
| `siege_aftermath_contextual_summary` | 1 | BUILT-UNPROVEN | SiegeAftermath |
| `siege_attacker_defeated` | 2 | BUILT-UNPROVEN | siege lane |
| `siege_attacker_left` | 2 | BUILT-UNPROVEN | siege lane |
| `siege_ended_by_last_conspiracy_kingdom_defeat` | 1 | n/a | story mode only |
| `start_prison_break` | 2 | BUILT-UNPROVEN | WorldPrisonBreak |
| `storymode_game_menu_blocker` | 1 | n/a | story mode only |
| `storymode_tutorial_village_game_menu` | 6 | n/a | story mode only |
| `taken_prisoner` | 1 | PROVEN | native over the world (play:captivity, cited) |
| `talk_to_gunnar_restricted` | 2 | n/a | storyline only |
| `town_arena` | 6 | mixed: town_enter_arena=BUILT-UNPROVEN, town_arena_back=PROVEN, join_tournament=BUILT-UNPROVEN, mno_tournament_event_watch=PROVEN, mno_see_tournament_leaderboard=PROVEN, mno_enter_practice_fight=BUILT-UNPROVEN | see main table |
| `town_backstreet` | 5 | PROVEN | tavern door; play:tavern PASS 20261024_194607 on disk |
| `town_caught_by_guards` | 2 | BUILT-UNPROVEN | Society/Law replaces the guard talk; native menu if outside |
| `town_discuss_criminal_surrender` | 5 | BUILT-UNPROVEN | Society/Law arrest dialogue replaces it inside |
| `town_enemy_town_keep` | 2 | BUILT-UNPROVEN | NativeMenuAction.Tick returns to the visit |
| `town_guard` | 3 | mixed: request_meeting_commander=BUILT-UNPROVEN, guard_discuss_criminal_surrender=BUILT-UNPROVEN, talk_to_steward_for_revenue_town=MISSING | see main table |
| `town_inside_criminal` | 6 | PROVEN | native judgement menu shown over the world (20261024_204359 on disk) |
| `town_keep_bribe` | 2 | BUILT-UNPROVEN | DoorGuardTalk: the bribe is a dialogue answer |
| `town_keep_dungeon` | 6 | mixed: town_prison_leave_prisoners=PROVEN, town_prison_manage_prisoners=PROVEN, town_prison=PROVEN, town_prison_cheat=n/a, town_keep_dungeon_back=PROVEN, town_prison_break=BUILT-UNPROVEN | see main table |
| `town_keep` | 7 | mixed: town_lords_hall_go_to_dungeon=PROVEN, leave_troops_to_garrison=UI-ONLY, manage_garrison=UI-ONLY, open_stash=UI-ONLY, town_lords_hall=PROVEN, town_lords_hall_cheat=n/a, town_castle_back=PROVEN | see main table |
| `town_outside` | 6 | mixed: approach_gates=BUILT-UNPROVEN, town_disguise_yourself=PARTIAL, town_besiege=BUILT-UNPROVEN, town_enter_cheat=n/a, town_outside_leave=BUILT-UNPROVEN, contact_gunnar=n/a | see main table |
| `town_wait_menus` | 1 | PROVEN | T key (CampRest); play:waits 20261021_074217, cited |
| `town` | 16 | mixed: town_keep=PROVEN, town_arena=BUILT-UNPROVEN, town_backstreet=PROVEN, manage_production=BUILT-UNPROVEN, manage_production_cheat=n/a, recruit_volunteers=PROVEN, trade=PROVEN, town_smithy=PROVEN, town_streets=PROVEN, town_wait=PROVEN, town_return_to_army=BUILT-UNPROVEN, town_leave=PROVEN, manage_warehouse=BUILT-UNPROVEN, talk_to_steward_for_revenue_town=MISSING, manage_alley=BUILT-UNPROVEN, port=BUILT-UNPROVEN | see main table |
| `training_field_menu` | 2 | n/a | story mode only |
| `try_to_get_away_debrief` | 1 | PROVEN | LeaveBehind |
| `try_to_get_away` | 2 | PROVEN | LeaveBehind (play:getaway 20261021_094951, cited) |
| `village_collect_revenue` | 1 | MISSING | Revenue Farming issue step; hidden menu, nothing exposes it |
| `village_hostile_action` | 4 | BUILT-UNPROVEN | VillageHandler: weapon drawn at a villager (vc2_raids) |
| `village_loot_complete` | 1 | BUILT-UNPROVEN | RaidPresence |
| `village_looted` | 3 | BUILT-UNPROVEN | RaidPresence |
| `village_player_raid_ended` | 1 | BUILT-UNPROVEN | RaidPresence |
| `village_raid_diplomatically_ended` | 1 | NATIVE-RUNS | native |
| `village_raid_ended_leaded_by_someone_else` | 1 | NATIVE-RUNS | native |
| `village_wait_menus` | 1 | PROVEN | T key (CampRest); play:waits cited |
| `village` | 12 | mixed: recruit_volunteers=BUILT-UNPROVEN, trade=BUILT-UNPROVEN, village_center=PROVEN, village_wait=PROVEN, village_return_to_army=BUILT-UNPROVEN, disembark=BUILT-UNPROVEN, leave_set_sail=BUILT-UNPROVEN, leave=PROVEN, hostile_action=BUILT-UNPROVEN, revenue_farming_quest_collect_tax_menu_button=MISSING, ferry_target=BUILT-UNPROVEN, leave_at_sea=BUILT-UNPROVEN | see main table |

Options whose text is built at run time (not in the 373) and are MISSING:

| Menu | Option | Source | Status | Why |
|---|---|---|---|---|
| `town` | `talk_to_garrison_commander_town` | LordNeedsGarrisonTroopsIssueQuestBehavior (quest option, hidden menu) | MISSING | no mod code reaches it (grep: no garrison_commander) |
| `town_guard` | `talk_to_garrison_commander_town` | same issue | MISSING | only via the gate approach menu |
| `castle_guard` | `talk_to_garrison_commander_castle` | same issue | MISSING | hidden castle menu / gate menu |
| `hideout_place` | `talk_to_boss` | GangLeaderNeedsToOffloadStolenGoods issue (menu hidden in the camp ring) | MISSING | HideoutPresence.IsHiddenMenu hides hideout_place; no bridge |
| `(per village event)` | `Id_option+i` | RevenueFarmingIssueBehavior.cs:1261 village events (n unknown) | MISSING | same hidden-menu reason |
