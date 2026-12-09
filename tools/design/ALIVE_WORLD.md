# Alive world: more things to do, and a world that visibly lives (research and plan)

Status: 2026-10-18. Design only. Nothing here is built or run in game.

The user asked: "How can we make the world feel more alive with more things to do". This is the "Alive world" batch:
nine feature groups that put people at work, put chance meetings on the roads, give the player small jobs, fill the
taverns, hide places worth finding, run contests at fairs, let the land feed you, make the economy visible, and stage
a town's weddings, funerals and proclamations where you can see them.

**Inputs:**
- [GAMEPLAY_PLAN.md](../../GAMEPLAY_PLAN.md): the user's decisions (physical first, real-time, no loading screens,
  real-size parties, vanilla + War Sails, Harmony allowed) and the systems already built.
- [WISHLIST_WORLD.md](WISHLIST_WORLD.md) (routines, war marks, weather, wildlife, festivals, camp, survival, night,
  baggage), [WISHLIST_SOCIETY_WAR.md](WISHLIST_SOCIETY_WAR.md) (knowledge and news, messengers, dialogue,
  recognition, law, banter, parley, ambushes, properties, music), [WILDERNESS_DESIGN.md](../world/WILDERNESS_DESIGN.md)
  (inns, posts, forts, ruins, landmarks, campgrounds), [NEW_ASSETS.md](NEW_ASSETS.md) (buildings and animals to make)
  and [COMBAT.md](COMBAT.md) (action codes, new-animation route). The status notes are read from the integration
  branch `claude/integration-features` (2026-10-18), where most of the features named below live.
- The code on that branch, `CalradiaWorldEngine/src/Gameplay/*`: `Routines`, `Festivals`, `Wilderness`, `Wildlife`,
  `Baggage`, `Knowledge`, `Companions` (with `Deeds`), `Properties`, `WarMarks`, `Ambush`, `Roads`, `Weather`,
  `Survival`, `Camp`, `Society`, `People`, `Interiors`, `Arena`, `Hideouts`, `Raids`, `Quests`, `WorldMap`.
- The world's own tables in the game folder (read-only): `Modules\CalradiaWorldEngine\native_spots_cwe_naval_full.tsv`
  (105,517 spawn spots with their prefab names) and the wilderness sites.
- Game data, read-only: `Modules\*\ModuleData` (`action_types.xml`: 5,232 actions; `action_sets.xml`: 107 sets;
  items, monsters, `settlement_tracks.xml`, `spcultures.xml`) and `Modules\*\Prefabs` (6,158 prefab names; the
  animation points are in `SandBox\Prefabs\sp_editor_spawnpoints.xml`, `sp_editor_paired_spawnpoints.xml`,
  `sp_props_merchandise.xml`, `sp_props_furniture.xml`, `sp_props_boardgames.xml` and `NavalDLC\Prefabs\spawners.xml`;
  hand items in `Native\Prefabs\props_agent_carry_items.xml`).
