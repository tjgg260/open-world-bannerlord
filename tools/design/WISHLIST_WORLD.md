# Wishlist: the living world, travel and survival (research and plan)

Status: 2026-10-15. This is research and planning only. Nothing here has been built or run in game.

**Scope.** These are the nine "living world" and "travel and survival" items from GAMEPLAY_PLAN's wishlist (user,
2026-10-15: "I like them all"). Information, people, war and immersion are covered in
`tools/design/WISHLIST_SOCIETY_WAR.md`.

**Inputs:**
- [GAMEPLAY_PLAN.md](../../GAMEPLAY_PLAN.md): the user's decisions and the Phase 0/1 systems. Turn 3c's
  `PartyPresence` is read from branch `claude/phase0-foundations-4231eb`.
- [WILDERNESS_DESIGN.md](../world/WILDERNESS_DESIGN.md), [ROADS_DESIGN.md](../world/ROADS_DESIGN.md) and
  [MAP_UI_DESIGN.md](../world/MAP_UI_DESIGN.md).
- NATIVE_FINDINGS.md "Atmosphere, time of day, weather, seasons" and `tools/re/battle_deadlock_notes.md` "Day/night".
- The decompiled v1.5.5 sources (`decomp155\` in session 179718f5's scratchpad). In this doc `SB\` is SandBox, `CS\`
  is TaleWorlds.CampaignSystem, `GC\` is CS GameComponents, `MB\` is TaleWorlds.MountAndBlade, and `SV` is
  SandBox.View.dll (decompiled with ilspycmd).
- Game XML (`Modules\*\Prefabs`, `ModuleData`, `SceneObj`) and the world's own tables (`native_props_cwe_naval_full.tsv`,
  `native_spots_cwe_naval_full.tsv`).
- Seven third-party mods installed in the game folder, read as references only (section 0.4).
- Web sources, cited inline.

---

## 0. Summary

### 0.1 Verdicts

| # | Feature | Verdict | Effort (days) |
|---|---|---|---|
| 1 | Daily routines | **Go first.** Native code already spawns by time of day (merchants by day, crowd curve, `disable_at_night`/`enable_at_night`, torch spots). What's missing is re-running it as the clock moves, plus gates, lights and walking AI. | 9 |
| 2 | War leaves marks | **Go; battlefields first.** Native `BattleWreckage` is a timed battle-site system with bodies and birds; port its visual to the world. Villages: the looted state and the hit-points clock exist, but no burnt scenes do, so we need a burn kit. Sacked towns wait for Phase 2. | 10 |
| 3 | Seasons and weather that matter | **Go in stages.** Rain, snow and fog are live setters (rain needs one native call to start). Seasons need the unreached native re-season path. Mud and fog effects are model postfixes. Floods wait for W0, passes for W1. | 13 (+3 floods) |
| 4 | Wildlife and hunting | **Split.** The native tier is cheap: crows, flocks, domestic herds, plus dogs and hares from unused native skeletons. Deer, boar and wolves have **no native assets**; that's the main decision. | 4 native + 5 wild |
| 5 | Market days and festivals | **Later, after routines and Phase 4 tournaments.** Native has tournaments, a "festival and games" project and harvest incidents, but no market days or holy days. | 7 |
| 6 | Making camp at night | **Go after 3c.** `CampRest` already does the skip. Add the physical camp (native tents, fires, bedrolls), sentries and waking. Share code with Wilderness phase C. | 5 |
| 7 | Fatigue, water, fodder, foraging | **Go, player first.** Nothing native: no fatigue, no stamina, horses weigh 0 and eat nothing. Model postfixes plus a horse-exertion limiter. AI fatigue only together with AI halts. | 7 |
| 8 | Night travel | **Go early.** Darkness comes from the same atmosphere path as day/night. Native torch items and bone-attached lights work. "Getting lost" is a HUD and map rule. Fix the 20:29 day/night crash first. | 6 |
| 9 | Baggage train | **Go after 3c, pack animals first.** Native moves pack mules and camels (`CaravanBattleMissionHandler`). No cart moves natively, so wagons are a kitbash spike. Raiding is a battle objective. | 10 |

**Total: about 76 days, plus 3 for floods**, in session-days of Claude work. In-game test time comes on top, queued
for the one game.

### 0.2 Facts that shape every feature
1. **Native night is four hours.** `DefaultCampaignTimeModel` sets `SunRise = 2` and `SunSet = 22`, so
   `CampaignTime.IsNightTime`, `Campaign.IsNight` and `Scene.IsDayTime` are true only from 22:00 to 01:59. At our
   pace that is **8 real minutes of a 48-minute day**.
   - Everything native that is "at night" uses that window: party speed −25%, spotting range 12 → 6, bandit
     spawning, the hideout window, merchants absent, disguise blocked, the arena closed.
   - Lit torches (`LightCycle`: time of day < 6 or > 20) and the sky curves are dark for about 10 hours.
   - So the mod needs **one shared definition of "dark"** (decision D1).
2. **A season is 21 days, about 16.8 real hours. A year is 84 days, about 67 real hours.** A player sees each season
   change a few times per long campaign. Season switches can wait for a rest; the slow live changes (winter snow cover,
   dryness) carry the look in between.
3. **Mission-side effects are computed once.**
   - `LightCycle` decides lit or unlit at `OnInit` and deletes its fire when unlit.
   - `SandboxApplyWeatherEffectsModel` runs at mission start.
   - Agent stats read weather when they are recalculated.
   - The atmosphere is applied at load.

   A 48-minute day inside one mission means re-driving all of these ourselves.
4. **The world's settlement copies lost their usable-point scripts** (`UsablePlace`, `AnimationPoint`, `Chair`). The
   world also has no `MissionAgentHandler`. So the cast stands at its spots (GAMEPLAY_PLAN "People and commerce:
   open"). Native walking, sitting, working and night-only points all need these scripts back.
5. **The budget is tight.**
   - cwe_naval_full runs at 17-18 GB private on a 32 GB laptop. A 20-minute soak drifts +0.6 GB.
   - The main-thread budget is about 2,000 soldiers at 30 fps (~12 ms per 1,000 fighters).
   - 3c caps walkers at `world_walkers` = 1,500.
   - An agent costs 0.35-0.42 MB.
   - A town visit already shows ~200-290 cast agents, plus `Townsfolk` (30 per town, 10 per castle, 15 per village).
   - Everything below is budgeted as **redistribution first, additions capped**.

### 0.3 Shared foundations (built once, used by several features)

| Foundation | What it is | Used by | Effort (counted in the first feature that needs it) |
|---|---|---|---|
| **F1 `WorldClock`** | One service for the hour, a "dark" flag (D1), season and season progress, the moon phase, and the weather at the player (from `MapWeatherModel`). It fires events: dawn, morning market, dusk, curfew, midnight, season change, weather change. | 1, 3, 5, 6, 7, 8 | 1 day (feature 1) |
| **F2 `LightSwitcher`** | Replaces `LightCycle`'s one-time choice. Copy every lit prop with `alwaysBurn` (the Harmony prefix on `LightCycle.OnInit` that `InteriorLighting` already uses), index each one's fire and light children, and toggle them at dusk and dawn near the player. | 1, 6, 8 | 1 day (feature 1) |
| **F3 Usable points back in the bake, plus a per-settlement prop index** | Keep the `UsablePlace` / `AnimationPoint` / `Chair` / `PatrolPoint` scripts and the `disable_at_night` / `enable_at_night` / `torch` tags. Add `MissionAgentHandler.GetAllProps`'s index per streamed settlement, so `AgentNavigator` behaviours work. | 1, 5, 6 | 2 days builder + rebuild (feature 1, part 2) |
| **F4 `WeatherDirector`** | Live rain, snow, fog, wind and winter factor at the player from `MapWeatherModel`, using the version-restore trick; one native call to start or stop rain and snow. | 3, 7, 8 | in feature 3 |
| **F5 Ambient spawn rules** | 3c's no-popping rules (spawn or fade only out of view or beyond 200 m), its per-frame spawn budget and the walker cap, reused for animals, camp followers, refugees and festival crowds. | 2, 4, 5, 9 | reuse |

### 0.4 Installed mods read as references
Target stays vanilla + War Sails. None of these is a dependency; they only show what works.

| Mod | Useful finding | Fits a one-mission world? |
|---|---|---|
| **ArtemsHunts** v1.2.0 | The only source of wild animals on this machine: boar, deer, wolf, bear (three kinds), hyena and lion. Each has a monster (`monsters_Animals.xml`), a quadruped action set (`as_deer`, `as_boar`, `as_wolf`…), skeletons in a 184 MB tpac, attack actions and sounds. Animals are spawned with `Mission.SpawnMonster` and driven by a scripted `AgentComponent`: `SetScriptedPosition` to wander, flee, aggro, and `RegisterBlow` to attack. Herds exist as hidden map parties (wildanimals clans) chosen by terrain type. | The spawn and AI code ports; the menu-and-separate-mission hunt does not. Its assets are third-party (decision D3). |
| **RealisticWeather** v1.4.3 | Rain, snow, fog and dust are plain `Scene` setters (`SetRainDensity`, `SetFog`, `SetFogAdvanced`) applied at `AfterStart`, plus model wrappers: spotting range −20..−75% in weather, speed −25% in dust. | Yes, if re-applied live. Its own weather-event list is a reusable data model. |
| **RaiseYourTorch** v7.2.7 | A lit torch on an agent is `ParticleSystem.CreateParticleSystemAttachedToEntity` + `Skeleton.AddComponentToBone(OffHandItemBoneIndex)` + `Light.CreatePointLight` added to the weapon entity. | Yes; poll the clock instead of checking once at init. |
| **Raided Village Rebuild System** | Campaign-only paid rebuilds (`VillageState` → Normal after N days). | Yes; menus would become talk with the village elder. |
| **AliveScenes** (encrypted) | Extra townsfolk per spawn point, chat one-liners keyed by season. | It works per settlement mission, so it would need re-triggering per streamed settlement. |
| **HarvestAndProduction** | Seasonal village production from season and weather. | Campaign-only; a reference for a seasonal economy. |
| **SupplyLines** (encrypted) | Food convoys as caravan-type parties to armies and sieges. | Parties become walkers, so it fits. |

ImmersiveBattlefields is horns and voices only: no corpses or crows.

---

## 1. Daily routines

**Goal (user):** markets busy in the morning, taverns at night, town gates shut after dark, guard shifts, villagers
walking to the fields at dawn.

**History.**
- Towns rang an evening curfew bell. Gates were shut and hearths covered (*couvre-feu*) until morning
  ([Curfew bell](https://en.wikipedia.org/wiki/Curfew_bell)).
- Field work followed the light and the season: harvest in July, threshing in August, ploughing and sowing in
  September or October ([Labours of the Months](https://en.wikipedia.org/wiki/Labours_of_the_Months)).

### Native systems to reuse
- **Time-of-day spawning.** Every spawner listens to `CampaignEvents.LocationCharactersAreReadyToSpawnEvent`, which
  `SettlementPeople` already fires once per location per visit:
  - `SB\SandBox.CampaignBehaviors\CommonTownsfolkCampaignBehavior`:
    - rate = `TimeOfDayPercentage()` (peaks at 15:00, 0 at midnight) × prosperity level × weather (Blizzard ×0.4,
      HeavyRain ×0.15);
    - carriers, children, cleaners, dancers and beggars only by day and dry;
    - the tavern crowd has no time factor.
  - `TownMerchantsCampaignBehavior`: merchants, armourer, weaponsmith and horse trader **only `IsDay`**.
    `BarberCampaignBehavior` and `WorkshopsCharactersCampaignBehavior` (shop workers) are day only too.
  - `TavernEmployeesCampaignBehavior`: the keeper, maid and musicians in the town *centre* only by day.
  - `CommonVillagersCampaignBehavior`: no children at night. `GuardsCampaignBehavior` has no time logic; its
    tags are `sp_guard`, `sp_guard_patrol`, `sp_guard_castle`, `sp_prison_guard`…
- **Behaviour machinery.**
  - `SB\Sandbox\AgentNavigator` with `DailyBehaviorGroup` / `InterruptingBehaviorGroup` / `AlarmedBehaviorGroup`
    (`BehaviorSets.AddOutdoorWandererBehaviors`, `AddStandGuardBehaviors`, `AddPatrollingGuardBehaviors`).
  - `WalkingBehavior`: picks a free point by `SpecialTargetTag`, then `npc_common`, then `npc_common_limited`; waits
    `AnimationPoint.MinWaitinSeconds..MaxWaitInSeconds` (30-120 s).
  - `ChangeLocationBehavior`: goes through a door into another location.
  - `PatrollingGuardBehavior`, and `PatrolAgentBehavior` with `PatrolPoint`.
- **Night points.** `MissionAgentHandler.DisableUnavailableWaypoints()` turns off `UsablePlace`s tagged
  `disable_at_night` at night and those tagged `enable_at_night` by day.
  - `SpawnWanderingAgent` gives a **lit torch** in the extra slot when the spawn entity is tagged `torch` and it is not
    day.
  - The torch is the native `torch` item (`SandBoxCore items\weapons.xml`, `torch_a_wm_only_flame`, off hand).
- **Moving between locations.** `LocationComplex.AgentPassageUsageTick()` (every 30 s) moves off-screen characters
  between locations. `PassageUsePoint.OnUse` → `LocationComplex.ChangeLocation` → fade at the door. Turn 3b's
  `PortalDoors.WalkThrough` already carries AI walkers through doors without a fade.
- **Night rules.**
  - `DefaultSettlementAccessModel.CanMainHeroGoToArena`: "Arena is closed at night".
  - `CanMainHeroJoinTournament` / `CanMainHeroWatchTournament` need `IsDay`.
  - Disguise is blocked at night (`disguise_blocked_night_time`).
- **Animals.** `TownCenterMissionController` / `VillageMissionController` skip sheep, cows, hogs, geese and
  chickens at night (`MissionHelper.SpawnSheeps`… in `SB\Sandbox\SandBoxHelpers.cs`).
- **What is not native:**
  - Gates never shut. `MissionSettlementPrepareLogic.AfterStart` opens every `CastleGate` for civilian missions.
  - Villagers have no field-work AI. Work is only scene-placed `AnimationPoint`s.
  - Nobody changes over during a long mission, because a native town mission is re-entered, never lived through.

### What the world already has
- **Spots** (`native_spots_cwe_naval_full.tsv`, 105,517 spots): `sp_guard` 1,131, `sp_guard_patrol(_simple)` 431,
  `sp_npc_farmer_digging` 496, `_scythe_using` 129, `_pitchforking` 140, `sp_villager_woodcutter` 188,
  `sp_npc_villager_fishing` 279, `_cloth_washing` 163, `sp_npc_repair_set` 1,458, `sp_npc_drunk_trio` 1,488,
  `sp_npc_dancing_with_audience` 580, musicians a-d 226, `sp_npc_examine_stall` 1,470.
- **Animals** (`native_props`): `sp_sheep` 8,504, `sp_chicken` 2,811, `sp_hog` 1,088, `sp_cow` 1,065, `sp_goose`
  974, and ~2,000 `sp_horse_*`. Nearly all are in villages and castle villages.
- **Lights:** `torch_wall_a` 13,398, `torch_wall_a_cycleoff` 3,450, `torch_outdoors_a_burning` 1,373,
  `torch_long_*` ~4,000, `burning_campfire(_big)` 922.
- **Code:**
  - `NativeSettlementLoader.SetGates(id, open)` swings the gates and moves their passage faces (built for sieges).
  - `SettlementPeople` keeps each location's cast in step every second.
  - `Townsfolk` strolls 30/10/15 civilians per settlement between `sp_npc_*` spots, with no time logic.

### New
- **Re-spawning by the clock (`RoutineDirector`).** At F1's events (06:00 dawn, 08:00-12:00 market, 18:00 evening,
  21:00 curfew, 22:00 night), re-fire `LocationCharactersAreReadyToSpawn` for the visited settlement's locations.
  `SettlementPeople`'s one-second sync then removes the people the native lists dropped (merchants at dusk) and adds
  the new ones.
  - Nobody pops: leavers walk to the nearest house door (the `Townsfolk` flee path) or through a portal door, and
    arrivals come out of one (F5).
  - Our own hour curves replace the single native peak, per location:
    - market square: peaks 07:00-12:00;
    - tavern: peaks 19:00-24:00, plus `sp_npc_drunk_trio` / `happy_drunk_pair` outside it after dark;
    - temple and well spots: morning.
- **Gates and curfew.**
  - At curfew a guard walks to each gate and `SetGates(id, false)` runs. At dawn they open.
  - Each change costs one `SetAbilityOfFacesWithId` (20-40 ms), so it happens when the player is over 600 m away or
    at a natural pause. Otherwise the swing is visible and only the navmesh update waits.
  - At night the player talks to the gate guard. They open for the owner, the owner's clan, allies of high renown, or
    a bribe (D2); refusing is the native crime path.
  - Campaign parties that enter or leave a closed town (the campaign ignores gates) open the wicket. The gate opens for
    their walkers (3c) and shuts behind them, so their path never blocks.
  - Castles shut too, villages never.
- **Guard shifts.** At 06:00, 14:00 and 22:00, half the `sp_guard` agents walk to the barracks or keep door and are
  replaced from the garrison roster (`GuardsCampaignBehavior`'s weighting).
  - Night patrols on `sp_guard_patrol` points carry torches. `PatrolAgentBehavior` walks them once F3 is in.
- **Villagers to the fields.**
  - At dawn, workers leave house doors for `sp_npc_farmer_*` / `woodcutter` / `fishing` spots inside the village
    footprint, and later for the wilderness design's working sites, 300-900 m out.
  - They come back at dusk; the village is nearly empty at night, with a few torches.
  - Animals: in by night (fade at pens), out by day, as natively.
  - The season picks the labour: harvest animations and props in late summer, ploughing in autumn (feature 3).
- **Lights (F2).**
  - At dusk, torches, braziers and campfires near the player light, nearest first, spread over frames. At dawn they go
    out. `torch_wall_a_cycleoff` stays dark.
  - Only the ~48 nearest lights keep their point light; the rest show flame particles only.
- **Interiors.** Tavern pockets get more patrons at night; the lord's hall empties to guards; shops shut (doors refuse
  the player at night, like the arena).

### World side
- **F3** in the next world rebuild:
  - `bake_entities` keeps `UsablePlace` / `AnimationPoint` / `Chair` / `PatrolPoint` scripts and their tags;
  - `settlement_spots.py` writes each settlement's usable-machine index (tags, frames, pair groups, wait times), so the
    runtime builds `GetAllProps`' lookup without a scene scan;
  - house doors are tagged so routines have doors to come from.
- No new assets. Lights and torches are native.

### Gameplay side
`src/Gameplay/Routines/`:
- `RoutineDirector`;
- `CurfewGates` (an `InteractionHub` handler on the gate guard);
- `GuardShifts`;
- `VillageWork`;
- `LightSwitcher` (F2);
- `WorldClock` (F1);
- `SettlementNavigators`: `AgentNavigator` + behaviour sets on the cast, once F3 is in.

Test: `play:routines` runs one visited town through dawn, market, curfew and night with the clock forced. It checks:
- merchants leave at dusk;
- the tavern count rises;
- the gate shuts and opens for a guard-talk bribe;
- lights flip;
- no agent pops in view.

### Performance and memory
- **Agents:** the visited town stays at today's ~250 cap (redistributed by hour). Other live settlements keep ~15-30.
  Net change ±0.
- **AI:** native navigators on ~250 agents. A native town mission runs that many; estimate 0.5-1.5 ms main thread
  (measure).
- **Lights:** a lit point light is GPU work, so the cap is ~48 near the camera. Toggling is entity visibility, with no
  atmosphere version bump.
- **Memory:** the prop index ~1-2 MB per live settlement. Lights copied with `alwaysBurn` keep their children (+3-5 %
  entities per settlement; measure).
- **Gate navmesh:** 20-40 ms per settlement change, kept off-screen or at pauses.

### Dependencies and effort
- **Dependencies:**
  - F3 needs a world rebuild (bundle it with W1 roads and 5b hideouts).
  - Gates for parties want 3c.
  - Part 1 (clock, re-spawning, gates, lights, guards) runs on today's world; part 2 (walking, working, patrols) needs
    F3.
- **Effort, 9 days:**
  - F1 + F2: 2;
  - re-spawning and curves: 2;
  - gates and curfew: 1.5;
  - guards and villages: 1;
  - F3 builder: 1.5;
  - test: 1.

### Risks
- The 20:29 day/night crash (GAMEPLAY_PLAN "running alongside") must be closed before any dusk work.
- Re-firing the native spawn event mid-visit is untested; some behaviours may add people twice. Mitigation: the
  one-second diff already removes extras.
- Gates are hand-placed per scene. Some towns may have side gates the bake lost (the `outer_gate` tag loss, fixed in
  rebuild 2).

### Decisions
- **D1 (shared):** what "dark" means. See section 10.
- **D2:** curfew strictness. Gates shut for everyone, with exceptions (owner, clan, bribe)? Or shut only in wartime?
  Castles too?

---

## 2. War leaves marks

**Built 2026-10-17 (code only: compiled, not yet run; branch `claude/war-marks`, battle_settings `war_marks`, off by
default; test `play:warmarks`). `src/Gameplay/WarMarks/`:**
- **`BattleSites`:** native `BattleWreckage` is the data: saved, with its died rosters and native caps and lifetimes.
  - Within 500 m of a site, its dead are shown as full-size `AgentVisuals` posed `act_wreckage_death_01/02`, ported
    from `BattleWreckageVisual`: true counts, at most 200, built 4 a frame.
  - Also dead horses for fallen riders, weapon heaps, `crow` birds and a `flow_birds_a` flock.
  - It's torn down past 650 m. After 2 campaign days, out of sight, the dead give way to graves: a line of stone piles
    per side, each with an upright log as its marker.
  - A postfix on `BattleWreckageCampaignBehavior.OnMapEventEnded` runs native's placement rules for the player's own
    field battles (6+ fallen), which native skips.
  - A site made by a fight the player is standing in keeps the real corpses until the player is 300 m away.
- **`VillageScars`:** driven only by the native state and hit points, so nothing is saved.
  - Being raided: a fire per 0.05 chunk (at most 12) and a smoke column, visible to 4 km.
  - Looted under 0.2: burnt wood, ashes, smoke under 0.1, and the house entities' colour factor darkened (charring,
    untested).
  - 0.2-0.7: scaffolds at 40% of houses, with timber. 0.7-1: at 15%.
- **`TownScars`:** `OnSiegeAftermathAppliedEvent` is recorded and saved, as one string.
  - Debris of the culture, broken carts and burnt timber at the town centre's spots: 14 days after a devastation, 7
    after a pillage, 3 after mercy.
  - Smoke for the first 2 days, the dead for the first day. Walls stay the siege layer's.
- **D4 taken:** true counts capped at 200, kitbashed graves (stone pile and log marker: no native grave art), the
  player's battles leave sites, no blood decals.
- **Built later (G2, code only, each behind its own switch under `war_marks`):**
  - `war_mounds`: six days on, a site's graves grass over (native's moss-green `stone_pile_green_*`, grass clumps, the logs rotted),
    and a saved ledger (`BattleMoundsBehavior`) keeps the mounds for 90 days after the native wreckage has expired
    (`BattleMoundsView`);
  - `war_burned_swaps`: where native has a `_burned` mesh (`pict_houses_b/e/m`, `pict_town_house_b`: the Battanian houses), a ruined
    village's and a sacked town's houses are swapped for it at their frames;
  - `war_wall_scaffolds`: a town's or castle's wall pieces stand in `castle_scaffold_a_00..03` (by the section's health) while its
    campaign wall sections are below full;
  - `war_repair_crews`: workers in the repair pose at those scaffolds and at the `sp_npc_repair_set` spots of a sacked town or a village
    being rebuilt, by day.
- **Not yet:**
  - the builder's burn kit (crops, straw, animals, scaffold slots);
  - refugees (Wilderness C).

**Goal (user):** raided villages burn and are visibly rebuilt over weeks; battlefields keep bodies, crows and fresh
graves; sacked towns show damage.

### Native systems to reuse
- **Village raids.**
  - `Village.VillageStates` {Normal, BeingRaided, ForcedForVolunteers, ForcedForSupplies, Looted}.
    `ChangeVillageStateAction.ApplyBy…` fires `CampaignEvents.VillageStateChanged` / `VillageBeingRaided` /
    `VillageLooted`.
  - `RaidEventComponent.Update` drains `Settlement.SettlementHitPoints` in 0.05 chunks:
    - `DefaultRaidModel.CalculateHitDamage` = (√troops + 5) / 900 per hour;
    - each chunk costs Hearth and loots the village;
    - at 0 hit points the village is Looted; then `RaidCompletedEvent` fires.
- **The rebuild clock already exists.** `VillageHealCampaignBehavior.DailyTickSettlement` adds 0.06-0.12 hit points a
  day. At ≥ 1, `IncreaseSettlementHealthAction` sets the village back to Normal (+20 militia).
  - So a village is Looted for **8-17 days (6-13 real hours)**, and `SettlementHitPoints` 0 → 1 is a smooth "rebuilt
    so far".
  - While Looted: no production, Hearth −1 a day, no tax, bound town security −2, `NoAccess`.
- **The map's look** (`SV SettlementVisual.RefreshLevelMask`):
  - a looted village shows the Main_map `looted` level (`map_icons_<culture>_village_looted`, 3,933 entities);
  - a raid in progress gets `psys_fire_smoke_env_point`;
  - a looted village gets `map_icon_village_plunder_fx`.
- **Sacks.** `SiegeAftermathAction` {Devastate, Pillage, ShowMercy}; `SiegeAftermathCampaignBehavior`:
  - prosperity −(log2(troops×0.04+2)×2.5+2.5)% (Devastate ×1.5);
  - building levels lost;
  - loyalty −30 / −15;
  - notables' power −50% / −25%.
- **Wall repair:** `Town.DailyTick → RepairWallsOfSettlementDaily`, 4% of wall HP a day (0 under siege), into
  `SettlementWallSectionHitPointsRatioList`. The siege layer's `WallSegment` already shows `solid_child` /
  `broken_child`.
- **Battle sites already exist in the campaign:** `CS\BattleWreckages\BattleWreckage`.
  - It is saved, with position, `DestroyTime`, `WreckageType` Small/Normal/Epic, the factions and the died/wounded
    rosters, in `Campaign.Current.Wreckages`.
  - `BattleWreckageCampaignBehavior.OnMapEventEnded` creates one for field battles with ≥ 15 casualties: **not the
    player's**, cap 50, with spacing rules.
  - Lifetime: Small 6-9 days, Normal 12-15, Epic 24-30.
  - `SV BattleWreckageVisual` builds the visual from prefab `wreckage_prefab` (children `battle_remains`, `flag`,
    `spawn_point`, `horse`, and a **`flow_birds_a`** flock). It poses corpses as `AgentVisuals` of the dead troops
    (`act_wreckage_death_01/02`, horses `act_horse_fall_right_continue`).
  - Sound: `event:/map/ambient/node/wreckage/wreckage_land`.
- **Corpses in a mission:** `Mission.SetOverrideCorpseCount`, `MaxCorpseCount` 1,021, `Agent.MakeDead` /
  `AddAsCorpse`. They don't outlive the mission; in the open world they would only last until the engine's cap.

### Native assets
- **Fire and smoke:**
  - prefabs: `outdoor_fire_large(_line)`, `battleground_env_fire`, `battleground_fire_smoke(_vertical)`,
    `battleground_smoke_big/mid/far`, `burned_smoke_a`, `siege_fire_particle_a-f`;
  - particles: `psys_fire_smoke_env_point`, `burnt_wood_smoke`, `outdoor_siege_blaze_mid/small`,
    `psys_burning_woods_parts`.
- **Burnt and ruined:**
  - `pict_houses_b/e/m_burned` and `pict_town_house_b_burned` (Battania only);
  - `burned_wood_a-f`, `ashes_a/b`, the `ashes_decal` material;
  - `bd_cartbroken_a-d`, `debris_<culture>_l*`, `european_castle_wall_a_damaged_heap_a-e`,
    `ruinous_castle_stone_heap_a/b`, `european_castle_destroyed_roof`.
- **Repair:** `castle_scaffold_*`, `wooden_platform_*`, `bd_wood_heap_*`, `log_pine_*`; spots `sp_npc_repair_set`
  1,458 and `sp_npc_repair_upside_set` 668.
- **Birds and bodies:**
  - `crow`, `crow_flying(_reversed)`, driven by the `Bird` script (`MB\Bird.cs`: idle, land and fly; 32 scenes use
    it);
  - `flow_birds_a` (circling flock, 41 scenes);
  - `dead_body`, `corpse_attacker`;
  - `weapon_heap_*`, `desert_bones_a-d`;
  - sounds `…/animals/crow/{idle,flying,landing}` and `ambient/detail/flies`.
- **Missing:** graves of any kind (no grave, cairn, coffin, pyre or cross prefab), and burnt houses outside Battania.
- The `*_raid` / `*_navalraid` village scenes are **not burnt variants**. They are War Sails' raid-mission scenes
  (levels `base`, `land_raid`, `naval_raid`; the last has archer points). No scene has a burned or looted level.

### New
- **Battlefields in the world (`BattleSites`).**
  1. A Harmony postfix on `BattleWreckageCampaignBehavior.OnMapEventEnded` also makes wreckage for **the player's
     battles and in-place battles**. It keeps the native caps and lifetimes, so the save data is native.
  2. When the player comes within ~500 m of a wreckage, build its scene, ported from `BattleWreckageVisual`:
     - bodies as `AgentVisuals` posed with `act_wreckage_death_*`, from the wreckage's died roster, scattered over the
       fight's footprint (D4 sets how many);
     - dropped weapons (`weapon_heap_*`), a fallen banner (`flag` child), dead horses;
     - `crow` birds landing on bodies, a `flow_birds_a` flock above, and flies and crow sounds.
  3. For an in-place battle, the real corpses stay until the player is ~300 m off. Then they are swapped for the
     posed `AgentVisuals`, out of view, so the engine's corpse cap is never the limit.
  4. **Graves over time.** Bodies stay for the first ~2 campaign days (~1.5 real hours). Out of sight, the site turns
     into fresh graves: mounds and stones, then a grave line per faction. A burial party from the nearest friendly
     village digs there (`sp_npc_farmer_digging` animation) if the player is near during the change.
     - Graves are kitbashed (an earth decal + `stone_pile_*` + a timber stake), until custom art (D4).
     - They stay until the wreckage expires, then fade into grass-over mounds forever (static, no save data).
- **Burning and rebuilt villages (`VillageScars`), driven by state and hit points with no save data:**

  | Campaign state | World |
  |---|---|
  | BeingRaided | Fires spread house by house as hit points fall (one house per 0.05 chunk); smoke column; villagers flee towards the bound town (refugee walkers, Wilderness phase C) |
  | Looted, hit points < 0.2 | Smoking ruins: houses charred (factor colour darkened, spike), roofs replaced where a `_burned` variant exists, ash and burnt-wood heaps, crops and straw hidden, no animals, no villagers |
  | 0.2-0.7 | Rebuilding: scaffolds at a share of houses, timber heaps, workers at `sp_npc_repair_set`; a few villagers back |
  | 0.7-1 | New timber: last scaffolds; crops and animals back |
  | Normal | As before |

  - **Charring a house:** test whether `GameEntity.SetFactorColor` darkens village house shaders enough. If not,
    overlay `burned_wood` and `ashes` pieces inside the footprint, plus a soot decal. Battanian `pict_houses_*` swap
    to their `_burned` variants.
  - **Smoke seen from afar:** `battleground_smoke_far` as a column shown up to ~4 km, past the 2.5 km stream radius,
    while a village is BeingRaided or in its first day of Looted.
- **Sacked towns (`TownScars`, after Phase 2).**
  - `OnSiegeAftermathAppliedEvent` records (settlement, time, type) in a small `SyncData` map.
  - For ~1 week (Pillage) or ~2 weeks (Devastate) the town shows:
    - burnt houses in a share of its blocks;
    - debris and broken carts;
    - smoke for the first days;
    - bodies for a day;
    - fewer people (prosperity already lowers the native counts).
  - The siege layer's broken walls stay broken while the section's ratio is 0, then show scaffolds until repaired at
    4% a day.
- **Looted villages are walkable.** Natively a Looted village is `NoAccess`. In the world you can walk through the
  ruins; `SettlementPresence` doesn't start a visit there. Talking to the elder (later) can offer the rebuild-fund
  idea from Raided Village Rebuild System.

### World side
- Builder: a **burn kit per village** in the props tsv: which rows are houses, crops, straw, carts and animal pens
  (prefab name classes), plus scaffold and fire slots per house (frames offset from the house's bounding box). This
  goes in the same rebuild as F3.
- Optional custom art (D4): grave mounds with markers per culture.

### Gameplay side
`src/Gameplay/WarMarks/`:
- `BattleSites` (the wreckage postfix plus the visual);
- `VillageScars`;
- `TownScars`;
- a `RaidRefugees` hook into Wilderness phase C.

Test: `play:warmarks`:
1. Force a raid next to the player and watch the fires spread.
2. Skip to Looted, then to hit points 0.5 (rebuilding), then to Normal.
3. Fight an in-place battle and leave: posed bodies and crows appear; skip 3 days: graves.
4. Check memory over three passes.

### Performance and memory
- A burning village: 20-40 particle emitters and 100-200 extra entities while within 2.5 km. GPU particles; main thread
  ~0.1 ms.
- Bodies: posed `AgentVisuals` are skeletons and meshes, no AI or physics. At an estimated 0.2-0.3 MB each, a cap of
  ~200 bodies is ~50 MB, shown only within 500 m.
- Crows: `Bird` scripts, 10-30 per site, negligible.
- Graves are static props, under 100 a site.
- Total: under +0.1 GB near a battlefield, 0 elsewhere.

### Dependencies and effort
- **Dependencies:**
  - battlefields: none (OpenWorldBattles exists);
  - refugees: Wilderness phase C and 3c;
  - town scars: Phase 2 (siege layers, walls);
  - map markers: 3d (MAP_UI already plans a flame on raided villages).
- **Effort, 10 days:**
  - battlefields: 3;
  - village burn kit (builder): 1.5;
  - village scars runtime: 2.5;
  - town scars: 2 (after Phase 2);
  - test: 1.

### Risks
- The charred look depends on an untested shader factor. The fallback (overlay pieces) looks busier.
- Posed `AgentVisuals` of many troop types load their armour meshes, which can cost more memory than estimated. Cap by
  count and measure.
- Battle sites near settlements overlap the settlement footprint. Clip bodies to outside the settlement's outer radius.

### Decisions
- **D4:** war's look.
  - How many bodies per site: true counts capped at ~200, or a token few?
  - Graves: kitbash, or custom art (a cross or marker per culture, a kurgan mound for Khuzaits)?
  - Do the player's own battles leave sites (recommended), and how gruesome (blood decals; the native
    `psys_game_blood_*` exists)?

---

## 3. Seasons and weather that matter

**Built 2026-10-17 (code only: compiled, not yet run; branch `claude/weather-camp-fatigue`; test `play:weather`):**
- **`src/Gameplay/Weather/WeatherEffects`** (switch `weather_effects`, default 0):
  - **mud** from the native weather grid: light after LightRain or snow, deep in HeavyRain, Storm or Blizzard.
    - It lingers: deep for a day, then light for half a day more; light alone for half a day; all halved in summer.
    - Campaign speed -10% / -20%, halved on a road, and halved again on forest or steppe ground (a postfix on
      `DefaultPartySpeedCalculatingModel.CalculateFinalSpeed`).
  - **fog:** dawn fog (sunrise -1 h .. +3 h) on 40% of spring and autumn mornings per 10 km region, and coastal fog
    any season (20%).
    - It's deterministic, so nothing is saved.
    - Spotting range x(1 - fog/2) (a postfix on `DefaultMapVisibilityModel.GetPartySpottingRange`, which War Sails
      wraps).
    - Thicker world fog near the player (the AtmosphereDirector, after the curves).
- **`WeatherDirector`** (switch `weather_live`, default 0): live rain and snow at the player from the campaign
  weather.
  - Heavy rain 0.6, storm 0.9, snow 0.5, blizzard 0.9, faded at 1/60 a second through `WorldWeather.Set`.
  - A change of kind passes through clear and lets the weather bit through once.
  - It needs spike S5 in game first (the weather object rebuild).
- **D5 taken as recommended:** mud -10/-20%, no battle effects beyond native.
- **Not yet:**
  - re-applying native battle stat effects on a live change;
  - the season switch during a rest (spike S4, `SeasonSwitch`);
  - snowed passes (needs the cols' face ids);
  - floods (W0);
  - the crop calendar (F3 tags).

**Goal (user):** mud slows armies, rivers flood, mountain passes close with snow, fog favours ambushes, fields change
with the seasons.

### Native systems to reuse
- **`GC\DefaultMapWeatherModel`** is the authority:
  - a grid of `Campaign.DefaultWeatherNodeDimension`² nodes (32² on the War Sails map, so a node is ~1.6 km of world);
  - one node is updated every 4 h / dim², with deterministic seeds (`UniqueGameId` + the period);
  - `WeatherEvent` {Clear, LightRain, HeavyRain, Snowy, Blizzard, Storm}, from the map's rain and snow masks and the
    season curves;
  - LightRain really means "it rained in the last 24 h": the ground is wet;
  - `GetWeatherEffectOnTerrainForPosition` → Wet for LightRain, HeavyRain, Snowy and Blizzard;
  - `GetAtmosphereModel(pos)` gives the sun from hour and season, fog (0.4 day / 0.5 night), `WinterTimeFactor`
    (winter only, peak 0.75), `DrynessFactor`, season, rain and snow density and the interpolated atmosphere name
    (semicloudy_<culture>, wet, semi_rainy, dense_rainy, semi_snowy, dense_snowy).
- **War Sails** (`NavalDLC.GameComponents.NavalDLCMapWeatherModel`, `NavalDLCStormModel`):
  - storms at sea: up to 6, living 10-21 days, radius 20-40 map units, Storm / ThunderStorm / Hurricane;
  - `GetWindForPosition` from the sea's wind map.
- **Campaign effects that exist:**
  - Snowy or Blizzard −12.5% party speed;
  - Wet weather removes 30% of the cavalry and spare-horse speed bonuses (the only "mud");
  - **Forest −20%, river and fording −30%, desert −10%, night −25%** (`DefaultPartySpeedCalculatingModel`);
  - spotting has no weather term on land.
- **Mission effects that exist:**
  - `SandboxApplyWeatherEffectsModel`, once: rain or snow → bow missile speed ×0.9; fog > 0 → missile range ×0.8;
  - `SandboxAgentStatCalculateModel`: rain → speed ×0.9; campaign Wet → mount speed −25%, dash ×0.75, missile speed
    −20%; `AiShooterError` up with rain and fog.
- **Seasons:**
  - `CampaignTime.GetSeasonOfYear` {Spring, Summer, Autumn, Winter};
  - the engine season selects terrain seasonal layers (`layer_is_used_mask_winter`), flora seasonal kinds and entity
    winter materials.
  - Natively, **season changes nothing in the economy.**
- **Engine** (NATIVE_FINDINGS):
  - live setters: `SetRainDensity`, `SetSnowDensity`, `SetFog`/`SetFogAdvanced`, `SetWinterTimeFactor`,
    `SetDrynessFactor`, `SetGlobalWindVelocity`;
  - **`SetRainDensity` can't start rain in a dry scene.** The rain or snow weather object is made only by
    RecreateWeather `0x1c3440`;
  - the live re-season path is inside SetSeason `0x1c2830` (terrain `0x3e49a0`, flora `0x3e8950`, and a parallel pass
    over every entity), but no managed call reaches it;
  - every set bumps the atmosphere version, which costs a ~270 ms environment-map re-render unless the version is
    restored (the day/night trick in `LivingWorld`).

### New
- **Live weather at the player (F4 `WeatherDirector`).**
  - Every few seconds, read `GetWeatherEventInPosition(MainParty.Position)` and `GetAtmosphereModel`.
  - Fade rain and snow density over ~60 s with version-restored sets.
  - When the scene has no weather object of the needed kind, call RecreateWeather `0x1c3440` once, as a direct native
    call (spike). The fallback is `SetAtmosphereWithName` at a natural pause (resets the atmosphere; one envmap
    hitch).
  - Fog: the model's density plus our fog events (below).
  - Wind: `SetGlobalWindVelocity` from `GetWindForPosition`, which War Sails' sails need anyway (Phase 3 note).
  - Lightning and thunder come with `Weather_rainy`. At node edges the world crosses weather over ~1.6 km, which looks
    natural.
- **Re-applying mission effects.** When the weather at the player changes, re-run the weather model's stat effects:
  `Agent.UpdateAgentProperties` for agents within 300 m, spread over frames. A mud factor is added (below).
- **Seasons.**
  - Between switches, drive `WinterTimeFactor` and `DrynessFactor` live from the model each campaign hour (snow cover
    creeps in; summer grass dries).
  - The engine season (terrain layers, flora kinds, winter materials) switches **during a rest** (camp or town wait)
    near the season's turn, through the SetSeason path (spike: a direct native call, measured).
  - The flora near tier (`FloraStream`) rebuilds with the new season, since its record build takes a season argument.
  - If the cost is seconds, the rest hides it. A save loaded in a new season opens in it anyway: the atmosphere is
    applied with the season at load.
- **Mud.**
  - Ground wetness per weather node: Wet now, or LightRain in the last 24 h; plus a slow dry-out (a node is "muddy"
    for 1-2 days after heavy rain; summer dries faster).
  - Campaign: a postfix on `CalculateFinalSpeed`: −10% light mud, −20% deep mud. Roads cut it (T1 paved immune, T2
    half; ROADS_DESIGN 7.1). Forest and steppe are less affected.
  - World: off-road agent speed ×0.85-0.9 in mud (`SetMaximumSpeedLimit` or a stat-model postfix), puddle and hoof
    decals (`decal_puddle_a`, `muddy_hoofprint_decal`) near the player on roads, and the `wet` atmosphere. Horses
    slip less on roads.
- **Fog for ambushes.**
  - Fog events: valleys and river faces at dawn in spring and autumn, coasts any season (RealisticWeather's event-list
    model), 2-5 campaign hours each.
  - Effects:
    - spotting range ×0.5 in fog (a postfix on `DefaultMapVisibilityModel.GetPartySpottingRange`);
    - road ambush sites (ROADS_DESIGN 7.3) trigger at 2× radius;
    - in the world, `SetFog` density near the player, and missile range ×0.8 (native).
- **Snowed-in passes.**
  - The pass list is ROADS_DESIGN's T5 cols and WILDERNESS `passes.tsv` (12 road summits).
  - When a pass's node is Snowy or Blizzard in winter, or has had snow for 2+ days:
    - campaign speed on the pass segment −60% (soft) or closed (hard: the road router gives it infinite cost and the
      native path sees a speed of ~0; D5);
    - world: deep-snow speed cap ×0.5 on the col, blizzard fog, a snow drift prop line.
  - Campaign Mountain faces are already walls to parties, so the hard close only matters for passes on Plain or Forest
    faces.
- **Floods (needs W0).**
  - Spring rains raise W0's river water meshes by 0.5-1.5 m for a few days.
  - Ford navmesh faces are disabled (`SetAbilityOfFacesWithId` on their face id: one call, 20-40 ms, off-screen).
  - The campaign treats fording faces as impassable (a postfix on the party navigation model's fording check, which
    re-paths parties).
  - Bridges become the only crossings: the payoff of W1 R4.
- **Fields change with the seasons.**
  - The terrain and flora follow the engine season.
  - Crop props in village scenes (`plant_cabbage`, wheat and straw pieces, `bd_straw_*`, `bd_hay_cart_*`) are hidden
    or shown by a per-village crop calendar:
    - spring: bare and sown;
    - summer: grown;
    - late summer: harvest, with haystacks and workers on `sp_npc_farmer_scythe_using`;
    - autumn: stubble and ploughing;
    - winter: bare.
  - Tagged by the builder (the F3 rebuild).

### World side
- Builder:
  - tags crop, straw and hay props per village (calendar classes) and pass cols with their face ids;
  - with W0: ford face ids and flood levels per river reach.
- No new art.
- The terrain's winter layer variants come with the copied layer XML (NATIVE_GROUND_DESIGN). They add no weight
  slices (the D3D11 2,048-slice weight-array cap is untouched).

### Gameplay side
`src/Gameplay/Weather/`:
- `WeatherDirector` (F4);
- `SeasonSwitch`;
- `MudModel` (speed postfix, agent factor);
- `FogEvents` (a `CampaignBehavior` with `SyncData` for active events);
- `PassSnow`;
- `FieldCalendar`;
- later `Floods`.

Test: `play:weather`:
- force LightRain → HeavyRain → Clear at the player: rain starts with no envmap hitch over 100 ms, and fades;
- mud speed on and off road;
- a fog event halves spotting;
- the season switches during a rest (time measured), with the near flora rebuilt.

### Performance and memory
- Rain and snow particles follow the camera (native).
- Each set is version-restored, so there is no 270 ms hitch. An occasional envmap refresh happens at dawn, dusk or a
  pause.
- Re-seasoning: **unknown cost** (terrain plus flora plus every entity). It must be measured before it is committed to;
  hide it in a rest.
- Winter textures: a season's layer and material set may load when switched; estimate +0.1-0.3 GB while in winter,
  freed after (measure).
- Mud decals: ≤ 200 near the player.
- Model postfixes: microseconds.

### Dependencies and effort
- **Dependencies:**
  - W1 for road-aware mud and passes;
  - W0 for floods (and the river look);
  - Phase 3 for sea wind and storms (already War Sails data);
  - 3d to show weather on the map (optional).
- **Effort, 13 days (+3 for floods):**
  - live weather incl. the RecreateWeather spike: 3;
  - seasons incl. the SetSeason spike: 3;
  - mud, fog and stat re-apply: 3;
  - passes: 1.5;
  - field calendar: 1.5;
  - test: 1;
  - floods after W0: 3.

### Risks
- Two native calls with no managed caller (RecreateWeather, SetSeason) on a live, streaming scene: crash risk.
  Verify each lever in-game before building on it (as the memory note asks).
- If re-seasoning takes tens of seconds on the whole map, seasons stay at the load-time season until the next load,
  and only winter factor and dryness move live. That is still a visible winter.
- Mud makes every land party slower in wet seasons. Days stay native, so campaigns slow down in rainy months. That's
  intended, but watch army behaviour.

### Decisions
- **D5:** strength of weather.
  - Mud −10/−20%, or stronger?
  - Passes: hard-closed or slowed?
  - Floods: block fords for days, or just raise the water?
  - Should snow and fog affect battles beyond native (archer accuracy, horse speed)?

---

## 4. Wildlife and hunting

**Goal (user):** deer, boar and hares; wolves at night near remote camps; steppe herds.

**History.** Wolves were a real threat to livestock, worst in hard winters, and were fought with organised drives and
bounties ([wolf hunting in medieval Portugal](https://riull.ull.es/xmlui/handle/915/32749)). Royal forests reserved
game for lords (WILDERNESS 2.2).

### Native systems to reuse
- **Animals as agents:** `Mission.SpawnMonster(ItemRosterElement, harness, pos, dir)`, as `MissionHelper.SpawnSheeps`
  / `SpawnCows` / `SpawnHogs` / `SpawnGeese` / `SpawnChicken` / `SpawnHorses` do (`SB\Sandbox\SandBoxHelpers.cs`).
  - `MB\Objects\AnimalSpawnSettings` has one field, `DisableWandering`.
  - `CheckAndSetAnimalAgentFlags` clears the wander flag (bit 0x20000).
  - There is no herd or wild-animal AI.
- **Monsters with action sets** (`Native\ModuleData\monsters.xml`, `action_sets.xml`):
  - horse and horse_2, camel, mule, cow (`as_cow`), sheep (`as_sheep`), hog (`as_hog`, sound class "boar"), goose,
    chicken;
  - **unused but present:** `as_dog` (`dog_skeleton`), `as_cat`, and a quadruped set **`hare`** (`hare_skeleton`).
    No monster uses them; the `dog` and `cat` items point at the hog monster, and the `hare` item is commented out.
- **Birds:** the `Bird` script (`crow`, `crow_flying`, `hawk`, `seagull_flying`), the `flow_birds_a` flock,
  `flow_flies`, `flow_fish_a`; sounds `birds_forest/taiga/arid/coastal/lake`, `crickets_warm`.
- **The CoverAnimal pattern:** `StealthPatrolPointMissionLogic` walks `cover_cow` animals along patrol points with
  `CoverAnimalAgentComponent`.
- **Campaign:** no animals. Livestock items (sheep, cow, hog…) are food (`ItemRoster.TotalFood`, slaughtered when food
  runs short).
- **Not in the base game:** deer, stag, boar, wolf, fox, bear, goat, ox, donkey, duck, and any wolf, howl or owl sound.

### The asset question (decision D3)
ArtemsHunts (installed) defines boar, deer, wolf, bears, hyena and lion with skeletons, quadruped action sets, attack
actions and sounds (section 0.4). Options:
- **(a) Native tier only.** Crows and flocks, domestic herds out in the country, dogs and hares through new monster
  definitions on the native `as_dog` / `hare` sets (check that their animations are complete), and steppe horse,
  camel and sheep herds. No deer, boar or wolves.
- **(b) ArtemsHunts as an optional dependency.** When it's present, our code spawns its monsters. It needs the
  author's permission to depend on or redistribute, and ArtemCore. The fallback without it is (a).
- **(c) Commission our own** deer, boar and wolf (skeleton, ~20 animations each, meshes). This is weeks of art, or a
  licensed asset pack.

### New
- **`Wildlife` streaming (F5).**
  - 256 m cells within ~600 m of the player get a population by terrain:
    - forest: deer, boar, hares, crows;
    - plain and steppe: hares, herds (horses on Khuzait steppe, sheep and cows near villages with herders);
    - desert: camels;
    - mountain: goats (none native; skip);
    - coast: seagulls.
  - Density follows the season (fewer in winter, young in spring) and a per-cell hunting-pressure map (`SyncData`,
    decays over weeks).
  - Spawn out of view onto navmesh only (an off-navmesh spawn costs a whole-world search, ~26 s).
  - Cap 30-40 animal agents.
- **AI** (from ArtemsHunts' pattern; works on native monsters too):
  - `AnimalAgentComponent.OnTick`: graze (idle actions), wander 15-40 m (`SetScriptedPosition`,
    `SetMaximumSpeedLimit(2)`);
  - **flee** when a human is within sight and range (30-60 m by species; less for a crouched walker downwind);
  - herds move as one;
  - when hit, they run (`RunsAwayWhenHit`).
- **Hunting.** Bows and javelins kill animals (they are agents). On death, walk up and "Butcher" (`InteractionHub`,
  a short action):
  - `meat` and `hides` into `MainParty.ItemRoster` (native items), scaled by Scouting;
  - XP to Scouting and Bow;
  - royal forests (WILDERNESS hunting lodges) make poaching a crime near them (D11).
- **Wolves** (with D3 (b) or (c)).
  - At night, in winter, near remote camps (feature 6), more than 1.5 km from a settlement, a pack of 3-8 circles at
    40-80 m.
  - Sentries see eyes or shapes; fires and torches keep wolves at bay (ArtemsHunts' torch-scare rule).
  - They take an untended horse or livestock (a campaign loss: one mount or animal from the roster), and fight if
    attacked (`RegisterBlow` attacks, as ArtemsHunts).
  - Sounds: howls are missing natively (D3).
- **Steppe herds.** Khuzait herders' camps (WILDERNESS shielings) with 20-60 horses (native `sp_horse_steppe_charger`
  items, unmountable) and a rider or two. Herds drift by day and gather at night.

### World side
- No builder change for the native tier.
- (b) or (c) adds a module asset package; (c) adds custom art.

### Gameplay side
`src/Gameplay/Wildlife/`:
- `Wildlife` (cells, budget);
- `AnimalAgentComponent`;
- `Hunting` (butcher, loot, crime);
- `WolfPacks`;
- `Herds`.

Test: `play:wildlife`:
- a ride through forest and steppe spawns animals, none in view, none off the navmesh;
- they flee the player;
- an arrow kill gives meat and hides;
- a night camp draws wolves (if present) that a fire keeps off.

### Performance and memory
- 30-40 animal agents at ~0.4 MB is ~15 MB.
- Scripted ticks: ~0.1-0.3 ms.
- They count against the walker cap (keep 50 of the 1,500 for animals).
- Birds: entity scripts, negligible.
- (b) or (c): 100-200 MB of animal meshes and skeletons resident while species are near (ArtemsHunts' tpac is 184 MB
  on disk).

### Dependencies and effort
- **Dependencies:**
  - 3c (walker cap and pop rules);
  - feature 6 (camps, for wolves);
  - Wilderness A (forests, lodges, shielings);
  - W1 (keep animals off roads);
  - D3 for the species.
- **Effort, 4 days native tier:**
  - cells and AI: 2;
  - birds and herds: 1;
  - dogs and hares monsters: 1.
- **+5 days wild species:**
  - integration and wolves: 3;
  - hunting and loot: 1;
  - test: 1.

### Risks
- **Assets are the blocker.** Without (b) or (c) the user's three named species (deer, boar, wolves) don't exist.
- Unused native sets (`hare`, `as_dog`) may lack locomotion clips; check before promising hares.
- Hunting as free food can undercut the food economy; cap the yield per cell (the pressure map).

### Decisions
- **D3:** the animal assets: (a), (b) or (c).
- **D11:** hunting. How much food it can give; forest law (poaching as a crime); do wolves attack men or only horses
  and livestock?

**Status (2026-10-17, branch `claude/wildlife-baggage`): the native tier is written and compiled, not yet run.**
Code in `Gameplay/Wildlife`; `battle_settings.txt` `wildlife=1` (default 0), `wildlife_max` (30); test `play:wildlife`.
- **D3 taken: (a) native tier.** The mod targets vanilla + War Sails, and (b) needs another author's permission.
  - Shown: village herds by the village's produce (sheep, cows, hogs, plus geese and hens by the houses), horse herds
    on the steppe, camels in the desert, bird flocks over forest.
  - **No deer, boar or wolves** (no native assets).
  - **Hares and dogs:** the native `hare` and `as_dog` action sets are complete (walk, run, sprint, idles), but a
    monster definition needs their skeletons' bone names. `play:wildlife` writes them to `hare_skeleton_bones.txt` for
    the next step.
- **D11 taken:**
  - Food: 1-3 meat a carcass (more with Scouting), halved in a cell hunted hard. A cell's pressure decays by a tenth a
    day, and a hunted-out cell shows nothing.
  - A village's beasts belong to its herders: killing one is theft, with crime +3 in the village's realm and -1
    relation with its notables.
  - Royal forests and poaching wait for the hunting lodges.
  - Wolves don't exist under (a).

**Status (2026-10-24, G3, branch `claude/g3-wildlife-hunting-f7f3bd`): hunting the Kingdom Come way, built and ON by
default (`wildlife`, `wildlife_wolves`, `wildlife_poaching`); compile-checked and read against the native agent, blow
and monster code, not run in game (the user's no-testing change, 21:25: one playtest at the end). The native tier
passed `play:wildlife` on build 40 (run 20261024_205327); `play:hunting` is written for later.**
D3 moved to (c), our own species (user, 2026-10-22: new assets allowed), with native stand-ins until the import.
- **Species:** hares (the native hare mesh and set, a new `cwe_hare` monster), deer, boar and wolves (ours:
  `tools/assets/animals`, waiting for the editor import; until then a slim brown horse, the native hog and the native
  dog on a new `cwe_dog` monster on `as_dog`), steppe horse herds (a horse that can't be ridden off), camels, village
  beasts with a herder by day (sheep stay WorkLife's flock), birds and seagulls.
- **Streaming:** 256 m cells within 600 m, nearest first, three plans a second, one animal a frame, out of view and at
  least 200 m off (hares 120 m), on the navmesh; season and hour set the density (dawn and dusk for deer and boar);
  cap `wildlife_max` 36 with 8 kept for a pack at night.
- **Senses and AI:** sight on a clear line (crouching halves it, standing still 0.6, night 0.45) and hearing by noise
  (gallop 1.3, run 1, walk 0.5, crouched walk 0.25); an alert moment, then the herd flees together; hares zigzag;
  wounded animals run slower as they weaken; a hurt boar charges; village beasts only shy at the player and their men.
- **Hunting:** [F] at the body, a 2-5 s butchering (Scouting shortens it), meat and hides by species, Scouting XP
  and Bow, Crossbow or Throwing XP for the missile. Village beasts: theft (D11 default kept).
- **Forest law (D11):** a royal forest within 2.5 km of a ruler's town, a lord's chase within 1.5 km of any other
  lord's town or castle, on campaign forest terrain. Deer and boar there are poached when seen (70 m of the kill,
  45 m of the butchering, the gamekeeper twice as far): crime +12 (+20 royal), -3 (-5) with the lord, a sighting for
  Society, and LawLogic's arrest when the gamekeeper or a guard saw it. A gamekeeper walks a lord's forest by day.
- **Wolves:** at night in the wild (1.5 km from forts, 600 m from villages), more to a pitched camp and in winter;
  they circle, fire (the camp, 45 m) or a raised torch (22 m) holds them off until they give up; without it they go
  in and bite; three hits or two dead and they run; dawn sends them off. Animals never take the player below 10 hp
  (the pack makes off with some meat instead).
- **Stage D (2026-10-24, G3; on, compile-checked, not run):** dogs (`alive_dogs`: village dogs that meet strangers,
  shepherds' and herders' dogs, hunting hounds; wild game fears them), hunting contracts (`jobs_hunting`: a village
  headman's wolves, boar cull or feast meat, as native issues), AI hunters (`alive_hunters`: a lord's hunt in his
  forest, village hunters elsewhere: hounds drive, a hunter takes the shot, they break up the carcass), and joining
  them (`ask_hunt`: "[F] Ask to join the hunt" for a share, leave to hunt the lord's forest and his good opinion;
  "May I ride with your patrol a while?" in a patrol's talk for its sightings on the map).
- **Frame cost:** not measured yet (`play:hunting` reports WildlifeLogic.TickMsMean; Perf "WildlifeLogic"). By design:
  three cell plans a second, one spawn a frame, at most four herds think a frame (each one proximity query and at
  most two line-of-sight rays); no new animals while the player fights.

---

## 5. Market days and festivals

**Goal (user):** harvest fairs, holy days, tournaments with crowds.

**History.** Weekly markets were licensed by charter. Seasonal fairs (the Champagne cycle: six a year, 2-7 weeks each)
drew merchants, entertainers and tournaments ([Champagne fairs](https://en.wikipedia.org/wiki/Champagne_fairs)).

### Native systems to reuse
- **Tournaments:**
  - `TournamentCampaignBehavior.ConsiderStartOrEndTournament` (daily, 15-day cooldown);
  - `DefaultTournamentModel.GetTournamentStartChance` is non-zero only when `hash(town) % 3 == GetWeekOfSeason`, so
    **each town already has a tournament week each season**: a ready-made festival calendar;
  - end chance from day 10, removed after 15 days;
  - `Town.HasTournament`; events `TournamentStarted` / `Finished`;
  - Phase 4 runs the tournament in the arena pocket.
- **Crowds:**
  - arena crowds are **static meshes** (`crowd_man_a-c`, `crowd_woman_a-c`, ~3,200 in the 6 arena scenes, already in
    the pocket);
  - cheering comes from fighters (`AgentVisuals` actions `act_cheering_low_*`, `act_arena_spectator`);
  - sounds `arena/cheer_small|medium|big`, `marketplace`, `distant_bells`.
- **Festival hooks:**
  - `DefaultBuildingTypes.SettlementDailyFestivalAndGames`: the town's daily project "Festival and Games" (+3 loyalty a
    day);
  - `IncidentsCampaignBehaviour`: `incident_fertility_festival` (Empire villages), `incident_successful_harvest`
    (summer and autumn, with a "Feast!" option).
- **Market:**
  - `TownMarketData` (supply, demand, prices; no days);
  - merchants spawn by day (feature 1);
  - spots: `sp_npc_examine_stall` 1,470, `sp_customer` 710, `sp_npc_seller_buyer` 471,
    `sp_npc_dancing_with_audience` 580, musicians 226 (`MusicianGroup`, `settlement_tracks.xml`).
- **Villager traffic:** `VillagerCampaignBehavior` sends villager parties to town (hourly 15% when the warehouse is
  full).
- **Not native:** market days, holy days, religion, feasts.

### Native assets
- Stalls: `merchant_stand_market/_pottery/_weapon/_mix/_armor`, awnings (`awning_*`, `arab_awning_*`,
  `empire_street_tent_01-06`, `battania_street_tent_a`, `aserai_street_tent_a`), goods (`shop_prop_merchant*`,
  `market_*`).
- Decoration: `jousting_banner_0/1`, `flag_stand_*`, `animated_flag_a`, `banner_<culture>_village`, `gonfalon_banner`.
- Music: instrument meshes (`musical_instrument_*`).
- Feast: tables `bd_table_*`, `foods_*`, `kitchen_plate_steak`.
- Missing: dedicated feast or festival sets (kitbash), and religious props (only `empire_house_shrine_a`; WILDERNESS
  4.2).

### New
- **Market day (`MarketDays`).**
  - Each town has a weekday (`hash(id) % 7` against `GetDayOfWeek`).
  - From dawn to noon:
    - extra stalls on the square (stall slots from the builder);
    - crowd ×1.5-2 on market spots;
    - villager parties steered to arrive that morning (a postfix on the villager hourly chance for the bound town);
    - livestock pens at the gate.
  - Prices: optional small supply bonus that day (D9).
- **Fairs (`Fairs`).**
  - When a tournament starts, a fair runs on the town's campground (Wilderness phase C "fair"): tents, stalls, banners,
    musicians, dancers and a crowd. The town is decorated (banners on the gate and square).
  - Harvest fairs: one per culture region in late summer or autumn, at its largest town, 3-5 days; the
    `incident_successful_harvest` feast fires there.
  - The tournament itself is Phase 4's pocket. Crowd agents at the arena entrance give the noise of a crowd outside;
    inside, the static crowd plus cheer sounds by match state.
- **Holy days (`HolyDays`)** (D9: invented per culture, lightweight). One per season per culture:
  - bells (`distant_bells`);
  - a procession along a path through the town (walkers following spots);
  - shops shut in the morning;
  - a feast at the lord's hall pocket;
  - crowds at shrines.
  - Natively a town's "Festival and Games" project shows the same decoration every day it runs.

### World side
- Builder: per-town stall slots on the market square (free floor near `sp_merchant` / `sp_npc_examine_stall` spots)
  and gate pen slots, in the F3 rebuild.
- Campgrounds come from Wilderness A/C.

### Gameplay side
`src/Gameplay/Festivals/`: `MarketDays`, `Fairs`, `HolyDays`. They plug into `RoutineDirector`'s curves and
Wilderness C's `CampDirector`.

Test: `play:festival`: a forced market day fills the square; a forced tournament pitches the fair and decorates the
town; crowd counts stay in budget.

### Performance and memory
- +50-150 agents in the festive town (+20-60 MB, ~1-2 ms AI) while the player is there; 0 elsewhere.
- +200-400 stall and decoration entities, streamed.
- A fair at the campground counts against the Wilderness dynamic-camp budget (~300 entities).

### Dependencies and effort
- **Dependencies:**
  - feature 1 (routines, F3);
  - Phase 4 tournaments in the arena pocket;
  - Wilderness A/C campgrounds;
  - 3d to mark fairs and market days on the map.
- **Effort, 7 days:**
  - market days: 2;
  - fairs (with Phase 4 and Wilderness C): 2.5;
  - holy days: 1.5;
  - test: 1.

### Risks
- Invented holy days need lore care (Calradia has no defined religion system).
- Steering villager parties changes trade timing slightly.

### Decisions
- **D9:** market days and holy days.
  - Market days: purely visual, or a small price or supply bonus?
  - Holy days: invent per-culture feasts, or keep to tournaments, harvests and the "Festival and Games" project?

---

## 6. Making camp at night

**Built 2026-10-17 (code only, not yet run; test `play:camp`). `src/Gameplay/Camp/PlayerCamp`, switch `camp_pitch`
(default 0).** While CampRest's camp menu runs, the camp is laid out around the player:
- tents of the leader's culture: 1 per 8 men, at most 30, on a ring 10-24 m out, on slopes under 12 degrees;
- a fire per 25 men, with a cooking pot at the first;
- bedrolls around the fires;
- the men walk to the fires;
- sentries (one per 20, at least 2) on a 30 m perimeter, facing out.

Props go in and out at 25 a frame, and the camp is packed when the rest ends (dawn, a threat, Break camp).

**D10 taken:** pitching is instant behind the wait, tents go anywhere the slope allows (grass may show through), and
sentries have no special rule. Nords have no native tents, so they get a bivouac.

**Not yet:**
- sitting and sleeping animations;
- torches;
- AI camps (Wilderness C).

**Goal (user):** tents, fires and sentries; resting is the time skip.

### Native systems to reuse
- **Ours:**
  - `Gameplay/Pacing/CampRest`: H in the field opens `cwe_camp` (a native wait menu, a day in 20 s), "Rest until
    dawn" (ends at 06:00) or "Break camp";
  - no camp with a hostile within 400 m, and one coming near wakes it;
  - `RealTimePacing` makes waits the only skip.
- **Native:**
  - no camp state for any party (WILDERNESS 5: no party stops for the night);
  - healing is +10 / +8 a day only in a fortification; stationary perks (TriageTent, BushDoctor near a village) apply
    when not moving;
  - the besieger camp on the map is `map_icon_siege_camp_tent`.
- **Wilderness phase C** designs `CampDirector`: tents for armies, lords, caravans and refugees on campgrounds, plus a
  bivouac anywhere (fires and bedrolls, no tents).

### Native assets
- Tents by culture: `tent_vlandia_a/b/c`, `tent_aserai_a-d`, `khuzait_tent_a/b`, `tents_pict_a-e`,
  `village_tent_c/d/e`, `sturgia_village_tent_b`; Nord only cargo tents.
- Fire: `burning_campfire(_big)`, `fire_stones_<culture>`.
- Bedding: `bed_ground_b-e`, `bed_convolute_a-i`, `mat_fur_b`.
- Cooking: `cooking_pot`, `bd_roasting_spit_a/b`, `foods_cauldron_stew`.
- Camp gear: `weapon_rack_<culture>_a`, `spear_rack`, `flag_stand_*`; stakes `sturgia_arena_stakes_a`; fences for
  horse lines.
- Spots and animations: `sp_sit_on_the_ground` (832 in the world).

### New
- **The player's camp (`PlayerCamp`)** on H in the field:
  1. **Pitch.** The camp is laid out around the player:
     - 1 tent per ~8 men (culture of the party's leader), capped at 30;
     - 1 fire per ~25 men;
     - a banner at the centre;
     - a horse line;
     - bedrolls for the rest.

     The men (3c's real-size column) walk to their slots, and props appear out of view or "unpacked" by the men nearby,
     ≤ 50 entities a frame. Real-time cost ~30-60 s; the wait menu opens when pitched, or at once if the player chooses
     (D10).
  2. **Rest.** The native wait runs (a day in 20 s).
     - Men sit by fires (`sp_sit_on_the_ground`-style actions), sleep in or beside tents, and the cooks stand at the
       pots.
     - Sentries (1 per 20 men, at least 2) stand at the perimeter facing out, with torches at night (feature 8).
     - Fires burn (F2).
  3. **Threat.** A hostile party within 400 m (`CampRest`) wakes the camp:
     - sentries call out;
     - men stand and take arms, in formation (OpenWorldBattles adopts them);
     - the wait ends.
  4. **Strike.** Break camp or dawn: men pack (props out over frames), then form the column.
- **AI camps** are Wilderness C's `CampDirector` with the same pitch code: one module, two callers. Holding lords and
  gathering armies camp; with decision D7 (feature 7) lords also halt at night.
- **Grass through tents.** The engine can't clear grass at runtime. On a campground it's pre-painted. Elsewhere the
  camp uses bivouac props on grass and tents only where the near flora is sparse: sample the flora tier, else fall
  back to bivouac (D10).

### World side
Campgrounds (Wilderness A/C) only. No new assets.

### Gameplay side
`src/Gameplay/Camp/`: `CampLayout` (shared with `CampDirector`), `PlayerCamp`, `Sentries`.

Test: `play:camp`:
- camp with 100 men: pitch time, entities spread over frames;
- men at slots, on navmesh;
- a forced hostile wakes the camp and the men form up;
- strike leaves nothing behind.

### Performance and memory
- 50-300 entities (+1-5 MB).
- 4-10 fires with point lights (counted in F2's cap).
- The men exist anyway (3c); sitting or idle agents cost less AI than walkers.
- Pitch and strike spread over frames, no navmesh change (bivouac slots are on the ground navmesh; agents avoid tents
  via their collision only, so tents go where agents don't need to path).

### Dependencies and effort
- **Dependencies:**
  - 3c (the men);
  - Wilderness C (shared layout, campgrounds);
  - F2 (fires);
  - feature 7 (rest restores fatigue);
  - feature 8 (torches);
  - feature 9 (wagons parked in camp).
- **Effort, 5 days:**
  - layout: 1.5;
  - pitch and strike flow: 1.5;
  - sentries and waking: 1;
  - test: 1.

### Risks
- Tents on uneven ground float or sink: align to the terrain normal and limit to slopes under 12° (WILDERNESS 3.3
  rule).
- Agents walking through tent meshes: keep paths between slots clear.

### Decisions
- **D10:** the camp.
  - Does pitching take real time (30-60 s) or is it instant?
  - Tents anywhere (grass may show through) or a bivouac off campgrounds?
  - Do sentries fight automatically?

---

## 7. Fatigue for men and horses; rest, water, fodder, foraging

**Built 2026-10-17 (code only, not yet run; test `play:survival`). `src/Gameplay/Survival`, switch `fatigue` (default
0). D7 taken as recommended:** the player's party only, no horses lost (they lose condition instead), fodder is native
grain.
- **March fatigue (0-100), saved:** a campaign hour of march adds 100/14. It's x1.5 in the dark, x1.3 in mud and x1.5
  without water.
  - Rest clears 12.5 an hour (camp, a wait or a settlement); standing in the field clears 4 an hour.
  - Speed up to -25% and morale up to -10, as named lines in the native tooltips.
- **Water:** drunk in any settlement, or when camping within 1 km of one. After 12 h without, the men are thirsty.
- **Fodder:** grazing in spring and summer (not in desert). Otherwise 1 grain a day per 6 mounts, counting riders and
  the herd. Each day short costs -5% speed, up to 3 days.
- **Foraging:** a camp menu option. Every 4 camp hours brings food scaled by terrain, season and the Foragers perk, at
  +3 fatigue.
- **`HorseWind`:** galloping over 8 m/s blows the player's horse in about a minute. It's then held to 5.5 m/s until it
  has its wind back.

**Not yet:**
- tired agents in battle;
- wells and troughs as water sources (W0);
- the baggage train's fodder (feature 9).

**History.**
- A warhorse on Edward I's 1298 Scottish campaign needed about half a bushel of oats a day, with hay or grazing for
  the rest. Horses were scythed fodder at night, and winter campaigns starved them
  ([medievalists.net](https://www.medievalists.net/2024/12/how-medieval-armies-cared-for-their-warhorses/),
  [De Re Militari](https://deremilitari.org/?p=1266)).
- Armies marched ~10-20 miles a day, much less when foraging or in mud
  ([ACOUP](https://acoup.blog/2019/10/06/new-acquisitions-how-fast-do-armies-move/)).

### Native systems to reuse
- **Nothing native for fatigue.** There is no party fatigue, agent stamina or horse stamina ("stamina" is only a perk
  name and crafting). The closest is the **Disorganized** state (`GC\DefaultPartyImpairmentModel`,
  `DisorganizedStateCampaignBehavior`: 6 h, −40% speed).
- **Food** (`GC\DefaultMobilePartyFoodConsumptionModel`):
  - −(members + prisoners/2)/20 a day;
  - **the Forager perk** −10% in forest or steppe: the only foraging;
  - livestock is food and is slaughtered when food runs out (`FoodConsumptionBehavior.SlaughterLivestock`).
- **Morale** (`GC\DefaultPartyMoraleModel`): food variety, starvation −30, no wage −20; no rest term.
- **Healing** (`GC\DefaultPartyHealingModel`): base 5 / 11 a day, +10 / +8 in a fortification, stationary and moving
  perks.
- **Horses:** items weigh 0, eat nothing, and add 20 capacity each; spare horses speed up footmen; the herd penalty
  applies when the herd exceeds the men.
- **Villages:** `VillageStates.ForcedForSupplies` (the native hostile "take supplies" action); buying in the village
  market.
- **Agent stats** (`SandboxAgentStatCalculateModel`): speed and weapon properties per agent, recalculated on
  `UpdateAgentProperties`.

### New
- **Party fatigue 0-100** (`MarchFatigue`, a campaign behaviour with `SyncData`).
  - **Rises** with hours on the move: faster at night, in mud or snow, uphill (pass segments), and with forced march.
  - **Falls** while resting: camp or town wait, ~8 h to clear; slower in a bivouac without tents in winter.
  - **Effects:**
    - campaign speed −0..−25% (a `CalculateFinalSpeed` postfix);
    - morale −0..−10 (a `PartyMoraleModel` postfix);
    - in battle, agents of a tired party start with lower max speed and slower attacks (an agent stat postfix keyed on
      the agent's party origin).
  - **Who:** the player's party (D7). For AI parties too, only together with AI halts at night (Wilderness C's lord's
    halt, extended to "lords camp at night"). Otherwise AI parties would just get slower with no way to recover.
- **Horse exertion (`HorseWind`)**, player and companions.
  - The player's mount accumulates exertion while galloping (speed > 8 m/s) and recovers at a walk or rest.
  - Past a threshold the horse is "blown": `SetMaximumSpeedLimit` on the mount to a canter until recovered.
  - Ridden hard all day, the horse goes lame (a campaign effect: a hit to the mount item's condition, or a lost
    horse; D7).
  - This answers Phase 1's open question "the player's own pace" physically: you can outride an army in a sprint, not
    all day.
- **Water.**
  - Horses and men need water every ~half day. Sources: wells (`bd_waterwell_a/b`, `arabian_waterwell_a`), troughs
    (`bd_trough_a`), settlements, rivers and lakes (W0), the sea for nothing.
  - Watering is an interaction at a source, or automatic when camping within 300 m of one.
  - Without water: fatigue rises faster and horses tire sooner.
  - The Aserai desert makes this real: route by wells (WILDERNESS caravanserais).
- **Fodder.**
  - Mounts graze free in spring and summer on plain and steppe.
  - In autumn and winter, and in desert, they need fodder: native `grain` at 1 per ~6 horses a day (balance; D7).
  - Without fodder, mounts lose condition: speed bonuses lost, then horses lost.
  - Carried by the baggage train (feature 9).
- **Foraging.**
  - An order while camped or marching through countryside: a share of the men leave the column for a while and come
    back with food scaled by terrain, season and the Forager perk, at a fatigue cost.
  - Near a friendly village it's buying (the native village market).
  - Near a hostile one it's the native `ForcedForSupplies` action, with its relation and crime effects.
  - Hunting (feature 4) adds meat.

### World side
- Wells and troughs are already settlement props.
- Field wells come with Wilderness A and the roads design's ~60 wells.
- Water sources need W0.

### Gameplay side
`src/Gameplay/Survival/`: `MarchFatigue`, `HorseWind`, `Watering`, `Fodder`, `Foraging`, plus a HUD line in the party
tooltip and the map bar.

Test: `play:survival`:
- a forced 12 h march raises fatigue and lowers speed;
- a camp night clears it;
- a gallop blows the horse, then it recovers;
- winter without grain costs horses;
- foraging adds food.

### Performance and memory
Negligible: campaign numbers and occasional stat refreshes.

### Dependencies and effort
- **Dependencies:**
  - feature 6 (rest);
  - feature 9 (carried fodder);
  - feature 4 (hunting);
  - W0 (water sources);
  - W1 (roads ease fatigue);
  - Wilderness C (AI halts, if AI fatigue).
- **Effort, 7 days:**
  - fatigue and its models: 2;
  - horse wind: 1.5;
  - water and fodder: 1.5;
  - foraging: 1;
  - test: 1.

### Risks
- Balance. Native AI knows nothing of fatigue, water or fodder, so applying them only to the player is a handicap.
  Applying them to AI changes the campaign. Start player-only.
- Too much micromanagement for a real-time world. Defaults should mostly take care of themselves: camp at night and
  you're fine.

### Decisions
- **D7:** survival depth.
  - Player only, or AI parties too (then AI halts)?
  - Can horses be lost to exhaustion and starvation?
  - Fodder as native grain, or a new hay item?
- **User, 2026-11-02:** "I also want people to be able to die of hunger and thirst". With option B (parties halt at night,
  `ARMY_MOVEMENT.md`), the coordinator's reading of D7:
  - **Everyone:** the player's party, AI parties (who must then seek water and food themselves), garrisons under siege,
    and villages and towns in famine (hearths and prosperity fall, not only morale).
  - **Thirst kills first:** about 3 days without water, less in heat or on the march (the Aserai desert about 1).
  - **Hunger kills slowly:** weakness and lost speed from about a week, deaths from about the third week. Wounded and
    prisoners go first, as they did.
  - **Horses** can die of thirst and hunger too.
  - **The player's hero** dies only if the campaign's own death option allows it; otherwise he collapses and is found.
  - Native today: starvation is only morale -30 and desertion, and a starving garrison's regulars are wounded, never killed.
  - Built with Stage 2 item 1 (AI parties have to learn it), not before.

---

## 8. Night travel

**Goal (user):** real darkness, torches, getting lost, more ambushes.

### Native systems to reuse
- **Campaign at night (22:00-02:00):**
  - speed −25% (NightRunner +5%);
  - spotting range 12 → 6 (NightRunner +30% at night);
  - **looters and bandits spawn only at night** (`BanditSpawnCampaignBehavior.HourlyTickClan`);
  - hideout sneak-ins and night raids (`DefaultHideoutModel`);
  - tracks harder to read (`DefaultMapTrackModel`, ×10 at night).
- **Mission at night:**
  - `AiShooterError` +0.1, mounts ×0.9;
  - stealth perception is light-based (`AlarmedBehaviorGroup.GetVisualFactor`: ambient 0.7 / 0.2, sun or moon 1 /
    0.15).
- **Ours:** day and night follow the clock through the map's curves (`MBMapScene.LoadAtmosphereData` +
  `SetFrameForAtmosphere`, version restored), `day_night=1`.
- **Torches:**
  - the native `torch` item (off hand, `HasToBeHeldUp`);
  - `MissionAgentHandler` gives torches at `torch` spots at night;
  - RaiseYourTorch's bone-attached particle and light (section 0.4).
- **Lights:** F2.

### New
- **Real darkness.** The "campaign_map" curves are tuned for a camera hundreds of metres up, and night may read too
  bright on the ground.
  - Patch `LoadAtmosphereData`'s hard-coded name (the 7-byte `lea` in battle_deadlock_notes) to load our own
    interpolated atmosphere, `cwe_open_world.xml`: the map's curves with darker night ambient, sky and exposure.
  - **Moon phase:** night sky brightness and ambient follow a cycle (7 days, the campaign week; or 28 days). A full
    moon is walkable, a new moon is pitch dark.
  - Envmap and IBL refresh at dusk and dawn, at a natural pause where possible, so reflections aren't stuck at day.
- **Torches.**
  - The player lights a torch with a key (native `torch` item into the extra slot, wielded in the off hand, light
    attached; RaiseYourTorch's pattern, polled from F1 instead of checked once).
  - In the escort column, 1 in ~10 men carries one at night; AI parties' walkers likewise (3c).
  - Lit torches are seen from far: a lit party's spotting radius against it is ×1.5, a dark party's ×0.6 (a
    `MapVisibilityModel` postfix; D12). Torches are a choice: see the road, be seen.
  - Light cap: only the ~16-24 nearest torches carry a point light; the rest are flame particles.
- **Getting lost** (D12).
  - At night, off roads, without a torch or moon:
    - the 3d map's player arrow becomes a smudged circle that grows with time since the last known landmark (a
      settlement, signpost or road node);
    - the HUD compass (3d phase 3) wavers;
    - signposts (W1 R6d) can't be read without a torch.
  - Roads are the guides: on a road you always know where you are. Nothing moves the player; you're only less sure
    where you are.
  - Optional: escort guides (a companion with Scouting) keep the arrow sharp.
- **More ambushes.**
  - Bandits already spawn at night. Road ambush sites (ROADS_DESIGN 7.3) are active with a doubled radius at night.
  - Bandits get first sight (they hold no torches).
  - In-place night battles start with the bandits closer, at their ambush positions.
  - Mission AI has no sight range natively. For ambushes only, enemies hold until the player's party is within 30-40
    m.

### World side
- The atmosphere XML (darkened curves).
- Signposts and roads from W1. No art.

### Gameplay side
`src/Gameplay/Night/`: `NightAtmosphere` (curve patch, moon), `Torches`, `Bearings` (with the 3d map and compass),
`NightAmbush` (hooks ROADS' ambush).

Test: `play:night`:
- dusk to midnight to dawn: frame times, no envmap hitch over 100 ms outside pauses;
- torches on the player and column;
- the map arrow smudges off-road at night and sharpens on a road;
- a road ambush triggers at night.

### Performance and memory
- Darkness costs nothing (curve values).
- Torch lights: the cap holds GPU cost; particles are cheap.
- One envmap refresh (~270 ms) at dusk and dawn, moved to pauses when possible.
- No memory change.

### Dependencies and effort
- **Dependencies:**
  - the 20:29 day/night crash fixed;
  - F1 and F2;
  - D1;
  - 3d (map and compass);
  - W1 (roads, signposts, ambush sites);
  - 3c (torch-bearers in columns);
  - 5b hideouts (night raids, native).
- **Effort, 6 days:**
  - atmosphere and moon: 1.5;
  - torches: 1.5;
  - bearings: 1.5 (after 3d);
  - ambush: 0.5;
  - test: 1.

### Risks
- The curve patch is a byte patch on the engine (like others in `NativePatcher`).
- Very dark nights are hard to play. Tune with the moon, and allow a gamma floor.

### Decisions
- **D1 (shared):** what "dark" means. See section 10.
- **D12:** getting lost. How strong: an uncertain map arrow only, or no compass at all at night off-road? Do lit
  torches really expose you on the campaign?

---

## 9. A baggage train

**Goal (user):** wagons, camp followers and supplies travelling physically, and raidable.

**History.** The train (wagons, pack animals, servants and followers) rode at the rear and set the pace of the march
([Train (military)](https://en.wikipedia.org/wiki/Train_(military)); ACOUP above).

### Native systems to reuse
- **Capacity:** `GC\DefaultInventoryCapacityModel`: 10 + healthy troops × 20 + mounts × 20 + **pack animals × 100**,
  with perks.
- **Speed:**
  - cargo −0.02 × weight/capacity, overburdened −0.4 × excess;
  - the herd penalty when pack animals, livestock and spare mounts outnumber the men (max −80%);
  - caravans +10%.
- **Moving pack animals already exist in missions.** `MB\Source.Missions\CaravanBattleMissionHandler`:
  - places `caravan_scattered_goods_prop` / `villager_scattered_goods_prop`;
  - spawns `mule` / `mule_unmountable` or `pack_camel` / `pack_camel_unmountable` with load harnesses `mule_load_a/b/c`
    or `camel_saddle_a/b` at `caravan_animal_spawn` children;
  - clears their wander flag.
- **Map:** caravans show mule or camel loads (`CaravanPartyComponent.GetMountAndHarnessVisualIdsForPartyIcon`).
  `sumpter_horse` is a pack mount item.
- **Not native:**
  - moving carts: every cart is a static mesh (`bd_cart_a-c`, `bd_hay_cart_a/b`, `olive_cart_a`), wheels are separate
    prefabs (`bd_cart_wheel_a/b`), and there is no cart skeleton or cart code;
  - an ox (the cow monster could stand in);
  - camp followers;
  - baggage as a battle objective.

### New
- **The train in the column (`BaggageTrain`, a 3c `PartyPresence` sub-group at the rear).**
  - Pack animals: from the party's real `NumberOfPackAnimals` (native roster), 1 shown per real animal up to a cap
    (~30), with loads by culture (mule or camel harness), led by drivers (1 per 4 animals).
  - Camp followers (D8): civilians of the party's culture (townsfolk characters), a share of the shown men (5-10%),
    walking at the rear. They cook and wash in camp (feature 6) and flee in a battle.
  - AI parties: lords show their pack animals; caravans already are pack trains (3c shows their real guards; this adds
    the animals).
- **Wagons (spike first).**
  - A kitbashed moving cart: a static cart mesh entity plus 2-4 wheel entities, placed each tick behind a draught
    horse agent (or a cow as an ox).
    - Each wheel's height comes from a terrain or navmesh height query; the body is tilted to fit.
    - Wheels spin by the distance travelled.
    - The cart has no physics (agents avoid it through a moving collision-only body, or not at all).
    - The siege tower's wheel code (`wheel_front` / `wheel_rear`) is a reference.
  - Wagons stay on roads where possible (W1). Off road they slow the train (−20%; mud ×2, feature 3).
  - Count: D8. Either a new item (`wagon`: Type Horse, capacity +400, needs a draught animal) or derived (1 shown
    wagon per 400 capacity of goods).
- **Supplies physically.**
  - When the train is cut off from the party (more than 300 m behind and not caught up), the party can't eat from the
    goods it carries until they rejoin: food on the wagons isn't in your hands.
  - A trailing train shows the cost of moving fast.
- **Raidable.**
  - In an in-place battle, the train is an objective. The enemy AI may send a formation at the baggage when it's
    unguarded (an `OpenWorldBattles` hook gives one enemy formation a charge order at the train's position), and so
    can the player against enemy armies.
  - If the train is held by one side with no defenders within 30 m for 20 s, it's taken. The loser loses a share of
    goods and food (into the winner's loot through the native aftermath roster) and some pack animals.
  - Raiding parties and bandits on roads target trains that lag behind.
  - Supply convoys (SupplyLines' idea): a caravan-type party sent from a fief to an army in the field, shown and
    raidable like any train (later).

### World side
None beyond W1 roads. The wagon is a runtime kitbash of native prefabs.

### Gameplay side
`src/Gameplay/Baggage/`:
- `BaggageTrain` (3c sub-group);
- `CartRig` (wagon kitbash);
- `CampFollowers`;
- `BaggageObjective` (battle hook);
- `TrainSupply` (the cut-off rule).

Test: `play:baggage`:
- a party with 12 pack animals shows them at the rear, on navmesh, keeping up;
- a wagon follows a road over 1 km without floating or sinking more than 0.2 m;
- a battle where the enemy takes the unguarded train moves goods into their loot;
- a cut-off train blocks eating.

### Performance and memory
- Pack animals and followers are agents: ~40 for a 200-man party, ~16 MB, ~0.3 ms. They count against the walker cap
  (3c's budget gives the train a share).
- A wagon is 3-5 entities plus a few height queries a tick, negligible; cap 10 shown.

### Dependencies and effort
- **Dependencies:**
  - 3c (sub-groups, the walker cap);
  - W1 (roads for wagons);
  - feature 6 (parking in camp);
  - feature 7 (fodder carried);
  - feature 3 (mud);
  - OpenWorldBattles;
  - Phase 3 naval (the train boards a ship as cargo; War Sails ships carry the roster, nothing to show).
- **Effort, 10 days:**
  - pack train and followers: 3;
  - wagon spike and rig: 3;
  - battle objective and loss: 2.5;
  - cut-off rule: 0.5;
  - test: 1.

### Risks
- The wagon kitbash may look stiff (no harness animation linking horse and cart). The fallback is pack animals only:
  native and convincing.
- The battle objective changes native battle AI. Keep it to one formation and only when the train is unguarded.

**Status (2026-10-17, branch `claude/wildlife-baggage`): written and compiled, not yet run.** Code in
`Gameplay/Baggage`; `battle_settings.txt` `baggage_train=1` (default 0) and `baggage_wagons=1` (the wagon spike,
default 0); test `play:baggage`.
- **D8 taken:**
  - Wagons are derived from cargo, with no new item: one per 400 weight carried, at most 4, each a kitbash of
    `bd_cart_a` and `bd_cart_wheel_a` behind a sumpter horse.
  - Camp followers: 5 % of the party, at most 8.
  - Losing the train: a quarter of the food, trade goods and pack animals, lost to the enemy. They don't yet go into
    the enemy's native loot.
  - The cut-off rule applies: more than 300 m behind for a minute, and the party can't eat what it carries until
    the train is within 120 m.
- The enemy sends its nearest formation at a train left unguarded for 10 s in the player's in-place battle. No
  OpenWorldBattles change was needed.
- **Not yet:** AI parties' trains, wagons kept to roads, supply convoys.

### Decisions
- **D8:** the train.
  - Wagons as a new item or derived from cargo?
  - How many camp followers?
  - How harsh is losing the baggage?
  - Does the cut-off rule apply?

---

## 10. The shared decision: what "dark" means (D1)

**Decided (E1, 2026-10-15/16): option (b) with a rescale, already shipped.** `night_follows_sun=1` is the default:
the campaign's own night (`CampaignNight`) follows the real sun, with bandits' nightly spawn rescaled to the night's
length (`night_bandit_rescale`).

So the mod and the campaign share one "dark": the sun below -6 degrees (`WorldClock.Sky.Dark`), served to gameplay by
`Gameplay/Weather/Darkness` (`IsDark`, `Depth`). Fatigue and fog use it; the ambush detection (branch `claude/ambushes`) reads the same sky.

| Option | Night (campaign rules) | Effect |
|---|---|---|
| **(a) Keep native.** Campaign night stays 22:00-02:00. The mod's own "dark" (lights, torches, curfew, wolves, getting lost) follows the sun (about 20:00-06:00, by season) | 4 h | Native balance untouched. Bandits spawn in a short window while the sky is dark for 10 h. The night −25% speed covers only 4 h. |
| **(b) Align the campaign.** Override `DefaultCampaignTimeModel.SunRise` / `SunSet` (e.g. 6 / 20; or seasonal, 7/19 in winter and 5/21 in summer, if the statics may change at a day boundary) | 10 h | Native night rules apply to the whole dark period: −25% speed for 10 h (≈ −10% km a day), bandits spawn for longer, hideout raids have a longer window, merchants away longer. Daily rates change, so the pacing KPIs need re-running. |

**Recommendation:** (a) to start. It costs nothing and keeps `play:pacing`'s balance. Try (b) as a switch
(`night_hours` in battle_settings) once routines and camps make night feel different, and judge it in play.

---

## 11. Budget overview

Against today's world (17-18 GB private; ~2,000 fighting agents at 30 fps; 3c walker cap 1,500):

| Feature | Agents near the player | Entities | Memory | Main thread | Notes |
|---|---|---|---|---|---|
| 1 Routines | ±0 (redistributed; town ~250) | +3-5% kept light children | +50 MB | +0.5-1.5 ms (navigators; measure) | ≤ 48 point lights |
| 2 War marks | 0 (bodies are `AgentVisuals`) | +100-400 near a site or village | +≤ 0.1 GB near, 0 elsewhere | ~0.1 ms | particles on the GPU |
| 3 Weather and seasons | 0 | ≤ 200 decals | +0.1-0.3 GB in winter (measure) | ~0 | re-season cost unknown: hide in rests |
| 4 Wildlife | ≤ 40 | birds | +15 MB (+100-200 MB with wild species) | 0.1-0.3 ms | 50 of the 1,500 walkers |
| 5 Festivals | +50-150 in the festive town | +200-400 | +20-60 MB | 1-2 ms | only there, only then |
| 6 Camp | 0 (the party's men) | 50-300 | +5 MB | < 0.1 ms | ≤ 10 fires |
| 7 Survival | 0 | 0 | ~0 | ~0 | campaign numbers |
| 8 Night | 0 | torches | ~0 | ~0 | ≤ 24 torch lights; envmap at dusk and dawn |
| 9 Baggage | ~40 per 200-man party | 3-5 per wagon | +16 MB | ~0.3 ms | within the walker cap |

The features overlap in time, not space. The worst realistic case is a market-day town at dusk with a camp outside
and wildlife around: +0.2-0.4 GB and +2-4 ms. That's well inside the headroom a 2,000-man battle needs, since no
festival crowd stands in a battle. During a big battle, ambient systems (routines' extra crowd, wildlife, festivals)
hand their budget to the battle, as `OpenWorldBattles` already caps `PartyMirror`.

---

## 12. Recommended order

Ranked by value per effort, then dependencies. Most features have a part that can start now and a part that waits.

| Step | Work | Days | Why here | Waits for |
|---|---|---|---|---|
| 1 | **Routines part 1:** F1 clock, F2 lights, time-of-day re-spawning, curfew gates, guard shifts | 6 | The world feels alive at once; every later feature uses F1 and F2 | the 20:29 day/night crash fixed |
| 2 | **Night travel:** darkness, moon, torches, night ambush | 4.5 | Same atmosphere and light code as step 1; high immersion for little work | step 1 (getting lost: 3d, +1.5) |
| 3 | **Battlefields** (war marks part 1): wreckage for every battle, bodies, crows, graves | 3 | Native `BattleWreckage` does the bookkeeping; very visible | none |
| 4 | **Making camp** | 5 | Turns the existing rest skip into a place; shares code with Wilderness C | 3c |
| 5 | **Survival, player first:** fatigue, horse wind, fodder, foraging | 7 | Pairs with camp; answers the open "player's pace" question | step 4 |
| 6 | **Weather live + seasons** (spikes first), mud and fog effects | 10 | Two native spikes gate it; run them early in the step and fall back to winter factor only if re-seasoning is too slow | none (passes: W1) |
| 7 | **Next world rebuild, bundled with W1 and 5b:** F3 usable points and prop index, village burn kits, crop calendar tags, stall slots | 4 (builder) | One rebuild instead of four | W1 / 5b rebuild |
| 8 | **Routines part 2** (walking, working, patrols) + **village scars** + **field calendar** | 6 | Uses step 7's data | step 7 |
| 9 | **Baggage train:** pack animals and followers, then the wagon spike, then the battle objective | 10 | Needs 3c's sub-groups and W1's roads for wagons | 3c, W1 |
| 10 | **Market days and festivals** | 7 | Needs routines' curves, Phase 4's arena tournaments and Wilderness C's campgrounds | Phase 4, Wilderness C |
| 11 | **Wildlife:** native tier, then wild species | 4 + 5 | The native tier can come any time as filler; the user's named species wait for D3 | D3 |
| 12 | **Late items:** sacked towns, snowed passes, floods | 2 + 1.5 + 3 | Each waits on a big workstream | Phase 2, W1, W0 |

**The first useful slice is steps 1-3, about 13 days.** It needs no world rebuild and no 3c. After it, towns keep
hours, nights are dark and torch-lit, gates shut, and every battle leaves a field of dead with crows, then graves.

---

## 13. Decisions for the user

1. **D1, what "dark" means:** keep native night (22:00-02:00) for the campaign and use the sun for the mod's own
   night (recommended), or align the campaign's night to the dark sky (10 h, changes balance)? Section 10.
2. **D2, curfew:** gates shut every night for everyone, with exceptions for owner, clan and bribes? Or only in
   wartime? Castles too?
3. **D3, animal assets:** native tier only (no deer, boar or wolves); ArtemsHunts as an optional dependency (needs the
   author's permission); or commission our own deer, boar and wolf?
4. **D4, war's look:** body counts at sites (true up to ~200, or a token few); graves kitbashed or custom art per
   culture; do your own battles leave sites (recommended); how much blood?
5. **D5, weather strength:** mud −10/−20% or more; snowed passes hard-closed or slowed; floods block fords for days;
   weather effects in battle beyond native?
6. **D6, season switching:** switch the engine season during a rest near the turn of the season (recommended), only on
   load, or never (winter snow cover only)?
7. **D7, survival depth:** player only (recommended to start) or AI too (with AI night halts)? Can horses be lost?
   Fodder as native grain or a new hay item?
8. **D8, baggage:** wagons as a new item or derived from cargo; camp followers' share; how harsh is losing the train;
   can a cut-off train stop you eating?
9. **D9, markets and holy days:** market days visual only, or with a small price or supply effect? Invent per-culture
   holy days, or keep to tournaments, harvests and "Festival and Games"?
10. **D10, camp:** real-time pitching (30-60 s) or instant; tents anywhere (grass may show through) or a bivouac off
    campgrounds; do sentries fight on their own?
11. **D11, hunting:** how much food hunting can give; poaching in lords' forests as a crime; do wolves attack men, or
    only horses and livestock?
12. **D12, getting lost:** how far night degrades bearings (map arrow uncertainty, compass, signposts); do lit torches
    expose your party on the campaign?
**Taken for the first build (branch claude/routines, 2026-10-17; the doc's own options, to revisit):**
- D1: the sun's dark (WorldClock, below -6 degrees) for every routine; the campaign's night already follows it
  (CampaignNight, `night_follows_sun`).
- D2: gates shut every night for everyone, castles too (`curfew_castles`), villages never. The owner's clan and
  renowned members of the owner's realm (clan tier 3+) are let through; others pay the watch (`curfew_bribe` 50 +
  prosperity / 100) at a guard by the gate, or the watchman when none stands there. Enemies are refused.
- D9: market days visual only (crowds, no prices). Holy days invented and lightweight: one feast a season per culture,
  bells at 07:00 and noon, bigger crowds.
- D12: torches expose the party (hostile parties near it see x1.5 when lit, x0.6 when dark). Getting lost waits for
  the 3d map.
- Not in this build: F2 light switching, F3 usable points (walking, working, patrols, villagers to the fields),
  NightAtmosphere and the moon (the 20:29 crash), fairs, stalls and processions (world rebuild, Wilderness C),
  NightAmbush (ROADS), campaign parties' walkers opening a shut gate (3c).

13. **Order:** start with steps 1-3 (about 13 days, no rebuild) after the current turns (3c, 3d, 4, 5)? Or slot them
    earlier, since they touch little shared code?
