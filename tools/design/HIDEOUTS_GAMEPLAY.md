# Hideouts as physical places: gameplay design (turn 5b)

## Build status (2026-10-16, branch `claude/hideouts-gameplay`; code only, nothing run in the game)

**Built** (`src/Gameplay/Hideouts/`):
- `HideoutSpots`: reads the placed spots from `native_settlements_<world>.tsv`. There is no rotation θ in the rows
  yet (B-a).
- `HideoutPresence`:
  - **Occupied/abandoned** from the campaign: a bandit or boss party inside means occupied. Swept every second
    within 2 km, all camps every 5 s, plus the `SettlementEntered` / `OnSettlementLeftEvent` events. The look is
    swapped with `SetSiege` only out of sight: not loaded, or more than 400 m from the edge, or the whole circle
    outside the camera cone (`PartyPresence.InViewCone`). The shown look is saved.
  - **People:** each party's healthy men, from the rosters, within 450 m, out of view, 3 a frame, capped at 120 a
    camp. With no raid layer yet they stand on navmesh points round the centre, the boss party's men in the middle.
  - **Spotting:** a ray from the player's eye or a scout to the camp's fires (350 m by day, 250 m at night), or
    within 60 m of the edge. Spotting sets `IsVisible` and raises `OnHideoutSpotted`. Seen camps are recorded.
  - **The encounter ring:** native `StartSettlementEncounter`, with `hideout_place` hidden (time runs); leaving
    takes its leave option.
  - **Raid triggers:** a blow at a camp man, 2 s in the camp's middle, or a sentry's alarm.
  - **Flee (E):** the camp runs from an army over 3× its strength (`EstimatedStrength`) with 10+ of the player's
    men in sight. The parties leave and walk 3-5 km off (`SetMoveGoToPoint`), the boss party's AI comes back on,
    and the men run and fade out of sight.
  - **Stealth (light):** crouching inside the watch ring arms the nearby camp men with native's alarm AI, as
    `HideoutMissionController` does. A sentry's alarm starts the raid. Takedowns before a raid come off the rosters
    (the kill ledger). `hideout_stealth=0` turns it off; it also turns itself off if arming one man takes over 30 ms.
- `HideoutRaid`: native's own `OnTroopRosterManageDone(roster, isDirectAssault: true)`, by reflection, with the
  player's whole party. That sets the cooldown and starts the `HideoutEventComponent` MapEvent.
  - The battle is then fought by `OpenWorldBattles` like any player battle. The camp's men are adopted where they
    stand (a one-line hook in `AdoptPresent`). Results go through the native encounter: loot, renown, relations,
    the hideout cleared.
- `HideoutPatches`:
  - P1: both static openers, plus SandBox's explicit implementations;
  - P2/P3: no trim, no pad;
  - P8: the hourly roll becomes a rumour (`hideout_spotting` = rumour | native | off);
  - P9: a postfix on the spot picker drops a camp within 1.5 km of the player or a scout, so that day's fill is
    skipped.
- `HideoutRumours` (saved): rumours, seen camps, the shown look. The world map draws a rumour as a 600 m "about
  here" ring and a seen empty camp as "an old camp".
- Settings: `hideouts`, `hideout_spotting`, `hideout_flee_ratio`, `hideout_recall_km` (not used yet),
  `hideout_stealth`.
- Test: `play:hideout` (`AutoTestHideout`), with these steps:
  1. state;
  2. spot, and rumour;
  3. abandoned, and the out-of-sight rule;
  4. visit, takedown, sentries' alarm, assault: native battle, no trims, fought in place, cleared;
  5. flee;
  6. no fill in sight.

**Verified in the 1.5.5 decompile, differing from the text below:**
- `OnTroopRosterManageDone(TroopRoster, bool isDirectAssault)`. The bool alone picks the opener. It calls
  `GameMenu.SwitchToMenu("hideout_place")` and needs `Settlement.CurrentSettlement` to be the hideout.
- `SetNextPossibleAttackTime` is on `Hideout`.
- There is no `Hideout.IsSpotted`. `Settlement.IsVisible` has a public setter.
- There is no `TotalStrength`; use `EstimatedStrength`.
- `SetMoveGoToSettlement` / `SetMoveGoToPoint` are on `MobileParty`.
- War Sails' `NavalMissionManager` wraps SandBox's, so the static openers are the patch points.
- The fail counter only ticks in `MissionMode.Stealth`. The ghost reward is lost by any death during the sneak.
- The boss party is never removed when the player leaves.
- A second native spotting path (a bandit party seen entering a hidden camp, `BanditSpawnCampaignBehavior.
  OnSettlementEntered`) is left native.
- The alarm group finds stealth boxes with `Scene.GetAllEntitiesWithScriptComponent`, which `SiegeScope` does not
  filter.

**Not built yet:**
- The camp layer (needs B-e). Its people stand on navmesh points, not authored spots.
- The boss walk-out, talk and duel (P4/P5). The boss party fights with the rest.
- Recalled parties (B) and choke points (D).
- The stealth views, the fail counter, the signal point, and the ghost reward.
- The P7 transpiler (performance with many agents near a sneak).
- "Send troops" in the world.
- `PartyPresence` hand-offs: parties walking in or out fade out of sight instead.

Status: 2026-10-15. Design only. It was written in a cloud session with no game, no compiler and no decompiled
sources, so every native name below comes from `tools/re/HIDEOUTS_RESEARCH.md` (static research on the decompiled
1.5.5 code) or from this repo's own code. Names that research did not pin down are marked **(verify in the
decompile)**.

**Inputs:**
- GAMEPLAY_PLAN.md: "Hideouts: physical places" (user, 2026-10-14) and "Roadmap decisions" (user, 2026-10-15).
- tools/re/HIDEOUTS_RESEARCH.md (the native flow, stealth, scaling options, discovery, infestation; decisions D1-D8).
- The builder's first step on branch `claude/unruffled-wu-e19816` (commit 7e226a3, "hideout kind behind
  --hideouts"). Hideouts are settlements of kind `hideout`. Loader state `c` is the **abandoned** camp, and state `s`
  adds the **occupied** props.
- Code on main: `OpenWorldBattles`, `PartyPresence`, `Scouts`, `SettlementPresence`, `OpenWorldConversations`,
  `OpenWorldMenus`, `GameplayPatches`, `NativeSettlementLoader` (`SetSiege`, `InState`, `PropPositions`),
  `Sieges/` (`SiegePatches`, `SiegeScope.Narrow`, `SiegeLayer`, `CampaignAssault`, `LordsHallFight`), and
  `World/` (`NightLight`, `CampaignNight`, `NightBandits`, `WorldClock`), and `WorldMap/` (`WorldPlaces`,
  `WorldMapView`, `TravelFamiliarityBehavior`).

---

## 0. Summary

### 0.1 Decisions this design follows

| Source | Decision | How it lands here |
|---|---|---|
| User 10-14 | Every spot is a place, occupied or abandoned; state changes only out of sight | §2: the loader's c/s state, swapped only when the camp can't be seen |
| User 10-14 | The whole army may come | §3: no troop screen, no trim, no padding; every man of the party is in the MapEvent and walks in |
| User 10-14 | Sneaking in is supported, in place | §4: the camp's own men become sentries with the native alarm AI, scoped to the camp |
| Roadmap 10-15 | Natural bandit response, no artificial scaling: clan parties recalled, choke points held, the camp flees a huge army | §3.5: research options A + B + D + E; option C (padding) is **out**, and native padding is switched off too |
| Roadmap 10-15 | Stealth works in real darkness | §4.3: `NightLight` already feeds the director's darkness to the native visibility call |
| Roadmap 10-15 | The boss walks out in the world, no cutscene | §3.6 |
| Roadmap 10-15 | Sea-raider camps have moored ships while occupied | §6.4: a builder change (ships to state `s`) |
| Roadmap 10-15 | Keep "Send troops" | §3.7 |
| Roadmap 10-15 ("all defaults") | Research D2: drop the native day/night menu rule | §3.2: attack or sneak at any hour; darkness only changes who sees whom |
| "All defaults" | D5: keep the native signal point, and also allow free-form | §4.6 |
| "All defaults" | D6: tents and loot gone, cold pits stay | Already the builder's split |
| This design (default; flag it if wrong) | D3: spotting | §5: physical sight is the only way to *spot* a camp. The native hourly roll becomes a **rumour**: an "about here" ring on the traveller's map, not a marker |

### 0.2 The pieces

