# R-146 Living sieges: alarm, start and parley by word (siege-works)

The user, 2026-12-01: "I don't want any menus except dialogue menus. Realistically if a town sees an enemy army coming they
would close the gates and put their army on the walls right? I want it to be really realistic". The brief, the native
read and the menu table are in the shared notes: `roadmap/BRIEF_R146_LIVING_SIEGES.md` and `roadmap/R146_STEP1_PLAN.md`.

## Phase 1, the alarm (built 12-01, offline only; all switches 0)
**Player moment:** I come over the rise toward a town at war with my host's realm, or I watch an enemy host march on a town.
The bell rings, the field hands run for the gate, the doors swing shut behind them, and men stand on the walls.

| Switch | What it does |
|---|---|
| `siege_alarm` | The rules, the bell and the gates. |
| `siege_alarm_hands` | The field hands run for the gate. |
| `siege_alarm_walls` | Men on the wall walks. |
| `siege_alarm_news` | Word of a host travels at a rider's or refugee's pace. |

- **Rules** (`Gameplay/Logic/SiegeAlarmRules.cs`, xUnit `SiegeAlarmRulesTests`): a state machine per settlement,
  Calm / Watch / Alarm / Besieged.
  - **Sight:** 2.5 km by day, 0.8 km at night, more from a height. A party of the settlement's realm within 6 km brings word
    of what it sees.
  - **Threat:** an Alarm is a host of 60 or more men, or at least half the garrison's strength, or bandits of 40 or more.
    A smaller band of 10 or more sets the Watch: men on the walls, gates open. A host still at sea is a Watch at most
    until it lands (vc16: corsairs off Sargot kept it shut for 22 minutes).
  - **Which threat is named:** the worst level, and of equal ones the biggest host (`Outranks`). In vc16, 40 deserters
    were named over a lord's host of 119.
  - **Hysteresis:** a threat in mind is kept out to 1.3 × sight. The settlement stands down 2 game hours after the last
    threat goes. If a band or ships are still in sight, an alarm stands down to the watch, and that counts as a stand-down
    (`StoodDown`).
  - **Gates:** the gates wait up to 45 s for the field hands, never swing twice within 30 s, and open again by day only.
  - **Bell:** three strokes per alarm.
- **World** (`Gameplay/Sieges/SiegeAlarm.cs`, once a second, for live towns and castles only):
  - **Bell:** native's `distant_bells` over the settlement.
  - **Gates:** doors only, through `NativeSettlementLoader.SetGates(id, open, faces:false)`, one settlement's doors per tick.
    Gate passage faces are never switched here: each switch walks the whole map's navmesh, 0.6-1.4 s.
  - **Curfew:** `CurfewGates` leaves alone gates the alarm holds.
  - **Field hands:** `WorkLife.Idle` stops work on the alarm. Workers run to a point 15 m inside the innermost gate, then
    fade where nobody sees them. A village's hands run to its bound town or castle only from within 3 km of it.
  - **Walls:** up to 14 garrison men (4-14 by garrison size), only within 900 m of the player, and at most 2 settlements at
    once.
    - **Posts:** the siege layer's authored climb tops (on the wall walk), one per 6 m, read off the main thread.
    - **Team:** a team at war with no one.
    - **Pop-in:** they appear and go only out of view or more than 300 m from the player. A post in view gets a man
      from a spot of the town's native scene out of view, on the navmesh, within 180 m of it, who walks up. He is put on
      the post once both he and it are out of view, and sent again if he stops short for 20 s. In vc16, all of Sargot's
      posts stood within 200 m of its gate, in view of a player there, so none was ever posted.
  - **Sieges:** a campaign siege stays the siege's (`CampaignSiegeSync` → `SiegeTransition`); the alarm lets go of its gates.
