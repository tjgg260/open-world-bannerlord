# Audit: battles on land (field battles, sieges, raids, hideouts, arena) against vanilla 1.5.5

Written 2026-10-31, read-only. Repo C:\Users\tjgg2\Openworldbannerlord, mod CalradiaWorldEngine/src. Vanilla list built from the decompiled
game (SandBox.dll SandBoxMissions / SandBoxMissionViews, TaleWorlds.MountAndBlade.dll, CampaignSystem.dll).
Working copies of the decompiles (small) are in `battles_work\` next to this file.

## 0. How to read this

**Status** (exactly one per row): PROVEN = seen working in a running game (the Evidence column says by whom: *test* = an automated in-game run,
*user* = the user's own playtest, *doc* = a run cited by GAMEPLAY_PLAN / handoff docs whose log is no longer on disk) | BUILT-UNPROVEN = code on and wired,
no in-game evidence | NATIVE-RUNS = vanilla code does it, we only hand over | UI-ONLY = a screen with nothing behind it | PARTIAL | MISSING | BROKEN | OFF.

**Evidence honesty.** Run logs before 2026-10-24 were pruned (`%TEMP%\cwe_runs` starts 20261024_135157), so everything older is `doc`. The five
user-playtest logs in `playtest_logs\` (2026-10-24) contain **no player battle at all** (0 "player battle" lines; the user rode, looked at towns and
light). The only human-played battle evidence is: 2026-10-16 22:57 a looter fight (input stuck after the talk, fixed), 2026-10-16 23:37 (controller could
not select orders, fixed), 2026-10-21 a siege on build 32 ("I can't command them", "my men just stand in front of it", "men climb the ladders but not the
siege towers", all since patched, none re-run), 2026-10-24 16:21 an AI battle shown in place for 100 s (ran, no comment). The big automated battles
(`encounter big3000`, 3,000 v 3,000, 27 runs 2026-10-25/26) never ran to a finished battle; they measure ~6 minutes, 1,600 fallen.
PLAYTEST_LIVING_WORLD.md itself says "almost nothing run in game" for everything built 10-24/25.

**Abbreviations.** OWB = src/OpenWorldBattles.cs. PO = src/Gameplay/Party/PartyOrders.cs. R1 = `20261025_134953_..._encounter_big3000` (clean 2,000-man run),
R2 = `20261026_115537_..._encounter_big3000_..._battleprof`, R3 = `20261024_145006_..._worldtown`, R4 = `20261025_103433_..._frameab` (siege camp), PT = `playtest_logs/playtest_20261024_1610_cwe_log.txt`.

**Shipping switches checked** (CalradiaWorldEngine/battle_settings.shipping.txt): ON = battle_size=2000, fighter_ai_component, battle_ai_far, single_orders(+shoot,use), free_camera_orders,
society_parley, hideouts(+stealth, posts, recall, handoffs, signal, ghost, alarm), vc2_raids, raid_physical, vc6_realm, ambushes, physical_loot, loot_purses, loot_own_fallen, fatigue_battle, all combat_* but the OFF ones,
all siege_* but siege_use_baked_nav. OFF = battle_lod=0, combat_directions=0 (360 strikes), combat_disarm_pickup=0, combat_wound_hand_visual=0, move_sprint / move_anims / move_lean=0, siege_use_baked_nav=0,
and in code `OpenWorldBattles.FrontLine = 0` (the reserve system is off: "everyone fights").

## 1. What the open world's mission has, against vanilla's open-field mission

Vanilla `SandBoxMissions.OpenBattleMission` = 29 behaviours + 29 views. Ours = the list logged at world start (PT:109) plus what PartyOrders adds at run time.

| Vanilla behaviour | Ours | Note |
|---|---|---|
| CampaignMissionAgentSpawnLogic, BattleSpawnLogic("battle_set"), SandBoxBattleMissionSpawnHandler | replaced by OWB.Reinforce/SpawnPoint (OWB:901-1080) | spawn on the world's ground, not scene spawn sets |
| BattlePowerCalculationLogic | none for field (SiegePower stands in for sieges only) | TeamQuerySystem.TeamPower reads it; needed with TeamAI |
| CampaignMissionComponent | present (GameplayHost:229) | |
| BattleAgentLogic | not added; OWB.OnAgentRemoved/OnAgentHit (OWB:1134-1249) re-do the casualty + troop-XP half | **missing half: SkillLevelingManager.OnCombatHit (hero weapon XP), OnCharacterDefeated, upgrade notices** |
| MountAgentLogic | none | player's horse never lamed or lost in battle |
| BannerBearerLogic | none; PartyPresence.CoverBanners imitates it for the player's walkers (PartyPresence.cs:382-413) | no bearer morale effect, none for reinforcements or enemies |
| MissionOptionsComponent | present | |
| BattleEndLogic | replaced by OWB.UpdatePlayerFight/KeepFightGoing (OWB:1282-1512) | different rules, see section 2 |
| BattleReinforcementsSpawnController | replaced by OWB.Reinforce | continuous top-up, not waves |
| **MissionCombatantsLogic (teams, MissionTeamAIType, TeamAIGeneral, tactic options)** | **none**; teams made by hand in OWB.AfterStart (OWB:428-450) | the core gap |
| BattleObserverMissionLogic (scoreboard feed) | none | no scoreboard |
| AgentHumanAILogic | per fighter: `HumanAIComponent` added in Enlist (OWB:1111-1115) | |
| AgentVictoryLogic | none | no victory cheers |
| BattleSurgeonLogic | none | only the Medicine-XP side; survival chance is a game model and runs |
| MissionAgentPanicHandler, BattleMissionAgentInteractionLogic | none / InteractionHub | not needed in a field |
| AgentMoraleInteractionLogic | none (naval variant only) | no casualty-driven morale |
| AssignPlayerRoleInTeamMissionController | PO.TakeCommand: player is always general (PO:50-79) | no sergeant role in armies |
| SandboxGeneralsAndCaptainsAssignmentLogic | none | no captains, no bodyguard formation |
| EquipmentControllerLeaveLogic | n/a | |
| MissionHardBorderPlacer / MissionBoundaryPlacer / BoundaryCrossingHandler | deliberately none (`Mission.Boundaries.Clear()`, CellStreamer.cs:419) | also means no flee positions (section 3) |
| HighlightsController, BattleHighlightsController | none | photo highlights only |
| BattleDeploymentMissionController + BattleDeploymentHandler | none | no deployment phase |

Vanilla views (SandBoxMissionViews.OpenBattleMission): ours has CampaignView, EscapeMenu, Options, EquipDrop, OrderUIHandler + OrderTroopPlacer (added at run time, PO:122-146),
SingleplayerViewHandler, AgentStatus, EquipmentController, AgentLockVisualizer, AgentContour, PhotoMode, our WorldMusicDirector (battle music from 15 agents).
**Not present at all** (grep of src finds none): AgentLabelUIHandler, **BattleScoreUIHandler (troop-count bar)**, **FormationMarkerUIHandler**, FormationTargetSelectionHandler,
**SingleplayerMissionKillNotificationUIHandler (kill feed)**, MainAgentCheerBarkControllerView, SpectatorControlView, CampaignBattleSpectatorView, DeploymentMissionView,
DeploymentBoundaryMarker, BoundaryCrossing/BoundaryWall views, **OrderOfBattleUIHandler**, MusicBattleMissionView (ours replaces), ItemContourController.
Siege and hideout openers add: MissionSiegeEnginesLogic (ours: runtime, SiegeAssault.cs), SiegeMissionPreparationHandler (replayed), CampaignSiegeStateHandler (replayed), AmmoSupplyLogic (added
at Begin, SiegeAssault.cs:268), SiegeDeploymentHandler/Controller (**auto-deploy only**), SandBoxSallyOutMissionController (not used; sally-out goes through OWB), HideoutPhasedMissionController / HideoutAmbushMissionController +
StealthPatrolPointMissionLogic + cinematic controllers (**replaced by our own HideoutPresence/Raid/Boss**).

## 2. The table

Rows are grouped; the ranked gap list is in section 4.

### 2.1 Field battle: start, command, HUD

| # | Feature | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| F1 | Battle start | Encounter menu, Attack, loading screen, terrain-matched scene | Hostile contact (or "Confront") starts the player's fight where both stand; both sides spawn on the world's ground, no loading screen (OWB:845-876) | PROVEN | test R1 line 1250 "player battle FieldBattle ... 2991 vs 2999"; user 2026-10-16 22:57 fought a looter encounter (input bug found, fixed) | none worth closing; this is the design | - |
| F2 | Deployment phase | Pause before contact: place formations on the deployment boundary, see the enemy line | None. Own men appear in blocks 8 m behind the player facing away from his look, enemy in ranks 45-145 m out along its party's bearing (OWB:1064-1080) | MISSING | PT:109 behaviour list has no BattleDeployment*/DeploymentMissionView; code | No chance to arrange the army before the clash; no visible enemy line; position of both armies is chosen by the spawner | M (S for the player's side alone; only worth it after F13/F14) |
| F3 | Order of battle | UI to assign troop classes to formations and pick captains | Party screen's formation choice is honoured (PO.ClassOf :155-162); no order-of-battle UI | PARTIAL | code | No SPOrderOfBattleVM view, no captain choice, no per-battle re-assignment | M |
| F4 | Formations by class (player side) | 8 formations by class, all men in them | Every man of the player's team joins a formation by class on Enlist (OWB:1117-1126, PO.Assign :175-185); enemy and shown battles get none | PROVEN | test R1 diag lines: 24 samples "formation Infantry" (player side), 41 "formation none" (enemy); log "the player commands their team (8 formations)" | Enemy side has none (F13/F14) | - |
| F5 | Player orders (move, charge, follow, stand, retreat, advance; arrangements; facing; fire at will / hold fire; mount / dismount; delegate to AI) | Native order bar, F1-F8, order flag | The native order UI is added to the running mission once the team exists (PO:122-146); player is general of his team | BUILT-UNPROVEN | log "orders: the order bar is up" in tests and PT:234; user 2026-10-16 found controller selection dead (fixed in PO:137); **no log line "orders: the player ordered" exists on disk**, so no order was ever seen given in a fight since the fix | Never exercised in a fight on disk. Known holes: Retreat order has no flee positions to go to (F20); Mount order may be blocked by the remount patch (XmlPoolPatch.cs:208-216, inferred); "delegate to AI" gives formations to a team with no AI; "attack formation X" has no enemy formation to pick | S to test, M to close the holes |
| F6 | Formation markers and enemy-formation targeting | Banner flags over formations, click an enemy formation to attack it | None (grep: no FormationMarker / FormationTargetSelection) | MISSING | grep of src | You cannot see or select formations the way vanilla players do | S-M once F13 exists |
| F7 | Battle HUD | Troop-count / battle-score bar, name and banner labels, kill feed, cheer barks | Health/agent status and order bar only | MISSING | section 1 views list | The bar showing "your 840 / their 1,100" is gone; no kill feed | M (the score bar needs a scoreboard VM feed, see F8) |
| F8 | Scoreboard (Tab) and results panel | Tab shows the SPScoreboard; at the end "press Tab to view results" | A yellow text line ("victory: N killed, M wounded", OWB:1707-1709) then native encounter menu | MISSING | no BattleObserverMissionLogic; SimulationView.cs builds the scoreboard only for "Send troops" | No casualty/XP/upgrade panel after a real fight | M (reuse SimulationView's SPScoreboardVM wiring) |
| F9 | Spectate / take control when down | Player dead: take over another soldier, spectator views; mission continues | Knocked down: fight goes on; player respawns 6 s after the fight ends or goes to captivity (OWB:1324-1337, 1759); no SetPlayerCanTakeControl | PARTIAL | OWB:1759 | No takeover, no spectator | S |
| F10 | Player in an army | Sergeant role; ally lords fight as a separate team under their own AI | Player always general (PO.TakeCommand); all allied parties' men join the player's team and obey the player's formations (OWB:1117) | PARTIAL | code | Ally lords' men are under the player's orders, no ally team | M, needs F13 |

### 2.2 Field battle: AI, morale, reinforcement, end

| # | Feature | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| F11 | Enemy team AI, general, tactic choice | MissionCombatantsLogic.EarlyStart: FieldBattle, `TeamAIGeneral` per team, tactics by leader's Tactics skill | **None.** Only the player's team has formations; no TeamAI, no TacticComponent in field fights (TeamAI is used only in Sieges/SiegeAssault.cs and Naval/NavalFight.cs) | MISSING | code (coordinator-verified; I re-checked OWB:1117, GameplayHost list) | See section 3 | L |
| F12 | Enemy formations and class behaviours | Shield wall / line infantry, archers behind and skirmishing, cavalry flanks and charges, horse archers circle, hold high ground, general and bodyguard | Each enemy man is an individual agent with default agent AI (formation none) | MISSING | test R1 diag: 41 of 65 samples "formation none", targets ahead; **R3 lines 479-481: 12 looters stood 19-24 m from the player with a path, "no blow struck for 40 s"**, so KeepFightGoing had to walk them in; GAMEPLAY_PLAN: "8 enemies stood spread over 73 m and nobody engaged" (OWB:1374) | The enemy is a mob. No lines, no ranged discipline, no flanking; the battle has no shape | L (with F11) |
| F13 | Fights always resolve | Native AI always closes | Engage after 6 s idle within 150 m, stall close-in at 40 s, weaker side leaves at 80 s, stragglers fled after 20 s (OWB:1371-1616) | PROVEN | test R3 lines 479-566 ("walked to the nearest enemy", "player's side breaks off", "escaped"); R2 | Compensation for F11/F12, not parity. Becomes conflict once enemy formations exist (scripted closing beats formation movement) | - |
| F14 | Captains, general, bodyguard | SandboxGeneralsAndCaptainsAssignmentLogic: heroes captain formations, general's bodyguard; captain perks apply | None. Lords and companions are plain fighters; the player is `GeneralAgent` of his team only | MISSING | code; Formation.Captain never assigned | Lords lead nothing; captain perks and Tactics/Leadership buffs absent | M |
| F15 | Hero and elite spawn order | Heroes and best troops deployed first | `NewBattle` asks the supplier for every man best-first, `Reinforce` pops from the **end** (OWB:638, 940): worst men first | PARTIAL | code; MapEventSide sorts the ready list best-first (MapEventSide.AllocateTroops, decompiled) | With more than 1,000 a side (the standing cap) lords and elite troops arrive last. Under 1,000 all spawn in seconds, no effect | S |
| F16 | Reinforcement waves, battle size | Reinforcement controller sends batches at intervals; size option up to ~2k | Continuous top-up each frame under a 4 ms spawn budget up to battle_size/2 standing a side (OWB:35, 901-1005); engine cap lifted to 10k | PARTIAL | test R1: "standing 1008 / 1000, reserve 1157 / 1364"; project memory (native-agent-cap): 10k agents stable | No waves, no horn, no reinforcement message; spawn point is the original block, not a flank | S |
| F17 | Morale | AgentMoraleInteractionLogic: kills near a man move morale (model reads banners, formation arrangement, casualties); armies break | No casualty-driven morale. Instead: flank / rear / charge shock (CombatMechanics.cs:505-575), ambush shock, parley honour +-15, and the 4:1 rule below | PARTIAL | code | Armies do not break from losses; no banner effect | S to try (add the native logic), M to tune; formation terms need F12 |
| F18 | Rout and retreat | Units flee at low morale, formations retreat (TacticCoordinatedRetreat, BehaviorRetreat), enemy "fleeing" message | A side outnumbered 4:1 for 20 s with no reserve gets morale -100 and runs (OWB:1436-1458); routed men flee 200 m (OpenWorldFlee.cs) and are faded at 80 m clear of the enemy (OWB:722-747) | PARTIAL | test: R3 line 486 "Eren's Party outnumbered 12 to 1 -- 0 break and run" (no AI men on the player's side to break); code | No formation or army retreat; `Mission.GetClosestFleePositionForFormation` has no override and the world has no flee positions or boundaries (inferred: formation retreat would be undefined); OpenWorldFlee reads the *enemy's formation medians*: an enemy man fleeing reads the player's formations (fine), but a routed player-side man finds no enemy formations and runs "behind me" (OpenWorldFlee.cs:36-55) | M |
| F19 | Banners and bearers | One bearer per formation, banner effects, pick-up | Player's walking column has bearers (one per formation); not enemies, shown battles or reinforcements | PARTIAL | PartyPresence.cs:382-413 | Visual/morale half missing for everyone but the player | S-M |
| F20 | Battle end and leaving | Ends when a side is depleted or all run; Esc/Tab retreat with confirm; surrender siege | Ends when a side has none standing or to come; "escaped" after 8 s 160 m clear; "got away leaving men" via native rule; stall ends (OWB:1313-1368) | PROVEN | test R3 line 566 "escaped"; doc play:getaway 20261021_094951, play:fightresolves | No on-demand retreat key; ends feel different but resolve | - |
| F21 | Surrender | Meeting line "We surrender", encounter menu | Native lines work over the world; Parley adds AI "yield" | PROVEN | doc play:surrender 20261021_000724 | none | - |
| F22 | AI-vs-AI battles near the player | Not visible (map event) | Shown in place within 450 m, 15 a side on two shared neutral teams, cosmetic: the campaign decides the result (OWB:38-39, 888-897, 1924-1941) | PARTIAL | user PT:1617-1706 (shown 100 s, 9 fell, no complaint) | Beyond vanilla but fake: deaths do not feed the campaign; every shown battle shares the same two teams, so two nearby fights would attack each other's men (inferred from OWB:437-449) | S |
| F23 | Join a battle in progress | Join menu, pick a side | "Join the battle" at a shown fighter opens native's join_encounter menu (JoinBattle.cs:35-63) | PROVEN | doc play:hail 20261021_074217 | cannot join AI sieges (JoinBattle.cs:33 excludes) | S |

### 2.3 Field battle: after the fight, combat model, horses

| # | Feature | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| F24 | Casualties killed / wounded | Per man through the origin | OnAgentRemoved reports SetKilled / SetWounded / SetRouted through the MapEvent's origins (OWB:1134-1202) | PROVEN | test R2 "men 2796 (wounded 43)" rising | none | - |
| F25 | Troop XP and upgrades | Per hit through the origin | OnAgentHit calls `Origin.OnScoreHit` (OWB:1219-1249) -> MapEventParty XP | NATIVE-RUNS | code (decompiled MapEventParty.OnTroopScoreHit) | upgrade-ready notices (CheckUpgrade) not shown | S |
| F26 | **Hero weapon-skill XP** | BattleAgentLogic.OnScoreHit -> SkillLevelingManager.OnCombatHit (player, companions, lords) | Not called outside Arena (ArenaPractice.cs:308, PocketTournament.cs:568) | MISSING | grep of whole src | **The player and companions gain no One-Handed / Bow / Riding / Polearm XP in field battles or sieges** | S |
| F27 | Loot, prisoners, renown, influence, relations, captured lords | Encounter menu after the mission | Result handed to PlayerEncounter; the native "encounter" menu applies it over the world (OWB:1639-1655, 1888-1905) | NATIVE-RUNS | doc play:aftermath, play:simulation (A, 20261019_161043) | none known | - |
| F28 | Physical loot, purses, captured horses, own fallen's kit (extra) | Not physical | LootField (switch physical_loot) | BUILT-UNPROVEN | R1/R2/third run: "LootField threw in OnAgentRemoved; off for this session" (R2 log line 2147); fixed in f6c947c7 10-26 11:57, **not re-run** | Looting was dead in every big run on disk | S to re-run |
| F29 | Player defeat and captivity | Captured, ransom, escape | Native menus, CaptivityPresence | NATIVE-RUNS | doc play:defeat, play:captivity (A) | none known | - |
| F30 | Simulation ("Send troops") | Map scoreboard | The map's own scoreboard drawn over the world (SimulationView.cs) | NATIVE-RUNS | doc play:simulation (A) | none | - |
| F31 | Hit, damage, block, cavalry charge, ranged | Engine | Engine (battle_engine_patches cap physics substeps to 2 and crowd passes to 3) | NATIVE-RUNS | test R1 1,625 fallen, clean | feel at low fps changes (ragdolls) | - |
| F32 | Extra combat layers (stamina, wounds, shoves, feints, mercy, lasting wounds, battle fatigue, morale shock) | Not in vanilla | combat_* switches on | BUILT-UNPROVEN | STATE.md "confirmed clean (run 20261025_134953): injuries, anims, lasting wounds on"; nobody judged the feel | May change vanilla balance; no human verdict | - |
| F33 | 360-degree strikes | Not in vanilla | Switched off after the user's verdict "weird and unnatural" (2026-10-25) | OFF | shipping combat_directions=0; STATE.md | - | - |
| F34 | Disarm pick-up, hand-wound visual, sprint, distant-soldier LOD | Not in vanilla | pick-up OFF (crashed the heap, STATE.md), hand visual OFF (unsupported), battle_lod OFF (crashed new spawns) | OFF | shipping file | - | - |
| F35 | Horses | Mounted troops, AI remounts loose horses, riders dismount | Engine does mounts; **AI no longer remounts loose horses** (engine patch 0x5F1A92, perf) | PARTIAL | XmlPoolPatch.cs:208-216 | Cavalry that lose the horse stay on foot; "Mount" order may be dead | M |
| F36 | Player's horse lost or lamed (MountAgentLogic) | Chance when the mount is killed | None | MISSING | grep: no "lame_horse" | Kinder than vanilla; the Well-strapped perk has no effect | S |
| F37 | Victory reactions, Medicine XP (AgentVictoryLogic, BattleSurgeonLogic) | Cheers; surgeon XP | None | MISSING | section 1 | cosmetic | S |
| F38 | Ranged ammo, picking up arrows | AI archers swap to melee, pick up | Native agent AI plus HumanAIComponent per fighter (fighter_ai_component) | NATIVE-RUNS | OWB:1111 | archers never keep distance (F12) | - |
| F39 | Battlefield afterwards (extra) | Nothing | BattleSites: dead, crows, graves, mounds | BUILT-UNPROVEN | GameplayHost:284 | - | - |

### 2.4 Arena, tournament, fights in town

| # | Feature | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| T1 | Town tournament (melee bracket, bets, prize, leaderboard) | Separate mission | PocketTournament in the town's arena pocket, native TournamentBehavior + view | PROVEN | doc: play:tournament smoke passed 2026-10-16 (GAMEPLAY_PLAN:2395); play:arenawatch 20261021_051953; the 10-19 T runs predate a fix | horseback entry says "dismount" | - |
| T2 | Arena practice fights (30 opponents, payout) | Separate mission | ArenaPractice in the arena pocket | BUILT-UNPROVEN | GAMEPLAY_PLAN:121 "fixed, re-run pending (B)" | - | S to run |
| T3 | Archery, horse race, wrestling, joust contests (extra: vanilla's archery/joust/horse-race controllers are unused by the campaign) | None | Alive/Contests*.cs outside the gate | BUILT-UNPROVEN | code | - | - |
| T4 | Alley and street fights | Alley mission | Quests/WorldAlleys, FistFights | BUILT-UNPROVEN | questscenes run 20261020 void (doc) | - | S |
| T5 | Road ambushes both ways, stand-off parley, champion duel (extras) | None / duel only in hideout and arena | Ambush/*, Society/Parley.cs (every lord-led host gets a 90 s stand-off, society_parley=1) | BUILT-UNPROVEN | code | stand-off delays every lord fight by up to 90 s unless the player attacks | S to judge |

### 2.5 Sieges

| # | Feature | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| S1 | Besiege: approach, siege menu, strategies | Map menus | Gates -> native siege menu over the world (RealmBridges, vc6_realm) | BUILT-UNPROVEN | GAMEPLAY_PLAN:174 "pending (B)"; no run on disk | strategies "break out / ambush / parley / order troops" untested (GAMEPLAY_PLAN:182) | S to test |
| S2 | Besieger camp physical | Map icon only | Tents, fires, stores, sick lines, trench and barricades staged by siege progress (SiegeCampVisible) | PROVEN | test R4 lines 2640-2793: 30 tents, 11 fires, 4 work stages, "engine yard: 1 engine being built" at Gersegos | look never judged by the user | - |
| S3 | Siege engines being built | Not visible | Scaffolds in an engine yard by progress; the engines themselves appear only at the assault | PARTIAL | R4; SiegeCampVisible.cs | no finished engines in the camp | M |
| S4 | Bombardment | Not visible (campaign wall damage) | Nothing fires between assaults | MISSING | grep "bombard" in Sieges: comments only | cheap to add for the player's own siege, see section 5 | M |
| S5 | Campaign wall damage -> broken walls at assault start | SiegeMissionPreparationHandler maps hit points to 1-2 wall sections | Native for the first sections (spike 10-13) and W1 "any number of sections" (siege_breachable_walls) | PARTIAL | W1 built 10-24, unrun | - | S to test |
| S6 | Attacker and defender AI (TeamAISiege*, TacticBreachWalls / DefendCastle) | Native | Native team AI installed in place by SiegeAssault.Begin (:70-270), restored at End | PARTIAL | doc: runs 10-16/19: walls taken in 3 of 6 EN1 runs, all through a gate attackers opened by luck (handoff sieges.md §4.1); town_V1 repulsed at 240 s | works but unreliable; last data is 12 days old | L |
| S7 | Ladders, towers, rams in use | Men climb, towers dock, ram breaks gate | Ladders raised and climbed, "trickles at ~0.3 m/s", queue users stand 0.5-2.3 m under the ladder's ground point (handoff §4.1); user 2026-10-21: "men climb the ladders but not the siege towers"; patches since (tower reach, native climbs) not re-run | PARTIAL | doc + user | reliability of the actual capture | L |
| S8 | Gate strike | Men strike a closed gate under an AttackEntity order | GateBreaker adds the order for men crowding the gate (user 2026-10-21 "my men just stand in front of it") | BUILT-UNPROVEN | GateBreaker.cs:10-24 | - | S to test |
| S9 | Wall destruction by engines (mangonel stones) | Destructible wall segments | Hit-point pools per wall piece, broken-twin pieces and generated rubble ramp (WallBreaches, siege_wall_damage; 1,878 baked broken twins, build 44b) | BUILT-UNPROVEN | WallBreaches.cs:14-40 | - | S to test |
| S10 | Breach points / breach towers the player marks (extra) | None | Ctrl+K / Ctrl+Shift+K in own camp | BUILT-UNPROVEN | BreachPoints.cs | - | - |
| S11 | Player commands his side in a siege | Order bar | SideCommand gives general role (user 2026-10-21 "I can't command them") | BUILT-UNPROVEN | SideCommand.cs:9; SiegeOrdersCheck test exists, no result on disk | - | S to test |
| S12 | Siege deployment (place troops and engines) | SiegeDeploymentHandler + UI | Engines auto-deployed from the campaign's lists; troops spawn on the layer's battle set | MISSING | SiegeAssault.cs:24, GAMEPLAY_PLAN design "later" | no choice of where to attack | M-L |
| S13 | Reinforcement and ammo in sieges | Reinforcement controller, AmmoSupplyLogic for defenders | Continuous top-up from the suppliers FIFO best-first (CampaignAssault.cs:459-481); AmmoSupplyLogic added | PARTIAL | code | no waves | S |
| S14 | Sally-out and relief attack | Separate sally mission with sally AIs | Fought by OWB outside the gate with the player's men behind (SallyInPlace.cs, QuestPlacement.SallyOut); **no sally-out team AI** (TeamAISallyOut* unused) | BUILT-UNPROVEN | code | enemy mob again (F12) | M |
| S15 | Defend a besieged town (player inside) | Defence menu then siege mission | DefendFromInside asks once per assault, native encounter to the in-place defence | BUILT-UNPROVEN | DefendFromInside.cs; GAMEPLAY_PLAN:182 "missing" before 10-24 | - | S to test |
| S16 | Lord's hall fight | Separate mission | LordsHallFight in the hall interior pocket | PROVEN | doc handoff §4.4: run 081438 10-19 "the hall is taken" | defender spot on door floor fix not re-run | - |
| S17 | Ending: capture, sack, mercy, loot, owner change | menu_settlement_taken etc. | Native menus over the world after the hall; SiegeAftermath hands the result | BUILT-UNPROVEN | handoff §4.2: "untested since the fix"; 10-19 run 124107 knocked the hero out in the hall | the town's-fate chain was never seen end to end | M (test) |
| S18 | Second assault, aborts, set-up cost | n/a | 10-16: second assault's layer reload crashed; fixes f6dc661 untested; layer load up to 5.4 s, 0.5-0.9 s tower spikes (SIEGES_ROUND3) | BROKEN | GAMEPLAY_PLAN ~2663; handoff §4.3 | last evidence is a crash; patches NavIslandPatch landed | M |
| S19 | AI-vs-AI siege assaults | Not visible | Nothing: OWB skips IsSiegeAssault (OWB:601), CampaignAssault serves the player only; camp and siege transition are shown, the assault is not | MISSING | code | cannot watch or join an ally's assault | M-L |
| S20 | Starvation, attrition, surrender terms, stealth infiltration (extras) | Campaign sim only | siege_attrition, SiegeSurrender, SiegeInfiltration | BUILT-UNPROVEN | built 10-24/25 | - | - |
| S21 | Village raids in place (militia fight, loot house by house, force supplies / volunteers) | Raid mission | RaidPresence + OWB, fire spread, doorstep looting | BUILT-UNPROVEN | doc: fights stood 13-15 m apart in combined runs 10-20 (OWB:1514-1516 fix); play:raid "pending (B)" | - | S to test |
| S22 | AI raids near the player, defend a village | Not visible / join menu | Looters walk the houses within 600 m; "[F] Defend" | BUILT-UNPROVEN | VANILLA_COMPLETENESS VC2 | - | S |

### 2.6 Hideouts

| # | Feature | Vanilla does | Ours | Status | Evidence | Gap to parity | Effort |
|---|---|---|---|---|---|---|---|
| H1 | Attack a hideout (walk in / strike a man), troops, loot, renown | HideoutBattle mission, phased | Raid fought in place by OWB, camp men adopted where they stand | PROVEN | doc play:hideout 20261020_012511 (0af8029) | vanilla's two-phase spawn gating absent | - |
| H2 | Send troops in / wait for nightfall | Map menu | Native menu over the world | PROVEN | doc play:hideoutorders 20261021_074217 | - | - |
| H3 | Boss walk-out, talk, duel or all-in | HideoutMissionController boss phase / cinematic | HideoutBoss | PROVEN | doc play:hideoutboss 20261021_094951 | no cinematic | - |
| H4 | Stealth entry (sentries, horn, alarm, ghost reward, posts, recall of nearby parties) | HideoutAmbush mission with StealthPatrolPointMissionLogic | Own alarm/sentry code (HideoutPresence.Alarm.cs) plus native alarm AI | BUILT-UNPROVEN | built 10-24; PLAYTEST §5 | does not use the vanilla ambush mission or its cinematic | - |

## 3. Enemy AI: what fixing it needs, concretely

**How native sets it up.** `MissionCombatantsLogic.EarlyStart` (decompiled): `Mission.MissionTeamAIType = FieldBattle`; for every team `AddTeamAI(new TeamAIGeneral(mission, team))`;
then for each team, from the best Tactics skill among its side's combatants (`GetTacticsSkillAmount`): always `TacticCharge`; >=20: `TacticFullScaleAttack`, defenders also `TacticDefensiveEngagement` + `TacticDefensiveLine`,
attackers `TacticRangedHarrassmentOffensive`; >=50: `TacticFrontalCavalryCharge`, defenders `TacticDefensiveRing` + `TacticHoldChokePoint`, attackers `TacticCoordinatedRetreat`. `Team.AddTeamAI` then sets formations AI-controlled
(unless the player is general), `InitializeDetachments`, `CreateMissionSpecificBehaviors`, `ResetTactic()` (throws with no tactic option when the team already has men) and ticks the formation AIs.
`TeamAIGeneral.OnUnitAddedToFormationForTheFirstTime` gives every formation its behaviours (Charge, PullBack, Regroup, Reserve, Retreat, Stop, TacticalCharge, Advance, CautiousAdvance, CavalryScreen, Defend, DefensiveRing,
FireFromInfantryCover, Flank, HoldHighGround, HorseArcherSkirmish, MountedSkirmish, ProtectFlank, ScreenedSkirmish, Skirmish, SkirmishBehindFormation, SkirmishLine, Vanguard, ShootFromCliff). Agents are put into class formations by the spawn logic. `TeamQuerySystem.TeamPower` reads an `IBattlePowerCalculationLogic`.

**How the siege and naval code already do it in the running world** (the pattern to copy): `SiegeAssault.Begin` (SiegeAssault.cs:70-270) sets `MissionTeamAIType`, snapshots each team's TeamAI and every formation's behaviour list,
builds the TeamAI object, writes it into `Team.TeamAI` by reflection, gives it its tactic option *first*, calls `OnUnitAddedToFormationForTheFirstTime` for formations that already hold men (the walkers missed the
"first unit" step), `AddTeamAI`, `OnDeploymentFinished`, `ResetTactic`, and `End` puts it all back. `NavalFight.InstallTeamAI` (NavalFight.cs:489-509) is the short form: construct, set property,
first-unit on populated formations, add tactic options, `AddTeamAI(ai, false)`, `QuerySystem.Expire()`, `ResetTactic()`. `SiegePower` (Sieges/SiegePower.cs) is a ready stand-in for `IBattlePowerCalculationLogic`.

**What a field fight needs on top** (all in OpenWorldBattles; I read each spot):
1. *Where to install*: only the player's fight vs `_enemyTeam` (OWB:436), per fight, restored at the end. Not the shown battles (they share `_neutralA/_neutralB`, one AI would command every shown battle as one army) and not quest/hideout/raid placements (they use `Post()` scripted positions, OWB:299-330).
2. *Sides are fixed*: `_playerTeam` is the Defender side and `_enemyTeam` the Attacker side whatever the MapEvent says (OWB:432-436). Native chooses tactics by `Team.Side`; so pick the option set from the MapEvent's attacker/defender, not the team's side, or build per-fight teams. TacticDefensiveLine reads scene `TacticalPosition/TacticalRegion` entities, which a field has none of (it scores low and falls back).
3. *Formations*: copy what Enlist does for the player's side (OWB:1117-1126, PO.Assign: class by `troop.GetFormationClass`, `HumanAIComponent`, `a.Formation = team.GetFormation(class)`) for the enemy team, for reinforcements and for adopted walkers (AdoptPresent).
4. *Reserve / FrontLine* (OWB:674-781, off at 0): `Hold()` parks a man with `SetScriptedPosition`, target selection off and `Patrolling`. Scripted movement beats formation movement, and a parked man inside a formation drags its centre and width. If FrontLine is ever turned on, keep reserves *out of formations until woken* (assign the formation in the wake path), or give them vanilla's Reserve behaviour. The same applies to `KeepFightGoing`'s `CloseIn` (scripted walk): keep it as a late backstop only.
5. *Retreat*: `Mission.GetClosestFleePositionForFormation` has no override (only the agent one, OpenWorldFlee.cs) and the world has no `FleePosition` objects and no boundaries; either leave `TacticCoordinatedRetreat` out of the option list or add a Harmony prefix returning a point 200 m away as OpenWorldFlee does for agents. OpenWorldFlee already reads enemy formation medians, so enemy flee direction improves for free.
6. *Power*: install `SiegePower` (or a field twin) as the `IBattlePowerCalculationLogic` and `Add` each spawned troop.
7. *Aggression backstop*: keep KeepFightGoing but gate Engage to men *without* a formation; with TeamAI the formations charge by themselves.

**Per-agent CPU.** Known numbers: ~2,000 men on the field at ~30 fps on the i9-13900HX and **~12 ms main-thread per extra 1,000 fighters** (tools/re/mega_battles.md); `battle_ai_far` halves re-planning beyond 120 m. Formation AI adds per-formation work (behaviour tick, `ForceCalculateCaches`,
team query system re-computed every few seconds, arrangement positions per unit), which is O(men) a few times a second, against the per-agent AI at frame rate. I have **no measurement**; native runs 1,000+ formation battles, but the world navmesh is 3.5 M faces and several of our past freezes were whole-map path searches
(OpenWorldFlee.cs header, AStarCapPatch, siege A* cap 16,384). Behaviours that search paths (Flank, HoldHighGround, ShootFromCliff, Vanguard) are the suspects. Proposed check: A/B at 1,000 v 1,000 with enemy formations on and off (frameab), watching `Perf` for TeamAI/formation ticks and the A* counter, before a 3,000-man run.
Possible relief valve: formation-AI on for the nearest N formations only, the rest on `BehaviorCharge`.

## 4. Gaps ranked by what a player feels

1. **Enemy has no formations, general or tactics (F11, F12).** The first thing anyone who has played Bannerlord sees: no shield walls, no archers behind the line, no cavalry flank, enemies stand idle at 20 m. L.
2. **No deployment and no order of battle (F2, F3).** Armies pop up as blocks around the player; you cannot place anything. M.
3. **Commanding is unproven and half-blind (F5, F6, F10).** The order bar has never been seen used in a fight on disk; no formation markers, no enemy formation to target, retreat order undefined. S to test, M to finish.
4. **No battle HUD or results (F7, F8).** No troop-count bar, kill feed, Tab scoreboard, or end panel. M.
5. **Hero and companion weapon XP missing (F26).** You never level in battle. S, easy win.
6. **Morale and routing are thin (F17, F18).** Armies do not break from casualties; no army retreat. S-M.
7. **No captains or general (F14).** Lords and companions lead nothing; perks dead. M.
8. **Sieges are the least reliable system (S6, S7, S17, S18).** Walls taken by luck, ladders trickle, towers disputed, the town's-fate chain never seen end to end, second assault crashed last time seen. L.
9. **Nothing built after 10-21 is proven** (S8-S11, S14, S15, S20, S21, H4, F28, T2): about 30 rows. A focused test day per area.
10. **AI sieges invisible and unjoinable; no siege deployment (S19, S12).** M-L.
11. Elite troops and lords spawn last in armies over 1,000 a side (F15). S.
12. Dismounted cavalry never remounts (F35, perf trade). M.
13. Stand-off delays every lord fight 90 s (T5). S to judge.
14. Player's horse never lost (F36), no victory cheers (F37), no spectator/takeover when down (F9). S each.

## 5. Cheap additions (beyond vanilla; each reuses code I read)

| # | Addition | Reuses | Effort | Verified or inferred |
|---|---|---|---|---|
| A1 | Weather, mud and night in every fighter's stats: rain dulls bows, mud slows both sides, night limits | BattleFatigue's postfix on `AgentStatCalculateModel.UpdateAgentStats` (Survival/BattleFatigue.cs header), WeatherEffects.Mud (MudWorld.cs header) which today only slows the player | S | read both headers; stat names inferred |
| A2 | Stand-off as a deployment window: hosts stand, the order bar is up, "begin" or the timer ends it | Parley.Holds (OWB:556, 564; Parley.cs:22-102, 90 s), PartyOrders order views, FreeCameraOrders | M (S for the player's side alone) | read all three; truly useful only after F12 |
| A3 | Champion duel decides a sally-out, small raid or gate stand-off | OWB.StandAllBut / EndPlayerFightNow (OWB:204-251), HideoutBoss, Parley duel + DuelMercy | S-M | read the OWB part; Parley duel read partly |
| A4 | Real engines and visible bombardment in the player's own siege camp | SiegeLayer.ShelveEngines, layer preload within 900 m (CampaignAssault.cs:52,265), SiegeCampVisible's yard, WallBreaches.WallTarget for aim | M | read headers; engine firing outside an assault inferred |
| A5 | Battle chronicle: who fell, lord captured, the field's name into the news page and letters | `OnPlayerBattleEnd` listeners (BaggageTrain.cs:421-430, Companions/Deeds.cs:113), NewsPage, BattleSites | S | read listener sites only |
| A6 | Banner bearers for every enemy formation and reinforcement | PartyPresence.CoverBanners mirrors native BannerBearerLogic.UpdateAgent (PartyPresence.cs:382-413) | S-M once enemy formations exist | read |

## 6. Test debt that is cheap to clear first
Run, in this order, each as a 15-minute focused run (user's short-run rule): player order in a fight (logs "orders: the player ordered"); `play:looting` (NRE fix); `siegecampaign ... hall` EN1 and V1 (walls, hall, town's fate, second assault); `play:hideout` stealth path; `play:raid`; sally-out and defend-from-inside; a 300-man field battle to a *finish* (victory, loot, prisoners, XP).

## 7. Phase 3 as built (2026-11-01, not run)

Everything here compiled and passed the offline checks. **No game has run it.** Each switch is default off and in the shipping profile; with all of them off the additions on a running path are switch reads.

| Item | Switch | Code | Test word |
|---|---|---|---|
| Deployment from column; the stand-off is the window | `battle_deployment` (`_s`, `_gap`, `_min_men`) | `Gameplay/Battle/FieldDeployment.cs`; `PartyOrders.Deploy`, `WatchTheLine`; `Parley.BeginBattle` | `play:fielddeploy` |
| Bar, table, kill feed, end panel, markers | `battle_hud` (`battle_end_panel_s`) | `Gameplay/Battle/BattleHudView.cs`; `OpenWorldBattles.Hud.cs`; markers in `PartyOrders.AddOrderViews` | `play:fieldhud` |
| Order bar proved, target enemy formations, retreat | `battle_orders` | target handler in `PartyOrders.AddOrderViews`, `FallBackHere`; `OpenWorldBattles.OrderGeneralRetreat`; `Scouts.CanRout` | `play:fieldorders` |
| Morale, routing, army retreat, both sides | `battle_morale` (`_break_loss`, `_break_mean`) | `OpenWorldBattles.Morale.cs` | `play:fieldmorale` |
| Lords and companions as captains | `battle_captains` | `OpenWorldBattles.Captains.cs` | `play:fieldcaptains` |
| Auto-resolve, surrender both ways | `battle_choices` | `Gameplay/Battle/BattleChoices.cs`; a key in `CweMapKeys` (Insert; pad LT + D-pad left) | `play:fieldchoices` |

### What reading the code changed

- **Men never ran.** The world has no `MissionAgentPanicHandler`, so a man at morale 0 panics and fights on. This row's "routed men flee 200 m" (F18) and the 4:1 rule describe code that nothing reaches, unless an order retreats them. `battle_morale` adds native's handler. Shipping is unchanged until then.
- **A running man may vanish where he stands.** `CommonAIComponent` fades a running man outside the boundaries, and the world has none. Whether the engine calls that "outside" isn't known (`Mission.IsPositionInsideBoundaries`; `play:fieldorders` logs it). Either way `Scouts.CanRout` now refuses that fade for men under these switches, and `LeaveField` fades them clear of the enemy and out of view.
- **The same unknown touches orders.** If the engine says "outside" everywhere, `MovementOrder.TickOccasionally` turns Fall back into a rout (handled: `PartyOrders.FallBackHere` walks them back), and `Mission.IsOrderPositionAvailable` and Move's alternate position would misbehave too (not handled; `play:fieldorders` will show it).
- **"Send troops" was unreachable.** A hostile encounter never reaches native's encounter menu in the world; F30's evidence is a test calling the consequence directly. Hence `battle_choices`.
- **Native's kill-feed handler builds UI in `OnAgentRemoved`, on workers.** So native's VM and movie, fed from `OpenWorldBattles` after `WorkerMarshal`'s replay.
- **Native's scoreboard Retreat/Done dereference `BattleEndLogic` and `BasicMissionHandler`,** which the world hasn't got; `FieldScoreboardVM` replaces both.

### Left out, and why

- **Native's order-of-battle panel.** `OrderOfBattleVM` wants `Mission.Mode` Deployment, the radial order movie and `AssignPlayerRoleInTeamMissionController`, and `GetAllAvailableTroopTypes` dereferences a live MapEvent. Which class goes where stays the party screen's and the order bar's Transfer. Worth another look only if a playtest asks for it.
- A general's formation and bodyguard (they need a deployment plan), the table's "ready to upgrade" and skill columns (native's upgrade tracker), native's agent labels (a mesh per agent), Send troops mid-fight, an AI army offering surrender by itself.

### Cost

Main thread, from the code, unmeasured: `ArmyBreaks` and `CaptainsTick` are one pass over the fight's men per 0.5 s and 2 s; the table's morale one pass a second; a fall about 20 agents' morale and one `GetNearbyAgents`. A broken army's flee points are one straight navmesh walk a man, spread at 240 men a second. The 12 ms per 1,000 fighters is the fight's own and isn't changed. No new path search: flee points and deployment slots are ends of straight navmesh walks, so the engine's path to them is local on the 3.5 M-face navmesh; the window also runs under the A* cap. The scoreboard's movie loads at each fight's start (`hud:` logs the ms).

### Test batches

Runner: `tools/run_autotest.ps1 -Module CalradiaWorldEngineMini -Mode "<line> set:<key>=<value> ..." -TimeoutSeconds 1000`, on a module copy with the branch's DLL (Mini or another copy, **never the live `CalradiaWorldEngine` module**). Each check is one `ok` or `FAIL` line.

- **Never pass `-RunFiles "battle_settings.txt=..."`.** The runner writes that file into the run's module and deletes it at the end. On the live module that wiped the user's settings, including the day's switch-ons, and the next launch wrote back the bare shipping profile (2026-11-04). Backup of the live settings: `cwe_world_cache\live_settings\battle_settings_2026-11-04_allon.txt`.
- **`set:key=value` on the mode line works for every switch below.** It is applied for the run only, after module load and before the main menu, so anything read at world open or later sees it: `battle_orders`, `battle_hud`'s markers, `battle_choices`' key and `enemy_formations`.
- Only patches decided at module load (engine patches in `SubModule.OnSubModuleLoad`, e.g. `flora_wind_fixed`) need the value in the copy's own `battle_settings.txt`, edited and put back by the wrapper. None of Phase 3's switches is one.

| Batch | Line (on Mini or a copy; `set:` for the run only) |
|---|---|
| P3-1 | `livingnew town_EN1 1 play:fielddeploy realpace set:battle_deployment=1` |
| P3-2 | `livingnew town_EN1 1 play:fieldhud,fieldcaptains realpace set:battle_hud=1 set:battle_captains=1 set:enemy_formations=1` |
| P3-3 | `livingnew town_EN1 1 play:fieldorders realpace set:battle_orders=1 set:enemy_formations=1` |
| P3-4 | `livingnew town_EN1 1 play:fieldmorale,fieldchoices realpace set:battle_morale=1 set:battle_choices=1 set:battle_deployment=1` |
| P3-5, all together | `livingnew town_EN1 1 play:heartbeat,proofbattle realpace set:enemy_formations=1 set:fight_close_in=1 set:battle_deployment=1 set:battle_deployment_s=10 set:battle_hud=1 set:battle_end_panel_s=5 set:battle_orders=1 set:battle_morale=1 set:battle_captains=1 set:battle_choices=1` |
| P3-6, cost | on: `livingnew town_EN1 0.1 encounter big1000 frameab:<x,y,heading> set:enemy_formations=1 set:enemy_formations_relief_men=0 set:battle_hud=1 set:battle_end_panel_s=5 set:battle_morale=1 set:battle_captains=1`; then the same line without the `set:` words (off) |

In P3-5 `proofbattle`'s "victory: destroyed" check may fail by design: with `battle_morale` a beaten band's runners live.

### For the playtest's eye

A line forming from a column, and how long it takes; the bar and feed in their places over the world's HUD; Tab's table and the end panel on keyboard and pad; markers on Alt or the open order menu; aiming the order bar at an enemy formation; an army's rout looking like one; men fading far off rather than near.