| New | Kind | Job |
|---|---|---|
| `Gameplay/Hideouts/HideoutSpots.cs` | static | Reads the hideout rows of `native_settlements_<world>.tsv` (centre, radius, rotation) and the camp layers' index |
| `Gameplay/Hideouts/HideoutPresence.cs` | MissionLogic | Mirrors each spot's campaign state into the world: occupied or abandoned props, the camp layer, the camp's people from their rosters, physical spotting, the encounter ring |
| `Gameplay/Hideouts/CampLayer.cs` | class | One camp's mission entities (both levels: spots, patrol points, stealth set, boss ring), loaded while an occupied camp is near. Modelled on `Sieges/SiegeLayer` |
| `Gameplay/Hideouts/HideoutRaid.cs` | MissionLogic | One raid on one camp, assault or stealth. A port of `HideoutMissionController` and `HideoutAmbushMissionController`'s state machines, scoped to the camp. Same family as `CampaignAssault` and `LordsHallFight` |
| `Gameplay/Hideouts/CampAlarm.cs` | class (owned by the raid) | The stealth side: sentries, the scoped native alarm AI, escalation, the fail counter, the signal point |
| `Gameplay/Hideouts/HideoutPatches.cs` | static | The Harmony patches in §7, each a pass-through outside the open world |
| `Gameplay/Hideouts/HideoutRumours.cs` | CampaignBehavior | Save data: rumoured camps, camps the player has seen, deferred states |
| `Gameplay/Hideouts/AutoTestHideout.cs` | test | `play:hideout` (§9) |

| Changed | Change |
|---|---|
| `PartyPresence` | Hand-offs both ways: a bandit party walking into a loaded camp gives its men to `HideoutPresence`, and one walking out takes them back (§2.4). Today they are dismissed "into <hideout>" |
| `OpenWorldBattles.StartBattles` | Leave the raid's MapEvent alone: `&& !HideoutRaid.Owns(ev)`, next to `CampaignAssault.Owns` |
| `SettlementPresence.IsHiddenVisitMenu` | `hideout_place` is a hidden visit menu while the player is in a camp's ring |
| `SiegePatches.TroopSelectionPrefix` | No change needed if the raid never opens the screen (§3.2); listed in case a menu path reaches it |
| `WorldMapView.PreciseMarks` | Rumour rings and seen old camps (§5.4) |
| `NativeSettlementLoader` | A neutral name for the state switch: `SetOccupied(id, bool)` = `SetSiege`. Verify the streamed pack path honours `InState` (§2.2) |

---

## 1. Native state, read once

The native names that drive everything (from research §3, §6 and §7):

| Thing | Native | Notes |
|---|---|---|
| The spots | `Hideout.All` (99), each `hideout.Settlement` with `IsHideout` | Fixed list. The scene is the `hideout_center` location's |
| Bandits present | `settlement.Parties` (bandit `MobileParty`s whose `CurrentSettlement` is the hideout) | Our "occupied" test is **parties inside > 0**, not `Hideout.IsInfested` (≥ 2 parties). One party at home is still people |
| Infested | `Hideout.IsInfested` | Native's own rule for filling and clearing. Only read for the map's wording |
| Spotted | `Settlement.IsVisible` | Research found no `IsSpotted`. If a `Hideout.IsSpotted` wrapper exists in 1.5.5, use it rather than the raw flag **(verify in the decompile)** |
| Spotted event | `CampaignEventDispatcher.Instance.OnHideoutSpotted(PartyBase spotter, PartyBase hideoutParty)` | Scouting XP and the notification **(verify the signature)** |
| Filled | `BanditSpawnCampaignBehavior.FillANewHideoutWithBandits` → `AddBanditToHideout` ×2 → `EnterSettlementAction` | Only event: `CampaignEvents.SettlementEntered` (bandit party, hideout) |
| Emptied | `Hideout.OnHideoutIsEmpty` → `CampaignEvents.OnHideoutDeactivatedEvent` | Also clears `IsVisible` |
| Cleared | `HideoutEventComponent.OnHideoutCleared`, `CampaignEvents.OnHideoutBattleCompletedEvent` | Parties leave, `IsVisible = false` |
| Boss party | `BanditSpawnCampaignBehavior.CheckForSpawningBanditBoss` on `SettlementEntered` into a *visible* hideout | 4-6 men, AI off. Created when the player enters too |
| Cooldown | `Hideout.NextPossibleAttackTime`, set by `SetNextPossibleAttackTime` | 10 days after a failure |

---

## 2. Occupied versus abandoned

### 2.1 The state

`HideoutPresence` keeps one record per spot that the world placed (`HideoutSpots`; spots the builder left out because
of an overlap are skipped and logged once):

```
Spot { Settlement, Centre, Radius, Theta, Scene,
       Wanted  : Occupied | Abandoned   // from the campaign, every sweep
       Shown   : Occupied | Abandoned   // what the loader holds
       Layer   : CampLayer or null
       People  : agents shown for its parties
       LastSeen: when the player or a scout last had it in view }
```

- **Wanted** = Occupied when any bandit party is inside (`settlement.Parties.Any(p => p.IsBandit)`; the boss party
  counts). Abandoned otherwise.
- **Sweeps:** a full sweep over the spots on load and every 5 s; immediate re-checks of one spot on
  `CampaignEvents.SettlementEntered` (a bandit party into a hideout), `OnSettlementLeftEvent` (out of one),
  `OnHideoutDeactivatedEvent` and `OnHideoutBattleCompletedEvent`. No Harmony is needed for the state.
- **Spotted** doesn't change the look. An unspotted occupied camp looks occupied, which is how the player finds it
  (§5).

### 2.2 The visual swap

The builder writes each hideout prop with variant `cs` (the camp's bones: rock, cliffs, ruins, platforms, cold pits,
negative lights) or `s` (occupied only: fire and light, tents, loot, bedding, food, weapons, banners). The loader's
existing two states map onto them, with no loader change:

| Shown | Loader | Visible |
|---|---|---|
| Abandoned | `SetSiege(id, false)` (state `c`) | The bones only |
| Occupied | `SetSiege(id, true)` (state `s`) | The bones plus the camp |

A `SetOccupied(id, bool)` alias keeps the call sites readable. For a hideout, `SetSiege`'s gate calls touch nothing,
because hideouts have no `CastleGate`.

