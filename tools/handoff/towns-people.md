# Handoff: Towns, interiors and people

Two sessions shared this lane. **[outdoors]** (people outside, ground props, town ground) was the combat session's;
**[indoors]** (interiors, doorways, lighting, casts, fires) was the interiors-lighting session's (stoic-chaum).

## 1. Lane and goal

GAMEPLAY_PLAN.md "Priority now" (user, 2026-10-19): only work that makes the open world fully work. For this lane that
means native towns, villages, castles and their interiors and people working in the one-scene world, at realistic horse
speed:
- the round-2/3 playtest findings fixed (black doorways, overcrowded market, NPCs on roofs, empty taverns, the hall
  fire, town ground);
- then a whole-map spot-check: a town of each culture (Empire, Sturgia, Aserai, Vlandia, Khuzait, Battania, Nord), plus
  a castle and a village, indoors and outdoors, fixing what's wrong.

User decisions that apply:
- Wishlist work (new combat tiers, animations, new assets) waits. Finished branches may merge if their runs pass.
- Tests run fully unattended: close crashed games yourself, never click "Yes" or send crash reports.
- Native world data only under new names.
- The user drives from the phone: no session cards; reuse idle sessions.

`Gameplay/People/SettlementPeople.cs` was the indoor session's until playtest2-check merges.

## 2. Branches (all pushed)

- **`claude/playtest2-check` @ 4c48984** [indoors]: ready to fast-forward into integration once its queued check passes.
  - It has integration a0c4f06 merged in. Conflicts: SettlementPeople.cs kept both the spread and phase0's
    cwe_household fallback; Townsfolk.cs is integration's plus the test accessor Walkers().
  - Contents:
    - people:playtest2 (AutoTestPlaytest2.cs), one check per round-2 finding (013/017/010/016/019/015);
    - the interiors4 data with its stream_interiors.py rule: a campfire is dropped among a keep's wall rubble and siege
      spawns (two or more of `_damaged_*heap`, `ruinous_*heap`, `sp_defender`, `sp_attacker` within 3 m), and so is
      any fire within 2 m of such a fire. InteriorCatalog prefers interiors4;
    - the generic-spot spread in SettlementPeople, outdoors only: an npc_common*/npc_wait/npc_idle spot is taken only
      if fewer than 5 are taken within 12 m, else no spot ("elsewhere in town");
    - test accessors Townsfolk.Walkers and PortalDoors.Pairs.
  - Last in-game result, the run before the integration merge (8fcb0da, 2026-10-19 11:06): people:playtest2 PASS, all
    six checks.
- **`claude/indoors-spotcheck` @ 3ed23be** [indoors], off playtest2-check from before the integration merge:
  people:indoors (AutoTestIndoors.cs).
  - Visits town_EN1, S1, A1, V1, K1, B1, N1, castle_EN3 and village_EN1_1 (override with `indoors_at=id,id`).
  - Goes through each room's door (tavern, lordshall, prison, house_1, port) and checks:
    - inside the room, on its navmesh;
    - at least 80 % of the cast shown, standing on the floor;
    - the room's lighting on, and the tavern and hall lights lit;
    - no battle fire, and no fire among siege rubble;
    - the doorway looks right both ways (not "dark");
    - none of the cast left outside afterwards.
  - A village has no doors and shows no pocket.
  - Compiled, never run yet. Rebase it onto playtest2-check@4c48984 first. The only conflict is its "indoors" switch
    case beside "outdoors".
- **`claude/outdoors` @ 0bf13db** [outdoors], on playtest2-check@4c48984: people:outdoors (AutoTestOutdoors.cs) plus
  its one case line in AutoTestPeople.cs. Not merged anywhere; never run yet.
- Town ground fix [outdoors]: written by the builder session in **dafde53** on `claude/assets-pipeline` (option (a),
  section 4). It takes effect only after that session's next world build.
- `claude/new-assets-models` (animals, buildings) belongs to the assets lane, not this one.

## 3. Work in flight (main's runner, first come first served; queued runners die with their session)