- **Word of a host** (`siege_alarm_news`, `Gameplay/Sieges/SiegeNews.cs`, rules `SiegeNewsRules`, xUnit
  `SiegeNewsRulesTests`): with it on, a town learns of a host beyond its walls' sight only when word reaches it.
  - **Who sends word:** every campaign hour, a village or a lord's party of the town's realm that sees a hostile host
    (a lord's host, or bandits of 40 or more) sends word to the realm's nearest town or castle within 15 km (a village to
    its own if near).
  - **How fast:** refugees on foot at 5 km/h, setting off after 0.3 h; a rider at 14 km/h, after 0.1 h.
  - **Knowledge layer:** the word is a Sighting fact. Its witnesses hold it at once; the town holds it when the bearer
    arrives. What the walls see becomes a fact held by the town too.
  - **When the town acts:** while the word is under 8 h old and the host within 12 km.
  - **A host can beat the news:** if it is faster, the walls see it first.
  - **Beacons (R-156, `beacon_chain`):** `SiegeNews.Hear(owner, host, seenAt, arrivesHours, Bearer.Beacon, source)` is
    the entry for a bearer that brings its own arrival hour. BeaconChain calls it when its last station lights in sight of
    its owner; the earliest word counts. The town bell stays the alarm's; the beacon's horn or bell stays at the tower.
  - **Off:** the realm's parties report at once, as before.
  - **Not saved:** word still on its way is lost on a load and sent again the next hour.
  - **Test word:** `siegenews` (a host 9 km out).
- **Wall coverage:** on `cwe_naval_hyw`, 132 of 134 towns and castles have wall-walk posts. The two without are
  **town_V4** (no siege layer) and **town_EW6** (a layer with no climbs): D152.
- **Test words** (play framework, `AutoTestSiegeAlarm.cs`, each pins its switches on for the word):
  - `siegealarm`: a hostile host 2.8 km out (`siegenews`: 9 km) marches on the nearest town. It is set down on walkable
    land on the town's own navmesh island, turned off the gate's line if need be. The word fails as test-cannot-trigger
    if the host has not moved in 30 s, and waits until the host itself has raised the alarm. Checks the alarm by itself, the bell, doors-only
    gates, men on the walls, and the stand-down. Shot `alarm_gate`.
  - `siegealarm_off`: must fail.
  - `siegealarm_gate`: a friendly host comes home to the shut gate. Records men bunched at the doors and whether the
    campaign took the host in. Shot `alarm_bunch`.
- **Cost:**
  - Main thread: one pass over the campaign's parties per second, plus the sight checks per live fortification.
  - Doors: one settlement's doors per tick (each swing of all towns at once cost 308-340 ms).
  - Walls: ≤ 28 extra agents near the player, ~0.35 ms.
- **Not yet:**
  - The owner's own people let in through a shut gate.
  - Gates of the player's realm opened for the player during an alarm.
  - A watch on the walls with no siege layer.
  - The hands passing a gate already shut (they wait at the doors until out of view).

## Phase 2, start, orders and terms by word (`siege_by_dialogue`, built 12-01, offline only; 0)
**Player moment:** a town shuts its gates against my host. My captain rides up: "Sargot has shut its gates against us, my lord.
Do we make camp?" I say "Make camp. We besiege Sargot." I tell him what to build, and later "Sound the horn. We go in." I
never see a menu.

- **Rules** (`Gameplay/Logic/SiegeWordRules.cs`, xUnit `SiegeWordRulesTests`):
  - **The lines:** 25 of them, each tied to the native menu option it runs.
  - **Fixture:** `Fixtures/native_siege_menu_options.tsv`, read from the decompiled game. A test fails if an option is
    renamed or a hidden menu has no line.
  - **The captain's questions:** one per hidden menu.
  - **When he speaks up:** he offers the siege within 450 m of an alarmed enemy gate; after "Not now", not again for 12 game
    hours. He brings a waiting decision after 4 s, then every 90 s.
- **World** (`Gameplay/Sieges/SiegeByWord.cs`):
  - **Hidden menus:** the siege menus live on unseen (`SettlementPresence.IsHiddenVisitMenu`).
  - **The captain:** the first companion walking with the player's host (`PartyPresence.PlayerMen`), else the first of its
    men. He walks up and talks through `OpenWorldConversations.StartTalk`.
  - **Running the orders:** each line runs native's own option with `NativeMenuOption.Run` (its condition, then its
    consequence) once the talk is over.
  - **Besieging:** `EncounterManager.StartSettlementEncounter`, then the outside menu's own `town_besiege`, unseen.
  - **Engines:** a build order sets the attacker side's strategy (`SetSiegeStrategy`), and native's `AdvanceStrategy`
    builds. This fixes D151.
  - **Terms:** SiegeSurrender's starving-garrison terms come through the captain ("A herald from the walls...") instead
    of a pop-up.
  - **Dialogue:** `SiegeByWordDialogs` registers the lines: the captain's opening on `start`, and "About the siege,
    captain..." on `hero_main_options`.
- **Test words:**
  - `siegeword`: the player's host 300 m from an alarmed gate; the captain must come by himself. Then besiege, build and
    lift, all by talk, with 0 menu views. With `assault` in the arguments it ends with the assault instead (the first
    risk: the unseen wait and assault menus).
  - `siegeword_off`: must fail.