**Out of sight.** `Shown` follows `Wanted` only when the swap can't be seen:
- the camp isn't loaded (`Live == null`): set the flag, and the next load uses it;
- or the camp is loaded but hidden: the player is more than 400 m from the camp's edge (twice `PartyPresence.
  PopDistance`) and the camp's bounding circle is outside the camera's view cone (`PartyPresence.Hidden` tests one
  point; for a camp, test the centre and 8 points on its radius). Scouts don't count: they aren't cameras.
- Otherwise the swap waits, re-tested every sweep. A camp emptied in front of the player stays dressed until they
  look away or leave. A camp filled in front of them stays bare until then; §6.2 keeps that from happening at all.

**Open points for the loader:**
- **Verify the streamed pack path honours `InState`.** The spawn pass checks it (`NativeSettlementLoader.cs:295`). The
  streamed `StreamStep` path unpacks pieces of about 12 entities on a 24 m grid; if a piece mixes `c` and `s`
  rows, it must filter rows by state too. Test: the play:hideout step 3 (§9).
- A swap on a loaded camp removes the `s` props (`SetSiege`'s remove loop) or queues them (`s.Next = 0`). Both cost
  one frame budget, about 400 props a frame. Fine out of sight.

**After a raid in sight:** the camp stays in state `s` with its fires lit and the bodies on the ground until it is out
of sight. Then it becomes `c`, and the bodies are removed with the agents. A later polish could put the fires out
(remove only the `torch`/`campfire`/`fire_light` rows) the moment the fight ends, since the player would expect that.

**Lights:** the occupied camp's torches carry `LightCycle`, which lights them by the native 06:00/20:00 rule
(research §1; `CampaignNight` leaves that visual rule alone). The abandoned camp has no lights at all, so it is
dark at night. This matters for stealth (§4.3) and spotting (§5.2).

### 2.3 The camp layer

The bake strips mission-only scripts (`PatrolArea`, `AnimationPoint`, `UsablePlace` and the like) from the props,
and the builder's step 1 keeps only `base` and `level_2`. The people and the raid need the stripped markers, from both
levels. That is research's B7 "raid layer", built like `siege_layer.py`. Here it is loaded **whenever an occupied
camp is near**, not only during a raid, because the camp's people stand on its points:

- Load within 900 m of an occupied camp (the loader's `LoadRadius`), spread over frames like `SiegeLayer.Step`.
  Unload beyond 1,300 m, or when the camp has been abandoned and is out of sight.
- Contents, each tagged with its level (`level_1` stealth, `level_2` assault, or all):
  - `AnimationPoint`/`UsablePlace` and `CommonAreaMarker` standing points; `PatrolArea`;
  - `PatrolPoint`s under `DynamicPatrolAreaParent`s, with their `SpawnGroupTag` (`stealth_agent_forced`,
    `stealth_agent`), waits, loops and `torch` tags;
  - `StealthAreaMarker`s with their reinforcement and wait points, `StealthAreaUsePoint` (its prefab has the lit
    signal fire), `StealthBox`es;
  - `hideout_boss_fight` and the Defender `HideoutSpawnPointGroup`;
  - both `sp_player`, and `sp_hideout_group_attacker`/`sp_attacker_*`;
  - `ArrowBarrel` and the cutscene tags, kept only so native scripts that look them up find something.
- All under one root per camp (`cwe_camp_<id>`). Every lookup is by walking that root's children, never by a
  scene-wide tag query. Native code that does query the scene runs inside `SiegeScope.Narrow(mission, centre,
  reach)` (§7.3).
- Cost: a few hundred entities per camp, 1-2 camps near at once.
- **`StealthAreaMarker.AfterMissionStart`** must be called by hand after spawning the layer, or its spawn and wait
  points stay null (research §4).

### 2.4 The camp's people

An occupied, loaded camp shows **its parties' real men**, from their rosters, like `PartyPresence` does for parties
on the move:

- **Who:** for each bandit `MobileParty` in `settlement.Parties`, every healthy man; plus the boss party. Typically
  20-80 men. They count toward `world_walkers` and spawn inside `PartyPresence`'s frame budget, by the no-popping rule:
  only out of view, or beyond `PopDistance`. Origin: `SimpleAgentOrigin`, as walkers get today. A raid re-origins
  them (§3.3).
- **Where, by day:** the `level_2` points: `CommonAreaMarker` standing points first, then animation points (eat,
  drink, argue, train), plus 2-4 men on `sp_guard` spots facing out.
- **Where, at night** (`WorldClock` dark, the same test as `CampaignNight`): the `stealth_agent_forced` patrol
  routes are walked (the torch routes with torches), up to the camp's men. The rest lie at `sp_npc_sleep` points,
  nap points (`act_dungeon_guardian_sit_and_nap_cycle`) or sit at the fires. Sleepers are flagged so the alarm logic
  can give them a slow wake (§4.5). People move between day and night spots by walking, with no swap.
- **The boss** and his men stay by the Defender `HideoutSpawnPointGroup` (the boss tent), idle, until the boss phase.
- **Behaviour:** the native `CampaignAgentComponent` navigator with the usable-point behaviour, like townsfolk
  (`SettlementPeople`). No alarm AI until a raid or sneak begins (§4.2), so a calm camp costs no more than townsfolk.
- **Hand-offs with `PartyPresence`** (no popping either way):
  - *A party walks into the camp:* today `PartyPresence` dismisses its men ("into <settlement>"). New: when the
    settlement is a hideout and `HideoutPresence` has it loaded, call `HideoutPresence.TakeArrivals(party, men)`. The
    men keep walking to free camp spots.
  - *A party walks out* (to raid, or recalled to fight elsewhere): `HideoutPresence` gives its men to
    `PartyPresence.AdoptWalkers(party, men)` (new; the mirror of `TakeMen`). The column forms on its leader.
  - Neither side spawns a man the other already shows.
- **Not loaded or abandoned:** nobody is shown.

### 2.5 The encounter ring

Every loaded camp has two rings, from the boss point:
- **Watch ring** `Rw` = the larger of the camp radius + 60 m and the stealth approach distance (research table:
  47-384 m). Inside it, the camp may notice the player (§4) and the army (§3.5).
- **Encounter ring** `Re` = the larger of the assault approach distance (`sp_player` level_2 to the boss) + 30 m and
  120 m. Entering it starts the native settlement encounter (§3.1).

---

## 3. Bringing the whole army in

### 3.1 Entering a camp

As `SettlementPresence.Enter` does for towns:
1. The player (not a scout) crosses `Re` of an occupied camp, with no conversation, battle, encounter or other menu
   going on (`SettlementPresence.Quiet`).
2. If the camp isn't spotted yet, spot it (§5.3). The boss party is only created for a *visible* hideout, so this
   must come first.
3. `EncounterManager.StartSettlementEncounter(MobileParty.MainParty, hideout.Settlement)`. The native
   `hideout_place` init runs `PlayerEncounter.EnterSettlement()`, and `SettlementEntered` fires
   `CheckForSpawningBanditBoss`.
4. `hideout_place` is a **hidden visit menu**: add it to `SettlementPresence.IsHiddenVisitMenu` while
   `HideoutPresence.InsideCamp != null`. Time runs, as in towns.
5. Walking out past `Re` × 1.25 with no raid started takes the menu's leave option (`SettlementPresence.Leave`'s
   code).

The boss party's men appear at the boss tent out of view (they "were in the tent"). If the boss party lingers after
the player leaves, it is native's to clean up **(verify in the decompile: does native remove the boss party when the
player leaves without attacking?)**.

### 3.2 Starting the raid, the native way, minus the screen

Research §3 lists the native order of steps in `HideoutCampaignBehavior.OnTroopRosterManageDone` (`:643`):
`ArrangeHideoutTroopCountsForMission` → `SetNextPossibleAttackTime` → `PlayerEncounter.Start/SetupFields` if needed →
`StartBattle()` (a `HideoutEventComponent` MapEvent) → (assault) `AdjustTroopCountForHideoutAssault` →
`CampaignMission.OpenHideoutBattleMission` or `OpenHideoutAmbushMission`.

**Recommended:** call that private method ourselves, by reflection, with **the whole party's roster**. The patches
in §7 turn its trims into no-ops and catch its mission opener. Native then does its own bookkeeping in its own
order, and we don't re-implement `StartBattle`'s encounter setup.
- `HideoutRaid.Begin(spot, mode)` sets `PendingMode` (Assault or Stealth) and calls `OnTroopRosterManageDone(roster)`
  with `MobileParty.MainParty.MemberRoster` **(verify in the decompile: the exact signature, and whether it reads a
  field set by the menu, such as a sneak flag, to pick the opener)**.
- `ArrangeHideoutTroopCountsForMission` is skipped (prefix, §7). Every bandit in the camp fights, and none are
  deleted from or padded into the rosters.
- `AdjustTroopCountForHideoutAssault` is skipped too: no bandits from nowhere (user: no artificial scaling). A camp
  of 12 is a fight with 12.
- The opener prefix (either opener) starts `HideoutRaid` in `PendingMode`, whichever opener native chose, and
  returns `Mission.Current` (the `SiegePatches` pattern). The `FlattenedTroopRoster` native passes (the "selected"
  troops) is ignored: the raid draws men from the MapEvent's supplier, which holds the whole party.
- If reflection fails (renamed method): the fallback is the explicit sequence, `SetNextPossibleAttackTime`, then
  `PlayerEncounter.StartBattle()`, then `PlayerEncounter.Update()`, then `HideoutRaid.TryBegin`.

**The native menu rules are dropped.** The day-only assault, the night-only sneak, the minimum 8 or 25 men and the
troop limits (`BanditDensityModel.GetMaximumTroopCountForHideoutMission`) all live in the menu's conditions and the
troop screen, which the raid never opens. There are two exceptions:
- **The cooldown** (`NextPossibleAttackTime` in the future): the camp is on its guard. A physical attack is still
  allowed (you can always walk in swinging), but the camp starts **Cautious** (§4.5), so stealth is much harder.
  "Send troops" honours the cooldown as native does.
- **The wounded hero:** native blocks every option while the main hero is wounded. In the world the player is
  standing there, so the raid is allowed; but "Send troops" keeps the native check.

**What starts it (physical triggers):**

| Trigger | Mode |
|---|---|
| The player orders a charge (F-keys / `PartyOrders`) with formations inside `Re` | Assault |
| The player or one of their men hits a camp man (`OnAgentHit` with a camp agent) | Assault, or Stealth → battle (§4.6) |
| The player crouches (native Z) inside `Rw` with the camp calm | Stealth (no MapEvent yet; §4.1) |
| A camp man turns Alarmed at the player's side and the camp doesn't flee (§3.5) | Assault (the camp attacks) |
| "Send troops" (§3.7) | The native auto-resolve |

### 3.3 The fight in place

`HideoutRaid` follows `LordsHallFight`/`CampaignAssault`, the project's other in-place native fights:
- **Men:** `PartyGroupTroopSupplier(ev, side)` per side. Every man already standing in the world is **adopted** and
  re-origined from the supplier, like `OpenWorldBattles.Adopt`:
  - attackers: `PartyPresence.TakeMen(MobileParty.MainParty, centre, ∞)` (the whole column);
  - defenders: `HideoutPresence`'s camp people.
  - Supplier entries left over (men not shown, such as the walker cap or men still in the tent) spawn **out of view**
    at the camp's spots for defenders, or at the back of the column for attackers, under the frame budget.
- **Teams:**
  - attackers are on `Mission.PlayerTeam`, so `PartyOrders`' formations and the order bar work unchanged;
  - defenders are on a new `RaidEnemyTeam`, hostile to the player's team only. The world's shared `EnemyTeam`
    (other bandits elsewhere) is untouched, so the duel's truce (§3.6) can't leak.
- **Reporting:** every fall, wound, rout and hit goes back through the origins, as `OpenWorldBattles.OnAgentRemoved`
  and `CampaignAssault.OnAgentRemoved` do. That makes three copies of the same 30 lines, so extract a small shared
  `NativeFallReport.Report(agent, state, origin)` while building this.
- **The player's fall:** native ends the mission for a knocked-out player. Here, as in `OpenWorldBattles`, the player
  is down; the result is the duel rule or the side's depletion (§3.6, §3.8).
- **Ends:** see §3.8. `OpenWorldBattles` must ignore the MapEvent: `StartBattles` gets `&&
  !Gameplay.Hideouts.HideoutRaid.Owns(ev)` beside `CampaignAssault.Owns(ev)`.
  `OpenWorldConversations.EncounterInNativeHands` needs no change (the raid owns the encounter, and the raid is a
  battle).
- **Mission-wide state native would set, not set here:** `MissionMode.Stealth`, team-wide `SetIsEnemyOf(false)`, the
  `SetWatchStateOfAIAgents` alarm of every agent, the fade-and-teleport cinematic, and the new main agent (research §3,
  "hazards").

### 3.4 Phases (assault)

| Phase | What happens | Leaves on |
|---|---|---|
| **Approach** | Camp people at their spots. The army walks in under the player's orders | First blow, a charge order inside `Re`, or the camp alarmed |
| **Fight** | Defenders take their positions (§3.5 D), then the native alarm AI fights. Recalled parties come in | Defenders standing ≤ the boss party's men (only the boss's group left), or all down |
| **Boss walk-out** | §3.6 | The player within the boss ring's `OuterRadius` (6-6.5 m), or 20 s near it |
| **Talk** | The native boss conversation | Duel or all-in chosen |
| **Duel / All-in** | §3.6 | One side down |
| **Result** | §3.8 | The encounter closes |

### 3.5 The natural bandit response (no artificial scaling)

From research §5, options A + B + D + E. The user ruled out option C (padding the camp to the attacker's size).

**A. Every man in camp fights.** This comes from the patch in §3.2. A camp is 20-80 men by native numbers, as they
really are.

**B. Clan parties recalled.**
- When the camp is first alarmed (in a raid or a failed sneak), or when the camp sees an approaching army (below),
  `HideoutRaid` orders the bandit parties *of this hideout* back:
  - those whose home is this hideout (`BanditPartyComponent.Hideout == spot`, **verify the property name**);
  - not in a MapEvent, and within `hideout_recall_km` (default 2 km = 40 map units);
  - by `party.Ai.SetMoveGoToSettlement(hideout.Settlement)` **(verify the 1.5.5 name: `SetMoveGoToSettlement` on
    `MobileParty` or on `MobilePartyAi`)**.
- They walk in at real size (`PartyPresence`).
- When one comes within `Re` while the raid's MapEvent is on, `HideoutRaid` joins it to the defender side, so it is
  not a new encounter **(verify in the decompile how a party joins a running MapEvent: `PartyBase.MapEventSide =
  ev.DefenderSide` as `MapEvent.AddInvolvedParty` does; and that `HideoutEventComponent` accepts a late defender)**.
  Its walkers are then adopted like any reserve.
- Distances: at walking pace a party covers 2 km in about 10-20 real minutes, so recalls mostly matter in long
  fights, failed sneaks and camps that saw you coming. That is the intended feel: dawdle and the camp fills up.

**D. Defenders hold the camp's choke points.** When the camp turns from calm to fighting:
- **Archers** (troop class ranged) go to raised spots: `wooden_platform_*` tops and `ArrowBarrel` spots from the
  layer, nearest first, with `Agent.SetScriptedPosition`.
- **Melee:** the `CommonAreaMarker`s are ordered by distance from the attackers' approach. Melee men are dealt out to
  the nearest two, which hold the passes in the gullies and cliffs (research: the authored barrier paths ran along
  these approaches).
- Each holder fights in place (scripted position released) once an enemy is within 15 m, or after 60 s.
- The boss group stays at the tent.
- That is AI orders only: no formations, no team AI.

**E. The camp flees from a huge army.**
- When the camp *sees* the attackers before blows are struck, it compares strength:
  - "sees" = any camp man turns Alarmed at an attacking agent, or the army's column enters `Rw` in daylight in the
    open (a cheap test: 3 raycasts from the camp's guards to the column's head);
  - strength: the attacking side's healthy strength (`PartyBase.TotalStrength` **(verify the name)**, the main party
    plus allied parties within `Re`) against the camp's own plus the recalled parties still on their way.
- If the ratio exceeds `hideout_flee_ratio` (default 3):
  - The camp runs. The agents run away from the army, to the far side of the camp at the run (`IsRunningAway`-style
    scripted retreat), and fade out of sight beyond 200 m.
  - Campaign: each bandit party `LeaveSettlementAction.ApplyForParty`, then moves away (`SetMoveGoToPoint` 3-5 km
    away from the main party).
  - The hideout empties (`OnHideoutIsEmpty`) and the camp turns abandoned once out of sight.
  - The fleeing parties are ordinary mobile parties: the player's scouts and cavalry can run them down. That is a
    normal field battle in `OpenWorldBattles`.
  - The boss party gets its AI back (`Ai.EnableAi()`) and flees with them **(verify the boss party's AI-off flag and
    how native disposes of it)**.
- If the ratio is lower, the camp fights.
- **Not used while stealthed:** a lone player crouching in never triggers E. Their army waiting out of sight beyond
  `Rw` is never seen.

### 3.6 The boss, in the world (no cutscene)

Native: after phase 1, a fade, a teleport of the player and the boss into the `hideout_boss_fight` ring, and the
conversation. Here:
1. **Walk-out.** The boss and his bodyguards walk from the tent to the ring (scripted move, walking pace). The boss
   stops at the ring centre, and the guards stand at `OuterRadius` behind him.
2. **The call.** Within about 30 m of the player, the boss barks "Enough! ..." (a world bark: `Say` or the
   conversation notification). The player's formations get **Stop** (`PartyOrders` order), and any defender still
   fighting is told to fall back to the boss.
3. **Talk.** When the player walks within `OuterRadius`, or after 20 s within 30 m, `HideoutRaid` opens the native
   conversation with the boss agent through the open world's mission-conversation path (Phase 0:
   `MissionConversationLogic.StartConversation(boss, false)` with the world's conversation view). The lines are
   native: `HideoutConversationsCampaignBehavior`'s `bandit_hideout_start_defender_on_condition` and its two
   consequences. Their `GetMissionBehavior<HideoutMissionController / HideoutAmbushMissionController>` checks are
   answered by prefixes (§7).
4. **Duel** ("settle this one-on-one"): queued on `ConversationEndOneShot`. The raid's other agents only, on both
   sides:
   - set to `Team.Invalid` and held (`SetIsAIPaused`-style: AI off, standing), as native does;
   - their teams are remembered and given back after.
   - The player and the boss fight inside the ring.
   - Native's duel bystanders do the same, but for all agents of the two teams; ours are the raid's list, so no
     world-wide truce.
5. **All-in** ("I don't fight duels with brigands"): every raid agent charges. The raid teams only; no team-wide
   order that would reach world agents.
6. **Boss walks away?** Not native. If the player wanders off during the walk-out, the boss waits at the ring.

### 3.7 "Send troops" (kept)

Native: a `hideout_place` option, an auto-resolve with success chance 0.3 + (Tactics + Roguery) / (325 + both),
honouring the cooldown and the wounded rule.
- **Physical form:** inside `Re`, a **"Send the men in"** action, on the existing interaction hub or as an order on
  the order bar's extra slot. It runs the native option's consequence through the hidden menu
  (`GameMenuManager.RunConsequencesOfMenuOption` with the option's index, found by id) **(verify the option id in
  `HideoutCampaignBehavior`)**. Its condition is native, so the cooldown and the wounded rule hold.
- **What the player sees:** the outcome is native's roll, decided at once. The presentation:
  - The player stays; their men march into the camp (a charge order with the player's agent excluded).
  - When they reach the camp, the camp's agents are cut down as the result says: killed or wounded, by the rosters'
    changes.
  - On a failure, the player's men fall back with their native losses applied.
  - Native's result menu follows. `EncounterInNativeHands` already treats a simulation as the native's business.
- This presentation is cosmetic: the campaign result is native's.

### 3.8 Results (native aftermath)

From research §3:
- **Win:** the raid sets the winner, then hands it to the encounter as `OpenWorldBattles.EndPlayerFight` does
  (`PlayerEncounter.SetPlayerVictorious`; `CampaignBattleResult`). Then `PlayerEncounter.Update()`, stepping first if
  the encounter is still at `Begin`, as `OpenWorldBattles.ApplyResult` does.
  - `HideoutEventComponent.UpdatePlayerEncounterState` and `TryHandlePlayerEncounterEnd` clear the hideout: parties
    leave, `IsVisible = false`, `OnHideoutBattleCompleted`.
  - Loot, with native's night bonus (`OnCollectLootItems`). Because `CampaignNight` moves `IsNight` to the real
    sun, the bonus follows real darkness.
  - Renown, and relations with nearby notables (`SetCleanHideoutRelations`).
  - Hero prisoners open `CampaignMission.OpenConversationMission`, which Phase 0's prefix already holds in place.
  - The menu shown after is `hideout_place`'s aftermath. It is **not** hidden (the loot screen and messages are the
    payoff), and its leave option closes the encounter.
- **Lost duel:** a defeat. `MapEvent.SetOverrideWinner(Defender)` as native does. Native's
  `hideout_after_defeated_and_saved` menu, and the player is back on their feet by `OpenWorldPlayer.Respawn` after
  6 s, like after any knock-out.
- **The player's side depleted:** the same as a lost duel.
- **Walking away** past `Re` × 2 during the fight: a retreat, `OpenWorldBattles`' escape rule. The MapEvent ends
  without a winner (`BattleState.None`), which native treats as `hideout_after_defeated_and_saved`; the cooldown is
  already set.
- **After:** the player's surviving men go back to the column (`PartyPresence.ReturnPlayerMen`). Defenders still
  standing after a win (bodyguards after a duel) **throw down their arms** and walk out; their parties are gone
  natively, so the agents fade out of sight. **(Verify in the decompile what native does with bodyguards after a
  duel win: killed, captured or released.)**

---

## 4. Stealth: sneaking in

### 4.1 Entering stealth

Stealth is a state of the camp, not a separate mission:
- **Start:** the player is inside `Rw`, the camp is calm (or only Cautious from the cooldown), and the player crouches
  (native GameKey 15, Z). Or the test command. No MapEvent yet: the settlement encounter (§3.1) is not started while
  sneaking either, so walking away costs nothing. The encounter and the MapEvent start when stealth turns to battle
  (§4.6). **(Verify in the decompile that `OnHideoutClearedAsGhost`, the ghost reward, doesn't need a MapEvent from
  the start.)**
- **The army:** formations still on "follow me" are given **Hold** where they stand, with a bark ("The men wait
  here."). Formations the player has ordered elsewhere keep their orders. If the player has their men follow them in
  anyway, the sentries see them like anyone else.
- **Views:** while stealthed, and only then, add the native views to the world's mission screen
  (`MissionScreen.AddMissionView`): `MissionAgentAlarmStateView` (the alarm icons over sentries),
  `MissionStealthFailCounter` (the counter), and `MusicStealthMissionView`. Remove them after. The alarm view walks
  every agent on `OnAgentBuild`, which is quadratic with world spawns, hence the narrow window **(verify the view
  classes' constructors take no mission-specific arguments)**.
- **Behaviours:** add `CorpseDraggingMissionLogic` to the world at stealth start (keep it; it's cheap).

### 4.2 Sentries: the camp's own men

No new men. When stealth starts, `CampAlarm` takes the camp's people:
- **Patrols:** `stealth_agent_forced` routes first, then `stealth_agent` routes up to population/8, as native. Torch
  routes get torches. At night, `HideoutPresence` already has them on these routes (§2.4); by day the routes are
  filled from the men at the animation points nearest each route.
- **Sleepers and sitters** stay where they are.
- **Alarm AI on each camp man**, exactly as native attaches it at run time (`HideoutMissionController.cs:197`,
  War Sails' Quest 5):
  - set `CanGetAlarmed` **(verify the setter: a property or an agent flag)**;
  - `CreateAgentNavigator()`, then `AddBehaviorGroup<AlarmedBehaviorGroup>()` with `AddBehavior<CautiousBehavior>()`;
    patrollers get `BehaviorSets.StealthAgentBehaviors` (patrol, cautious, fight) **(verify the 1.5.5 API names)**.
  - The `AlarmedBehaviorGroup` constructor caches every `StealthIndoorLightingArea` and `StealthBox` in the scene.
    Build the groups inside `SiegeScope.Narrow(mission, camp.Centre, Rw)`, so they cache only this camp's boxes
    (§7.3).
- **Scope:** `CanGetAlarmed` only on this camp's men. Every other agent in the world (townsfolk get
  `AlarmedBehaviorGroup` from `BehaviorSets` too) is left alone.

### 4.3 Sight cones and light

All native, with real darkness already in place:
- **Sight cone:** about ±85° horizontally and ±51° vertically around the head bone. Sleepers' heads narrow it.
- **Strength:** ∝ 575/(5 + 1.1·d²), × posture (crouched ×0.8 still, ×0.9 moving; mounted or very close ×15), ×1.45
  for an alarmed target or a corpse, × the equipment stealth bonus, × native visibility.
- **Native visibility** = line of sight (3 rays) × min(1, ambient + sun/moon with a shadow ray + every scene point
  light + lights on wielded items).
  - **Real darkness is already wired.** `World/NightLight.cs`'s prefix on
    `MBAgentVisuals.GetVisualStrengthOfAgentVisual` replaces native's two day/night pairs with the director's:
    ambient lerp(0.7, 0.2, darkness), and sun-moon lerp(1, 0.08-0.25 by the moon, darkness). Twilight ramps. This is
    "the stealth light value" (`NightLight.Light(sky)`). Nothing to add for the open sky, as long as
    `battle_settings` `night_stealth=1` and the director runs.
  - **Camp fires and torches are native point lights.** An occupied camp's fires light whoever stands near them, a
    torch-carrying patroller lights his surroundings, and a torch the player carries gives them away.
  - **Overhangs** carry negative lights, which lower the value natively.
  - **No `StealthIndoorLightingArea`** is needed (research's option 1). `NightLight` leaves any such area's own values
    alone, should a later camp use one.
- **Weather (polish):** fog and rain should shorten sight. A postfix on the same native call can scale `__result` by
  `WorldWeather`'s visibility. The call has no distance, so the factor is flat: start with fog ×0.6 and heavy rain
  ×0.8.
- **A light gem (polish):** a small HUD readout of how visible the player is. Call the same native visibility
  function on the player's agent every 0.25 s; it already includes darkness, fires and torches.

**Sound** is native too: only moving targets; walking ×0.7, crouch-running ×0.25, crouch-walking silent; water ×4;
Roguery and armour count.

### 4.4 Takedowns and bodies

Native and unchanged:
- `SandboxAgentApplyDamageModel.CanWeaponDealSneakAttack`: melee or a throwing knife against a calm target, or one
  hit from behind on someone not fully alarmed. `GetSneakAttackMultiplier` adds Roguery, and +200% for daggers.
- Corpse dragging (crouched) with `CorpseDraggingMissionLogic`. A corpse in view is a stimulus (×1.45).
- A takedown is a real kill. While no MapEvent exists, `CampAlarm` keeps a **kill ledger**: troop, party, killed or
  wounded. When the MapEvent starts (§4.6) or the camp is cleared by stealth, the ledger is applied first: through
  the supplier's origins if the MapEvent is up, or with `MemberRoster.AddToCounts(troop, -1)` /
  `AddToCountsAtIndex(.., woundedCount: 1)` before it starts.
  - Alternative: start the MapEvent at the first takedown. Simpler bookkeeping, but it changes the hideout's state
    (in a battle) for the rest of the sneak; the party AI then treats the camp as embattled. The ledger is
    recommended. **(Verify in the decompile whether `HideoutAmbushMissionController` starts its MapEvent before or
    after the ambush phase. Native calls `StartBattle()` before the mission opens, so the MapEvent exists through the
    whole sneak. If adopting that is simpler, take it.)**

### 4.5 Alarm escalation

The per-agent states are native (`Agent.AIStateFlags`: None, Cautious, PatrollingCautious, Alarmed; `AlarmFactor` ≥
1 Cautious, ≥ 2 with sight Alarmed; decay after 2 s; spread by yells about 11 m every ~10 s, clashes about 17 m,
missiles). `CampAlarm` adds a camp level on top:

| Level | Enters when | Camp does |
|---|---|---|
| **0 Calm** | Default | Patrols, sleepers sleep |
| **1 Wary** | Any sentry Cautious (investigating: native `CautiousBehavior`), or the cooldown is running | Patrols go on. Sleepers within 15 m of a cautious man wake (sit up, then stand) after 3-6 s |
| **2 Alarm** | Any sentry Alarmed | The fail counter runs (15 s of continuous alarm, as `StealthFailCounterMissionLogic`; its view shows it). Yells spread natively. Sleepers within the yell radius wake after 2-4 s. At 5 s, a horn: the whole camp turns Cautious and walks toward the alarm |
| **3a The camp slips away** | The counter reaches 15 s, with no battle | As native's `hideout_after_found_by_sentries` (bandits warned, cooldown), but physical: the camp flees as in §3.5 E. Cooldown set, as native |
| **3b Battle** | The player calls the attack (§4.6) at any level, or the counter runs out while the player's men are already inside `Rw` | Battle mode: every camp man Alarmed and fighting, defenders take positions (§3.5 D), recall (§3.5 B) |

- **Resetting:** killing every Alarmed man before the counter runs out stops it; the native counter only counts
  agents alive and alarmed. Natural, and in keeping with native.
- **Night favours stealth and attack:** darkness shortens sight (§4.3), sleepers are many at night (§2.4), and
  sleepers wake slowly. No extra night rule is needed.
- **Difficulty:** native `DifficultyModel.GetStealthDifficultyMultiplier` scales it all.

### 4.6 Calling the men in, and the boss

Native: kill the sentries of a `StealthAreaMarker`, then its `StealthAreaUsePoint` (the signal fire with a burning
arrow) enables. Using it calls the men, who crouch-walk to the wait points. After 10 s, battle mode. Then the boss.
Here, both ways work (D5 default):
- **The signal point.** The camp layer's use points enable natively when their marker's sentries are dead (the logic
  is the use point's own and `StealthAreaMissionLogic`'s; port its 50-100 lines into `CampAlarm` scoped to the
  camp, research §4).
  - Using one: no cinematic, and no `DisableAgentAIs` (it pauses every AI in the mission; prefixed, §7). The arrow
    flies as a world effect if cheap; else a bark, "You loose the signal."
  - The player's held formations are ordered to the marker's `wait_point_tag` positions, crouch-walking (`Agent.
    SetCrouchMode(true)` per man **(verify the AI crouch API)**). They are silent and low, so the camp may not notice
    them.
  - 10 s after the first arrives, or at once if seen: battle mode (level 3b).
- **Free form.** At any time, the player orders a charge, or their men are seen fighting: battle mode at once.
- **Battle mode** starts the MapEvent (§3.2 with `PendingMode = Stealth`), applies the ledger (§4.4), adopts both
  sides and continues as the assault's Fight phase. Then the boss walks out (§3.6), the same as the assault.
- **Ghost clear:** the camp was cleared and never reached level 2. Grant native's ghost reward
  (`OnHideoutClearedAsGhost`, Roguery XP, **verify where native raises it**) and log it for the test.
- **The native boss duel in stealth:** the same as the assault (§3.6). Native's ambush controller hands over to the
  same boss sequence.

### 4.7 Performance

- `AlarmedBehaviorGroup.UpdateAgentAlarmState` loops over **all** `Mission.AllAgents` for each alarm-capable agent,
  with native calls per pair. With the world's 1,500 walkers, 40 sentries would be 60,000 pairs a tick.
- **Fix: a transpiler** on that method replaces its `Mission.AllAgents` read with `CampAlarm.Nearby(mission)`: a list
  rebuilt every 0.25 s of agents within 60 m of the camp's edge, plus mounted agents within 170 m (the mounted ×15
  reach) **(verify the read is `Mission.AllAgents` or `Agents`, and its type, `MBReadOnlyList<Agent>`)**.
  Fallback if the transpiler fails: a prefix that skips the update for agents whose camp isn't active (no
  `CanGetAlarmed` elsewhere already does most of this).
- Budget target (§9 step 9): the alarm AI of one camp under 1.5 ms a frame with a 10k-agent world.

---

## 5. Discovery

### 5.1 Today

- Native spotting already ticks in the world (`HideoutCampaignBehavior.HourlyTickSettlement`): each hour, for an
  infested unseen hideout within R = 1.2 × seeing range (about 720 m by day and 360 m by night at scale 50), chance 1
  − d²/R², then `IsVisible` and `OnHideoutSpotted`. It ignores line of sight.
- A bandit party seen entering an unseen infested hideout reveals it (`BanditSpawnCampaignBehavior.
  OnSettlementEntered`).
- `WorldMapView.PreciseMarks` draws a spotted hideout's icon from `IsVisible`, and a cross for a spotted, not
  infested one.
- `WorldPlaces` takes hideouts from `native_settlements_<world>.tsv` once the builder writes them; until then, at
  the campaign position.

### 5.2 Physical spotting

`HideoutPresence` checks each **occupied** loaded camp once a second, from the player's eye and from each scout
(`Scouts` riders):
- **Signature points:** the camp's fire props (`NativeSettlementLoader.PropPositions(id, name ~ campfire | bonfire |
  burning | fire_light)`) and the 2-3 largest tent props. Fall back to the boss point.
- **One ray per point per check:** `Scene.RayCastForClosestEntityOrTerrain` from the eye to the point, + 2 m (smoke
  and glow rise above the camp). Clear if nothing hits within 3 m of the point.
- **Range:** by day, smoke reads at 350 m; at night, firelight reads at 250 m; at twilight, the lerp by `Sky.
  Darkness`. A scout's Scouting skill adds up to +50% (`TrackingSpottingDistance`'s idea, scaled).
- **Proximity:** within 60 m of the camp's edge, spotted regardless.
- **Abandoned camps** are never "spotted" as hideouts (no smoke, no fire, nobody). They are *seen* (§5.4).

### 5.3 On a spot

- `IsVisible = true` (or `Hideout.IsSpotted`, §1), then `CampaignEventDispatcher.Instance.OnHideoutSpotted(
  spotterParty, hideout.Party)`: native Scouting XP and the native notification.
- A bark: "Smoke over the ridge: a bandit camp." Scouts report it in their existing way ("a camp, about 300 paces
  that way", `Scouts.Report`).
- The map marker appears from `IsVisible`, as today.
- If the camp was rumoured (§5.4), the rumour is replaced by the exact place.

### 5.4 Rumours and the traveller's map

- **The native hourly roll becomes a rumour.** A prefix on `HideoutCampaignBehavior.HourlyTickSettlement` runs the same
  roll **(verify in the decompile: the method is small, and its formula and the perk lookups can be copied
  verbatim)**:
  - on success, it does **not** set `IsVisible`. `HideoutRumours` records `rumoured[id] = (time, offset)`, where the
    offset is a random point 200-500 m from the camp, fixed per rumour;
  - a quiet line: "Herders speak of bandits camped somewhere near here."
  - `battle_settings` `hideout_spotting`: `rumour` (default), `native` (the roll spots, as today), or `off`.
- **The traveller's map** draws a rumour as an **"about here" ring** (the familiarity decision's ring) around the
  offset point, radius 600 m, pencil-hatched, hover "Bandits, said to be about here". It is not a precise place, and
  it is never a link. It expires when the camp is cleared or empties (the next sweep sees no parties), or after 30
  days.
- **Seen camps:** every camp the player or a scout has had in sight (spotted or abandoned) is recorded in
  `HideoutRumours.seen`. The map draws an abandoned seen camp as "an old camp" (a faint icon) and an occupied
  spotted one as today. Seen old camps matter: bandits re-occupy fixed spots (§6), so a player can go and look again.
  Today's cross for "a cleared hideout" rarely shows (native clears `IsVisible` on clearing); the seen record
  replaces it.
- **Dialogue (later):** the larger dialogue tree's "bandit activity and hideouts nearby" can add rumours the same way.

---

## 6. Respawn and re-occupation over time

### 6.1 Native

- `BanditSpawnCampaignBehavior.FillANewHideoutWithBandits` infests a random free spot of the clan's culture, away
  from other infested ones, when a clan has fewer infested hideouts than its maximum (`BanditDensityModel`)
  **(verify in the decompile: what calls it, daily or hourly, and the helper that picks the spot)**.
- `SpawnBanditsAroundHideout` (night only, scaled by `NightBandits` for long real nights) keeps up to 3 parties per
  hideout roaming around it. They walk in and out of the camp.
- Clearing or emptying frees the spot.

### 6.2 Nobody pops in front of the player

`AddBanditToHideout` creates the new parties **inside** the hideout. If the player is watching an abandoned camp at
that moment, a camp would appear from nothing. There are two guards:
1. **A filter on the spot choice (primary).** A postfix or prefix on the picker excludes spots within 1.5 km of the
   player or a scout. If the picker is inlined into `FillANewHideoutWithBandits`, a prefix replaces that method with
   the same body plus the filter, as `NightBandits` does for `HourlyTickClan` **(verify the picker's name and
   inlining)**.
2. **Deferral (the safety net):** §2.2 holds the camp's look and people until the camp is out of sight. The campaign
   is occupied meanwhile; the world catches up when the player looks away.

### 6.3 Coming and going

- Bandit parties of the camp walk out to raid and back in, at real size, through the hand-offs in §2.4. A camp's
  population changes in front of the player only by people walking.
- When the last party walks out, the hideout empties natively (`OnHideoutIsEmpty`, `IsVisible` cleared). The camp
  turns abandoned out of sight. The seen record keeps it on the map as an old camp.
- When parties come back to a spot that isn't infested, native re-infests it, and the camp is occupied again once out
  of sight.
- **Save and load:** all native state is native's. `HideoutRumours` saves rumours, seen camps and the per-spot
  `Shown` state (so a camp loaded in view after a reload doesn't swap: the out-of-sight rule then applies from the
  saved look).

### 6.4 Sea-raider camps

- **Moored ships while occupied (user).** The sea scenes' ships are static props (`ship_a`, `ship_e`, shipyards,
  piers). The builder's step 1 puts `ship|boat` in the camp's bones (`cs`), so the ships stay when the camp is
  abandoned. **Builder change:** in `sea_bandit_*_sv`, `ship_*` props go to `s` (occupied only); piers and shipyards
  stay `cs`. No gameplay code.
- **Later (research D7):** real War Sails ships the raiders sail off in; the 4 s ship spawn hitch is still open.

---

## 7. Native entry points and Harmony patches

### 7.1 Entry points used (called, not patched)

| Call | Used for | Certainty |
|---|---|---|
| `EncounterManager.StartSettlementEncounter(MobileParty, Settlement)` | Entering a camp | Used by `SettlementPresence` today |
| `PlayerEncounter.EnterSettlement / LeaveSettlement / Finish / Update / StartBattle` | Encounter steps | Used today |
| `HideoutCampaignBehavior.OnTroopRosterManageDone(TroopRoster)` (private) | The raid start | Research `:643`. **Verify the signature and the opener choice** |
| `HideoutCampaignBehavior.SetNextPossibleAttackTime` / `Hideout.NextPossibleAttackTime` | Cooldown (fallback path) | Research |
| `PartyGroupTroopSupplier(ev, side)`, `PartyGroupAgentOrigin` | Men and reporting | Used today |
| `PlayerEncounter.SetPlayerVictorious`, `CampaignBattleResult.GetResult`, `MapEvent.SetOverrideWinner` | Results | Used today |
| `CampaignEventDispatcher.Instance.OnHideoutSpotted(PartyBase, PartyBase)` | Spotting | **Verify the signature** |
| `Settlement.IsVisible` (or `Hideout.IsSpotted`) | Spotted flag | **Verify whether the wrapper exists** |
| `CampaignEvents.SettlementEntered`, `OnSettlementLeftEvent`, `OnHideoutDeactivatedEvent`, `OnHideoutBattleCompletedEvent` | State sweeps | Research §7. **Verify `OnSettlementLeftEvent`'s name** |
| `BanditPartyComponent.Hideout` | Recall: parties of this hideout | **Verify** |
| `MobileParty.Ai.SetMoveGoToSettlement`, `SetMoveGoToPoint`, `EnableAi` | Recall, flee | **Verify the 1.5.5 names** |
| `LeaveSettlementAction.ApplyForParty` | Flee | **Verify** |
| `PartyBase.MapEventSide` setter / `MapEvent` join | Late defenders | **Verify** |
| `Agent` alarm: `CanGetAlarmed`, `SetAIAlarmState`, `AIStateFlags`; `CreateAgentNavigator`, `AddBehaviorGroup<AlarmedBehaviorGroup>`, `AddBehavior<CautiousBehavior>`, `BehaviorSets.StealthAgentBehaviors` | Sentries | Research §4. **Verify the setter and the API names** |
| `Agent.SetCrouchMode` | Men crouch-walking in | **Verify** |
| `StealthAreaMarker.AfterMissionStart` | Layer markers spawned late | Research §4 |
| `MissionConversationLogic.StartConversation(Agent, bool)` | Boss talk | **Verify** against Phase 0's in-world conversation path |
| `MissionScreen.AddMissionView`: `MissionAgentAlarmStateView`, `MissionStealthFailCounter`, `MusicStealthMissionView` | Stealth UI | Research §4. **Verify the constructors** |
| `CorpseDraggingMissionLogic` | Bodies | Research |
| `NativeSettlementLoader.SetSiege`, `PropPositions` | Look, signature points | Ours |
| `SiegeScope.Narrow` | Scoping native scans | Ours |

### 7.2 Harmony patches

Every prefix lets the call through unless the open world is up (`OpenWorldCampaignContext.Current != null` and the
mission state is active, `SiegePatches.InOpenWorld`), and the camp in question is one the world holds.

| # | Target | Patch | Why | Certainty |
|---|---|---|---|---|
| P1 | `CampaignMission.OpenHideoutBattleMission` and `OpenHideoutAmbushMission` (static), and both on SandBox's `CampaignMissionManager` through the interface map, as `SiegePatches` does | Prefix: `HideoutRaid.TryBegin(PendingMode)`, `__result = Mission.Current`, `return false`. A `[ThreadStatic] _inside` guard for the wrapper-and-implementation double hit | They push a new mission | Research §3. **Verify the parameter lists (scene name, `FlattenedTroopRoster`, ambush `Location`?)**; the prefix can take `__args` to stay signature-proof |
| P2 | `HideoutCampaignBehavior.ArrangeHideoutTroopCountsForMission` (private) | Prefix: skip while `HideoutRaid.Starting` | It deletes and pads bandits | Research |
| P3 | `AdjustTroopCountForHideoutAssault` | Prefix: skip while `HideoutRaid.Starting` | Pads to 25: men from nowhere | Research. **Verify its declaring type** |
| P4 | `HideoutConversationsCampaignBehavior.bandit_hideout_start_defender_on_condition` | Prefix: `__result = HideoutRaid.InTalk`, `return false` when the raid is in its talk phase | It checks `GetMissionBehavior<Hideout*Controller>` | Research |
| P5 | `HideoutConversationsCampaignBehavior.bandit_hideout_start_duel_fight_on_consequence`, `..._continue_battle_on_consequence` | Prefix: queue `HideoutRaid.StartDuel` / `StartAllIn` on `ConversationEndOneShot`, `return false` | The same checks | Research |
| P6 | `StealthAreaUsePoint.DisableAgentAIs` | Prefix: `return false` in the open world | Pauses every AI in the mission | Research |
| P7 | `AlarmedBehaviorGroup.UpdateAgentAlarmState` | Transpiler: `Mission.AllAgents` → `CampAlarm.Nearby(mission)` | O(all agents) per sentry | **Verify the IL read** |
| P8 | `HideoutCampaignBehavior.HourlyTickSettlement` | Prefix: the same roll; success → rumour (`hideout_spotting=rumour`) | Spotting ignores line of sight | **Verify the body** |
| P9 | The spot picker in `BanditSpawnCampaignBehavior` (or `FillANewHideoutWithBandits` itself) | Filter: no spot within 1.5 km of the player or a scout | No camps out of nothing | **Verify the name and inlining** |
| P10 | `StealthFailCounterMissionLogic`'s fail path, if its logic is used rather than ported | Prefix: route to `CampAlarm.SlipAway()`; never `EndMission` | It calls `SetNextMenu` + `EndMission` | Research. Recommended: port, then P10 isn't needed |
| — | `Mission.EndMission` | Already prefixed (Phase 0) | Safety net for any native stealth logic that ends the mission | Exists |
| — | `MBAgentVisuals.GetVisualStrengthOfAgentVisual` | Already prefixed (`NightLight`) | Real darkness | Exists |
| — | `MenuContext.OpenTroopSelection` | Already prefixed for the lord's hall. Extend to hideouts only if a menu path ever reaches it (it shouldn't, §3.2): take the whole party | The screen would open under the world | Exists |

### 7.3 Scoping (the sieges pattern)

Native hideout and stealth code assumes the scene holds one camp. The world may hold 1-2 camp layers, plus every
other agent. Three rules:
- **Our own lookups** walk the camp layer's root (`cwe_camp_<id>`), never `Scene.FindEntitiesWithTag`.
- **Native code that scans the scene** runs inside `SiegeScope.Narrow(mission, camp.Centre, Rw)`. That scope already
  filters `Scene.Find*WithTag` results and the mission's object lists to a circle. That covers
  `AlarmedBehaviorGroup`'s constructor (`StealthBox`, `StealthIndoorLightingArea`),
  `StealthAreaMarker.AfterMissionStart`, and any `StealthAreaUsePoint` setup. `SiegeScope` is static and assumes one
  narrow scope at a time; a raid never overlaps a siege setup, but assert it.
- **Agents:** every loop over agents in our code goes over the raid's lists. The native per-agent loop goes through P7.

---

## 8. Ordered build list

Builder hand-offs first (the laptop's branch `claude/unruffled-wu-e19816`), then gameplay. Each step ends with a test
command that works without the later steps.

### 8.1 What gameplay needs from the builder

| # | Need | Status |
|---|---|---|
| B-a | `native_settlements_<world>.tsv` rows of kind `hideout`: id, centre, radius, outer reach, and **rotation θ** (the builder computes it in `orient_hideout`; it must be written out so the camp layer can be placed) | θ computed, not yet written (check) |
| B-b | Prop variants `cs`/`s` per row | Done in step 1 |
| B-c | `fire_stones_bonfire` is lit in its prefab: make it `s`, with an unlit `fire_stones_<culture>` added as `c` at the same frame. Otherwise abandoned camps keep a burning bonfire | To do |
| B-d | Sea scenes: `ship_*` to `s` (moored only while occupied) | To do (user decision) |
| B-e | **Camp layer** per spot (research B7), both levels with their level tag, at the spot's θ and dz: `HideoutLayers/<world>/<id>.pack` + `.tsv`, like `siege_layer.py` | To do; blocks H-G2 onwards |
| B-f | Camp navmesh with no barrier walls, joined at walkable border edges (research B8) | To check in step 1's output |
| B-g | `base`-only torch parts: the first harvest checks they load (research §1) | To check |

### 8.2 Gameplay steps

| Step | Work | Needs | Test | Est. (sessions) |
|---|---|---|---|---|
| **H-G0** | `HideoutSpots` (tsv reader), `HideoutPresence` skeleton, settings (`hideouts=1`, `hideout_spotting`, `hideout_flee_ratio`, `hideout_recall_km`), console commands `cwe.hideout_infest <id>` / `cwe.hideout_clear <id>` / `cwe.hideout_state`, `HideoutRumours` save stub, `HideoutPatches` scaffolding (all pass-through) | B-a | Log lists the placed spots with their campaign state | 0.25 |
| **H-G1** | Occupied/abandoned: state sweeps and events, `SetOccupied`, the out-of-sight rule, saved `Shown`. Verify the streamed path honours `InState` | B-b | play:hideout steps 1, 3 | 0.5 |
| **H-G2** | Camp layer load/unload (`CampLayer`, `SiegeLayer` pattern), camp people from rosters at day/night spots, boss at the tent, `PartyPresence` hand-offs both ways | B-e | Steps 1, 4a | 1.25 |
| **H-G3** | Discovery: rays and proximity, scouts, `OnHideoutSpotted`, P8 rumours, the map's rumour ring and old camps | H-G1 | Step 2 | 0.5 |
| **H-G4** | Assault: encounter ring and hidden `hideout_place`, raid start through `OnTroopRosterManageDone`, P1-P3, `HideoutRaid` Approach/Fight, adoption, the `RaidEnemyTeam`, reporting (extract `NativeFallReport`), `OpenWorldBattles` skip, results and aftermath, defeat and retreat | H-G2 | Steps 4, 5 | 1.5 |
| **H-G5** | Boss: walk-out, call, P4/P5 conversation, duel (scoped bystanders) and all-in, bodyguards after | H-G4 | Steps 4c, 5, 6 | 0.75 |
| **H-G6** | Natural response: defend positions (D), recall (B), flee (E) | H-G4 | Steps 4b, 7 | 1 |
| **H-G7** | Stealth: `CampAlarm` sentries with scoped native AI (Narrow, P7), stealth views, corpse dragging, the kill ledger, escalation and the fail counter → slip away, the signal point (P6) and free-form call-in, ghost reward | H-G4, H-G6 (slip away = flee) | Steps 8, 9, 10 | 2 |
| **H-G8** | Re-occupation guard (P9), "Send troops" in the world | H-G1, H-G4 | Steps 11, 12 | 0.5 |
| **H-G9** | play:hideout end to end, performance, save/load | All | Steps 1-14 | 0.5 |
| | **Total** | | | **about 8.75** |

Polish after: fires put out after a raid, the weather factor, the light gem, the arrow effect.

---

## 9. Test plan: `livingnew <spot> 1 play:hideout[:<part>]`

Each step writes PASS/FAIL lines to `autotest_result.txt`, as `AutoTestPlay` does. Parts: `state`, `spot`,
`assault`, `boss`, `flee`, `stealth`, `respawn`, `send`, `perf`, `save`; no part = all, in order. `hideout_scene=<scene>`
picks the nearest spot of that scene. The test teleports only while the camp is out of sight, and uses the console
commands to set campaign state. Defaults: one forest, one mountain and one sea camp per full run (`hideout_scene`
runs cover the other 9 scenes).

| # | Step | PASS when |
|---|---|---|
| 1 | **Load an occupied camp:** teleport to 1.2 km from an infested spot, walk to 500 m | The camp loads in state `s`; the camp layer loads; the people shown = the healthy men of its parties ± the boss party (or the walker cap, logged); worst frame on load < 50 ms; memory delta per camp logged |
| 2 | **Discovery:** an unspotted camp; approach with a ridge in the way, then with a clear line | Hidden at 250 m behind the ridge; `IsVisible` within 2 s of a clear line at ≤ 350 m by day; `OnHideoutSpotted` fired once; the map shows the marker. A forced native roll with `hideout_spotting=rumour` makes a ring and no marker |
| 3 | **Abandoned and the out-of-sight rule:** `cwe.hideout_clear` while 2 km away, then return | State `c`: no tents, loot, light or people; cold pits present. Then `cwe.hideout_infest` while standing 200 m away looking at it: no change until the player turns away (camera cone) or walks 1.3 km off; then occupied |
| 4 | **Assault, 200-man army, by day** | (a) Entering `Re` starts the encounter (`hideout_place` hidden). (b) A charge order starts the raid: the MapEvent is a `HideoutEventComponent`; no bandit was trimmed or padded (rosters before = after the start); `OpenWorldBattles` didn't take it; defenders went to positions; recalled parties logged with their distances. (c) After the clear, the boss walks out (no teleport: the player's position is continuous), the conversation opens, the duel is chosen and won |
| | | Then: `OnHideoutBattleCompleted(Victory)`, loot screen, renown and relations, the hideout cleared and invisible, the parties gone, and the camp turns abandoned only after unloading |
| 5 | **Duel lost** (the test lets the boss win) | `hideout_after_defeated_and_saved`; the player respawns; the cooldown is set |
| 6 | **All-in** | Only raid agents change team or orders; a field battle shown elsewhere during it is unaffected (its teams' enemy flags logged before and after) |
| 7 | **Flee:** a 300-man army walks openly toward a 25-man camp | The camp sees it and flees: parties leave the hideout, agents run off and fade out of view, the hideout empties. A cavalry formation sent after them catches a fleeing party: a field battle starts in `OpenWorldBattles` |
| 8 | **Stealth at night** (`WorldClock` 23:00, moonless) | Crouch inside `Rw`: the army holds; sentries patrol and sleepers sleep; the alarm views appear. A sneak kill from behind: the sneak-attack multiplier applies and no one is alarmed. Drag the body out of sight. Kill a marker's sentries, use the signal: the men crouch in; battle mode; the boss. The ledger was applied (the MapEvent's casualties include the sneak kills). Ghost reward if no level 2 |
| 9 | **Light:** the same night; stand beside a lit fire in a sentry's view, then the same spot in the dark | By the fire: Cautious, then Alarmed, then the counter. At 15 s, "bandits slipped away": the cooldown is set and the camp empties out of sight. In the dark at the same distance: no alarm |
| 10 | **Day versus night:** the same approach path at 12:00 and 00:00 | The distance at which the first sentry turns Cautious is logged; night is shorter by at least 40% |
| 11 | **Re-occupation:** clear a camp; advance time 10 days in the camp (`CampRest`), then far away | No spot within 1.5 km of the player is filled while there (P9 log). Far away, another spot fills, and it shows occupied on arrival |
| 12 | **Send troops** | The native roll runs (its chance logged); the men march in and the result matches the rosters' changes; native's menu follows |
| 13 | **Performance:** one camp stealthed in a 10k-agent world | The alarm AI under 1.5 ms a frame (`Perf`); only the camp's men have `CanGetAlarmed`; the alarm view is only up while stealthed |
| 14 | **Save and load:** in a camp mid-visit (calm), after clearing it, and with a rumour | Reload: the encounter goes on (as for towns); the cleared camp keeps its look until out of sight; the rumour ring is back |

The "done when" lines of GAMEPLAY_PLAN (find and discover, clear both ways, campaign records it, abandoned out of
sight, later re-occupation shows) are steps 2, 4, 8, 3 and 11.

---

## 10. Risks and open questions

- **The private entry (`OnTroopRosterManageDone`).** If its signature or opener choice differs from research, the
  fallback sequence (§3.2) works but must reproduce `StartBattle`'s encounter setup. Check it first in the decompile.
- **Late defenders joining the MapEvent** (recall). If `HideoutEventComponent` can't take them, the recalled party
  fights as its own encounter with the player: a second field battle next to the raid. Acceptable as a fallback, but
  it changes the aftermath (two results).
- **The kill ledger versus native's early MapEvent** (§4.4). Decide after reading the ambush controller.
- **The out-of-sight rule and big camps.** sea_c and sea_d are town-sized: a swap of 1,300-1,500 props out of sight
  takes 3-4 frames of budget. Fine out of sight, but log it.
- **Walker cap.** An 80-man camp plus a 200-man column plus recalled parties is about 400 agents in a raid: within
  the 1,500 walker cap and the battle size.
- **Boss party lifetime.** It is created on each entry of a visible hideout. If native doesn't remove it on leave,
  repeated visits could stack boss parties. Check, and cap at one.
- **Proposed GAMEPLAY_PLAN edits (for the coordinator, not made here):** "7 scenes" → 12; the hideouts roadmap line
  could note D3 = rumour by default; "Mirror `Hideout.IsInfested`" → "parties inside > 0".