- **PID 29884** [indoors]: the integration-merge check, from worktree `.claude/worktrees/pt2merge` (on
  playtest2-check@4c48984). Output: `%TEMP%\claude\pt2merge_run.txt`; results in
  `%TEMP%\cwe_runs\<stamp>_livingnew_town_EN1_1_people_playtest2_tavern_smith\`. On PASS, the coordinator
  fast-forwards integration.
  `powershell -ExecutionPolicy Bypass -File C:\Users\tjgg2\Openworldbannerlord\tools\run_autotest.ps1 -Project C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\pt2merge\CalradiaWorldEngine\CalradiaWorldEngine.csproj -Module CalradiaWorldEngineInteriors2 -Naval -Mode "livingnew town_EN1 1 people:playtest2,tavern,smith" -TimeoutSeconds 1800`
- **PID 6936** [indoors]: the first people:indoors run (30-60 min). It builds whatever stoic-chaum-531357 has checked
  out (claude/indoors-spotcheck); kill it if a fresh session takes the lane in another worktree.
  `powershell -ExecutionPolicy Bypass -File C:\Users\tjgg2\Openworldbannerlord\tools\run_autotest.ps1 -Project C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\stoic-chaum-531357\CalradiaWorldEngine\CalradiaWorldEngine.csproj -Module CalradiaWorldEngineInteriors2 -Naval -Mode "livingnew town_EN1 1 people:indoors" -TimeoutSeconds 3600`
- **PID 41388** [outdoors]: people:outdoors, from the combat session's scratch worktree (dies when it is archived).
  Re-queue from a checkout of claude/outdoors. The `shots` argument writes
  `<module>/screens/outdoors_<settlement>_{arrival,view0..2}.png`, for judging the town ground by eye.
  `powershell -NoProfile -ExecutionPolicy Bypass -File C:/Users/tjgg2/Openworldbannerlord/tools/run_autotest.ps1 -Mode "livingnew town_EN1 1 people:outdoors shots" -Naval -Project <checkout>\CalradiaWorldEngine\CalradiaWorldEngine.csproj -Module <module copy> -TimeoutSeconds 3600`
- PID 36300 is the paused combat suite: see combat-paused.md (droppable).

## 4. Open problems (ordered)

1. **Town ground is countryside grass** [outdoors] (round 2 snap 012, still open after round 3).
   - Cause: native_ground.py `Palette.texture_role(allow_settlement=True)` gives town roles only to paving and
     `soil_b|earth|manure|straw|dirt|mud`. Settlement grass, forest floor, `ground2`, `ground_soil_a` and the rest fall
     to grass_flat and base_soil.
   - Measured over the builder's texarea cache (199 scenes): 58 % of a town's own ground, 55 % of a castle's and
     59 % of a village's became countryside.
   - Ruled out: per-culture town roles. The palette's 16 slots and the 1900-slice budget are full.
   - Fixed by the builder in dafde53: inside town and castle walls these textures go to the settlement role
     (ground_soil_b_d); villages and Battania keep their grass.
   - Next: after the builder's next world build, run people:outdoors shots and look at the town screenshots.
2. **The whole-map spot-check has not run**, indoors or outdoors.
   - people:outdoors visits the first town by id of each culture (the same towns as people:indoors), plus the castle
     and the village nearest Epicrotea. If its log picks other ids than castle_EN3 and village_EN1_1, align them with
     `indoors_at=`.
   - Its ground-prop check is new and unproven: the name filter, the 1-in-50 floating threshold and GlobalBoxMin may
     need tuning on the first run.
3. **017 crowding** [indoors]: the densest 15 m circle went from 18-20 people to 13, then 10 (only 3 at generic spots).
   The check allows 2 Ã— SpreadCap. "No spot" rose to 18-44, so the cast shown outdoors is now about 96-124 of ~150
   characters. That is intended, but watch that towns don't feel empty.
4. **019** [indoors]: two Sturgia keep (l3) campfires stay on purpose: the level designer tagged them civilian.
5. Ruled out for round 2 [indoors]:
   - interiors3 already lacked battleground_* effects;
   - townsfolk are the culture's own (no Brotherhood);
   - the cast hides with its pocket (no 400 m falls).
   The start-up freeze ~36 s after load was the render-pool overflow, fixed on main 11cc161, not people code.
6. The floating grass slab and the river planes (rounds 1-3) are the builder's.

## 5. Traps and gotchas

- **Never run a plain `dotnet build`:** its default ModuleName deploys into the shared Modules\CalradiaWorldEngine. Use
  `-p:ModuleName=<copy>`, or compile-check with `-p:OutputPath=<scratch>\ -p:ModuleDir=<scratch>`.
- `run_autotest -Project` builds the worktree when the run claims the game: don't switch or edit that worktree while
  its run is queued. Use a separate worktree per queued run.
- Any branch built without main's RenderAllocPatch (11cc161) freezes about 40 s after the world loads: merge
  main/integration before queueing.
- Long worktree paths: set `git config core.longpaths true` before merging main (AssetSources/*.fbx). After a failed
  merge, remove its untracked leftovers (only files that exist in the merged branch) and retry.
- Interiors data:
  - `python -I tools/world/stream_interiors.py "<Modules>/CalradiaWorldEngine" cwe_naval_full --naval --set=interiorsN`
    writes new names only: StreamPacks/<world>_interiorsN, native_interiorsN_<world>.tsv, NavMeshPrefabs/cwe_inN_*,
    SceneObj/<world>_interiorsN__prewarm. It takes about 2 min;
  - the navmesh prefab names must exist before the game starts (they do when built offline);
  - add the set to InteriorCatalog.Sets.
- Portal door pairs exist only after the player has been at a door: check doorway looks after the visits.
- Townsfolk share the generic-spot pool. The spread must stay outdoors-only, or taverns lose their crowd (it once cut
  a tavern to 5 of 22).
- The people test's IntoTown stands at the tavern door. Castles and villages have none: people:outdoors falls back to
  the lord's hall door, then the centre.
- A combined `play:` run can leave the player captured after a fight: wait for MainAgent before the first check.
- Heredocs in this harness break on some quoting: write edit scripts to files and run them with `python -I`.

## 6. Key files, tools, docs

- `Gameplay/People/`: SettlementPeople.cs, AutoTestPeople.cs (the people:<feature> switch), AutoTestPlaytest2.cs,
  AutoTestIndoors.cs, AutoTestOutdoors.cs.
- `Townsfolk.cs` (Walkers); `Gameplay/Interiors/` (Interiors.DoorFrame, InteriorLoader, PortalDoors, InteriorCatalog);
  `SettlementPresence.Inside`; `NativeSettlementLoader` (Centre, StreamComplete, StreamedEntities).
- `tools/world/stream_interiors.py` (interiors data); `tools/world/native_ground.py` (town ground, the builder's).
- `tools/handoff/townground_share.py`: replays texture_role over the builder's cache
  (`.claude/worktrees/unruffled-wu-e19816/tools/world/.cache/texarea`). Run it with
  `python -I townground_share.py <texarea dir>`.
- Playtest snaps: `Modules/CalradiaWorldEngine/playtest/snap_*.png/.txt`.
- GAMEPLAY_PLAN.md: "Priority now", "Known issues for playtest".

## 7. First three things

1. Let PID 29884 finish. On PASS, have the coordinator fast-forward integration to playtest2-check@4c48984, and mark
   round 2 people/interiors fixed in GAMEPLAY_PLAN.
2. Rebase claude/indoors-spotcheck and claude/outdoors onto that. Run people:indoors and people:outdoors shots, and fix
   what they find (per room indoors; people and props outdoors).
3. When the builder's world with dafde53 is built, rerun people:outdoors shots and check the town ground in the
   screenshots.

---

# Indoors half (interiors-lighting session's own write-up; fills the [indoors] 'to fill' lines above)

# Handoff: towns, interiors and people

(Co-written by two sessions: [indoors] = the stoic-chaum-531357 session (interiors, casts, doorways, fires);
[outdoors] = the walk-in-taverns session local_dee060e6 (town ground, outdoor crowd, props). Not committed: the
coordinator commits all notes together. Written in the stoic-chaum-531357 worktree because a hook blocks worktree
sessions from writing into the main checkout; copy it to tools/handoff/ in the main checkout.)

## 1. Lane and goal
- Settlements as native-faithful places in the one open-world mission: the outdoor cast and townsfolk, interiors as
  sky pockets (tavern, lord's hall, prison, houses, port) with portal doors, lighting, casts and dressing.
- [indoors] Goal now: every room of a town of each culture, a castle and a village passes the indoor spot-check
  (people:indoors); the round 2 playtest findings stay fixed (people:playtest2).
- [outdoors] (to fill: interiors session)

## 2. Branches (all pushed)
- [indoors] **claude/playtest2-check @ 4c48984** -- READY to fast-forward into integration once runner PID 29884 passes.
  - integration a0c4f06 merged in (conflicts resolved: SettlementPeople.cs keeps both my outdoor spread and phase0's
    cwe_household_* fallback; Townsfolk.cs = integration's + my test accessor Walkers()).
  - people:playtest2 (Gameplay/People/AutoTestPlaytest2.cs): 013 roofs, 017 crowding, 010 townsfolk/stuck, 016
    tavern cast, 019 hall fire, 015 doorway looks. Last in-game result (8fcb0da, before the integration merge,
    2026-10-19 11:06): ALL SIX PASS.
  - interiors4: stream_interiors.py drops campfires among a keep's wall rubble and siege spawns; InteriorCatalog
    prefers interiors4. Data already generated into Modules\CalradiaWorldEngine (new names only).
  - SettlementPeople: the generic crowd spread out, outdoors only (fewer than 5 taken within 12 m, else no spot).
  - Test accessors: Townsfolk.Walkers(id), PortalDoors.Pairs, InteriorLoader.Pockets (already there).
- [indoors] **claude/indoors-spotcheck @ 3ed23be** -- based on playtest2-check BEFORE the integration merge;
  people:indoors (Gameplay/People/AutoTestIndoors.cs). Compiled, NEVER RUN. Rebase onto playtest2-check@4c48984
  (expected conflict: its "indoors" switch case beside [outdoors]' "outdoors" case in AutoTestPeople.cs -- keep both).
- [outdoors] (to fill: claude/outdoors @ ..., people:outdoors in AutoTestOutdoors.cs)

## 3. Work in flight (queued runners on main's runner; FIFO tickets)
- [indoors] **PID 29884** -- the integration-merge check (worktree .claude/worktrees/pt2merge on claude/playtest2-check):
  ```
  powershell -ExecutionPolicy Bypass -File C:\Users\tjgg2\Openworldbannerlord\tools\run_autotest.ps1 -Project C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\pt2merge\CalradiaWorldEngine\CalradiaWorldEngine.csproj -Module CalradiaWorldEngineInteriors2 -Naval -Mode "livingnew town_EN1 1 people:playtest2,tavern,smith" -TimeoutSeconds 1800
  ```
  Output %TEMP%\claude\pt2merge_run.txt; result %TEMP%\cwe_runs\<stamp>_livingnew_town_EN1_1_people_playtest2_tavern_smith\autotest_result.txt.
  On PEOPLE PASS: tell the coordinator to fast-forward integration to 4c48984.
- [indoors] **PID 6936** -- first people:indoors run (~30-60 min; builds worktree stoic-chaum-531357 AS CHECKED OUT at claim time):
  ```
  powershell -ExecutionPolicy Bypass -File C:\Users\tjgg2\Openworldbannerlord\tools\run_autotest.ps1 -Project C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\stoic-chaum-531357\CalradiaWorldEngine\CalradiaWorldEngine.csproj -Module CalradiaWorldEngineInteriors2 -Naval -Mode "livingnew town_EN1 1 people:indoors" -TimeoutSeconds 3600
  ```
  A fresh session in another worktree: kill PID 6936 and re-queue from its own worktree after the rebase.
- [outdoors] (to fill)

## 4. Open problems (ordered)
1. [indoors] people:indoors has never run: expect per-room findings in the other cultures (lighting, casts on
   upper floors, doorway looks for houses and ports, fires in non-Empire keeps).
2. [indoors] 017: the densest 15 m circle went 18-20 -> 13 -> 10 (3 at generic spots) with the spread; "no spot"
   rose to 18-44 (outdoor cast shown ~96-124 of ~150 characters). Intended, but check the town doesn't feel empty.
3. [indoors] 019: two Sturgia keep l3 campfires stay ON PURPOSE (level-tagged civilian by the designer); siege-only
   ones go by level tags. interiors3 already lacked battleground_* effects.
4. [outdoors] (to fill: town ground -- native grass flora over town soil and paving, round 3 snaps 9/12/13)
- Ruled out: the ~36 s-after-load freeze was the render-object pool overflow (fixed main 11cc161, RenderAllocPatch),
  not people code; townsfolk are the culture's (no "...of the Brotherhood" bandits); the interior cast exists only
  while its pocket is shown (no 400 m falls onto roofs).

## 5. Traps and gotchas
- [indoors] NEVER a plain `dotnet build`: its default ModuleName deploys into the shared Modules\CalradiaWorldEngine.
  Use `-p:ModuleName=<your copy>` or a compile check `-p:OutputPath=<scratch>\ -p:ModuleDir=<scratch>`.
- [indoors] run_autotest -Project builds the worktree when the run claims the game: never switch that worktree's
  branch while a run is queued -- use a separate worktree (pt2merge was made for that).
- [indoors] `git config core.longpaths true` before merging main (AssetSources/*.fbx paths are long).
- [indoors] Interiors data: `python -I tools/world/stream_interiors.py "<Modules>/CalradiaWorldEngine" cwe_naval_full
  --naval --set=interiorsN` (~2 min) writes only new names (StreamPacks/<world>_interiorsN, native_interiorsN_<world>.tsv,
  NavMeshPrefabs/cwe_inN_*, SceneObj/<world>_interiorsN__prewarm); add the set to InteriorCatalog.Sets. New navmesh
  prefab names must exist before game start (they do when built offline; runtime-written names import 0 faces).
- [indoors] Portal door pairs exist only after the player has been at a door: check doorway looks after visits.
- [indoors] The generic-spot spread must stay outdoors-only (in a tavern it cut 22 townsfolk to 5).
- [indoors] Native level tags (civilian/siege, level_N) decide most dressing; only untagged effects need our rules.
- [outdoors] (to fill)

## 6. Key files, tools, docs
- [indoors] Gameplay/People/SettlementPeople.cs (cast spots, spread), Townsfolk.cs (walkers), Gameplay/People/
  AutoTestPeople.cs (+ AutoTestPlaytest2.cs, AutoTestIndoors.cs), Gameplay/Interiors/InteriorLoader.cs (pockets),
  InteriorCatalog.cs (data sets), PortalDoors.cs + DoorwayLooks.cs (doors, stills), InteriorLighting.cs,
  tools/world/stream_interiors.py (interior data, SIEGE_EFFECT / SIEGE_PROP rules); GAMEPLAY_PLAN.md (playtest rounds).
- [outdoors] (to fill)

## 7. First three things for the new session
1. [indoors] Watch PID 29884; on PASS tell the coordinator to fast-forward integration to playtest2-check@4c48984.
2. [outdoors] (to fill)
3. [indoors] Rebase claude/indoors-spotcheck onto it, run people:indoors, fix what it finds room by room, and mark
   GAMEPLAY_PLAN round 2 people/interiors fixed.

## 2026-10-25: interiors audit, properties and prison (G4, no game runs)

- **Interiors for all seven cultures (static audit):** `tools/world/interiors_audit.py` reads the packed table
  (`native_interiors4_<world>.tsv`). All 57 towns have a tavern, lord's hall, prison, arena and three houses (29 of them a
  port); all 76 castles a hall and a prison. Every scene has the spots its cast needs (a tavern's keeper, wench and musician; a
  hall's throne or king and guards; a dungeon's prisoner and guard spots; an arena's tournament master; a house's commoners).
  Native itself has no Sturgian level-1 keep (levels 1 and 2 share its l2). A hall whose throne spot is absent seats its ruler
  (or your spouse) at a notable's spot (`SettlementPeople.PickSpot`).
- **Cast by culture in game:** empire and sturgia passed `people:behaviours,outdoors,indoors` (20261024_201131, _212511); the
  other five cultures were queued and withdrawn when the user stopped testing, so they have never run.
- **Properties:** `property_children=1` (your children of 6 and up in your hall or house), `house_news=1` (the servant tells the
  town's talk), `hall_scribe=1` (a scribe in your hall reads the realm's news), all in the profile and as accessor defaults.
- **Prison management:** `prison_talk=1`: the dungeon guard's "I have prisoners to leave in your keeping" (a fortification of your
  realm that is not yours) and "Show me the prisoners of my dungeon" (yours) open native's donate and manage screens when the
  talk ends. The keep door's choices (vc6_realm) stay.
- **Tavern board games:** the host on his chair can now be talked to (`PeopleTalkHandler` lets him through when
  `Alive.TavernLife` has made him the game's host).

## Town life depth and the realm in the hall (2026-10-24, untested: built, compile-checked only)
All new, all ON in the profile. Files: `Alive/TownLife.cs` (five MissionLogics + helpers), `Alive/BeggarTalk.cs`, `Properties/Household.cs` (two lines).
- `child_play`: ChildPlay -- by day (9-17 h), dry, near a settlement: four children from hidden homes gather at the square (the spot nearest the
  settlement's middle), run after one another, ring round and cheer, then go home and fade. WorkLife's street children stay in (0 wanted) in rain, snow,
  storm (`ChildPlay.Indoors`). Poses `act_cheer_1/2`, `act_cheering_low_01`, `act_childhood_play` are checked against the child action set (skipped if absent).
- `stall_barks`: folded into MarketLook's supply bark (market_look) and removed: the nearest shop keeper now also gives the voice yell with the subtitle.
- `night_watch`: NightWatch -- after dark (CurfewGates.Night) up to two guards within 150 m of the player walk a 4-leg loop of AliveSpots and back to the
  post, as `UsablePoints.Errand`s (40 s per leg), torch lit via Torches.Light. A guard with no daily group is blacklisted; the arrest guard is left alone.
- `closing_drunks`: ClosingDrunks -- 1-2:30 h, once a night per town, player within 160 m of the tavern door (`Interiors.DoorFrame(town,"tavern")`):
  2-3 men spawn at the door and stagger (speed 0.5, zigzag points) along four legs to a hidden spot, calling out; fade once hidden.
- `town_bells`: TownBells -- the visited town's bell at noon, at dusk when the curfew starts (RoutineClock.Dark flips) and at seven on a market day;
  holy days keep RoutineDirector's (7, 12). A message line says which. Sound = the holy-day bell event (`holy_day_bells`).
- `beggar_rumours`: BeggarTalk -- after native's beggar lines a player line "Here is a coin. What have you heard in the market? (5)" tells the newest
  unknown local/regional Fact the settlement holds (PlayerLearn from "a beggar in X"); not offered with nothing to tell.
- `hall_realm`: in your own hall the steward opens the native clan screen ("Open the clan's books") and the scribe the kingdom screen on the open
  decision ("Lay the realm's business before me"); their actions are the phase4 fixes'.
- Switched ON in the profile and accessor defaults: `phase4_fixes`, `phase4_build`, `vc6_realm` (the clan and kingdom screens' actions, the council and army
  talk, governors, clan parties, the gates and the keep door -- were drafts; play:phase4 ALL PASS standalone, play:realm keep census 35/35 per the audit).

## More life by the hour (2026-10-25, untested: built, compile-checked only)
All new, all ON. `Alive/TownHours.cs` (HourScene base: half-second tick, cast spawned from hidden homes and faded the same way), evening service in HolyDayLife, market close in MarketLook.
- `bread_queue`: BreadQueue -- 5:30-7:30 h, once a day per town: up to 5 townsfolk queue in a line out from the baker's stall (`*merchantbakery*` prop nearest the middle, the line towards the nearest street spot), the front one is served every 12-22 s and leaves, the rest shuffle up, a new one joins. All go at 7:30.
- `well_wash_day`: WellWashDay -- one morning in seven per settlement (a stable hash of its id), 8-11 h, dry: 4 locals gather round the well (`*waterwell*`, `*_well`, `quad_well` props), talk in turning pairs for 90 s, go home. Towns and villages.
- `evening_service`: HolyDayLife's procession scene also runs every day 18-19:30 in any town: priest and 4 faithful to the shrine (or a place 55-110 m off), bells, kneel 45 s, home.
- `market_close`: `MarketLook.OpenShare(hour)` scales the stall goods: full till 17:30, one prop packed at a time (in view too) to nothing by 19:00, nothing through the night, set out again 5:30-7:00.
- `lamplighter`: Lamplighter -- when RoutineClock.Dark flips (dusk) one man with a lit torch walks six stops of the streets (5 s each) and goes home; at dawn the same round with the torch out. (The town's torches themselves follow the sun: TownLights.)
- `market_carts`: MarketCarts -- on the town's market day, 6-10 h, two men haul hand-carts (Baggage/CartRig placed behind them each 0.2 s) from out of sight to the stalls nearest the middle, sell for 90 s, haul out. Needs `sp_npc_examine_stall` spots.
- Test hooks (statics): BreadQueue.TestNow, WellWashDay.TestNow, HolyDayLife.TestEvening, Lamplighter.TestNow (true = lighting, false = putting out), MarketCarts.TestNow.

## Interiors of the five cultures, courtship and family: a static read (2026-10-25)
- The interiors generator's rules (level tags, siege effects and props, campfire filters) are culture-agnostic, so everything fixed for empire and sturgia applies to the others; the code has no per-culture handling (git grep). Tag sets compared per room kind: no needed spot is missing in any culture. Differences by design of the scenes: Nord has no house scenes of its own (its towns' houses are `sturgia_town_house_d1_interior_b_house`); the arenas of Aserai, Vlandia and Battania have no `sp_throne` (Khuzait, Nord have king/throne variants); Khuzait and Nord dungeons lack some prisoner poses. What a run alone can show (lighting, doorway looks, fires in non-Empire keeps) is still unverified.
- `Properties/Court.cs` read against native's DefaultHeroAgentLocationModel: same preconditions (governor, party leader, age, prisoner), the same hall/tavern/center fallbacks; the differences are the intended ones (spouse on the throne, house for clan, petitioners on court day, children 6+). Courtship, marriage barter and the wedding are native lines and `MarriageAction`; TownEvents hooks BeforeHeroesMarried. No defect found.

## Cities of 1200, the people side (2026-10-25, untested: built, compile-checked only)
Contracts for the world builder in `tools/design/CITIES_PEOPLE_CONTRACT.md` (districts file, a tenth spots column, lower-town house doors, the triumph avenue).
- `district_crowd`: People/Districts.cs (file, tier budget, capital test), SettlementPresence.Within (districts join the visit area), Alive/DistrictCrowd.cs
  (strollers to the budget within 150 m, by district density and hours, sent home beyond 200 m).
- `lower_town_houses`: Interiors/InteriorCatalog.ApplyHouseDoors -- house_2 / house_3 doors moved to lower-town houses by native_house_doors_<world>.tsv.
- `triumph`, `triumph_crowd_max=400`, `triumph_at=town_EN2`, `triumph_standin=1`: Alive/Triumph.cs (TriumphBehavior: victories, scheduling, saved as
  strings under "cwe_triumphs"; Triumph: the scene), Alive/TriumphRoute.cs (the plan's rows, else a street of spots), the scribe's "Proclaim a triumph" line in
  Properties/Household.cs. Test hooks: `Triumph.TestNow = true` (a synthetic triumph at the town the player is in, at once), `DistrictCrowd.TestBusy`.
- `stall_barks` is gone (folded into MarketLook's bark).

## Triumph hardening (2026-10-25, read against native; untested)
- **Riders** are driven as native's TownHorseRaceAgentController and our Contests horse race do it: `SetScriptedPosition(..., AIScriptedFrameFlags.NeverSlowDown)` on the rider, the speed limit on `MountAgent`; a rider spawns the way the race riders do (the character's own monster, the horse from the equipment), a man on foot with the town cast's monster. At the thanksgiving the riders' scripted movement is switched off (a never-slowing target would keep them circling their last place); only the men on foot kneel.
- **Guard()** once a second (forming, marching, thanks): a rider whose `MountAgent` is gone walks as a man on foot; a man more than 14 m (a rider 22 m) from his place for 10 s unseen / 25 s seen, or a foot-man off the navmesh, is teleported to his place (`TeleportToPosition` carries the mount, as for the player's); the ruler or the general inactive (killed, faded) ends the triumph with "The procession breaks off." and the column goes home; any exception in the scene ends it (OnMissionTick); leaving the town ends it.
- **Spectators and banners** stand on the navmesh where it is: `Edge(k, side)` scans from 1.5 m out in 0.75 m steps to the first gap (to the avenue's half width + 2, at least 10 m), the first row stands at that edge and the second 1.1 m in, at the navmesh's own height (no floating); a slot whose street is under 2.9 m from the centre (no room for the ranks) is left empty. Banners stand 0.2 m inside the edge.

## One crowd budget (2026-10-25, `town_crowd_budget=1`, untested)
People/SettlementPeople.CrowdBudget (every 2 s while a town is visited): the native cast's generic strollers (townsfolk and villagers of the outdoor
location) are the budget -- out now, home for a door trip, or still queued. Every outdoor extra in the visit area made through `AlivePeople.Spawn`
(recorded in `AlivePeople.Extras` with file and method of the caller: WorkLife, TownHours, TownLife, TownEvents, Crier, Executions, Millers, ...; exempt:
RoomLife (inside), DistrictCrowd and Triumph (their own budgets), Wildlife) takes one place: that many native strollers are sent home (out of sight first,
then the farthest; not mid-talk; three a tick at most; they leave by a door as door traffic does) and come back, one or two a tick, as the extras go.
`BudgetFull` (no native stroller left, extras >= the headcount) keeps the optional scenes (children's play, bread queue, wash day, lamplighter, market carts,
drunks, evening service) from starting. Reports: `SettlementPeople.Instance.BudgetReport` / `BudgetDisplaced` / `BudgetReference` / `BudgetExtras`;
the log has "people: crowd budget -- <town>: native N strollers, A out, D sent home for E extras (WorkLife.Crowd 12, TownHours.Update 6, ...)" at most
every 30 s on change, and "crowd budget at <town> over the visit" with peaks by system at the end of a visit.

## Townsfolk left standing in the visited town (2026-10-25, found by the performance census)
`Townsfolk` (the old streamed-settlement walkers, SideOrigin) populates a streamed town before the visit begins (30 for a town). When the visit began, `StepAside`
faded only those out of sight and left the ones in view frozen where they stood, unmanaged: 25 of them at Epicrotea's market on top of the native cast
(performance census: "SideOrigin/Townsfolk 25 at the market, 15-32 round the gate"). Now the ones in view walk to the nearest door at a walk and go in
(Flee, then Update fades them at the door or after a minute). The ones round the gate before the visit are intended (the gate crowd of a town not yet entered).

## LightCycle.OnInit on a loader worker (2026-10-25, the naval lane's tripwire)
`InteriorLighting.LightCyclePrefix` calls `TownLights.Take`, which created the Torch (a class), hid its flame children and light (engine writes) and added it
to a shared List under a lock -- all on whatever thread reads the piece (thread 57, a loader worker). Now `Take` only decides (managed fields, no engine call
that writes) and stores the entity's `WeakGameEntity` handle in a fixed 16,384-slot ring (compare-exchange claim, sequence-stamped slot, no allocation, no list,
no closure); a full ring returns false and native's OnInit runs. `TownLights.OnMissionTick` drains it on the main thread (up to 400 a tick): scene check, the
Torch, flames and light hidden, listed. A torch burns as it was made for a frame or two. The prefix's other lines read only (`Mission.Current.Scene`,
`__instance.Scene`, `alwaysBurn`).

## Properties round two, village raid leftovers, the army overlay (2026-10-26, untested: built, compile-checked and check_data.py clean)
All ON in the profile and as accessor defaults. Compiled under the lock (Release, -m:1); no Harmony patches added (so no harmonycheck run).
- `house_rent`: the house door offers "Buy it" / "Rent it for 30 days" / "Not now" (multi-selection inquiry). Rent = 6 % of the price, in tens of denars
  (`PropertiesBehavior.RentPrice`); saved as the string list "cwe_house_rents" (town|house_N|paidUntilDay; no new save type, so the 3_145_000 base is unused).
  The house is reserved as a bought one; `HouseOf` answers for owned and rented, so Court, the letter table and the servant work the same. At the servant: "How long is
  the rent paid?", "Here is the rent for another month" (at most 90 days ahead), "I would like to buy this house outright" (price less the rent still paid for). Daily tick: a
  warning three days before; when it has run out the reservation is removed (`Location.RemoveReservation`), the chest stays with the town for a new lease.
- `household_round`: Properties/HouseholdRound.cs -- while the player is in the pocket, the steward and scribe sit at the room's desk spots by day, the captain walks the guard
  posts (new one every 45 s), the chaplain kneels at dawn and dusk, the servant works the room's work spots; spots are the room's own native spawn spots (tags
  sp_npc_working_at_desk, sp_npc_wait_wall, sp_guard, ...), one member to a spot.
- `children_lines`: Properties/ChildTalk.cs -- your clan's children (placed by Court with property_children) greet you by age and hour and have five options: lessons (their best skill),
  the day, the wars (from 8), a gift (5 denars, relation +1), a lesson of yours (from 7, once a day, 25 XP).
- `raid_cast_runs`: SettlementPeople.EndVisit -- a village whose visit a raid ends (`RaidPresence.Emptied`) has its seen cast run to the nearest door (or 70 m away from the village)
  at full speed and fade there (`RunAway`/`TickRunners`, ticked even with no visit); the unseen go at once, as before.
- `raid_volunteers`: Raids/VolunteersFallIn.cs -- see VANILLA_COMPLETENESS; armed by any "force_volunteers*" menu for six minutes, fires when the party screen is closed and the
  roster has grown.
- `raid_loot_pose`: RaidPresence.LootPoses -- looters (the player's men and the AI raiders') standing at a doorstep play act_pick_up_from_ground (or the side or pick-up-down ones)
  for 2.5 s every 5-10 s, facing the house.
- `army_overlay`, `army_overlay_key=Apostrophe`: KingdomClan/ArmyOverlayView.cs -- hosts native `ArmyMenuOverlayVM` and the "ArmyOverlay" movie (layer "MapArmyOverlay", 201) while the
  player is in an army; ticked as GauntletMapOverlayView does; the key gives it the cursor; its manage button opens ArmyManagementView. Risk: the member context menu's
  actions (donate troops, converse) run native code that expects the map; they are only reachable with the cursor.