| Native menu / option | Line (the player) | Runs |
|---|---|---|
| town_outside / castle_outside "Besiege" | "Make camp. We besiege {TOWN}." | town_besiege (menu opened unseen) |
| (map siege overlay: engines) | "Build rams and ladders..." / "Build catapults..." / "Wear them down..." / "Spare the men..." | SetSiegeStrategy PrepareAssault / BreachWalls / WearOutDefenders / PreserveStrength |
| menu_siege_strategies "Lead an assault" | "Sound the horn. We go in." | menu_siege_strategies_lead_assault |
| "Send troops" | "Take the men in without me, captain." | menu_siege_strategies_order_troops |
| "Leave", then menu_siege_strategies_break_siege | "Strike camp. We lift the siege." → "The works will be lost, my lord. Are you sure?" → "Yes. Burn what we can't carry." / "No. We stay." | _leave, then _break_siege_go_on / _return |
| "Leave Army" | "My men and I are leaving the siege." | menu_siege_strategies_leave_army |
| "Sally out" / "Break out" (gate) | "Open the gate. We ride out at them." / "We break out through their lines." | the matching option |
| "Request a parley", then request_meeting_with_besiegers | "Send a herald to their camp." → "Who should the herald ask for?" → "Ask for their commander." / "Forget the parley." | request_parley, request_meeting_with / _leave |
| continue_siege_after_attack | "We stay. Keep the siege." / "We leave. Break camp." | continue_siege / leave_siege |
| join_siege_event | "We join the siege." / "Not our fight. We ride on." | join_siege_event / join_encounter_leave |
| join_sally_out | "I ride out with you." / "I'll hold the walls." | join_siege_event / join_siege_event_break_in |
| menu_siege_safe_passage_accepted | "Then we go, and quickly." | ..._leave |
| siege_attacker_left / _defeated | "Back inside, then." / "We ride out after them." | return_to_settlement / leave |
| SiegeSurrender's terms pop-up | "Accepted. Let them march out." / "No terms. They can starve." | SiegeSurrender.Surrender |

**Kept as they were (cut list):**
- "Disguise yourself" and "Scout the keep" (RealmBridges' gate menu).
- The port and blockade options (sally and break out from the port).
- "Assault the siege camp" and "Break in" when joining a siege: done by riding at the camp, or by native's menu with the
  switch off.
- The after-capture choice: Phase 3.
- A herald walking out under a white cloth: Phase 3's daily parley; for now the captain brings his words.
- A garrison captain speaking for the defender's lines: the player's own captain speaks them for now.

## Phase 3, siege life (after Phase 2)
Hunger inside shown in the town, sallies, a parley each day, the assault by horn, and the after-capture choice by talk.

**Siege incidents** (relay 12-01, from the user's "make them real world"; R-147's addendum): native's DuringSiege incidents (e.g. `incident_at_the_breach`) are staged in the siege camp, with the choice given by dialogue from the man involved. Native still rolls and picks them; the chosen line runs the native option's consequence. The incident list is `roadmap/R147_INCIDENTS_TABLE.md` (things-todo-wild).
- **Hook:** R-147's router (`claude/r-147-incident-router` 21411a20, switch `incidents_in_world`).
- **Registering:** `PhysicalIncidents.Route("trigger:DuringSiege", handler)` with `Func<Incident, Func<int, List<TextObject>>, bool>`. Register
  from our behaviour at each campaign start, because routes are cleared then.
- **Incidents covered:** besiegers_blues, water_supplies, mining, at_the_breach, and bloody_flux. bloody_flux is typed Illness,
  so register by the trigger key.
- **Handling one:** return true to own it, and queue it, since the handler runs inside native's hourly tick. Stage it in the
  camp, then call `resolve(i)` for the chosen option, or `resolve(-1)` to resolve it unseen.

## No battle summary (`battle_summary_in_world`, 0; the user 12-02: "I don't want the battle menu summary") -- built 12-02 (offline; `Gameplay/Battle/BattleSummary.cs`, rules `BattleReportRules` + xUnit, words `battlesummary` / `_off`)
**Player moment:** the last bandit breaks and runs. No panel comes up. My captain walks over, wiping his blade: "It's done,
my lord. We lost three, five more are hurt. We took eleven of them." I say "Chain them, they walk with the wagons." Behind
him my men are already stripping the dead.

**What shows now** (field fight, bandits, ambush, hideout raid, siege assault, sea fight; mapped 12-02):
| Native screen | From | Now |
|---|---|---|
| Scoreboard / end panel | `OpenWorldBattles.HoldForEndPanel` -> `BattleHudView.ShowEnd` (field, bandits, ambush, hideout) | shown |
| "encounter" menu (the aftermath's host) | `ApplyResult` / `SiegeAftermath.ShowEncounter` / `NavalFight.ApplyResult` | shown |
| Party loot screen (prisoners, freed men) | `PlayerEncounter.DoLootMembersAndPrisonersOfParty` -> `PartyScreenHelper.OpenScreenAsLoot` | shown |
| Item loot screen | `DoLootInventory` -> `InventoryScreenHelper.OpenScreenAsLoot` | in the world with `physical_loot` (LootField), else shown |
| Ship loot screen | `DoLootShips` -> `PortStateHelper.OpenAsLoot` | shown |
| Helped lord, captured lord, freed prisoner lord | `DoPlayerVictory` / `DoCaptureHeroes` / `DoFreeOrCapturePrisonerHeroes` -> map conversation | already a talk in the world |
| "Send troops" simulation scoreboard | `SimulationView` | shown |

**How native runs the aftermath** (PlayerEncounter, decompiled 12-02): the "encounter" menu's init calls
`PlayerEncounter.Update()`, which walks PrepareResults, ApplyResults, PlayerVictory, CaptureHeroes, FreeHeroes, LootParty,
LootInventory, LootShips and End. A stage that opens a screen or a talk sets `_stateHandled` and stops; when the screen
closes, the menu inits again and the walk goes on. End calls `Finish()`. Every outcome (casualties, XP, renown, relations,
prisoners, loot) is applied by these stages, so they all still run; only their screens are answered.

**The design** (all behind `battle_summary_in_world`; off, everything as now):
1. **No end panel:** `HoldForEndPanel` returns false, so the fight ends straight into its result.
2. **The "encounter" menu unseen** once the player's fight has a result: `SettlementPresence.IsHiddenVisitMenu` (the
   one hook every menu-hider already uses). Time keeps running, as for the other hidden menus.
3. **The aftermath stepped without the menu:** where a stage would open a screen, a prefix answers it as native's "take
   all" would, then a driver calls `PlayerEncounter.Update()` on the next tick (what the menu's re-init would do), until
   the encounter is finished.
   - **Prisoners and freed men** (`PartyScreenHelper.OpenScreenAsLoot` from the encounter): freed men join up to the
     party's size limit, and prisoners are taken up to the prison limit (native's models). The rest go free, as when
     native's screen is closed.
   - **Items** where LootField can't lay them out (no fallen recorded): into the party's inventory, as native's take-all.
   - **Talks** (helped, captured or freed lords) stay as they are: already in the world.
