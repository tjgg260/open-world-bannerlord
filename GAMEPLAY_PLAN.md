# Full game in the open world: plan

**Read VISION.md first** (the agreed vision, 2026-10-22), then tools/design/PLAN_LOOKS_FIDELITY_KCD2.md (the current
plan). This file is the history and the known issues.

Goal: everything you can do in native Bannerlord + War Sails, done in the one seamless open world, never leaving it.
Decisions (user, 2026-10-13):
- Interactions are physical first: walk to the merchant, notable or lord and talk to them. A small menu is only for
  things with no physical form.
- Time and travel are real-time and immersive: no fast travel. The campaign is rebalanced around walking speed.
- Target vanilla + War Sails only. Other mods come later.
- All four areas are wanted: core loop, sieges, naval, kingdom & clan.

## Priority now: a fully working open world (user, 2026-10-19)

Only work that makes the open world fully work comes first. Wishlist work (new alive-world waves, more combat tiers,
360-degree strikes, new assets and animals, new animations, big-battle tuning, the bigger map) waits; finished
wishlist branches may still merge if their runs pass.

"Fully working" means, at realistic horse speed:
1. **The world looks right:** no floating or sunk props, grass or water; rivers and coast in place; town ground and
   bridges right; no terrain spikes or pits.
2. **It runs well:** steady frames (toward 60 fps; main-thread bound today); no freezes, crashes or out-of-memory on
   long rides; streaming without hitches.
3. **Native Bannerlord works in it:** parties, encounters and battles; talking, trade, recruiting and quests; towns,
   villages, interiors and their people; tournaments; sieges through to the capture; ships, ports and sea travel;
   kingdom and clan.
4. **Controls work:** mounting, orders (the L1 menu), interaction prompts, menus and the map.

Test queue order follows the same rule: core open-world runs first.

### Polish to a AAA feel (user, 2026-10-21: "still underwhelmed, it doesn't feel like a AAA game")
Since 2026-10-21 the user playtests and reports; automated runs only where eyes can't judge. Order for after the
weekly reset, each item judged by the user in play:
1. **Ground that matches native wherever you walk:** the fine-height ring (Arch v2 part 2) live in and around towns,
   then the bake's clutter lift dropped. Fixes sunk buildings, the bridge aprons and most floating props.
2. **Nothing pops:** door quads and stills, streamed pieces, distant towns (fade on), LOD swaps.
3. **People with purpose:** no idle crowds, no walking into props, every job working (the blacksmith), carried
   props in use (the rug-holder), soldiers patrolling instead of standing.
4. **Native interactions, not pop-ups:** the bribe as the guard's dialogue; guards physically barring halls and
   prisons; tavern doors that read as doors (and the live doorway, once it stops crashing).
5. **Sieges and sea battles that play like native:** the inner gate, siege towers used, commanding troops; crews
   that board and fight.
6. **Steady 60 fps** riding and in towns.
### The countryside: Kingdom Come 2 as the model (user, 2026-10-22)
"There should be a lot to do in the world with large forests and beautiful rivers, quarries and scenery, and a really
clear road and path system." Using native assets:
- **Forests:** dense, walkable forest wherever the campaign map is forested (tree density, undergrowth, clearings,
  fallen trees), streamed near the player with distant forest silhouettes.
- **Rivers:** banks, reeds, rocks, shallows and fords, bridges and mills; water that reads as flowing.
- **Work sites:** quarries, mines, clay pits, charcoal burners and lumber camps placed from each village's production,
  with workers.
- **Scenery:** shrines, ruins, watchtowers, viewpoints, farm fields and orchards around villages.
- **Roads and paths:** a clear hierarchy (main roads between towns, tracks to villages, footpaths to fields, mills,
  quarries and camps), signposts at junctions, bridges at every crossing, roads that visibly wear the ground.
- **Things to do along them:** hunting, herbs, bandit camps, travellers, roadside work and events (some exist: alive
  waves, wilderness sites).
Order: after the core fidelity items above, unless the user reorders.

First playtest's findings (Epicrotea, snaps 024-041) are with the towns, world and performance lanes; world build 33
(clutter lowered, the sea-gate arch cleared) runs when the game next closes.

## Where we are (2026-10-13)
What works:
- The War Sails map streams as one world, with native settlement scenes. **But it only has land in the 18 km pilot
  window around Gretysfjord** (`cells_naval/` holds 19,881 of 165,649 height cells). Everywhere else is sea, with
  settlements standing on their own raised islands. Real land for the whole map is the first item of the engine
  track.
- The campaign ticks underneath.
- Nearby parties walk the land (`PartyMirror`).
- Hostile encounters become in-place battles (`OpenWorldBattles`, 2,000 men at ~30 fps).
- When a siege starts, gates shut and townsfolk go indoors (`SiegeTransition`, visual only).

What doesn't exist yet:
- Menus, conversations, Gauntlet screens, saving, captivity, settlement entry. (Interiors: done on
  `claude/silly-goldwasser-e75e7e`, see Phase 1 item 2.)
- Real notables or lords in towns: `Townsfolk` spawns random civilians.
- Loot, XP or renown after battles.
- Siege assault, sailing.

Peaceful encounters are silently closed (`OpenWorldBattles.cs:233`). Nothing references Harmony, Gauntlet or NavalDLC.

---

## Vanilla completeness audit (2026-10-19, branches `claude/vanilla-audit`, `claude/vanilla-audit-2`)

Everything a player can do in native Bannerlord + War Sails sandbox, checked against the open world on
`claude/integration-features`. The list comes from native's own code (the decompiled CampaignSystem, SandBox and
NavalDLC: 185 game menus, 394 options), the screens and the conversations. "How" says how the world gives the
action; the test is the `play:` / `people:` feature that covers it.

**Evidence** (runs in `%TEMP%\cwe_runs`, all on integration a0c4f06): **A** `20261019_161043` play:all; **C**
`20261019_172550` play:heraldry..incidents; **P1** `20261019_114607` people:all (horse=4); **P2** `20261019_150710`
people:tavern,smith,quest; **T** `20261019_143625` / `115832` play:tournament. Group **B** (`20261019_164651`,
hideout..questscroll) is void: native's pause on focus loss (fixed 5d3dbd4). Its re-run `20261020_012511` (0af8029) passed
hideout, then is void from questscenes on (a quest mission replaced the world, fixed 919db1b); re-queued. **E**
`20261020_013503` people:all 6/8 (0af8029); **F** `20261020_020316` interiors 24/24 entered.
"pending" = waiting for B-F or for the audit's own queued runs (named in the cell).

**Status:**
- **works**: a physical way exists and its test passes;
- **untested**: a way exists, no test exercises it;
- **broken**: a way exists, its test fails;
- **missing**: no way in the world;
- **fixed**: missing or broken until this audit; its fix is on `claude/vanilla-audit(-2)`, test queued unless noted.

**Owners (2026-10-19):** controls, the combined runs and the integration follow-ups (raid reachability, fight
endings, PartyAiGuard, the evening cast, alley thugs, dismount fades, play:all's parties/ambush) are the
**integration lane's** (local_0f939651). Town and people items (the cast, SettlementPeople, smithy, quests' givers) are
the **Towns lane's** (local_e86e44dd). Ports, ships and the sea are the **Ships lane's** (local_2a56dafe); sieges the
**Sieges lane's** (local_c3a10867). Everything else here is **the audit's**.

### Towns and castles
| Action | Status | How | Test |
|---|---|---|---|
| Walk in, the streets and the cast | works | `SettlementPresence` walk-in visit (menu unseen), `SettlementPeople` | play:settlement (A), people:people (P1) |
| Lord's hall, talk to lords | works | interior door, `TalkHandler` | people:lord (P1) |
| Dungeon, talk to prisoners | works | dungeon door, `TalkHandler` | people:prison (P1) |
| Prison break | pending (B) | dungeon guard "Stage a prison break" (`Quests/WorldPrisonBreak`, quest_scenes) | play:questscenes |
| Manage / leave prisoners in the dungeon | works (manage was missing; fixed) | the keep door's choices (vc6_realm): "donate prisoners", and in your own castle or town native's "Manage prisoners" (the dungeon's roster) | play:realm keep census 35/35 (`20261021_000724`) |
| Arena practice, tournament join | fixed (Towns, cd7d690), re-run pending (B) | arena master's line, `PocketTournament`; the arena master had been dropped by the routines' redo (runs T predate the fix) | play:tournament |
| Tournament watch / leaderboard | works (were missing; fixed) | the arena master's lines (`Arena/ArenaTalk`): "Watch the tournament" runs native's watch (the player a spectator in the arena); "Who are the best fighters?" -- native's leaderboard as his answer | play:arenawatch (`20261021_051953`) |
| Tavern keeper | works | `PeopleTalkHandler` | people:tavern (P2, `20261020_013503`) |
| Hire companions, tavern mercenaries | works | native lines (`main_option_faction_hire`, `mercenary_recruit_accept`) | people:companion (`20261021_141742`), people:mercenary (`20261021_114800`) |
| Board games, musicians | missing (needs build; proposed to the Towns/interiors lane) | blocked in `PeopleTalkHandler`: the game host needs native's `MissionBoardGameLogic` and its view in the tavern pocket, its `boardgame` / `gambler_*` tags scoped to that tavern | none |
| Ransom broker | works | native broker talk; play:realm opens the ransom screen directly | people:ransom (`20261021_151608`) |
| Smithy (craft, smelt, refine) | **broken** (Towns) | blacksmith's line opens the crafting screen: no blacksmith in Epicrotea's cast | people:smith (`20261020_013503`) |
| Trade | **broken** (Towns) | merchant's line opens the inventory screen: an alley thug's talk got in first | people:trade (`20261020_013503`; passed in P1) |
| Recruit volunteers | works | notables' line, native recruit pop-up (`People/Recruitment`) | people:recruit (P1) |
| Workshops: own / buy / warehouse | fixed (integration), re-run pending / works / untested | the foreman (test timing: the town not streamed yet); buy from the owner notable (native lines) | play:properties; people:workshop (`20261021_151608`) |
| Alleys and gangs | pending (B) | own gang members' "Go to alley" (quest_scenes) | play:questscenes |
| Wait in town | **fixed** (integration 9ec031c) | T: `town_wait_menus` over the world (`Pacing/CampRest`); an alley's thug no longer walks up to talk while a menu is shown (his talk held time: A's pacing failure) | play:pacing |
| Wait in a castle | works (fixed) | T: native's castle wait is `town_wait_menus` too | play:waits (`20261021_074217`) |
| Garrison commander, steward, town management | pending (D) | household and governor lines (court, phase4_build) | play:court, play:fief |
| Keep: garrison, leave troops, stash | pending (B) | keep door choices (`Realm/RealmBridges`, vc6_realm) | play:realm |
| Crime: guards, arrest, fines, disguise, bribes | works | `Society/Law` (society_law), curfew watch | play:crime, play:recognition (C) |
| Curfew and the day's routines | fixed (integration, 4f2c80a), re-run pending (C) | the cast redone at dusk | play:routines |
| Besiege from the gates | pending (B) | gate approach, `town_outside` over the world (vc6_realm) | play:realm |

### Villages
| Action | Status | How | Test |
|---|---|---|---|
| Village centre, recruit, trade | pending (B) | walk-in; notables' recruit line; "Buy products" (vc2_raids) | play:raid |
| Raid, force supplies, force volunteers | pending (B) | "Threaten the village", native menu over the world (vc2_raids) | play:raid |
| Wait in a village | works (was missing; fixed) | T: native's `village_wait_menus` with the party left in the village; its "Stop waiting" keeps the walk-in visit (`Pacing/VillageWaitPatch`) | play:waits (`20261021_074217`) |
| Ferry (War Sails) | missing (Ships) | none | none |

