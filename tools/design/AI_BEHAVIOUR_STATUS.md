# AI behaviour status (2026-11-01)

The goal's section 4, "realistic world behaviour from the AI" (`GOAL_OPEN_WORLD.md`), row by row: what exists, what the shipping
profile has on, whether what the player sees is what the campaign is doing, what's missing, and how a log could prove it.

**Nothing here is proven.** This was read from the code; no game was launched for it, and the old run logs are gone. The status
says what the code does, not that it has been seen working. The only retained game evidence is `playtest_logs/` (2026-10-24, an old
build): two shown battles, one "over" after 3 s with 0 fallen
(`playtest_20261024_1402_cwe_log.txt:427-430`), one out of sight after 99 s with 9 fallen (`playtest_20261024_1610_cwe_log.txt:1617,1706`).
The rest are looks sessions. Claims from older runs quoted in the code and docs (the 12 looters, 1.4-2.1 m/s) can't be checked now.

Paths are under `CalradiaWorldEngine/src`; "profile" is `CalradiaWorldEngine/battle_settings.shipping.txt`. Decompile references are v1.5.5.

## Headline

| Status, as the shipping profile plays | Rows |
|---|---|
| **Works** by the code: on, what's seen follows the simulation, no known hole in the row's core | 3: ambushes, patrols, villagers' fields |
| **Partial**: on, with a gap the player can see | 6: roads and speeds, caravans at markets, armies gathering, townspeople, morale and routing, AI sieges |
| **Missing as shipped**: built and off, so the player gets none of it; never run | 2: pursuit and flight, enemy formations |

Three gaps were fixed behind new switches, all default off and all unrun: `fight_close_in`, `party_arrivals`, `party_road_snap`
("The three fixes", below). They change rows 1, 4 and 12, and add to row 10's. The headline counts the rows as shipped, with the
switches off.

## The table