4. **The captain's report:** when the encounter has finished, the captain walks up and talks. He is the first companion
   in the player's host, else a veteran; he is the same man as Phase 2's (`SiegeByWord`'s pick).
   - **What he says:** "It's done, my lord. We lost {DEAD}, {WOUNDED} more are hurt. We took {PRISONERS} of them{ and
     freed {FREED} of ours}{; {GOODS} worth of their gear is in the packs}."
   - **The player's lines:** "Chain them, they walk with the wagons." (keep) / "Let the common men go." (releases this
     fight's non-hero prisoners) / "Good. See to the wounded." (keep).
   - **On a loss**, he doesn't come: the defeat menus are captivity's (cut list).
5. **Seen in the world (existing parts):** the dead and marks (BattleSites), looting into sacks (LootField,
   `aftermath_loot_sacks`), and prisoners in a column or wagon (`prisoner_column`, `party_prison_wagon`).

**Cut list (kept native behind the fallback):** the ship loot screen (fleet limits are the player's choice); the "Send
troops" simulation's scoreboard; the defeat and captivity menus; a siege's "town taken" choice (Phase 3).

**Test word** `battlesummary` (and `_off`, which must fail):
- **Setup:** a bandit band of ~15 within 300 m rides at the player's host of ~40; the player's men fight (`enemy_formations`,
  native AI); nothing forces the end.
- **Checks:**
  - 0 menu and 0 screen views from the end of the fight to the report;
  - the encounter finished;
  - prisoners in the roster equal native's take-all count;
  - XP and renown changed;
  - the captain's talk opened and his numbers match the MapEvent's;
  - "Let the common men go" empties this fight's prisoners.
- **Shot:** `battle_report`.

**Cost:** about 2 lane-days: 0.5 for steps 1-2, 0.75 for step 3 and its driver, and 0.75 for the report, the talk and the
test word. There is one game run pair, which can share its load with the D165 or siegealarm pairs. Frames: one menu check a
tick (already made) and one Update call for a few ticks after a fight; no steady cost, no memory.

**Risks, and the check that retires each:**
- **A screen answered wrongly loses loot or prisoners.** The test compares the counts with native's take-all.
- **A native stage I haven't read opens another screen.** The driver logs any screen opened while the switch is on.
- **The hideout's "send troops" wait menu.** It is native's own and stays as it is (cut list).