### Parties, encounters and battles
| Action | Status | How | Test |
|---|---|---|---|
| A hostile party attacks you: battle in place, aftermath, prisoners | works | `OpenWorldBattles`, native aftermath over the world | play:aftermath, play:simulation (A) |
| Loot laid on the field | pending (B) | `Looting` | play:looting |
| Meet or attack a party at will | works (fixed) | "Hail" / "Confront" at one of its men, a blow at a hostile one (`Party/PartyHail`) | play:hail (`20261021_074217`) |
| Join another party's battle | works (fixed) | "Join the battle" at a fighter, native join menu (`Battle/JoinBattle`); a raided village's defence already worked | play:hail (`20261021_074217`), play:raid |
| Send troops (simulate) | works | native, scoreboard over the world | play:simulation (A) |
| Surrender | works | native's lord meeting line "Don't attack! We surrender." (works in the world's meeting talk); native's encounter-menu surrender is for a beaten side, which the world reaches by being knocked down | play:surrender (`20261021_000724`) |
| Leave soldiers behind | works (was missing; fixed) | ride clear of every enemy (160 m) for 12 s while your men still fight: native's "Try to get away" runs (its losses and baggage), the men at the enemy stay behind, its debrief menu over the world (`Battle/LeaveBehind`) | play:getaway (`20261021_094951`) |
| Armies: create, call, join, follow | pending (D) | army key G, call line, talk (phase4) | play:armycall, play:followarmy, play:realm |
| Captivity: taken, escape | works | `CaptivityPresence`, native menus | play:defeat, play:captivity (A) |
| Ransomed from captivity | untested | native | none |
| Scouts, banner bearers, ambushed scouts | broken in A (integration lane's) | `Party/Scouts`, banners | play:parties, play:ambush (A) |

### Hideouts
| Action | Status | How | Test |
|---|---|---|---|
| Attack the camp | works | walk into the camp or strike a man (`Hideouts/HideoutPresence`) | play:hideout (`20261020_012511`, integration 0af8029) |
| Send troops | works (was missing; fixed) | in the camp's ring, "Send the men in (N%)" at one of your men: native's send_troops, its six-hour wait over the world, its result (`Hideouts/HideoutOrders`) | play:hideoutorders (`20261021_074217`) |
| Wait for nightfall / morning | works (was missing; fixed) | T in the camp's ring: native's hideout wait over the world, then back to the camp | play:hideoutorders (`20261021_074217`) |
| The boss: walk-out, talk, duel or all-in | works (was missing; fixed) | once the other camp men are down everyone else stands, the boss walks up, native's words and answers; the duel decides the raid (the camp surrenders, or the raid is lost); all-in otherwise (`Hideouts/HideoutBoss`, OpenWorldBattles.StandAllBut) | play:hideoutboss (`20261021_094951`) |

### Sieges (Sieges lane)
| Action | Status | How | Test |
|---|---|---|---|
| Besiege, siege camp, lift | pending (B) | gates (vc6_realm), `menu_siege_strategies` over the world | play:realm, siegecampaign |
| Lead the assault, take the settlement | pending | `Sieges/CampaignAssault`, lord's hall fight | siegecampaign |
| Order troops, break out, ambush, request parley | untested | native strategy options only | none |
| Sally out in place | missing | the native mission is let through | none |
| Defend a besieged town from inside | missing | entering a besieged settlement is refused | none |
| Naval blockade | missing | none | none |

### War Sails: ports, ships, the sea (Ships lane)
| Action | Status | How | Test |
|---|---|---|---|
| Set sail, go ashore, call the fleet | pending | Ctrl+B (`Naval/ShoreLaunch`, embark_anywhere) | play:embark (queued) |
| Sail (helm), river pilot, portage | pending | helm view, Ctrl+R | navalplay, play:riverships, play:portage (queued) |
| Sea battle and boarding | pending | `Naval/NavalFight` (naval_battles) | play:navalbattle (queued) |
| Fleet screen (manage, inspect) | untested | U over the world | none |
| Port menu: manage the fleet, shipyard (buy, repair, upgrade), trade, set sail | works (was missing; fixed), the shipyard screen to confirm | a harbourmaster at each port town's docks opens War Sails' `port_menu` over the world (`Naval/Harbour`) | play:port: harbourmaster, port menu, trade (`20261021_094951`) |

### Conversations, screens and the campaign
| Action | Status | How | Test |
|---|---|---|---|
| Talk to lords, field meetings | works | `TalkHandler`, map conversations | play:interact, play:talk (A) |
| Barter | works | native barter over the world from a lord's "I have a proposal..." | play:barter (`20261021_051953`) |
| Courtship, marriage, children | pending (D) | native lines, `Properties/Court` | play:courtship |
| Mercenary and vassal service | pending (D) | native lines and notices | play:mercenary, play:vassal, play:notices |
| Issues and quests | works | notables' native lines | people:quest (`20261020_013503`); play:questscroll |
| Companion parties, governors, the council | pending (D) | court lines (phase4_build) | play:clanparty, play:fief, play:council |
| Inventory, party, character, clan, kingdom, quests, encyclopedia | works | native map-bar keys over the world | play:screens, play:kingdom (A) |
| Party screen: upgrade troops, recruit prisoners | works | the screen's own commands, then Done | play:partyscreen (`20261021_000724`) |
| Save and load | works | `Save/SaveService` | play:save, play:saveload (A) |
| Camp, rest, heal | works | `Camp`, `Pacing/CampRest` | play:pacing camp steps (A); play:camp in B |
| Caravans: create | works | native merchant-notable lines | people:caravan (`20261021_114800`) |
| Create a kingdom | untested (talk path) | native governor line; play:realm calls CreateKingdom | play:realm |
| Policies and kingdom decisions | pending (B, D) | kingdom screen, council | play:realm, play:council |

### Fix order (how often a player meets it)
1. **Meeting and attacking parties at will; joining others' battles** -- fixed (`play:hail`, queued).
2. Core-loop breaks from the runs: the arena master, the smithy, the workshop foreman, the quest givers and the dusk
   recast are cast gaps (Towns lane); the town wait (fixed here); play:all's scouts and ambush (integration lane).
3. Hiring companions and mercenaries; the ransom broker; upgrading troops and recruiting prisoners: probes queued.
4. Hideouts: nightfall, send troops and the boss fixed (tests queued).
5. Leaving soldiers behind (fixed); surrender (native's meeting line; test queued).
6. Ships: the port's menu fixed (play:port queued); the ferry and blockades (Ships lane).
7. Buying workshops, creating caravans: probes queued.
8. Sieges: the strategy options, sally-outs and defence from inside, blockades (Sieges lane).
9. Rarer: dungeon prisoner management, waiting in villages and castles, the tournament leaderboard and watching
   (all fixed, tests queued); board games (needs build, proposed to Towns/interiors).

---

## Phase 0: Foundations (one session, before anything fans out)
Everything later needs these, so they land first on `main`.
1. **Branch hygiene.** Merge `claude/naval-dlc-9b4feb` (107 commits ahead) into `main`. `main` becomes the integration
   branch.
2. **Harmony (approved by the user, 2026-10-13).** It's in the install (`Modules/Bannerlord.Harmony`). Add it as a
   dependency for *gameplay* hooks (menus, conversations, state changes). Native byte patches stay as they are.
3. **Campaign mission context.** Make the open-world mission look like a native campaign mission to the code that
   asks (`CampaignMission.Current`, a current `Location`, `Mission.Mode` switching). Native conversation, trade and
   screen code can then run unmodified.
4. **Scope our behaviours.** Today `SubModule.OnMissionBehaviorInitialize` adds `ReachabilityGuard`, `Townsfolk` and
   the rest to *every* mission. Add them only to `cwe_*` scenes before native missions start being reused.
5. **Interaction framework.** Look at an agent or object to get a prompt ("Talk", "Trade", "Enter"), with
   per-target handlers.
6. **Screens over the world.** Push a native screen (inventory, party, character, clan, kingdom, quests, encyclopedia)
   and return cleanly to the running world. Bind the native map-bar keys (I, P, C, L, K, J, N).
7. **Code layout for parallel work.** New gameplay code goes in `src/Gameplay/<Feature>/`. Shared files
   (`SubModule.cs`, `LivingWorld.cs`) get thin registration hooks only, so feature branches rarely conflict.
8. **Gameplay test harness.** `livingnew <town> 1 play:<feature>` scripts a feature from code (talk, trade, fight) and
   records results. This extends the `AutoTestLiving` pattern.

Done when: from a new campaign you can open every native screen and return, and a scripted test proves it.

### Phase 0 status (2026-10-14, branch `claude/phase0-foundations-4231eb`)
Done; `livingnew town_EN1 1 play:all` (run_autotest -Naval -Module CalradiaWorldEngineGameplay) runs every feature
below in one game, ~4 minutes. Code in `src/Gameplay/<Feature>/`; `GameplayHost` is the one entry point.
- **Harmony** (`Gameplay/Patches/GameplayPatches.cs`): one instance, 10 patches, each logged and gated on
  `OpenWorldCampaignContext.Current` (the living world is running):
  - `ConversationManager.OpenMapConversation` and `CampaignMission.OpenConversationMission`: held in the world.
  - `PlayerCaptivity.CaptorParty` setter and `MenuHelper.EncounterOrderAttack`: a transpiler turns every
    `(MapState)ActiveState` / `as MapState` into "the map state under the world".
  - `Mission.EndMission`: only leaving the game ends the world (MBGameManager.EndGame, MissionState, network); any
    gameplay caller is ignored and logged. `EndMissionInternal` is a backstop in case a caller inlined EndMission.
  - `MapState.EnterMenuMode` / `ExitMenuMode` postfixes report to `OpenWorldMenus`.
  - `GameType.IsClanWindowAccessibleAtMission` getter.
  - `SandBoxMissionViews.OpenSimpleMountedPlayerMission`: adds the campaign mission views (that mission name has none).
- **Campaign mission context** (`Gameplay/Context`): `CampaignMissionComponent` (CampaignMission.Current, mode
  switching), `MissionConversationLogic`, our context logic; views: conversation (Gauntlet), conversation camera,
  barter, SP escape menu, options, HUD (with the interaction prompt), equipment views, agent contours,
  `MissionSingleplayerViewHandler` (the map-bar keys), `MissionCampaignView`, our menu view. `Location` is the settlement centre while the player is in one (Phase 1, `SettlementPresence`).
- **MapState.OnTick's work** (`OpenWorldCampaignContext.Before/AfterCampaignTick`, called by CampaignTicker):
  SaveTick (the campaign does not tick while saving), menu tick, generic state menus (not "encounter": in-place
  battles take that), captivity menus, a started battle simulation (headless), campaign time held while a
  non-wait menu or a conversation is open.
- **Menus over the world** (`Gameplay/Menus`): MenuViewContext / NavalMenuViewContext on the mission screen, kept in
  step with the map state's menu as MapScreen does; the leave key takes the leave option; hidden during an
  in-place player battle.
- **Conversations** (`Gameplay/Conversation`): map conversations use the party leader's agent if the world shows it
  within 12 m, else spawn the leader in front of the player; after the talk the menu is refreshed, so the encounter
  goes on natively. Peaceful encounters now do this instead of being closed (OpenWorldBattles); a battle is fought
  in place only when someone in it is at war with the player. Fighting tests ("encounter", "big<N>") skip hostile
  meeting talks.
- **Interaction framework** (`Gameplay/Interaction`): `InteractionHub.Register(IInteractionHandler)`; rides the
  native focus ray and HUD prompt ("[F] Talk"); first handler `TalkHandler` (heroes). **Notables are excluded
  outside a settlement**: their native dialogue reads `Settlement.CurrentSettlement` (an artisan's introduction
  throws). Phase 1's settlement entry must set that context.
- **Save** (`Gameplay/Save/SaveService`): SaveAs / QuickSave, refused mid-conversation, encounter, battle or menu.
- **Scope**: world behaviours only in `cwe_*` scenes (and the engine tests' custom battles, which have no campaign).
- Verified in-game: harmony, context, screens (I, P, C, L, J, N, and K after joining a kingdom), menu
  (army_dispersed shown, time held, Continue closes it), interact, talk (lord meeting: talk, "I must leave now",
  encounter closed), save (SaveAs + quicksave into a cwe_test_ slot, deleted), captivity (prisoner_wait, moved to a
  town's settlement_wait through the patched setter, escape).
- Found on the way: a talk that ends inside a barter left the mission in Barter mode, and the conversation camera
  then threw every frame (crash). OpenWorldConversations now puts the mode back whenever no talk is running.

### Phase 0 technical notes (static engine research, v1.5.5, 2026-10-13)
Decompiled sources: `<session 179718f5 scratchpad>\decomp155\`.

**Harmony blockers.** These native paths assume MapState is the active state. Patch them first:
- `ConversationManager.OpenMapConversation` does `(ActiveState as MapState).OnMapConversationStarts`, so it throws a
  NullReferenceException. It is reached from `PlayerEncounter.DoMeetingInternal`, `DoPlayerVictory` and
  `DoCaptureHeroes`. Prefix it: spawn the agent and call `SetupAndStartMapConversation(party, agent, Agent.Main)`,
  the way `ConversationMissionLogic` does.
- The `PlayerCaptivity.CaptorParty` setter reads `(ActiveState as MapState).AtMenu`. Use
  `Campaign.Current.CurrentMenuContext != null` instead.
- `MenuHelper`'s battle simulation does `((MapState)ActiveState).StartBattleSimulation()`. Use
  `LastOrDefault<MapState>()` instead.
- `Mission.EndMission` is called by `PassageUsePoint.OnUse`, `LeaveMissionLogic` and `ConversationMissionLogic`. It must
  not end the open world.

**Our tick must also do MapState.OnTick's work:**
- `MenuContext.OnTick(dt)`.
- `SaveHandler.SaveTick()` (internal).
- Generic state menus (`EncounterGameMenuModel.GetGenericStateMenu`).
- Captivity menu activation (`prisoner_wait` / `settlement_wait`).
- Freezing campaign time while a menu is open.

**Menus.** `Campaign.CurrentMenuContext` works while MissionState sits directly on MapState. Show menus with our own
`MenuViewContext` (or `NavalMenuViewContext`) on the mission screen, created and destroyed from postfixes on
`MapState.EnterMenuMode` and `ExitMenuMode`. A menu then covers everything menu-only: recruit, town management, waits
and post-battle.

**Conversations and people:**
- Requirements: `CampaignMission.Current` (`CampaignMissionComponent`), `MissionConversationLogic`,
  `MissionGauntletConversationView` and `MissionConversationCameraView`, and `CharacterObject` agents.
- Natives come from `PlayerEncounter.EnterSettlement` → `LocationComplex` → `MissionLocationLogic` →
  `MissionAgentHandler.SpawnLocationCharacters`.
- `MissionAgentHandler` indexes props once at `EarlyStart` and needs `Settlement.CurrentSettlement`. Re-run
  `GetAllProps` for each streamed settlement.

**Screens.** Pushing `InventoryState`, `PartyState`, `QuestsState`, `KingdomState` or `CharacterDeveloperState` over a
mission and popping back already works natively. To make it work in our world:
- set `Mission.Is*Accessible`;
- patch the Clan getter (`GameType.IsClanWindowAccessibleAtMission` is false);
- note that `CurrentMenuContext` is null while a screen is on top.

**Save and load.** Nothing blocks saving except that `SaveTick` runs only from MapState. Call
`SaveHandler.QuickSaveCurrentGame()` or `SaveAs()` and tick `SaveTick` ourselves. Never save mid-conversation or
mid-battle. Re-open the world after a load.

**Battle aftermath and captivity.** After a fight:
1. Set `PlayerEncounter.CampaignBattleResult`.
2. Call `PlayerEncounter.Update()`. This runs the native commit: loot, XP, renown and `TakePrisonerAction` on the
   player.
3. Handle the captivity menus ourselves.

This replaces `OpenWorldBattles`' hand-rolled roster edits.

**Separate scenes.**
- **Same streaming as settlements:** tournaments, hideouts and interiors (`OpenIndoorMission` locations) use their own
  scenes. Load them as pockets.
- **Pushing a sub-mission instead:** `Mission.Current`, `MissionState.Current` and `CampaignMission.Current` are
  statics nulled on pop. Restore them.
- **Sieges** need the settlement scene's `siege` upgrade level, which holds the engine deployment points, ladders,
  `WallSegment` and `SiegeLane`. `TeamAISiegeComponent` scans scene-wide, so scope it to one settlement.
- **Naval battles** use `NavalMissionState` with naval water (`UsesNavalSimulatedWater`), `NavalShipsLogic.SpawnShip`
  and `PlayerControlledShip`. The 2026-10-13 spike settles how they run in the open world: see Phase 3.

## Phase 1: Core campaign loop
1. **Real people in settlements.** Spawn the native cast from the native `Location`/`LocationCharacter` system at their
   native spots: notables, merchants, tavern keeper, smith, governor, lords, companions, wanderers, guards. The
   current `Townsfolk` stays as ambient crowd. **Done (2026-10-14, branch `claude/silly-goldwasser-e75e7e`,
   `people:all` and `people:town` PASS on the whole-map world)**: see "People and commerce: how it works" below
   (with items 3, 4 and 10).
2. **Interiors.** Doors to the tavern, lord's hall and dungeon load the native interior scene as a streamed "pocket"
   and move you inside. Exiting puts you back at the door. **Done (2026-10-14, branch
   `claude/silly-goldwasser-e75e7e`)**: see "Interiors: how they work" below.

### Interiors: how they work
**What's covered.** Every town and castle on the War Sails map: 133 settlements and 580 doors (tavern, lordshall,
prison, arena, house_1..3 and the War Sails port). They use 54 distinct native interior scenes (data set `interiors2`,
the loader takes the newest set; the first 34-scene set `interiors` is kept). Each settlement picks its scene the
native way: `LocationComplex.GetLocationWithId(id).GetSceneName(Town.GetWallLevel())`, so the lord's hall follows the
wall level. The tavern, hall and dungeon load as the player nears the settlement; the arena, houses and port load
when the player nears their own door.

**Build (offline).** `python -I tools/world/stream_interiors.py <module dir> cwe_naval_full --naval --set=interiors2`
(about 5 s) writes new files only (paths below are the first set's names; `interiors2` writes
`StreamPacks/cwe_naval_full_interiors2/`, 18 MB, `cwe_in2__all_<n>.bin` and `native_interiors2_cwe_naval_full.tsv`,
which also carries `A` rows, each scene's own atmosphere, and `T` rows, the cast's spawn spots):
- `StreamPacks/cwe_naval_world_interiors/<scene>.pack`: piece scenes, 8.7 MB for all 34. Each interior's civilian
  entities (`level_3` + `civilian`; siege and `prison_break` entities are left out) are cut into ~12-entity pieces
  around a local origin at the scene's `sp_player`. Big container groups are split, so no piece holds more than 44
  entities. Scripts are cleaned the way `bake_entities` cleans settlements. `--keep-usables` keeps
  `AnimationPoint`, `Chair` and `UsablePlace` for the cast.
- `NavMeshPrefabs/cwe_in__all_0.bin`: all 34 interior navmeshes (17,586 faces) in one prefab, scene k as face id k.
  There is also one prefab per scene (`cwe_in_<scene>.bin`) as a fallback.
- `StreamPacks/.../<scene>.floor`: the seven `*_dungeon_stealth` dungeons stand on scene terrain (about 80% of
  their navmesh lies on it), and terrain can't be copied into another scene. Their floor is sampled into a 1 m
  height grid under the navmesh, plus the terrain's first layer texture.
- `native_interiors_cwe_naval_world.tsv`: the manifest.
  - `S`/`P` rows: scenes and pieces.
  - `M` rows: spawn props, usable points and exits in local coordinates.
  - `N` rows: combined-navmesh ids.
  - `L` rows: each settlement's scene per wall level and its door frame. The door frame comes from the town's
    `_barrier_passage_tavern` / `_castle` / `_prison` prop rows. Their `passage_use_point` child carries
    `PassageUsePoint.ToLocationId`.

**Runtime** (`src/Gameplay/Interiors/`, registered by one line in `SubModule`):
- **Where the pocket goes.** Interiors sit **high above the settlement's own centre**: ground + 400 m for the
  tavern, + 600 m for the lord's hall, + 800 m for the dungeon. They are hidden until the player is inside.
  - Not off-map: the campaign party, terrain cells and settlement streaming all follow the player's x, y. An
    off-map pocket would unload the town and move the party on the map.
  - Not underground: the world's sea level (26.9 m) would put most settlements' underground under water.
- **Loading.** Within 350 m of a settlement's doors, its interiors are unpacked on a worker thread and copied into
  the world by `NativeSettlementLoader.ReadAndCopy` (the settlements' own read/copy/deferred-body code). This only
  uses what the settlements left of the 4 ms per-frame streaming budget.
  - Meshes and shaders are preloaded while the interior is still hidden.
  - Dungeon floors are built as mesh tiles with collision (CellStreamer's method).
  - Interiors are removed, 3 pieces a frame, beyond 600 m. Their unpacked folders are deleted then.
- **Navmesh.** `ImportNavigationMeshPrefab` costs ~1 s on the whole-map navmesh (3.55M faces) whatever the prefab's
  size, and attaching one scene's faces costs 30-60 ms (a pass over every face). So both happen once, as the mission
  starts: ~0.85 s import, then the attaches.
  - Each scene's faces hang on their own entity. A pocket moves that entity with `SetGlobalFrame` +
    `UpdateAttachedNavigationMeshFaces` (0.2-0.4 ms; the faces follow, as War Sails ship decks do).
  - So every interior has walkable AI navmesh and no import ever happens in play.
- **Entering and leaving.**
  - `Enter` teleports the player to the interior's `sp_player` and shows it (0.3-16 ms).
  - `Exit` (Ctrl+E, "Leave" on the interior's exit door `_barrier_passage_center`) puts the player 1.5 m outside
    the door they came in by, on the use-point side, facing away, at the navmesh's height within 1.5 m of the door's
    level (the physics ground can be an awning: town_V1's dungeon door). Where there's no navmesh right in front (a
    port gate at the town's edge), it searches up to 6 m out and 2 m to either side.
  - Riders are refused, as native doors refuse them.
  - If the interior isn't ready yet, `Enter` returns `Loading` and moves the player inside once it is (with a 12 ms
    budget meanwhile).

**API for later sessions** (`Gameplay.Interiors.Interiors`):
- `Enter(settlementId, "tavern"|"lordshall"|"prison")` returns `Entered` / `Loading` / `Mounted` / `Unavailable`.
- `Exit()`, `IsInside`, and the events `Entered` / `Exited`.
- `Current` returns an `InteriorInfo`:
  - settlement, location and scene;
  - the pocket frame, `Entry`, `ExitDoor` and `OutsideDoor`;
  - `Entities` (the copied piece roots, scripts and all);
  - `NavFaceId`;
  - `Spots`: every `sp_*` prop, usable point and exit in world frames, e.g. `SpotsNamed("sp_tavernkeeper")` or
    `SpotsNamed("npc_common")`.
- `Loaded(settlement, location)` and `IsReady(...)` work the same way for an interior that's loaded but not entered.
- `DoorNear(position, radius)` and `DoorOf(passageEntity)` map a town's `PassageUsePoint` to (settlement, location).
  The Phase 0 "Enter" interaction handler should call `Enter` with that. Native `PassageUsePoint.OnUse` would end
  the mission, and it's disabled anyway without a `LocationEncounter`. `DoorFrame(...)` gives the door frame.
- The cast (item 1) goes at `Spots`, through `LocationCharacters`.

**Test.** `run_autotest.ps1 -Mode "livingnew town_EN1 1 interiors [castle:<id>] [sweep:<ids>|sweep:none] [shots]" -Naval`
runs `AutoTestInteriors`.
- **Settlements:** town_EN1, the nearest castle, then 4 more towns, each bringing a tavern scene not seen yet.
- **For every door:**
  1. Stand outside it and `Enter`.
  2. Check the player is at the entry on the interior navmesh.
  3. Check a path runs from the entry to the farthest spot, and an AI townsman walks it for 8 s.
  4. Check the player stays on the floor.
  5. `Exit` and check the player is back outside the door on navmesh.
- **Recorded:** the worst frame in the 3 s after each entry and exit, with when each slow frame happened, and memory
  over three unload/reload cycles.
- **Passes when** every check holds and no frame in the second after an entry reaches 100 ms. The worst frame in
  the whole 3 s window is reported too.
- The test hero walks: native doors refuse riders, and the player controller rewrites a scripted dismount every
  frame.

**Results.** Runs 2-5 (2026-10-14) cover town_EN1, castle_EN9, town_B4 (Battania), town_S3 (Sturgia), town_V2
(Vlandia) and town_N2 (Nord): every scene family except the Aserai and Khuzait ones.
- **Run 5, final code: `INTERIORS PASS`.** 17 of 17 interiors entered and left; every check passed.
  - `Enter` took 0.3-1 ms, or 6-12 ms the first time.
  - The worst frame in the second after an entry was 24-81 ms. The 81 ms was the town_B4 tavern: the second frame
    after showing it, every run (81-103 ms before meshes and shaders were preloaded while hidden).
  - The worst frame after an exit was 23-64 ms.
  - Run 4 had one 238 ms frame 2.3 s after entering town_S3's hall, with the interior loader idle. It was a world
    hitch, not the entry; the verdict only judges the first second after `Enter`.
- **AI:** walkers covered 1.5-31 m in 8 s in every interior, including stairs (+6.5 m in the empire hall, +4.5 m in
  the Nord keep). Dungeon paths run 128-258 m. The player stays on the rebuilt dungeon floors (no fall in 8 s).
- **Loading:**
  - CPU time per interior: 0.2-0.6 s for a tavern or hall, 1.2-4.6 s for a dungeon (155-260 pieces).
  - Interiors only get budget left over by the town, so they are ready 20-190 s after arriving. `Enter` before
    that returns `Loading` and goes in when ready.
  - Worst piece: 67-93 ms on a first visit (first-time resource loads, as for settlements); 23-31 ms once cached.
    Stream option `interiorprewarm` (an `<world>_interiors__prewarm` scene read at start, not measured yet) is the
    knob if that matters.
  - The one-time navmesh import and attach at mission start: ~0.85 s plus ~1.4 s.
- **Memory:** a town's three interiors (town_N2: Nord tavern, keep and dungeon) take about 45-50 MB of private
  memory. That's the median of three unload/reload cycles; single samples swing ±100 MB with the world's own
  streaming.
- The packs are 8.7 MB on disk. Unpacked pieces exist only while a settlement's interiors are loaded.

**Lighting** (`InteriorLighting`, 2026-10-14). Inside an indoor pocket the world takes the scene's own atmosphere
(`A` rows: sun off, sky, fog, ambient, exposure, bloom, colour grade, time of day, no rain, indoor flag) through the
live setters, in 0.02-1.6 ms; the world's block comes back on exit (0-0.15 ms). The arena is an outdoor scene and
keeps the world's light. Torches and candles keep their fire: a Harmony prefix on `LightCycle.OnInit` sets
`alwaysBurn` while an indoor piece is copied. (The first version flipped the live world scene's indoor flag, a raw
byte write per piece while the render threads read it. Two crash dialogs with no trace anywhere came during interior
streaming at mission start; it was replaced on suspicion. See the reruns below.)

**Doors** go through Phase 0's interaction framework (`DoorHandler`): "Enter the tavern / lord's hall / dungeon /
arena / house / port" on a town's `PassageUsePoint`, "Leave" on the interior's exit. The hub takes the use key for
usable objects the player can't use natively. Every interior in the reruns below was entered through it.

**Reruns on the whole-map world `cwe_naval_full` (2026-10-14 evening, `interiors2`, people on):**
- **Regression** (`livingnew town_EN1 1 interiors shots`: town_EN1, castle_EN9, town_B4, town_S3, town_V1, town_N2):
  36 interiors entered through the door. Worst frame in the second after an entry 89 ms (the town_B4 tavern, as
  before), after an exit 64 ms; `Enter` 3.9-16 ms. Memory: town_N2's seven interiors take 38 MB (median of three
  cycles). One failure, fixed since: town_V1's dungeon exit landed on an awning 2.3 m above the navmesh.
- **Aserai and Khuzait** (`livingnew town_A1 1 interiors castle:castle_K1 sweep:town_K1 shots`, people off for a
  crash bisect): 17 interiors, worst entry frame 59 ms, exit 30 ms, worst piece 30 ms; town_K1's seven interiors take
  65 MB. One failure, fixed since: town_A1's port gate has no navmesh right in front (search widened).
  - Rerun with people on and the `LightCycle` fix (22:11-22:21): no crash; 17 interiors, worst entry frame 60 ms,
    exit 41 ms, worst piece 44 ms; town_K1's interiors 47 MB. The port exit then landed on navmesh but 6.1 m out
    (the search went straight out before trying aside). It now takes the nearest navmesh point in front (commit
    28a6d2b). That gate genuinely has none nearer: 6.1 m is the nearest, and the test allows 6.8 m.
  - **Final rerun (22:35): `INTERIORS PASS`**: 17 of 17, no failures, no crash, worst entry frame 52 ms, exit 32 ms.
- Worst piece: one 406 ms first-visit piece (`nord_keep_interior_lv1__0023`, hidden, not during an entry). The stream
  option `interiorprewarm` is the knob if it matters.
- **GPU reset check:** the one `nvlddmkm` 153 event (10:11:43, at town_N2) predates these runs. None since, over
  every run of this turn.

**Open:**
- The two trace-less crash dialogs (see Lighting). None in the three runs since the fix (A/K sweep twice with people
  on, `people:all`), but too few runs to call it closed.
- town_V1's dungeon exit fix (navmesh height) hasn't been rerun in the 36-door regression yet.
- `interiorprewarm` not measured.

### 2b. Seamless portal doors: design (user, 2026-10-14; static research, nothing run in game yet)
**Goal.** No loading and no visible teleport. You open the tavern, hall or dungeon door like a town gate and walk in:
- the door swings open with sound;
- the doorway shows the real interior pocket live;
- crossing the threshold is an instant, exactly aligned move: the player and camera are mapped door to door, with no
  fade, and lighting, sound and ambience stay continuous;
- the same on the way out, and for AI agents crossing.

**Verdict: feasible with managed engine APIs only.** No Harmony patch, shader or new native call is needed for the
view itself. The hard parts are lighting, the third-person camera and doors that are part of the building mesh, not
the rendering. (Decompiled code: v1.5.5 TaleWorlds.Engine, MountAndBlade(.View), SandBox.View, NavalDLC.)

**1. A second live view of the world scene into a texture.**
- `Texture.CreateRenderTarget(name, w, h, autoMipmaps, isTableau, ...)`, `SceneView.CreateSceneView()`, `SetScene`,
  `SetCamera`, `View.SetRenderTarget`, `SetAutoDepthTargetCreation(true)`. `SceneTableau.CreateTexture` is exactly
  this recipe.
- A view of the *same* scene: the engine script `CameraDisplay` builds one on its entity's own scene. That is the
  only shipped example, and it is never enabled in game, so **verify first**.
- `MapConversationTableau` renders a second full deferred scene every frame (postfx and a focused shadow map), so a
  second render per frame is normal for the engine.
- Render target on a 3D mesh: proven. Banner render targets go on world meshes through
  `Material.SetTexture(DiffuseMap, rt)`. The doorway quad is `Mesh.CreateMeshWithMaterial` + `AddTriangle` with an
  unlit material (`Shader.GetFromResource("no_shading")`, a world-space, diffuse-times-mesh-colour shader; check it
  in the 3D pass).
- Cost levers:
  - 512x1024 target;
  - `SetSceneUsesShadows(false)`, or `SetFocusedShadowmap(true, pocket centre, ~15 m)`;
  - `SetPointlightResolutionMultiplier(0)`, a minimal postfx mask, no skybox, far plane ~40 m;
  - `SetEnable` only within ~12 m of a door that is on screen.
- Estimate: **~1-2.5 ms while near a door, 0 otherwise** (unmeasured). Don't render every Nth frame, because the
  parallax would visibly lag. A strongly negative `SetRenderOrder` should render it before the main view (as
  `VideoPlaybackScreen` does).

**2. Clipping and projection: an off-axis frustum, not an oblique plane.**
- Use `Camera.SetViewVolume(perspective, left, right, bottom, top, near, far)`. The camera looks along the interior
  door's normal and sits at `M * (main camera position)`.
- Near = its distance to the interior door plane. Left/right/bottom/top = the doorway rectangle in camera space.
- The near plane then lies exactly on the door plane, so nothing between the eye and the door is drawn.
- The render target maps 1:1 onto the door quad's 0..1 UVs, perspective-correct, with no screen-space shader.
- Check the left/right/bottom/top convention offline: compare `GetViewProjMatrix` after `SetFovVertical` with the
  equivalent `SetViewVolume`.
- `GameEntity.SetCustomClipPlane` (hardware clip, used by War Sails ship parts) can clip the player's own body at the
  plane while crossing.

**3. Alignment per door.**
- E = the exterior door frame (the manifest's `L` row). I = the pocket frame times the interior exit
  `_barrier_passage_center`. The map is **M = I * Rz(pi) * inverse(E)**, applied to the position, `LookDirection`
  and the camera frame.
- The passage prefabs carry no door geometry: an editor barrier, a ray-only collider and a use point 0.8 m out. They
  were placed by hand near the door, so their frames are approximate.
- Refine both planes offline in `stream_interiors.py`: snap each passage to the navmesh boundary edge in its doorway.
  That gives the floor line and the width, and the player can't walk past it, so it is the true threshold.
- Size the quad to the smaller aperture (usually the interior one, mapped through M). Interior walls are mostly
  single-sided, so a larger quad would show the void.

**4. Door leaf and sound.**
- Most town doors are part of the building mesh. In `native_props_cwe_naval_full.tsv`:

  | Passage | Door prop within 3 m |
  |---|---|
  | tavern | 2 of 57 |
  | house | 9 of 150 |
  | castle | 36 of 134 |
  | prison | 43 of 133 |
  | port | 31 of 33 |

- So put the portal quad 1-2 cm in front of the baked door and add our own leaf, swung per tick about its hinge.
  The native animated `arabian_towerdoor_anim_a` (skeleton `door_test`, `door_opening`/`door_closing`, as driven by
  `CastleGate`) also works where it fits.
- Sounds: `event:/mission/movement/foley/door_open` / `door_close` (`SoundManager.StartOneShotEvent`).
- Ambience: start the interior bed (`event:/mission/ambient/area/interior/tavern|keep|dungeon`) and its reverb at
  the exterior door as you approach, and crossfade. The listener follows the camera, so it moves with the crossing.

**5. AI crossing.**
- The navmesh can't link faces that are far apart. `MergeFacesWithId` / `SwapFaceConnectionsWithID` /
  `AttachNavigationMeshFaces` only join face groups that touch (siege towers, ladders, War Sails boarding bridges).
- So agents walk to the exterior plane, cross with `Agent.TeleportToPosition` through the same M, and get their
  target re-issued inside. Vanilla fades them out at passages instead.
- A true navmesh "wormhole" edge would mean reverse-engineering the native graph. That's not worth it.

**Risks.**
1. **Lighting.** The atmosphere is one setting per scene, not per view.
   - The portal shows the interior under the world's sun until crossing. It needs a focused shadow map on the
     pocket, or the sun lights the room through its roof.
   - The switch to the interior atmosphere at the threshold should blend over the last 1-2 m (the live setters
     already exist in `InteriorLighting`).
   - Tonemapping would apply twice; render the portal without postfx.
2. **Third-person camera.** It trails ~2 m behind the player, so it would sit in the void behind the interior door
   right after the move. Keep the camera in exterior coordinates until it crosses the plane itself (a `MissionScreen`
   Harmony patch). First person has no issue.
3. **Pockets stay visible from below.** They hang at +400 m in the main view too: a speck if you look straight up.
   There is no per-view visibility mask.

**Plan (turn 3b).**
1. Spike: a same-scene `SceneView` into a render target on a quad at one tavern door. Measure GPU and CPU per frame.
   Check the `SetViewVolume` convention and the `no_shading` shader in 3D.
2. Offline door planes (navmesh boundary snap) and M per door, written to the manifest.
3. Crossing for the player: the agent and the camera mapped by M in the same frame, the clip plane on the body, and
   the atmosphere blend.
4. Leaf, sound and ambience crossfade.
5. AI two-leg routing.
6. Test: walk through 30+ doors unattended. Check no frame over 50 ms at the crossing, the camera continuous (pose
   error < 1 cm and < 0.5 deg after the map), and AI crossings.

**Fallback (same alignment, no live view).** The door opens onto a dark doorway: a black unlit quad or a 1 m
vestibule mesh. At the plane, an exact M-mapped move with no fade; the interior side stays dim for ~0.2 s while the
atmosphere blends. It costs nothing to render, and the dark threshold hides the lighting switch. Middle ground: render
the view once on demand (`SetRenderOnDemand`) as a static picture in the doorway. It's cheap, but the parallax is
wrong.

**Status (turn 3b, 2026-10-15; `src/Gameplay/Interiors/PortalDoors.cs`, test `AutoTestPortal`): the fallback works; the live view
crashes.**
- **Built: walking through a door is the only way in and out of a ready interior.**
  - Each door pair is two portal planes. The outside plane is the town's door; the inside plane is the interior's
    exit door. Each sits where a walker can still reach in front of what it would bump into: rays from the passage,
    pulled back to the navmesh's reach less 0.45 m.
  - The rigid map M (half a turn) carries whatever crosses one plane to the other in the same frame:
    - the player's position, look and moving direction;
    - the camera's bearing, smoothed target, speed and frame;
    - AI walkers (`PortalDoors.WalkThrough`).
  - The moved player lands 8 cm past the far plane, and won't flip back within 0.4 s without a real step.
  - The trailing third-person camera is drawn from the matching spot on the old side until it has come through
    itself, so there is no cut. The doorway shows the player walking in.
    - A Harmony postfix on `MissionScreen.UpdateCamera` does this. A prefix on `Scene.BoxCastOnlyForCamera` lets the
      camera ignore walls near the doorway.
  - The scene's lighting is one for every view, so it switches (`InteriorLighting`) once the camera is through:
    ~2 s after the player crosses at walking pace.
  - The pocket of the door you're near is shown. A door leaf (`hut_door_a`, without its body, scaled to the doorway)
    swings out with `door_open` / `door_close` within 4.5 m. The doorway itself is a dark quad.
  - "Enter" / "Leave" stay as a fallback interaction (doorways a walker can't reach). `Interiors.Enter` / `Exit` stay
    as the API.
  - Tunables live in the module's `portal.txt`: `clearance`, `nav_margin`, `width`, `height`, `leaf`, `leaf_prefab`,
    `live_view`, `view_mode`, `shadows`, `postfx`, `shader`, `quads`, `enabled`.
- **Results (town_EN1 tavern, hall, dungeon; town_B4: see the run below):** the last run, 2026-10-15 00:29, on the final code. The player is walked by the test; the townsman walks for real.
  - **Crossings with no cut:**
    - town_EN1 tavern, in and out; town_EN1 lord's hall, in and out; town_B4 tavern, in.
    - Worst frame from 0.5 s before to 1 s after a crossing: 18-32 ms. The crossing itself costs 0.1-17 ms; the
      17 ms is `OutsideDoor`'s navmesh search going in, which can be precomputed.
    - The drawn camera's largest step between two frames, through M: 0.34-0.42 m at walking pace (a frame's walk is
      ~0.06 m). Going into the tavern it was 0.81 m, one frame after the crossing, every run. At town_B4 it was 1.39 m,
      but 2 s before the crossing.
    - Screenshot pairs (the last frame before and the first after) show the same picture: the camera stays on the
      side it was on and the player walks on through the doorway. They are in the shared notes folder,
      `portal-shots/`.
  - **AI:** a townsman walked in and out of all four doors tried (EN1 tavern, hall, dungeon; B4 tavern) in 3-5 s
    each way, through the same planes.
  - **Not passing:**
    - The test's stepped player could not reach the plane of town_EN1's dungeon going in, or town_B4's tavern exit
      going out: it stopped 0.57 m short. The townsman crossed both. So it is the test's stepping, but a real
      player's reach there is unverified.
    - "Enter" / "Leave" stay on every door as the fallback.
    - So the done-criterion (tavern, hall and dungeon in two towns, no cut, no frame over 50 ms) is met for 5 of 12
      player crossings and 8 of 8 AI crossings. No frame went over 50 ms.
- **Live doorway view: crashes.** Both forms crashed the game within a frame of the first render of the world scene
  into a render target:
  - a `SceneView` on the mission scene;
  - a `TableauView.AddTableau` with `MapConversationTableau`'s setup callback.
  - Separately, `no_shading` on the doorway quad froze the game.
  - So the dark doorway is the default, the plan's fallback. Next for the live view:
    1. try a minimal view (no shadows, no postfx, `SetRenderOnDemand` once) to find what crashes;
    2. else a second scene holding only the pocket's meshes (as the tableaus do) instead of the world scene.
- **Doorway looks instead of the black quad** (branch `claude/doorway-view`; `Gameplay/Interiors/DoorwayLooks.cs`;
  `portal.txt` key `doorway=still|warm|dark`, default still):
  - **From the street:** a still of the room, captured once per interior scene by `interiors doorstills`. The capture
    uses the main camera, not a second view: it points through the exit door with the live doorway's own off-axis
    frustum, from a standard spot 3 m outside the door. The HUD and the player are hidden, the exposure settles for
    1.5 s, then a screenshot is scaled, warmed and vignetted into `DoorStills/doorstill_<scene>.png` in the data
    module. Copy them into `CalradiaWorldEngine/DoorStills` to ship them (the build copies that folder).
  - Until a scene has a still: a warm, candle-lit gradient (a glow low in the middle, dark ceiling and walls, a lighter
    floor).
  - **From the room:** daylight (sky over a ground band at eye height), tinted and dimmed with the hour: blue and dim
    at night, warm at dawn and dusk.
  - Both glow by themselves through the engine's own `self_illumination` material flag (a copy of the default
    material, black albedo, the look in the second diffuse slot, glow = the mesh's vector argument w). So the street's
    sun and shadow don't paint them. Tunables: `still_glow`, `warm_glow`, `day_glow`, `night_glow`, `still_vignette`,
    `still_eye_back`, `still_eye_height`, `still_settle`.
  - **Check in game:**
    - The self-lit variant may compile on first use: watch the frame at the first door.
    - The glow strengths are guesses (1.0 / 0.8 / 1.6 / 0.12).
    - A capture whose camera sits in the wall, or whose room is culled, comes out flat. The test rejects it (spread
      under 3) and the warm gradient stays; try a smaller `still_eye_back`.
    - A still is one viewpoint, so it has no parallax up close.
  - **In game (2026-10-17):**
    - `interiors doorstills`: 22 of 22 stills of the inn, hall and dungeon of every culture (8 settlements, ~13 min),
      in `CalradiaWorldEngine/DoorStills`. 10 scenes are left for a later run (the arena, houses, port, and the other
      halls' wall levels keep the warm gradient). The campaign message log leaked into the first captures and was
      cleaned out offline; captures now hide the global layers too.
    - The self-lit glow alone drew black. The look is now also the albedo, so the scene lights it, and town_EN1's lord's
      hall doorway shows the hall's carpet from the street.
    - From inside, the daylight panel glowed near white: lowered to `day_glow` 0.6 and `night_glow` 0.05, not yet seen
      in game.
    - **Open:**
      - The native door leaves (the hall's big doors, the tavern's) stay shut around the opening, and our own leaf
        covers the tavern's doorway until it swings open.
      - The portal test's failures are the known ones: the 0.86 m camera step at town_EN1's tavern, and the dungeon
        walk not crossing.
  - **Doorway 2** (branch `claude/doorway-2`, code only, not yet run in game):
    - **The game's doors shut around the opening.** Those doors are part of the building meshes (no separate prop to
      hide), so the picture now goes on the door's own face. A grid of rays from the portal plane (8 cm cells,
      4.8 x 5.2 m) finds the flat face joined to the doorway's middle (depth steps under 3 cm). The picture is built
      from strips of those cells, 2 cm in front of the face, so arches are covered too.
      - A door flush with its wall (the face runs off the grid), a small face or an open archway keeps the old
        rectangle.
      - The same applies inside, on the exit door (daylight).
      - `portal.txt`: `face=0|1`, `face_cell`, `face_step`. The log line "faces in N ms" gives the measuring cost per
        door (about 8k rays).
    - **Our leaf:** off by default (`leaf=1` brings it back). The picture on the door's face is the open door.
    - **Dungeon walk-in:** the invisible `_barrier_passage_*` bodies stop the player's agent before the door
      (town_EN1's dungeon: 1.1 m short). The door rays started inside them and missed them. A barrier probe (rays from
      3 m out, any body, kept only if the hit entity or a parent is a barrier) puts the plane `barrier_margin` (0.55 m)
      in front of the barrier.
    - **Camera step (0.86 m at the tavern, +0.08 s):** most likely the native camera snapping in at once when its wall
      collision comes back after the crossing.
      - For 1.5 s after a crossing the camera may come in by at most 0.2 m a frame (`camera_ease_step`,
        `camera_ease_seconds`).
      - The first 45 frames are logged ("portal doors: camera +..."), to confirm the cause.
    - **Stills:** the capture now goes through the measured face (its size and offset), so stills fit the face they
      go on. The 22 stills from 2026-10-17 were taken through the old 1.5 x 2.4 m rectangle and are stretched onto the
      measured faces until recaptured.
    - **Next slot:**
      1. `livingnew town_EN1 1 portal shots`: the faces, the dungeon crossing, the camera trace (~6 min).
      2. `livingnew town_EN1 1 interiors doorstills:all stills_max:14`: recaptures the 22 core stills and adds the 10
         left over (other halls' wall levels), through the faces (~20-25 min).
      3. Later: `doorstills doors:arena,port,house_1,house_2,house_3` for the arenas, ports and houses.
  - **Doorway 3: a live-feeling doorway without a second view** (branch `claude/doorway-3`, which carries doorway-2;
    `portal.txt` `doorway_live=1`, off by default; not yet run in game):
    - **Options weighed** (no native code caves, no second render view):
      - Refreshing the still from the main camera while you can't see the doorway: rejected. The main view would show
        that frame, and a screenshot costs its frame about 1 s.
      - Stills by time of day: little value, since the rooms are candlelit.
      - Native parallax occlusion mapping (the standard shader has it: `USE_PARALLAXMAPPING`, POM from a height map):
        promising, but its height-map slot, its per-mesh amount and whether the old material flags reach the modern
        shader are unknown. A spike for later.
    - **Chosen: a managed parallax window.**
      - Each time the camera has moved 3 cm (`live_step`), within 20 m of the door (`live_range`) and in front of it,
        the active doorway's mesh is rewritten in place: `ClearMesh`, the same strips, new uvs.
      - The uvs project the still as if it hung `live_depth` m (4) behind the door's face, mapped back through the
        capture's own viewer. Through the door you see more of the room's left side as you step right, and the room
        slides against the door's edges as you approach.
      - From inside, the street is projected 30 m out (`live_day_depth`), so its horizon stays at eye height.
      - It is exact (an affine map of the face, per-vertex uvs); uvs are clamped at the still's edges.
      - Plus a firelight flicker on stills seen from the street: brightness wavers ±5% (`live_flicker`).
      - A failed rebuild turns the live window off for the session, with a log line.
    - **Test:** `livingnew town_EN1 1 portal shots` with `-RunFiles "portal.txt=doorway_live=1"`. It records the
      re-projection count per door and fails if there were none.
    - **First run (2026-10-17 16:13):**
      - The live window works: 5 / 400 / 786 re-projections at the tavern, hall and dungeon, no crash.
      - The "0.85 m camera step" is the test's own screenshot. Its frame takes ~1 s and the camera catches up two
        frames later; the trace shows the camera's distance steady at 1.82 m. The test now skips 6 frames after a
        shot.
      - The dungeon barrier probe found the barrier at the passage itself, not in front of it. Something else stops
        the player 0.57 m before the plane. A stuck rule now crosses anyway: pushing into the doorway within 0.9 m
        (`stuck_reach`), facing it, without moving for 0.35 s (`stuck_seconds`).
      - The hall's outside face and the dungeon's faces spilled (flush doors). They now get the rectangle on the door
        itself rather than at the plane.
      - A 70 ms frame at the hall crossing: not explained yet.
    - **Second run (16:31):**
      - The tavern and hall pass both ways, with camera steps of 0.36-0.43 m.
      - The dungeon now crosses through the stuck rule, but the player jumped the 0.6 m gap (camera step 0.73 m).
      - Now the stuck rule also moves that door's crossing plane back to where the player was stopped, so this crossing
        and every later one map without the gap. The pictures stay on the doors (`FaceFrameE` / `FaceFrameI`).
      - The moved distance is logged per door ("crossing plane moved N m back"), ready to bake into the passages later.
    - **Third run (19:15): all 6 player and 6 townsman crossings pass the camera check.**
      - Largest camera step 0.43 m. The dungeon is down to 0.15 m in and 0.34 m out, its planes moved 0.62 m (street)
        and 0.54 m (exit).
      - The one failure was a 62 ms frame at the hall walk-in. It falls in the world's own streaming (town_EN2_port
        finishing, castle_S3 unpacking 158 pieces), not the door. The same frame was 27 ms in run 2.
- **Open:**
  - The outside quad and leaf follow the town's passage prefab, which can sit off its door (the tavern at town_EN1:
    ~0.5 m left and low). The plan's offline snap to the navmesh boundary edge in each doorway is the fix.
  - The lighting switch at the camera's crossing is a step. Blend it over the last metres.
  - The test drives the player in 4 cm steps: a script can't make the player's agent walk (an AI scripted position
    and a null controller with an input vector both did nothing). The townsman walks for real.
- **Regression in this turn:**
  - On merged main (f569709):
    - play:all crashed, and big2000 never fought. Both had one cause: turn 3's widened visit area (see "People and
      commerce").
    - interiors: 36 entered through the door, 35 pass. town_V1's dungeon exit is fixed. The one failure was an AI
      walker stuck in town_N2's house_2; the same check passed in the previous run.
  - On this turn's code, with the fix:
    - play:all: 16 of 17. Escort failed; it also failed in two earlier runs before this turn.
    - big2000: 2000 against 2000 at 22-25 ms a frame.
    - people:all: 8 of 8.

### People and commerce: how it works (items 1, 3, 4, 10; tested 2026-10-14 on cwe_naval_full)
**Context.** Phase 0's `SettlementPresence` makes walking into a settlement the native visit
(`EncounterManager.StartSettlementEncounter`): `Settlement.CurrentSettlement`, `PlayerEncounter.LocationEncounter`,
`LocationComplex.Current`, and `CampaignMission.Current.Location` = centre. Everything below builds on that.

**Who** (`src/Gameplay/People/SettlementPeople.cs`): the visited settlement's `LocationComplex`, filled natively.
- Heroes arrive with the visit itself: `HeroAgentSpawnCampaignBehavior` on `SettlementEntered` puts notables and the
  governor in the centre, the ruler, spouse and party-less lords in the lord's hall, wanderers in the tavern and
  prisoners in the dungeon.
- Everyone else comes from `CampaignEvents.LocationCharactersAreReadyToSpawn`, which only `MissionAgentHandler`
  fires natively (as a town mission opens). Here it is fired once per location per visit, with
  `CampaignMission.Current.Location` set to that location and its free spawn points counted by tag:
  - tavern keeper, barmaid, musicians, ransom broker and mercenary;
  - goods merchants, weaponsmith, armorer, horse trader and blacksmith (by day);
  - guards, townsfolk, workshop workers and notable helpers.

**Where.**
- The world's streamed settlement copies lost both the spawn props' tags and their usable-point scripts.
  `tools/world/settlement_spots.py` expands every spawn prefab of the world's prop rows through its prefab definition:
  `native_spots_<world>.tsv`, 105,517 tagged spots in 469 settlements (452 in town_EN1).
- Interiors carry theirs in `native_interiors_<world>.tsv` "T" rows (`InteriorInfo.SpawnSpots`). An interior's cast
  appears once its pocket is ready.
- A character goes to a random free spot with its `SpecialTargetTag` (`sp_throne` falls back to `sp_king`). Unless
  forced there, it falls back to `npc_common_limited`, then `npc_common`, then any spot: `SpawnWanderingAgent`'s
  order.

**How.** Each agent is built as `MissionAgentHandler.SpawnWanderingAgentWithInitialFrame` builds it:
- the character's `AgentData`, team by relation, `GetAgentSettlementColors`, civilian equipment, no horse;
- its action set and `AfterAgentCreated`;
- 3 a frame.

They stand at their spots. Native walking, daily and alarmed behaviours need `MissionAgentHandler`'s prop index of
`UsablePlace` / `AnimationPoint` machines, which the world copies don't have; that's a world-build follow-up.

**Keeping it in step.**
- Every second each location's character list is compared with the agents: someone who left (a lord rides out, a
  prisoner is ransomed) is removed, and a newcomer is spawned.
- `CampaignMission.Current.Location` follows the player into and out of interiors (tavern, lordshall, prison).
- A Harmony prefix stops `CampaignMissionComponent.OnCharacterLocationChanged`, which natively dereferences a
  `MissionAgentHandler` the world doesn't have.
- Everyone is removed when the visit ends.

**Talking** (`PeopleTalkHandler`): "Talk" on any of the cast through the interaction framework, with the native
dialogue. Heroes keep going through Phase 0's `TalkHandler`.
- **Trade** is the native merchant line ("Let me see what you have for sale..."), which opens `InventoryState` over
  the world.
- **Smithing** is the blacksmith's "I want to use your forge.", which opens `CraftingState`. Its screen calls
  `EndMission` on close; Phase 0's patch keeps the world up.
- **Recruiting**: native volunteers come from the town menu, not from dialogue. So notables with volunteers get a
  line ("I'm looking for people who would follow me..."). When the talk ends, the native `RecruitmentPopup` with
  `RecruitmentVM` opens over the world on the mission screen (`People/Recruitment.cs`). Recruits join the party; the
  escort column is Phase 0's.
- **Quests**: the native issue line ("I heard you may need some help with a problem?") on any notable or lord with
  an issue.

**Test.** `livingnew town_EN1 1 people:<features>` runs `AutoTestPeople`, driven from the application tick so it goes
on under native screens. Features:
- `people`: the visit starts and the centre's cast stands on navmesh;
- `tavern`: through the door, then talk to the tavern keeper;
- `lord`: talk to the lord, if present;
- `prison`;
- `trade`: the trade screen opens over the world and closes;
- `smith`: the smithing screen opens, its EndMission is kept off, and it closes;
- `recruit`: a notable's line opens the popup, and a volunteer joins;
- `quest`: an issue is taken.

`all` runs every feature; `town` is the combined visit: tavern keeper, a merchant, a notable's recruit and the lord.
The test's autosaves (`cwe_test_auto*`) are deleted at the end.

**Results (2026-10-14, whole-map world `cwe_naval_full`, Epicrotea / town_EN1):** `people:all` PASS (8 of 8),
`people:town` PASS. Rerun on the final code (22:24, after the `LightCycle` and exit fixes): `people:all` PASS,
8 of 8; 292 agents spawned over the visit, none without a spot.
- The visit fills every location natively: centre ~160 characters, tavern 29, lord's hall 12, dungeon 16, arena 1.
  About 200-230 agents stood in the centre: 99 townsfolk, 48-72 gang members, 22 soldiers, 17 goods traders,
  6 prison guards, 5 notables, 3 musicians, a horse trader, armorer, weaponsmith and blacksmith.
- Inside the tavern (29 agents): keeper, barmaid, musicians, mercenary, ransom broker, game host and townsfolk. In the
  lord's hall: Lord Sora and 9 guards; in the dungeon: 16 guards. You talk to the keeper and the lord through the doors.
- Frame time with the cast standing in the town: 12.5-13 ms, unchanged.
- **Trade** opened `InventoryState` over the world, which closed again. **Smithing** opened `CraftingState`; its
  `EndMission` was kept off the world. **Recruiting**: the notable's line opened the popup and an Imperial Recruit
  joined (1 to 2 men). **Quest**: "Purchase Stolen Goods" taken from Dogface Nethor; earlier runs took "Overpriced
  Raw Materials". Some issues answer `issue_not_offered` to a new character (rank, renown), as native.
- **Spot table against the world:** the whole-map bake keeps the spawn prefabs' root tags. The table matches the
  world's tagged entities exactly (sp_notable_merchant 10/10, sp_merchant 17/17, sp_guard 5/5, sp_weaponsmith 1/1,
  sp_shop_seller 3/3). It stays needed because the bake still strips the `UsablePlace` / `AnimationPoint` / `Chair`
  scripts native spawning indexes.
- **Fixed on the way:**
  - The visit area: Phase 0's 81 m circle ended Epicrotea's visit before the keep and dungeon doors (130 m). It now
    also covers 40 m round each interior door.
    - The cast only uses spawn spots inside the area. Widening the circle to the farthest spot (135 m) instead made
      the play and big-battle tests' start at the gate a visit, an open encounter: play:all crashed clearing it and
      big2000's attackers never engaged. Reverted in turn 3b.
  - Tests: the hero walks (a faded horse leaves the rider mounted, and doors refuse riders).
  - The tavern game host offers no Talk (its board game needs `MissionBoardGameLogic`).
- **Open:** the cast stands at its spots (native walking, sitting and working need the usable-point scripts back in
  the world build); arena master, port characters and houses are filled but only shown once their pocket loads; the
  crash dialogs during interior streaming at mission start (see Interiors: Lighting). `run_autotest.ps1` now closes
  a game whose log stops for 3 minutes (`STALLED`).
3. **Conversations.** Talk to any hero or notable with the native dialogue system. Peaceful field meetings (lords,
   caravans, bandits demanding tribute) open a conversation instead of being auto-closed, including surrender and
   bribery. **Settlement people: done (2026-10-14)**: the whole native cast talks through the interaction framework
   (see "People and commerce").
4. **Trade, smithing, recruiting.** Merchants open the native trade screen. The smith opens smithing. Notables'
   volunteers go through the native recruit flow, and recruits join and physically follow you. **Done (2026-10-14)**
   for trade, smithing and recruiting (see "People and commerce"); following you is the escort column (item 5).
   - AI lords keep recruiting through the native campaign (they travel to a settlement and buy notables' volunteers).
     When you're nearby, show it: the recruits walk out of the village or town and fall in with the lord's column.
     Villages then visibly feed armies, and you can see an enemy building up (user, 2026-10-13).
5. **Your own party walks with you.** Companions and troops follow as an escort column, using the same `PartyMirror`
   machinery.
   - **Parties look their real size** (user, 2026-10-13). `PartyMirror` shows a leader plus up to 5 troops today.
     Instead, near you a party is its real soldiers, and far away it's a campaign number, with a detail radius
     (distance-based, with slack, not view-based) and a spawn budget per frame. A 300-man army passing by is 300 men.
     The same machinery serves your own column.
   - **Turn 3c results (2026-10-15, cwe_naval_full).**
     - `play:parties` passes every check across runs:
       - your 199 men walk (65 mounted) and follow a 250 m ride over rough ground (formation centres within 120 m);
       - a 300-man lord's party passing at 325 m shows all 300, with 4 banner bearers;
       - 1,104 walkers stay within the 1,500 cap;
       - nothing appeared or vanished in view (1,447 spawns, 1,240 fades);
       - the order bar is up and you are general; the party screen's choice puts the infantry into skirmishers;
         a native Move order (8 m from the point) and Follow me work;
       - banner bearers appear; scouts report parties (e.g. "Saratis' Party (Western Empire), 300 men, 596 m to the
         north-east, coming your way") and are recalled.
     - **Walker cost**, A/B at one spot: 0.25 ms a frame per 100 walkers, standing or marching (fighters cost about
       1.2 ms per 100). Spawning costs 0.7 ms a man.
     - **Gates** (`play:gates`): Epicrotea, Diathma, Seonon and Omor are all connected to the countryside (one
       island), with real routes 457-919 m from inside the gate to 400 m out. Seonon's 1,574 m "detour" was the probe
       points straddling a wall; the ground session confirmed all 266 gates are walkable.
     - **Fixed on the way:**
       - the order bar's placer missed AfterStart when added late, which crashed the game;
       - men in formations need the human AI component;
       - catch-ups were tuned (a cooldown, and any formation following you);
       - recalled scouts are caught up when their way back is blocked.
     - **Fixed (extended turn 3c):** fights with adopted walkers never closed. The diagnostic logging adopted men
       beside fresh spawns showed every adopted man with **no team**: `NewBattle` adopted them before the battle had
       its teams (`StartPlayerFight` / `StartShownBattle` assign them after), so Enlist gave them a null team.
       Adoption now runs after the teams are set (`OpenWorldBattles.AdoptPresent`).
     - **Orders inside fights work** (the same root cause): your men fight in their formations. Formations still on
       the march order charge at the start. Native Hold kept them within 1 m for 8 s while the looters came on, and
       Advance and Charge took. Aftermath was won 12 killed, 2 wounded.
     - **Regression trio (2026-10-15):**
       - `play:all` passes all 18 features, parties and fixes included;
       - interiors: 36 of 36, worst frame after an entry 81 ms;
       - big2000 with the parties on, A/B against `party_presence=0` on the same machine: peak 36-37.5 ms against
         31.7-34.1 ms (about +3 ms at 2,000 against 2,000; your side in formations), otherwise within a few ms. The
         22-25 ms baseline did not reproduce on this machine today, even with the parties off.
     - **Follow-ups (2026-10-15, commit 6bf8454):**
       - **After a fight your men walk on**: the survivors of your party go straight back into the column, in their
         formations, following you. Nobody fades and re-spawns (`PartyPresence.ReturnPlayerMen`). Formations you
         gave orders to during the fight fall in on the march when it ends; orders given outside a fight stay.
       - **Fights adopt only walkers within 200 m** of the fight. A party's far tail fades with it out of reach, and
         its places spawn at the fight like any reserve. Your own men always come. (Looters teleported by a test left
         3 walkers 436 m away; the fight then ended as "escaped".)
       - **Escape**: the fight counts as escaped only when nobody of your side is within 160 m of an enemy. When the
         enemy's last men are running away, it is their rout, not your escape. Routed stragglers out of contact for
         20 s count as fled, however many there are.
       - **Scouts caught (`play:ambush`, in `play:all`)**:
         - mounted Steppe Bandits waited across the scouts' way; the scouts rode blind for the test;
         - 2 ambushes, up to 4 bandits chasing, and the scouts rode home;
         - none fell in that run, so one scout was struck down with a cheat blow;
         - his riderless horse came back to the column after 84 s.
       - Runs:
         - `play:aftermath,escort` all pass: a victory, and the same 13 men march on following you;
         - `defeat` and `fixes` pass;
         - `ambush` passes.
       - **big2000 +3 ms, not formations**: a `fight_formation_limit=0` run (your side out of formations) peaked at
         about 41 ms. That run is not like for like, though: a 171-man lord's party joined on your side (2,170
         against 2,000) and up to 300 men walked nearby. Run-to-run swings from what the living world does (who
         joins, who walks by) are about ±4 ms, so the +3 ms is within that. The limit stays at -1 (everyone in
         formation). A true A/B would need a toggle in the middle of one fight.
       - Loose horses: native routs a riderless horse that wanders straight away, because the open world has no
         mission boundaries. `Mission.CanAgentRout_AdditionalCondition` now keeps a fallen scout's horse, and other
         loose horses leave only out of sight. Changing a troop's formation on the party screen moves the men already
         walking (commit fe55c08).
       - Final `play:all` (2026-10-15 12:37, fe55c08): 17 of 19 pass, no crash. Parties, the whole party following,
         fights with adopted walkers, orders, the survivors walking on, the ambush and the horse home all pass.
     - **Known issues for playtest** (no more fix-and-rerun cycles this turn; regression runs only at milestones):
       - `defeat` (flaky): the player alone against 40 looters ended "escaped" (0 killed) instead of a defeat, so no
         captivity in that run. The escape rule (none of your side within 160 m of an enemy for 8 s) fired, likely
         before the looters reached the player. It passed in the runs just before.
       - `parties`: 2 banner bearers for 3 formations. A Ranged formation of 1 man (a straggler from an earlier test)
         has no bearer: bearers are given only at spawn, not when a man changes formation.
       - Not seen in a run: a scout actually killed by chasers (in every run the scouts outran them; the horse return
         was checked with a cheat blow), and the stuck-horse catch-up.
       - big2000 peak +3 ms with the parties on (within run-to-run noise; see above).
   - Status (turn 3c prep, 2026-10-14): `Gameplay/Party/PartyPresence` replaces
     `PartyMirror` (`battle_settings.txt` `party_presence=1`; 0 brings back the old mirror) and the 24-man escort
     column.
     - **Tiers:** within `party_full_radius` (350 m) a party shows every healthy man, mounted where he has a horse, in
       a march column. Out to `party_thin_radius` (700 m) it shows 3-10 representatives; beyond that, only the campaign
       number. A tier is left only 30% past its radius.
     - **No popping:** a man is spawned, faded or caught up only out of the camera's view cone or beyond 200 m;
       otherwise he waits. A party walking into a town next to you fades, counted apart.
     - **Budget:** `party_spawn_ms` (3 ms of each frame) for spawning; 250 new move targets per half second;
       `world_walkers` (1500) caps the men walking, given to the parties nearest you first (yours first of all).
     - **Battles:** a battle starting in the world enlists the men of its parties already walking there, where they
       stand and with their campaign origins, instead of spawning them again.
     - **Your party:** the whole party follows you (`escort_size`, default -1 = all): companions, then riders, then
       the rest, in ranks 3-12 wide. They run (riders gallop) when more than 8 m from their place, and fall far behind
       only out of sight. They wait outside in formation while you visit a settlement.
     - **Your party under your command at all times** (user, 2026-10-14; `Gameplay/Party/PartyOrders`): the native
       battle order bar and keys work in the world and in in-place fights, and you are your team's general. Your men,
       walking and fighting, are in the formation the party screen chose for their troop type
       (`Campaign.PlayerFormationPreferences`), else their own class.
       - On the march a formation you haven't ordered follows you in a column. An order you give stays until you give
         another.
       - When your fight starts, formations still on the march charge; when it ends they follow you again.
       - During a settlement visit they stop and wait outside.
       - ReachabilityGuard now hands a held formation member back to his formation's orders.
     - **Scouts** (`Gameplay/Party/Scouts`, Y): up to `scouts` (4) riders, cavalry and horse archers first, ride 600 m
       ahead across your path. A scout who sights a party gallops back and reports: who, faction, men, distance and
       compass direction, whether it is coming your way, hostile in red. Y again recalls them to their formations.
     - **Banners:** native banner bearers carry the party's own banner on a pole: lords' parties, caravans and villagers
       one per 100 men (bandits none), your party one per formation. The item is the leader's equipped banner, else
       the culture's.
     - **Test:** `play:parties` covers the player's 200 men following, then a 250 m ride over rough ground with 80%
       of the column within 70 m after 20 s; a 300-man lord's party passing 100 m away showing its 300; two more
       armies of 300 under the walker cap; frame cost per 100 walkers against fighters; and no spawn, fade or catch-up
       in view. It also checks the order bar, the general role, the formations following on the march, a party-screen
       choice (basic infantry put into skirmishers), a native Move order to one formation and "Follow me" back, banner
       bearers, and scouts reporting and recalled.
6. **Battle aftermath.** Run the native `MapEvent` finish: loot screen, XP, renown, influence, prisoners, wounded.
7. **Defeat and captivity.** You are taken prisoner and travel with your captor's party or sit in their dungeon.
   Escape and ransom work as native.
8. **Save and load.** Save from the world: the native save file plus the player's world position. Loading drops you
   back in place. Add autosave on a timer and on entering settlements.
9. **Real-time pacing.** Set the time scale so mirrored parties walk at true walking or riding speed. Rebalance daily
   economy and AI around the slower days (wages, food, recruitment). Waiting or resting in a tavern or camp is the
   only time skip.
   - Recruitment is tuned here, with the rest of the economy: notables' volunteers and garrisons refresh once per
     campaign day, and a day now lasts much longer in real time. Armies must grow at a rate that fits how far they
     can walk, neither stalling nor flooding the map.
   - Status (2026-10-14): verified in play:pacing (see below). Only the clock is slowed: about 47 minutes a day. Every daily
     rate keeps its native ratio to travel, so recruitment needs no retuning for the clock. See "Phase 1 pacing: status".
10. **Quests.** Issue givers through conversation. Quest targets (bandit lairs, people, items) exist physically in the
    world. **Issue givers: done (2026-10-14)**: quests are taken in conversation (see "People and commerce"). Quest
    characters a quest adds to a settlement's locations appear with the rest of the cast. Targets out in the world
    (hideouts, parties) are not done yet.

Done when: a scripted first-hours run covers trading, recruiting, a quest, a won and a lost battle, capture, escape,
and save then load. You also play it for an hour.

### Phase 1 consequences: status (items 5-8, 2026-10-14, branch `claude/phase0-foundations-4231eb`)
Done. `livingnew town_EN1 1 play:firsthours` passes, unattended, in about 6 minutes: the party walks along; a fight is
won and looted; a fight is lost and the player is captured; they escape; the game is saved, quit to the main menu,
loaded, and the world reopens with the player where they saved. `play:all` (15 features) covers Phase 0 too.
- **Battle aftermath (item 6), native.** The player's battle (`OpenWorldBattles`, switch `NativeAftermath`) draws its men
  from the MapEvent's own `PartyGroupTroopSupplier`. Every fall, wound and rout is reported through the agents'
  `PartyGroupAgentOrigin` (`SetKilled`/`SetWounded`/`SetRouted`), and every hit through `OnScoreHit`, as
  `BattleAgentLogic` does in a native battle. Heroes' health comes back from the field. At the end, the result goes in
  `PlayerEncounter.CampaignBattleResult`, the encounter is stepped out of `Begin` (the in-place fight skips the menu's
  first pass), and the `encounter` menu, shown over the world, runs `PlayerEncounter.Update`. That gives native loot
  and prisoner screens, XP (e.g. troops 187 -> 2108 in one fight), renown, captured lords' talks and defeat. The hand-rolled
  roster edits remain only behind `NativeAftermath = false`.
  - Found and fixed on the way: a battle ran for ever when the last enemy stood where no path reached him. The last few
    enemies out of contact for 20 s now count as fled (routed).
- **Defeat and captivity (item 7)** (`Gameplay/Captivity/CaptivityPresence`). After the native defeat the player is a
  prisoner with the native menus (`prisoner_wait` over the world; escape and ransom are native). In the world, the
  player's agent is led behind the captor party under AI control, caught up out of sight; in a settlement, it is in
  its dungeon (`Interiors.Enter(id, "prison")`, else the centre). On release the player has control back.
- **Save and load (item 8)** (`Gameplay/Save`). `OpenWorldSaveBehavior` (a campaign behaviour) saves "in the world"
  and the exact position and facing. After a load the world reopens there. In tests, autosaves go to `cwe_test_`
  saves, deleted at the end, and stale ones from crashed runs are deleted at the start.
  - **Autosave, redesigned (2026-10-14; verified: the interiors sweep passes on cwe_naval_full, worst frame after an entry 89 ms, was 3,722 ms).** A save serializes the whole campaign in
    one frame: 1.4-3.7 s, about 110 gen0 and 40 gen1 GCs, a managed heap of about 800 MB. Autosaving on walking into a
    town froze the walk in, and the interiors sweep failed its frame budget because each interior exit re-entered
    the town.
  - Now an autosave only becomes *due*: from the `AutoSaveInterval` timer, from walking into a settlement, or from
    starting to rest. Requests other than the timer's within 3 minutes of the last autosave are dropped (debounce).
  - It is made at the next natural pause, with a "Saving..." notice first: while a wait menu is open (resting in camp,
    waiting in a town, captivity; the map autosaves during waits too), or on the frame the world comes back from a
    menu, a conversation or a screen. Never mid-walk, never mid-fight.
  - Not done: making the save itself cheaper. Options: a low-latency GC mode around the save, to drop the follow-up
    ~400 ms gen2 frame; fewer allocations would need native save-system changes.
  - Fixed on the way: leaving the world crashed the game (`InteractionHub` removed its callback from an
    already-finalized provider inside `MissionState.OnFinalize`). That was also run 1's crash.
- **Your party walks with you (item 5)** (`Gameplay/Party/EscortColumn`). Companions first, then troops, up to
  `battle_settings.txt` `escort_size` (default 24), in a column two abreast behind the player. They are handed to the
  player's battle (`OpenWorldBattles.Adopt`, with their campaign origins) and form up again afterwards. Not shown while
  captive or inside an interior.
- **Also on this branch (user request, 2026-10-14):**
  - **Settlement context on foot** (`Gameplay/Settlements/SettlementPresence`): walking into a town, castle or village
    is the native visit (`EncounterManager.StartSettlementEncounter`). Settlement.CurrentSettlement, LocationComplex,
    `CampaignMission.Location` = centre; the visit's menu stays unseen and time runs. Notables can be talked to there.
  - **Battle simulation over the world** (`Gameplay/Battle/SimulationView`): "Send troops" shows the map's native
    scoreboard on the mission screen.
  - **Quitting:** the game does quit by itself after a test. Leaving a whole-map world takes ~30 s (managed shutdown ~7 s
    of it); `run_autotest.ps1` killed it at 10 s, and now waits 45 s (`-QuitWaitSeconds`).
- **Static review fixes (2026-10-14, verified: play test `fixes` passes):**
  - EndMission is allowed only on real quit paths (EndGame, CleanStates, the engine's callback, MissionEndTime). The
    old stack walk let doors and mission logics close the world.
  - Each campaign tick hook has its own try/catch, with throttled logs and a decaying error count that backs off
    for 5 s instead of stopping time for good.
  - A map conversation with the player knocked down respawns them, or waits up to 15 s, then lets the encounter go
    on. The end handler is subscribed before the conversation starts.
  - Being knocked down is not a defeat while your side has men standing or in reserve.
  - Saves restore correctly in and around settlements:
    - the visit is taken over on load;
    - inside an interior, the player is saved outside its door;
    - a knocked-down save still counts as in the world;
    - the scene name is saved and checked;
    - pending reopen state is cleared on game start and end.
  - Captivity waits for the dungeon to stream in, then falls back to the town centre after 20 s.
  - A simulation whose scoreboard failed to open still ends.
  - A missing Harmony no longer breaks loading the module.
  - XP is only scored for hits between the fighters of one battle.
- **Campaign pop-ups (2026-10-14, verified: free play shows no Call of the Oceans; the DLC's state matches a click).**
  - In test runs (`Gameplay/Tests/PopupCloser`, from the application tick): inquiries such as War Sails' "Call of the
    Oceans" are answered as a click would. The cancel button is used when there is one, which declines offers like
    "Take me to Ostican now". Scene notifications are hidden. Each one is logged with its title and the option taken.
  - War Sails' "Call of the Oceans" intro, shown after character creation, is off by default, free play included.
    `battle_settings.txt` `story_popups=0`; 1 shows it as native. The DLC's call to show it is replaced
    (`Gameplay/Patches/StoryPopups`, a transpiler on `NavalInitializationCampaignBehavior.OnCharacterCreationIsOver`) by
    taking its Continue unseen. Continue has no action in the DLC, and the method's other work (+6 focus points) runs
    either way, so the state matches a click. "Troubled Waters" (go to Ostican now?) is a real choice and stays native.
  - Other pop-ups are native in free play. `play:fixes` checks that a pop-up over the world takes the input with the mouse cursor, that
    Continue works, and that the input and player control come back afterwards.
- **Turn 2b results (2026-10-14, cwe_naval_full):** all 17 `play:` features pass, the last four on reruns after
  these fixes:
  - **Simulation:** "Done" before the simulation had finished raised the native "Retreat?" pop-up. Once
    finished, a simulation handed to its encounter menu is now ended by the campaign tick. The views do not tick
    under the menu, and the scoreboard read the finished MapEvent.
  - **Test pop-up closer:** it now finds the native query manager and gives a test step 2 s to answer a pop-up
    itself.
  - **Aftermath:** an enemy stuck out of reach is first brought back within reach of the fight once, before he
    counts as fled.
  - **Escort:** the column's catch-up is measured for up to 45 s on rough ground.
- **Big-battle view cost, settled:** big2000 with `battle_view_gate=2` alternated the campaign views and logics on and
  off every 20 s. Frame times match within noise (open / gated: 28.9 / 35.2, 36.1 / 35.8, 33.6 / 31.6, 30.6 / 28.8,
  27.6 / 26.4, 25.6 / 24.0, 23.0 / 21.8 ms). All of them together cost 0.02 ms a frame on the main thread, plus
  0.07-0.3 ms for the per-agent CampaignAgentComponent on the engine's agent thread.
  - Frame time follows the number of fighters: ~29 ms with 4,000 standing, ~22 ms with 1,000.
  - Frames rise late in the battle (36-40 ms) when one side is down to a handful: ~960 men chase 0-6 survivors
    spread over 130 m, with 70+ of them without a target. That is AI and pathing, not the views; the next lever is
    ending a battle sooner when one side is reduced to a few scattered men.
- Not done here: recruiting, trading and quests (Phase 1 people and commerce, the interiors session).
  The loot screen is closed by the tests without taking items (native: the player's choice).

### Phase 1 pacing: status (item 9, 2026-10-14, branch `claude/phase0-foundations-4231eb`)
Verified 2026-10-14 on cwe_naval_full (`play:pacing` passes): 526 moving parties measured over 20 s, median measured/predicted
speed 1.00. Lords 1.42 m/s, bandits 1.60, villagers 1.56, caravans 1.93. A day lasts 47.9 real minutes (46.6
predicted), camp and town waits run a day in 20 s, and walking time comes back after. Two-day KPIs at campaign start:
lords' men -2.4 a party a day (early wars); notables' volunteers +290 a day; garrisons +202 a day; lords walk 2.1 km a
day on average (most of them sit in settlements). Code in `Gameplay/Pacing`,
behind `battle_settings.txt` `pacing=1` (default 0 until the test passes; then the default goes to 1).
- **The arithmetic** (`Campaign.TickMapTime`, `MobileParty.ComputeNextMoveDistance`). At play speed the campaign advances
  0.25 dt a real second, and one dt is 4320 campaign seconds: 0.3 campaign hours a second, a day in 80 s. A party moves
  `Speed x dt` map units, and the world is 50 m a map unit. At time scale T a party walks 12.5 x Speed x T m/s. The
  native speed model gives a 100-man foot party 4.6 x (200/300)^0.4 = 3.9 by day.
- **The time scale.** Walking pace (`pacing_walk_speed`, 1.4 m/s) is T = 0.029 (`RealTimePacing.WalkScale`, computed from the
  live speed model and the world's scale). At that scale:
  - 100 men on foot walk 1.4 m/s (1.05 at night, -25%). A lord's 20 mounted men ride 2.1 m/s (a horse's walk), looters
    1.6 m/s, a fast party with scouting perks about 3 m/s. Ships at sea come out at a few m/s.
  - A campaign day lasts **47 real minutes** (was 80 s at scale 1, 13 min at the old free-play 0.1). A season (21 days)
    is about 16 real hours; a year about 65. Walking 50 km takes about 10 real hours, which is about 12 campaign days.
  - Day and night follow the clock smoothly (the sky is evaluated every frame already).
- **What needs rebalancing: nothing in the campaign models, for the clock.** Only the clock is slowed, not party
  speed. A party still covers the native distance in a campaign day. Daily ticks, wages, food, healing, recruitment,
  garrisons and siege progress all stay native per campaign day, so every rate keeps its native ratio to travel. Armies
  grow exactly as fast as they can walk, which answers the recruitment note below: neither stalling nor flooding,
  relative to the native game.
  - The rejected alternative was a faster clock with party speed scaled down to walking pace (for example T = 0.1 and
    speed x 0.29: 13-minute days). Then a day's march would shrink 3.5x while wages, food and volunteers stayed
    per day. Armies would flood the map relative to how far they can walk, and every daily model would need cutting
    by the same 3.5x.
  - The knobs, if a long run shows otherwise: `VolunteerModel.GetDailyVolunteerProductionProbability` (notables'
    volunteers), `GarrisonRecruitmentCampaignBehavior` (garrisons), and the party wage and food models. None is
    overridden yet.
- **Waiting is the only skip** (`RealTimePacing`, `CampRest`).
  - Outside a wait, `OpenWorldCampaignContext` forces `UnstoppablePlay` every frame, so a fast-forward set by anyone is
    taken back.
  - A native wait menu runs at `pacing_wait_scale` (1) times the map's own fast-forward x4: a day in 20 s, as when
    waiting on the campaign map. Which waits count:
    - **T in a town or castle** (the tavern included; was H, which the world map's "where are we" also used: moved 2026-10-16) is the native "Wait here for some time" (`town_wait_menus`).
      "Stop waiting" goes back to the unseen visit.
    - **T in the field makes camp:** `cwe_camp`, our wait menu, with "Rest until dawn" (ends at 06:00) and "Break camp".
      You can't camp with a hostile party within 400 m, and one coming that close wakes the camp. Not at sea, not in an
      army you don't lead, not as a prisoner.
    - The other native wait menus (captivity, a siege camp, an army's wait) are waits too, so they skip as on the map.
- **play:pacing** (also in `play:all`):
  - the walk scale is applied;
  - the measured day length matches the arithmetic;
  - every moving land party's campaign speed over 20 real seconds, by kind (lords, bandits, caravans, villagers),
    against the speed model's prediction (median measured/predicted 0.75-1.15; median 0.7-3.5 m/s);
  - a forced fast-forward does not take;
  - camp, time skips, then two campaign days of KPIs: lords' men a day and a party a day, km a lord walks a day,
    recruits a km, notables' volunteers, garrisons, the player's gold and food a day;
  - "Rest until dawn" ends at dawn, and walking time comes back;
  - the town's wait skips and "Stop waiting" returns to the unseen visit;
  - the other features run at the launch's time scale whatever the file says.
- **Open: the player's own pace.** The main party's position follows the player's agent: running on foot about 4-5 m/s,
  galloping 10+ m/s. That outpaces every party 2-6x, so the player's wages and food per km are cheaper and a recruiting
  round of villages is quicker than native. Options: leave it (a rider is faster than an army); hold a player who leads
  troops to the escort's walking pace; or scale the player's daily costs. **Your call.**
  - **Pursuit, decided by the user (2026-10-31):** "ai parties should be able to catch up if they realistically could be
    faster than you." Built behind `party_pursuit` (default 0 until a perf run passes; `play:pursuit`, nothing run in game
    yet), `Gameplay/Party/PartyPursuit.cs`. A party the native AI has engaging or fleeing the player moves at
    gait x (native Speed / a 100-man foot party's): gait = a man's run 4.4 m/s to a pack's gallop 9 m/s by riders' share
    squared. By day: 20 horse archers 10.2, 100 cavalry 9, 20 looters 5, 100 infantry 4.4, 300 infantry 3.6. Horses blow as
    the player's do (`HorseWind`). Their men ride with the party in short straight legs; reaching the player is native's
    encounter.
  - **Also decided (2026-10-31), both only with `party_pursuit`, nothing run in game:**
    - The player's run winds him, in a chase or not (`Gameplay/Survival/RunWind.cs`, `party_pursuit_run_wind`): 150 s at
      Athletics 25, 240 s at 100, then a 3 m/s jog until eased off (21 s standing, 42 s walking). A fight hands over to
      combat stamina.
    - Native's engage decision sees his real speed (`Gameplay/Party/PursuitAi.cs`, `party_pursuit_real_speed`): transpilers on
      the two readers in `DefaultMobilePartyAIModel`; the value itself is left alone for its other readers.
- Also open:
  - A village's wait is refused (native: it takes the party out of the village, which the walk-in visit does not
    follow yet).
  - During a wait, mirrored parties move ~200 m/s and catch up by jumps (check how it looks).

## Phase 2: Sieges
1. **Siege camp.** The besieger camp is built outside the walls, and siege engines are built over time following the
   campaign's siege progress.
2. **Assault in place.** Use native siege mission logic on the streamed settlement. Our scenes are the full native
   ones, so the ladders, tower and ram paths and defender positions are already there. Gates open and close for real
   attackers.
3. **Every role.** You can be the attacker or the defender, fight sally-outs, or watch from outside. The fight follows
   on into the lord's hall, then the capture changes ownership.
4. **Village raids** and village defence.

Done when: a scripted siege can be attacked and defended to capture, within the 2,000-man budget.

### Siege design (2026-10-13, branch `claude/amazing-jepsen-586f06`)
Research and a technical spike. Static audit: [SIEGE_AUDIT.md](SIEGE_AUDIT.md). Code: `tools/world/siege_audit.py`,
`tools/world/siege_layer.py`, `CalradiaWorldEngine/src/Gameplay/Sieges/`. Spike result: see the end of this section.

**The data exists; the world drops it.** All 133 towns and castles have the full native siege set in their own scene
at `level_3 siege`: 7 attacker and 4 defender deployment points, 4 ladders, 2 towers, a ram, ranged engines, tower and
ram paths, ladder navmesh faces, wall segments, strategic areas and a battle spawn set. The world bake keeps only the
civilian variant. It also:
- writes every settlement's navmesh faces under id 0, so native AI never sees anyone "inside the castle"
  (face id % 10 == 1);
- leaves out the ladder faces and the tower ditch/soil faces;
- has none of the settlements' scene paths.

**Siege layers.** `siege_layer.py` writes, per settlement, a separate pack holding:
- every siege-only root entity, scripts and script variables included;
- the tower and ram paths, renamed `<id>__<path>`;
- a navmesh prefab with the scripted faces (vertices snapped onto the world navmesh's own).

All 133 layers together are 90 MB (21 MB before the replacement walls were added). A layer is loaded only while its settlement is besieged (`SiegeLayer.Load`, at the
siege's start) and unloaded when the siege ends, so peacetime memory and the world's packs are unchanged.

The layer uses `level_3` because the world bakes level-3 walls. Only 14 settlements really have wall level 3; showing
true wall levels needs per-level wall pieces (follow-up). Once layers are in, `NativeSettlementLoader.SetSiege` must
stop spawning the 's' prop rows: those are the same entities as bare, inert prefabs.

**World-build changes for the next `cwe_naval_world` rebuild:**
- `build_native_scene.bake_settlement_navmesh` keeps the authored interior face ids (`1`, i.e. id % 10 == 1) instead
  of 0. That retires the face-id Harmony patch below.
- `bake_entities.settlement_group` must copy a prefab instance's own root tags into the `cwe_c` / `cwe_cs` tag
  element it adds. Today that element replaces them, and the world loses e.g. every outer gate's `outer_gate`.
- Scripted faces stay out of the bake. The layer attaches the ladders' faces at runtime (4 ids, ~1.4 s). The siege
  tower's alternative ditch / soil / ground faces need care: attached together they cycle the native ladder-queue
  navmesh walk. `NavWalkDepthPatch` now caps it.

#### 1. Camp and engines follow the campaign
The campaign side is `SiegeEvent.BesiegerCamp.SiegeEngines`, a `SiegeEnginesContainer` with:
- `DeployedMeleeSiegeEngines[]` / `DeployedRangedSiegeEngines[]` slots;
- each slot a `SiegeEngineConstructionProgress`: `SiegeEngine` type, `Progress` 0..1, `IsConstructed`, `Hitpoints`,
  `IsActive`;
- `RemovedSiegeEngines`.

The defenders' engines live on `Settlement.SiegeEventSide`.

The physical slots are the layer's deployment points:
- melee slots map to attacker points whose `DeployableWeaponTypes` hold a ladder, tower or ram;
- ranged slots map to the ranged points.

The assignment is deterministic (slot i → the i-th point of that kind, ordered by lane), so an engine always stands
where it was built.

`SiegeEngineSync` polls every 2 s, like `CampaignSiegeSync`:
- `Progress < 1`: the slot's scaffold props show (the layer's `siege_deployment_placeholder_*`).
- `IsConstructed`: `DeploymentPoint.Deploy(type)` shows the engine, unusable until an assault.
- In `RemovedSiegeEngines`: the engine is disabled and hidden.

Bombardment (campaign wall damage) is shown by firing the deployed ranged engines at the wall segments. Broken
sections (`SettlementWallSectionHitPointsRatioList` at 0) are broken in the scene the way
`SiegeMissionPreparationHandler` does at a native mission start. The camp's tents and barricades are layer entities.
`PartyMirror` idles the besieging army's men at the layer's `attacker_*` spawn points.

#### 2. Starting an assault in place
The trigger is a campaign assault `MapEvent` (`IsSiegeAssault`):
- **The player's assault:** native calls `PlayerSiege.StartSiegeMission` → `CampaignMission.OpenSiegeMissionWithDeployment`.
  A Harmony prefix on `CampaignMission.OpenSiegeMissionWithDeployment` (the same seam as Phase 0's battle hooks) calls
  `InPlaceSiege.Start` with the same arguments: engine lists, wall hit points, `isPlayerAttacker`, sally / relief
  flags. No mission opens.
- **AI vs AI near the player:** the assault is shown in place, cosmetically, like `OpenWorldBattles`' shown battles.

`SiegeAssault.Begin` replays what the native siege mission's behaviours do at start, in their order:

| Native behaviour | In place |
|---|---|
| `MissionCombatantsLogic.EarlyStart` | `TeamAISiegeAttacker` / `TeamAISiegeDefender` + `TacticBreachWalls` / `TacticDefendCastle` on `Mission.AttackerTeam` / `DefenderTeam`; `MissionTeamAIType = Siege` |
| `Mission.AfterStart` → `MissionObject.AfterMissionStart` | called for the layer's objects (deployment points find their engines, engines their walls, paths, gates) |
| `MissionSiegeEnginesLogic` | added at runtime with the campaign's `GetPreparedAndActiveSiegeEngines` lists |
| `SiegeDeploymentHandler` | AI: `SiegeWeaponAutoDeployer.DeployAll` + remove unused points. Player: needs `SiegeDeploymentHandler` + `SiegeDeploymentMissionController` + the order-of-battle UI (later) |
| `SiegeMissionPreparationHandler` | wall hit points → broken wall segments; destroyed engines |
| `BattleSpawnLogic` | not needed: spawn points are chosen from the layer's own sets |
| `MissionAgentSpawnLogic` / `SandBoxSiegeMissionSpawnHandler` | `OpenWorldBattles`' reinforcement machinery, spawning from the layer's `attacker_*` / `defender_*` points, troops via `PartyGroupTroopSupplier` (see 6) |
| `AmmoSupplyLogic(Defender)`, `AgentVictoryLogic`, `BattleSurgeonLogic`, `CampaignSiegeStateHandler` | added at runtime (no scene dependencies) |

**Teams.** Siege code reads `Mission.AttackerTeam` / `DefenderTeam` (the first team added per side) and
`Teams[0].TeamAI`. The siege therefore always uses those two teams: attackers on the attacker team, defenders on the
defender team. The player's agent joins the side it fights on (`Agent.SetTeam`, `Mission.PlayerTeam`). During an
in-place siege, `OpenWorldBattles` fights other battles on its neutral teams.

**One assault at a time.** `TeamAISiegeComponent.SiegeLanes`, `QuerySystem` and `Mission.MissionTeamAIType` are
static or mission-wide. Other assaults happening at the same moment resolve in the campaign simulation, shown as
crowds without siege AI.

#### 3. Scoping native siege code to one settlement (Harmony)
Native siege code assumes the scene is one settlement. In our world every streamed settlement has live gates and wall
segments, and tags repeat (64 packs hold a civilian `battle_set`, 125 an `outer_gate`). `SiegeScope`:
- **Setup scope, `SiegeScope.Narrow`.** While the assault is set up (team AI constructors, `AfterMissionStart`, the
  auto-deployer):
  - the mission's object lists hold only objects within reach of the settlement, restored exactly afterwards;
  - Harmony postfixes on `Scene.Find(Weak)Entit(y|ies)WithTag` drop results out of reach.

  This covers `TeamAISiegeComponent`'s gate, wall and engine scans, `SiegeQuerySystem`'s lane origins, archer
  positions, `DeploymentPoint.GetWeaponsUnder`, and the ladder, tower and ram target and barrier lookups.
- **Assault scope:**
  - Inside-castle test: postfixes on `Agent.GetCurrentNavigationFaceId` and `Formation.CountUnitsOnNavMeshIDMod10`
    return 1 inside the walled interior (until the rebuild above).
  - The few runtime tag lookups (`CastleGate` inner gate on destruction, `SiegeWeapon` add/remove-on-deploy tags,
    ram `ditch_filler`) get the same distance filter, applied only while a siege is active and only for the siege
    tag set: the layer manifest's tags plus the native constants.
  - `ReachabilityGuard.Exempt` leaves siege agents to native AI.

#### 4. Roles
- **Attacker** (the player besieges, or is in the besieging army): player on the attacker team; deploys at the camp.
- **Defender** (the player is in the town when the assault starts): player on the defender team; defenders spawn at
  the layer's `defender_*` points and on the walls (`WallSegment` middle/wait positions).
- **Sally-out** (`MapEvent.IsSallyOut`):
  - `MissionTeamAIType.SallyOut`: `TeamAISallyOutAttacker` for the sallying garrison, `TeamAISallyOutDefender` for
    the camp;
  - spawn set `sally_out_ambush_battle_set` (every scene has one; none has `sally_out_set`);
  - `SandBoxSallyOutMissionController(true)`; gates open for the garrison.
- **Relief force** (`isReliefForceAttack`): `SandBoxSallyOutMissionController(false)`; the relief army arrives on its
  real campaign path. No scene has `relief_force_attack_set`, so it spawns where its party mirror stands.
- **Watching:** an AI assault near the player is shown with real siege AI only if it is the one in-place assault.
  Casualties follow the campaign simulation.

#### 5. Ending the assault; the lord's hall
- **Native:**
  - `BattleEndLogic.EnableEnemyDefenderPullBack(SiegeLordsHallFightModel.DefenderTroopNumberForSuccessfulPullBack)`
    pulls the last defenders back to the keep.
  - `CampaignSiegeStateHandler.OnEndMission` calls `Settlement.SetNextSiegeState()` (OnTheWalls → InTheLordsHall).
  - The menu offers troop selection (≤ `MaxAttackerSideTroopCount`), then `OpenSiegeLordsHallFightMission` on the
    `lordshall` location's scene.
- **In place:**
  - Same rule, same state change. The pulled-back defenders walk to the keep door (`Interiors.DoorFrame(id,
    "lordshall")`) and fade.
  - The player's party walks after them. At the door, `Interiors.Enter(id, "lordshall")` (interiors workstream)
    loads the hall as a pocket.
  - The fight runs there with `LordsHallFightMissionController`'s logic over the pocket's spawn spots
    (`InteriorInfo.Spots`). Troops: the player's nearest followers up to the model's caps, or the native troop
    selection menu (Phase 0 menus).
  - `Interiors.Exited` returns the survivors to the keep door.
  - Defenders who win the walls: the attackers' survivors retreat to the camp; the siege goes on (native
    `continue_siege_after_attack`).

#### 6. Writing results back (native path)
- Spawn the player's assault from `PartyGroupTroopSupplier(MapEvent.PlayerMapEvent, side, …)`, as native does. Agent
  origins are then `PartyGroupAgentOrigin`, so deaths, wounds and kills reach `MapEventParty` natively.
- At the end: `PlayerEncounter.CampaignBattleResult = CampaignBattleResult.GetResult(state)`, then
  `PlayerEncounter.Update()`. The native siege flow runs from there: `SetNextSiegeState`, the lord's hall, then
  capture (`ChangeOwnerOfSettlementAction`), loot, prisoners and captivity. This is Phase 0/1's battle-aftermath
  path; no hand-rolled roster edits.
- Engines destroyed in the assault: their `MissionSiegeWeapon` health goes back to the campaign slots
  (`SiegeEngineConstructionProgress.SetHitpoints`).
- Wall damage is not written back by native either.
- AI vs AI assaults: the campaign's simulation decides; the in-place show only mirrors it.

#### 7. The 2,000-man budget
- **Agents.** `battle_settings.txt`'s `battle_size` (2,000 on the field) covers both sides of the one in-place
  assault, split as native does (`MissionAgentSpawnLogic`'s battle-size split by side). Reinforcement waves come from
  the camp spawn points (attackers) and the keep (defenders). `OpenWorldBattles` field battles and `PartyMirror`
  near the settlement are capped while it runs.
- **Siege-specific CPU:** ladder queue managers, `BehaviorUseSiegeMachines`, `SiegeLane` refresh, path searches up
  ladders. Measured by the spike (below) on top of the ~12 ms per 1,000 fighters of field battles.
- **Memory:** a layer is 75–800 entities (≈ 0.3 MB of xml); its RAM and load time are measured by the spike.

#### Spike: an assault on town_EN1 in the running world
Test: `run_autotest.ps1 -Module CalradiaWorldEngineSieges -Naval -Mode "livingnew town_EN1 1 siegespike [secs<N>] [shots]"
-RunFiles disable_behaviors.txt=townsfolk`. `SiegeSpike` waits for town_EN1 to stream in, loads its siege layer,
runs `SiegeAssault.Begin`, spawns 150 attackers and 80 defenders into the native siege teams' formations and logs
every 10 s (`siege_spike.txt`). Eighteen runs on 2026-10-14.

**Result: the assault runs in place, end to end, for the full 6 minutes and without a crash (runs 16, 17, 18). It is
not yet a decisive fight: the walls never fall.**

**What works (runs 16–18):**
- **Layer.** All 81 pieces load: 4 ladders, 2 towers, a ram, 3 deployment points, 84 wall segments, 105 strategic
  areas, 832 mission objects. 60 replaced peacetime walls are hidden, 289 lost prefab tags are given back, the ladder
  faces are attached and the 3 paths are added. Unloading puts the peacetime walls and tags back.
- **Assault set-up.** Siege team AI is built on the one settlement: it finds 2 gates (outer and inner), 99 wall
  segments, 7 engines and 3 lanes. Deployment puts a ram and a tower on the field.
- **Native siege AI runs in the open world:**
  - Attackers: `TacticBreachWalls`, with `BehaviorUseSiegeMachines`, `BehaviorWaitForLadders`, `BehaviorAssaultWalls`,
    `BehaviorCharge` and `BehaviorSparseSkirmish`.
  - Defenders: `TacticDefendCastle`, with `BehaviorDefendCastleKeyPosition` and `BehaviorShootFromCastleWalls`. Up to
    64 of 80 defenders go up onto the walls.
- **Engines:**
  - 4–6 men push the siege tower along its path at about 1 m/s. It arrives at the wall at ~130 s.
  - The ram reaches the outer gate and its crew start hitting it.
  - Once the tower has arrived, ladders go up. Two are OnWall by ~185 s, and attackers step onto the ladder faces.
- **Combat:** soldiers draw weapons and fight once they are alarmed and select targets automatically. Losses are
  light: 1 attacker in run 17; 3 defenders by 205 s in run 18.
- **Cost:**

  | | |
  |---|---|
  | Layer load (one-off) | 18.5–20.4 s |
  | Assault set-up | 1.9–2.4 s |
  | Spawning 230 men | 0.3–0.6 s |
  | Frame, 230 siege agents + the living world | 21–25 ms average without the agent-cap re-layout (p95 23–45 ms), against ~22 ms for the world alone; 28–38 ms with the agent cap at 2,900 (default `battle_size=2000`) |
  | Memory | layer +60–130 MB private at load. After a 6-minute run, private memory is 540–750 MB above its start; streaming and agents are in that figure, so the layer's own leak is not yet measured |

  The layer load is the problem: about 5.5 s for each tower and the ram. Their `OnInit` imports and attaches their
  own navmesh and `MissionObject.SetAbilityOfFaces` toggles face ids; every such call scans all 3.55 M faces of the
  world navmesh (hang-sampler stack). Ladders, walls and markers are cheap.

**What broke, and the fix in place (in run order):**
1. The module copy needs a `SceneObj` junction to the world's (as `CalradiaWorldEngineAgents` has).
2. Piece reads slowed from 80 ms to 8 s because one scratch scene was reused. Fix: a fresh scratch scene per piece.
3. The ranged engines: 20 spawners × 2 engines (normal and fire), each 1.5–3 s to initialise, plus a duplicate-key
   throw in `RangedSiegeWeapon.OnInit`. Fix: `siege_layer.py --engines primary` (ladders, towers, ram).
4. A deployment point with no engine in reach throws natively (`SetBreachSideDeploymentPoint`). Fix: drop those
   points.
5. Engines found no target wall. The bake strips scene-level `WallSegment` scripts and drops `__` roots; also, each
   engine initialised before its target's piece had loaded. Fix: replacement walls in the layer; copy every piece
   first, then initialise walls before engine spawners.
6. **No outer gate.** The bake's `cwe_c` / `cwe_cs` `<tags>` element replaces the prefab's own root tags, so 289
   town_EN1 roots lost their tags in the world, `outer_gate` among them. Fix: `retag` lines in the layer. Real fix
   (next world build): copy the prefab's root tags in `bake_entities.settlement_group`. This affects every prefab-tag
   lookup in the world, `sp_*` spawn points included.
7. Agents spawned into a formation throw: the open world has no `AgentHumanAILogic`, so AI agents get no
   `HumanAIComponent`. Fix: added per siege agent.
8. Siege tactics throw: there is no `IBattlePowerCalculationLogic`, and native's needs an `IMissionAgentSpawnLogic`.
   Fix: `SiegePower`.
9. Half the attackers spawned inside the town: the peacetime civilian `battle_set` answered the tag query. Fix: use
   the layer's own spawn set.
10. **Native crash, AV at `Native+0x6BA22F`.** This is the per-agent ladder-traffic check on the parallel agent tick.
    The agent-pool patch (agent cap above 2,040) missed one site, `add rdi, 0x207F21` at `0x6BA211`: the inline
    agent array's base used as a qword index. Fixed in `native_agentpool.txt` with b = 5551. Run 14 used a wrong
    b = 5547 and crashed there again; runs 15–18 ran with the fix and the re-layout, with no crash at this site.
11. **Native crash, stack overflow in `Native+0x6E73E0`** (runs 13 and 15). This is the navmesh segment walk behind
    `IMBAgent.HasPathThroughNavigationFacesIDFromDirection`, run by `LadderQueueManager` each tick for agents near a
    ladder. It recurses per crossed face with no visited set; the depth argument is never compared. It can cycle on
    the world navmesh. Fix: `NavWalkDepthPatch`, a depth cap of 1024 at `0x6E75BF` and its twin at `0x6E7330`
    (`AStarCapPatch`-style cave). Runs 16–18: no overflow. The layer also attaches only ladder faces (`--nav
    ladders`); the tower's alternative ditch / soil / ground faces made the overflow come sooner.
12. Nobody fought (run 16: 0 losses in 6 min): open-world agents spawn `Patrolling`, without automatic target
    selection. Fix: `SetWatchState(Alarmed)` + `SetAutomaticTargetSelection(true)`, as `OpenWorldBattles.Enlist` does.

**Next steps, in order:**
1. **Engagement.** Archers on both sides never fire at 30–100 m; losses come only at close range. Check ammunition
   (native adds `AmmoSupplyLogic` for defenders) and `Mission.Mode` (`StartUp` here; native siege missions set
   `Battle` in `MissionCombatantsLogic.AfterStart`).
2. **Ladders and tower:**
   - Attackers stand on the raised ladders' faces but don't reach the wall top.
   - The tower arrived, but its gate stayed Closed with no user.
   - Check that agents can path into the tower and up the ladders: the tower's own dynamic navmesh attaches connected
     at a moving frame on a 3.55 M-face mesh, and plain path queries treat ladder faces specially.
3. **The ram and the gate:** the ram was hitting the outer gate when runs ended. Once the gate is destroyed, open its
   passage faces through `NativeSettlementLoader.SetGates` (the gate's own navmesh ids are neutralised in the world).
4. A breach, the defenders' pull-back (`BattleEndLogic`), and the walls changing hands.
5. **Layer load time:**
   - Load the layer when the siege begins; the camp phase lasts days.
   - Spread engine initialisation over frames.
   - Or index faces by id in `SetAbilityOfFacesWithId`.
6. The interior-face rebuild, which retires the face-id patch. The patch's circle test also counts ground just
   outside the walls as inside.
7. A camera for the screenshots. They show the player's view, and a War Sails quest pop-up covered it.

**Written offline for turn 4 (2026-10-14, compiled, not yet run):**
- **Campaign wiring.** `SiegePatches` prefixes `CampaignMission.OpenSiegeMissionWithDeployment` and
  `OpenSiegeLordsHallFightMission`, plus SandBox's `CampaignMissionManager` methods behind them. A prefix runs the
  fight in place and returns the running world (`__result = Mission.Current`). The way in stays native: "Lead an
  assault" → `assault_town` → `EncounterAttackConsequence` → `PlayerSiege.StartSiegeMission`. One-line hooks:
  - `OpenWorldBattles` leaves a siege assault it can hold in place to the encounter menu (`CampaignAssault.Owns`).
  - `OpenWorldCampaignContext.InPlayerFight` includes the siege fights, so the menu stays hidden and the escort
    stands down.
- **`CampaignAssault`** (the walls).
  - Troops: men come from the MapEvent's own `PartyGroupTroopSupplier`s, supplied lazily. They spawn on foot at the
    layer's battle set, up to half the battle size a side, and are topped up as men fall. The player takes their
    supplied origin and joins their side's team (the `Mission.JoinEnemyTeam` pattern). Battle mode is on during the
    assault.
  - Reports: falls, wounds, routs and hits go through the origins, as `BattleAgentLogic` does.
  - End: native `BattleEndLogic` rules. A side is beaten with nobody on the field or still to come. In a player
    assault, defenders who flee the field count toward the pull-back (`DefenderTroopNumberForSuccessfulPullBack`).
  - Result: handed over as `CampaignMissionComponent` and `CampaignSiegeStateHandler` do it: `SetPlayerVictorious` or
    `SetPlayerSiegeContinueWithDefenderPullBack`, `CampaignBattleResult`, engine states, `SetNextSiegeState`. Then
    the encounter menu (`PlayerEncounter.Update`).
  - Walking 250 m beyond the walls is a retreat. The player falling ends their part; neither hands over a result.
- **`SiegeAssault`** now also does `SiegeMissionPreparationHandler`'s work:
  - breaches from the campaign's wall hit points, pre-destroyed pieces, damage decals;
  - sally-out props hidden and tower merlons hidden; both come back after the assault.
  - Men running away for 12 s, or 100 m beyond the settlement, leave the field as routed.
  - Lane changes are logged.
  - `End` takes the siege team AI off the open world's teams and removes the behaviours it added.
- **`LordsHallFight`**: the hall fight in the lord's hall interior pocket (`Interiors.Enter(id, "lordshall")`):
  - defenders from the model's priority list (archers capped), attackers from the player's selection;
  - same reporting and result as the walls;
  - the troop selection screen (map screen, unseen) takes the native preselection.
- **Layer load spreading.** `SiegeLayer.Begin` + `Step(budget)`: the navmesh, the peacetime copies, each piece, the
  callbacks, then one step per engine group.
  - The player's own siege layer loads ahead at 4 ms a frame while their camp stands within 900 m (`siege_preload=1`
    in `battle_settings.txt`). Engines are shelved (hidden, physics off) until the assault deploys them.
  - At the assault, a layer still loading finishes at 30 ms a frame.
  - A layer serves one assault and is unloaded 5 s after it. It is unloaded beyond 2,000 m or when the siege ends.
  - Engine groups are still single 1.5–6 s steps: the face-id index hooks (notes `navmesh-faceid-index.md`) are
    still to do.
- **Tests:**
  - `livingnew town_EN1 1 siegecampaign [att<N>] [def<N>] [secs<N>] [noram] [notower] [hall]`: a native siege by
    the player, the camp finished, "Lead an assault" from the menu, the fight in place, the menus after it, and with
    `hall` the lord's hall. Output: `siege_campaign.txt`.
  - The spike adds `spread` and `preload<N>` (the stepped load and the shelved wait), and per-engine detachment
    diagnostics for the ladder problem.
  - Offline check: the ladder faces share their bottom and top edges with the world's ground and wall-top faces
    (town_EN1, 4 of 4). If the probes still show no path, the engine's connected attach is the suspect.

## Phase 3: Naval / War Sails
Research: `NAVAL_OPEN_WORLD.md` ("Research 2026-10-13": engine, naval mission state, ship logics) and
`NAVAL_CAMPAIGN_RESEARCH.md` (ships on parties, embarking, ports, naval map events). Code: `src/Gameplay/Naval/`.

**Approach.** War Sails ships run *inside our own mission*: the open world adds the DLC's ship logics
(`NavalShipsLogic`, `NavalAgentsLogic`, `NavalTrajectoryPlanningLogic`, `NavalAgentMoraleInteractionLogic`) and spawns
`MissionShip`s from the campaign's own `Ship` objects (each one is an `IShipOrigin`). Never call
`NavalMissions.Open*` / `NavalMissionState.OpenNew`: they push a second mission. The world opens with
`UsesNavalSimulatedWater = 1` (`NavalWorld.PrepareRecord`), because the engine reads it only at load: it keeps the
water's wind dependency on. `NavalWorldLogic` then sets the water strength from the scene wind, which drives the
sails. In the spike the scene kept its own wind rather than the campaign's; `Scene.SetGlobalWindVelocity` can set it
live from the campaign weather.

### Spike result (2026-10-14)
**Working, with one hard problem left: spawning a ship freezes the game for about 4 s.**
Run: `livingnew town_EN1 1 12 navalspike` with `-Naval`, 2026-10-14 08:30, in the module copy
`CalradiaWorldEngineNaval`, clean exit. The test is `NavalSpikeTest`.
- **Spawning.** The main party has no ship in a new campaign, so the test builds one (`new Ship(hull)` +
  `ChangeShipOwnerAction.ApplyByProduction`), finds deep water 480 m from town_EN1's gate and spawns it there with
  `NavalShipsLogic.SpawnShip`. It floats at the water line, rides 2.4 m waves (roll -14..7 deg, pitch ±5 deg) and
  stays `Floating`.
- **Boarding.** The hero (respawned on foot; a rider can't take a helm) is put on deck and uses the helm's
  `PilotStandingPoint`. The ship switches to the player controller natively, and the party embarks on the campaign
  map (`SetSailAtPosition`; at sea for the rest of the run, no stray encounters).
- **Sailing.** 60 s of scripted input through `PlayerShipController.SetInput`: sails full, rudder straight / right /
  left. Under sail alone it reached 5.8 m/s (mean 3.7) and turned both ways. 12 spawned crew then manned all 12 oars
  through the ship's own orders and rowed it at 6-6.7 m/s with the sails furled.
- **AI ship.** Another party's ship (Olek's party's Sea Walrus) was spawned 120 m off and ordered to keep station with
  `AIShipController.SetTargetPosition`. It followed at up to 6.5 m/s, then **ran aground** on a shoal. Without the
  DLC's sea path-finding (enabled only in naval battle missions) AI ships steer straight at their target.
- **Four more ships** of an already-loaded hull spawned anchored nearby; 6 ships alive at the end.
- **What it took** (all in `src/Gameplay/Naval/`):
  - `UsesNavalSimulatedWater = 1` at open.
  - `NavalWorldLogic`:
    - the sail wind table (without it, spawning a ship throws and later crashes the game);
    - scene wind and water strength, as `DefaultNavalMissionLogic` sets them;
    - `Mission.IsDeploymentFinished = true`: helm handover and ship orders only tick after deployment, and the open
      world never deploys.
  - `FinalizeDeployment(true)` on each spawned ship: wake, oar and helm machines.
  - Calling `OnBehaviorInitialize` on the behaviours we add: the mission runs it *before* the submodules add theirs,
    so the DLC logics were never initialised.
  - A `HumanAIComponent` on crew before they join a formation (the world has no `AgentHumanAILogic`).
  - `isOnLand: !IsCurrentlyAtSea` for the main party's position.
- **Water and visuals.**
  - Waves, wake and sail look right.
  - The sky renders with smeared bands at sea, and terrain flora grows out of the sea over shallow ground, even
    through the deck. Both are world-build issues: flora must be masked below sea level.
  - The DLC's "Call of the Oceans" story popup stays on screen; it has to be answered or suppressed.
  - Screenshots are in `Modules\CalradiaWorldEngineNaval\screens\naval_*.png`.
- **Spawn hitch: fixed** (turn 5, 2026-10-15). It was 3.5-4.3 s per ship (and up to 8 s cold): three steps of the deck
  navmesh setup each walked all 3.55M+ navmesh faces of the world (`NAVAL_OPEN_WORLD.md`, "The ship-spawn freeze").
  - Face switching by index (`ShipNavmeshFaces`).
  - Attaching from the ship's face block (`NavmeshScanPatch`, native detour).
  - Incremental navmesh imports (`NavmeshImportPatch`, from the freeze session), the deck navmesh pool
    (`ShipNavmeshPool`) and staged spawns over frames (`ShipPrewarm`).
  - `navalspawn navalpool`, 7 ships on `cwe_naval_full` (4.7M faces): spawns took **17-89 ms**. The worst frame
    around a spawn was 45-174 ms: the prefab instantiate is still one 16-59 ms step. All 7 came from the pool, all 9
    imports were incremental, and crew walked to 7 oars on a pooled ship.

### Turn 5: Phase 3 steps in game (2026-10-15)
One run, `livingnew town_EN1 1 12 navalplay` (`NavalPlayTest`), clean exit:
- **Steering view built with the screen.** `MissionGauntletShipControlView` is on the open world's screen
  (`GameplayHost.CampaignWorldViews`). On boarding it takes the helm: the DLC's ship camera and helm HUD show.
- **Ports and moored ships** (`NavalPortStreamer`). Within 1.5 km, a port shows the player's anchored fleet and up to
  2 shipyard ships as visual ships (`VisualShipFactory`: no logic, no navmesh), bobbing at the water line at berths
  found in deep water near `PortPosition`. At Gymos: the player's ship moored, 616 m from the gate.
- **Boarding with your party** (`NavalBoarding`). The moored ship became a live ship in 94 ms, with the hero at the
  helm. 20 troops from the roster came on deck and went to the oars (4, then 16 manned), and the party embarked
  (`SetSailAtPosition`: at sea on the campaign map).
- **Parties at sea as ships** (`NavalPartyMirror`). Each party at sea within 1.2 km gets its flagship as a live AI ship,
  sails set and steered to the party's campaign position, and is caught up when it falls behind out of sight. In 45
  s: 6 shown, 4 dropped, 7 catch-ups, 2 live at the end, 42-188 m from their parties.
- **Fixed in the run:** the DLC's ship HUD (`CheckFocusableShip`) reads `Mission.PlayerEnemyTeam`, which is null in
  the open world outside battles, so a second ship near the helm crashed the game. `NavalViewPatches` skips the ship
  focus while there is no enemy team.

### The path
0. **Naval world on (foundation).**
   - **Fix the 4 s spawn hitch first** (see the spike result): every later step spawns ships while you play.
     In progress; see above.
   - Implementation specs for the next steps (steering view, ports and moored ships, boarding with your party,
     at-sea parties as ships) are in `NAVAL_OPEN_WORLD.md`, "Next steps: implementation specs".
   - Make `NavalWorld` the default in War Sails worlds. Today it is opt-in: `naval_world.txt` or the `navalspike`
     test argument.
   - Attach the DLC's ship control view (`MissionShipControlView`, through `NavalViewCreator`, so the Gauntlet HUD
     comes with it) when the mission screen is built, for keyboard steering and the ship camera. Adding it to a
     running screen crashed the game. Options: our own `[ViewMethod]` mission name, or a Harmony postfix on SandBox's
     "SimpleMountedPlayer" view list.
   - Turn on sea path-finding for AI ships: `NavalShipsLogic.SeaPathfindingEnabled` is only set for naval battle
     missions; set it ourselves with the scene's sea face ability, or plan routes on the campaign's sea navmesh.
   - Mask flora below sea level in the world build.
   - Set `MissionTeamAIType` only during naval fights (it switches on DLC tutorials and models).
1. **Ports and moored ships.**
   - Port scenes: the builder's `--ports` already places each settlement's shipyard scene at `Settlement.PortPosition`;
     it still needs the water side turned to the sea and the scene levelled to sea level, not the land.
   - Moored ships are the player's anchored fleet (`MobileParty.Anchor`: its `Settlement` or `Position`) and each
     shipyard's stock (`Town.AvailableShips`). Show them as **visual** ships
     (`VisualShipFactory.CreateVisualShip(..., createPhysics: true)`, which bobs on the waves as the port screen does),
     streamed by distance like settlement props. Turn one into a live `MissionShip` only when someone boards it.
2. **Boarding and sailing; your party embarks.**
   - Walk up the gangway (or a "Board" prompt at the quay) onto your ship. That spawns the live ship and puts the
     hero on deck; taking the helm (`ShipControllerMachine.PilotStandingPoint`) hands steering to the player.
   - When the ship leaves the quay: `MainParty.SetSailAtPosition(map position)`. From then on the ship's position
     drives the party's map position.
   - Crew: troops from the party roster spawn on deck up to the ship's capacity (main deck first, as natively;
     the rest are below deck and not spawned). They man the oars through
     `ShipOrder.FormationJoinShip` + `SetShipOrderActive`, or the native spawn path (`NavalAgentsLogic.AddTroopOrigins`
     / `AssignTroops` / `SpawnNextBatch`).
   - The party's other ships follow as AI ships in formation (`AIShipController.SetTargetShipWithOffset`) with
     skeleton crews.
3. **At-sea campaign parties as ships.** `PartyMirror` today skips them. A sea branch for parties with
   `IsCurrentlyAtSea` near the player:
   - within ~1.5 km: the party's `FlagShip` (more ships for big fleets) as an AI `MissionShip` steered to the
     campaign position every few seconds (`AIShipController.SetTargetPosition`). Crew agents only within ~300 m.
   - beyond that: a visual ship, or nothing.
   - When the party lands (`IsCurrentlyAtSea` flips), its ship anchors at the coast and the men come ashore as the
     usual walking mirror.
4. **Naval battles in place: ramming and boarding.** When the player's map event is naval (`MapEvent.IsNavalMapEvent`):
   - pick ships as the DLC does (`ShipDeploymentModel.GetSuitablePlayerShip`, `FillShipsOfTeamParties`; max 8 a side);
   - turn the mirrored ships into battle ships, and spawn crews through `NavalAgentsLogic` with
     `PartyGroupTroopSupplier`;
   - add `ShipCollisionOutcomeLogic` (ramming damage) and the end-of-battle logic for the fight's duration.
   - Ramming, grappling hooks and boarding bridges (`ShipAttachmentMachine`) are features of `MissionShip` itself;
     they work once both ships exist.
   - Ship damage already writes back to the campaign `Ship` (`OnShipDamaged`, which destroys it at 0 hp). Results go
     through the same `PlayerEncounter.Update()` path as land battles (Phase 1). After a win, captured ships go to
     `PortStateHelper.OpenAsLoot`.
   - AI-vs-AI sea battles near the player are shown like `OpenWorldBattles` shows land ones, at a smaller budget
     (crews are 20-80 men a ship).
5. **Landing anywhere.**
   - Sail to any coast and step off: from the deck into shallows or onto a beach (agents can be in water in 1.5.5).
   - Teleporting the party never triggers the campaign's own coast check, so call `MainParty.DisembarkToPosition(map
     position)` explicitly when the hero reaches land.
   - The ship stays as the anchored fleet where you landed (`Anchor.Position`, `SetLastUsedDisembarkPosition`). The
     crew walk ashore and become your escort column.
   - Boarding it again calls `SetSailAtPosition` (the native rule: you embark only at a port or at your own anchored
     fleet).
6. **Port and shipyard (PortState screens).**
   - "Shipyard" at the port's shipmaster, or a quay prompt: `PortStateHelper.OpenAsTrade(town)`. `PortState` pushes
     over a mission like `InventoryState` does, and builds its own scene.
   - Repairs: `RepairShipAction`. Call fleet: `Anchor.CallFleet`. Walking around the port: the DLC's "port" location.
   - Fleet management at sea needs our own key for `PortStateHelper.OpenAsManageFleet`: the DLC's map-bar Fleet
     button is disabled whenever a mission exists.
7. **Costs.**
   - Runtime: measured in the spike (one run, so rough):
     - **Frame time.** On land 21.1 ms median; sailing your own ship 21.2 ms (median, 2,570 frames), the same. With a
       second, AI ship 19.3 ms (a different view). Adding 4 more anchored ships took the median from 19.3 to 21.7 ms,
       so **~0.6 ms a ship** of main-thread time. 6 ships + 12 rowing crew: 21.8 ms.
     - **Memory.** 26 MB (`northern_medium_ship`) to 43 MB (`sturgia_heavy_ship`) of private memory a ship, measured
       over 4 ships of an already-loaded hull. The first ship of a run showed +178..259 MB, but settlement streaming
       ran at the same time.
     - **Spawn.** 3.5-4.3 s frozen per ship (see the spike result). Until it is fixed, every mirrored or battle ship
       is a visible hitch.
     - Budget: about 15-20 live ships near the player for ~10 ms and under 1 GB; further out, visual ships only.
   - Effort, in sessions of roughly a day:
     - foundation: ½;
     - ports and moored ships: 1-2 (mostly the port scene placement in the builder);
     - boarding, sailing and crew: 1;
     - mirroring sea parties: 1;
     - naval battles in place: 2-3 (deployment, crews, the end of a battle, loot);
     - landing: 1 (the deck-to-shore step and the campaign hand-over);
     - port screens: ½.
   - Order: 0, 2, 5, 1, 3, 6, then 4, which needs Phase 1's battle aftermath.
   - Risk: at the world's 50x scale, seas are tens of km wide. A ship makes 5-8 m/s, so crossing 20 km takes ~45 min
     of real time. That fits the user's no-fast-travel decision, but sailing must be pleasant: a ship camera, and
     time compression only while nothing is near.

## Phase 4: Kingdom & clan
Most of this is screens and conversations, so it rides on Phase 1:
- mercenary contracts and vassalage;
- marriage, companions, governors, policies and votes;
- armies physically follow you, and you can join a lord's army;
- workshops and caravans;
- tournaments and arena practice in the town arena;
- hideouts as walk-in raids;
- tavern games.

### Phase 4 audit (static, 2026-10-14, branch `claude/stoic-chaum-531357`)
Read from the decompiled v1.5.5 sources and our code. Nothing here has been run in game. The small fixes are drafted
in `src/Gameplay/KingdomClan/` and are **off** unless `battle_settings.txt` has `phase4_fixes=1` (read at start-up).

**Four things block most of it:**
1. **"This action is disabled while in a mission."** `CampaignUIHelper.GetMapScreenActionIsEnabledWithReason` and
   `DefaultArmyManagementCalculationModel.CanPlayerCreateArmy` refuse whenever `CampaignMission.Current` is set, and
   in the open world it always is. The kingdom (K) and clan (L) screens open, but this greys out:
   - kingdom: votes, policies, war and peace proposals, annexing, fief gifts, supporting or expelling a clan, renaming,
     leaving, abdicating;
   - clan: governors, renaming, clan parties (create, disband, change leader), companion roles, talk and recall;
   - armies: creating, managing and disbanding; disbanding a caravan.
   - Draft fix 1 hides `CampaignMission.Current` for the length of those two checks only. It stays refused in a
     conversation or the player's battle. Their other checks (prisoner, encounter, siege, raid) still apply.
2. **The map's notification panel isn't in the world.** It lives on `MapScreen` (`GauntletMapNotificationView`). Notices
   still pile up unseen in `MapNotificationVM`:
   - votes, mercenary and vassal offers;
   - marriage offers, army calls, peace offers.
   The mercenary offer can only be accepted by clicking its notice, so it always expires.
   - Draft fixes 3-4 show offers and votes as pop-ups.
   - The real fix is a build: an `OpenWorldNotificationView`, a mission view hosting `MapNotificationVM` and its
     movie, ticked and with the map's input handling.
3. **MapScreen's decision work never runs.**
   - `Campaign.HourlyTick` reaches `MapState.OnHourlyTick` only when the map is the active state, so neither the map
     screen's hourly tick nor `MenuContext.OnHourlyTick` runs.
   - `MapScreen.Tick` shows the "Critical Kingdom Decision" pop-up for enforced decisions (king selection after an
     abdication, a fief claim after the preliminary vote).
   - `MapScreen.OnFrameTick` forces the kingdom screen open while a decision `NeedsPlayerResolution` (the player is
     ruler).
   - Without them, a ruler's decisions are never resolved, and abdication stays blocked.
   - Draft fix 5 does this work from `OpenWorldCampaignContext.AfterCampaignTick`, at natural pauses only.
4. **A trap for any fix.** `MapNavigationHelper.SwitchToANewScreen`, used by every `NavigationHandler.Open*` and by a
   notice's "inspect", pops the top state unless the map is on top. Called from the world, it would pop the open
   world's MissionState. Draft fix 2 only pushes there.

**Feature by feature** (works = native already runs in the world; small fix = drafted or a few lines; needs build):

| Feature | How it opens natively | Open world | Status |
|---|---|---|---|
| Mercenary contract, vassal oath, leaving | Lord conversation (`LordConversationsCampaignBehavior`: `lord_ask_enter_service`, `lord_give_oath_*`, `player_want_to_leave_faction`) | Works wherever a lord can be talked to: field meetings, lord's hall | works |
| Mercenary / vassal offers | `VassalAndMercenaryOfferCampaignBehavior.DailyTick` → map notice → pop-up (mercenary) or "visit the king" (vassal) | Notices unseen | small fix (draft 3) |
| Votes, policies, proposals, annexing, fief gifts | Map notice → kingdom screen → `KingdomDecisionsVM.HandleDecision` | Screen opens, actions refused; notices unseen | small fix (drafts 1, 2, 4) |
| Decisions the ruler must resolve; enforced decisions | `MapScreen.Tick` / `OnFrameTick` | Never shown, stuck for good | small fix (draft 5) |
| Governors, town projects | Clan screen → Fiefs (`ClanFiefsVM`); town menu `manage_production` → `MenuTownManagementView` | Clan route refused; the town menu is unseen | clan screen: small fix (draft 1); town management: small build (show the hidden visit menu's MenuViewContext for it, e.g. from the governor or a "manage" interaction) |
| Clan name at start, clan tier | Character creation; renown | Before the world opens / no UI | works |
| Clan rename | Clan screen | Refused | small fix (draft 1) |
| Kingdom creation | Conversation with your own governor (`GovernorCampaignBehavior`: `governor_talk_kingdom_creation_*`, a text inquiry for the name) | Works: the governor stands in the lord's hall | works |
| Banner editor | `BannerEditorState`: B key (`MissionSingleplayerViewHandler`), clan screen | Works (B is bound) | works; agents keep the old banner until they respawn (cosmetic) |
| Courtship, persuasion, marriage barter, wedding | Lord conversation (`RomanceCampaignBehavior`), `BarterManager`, `MarriageAction`; wedding scene notification (context Any) | Works through the world's conversation and barter views | works (untested: add `play:courtship`) |
| AI marriage offers | `MarriageOfferCampaignBehavior` map notice | Unseen, auto-declined after 2 days | needs build (the notification view) |
| Hiring wanderers, companion roles by talk | Tavern wanderer talk (`companion_hire`), `CompanionRolesCampaignBehavior` | Works: wanderers stand in the tavern pocket, companions walk in the escort column | works |
| Roles, parties, talk and recall from the clan screen | Clan screen VMs | Refused | small fix (draft 1) |
| Companion grievances | `CompanionGrievanceBehavior.OnHourlyTick` (returns unless the map is active) | Never fire | small fix (draft 6) |
| Companions in a town centre | `DefaultHeroAgentLocationModel` puts party companions in "center" | Likely spawned twice: once by `SettlementPeople`, once by `EscortColumn` | small fix for the people code: skip heroes in the main party (check in game first) |
| Create / manage / disband an army | Map bar or K → Armies → `ArmyManagementVM` | K route refused; no map bar | small fix (draft 1; K → Armies). A direct key pushing `KingdomState(MainParty.Army)` is easy |
| Join a lord's army, call a lord into yours | Lord conversation ("I want to join your army", `lord_considers_army_on_consequence`); `army_encounter` "Join army" | Works by talking to the mirrored leader | works |
| Walking in someone's army | The campaign moves the attached main party; `army_wait` menu | `OpenWorldPlayer` and the campaign fight over the party's position; `army_wait` shows over the world | small fix (draft `ArmyMembership`: the campaign moves the party, a 250 m / 30 s leash is "Leave Army", `army_wait` unseen) |
| Leading an army | Members steer on `MainParty.NextTargetPosition` | May be stale | small fix (draft: set to the player each frame); verify in game |
| Cohesion | `Army.HourlyTick`, dispersion, `army_dispersed` | Ticks and disperses natively; the overlay bar is map-only | needs build (an `ArmyOverlay` mission view, which also gives boost, member list and manage) |
| Buy a workshop | Notable conversation (`WorkshopsCharactersCampaignBehavior`) | Works in a town visit | works |
| Sell, change production | Clan screen → Income (ungated) | Works | works |
| Shop workers, warehouse | Workers spawn at usable points tagged `workshop_N` by `MissionAgentHandler.GetAllProps` inside `WorkshopAreaMarker` areas; warehouse via the town menu or a worker | The bake strips `WorkshopAreaMarker`, so no worker ever spawns; the town menu is unseen | small fix: `settlement_spots.py` also writes `native_workshops_<world>.tsv` (area centre and radius per town), and `SettlementPeople` tags spots inside an area as `GetAllProps` does; native code then adds the workers. Warehouse: an interaction calling the native consequence |
| Workshop signs / props by type | `WorkshopMissionHandler` swaps `shop_sign` meshes and `shop_prop` benches | Signs (a child tag) survive; prop root tags are lost in the bake | signs: small fix; props: needs build (keep the root tags) |
| Create a caravan | Merchant / artisan conversation (`CaravanConversationsCampaignBehavior`) | Works; the new caravan walks out as a mirrored party | works |
| Meet and trade with caravans | Encounter conversation + trade screen | Works | works |
| Disband a caravan | Clan screen | Refused | small fix (draft 1) |
| Tournaments | `town_arena` menu / arena master → `FightTournamentGame.OpenMission` → `TournamentMissionStarter.OpenTournamentFightMission` (`TournamentFightMissionController`, `TournamentBehavior`, `MissionGauntletTournamentView`) | Can't run: a mission of its own; the controller clears all teams and corpses, sets the player team, spawns a new player, uses scene-wide tags; arena master not spawned | needs build (code only: the arena pocket has every set, spawn point and camera) |
| Arena practice | `town_arena` / master → `SandBoxMissions.OpenArenaStartMission` (`ArenaPracticeFightMissionController`) | Same problems; the master's lines throw without the controller | needs build (code only) |
| Hideouts | `hideout_place` menu → troop selection → `OpenHideoutBattleMission` (assault) / `OpenHideoutAmbushMission` (stealth) → boss conversation and duel | No hideouts in the world: `settlements.py` leaves them out; bandits in a hideout aren't shown; no trigger | needs build (world data and code) |
| Tavern games | Tavern / hall conversation → `MissionBoardGameLogic` (added only at mission start by `BoardGameCampaignBehavior`) + `MissionGauntletBoardGameView` | Logic never added. Talking to the game host threw; the interiors branch now offers no talk to him | needs build (about a day) |

**Physical designs.**
- **Armies that follow you.**
  - Called parties already walk up as mirrored parties (`PartyMirror`) and then escort the main party, which follows
    the player.
  - Build: `PartyMirror` skips parties attached to the main party, and an `ArmyColumn` (EscortColumn's spawn queue,
    slots and catch-up) lays each attached party out as its own block behind the player's column: the lord mounted at
    its head with his banner, his men two abreast.
  - Battles already take army members (`OpenWorldBattles.Adopt`, the MapEvent's troop supplier).
  - Joining a lord's army: talk to him, then walk with his column; members' blocks sit behind his, not at their raw
    map offsets. The leash above is "Leave Army".
  - Low cohesion can show as straggling blocks (a bigger catch-up distance).
  - Depends on item 5 (real party sizes, a per-army agent budget) and on pacing (item 9): today mirrored parties move
    faster than a horse.
- **Tournaments in the arena pocket.** Walk through `_barrier_passage_arena`, talk to the arena master (add "arena" to
  `SettlementPeople`'s locations; his `spawnpoint_tournamentmaster` spot exists), join.
  - Prefix `TournamentMissionStarter.OpenTournamentFightMission`: instead of opening a mission, start `PocketTournament`.
  - Reused unchanged: `TournamentBehavior`, `TournamentVM` and its view, betting, prizes, the leaderboard.
    `PocketTournament` adds them to the world mission at run time and calls their `AfterStart` itself.
  - Our own `PocketTournamentFight`, a port of `TournamentFightMissionController` (~400 lines):
    - a fixed pool of arena teams, hostile only to each other;
    - the one player agent kept: re-teamed, teleported, re-equipped per match (`UpdateSpawnEquipmentAndRefreshVisuals`),
      immortal at 1 HP, which counts as out;
    - cleanup only of its own agents and items.
  - Leave: prefix `TournamentVM.EndTournamentMission` → `EndTournamentViaLeave` (native simulation of the rest) and close.
  - Tag lookups scoped to the pocket, by entity ancestry among `InteriorInfo.Entities` (fold into `SiegeScope`).
- **Arena practice.** A subclass of `ArenaPracticeFightMissionController` attached while the player is in the arena pocket
  (so the master's lines and payout work), with the same team, equipment and player rules. Prefix
  `SandBoxMissions.OpenArenaStartMission` (the menu route) to enter the pocket instead.
- **Hideouts as walk-in raids.**
  - World data: hideouts as a settlement kind of their own. Stamp the camp onto the world terrain at a sensible spot
    (the DLC moved them arbitrarily), not a pocket. Keep the camp's `CommonAreaMarker`, `AnimationPoint`, `PatrolArea`
    and boss-fight entities.
  - Code:
    - `HideoutPresence`: show the bandits in camp and start the native encounter on walking in.
    - Prefix `SandBoxMissions.OpenHideoutBattleMission` / `OpenHideoutAmbushMission` → `HideoutRaid`, an
      `OpenWorldBattles` variant: first wave, then truce, boss, conversation, duel or all-in, then the native
      aftermath (`hideout_place`).
    - Patch the boss lines' condition and the duel / all-in consequences (they look for `HideoutMissionController`).
    - `OpenWorldBattles` must leave a raid's MapEvent alone.
  - Stealth (the `_sv` ambush) comes later.
- **Workshops and caravans visible.**
  - Workshop signs per type, workers at their benches (the area tags above), the warehouse at the workshop.
  - Caravans are mirrored parties already. With item 5 they show their real guards; pack animals and cargo come later.
- **Tavern games in the pocket.** On entering a tavern or hall, add `MissionBoardGameLogic` and the board-game view:
  - Place the culture's `BoardGame*_FullSetup` at the pocket's `boardgame_holder`; it and the `gambler_*` chairs survive
    the pack.
  - Set its chairs from the pocket's entities, not scene-wide.
  - Give the opponent an `AgentNavigator`, which `SettlementPeople` doesn't make.
  - Seat the host at his chair.
  - Remove it all on exit.
  - The interiors branch's guard on the game host comes off then.

**Mission openers to prefix** (as Phase 0 did for conversations):
- `TournamentMissionStarter.OpenTournamentFightMission`
- `SandBoxMissions.OpenArenaStartMission`
- `SandBoxMissions.OpenHideoutBattleMission` / `OpenHideoutAmbushMission`

The board game has no opener: it runs inside the tavern mission.

**Drafted** (`src/Gameplay/KingdomClan/`, switch `phase4_fixes`):
1. `GetMapScreenActionIsEnabledWithReason` and `CanPlayerCreateArmy` with `CampaignMission.Current` hidden.
2. `SwitchToANewScreen` without the pop.
3. Mercenary and vassal offers as pop-ups.
4. Votes as "Examine / Later".
5. MapScreen's decision work and the menu's hourly tick.
6. Companion grievances.
7. `ArmyMembership`: the player in or leading an army.

Hooks are one line each: GameplayHost, OpenWorldCampaignContext (also holds campaign time while such a pop-up is open),
SettlementPresence, OpenWorldPlayer, BattleSettings.

**Test plan:** `livingnew town_EN1 1 play:kingdom` with `phase4_fixes=1`:
- join a kingdom as a mercenary by talk, then as a vassal;
- vote on a policy from K;
- create an army from K and walk with it;
- join a lord's army and leave it by walking away;
- open a vote notice;
- check that the clan screen's governor and role changes take.

**Order:**
1. The drafts and their test.
2. The notification view.
3. Workshop areas.
4. Tournaments and practice in the arena pocket.
5. Tavern games.
6. Army columns, after item 5 and pacing.
7. Hideouts, which need a world build.

## Hideouts: physical places (user decisions, 2026-10-14)
Native data: `Hideout.All` is a fixed list of 99 hideout spots on the War Sails map, sharing 12 scenes (see tools/re/HIDEOUTS_RESEARCH.md; incl. bandit_forest_sv and four sea_bandit_*_sv camps for sea raiders; desert 002/004,
forest 004, steppe 001/002, mountain 002/004 `_sv`). `BanditSpawnCampaignBehavior.FillANewHideoutWithBandits` occupies
("infests") a random free spot of the clan's culture, away from other occupied ones; clearing frees it. So hideouts
*seem* to move, but they move between fixed spots. None are in the world today.

**User decisions:**
- Every spot is a physical place, **occupied or abandoned**:
  - **occupied:** tents, fires, loot and bandits from the scene's own spawn points;
  - **abandoned:** an empty camp with cold fire pits and remnants.
  - State changes happen only out of sight.
- **The player's whole army may come** (no native troop-count cap). Bandit strength should scale so raids stay
  worthwhile, e.g. extra bandits from the clan's nearby parties or a capped scaling with the attacker's size. Decide
  the scaling at implementation.
- **Sneaking in is supported**: War Sails' stealth hideout mode (`OpenHideoutAmbushMission` logic) runs on the same
  physical camp, in place.

**Build side (world builder):** place all 99 spots with their scene's ground (cliffs, gullies, clearings) blended into
the terrain like settlements. Stream props from shared packs (7 unique scenes). The occupied and abandoned prop sets
come from the native scene's own entities.

**Gameplay side:**
- Mirror `Hideout.IsInfested` into the world.
- Discovery happens on sight or proximity: set the campaign's spotted flag and the map marker.
- Attack in place: native hideout logic, bandit leader duel, then results through Phase 0's native `PlayerEncounter`
  path (loot, renown, cleared).
- Sneak in: stealth mode with detection, as in the native ambush mission.
- Night favours stealth and attacks, as native.

**Done when:**
- a `play:hideout` test finds and discovers an occupied camp, then clears it both ways: whole-army assault and
  stealth;
- the campaign records it cleared;
- the spot becomes abandoned, out of sight;
- a later re-occupation of another spot shows up in the world.

## Roadmap decisions (user, 2026-10-15: "all defaults")
- **World map (3d):**
  - The precise map is a setting.
  - Start with one crude whole-world sheet; regional maps are a wishlist item.
  - Familiarity gives a quiet "X, ahead" line plus an "about here" ring in well-known regions.
  - Companions pencil their guess.
  - Low-skill scouts can be wrong.
  - North is up.
  - The map doesn't pause the world, and warns on danger.
- **Day/night (E1):** gameplay "night" (party speed, spotting, stealth) follows the real sun and darkness, not the
  native 22:00-02:00 window.
- **Rivers (W0):**
  - The navigation lowering budget is 15 m (16 river settlements reachable).
  - Ships stop at the head of navigation, where they can be beached or hauled.
  - The first bridge upstream is a head of navigation.
- **Roads (W1):**
  - Build now, with crossings fixed at the native bridge sites; bridges are added with rivers.
  - Parties are faster on roads and follow them (with a switch).
- **Hideouts (5b):**
  - Natural bandit response, no artificial scaling: nearby clan parties recalled, defenders hold choke points, the
    camp flees from a huge army.
  - Stealth works in real darkness.
  - The boss walks out in the world, with no cutscene.
  - Sea-raider camps have moored ships while occupied.
  - Keep "Send troops".
- **Mega battles:** distant-soldier LOD versus a full-detail cap is still open (later).

## Wishlist (beyond MVP; research allowed now, build later)
User ideas to research early and schedule after the core open world works.
- **Life in the wilderness** (moved from the roadmap, user 2026-10-14): inns, trading posts, forts, watchtowers,
  signal fires, tolls and campaign-driven camps, about 780 features by culture. The design is ready in
  tools/world/WILDERNESS_DESIGN.md (phases A-D, about 27 days), with its decisions open.
- **Bigger map: stream terrain and the walking map** (user, 2026-10-14). Today the terrain (~0.5 GB, ~1,644 weight
  slices) and the baked navmesh (4.7M faces, ~0.5 GB) load whole. At 2x scale, 4x area, that's an estimated 22-25 GB
  private, too much for 32 GB with battles.
  - **What it needs:** stream terrain nodes near the player (TerrainLod node swap works: tools/re/terrain_node_notes.md),
    and navmesh by region (the naval session's NavmeshImportPatch makes imports incremental, ~690 → ~30 ms).
  - **The result:** memory stays roughly flat whatever the map size, which unlocks ~1.5-2x scale.
  - **Beyond a few hundred km:** origin rebasing (float precision).
  - **Design catch:** campaign-day length grows with scale (today ~48 real minutes per day), so judge the scale after
    a real ride across the current map.
- **Quest log as a medieval scroll** (user, 2026-10-15). Restyle the native quests screen (J) to match the traveller's
  map:
  - parchment or vellum, hand-lettered entries, wax seals for quests from lords;
  - objectives written as notes ("deliver 20 grain to the headman of Ryibelet before the new moon") rather than
    UI checkboxes;
  - locations described by road and landmark rather than marked;
  - completed quests struck through in ink.
  This is a Gauntlet prefab and brush restyle of the native QuestsVM screen, so the data stays native.
  - **2026-10-17: written and compiled, not yet run** (branch `claude/quest-scroll`, `Gameplay/QuestScroll`,
    `GUI/Prefabs/CweQuestScroll*.xml`, `GUI/Brushes/CweQuestScroll.xml`; `battle_settings.txt` `quest_style=scroll`, the
    default, or `native`; test `play:questscroll` with the screenshot `screens/quest_scroll.png`).
  - J loads our movie on the native QuestsVM. Sorting, both lists, tracking, the stages and their links, the time
    left, the quest giver's encyclopedia page and Done are all the native commands. If the scroll fails to load, the
    native screen opens.
  - The look:
    - parchment: a parchment-coloured ground under the incidents screen's paper sprite;
    - wooden rollers at top and bottom;
    - Galahad lettering in iron-gall ink, dates in sepia, links in darker inks;
    - a wax seal (the kingdom screen's seal) on quests that have a giver;
    - the giver's arms on the seal beside their portrait;
    - finished quests struck through in ink, failed ones in red;
    - pencil tally marks for counted progress;
    - an ink tick for done tasks and for followed quests.
  - Not yet: real per-quest wording ("deliver 20 grain to..."): the text is still the native log's. Wax seals don't
    tell lords from notables.
- **Portage: carrying ships overland** (user, 2026-10-15). Light ships (e.g. Nord and Sturgian longships, small
  river boats) can be hauled or carried over land by their crew, on rollers, between rivers and seas, around rapids and
  across necks of land, as on the Varangian and Rus river routes. Slow, crew-heavy, and vulnerable while hauling.
  Research: tools/re/NAVAL_WISHLIST.md (naval session).
  - **2026-10-17: written and compiled, not yet run** (branch `claude/portage-embark`, `Gameplay/Naval/Portage`,
    `battle_settings.txt` `portage=1`, test `play:portage`).
  - Which ships: light shallow hulls and the plain longship, and every ship of the party must qualify.
  - Crew: max(skeletal crew, 3 men a tonne), with animals counting 4.
  - How it works: Ctrl+G going ashore (or by your ship at a shore) hauls them. The flagship is dragged as a visual hull
    along your track, with up to 12 haulers. You walk at 35 % speed. Ctrl+B at deep water launches them at once.
  - Not yet: the campaign speed model for AI, damage to hauled ships in a land battle, portage tracks on the map, AI
    parties hauling.
  - **2026-11-14, a crash on v1.5.7 and its guard (proven for the haul: run 20261114_211038).** Ctrl+G from the helm crashed the game (runs
    20261114_201811, 20261114_195159): going ashore removes the ship in the frame the hero leaves its deck, and War
    Sails' `NavalShipsLogic.PlayerControlledShip` is only cleared when the ship's controller changes, on the ship's own
    tick. The removed ship stayed the player's ship, and the ship control HUD read its team (gone with the removal).
    The same path runs when you go ashore at a port from the helm. `naval_player_ship_guard` (default 0, branch
    `claude/fix-portage-hud`): as a ship is removed it stops being the player's ship (`NavalViewPatches`, a prefix on
    `RemoveShipAux`; nothing per frame). `play:portage` now goes ashore from the helm on purpose and checks the HUD is
    on the relaunched ship.
  - **2026-11-14, nobody at the ropes (run 20261114_204631, the first run to get past the crash).** Each hauler is
    spawned at his place beside the hull, and a place with no navmesh is skipped. Going ashore from the sea the hull
    starts in the water, so all 12 were skipped and none came later: "the hull shown (20 m), 0 haulers".
    `portage_haulers_ashore` (level 1, same branch; run 20261114_211038: 7 of 12 men, all at the hull): such a man starts on the shore by the hero and
    walks to his place as the hull comes up. The same run showed the speed cap works (2.91 m/s for `portage_speed`
    0.35; 42 m in 20 s); the test read the limit as a multiplier and is corrected.
    Only 7 of the 12 men found ground: the hero stands at the water's edge and the ring's seaward half is over
    water. `portage_haulers_ashore=2` (branch `claude/portage-haulers-fan`) tries a fan on the inland
    side first, then the ring. Run 20261115_085926: 12 of 12 men start on the shore and all 12 are at the hull
    after a 48 m haul (10 within 12 m); level 2 is the default from that branch on, 1 is the ring alone.
  - **Docking at a port** takes the same removal. Run 20261114_211038: with the guard on the dock at Pravend went
    through; with the guard switched off in the same load it crashed, as 0.1 and 0.1.1 would. Both docks were forced
    (the test widened the 70 m landing reach), so an unforced port dock is not proven by that run. `play:setsail`
    now widens nothing: with the guard on it launches from a shore by the port (Ctrl+B) and docks (Ctrl+B aboard),
    then runs the port menu's Set sail and ends aboard. Mode words for proofs: `dockoffline` (Ctrl+B by the port
    with `naval_player_ship_guard=0` and `naval_dock_at_port=0`, the off line for 0.1.1 players: the fleet should
    anchor) and `dockguardoff` (the dock with the guard off, last: it crashes v1.5.7).
- **Embark anywhere on water** (user, 2026-10-15). Board your ships from any suitable shore, sea or river, not only at
  ports or a parked fleet as in native War Sails. Shallow and deep water rules, landing craft, and what happens to
  horses. Needs rivers in the world (roadmap W0).
  - **2026-10-17: written and compiled, not yet run** (branch `claude/portage-embark`, `Gameplay/Naval/ShoreLaunch`,
    `NavalShore`, `battle_settings.txt` `embark_anywhere=1`, test `play:embark`).
  - Ashore, Ctrl+B with deep water (the sea, or the carved rivers' navigable reaches) within 40 m launches the ships.
    The shore must be naval on the campaign map too.
    - The fleet arrives as War Sails times it: at once if anchored near, else after it comes round.
    - Then the party boards at the shore.
  - At sea, Ctrl+B with dry ground within 70 m goes ashore. The fleet stays anchored there, as natively, and is shown
    while you're near.
  - Horses stay in the roster, as natively; riders board on foot.
- **Living world, travel, people, war and immersion** (user, 2026-10-15: "I like them all"). Research and plans:
  tools/design/WISHLIST_WORLD.md (world and travel) and tools/design/WISHLIST_SOCIETY_WAR.md (information, people, war,
  immersion).
  - **Living world:**
    - daily routines: markets by morning, taverns by night, gates shut after dark, guard shifts, villagers to the
      fields;
    - war leaves marks: villages burn and are rebuilt, battlefields keep bodies, crows and graves, sacked towns are
      damaged;
    - seasons and weather that matter: mud, floods, snowed-in passes, fog for ambushes, fields changing;
    - wildlife and hunting;
    - market days and culture festivals.
  - **Travel and survival:**
    - making camp at night: tents, fires, sentries, resting as the time skip;
    - fatigue for men and horses, plus foraging;
    - night travel: darkness, torches, getting lost;
    - a baggage train with wagons and camp followers that can be raided.
  - **Information and people:**
    - news travels physically: rumours, travellers, messengers, and no instant global log;
    - messengers with letters, riding both ways;
    - being recognised: faces, banners, regional reputation, disguises;
    - crime and law: outlaws, bounties, arrests, smuggling;
    - companions banter on the march and at the campfire.
  - **War:**
    - parley before battle: face to face, surrender demands, champions' single combat;
    - ambushes using terrain;
    - siege camp life: trenches, disease, starvation, desertion, sorties;
    - your own properties as real places: workshop, house, castle hall with your court and family.
  - **Immersion:**
    - heraldry instead of floating name labels;
    - music and ambient sound by region and situation;
    - first-person view and a cinematic photo mode.
    - **Built on `claude/sound-camera`** (code only, behind switches; status and decisions in WISHLIST_SOCIETY_WAR
      §11 and §12):
      - `world_music`: battle music in place, music silenced indoors, the ambient parameters;
      - `ambient_beds`;
      - `world_camera`: the free camera on Home (1.5 km, watch only) and `first_person_start`;
      - `photo_mode`.
      - Tests: `play:sound` and `play:camera`.
- **Seamless doors, part 2: the live doorway view and polish** (from turn 3b's open items).
  - Live view: both render-target routes crashed (SceneView on the mission scene; a TableauView with
    MapConversationTableau's setup). Try a minimal view (no shadows or postfx, render on demand), else a second scene
    holding only the pocket's meshes.
  - Blend the lighting switch over the last metres.
  - Snap the outside quad and leaf to the doorway's navmesh edge (town_EN1's tavern quad sits ~0.5 m off).
  - Fix the 0.8 m camera step going into town_EN1's tavern.
  - Precompute OutsideDoor's 17 ms navmesh search.
  - Verify real-player reach at town_EN1's dungeon and town_B4's tavern exit.
- **Ambush system, both ways** (user, 2026-10-15).
  - **You ambush:** pick a spot (forest edge, ridge, gully, river crossing, road bend); hide formations (crouched, no
    fires, no banners); set the trigger (on your signal, when the enemy is within X m, or at a crossing); spring it.
  - **Effects:** the enemy is caught in march column, with surprise morale shock and slow reaction; archers get first
    volleys.
  - **You get ambushed:** bandits and enemy armies use the same system on roads (ties to roads W1, ambush sites).
  - **Detection:** your scouts (Y) and the Scouting skill can spot an ambush, as can night, weather and terrain cover;
    the AI can spot yours the same way.
  - **Campaign:** wire it to party AI so lords and bandits choose ambush sites and wait.
  - Research and plan: tools/design/WISHLIST_SOCIETY_WAR.md (section "Ambushes").
  - *Status 2026-10-17: first cut built and compiled, not yet run (branch `claude/ambushes`, switch `ambushes`, off by
    default; test `play:ambushes`, see ROADS_DESIGN 7.3).*
- **A much larger dialogue tree** (user, 2026-10-15): more actions and more ways to gather and share information.
  - **Ask anyone** (by role):
    - directions and distances ("the road to Epicrotea?");
    - where a lord or army was last seen;
    - local rumours and news (ties to physical news);
    - prices and goods;
    - bandit activity and hideouts nearby;
    - recruits and mercenaries;
    - local lore and history;
    - weather and road conditions.
  - **Share intel:** report an enemy army's sighting to a lord for relation and influence; warn a village; spread
    rumours or propaganda; feed false information.
  - **Actions:** hire a guide or escort; pay for information; threaten or bribe; ask to join a hunt or patrol; ask
    villagers to hide you.
  - **Answers vary** with the speaker's role, culture, local knowledge and relation, and can be wrong.
  - Built on native dialogue (`CampaignGameStarter.AddPlayerLine` / `AddDialogLine`, conditions and consequences).
    AI-driven dialogue (e.g. AI Influence) stays deferred until mod compatibility.
  - Plan: tools/design/WISHLIST_SOCIETY_WAR.md (section "Dialogue").
- **Physical looting and captured horses** (user, 2026-10-15).
  - **Loot from bodies:** after a fight, walk among the fallen and take a dead or defeated man's weapons, armour
    and purse (an interaction on the corpse, with the native inventory as the transfer screen). Your men also strip
    the field over time, so loot is gathered physically instead of only arriving as the native loot screen; native
    loot stays as the default.
  - **Captured horses:** riderless horses stay on the field and wander. You and your men can catch and lead them, or
    mount them (native mount logic: a loose horse, then mount), and they join the party's horses.
  - **Bodies persist for a while,** under a corpse budget (ties to "war leaves marks": battlefields with crows and
    graves).
  - **Native pieces:** the item drops on death, CorpseDraggingMissionLogic, loose-horse handling (the big-battle
    patches already stop AI remounting loose horses), and the MapEvent loot rosters. Decide how manual and native
    loot share the spoils, so nothing doubles.
  - *Status 2026-10-17: built and compiled, not yet run (branch `claude/looting`, switch `physical_loot`, off by
    default; test `play:looting`). How the spoils are shared:
    - A prefix on `PlayerEncounter.DoLootInventory` takes the native loot roster instead of showing the screen.
    - Horse items go to the fight's riderless horses (held where they stand); the rest is shared over the enemy fallen.
    - On foot at a body, the use key opens the native loot screen on its share.
    - A loose horse can be mounted natively, or led from the saddle.
    - The men strip bodies and round up horses two at a time.
    - Leaving the field (400 m) or 8 minutes on brings in the rest.
    - The total is exactly native, plus any horse caught that the loot had none for.
    - A simulated battle keeps the native screen.
    - Purses (2026-10-26, switch `loot_purses`): native pays the player's plundered gold (`MapEventParty.PlunderedGold`,
      shared by contribution; a leader hero's loss after defeat, or half a bandit party's trade gold) at
      `CommitGoldChanges`, before the loot step. A prefix there holds the player's share back when the fight's enemy
      fallen are known; the loot step lays it as purses (about one per 25 denars, never more than one a body, the last
      body gets the remainder, so the sum is native's). Searching a body, or your men stripping it, pays its purse; the
      leftovers are paid when you leave the field, save, or the mission ends; a fight with no fallen recorded pays at once.
    - The player's own fallen (2026-10-26, switches `loot_own_fallen`, `loot_own_fallen_pct`=35): after a win, some of the
      player's own killed men (not heroes) carry one piece of their kit, picked by native's casualty rule
      (`GetExpectedLootedItemValueFromCasualty`, `GetLootedItemFromTroop`); the body can be gathered like any. Native gives
      nothing from your own dead, so this is the one place the total exceeds native's: set the percentage to 0 to remove it.
    - Not yet: a corpse budget, crows and graves.*
- **Stealth sieges.** Infiltrate a besieged town or castle at night: open a gate, sabotage engines, poison supplies,
  kill or capture the commander, or free prisoners. Build on War Sails' stealth and sneak-in logic and the native
  stealth hideout mode. Research: siege stealth design (sieges session, tools/re/SIEGE_WISHLIST.md).
- **Player-chosen breach points.** Place ladders and siege towers anywhere along a wall, not only at the native
  deployment points. Research: generated ladder and tower attachment, navmesh and path faces, AI lanes, tower path
  ground.
- **Destructible walls everywhere.** Any wall segment of any town or castle can be breached by engines, not only the
  native breachable sections. Research: per-segment broken variants or runtime fracture, breach navmesh, AI.
- **Single-soldier orders** (user, 2026-10-14). Order one man, not a formation: "take down that guard with your
  bow so we can put a ladder at the back." Look at a soldier, pick an order, look at the target: shoot, take down,
  follow me, hold here, use that gate or ladder. Fits stealth sieges and player-chosen breach points. Research:
  tools/re/SIEGE_WISHLIST.md section 4 (per-agent target and scripted-position calls, firing spots, detection).
- **Wall upgrades shown in the world** (later; user 2026-10-26 "don't do it now"): all three wall levels shipped and the
  loader showing `Town.GetWallLevel()`, ~3-5 days (S1); the builder bakes the starting level (`--own-wall-levels`).

## Running alongside all phases: engine, performance and look
- **Whole-map land (first).** Generate heights for the whole map (`cells_naval_full/`, which the ground session is
  producing). Rebuild the world on them. Re-run the soak and memory tests, because every figure measured so far was
  on a mostly-sea world.
- Native-matched countryside ground: [a separate session](#local_40084881-6ebf-4cfc-b782-b2d28acbe475) is building
  it. Floating grass goes there.
- The rest stays here:
  - the remaining town-streaming hitches;
  - the day/night crash at 20:29, then switching day/night on;
  - the path-search patch test;
  - bigger battles.

---

## Lean process (user, 2026-10-15: "focus on building and then we can playtest for kinks")
- **Each turn:** build the feature, then ONE smoke test (the game starts, the feature works, no crash), then merge.
  About a 2-hour timebox.
- **Small problems** go into "Known issues for playtest" instead of fix-and-rerun loops. Crashes and blockers still
  get fixed.
- **The full regression** (play:all, interiors, big2000) runs only at milestones: before the user playtest, or after
  a risky merge.
- **Order from now:**
  1. 3c (done)
  2. sieges 4, round 1 (done: an in-place campaign siege runs, not yet decisive)
  3. naval 5 (running)
  4. sieges round 2: ladders and walls, decisive result, native result handover, scoped path cap, layer hitches
  5. E1 day/night
  6. 3d world map
  7. world rebuild (roads W1, floating ruins, gate check) (done 2026-10-15, see "World rebuild (2026-10-15)" below)
  8. hideouts 5b
  9. rivers W0
  10. sieges round 3: ladder faces off until the ladder is raised, a decisive result with the native handover,
      local island-update hooks for the layer and tower hitches
  11. kingdom and clan 6
  12. vanilla completeness VC1-VC6 (user, 2026-10-15: "yes")
  13. mega battles 7
  14. playtest, then the wishlist

## Resume notes (ground session, build-only work, 2026-10-15)
If the laptop slept mid-run, check these before continuing. Builds use the scratchpad script `build_full_world.ps1`
(BuildLock), `-Scene cwe_naval_full -Stream -Default [-Hideouts]`. It runs build, pack, interiors, siege layers and the
gate scan; each stage logs `exit 0` in `full_build_run.log`.
1. **World rebuild (roads, floating ruins, wall strips, 133 siege layers): done**, smoke PASS, commit bb03bdd.
2. **Hideouts 5b build: built** 22:18 (`-Hideouts`, commit 1b8f04c). Settlements pinned (option a): the relax output
   is identical to the last build. The laptop slept mid-build and it resumed. Smoke `livingnew town_EN1 1
   hideoutvisit` PASS (23:04).
3. **Rivers W0:** V0 `river_data.py` (e09dd5b), V1 `rivers.py` water plan (ded2426) and V2a settlement water behind
   `--settlement-water` (7a7345a) are committed; all offline so far. Before the V2a build: run `meshdump
   editor_plane_high` to confirm `settlements.PLANE_HALF` (assumed 1 m). Next build (only when the coordinator
   frees the BuildLock): `build_full_world.ps1 -Scene cwe_naval_full -Stream -Default -Hideouts -Water`.
4. **Roads graph fix** (3ea58e8) is offline only. The shipped world's `native_road_graph`/`nodes` files still have
   the old split graph; nothing reads them yet, and the next build regenerates them. Check with `road_check.py`.

## Known issues for playtest
- **Settlements far off the map's heights (after the Sargot pilot; S1, 2026-10-26).** Some mountain settlements' native
  ground sits 150-270 m from the world's: level offsets town_N2 267 m, town_N1 189 m, castle_N3 / castle_N9 ~155 m (Nord,
  some Aserai). settlements.apply_terrain sets the offset dz as the MEDIAN of (world - scene) over a 40 m band past the
  own edge, which on a steep mountain map lets one side of the town sit far above or below the world, and the blend ring
  (even 49's adaptive reach) cannot absorb that: rings stay at 60-75 deg p99. Proposed fix: choose dz to minimise the
  largest edge mismatch round the whole edge (as 49 does for hideouts), and where that still exceeds ~30 m, move the
  settlement's world position (relax) to the nearest spot whose ground fits its scene's edge, within a few hundred metres.
- **Playtest 2026-10-26 12:37-12:52 (world build 46, DLL main 85c4d859, new campaign at Epicrotea; snaps 042-047):**
  stopped by the user: "the world doesn't look right at all".
  - Giant scanned rocks (build 46's rock pilot): a green-streaked wall hundreds of metres high west of Epicrotea, a beige
    sheet over Stathymos, a rock canyon with a house on top at Seordas; the ground looks like water where the rocks hide
    it. Terrain data ruled out (S1: 46's heights equal 45/44c's, ring checks 0.04-0.28 m); placements sane; the meshes
    are 100-1000x too big (import unit slip suspected). rock_pilot=0 set live; G3 re-imports at the right scale.
  - **See-through ground = the terrain ring** (perf bisect 13:10, spot 24466,26103: v1 ring on = a blue mirror with sheep
    standing in it; v2 terrain_ring=0 = a normal meadow). Its fine nodes draw the ground sunk below the water fill while
    physics and objects stay true; the same bug as 10-24's Epicrotea market. terrain_ring=0 set live 13:15; S2 finds the
    render-side cause. The streaked wall at 24833,25778 stays without the ring: a second cause (crop_calendar test next).
  - Far shells crashed the loader once allowed to load (their chunk scenes were deleted by the loader's start-up
    cleanup after every build; fixed 828813d3 + guard 4e50d9c9; far_shells=0 live until the next build regenerates them).
  - Building flicker, still (S2: suspect engine occlusion culling of streamed pieces; occlusion_culling exemption test).
  - Grass pops in visibly near the player (S5: FloraStream).
  - Far shells never load ("loading town_EN1 (0/22)"; the settlements slice never grants far_shell_chunk_ms; S2).
  - tile_k49_51 re-unpacked every ~35 ms (8,001 times; StartUnpack re-called each frame for near-props units; S1).
  - Earlier, during a perf run: grass growing up through Epicrotea's shallow town water read as see-through ground at
    dusk (fixed in the builder, ROLE_VERSION 17, next ground build).
- **Freeze in the first world frames (2026-10-18 23:26, two sessions' runs; static RE of the hang sampler's stacks,
  TaleWorlds.Native.dll RVAs):** not a lock, not memory pressure, not our code. It is another per-frame paged scratch
  allocator overflowing, the same family as the bone-mapping one (`tools/re/battle_deadlock_notes.md` on the
  agent-cap branch).
  - **Main thread:** `0x229437` job loop → `0x2675C` `rglFrame_move_task` → `0x34859` engine frame → `0x7DBF6` →
    `0x44E64` `TaskScheduler::wait` → `0x2C8EB` 1 µs condvar poll. It waits for a frame job; no managed frames.
  - **Six workers** spin at `0xDA264..0xDA269` (`movzx ecx,[rbx]; test; jne`) in **`0xDA1C0`**, a paged allocator:
    `lock xadd` cursor, 4,096 entries a page (`shr 0xc`), 64 pages (`pages[64]` at +8, `notReady[64]` at +0x208,
    struct 0x248), page = 0xA0000 bytes (**160-byte entries**), **no bounds check**: past 262,144 entries in a frame the
    page index runs into the `notReady` bytes and the waiters spin for ever. Its twin **`0xDA0E0`** (304-byte entries,
    page 0x130000) sits beside it.
  - **Who fills them:** **`0xD6F90`** (twin `0xD70D0`), called ~25 times by the render-list job **`0xC3090`** (via the
    thunk at `0xDC81C`, run on the worker loop `0x2297C0`): for every object of a list it takes one 160 B and one 304 B
    slot and stores their pointers at object +0x288 / +0x290 (indices at +0x214 / +0x218). The pools are
    `engine+0x23C8` and `engine+0x2860`, double-buffered by the index at `engine+0x2858` / `engine+0x2CF0`, reset each
    frame in **`0xD4140`** (the same reset as the bone allocator), read page by page in `0xB2E10`, `0xB3250` and
    `0xB34D0` (64-page loops, likely the GPU upload).
  - **So the trigger is a frame with more than 262,144 render objects**, the count, not the memory. A suspect, not
    shown: the first frames with everything streaming in at once. In runs that did not freeze, "roads: 626736 dirt
    patches ... streamed within 600 m" is logged ~4 s after the hang sampler arms; in the frozen run nothing is logged
    after the sampler arms.
  - **Fix (native-patch owner):** raise the page shift 12 → 15 in `0xDA1C0`, `0xDA0E0`, `0xD6F90`, `0xD70D0` and the
    readers (`0xB2E10`, `0xB3250`, `0xB34D0`; check every user of `engine+0x23C8/0x23D0/0x2860/0x2868`), and the page
    allocation sizes and GPU buffer to match, as was done for the bone allocator. Meanwhile fewer objects in a frame
    (road patch density, flora) lower the odds.
- **R4 / R5 / R3b world (2026-10-17 19:10, cwe_naval_full, `-Hideouts -Water -Rivers -Roadside -RoadDecals`):**
  - **Bridges (R4):** 38 road crossings of the carved rivers; 32 within 300 m of a campaign bridge site are bridged
    with `stone_bridge_wide` spans (111 pieces; the meshdump showed `stone_bridge_wide_extension` is only the flat
    approach slab), the rest stay fords. Each deck is grid navmesh at the deck height (171 grid points). Snap: the
    arcade at (20346, 19959) stands over its valley, arches clear.
  - **Deep water:** grid navmesh cut where settlement water or an upper river is over 0.8 m deep (9,410 grid points);
    the fords keep theirs.
  - **Roadside (R5, first set):** 115 junction landmarks, 13 pass towers, 249 village wells, 36 ferry landings (a dock
    and a moored fishing boat each), one static group. **Frame cost: none measurable** (`riverab` at the EN1 approach,
    413 props: p50 19.3 ms shown vs 19.5 hidden).
  - **Road decals (R3b redo):** 31,197 native `road_part` decals on the T1 / T2 approaches within 350 m of towns and
    castles, baked static (no occluder rebuilds). **Frame cost: none measurable** (p50 18.2 ms shown vs 18.3 hidden),
    so they stay. Fences and milestones still wait (no milestone prefab, fence piece lengths unmeasured).
  - **The Epicrotea pyramid is gone** (rebuild 2026-10-17 22:24): it lay in EN1's blend ring, just beyond its own
    ground, and the despike only looked at own ground; now every vertex the stamping changed (14,329 eased, was
    4,919). A smaller cone by the terrace edge east of it remains (a scene slope). Rebuild: 34 of 40 crossings bridged
    (33 stone, 1 timber), 266 gates, 0 broken. Ferry-landing docks unseen: both snapped landings sit under town walls.
  - **`--navmesh-arrays` A/B:** the same build with and without it gives byte-identical navmesh.bin (570,598,627 B).
  - **Sieges, false "walls taken" at EN1 / V1:** not the world. The baked navmesh and the runtime (free roam,
    `facecheck`) show id 0 at every reported spot; the id-1 faces appear during the siege. Suspect: native
    WallSegment's breach merge, `MergeFacesWithId(overDebrisInside, properGroundInside, 1)`. Handed to the sieges
    session.
  - Builder RAM: 13.9 GB peak (settlement props, with the navmesh still held). Navmesh now written and freed first;
    `--navmesh-arrays` (phase0) held the builder at 7.4 GB through the navmesh steps.
- **Playtest round 3 world (2026-10-17 01:12, cwe_naval_full, `-Hideouts -Water -Rivers`):**
  - **Town ground fixed:** settlement soil, earth, straw and manure paint with a town-ground role (`ground_soil_b_d`),
    paving with the paved road. Epicrotea's market shows its paving and packed soil.
  - **Fords:** roads are laid before the rivers, and the channels skip ~13 m either side of a road (causeway fords).
    Roads: 576 of 594 links, 452 of 469 settlements connected (as before the rivers). Bridge pieces: still to do.
  - **Despike, strict:** single-vertex spikes and pits only (a local extremum against all 8 neighbours, more than 4 m off
    their median, outside walls): 3,690 vertices. The first rule eased 84k, real ridges included. Largest: 26-36 m
    spikes on the rims of the sea-raider hideout coves (sea_bandit, ~164 m out) and 33-38 m pits by town_V7. **The grass
    pyramid NW of Epicrotea is still there:** it is two vertices wide (a scene mound about 25 m across), so it is not
    a single-vertex spike.
  - **River planes cost about 1.3 ms** at a river (`riverab`, 185 m from Epicrotea: hidden 13.5 ms, shown 14.8 ms; the
    first shown phase, 22.6 ms, still had the teleport's streaming in it). Below the 15.7 ms baseline: no cheaper
    option needed now.
  - The hideout rim, town_V7 and bridge spot-checks fell at night in the snaps run, so they are unseen. Smoke: the
    `snaps` run (encounters off) and the `riverab` run, no crash, peak private 18.9 GB.
- **Water and rivers, world build 2026-10-17 00:15 (cwe_naval_full, `-Hideouts -Water -Rivers`):**
  - **S1 settlement water:** 122 settlements, 1,331 planes. Their own channels are carved into the world ground
    (6,090 vertices: shallow wet ground only, outside the walls, no widening). Epicrotea's river holds water with the
    longship in it (snap 0 of the rerun), but people wade straight through it (the grid navmesh stays walkable).
  - **S2 rivers:** 459 river lines; 128k vertices lowered (p50 6.4 m, p90 17.3 m, cut capped at 25 m); 3,235 local
    water planes on the upper reaches; 7.2 km navigable (global sea, ships). Roads crossing the new channels lost
    links: 557 of 594 routed (was 576), 444 of 469 settlements connected (was 452), until crossings exist (S4: bridges
    and fords).
  - **S3 coast:** 185k vertices of campaign land raised out of the sea, 65k of campaign sea lowered into it.
  - **Playtest 2 rerun** (`snaps:`, same spots): the pit in town is gone; the dock props stand on the ground; the
    pyramid NW of Epicrotea is still there (a real scene mound about 25 m wide that the 12.7 m grid can only draw as a
    peak; the despike outside the walls, 41d1e57, is not built yet); the bridge is unchecked (night). The river view
    near Epicrotea showed two water surfaces at a hard edge; it needs a daylight look.
  - **Town ground is plain grass** (snap 9/12/13): Epicrotea's own layers inside the walls are forest floor 36%,
    soil 16%, earth 11%, grass with flora 18%, road paving 5%. They map to soil and road roles, but the grass flora
    covers them. The flora inside settlement footprints needs reworking (next round).
  - Frames in the snaps run averaged 21.8 ms (teleports and screenshots included; the plain roadwalk was 15.7 ms
    before the rivers). The 3,235 river planes' own cost is not measured yet.
- **World playtest round 3 (user, 2026-10-18 18:36-18:42, main c7949ce, world built 18:18, around Epicrotea; snaps
  020-023):**
  - **BLOCKER, controls (phase0): the player can't get back on their own horse after dismounting.** MountProbe:
    - 14 Agent.Mount calls with every native check passing (skill, CanRide, act_none, not rearing, no rider,
      0.8-1.6 m);
    - every one left "flags None, NOT on" 1.5 s later, so the engine never starts the mount action;
    - play:controls never really tested the remount (its dismount step failed first).
  - **Water (ground session):** rivers near Epicrotea are disjoint flat rectangles at different heights:
    - a plane over a dry valley (020);
    - a hard diagonal cut on bare ground (023);
    - the river port's longships and boats on dry ground behind a water strip (022).
  - **Floating grass** slab over a hilltop (021), still present since round 1.
  - Frames 19-30 ms at 4x horse speed; 450 agents; private 18.3 GB. The game exited cleanly.
- **World playtest round 2 (user, 2026-10-16 23:37-23:50, Epicrotea; snaps 006-019):**
  - **World (ground session):**
    - S1 carving glitches: a deep pit in the town (018), a terrain pyramid spike (008), a water plane on flat dry
      ground (006).
    - The town bridge buried in a mound (007).
    - Floating bushes, grass, a tree, a bucket and a plank (008, 009, 010).
    - The town ground is plain grass instead of native town ground (012).
  - **Controls (phase0):** controller orders can't be selected, only R2's flag works (014); no mounting inside the
    town although the prompt shows (011).
  - **People and interiors (interiors session):**
    - NPCs on roofs and stall canopies (013).
    - An overcrowded market (017).
    - An NPC stuck walking into a cart, with an odd "...of the Brotherhood" name (010).
    - An empty tavern (016).
    - A fire on the lord's hall floor with no hearth (019).
  - **Doors (interiors lighting session):** the black doorway reads as a bug (015); a baked interior view or
    better is needed. Built on `claude/doorway-view` (stills plus warm and daylight gradients, self-lit): needs
    `interiors doorstills`, then a portal run with shots.
- **World playtest round 1 (user, 2026-10-16 22:57-23:02, Epicrotea / town_EN1 southwards, fast horse 4x; snaps in
  Modules/CalradiaWorldEngine/playtest/snap_001-005):**
  - **BLOCKER: controls lost after an encounter.** After the looter talk (encounter_meeting over the world) and the
    fight starting, the gamepad cursor stayed on screen and attacks didn't work; Esc and M didn't recover it.
    Fix on claude/fix-input-focus (phase0 session).
  - **Boats and jetties on dry land** around Epicrotea (snaps 1-3), and some boats floating. Riverside props are
    stranded while settlement water is off and the rivers aren't carved (world session).
  - **Grass and turf strip not following the slope** on a ridge 266 m S of Epicrotea, plus a small object above
    the slope (snap 3); more floating grass and rocks reported further S (snap 4) (world session).
  - **Each snapshot causes a ~1 s hitch** (the capture itself). Otherwise frames ran 14-19 ms at 4x horse speed,
    with no streaming hitches.
- **User play session (2026-10-16, free play `explore.ps1 -New -Naval -Start town_EN1`, sieges-branch DLL):** the user's
  verdict: "definitely janky ... very unpolished, but from a tech demo perspective ... good start". What worked: walking
  freely, town to village on foot, towns visible in the distance, weather and sun moving on their own. Reported:
  - **Floating grass** (still), **floating objects**, and **weird patches of water**. The water is most likely the new
    settlement water planes (rivers V2a, 1,332 planes, mesh size assumed and never checked in game).
  - **The land feels fairly empty.** Flora budgets are low (grass x0.26, trees x0.14), and there is no wilderness
    content yet (that's on the wishlist).
  - **No other parties seen.** The log shows parties working but sparse: in 20 minutes, a caravan of 29 men at 176 m,
    and looters and a lord's party at about 700 m. With ~1,490 parties over the whole map, few come near.
  - **The sky changes quite a lot, unnaturally.** Cause found: real-time pacing (`pacing`, a day = 47 min) is OFF by
    default, so free play runs at explore.ps1's TimeScale 0.1, a campaign day in ~13 real minutes. The light-level
    hour also jumps (13.85 -> 15.18 -> 16.15 in 20 s). Fix: pacing on by default (the user's real-time travel
    decision), and smooth the director's light-hour steps.
- **Code review integration (2026-10-16, branch `claude/code-review-integration`):**
  - All 29 commits of `claude/cloud-code-review` kept. They compiled as they were; each fix was checked against the
    code. One guard was added: the navmesh-import reset at a mission's start now skips a mission opened over the
    running world (the world's blocks are still live).
  - Fixed on the way: **saves could not be loaded** (on main, since the world map). A save archive stores each
    entry's length in 16 bits, and the world map's ~44 KB travel string ("cwe_travel_v1") overflowed it: "Array
    dimensions exceeded" on every load. It is now saved in 8,000-character chunks; old saves still read.
  - Regression:
    - `play:all`: 17 of 20 pass;
    - `permanence` passes on rerun: 6 prisoners chained behind the column, a dismissed party's 10 men in view walk on
      and leave only unseen, 0 in-view events;
    - interiors: 34 entries, all inside, worst frame after an entry 89 ms. It ran out of its 25-minute timeout on
      the last town, slower than before;
    - big2000: peak 93 ms.
  - **Frame-time regression: fixed (ground session, 2026-10-16, 0070afc).** Two jumps in the run logs: 20-22 ms until
    15:24 on 10-15 (E1 day/night already on, so not E1); 44-90 ms from the world rebuild (17:42); 27-37 ms on the
    hideouts world; then 44-56 ms from the 00:34 code merges.
    - **Roads:** RoadStreamer laid two dirt-patch mesh entities every 3 m within 600 m. With the R1 network there were
      2,356 around town_EN1 against 234 before, rebuilding the occluder while they streamed. The roads are painted
      into the terrain now, so the patches are off by default (`road_patches=0`).
    - **Prisoner columns** (cloud merge): `prisoner_walkers` 40 -> 12, chains drawn within 35 m (was 70).
    - **After** (`livingnew town_EN1 1 perfab`, 30 s phases):
      - plain world 16.5-18.5 ms (road patches forced on 18.5, off 16.5);
      - big2000: the 10-s mean peaks at 29.4 ms (avg 24.3) against 93.4 (avg 60.3) in the 02:07 run.
    - Not separately measured: the prisoners' own cost (none were in view in the A/B window).
  - **World rebuild 3 (2026-10-16, cwe_naval_full, BuildLock 09:56-10:35):** the perf fixes, the road graph fix
    (1,472 segments; all 258 neighbour pairs by road, median 1.30x), hideouts, settlement water (V2a: 123 settlements,
    1,332 local water planes, 652 edge tiles left dry), and "inside the castle" ids only inside the walls (2,649 faces
    outside them lost the id). Gates: 266, 0 broken. Smoke `roadwalk`: 870 m, 34 of 34 steps walkable, plain-world
    frames avg 15.0 ms (10-s max 22.5 at load), peak private 18.0 GB. The laptop slept mid-way through the first smoke
    run; the rerun passed.
    - Settlement water is not looked at in game yet. The planes are the battle tiles' native water_plane
      (Clear Puddle); their look over each moat and river, and any edges showing, are unchecked.
    - **Sieges (b), the wait frames, are not lost in the bake.** town_EN1's siege layer pack holds its 84
      WallSegments, 10 `wait_pos`, 12 `middle_pos` and 4 `attacker_wait_pos` children (native has only 6
      `attacker_wait_pos` in the whole scene; 2 are not in the siege variant). The peacetime bake strips WallSegment
      scripts, so the world has none of its own. "0 of 84 with an AttackerWaitFrame" therefore points at the runtime:
      the layer's copy into the world, or WallSegment's tag lookup at init (most segments natively have no attacker
      wait position anyway). For the sieges session.
  - **Siege-layer navmesh in the bake (sieges Q3), 2026-10-16: built and measured, then switched off** (`--bake-siege-nav`,
    default off):
    - Bake: 5,517 faces for 133 settlements, one contiguous block each at the navmesh end, welded through the
      settlement's own vertex and edge maps (6 skipped by the edge guards). Ids 2,000,000 + 100 x index + local;
      "Inside" variables take the slots ending in 1.
    - Id map: `native_siege_nav_<world>.tsv`, one line per settlement: `id, lo, hi, first face index, faces,
      authored=baked,...`. Each layer `.tsv` gets the same as a `baked` line.
    - Runtime: `BakedSiegeNav` registers each block in NavmeshImportPatch's hook-D table (`RegisterBaked`) and switches
      the ids off within 3.5 km. Measured: each `SetAbilityOfFacesWithId` on a baked static id cost ~0 or ~530 ms,
      so 20 s of 0.5-2.1 s frames as settlements came near. Leaving the faces enabled is not an option (ladder and
      rubble faces walkable in peacetime).
    - Next: find what makes those switches slow (likely per-face work on static faces beyond the walk), or disable
      them in the navmesh file itself. The towers' docked decks (Q3 3) were not done: they need the SiegeTower's
      docked frame and ramp pose, best captured in one sieges run.
  - **Wall-foot "inside" faces (sieges note):** at (25516,25511) and (25499,25553) the id-1 faces are elevated (z 72-82:
    wall walk and tower floors, native inside), and the ground at the wall foot has no face within 4-6 m. Agents
    there likely resolve onto the faces above. With gates shut, the walls stay sealed even with the ground strips
    baked (town_EN1, castle_EN9, town_V1 checked). A vertical check in IsInside is the sieges-side fix.
  - **User play notes (free play on the 10:29 world):**
    - "Weird patches of water": the V2a settlement water planes. The planes are the right size (editor_plane_high is
      2x2 m), but the world's 12.7 m height grid can't follow a settlement's 10-30 m channels, so under a flat
      plane the coarse terrain is below the water in some spots and above it in others. Off in the playtest world;
      it needs the channels carved (V2b).
    - Floating objects: battle-tile props were re-seated on the cell's corner height, off by over 1 m at 31% of land
      points (p99 6.5 m). Fixed (bilinear, 35d683a). Settlement props stand at their scene's own 1 m heights over
      the 12.7 m world grid, so on bumpy scenes they can still float or sink (as for hideouts, B5).
    - Floating grass: the engine places grass from our terrain itself, and it showed in the first tech demo too
      (before FloraStream), so probably terrain LOD at distance or slopes. Not reproduced yet.
    - "The land feels empty": beyond the grass radius, trees and shrubs were at 14.5% of native density (300k of
      14.4M instances). The playtest world has 450k (density x0.177) and a 300 m grass radius (was 250).
  - **Playtest world (2026-10-16 22:44, cwe_naval_full):** the frame-time fixes, the road graph, hideouts, the inside-id
    fix, the tile-prop height fix, flora far 450k with a 300 m grass radius; no settlement water, no siege-nav bake. Gates:
    266, 0 broken. Smoke `roadwalk`: 870 m, 34 of 34 steps walkable, frames avg 15.7 ms (10-s max 20.4; the two ~1 s
    frames are the test's screenshots), peak private 18.2 GB. The castle_B8 screenshot was blocked by a boulder in front
    of the camera, so the floating ruins are still unchecked in a picture.
  - **Frame time is up on main itself, not from this merge.** Plain-world frames:
    - ~20 ms on 2026-10-15 (fe55c08);
    - ~34 ms on main 02db6e9;
    - ~47 ms on main da2215c, the same as this branch.
    big2000 follows: a 93 ms peak against 37 before. Our code is ~4 ms of it; the rest is engine and rendering time
    (the world rebuild?). The Alienware helper also held 99k handles during the runs.
  - `defeat` (flaky): the prisoner menu's view was not up 0.5 s after the defeat once. It passed in the run before.
  - `parties`: 2 banner bearers for 3 formations (as before).
- **VC5 character creation and VC3 tournaments (smoke-tested 2026-10-16, branch `claude/vc-tournaments-chargen`):**
  - `play:chargen` passes. The driven native creation: Vlandia, 6 background choices. Culture, face on the player's
    agent, equipment, skills (0 -> 100) and the Vlandia starting point all carried into the world.
  - `play:tournament` passes:
    - the arena pocket keeps every native tag (3 sets, 16 `sp_arena`, `sp_arena_1..4`, 5 respawn points, the arena
      camera, the spot by the master);
    - the native way in: the master's "Sign me up", the join menu over the world, Join;
    - native brackets and view, with no loading screen; a 50-denar bet at odds 4;
    - the player's match fought in an arena body, the world agent back after it;
    - Leave lets native decide the rest and the tournament closes in place;
    - a practice fight (6 opponents, 3 beaten), then the master's payout talk.
  - Fixed on the way:
    - a crash at every match's end (the match's fighters faded while the list was walked);
    - one match had stalled for 3 minutes with 2 fighters left. Now 30 s without a blow brings those standing to the
      arena centre, and 30 s more ends the match on its scores. This did not trigger in the passing run, so it is
      untested.
  - Not checked yet: playing `playnew` by hand (native intro and creation, then the world).
  - The hero name is blank after the driven test creation (the test types no name; the native screen asks for one).
  - On horseback the arena door only says "Dismount to go inside". The tournament's own entry sets the dismount flag,
    but that does not work on the player's agent; the player dismounts by hand.
  - A match's mounted templates: the arena body gets the horse from its equipment, as native. Not checked.
  - Dropped weapons and knocked-out bodies stay in the arena between matches. Native clears every corpse and item of
    the mission, which would clear the world's too.
  - If the arena can't hold a tournament, the join menu has already handed the tournament to the player natively. The
    player gets a message, and the tournament is gone.
  - Native arenas show NPC practice bouts when nobody is practising; this one is empty until the player asks.
  - The arena interior streams in slowly on this machine: about a minute after asking, from the town centre.
- **World map (3d, 2026-10-15):** smoke run `livingnew town_EN1 1 play:map` on cwe_naval_full passed (traveller sheet:
  4096² DDS loaded in 10 ms, 8 MB; the transform round-trips within 0.5 m; open in 6-8 ms; the world keeps running;
  visits, a pencilled leg, the save string, the recognition line, 60 "where are we" answers, 20 fog-veil swaps; no crash).
  - Not exercised for real: pressing M and H (the test calls the view), left-drag and wheel input (whether
    `EventManager.MousePosition` and the widget's position share a space), right-click pins, the encyclopedia
    double-click.
  - Precise style not run: the arrow's rotation sign (`map_arrow_sign`), owner colours, the fog veil's look and its byte
    order (the veil test ran, but behind the traveller sheet with nothing drawn).
  - Mip sampling: stills at 1x and 4x look clean; shimmer while panning is unchecked.
  - Fixed after the smoke run, code only (needs the next smoke run): the doubled wording ("Somewhere around somewhere
    near Vostrum" is now "Somewhere near Vostrum, but don't hold me to it"); the key legend moved into the side panel,
    off the campaign message log; ink ticks are 30 px, solid, beside the glyph on a parchment halo, and pencil legs
    5-6 px graphite on a pale halo. The 1.31 sigma median was sampling noise (60 answers: 95 % of runs fall within
    1.18 +- 0.21); the model's error is exactly Rayleigh, and play:map now draws 400 seeded answers (expected
    1.10-1.26). play:map checks each of these.
  - Recognition lines and the "about here" ring need 12 h / 48 h in a region, so a new campaign shows neither at first.
  - The map's keys are HotKeys on the scene layer (no GameKey ids, so native movement keys are untouched by design);
    movement after using the map was not checked with real key presses.
- **Day/night (E1, 2026-10-15):**
  - **Reflections and the probe:** reflections and IBL ambient keep the load-time light; only an environment
    multiplier dims them at night. No refresh runs after load until S2 picks `envmap_far` and `envmap_follow`, and
    the probe still sits at the world's south-west corner.
  - **Static terrain shadows:** they are still baked from the load-time sun, so they can disagree with object shadows
    at other hours (S3 decides `static_shadows_off`).
  - **Seasons:** only snow cover and dryness change live. The engine season (leafless trees, winter flora) is not
    switched; `SeasonSwitch` exists but no rest triggers it (S4).
  - **Weather:** rain and snow start and stop through `WorldWeather`, but nothing drives the weather from the campaign
    yet, and none of it has run in game (S5).
  - **Pole star:** the sprite does not stand out among the night skybox's own stars. The skybox already shows stars,
    so `pole_star` stays off until there is an emissive asset.
  - **Torches:** they still follow `LightCycle`'s fixed 06:00/20:00, not the sun. The `LightSwitcher` waits for S6.
  - **Sun speed:** with `pacing` off, the campaign runs at map speed, a game day in about 80 real seconds in
    `livingnew`, so the sun races. The realistic 48-minute day needs real-time pacing.
  - **Winter noon colours:** a low winter noon sun (20°) samples the curves' late-afternoon colours (light-level hour
    17.8): the intended "light level", but it may read as evening.
  - **Bandit rescale:** night 1 of the smoke run was 8.0 h dark at scale 0.50, with 30 looter and 20 bandit parties.
    It needs the `dn:soak` against `dn:soak nightnative` comparison over several days.
- **Naval (turn 5, 2026-10-15):**
  - The sea in `cwe_naval_full` renders almost white (foam) at the ships; the water was blue in `cwe_naval_world`.
    Check the water strength and the wind the world opens with.
  - Leaving the berth the ship barely moved (at most 1.3 m/s in 70 s) in `navalplay`: the steering view writes the
    keyboard's input (sails raised) every frame over the test's scripted sails. With real keys the player sets the
    sail; the test should drive the view's controls instead.
  - The player's walking column (`PartyPresence`) still showed 20 men ashore after the party embarked.
  - The ship HUD focuses no ship outside battles (`NavalViewPatches`), so there are no boarding or target prompts at
    sea until a fight.
  - Boarding has no prompt yet: the test calls `NavalBoarding.Board`. A "[F] Board" handler on `InteractionHub` is
    next.
  - Mirrored ships are on the player's team (there is no neutral team outside battles), and have no crews on deck
    and no visual ring beyond 1.2 km. Their AI steers straight at the party; it can ground near coasts.
  - The first ship of a run, and the prefab-instantiate step of each spawn, still costs one 45-174 ms frame.
  - The DLC's "Call of the Oceans" story popup stays on screen in a new campaign.
- Seamless doors: dark doorway (the live view crashed); 0.8 m camera step entering town_EN1's tavern; the town_EN1
  tavern door quad is ~0.5 m off.
- **World rebuild (2026-10-15, branch claude/unruffled-wu-e19816):** cwe_naval_full rebuilt with roads R0-R2, the
  floating-ruins fix, wall ground strips baked and all 133 siege layers rebuilt. Gate scan: 266 gates, 0 broken. Smoke
  run `livingnew town_EN1 1 roadwalk`: loads; walked 871 m of road 329 (5.6 km), 34 of 34 25 m steps walkable, 30 of
  35 samples over navmesh; no crash. Peak private 17.4 GB and working set 11.0 GB, the same as the earlier runs on
  this world.
  - The floating ruins: 116 props over dropped carriers are dropped (19 settlements; castle_B8 7). Outer-mesh ground
    is laid into 7 settlements from 3 crag meshes (outer_mesh_a, rockymountain_outermesh, outer_mesh_3sided). The
    other carrier names in float_scan are not meta meshes, so those props are dropped, not grounded. Not looked at
    in game yet.
  - Wall ground strips (WallSegment `_properGround*`) are baked as plain faces, so there are no holes beside
    breachable walls in peacetime. They can't be switched off when a wall breaches, so they overlap the layer's
    rubble faces then (agents may path through a breach's rubble along the old ground).
  - Roads: 576 of 594 links routed (18 failed), 452 of 469 settlements connected, 944 km. `road_paved` covers 0.0%
    of the ground (paved T1 only by empire towns, under the coverage rounding). Ferries are logical links only: no
    boat or landing yet.
  - The smoke run had one 11.8 s frame in the road walk with no world system to blame (the systems in it total
    under 60 ms; likely a pack or flora load). Later frames ran at 110-195 ms wall clock at campaign time scale 1.
    5 of 35 road samples found no navmesh face within the query height (the 32 m grid lies off the terrain), but
    every step had a navmesh path.
- Floating castle_B8 ruins: see the world rebuild above.
- **Hideouts (5b build, 2026-10-15):** all 99 spots are in cwe_naval_full in their own scenes (12 scenes, harvested).
  Each is the abandoned camp by default; the occupied camp's fires, loot, bedding, tents and banners (35k props) come
  in as the loader's second state (`NativeSettlementLoader.SetSiege(id, true)` = occupied, for the gameplay side).
  Settlements were not moved (option a); 27 hideouts were eased out of their way, up to 533 m (hideout_mountain_2).
  - No ground detail yet (HIDEOUTS_RESEARCH B5): the world's 12.7 m height grid smooths the camps' 1 m gullies and
    cliffs, so cliff and overhang props may float or clip.
  - Rotation is by border fit only (median 18.8 m rms mismatch, worst 59.5 m), so the world bends over up to 600 m
    around some camps. The stealth and assault approaches are not yet turned to open ground.
  - No raid layer yet (B7): the stealth set (level_1), patrol points, stealth boxes, the boss marker and the spawn
    groups are left out of the world. A raid needs them back.
  - The props split occupied/abandoned by name only. A lit `fire_stones_bonfire` vanishes in an abandoned camp (no
    unlit swap yet), and some torn banners and cloth that could stay as remnants go too.
  - Sea-raider camps have no moored ships while occupied (the static ships are part of the camp).
  - Smoke (`hideoutvisit`, hideout_forest_18): streams in, navmesh loaded, the occupied state swaps 339 -> 569
    props and back; no crash; peak private 18.0 GB. But:
    - the navmesh path from 120 m outside to the centre is 427 m (the camp's own approach winds; not checked
      in a picture);
    - each prop swap costs a 1.1 s frame;
    - a looter party's encounter conversation covered both screenshots, so the camp's look is still unseen.
- Flora is thinned in the distance (near-tier streaming nearby).
- **Sieges (rounds 1-2, 2026-10-15):** a campaign siege of town_EN1 starts and is fought in place through the native
  menus ("Lead an assault" → `OpenSiegeMissionWithDeployment` prefix, no separate mission). Casualties go back live
  through the MapEvent's origins (the player's 601 became 467 + 37 wounded). Fixed in round 2:
  - the siege A\* cap is scoped to the assault (`siege_path_search_cap`, 16384; walkers stay uncapped);
  - the attackers spawn from the layer's own siege battle set;
  - a crash: the ladder queues scanned open-world walkers without a HumanAIComponent (Harmony guard);
  - the wall-walk faces of breachable sections are restored. The world bake left all scripted faces out, so those
    ladders led to a hole. The layer now carries every WallSegment's faces (`siege_layer.py --nav walls`,
    **rebuilt for town_EN1 only**; the other 132 layers need a rebuild).
  - The diagnostics confirm all 4 ladders connect from foot to wall top.

  Open:
  - **No decisive assault yet.** The ladders only go up once the tower arrives (native: the tower holds the ladders;
    about 200 s). Then 16–20 men queue and 1–2 stand on the ladder face, but nobody reaches the wall top, and the
    fight stalls (no casualties after about 450 s). Clue from the last run: men stand on a ladder's face while the
    ladder is still lying down (0 m up, still), so the imported ladder faces are on while OnLand; native keeps them
    off until the ladder is up. The diagnostics now log each climber's height, speed and action. The result handover (CampaignBattleResult, SetNextSiegeState, the encounter menu) and the lord's hall are
    still unexercised.
  - **Loading hitches: still up to 5.4 s** (down from 9.4 s with NavmeshImportPatch). The rest is attaching faces as
    "connected": each attach re-floods the whole-map navmesh's islands (`0x4B1640 → 0x410A10`), about 0.6 s per face
    group: 2.4 s for the layer's own navmesh, 2.3–5.4 s for a tower or the ram. A moving tower re-floods too, causing
    0.5–0.9 s frame spikes during the assault. Fix: local island update hooks (F/G in the navmesh-faceid-index notes).
  - The world bake drops scripted faces, so the ground strips beside breachable walls are holes in peacetime too
    (ground session: keep them as plain faces, or give the layer the job).
  - Defender-win run not done.
  - The player's walking party (PartyPresence) stands down at the assault (the supplier spawns them) and re-forms
    afterwards. PartyOrders stands aside during siege fights (one-line guard).

- **Sieges: PAUSED until after the first playtest round (user, 2026-10-16).** Where they stand:
  - **Works:**
    - A campaign assault is fought in place from the native siege menu.
    - The native aftermath follows: a fall-back returns to the siege menu; a pull-back goes on to the lord's hall
      fight in place.
    - The siege AI behaves natively once three world-scale traps are fixed: the breach tactic now counts the whole
      army (so no one-lane shock assault), the lanes use this settlement's origins, and the infantry splits per lane.
    - The ladders are raised (and pushed back), and the formations take ClimbWall / AttackEntity.
    - Stall and decisive-end rules; the siege A\* cap held through the lord's hall.
  - **Compiled, not yet run** (66ab13d):
    - "inside the castle" = an inside face at the agent's own height. Men at the wall foot stand about 3.5 m under
      the navmesh and resolve to the wall walk above them; the world's ids are right.
    - The ladder faces are re-marked as ladders on the world scene.
    - The test unseats the hero with native's kill-your-horse; fading the horse crashed the game twice.
    - The stall rule counts only progress at the wall or the gate.
  - **Open:**
    - A real attacker win: is the climb fixed by the ladder marks? Why does the inner gate take no blows?
    - Why men stand 3.5 m under the navmesh at the wall foot (world session: missing walkable collision on the baked
      wall-foot strip?).
    - The lord's hall fight's result.
    - **Loading freezes are a playtest blocker:** an engine attach froze for 9 minutes, and 11–13 s set-up frames.
      The route is the data-side bake below (no native detour).
  - **Back on (2026-10-17). Where the loading freezes really come from (static RE, no detour):**
    - Every siege engine's `MissionObject.OnInit` imports its navmesh prefab, then attaches ids +2 and +3
      **connected** (towers: +2, and +3 for the ramp when docking, `SiegeTower` line 772).
      `GameEntity.AttachNavigationMeshFaces` (native `0x4B1640` → `0x40F490`) ends, when its 7th argument
      `updateEntityFrame` is set (the default), in `0x410A10`. That is the frame update, and it also recomputes
      islands: every face linked to the attached ones is reset to island -1 by a flood (`0x3FE6A0` with -1), then
      re-flooded (`0x41243E..0x412465`). `isConnected` (`[rsp+0x22]`) is what links the faces to their neighbours
      (block at `0x41041C`).
    - So a connected attach next to a town floods the town's whole connected island: 0.6 s on the old world, and
      minutes on the rebuilt one (9-minute and over-92 s freezes, both "engines of …"). Every
      `UpdateAttachedNavigationMeshFaces` of a moving tower does the same.
    - **Importing a layer gradually, a few faces per frame, would not help.** The layer import is already
      incremental and cheap (`NavmeshImportPatch` A–E); the cost is this attach-time re-flood.
    - **Attaching the engines unconnected** (a managed Harmony prefix on `AttachNavigationMeshFaces`) skips the
      whole-island reset, but cuts the paths the engines' users need: to the ram's standing points inside its
      blocker hull, and up the tower's interior and ramp. So not as it stands.
    - **First thing to check in a game slot:** why the re-flood went from 0.6 s to minutes on the rebuilt world.
      It looks like a regression; for example, faces left at island -1 (rivers, fords, disabled faces) each
      restarting a flood. Back at 0.6 s, the remaining engine attaches can be spread over the camp phase, one per
      frame, but each is still a visible hitch.
    - Data-side options that keep the engines usable:
      - Bake each engine's navmesh at its deployment frame and docked frame into the layer as switchable ids, with
        the engines' own attaches unconnected.
      - Engines that never need navmesh: the ram's crew could reach its standing points from the ground if its
        blocker hull leaves a gap.
      - Both still leave the moving tower: its frame updates re-flood on every move.
    - The only complete fix found is the local island update (hooks F/G, a native detour), which is ruled out.
      Recommendation: find the regression first, then measure what is left.
  - **Why attackers stand 3.5 m under the navmesh at the wall foot:** the agents' height follows physics. The
    navmesh at the wall foot comes from the native scene (z 63.7); the world's terrain there is lower (z 60.2).
    So a terrain fit mismatch at the settlement edge, with no other walkable collision at 63.7 (world session to
    confirm). The inside test now tolerates only 2 m between an agent and the face it resolves to.
  - **Slot 2026-10-17 (world 1e0da40, town_EN1):**
    - The engine set-up was back to 2.6–5.9 s per engine; the minutes-long freeze did not recur.
    - The pull-back came at 119 s and was again false: "223 attackers held the walls against 5" with every ladder
      down and the gate holding. Even with the 2 m height test, men at the right-lane ladder foot, e.g.
      (25515,25503,61.4), stand on a world face with id exactly 1 at their own height. Suspicion: the breachable
      "…_broken" wall sections are breached in the peacetime scene, so the world navmesh runs through the gap with
      inside faces, and our runtime only sets the wall intact. The diagnostics now sample the inside attackers
      (position, face, navmesh and terrain height) for the world session.
    - After the pull-back the A\* cap was released and the world flooded: 17–21 s frames before the lord's hall.
      Fixed in 2288eec (the cap is held while the player's siege lasts), not yet run.
    - The dismount toggle fails because native needs action channel 0 at `act_none` and the rider is in
      `act_horse_stand_1` (main's mount probe). So the test's kill-your-horse fallback is what does it.
    - town_V1 was not run: a world build lock held the game, and the siege layers must be rebuilt for the new world
      first.
  - **Slot 2026-10-17 14:21 (town_EN1 and town_V1, 613b326):**
    - Both are decisive with the native aftermath and no crash: pull-back (town_EN1 136 s, town_V1 91 s), the
      lord's hall state, "Attack!", the hall fight starts in place. Ladders go up in both, and the engine set-up has
      no long freeze.
    - **Both "walls taken" are false, and the sample says why.** The attackers counted inside stand at terrain
      height on WORLD faces with id exactly 1, outside the walls. town_EN1: (25439–25473, 25492–25531) at z 56–59,
      west of the ladders (x 25485) and the gate (25503,25482); "280 held them against 1". town_V1: (15670–15691,
      20824–20859) at z 64–68. So the runtime world navmesh carries id 1 there, although the bake file reportedly
      does not (world session: compare the runtime face at those points; is something renumbering at load?).
    - A siege engine's dynamic faces (its id start + 1, e.g. 1000901 / 1000701) read as inside too. The inside test
      now ignores dynamic ids unless they are the layer's own inside ids.
    - The test's horse kill was wrong: `KillCheats` kills one's own horse only with killYourself and killHorse both
      set. Now it calls `Mission.KillAgentCheat` on the mount. So the hall entry still waited, mounted (frames
      70–135 ms with the cap held, no flood).
  - **Slots 2026-10-17/18 (town_EN1 and town_V1, up to 6f92eed): the false foothold is solved; honest results.**
    - The 1s were never in the navmesh. No native face-id merge ran during the sieges; a census by lookup finds no id 1
      outside the walls, which agrees with the world session's checks. It was the agents' CACHED face
      (`Agent.GetCurrentNavigationFaceId`): hundreds of attackers outside the walls reported 1 while the navmesh under
      them is 0. "Inside" now comes from a 3D face lookup at the agent's position (`SiegeAssault.FaceIdAt`). Since then
      "inside by lookup" stays 0–3, and there are no false "walls taken".
    - The gates' middle/wait frames were wrong: CastleGate.OnInit took them in the streaming scratch scene, at about
      (470,370) and (1414,1514). The "move to the gate" formations marched 350–800 m away. They are now recomputed
      from the live entity at assault start.
    - A siege lane lost its query system mid-assault: a NullReferenceException in `SiegeLane.IsUnderAttack`
      crashed town_EN1. It is guarded (the current one is re-attached, logged once with a stack trace); the cause is
      not found yet.
    - The A\* cap is held for the whole siege (no flood before the hall). The test unseats the hero with
      `KillAgentCheat` on his own horse. A siege engine's dynamic faces no longer count as inside.
    - **Results:** town_V1 PASS: the assault stalled 301 s, the attackers fall back, and native's fall-back follows.
      town_EN1 is undecided at 900 s.
    - **No attacker reaches a wall top yet.** At town_EN1, 176 men queue and 323 stand at a raised ladder. The released
      men stand within 1 m of its foot, and their cached faces read 1 (stale) or 1000160 (the layer's ground strip);
      the one on the ladder face is 0 m up with no climb action. **Working theory:** the agents' current navmesh face is
      not kept up to date in our world, so the planner paths from the wrong face and never onto the ladder (the "NO
      PATH" probes). Related, probably: the engine's 2D face lookup with isRegion1 crashes on null data
      (`+0x4BED7E`), so the world navmesh's region grid looks missing.
    - **Next:** RE how the engine assigns an agent's current face (the region grid, after the world's navmesh
      merges and our incremental imports), then the ladder climb, the inner gate (no blows land), and the lord's hall
      fight (its suppliers gave no troops; it now ends "nobody to fight").
  - **Slot 2026-10-18 02:50 (c412ff5): the climb is blocked by the ladder faces' join, not by AI.**
    - On the rebuilt world, the layer's native ladder faces are islands: island -1, an unjoined edge, no path
      foot→ladder→top. The 0.15 m vertex snap found few world vertices after the rebuild. Moving the remaining
      vertices onto the nearest world edges (97 at town_EN1, 122 at town_V1) did not join them either. The import is a
      connected `AttachNavigationMeshFaces` on a holder entity, the same call the breach session uses.
    - The breach session's runtime-generated ladder strips (`claude/breach-walls`, `BreachNav.Strip` / `ImportGroups`,
      vertices on the world's ground and wall walk) DO join: path foot→walk 7.1 m.
    - **Next:** generate each native ladder's climb with `BreachNav` (foot on the world ground, top on the wall walk)
      instead of the layer's imported faces. Point the SiegeLadder's `OnWallNavMeshId`, its queue managers'
      `ManagedNavigationFaceId` and `MarkFacesWithIdAsLadder` at the generated id. Mind the breach session's notes:
      enabled faces over enabled world faces crash (switch those world faces off first), and ladders within 10 m of a
      breach must go.
    - town_V1 decisive again (stall 300 s → attackers fall back, native fall-back). The second assault's layer reload
      then crashed at test end (the known reload problem).
  - **Diagnostics added for the next slot:**
    - every blow on a siege gate's destructible, counted, with zeroed blows and the weapon (none at all = they never
      land);
    - each ladder queue user's position, height, face, action, movement lock and scripted flags (why the runners
      never climb).
  - **Next, in order:**
    1. One town_EN1 run on 66ab13d (`livingnew town_EN1 1 siegecampaign att500 def0 garrison100 militia50 secs900
       stall300 hall`, module copy `CalradiaWorldEngineSieges`).
    2. The bake of the siege-layer navmesh plus the towers' docked decks (world session), then the runtime side:
       no `ImportNav`, ids enabled spread over frames, the engines' attaches stopped.
    3. town_V1 plus a castle.
    4. Defend mode.

- **Sieges round 3 (2026-10-16, smoke on town_EN1 and town_V1; 8 runs):** decisive ends reached and the native
  aftermath follows. No attacker has got over the wall yet.
  - town_V1: no progress for 240 s, so the attackers fall back (`AttackersRepulsed`). This is native's retreat: no
    result, the encounter menu, "Continue siege preparations", then back to the siege menu.
  - town_EN1: `DefendersPulledBack`, then the encounter (siege state `InTheLordsHall`), "Attack!", the native troop
    preselection (19 men), and the lord's hall fight starts in place. Those pull-backs were false "walls taken";
    see the inside test below.
  - **Why the in-place assault never used its ladders.** These are world-scale traps in native's siege AI:
    - `TacticBreachWalls` counts the army at its first tick (`BreachWallsProgressIndicators.InitialUnitCount`). At 100
      or fewer it makes a one-lane "shock assault", drops every engine (`StopUsingAllMachines`) and merges the
      formations. In place only 60–80 men had spawned by then, so every assault was a shock assault. Fix:
      `SiegeAssault.FixArmySize` sets the real size. Since then the infantry splits per lane, the ladders get
      formations and are raised and pushed back, and two formations take `ClimbWall` and one `AttackEntity` on the
      inner gate.
    - Native's "inside the castle" test is face id % 10 == 1. The world's faces just OUTSIDE the walls carry id 1 too
      (an attacker at the ladder foot stood on id 1). So lanes counted as taken, the climb was skipped for
      `MoveToGate`, and the formations were "not convenient for transfer", so the split was merged back. Fix:
      Harmony prefixes on `Formation.CountUnitsOnNavMeshIDMod10` and `SiegeQuerySystem.LocateAttackers` use
      `SiegeAssault.IsInside`. **Still weak:** it was meant to be "behind the outer wall (`MiddleFrame` →
      `AttackerWaitFrame`) or on the wall walk", but none of the 84 segments has an `AttackerWaitFrame` (lost in the
      bake). So it is the wall-walk height test alone, and the town's raised ground fools it. **The real fix is the
      world bake:** keep id 1 inside the walls only, and keep the WallSegments' wait frames.
    - The siege detachments are cleared at the end. Without that, the 2nd assault after a fall-back crashed in
      `UsableMachine.GetExactCostOfAgentAtSlot`.
    - The lord's hall fight holds the siege A\* cap. Without it, 20–30 s frames on the search-slot lock 0x404FB0.
  - **Open:**
    - **The climb stalls.** With ladders up, 119 men queue and about 190 stand at the foot, but 0–1 get on the
      ladder's face and none reach the wall top (run 8, 1200 s, undecided). The diagnostics show the faces connected
      foot → ladder → top. Next: why `LadderQueueManager` lets nobody onto the ladder (round 2 saw men on the face
      0 m up).
    - **The inner gate takes no damage.** 112 attackers in `AttackEntity` within 15 m, and the gate stays at
      1000/1000.
    - **The hall's horse:** the dismount flag does not take on the player's agent (known; a player dismounts by
      hand). The test now fades the horse and resets the rider's actions (`SiegeCampaignTest.OnFoot`). Fading it
      without the reset crashed the game (run 6, +0x6E217E). Not yet run.
    - **Frames:** 140–260 ms once the ladders are contested (runs 5, 7 and 8, with or without the inside patches),
      plus the known higher frame times on main.
    - The stall rule (300 s) never fires while archers keep killing a few men.
    - With a pull-back, the pulled-back defenders are tallied as "fled".
    - Siege layers in `CalradiaWorldEngineSieges`: main's 133, plus town_EN1 and town_V1 rebuilt with `local_ids`.
  - **Loading freezes, and a data-side route instead of a native detour (assessed 2026-10-16).**
    - On the rebuilt world, the siege-layer set-up has 11–13 s frames. One engine attach froze for 9 minutes (run
      4.1), and another blocked the main thread for over 92 s when a second assault reloaded the layer. Each stack is
      the connected attach `0x4B1640` → `0x40F490` → the whole-map island re-flood `0x410A10` (`0x3FE8xx`).
    - **Q1, does `SetAbilityOfFacesWithId` avoid the re-flood? YES.**
      - Static: `0x402040` / `0x4020D0` call only `0x711750`, `0x45270`, `0x715FE0`, `0x73B0C0` and `0x9DC0C7`.
        These are leaf helpers, and none reaches `0x410A10`.
      - The re-flood's callers are the connected attach (`0x4B1640` → `0x40F490`), `0x1A00E0` (from `0x1A2AC0`, scene
        or navmesh rebuild paths) and `0x5ACBB0` (through a vtable).
      - Measured: the ladder face switches already run through it at 35–50 ms each, with no re-flood frame.
    - **Q2, can the world hold 133 layers' faces? YES.**
      - A layer's own navmesh is about 120–130 faces in about 18 ids (town_EN1 121 / 18, town_V1 132 / 18), so
        about 17k faces for 133 layers, against the world's 5.1M.
      - Ids: give each settlement a block of 100 (e.g. 2,000,000 + 100 × index + local 3..49), keeping the
        "inside the castle" residue (id % 10 == 1 only for faces named `...Inside...`, as `siege_layer.py`
        `local_ids` now does).
      - One thing to fix with it: a face switch walks every face, about 40–50 ms. So either spread the switches
        over frames at siege start (about 18 ids), or register each baked block in `NavmeshImportPatch`'s block
        table (hook D, the existing walk-from-block fast path: data only, no new code).
    - **The catch: baking covers only part of the freeze.** The longest attaches are the ENGINES': the siege
      tower's and the ram's own dynamic navmesh, attached connected in their `OnInit`; the 9-minute and 92 s freezes
      were both at "engines of …". Baking the layer's static faces removes the layer import (about 2.4 s) but not
      those. A data-side route for them:
      - The ram needs no walkable navmesh (its crew stands at standing points on the ground).
      - The tower's deck is walked only once it is docked. So bake its docked deck faces (the tower prefab's navmesh
        at the docked frame, joined to the wall walk) as disabled ids, and enable them when the tower arrives.
      - Keep the engines from attaching their own navmesh: strip the navmesh from the engine prefabs in the layer, or
        a managed Harmony prefix on the engine's attach.
    - **Q3, what the world session would change in the bake:**
      1. Merge each settlement's siege-layer navmesh (what `siege_layer.py` exports today: ladder, WallSegment and
         ground-strip faces) into the world navmesh, vertex-welded as the connected attach would join it. Then the
         scene-load islands already include it.
      2. Give the ids per-settlement blocks, inside residue by variable name.
      3. Add the towers' docked deck faces, from the tower prefab navmesh at each tower path's end frame.
      4. Mark all of these disabled at load. Check whether the NMG8 per-face flag byte (`tools/navmesh/nmg.py`)
         carries "disabled" or "ladder": compare the values on native ladder faces. Otherwise the settlement loader
         switches them off per id at stream-in, spread over frames, as it does the gate faces now.
      5. Write the id mapping into each layer's `.tsv`, so the runtime rewrites the nav variables to the baked ids
         and skips `ImportNav`.
    - Runtime (this session, after the bake):
      - drop `ImportNav` for baked layers;
      - enable ids at siege start, spread over frames;
      - mark the ladder ids as ladders (`MarkFacesWithIdAsLadder`);
      - stop the engines' attaches.


## Execution order: one workstream at a time (user, 2026-10-14)
Running five sessions at once made them queue for the one game, so most time went on waiting. From now on exactly
**one** session is active. The others stay idle, with no tests queued, until the coordinator hands them their turn.

The coordinator hands each turn over by message. When the active session reports done, the coordinator:
1. merges it into `main`;
2. runs one combined regression: `play:all`, then `interiors`, then `encounter big2000`;
3. messages the next session.

| # | Session | Turn's goal (done when) |
|---|---|---|
| 1 (done, 880f98e) | Phase 0 session: Phase 1 consequences | Aftermath (native loot, XP, renown), captivity and escape, save and load in the world, party escort. Done when a "first hours" play test passes. |
| 2 (done, c87db8b) | Ground session: world rebuild | Bake fixes (interior face ids, prefab root tags incl. `sp_*` and `outer_gate`, scripted faces out), cwe_naval_full rebuilt and made the default world, near-tier flora if ready. Done when tags and ids are verified in-game and the soak and battle run on it. |
| 2b (done) | Phase 0 session: fix-up | Settlement-entry autosave stalls 1.4-3.7 s (interiors regression 2026-10-14 16:30); save only at natural pauses. A/B the campaign mission views that cost ~10 ms in 2,000-man battles. Done when interiors passes again (worst entry frame < 100 ms) and big2000 is back to ~30 ms. |
| 3 (done) | Interiors session: Phase 1 people and commerce | Native cast at their spots, inside and out; talk, trade, smith, recruit; doors; quests. Done when a town-visit play test passes. Also re-check the one-off GPU reset (nvlddmkm 153 at 10:11 on 2026-10-14, town_N2). |
| 3b (done: fallback; see 2b status) | Interiors session: seamless doors | User, 2026-10-14: no loading or teleport anywhere. Doors open like gates; portal doorways show the live interior (render target from a second camera); crossing is an instant, aligned door-to-door move with no fade; the same for AI. Done when walking in and out of a tavern, hall and dungeon has no visible cut and no frame over 50 ms. |
| 3c (done) | Phase 0 session: real-size parties | User, 2026-10-13/14: parties walk at their real size near the player (a 300-man army is 300 men), thinning with distance; the player's whole party follows (200 means 200); no visible popping; global walker cap; battles adopt the men already present. Done when play:parties passes with frame times measured. |
| 3d (done: smoke PASS, see MAP_UI_DESIGN.md 10) | Gameplay session (Phase 0 or interiors) | **World map on M**, per tools/world/MAP_UI_DESIGN.md (prototype art in tools/world/map_prototype/): a medieval parchment map baked by render_map.py; a Gauntlet layer over the running world; player arrow, owner-coloured settlements, spotted hideouts, quest pins, seen parties, fog of war (saved), custom waypoint plus HUD compass. Phases 1-2 (about 6-8 sessions); waypoint auto-ride later. |
| E1 (done, partial) | E1 session (engine track) | **Day/night and seasons**, per tools/re/DAYNIGHT_SEASONS.md (section 11 has the code, switches and spike runs). **Done:**<br>• S0 showed today's sky was frozen: with the version restored the renderer never copied the block. A forced copy (`+0x3AA0 = -1`) with the skybox and weather bits kept fixes it, with no weather rebuilds.<br>• S1: the solar sun (46°N, noon due south, seasonal arc, moon by phase) reaches the engine exactly in all 18 season × hour checks.<br>• The AtmosphereDirector is **on by default** at 0.03-0.04 ms a frame: solar or moon light, curves at the light-level hour, night darkening, stealth light.<br>• Gameplay night follows the sun, with bandit spawns rescaled, **on by default**.<br>• The smoke run (`livingnew town_EN1 1`): two days with the sun visibly moving east → south → west, no crash, no stutter beyond the test's screenshots.<br>**Not run yet**, code in place behind switches: S2 (envmap far plane and probe), S3 (static shadows), S4 (season switch), S5 (rain and snow live), S6 (light budget), and the soak. |
| 4 | Sieges session | A decisive assault both ways at 2,000 men, wired to real campaign sieges. |
| 5 | Naval session | Ship-spawn freeze, then the Phase 3 path. |
| 5b (build side done 2026-10-15, 1b8f04c) | Ground session (build) + gameplay session | Hideouts as physical places, 99 fixed spots (see "Hideouts"): built into cwe_naval_full (abandoned by default; occupied = the loader's second state); still to come on the build side: ground detail, raid layer (see known issues). The gameplay side follows: occupied or abandoned, whole army allowed, stealth. |
| W1 | Ground session (builder) + gameplay | **Roads**, per tools/world/ROADS_DESIGN.md: the native neighbour network (258 pairs), villages to their bound town or castle, ports to towns; routed over campaign-walkable ground and crossing at the 49 native bridge sites; culture- and terrain-specific tiers; streamed near-road surfaces; roadside props; parties faster on roads and routed along them. About 12-13 days of work. |
| W0 (V0, V1 and V2a code done offline, 2026-10-15) | Ground session (builder) | **Rivers**: 97% of the campaign's river area is dry land in the world today. Carve rivers, lakes and fords from the campaign map's river and fording faces so bridges and crossings mean something. Size it before W1 phase R4 (bridges). |
| 6 | Then | Phase 1 pacing (item 9), Phase 4 kingdom and clan. |
| VC | **Vanilla completeness** (user, 2026-10-15) | Native features that still fall back or are missing, so a whole vanilla campaign plays in the world. **Sandbox only: no story mode** (user, 2026-10-15: "i dont need story mode"), so the main storyline (Neretzes' Folly, the banner pieces, the conspiracy) and the War Sails campaign story are out of scope. One lean turn each, in this order:<br>• **VC1 naval battles**: ship-against-ship fights at sea in the running world on War Sails' own mission logic (boarding exists; fleet battles don't), with the native aftermath.<br>• **VC2 village raids**: raid in place (the party loots the village and villagers flee or fight, with native raid progress, loot and relation hits); defending a village under raid; foraging. *Status 2026-10-16: built and compiled, not yet run (branch `claude/vc2-raids`, switch `vc2_raids`, off by default; test `play:raid`). Build notes in tools/design/VANILLA_COMPLETENESS.md, VC2.*<br>• **VC3 tournaments and the arena**: tournaments in each town's own arena in the world (native brackets, betting, prizes); arena practice fights. *Status 2026-10-16: built and smoke-tested (`play:tournament` passes): the arena pocket holds the native tournament (TournamentBehavior and its view, our ported fight) and practice (a subclass of the native controller).*<br>• **VC4 quests with their own scenes**: every native quest or issue that opens a separate mission (alley fights, bandits in a village, escorts, rival-gang and family-feud fights) runs in place; audit them all and list the ones that can't yet.<br>• **VC5 real character creation**: native culture, background and face generation before the world loads, as in a native sandbox start (test starts skip it; free play must not). *Status 2026-10-16: built and smoke-tested (`play:chargen` passes): free play and a normal new campaign run native creation, then the world opens at the culture's start.*<br>• **VC6 kingdom and army actions not covered by 6**: create, gather and lead an army, call to war, siege and raid orders from the army, kingdom decisions and policies, fiefs and governors, marriages, companions' parties, mercenary and vassal contracts. Done when a native campaign can reach each of these without a missing screen or a crash. |
| PT | **User playtest** (user, 2026-10-15) | After the roadmap turns (3c, 3d, sieges 4, naval 5, hideouts 5b, W0/W1, 6, VC), before ANY wishlist work. The user plays the build; sessions run no games meanwhile; feedback becomes fix turns first. The coordinator prepares the launch, a what-to-try list and the known issues. |
| 7 | Later (user: "we'll come back to mega battles") | Mega battles. Today ~2,000 on the field at 30 fps on the laptop (~12 ms/1,000 fighters, main thread). Engine work: split the per-agent main-thread pass across cores, physics alongside it, island-split contact solver (~3,500-5,000 at 30 fps). Optional and user decision first: cheaper distant soldiers (simpler AI/animation far from the player) toward 10,000.<br>**Paused 2026-10-16:** the engine-hooking work (code caves / call-site wrappers in the native per-agent pass) was stopped by a safety check in the session doing it, so it is not being built. Static findings kept: the capsule loop 0x5B00A3..0x5B019C is in the agent-pool table (hooks must use the relocated Mission layout and avoid table instructions); the sites outside the table are 0x5B0404, 0x5B1036, 0x7E1C6, 0x5B01B2, 0x679A64 and 0x5FAEC4. A corpse-removal budget at 0x5FAEC4 is safe in principle: it defers the removal, and its caller ignores the return. tools/re/mega_battles.md still matches stamp 6ac88eb2. The user decides how to continue (see the coordinator's note). |

## How to run this in Claude
- **Branches:** `main` is the integration branch. Each workstream gets its own branch and worktree off `main` and
  merges back when its test passes. There's no GitHub remote, so merges are local and done by the coordinator.
- **Sessions:**
  - One long-lived **coordinator** (this session) owns this plan, merges, and the engine/performance track.
  - One **session per workstream** from the list above.
  - Read-only engine research runs as subagents inside a session, so it doesn't need a session of its own.
- **The bottleneck is the game, not Claude.** There's one install and 32 GB of RAM, so only one game runs at a time,
  and in-game tests take 10–20 min each.
  - `run_autotest.ps1` already queues tests and builds only while it holds the game.
  - Its `-Module` option builds into a separate module copy, so branches don't overwrite each other's DLL.
  - To keep the game free for something else, such as a big world build that needs the RAM, create
    `Modules\CalradiaWorldEngineBuildLock\autotest.txt` saying who and why, and delete the folder when done. Every
    runner waits while any `Modules\CalradiaWorldEngine*\autotest.txt` exists. Runners ignore
    `world_test_waiting.txt`.
  - In practice: **2–3 active sessions at once**, with one testing in-game while the others do engine research,
    scripting or offline world building.
- **Order:**
  1. Phase 0 runs in one session (it touches shared files).
  2. Then fan out in parallel:
     - Phase 1 as one session for people, conversations and interiors;
     - Phase 1 as a second session for battle aftermath, captivity and save/load;
     - Phase 2 sieges, research only until Phase 1's conversation and context work lands.
  3. Naval and kingdom follow as sessions free up.
- **Context:** start fresh sessions per workstream rather than `/clear`-ing a working one. Each session reads this
  file and the memory notes. Mark progress here so any session can pick up.