- The decompiled v1.5.5 sources (`decomp155\` in session 179718f5's scratchpad: SandBox, CampaignSystem,
  MountAndBlade, Engine; **not** SandBox.View, the Gauntlet UI, StoryMode or NavalDLC, which were read as DLL symbols
  only). Names checked there are given as facts; anything else is marked **verify in the decompile**.

**Numbers used throughout** (from the docs above):
- A campaign day is ~47 real minutes, so **a campaign hour is ~2 real minutes**. A season is 21 days (~16.5 real
  hours).
- A foot party walks 1.4 m/s, ~3.9 km a day. The player runs 4-5 m/s and rides 10+ m/s. Towns are a median 3 km
  apart, any two settlements ~1 km; a 3 km leg is ~11 minutes on foot, ~5 riding.
- Budget: cwe_naval_full runs at 17-18 GB private on the 32 GB laptop; an agent costs 0.35-0.42 MB; the walker cap
  is 1,500; ~2,000 fighters at 30 fps is the battle budget (~12 ms per 1,000 fighters). Wilderness NPCs are capped at
  ~60 within 500 m. During a big battle, ambient systems hand their budget back (WISHLIST_WORLD 11).

---

## 0. Summary

### 0.1 What the world lacks today
The world already keeps hours (routines, curfew), market and feast days, inns and trading posts, wildlife, camps and
fatigue, news that travels, war marks, ambushes and roads. Three gaps make it still feel staged:
1. **Nobody works.** The world's settlement copies lost their `AnimationPoint` / `UsablePlace` / `Chair` scripts in
   the bake (WISHLIST_WORLD 0.2 fact 4), so the whole cast stands at its spots or strolls (`Townsfolk`). The wilderness
   "workers at work" stand too. The world's spot table still lists **6,982 work spots** in 374 settlements (farmers,
   woodcutters, fishers, washers, smiths, repairers), each a native prefab that carries its own animation.
2. **The road between settlements is empty of people.** Parties walk it (PartyPresence), but nothing *happens* there
   unless it is a battle or an ambush.
3. **There is little to do between battles** that isn't a native menu: no odd jobs, no games, no contests outside the
   tournament, nothing to find.

### 0.2 Verdicts

| # | Feature | Verdict | Effort (session-days) |
|---|---|---|---|
| 1 | Roadside encounters and events | **Go, director first.** One `Happenings` director spawns small scenes ahead on the road, out of view, from campaign state (looted villages, recent battles, deserter parties, deaths, feuds). Eight kinds; deserters are native parties already (`DesertersCampaignBehavior`). Native has ~103 written **incidents** (`IncidentsCampaignBehaviour`) shown as a map-screen popup the world never shows: the ones with a physical form become scenes, the rest show over the world. Every outcome is a Knowledge fact and a deed. | 11 |
| 2 | Visible work and life | **Go first: the biggest change for the least work.** Re-instantiate the native spot prefabs (which hold the `AnimationPoint`s; the decompile shows they work when created at runtime) at their world frames: farmers dig, smiths hammer, women wash clothes, without a world rebuild. Seasons pick the labour. The dog's mesh and action set are native; it lacks only a monster entry. | 9.5 |
| 3 | Odd jobs and notice boards | **Go after 1.** Native issues already cover escort, outlaws, deserters, poachers and deliveries; ours are short physical jobs, made as native issues (`IssueBase` + `QuestBase`) so they live in the quest scroll and saves: escort on foot, a gate shift, hunting, courier, bandit clearing, bounties. Boards advertise all of them. | 10 |
| 4 | Tavern life | **Go, native first.** Musicians (`MusicianGroup`) and board games (`MissionBoardGameLogic`) are native code that never runs in the world (Phase 4 item 5, ~1 day). The "brawl logic" is native `MissionFightHandler.StartFistFight`, which has no caller. A bard sings your deeds from `Deeds` and Knowledge. Arm-wrestling needs new clips; dice is new but small. | 13 |
| 5 | Discoverable places | **Go: the sites exist.** Wilderness already sited 60 ruins, 100 hill landmarks and 18 hermitages. Add discovery, lore, caches, lookouts and shrines, and marks on the traveller's map. Caves and old battlefields need the builder. | 10.5 |
| 6 | Festival contests | **Later, with fairs, and cheaper than it looks.** Native ships an archery contest (`TournamentArcheryMissionController`, `archery_target`) and a horse race (`TownHorseRaceMissionController`, checkpoints, laps) that nothing uses; port them as the arena tournament was. Wrestling is a fist-bout bracket until a grapple animation exists. | 7 |
| 7 | Fishing and foraging | **Go, small.** The fishing and pick-up animations exist at 279 + 1,596 world spots (`act_npc_villager_fishing` with `fishing_rod`, `act_pick_up_from_ground`). Fish (`fish`) and forage feed `Survival`'s food and fodder. | 5 |
| 8 | A visible economy | **Split.** Caravan pack loads (native `mule_load_a/b/c`, camel saddles) and market stalls that thin with supply (`TownMarketData.GetCategoryData`) are cheap; buildings rising over weeks need a scaffold kit per project and, for wall levels, the builder. | 8.5 |
| 9 | Life events in towns | **Go, crier first.** Proclamations by a town crier are the cheapest (621 `sp_notable_preaching_with_listeners` spots with `act_preacher`, and Knowledge has the facts). Weddings have native cutscene actions (`act_cutscene_wedding_male/female/priest`, `_crowd_01-05`); executions have the executioner pair and the native `gallows`. | 9 |

**Total: about 84 session-days** (about 86 by the three waves of section 12, which add a writing and regression
pass), plus the in-game test time that queues for the one game. About 8 of them are writing (encounter lines, lore,
songs), which can be AI-drafted and edited in parallel.

### 0.3 Shared foundations (built once, used by several features)

| Foundation | What it is | Used by | Effort (counted in the first feature that needs it) |
|---|---|---|---|
| **A1 `WorkPoints`** | Native animation points back in the world without a rebuild: for settlements and wild sites near the player, instantiate each work spot's own prefab (`sp_npc_farmer_digging` etc., from `native_spots_<world>.tsv`) at its frame, so its `AnimationPoint` script exists again, and send an agent with an `AgentNavigator` to it. Later, F3 (WISHLIST_WORLD) bakes the scripts and A1 reads them instead. Details in 2.3. | 2, 4, 7, 9 | 2.5 (feature 2) |
| **A2 `Happenings`** | One director for short scenes in the world (roadside events, life events, a brawl, a crier): a budget, the no-popping rules (WISHLIST_WORLD F5: spawn out of view or beyond 200 m, on navmesh only), cooldowns per kind and region, deterministic seeds per road segment and day, and a small saved record of outcomes. | 1, 4, 6, 9 | 1.5 (feature 1) |
| **A3 `Jobs`** | Short contracts with a giver, a place, a deadline, pay and a failure rule, written the native way: an `IssueBase` + `QuestBase` pair per job, offered through `CampaignEvents.OnCheckForIssueEvent` → `IssueManager.AddPotentialIssueData` (as `EscortMerchantCaravanIssueBehavior` does), saved through our own `SaveableTypeDefiner` (a unique base id; native uses 450000) with `[SaveableField]`s. So jobs sit in the quest scroll, the native issue line and saves. Notice boards list them. | 3, 6, 8 | 2 (feature 3) |
| **A4 Deeds and facts** | `Companions/Deeds` (session-only today: victories, defeats, raids, executions) becomes saved and gains kinds (helped pilgrims, saved a child, won a contest, a job done or failed). Every deed is also a Knowledge `Fact` (`FactKind.Deed`, `Importance.Local`), so it spreads by the parties and settlements that saw it, and the next town has heard. | 1, 3, 4, 6, 9 | 0.5 (feature 1) |
| **A5 Found places** | A saved set of places the player has found, drawn by `WorldMapView` as marks (new atlas cells for ruin, cave, shrine, lookout and old field, next to bake.py's `pin`, `cross`, `flame`), with their lore in a "Places" page of the quest scroll later. | 5, 1, 3 | 1 (feature 5) |

### 0.4 The rules every feature keeps
- **Physical first.** You meet things by walking up to them. A menu (a native inquiry) appears only for the choice
  itself, after you are there, and never as the way in.
- **Driven by the campaign.** Refugees come from a village that really was looted; a wounded man from a battle that
  really happened; a funeral for a lord who really died. Invented events (a lost child, pilgrims) are weighted by
  the place (near villages, on pilgrim roads, by day).
- **Nothing pops** (F5). Spawn out of view or beyond 200 m, onto the navmesh only (an off-navmesh spawn costs a
  whole-world search, ~26 s), and leave out of view. With `pop_view` (0 until its R1 pair; D069, D075; the user 11-27 "no
  visible pop in for anything") "beyond 200 m" is no longer enough: past 200 m a thing in the camera's view cone comes or
  goes only when it would be under 4 px tall at 1080 lines (the camera's real field of view: a rider about 550 m, a man on
  foot about 380 m, a deer about 300 m) or the land hides it (rays, at most 16 a tick). Every spawner that asks
  `PartyPresence.Hidden` gets it; animals lose their "past 380 m unseen", and bird flocks are placed and removed out of
  sight (Logic/PopView.cs, Party/PartyPresence.PopView.cs).
- **Budgets before beauty.** Every feature has a cap on agents and entities near the player, and gives it back when a
  battle starts.
- **Behind switches.** Each feature has a `battle_settings.txt` switch, off until its `play:*` test passes, as the
  rest of the mod does.
- **Native data first.** Gold, relation, crime, traits, renown, XP and items go through native actions
  (`GiveGoldAction`, `ChangeRelationAction`, `ChangeCrimeRatingAction`, `GainRenownAction`, `ItemRoster.AddToCounts`,
  `Hero.AddSkillXp`), or through the incidents' ready-made effects (`CampaignIncidentEffects`: GoldChange,
  TraitChange, MoraleChange, SettlementRelationChange, RenownChange, ChangeItemAmount, wounding or killing troops and more),
  so the clan screen, encyclopedia and saves stay native.

---

## 1. Roadside encounters and events

**Goal (user):** pilgrims, refugees, a broken wagon, a wounded soldier, deserters, a lost child, nobles duelling, a
funeral procession.

### 1.1 The player experience
Riding from Epicrotea to the next town, the player sees, half a kilometre ahead, a cart tipped by the road with a
man kneeling at its wheel. Nothing announces it. Riding up shows a "[F] Talk" prompt; the carter explains (the
native conversation over the world), and the choices are help, buy, rob or ride on. Help means getting off the horse
and holding the axle (the repair animation for 20-40 s), then the carter goes on his way. In the next town, a
townsman has heard "a stranger in a red cloak helped a carter on the Epicrotea road". A road should feel like it has
something on it every few minutes of riding, and less in a march column, but never twice the same thing in an hour.

### 1.2 The kinds

| Kind | Where and when (spawn rule) | Who and what you see | Choices | Outcomes |
|---|---|---|---|---|
| **Pilgrims** | On roads within 3 km of a shrine, hermitage or junction shrine (Wilderness hermitages, ROADS junction shrines); by day; more on a culture's feast day (`Festivals.HolyDay`) | 3-8 walkers in plain civilian clothes (the culture's `Villager`/townsfolk characters), one with a staff, walking toward the shrine; they kneel there when they arrive | Give alms (5-50 gold); walk with them to the shrine and pray; ask for news; ignore | Alms: Generosity trait XP and a deed; praying: party morale +2 (the native `RecentEventsMorale`, as the inn's round of drinks); news: pilgrims carry facts from far towns (they are a Knowledge holder seeded with the facts of the town they left days ago) |
| **Refugees** | From a village that is `Looted` (`Village.VillageState`) toward its `Bound` town, within its 8-17 looted days; more on the first two | 6-20 villagers (men, women, children) with a hand cart or a mule, slow; the old and the wounded sitting at the roadside when they rest | Give food (grain or any food from your goods); escort them to the town; take volunteers (1-3 men join as the culture's basic troop); turn them away; (if you raided the village) they recognise you | Food: relation +2 with the village's notables (`ChangeRelationAction.ApplyPlayerRelation`), a deed, Mercy XP; escort: they reach the town (Wilderness C's refugee camp fills); recognised raiders: they flee and the fact "the raider was seen" spreads (Society recognition) |
| **Broken wagon** | Any road, by day, more in rain and mud (`WeatherDirector`, mud); on trade routes between towns | A villager or a lone trader with a broken cart (native `bd_cartbroken_a-d`), a mule, sacks or crates of goods spilt (native `bd_sack_*`, `crate_*`, `caravan_scattered_goods_prop`) | Help mend it (a 30 s repair loop beside the wheel); buy their goods at a discount (the native trade screen on a small roster); rob them; ride on | Help: relation with the nearest town's merchant notable, a deed, some Engineering XP; buy: `InventoryScreenHelper.OpenScreenAsTrade` on the cart's roster priced from the nearest town's market (WILDERNESS 5.4's pattern); rob: the roster is yours, crime +5 in the realm if witnessed (Society `Law`'s witnessed-crime rule), Mercy and Honor down |
| **Wounded soldier** | Within 3 km of a battle site under 2 campaign days old (`WarMarks/BattleSites` reads `BattleWreckage`); by day or night | One man of a side that fought, lying or sitting by the road (native has no wounded-lying idle; the nearest are `act_dungeon_prisoner_lay_cycle`, `act_dungeon_prisoner_idle_exhausted`, `act_dungeon_prisoner_sitting_ground*`, `act_damage_bent_over`, and the dying poses `act_cutscene_main_hero_battle_death_*`, COMBAT 1.11), his troop's own equipment, a dead horse near | Tend him (a Medicine check, 20 s kneeling); give water and leave; take his gear; finish him | Tended: he joins your party as his troop type (or, of a lord at peace with you, goes home and that clan's leader gets relation +3); failed: he dies (Medicine XP all the same); his gear: loot, Mercy down; finished: Mercy down, crime if his realm is at peace with you. **Always:** he tells you who won the battle and who fell (the battle's facts, first-hand) |
| **Deserters** | **Native parties:** `DesertersCampaignBehavior` spawns 1-5 parties of 15-40 men (clan `deserters`, `BanditPartyComponent.CreateLooterParty("deserters_1", ...)`) from the routed and dead of a lord's defeated side, near villages out of the player's sight, after most land battles. They patrol, merge, and are aggressive (0.8-1). Ours adds smaller bands of 4-12 that split off a low-morale army on the march (`Army.Morale`), as the same clan | Men of the beaten side's own troop types (the roster *is* the routed men), in their gear, no banner; a band stops and calls out when it sees you rather than charging (a meeting talk before the native encounter) | Hire them (cheap, low morale; they may desert again); hand them over to their lord (a bounty, relation with him); fight; let them pass and ask what they fled | Hire: troops join, morale low; hand over: gold and relation with the army's leader; fight: the native encounter as an in-place battle (OpenWorldBattles); ask: a fact about the army's strength and whereabouts, first-hand (intel for the dialogue's "share intel", SOCIETY D.2) |
| **Lost child** | Within 300-900 m of a village, by day only, in good weather | A child (the culture's child character, as `CommonTownsfolkCampaignBehavior` builds them: `culture.TownsmanChild` and kin, monster suffix `_child`, action set `as_human_child` / `as_human_female_child`; **verify** the villager-child field) sitting or standing alone at a field edge or a wood (`child_idle_1-6`, `child_sit_idle_1-6`; the adult `act_scared_idle_*` may not exist in the child set: check with `CheckActionAnimationClipExists`) | Take the child home (it follows you: native `FollowAgentBehavior`, as quest followers do in `VisitMissionEvents`); point the way; ignore | Home: a parent runs out to meet you (an agent from the village cast), relation +3 with the village's notables, a deed that the village keeps for a long time (a Local fact with a long expiry); at dusk the child walks home alone, no reward |
| **Nobles duelling** | Two heroes at enmity (`CharacterRelationManager.GetHeroRelation` < -30), both lords or notables in the same town or castle, at its campground or gate field, by day; rare (once a week a region at most). Native's `incident_an_affair_of_honor` is the same idea as a popup | The two in their armour, with a second each and a ring of 6-15 onlookers (`act_duel_spectator_1-4`, `act_cheering_low_*`, `act_applaud_1-7`) | Watch (and bet with the seconds); step in to stop it (talk to each); second one of them; challenge the winner | Watch: the bout runs as the parley's duel (SOCIETY 6: both immortal, ends at a quarter of a champion's health; `PocketDuel` rules), and the loser is wounded (`Hero.HitPoints`); stop it: relation +5 with the one losing, -3 with the other, Honor up; second: relation +5 with yours, -5 with the other; challenge: you fight the winner on the same rules. The duel's result is a fact the region repeats |
| **Funeral procession** | After a hero or notable dies (`CampaignEvents.HeroKilledEvent`: victim, killer, `KillCharacterActionDetail`) whose home settlement is within 3 km of the player, 1-2 days later; for a looted village, its dead | 6-20 mourners walking slowly behind the body on a cart (`bd_cart_a-c` drawn by a mule through `Baggage/CartRig`, the body an `AgentVisuals` posed `act_wreckage_death_01` as BattleSites does: native has no bier, coffin or carry-a-bier action), from the keep or village to the burial place (the BattleSites kitbash grave: stone pile and log marker); at the grave the family kneel (`act_main_story_conspirator_kneel_down_*`; native has no grieving or crying action) | Bare your head and stand aside (stop and wait); walk with them to the grave; offer condolence to the heir; ignore (or ride through: they notice) | Standing aside or walking: relation +2 / +5 with the dead's clan (the heir), a deed; condolence: the native conversation with the heir if present; riding through: -2. The grave stays (section 9's funerals use the same scene in towns) |

### 1.3 Spawning rules (`Happenings`, foundation A2)
- **Look ahead on the road.** Every 5 s, the director looks at the road segments the player is on and heading for
  (`Roads/RoadNetwork`: `Segments`, `Points`, the spatial index) and picks a point **600-900 m ahead** along the road,
  out of the player's view cone, at least 250 m from any settlement's footprint and 150 m from an ambush site
  (`Ambush/AmbushSites`). Off road, the same rule uses the player's heading, for the kinds that allow it (lost child,
  deserters, wounded soldier).
- **How often.** A roll per road kilometre the player travels: 0.35 on T1-T2 roads, 0.25 on T3, 0.15 off road. A
  global cooldown of **6 real minutes** between encounters (2 on `alive_encounters=2`), and **1 campaign day per kind
  per 5 km region** (so one region never shows two funerals in a day). At most **1 live encounter** plus 1 leaving. So
  a rider meets something every ~5-8 minutes on a busy road, a march column every ~25-35 minutes.
- **Seeded.** The roll uses a hash of (segment, campaign day, kind), so a reload on the same road the same day meets
  the same thing (save-scumming is not rewarded) and a test is repeatable.
- **Weighted by the campaign.** Each kind has a base weight and multipliers from what is true nearby: a looted
  village within 4 km (refugees x6), a battle site within 3 km under 2 days (wounded x5), an army with low morale
  within 5 km (deserters x4), a death in the region (funeral: only then), a feast day (pilgrims x3), rain (broken
  wagon x2), night (only wounded, deserters and funerals by torchlight; `Torches`), war (pilgrims x0.5).
- **Out of view and away.** It is built when the point is out of view or over 200 m away, and it waits there. It is
  torn down when the player is over 1.2 km away and it is out of view, or 3 campaign hours after the player passed.
  Walking kinds (pilgrims, refugees, funerals) move along the road toward their goal at their pace even when the
  player turns back.
- **Not during:** an in-place battle near the player, an ambush being set or sprung, a siege, the player's own camp, a
  conversation or menu; inside settlements (life events, section 9, are the town version).
- **Saved:** only what lasts. A `HappeningsBehavior` `SyncData` keeps the outcomes (`kind, place, day, choice`) for a
  season, so a refugee family you fed can greet you in town, and the cooldown table. A live encounter is not saved;
  after a load it is rebuilt from the seed or not at all.

### 1.4 Systems and hooks
- **People:** cosmetic agents built as `SettlementPeople` builds the cast (`AgentBuildData`, the character's civilian
  equipment, `GetAgentSettlementColors`), from the culture of the nearest settlement: `Culture.Villager`,
  `VillageWoman`, children (`culture.TownsmanChild` and kin, as `CommonTownsfolkCampaignBehavior` builds them), the troop type of a battle's dead for the wounded
  soldier, the deserters' army's troop types. They talk through `InteractionHub` handlers with native dialogue lines
  (`CampaignGameStarter.AddDialogLine` / `AddPlayerLine`, as `Knowledge/AskDialogue` and `Wilderness/WildDialogue`
  do), each line's consequence calling the native action.
- **Party-backed kinds.** Deserters are native parties (`DesertersCampaignBehavior`), so PartyPresence already shows
  them; the encounter adds a meeting talk before their native bandit encounter (our dialogue lines on the bandit
  meeting, conditioned on the party's clan being `deserters`), the choices above, and the smaller splinter bands from
  marching armies (the same clan, through `BanditPartyComponent.CreateLooterParty`, so a fight is a native encounter).
  The quest version, "Extortion by Deserters" (`ExtortionByDesertersIssueBehavior`), is left native.
- **Choices** are native conversation options. Only the money step of "give alms" opens a small native inquiry for
  the amount.
- **Animations:** COMBAT 1.11's unused set (wounded, kneel, scared, cheer, spectator) and A1's work points placed on
  the spot (an `sp_npc_repair_set` beside the cart: `act_repair` with `hammer_wooden`; an
  `sp_npc_pick_up_from_ground_set` for gathering spilt goods: `act_pick_up_from_ground`). Pilgrims walk with the
  `as_human_villager_with_staff` walking set; refugees with `as_human_villager_carry_on_shoulder`,
  `_carry_front` and `_with_backpack` (the carried prop attached in code). Loose actions are played with
  `Agent.SetActionChannel` after a runtime check that the clip exists in the agent's set
  (`MBActionSet.CheckActionAnimationClipExists`).
- **Knowledge ties** (A4). Every encounter does two things to the knowledge layer:
  1. **It tells you something** with a source: the wounded soldier the battle, deserters the army, pilgrims and
     refugees the news of the towns they left (`KnowledgeBehavior.PlayerLearn(fact, "a pilgrim on the road")`).
  2. **It becomes news about you.** The choice is a `Fact` (`FactKind.Deed`, `Importance.Local`, the place, `Truth`
     true) held by the encounter's people, who carry it to where they were going (refugees to their town, pilgrims to
     the shrine's nearest settlement, the carter to the next market). `KnowledgeBehavior.Exchange` then spreads it as
     it does every fact. So the next town's people have heard, at the pace of the people who saw it.
  - Recognition (Society): a deed is pinned to you only if the witnesses recognised you (face, banner) or you gave
    your name; otherwise it is "a stranger in a red cloak". Fame (renown) makes it more likely.
- **Banter** (`Companions/Banter`): a companion with the matching trait remarks after the choice (merciful
  companions approve of tending the wounded; calculating ones of buying cheap). The lines join BanterLines' triggers.

### 1.5 Native incidents, made physical
Native v1.5.5 has an incident system (`TaleWorlds.CampaignSystem.Incidents`, `IncidentsCampaignBehaviour`): ~103
written events (`incident_*`) with options and effects. **They are a map-screen popup** (`MapState.NextIncident` →
`MapState.StartIncident` → `IMapStateHandler.OnIncidentStarted` → the Gauntlet `MapIncidentView`), so in our world
they are, as far as we know, never seen (**verify in game**: VANILLA_COMPLETENESS does not list them). They fire on
settlement and encounter edges, not while travelling: `LeavingVillage` / `LeavingTown` / `LeavingCastle`,
`LeavingEncounter`, `LeavingBattle`, `Entering*`, `WaitingInSettlement`, `DuringSiege`; a global cooldown of 8-15
days (`DefaultIncidentModel`).

- **The model:** an `Incident` has a title, description, trigger set, type, cooldown, a condition, and options
  (`AddOption(text, List<IncidentEffect>, condition, consequence)`); `InvokeOption(i)` applies the effects and fires
  `CampaignEvents.OnIncidentResolvedEvent`. Effects come from `CampaignIncidentEffects` (gold, trait, morale,
  settlement relation, renown, items, wounding or killing troops, building level, siege progress; group, select,
  custom; `WithChance(p)`). Mods can register their own with `IncidentManager.RegisterIncident`.
- **Build `PhysicalIncidents`:** a Harmony prefix on `MapState.StartIncident` (**verify** the signature) takes the
  incident:
  1. **Those with a physical form are staged as scenes** by A2, on the road just past the settlement the player
     left, and their native options become the conversation's choices (each choice calls `InvokeOption`, so the
     native text, effects and cooldowns stand). Candidates: `incident_broken_wagon` (section 1.2's wagon),
     `incident_an_affair_of_honor` (the duel), `incident_wedding_celebration` (a wedding party on the road),
     `incident_honor_the_slain_foe`, `incident_respect_for_the_slain` and `incident_no_time_to_mourn` (burying the
     dead after a battle, with BattleSites' graves), `incident_singing_for_supper` (a bard, section 4.8),
     `incident_job_offer` (a job, section 3), `incident_mad_dog` (a dog, once dogs exist), `incident_riddles_on_the_road`,
     `incident_cries_in_the_mist`, and the hunting and foraging ones (`incident_tempting_berries`,
     `incident_apples_from_heaven`, `incident_hunters_paradise`, `incident_the_deer_departed`,
     `incident_boar_in_a_thicket`: section 7).
  2. **The rest are shown over the world** as a native inquiry with the incident's text and options (the menu-only
     exception: camp life, illness, fief management and money matters have no physical form), so the writing is not
     lost.
- **Our own kinds** (pilgrims, refugees, wounded soldier, lost child, funeral) can also be registered as incidents
  with `RegisterIncident`, to reuse the effects and the cooldown model; they are still spawned by A2 on the road,
  since no native trigger fires while travelling.
- **Cost:** 1 day (the prefix, the inquiry fallback, five scene mappings); each further physical mapping is ~0.25 day.

### 1.6 Assets
- **Native:** every person (culture characters and troops), carts (`bd_cart_a-c`, `bd_cartbroken_a-d`, `bd_hay_cart_*`),
  goods (`bd_sack_*`, `bd_barrel_a`, `crate_*`, `caravan_scattered_goods_prop`, `villager_scattered_goods_prop`),
  mules, the dead horse pose (`act_horse_fall_right_continue`), staffs and torches (native `torch`).
- **Kitbash:** the funeral cart (a native cart through `CartRig` with a posed body) and the grave (BattleSites' stone
  pile and log marker).
- **New (NEW_ASSETS cross-reference):** the **wayside chapel and cross** (NEW_ASSETS 1.1, priority 7) gives pilgrims a
  better goal than the Empire-only `empire_house_shrine_a`; a **hand cart** and a **coffin or bier** are not in the
  catalogue and not native: add them as small structures (1-2k tris). The **dog** follows refugees and shepherds once
  it has a monster entry (its mesh is native, section 2.5). A pilgrim's hat and badge (a reskinned native hood) is
  optional.

### 1.7 Performance budget
- One live encounter: 1-20 agents (refugees and funerals are the largest), +7 MB at most, inside the wilderness
  NPC cap of 60 within 500 m. 5-40 props.
- The director: a road look-up every 5 s and a few rolls: under 0.05 ms a frame on average.
- Saved data: a few hundred outcome rows a season, a few KB.

### 1.8 Effort: 11 days
- A2 `Happenings` (look-ahead, rolls, seeds, cooldowns, build and tear-down): 1.5;
- A4 deeds saved and as facts: 0.5;
- the eight kinds: pilgrims 0.75, refugees 1, broken wagon 0.75 (the incident's text), wounded soldier 1,
  deserters 0.75 (native parties), lost child 0.75, duel 1.5 (reuses the parley bout), funeral 1;
- native incidents made physical (1.5): 1;
- writing (lines for eight kinds x choices x cultures, AI-drafted, edited): 1;
- test: 1 (shared with section 9's procession code).

### 1.9 Test plan: `play:roadside`
`livingnew town_EN1 1 play:roadside` with `alive_encounters=2`:
1. Force each kind in turn on the road out of Epicrotea (`Happenings.Force(kind)`): it is built ahead, out of view,
   every agent on the navmesh; none appears in view (the F5 check the routines test uses).
2. Ride up and take each choice by script (the conversation option by id): gold, relation, crime, items and
   troops change by the native numbers; the deed fact exists with the right holders.
3. Ride on to the next town and enter it: the deed is among what the town has heard (`HeldBy(settlement)`), once the
   encounter's people arrive.
4. A looted village (forced with `ChangeVillageStateAction`) raises refugees on its road; a forced battle site raises
   a wounded soldier; a forced hero death raises a funeral.
5. Reload the save on the same road: the same seed gives the same encounter.
6. Native incidents: leave a village with an incident forced (`IncidentManager.TryInvokeIncident` with the trigger,
   or the incident set on `MapState.NextIncident`): a mapped one (`incident_broken_wagon`) is staged on the road and
   its option's effects apply through `InvokeOption`; an unmapped one shows as an inquiry over the world.
7. Memory and frame time over a 20-minute ride with encounters every few minutes: no drift beyond the soak's.

---

## 2. Visible work and life

**Goal (user):** seasonal farming, shepherds, woodcutters, river fishermen, millers, smiths, children, dogs, laundry.

### 2.1 The player experience
Ride into a village at 08:00 in late summer and men are swinging scythes in the field, a woman is beating washing
at the stream, the smith's hammer rings, a boy runs with a dog, and the flock is being driven out with its shepherd.
At dusk they walk home and the fields are empty. In winter the same village chops wood and mends its roofs. In a
town, the cooper hammers, porters carry sacks, a cleaner sweeps the steps. None of this asks anything of the player,
but it makes every place look lived in, and the seasons visible.

### 2.2 What exists
- **The spots.** The world's spot table (`native_spots_cwe_naval_full.tsv`) keeps every spawn prefab's frame and
  name. Work and life spots, map-wide (count, prefab):

  | Work | Spot prefabs (count in the world) |
  |---|---|
  | farming | `sp_npc_farmer_digging` 496, `sp_npc_farmer_scythe_using` 129, `sp_npc_villager_pitchforking` 140, `sp_npc_farmer_bush_cutting` 209, `sp_npc_farmer_bush_cutting_while_stand` 184, `sp_npc_villager_shoveling` 251, `sp_villager_filling_cart` 44 |
  | wood | `sp_villager_woodcutter` 188, `sp_npc_villager_lumberjack` 86 |
  | water | `sp_npc_villager_fishing` 279, `sp_fishnet_repairer` 43, `sp_villager_sitting_on_dock` 111, `sp_villager_sitting_on_beach` 97, `sp_villager_shipyard_repair` 86 (+ `_02` 39), `sp_shipyard_worker` 37 |
  | laundry and cleaning | `sp_npc_villager_cloth_washing` 163, `sp_villager_washing_floor` 46, `sp_npc_clean_wall_set` 298, `sp_cleaner` 62 |
  | crafts | `sp_blacksmith_with_smithing_machine` 189, `sp_npc_villager_leather_cleaning` 111, `sp_sitting_sharpening` 40, `sp_npc_repair_set` 1,458, `sp_npc_repair_upside_set` 668, `sp_npc_villager_working_while_stand(_2)` 429 + 1,126, `sp_npc_merchant_working(_stand)` 153 + 119, `sp_armorer_working` 10, `sp_weaponsmith_working` 8, `sp_merchant_grilling` 2 |
  | animals | `sp_npc_horse_grooming` 22; the herd props `sp_sheep` 8,504, `sp_cow` 1,065, `sp_hog` 1,088, `sp_chicken` 2,811, `sp_goose` 974 (`native_props`) |
  | life | `sp_npc_eating_apple` 616, `sp_npc_eating_alone` 30, `sp_sit_on_the_ground` 832, `sp_npc_sit_feet_dangle` 81, `sp_npc_sit_on_fence_wait` 92, `sp_villager_arms_on_fence_idle` 146, `sp_npc_sleep` 92, `sp_guard_sit_and_nap` 80, `sp_npc_storyteller` 1,107, `sp_npc_audience_trio` 576, `sp_npc_dancing_with_audience` 580, `sp_npc_soldiers_practicing` 426, `sp_npc_combat_training` 138, `sp_npc_beggar_sitting` 465 / `_standing` 339, `sp_notable_sitting_and_reading` 87 |

  Villages alone hold 1,887 of them (repair 674, digging 234, fishing 111, bush cutting 208, woodcutting 106,
  shovelling 73, washing 66, scything 61, pitchforking 61, leather 42), towns 3,123 and castles 1,972.
- **What they are.** Each `sp_*` spot is a native prefab (`SandBox\Prefabs\sp_editor_spawnpoints.xml` holds ~300
  `AnimationPoint` scripts, `NavalDLC\Prefabs\spawners.xml` 16 more) under a `UsablePlace`, whose `AnimationPoint`
  (SandBox's `SandBox.Objects.AnimationPoints.AnimationPoint : StandingPoint`) names its `ArriveAction`,
  `LoopStartAction`, `PairLoopStartAction`, `LeaveAction`, `RightHandItem` / `LeftHandItem` (prefab names from
  `Native\Prefabs\props_agent_carry_items.xml`, or item ids), `PairEntity` / `GroupId` for pairs and
  `MinWaitinSeconds` / `MaxWaitInSeconds` (30-120 s). The bake kept the prefab's *name* and frame but not the script.
  The loops and items of the main ones are in section 2.7.
- **Code today.** `Townsfolk` strolls 30/10/15 civilians per settlement between `sp_npc_*` spots; `RoutineDirector`
  sets the crowd by the hour (`Festivals.CrowdScale`); `SettlementPeople` spawns the native cast, who stand;
  `WildernessLife` shows workers at mills and working sites by day, standing; `WildlifeLogic` shows village herds
  grazing and fleeing.

### 2.3 Foundation A1: `WorkPoints`
**The idea:** the spot prefab is the animation. Instantiate it again, at runtime, at the frame the table already has,
and the native `AnimationPoint` comes back with its actions and items; then let an agent use it.
1. For each settlement or wild site within **400 m** of the player (the stream radius is 2.5 km; work is only worth
   showing close), read its work spots from the table (they are already read per settlement for the cast).
2. Instantiate the spot's prefab at the frame: `GameEntity.Instantiate(scene, prefab, frame, callScriptCallbacks:
   true)`, spread over frames (≤ 10 a frame), as `WildernessLife` and `PlayerCamp` place their props. **Checked in
   the decompile:** `MissionObject.OnPreInit` registers a runtime object (`Mission.AddActiveMissionObject`, a
   created-at-runtime id) and `OnInit` sets the `AnimationPoint` up, so it works without `MissionAgentHandler`. What
   is lost is only `MissionAgentHandler.GetAllProps`' tag table, built once at start: wandering NPCs never pick a
   runtime point by themselves, so A1 targets each point explicitly.
3. **Every worker needs a `CampaignAgentComponent` with an `AgentNavigator`.** The point's hand items are attached
   only through it (`AnimationPoint.AddItemsToAgent`: an item id is equipped and wielded; a prefab name goes through
   `AgentNavigator.SetPrefabVisibility` → `Agent.AddSynchedPrefabComponentToBone(prefab, bone)`), and without it the
   items are silently skipped; worse, `PairTick` → `SetAgentItemsVisibility` dereferences the navigator, so a paired
   point (repair sets, conversation pairs, drunk pairs) **throws** for an AI user without one. `SettlementPeople`
   doesn't give the cast navigators today (GAMEPLAY_PLAN's board-game notes say the same), so A1 adds them to the
   agents it uses.
4. Send the agent: `AgentNavigator.SetTarget(usableMachine)` (the campaign AI path: `IDetachment.AddAgent`, the
   machine's `UsablePlaceAI`; it walks there and uses the point), or, for a spawn out of view, place it on the frame
   and `Agent.UseGameObject(point)`. `StopUsingGameObject` plays the `LeaveAction` and re-wields weapons.
5. **Fallback** for a point that misbehaves: play its loop ourselves, `SetActionChannel(0, loop)` on an agent at the
   frame, with the hand prefab through `Agent.AddSynchedPrefabComponentToBone`.
6. Tear down with the settlement (or past 500 m): stop using, remove the agent and the entity.

Later, when F3 (WISHLIST_WORLD) bakes the scripts into the world, step 2 is skipped and A1 reads the baked points.
A1 also gives `RoutineDirector`'s "part 2" (people walking to work) its points, and section 4 its tavern chairs.

### 2.4 The calendar: who works where, when
`WorkCalendar` (static data in code) maps each spot prefab to the hours and seasons it is used, and the share of its
spots to fill:

| Labour | Spots | Season (`CampaignTime.GetSeasonOfYear`) | Hours |
|---|---|---|---|
| ploughing and digging | farmer_digging, shoveling | spring (sowing), autumn (ploughing) full; summer a third; winter none | 06-18 |
| scything, pitchforking, carting | scythe_using, pitchforking, filling_cart | late summer (hay, harvest) and early autumn | 06-19 |
| hedging and bush cutting | bush_cutting(_while_stand) | autumn and winter | 08-16 |
| woodcutting | woodcutter, lumberjack | all year, full in autumn and winter | 07-17 |
| fishing and nets | villager_fishing, fishnet_repairer, sitting_on_dock | spring to autumn; nets mended in winter | dawn and dusk most, some all day |
| laundry | cloth_washing, washing_floor | all but deep winter | 08-14, more on the day before market day |
| smithing and crafts | blacksmith_with_smithing_machine, leather_cleaning, sharpening, repair sets | all year | 07-19 (smiths), repairs by day; after a raid more repairs (`VillageScars` 0.2-0.7) |
| idling and life | eating_apple, sit_on_the_ground, storyteller, audience, sit_on_fence | all year | midday rest 12-13, evenings 18-21 |

- Native has **no hoe, rake, sowing, planting, harvesting or milling action**: digging (`act_npc_farmer_digging`
  with `digging_axe`) stands for ploughing and sowing, the scythe and the pitchfork (which plays
  `act_npc_villager_shoveling` with `pitchfork`) for hay and harvest, `act_filling_cart_loop` (with `carrot`) for
  loading the crop. Fields with `bd_plough_a/b/c` and `bd_hay_cart_a/b` props show the season's work (props placed at
  the field's work spots by season).
- The **share filled** follows the settlement's prosperity (`Town.Prosperity`, a village's `Hearth`) and the crowd
  curve (`Festivals.CrowdScale`), and drops to none in a `Looted` village, in a settlement under siege
  (`SiegeTransition` sends people indoors) and in heavy rain or a blizzard (`WeatherDirector`; the native town
  spawner uses x0.15 and x0.4).
- **Feast days:** no field work; more eating, dancing and storytelling. **Market day mornings:** more carting into
  town.
- **Season look:** the work is the main seasonal sign until seasons are re-driven (WISHLIST_WORLD 3).

### 2.5 The people
- **Who:** workers are the settlement's own people, so nothing is doubled: in villages, the `Townsfolk` walkers are
  re-assigned (a stroller walks to a free work point and uses it, then strolls again), topped up to the calendar's
  count from `Culture.Villager` / `VillageWoman` characters; in towns, the native cast of shop workers and townsfolk
  takes the craft points; at wild sites, `WildernessLife`'s workers use the points of their site's template.
- **Walking to work:** at dawn, workers come out of a house door (the `Townsfolk` door path) and walk to the fields;
  at dusk they walk back and fade at the door. Within the village footprint first; the wilderness working sites
  300-900 m out (WILDERNESS 3.2) get their own workers from the village.
- **Children:** native spawns children only in a **town centre** by day, without heavy rain or blizzard
  (`CommonTownsfolkCampaignBehavior.AddPeopleToTownCenter`: ~5% of the `npc_common_limited` points, male and female
  children and teenagers from `culture.TownsmanChild` and kin, monster suffix `_child`, action set `_child`, given
  `AddOutdoorWandererBehaviors`, which needs an `AgentNavigator`). Villages get their own children the same way (by
  day, ≤ 6). Play: two or three chase one another between spots at a run (`SetScriptedPosition` with run speed, as
  `WildlifeLogic` drives animals), argue (`anim_kid_a_argue` / `anim_kid_b_argue`), sit (`child_sit_idle_1-6`), or
  follow a dog. None at night or in rain.
- **Shepherds:** `WildlifeLogic`'s village herds gain a herder: at dawn the flock walks out to pasture 200-500 m from
  the village with one shepherd walking behind it in the native **`as_human_villager_with_staff`** walking set (and its
  `as_human_female_` twin); at dusk it comes back. Steppe horse herds get one or two riders (WISHLIST_WORLD 4, steppe
  herds). The herd's flight rule spares its own herder. Native has no shepherd action as such.
- **Dogs:** native ships the parts but not the dog. The `as_dog` action set (`dog_idle`, `dog_idle_a`, the horse-style
  walk and run) and the `dog` **mesh** (item `dog` in `SandBoxCore\ModuleData\items\horses_and_others.xml`) exist, and
  `sp_dog` / `sp_cat` spawn prefabs (`AnimalSpawnSettings`) are in `Native\Prefabs\editor_spawnpoints.xml`, but the
  `dog` and `cat` items point at **`Monster.hog`** and no dog monster exists (`Native\ModuleData\monsters.xml` has
  human, horse, camel, mule, cow, goose, chicken, hog, sheep). So: a `dog` monster entry in our ModuleData on the dog
  skeleton and `as_dog` (its bone names dumped as `play:wildlife` does the hare's), and the item re-pointed to it
  (**verify** that the `dog` mesh is skinned to the dog skeleton; NEW_ASSETS 2.3's new mesh is then not needed). Dogs
  then: one or two per village by the houses (at the `sp_dog` props' frames where the spots table has them), one with
  each shepherd, one with a lord's hunting party. **Sound:** native dog foley is only `idle`, `idle_2` and `pant`, plus
  the `event:/mission/ambient/shybient/distant_dogs` bed; there is **no bark**, which "barks at strangers"
  (recognition, SOCIETY 3) would need as a new sound.
- **Millers:** native has no milling action. The wilderness mills (62 sited) get a miller carrying a sack (the
  `as_human_villager_carry_on_shoulder` walking set with the `sack` prop on the shoulder) between the mill and a cart,
  and `bd_mill_flour_sack` / `bd_mill_flour_sack_desk_a/b` by the door; the sail or wheel turns (the native `WindMill`
  script on `sturgia_windmill_fan_a_open` and on `battania_watermill`; **verify** that the bake keeps it, since the
  bake strips scripts; if not, A1 re-instantiates the fan prefab too); the `event:/mission/ambient/detail/building/windmill`
  emitter.
- **Smiths:** `sp_blacksmith_with_smithing_machine` (`SandBox\Prefabs\sp_props_merchandise.xml`, a `SmithingMachine`)
  plays `act_smithing_machine_anvil_start` and `_part_1` to `_5` with `blacksmith_hammer` and `blacksmith_sword`;
  native foley `event:/mission/movement/foley/blacksmith/01-05` and `.../blacksmith/bellows`, the
  `event:/mission/ambient/area/workshop_smithy` bed, and `blacksmith_flame` for the forge. Carpenters:
  `shop_prop_merchantcarpenter_a` (`act_wood_workshop_idle_part_01/02` with `drawknife` / `hammer_metal`).
- **Laundry:** `sp_npc_villager_cloth_washing` (`act_npc_villager_cloth_washing`) at the village's water; washing hung
  out on dry days with the native **`bd_cloth_hanging_a/b/c/e/g`** and `bd_cloth_hanging_rope` (placed between houses
  near the washing spots, taken in when it rains); `sp_villager_washing_floor` (with `bucket_empty`) and
  `sp_cleaner` (`act_citizen_cleanup` with `cleaner_broom`) in towns.
- **Sounds come with the work:** native villager foley exists per task (`event:/mission/movement/foley/villager/`
  `villager_digging_01/02`, `villager_scythe_using`, `villager_bush_cutting`, `villager_lumberjack`,
  `villager_cloth_washing`, `villager_shoveling`, `villager_making_hay`, `villager_leather_tanning`, `villager_fishing`,
  `villager_horse_grooming`; `.../shipyard_worker/villager_sawing`). **Verify in game** whether the clips fire them
  themselves (sound codes in the clip data) or whether A1 must play them on the loop's beat.

### 2.6 Assets
- **Native:** every spot prefab and its hand items; the herd animals; the dog's mesh and action set (a monster
  entry is ours); mills and their scripts; `blacksmith_props`, `blacksmith_flame`; carts, sacks, ploughs, hay carts;
  washing on lines (`bd_cloth_hanging_*`); the carry walking sets.
- **New:** a **dog bark** sound (native has none); the **ox with a yoke** (NEW_ASSETS 2.3) for ploughing teams and
  carts; **goat** for upland herds; **beehives** and the **charcoal clamp** (NEW_ASSETS 1.1: native has only a beehive
  *sound* emitter, `event:/mission/ambient/detail/beehive`) for working sites; a **scarecrow** (none native, small).
  NEW_ASSETS 2.3's new dog mesh drops off the list if the native `dog` mesh is skinned to the dog skeleton. None of
  these blocks the first cut.

### 2.7 Native animation points and actions to use
From `SandBox\Prefabs\sp_editor_spawnpoints.xml` (S), `sp_props_merchandise.xml` (M) and `NavalDLC\Prefabs\spawners.xml`
(N); actions in `Native\ModuleData\action_types.xml`; hand items in `Native\Prefabs\props_agent_carry_items.xml`
(R = right hand, L = left).

| Spot prefab | Loop action | Hand items | Use |
|---|---|---|---|
| `sp_npc_farmer_digging` (S) | `act_npc_farmer_digging` | R `digging_axe` | ploughing, sowing, ditching |
| `sp_npc_farmer_scythe_using` (S) | `act_npc_farmer_scythe_using` | R `farmer_scythe` | hay, harvest |
| `sp_npc_villager_pitchforking` (S) | `act_npc_villager_shoveling` | R `pitchfork` | hay, harvest |
| `sp_npc_villager_shoveling` (S) | `act_npc_villager_shoveling` | R `shovel` | muck, ditches, building sites |
| `sp_npc_farmer_bush_cutting(_while_stand)` (S) | `act_npc_farmer_bush_cutting(_while_stand)` | R `farmer_sickle` | hedging, gleaning |
| `sp_villager_filling_cart` (N) | `act_filling_cart_loop` + a partner on `act_listen_1` | R `carrot` | loading the crop |
| `sp_villager_woodcutter` (N) | `act_villager_sawing` | R `woodcutter_a` | woodcutting |
| `sp_npc_villager_lumberjack` (S) | `act_npc_villager_lumberjack` | R `lumberjack_axe` | felling |
| `sp_npc_villager_fishing` (S) | `act_npc_villager_fishing` | R `fishing_rod` | fishing (section 7) |
| `sp_fishnet_repairer` (N) | `act_fishnet_repairer_idle` | — | nets in winter |
| `sp_sitting_sharpening` (N) | `act_fishnet_sharpening_knife_idle` | R `stick`, L `knife` | gutting, whittling |
| `sp_villager_sitting_on_dock` / `_on_beach` (N) | `act_villager_sitting_on_dock`, `act_villager_sitting_on_beach_*` | — | idling at the water |
| `sp_villager_shipyard_repair(_02)`, `sp_shipyard_worker` (N) | `act_shipyard_worker_repair_loop(_2)`, `act_shipyard_worker_idle` | R `hammer_metal` | boats at ports |
| `sp_npc_villager_cloth_washing` (S) | `act_npc_villager_cloth_washing` | — | laundry |
| `sp_villager_washing_floor` (N) | `act_villager_washing_floor` | L `bucket_empty` | scrubbing |
| `sp_cleaner` (S) | `act_citizen_cleanup` | R `cleaner_broom` | sweeping |
| `sp_npc_clean_wall_set` (S, paired) | `act_clean_wall_on_*_side(_and_talk)` | R `rag_for_cleaning_animation` | town houses |
| `sp_npc_villager_leather_cleaning` (S) | `act_npc_villager_leather_cleaning` | R `rag_for_cleaning_animation` | tanning |
| `sp_npc_repair_set` / `_upside_set` (S, paired) | `act_repair`, `act_repair_upside`, `_and_talk_*` | R `hammer_wooden` | repairs, rebuilding after raids (`VillageScars`), building sites (8.4) |
| `sp_blacksmith_with_smithing_machine` (M) | `act_smithing_machine_anvil_start`, `_part_1..5` | R `blacksmith_hammer`, L `blacksmith_sword` | smiths |
| `shop_prop_merchantcarpenter_a` (M) | `act_wood_workshop_idle_part_01/02` | R `drawknife` / `hammer_metal` | carpenters |
| `sp_wood_workshop(_b)` (N) | `act_wood_workshop_idle_part_01/02` | R `wood_load` / `blacksmith_hammer` | wood yards |
| `sp_npc_horse_grooming` (S) | `act_npc_horse_grooming` | R `horse_brush` | stables, inns |
| `sp_npc_villager_working_while_stand(_2)` (S) | the same names | — | general work at a bench |
| `sp_weaponsmith_working`, `sp_merchant_working`, `sp_armorer_working` (S) | `act_table_top_work` | — | shops |
| `sp_merchant_grilling` (S) | `act_bartender_meat` | R `tavernkeeper_spatula` | street food |
| `sp_npc_eating_apple` / `sp_npc_eating_alone` (S) | `act_eating` / `act_sit_eating_1` | R `apple` / `foods_cured_ham_leg` | the midday rest |
| `sp_sit_on_the_ground`, `sp_npc_sit_on_fence_wait`, `sp_npc_sit_feet_dangle`, `sp_villager_arms_on_fence_idle` | `act_sit_idle_on_floor_1`, `act_sit_fence_loop`, `act_sit_fence_front_loop`, `act_villager_arms_on_fence_idle` | — | idling |
| `sp_npc_storyteller` (S, paired) | `act_gossip_2` + `act_listen_1` | — | evenings |
| `sp_notable_preaching_with_listeners` (S, paired) | `act_reader` / `act_preacher` + listeners | R `pen`, L `schoolbook` | the crier (9.2), preachers |
| `sp_npc_dancing_with_audience` (S, paired) | `act_dance_norse` + `act_applaud_1` x7 + `act_play_bodhran_sitting` / `act_play_kemane_sitting` | instruments | feasts, weddings |
| `sp_npc_beggar_sitting` / `_standing` (S) | `act_sit_beggar_idle` / `act_sit_beggar_beg`, `act_beggar_idle` | — | shortages (8.3) |
| `sp_npc_soldiers_practicing`, `sp_npc_combat_training` (S) | talk pairs with win / lose messages | — | castles' yards |

Walking-carry sets (`Native\ModuleData\action_sets.xml`, each with an `as_human_female_` twin):
`as_human_villager_carry_on_shoulder`, `as_human_worker_carry_wood_on_shoulder`,
`as_human_villager_carry_bucket_on_lefthand`, `as_human_villager_carry_fish_buckets`, `as_human_villager_carry_axe`,
`as_human_villager_carry_front(_v2)`, `_carry_right_side`, `_carry_right_hand`, `_carry_right_arm`,
`_carry_over_head(_v2)`, `as_human_villager_with_backpack`, `as_human_villager_with_staff`. The carried prop is
attached in code (carry props: `sack`, `wood_load`, `bucket_filled`, `fish_basket`, `hanging_fishes`, `carry_sticks`,
`_to_carry_bd_basket_a`, `_to_carry_foods_basket_apple`, `_to_carry_kitchen_pitcher_a`, `_to_carry_merchandise_hides_b`
and more). These give porters, millers, water carriers and fishwives walking between points: `Agent.SetActionSet`
(**verify** the call and that the set's locomotion is used while scripted to walk) plus the prop on the hand or
shoulder bone.

### 2.8 Performance budget
- **Agents:** an agent at an animation point costs the same memory as a stroller (0.35-0.42 MB) but less AI: it does
  not path. The budget is **re-assignment first**: the visited settlement's people work instead of strolling. New
  agents only top up villages to the calendar's count: **≤ 25 workers per village, ≤ 40 per town within 400 m, ≤ 80
  in total**, +30 MB at most. Children ≤ 6 per settlement; shepherds 1-2 per herd; dogs ≤ 4 per settlement.
- **Entities:** re-instantiated spot prefabs, a point and 1-3 small children each: ≤ 300 near the player, a few MB.
- **Animation:** a looping action is engine skeleton work, ~0.01-0.02 ms per agent; 80 workers ~1-1.5 ms
  (**measure**). Beyond 150 m, workers can drop to a held pose (no channel updates) or be culled, as the far LOD.
- **Frame time:** placement ≤ 10 entities a frame; A1's use calls are once per worker.

### 2.9 Effort: 9.5 days
- A1 `WorkPoints` (runtime points, navigators, the fallback, tear-down; a 0.5-day spike first on one village): 2.5;
- `WorkCalendar` and the routine hooks (dawn walk-out, dusk walk-home): 1.5;
- towns' crafts and the wild sites' workers: 1;
- shepherds and herds out to pasture: 1;
- dogs (monster entry on the native mesh and `as_dog`, follow; a bark sound is new): 1;
- children at play: 1;
- porters and millers (carry sets), smiths', laundry and sound details: 0.5;
- test: 1.

### 2.10 Test plan: `play:worklife`
`livingnew town_EN1 1 play:worklife`, clock forced:
1. A village near Epicrotea at 08:00 in summer, then autumn, then winter: the calendar's spots are filled, each worker
   is in its loop action (`agent.GetCurrentAction(0)` is the point's loop) with its hand item, on the navmesh.
2. 18:00: workers walk to doors and leave; none fades in view.
3. A `Looted` village (forced): nobody works; after `SettlementHitPoints` 0.5, repairers work.
4. A town: the smiths and crafts are in use; the herd goes out with its shepherd at dawn and comes back at dusk.
5. Frame time with a full village and town in view, against the routines test's figure; memory over three passes.
6. The A1 spike's own check: one runtime `AnimationPoint` used by one agent with a navigator, its loop and hand
   item logged; one paired point (`sp_npc_repair_set`) used by two agents without an exception.

---

## 3. Odd jobs and notice boards

**Goal (user):** caravan escort on foot, gate guard duty, hunting contracts, courier jobs, bandit clearing, bounties.
Pay, timing and failure.

### 3.1 The player experience
On the wall by a town's gate (and at inns and village wells) a board holds a few pinned notices. Walking up shows
"[F] Read the notices"; the notices are short and in the world's voice ("Wanted: men to walk with Haldric's mules to
Ortysia. Two denars a league. Ask at the Grey Horse."). Taking one points you to a person; the job itself is always
done in the world: walking beside mules, standing at a gate, hunting in a wood, riding with a sealed letter. Jobs are
small, start-of-career money and a way to learn the land; their pay scales with the region's prosperity and with
how far and how dangerous.

### 3.2 Where jobs come from
- **Native issues first.** Notables already give issues that are jobs: escort (`EscortMerchantCaravanIssueBehavior`,
  `CaravanAmbushIssueBehavior`), outlaws and bandits (`MerchantNeedsHelpWithOutlawsIssueQuestBehavior`,
  `NearbyBanditBaseIssueBehavior`, `LandLordCompanyOfTroubleIssueBehavior`), deserters
  (`ExtortionByDesertersIssueBehavior`), hunting (`MerchantArmyOfPoachersIssueBehavior`), deliveries
  (`HeadmanNeedsGrainIssueBehavior`, `HeadmanNeedsToDeliverAHerdIssueBehavior`, `VillageNeedsToolsIssueBehavior`,
  `ArmyNeedsSuppliesIssueBehavior`, `LordNeedsHorsesIssueBehavior`), labour (`LandLordNeedsManualLaborersIssueBehavior`),
  captures (`LordWantsRivalCapturedIssueBehavior`). VANILLA_COMPLETENESS lists which already run in place. A notice
  board **advertises** them: a notice per open issue in the settlement and its bound villages
  (`Campaign.Current.IssueManager`; **verify** the per-settlement query), pointing at the notable. The native flow is
  unchanged.
- **Our jobs (A3)** fill what native lacks, written exactly as a native issue: a `CampaignBehaviorBase` listening to
  `CampaignEvents.OnCheckForIssueEvent(hero)` calls `IssueManager.AddPotentialIssueData(hero, new
  PotentialIssueData(onSelected, typeof(TheIssue), IssueFrequency.X))`; the `IssueBase` subclass has the giver's
  brief and acceptance texts, conditions and time-out; its `GenerateIssueQuest` makes the `QuestBase(questId, giver,
  duration, gold)` subclass with its dialogues, events, logs and `CompleteQuestWithSuccess / Fail / TimeOut`. Saved
  through our own `SaveableTypeDefiner` (a unique base id, not native's 450000; fields marked `[SaveableField(n)]`).
  So jobs come through the native "I heard you may need some help" line the world already supports (GAMEPLAY_PLAN
  "People and commerce"), show in the quest scroll, and survive saves.
- **Givers:** the town's gate captain (guard duty), merchants and caravan masters (escort, courier), village headmen
  and the hunting lodge's keeper (hunting), the town's lord or his steward (bandits, bounties), any notable (courier).

### 3.3 The jobs

| Job | Giver | What you do | Pay | Timing | Failure |
|---|---|---|---|---|---|
| **Caravan escort on foot** | a caravan master in town or at an inn, before his caravan leaves (`CaravanPartyComponent` parties in the settlement) | Walk (or ride) with the caravan's real party to its next town; it moves at its own pace (1.9 m/s). PartyPresence shows its mules and guards; the Ambush system weights bandit ambushes toward an escorted caravan (more likely, a real fight) | 50 + 4 per road km (+50% across a hostile border); a bonus if it was attacked and saved | The caravan's own trip (1-2 campaign days, 40-90 real minutes); you must be within 300 m when it arrives | You leave it (over 300 m for 2 real minutes) or it is destroyed: no pay, relation -3 with the caravan's owner |
| **Gate guard duty** | the gate captain (a guard at the gate: `sp_guard` near the `CastleGate`, as `CurfewGates` finds it) | Stand a shift at the gate: talk to arrivals (carts and travellers that the shift spawns), check their goods for contraband (Society `Law`'s rule), take or refuse bribes, close the gate at curfew (`CurfewGates`), and deal with a trouble-maker (a brawl, section 4). The world goes on around you | 30 + 10 per incident handled; +relation with the town's owner every third shift | 4 campaign hours (~8 real minutes); one shift a day | Walking off your post (over 40 m for 30 s): no pay; letting contraband through when the captain checks: relation -5 and the job refused for a week; a bribe found out: crime +10 |
| **Hunting contract** | a village headman (wolves when they exist, else "deer"/"boar" only with NEW_ASSETS' animals; native tier: a cull of hogs gone wild, or meat for a feast) or a hunting lodge | Bring N carcasses' meat and hides of a kind from the wild (Wildlife's butchering adds them), or thin a herd in a named cell | the town's price for the goods + 25%, or 20 per head culled | 3-7 campaign days | Late: half pay; poaching in a lord's forest while doing it is still a crime (WILDERNESS lodges) |
| **Courier** | any notable or merchant; inns and relay posts (the knowledge layer's `Couriers` already ride letters for the AI) | Carry a sealed letter or a small package to a named person in another settlement, physically; hand it over in a talk. A sealed letter can be opened (a native inquiry): you learn a fact (a plan, a price, a love affair), but the seal is broken | 20 + 1 per 5 map units (Couriers' own formula) x2 for urgent; +50% for a package worth stealing | Road distance / 6 km a campaign day (urgent: / 10) | Late: half pay; lost (robbed in an ambush, killed bandits take it): the job fails and the sender's relation -5; a broken seal noticed (Roguery check against the receiver): relation -10 with both, crime +5 if it was a lord's letter |
| **Bandit clearing** | the town's lord, his steward or a village headman, when bandit parties roam within 4 km (`MobileParty.IsBandit`, as the hideout rumours count them) | Destroy N bandit parties near the town, or clear a known hideout (5b's raid) | 100 + 15 per bandit killed or taken; +200 for a hideout | 7 campaign days | Time out: no pay (but the native loot and renown stand) |
| **Bounties** | the town's prison guard or the lord: a named outlaw (a bandit party's leader given a name and a price, or a hideout's boss) | Hunt him: asking after him (Knowledge sightings, `AskDialogue`) points to where he was seen; take him alive (the yield rule, COMBAT 2.9) and hand him to the prison guard, or bring proof of death | 300-1,500 by notoriety; alive pays double (and his execution is section 9's) | 14 campaign days | Time out: the bounty passes to bounty hunters (Society's parties); killing him in a town is a crime as any killing |

**Pay scale.** Native's early quests pay a few hundred to ~1,500 denars, an arena practice tens. These jobs sit
below issues (they are small and many): ~30-150 for a day's work, bounties higher. Pay x (0.7 + prosperity / 10,000),
clamped 0.7-1.5, so rich towns pay more. Real-time means a job is 8-90 minutes; the board keeps 3-6 at a time and
replaces one every campaign day.

### 3.4 Notice boards
- **Where:** at each town's main gate inside the wall (a spot near the gate's guard spots), each inn and relay post
  (Wilderness), each village's well or elder's house. ~57 towns + ~100 inns and posts + villages on demand.
- **What:** a board prop with pinned sheets (native has **no notice board** prefab: kitbash the `Roads/Signposts`
  board prefab on a post with parchment quads, `carry_scroll`-style sheets, until the new asset); "[F] Read the
  notices" through `InteractionHub` opens a
  **native multi-selection inquiry** (`MultiSelectionInquiryData`) listing the notices in the world's voice; choosing
  one marks its giver (a pin on the traveller's map, WorldMap's player pins) and the giver's dialogue offers it.
  A parchment Gauntlet page in the quest-scroll style can replace the inquiry later.
- **Also on boards:** proclamations (section 9), wanted notices for the player when an outlaw (SOCIETY 4's "Not yet:
  a wanted notice"), festival contests (section 6), and native issues' adverts. A board is also a knowledge holder:
  reading it gives the settlement's realm facts (decision 3 of SOCIETY 1, "town criers and notice boards", is answered
  "yes" by this batch).

### 3.5 Systems and hooks
- `IssueBase` + `QuestBase` per job type. Issues are offered by heroes (`OnCheckForIssueEvent(hero)`), so a job whose
  face is not a hero (a gate captain, a caravan master, a hunting lodge's keeper) is the settlement's notable's issue
  on paper, and that person's dialogue line takes it on the notable's behalf (the notable is named as the one who
  pays).
- Caravans: `CaravanPartyComponent`, the caravan's `TargetSettlement` / `Ai` destination (**verify**), `MobileParty`
  position against the player's; Ambush weighting is a multiplier in `Ambush/AmbushSites`' choice.
- Gate duty: `CurfewGates` (gate state), `Society/Law` (contraband check), `Society/Recognition` (who passes), traffic
  spawned by A2 (traders with carts arriving from the road).
- Hunting: `WildlifeBehavior`'s butcher hook counts; the cell pressure map limits culls.
- Courier: reuse `Couriers.Errand` for the letter and its target; a letter item (a new quest item, no weight, **verify**
  quest-item flags) in the inventory.
- Bandits and bounties: `CampaignEvents.MapEventEnded` (who was destroyed, where), the hideout raid's result, prisoners
  in `MainParty.PrisonRoster`; handing over at the prison guard (`sp_prison_guard`) moves the prisoner to the town's
  prison (`TransferPrisonerAction`/`TakePrisonerAction`, **verify**).
- Gold: `GiveGoldAction.ApplyBetweenCharacters`; relation: `ChangeRelationAction`; crime: `ChangeCrimeRatingAction`.

### 3.6 Assets
- **Native:** guards, gates, caravans, prison, bandits; the board kitbashed from signpost pieces.
- **New:** a **notice board** with pinned sheets (small, 600-1,000 tris; add to NEW_ASSETS 1.3's small structures);
  a **sealed letter** icon in the inventory (an item icon). The **coaching inn** (NEW_ASSETS 1.1, priority 1) is where
  most boards would hang.

### 3.7 Performance budget
Event-driven: a few quests, a board's handful of entities, gate traffic of 1-3 agents a minute during a shift. The
caravan escort shows the caravan PartyPresence already shows. Negligible.

### 3.8 Effort: 10 days
- A3 (job base, save definer, board inquiry, giver lines, map pin): 2;
- boards (placement from spots, prop kit, adverts of native issues): 1;
- escort 1.5, gate duty 1.5, hunting 0.5, courier 1, bandit clearing 0.5, bounties 1;
- test: 1.

### 3.9 Test plan: `play:jobs`
`livingnew town_EN1 1 play:jobs`:
1. Read Epicrotea's gate board: the inquiry lists 3-6 notices, including a native issue's advert; take one of each
   kind by script.
2. Escort: walk beside a caravan to its town (forced short leg); pay arrives on arrival; a forced leave fails it.
3. Gate: a forced 4-hour shift with two arrivals, one with contraband; refuse it; pay arrives; walking off fails it.
4. Courier: ride the letter; the receiver's talk takes it; open a second letter and see the fact learnt and the seal
   check.
5. Bandits and bounty: a forced bandit party destroyed near the town counts; a named outlaw taken alive is handed to
   the prison guard.
6. Save and load mid-job: the quest and its timers survive (the save definer's check).

---

## 4. Tavern life

**Goal (user):** music, drink, brawls (the brawl mission logic natively exists), dice and native board games played
physically, arm-wrestling, a bard singing of the player's deeds.

### 4.1 The player experience
Through the tavern door at night: the musicians play in the corner, the room is full, the barmaid carries mugs. At a
side table the game host waits by a board. Sit down opposite him and the culture's game is laid out (from
`spcultures.xml`'s `board_game_type`: Tablut in the Empire, Seega among the Aserai, Konane among the Sturgians and,
through War Sails, the Nords, Mu Torere in Vlandia, Bagh Chal among the Battanians, Puluc among the Khuzaits), with a
stake. A drunk shoulders you; answer him wrong and the room
clears a ring for a fist fight; the guards break it up if it runs long. Later the bard steps up and sings, line by
line as subtitles, of the battle you won three days ago at the ford; the room cheers; tomorrow the next town has heard
the song.

### 4.2 Music
- **Native:** `SettlementMusiciansCampaignBehavior` (`MusicianGroup`, `SettlementMusicData`, `settlement_tracks.xml`)
  plays the tavern's tracks through its musicians, who hold instruments; it needs
  `PlayerEncounter.LocationEncounter.Settlement` and `CampaignMission.Current.Location`, both set by our settlement
  visit (SOCIETY 11). Its "Not yet" is running it in the tavern pockets.
- **How native does it:** on `OnMissionStartedEvent`, `SettlementMusiciansCampaignBehavior` finds every
  `MusicianGroup` (a `UsableMachine`) in `Mission.MissionObjects` and calls `SetPlayList(CreateRandomPlayList(settlement))`
  (tracks weighted by culture and location: centre, tavern, lord's hall, port). A group's `PlayMusicPoint`s (an
  `AnimationPoint` subclass) set their loop to the instrument's sitting or standing action and attach the instrument
  (`musical_instrument_<x>` on a bone, from `SandBox\ModuleData\settlement_track_instruments.xml`: nay, harp, cornu,
  oud, dombra, khomus, flute, hurdy-gurdy, bodhran, kemane, vielle); when any point has a user, the group plays
  `event:/music/musicians/<culture>/0N` (`settlement_tracks.xml`, 4 tracks per culture, tavern or lord's hall), 8 s
  between tracks. Musicians are `culture.Musician`, spawn tag `musician`, action-set suffix `_musician`.
- **Build:** the pocket's `sp_npc_musicians_a-d` prefabs (`sp_editor_paired_spawnpoints.xml`: a `MusicianGroup` with
  dombra, bodhran and flute points, a dancer on `act_dance_norse` and `act_applaud_1` listeners) are re-instantiated
  by A1 when the tavern pocket loads; we call `SetPlayList` on them as the behaviour would (it ran once, at the world
  mission's start); the tavern's musicians (already spawned by `SettlementPeople`, 3 at Epicrotea) are sent to the
  points with navigators (A1 step 3: `PlayMusicPoint` attaches instruments through the navigator). The pocket's music
  plays under `WorldMusicDirector`'s silenced mode (SOCIETY 11). The same works for lord's halls, and on town squares
  on feast days. Inns (Wilderness) borrow the owner town's musician and a `sp_npc_musicians_*` set placed in the inn.
- **Dancing:** `sp_npc_dancing_with_audience` (580 spots): `act_dance_norse` (native's only dance) with applause and
  two seated players.

### 4.3 Drink
- **Today:** the inn's "round of drinks" (`WildDialogue`) gives `RecentEventsMorale` +2, as the native tavern does.
- **Native pieces:** the barmaid's `act_barmaid_serve` and `act_barmaid_serve_and_talk_to_customer(_right)` with
  foley (`.../foley/tavern/barmaid_lift`, `_put`, `_serve`); the keeper's `act_barloop1-3`, `act_bartender_wipe`,
  `act_bartender_bake`; drinkers seated (`act_sit_and_drink_idle`, `act_sit_eating_1-4`) or standing in the drinker
  walking sets `as_human_villager_drinker_with_mug` / `_with_bowl` with the `kitchen_mug_a_drink_anim` prop (Khuzait:
  `khuzait_pot_for_drink`); the drunk points `sp_npc_drunk_trio` (1,488, `act_drunk_idle` + `act_drunk_trio_*`) and
  `sp_npc_happy_drunk_pair_1/2` (2,152, `act_drunk_pair_1-4`). Chairs' own drink and eat slots (`ChairUsePoint`'s
  `DrinkLoopAction`, `EatLoopAction`) are empty in every native prefab. **No toast action** exists: a raised mug is
  `act_cheer_1-4` with the mug in hand.
- **Build:** buying a round makes the barmaid walk the room serving (her actions above); the patrons switch to the
  drinker set with a mug and cheer.
- **Getting drunk** (optional): each drink the player takes adds a little camera sway and slower walking for a few
  real minutes (`Cameras` has the camera hooks; agent speed through the stat model), and loosens a tongue: a drunk
  patron is likelier to tell a true rumour (Knowledge `Truth`), so drinking with people is a way to learn things.

### 4.4 Brawls
- **Native (checked in the decompile):** there is **no tavern brawl** as such (the word appears only as a village
  event's menu text, `RevenueFarmingIssueBehavior`'s `brawl_breaks_out`). The brawl logic is
  `SandBox.Missions.MissionLogics.MissionFightHandler`, which every native town, village and tavern mission carries:
  - `StartFistFight(Agent opponent, OnFightEndDelegate, float minimumEndTime)`: **a ready fist fight with no native
    caller.** It caches both agents' `MissionEquipment`, sheathes, removes every weapon (`RemoveEquippedWeapon`), and
    gives them back at the end (`EquipWeaponWithNewEntity`). Fist damage is scaled by
    `ManagedParametersEnum.FistFightDamageMultiplier` (`SandboxStrikeMagnitudeModel`).
  - `StartCustomFight(playerSide, opponentSide, dropWeapons, isItemUseDisabled, onEnd, minimumEndTime)` for groups
    (`dropWeapons: true` makes them drop their weapons); `AddAgentToSide(agent, isPlayerSide)` for late joiners.
  - Sides are moved to `Mission.PlayerTeam` / `PlayerEnemyTeam` and `ForceAgentForFight` gives each a `FightBehavior`
    in its `AlarmedBehaviorGroup`, **which needs the agent's `AgentNavigator`** (as A1). A side is out when its list
    empties (an agent removed with an affector: knocked out or dead); a 5 s timer then `EndFight()` restores teams and
    mission mode and calls the delegate. No yield; `BeginEndFight` / `EndFight(override)` end it by hand. Rewards are
    the caller's.
  - The world already has `Quests/WorldFightHandler` (a `MissionFightHandler` subclass for VC4's street fights: a
    scoped enemy team, sides near the player only, fighters back to their teams after).
- **Build `TavernBrawl`:** a trigger (insulting a drunk in a new dialogue line, being insulted by one, a cheat caught
  at dice, an unpaid arm-wrestling bet), then: the patrons near clear a ring (walk to the walls); one on one is
  `WorldFightHandler.StartFistFight`; a group brawl is `StartCustomFight` with each side's weapons removed the way
  `StartFistFight` does it (a small helper: cache, remove, restore), friends joining each side by relation through
  `AddAgentToSide`. **No deaths:** fists are blunt and the fighters immortal (`Agent.SetMortalityState(Immortal)`, as
  the parley bout). An immortal man never leaves his side's list, so our health check does it: at a quarter health he
  is knocked down (`act_strike_fall_*_back_rise`, COMBAT 1.7), taken off his side (**verify** the side-list removal
  call, else end the fight with `EndFight(override)` when one side is all down), and sits out against the wall
  (`act_sit_idle_on_floor_1`). The keeper's guards (or the town's watch) break it up after 60 real seconds
  (`BeginEndFight`).
- **Outcomes:** win: renown +1, the room's respect (a deed, "beat Big Garric in the Grey Horse"); lose: a few denars
  and pride; starting it: crime +2 in the town (Law's witnessed rule), the keeper's relation -2; breaking furniture: no.

### 4.5 Board games
- **Native (checked in the decompile):**
  - `BoardGameCampaignBehavior`, on `OnMissionStartedEvent`: if the scene has an entity tagged `boardgame_holder` and
    the location is `tavern` or `lordshall`, it adds `MissionBoardGameLogic`, removes the holder and instantiates
    `"BoardGame" + type + "_FullSetup"` (`SandBox\Prefabs\sp_props_boardgames.xml`: Seega, Puluc, Konane, MuTorere,
    BaghChal, Tablut) at its frame. The culture is the lord's hall owner clan's, else the settlement's. On
    `LocationCharactersAreReadyToSpawnEvent` it spawns the tavern game host (`culture.TavernGamehost`) at
    `spawnpoint_tavernkeeper` with the spawn tag `gambler_npc`.
  - `MissionBoardGameLogic.AfterStart` finds the `Chair`s tagged `gambler_npc` and `gambler_player`; `BoardGameBase`
    finds `boardgame`, `captured_pawns_pool_1/2`, `pawn_N`. API: `SetBoardGame`, `SetStartingPlayer`,
    `SetCurrentDifficulty` (Easy, Normal, Hard), `SetBetAmount`, `DetectOpposingAgent` (sets the opponent's navigator
    target tag to `gambler_npc` and adds `BoardGameAgentBehavior`, which walks him to his chair), `StartBoardGame`,
    `ForfeitGame`, `SetGameOver`; events `GameStarted`, `GameEnded`; the result fires
    `CampaignEventDispatcher.OnPlayerBoardGameOver`, then an inquiry and a talk.
  - Dialogue (the player must be seated): `talk_common_to_taverngamehost(_2)`, `taverngamehost_player_change_difficulty`,
    `taverngamehost_player_change_bet` (100-500, Hard only), `taverngamehost_player_start_game`; lords in their hall:
    `lord_player_play_game` (difficulty by the lord's Steward skill). Limits: 3 games a hero a day, one won bet a
    settlement a week. Rewards: the bet in taverns; with lords +1 relation, or influence or renown at Hard, and
    `SkillLevelingManager.OnBoardGameWonAgainstLord`.
  - The view is `SandBoxViewCreator.CreateBoardGameView` (`MissionGauntletBoardGameView` in SandBox.GauntletUI).
- **Build (GAMEPLAY_PLAN Phase 4 item 5, "about a day"):** on entering a tavern or hall pocket, do what the behaviour
  does at mission start, scoped to the pocket: add the logic and view, place the culture's `_FullSetup` at the
  pocket's `boardgame_holder` (it and the `gambler_*` chairs survive the pack), find the chairs among the pocket's
  entities (not scene-wide), give the host an `AgentNavigator` and seat him; remove it all on exit; take the
  interiors branch's guard off the host's talk. "Rural Notable Inn and Out" (a won game) then works too.
- **Physical:** you sit at the gambler chair, the board view is native, and other patrons stand round to watch
  (A1 audience points: `act_listen_*`, `act_applaud_*`).
- **Also:** a board game at an inn and in your own hall (Properties' court table) with a companion, through the same
  logic.

### 4.6 Dice
- **Native:** no dice game and no throw-dice action; the board-game foley has a dice roll
  (`event:/mission/movement/foley/minigame/stick_diceroll`), and some board setups have a `dice_board` child whose
  `VertexAnimator` the behaviour stops. **Build `Dice`:** a simple game of hazard at a table: the bet as a native
  inquiry, the roll as a seated gesture (`act_sit_talk_to_*`) with the dice sound, the result in a subtitle line.
  Roguery lets you cheat (a check; caught = a brawl). Small (1 day), honest about being a menu at its core.

### 4.7 Arm-wrestling
- **Native:** no arm-wrestling action of any kind, and no paired animation (COMBAT 1.7: no attach-agent-to-agent;
  pairs are built from `SetActionChannel` on both, `SetCurrentActionProgress`, `TeleportToPosition`, `SetLookAgent`).
  The nearest pose is the `sp_npc_leaning_forward_together` pair (48 spots: two people leaning over a table), which
  doesn't read as a struggle. So it needs a **new pair of clips** (a struggle loop and a win / lose for each side)
  through COMBAT 3.1's route, with the user doing the editor's import click.
- **Game:** sit at the table; a timing contest (press the use key in rhythm, the bar shown in the HUD bar the combat
  stamina uses), weighted by Athletics and the opponent's strength; a bet.
- Wave 3: it is the only tavern item that needs new animation.

### 4.8 The bard
- **Who:** a tavern musician (or a wandering bard at inns and fairs: a culture's musician character).
- **What he sings:** a song is 4-8 lines composed from the player's latest deeds (A4: `Deeds` saved; Knowledge facts
  of `FactKind.Deed` that this town **has heard**, so the song follows the news): the battle (who, where, the odds:
  `MapEvent` sizes), a tournament won, a duel, a village saved or burnt. Lines come from a phrase bank per deed kind and
  culture (written, AI-drafted), filled with `TextObject` variables. Sung as subtitles (the Banter quick-information
  line) over the musicians' tune (a `MusicianGroup` track; the bard plays at a `PlayMusicPoint`); the room cheers or
  falls silent by the deed (`act_cheering_low_*`, `act_applaud_*`). Native's `incident_singing_for_supper` (on leaving
  a town) is the same idea as a popup and maps onto him (1.5).
- **Effects:** renown +1 the first time a deed is sung in a town (`GainRenownAction.Apply`); paying the bard (50-200
  denars) makes him sing it in the next towns he visits: the deed fact is pushed with a wider reach and `Truth`
  distorted (bigger), which is SOCIETY D.2's "spread rumours or propaganda". A bad deed (a raid, an execution) sung in
  the victims' town lowers your standing there.

### 4.9 Systems and hooks
`SettlementMusiciansCampaignBehavior`, `MusicianGroup.SetPlayList`, `PlayMusicPoint`; `BoardGameCampaignBehavior`'s
setup, `MissionBoardGameLogic`, `SandBoxViewCreator.CreateBoardGameView`; `MissionFightHandler.StartFistFight` /
`StartCustomFight` / `AddAgentToSide` / `BeginEndFight` via `WorldFightHandler`; `Agent.SetMortalityState`;
`RecentEventsMorale`; `GainRenownAction`; the Banter subtitle; A1 for every seat and pose (chairs: `Chair` /
`ChairUsePoint` prefabs in `SandBox\Prefabs\sp_props_furniture.xml`, `act_sit_1` with `act_sit_down_from_*` /
`act_stand_up_to_*`); `InteriorLoader` / `PortalDoors` for the pocket's enter and exit events.

### 4.10 Seats and poses in a tavern (native)
- Seated talk: `sp_npc_hangout_chairs`, `sp_npc_sit_hangout_with_table`, `sp_npc_sit_talk_front_no_table`
  (`act_sit_1` + `act_sit_talk_to_*`), `act_sit_talk_to_barmaid_left_side / _right`.
- The bar: `sp_tavernkeeper` (`act_barloop1`), `sp_tavernkeeper_cut` (`act_bartender_bake` with `tavernkeeper_knife`),
  `sp_tavern_wench_serve_point` (`act_barmaid_serve`), `sp_set_tavernkeeper_and_barmaid`,
  `sp_npc_tavern_keeper_and_customer`, `Sp_tavern_wench_customer_interaction`, `bd_chair_c_tavern_set_with_tavern_wench`.
- Gamblers: `sp_taverngamehost` (tag `spawnpoint_taverngamehost`), the `gambler_npc` / `gambler_player` chairs.
- Gang tables: `sp_gangleader_sitting_and_talking_with_guards_set`.
- The tavern beds: `event:/mission/ambient/area/interior/tavern`, `.../detail/tavern_track_01`,
  `.../detail/tavern_exterior` outside the door.

### 4.11 Assets
- **Native:** taverns (pockets), musicians and instruments, board sets and chairs, mugs and food props, the drunk and
  dance points, the dice-roll foley.
- **New:** **arm-wrestling clips** (a pair; COMBAT 3.1's route); optionally a **dice cup and dice** (300 tris). The
  **cat** (NEW_ASSETS 2.3) by the hearth: its mesh (`cat_a4`) and `as_cat` are native and, like the dog, it lacks only a
  monster entry.

### 4.12 Performance budget
Taverns already hold ~29 agents (Epicrotea). Night crowds raise that by 10-20 (routines). A brawl is 2-8 fighters, a
board game 2 plus watchers, the bard 1. Inside a pocket the world outside is far: ≤ +10 MB, ≤ 0.5 ms.

### 4.13 Effort: 13 days
- music in the pockets: 1; drinks and drunkenness: 1;
- brawls (triggers, fists, ring, guards, outcomes): 1.5;
- board games (Phase 4 item 5): 2 (1 for the logic, 1 for seats, watchers, inns and the hall);
- dice: 1;
- the bard (song builder, phrase bank, spread): 2 + writing 1;
- arm-wrestling (with new clips): 2.5;
- test: 1.

### 4.14 Test plan: `play:tavern`
`livingnew town_EN1 1 play:tavern`, at night:
1. Into Epicrotea's tavern: the musicians play (the native behaviour's track is on), seated at their points.
2. Buy a round: mugs given, morale +2.
3. Sit with the game host: `MissionBoardGameLogic` starts the culture's game; a scripted move sequence finishes it
   (win and loss); the bet is paid; leaving the pocket removes it.
4. A forced brawl: the ring clears, fists only, nobody dies, the guards end it at 60 s; crime and renown as designed.
5. Force a deed (a victory) and its fact reaching the town; the bard sings it (subtitle lines logged); renown +1 once.
6. Dice: a bet won and lost; a caught cheat starts a brawl.

---

## 5. Discoverable places

**Goal (user):** ruins, caves, old battlefields, shrines, lookouts; lore snippets, caches, and marks on the
traveller's map (WorldMap).

### 5.1 The player experience
Off the road on a hill there is a broken tower nobody mentioned. Walking into it: "You have found the Tower of
Lycaron" (a quiet line), the place is pencilled onto your map, and a short passage tells what it was ("A watch-post
of the old Empire, burnt when the Battanians came down from the hills in Arenicos' time..."). In its cellar a loose
stone hides a pouch of old coins and a map scrap that marks a cairn two valleys east. On the next ridge, a lookout:
climb it and the land below reveals itself, the nearby places sketched on your map and the parties on the roads
noted. A shrine on the pass: pray, and the men march easier for a day.

### 5.2 What exists
- **Sites:** `Wilderness/WildSites` (from `wilderness.py`, 729 sites on cwe_naval_full): **60 ruins, 100 hill
  landmarks, 18 hermitages**, plus mills, shielings and towers; each with an id that stays stable across rebuilds.
  Ruins already hold a loot cache every 10 days (`WildernessLife.RuinCooldownDays`). Phase A's baked scenery is
  pending; until then each site is marked by a few runtime props.
- **The map:** `WorldMapView` draws marks from the atlas (`town, castle, village, hideout, pin, arrow, pencil, tick,
  ring, dot, white, banner, cross, flame, army, ink`), player pins, hideout rumours and known places; familiarity and
  `WhereAreWe` say where you are.
- **Battle sites:** `WarMarks/BattleSites` (fresh fields, then graves).

### 5.3 The kinds

| Kind | Sources | Discovery | What it gives |
|---|---|---|---|
| **Ruins** | the 60 sited ruins (native `ruinous_castle_*`, `ruinous_battania_castle_*`, debris; cut-outs from `battania_town_c`, `battle_terrain_biome_034`, `_092`, `_114`: WILDERNESS 4.1) | within 40 m, or inside the footprint | lore (per culture and era), a cache (coins, an old item of a past culture: a native item of tier 3-5 from the culture that built it), a map scrap (a lore trail, 5.4) |
| **Caves** | **new for the builder:** cave mouths in rock faces on Mountain terrain (the hideouts' cave scenes and rock kits: **verify** which hideout scenes are caves; NEW_ASSETS' "mine mouth" is the same shape). A cave is a pocket (interiors' sky-pocket route) or a shallow mouth with no interior | at the mouth | lore, a cache, sometimes a bandit lair (a small hideout-like camp), shelter (resting in a cave counts as camp with no tent in rain) |
| **Old battlefields** | historic fields (lore battles of Calradia's past) placed by the builder on open ground: `weapon_heap_*`, `desert_bones_a-d`, grass-over mounds, a toppled standard; and the player's own expired sites (BattleSites' graves fade into mounds forever, WISHLIST_WORLD 2) | within 60 m | lore of the battle (who fought, who won), rusted relics (a cache of broken gear with a small chance of a good item), Tactics XP the first time |
| **Shrines** | junction shrines (ROADS, ~120), hermitages (18), hill landmarks that are holy (holy wells, standing stones, ovoo, kurgans: WILDERNESS 3.2), native `empire_house_shrine_a`, `bd_battania_landmark_statue_a/b`, `battania_stone_a/b/c`, `nord_statue_a` | within 20 m | pray (a campaign hour, kneeling: `act_main_story_conspirator_kneel_down_1-3` and their `_continue` loops; native has no prayer action): party morale +3 for a day, once a day; a **pilgrimage** (all shrines of a culture, 6-12): a trait gain (Honor or Mercy by culture) and a pilgrim's token item; pilgrims (section 1) walk to them |
| **Lookouts** | hilltops with the widest view (the wilderness research's border hilltops in `wild/`; towers already sited) | at the top (a spot on the summit, within 10 m) | **reveal:** every found-able place within 1.5 km is pencilled on the map (not "found" until visited); parties within 2 km become sighting facts (Knowledge `FactKind.Sighting`, "seen from the lookout"); the world map's familiarity of the region rises (`TravelFamiliarityBehavior`) |

### 5.4 Lore, caches and trails
- **Lore snippets:** 2-4 sentences each, by kind, culture and era, ~120 in all (ruins 40, battlefields 20, shrines 30,
  caves 15, lookouts 15). Written to fit Calradia's history as the encyclopedia and the game's texts tell it (the
  Empire's founding and civil war, the Palaic and Battanian wars, the Nord arrival, the Khuzait conquest), AI-drafted
  and edited; no invented religion beyond WISHLIST_WORLD 5's light feasts. Stored as module strings
  (`ModuleData/cwe_lore_strings.xml`) so they are translatable.
- **Caches:** a cooldown per place (as the ruin cache). Contents scale with remoteness (distance from roads and
  settlements) and danger (a cave with bandits pays more). Coins, an old item, trade goods (`ItemObject`s of tier
  2-5), and 1 in 5 a map scrap.
- **Lore trails:** a map scrap marks another place (a pencilled ring on the map, 200-400 m wide); three to five places
  in a chain end at a better cache (a named weapon from the native item list, high tier) and a longer lore text. No
  `QuestBase` needed: a trail is a row in the found-places save. 10-15 trails map-wide.
- **Asking about places:** `AskDialogue` gains "Any old places hereabouts?": a local may name a ruin or shrine nearby
  (it is then pencilled, not found). This is SOCIETY D.1's "local lore and history".

### 5.5 Marks on the traveller's map (A5)
- New atlas cells in `tools/world/map_prototype/bake.py`'s `ATLAS_CELLS`: `ruin`, `cave`, `shrine`, `lookout`,
  `oldfield` (crossed swords), `cache` (a small chest). Re-bake the atlas.
- **Found** places are inked icons; **heard of** (asked, map scraps, lookouts) are pencilled and lighter; **emptied**
  caches get the existing `tick`. Hover shows the name and the first line of its lore; a click opens the lore.
- The found set is saved (`FoundPlacesBehavior`, `SyncData`: place ids, found day, cache taken day, trail progress).
  Ids are WildSites' stable ids plus the builder's new caves and battlefields.

### 5.6 Systems and hooks
`WildSites` (positions, kinds, cultures); a `Discovery` mission logic polling the player's position against nearby
sites every second (a spatial lookup, as `WildSites.Near`); `InteractionHub` on a cache prop ("[F] Search") and on a
shrine ("[F] Pray"); `KnowledgeBehavior.PlayerLearn` for lookout sightings; `TravelFamiliarityBehavior` for regional
familiarity; `ItemRoster.AddToCounts`, `GiveGoldAction`, `Hero.AddSkillXp` (Scouting on discovery).

### 5.7 Assets
- **Native:** ruins, rubble and debris, weapon heaps, bones, the few native shrines and statues, rock kits.
- **Builder:** caves (rock-face mouths, a small navmesh), old battlefields (kitbash from heaps, bones, banners, mounds),
  lookout summit spots.
- **New (NEW_ASSETS):** the **roadside markers** (priority 2: milestone, rune stone, ovoo, qubba, wayside cross,
  standing stone, idol) and the **wayside chapel** (priority 7) are the shrines' look; a **mine mouth** (1.1) doubles
  as a cave mouth. Kitbash stands in for all until then.

### 5.8 Performance budget
Places stream like wilderness sites (WILDERNESS 6's budget: ~1,400 entities within 2.5 km in total). Discovery is a
lookup a second. Caves as pockets cost an interior's 10-20 MB only while near. Caches are one prop each.

### 5.9 Effort: 10.5 days
- discovery, found set and saving: 1.5; map marks and atlas cells (A5): 1;
- lore (writing ~120 snippets, AI-drafted and edited): 2;
- caches and trails: 1.5; lookouts (reveal, sightings, familiarity): 1; shrines and pilgrimages: 1;
- builder: old battlefields 1, caves 1.5 (spike: one cave pocket);
- test: 1 (overlaps the builder's).

### 5.10 Test plan: `play:discover`
`livingnew town_EN1 1 play:discover`:
1. Walk to the nearest ruin: found once, lore shown, the map has its inked icon; a second visit does not repeat it.
2. Search the cache: items and gold added; the cooldown holds; a forced map scrap pencils the next trail place.
3. Climb a lookout: places within 1.5 km pencilled; parties within 2 km become sighting facts.
4. Pray at a shrine: morale +3 for a day; again the same day does nothing.
5. Save and load: the found set, caches and trail progress survive; the map shows them.

---

## 6. Festival contests

**Goal (user):** archery, horse races, wrestling.

### 6.1 The player experience
On the fair's field outside a town holding a tournament, a crier calls the contests: the archery at noon, the horse
race in the afternoon, the wrestling at dusk. At the butts, ten archers in a line shoot at straw targets at 30, 50 and
70 paces; you shoot your ten arrows in turn and the crowd counts. In the race, eight riders go once round a flagged
course past the town wall; your horse's wind matters (Survival's `HorseWind`). The wrestling is a ring of shouting
villagers. Prizes are purses, a good bow, a horse, and renown, and the winner's name is in the next towns' news.

### 6.2 When and where
- **When:** a town's tournament (`Town.HasTournament`, native's calendar, 10-15 days) holds the fair (Wilderness C's
  fair on the campground); the contests run on the fair's days, one of each a day at fixed hours (archery 12:00,
  race 15:00, wrestling 18:00), announced by the crier (section 9) and the notice board (section 3). Also on a
  culture's feast day (`Festivals.HolyDay`) and at the harvest fairs (WISHLIST_WORLD 5).
- **Where:** the campground (Wilderness C, outside each town's gate, painted earth with tent slots). The archery butts
  and the race course are laid out at runtime on it; the race course follows the road and campground ground round the
  town (checkpoints on the navmesh, sampled from the road network and campground).

### 6.3 Native contests nothing uses
Checked in the decompile (`SandBox\SandBox.Tournaments.MissionLogics\`): native ships four tournament mission logics,
all `ITournamentGameBehavior`, opened by `TournamentMissionStarter.OpenTournament{Fight|Archery|HorseRace|Jousting}Mission`.
Only the fight is used: `TournamentGame` has one subclass, `FightTournamentGame`, and `DefaultTournamentModel` always
makes it. The other three are complete and idle:
- **`TournamentArcheryMissionController`:** the set tagged `tournament_archery`, spawn points `sp_arena`, targets are
  `DestructableComponent`s tagged `archery_target` (events `OnHitTaken`, `OnDestroyed`); kit `nordic_shortbow` and
  `blunt_arrows`.
- **`TownHorseRaceMissionController`:** riders spawn at `sp_horse_race`; checkpoints are `VolumeBox` entities with a
  `best_target_point` child; 2 laps (`TourCount`); kit `charger`, `horse_harness_e`, `horse_whip`; AI riders run by
  `TownHorseRaceAgentController`.
- **`TournamentJoustingMissionController`:** the set tagged `tournament_jousting` (a bonus contest for fairs).
- StoryMode's training field (`TrainingFieldMissionController`, read as DLL symbols only) has a mounted course; no race.

So the contests are **ports, as `PocketTournamentFight` ported the fight controller**: the same logic scoped to our
field (its own agents, teams and entities; no scene-wide tag lookups, no clearing of the world's teams).

### 6.4 Archery
- **Build:** a range on the fair's field: 5-10 native targets (`archery_target`, `archery_practice_target`,
  `bd_target_board(_2)`, `target_board_colored*`, `pot_archery_target(_breakable)`) at 30/50/70 m, instantiated with
  their `DestructableComponent` and tagged as the controller expects; each contestant shoots in turn. The player
  shoots for real with the contest kit (his own weapons held aside, as the arena does). Scoring is the native
  controller's (hits through `OnHitTaken`); a ring score by the hit point against the target's centre (10/7/4/1) can
  be added from `OnHitTakenWithImpact`'s impact position (**verify** the parameters).
- **AI contestants** shoot as the native controller drives them, if it does (**verify in the decompile** whether
  `TournamentArcheryMissionController` gives AI archers targets, or only scores the player); else their scores are
  rolled from Bow skill and shown as arrows landing on the target.
- **Prize:** 100-300 denars by the town's prosperity, a bow from the town's market (tier 3-4), renown +2.

### 6.5 Horse races
- **Build:** 6-8 riders (the player, tournament entrants, local riders) on a 1.5-2.5 km loop round the town and its
  campground, its checkpoints `VolumeBox` entities placed at runtime on the road and campground ground (sampled from
  `RoadNetwork` and the campground, on the navmesh) with flags (`flag_stand_*`, `jousting_banner_*`) to show them; the
  native controller's laps (1 for a long loop) and `TownHorseRaceAgentController` for the AI riders. A crowd at the
  start and finish (`act_cheering_low_*`, `act_applaud_*`). `HorseWind` applies to the player (galloping all the way
  blows a horse: pacing matters); AI riders get the same wind rule as a speed cap.
- **Bets:** a native inquiry before the start (odds from the riders' Riding skill and horses).
- **Prize:** 150-400 denars, a horse from the town's horse merchant (tier 2-4), renown +2.
- **Collisions:** riders are agents, so bumping happens natively; no lances (the kit is a whip).

### 6.6 Wrestling (fist bouts until grapples exist)
- Native has no grapple, throw or push animation (COMBAT 1.11, 2.5). So the contest is **fist bouts** in a ring of
  spectators (`act_duel_spectator_1-4`): native `StartFistFight` (section 4.4) with rules: one on one, immortal, out at
  a quarter health or at a knock-down (`act_strike_fall_*` reached by a strong blow, COMBAT 1.7), a 3-round knockout
  bracket of 8; the winner's `act_arena_winner_1-3`.
- **Real wrestling** waits for COMBAT 3.2's "grappling throw (pair)" clips (high effort); then a throw is a scripted
  pair from the clinch (both paused, two clips aligned).
- **Prize:** 80-200 denars, renown +1, Athletics XP.

### 6.7 Systems and hooks
`Town.HasTournament`, `TournamentCampaignBehavior`'s start and finish events (**verify** names); the ported
`TournamentArcheryMissionController` and `TownHorseRaceMissionController` (+ `TownHorseRaceAgentController`),
`DestructableComponent`, `VolumeBox`; Wilderness C fairs (`WildernessLife` camp kind "fair"); A2 to schedule and
stage; `MissionFightHandler.StartFistFight` for bouts; `HorseWind`; bets as inquiries and `GiveGoldAction`; the deed
fact (A4) for the winner (an AI winner's deed too: "Lord Erenis won the race at Pravend"); `Hero.AddSkillXp` (Bow,
Riding, Athletics).

### 6.8 Assets
- **Native:** the targets listed in 6.4, `VolumeBox` checkpoints, flags and banners (`flag_stand_*`,
  `jousting_banner_*`, `flag_pole_big(_cloth)`, `animated_flag_a`), `training_weapon_rack_a`, the crowd's cheer,
  applause and duel-spectator actions, `act_arena_winner_1-3`, the arena cheer beds
  (`event:/mission/ambient/detail/arena/cheer_small|medium|big`), the contest kits.
- **New:** none needed. Optional: **straw butts** in culture styles and a **finish post** (small).

### 6.9 Performance budget
A contest adds 6-12 contestants and 20-40 spectators on the fair (inside festivals' +50-150 budget, WISHLIST_WORLD 5),
for its 5-15 real minutes. Scripted riders cost like walkers; arrows are missiles. ≤ 2 ms while it runs.

### 6.10 Effort: 7 days
- schedule, crier and board hooks: 0.5;
- archery (the controller ported and scoped, targets placed, ring score): 2;
- horse race (the controller ported, the course's `VolumeBox`es laid on the ground, bets): 2.5;
- fist bouts and the bracket: 1;
- test: 1.
- Jousting, if wanted later: +1.5 (the native controller exists).

### 6.11 Test plan: `play:contests`
`livingnew town_EN1 1 play:contests` with a forced tournament at Epicrotea:
1. The fair pitches; the crier announces the contests; the board lists them.
2. Archery: the player's scripted arrows hit the targets (`OnHitTaken` logged) and are scored; AI scores are logged;
   the prize is paid; the player's own weapons come back.
3. Race: 6 AI riders and the player go round; checkpoints are passed in order; a missed one disqualifies; a finish
   order is logged; bets pay.
4. Bouts: a bracket of 8 runs to a winner with no deaths; every fighter's weapons are restored.
5. The winners' deeds are facts at Epicrotea.

---

## 7. Fishing and foraging

**Goal (user):** fishing and foraging feeding Survival.

### 7.1 The player experience
Camped by a river at dusk, the player walks down to the bank and fishes; a bite, a quick key, and a fish is in the
goods. In summer woods, the player and his men stop to pick what grows (berries, mushrooms, herbs), slower than buying
food but free. Herbs gathered are given to the surgeon: the wounded mend faster for a day. Horses graze on their own
in spring and summer already (Survival), and in autumn men can cut hay with scythes for the winter.

### 7.2 Fishing
- **Where:** the world's fishing points (`sp_npc_villager_fishing` 279, docks `sp_villager_sitting_on_dock` 111,
  beaches 97), river banks of the carved rivers (W0, navigable reaches and fords), lake and sea shores (water level
  from `Scene.GetWaterLevelAtPosition`, **verify** the name, against the ground). A spot is "good" by time (dawn and
  dusk x2), season (spring and autumn best; winter x0.3), weather (rain x1.3) and how often it was fished (a per-spot
  pressure map, as Wildlife's cells).
- **How:** "[F] Fish" at a bank or a native fishing point: the player plays the fishing point's loop with its rod
  (A1, section 2.7); every 10-30 real seconds a bite (a splash particle `flow_fish_a` or a ripple, and a sound); press
  the use key within 1.5 s to land it. Each fish is the native `fish` item (`DefaultItemCategories.Fish`, a food) into
  the party's goods; a full catch shows on the player's belt (`hanging_fishes`, `fish_basket` carry props).
- **Native has no fishing gameplay** (checked): fish is a trade good that `fisherman` villages produce (28 a day), and
  War Sails adds fishing parties (`CultureObject.FishingPartyTemplate`; villager parties with naval capability show a
  "Fishing" state) and fishing hulls. Those boats are worth showing off the coast of fishing villages
  (`NavalPartyMirror` shows sea parties already: **verify** that it shows fishing parties too).
- **The party:** a camp menu option "Send men fishing" when camped within 300 m of water (as Survival's foraging):
  every 4 camp hours a share of the men bring back fish by the spot's quality.
- **Villages:** fishing villages' fishermen (section 2) sell their catch at the village market (native production
  already makes fish there); `fish_smoker_a/b`, `fishnet_a-e`, `hut_b_fishing`, `merchandise_fish_barrel_a` dress
  their shore.

### 7.3 Foraging
- **Today:** Survival's "Send men foraging" in the camp (every 4 camp hours, food by terrain, season and the Foragers
  perk). Native has no foraging logic: the companion "forage" mission line (`companion_mission_forage` in
  `CompanionRolesCampaignBehavior`) has no consequence, and foraging otherwise exists only as incidents
  (`incident_tempting_berries`, `incident_apples_from_heaven`, `incident_hunters_paradise`,
  `incident_the_deer_departed`, `incident_boar_in_a_thicket`), which 1.5 stages as finds by the road.
- **Build, physical:** forage spots scattered in forests and along hedges (a seeded scatter per 256 m cell, as
  Wildlife's cells; on the navmesh, near the flora near tier's bushes). Native has no berry-bush, mushroom or herb
  prop as such, so a spot is marked by a native basket (`foods_basket_a-e`, `bd_basket_a`) left half-full by an
  earlier gatherer, or by the flora near tier's own bushes highlighted by the focus prompt (**verify** that flora
  entities can carry a focusable). "[F] Gather" plays `act_pick_up_from_ground` (the native gathering pose,
  `sp_npc_pick_up_from_ground_set` at 1,596 spots) and gives a little food; in season only (berries summer and
  autumn, mushrooms autumn, herbs spring to autumn, nothing in winter).
- **Items:** native food items where they fit (the forage counts as the native generic food Survival already adds);
  two new items in our ModuleData: **wild greens and berries** (food, cheap, perishes fast: **verify** whether native
  food spoils at all; if not, it is just cheap food) and **healing herbs** (a trade good; using it in camp gives the
  wounded +3 healing a day for a day through a `PartyHealingModel` postfix).
- **Fodder:** in late summer and autumn, men with scythes (the scythe point's loop) cut hay at a meadow near camp: a
  camp option "Cut hay" adds grain-equivalent fodder for Survival's winter fodder rule (D7 keeps fodder as native
  grain, so the hay is counted as grain for horses only, or a new **hay** item if D7 is revisited).
- **Limits:** a cell's forage regrows over 5-10 days; a big party strips a cell fast (the same pressure idea), so
  foraging feeds a small party, not an army. This keeps the food economy honest (WISHLIST_WORLD 4's risk).

### 7.4 Systems and hooks
`Survival` (food, fodder, its camp menu and `SyncData`), `CampRest`'s menu, `WildlifeBehavior`'s pressure map pattern,
A1 for the fishing and pick-up loops, `ItemRoster.AddToCounts`, `PartyHealingModel` postfix, `Hero.AddSkillXp`
(Scouting for foraging, a little Medicine for herbs).

### 7.5 Assets
- **Native:** fishing points and rods (`fishing_rod`, `fishing_rod_s`, `fishnet`), docks, `flow_fish_a`, the fish
  carry props, pick-up poses, scythes, baskets; the `villager_fishing` foley.
- **New:** two items (greens and berries, herbs; icons only); **fish in rivers** as particles and ripples (NEW_ASSETS
  2.2, low priority) improve the look but aren't needed; **forage plants** (a berry bush, mushrooms, a herb clump:
  small props, ~500-1,500 tris each; add to NEW_ASSETS 1.3), since native has none.

### 7.6 Performance budget
A fishing player is one agent in a loop; forage props are a few dozen per cell near the player (≤ 60 entities);
pressure maps are small arrays. Negligible.

### 7.7 Effort: 5 days
- fishing (spots, bites, items, quality, pressure, party fishing): 2;
- foraging spots and gathering: 1.5;
- items, herbs' healing, hay for fodder: 1;
- test: 0.5.

### 7.8 Test plan: `play:fishing`
`livingnew town_EN1 1 play:fishing`:
1. At a village fishing point at dawn: "Fish" starts the loop; a scripted key on bites lands 3 fish; the goods hold
   them; noon gives fewer.
2. Camp by water: "Send men fishing" adds fish after 4 camp hours.
3. A forest cell in summer: forage props appear on the navmesh; gathering adds food; the cell empties and regrows
   over forced days.
4. Herbs used in camp raise the healing rate for a day (the healing model's line in the tooltip).

---

## 8. A visible economy

**Goal (user):** caravans carrying visible goods, market stalls that thin in shortages, buildings constructed over
weeks.

### 8.1 The player experience
A caravan on the road is a string of mules and camels heavy with bales, jars and sacks; you can tell a grain caravan
from a wine one, and a rich one from a poor one by its length. In a town short of grain the bread stalls are bare,
beggars are many and the merchants shout prices; after a good harvest the same stalls are heaped. When the lord orders
a granary or new walls, the site is marked out, stone and timber pile up, scaffolds rise and men work on them for
weeks, until it stands.

### 8.2 Caravans with visible goods
- **Native:** a caravan is a `MobileParty` with `CaravanPartyComponent` (`CreateCaravanParty(owner, settlement,
  template, isInitialSpawn, leader, caravanItems, isElite)`) whose cargo is just its `ItemRoster`, traded in
  `CaravansCampaignBehavior` (`BuyGoods`, `BuyCategory`, `SellGoods`). `CaravanBattleMissionHandler` (MountAndBlade)
  dresses a caravan battle: it places `caravan_scattered_goods_prop` (or `villager_scattered_goods_prop`) behind the
  formation and, at each `caravan_animal_spawn` child, calls `Mission.SpawnMonster(animal, harness, pos, dir)`: camels
  for the Aserai and Khuzait (`pack_camel` / `pack_camel_unmountable` with `camel_saddle`, `camel_saddle_a/b`), mules
  elsewhere (`mule` / `mule_unmountable` with `aseran_village_harness`, `steppe_fur_harness`, `steppe_harness` or
  **`mule_load_a/b/c`**). `Baggage/BaggageTrain` already spawns pack animals with loads the same way, and
  PartyPresence shows caravans as walkers.
- **Build `CaravanLoads`:** for caravans shown near the player, pack animals = cargo weight / an animal's capacity
  (capped at 12), camels for the camel cultures and in the desert, mules elsewhere, each with one of native's three
  mule loads or the camel saddles. Native loads don't say *what* is carried, so the cargo's top categories add a prop
  on the load (grain and flour: `bd_sack_*` / `sack`; wine, oil, beer: `bd_barrel_*`, `_to_carry_kitchen_pitcher_a`;
  cloth and wool: `_to_carry_bd_fabric_c`, `carry_linen`; hides: `_to_carry_merchandise_hides_b`; pottery and tools:
  `crate_*`), attached to the animal's skeleton (**verify** the call for a prefab on an animal agent's bone:
  `Agent.AddSynchedPrefabComponentToBone` works for humans through the point code). The caravan master's talk gives
  price rumours (native `TradeRumorsCampaignBehavior`, `caravan_trade_rumors`) and what he carries.
- **Villagers** going to market (`VillagerPartyComponent`) get a donkey or a mule with sacks the same way.
- **Raiding a caravan** shows its goods spilt (`caravan_scattered_goods_prop`) where it fell.

### 8.3 Market stalls that thin
- **Native (checked):** `Town.MarketData` is a `TownMarketData`; `GetCategoryData(ItemCategory)` returns an
  `ItemData` with `Supply`, `Demand`, `InStore` and `InStoreValue`; also `GetSupply`, `GetDemand`, `GetPriceFactor`,
  `GetItemCountOfCategory`. **There is no shortage event:** poll daily, with `Settlement.IsStarving`,
  `Fief.FoodStocks` and `Town.FoodChange` for food, and `OnItemConsumedEvent` / `OnItemProducedEvent` if needed.
- **The props:** a town's market stalls are settlement props the loader instantiates from rows (`merchant_stand_*`,
  awnings, goods props `shop_prop_merchant*` (~140 kinds: armory, beer, weavery, smithing, flour, leather, horse,
  winery, bakery, pottery...), `merchandise_*`, and food piles `market_applePile`, `market_breadPile(2-4)`,
  `market_cabbagePile`, `market_cabbage_basket/crate`, `market_chicken_basket`, `market_hangedMeats(2)`,
  `market_flaxPile`, `market_leek_crate`, `foods_*`), so each is an entity we can show or hide.
- **Build:**
  1. **Builder table** (`settlement_spots.py` or a small new script): each goods prop in a town's market area gets an
     item category by its prefab name (fish, grain, fruit, meat, pottery, cloth, tools, weapons...), written as a
     column in the props table or a `native_market_goods_<world>.tsv`.
  2. **Runtime `MarketLook`:** on a visit, for each category, the share of its goods props shown = clamp(supply /
     the town's usual supply for it, 0.15-1) (a running baseline per town and category, saved small); hidden props go
     first from the stall's back. Rebuilt daily and at visit start, out of view where possible.
  3. **Shortage signs:** food stocks low: food stalls bare, more beggars (`sp_npc_beggar_*`), a crowd at the grain
     stall, a merchant line shouting the price (a subtitle bark when you pass); a glut (supply over 1.5x): heaped
     stalls (extra goods props from the same kit placed on the stall's top) and cheaper-price barks.
  4. **Market days** (Festivals) add stalls on the square (WISHLIST_WORLD 5's stall slots, from the same rebuild).
- **Villages:** the village's produce heap (sacks, logs, fish racks) scales with its stock (`Village.Settlement.ItemRoster`).

### 8.4 Buildings constructed over weeks
- **Native (checked):** `Town.Buildings` (`Building.CurrentLevel` 0-3, the public field `BuildingProgress`,
  `BuildingType`), `Town.BuildingsInProgress` (a queue) and `Town.CurrentBuilding`; `Building.LevelUp` / `LevelDown`
  fire `CampaignEvents.OnBuildingLevelChangedEvent(Town, Building, int)`; `BuildingHelper.CheckIfBuildingIsComplete`.
  A project takes weeks of construction points. **Scene levels:** `Town.GetWallLevel()` is the fortifications'
  level; `DefaultLocationModel.GetUpgradeLevelTag(n)` gives `level_1..3` (and `civilian level_N`), which go into
  `MissionInitializerRecord.SceneLevels`, and the engine shows or hides entities by level. The world's bake picked
  one level per scene.
- **Build `Construction`:** the current project's progress drives a site in the town:

  | Progress | Site |
  |---|---|
  | 0-10% | marked out: stakes and string (fence pieces), a cart of timber |
  | 10-40% | materials: `bd_wood_heap_*`, `stone_pile_*`, `log_pine_*`; carts arrive (A2 traffic) |
  | 40-95% | scaffolds (`castle_scaffold_*`, `wooden_platform_*`, ladders), 4-12 workers at `sp_npc_repair_set`-style points (A1), hammering sounds |
  | done | the site cleared; for walls, the next wall level if the world has it, else the scaffold leaves and the town is otherwise unchanged |

  - **Where:** each building type gets a site: walls on the wall's siege-layer segments (scaffolds against the outer
    wall), a fortification's keep at its keep, the marketplace and granary on the square's edge, the garrison and
    training field near the barracks, the aqueduct and lime kilns outside. A builder table gives each town a slot per
    type (a frame and a footprint), in the next rebuild; until then a free square spot.
  - **Wall levels:** a level change could swap the town's level-tagged entities (`level_1..3`) if the bake kept
    every level's entities with their tags; **verify in the builder** (`bake_entities.py`, `stream_settlements.py`)
    whether it keeps them or only the chosen level's. If only one, the level change shows at the next world rebuild
    (which then bakes all levels, hidden by tag). The scaffold story is the visible part either way.
  - **Your projects:** for a town you own, the steward's talk (Properties' court) shows the site's progress.
- **Villages** don't build natively; their repairs after a raid are `VillageScars`.

### 8.5 Systems and hooks
`CaravanPartyComponent`, `MobileParty.ItemRoster`, `Mission.SpawnMonster(item, harness)` (Baggage's call, as
`CaravanBattleMissionHandler`), `TradeRumorsCampaignBehavior`; `TownMarketData.GetCategoryData`, `ItemCategory`,
`Settlement.IsStarving`; `Town.Buildings`, `BuildingsInProgress`, `CurrentBuilding`, `OnBuildingLevelChangedEvent`;
A1 workers; A2 carts; `NativeSettlementLoader` (show and hide the town's prop entities; the per-settlement prop
rows).

### 8.6 Assets
- **Native:** pack mules and camels with their loads, every stall, awning and goods prop, heaps and logs.
- **New:** none required. The **ox with a yoke** (NEW_ASSETS 2.3) for building carts and the **donkey** for villagers
  improve it; a **crane** (a treadwheel crane for town walls) would be new art (medium building).

### 8.7 Construction pieces (native)
Scaffolds: `castle_scaffold_a/b` (town walls and keeps), `ship_build_scaffolding_*` (War Sails' shipyards; timber
frames that read as building scaffolds), `wooden_platform_*` and its ladders and fences (WILDERNESS 4.1). Materials:
`bd_wood_heap_*`, `log_pine_*`, `log_beech_*`, `battania_storage_wood_*`, `stone_pile_a-k`, `nord_rock_pile_*`,
`bd_pickaxe_*`, `bd_cart_a-c`. Workers: `sp_npc_repair_set` / `_upside_set` (`act_repair*` with `hammer_wooden`),
`sp_npc_villager_shoveling` (foundations), carriers in `as_human_worker_carry_wood_on_shoulder`. Native has no crane,
no hoist and no mortar trough.

### 8.8 Performance budget
- Pack animals: +2-12 agents per caravan near the player, inside PartyPresence's walker budget (caravans already show
  guards); +5 MB each caravan.
- Stalls: hiding is cheaper than showing; heaps add ≤ 50 entities a town.
- Construction: one site a town, 50-150 entities and 4-12 workers while visited.

### 8.9 Effort: 8.5 days
- caravan loads (cargo to loads, villagers' donkeys): 1.5;
- market goods: builder table 1, runtime and baselines 1.5, shortage and glut signs 0.5;
- construction sites (stages, slots for a first set of towns, workers): 3;
- test: 1.

### 8.10 Test plan: `play:economy`
`livingnew town_EN1 1 play:economy`:
1. A caravan near Epicrotea: its animal count and loads match its cargo (logged), camels in the desert.
2. Force Epicrotea's grain supply to 10%: the grain props are mostly hidden, beggars rise, a price bark plays; force a
   glut: heaps appear.
3. Force a project at 5%, 30%, 70% and 100%: the site goes through its stages; workers work; done clears it.
4. Save, load: the market baselines persist; the site is rebuilt from progress.

---

## 9. Life events in towns

**Goal (user):** weddings, funerals, executions, proclamations.

### 9.1 The player experience
Entering Pravend at noon: a crowd round a man on the steps reading a scroll: war is declared on the Sturgians. That is
how you hear it, if you haven't on the road. A week later, bells, and a wedding procession to the keep; if you are on
good terms with the clans you were sent an invitation by rider, and there is a feast in the hall. A lord falls in
battle; two days later his town buries him, and his heir stands at the grave. On the morning after you hand in a
captured bandit chief, a crowd gathers in the square; you can plead for his life.

### 9.2 Proclamations (the town crier)
- **Facts:** Knowledge already holds realm-wide facts (war, peace, a new ruler, a kingdom decision, a fief taken, a
  death of note) and spreads them with the realm's lords (SOCIETY 0, "proclamations").
- **Build `Crier`:** when a realm fact reaches a town of that realm (`KnowledgeBehavior.FactAdded` and the town as a
  holder), the town schedules a proclamation at the next 08:00, 12:00 or 17:00. The crier (a townsman with a bell; the
  culture's townsman character) walks to the square's `sp_notable_preaching_with_listeners` point (621 in the world;
  A1: `act_preacher` / `act_reader` with `schoolbook` in hand, its paired listeners on `act_listen_*`), rings (the
  bell event of `Festivals.RingBells`), and reads: the fact's text in the realm's voice as subtitles ("Hear ye! By
  order of King Derthert..."); `sp_npc_audience_trio` points and the crowd gather round (A1). A new ruler gets the
  coronation crowd's actions (`act_main_story_become_king_crowd_03-11`, `act_main_story_become_king_female_crowd_1-6`).
  The player within 40 m hears it: `PlayerNews.Deliver(fact, "the town crier at Pravend")`.
- **Native events behind it** (checked): `WarDeclared(IFaction, IFaction, DeclareWarDetail)`, `MakePeace`,
  `KingdomDecisionConcluded(KingdomDecision, DecisionOutcome, bool)`, `RulingClanChanged(Kingdom, Clan)`,
  `OnClanLeaderChangedEvent`, `KingdomCreatedEvent` / `KingdomDestroyedEvent`, `OnClanChangedKingdomEvent`, and
  `OnSettlementOwnerChanged`-type events (**verify** the last name); Knowledge's `LogFacts` already turns their log
  entries into facts.
- **Boards:** the proclamation is pinned to the notice board (section 3) for days after.
- **SOCIETY 1 decision 3** ("town criers and notice boards: no, yet") becomes yes with this batch.

### 9.3 Funerals
- **Trigger:** a lord, lady or notable dies (`CampaignEvents.HeroKilledEvent(victim, killer,
  KillCharacterAction.KillCharacterActionDetail, showNotification)`; the detail is one of Murdered, DiedInLabor,
  DiedOfOldAge, DiedInBattle, WoundedInBattle, Executed, ExecutionAfterMapEvent, Lost) and their home settlement is a
  town or castle (`Hero.HomeSettlement`, the clan's seat). `Lost` (no body) gets a memorial stone, not a burial.
- **When:** the funeral is held 1-2 days later at 10:00. It happens whether or not the player is there (nothing is
  simulated: if the player is not within 2.5 km at the time, the grave just appears). The player hears of it by the
  usual news.
- **The scene:** from the keep or the hero's house door (the lord's hall pocket's door, or a notable's house door) to
  the burial ground (a builder slot outside the walls; until then a free spot by the gate road): the funeral cart
  (section 1's kit), the heir and family (heroes of the clan present in town, shown by SettlementPeople, and cosmetic
  copies if not), mourners walking slowly, bells. At the grave the family kneel
  (`act_main_story_conspirator_kneel_down_*`: native has no grieving action), a short pause, then the crowd disperses.
  The grave stays (a stone pile and log marker, a carved stone for a ruler).
- **The player:** attend (stand at the grave: relation +3 with the clan's heir), speak to the heir (the native
  conversation with condolence lines; a native comment line where one exists), lay a gift (gold: relation +1 per 100,
  up to +5). Absent: no change.

### 9.4 Weddings
- **Trigger:** `CampaignEvents.BeforeHeroesMarried(Hero, Hero, bool)` (checked: native has no after-marriage event;
  `MarriageAction.Apply` fires this one) for two heroes, one of whose clans has a seat (town or castle). The player's
  own offers come through `OnMarriageOfferedToPlayerEvent` (Knowledge's couriers already carry them).
- **When:** natively the marriage is immediate; the ceremony is staged **3 campaign days later** at the seat (the time
  for guests to come), or at once for the player's own marriage (at the bride's or groom's family seat when the player
  next enters it, if not there now).
- **Invitations:** clans with relation ≥ 10 to either family get a letter by rider (`Couriers`, a new letter kind
  "invitation"); the player too. AI lords nearby with good relations may ride to the seat for it (**optional**:
  `SetMoveGoToSettlement` for idle lords within 10 km; a campaign effect, so behind its own switch).
- **The scene:** a procession from the gate or a house to the keep or the temple square (`empire_house_shrine_a` or
  a central spot), musicians playing (section 4), banners of both clans (native `banner_<culture>_keep`,
  `flag_stand_*`), and the ceremony with **native cutscene actions** made for it and never used in the sandbox:
  `act_cutscene_wedding_male`, `act_cutscene_wedding_female`, `act_cutscene_wedding_priest` (each with a `_loop`) and
  the crowd's `act_cutscene_wedding_crowd_01-05`; then the crowd cheers and the couple lead the way to a feast in the
  lord's hall pocket: tables with food (`bd_table_*`, `foods_*`), the couple
  at the high table, guests (lords present), music. The player present can toast the couple (relation +2 with both
  clans), give a gift (gold, an item: relation +1 per 100), dance (`sp_npc_dancing_with_audience`), and talk to every
  lord there, which is a rare chance to meet many at once.
- **Your wedding:** your companions and clan attend; your spouse's family; the bard sings it.

### 9.5 Executions
- **Triggers:**
  1. A hero executed: `KillCharacterAction.ApplyByExecution` / `ApplyByExecutionAfterMapEvent`, called by
     `ExecutionCampaignBehavior` (AI lords executing prisoners on their daily tick, on taking a settlement, in blood
     feuds, on `OnDeathMarkAddedEvent`), by the player's party screen (`PartyScreenLogic`), and by
     `RebellionsCampaignBehavior`. Natively it happens off-stage; here, a hero prisoner of a town's owner who is
     executed there is executed on its square the next morning, and one executed in the field gets only the news.
  2. Criminals: a captured bandit chief handed in for a bounty (section 3), and the town's prisoners of the bandit
     kind (`Settlement.Party.PrisonRoster`), now and then, under a harsh lord (Mercy low).
- **The scene:** the next morning at 09:00 on the square: the native **`gallows`** prefab (WILDERNESS 4.1) or a block,
  the prisoner kneeling (`act_main_story_conspirator_kneel_down_*` and loops, `act_cutscene_execution_prisoner_idle`),
  the executioner (`act_cutscene_executioner_idle`, `act_cutscene_executioner_action`; COMBAT 1.11 and 2.9), a crier
  reading the crime, a crowd. The killing itself is staged tastefully: the action, then a cut to the crowd's reaction
  (the camera is the player's own, so: the crowd's gasp sound and a blackout second if the player watches, or
  simply the scene ending as the axe rises; decision 9.11).
- **The player:** can plead for mercy (a talk with the lord or his steward: Mercy up, relation -2 with a harsh lord,
  the prisoner freed or sent to the mines), pay a blood price (gold), or watch. His own executions of heroes are
  deeds that the bard sings (badly for him in the victim's realm).
- **Timing a hero's execution:** the native action is immediate, so the scene is a re-enactment the morning after:
  the condemned is shown as a cosmetic copy (an agent of the dead hero's `CharacterObject`, never the hero). Pleading
  for a hero already killed natively is not possible; pleading works for bandit criminals (whom we decide to execute
  or not), and, with a prefix on `ExecutionCampaignBehavior`'s AI choice (**verify** the method), for a hero whose
  execution we delay until the morning (a behaviour change, behind its own switch).

### 9.6 Births (small, optional)
`OnGivenBirthEvent(mother, aliveChildren, stillborn)` (`PregnancyCampaignBehavior`) and `HeroCreated(hero,
isBornNaturally)`: when a lord's child is born at a seat, the bells ring, the crier announces it, and the next day a
naming feast is held in the hall (the wedding's feast kit); the native `act_cutscene_born_baby_*` actions and
`anim_stand_with_baby` with the `baby_right` prop give the parent holding the child. The player's own child: the
same at your hall (Properties). +1 day.

### 9.7 Systems and hooks
Knowledge (`FactAdded`, holders, `PlayerNews.Deliver`); `Couriers` (invitations); A1 (the crier, audience, dancers,
mourners, musicians); A2 (staging, timing, tear-down, the no-popping rules); `SettlementPeople` (heroes in town);
`InteriorLoader` / pockets (the hall feast); `ChangeRelationAction`, `GiveGoldAction`, traits; `Hero.HomeSettlement`,
`Clan.HomeSettlement`; the `CampaignEvents` named above (`HeroKilledEvent`, `BeforeHeroesMarried`,
`OnGivenBirthEvent`, `WarDeclared`, `MakePeace`, `KingdomDecisionConcluded`, `RulingClanChanged`); Banter
(companions remark).

### 9.8 Assets
- **Native:** `gallows`, banners and flags, tables and food, instruments, the kneel, executioner, wedding and baby
  actions, the coronation crowd's actions, the bell sound (`Festivals`).
- **Kitbash:** the funeral cart, the grave, a wedding arch (flag stands and greenery).
- **New (NEW_ASSETS):** graves and grave markers per culture (WISHLIST_WORLD 2's D4: kitbashed now, custom art later);
  a **coffin** (1-2k tris; native has none); the **wayside chapel** (a better wedding and funeral place for Vlandia,
  Sturgia and the Empire; native has no altar or chapel); a **bell** on a frame for criers (small).

### 9.9 Performance budget
One event at a time in a town (A2's budget): 10-40 extra agents for 5-15 real minutes (a wedding feast inside the
hall pocket), inside the visited town's ~250 cap by redistribution (the crowd *is* the town's people walking to the
event). ≤ 1 ms while it runs.

### 9.10 Effort: 9 days
- crier and proclamations (with boards): 1.5;
- funerals (scene, heir, grave, attendance): 2;
- weddings (invitations, procession, the cutscene actions, feast, toasts): 2.5;
- executions (scene, plea, staging): 2;
- test: 1.
- Births, if wanted: +1.

### 9.11 Decisions for the user (this section)
- **Executions:** show them (the action and the crowd, cut before the blow), or keep them off-screen (the crowd
  gathers, you hear it, the gallows stands)? Recommended: the cut.
  **Decided (user, 2026-10-18): shown** -- staged on the square and attendable, the blow included (section 11, 8).
- **Hero executions delayed to the morning** (a change to native AI timing), or re-enacted after the fact?
  Recommended: re-enacted.
- **Wedding guests:** may AI lords travel to weddings (a small campaign effect), or only lords already in town?
  Recommended: only those in town first.

### 9.12 Test plan: `play:lifeevents`
`livingnew town_EN1 1 play:lifeevents`:
1. A forced war declaration involving Epicrotea's realm: the crier reads it at the next slot; the player hears it
   from him (the source logged); the board shows it.
2. A forced death of a lord whose seat is Epicrotea: the funeral runs two days later; attending gives the relation;
   the grave stays.
3. A forced marriage of two lords with a seat: the invitation rider arrives; the ceremony and the hall feast run;
   a toast and a gift change relations.
4. A handed-in bandit chief: the execution is staged the next morning; a plea frees him.

---

## 10. Budget overview

Against today's world (17-18 GB private; ~2,000 fighters at 30 fps; walker cap 1,500; wilderness NPCs ≤ 60 within
500 m):

| Feature | Extra agents near the player | Entities | Memory | Main thread | When |
|---|---|---|---|---|---|
| 1 Roadside | 1-20 (one encounter) | 5-40 | ≤ +7 MB | < 0.1 ms | one at a time |
| 2 Work and life | ≤ 80 (re-assignment first) | ≤ 300 | ≤ +30 MB | 1-1.5 ms (measure) | near settlements, by day |
| 3 Jobs | 1-3 a minute at a gate | ~10 a board | ~0 | ~0 | during a job |
| 4 Tavern | +10-20 at night, 2-8 in a brawl | small | ≤ +10 MB | ≤ 0.5 ms | in a pocket |
| 5 Places | 0-5 (a cave's bandits) | wilderness budget | a cave pocket 10-20 MB | ~0 | near a place |
| 6 Contests | 6-12 + 20-40 crowd | 20-60 | ≤ +20 MB | ≤ 2 ms | a fair's contest |
| 7 Fishing, foraging | 0 | ≤ 60 | ~0 | ~0 | when used |
| 8 Economy | +2-12 per caravan; 4-12 builders | ≤ 200 | ≤ +20 MB | ≤ 0.5 ms | near caravans, in towns |
| 9 Life events | 10-40 (redistributed) | 20-80 | ≤ +15 MB | ≤ 1 ms | one event a town |

**Worst realistic case:** a visited town on a fair day with work going on, a contest running and a caravan arriving:
+150 agents (most redistributed), +80 MB, +3-4 ms. That is inside the headroom a 2,000-man battle needs, and no fair
stands in a battle. **During a battle near the player,** A2 holds new happenings, work points within the battle's
radius are released, and contests pause (they hand their budget back, as WISHLIST_WORLD 11's ambient systems).

---

## 11. Decisions for the user

1. **Encounter frequency** (section 1): a rider meets something every ~5-8 minutes on a busy road with
   `alive_encounters=1`; is that right, or rarer (every ~15 minutes)? Recommended: 1 as the default, 2 for "busy", 0
   off.
2. **Deeds and fame** (A4, 1, 4): should every deed spread (also the bad ones: robbing a carter, finishing a wounded
   man), or only what was seen by someone who knows you? Recommended: as seen, with the stranger's description if
   unrecognised.
3. **Jobs as native issues** (A3, 3): our jobs as `IssueBase` + `QuestBase` pairs (in the quest scroll and the native
   issue line; the save then depends on the mod's saveable types, as it already does) or as lighter rows of our own?
   Recommended: native issues.
4. **Native incidents over the world** (1.5): the ~103 native incidents are unseen in the world today. Stage the ones
   with a physical form and show the rest as inquiries over the world (recommended), or stage only the physical ones
   and drop the rest?
5. **Hunting contracts without wild species** (3): native tier only (culls of herds gone wild, meat for feasts) until
   NEW_ASSETS' deer, boar and wolf exist?
6. **Getting drunk** (4.3): a mild camera sway and a slower walk, or no effect on the player? Recommended: mild, a
   setting.
7. **Arm-wrestling and wrestling** (4.7, 6.6): worth the new clips (a struggle pair; a grapple throw pair), with the
   user doing the editor import click? Recommended: arm-wrestling yes (wave 3), throws later with COMBAT's grapples.
8. **Executions on screen** (9.5): the cut before the blow, or off-screen entirely? Hero executions re-enacted the
   morning after (recommended), or native AI's timing changed so they wait for the morning?
   **Decided (user, 2026-10-18): executions ARE shown.** Public executions in town squares -- of criminals, captured
   bandits, and lords executed by native's execution choices -- are staged physically and attendable, with the native
   executioner and kneel actions (`act_cutscene_executioner_idle` / `_action`, `act_main_story_conspirator_kneel_down_*`)
   and crowd reactions (`act_scared_reaction_*`, `act_cheer_*`). Hero executions are re-enacted the morning after (the
   native kill stays immediate). Built in `Gameplay/Alive/Executions.cs` (alive_events), tested in `play:lifeevents`.
9. **Wedding guests travelling** (9.4): AI lords riding to weddings (a campaign effect), or only those in town?
10. **Lore** (5.4): AI-drafted and edited by the user, or written by hand? How much invented history beyond what the
    game's texts say?
11. **Caves** (5.3): as interior pockets (more work, real caves) or shallow mouths only (cheap)? Recommended: mouths
    first, one pocket spike.
12. **Foraged items and sounds** (7.3, 2.5): two new items (greens and berries, healing herbs) and possibly hay, or
    native items only? A new dog bark (native has none)?
13. **Jousting** (6.3): native's unused jousting controller as a fourth fair contest, later?

---

## 12. Recommended build order: by alive-ness per effort

"Alive-ness" is how much of the world it changes, how often the player sees it, and whether it reacts to the
campaign. Ranked within waves by alive-ness per day; each wave can run as parallel sessions (different `Gameplay/`
folders), with the game test as the bottleneck.

### Wave 1: the world at work and the road with people on it (~22.5 days)
| # | Work | Days | Why first |
|---|---|---|---|
| 1 | **A1 `WorkPoints` + visible work** (section 2, without dogs): farmers, woodcutters, fishers, washers, smiths, repairers, porters by season and hour; children at play; herds out with shepherds | 8.5 | Changes every settlement at once; native animations at 6,982 spots that the decompile shows work as runtime objects; no world rebuild; fixes the "everyone stands" look that every later feature would otherwise inherit |
| 2 | **The crier and proclamations** (9.2) | 1.5 | Cheap; makes news physical in towns; uses A1's preaching and audience points and Knowledge's facts |
| 3 | **A2 `Happenings` + four roadside kinds**: pilgrims, refugees, broken wagon, wounded soldier; with A4 (deeds as facts) | 6.5 | The roads stop being empty; all four are driven by campaign state that already exists (looted villages, battle sites, feast days, weather) and need no new assets |
| 4 | **Native incidents made physical** (1.5) | 1 | ~103 written native events that the world never shows today: the physical ones staged by A2, the rest as inquiries; lots of content for a day |
| 5 | **Tavern music and native board games** (4.2, 4.5) | 3 | Native code (`MusicianGroup`, `MissionBoardGameLogic`) that never runs in the world; Phase 4 item 5's design is ready; the tavern fills with sound and something to sit down to |
| 6 | **Fishing** (7.2) | 2 | A1's fishing loop + Survival's food; a quiet thing to do at camp |

### Wave 2: things to do, and the town's own life (~34.5 days)
| # | Work | Days |
|---|---|---|
| 7 | **Odd jobs and notice boards** (section 3: A3, boards, escort, courier, bandits, bounties) | 8 |
| 8 | **Discoverable places, first cut** (5: discovery, A5 marks, lore, caches and trails, shrines; on the sited ruins, landmarks and hermitages) | 7 |
| 9 | **The other four roadside kinds** (deserters on the native parties, lost child, duel, funeral procession) | 4.5 |
| 10 | **Brawls, drinks and the bard** (4.3, 4.4 on native `StartFistFight`, 4.8) | 5.5 |
| 11 | **Funerals and weddings** (9.3, 9.4, with the native wedding actions) | 5 |
| 12 | **Caravan loads and market stalls that thin** (8.2, 8.3) | 4.5 |

### Wave 3: set pieces and what needs new art or the builder (~29.5 days)
| # | Work | Days |
|---|---|---|
| 13 | **Festival contests** (6: the native archery and horse-race controllers ported, fist bouts), with Wilderness C's fairs | 7 |
| 14 | **Construction over weeks** (8.4), with the builder's slots | 3.5 |
| 15 | **Dogs** (2.5: a monster entry on the native mesh) and the rest of foraging (7.3) | 4 |
| 16 | **Gate guard duty and hunting contracts** (3; hunting richer once NEW_ASSETS' animals exist) | 2 |
| 17 | **Executions** (9.5) | 2 |
| 18 | **Lookouts, caves and old battlefields** (5; builder caves and fields) | 4.5 |
| 19 | **Dice and arm-wrestling** (4.6, 4.7; the arm-wrestling clips by COMBAT 3.1's route) | 3.5 |
| 20 | **Writing pass and tests at the milestone** (lines, lore, songs; the `play:alive` regression) | 3 |

Optional extras outside the waves: births (9.6, +1), jousting (6.3, +1.5).

**The first useful slice is wave 1, about 22 days.** It needs no world rebuild and no new art. After it, villages
and towns work by the season and hour, roads have pilgrims, refugees, broken carts and the wounded of real battles,
native incidents finally appear, towns hear the news from a crier, taverns play music and offer board games, and
you can fish at camp.

A milestone regression, `play:alive`, runs every feature's test in one game (as `play:all` does), behind the switches
`alive_work`, `alive_encounters`, `alive_jobs`, `alive_tavern`, `alive_places`, `alive_contests`, `alive_fishing`,
`alive_economy` and `alive_events`, all off until their own test passes.
