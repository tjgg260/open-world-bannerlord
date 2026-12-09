# Mods that open their own scene, in place (R-163 brief B5)

Owner: r138-variety (12-06). Branch `claude/r-163-scenes`. Switch `mod_scenes_in_place` (ON). Rules: `Gameplay/Logic/ModSceneRules.cs`
(xUnit `ModSceneRulesTests`); patch: `Gameplay/Compat/ModScenes.cs`. Source of the 31 mods: `open_world_fit.tsv`, rows whose why holds
"opens its own scene" (read from their DLLs, 12-06). Pillars: systems shown in the world, land with a story.

**Player moment.** A rider spits at my feet in the square and a Molochs duel is called. The crowd steps back and we fight on the cobbles
where he challenged me, or in the town's ring if one stands near. An Enhanced Tournaments final is fought in that ring, with the town round the
rail. I order a prisoner struck at the camp's stake and it happens at the stake. None of it is a load screen into another scene.

## What I found

Our world already holds the native openers in place, and the patches sit on the opener itself, so **whoever calls it, a mod included, lands on
the in-place version**:

| Opener | In place by | Where |
|---|---|---|
| `OpenArenaStartMission` | ArenaPatches -> ArenaPractice | the town's ring (`arena_in_ring`) |
| `OpenArenaDuelMission` | QuestScenes.DuelPrefix -> PocketDuel | the town's arena |
| `OpenAlleyFightMission` | QuestScenes.AlleyFightPrefix -> WorldAlleys | the alley, on the spot |
| `OpenIndoor / TownCenter / Village / CastleCourtyard` | QuestScenes.LocationOpenerPrefix | the settlement the player is in |
| `OpenConversationMission` | GameplayPatches.OpenConversationMissionPrefix | the talk where he stands |
| `OpenBattleMission` (+ WhileEntering, WithDialogue) | QuestScenes -> OpenWorldBattles.TakeFight | the field |
| `OpenPrisonBreakMission`, siege openers | QuestScenes, SiegePatches | dungeon pocket, walls, hall |
| `FightTournamentGame.OpenMission` | ArenaPatches -> PocketTournament | the ring or pocket |

Anything else under `CampaignMission.Open*` goes to `QuestScenes.GuardPrefix` (logged with the opener and the active quests, let through).
`PlayerEncounter.Start / StartBattle` open no mission: they start the native encounter, which the battle gate runs in place.

**Not covered:** a mod calling `MissionState.OpenNew` itself. That is the gap this branch names (guard below).

## Triage of the 31 (route in `ModSceneRules.Mods`)

- **Call an opener, in place already (8):** Bellum Civile, Proven Steel, Lipotty Troops (`OpenConversationMission`); Serve as Soldier, Faiths of Calradia
  (`OpenAlleyFightMission`); BE Settlement Interactions (`OpenIndoorMission`); Troop Training Expanded (`OpenArenaStartMission`); More Prisoner
  Interactions (`OpenBattleMission`).
- **Start a native encounter, no scene of their own (5):** Diplomacy, Simple Bank (`Start`: a menu); Hideout Plus, JGUM, Surrender Tweaks (`StartBattle`: the in-place battle).
- **Tournament classes (10):** Enhanced Tournaments, Tournament of Champions, Better Tournament Rewards, Balanced Tournament Armor, Champion's Relics,
  Improved Economy for AI Lords, Traits of Calradia, Healthy Relationships, Family Control, Bellum-AII bridge. They patch or call native
  `TournamentGame`, `FightTournamentGame`, `TournamentBehavior` and `ITournamentManager`, which our pocket runs unchanged: their patches act.
- **Patch a sandbox logic only (5), harmful or not?** RBM: `BattleAgentLogic.OnAgentHit` runs in our in-place battles, which is wanted;
  `SandBoxBattleMissionSpawnHandler.AfterStart` is not in our mission, inert. More Raiding (`LeaveMissionLogic`, `MissionAgentHandler.OnMissionTick`):
  neither in the world mission, inert. Immersive Recruit Commoners (`ChangeLocationBehavior`): `UsablePoints` builds the native behaviour, the patch acts as
  in a native town. Retinues: `DisguiseMissionLogic` not in our mission (the disguise sneak-in is not in place), its tournament patch acts. Malfoy:
  `GetAgentSettlementColors` acts where our folk call it. **None is harmful**: the battle-mod gate already keeps RBM's own behaviours to fights.
- **Gaps (3):**
  1. **Molochs Duels** opens its own `MissionState` (`MissionState.OpenNew`) from its menu. The opponent and rules sit in a closure. Target: `PocketDuel.TryBegin`
     (settlement, opponent, civilian gear, callback, health), the same call `OpenArenaDuelMission` makes. Needs one offline read of its types (Cecil on the installed DLL)
     for the opponent and the winner callback, then an `OpenNew` prefix that makes the duel and returns without opening. Cost about 1.5 days. Until then the duel opens over the world.
  2. **Blunt Arena Weapons** patches `TournamentFightMissionController.PrepareForMatch`. Our `PocketTournamentFight` is a port of that class and never calls it, so the blunt
     weapons are not handed out in our ring. Fix: read the mod's blunt weapon list and hand it out in our own `PrepareForMatch` (about 0.5 day, the same way `TournamentCompat` reads
     Arena Overhaul's numbers). Same cause: Troop Training Expanded's `OnAgentRemoved` patch on `ArenaPracticeFightMissionController` does not run in our `ArenaPractice` (no base call), so its
     training XP is missed (listed under compat_tournaments item 3).
  3. **Enhanced Battle Test** opens a test battle from the main menu, not a campaign scene. Left as its own scene by design (the player asked for a test battle, not a place).

## What this branch builds

`mod_scenes_in_place` (ON): a prefix on `MissionState.OpenNew`. In the open world, when the first non-game frame up the stack is a mod's assembly, it logs
`mod scenes: GAP -- <assembly> opens mission '<scene>'` and keeps the list in `ModScenes.SeenLog` for the relay's runs; the call goes through. It changes no behaviour of the
call. Why only that: a mod's scene factory cannot be moved onto our mission without knowing its behaviours, and a wrong guess strands the player; the log makes every second scene
visible, so the next run says exactly which mod and which scene remain. Off line for a player: `mod_scenes_in_place=0`.

## Checks

Offline: `ModSceneRulesTests` (opener table, caller kinds, verdict, the 31-row triage, the three gaps), the settings profile check. Watching run (relay's batch): a Molochs duel and an
alley fight with the mods loaded; read the `mod scenes:` and `quests: GUARD` lines.

## Risks and cut list

The guard walks the stack once per `OpenNew` call, which is a load-level event, not per frame. The prefix is a `void` that cannot block a mission. Cut: the Molochs route (needs the type read)
and Blunt weapons are next, in that order.

Not checked: nothing run in a game; the real `OpenNew` parameter list is bound by `object[] __args` and the argument 0 as the scene name, which the scratch compile and a run must confirm.