| # | Behaviour | Code and switch | Profile default | Seen = simulated? | Missing | Proof from logs |
|---|---|---|---|---|---|---|
| 1 | Parties on real roads at real speeds. **Partial** | Men follow the campaign position: `Gameplay/Party/PartyPresence.cs:267-296`; march pace from campaign speed `:295, :930`; column on a road `:858`, within 12 m of it. Clock: `Gameplay/Pacing/RealTimePacing.cs:59,65`. Road in the campaign path: `Gameplay/Roads/RoadRouting.cs:127`, taken within `roads_ai_slack` of the native path's time `:236`. Road speed: `Gameplay/Roads/RoadSpeed.cs`. Switches `party_presence`, `pacing`, `pacing_walk_speed`, `roads_ai`, `roads_speed` | `party_presence=1` (799), `pacing=1` (363), `pacing_walk_speed=1.4` (365), `roads_speed=1`, `roads_ai=1` (383-384), new `roads_ai_slack=1.15` (198) | Yes for position and speed: the anchor is the campaign position, the pace its speed x the clock. A column off its path is caught up only unseen (`PartyPresence.cs:935`). No for "on the road": see next column | Offline from the road graph (below): the road between two gates is a median 1.7-2.0 x the straight line, so how many trips pass the 1.15 test depends on how far native's paths wander; unknown until a run reports it. Routed long trips are simplified to 128 points: chords stand up to 96 m off the road and the column leaves it (fix: `party_road_snap`). Party speed is a march (1.4 m/s at 100 men, +30 % riders): real for a march, and the reason pursuit needs row 2 | `play:roadsnap` census line: "N land parties moving, M on a road route, K within 40 m of a road" and `road routing: considered, on roads, longer`. `play:roads`: 95 % tier agreement, corners on roads. `play:parties` report lines give each party's m/s |
| 2 | Pursuit and flight. **Missing as shipped** (built, off) | Who and how fast `Gameplay/Party/PartyPursuit.cs:213` (native's own `EngageParty`/flee read at `:233-234`), the rule `:94`, the move on the campaign map `:328`; men `Gameplay/Party/PartyPresence.Pursuit.cs:23`; native's decision sees real speed `Gameplay/Party/PursuitAi.cs`; the player's wind `Gameplay/Survival/RunWind.cs`. Switch `party_pursuit` | `party_pursuit=0` (170); its sub-switches on with it | Off: a party chasing or fleeing on the campaign is shown walking at 1.4-2.1 m/s and a rider never meets it unless he stops or it lies in wait. On: the party itself is moved, so seen = simulated, and native's encounter ends the chase | Never run. While chasing the men stay at ease with no weapon drawn until the encounter (`ChaseLeg` sets no watch state). Hunters past 4.5 joining radii march as ever | `play:pursuit` (exists, unrun): "the party moves at the rule's speed", "the riders caught the player", frames with and without, "pursuit:" start and end lines |
| 3 | Bandit ambushes. **Works** by the code | Roaming bandits patrol road sites `Gameplay/Ambush/AmbushPatches.cs`; a party near a site with the player coming is parked, its men hide, spring within 30 m `Gameplay/Ambush/Ambushes.cs:44,186,198,224,300`; warnings `Gameplay/Ambush/Detection.cs`. Switches `ambushes`, `ambush_lords`, `night_ambush`, `ambush_warnings` | `ambushes=1` (898), `ambush_lords=1` (722), `night_ambush=1` (746), `ambush_warnings=1` (744) | Yes: the party really is parked on the campaign and really starts native's encounter | Aimed at the player only (a lure needs him coming). Caravans and villagers are fallen on by native's AI wherever it decides, shown as row 12. With `fight_close_in` off the sprung men still have row 12's stand-off | `play:ambushes` (exists): "the ambush sprang", "the ambush is fought in place", the surprise's numbers |
| 4 | Caravans reaching markets physically. **Partial** | Cargo on show `Gameplay/Party/PartyPacks.cs:133-150`; tolls `Gameplay/Wilderness/Frontier.cs`; market stock from Supply/Demand `Gameplay/Alive/MarketLook.cs`; villagers set out for market day `Gameplay/Alive/MarketSteer.cs`; hand-carts (a scripted scene, not a party) `Gameplay/Alive/TownHours.cs:394`. Into a settlement: `Gameplay/Party/PartyPresence.cs:291,450,558` | `caravan_loads=1` (690), `village_donkeys=1` (688), `caravan_tolls=1` (407), `caravan_spill=1` (678), `market_look=1` (714), `market_steer=1` (633), `market_carts=1` (593), new `party_arrivals=0` (193) | The stalls and the cargo, yes (read from the campaign's numbers). The arrival no: on the campaign the party is in the town and trades; in the world its men walk to the gate point, stand there until unseen, and vanish in view after 180 s. A party leaving appears only out of view or past 200 m | Walking in and out (fix: `party_arrivals`). Nobody unloads: at the market they stand. Pack animals still go by PartyPacks' own rule | `play:arrivals`: "at least half of its men went past the gate", "nobody vanished in view", "its men come out through the gate"; `parties:` lines. Stalls: `play:economy` is proposed in the parity audit, not written |
| 5 | Lords gathering armies visibly. **Partial** | Attached parties walk behind the leader `Gameplay/KingdomClan/ArmyColumn.cs:34`; words for the player's own army `:95`; called parties walk as themselves; banners one per 100 men, at most 4 (`PartyPresence.cs:796`). Switch `phase4_build` | `phase4_build=1` (1023), `army_overlay=1` | Mostly: native moves the leader to a point 0.1-0.2 x the town spacing from a gate and holds (`Army.cs:91-93,729`), and the men are there at their real number | A muster doesn't look like one. Its army stands in the march column, two abreast with 12 m gaps, a line hundreds of metres long, not formed up. No camp, no banners massed, no word of it unless the player is a member. Next candidate after the three fixes | Not testable by a word yet. `armycall`, `followarmy` (exist) cover the player's own. A muster test would raise a native army near the player and log the column's extent and leader state (`Army.IsWaitingForArmyMembers`) |
| 6 | Patrols. **Works** by the code | Native `IsPatrolParty` (`PatrolPartiesCampaignBehavior`), shown like any party; fort patrols of 5 round each held fort `Gameplay/Wilderness/Frontier.cs:40,161`; law patrols after an outlaw `Gameplay/Society/OutlawPatrols.cs:28`; bandits' road patrols (row 3). Switches `frontier_forts`, `frontier_patrols`, `outlaw_patrols`, `society_law` | `frontier_forts=1` (403), `frontier_patrols=1` (405), `outlaw_patrols=1` (662) | Yes: the men follow the party's patrol move | Nothing marks them as patrols: same column as a traveller, no halts or challenges unless the player is wanted. 5 men on a fort patrol is thin | `play:wilderness` (exists) for forts and tolls. A patrol's track over 60 s against its home point would prove the move; not written |
| 7 | Villagers to fields by day, home at night. **Works** by the code | `Gameplay/Alive/WorkLife.cs:35,233-248`: native work spots in use by the calendar `Gameplay/Alive/WorkCalendar.cs:97`, season and hour; off hours they walk off and fade unseen; idle in raid or siege `WorkLife.cs:225`; flocks, children, carriers; countryside sites `Gameplay/Alive/WorkSites.cs`. Switches `alive_work`, `work_props`, `work_rules` | `alive_work=1` (421), `work_props=1` (702), `work_rules=1` (754) | The campaign has no field schedule, so nothing to differ from; it follows the campaign's hour, season, raids and sieges | Within 400 m only, at most 25 a village. The walk home ends in a fade once unseen, not at a door. The campaign's villager parties are a separate thing: they don't come from these workers | `play:worklife`, `play:worksites` (exist): workers in loops, "the working day ends at 17 h", "nobody faded in view" |
| 8 | Townspeople's routines. **Partial** | `Gameplay/Routines/RoutineDirector.cs:72,83` (dusk and dawn redo of the cast, guard shifts), clock `Gameplay/Routines/RoutineClock.cs`, gates `Gameplay/Routines/CurfewGates.cs`, native cast and behaviours `Gameplay/People/SettlementPeople.cs:385`, hour scenes `Gameplay/Alive/TownHours.cs:104,193,291,394`, town life `Gameplay/Alive/TownLife.cs`, district crowd `Gameplay/Alive/DistrictCrowd.cs`, strollers in every streamed settlement not being visited `Townsfolk.cs:12-18`, by the hour's crowd. Switches `routines`, `curfew`, `native_behaviours`, `district_crowd`, one each for the scenes | `routines=1` (538), `curfew=1` (540), `native_behaviours=1` (532), `townsfolk_with_cast=0` (536), `district_crowd=1` (581), `night_watch=1` (562) | Yes for hours, market days, feasts, sieges: all read from the campaign | Nobody has a day. The cast is replaced at dusk and dawn; no one goes from a home to a job and back (`RoutineDirector.cs:12`: part 2 "needs the world rebuild's usable points"). The native cast exists only while the player is inside the settlement (`SettlementPeople.cs:24`); until then its streets hold anonymous strollers, so the people change as he walks in. Curfew: "not yet: campaign parties' walkers opening the wicket" (`CurfewGates.cs`) | `play:routines` (exists): cast redone at dusk, fewer townsfolk at night, gates shut after dark and open at dawn. `people: routine:` lines |
| 9 | Enemy formations, general and tactics. **Missing as shipped** (built, off) | `Gameplay/Battle/FieldTeamAI.cs:112,157,193,313`, hooked `OpenWorldBattles.cs:872,1379`. Switch `enemy_formations`; relief valve `enemy_formations_relief_men`, `enemy_formations_full_ai` | `enemy_formations=0` (808). Left off: 1,000 v 1,000 is unmeasured | No formations, so nothing to compare. With it, the tactic choice is native's by the side's Tactics skill, with three options left out on this ground | Never run. Off: every enemy an individual; only the player's team has formations (`OpenWorldBattles.cs:1178`). Captains, deployment, and shown battles aren't covered even when on | Perf lane brief in commit fd87543a: 1,000 v 1,000 on and off; "field AI" lines, "siege call profile" |
| 10 | Morale, routing, retreat, both sides. **Partial** | Shock: `Gameplay/Combat/CombatMechanics.cs:512,520`; ambush shock `Gameplay/Ambush/Detection.cs`; a side outnumbered 4:1 for 20 s with none to come breaks `OpenWorldBattles.cs:1542`; flee point `OpenWorldFlee.cs`; stragglers `OpenWorldBattles.cs` `CheckStragglers`. Switch `combat_morale_shock`; the 4:1 rule has none | `combat_morale_shock=1` (855) | Yes in the player's fights: men who run are counted routed through their origins, back to the MapEvent | No casualty-driven morale: native's `AgentMoraleInteractionLogic` isn't in the field fight (only the naval one, `Gameplay/Naval/NavalWorld.cs:92`). An army doesn't break from losing, only from the 4:1 rule. No formation-level retreat without row 9, and `TacticCoordinatedRetreat` is left out even with it. A shown battle's beaten fade where they stand, unless `fight_close_in_shown_ends` | `play:fightresolves` (exists): routs and stall ends. `play:closein` for the shown beaten running. Casualty morale: a 300-man fight logging share of each side running by share fallen |
| 11 | AI sieges visible and joinable. **Partial** | Camp, works, sick lines, workers within 1,400 m: `Gameplay/Sieges/SiegeCampVisible.cs:40,255`; gates shut: `LivingWorld.cs:732`; defending from inside or within 450 m: `Gameplay/Sieges/DefendFromInside.cs:30,74`. Skipped: `OpenWorldBattles.cs:613`, `Gameplay/Battle/JoinBattle.cs:30`. Switches `siege_camp_visible`, `siege_camp_works`, `siege_defend_from_inside` | `siege_camp_visible=1` (944), `siege_camp_works=1` (946), `siege_defend_from_inside=1` (942) | Camp yes: tents, sick and works read from the siege. Besiegers no: they stand in a march column, as `IsMoving` is false under siege (`MobileParty.cs:1231`). The assault no: its parties are in a MapEvent no one shows, so after 3 s their men go (`PartyPresence.cs:279-284`), the camp empties and the town changes hands off stage | The assault itself, for watching. Joining from outside: nothing brings the player to the besiegers' side of an ally's siege (`JoinBattle.cs:30`; only the defenders' from inside). Audit S19, M-L | `siegecampaign defend` (exists) for the defence. A camp check would log tents and men at a besieged town. Watching an assault: nothing to log until it's built |
| 12 | (Added) other parties' battles near the player. **Partial**, with fix | `OpenWorldBattles.cs:38-39,613,2202`; join `Gameplay/Battle/JoinBattle.cs` | Always on; new `fight_close_in=0` (185) | The result is the campaign's; the shown deaths aren't. 15 a side from battle reserves however big the battle is | No formations, and men stand off without the fix; at the end all fade in view without it. Shown falls still don't feed the campaign, and two nearby battles share two teams | `play:closein`, shown half: "half of the men in reach of a foe after 25 s", "nobody faded in view at its end" |

**Correction to row 10 (2026-11-01, read from the code and decompile):** nothing in the world's mission calls `CommonAIComponent.Retreat` on a panicked man. That is `MissionAgentPanicHandler`'s job, every
native battle mission has one, and the world has none. So with `battle_morale` off, the 4:1 rule's `ChangeMorale(-100)`, `combat_morale_shock` and `fight_close_in_shown_ends`' beaten only set a flag, and those
men fight on. `battle_morale` (and `fight_close_in_shown_ends`) add the handler; see `parity_audit/battles.md` section 7.

## The three fixes

Chosen as what a rider meets most often that looks wrong. Each is default off in `BattleSettings` and the profile, none needs a world
rebuild, and none has been run. With the switches off the only additions on a path that runs are counters and switch reads.

**1. `fight_close_in`: men come to blows; a shown battle ends without a vanishing.** `OpenWorldBattles.CloseStep`, `ShownEngage`,
`ShownBattleEnds`, `NoteBlowOnPlayer`.
- Read from the code as the cause of the idle standing: `KeepFightGoing` counts a man as idle only with no target (`:1525`), and ends
  a walk as soon as he has one (`:1513`). The engine's automatic selection gives him one; a man with no formation has no orders, so
  nothing walks him the rest of the way. Then the stall rule waits 40 s. A run has to confirm this: looters also throw stones, and the
  stall rule counted only hits on fighters, so the 40 s "no blow struck" may in part have been stones landing on the player. The new
  test logs both. Shown battles have no `KeepFightGoing` at all.
- On: a man out of his reach who isn't moving for 1.5 s walks to the nearest enemy, follows him, and stops in reach (bow 60 m,
  thrower 15 m, foot 2.5 m, rider 4 m). Budget 80 starts or new legs per half second in the player's fight, 20 in a shown one, under
  the A* cap (`fight_close_in_path_cap`). Hits on the player now count as the fight going, with the switch on. Field-AI men stay
  under their formations. `enemy_formations` isn't touched.
- At a shown battle's end, men nobody sees go; the beaten run and go once unseen; the winners stand down and rejoin their column
  (`PartyPresence.WalkOn`). Sub-switch `fight_close_in_shown_ends`.
- Risk to watch: more scripted paths at 2,000 men, and the A* cap applies to the whole map while any fight runs.

**2. `party_arrivals`: through the gate, in and out.** `Gameplay/Party/PartyPresence.Arrivals.cs`.
- In: the men in view walk on at the party's pace to the settlement's centre and stand there spread out. The way is checked once per
  party under the A* cap; a shut gate leaves them at the gate, as before.
- Out: a party within 150 m of the gate it last used, whose men would pop in view, has them come one at a time from 30 m inside the
  gate, if a ray says the camera can't see the spot (or it's out of view) and a straight navmesh walk reaches the gate.
- The ray only sees what has a body, so a wall without one means the party waits, as today.

**3. `party_road_snap`: the column on the road.** `Gameplay/Party/PartyPresence.RoadSnap.cs`, plus `roads_ai_slack` in `RoadRouting`.
- Only what's seen moves: a road-routed party's column slides up to 100 m to the nearest road point, at most 2.5 m an update. The
  campaign position, encounters and speed don't change, so a column can stand up to 100 m from where the campaign has it.
- `roads_ai_slack` (shipping value unchanged at 1.15) is a new key so the slack can be tried. Raising it makes trips longer than the
  campaign's AI reckons, so it stays at 1.15 until the census is in.
- If the census shows few trips routed at 1.15, this fix helps little until the slack is raised. That decision needs the numbers.

## Offline road numbers

From `native_road_graph_cwe_naval_full.tsv` and `native_road_nodes_cwe_naval_full.tsv`, repeating `RoadRouting.Build`'s arithmetic
(fastest route, Douglas-Peucker at 12 m, tolerance doubled until at most 125 corners), random gate-to-gate pairs. No game involved.

| Tolerance needed (114 routes, 1.5-40 km apart) | Routes | Chord more than 12 m off the road | More than 20 m | Worst |
|---|---|---|---|---|
| 12 m | 16 | 0 % | 0 % | 12 m |
| 24 m | 20 | 16 % | 2 % | 24 m |
| 48 m | 27 | 42 % | 23 % | 48 m |
| 96 m | 47 | 61 % | 45 % | 96 m |
| 192 m | 4 | 76 % | 65 % | 189 m |

Over all 114: 40 % of the way more than 12 m off, 27 % more than 20 m.

| Straight line between gates (466 routes) | Road / straight, median | Within 1.3 x straight |
|---|---|---|
| 1.5-5 km | 1.66 | 7 % |
| 5-10 km | 1.86 | 3 % |
| 10-20 km | 1.99 | 0 % |
| 20-40 km | 1.82 | 0 % |

Road time counts the speed bonus (+6 to +20 %), so `roads_ai_slack=1.15` accepts a road about 1.29 x the native path's length at best.
Native's path length isn't known offline, and a random pair isn't a typical trip, so this doesn't say how many real trips are routed.
The profile's comment says a 2026-10-24 ride met 11 of 13 parties on a road before `roads_ai` was on, which suggests native paths
often lie near roads. That log is gone.

## Next, in the order a rider would notice

How armies move, with the march model and the camps: `ARMY_MOVEMENT.md`. Built since this table: `party_column` and `party_camp`, both off, both unrun. A muster and besiegers still stand in a march column.

1. Muster that looks like a muster (row 5), and any stopped party's men standing formed up, not in a march column (rows 5, 6, 11).
2. Besiegers in their camp, not beside it in a column (row 11).
3. Casualty morale in the player's fights (row 10): small to try, by the audit (F17).
4. Shown falls that follow the campaign's numbers (row 12).

## Proof runs, one system at a time (prepared 2026-11-04, not run)

The user's next item after finish list 16-18: "AI chase, flee, formations". Each of the five switches below gets a run that must
pass and a run with the system absent that must fail. Only after both does it go on in the shipping profile, and only then does the
next one start. Runner: `tools/run_autotest.ps1 -Mode "<line>" [-RunFiles "battle_settings.txt=<keys>"]`, one game at a time,
under 15 minutes each, realpace.

| Order | Switch (row) | Must pass | Must fail | What the test still sets up itself |
|---|---|---|---|---|
| 1 | `party_pursuit` (2) | `livingnew town_EN1 1 9 play:pursuit realpace` | `... play:pursuit_off realpace` | 60 riders put 300 m behind the player; the player's canter (teleport steps of 2 m every 0.25 s); the wind pre-spent. **No longer forced:** the chase. BringBandits' held decisions are released, and native's own AI must have the riders engaging the player ("native's AI has ... engaging the player of its own"), before the switch and after it. A test-sent `SetMoveEngageParty` proved only the move. |
| 2 | `enemy_formations` (9) | `... play:formations realpace` with `battle_settings.txt=enemy_formations=1` | the same with `enemy_formations=0` | The player's 30 men and a 45-man band (bandits, soldiers, riders); the meeting talk skipped; the player stands, immortal. The switch is read as launched (FieldTeamAI's patches go in at world open). Checks: a general, 8 in 10 of the enemy in formations, more than one formation, a tactic, formations moving as bodies with their men within 30 m, blows within 2 minutes without the stall rule, the frames. |
| 3 | `fight_close_in` (12) | `... play:closein realpace` | `... play:closein_off realpace` | Bandits ringed 25 m round a standing player (the logged case); a shown battle started by StartBattleAction 85 m off. |
| 4 | `party_arrivals` (4) | `... play:arrivals realpace` | `... play:arrivals_off realpace` | A caravan put 50 m out from the gate and sent in; curfew held off. |
| 5 | `party_road_snap` (1) | `... play:roadsnap realpace` | `... play:roadsnap_off realpace` | **Now first:** a party on a road route of its own at the shipping slack, walking off the road within 30 km (the player brought beside it, nothing staged). Only if none: the old staging (`roads_ai_slack` 3, its path's farthest chord). The log says which. |

The `_off` words hold their switch at 0 where the steps would set 1 and log "HELD OFF ... meant to fail"; the switch-off halves
already in the tests run as before. A `_off` run that passes is a broken test, not a pass.

On passing both runs: the switch goes to 1 in `battle_settings.shipping.txt` and `BattleSettings` (the profile check wants the
code default to match), proposed to the coordinator with the two run ids.
