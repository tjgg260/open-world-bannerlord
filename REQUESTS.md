# REQUESTS: what the user has asked for

The single source of truth for the user's requests (CLAUDE.md section 7). Built 2026-11-14 from the project memory, the
shared notes (`coordinator_to_lanes.md`, `00_ALPHA_FOR_THE_USER.md`, `HOTFIX_0_1_1.md`), the design docs and `git log --all`.

**How to read it.**
- Oldest first, so IDs are stable. New requests are appended by the relay; never renumber.
- **Asked** holds only words found in a named source. A line that starts `paraphrase:` is a note's summary, not a quote.
  Dates are `YYYY-MM-DD`; a time is given where the source gave one. "(rel.)" means relayed by the coordinator or relay.
- Memory notes are in `C:\Users\tjgg2\.claude\projects\C--Users-tjgg2-Openworldbannerlord\memory\` (written `mem:<name>`).
  Shared notes are `notes:<file>`.
- **Status** is one of: asked, designed, building, proven, merged, shipped, parked, dropped. Evidence follows the word.
  "shipped" = in the 0.1 alpha zip (tag `v0.1-alpha`, 2026-11-12). Where a source did not say whether something was run or
  proven, the entry says so rather than guessing.
- Grouped asks use sub-items (R-12a, R-12b). Gaps in the numbering (R-39, R-57, R-60, R-80, R-86) are retired duplicates; do not reuse them.
- The 1.5.7 port (R-87) is top priority; every status below is as of 1.5.6 unless stated.

## Standing rules (not R-entries)

| Rule | The user's words | Date / source |
|---|---|---|
| Vanilla + War Sails only; no outside mods; mod compatibility later | paraphrase: "Vanilla + War Sails only. Other mods' compatibility comes later"; "Mod compatibility (AI Influence etc.) is deferred until the open world works" | 2026-10-14, mem:full-game-plan |
| Harmony is allowed for gameplay hooks | paraphrase: "Harmony approved"; user asked for the v2.4.2.248 download | 2026-10-13, mem:full-game-plan |
| Never edit the user's `engine_config.txt` | paraphrase (coordinator, rel.): don't change it for a test, even if put back | 2026-10-31, mem:no-editing-engine-config |
| The user's campaign saves are read-only | CLAUDE.md section 9: "The user's campaign saves are read-only" | CLAUDE.md |
| Voices are synthetic and must be disclosed | "voices in" (voice_lines=1 shipped; README, CREDITS and Nexus say plainly the voices are synthetic: VoxCPM2 Apache-2.0, lip sync Rhubarb MIT) | 2026-11-12, git da6f660f |
| No user name in a built DLL | "3. Yes remove" | 2026-11-10 ~16:1x (rel.), notes:coordinator_to_lanes line 2273 |
| No LLM features | "Don't go ahead with any LLM idea yet this is all of scope for now" | 2026-11-01, mem:no-llm-for-now (see R-26) |
| No functionality traded for fps | "I don't want to lose any functionality to make fps better. Like battles should work as expected with collisions." | 2026-11-08, mem:fps-rules |
| Realistic horse speed in playtests | "realistically I wouldn't play with 4x horse. I want realistic horse speeds" | 2026-10-19, mem:realistic-horse-speed |
| Loading time does not count; in-play frames do | paraphrase: "world load time doesn't count; only in-play frames and smoothness do" | 2026-11-02, mem:load-time-not-counted |
| Playtest-driven: lanes launch and give a checklist, the user plays | "Let's move to playtesting rather than automated testing. You will launch the tests and tell me what to do; I will play and report back. It will be faster and better." | 2026-10-21 ~17:30, mem:playtest-driven |
| Tests run unattended; close a crashed game yourself | paraphrase: the user had to keep clicking "No" on crash dialogs and asked lanes to handle it | 2026-10-11, mem:tests-fully-unattended |
| Only real places in a built world as pictures | "there's just a ..." (sentence truncated in the note) on the R4d water spike shots | 2026-11-02, mem:shots-to-user |
| Disk floor | "Only stop if it falls under 5gb" | 2026-11-01 (rel.), mem:disk-space |
| Close idle sessions; close AWGameLibrary and AWCC helpers during runs | "You can close old sessions we're not using." (2026-10-26 08:20); "You can suspend Alienware during runs" (2026-11-09 21:15) | mem:closing-idle-sessions, mem:alienware-helpers |
| The user uploads releases by hand; Steam actions and the Nexus line are theirs | paraphrase: "The user uploads by hand"; "Steam actions are the user's" | mem:alpha-held-polish, mem:port-157-priority |
| Usage pacing: full pace, 100 % is the hard stop | "don't stop at 98%" (2026-11-06 ~18:55); "Ok pause everything for now I need my usage for work" (2026-11-13 ~07:40) | mem:usage-pacing, mem:post-release-mandate-2026-11-13-pause |
| Don't download or decompile KCD2 (the user offered) | paraphrase: compare public approaches only; the user's own KCD2 screenshots as targets are fine | 2026-11-03, mem:user-decisions-2026-11-02 item 13 |

## Requests

### R-1 Faithful native settlements stitched into one world
- **Asked:** 2026-10-11, after the first baked world: "every village, town, castle and port scene should be completely faithful to its native scene; our job is to stitch it naturally together and use the battle scenes in between to give a faithful rendering of Calradia." (mem:open-world-native-engine-goal). The user rejected "plonked on the terrain" and cliffs at seams (same note).
- **Goal:** Whole native settlement scenes in one seamless scene, wilderness from the battle scenes assigned to each map region.
- **Data from:** Native scenes, `sp_battle_scenes.xml`, campaign map heights; builder in `tools/world/`.
- **Design:** `OPEN_WORLD_ENGINE.md`, `NATIVE_FINDINGS.md`, mem:world-build-pitfalls; later reshaped by R-42 (hybrid: native cores kept).
- **Done when:** Each settlement scene is identical to native inside its walls, side by side (VISION.md; R-39).
- **Open questions:** None recorded; the countryside outside the walls is R-42.
- **Owner:** world builder lanes (S1, then S5 and hybrid).
- **Status:** shipped: the 0.1 alpha ships the hybrid world with native cores (mem:alpha-held-polish).

### R-2 The whole War Sails map playable on 32 GB
- **Asked:** 2026-10-11 late: paraphrase: the user switched to the War Sails (NavalDLC) campaign map. 2026-10-12 (user away): paraphrase: whole map playable, native detail near the player, distance LOD to fit 32 GB, room for 10k agents (mem:open-world-native-engine-goal).
- **Goal:** Whole 52 km map, 540 settlements, streamed, inside 32 GB.
- **Data from:** War Sails campaign map; streamed settlement pieces (`stream_settlements.py`).
- **Design:** `WORLD_ARCHITECTURE_V2.md` (approved, R-21), mem:whole-map-runtime-findings, mem:terrain-scale-limits.
- **Done when:** Ride with no stutter; a full game ~22 GB private (CLAUDE.md section 4).
- **Open questions:** None.
- **Owner:** world lanes, S2 (frames).
- **Status:** shipped: the 0.1 alpha is the whole hybrid map (mem:alpha-held-polish). Frame bar not proven everywhere; see R-60.

### R-3 Seamless big battles
- **Asked:** 2026-10-13: "the mod works seamlessly on my 32 GB with ~2000 soldiers, and scales to more on a more powerful device." Also "I want 10,000 person battles" (mem:big-battles).
- **Goal:** Everyone on the field fights, no reserves trick; 2000 smooth.
- **Data from:** Engine patches (agent pools, bone-map allocator, contact solver).
- **Design:** mem:big-battles, mem:native-agent-cap, `tools/re/battle_deadlock_notes.md`.
- **Done when:** 2000 fighters smooth with full collisions (CLAUDE.md section 4).
- **Open questions:** 3x more needs structural engine work (parallel per-agent pass, island-split solver).
- **Owner:** G3.
- **Status:** shipped: battle_size 2000 default; 10k agents stable idle (mem:native-agent-cap); ~12 ms main thread per 1000 fighters (mem:big-battles). The 10k fighting case is not proven smooth.

### R-4 Full campaign gameplay, physical-first, real-time
- **Asked:** 2026-10-13 (mem:full-game-plan, paraphrases): a) physical-first interactions: walk to the merchant, notable or lord, a menu only for things with no physical form; b) real-time immersive travel, no fast travel. c) 2026-10-14 paraphrase: sandbox only, no story mode.
- **Goal:** Full Bannerlord + War Sails gameplay inside the open world.
- **Data from:** Native campaign systems, run inside the mission (mem:living-world).
- **Design:** `GAMEPLAY_PLAN.md` phases 0-4; `VANILLA_PARITY_AUDIT.md`.
- **Done when:** Parity audit shows each system working with evidence (R-31).
- **Open questions:** Parity audit says delivery and proof are the gaps (mem:parity-audit).
- **Owner:** coordinator; phase lanes.
- **Status:** building: integration build merged the feature branches 2026-10-17; per-system proof in `VANILLA_PARITY_AUDIT.md` (not rechecked here).

### R-5 No loading screens, no visible teleports
- **Asked:** 2026-10-14: paraphrase: no loading screens or visible teleports anywhere; interior doors open like gates and you walk straight in (mem:full-game-plan). 2026-11-03 evening: "could we stitch interiors properly into our map rather than having the tardis effect?" then "Yes let's do it" (mem:user-decisions-2026-11-02 item 12).
- **Goal:** Seamless interiors; stitched inside the real building.
- **Data from:** Native interior scenes (tavern, hall, prison; 34 scenes).
- **Design:** `INTERIORS_IN_BUILDINGS.md`; mem:interiors-pockets, mem:interiors-fit-buildings.
- **Done when:** Walk through a door with no load; interior fits inside its exterior.
- **Open questions:** Pockets over the sea are the shipped form; stitched interiors only piloted at Sargot. HOTFIX row 2: Sargot rooms sit 2.785 m too high; row 30: rooms' people on no navmesh (notes:HOTFIX_0_1_1.md).
- **Owner:** hybrid / interiors lane, S5.
- **Status:** building: pockets work (17/17, mem:interiors-pockets); stitched fit proven for Sargot only per HOTFIX notes, fixes pending in the 1.5.7 tracker.

### R-6 Interiors closed, then stitched
- **Asked:** 2026-11-03 22:3x: "Close the doors." Inn, hall and dungeon interiors go for build 65; indoor cast moved outdoors (mem:user-decisions-2026-11-02 item 12). 2026-11-03: "If you have to redesign any interior scene to make it fit so be it." (S5, mem:interiors-fit-buildings). The user's constraint: "rather than change anything about the native town and settlement buildings, you should just tweak the interiors so they all fit inside".
- **Goal:** No tardis effect; exteriors untouched.
- **Data from:** Native interior pieces re-laid inside each building's footprint.
- **Design:** `INTERIORS_IN_BUILDINGS.md`.
- **Done when:** Rooms scaled >= 0.9 or re-laid; cast keeps its spots.
- **Open questions:** All towns beyond the Sargot pilot.
- **Owner:** S5, hybrid.
- **Status:** building (see R-5).

### R-7 The sun moves realistically
- **Asked:** 2026-10-15: paraphrase: east, then south at noon, then west, with a seasonal arc, consistent with the map's north; stars or the pole star at night if possible (mem:full-game-plan).
- **Goal:** Navigation by the sun.
- **Data from:** Atmosphere/director code; `tools/re/DAYNIGHT_SEASONS.md`.
- **Design:** `tools/re/DAYNIGHT_SEASONS.md`, mem:atmosphere-weather-seasons.
- **Done when:** Sun path matches the map's north through a day and a season.
- **Open questions:** Not checked whether stars/pole star shipped.
- **Owner:** S2 / sky lane.
- **Status:** shipped in 0.1: sun_latitude=46, sun_smooth_hour=1, night_follows_sun=1 (relay audit 2026-11-14).

### R-8 A crude traveller's map, no player marker
- **Asked:** 2026-10-15: "medieval maps were not that accurate" (mem:full-game-plan). Design: crude, roads right, distances/coasts distorted 10-20%, no player marker; ask companions "where are we?".
- **Goal:** Orientation by roads, signposts, landmarks, the sun.
- **Data from:** `tools/world/MAP_UI_DESIGN.md`.
- **Design:** `tools/world/MAP_UI_DESIGN.md`.
- **Done when:** Player can navigate without a marker.
- **Open questions:** HOTFIX row 26: the M key's world map never opens in the 0.1 package (no baked sheet).
- **Owner:** things-todo-wild for what is left of the map and the compass together (the relay, 2026-11-14: "the compass and the map are one UI piece"); the packaging fix (row 26) is things-todo-town's.
- **Status:** building: the map itself is built (src/Gameplay/WorldMap, map_style=0 the default; 10-17) but unproven on 1.5.7 and not openable in the 0.1 package (HOTFIX row 26). Built offline 2026-11-14 on claude/r-95-compass: map_signpost_fix (a read signpost is a fix; default 0, unrun). Still to build: the sky and compass (T2, see R-95 and tools/design/COMPASS.md section 10), maps as items (T5), written-in names and typed pencil notes; after the user's decisions on COMPASS.md.

### R-9 Hideouts as physical places
- **Asked:** 2026-10-14: paraphrase: all 99 fixed spots are physical places, occupied or abandoned; whole army may come; stealth sneak-in (mem:full-game-plan).
- **Goal:** Hideouts you can walk into.
- **Data from:** `settlements.xml` (99 spots, each id appears 3x).
- **Design:** `HIDEOUTS_GAMEPLAY.md`.
- **Done when:** Raid and sneak-in run in place.
- **Open questions:** Cliff camps: reserves 45 m out never spawn (mem:hideout-raid-spawn-ground); hideout_mountain_1 is a lake (HOTFIX row 8).
- **Owner:** things-todo-wild / G3.
- **Status:** merged: branch merged into the 2026-10-17 integration build; "cliff-camp hideout fix" said yes 2026-11-10 (rel.). Proof beyond that not checked.

### R-10 Siege layers and in-place sieges; wishlist research
- **Asked:** 2026-10-13/14 (mem:full-game-plan, paraphrase): sieges and naval on the roadmap; siege wishlist (stealth sieges, player-chosen breach points, destructible walls everywhere) research only. 2026-10-16: PAUSED until after the first playtest (mem:sieges-in-place).
- **Goal:** Sieges start seamlessly in the world; gates close, townsfolk flee.
- **Data from:** Native siege scenes; `siege_layer.py`.
- **Design:** `SIEGE_AUDIT.md`, `SIEGES_ROUND3.md`, `tools/re/SIEGE_WISHLIST.md`.
- **Done when:** Attackers man ladders, gate breaks.
- **Open questions:** att100 = one-lane assault, no ladders (mem:siege-shock-assault-100); HOTFIX row 21: AI siege near the player re-floods the navmesh.
- **Owner:** sieges lane / G3.
- **Status:** building: 6-min assault stable; ladders/tower/gate not proven (mem:sieges-in-place). Wishlist items parked as research (user, 2026-10-14).

### R-11 Naval: War Sails ships in the world
- **Asked:** 2026-10-13/14 (mem:full-game-plan): Phase 3 naval. 2026-11-05 ~16:30: "Turn on sailing". 2026-11-10 ~14:3x (rel.): "Ok just fix the boarding before the alpha". 2026-11-10 ~20:0x (rel.): "Yeah I will play with boarding broken - I want to create a video for the release".
- **Goal:** Ships, ports, boarding, river sailing inside the world.
- **Data from:** NavalDLC ships; `NAVAL_OPEN_WORLD.md`.
- **Design:** `NAVAL_OPEN_WORLD.md`, `NAVAL_CAMPAIGN_RESEARCH.md`, mem:naval-ships-in-world.
- **Done when:** navalplay pairs: ship moving >= 1 m/s, 15 of 15 aboard, 0 re-boards (notes:coordinator_to_lanes line 1992).
- **Open questions:** The boarding fix; "Release with boarding broken for now" was the user's choice on the release night (rel., 2026-11-10).
- **Owner:** G3 (naval).
- **Status:** shipped: sailing on (naval_world.txt) since 2026-11-05; boarding fix cf148485 stays in the candidate (notes line 2443). The ships-inside-the-pier fix fe09437b (2026-11-11) is on G3's list; proof beyond the notes not checked. 2026-11-15 "Ships on" (the user): the naval_world.txt gate replaced by the profile key naval_world=1, merged ON (main abfc8fca; run 20261115_231339: gate opened by the profile alone, Set sail at 29 of 29 port towns, no crash; off line naval_world=0). Open: the berth lies past the 70 m landing reach at 17 of 29 ports (tracker row 37).

### R-12 Vanilla completeness: raids, tournaments, quests, character creation
- **Asked:** 2026-10-15 "yes" (mem:full-game-plan): batch VC1-VC6: naval battles, village raids, tournaments and arena, quests with their own scenes, real character creation, kingdom/army actions. Sandbox only.
- **Goal:** Parity with vanilla systems (R-31).
- **Data from:** Native; `VANILLA_COMPLETENESS.md`.
- **Design:** `VANILLA_COMPLETENESS.md`.
- **Done when:** Each VC row proven in the parity audit.
- **Open questions:** Status per row lives in `VANILLA_PARITY_AUDIT.md`.
- **Owner:** coordinator / phase lanes.
- **Status:** merged: integration build (vc1, vc2 branches) 2026-10-17; proof per row not rechecked.

### R-13 Water working properly: rivers and seas in the right places
- **Asked:** 2026-10-16: "I want the water working properly: the rivers and seas of Calradia should be in the right places." (mem:full-game-plan)
- **Goal:** Rivers and sea faithful to the campaign map.
- **Data from:** Campaign map river data; builder river plan.
- **Design:** `tools/world/ROADS_DESIGN.md` neighbours; river rules R-32; One Water Field R-61.
- **Done when:** Coast and rivers checked against the campaign map.
- **Open questions:** See R-61 (land under sea level floods).
- **Owner:** S5.
- **Status:** building: shipped in part (rivers, sea); flooding defects open (HOTFIX rows 8, 28).

### R-14 "Keep building until the entire project is complete" (goal, 2026-10-17)
- **Asked:** 2026-10-17 ~09:55 (/goal): "keep building and testing until the entire project is complete, backlog and wishlist included" (mem:full-game-plan).
- **Goal:** Finish everything.
- **Data from:** Backlog and wishlists (`WISHLIST_WORLD.md`, `WISHLIST_SOCIETY_WAR.md`).
- **Design:** `GAMEPLAY_PLAN.md`.
- **Done when:** Superseded by R-23 and R-27.
- **Open questions:** None.
- **Owner:** coordinator.
- **Status:** dropped: replaced by the priority and freeze decisions: "Priority now" 2026-10-19 (R-21), 2026-10-26 freeze (R-37), 2026-11-01 "world first, then the wishlist" (R-27).

### R-15 Wishlist blocks (society, world, knowledge)
- **Asked:** 2026-10-17 ~14:00 (mem:full-game-plan, paraphrase): wishlist blocks assigned to lanes, each behind switches: SOCIETY knowledge/news/messengers/dialogue; WORLD routines/markets/night travel; weather/camp/fatigue/dark; recognition/law/parley/heraldry; sound/first person/photo mode.
- **Goal:** Society and world depth.
- **Data from:** Native.
- **Design:** `WISHLIST_SOCIETY_WAR.md`, `WISHLIST_WORLD.md`, `ALIVE_WORLD.md`.
- **Done when:** Each switch proven by a pair.
- **Open questions:** Which blocks reached a run is in `THINGS_TO_DO_STATUS.md` (not rechecked).
- **Owner:** things-todo lanes.
- **Status:** merged: code on branches/integration build; paused by the 10-19 priority and 10-26 freeze. Proof not checked.

### R-16 New assets of our own
- **Asked:** 2026-10-18: "design brand new assets for the game like buildings and animals" (mem:full-game-plan). 2026-10-22: new assets allowed, native pieces first (mem:vision-agreed). 2026-11-06 (assets lane): "you can design your own assets in blender" (mem:nicer-natural-assets).
- **Goal:** Our own buildings, animals, objects.
- **Data from:** Blender 4.4 + Modding Kit editor.
- **Design:** `NEW_ASSETS.md`, `NEW_ASSETS_PIPELINE.md`, `ASSET_CATALOGUE.md`.
- **Done when:** Judged side by side with native and by main-thread cost (mem:nicer-natural-assets).
- **Open questions:** None recorded.
- **Owner:** assets-hunt, G3 (editor import), S5.
- **Status:** building: pipeline spike claude/assets-pipeline; editor import learnings in mem:editor-import-learnings. Not checked what ships in 0.1.

### R-17 Executions shown; permanent injuries
- **Asked:** 2026-10-18 (mem:full-game-plan, paraphrase): executions ARE shown (ALIVE_WORLD life events); permanent injuries wanted, e.g. a lost hand (combat session, after tier 2).
- **Goal:** Harsher, visible consequences.
- **Data from:** Native.
- **Design:** `ALIVE_WORLD.md`, `COMBAT.md`.
- **Done when:** Life events show; injury persists.
- **Open questions:** None.
- **Owner:** E1 lane / combat lane.
- **Status:** shipped in 0.1: alive_executions_staged=1, combat_lasting_wounds=1, combat_injuries=1, combat_wound_hand_visual=1 (relay audit 2026-11-14). The limp from lasting wounds is unmerged on claude/movement-limp (10-19).

### R-18 Analog 360-degree melee strikes
- **Asked:** 2026-10-18: "combat to be 360 on the right stick not 8 directions" (mem:combat-360-strikes). 2026-10-25 playtest: swings "really weird and unnatural", parked: "continue with the game build, we'll come back to this".
- **Goal:** Any-angle swings.
- **Data from:** Native animations (the clips' look is the problem).
- **Design:** `COMBAT.md` 9.8.
- **Done when:** Natural-looking continuous-angle strikes.
- **Open questions:** Clips' look.
- **Owner:** combat lane (idle).
- **Status:** parked: the user, 2026-10-25 14:58; STATE commit 1370af49.

### R-19 Bigger map
- **Asked:** 2026-10-19 (mem:full-game-plan, paraphrase): the user questioned whether it is needed; paused. 2026-10-25: paraphrase: final scale 2x on one scene, cities bigger (mem:map-scale-2x).
- **Goal:** Realistic distances.
- **Data from:** `BIGGER_MAP_PLAN.md`.
- **Design:** `BIGGER_MAP_PLAN.md`, `CITIES_1200.md`.
- **Done when:** 60 fps gate first.
- **Open questions:** The shipped world is the hybrid map; whether any scale > 1x ships was not checked.
- **Owner:** world lanes.
- **Status:** parked: "1.5x build is held" (mem:full-game-plan, 2026-10-19); 2x decided as final 2026-10-25 but not built. 2026-11-14 the user again: "It's feels like that's too short between towns... Could we make the map bigger? Or spread settlements out more on the available map?"; relay's answer: R-89's realistic paces first, then decide 2x (R-25); region streaming parked (R-93).

### R-20 Narrower, deeper rivers; bridges and fords matter
- **Asked:** 2026-10-19 (mem:full-game-plan, paraphrase): big rivers about 40-60 m wide like real medieval rivers.
- **Goal:** Realistic river scale. Superseded in part by R-32 (width = river battle map).
- **Data from:** River plan, river battle maps.
- **Design:** mem:river-rules.
- **Done when:** See R-32.
- **Open questions:** None.
- **Owner:** S5.
- **Status:** merged into R-32 rules (see there).

### R-21 Priority now; villagers at work; World Architecture v2
- **Asked:** 2026-10-19 (mem:full-game-plan): a) priority only on what makes the open world fully work (paraphrase); b) villagers at work ON by default (alive_work=1); c) World Architecture v2 approved: stream everything but terrain, finer terrain near the player, physics near the player only, background town loading, an incremental builder.
- **Goal:** World works first.
- **Data from:** `WORLD_ARCHITECTURE_V2.md`.
- **Design:** `WORLD_ARCHITECTURE_V2.md`, `GAMEPLAY_PLAN.md` "Priority now".
- **Done when:** Per V2 plan.
- **Open questions:** None.
- **Owner:** world + performance lanes.
- **Status:** shipped (b: alive_work default, per mem:full-game-plan); a/c underlie the shipped streaming architecture (not rechecked point by point).

### R-22 True fidelity: the visual quality of real Bannerlord
- **Asked:** 2026-10-21: "I don't know, it just feels kinda crap. Can't you just fix it. I want the visual quality of real Bannerlord, true fidelity." (mem:true-fidelity)
- **Goal:** Native look side by side.
- **Data from:** Each native scene's own atmosphere, postfx, LOD.
- **Design:** `FIDELITY_AUDIT.md`, `PLAN_LOOKS_FIDELITY_KCD2.md`, `LOOKS_AT_60.md`.
- **Done when:** Same spot, same camera, native vs ours side by side.
- **Open questions:** None.
- **Owner:** S2 (look), look-qa (photo tour).
- **Status:** building: ongoing; look-qa files defects in `look_qa\DEFECTS.md`.

### R-23 Vision agreed; 60 fps at max settings
- **Asked:** 2026-10-22: the user read the vision statement and said "agree" (mem:vision-agreed; VISION.md). Also "if you think the way we've done things so far is wrong, tell me" and "I will take your recommendations based on what you think I want". Decisions: new assets allowed; 60 fps at the highest settings; Battania second reference region; engine-patch caves allowed only in memory we allocate; depth before breadth.
- **Goal:** Seamless living Calradia, KCD2 countryside, native fidelity.
- **Data from:** `VISION.md`.
- **Design:** `VISION.md`, `PLAN_LOOKS_FIDELITY_KCD2.md`.
- **Done when:** VISION.md's own tests.
- **Open questions:** The 60 fps target was later set to 30 fps for region one (R-41).
- **Owner:** coordinator.
- **Status:** merged: VISION.md at repo root; superseded in priority by R-37 and R-41.

### R-24 KCD2-style countryside
- **Asked:** 2026-10-22: "My inspiration for the world is Kingdom Come 2. There should be a lot to do in the world, with large forests and beautiful rivers, quarries and scenery, and there should be a really clear road and path system." (mem:kcd2-world-vision)
- **Goal:** Dense forests, rivers with banks, quarries, roads hierarchy, things to do.
- **Data from:** Native assets only.
- **Design:** `PLAN_LOOKS_FIDELITY_KCD2.md`, `ENGINE_ROADMAP_KCD2.md`, `tools/design/things_to_do/`.
- **Done when:** `GOAL_OPEN_WORLD.md` section 3 (wishlist by place).
- **Open questions:** Roads are on the roadmap (W1, `ROADS_DESIGN.md`).
- **Owner:** S5 (countryside), things-todo lanes.
- **Status:** building: see R-53, R-69.

### R-25 Cities realistic to Europe in 1200; map 2x
- **Asked:** 2026-10-25 ~00:05: the user felt Epicrotea "didn't really feel that big" and said "I want it to be realistic to Europe in 1200" (mem:cities-1200). Decisions in commit 805e67ae: go with the 60 fps gate, 2x seamless, own churches and mosques, triumph at 60 fps with ~400.
- **Goal:** Big towns round native cores (walled core ~4 ha; regional cities 40-60 ha; capital 100-150 ha).
- **Data from:** Blocks cut from native town scenes of the same culture.
- **Design:** `CITIES_1200.md`.
- **Done when:** 60 fps gate at Epicrotea.
- **Open questions:** Never built in the sources read; superseded by the Sargot-first goal.
- **Owner:** performance + world lanes.
- **Status:** designed (`CITIES_1200.md`); parked by the 2026-10-26 freeze (R-37), not built.

### R-26 No LLM features
- **Asked:** 2026-11-01: "Don't go ahead with any LLM idea yet this is all of scope for now" (mem:no-llm-for-now).
- **Goal:** (none: a scope exclusion)
- **Data from:** n/a.
- **Design:** n/a. The emergent story is template-driven (R-28, R-80).
- **Done when:** No LLM code or tests.
- **Open questions:** None; don't raise it again unless the user does.
- **Owner:** n/a.
- **Status:** dropped: "out of scope for now" (2026-11-01).

### R-27 World first, then the wishlist, methodically
- **Asked:** 2026-11-01: "It seems like you are making some mistakes no? Maybe we should focus just on getting the world looking and working right, then move through our wishlist methodically?" (mem:world-first-then-wishlist). 2026-11-04 (playing build 68): all four runtime picks: AI chase/flee/formations, army movement option B, prove things to do, crime and witnesses.
- **Goal:** Stage 1 (world right) before the wishlist, one item at a time.
- **Data from:** `GOAL_OPEN_WORLD.md` "Order of work".
- **Design:** `GOAL_OPEN_WORLD.md`.
- **Done when:** The user has played and agrees; then item by item each proven.
- **Open questions:** None.
- **Owner:** coordinator.
- **Status:** merged: followed as process; relaxed by the 11-12 mandate (R-85).

### R-28 The open-world goal: fully open, vanilla visuals, things to do, realistic AI
- **Asked:** 2026-11-01 /goal: "keep going until we have a fully open world (interiors of inns, lord halls and jails don't need to be included) with visuals on par with vanilla but also lots to do in the world like KCD2 and realistic world behaviour from the AI" (mem:goal-open-world). Added: a) "Oh and full parity with all vanilla systems" (War Sails included; storyline and tutorial out). b) "We can create our own storyline and quests". c) "I want the storyline to be dynamic and emergent based on what happens in the world. New kingdoms, pretenders, claimants, rivals to the throne. Basically you're just a small part in the world and what happens around you leads to quests".
- **Goal:** The whole game. Checklist in `GOAL_OPEN_WORLD.md`.
- **Data from:** Native + `WORLD_STORY.md`.
- **Design:** `GOAL_OPEN_WORLD.md`, `WORLD_STORY.md` (replaces STORYLINE_DESIGN A/B/C), `VANILLA_PARITY_AUDIT.md`.
- **Done when:** Checklist met by a retained run or shot ("built" doesn't count).
- **Open questions:** None.
- **Owner:** coordinator.
- **Status:** building.

### R-29 Realistic hunger and thirst deaths
- **Asked:** 2026-11-02: "I also want people to be able to die of hunger and thirst" (mem:user-decisions-2026-11-02 item 7).
- **Goal:** Everyone; the player only if the campaign death option allows.
- **Data from:** `WISHLIST_WORLD.md` section 7 D7.
- **Design:** `WISHLIST_WORLD.md` 7 D7; built with the Stage 2 army movement item.
- **Done when:** The soak counts hunger and thirst deaths.
- **Open questions:** None.
- **Owner:** things-todo lanes.
- **Status:** building: claude/r-29-hunger-thirst (fieldcraft, 11-14), not compiled or run yet (relay audit 2026-11-14).

### R-30 Army movement: strictly realistic march
- **Asked:** 2026-11-02: option B, "strictly realistic": halt at night everywhere, today's walking speeds (no 1.3x), war at about 55 % of native's pace with balance patches (mem:user-decisions-2026-11-02 item 3; commit e78ff96b).
- **Goal:** Realistic army pace.
- **Data from:** `ARMY_MOVEMENT.md`.
- **Design:** `ARMY_MOVEMENT.md` (1.8x the days, cohesion -1.1/day).
- **Done when:** Per the soak in the doc.
- **Open questions:** None.
- **Owner:** army-movement-build (as part of R-89).
- **Status:** merged into R-89 (2026-11-14, the relay). Its build is R-89's `march_day` (halt at night by the real sun), with `march_midday`, `march_rest_days`, `march_forced` and `march_gait` beside it: all built behind switches in `Gameplay/Party/MarchCampaign.cs`, rules in `MarchDay.cs` with xUnit `MarchDayTests`. B's balance patches (cohesion, siege preparation, the gathering timeout, quest timers) are functions of the measured pace in `MarchDay.cs` and are not wired: they wait for the soak in `ARMY_MOVEMENT.md` 6. Read R-89 for the state.

### R-31 Vanilla parity audit and freeze lifted
- **Asked:** 2026-10-31: "Lift the feature freeze and start the per tile build also tree and rock collision should be only within sight ai parties should be able to catch up if they realistically could be faster than you" (mem:freeze-lifted). Parity phases 1-3 go ahead.
- **Goal:** Per-tile textures, near-only tree and rock collision, AI pursuit.
- **Data from:** `VANILLA_PARITY_AUDIT.md`.
- **Design:** `VANILLA_PARITY_AUDIT.md`, `tools/design/parity_audit/`.
- **Done when:** Audit rows proven.
- **Open questions:** "dying in fights stays as is, unanswered".
- **Owner:** coordinator, G3.
- **Status:** merged: flora_bodies=1 on by default (commits d4f8c105, 922cc252, 2026-11-02); AI pursuit proven partly (mem:region-one-sargot). Per-row proof not rechecked.

### R-32 River rules: sailable, narrow where battle maps are, realistic bridges
- **Asked:** 2026-11-01: "I think if on the campaign map a bit of river is sailable it should be sailable on ours"; "if you can fight a river battle on campaign you should be able to fight a battle in the same place on ours"; bridges: "lowered masts should be the approach - you don't want giant arches. I want the most realistic" (mem:river-rules). 2026-11-02: "I want the exact native river look - engine work is fine." 2026-11-03: "The rivers should be as wide as they are on the corresponding river battle maps". 2026-11-04 (A7_3): "Ridge pass rule". 2026-11-05: "Ships at river height". 2026-11-04 shot at Mareiven: "Water in ..." (sentence truncated in the note).
- **Goal:** Navigable rivers with realistic width and bridges.
- **Data from:** River battle maps; river plan (`--river-width-from-map`, `--river-ridge-pass`).
- **Design:** mem:river-rules, `s5_native_river_water_re.md`.
- **Done when:** Ship sails a river and a battle fights in place.
- **Open questions:** Pilot doesn't move rivers (known gap told to the user 2026-11-05).
- **Owner:** S5.
- **Status:** shipped (rivers and sailing in 0.1, naval_world on since 2026-11-05); the exact native river look inside the engine's water pass is R-61.

### R-33 Grass and far trees at native density, frames first
- **Asked:** 2026-11-02: grass: "match the native battle scenes (not lusher)"; far trees: keep 1.1 M. 2026-11-03: "I don't mind lusher grass than vanilla as long it doesn't impact performance" (mem:user-decisions-2026-11-02 items 1, 2, 10; mem:grass-native-density).
- **Goal:** Native density, judged by frame cost first.
- **Data from:** Per-node grass lists (`--flora-palettes`), `--far-flora-budget 1100000`.
- **Design:** mem:flora-near-tier, mem:grass-native-density.
- **Done when:** Frame cost is flat at matched counts.
- **Open questions:** None.
- **Owner:** S5, S1.
- **Status:** shipped: far-grass band lane merged (git 4da25eb4); gf2 "denser grass" failed on frames (notes: 2026-11-13 verdict: gf1 free but invisible).

### R-34 Voices: pre-generated synthetic voices with lip sync
- **Asked:** 2026-11-01 (mem:goal-open-world): voicing and lip sync raised as a question. 2026-11-02: downloads approved (mem:user-decisions-2026-11-02 item 4). 2026-11-12 ~14:55: "so I can see them in action in the game"; "Ok approve" (mem:voices-resumed-2026-11-12). 2026-11-12: "Can we bump the voice generation to top of the game-queue after what's happening now is finished" (rel.). "start the separate session to build the in game part with lip sync and the sargot lines" (mem:voice-ingame). "Yes move voice to front" (rel., 17:3x). "voices in" (git da6f660f).
- **Goal:** Synthetic Sargot voices and lip sync in game.
- **Data from:** VoxCPM2 (Apache-2.0), Rhubarb 1.14.0 (MIT).
- **Design:** `VOICE_LIPSYNC.md` (section 11c: more places/voices).
- **Done when:** The user hears Sargot in the game ("their ears decide", mem:voices-resumed-2026-11-12).
- **Open questions:** Five decisions at the end of section 11c; lore line per place; the 0.1 play spoke to nobody (mem:voice-ingame). HOTFIX row 9: other text languages.
- **Owner:** voice lane.
- **Status:** shipped (voice_lines=1 in 0.1, unheard); more voices/languages building on claude/voice-next.

### R-35 Lowborn left out
- **Asked:** 2026-11-02: "Lowborn out" (mem:user-decisions-2026-11-02 item 5; description says "Lowborn out").
- **Goal:** (exclusion)
- **Data from:** n/a.
- **Design:** n/a.
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** n/a.
- **Status:** dropped: "leave out for now" (paraphrase).

### R-36 Turn everything on for the playtest
- **Asked:** 2026-11-04: "Just turn it all on" (git f4fa4836 etc.: merges of g3-ai-proofs, g3-parties-permanent, s5-arena-ring, s5-rivership-gate, s5-falls-switch). 2026-11-05: "turn everything on" playtest finish list (commit 310a521a).
- **Goal:** One build with every built feature on for the user's play.
- **Data from:** Branches.
- **Design:** `WORLD_FINISH_LIST.md`.
- **Done when:** User plays build.
- **Open questions:** Later play found vanishing parties, neutral parties ignore fights, no field dialogue (finish list items 16-18, 2026-11-04).
- **Owner:** coordinator.
- **Status:** merged (commits above).

### R-37 Feature freeze; polish Sargot to native quality
- **Asked:** 2026-10-26 13:30: freeze features, polish Sargot (town_V1) and surroundings first (mem:polish-sargot). 2026-10-26 14:50: "I want our map to look like the battle maps not like the campaign map." 2026-10-31: "yes 16 ground textures because we want it to look exactly like vanilla".
- **Goal:** Native-quality countryside around Sargot, battle-map look.
- **Data from:** Native battle-scene relief (`band_relief.py`, commit 404fd1ca); per-place palettes.
- **Design:** `SARGOT_ROUTE.md`, `tools/re/TERRAIN_PER_PLACE.md`.
- **Done when:** Photo route side by side with native.
- **Open questions:** None.
- **Owner:** S1/S5; later hybrid (R-42).
- **Status:** merged: absorbed in R-41; freeze lifted 2026-10-31 (R-31) and then re-framed by R-27.

### R-38 Lighting: our own baker, then "Turn it on now"
- **Asked:** 2026-10-27 ~15:30: "I'm leaning towards option 3 because I want our ..." (sentence truncated in mem:lighting-own-baker). 2026-10-31: "Yeah start the lighting build". 2026-11-05: "Turn it on now" (countryside lighting five switches live) and "Lighting looks good you can move on now" (~16:50, mem:countryside-lighting-verdict). The countryside verdict: it's the lighting (flat, off-colour). 2026-11-07: "Ambient 0 looks great" (commit 620d26a7).
- **Goal:** Own PRT baker with a following grid.
- **Data from:** Our baker; `LIGHTING_OWN_BAKER.md`.
- **Design:** `LIGHTING_OWN_BAKER.md`.
- **Done when:** Native look side by side.
- **Open questions:** "the user's call on the forest and shade colour" (commit f0caa57e); open slot over-lights far walls (mem:light-shipped-world).
- **Owner:** S2.
- **Status:** shipped: lighting live 2026-11-05 (commit 9ab86315); light-2 lane continues.

### R-40 Occlusion culling stays
- **Asked:** 2026-11-07: "I like occlusion culling because it means there is no stuttering on buildings and trees" (mem:occlusion-culling-stays). 2026-11-10 21:1x: "yes set occlusion culling to 0" (setting value: setting `occlusion_culling=0` in Mini; 1 = flicker).
- **Goal:** No building/tree stutter.
- **Data from:** Engine culling.
- **Design:** mem:occlusion-culling-stays.
- **Done when:** No flicker in Sargot.
- **Open questions:** None.
- **Owner:** S2, coordinator.
- **Status:** shipped: setting kept at 0 (mem:occlusion-culling-stays).

### R-41 Region one: finish Sargot's 3 km core
- **Asked:** 2026-11-06 /goal (mem:region-one-sargot): paraphrase: finish Sargot (town_V1) and around it: a 2-hour playtest with no crash, a signed-off native side-by-side photo sheet, a frame limit on fixed routes, every activity and AI behaviour proven by on/off pair; the 3 km core (2 towns, 5 castles, 15 villages, 2 hideouts); 30 fps (p95 under 33 ms; 40 ms in a 100 v 100 battle). The user chose depth over breadth after "if you did it from scratch". "Fresh sessions over one long one" (11-06).
- **Goal:** One finished place.
- **Data from:** Hybrid world; `REGION_SARGOT.md`.
- **Design:** `REGION_SARGOT.md`.
- **Done when:** The goal's list; user signs off the photo sheet.
- **Open questions:** Behaviour pairs parked 2026-11-09 (R-48).
- **Owner:** region-one-sargot lane.
- **Status:** shipped: Sargot region shipped as part of 0.1 hybrid world; formal sign-off not recorded.

### R-42 Native and hybrid world: native cores, our own outskirts
- **Asked:** 2026-11-06: keep native settlement cores and design everything outside the walls ourselves, "so we can fork but come back to this current approach if it doesn't work" (mem:hybrid-world-plan). Village cores = houses only; moats + village ponds yes; "own the copy, don't redraw it" (the user's pick). 2026-11-11: "yes - plan for hybrid", then (to hybrid): "hold fire on merging", "if all this isn't proven maybe we should hold fire on merging hybrid? How do we test before merge?" (notes line 3242). 2026-11-11 22:15: "yes to all three". 2026-11-12 ~08:5x: "Yes please" (step 3). 2026-11-12 ~20:3x: "ship our latest stuff even if it's not been tested" (mem:alpha-held-polish).
- **Goal:** Hybrid world as the main world; test first, merge last.
- **Data from:** Native cores + builder countryside.
- **Design:** `HYBRID_WORLD.md` on claude/hybrid-world; notes:HYBRID_MAIN_PLAN.md.
- **Done when:** Proofs on a test module, sheets, then the user's yes.
- **Open questions:** Whole-map flooding of cut cores (mem:hybrid-coastal-level; R-61).
- **Owner:** hybrid lane.
- **Status:** shipped: cwe_naval_hyw (MiniHy) is the 0.1 world.

### R-43 Own sky: living, like KCD2
- **Asked:** 2026-11-06: a living sky "like KCD2 - it shouldn't be a static picture"; route A (own GPU shader) (mem:own-sky-shader). 2026-11-11 19:3x: "I also think now is a good time to explore our sky system" (notes line 3282). 2026-11-12 post-release: "finalising the sky system".
- **Goal:** Moving clouds, moon, stars; fail-safe when the hook can't install.
- **Data from:** `cwe_sky.rs` shader compiled at run time via IAT hook.
- **Design:** `OWN_SKY.md`.
- **Done when:** Native vs ours sheets at 21:30, 23:00 full, 02:00 new, 02:30 gibbous.
- **Open questions:** HOTFIX row 1: the sky never falls back with ReShade/DXVK or after a game update; row 19 shader-cache leftover.
- **Owner:** hybrid / sky lane.
- **Status:** shipped: sky_own=5 on in 0.1; fail-safe fix on claude/sky-failsafe-main (HOTFIX row 1), not proven on 1.5.7.

### R-44 Faster settlement loading and max thread work
- **Asked:** 2026-11-07 ~18:00: asked to prioritise "the max thread work to improve FPS" (mem:max-thread-count-verdict: caps never beat default 31 workers). 2026-11-07: "Ok so let's patch the engine?" (commit 41b2bf3c: settlement piece loads off the main thread).
- **Goal:** Fewer main-thread hitches.
- **Data from:** Engine patches.
- **Design:** mem:max-thread-count-verdict; engine patch plan commit 41b2bf3c.
- **Done when:** Frame pair.
- **Open questions:** None.
- **Owner:** S2.
- **Status:** proven: thread-cap lever rejected (verdict); the settlement-load patch plan documented, state not rechecked.

### R-45 Realism and fun: start circumstances, no faster time
- **Asked:** 2026-11-07 (commit 386aac3f): "no faster time (ride_with_time dropped, from the presets too); presets yes, Standard is today's settings; winter war rare, not impossible (season_war_winter 0.2, defenders unaffected); and a whole range of starting circumstances". 21 starts from nobody to king.
- **Goal:** Presets, rare winter war, 21 starting circumstances (`start:<id>`).
- **Data from:** Native actions the code already calls.
- **Design:** `WISHLIST_SOCIETY_WAR.md` or the "realism and fun" doc in commit 386aac3f (file name not checked).
- **Done when:** Each start has a test word.
- **Open questions:** None recorded.
- **Owner:** things-todo lanes.
- **Status:** designed.

### R-46 Fewer functions lost for fps; steady 30 fps; frames and looks focus
- **Asked:** 2026-11-08: "I don't want to lose any functionality to make fps better. Like battles should work as expected with collisions." They chose "restore all three" (crowd solver, substeps cap 2, AI horse remount) -> battle_fidelity_trades=0. 2026-11-08 ~18:30: "I think let's prioritise the engine work to get consistent 30 fps and better." 2026-11-09 ~21:00: "Let's focus our work on 2 things: - maximising FPS across the entire game - ensuring the world looks perfect" (mem:fps-rules).
- **Goal:** Max fps everywhere + perfect look, levers keep behaviour.
- **Data from:** Frame pairs; per-360 m windows.
- **Design:** `LOOKS_AT_60.md`, perf notes in the shared folder.
- **Done when:** CLAUDE.md section 4 bar.
- **Open questions:** None.
- **Owner:** S2, G3.
- **Status:** building: ongoing; levers shipped on (battle_warmup etc.). 2026-11-15: S2's seven frame fixes merged ON (main a56e40d8; pairs 20261114_231032/_232108 and 20261115_094823/_095804: frames over 100 ms 3 vs 9, worst 128 vs 654 ms).

### R-47 G-mode and machine power
- **Asked:** 2026-11-09 21:46: "Yeah turn g mode on" (mem:machine-power-state; the switch itself stays the user's).
- **Goal:** Higher GPU power during runs.
- **Data from:** The machine.
- **Design:** n/a.
- **Done when:** Rows name the GPU limit sampled at run time.
- **Open questions:** Thermal slowdown in 64 % of samples.
- **Owner:** user (switch), relay.
- **Status:** shipped: user pressed it (GPU limit ~137 W since ~23:08, notes line 5652).

### R-48 Animations: yes to everything, then parked
- **Asked:** 2026-11-09: "Yes to everything" to `ANIMATIONS.md` section 7 (mem:animation-decisions-2026-11-09): mocap downloads, 50 made clips, bone-hook spike, editor sessions when user idle, all animals.
- **Goal:** Better human and animal animation.
- **Data from:** 100STYLE, Bandai Namco, CMU mocap in `Downloads\cwe_mocap\`.
- **Design:** `ANIMATIONS.md`.
- **Done when:** User judges clips in play.
- **Open questions:** Truebones (needs email) and Mixamo (Adobe sign-in) are the user's to do.
- **Owner:** animations-explore (idle).
- **Status:** parked: until after the alpha, branch c8c35060 (mem:animations-parked); animations out of the 0.1 package (notes line 5181).

### R-49 Region-one behaviour pairs parked for frames and looks
- **Asked:** 2026-11-09 ~21:00 (R-46): the queue goes to frames and looks, not behaviour checks.
- **Goal:** n/a.
- **Data from:** n/a.
- **Design:** commit 898c56b9: behaviour pairs parked; questscenes + ambushes FAIL recorded with causes.
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** coordinator.
- **Status:** parked: the user's 2026-11-09 focus.

### R-50 One Water Field: water wherever we want, War Sails look on all water
- **Asked:** 2026-11-10: declined raising villages; asked for "deeper engine work that allow us to put water wherever we want, have it work properly, and have it slope downwards naturally". Decisions: ship as updates after the alpha; order gameplay, then sloping rivers, then the look; drowning left as War Sails has it; "I want the warsails look on all water. it should all look realistic and beautiful". 2026-11-12 ~21:4x: "Why don't you just build the water system in parallel". 2026-11-12 post-release: "finalising our water system" (mem:dry-land-below-sea).
- **Goal:** Visible One Water Field; no flooded villages; streams/ponds in the War Sails look.
- **Data from:** Builder water map (S0 field data) read by ShipLevelPatch caves v2 and small caves.
- **Design:** notes s5_region1\WATER_SYSTEM_REPORT.md, OWF_VISIBLE_PLAN.md.
- **Done when:** Flooded places dry, rivers slope, native look.
- **Open questions:** HOTFIX rows 8, 28 (Makeb and five more inland places drawn under water): "A + lift Makeb" decision still with the user (mem:post-release-mandate-2026-11-13-pause).
- **Owner:** S5 (water-rivers).
- **Status:** building: S0 + S1 (water_field_query=1) shipped in 0.1; V1 / V2 coded; stage 3 sloped rivers on claude/r-50-sloped-rivers (water-rivers-2). 2026-11-14 the user: "Let's prioritise water" (first after the 1.5.7 fix release) and "Fix makeb" (lift Makeb: claude/s5-makeb-lift), in one water world build with the sea guard.

### R-51 Village sea floor stays out
- **Asked:** 2026-11-10 ~16:xx (rel.): "the village sea floor stays OUT"; post-alpha the engine route (notes line 2254). Rebuild: "Rebuild yes" with `--cliff-backing 60`, `--palette-own-rock 2`, `--flora-settlement-sea`, `--water-shore-cut` (not `--settlement-sea-floor`).
- **Goal:** Dry village fields without raising villages 10-21 m.
- **Data from:** Builder flags.
- **Design:** see R-50.
- **Done when:** See R-50.
- **Open questions:** Flooded fields known issue at release.
- **Owner:** S5.
- **Status:** shipped: the four rebuild fixes shipped; sea floor flag stays off (notes line 2254).

### R-52 No floating rocks at Sargot's gate
- **Asked:** 2026-11-10 ~14:4x: "I don't want the floating rocks? It makes it seem like you've forgotten some of the fixes we've been working on the last few days" (notes line 2072).
- **Goal:** Rim cliff backing in the shipped world.
- **Data from:** `--cliff-backing 60`.
- **Design:** mem:rim-cliff-backing.
- **Done when:** No see-through rocks at Sargot's gate.
- **Open questions:** None.
- **Owner:** S5.
- **Status:** shipped: included in the world rebuild (notes line 2201).

### R-53 Release prep 0.1: decisions of the night of 11-10
- **Asked:** 2026-11-10 ~16:1x (rel.): "1. Yes to both" (rout lever + cliff-camp hideout fix); "2. Yes I can include taleworlds content, they have a modding competition and give permission"; "3. Yes remove" (no user name in DLL); "4. Name - open world bannerlord 0.1 alpha"; "5. Yes" (Play Sargot, all on); "6. Yes" (zip after the play) (notes line 2273). 2026-11-10 21:3x: "Im not going to release lets keep polishing. I want the world to look perfect including water and there not to be stutters and freezes" (notes line 2509).
- **Goal:** Alpha package.
- **Data from:** `tools/package/`.
- **Design:** `ALPHA_RELEASE.md`, notes:00_ALPHA_FOR_THE_USER.md.
- **Done when:** User plays the package.
- **Open questions:** None.
- **Owner:** coordinator.
- **Status:** merged: superseded by R-54 (release held 11-10, released 11-12).

### R-54 The 0.1 alpha release
- **Asked:** 2026-11-12 ~20:0x: "Tonight after the playtest we are going to launch. Get it fully ready for launch"; ~20:3x: "ship our latest stuff even if it's not been tested / Hybrid world, sky, new ..." (note truncated); git: "package a release with all of our latest features"; after play: "Ok cool good to release as an alpha"; ~22:35: "right i've launched" (mem:alpha-held-polish).
- **Goal:** Release 0.1 alpha with hybrid world, sky, all-in.
- **Data from:** Tag `v0.1-alpha` (claude/release-0.1-rc 08295c17).
- **Design:** `ALPHA_RELEASE.md`.
- **Done when:** Released.
- **Open questions:** Nexus line for 0.1 players is the user's to post.
- **Owner:** coordinator.
- **Status:** shipped: zip `C:\Users\tjgg2\cwe_release\OpenWorldBannerlord-0.1-alpha.zip`, user uploaded by hand ~22:35 on 2026-11-12.

### R-55 Post-release mandate: six focus areas, Fable 5.2 freely
- **Asked:** 2026-11-12 ~22:40: "You can now use Fable 5.2 as much as you want to optimise the mod and finish the systems we've been building. launch as many sessions and agents as you need. Focus on: optimisation / finalising our water system / finalising the sky system / auditing the mod to see if there will be any weird NPC behaviour / ensuring the mod looks perfect / building out things to do in the mod". ~23:56: "Switch models to opus 5,5 and continue all work" (mem:post-release-mandate-2026-11-12).
- **Goal:** Finish the six areas.
- **Data from:** Lanes: S2, G3, S5, hybrid, npc-audit, look-qa, things-todo-wild/-town.
- **Design:** mem:post-release-mandate-2026-11-12; audit reports in `relay_audit_1112\`.
- **Done when:** Each area's own entry (R-50, R-43, R-56, R-22, R-58, R-46).
- **Open questions:** None.
- **Owner:** relay / coordinator.
- **Status:** building.

### R-56 Audit for weird NPC behaviour
- **Asked:** 2026-11-12: part of R-55: "auditing the mod to see if there will be any weird NPC behaviour".
- **Goal:** In-game census word + fixes.
- **Data from:** Retained runs; `tools/design/npc_audit`.
- **Design:** notes npc_audit\, relay_audit_1112\npc_behaviour.md.
- **Done when:** Census clean.
- **Open questions:** HOTFIX rows 25 (enemy armies chase townsfolk), 29 (watch crash).
- **Owner:** npc-audit.
- **Status:** building: findings feed HOTFIX_0_1_1.md rows.

### R-58 Things to do: fieldcraft (army supplies, tracking)
- **Asked:** 2026-11-13: "an army inventory system - limited arrows etc" and "a scouting and tracking system" (`FIELDCRAFT.md`, branch `claude/fieldcraft-741691`).
- **Goal:** Ammunition as goods drawn per fight; trails and tracking.
- **Data from:** Native goods, native tracks.
- **Design:** `tools/design/FIELDCRAFT.md`.
- **Done when:** Unforced test words with on/off pairs.
- **Open questions:** Compile pending; `army_supplies`, `army_supplies_sim`, `tracking` all default 0.
- **Owner:** fieldcraft.
- **Status:** building: 4b50d181, built not compiled (notes line 6839).

### R-59 Looting bodies and terrain ambushes
- **Asked:** 2026-11-13 (via the relay, `LOOT_AND_AMBUSH.md`): "a loot system where you actually loot bodies for items like KCD2 rather than automatically getting them"; "an ambush system where parties use the terrain to ambush others".
- **Goal:** loot_bodies levels 1-2; ambush_parties 1 (bandits), 2 (lords at war).
- **Data from:** Native loot rules (v1.5.6).
- **Design:** `LOOT_AND_AMBUSH.md`.
- **Done when:** things_loot / things_watchambush pairs.
- **Open questions:** The user's four choices recorded in the doc (not read in full).
- **Owner:** things-todo-wild.
- **Status:** building: commits a3920c46 (loot_bodies 1), 17887dc7 (ambush_parties 1), 2cdbe95f (loot_bodies 2), 9bc6fefd (ambush_parties 2: calculating lords at war lie in wait for enemy lords' hosts; rules in Logic/AmbushRules + LootPlan + AmbushPlan, xUnit tests in tools/tests, not yet run), compile-checked offline against 1.5.6, not run; things_loot, things_loot2, things_watchambush and their off arms wait for the 1.5.7 queue. O2 run 20261115_230228: things_loot FAIL = the word's precondition, not loot_bodies: the raid's fight began about 0.4 s after HideoutRaid.Running turned true, the word read "no fight" at once, its aftermath step finished the encounter and the raid ended at 0 s with no winner and no loot (hideout_mountain_3, camp 23 -> 23); the word now waits up to 25 s for the fight to begin before waiting for it to end (AutoTestHideout.RunThings); rides O4. O4 run 20261116_035035: things_watchambush FAIL (a hostile party's chase refused the rests: staged calm) and things_ambush FAIL (the lure reckoned a band at 1.6 m/s, it walks 0.8 on the clock: Ambushes.BandPaceOf, reach 3.5 km); both reworked, rides O5/O6. O6 run 20261116_155849: things_loot PASS, loot_bodies 1 ON; things_watchambush (9 road sites on 788 km: now 500 m clearance, 600 m spacing) and things_ambush (the lure read the straight ride: CanMakeCover with the road's winding) reworked, rides the next combined run.

### R-61 Exact native water look inside the engine's own pass
- **Asked:** 2026-11-02: "I want the exact native river look - engine work is fine." (mem:river-rules); spike R5a, commit f2801cd4.
- **Goal:** Our water meshes in the engine's water pass with the sea's look.
- **Data from:** Static RE (s5_native_river_water_re.md).
- **Design:** R5a, `OWN_SKY` sibling work; OWF R-50.
- **Done when:** R5a pair shows native look.
- **Open questions:** None.
- **Owner:** S5.
- **Status:** building: part of R-50.

### R-62 Medieval research and the emergent-story idea
- **Asked:** 2026-11-13: research how people lived and power worked in roughly the 6th-13th centuries; "Our vision could be truly incredible, an open world game with no set script because it has a simulation behind it that creates emergent story lines and quests" (relayed; `MEDIEVAL_ROADMAP.md`, branch claude/medieval-research-b5f568).
- **Goal:** Hunger, sickness, debts, oaths, feuds, marriages, successions become simulated state that emits news and work.
- **Data from:** Research sources in the doc; native 1.5.6 behaviour.
- **Design:** `MEDIEVAL_ROADMAP.md` (research and writing only).
- **Done when:** Per switch behind each dynamic.
- **Open questions:** Order of work: Stage 2 item 5.
- **Owner:** medieval-research.
- **Status:** designed: nothing built or run.

### R-63 CLAUDE.md: how we work
- **Asked:** 2026-11-13: "Yes merge it" (notes line 6528; main 917f3591). 2026-11-14: models per session; request register (merges 07dddc15, 60afd47a).
- **Goal:** Project rules in one file.
- **Data from:** n/a.
- **Design:** `CLAUDE.md`.
- **Done when:** Merged.
- **Open questions:** None.
- **Owner:** relay / coordinator.
- **Status:** merged.

### R-64 Pause everything, then resume with the 1.5.7 port first
- **Asked:** 2026-11-13 ~07:40: "Ok pause everything for now I need my usage for work". 2026-11-14: "I don't want density for the sake of it / i think we should park that for now / resume all other work and prioritise updating the mod to Bannerlord 1.5.7". "Go straight to 1.5.7". "Yes fold everything into 1.5.7". "I don't want to make it 16gb ram keep it 32g ram" (mem:post-release-mandate-2026-11-13-pause, mem:port-157-priority).
- **Goal:** One 1.5.7 release holding every fix; 32 GB stays the requirement.
- **Data from:** `HOTFIX_0_1_1.md` retitled as the 1.5.7 tracker; tools/port + EngineMaps.
- **Design:** `port157.md` in notes.
- **Done when:** MiniHy loads on 1.5.7, then lanes re-queue on ported main.
- **Open questions:** "A + lift Makeb"; page file 32768/49152 + restart; baggage attackable?; Nexus lines (all with the user).
- **Owner:** port-157.
- **Status:** shipped: the queue resumed on 1.5.7, and 0.1.1 (the 1.5.7 port) was uploaded on 2026-11-14 (tag v0.1.1; mem:alpha-held-polish).

### R-65 World density parked
- **Asked:** 2026-11-14: "I don't want density for the sake of it / i think we should park that for now" (mem:port-157-priority).
- **Goal:** (density filler stays out; activities stay findable and finishable)
- **Data from:** `s5_density_question.md`.
- **Design:** n/a.
- **Done when:** n/a.
- **Open questions:** Reopens only on the user's word.
- **Owner:** n/a.
- **Status:** parked: the user, 2026-11-14.

### R-66 16 GB RAM profile
- **Asked:** 2026-11-14: "I don't want to make it 16gb ram keep it 32g ram" (mem:port-157-priority).
- **Goal:** (study of a 16 GB profile)
- **Data from:** S2's `MEM_16GB_STUDY.md`.
- **Design:** `MEM_16GB_STUDY.md` (kept as a record only).
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** S2.
- **Status:** dropped: the user, 2026-11-14, as quoted.

### R-67 Hotfix 0.1.1 folded into 1.5.7
- **Asked:** 2026-11-14 ~15:00: "Yes fold everything into 1.5.7" (R-64): no separate 0.1.1.
- **Goal:** Every HOTFIX row ships in the 1.5.7 release, re-proven on 1.5.7.
- **Data from:** `HOTFIX_0_1_1.md` (30+ rows: save-breaker caravan tolls, quicksave F5 freeze, sky fail-safe, tavern, hunters).
- **Design:** the tracker.
- **Done when:** Each row proven on ported main.
- **Open questions:** Rows' status in the tracker.
- **Owner:** coordinator.
- **Status:** shipped: folded into 0.1.1 on 1.5.7, tag v0.1.1, uploaded 2026-11-14 (mem:alpha-held-polish).

### R-68 Sargot first start fast (shader cache)
- **Asked:** paraphrase: HOTFIX row 3: the first start takes ~15-18 min (terrain shaders compile); fix `terrain_shader_pack`. (No quote found.) Related 11-10 "Yes restore it" (the vanilla shader pack) (notes line 2565).
- **Goal:** ~2.5 min first start.
- **Data from:** Seeded cache, 72 MB pack.
- **Design:** mem:editor-deletes-shader-pack, mem:stale-coreshaders-tdr.
- **Done when:** P0/P1 on MiniHyP.
- **Open questions:** None.
- **Owner:** S2.
- **Status:** proven: seeded cache 2.5 min, 0 compiled on MiniHy (HOTFIX row 3); in the 1.5.7 tracker.

### R-69 Things to do at places (wishlist by place)
- **Asked:** 2026-11-02 (commit 718d24ef): the user's wishlist by place: villages, castles, roads and forests; Stage 2 item 3.
- **Goal:** Findable, finishable activities.
- **Data from:** `GOAL_OPEN_WORLD.md` section 3; `THINGS_TO_DO_STATUS.md`.
- **Design:** same.
- **Done when:** Each item has a retained run.
- **Open questions:** None.
- **Owner:** things-todo-wild, things-todo-town.
- **Status:** building.

### R-70 Taverns, festivals, hunting in every town
- **Asked:** paraphrase from HOTFIX rows 5-7: festival archery scoring, tavern yards in all towns, hunters (alive_contests_pots, alive_tavern_yard, alive_hunters_stalk/range). The user's own play log produced row 24 (hunters froze a party).
- **Goal:** Working activities.
- **Data from:** Native targets, taverns, herds.
- **Design:** `THINGS_TO_DO_STATUS.md`.
- **Done when:** On/off run with log lines.
- **Open questions:** None.
- **Owner:** things-todo lanes.
- **Status:** building: branches claude/things-todo-town-aee142, claude/things-todo-wild-8e66c2 (HOTFIX). Tavern reach (11-15): `alive_tavern_fixes` (default 1 since run 20261115_092233, bardsong PASS the player's way; off line alive_tavern_fixes=0; a host or a musician the tavern set out can be spoken to, so the bard's song line is reachable as a player does it) is on its own branch `claude/r-70-tavern-fixes`, proof word `bardsong` (both arms: as shipped no Talk on the room's own musicians; with the switch walk, Talk, the song line). The rest of the town branch's tavern fixes (round price, hearsay fee, crime-song renown, dancers' pace, per-kind verses) stay on claude/things-todo-town-aee142.

### R-71 No stutters and freezes
- **Asked:** 2026-11-10 21:3x: "I want the world to look perfect including water and there not to be stutters and freezes" (R-53). Same night: the user's log showed 50-170 ms camera-turn stutters and the building flicker back in Sargot.
- **Goal:** No frame over 100 ms.
- **Data from:** Retained run logs.
- **Design:** CLAUDE.md section 4.
- **Done when:** Per-360 m windows.
- **Open questions:** None.
- **Owner:** S2.
- **Status:** building: shader pack restored 2026-11-10 21:55 after the user's "Yes restore it" (the editor had deleted it). 2026-11-15: terrain_ring=1 merged ON (main 8f004e68; four ON loads 20261115_074906/_082701/_085152/_220548, 120 uploads, 0 crashes; off line terrain_ring=0).

### R-72 More in the wilderness (camps, forts, inns)
- **Asked:** 2026-10-14: wilderness camps, forts, watchtowers, inns, trading posts on the WISHLIST, not the roadmap (mem:full-game-plan).
- **Goal:** More in the wilderness.
- **Data from:** `tools/world/WILDERNESS_DESIGN.md`.
- **Design:** `WILDERNESS_DESIGN.md`.
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** unassigned.
- **Status:** parked: wishlist (user, 2026-10-14).

### R-73 Roads on the roadmap
- **Asked:** 2026-10-14 (mem:full-game-plan): roads W1 on the roadmap; rivers W0.
- **Goal:** Clear road and path system (R-24).
- **Data from:** `tools/world/ROADS_DESIGN.md`.
- **Design:** same.
- **Done when:** Roads gameplay proven.
- **Open questions:** None.
- **Owner:** S5, things-todo.
- **Status:** shipped: roads in the world (road decals streamed); roads gameplay on integration branch.

### R-74 Mod compatibility deferred
- **Asked:** 2026-10-14: deferred until the open world works (mem:full-game-plan). 2026-11-02: Vivid World's source downloaded on the user's yes (commit faf69c14).
- **Goal:** Later compatibility.
- **Data from:** `MOD_INTEGRATION.md`.
- **Design:** same.
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** n/a.
- **Status:** parked: "deferred until the open world works".

### R-75 Short test runs and lean testing
- **Asked:** 2026-10-21: the pipeline "feels like this is taking forever"; approved three speed-ups (~15 min runs; coordinator fronts the deciding run; small judgement items go on the playtest list) (mem:short-test-runs).
- **Goal:** Faster feedback.
- **Data from:** n/a.
- **Design:** CLAUDE.md section 3.
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** coordinator.
- **Status:** shipped: in CLAUDE.md.

### R-76 Build everything without testing (10-24), superseded
- **Asked:** 2026-10-24 23:24: "Build everything on my entire wishlist and plan for this mod" + "No testing. I'll just playtest when it's done." (mem:build-without-testing). 2026-10-24 19:35: "resume the plan but focus on building out the gameplay systems and living world" (mem:vision-agreed).
- **Goal:** All wishlist built.
- **Data from:** `tools/handoff/BRIEFS_EVERYTHING.md`.
- **Design:** same.
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** coordinator.
- **Status:** dropped: replaced by R-27's "world first" (2026-11-01).

### R-77 Playtest snapshots from the phone
- **Asked:** the user sends "screenshot" messages one at a time; on "finish" review all (mem:playtest-snapshots; paraphrase).
- **Goal:** Capture notes during play.
- **Data from:** `snap.ps1`.
- **Design:** mem:playtest-snapshots.
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** relay.
- **Status:** shipped: working process.

### R-78 Sessions reachable from the phone
- **Asked:** "I can't approve them since I'm on the Claude app on my phone and they aren't appearing" (mem:no-session-cards).
- **Goal:** Don't rely on session cards.
- **Data from:** n/a.
- **Design:** mem:no-session-cards.
- **Done when:** n/a.
- **Open questions:** None.
- **Owner:** relay.
- **Status:** shipped: process rule (see Standing rules).

### R-79 AI parties and life events (11-04 play)
- **Asked:** 2026-11-04 (commit 89f9fdcb, from the user's build 68 play): vanishing parties, neutral parties ignore fights, no field dialogue.
- **Goal:** Parties persist; call for help; emergent fights.
- **Data from:** `WORLD_FINISH_LIST.md` items 16-18.
- **Design:** `AI_BEHAVIOUR_STATUS.md`.
- **Done when:** AI proofs on/off.
- **Open questions:** None.
- **Owner:** G3.
- **Status:** merged: g3-parties-permanent and g3-ai-proofs (merges 2026-11-04).

### R-81 Free-play shortcut: "Play Sargot (all on)"
- **Asked:** 2026-11-06 ~22:20: a shortcut to play Sargot "with all functionality on" (mem:test-runs-on-mini); 2026-11-10 "5. Yes" (R-53).
- **Goal:** One-click Sargot with all switches.
- **Data from:** Launcher shortcut.
- **Design:** mem:test-runs-on-mini.
- **Done when:** User plays.
- **Open questions:** None.
- **Owner:** coordinator.
- **Status:** shipped.

### R-82 Boats in river pictures; naval water checks
- **Asked:** 2026-11-04 (commit 8030c8a5): the user asked for boats in the river pictures. 2026-10-21: "water kept lapping above them" and "two layers of water" (commits 07f941e6, 4c855b27, 29ea896d).
- **Goal:** Waves follow the campaign wind; decks above water.
- **Data from:** Campaign wind.
- **Design:** commit 4c855b27.
- **Done when:** Run 20261021_163946-style decks 0.3-2 m clear.
- **Open questions:** None.
- **Owner:** S5 / G3.
- **Status:** merged (commits above).

### R-83 Ground plates and flicker
- **Asked:** 2026-10-24 16:25: ground plates drew as a translucent sheet over Epicrotea's market (commit 499b4c74); plates off.
- **Goal:** No translucent sheets.
- **Data from:** n/a.
- **Design:** mem:ground-plates-off.
- **Done when:** On again only after a market pair.
- **Open questions:** None.
- **Owner:** S1.
- **Status:** merged: off since build 49.

### R-84 Disk and cleanup approvals
- **Asked:** 2026-11-11 19:0x: "disk option B" chosen, relay deleted finished worlds (notes line 3062). 2026-11-13: "Yes to both batches" (approved items moved to `_approved_for_deletion_1113`; the user's own delete).
- **Goal:** Free disk.
- **Data from:** `CLEANUP_LIST_1112.md`.
- **Design:** same.
- **Done when:** C: >= 18 GB for builds.
- **Open questions:** User to delete the holding folder.
- **Owner:** relay.
- **Status:** merged.

### R-85 Request register (this file) and models per session
- **Asked:** 2026-11-14 (relay brief): a numbered register of every user request; also CLAUDE.md section 10, models and effort per session, assigned by the orchestrator.
- **Goal:** One answer to "what's the state of R-N?".
- **Data from:** This file.
- **Design:** CLAUDE.md section 7 and 10.
- **Done when:** Merged and kept current.
- **Open questions:** None.
- **Owner:** relay.
- **Status:** shipped: this file is on main and kept by the relay; models per session in mem:session-models.

### R-87 Port to Bannerlord 1.5.6 then 1.5.7
- **Asked:** 2026-11-04: user chose the port to 1.5.6 (EngineMap) (mem:bannerlord-156-update); 2026-10-27 ~21:00: "ok start the porting" (v1.5.6; usage past 98 %, mem:usage-pacing); 2026-11-14: R-64 (1.5.7, top priority).
- **Goal:** Engine patches stamp-checked on each Native.dll; EngineMaps/<stamp>.bin.
- **Data from:** `tools/port`, DepotDownloader 3.4.0 for old files.
- **Design:** notes port156_guide.md, port157.md.
- **Done when:** MiniHy loads on 1.5.7.
- **Open questions:** Steam update in progress at 14:15 on 11-14 (buildid 26429042 -> 26566465).
- **Owner:** port-157.
- **Status:** shipped: the 1.5.6 port in 0.1 and the 1.5.7 port in 0.1.1 (tag v0.1.1, uploaded 2026-11-14).

### R-88 Roadside inns and taverns
- **Asked:** 2026-11-14: "Could we have roadside inns and taverns?"
- **Goal:** Inns along the roads that a rider finds and uses as a proper tavern: keeper, patrons, food and drink, rumours, a bed, games, stabling, travellers by day and night.
- **Data from:** The shipped world already places 63 `inn`, 40 `relay_post` and 15 `trading_post` wilderness sites (`wilderness_sites_cwe_naval_hyw.tsv`, `wilderness=1`); `Gameplay/Wilderness/WildDialogue.cs` innkeeper (rest, mercenaries); town tavern systems (Alive tavern, R-70 work).
- **Design:** `tools/design/ROADSIDE_INNS.md` (11-14): open-air yard first, a pocket or indoor room for flagship inns later; reuses the town tavern things through the seam the town lane owns (`TavernLife.PlayerAtTavern` / `TavernTown`, `alive_tavern_inn_extras`). Switches `alive_inn_told`, `alive_inn_yard`, `alive_inn_meal`, default 0. Extends R-72.
- **Done when:** An unforced ride on an ordinary road finds an inn, the player enters, eats or drinks, hears a rumour and rests, on 1.5.7, with a run id.
- **Decisions (the user, 2026-11-14, via the relay):** `A) yes b) yes`: (a) the open-air yard first, a pocket or indoor room for flagship inns later; (b) the hot meal at the inn, +1 morale and the day's rest bonus.
- **Open questions:** Answered 11-14: the sites load on the shipped world (run 20261113_064420: 718 wilderness sites, 63 inns); the Places empty-list bug does NOT share the path. Still open: does a rider find and use one unforced (play:things_inn, 1.5.7); how far the inns lie from roads; whether the town lane's yard paths work at an inn (built, unrun).
- **Owner:** things-todo-wild (with things-todo-town). Branch `claude/r-88-roadside-inns`.
- **Status:** building: the user chose yard first and the meal (2026-11-14). Offline on `claude/r-88-roadside-inns`: `alive_inn_told` / `alive_inn_yard` / `alive_inn_meal` / `alive_inn_travellers` (default 0; the rules in Logic/InnRules with xUnit tests, unrun) and the words `things_inn`, `things_inn_on`, `things_inn_on_off`, compile-checked against 1.5.6, not run; the first proof is the unforced ride on 1.5.7 after the release fixes. First game run: O1 omnibus, run 20261115_092233: things_inn_on 4 FAIL (the yard's cast, the patron, the round, the bed), read as two word faults (an inn shown from an earlier word without its yard; a ride that stopped 288 m from the keeper) and fixed in the word; reruns in the next combined load. The telling (249 m) and the hot meal passed. O4 run 20261116_035035: things_inn_on passed all but the bed (an enemy 300 m off refused the rest, by rule): the word stages calm now. O6 run 20261116_155849: things_inn_on PASS; alive_inn_told, alive_inn_yard and alive_inn_meal ON (README off lines); alive_inn_travellers and the town lane's alive_tavern_inn_extras not flipped by this lane.
  **Rooms inside (the "later" of decision a; relay 2026-11-25, after the user asked "Have we built any new buildings properly yet and do they have interiors?"):** designed and building on `claude/r-88-inn-rooms` (things-todo-town). The valley's inns are our own runtime assets, so each gets a room laid out from native pieces in place inside its own house (no pocket, no tardis); design, footprints, gates and cost in ROADSIDE_INNS.md "Rooms inside the valley's inns". Phase 1 (the coaching inn, lp_inn_3/4/6/9 with Wayhyll's, and lp_alehouse_4) built offline behind `inn_rooms` (0): the room table and InnRoomRules with xUnit gates over it, the linings, InnRooms + InnDoorHandler, the tavern's board and music inside, word `play:things_innroom`; not compiled or run yet. Phase 2 (hall-inn, mansio) next.

### R-89 (research part) Research: realistic army and party movement across terrain
- **Asked:** 2026-11-14: "I also want to make sure that armies move realistically - can you make a session to research how armies and parties would move across the terrain"
- **Goal:** Movement by terrain, season and party kind that is historically grounded and consistent with R-30 option B.
- **Data from:** Historical sources (web), `ARMY_MOVEMENT.md`, `FIELDCRAFT.md`, `MEDIEVAL_ROADMAP.md`, the movement code.
- **Design:** `tools/design/ARMY_MOVEMENT_TERRAIN.md` (session army-movement-research, branch claude/r-89-army-movement).
- **Done when:** The doc lands with figures, sources, a switch-by-switch design and the user's decisions answered.
- **Open questions:** Listed in the doc.
- **Owner:** army-movement-research.
- **Status:** building (research).

### R-90 Offline unit tests (xUnit) and the development practices
- **Asked:** 2026-11-14: "Yes please add to Claude md and cheap sonnet to build requests.md" and "Yeah let's use xunit" (after advice from an eFootball modder: tests as the referee, numbered requests, one request one branch).
- **Goal:** Fast tests without the game for anything with rules; run before any game run.
- **Data from:** The mod's own logic; fixtures (water_field.py's Reader vectors).
- **Design:** `tools/tests/README.md`; CLAUDE.md rung 2.
- **Done when:** `dotnet test tools/tests/CalradiaWorldEngine.Tests` green on main, the toll test failing on 0.1 and passing on the fix.
- **Open questions:** check_settings_profile.py fails on main (81 problems), to clear for the 1.5.7 release.
- **Owner:** unit-tests session; the coordinator merges.
- **Status:** merged: tools/tests is on main (`dotnet test tools/tests/CalradiaWorldEngine.Tests`; mem:offline-unit-tests). 2026-11-16: claude/unit-tests-more merged to main 452706d3 (rules moved out of game files, 507 tests on main; its four words tollledger, properties, warmarks, looting PASS in O2 20261115_230228 / O6 20261116_155849).

### R-102 Clan and kingdom colours on soldiers and parties in the world
- **Asked:** 2026-11-15: the user relayed a player's Discord report: "i think that clan/kingdom colors are not applied to soldiers and parties sometimes on the open world map / i was fighting derthert and he and his troops were in some odd white/cream dull color with no icons or color on their shields / it would be immersive to have them decked out in their clan and kingdom colors".
- **Goal:** Every lord's soldiers and party members wear their clan's colours and carry the banner on their shields in the world and in field battles, as in native battles.
- **Data from:** PartyPresence.Spawn (only banner bearers get AgentBuildData.Banner; colours from Society.HeraldryLogic.ColoursFor, else the map faction's); native's battle spawn (1.5.7 decompile).
- **Design:** to come (G3).
- **Done when:** An unforced run shows a Vlandian lord's party (Derthert's) in the world and in a field fight in its clan colours with banners on shields, with pictures.
- **Open questions:** Why the colours came out white or cream (ColoursFor's default?); which other spawners share the gap.
- **Owner:** G3.
- **Status:** asked. 2026-11-16: merged ON to main 452706d3: troop_livery=1, soldiers in their realm's colours with the clan banner on shields (livery PASS in O6 20261116_155849).

### R-103 Roads that look like real old roads, by kind
- **Asked:** 2026-11-15, with six photos: "Some inspiration for our road system". The photos: a worn Roman paved street with kerbs and ruins (Ostia); a grassy cobbled track between hedges; a narrow lane under old trees; a muddy rutted lane with a puddle in the wheel track between scrub hedges; a twin-rut forest track with grass in the middle and ferns on the bank; a colonnaded marble street in ruins (Ephesus).
- **Goal:** A hierarchy of road surfaces that reads at a glance: imperial paved roads (big worn slabs, kerbs) near and between the old imperial cities; cobbled tracks; rutted earth lanes with mud and puddles in the wheel ruts; grass-centred twin-rut tracks in forests; with banks, hedges and verges beside them.
- **Data from:** the photos in the shared notes folder `road_inspiration_1115\` (road_1..road_6.jpg); the existing road graph and decals (`tools/world/ROADS_DESIGN.md`, R-73); native road and ground materials.
- **Design:** not yet; S5 proposes the road kinds, where each goes, and the native assets or decals each needs.
- **Done when:** side-by-side shots of each road kind in the built world next to the matching photo, with no frame cost on a ride pair.
- **Open questions:** which kinds per culture and region; whether paved imperial roads need new assets (R-16) or native ones suffice.
- **Owner:** S5 (countryside, roads in the world).
- **Status:** asked.

### R-104 Season- and climate-appropriate fruit and vegetables in the fields
- **Asked:** 2026-11-15, after S5's comparison of the countryside with the user's research (field belts round villages proposed first): "Let's have season and climate appropriate fruit and veg", then "In different areas" (crops vary by area within a culture too: wet valleys, dry hills, coasts, near towns).
- **Goal:** The field belts, orchards and gardens round villages grow what that climate grows (e.g. olives, vines, dates and figs in the Aserai and southern Empire; wheat, barley, oats, cabbages, apples and pears in Vlandia and Battania; rye, flax, turnips and hardy berries in Sturgia; little tillage on the Khuzait steppe), and each crop shows its season: ploughed, sown, green, ripe, harvested, fallow.
- **Data from:** the user's research (shared notes `countryside_research_1115\`); native crop flora and field materials; the climate per region; the season system (R-97).
- **Design:** S5, as part of the field-belt step in `tools/design/ROADS_LOOK.md` (R-24 / R-103).
- **Done when:** side-by-side shots per culture and per season in Sargot's window build, and a ride pair with no frame cost.
- **Open questions:** the season look depends on R-97 (season change is off in 0.1.2 by the user's word); until then, crops show the load season.
- **Owner:** S5.
- **Status:** asked.

### R-105 Native Advanced Start options in sandbox, in the open world
- **Asked:** 2026-11-15: "I also want us to be able to make use of the advanced starting options in sandbox that taleworlds shipped".
- **Goal:** A new sandbox game started for the open world offers TaleWorlds' own campaign options and Advanced Start (new in v1.5.5) and honours every choice in the world, instead of the defaults our launcher passes today.
- **Data from:** native `SandBoxGameManager`, the AdvancedStart* behaviours and the campaign options; our start path (`AutoTest.cs:196-218` "playnew" defaults, `NewCampaignStart.cs`); the parity audit rows L21 and P1 (`tools/design/parity_audit/campaign.md`).
- **Design:** to do: list each native Advanced Start option and what it needs in the world (start place at a gate, party, gold, clan, kingdom, age); fold in or reconcile with our own 21 starts (R-45); host the campaign options view on the map (L21).
- **Done when:** a test word per option shows the world starting as chosen, from the main menu's Sandbox path (unforced), plus the user's playtest.
- **Open questions:** whether R-45's own starts become extra Advanced Start choices or stay separate.
- **Owner:** things-todo-town (with R-45).
- **Status:** asked.

### R-106 The open world in both Campaign (story mode) and Sandbox
- **Asked:** 2026-11-15: "I want players to be able to use our world for both campaign and sandbox".
- **Goal:** A player can play the open world from the main menu's Campaign (StoryMode: the tutorial at the training field, Neretzes' Folly, the banner pieces, the conspiracy, and War Sails' story) as well as from Sandbox (R-105), with every story quest, conversation, map notification and scripted event working in the world.
- **Data from:** the StoryMode module (its campaign behaviours, quests, scripted scenes and map notifications); our start path (`open_world_on_new_campaign`, `NewCampaignStart.cs`, today sandbox only); the parity audit (`tools/design/parity_audit/campaign.md`).
- **Design:** to do: what story mode does that needs a scene of its own (the tutorial village, story conversations, scripted battles), what can play in the world, what needs an in-world stand-in; how the open world starts after the tutorial. MEDIEVAL_ROADMAP.md listed "story mode" as out of scope; this request replaces that line.
- **Done when:** a story-mode game started from the main menu reaches the open world unforced and the main quest's steps can be done in it (test words per step), plus the user's playtest.
- **Open questions:** whether the tutorial stays a separate native scene before the world opens.
- **Owner:** things-todo-town (with R-105).
- **Status:** asked.

### R-107 Realistic animals (wishlist)
- **Asked:** 2026-11-15: "Can we have realistic animals added to the wishlist".
- **Goal:** Wild and farm animals that look and behave like real ones: species by region and climate (deer, boar, wolves, bears, hares, birds, wild horses on the steppe), herds and flocks that graze, startle and flee, predators that hunt, livestock in the pastures and fields (R-104's pasture ring, the research's pigs in managed woods), tracks and signs to read (R-58), and hunting that uses them (R-70, the G3 wildlife work).
- **Data from:** native animals and their animations; the G3 wildlife and hunting work (shared notes `G3_wildlife_hunting.md`); R-16 for any new species.
- **Design:** not yet; a wishlist item, no lane works on it until the user moves it up.
- **Done when:** to be set when it is designed.
- **Open questions:** which species are native and which are new assets; frame cost of herds.
- **Owner:** g3-wildlife-hunting (when started).
- **Status:** parked (wishlist, the user's word 2026-11-15).

### R-108 First-person helm, and captaining a ship without taking the helm (player request)
- **Asked:** 2026-11-15, a player's comment the user forwarded (screenshot): "adding first person control of ships would be nice, I hate how in vanilla it switches to third person automatically when you take the helm. And, this is maybe less likely, ideally captaining of ships without taking the helm yourself, so you can also control the ship you are on in the same way you control other ships in your fleet." (cites the mods Atlas and Sail the Seas for the second).
- **Goal:** (a) the camera stays first person when the player takes the helm, if the player plays first person; (b) the player can command the ship they stand on through the fleet orders, with an AI helmsman steering, while they walk the deck.
- **Data from:** War Sails' helm and ship-control code (NavalDLC), the fleet order system, our ships in the world (NavalWorld, the naval_player_ship_guard crash lesson).
- **Design:** to do: a short note, nothing built yet.
- **Done when:** test words for each part, from the shipped profile, plus the user's playtest at sea.
- **Open questions:** whether the helm camera is a native option or a forced mode; whether an AI helmsman on the player's ship hits the removed-player-ship HUD trap (mem:removed-player-ship-hud-crash).
- **Owner:** port-157 (naval code knowledge).
- **Status:** asked.

### R-109 Healing like KCD2 (wishlist)
- **Asked:** 2026-11-15: "do we have a healing mechanic? if not, add it to the wishlist - i like how KCD2 does it".
- **Goal:** Healing as a thing you do, KCD2-style: bleeding that needs bandaging (with the time and kit it takes), wounds that heal slowly with rest and sleep rather than by themselves in battle, herbal remedies and decoctions brewed from gathered herbs, a physician or bath-house for serious harm, and food and rest feeding recovery.
- **Data from:** what we already have: combat_lasting_wounds / combat_injuries (crippled leg, bad knee, lost hand; R-17), combat_physician (a town physician through the tavern keeper mends a lasting wound for a price), forage herbs "for the wounded" (fieldcraft), hunger and thirst (R-29); native hit points and the party's wounded troops.
- **Design:** not yet; a wishlist item, no lane works on it until the user moves it up.
- **Done when:** to be set when it is designed.
- **Open questions:** how it fits native hit points and wounded troops in the party; whether alchemy needs new assets and animations (editor, R-16).
- **Owner:** fieldcraft (when started), with the combat lane's lasting wounds.
- **Status:** parked (wishlist, the user's word 2026-11-15).

### R-110 Player homes and estates (last on the list)
- **Asked:** 2026-11-15, after a review of the Homesteads Reloaded mod: "yes put homesteads as the last of the list".
- **Goal:** Our own, menu-free take on homes: buy a town house by walking through real houses with an agent; furnish it by hand; household staff at their posts (wages, skills, a path to companion); live in it or rent it out; plots in villages with farms and sheds; later a countryside homestead that visibly grows (tents to buildings, guards, raids, a patrol on the road) and can move as a wagon convoy; dogs, a kennel, horse races. Player idea added 2026-11-16 (Discord, forwarded by the user): "maybe you could buy an estate in villages and have your family there; you could do stuff like farming and horse rearing": a village estate where your spouse and children live, with fields you farm (R-104's crops) and a stud where you breed horses.
- **Data from:** native interiors already in our world; native prefabs; ideas only from Homesteads Reloaded (no licence found: nothing of its files is used; review notes in this session, 2026-11-15).
- **Design:** not yet. Fits the building plots the user set aside on 2026-11-15 ("Na not for now").
- **Done when:** to be set when it is designed.
- **Open questions:** order (town house and staff first, countryside homestead later).
- **Owner:** things-todo-town (when started).
- **Status:** parked (last on the list, the user's word 2026-11-15).

### R-111 The AI makes camps, temporary forts and its own homesteads
- **Asked:** 2026-11-15: "I want the AI to create camps, temporary forts, their own homesteads etc".
- **Goal:** AI parties and lords shape the world physically: armies pitch camps for the night and on sieges, raise temporary forts (palisades, ditches) where they hold ground, and lords or settlers found homesteads that grow, can be raided and abandoned.
- **Data from:** native siege camps and prefabs; our army movement over terrain (R-89) and camps; R-110's homestead pieces; the claim layer and world story (R-62).
- **Design:** not yet.
- **Done when:** to be set when it is designed.
- **Open questions:** the navmesh for things placed at run time (pre-made pieces with their own navmesh, mem:runtime-navmesh-prefabs); frame and memory cost of many camps; how it ties to R-110 (shared pieces).
- **Owner:** army-movement-build (camps and forts), things-todo-town (homesteads, with R-110).
- **Status:** asked.

### R-112 Enlist in a lord's army and rise through the ranks
- **Asked:** 2026-11-16: "I want to create a capability like the serve as soldier mod - You enlist in someone's army and rise the ranks".
- **Goal:** Our own, physical take on soldiering: walk up to a lord or his sergeant and enlist; march, camp, drill, stand watch and fight in his army as one of the men (orders given in person, not by menu); pay, rations and kit from the army (R-58 supplies, R-29 hunger); promotion by deeds and time served (recruit, soldier, veteran, sergeant, officer), with better kit, a horse and men to lead; leave, desertion and discharge with their consequences; a path from the ranks to vassalage or mercenary service.
- **Data from:** native parties, troop trees and equipment; our army movement and camps (R-89, R-111 night camps), fieldcraft supplies (R-58), Advanced Start's mercenary start (R-105). Ideas only from the Serve as a Soldier mod: no files from it.
- **Design:** `tools/design/ENLISTED.md` (2026-11-16, branch `claude/r-112-enlisted`): the player's main party stays and is **attached** to an army leader's (native's own `AttachedTo`; `ArmyMembership` and `ArmyColumn` already exist as a draft, never tested in game), as a party of one, his men handed to a companion's party or a garrison first; in a fight he is placed among the lord's men with `SetPlayerRole(false, false)` and an NPC sergeant calling orders, and with `SetPlayerRole(false, true)` and his own squad at sergeant. Pay from native's wage table by tier, rations from the army's stores (native feeds an attached party from its leader's; R-58, R-29), ranks = the troop tree's tiers (recruit, soldier, veteran, sergeant, officer), leave, offences, desertion (crime rating and patrols) and discharge, then mercenary or vassalage (native actions) and a recruit start (R-105, R-45). Switches `enlist`, `enlist_duties`, `enlist_pay`, `enlist_ranks`, `enlist_discharge`, `enlist_start`, all 0. About 38 days in three slices; slice A (enlist, march, fight in the line, discharge) about 14.
- **Done when:** `play:enlist` (talk to a lord at an army, hand the men over, take the oath, march in the column, camp, a fight in the line as a recruit with the sergeant's calls, pay day, discharge) passes unforced where a player could, with the game-free `ServiceRules` xUnit tests and a frame pair for the column; the user's playtest of slice A.
- **Open questions:** the user's decisions D1-D8 (doc section 7): which lords (those with an army, recommended), your men (handed over, recommended), orders (none as a recruit, recommended), the pace of promotion, pay and loot, the price of desertion, whom you may serve, and whether slice A is played first. Not checked: whether `ArmyMembership` / `ArmyColumn` work in a game at all; how OpenWorldBattles places a one-man attached party's agent; `Kingdom.CreateArmy` for an army of one.
- **Owner:** fieldcraft (design), with army-movement-build; build unassigned.
- **Decisions:** 2026-11-16, the user: "Enlisting - recommended for all" (ENLISTED.md section 7): lords with an army only; your men handed over first; no orders as a recruit; rank mostly by deeds with minimum days; native wages plus a loot share; desertion = crime rating, lost kit and patrols; serve only a kingdom you are not at war with; slice A first.
- **Status:** building (2026-11-17, branch `claude/r-112-enlisted`, tip a55a542c): **step 0 and slice A proven in a game** by `play:enlist` (run 20261117_045859 PASS, `enlist_off` FAIL as the control; confirming run 20261117_051128): enlisting by talk as a free man, the held party (leader and party 28.3 m together in 30 s, the player's feet not moving it), a discharge refused in the field and honourable after the term (60 of 60 from the lord's purse), the army ending, desertion by the leash (crime rating 0 -> 20, liking -10), the army's fight in place with the soldier in a formation of the army's men and no command. Switches `enlist` and `enlist_discharge` are 1 in the profile on this branch (CLAUDE.md section 2: shipped ON by default; README rows with the off lines `enlist=0` and `enlist_discharge=0` added); the per-tick cost while enlisted was measured by play:enlist (run 20261117_053402: the PartyOrders hook and the campaign-tick listener 0.0085 ms a frame over 8,733 frames, budget 0.05 ms) and a save and load while enlisted by play:enlist_save (run 20261117_054451 PASS; it first found that any army member could not save, fixed by the switch `save_in_army`, README off line `save_in_army=0`). Owed: a real ride R1 frame pair if the coordinator wants one. Not built: pay days, loot share, ranks, kit, daily life (slices B and C). Not checked: frame cost of the PartyOrders hook and the fight adapter, save and load while enlisted, rejoining the army after the fight when it has marched on.
- **Update 2026-12-06 (army-movement-build, workstream 8):** with Serve as Soldier loaded it replaces our Enlist (`compat_serveassoldier`), and its service is shown in the world (`compat_sas_world`: dawn call, service record, weekly paymaster, duty post, quartermaster, promotion and farewell words; design `tools/design/COMPAT_SERVEASSOLDIER.md`). Compiles to scratch; no game run yet. Parade and leave pass cut (see the page).

### R-113 KCD2-level immersion, proven first in the Sargot region
- **Asked:** 2026-11-16: "How do we develop the same level of immersion as KCD2", then, on the relay's proposal (one region to KCD2 quality on every pillar, then roll out), "Yeah log as request".
- **Goal:** The Sargot region reaches KCD2-level immersion on every pillar, then the method rolls out region by region. Pillars (the checklist): believable landscape (field belts, roads by kind, climate crops: R-103, R-104, R-24); light and atmosphere (own baker + following light grid, mem:lighting-own-baker); physical first person, no menus where a body could act; NPC routines and memory (schedules per role, reactions, recognition, rumour; R-94); the body as a system (hunger R-29, wounds R-17, healing R-109, sleep and fatigue, dirt, clothing); skill through use and hand crafts; sound by place and weather; no immersion breakers (weirdness audit, 30 fps, no frame over 100 ms); consequences visible in the world (R-62, R-91).
- **Data from:** the user's KCD2 references and research (shared notes road_inspiration_1115, countryside_research_1115); KCD2 screenshots for side-by-side; the existing lanes' work per pillar.
- **Design:** to do: a short checklist doc (tools/design/IMMERSION_SARGOT.md) with, per pillar, the owner lane, the measure, and the gap today.
- **Done when:** a weekly look-qa side-by-side (ours vs KCD2) shows each pillar at par in the Sargot region, and the user's playtest agrees.
- **Open questions:** which pillars first after the water and countryside work; sleep/dirt/clothing and hand crafts have no owner yet.
- **Owner:** look-qa (the checklist and weekly side-by-side); each pillar to its lane.
- **Status:** asked.

### R-114 Sleep and fatigue, dirt, and clothing that changes how people treat you (R-113 pillar)
- **Asked:** 2026-11-16, "Assign them" to the relay's owners for R-113's unowned pillars.
- **Goal:** KCD2-style body systems: tiredness that builds and needs real sleep (a bed, an inn, a camp), dirt and blood that build up and wash off (baths, streams), and clothing and cleanliness that change how NPCs speak to and trade with you.
- **Data from:** R-29 hunger and thirst, R-17 wounds, R-109 healing; native NPC relations and trade.
- **Design:** to do: a short design note first.
- **Done when:** to be set in the design.
- **Open questions:** how it fits native time passing and the camp.
- **Owner:** things-todo-wild.
- **Status:** asked.

### R-115 Hand crafts: smithing, alchemy, cooking at their places (R-113 pillar)
- **Asked:** 2026-11-16, "Assign them" (R-113).
- **Goal:** Crafts done by hand in first person at the smithy, the herbalist and the hearth, KCD2-style, using native smithing data where it fits; brewing ties into R-109 healing.
- **Data from:** native smithing (crafting pieces, materials), our places (R-69), forage herbs.
- **Design:** to do: a short design note; new animations need the editor (R-16).
- **Done when:** to be set in the design.
- **Open questions:** which crafts first; animations.
- **Owner:** things-todo-town.
- **Status:** asked.

### R-116 Ambient sound by place and weather (R-113 pillar)
- **Asked:** 2026-11-16, "Assign them" (R-113).
- **Goal:** The soundscape of each place: footsteps by ground, wind by height and weather, rain on roofs, crowds in markets, forge and mill sounds, birds by time of day, deep night silence.
- **Data from:** native sound events and module_sounds; our weather and places.
- **Design:** to do: a short design note.
- **Done when:** to be set in the design; a sound pass in the Sargot region first.
- **Open questions:** native sound assets only, or new (licensed) sounds.
- **Owner:** voice-ingame.
- **Status:** designed (tools/design/SOUNDSCAPE_SARGOT.md, claude/r-116-soundscape a6760e5a). The user, 2026-11-22, "yes 1-5, no to 6": CC0 sounds for cart, cock, cattle and rain on shingles (each file shown to the user before its download); no KCD2 audio recording. Footstep fix waits for the inventory run.

### R-117 The no-menu rule: an audit of every screen that could be a physical action (R-113 pillar)
- **Asked:** 2026-11-16, "Assign them" (R-113).
- **Goal:** A list of every native and mod screen a player meets in the open world, each marked keep / replace with a physical action / already physical, with a proposed physical form and its size.
- **Data from:** native screens and game menus; R-4's physical-first rule (mem:full-game-plan).
- **Design:** the audit itself.
- **Done when:** the audit is written and the replacements are logged as requests.
- **Open questions:** none.
- **Owner:** npc-audit.
- **Status:** asked.

### R-118 Replace 34 screens with physical actions (from the R-117 audit)
- **Asked:** 2026-11-16, follows from R-117 ("Assign them", R-113's no-menu pillar).
- **Goal:** The 34 "replace" rows of `tools/design/NO_MENU_AUDIT.md` (claude/r-117-no-menu-audit 201a3f21) become physical forms, e.g. the quest log as a scroll in your pack, notices brought by a courier or crier, waiting on a bench or bedroll, persuasion with coins on the table, kingdom decisions in a hall council, the army screen as talks with a camp captain.
- **Data from:** the audit (98 screens: 35 already physical, 29 keep, 34 replace), with sizes and owners per row.
- **Design:** the audit lists each form; each row is designed by its owner before building.
- **Done when:** each row is physical behind a switch, proven, and on; the audit's table tracks it.
- **Open questions:** owners for the unassigned rows (quest log, notices, status strip, captivity, persuasion, marriage and mercenary offers, kingdom council, education, hideouts, raids, arm-wrestling bar).
- **Owner:** per row (things-todo-wild, things-todo-town, the army lane, the siege lane, the naval lane, combat lane); unassigned rows to the relay to place.
- **Status:** designed (the audit).

### R-119 Castles with a proper population
- **Asked:** 2026-11-16, after a player's Discord report ("castles are fully empty ... no guards or soldiers ... only a single townsman"): "I think castles should have a proper population".
- **Goal:** Every castle lives like a real one at all hours, visit or not: the garrison on gates, walls and towers in numbers that match its real size, wall patrols and changing of the watch, men drilling in the yard; the lord's household when he is home (family, steward, chaplain); servants, cooks, grooms, a smith and craftsmen at work; carts and visitors at the gate; fewer by night, with torches and sentries.
- **Data from:** native castle scenes' spots (sp_guard*, npc_common, PatrolArea); the castle's garrison and owner (native); our people/extras code (Townsfolk.cs, SettlementPeople); HOTFIX_0_1_1.md rows 47 (empty castles) and 48 (tavern spots off the navmesh).
- **Design:** npc-audit's castle_garrison_outside plan is step 1; the household, workers and daily rhythm follow.
- **Done when:** an on/off pair with shots at two castles (castle_B2, castle_A1) by day and night, no frame cost, and the user's playtest.
- **Open questions:** how many agents a castle can afford in the frame budget.
- **Owner:** things-todo-town (took over from npc-audit).
- **Status:** parked by the user. The user, 2026-11-22: "lets move on from the children and castle stuff now - move on". Built at 0 on claude/r-119-slice-people (field work, flocks, castle watch; runs 20261122_135219, 20261122_141948); whether a castle's men can be seen from outside was not answered (20261122_190748 is void).

### R-120 Release 0.1.2: everything built since 0.1.1
- **Asked:** 2026-11-16: "I want to release everything we've built since 0.1.1 as 0.1.2".
- **Goal:** A 0.1.2 release from main: every finished feature ON in the built-in profile (CLAUDE.md section 2), the crash fixes (rows 36, 33 + 45, 46 and the rest since 0.1.1), version bump, plain-words changelog, known issues, README off lines, synthetic-voice disclosure and credits; tagged commit and a recorded world.
- **Data from:** main since v0.1.1; HOTFIX_0_1_1.md; the shipping profile; the shipped world (the water worlds hw2/hw3 are test worlds and not ready).
- **Design:** CLAUDE.md section 6 (releases); the release gate of section 2 (combined runs load everything ON with no crash or error).
- **Done when:** the tagged zip and manifest are in cwe_release and the user has uploaded it.
- **Open questions:** the world: the shipped 0.1.1 world; the new water worlds come later (the user, 2026-11-16: "I think we just launch what we have today. We can finalise the water fixes later"); which built features fail the gate and go to the user as decisions; seasons ON in 0.1.2 if they pass the gate (the user, 2026-11-16: "You can turn seasons on").
- **Owner:** coordinator-3.
- **Status:** asked.

### R-121 Vision: Calradia is lived in (the Sargot vertical slice, feature freeze)
- **Asked:** 2026-11-21, on the relay's vision as lead designer and producer: "yeah i agree your vision".
- **Goal:** Sargot and 3 km round it at KCD2 quality on five pillars (land with a story, light and air, people with routines, systems shown in the world, the body as the interface); then scale by region. Feature freeze outside the slice: new requests go on the wishlist until the slice is done.
- **Data from:** `tools/design/VISION_SARGOT_SLICE.md`; the user's KCD2 references; R-24, R-103, R-104, R-113, R-119 and the water work.
- **Design:** `tools/design/VISION_SARGOT_SLICE.md` (six-week plan).
- **Hand layer (weeks 3-4, things-todo-wild):** `tools/design/HERO_SPOTS.md`: ten hero spots on Sargot's roads (gallows, broken cart, haywain, well, shrine, plough, pilgrims' fire, charcoal burner, fold, burned farm), native pieces, `build_native_scene.py --hero-spots` (off by default); placed and checked offline (branch `claude/r-121-hero-spots`), game tour pending.
- **Window effects (light-2, 11-27):** smoke, dust and mist on the window as three builder flags, all off (`--window-smoke`, `--window-dust`, `--window-mist`; `tools/world/window_fx.py`, `tools/design/WINDOW_FX.md`): library particle prefabs on dry flat ground, off the roads and the doors. Offline-green (10 tests; the rm89 dry-run); not yet seen in a game, for the batch-4 build.
- **Done when:** the slice passes the weekly KCD2 side-by-side on every pillar, the weirdness audit is at zero, the ride shows something interesting every 60-90 s, and the user's playtest agrees.
- **Open questions:** none.
- **Owner:** relay (plan), coordinator-3 (lane assignment), pillar lanes.
- **Way of working:** the user, 2026-11-22, in chat to the relay: "yes with bugs" = (1) one combined Sargot build a day with finished features on, a five-minute ride or store-page shots as the measure; (2) at most three lanes, water (water-rivers-2), light (light-4), integration (faster-builds-2), plus the two R-124 bugs (things-todo-town, army-movement-build) until fixed; people and sound slip about a week; (3) one list of the ten worst things on the R1 ride (look-qa, TEN_WORST.md), fixed in order; (4) one frame check on the daily build (CLAUDE.md section 4); (5) looks decided by the user from two pictures.
- **Looks chosen:** the user, 2026-11-22, from two picture pairs, "B, B": noon `sky_own_shadow_preset=1` with `sky_own_shadow_floor=0.25` (run 20261122_141320) and dusk `sky_own_dusk_match=1` (run 20261122_163333) are ON in the daily Sargot build. A public release still needs the user's playtest. The dark land at 18:00 is on the wishlist (D048).
- **Status:** building (water, light, hero spots, people, sound). River mouth at Sargot, the user, 2026-11-22: "d" = exempt only line 5 at (18951,21277) from the 11-04 ridge-pass rule; the rule stays for A7_3 and every other river. How it is done (water-rivers-2, 9b8b15fd): what is navigable is decided on the campaign course and routing only bends the line, so line 5 stays shut without the named exemption (--river-ridge-except is built but idle) and the 11-04 rule gives the same results everywhere on hw4. The relay's warning that a 33 m cap might close A7_3 was wrong: its passes on hw4 are 28.4 and 30.4 m.

### R-122 The land grows organically: a settlement-history simulation that builds the countryside
- **Asked:** 2026-11-21: "could we run a simulation in our world about how it would develop in terms of settlements and buildings and roads and then just build that rather than hand author stuff?", then "like how would the world develop organically", then "yes set it up with S5".
- **Goal:** An offline simulation of a few centuries of land use, starting from the fixed native settlements, terrain, rivers, soil and climate: fields cleared outward from each village (best ground first), paths worn by trips (least-effort routes; busy tracks become roads, steep ones holloways), managed woods and pasture, farmsteads and hamlets on good distant land, mills on falling streams, fords then bridges, inns a day apart, shrines at crossroads, gallows at boundaries, boundary stones, abandoned hamlets after hard times. The builder turns the final state into terrain, roads and native building pieces. Settlements themselves stay native (mem:settlements-keep-native-look).
- **Data from:** the builder's terrain, rivers, sea, flora and the native settlements; the user's research (shared notes countryside_research_1115) and KCD2 references.
- **Design:** to do by S5: a short note, then a trial on the Sargot window (cwe_naval_rm89) with preview pictures before any real build. Replaces the hand field belts and roads of R-121 weeks 3-4; its crossroads and fords feed the hand hero-spot pass.
- **Done when:** the Sargot window's simulated countryside passes the weirdness and jaggedness gates, looks right in the preview beside the KCD2 references, then in a game tour, and the user agrees.
- **Open questions:** tuning; frame and memory budget for new farm buildings; navmesh for placed pieces (pre-made pieces only).
- **Owner:** S5 (with faster-builds-2 for window builds and previews).
- **Landscape references:** six pictures (the sixth: a shallow clear brook with an uprooted tree across it, undercut grassy banks and water plants) and (the fifth: a still lake in a wooded valley with duckweed mats, reeds, willows and a flower meadow at its edge, sandstone bluffs, a hamlet and path on the far shore, a ruin on the skyline) = from the user, 2026-11-22, sent without words (the fourth, 19: a broad sandy track through tall pines with shrubs, dead branches and low haze); the relay reads them as how the woods should look (kcd2_refs 16 to 18: a path through leaf litter and fallen branches in dappled light; a stream with boulders, roots and grass banks under a closed canopy; sandstone outcrops with undergrowth and mist between pines). Not yet confirmed by the user.
- **Frames (R1, D039; light-4, 2026-11-22):** the castle and town arrival frames over 100 ms are named (run 20261122_214857): our streamed gates carry a face id no face has, and the engine walks the whole navmesh for it. `gate_no_face_scan` (0) answers it without the walk; building, not yet proven.
- **Rule:** the user, 2026-11-22: "i dont want to have to hand design the world, i want you to organically design how the world would evolve and look based on a simulation". So nothing in the countryside is placed or tuned by hand or to a quota: people, land use, roads, places and nature (woods, streams, rock, ponds) come out of the simulation, and a thing is where it is because of a cause the simulation can state. Counts along a road are a measurement, never a placement target. A result that looks wrong is fixed in the model (a missing cause), not by moving the thing. The ten hand-placed roadside landmarks (R-121) give way to simulated ones. Settlements keep their native look; the user's pictures say what the results should look like.
- **Vanilla trade as data:** the user, 2026-11-22: "by the way, in vanilla we do have people trading - we have caravans, villagers taking their produce to bound settlements - so theoretically there should be some good data for the simulation no?" Yes: each village's village_type (about 280, e.g. 49 wheat farms, 22 fishermen), its bound town or castle, production, caravan and villager rules, hearth and prosperity go into the model; a logged campaign may give road traffic as a measurement. land_growth.py read none of it on 2026-11-22.
- **Status:** building (window builds rm89lg, rm89c2, rm89c3; tours 20261121_203536, 20261122_013426, 20261122_025708; wood margins staged, not built). Main focus since 2026-11-22, the user: "lighting looks pretty good. i think lets focus on that organic world build i spoke about earlier to make the world actually filled with things to do and less empty". Next: mills, inns, shrines, gallows, boundary stones, deserted hamlets, hedges and barns from the run, and the point table R-125 reads. WHOLE WORLD: the user, 2026-11-22: "can you build everything according to the simulation - like build the whole world and then I will test it - i want the whole world fully built out". The simulation runs on the whole map and the whole world is built from it, then the user tests it; the Sargot window is only the proving ground. Replaces "Sargot first, then region by region". ORDER, the user 2026-11-22, "your way" to the relay's advice: all from the simulation, nothing by hand, but (1) the roads move first (the campaign's own parties walk the built roads), (2) one playable valley around Sargot in about two weeks with traffic, farms, mills, events and woods, (3) nature cut to the valley's woods and brooks, (4) the whole world last.
  2026-11-23: run 7 for the valley (S5, claude/s5-land-life-run7, VALLEY_PEOPLE.md): measured trips, a daily walk-to-work model (land_growth_labour.py), households floored at the houses each native scene shows; window 1 handed to faster-builds-2; offline only, frame cost of 898 farm pieces unmeasured (Alienware SCSubAgent leak stops frame rides).
- **Dense woods** (the user, 2026-11-23: "i want dense forest as long as we stay over 30 fps"): builder flag `--nature-woods` (`--nature-woods-target`, stems a hectare, 450), branch `claude/r-122-dense-forest`, design `tools/design/NATURE_WOODS.md`. Status: proven offline and in one window build (rm89nw1: R1 20261123_201455, frameab 20261123_205538, shots nw1_shots); the relay, 11-23: 450 into the 25 Nov combined valley build, 300 the fallback if the 26 Nov big test shows a slow frame in a stand.

### R-96 A non-AI tool in the game that makes voice lines as you play
- **Asked:** 2026-11-14: "Is there anyway to incorporate a tool WITHIN the game that creates voicelines as you play that is not AI".
- **Goal:** Lines that fit the moment without pre-recording every sentence.
- **Data from:** Relay's answer: rule-based speech synthesis (e.g. CMU Flite) sounds robotic beside our voices; runtime stitching of recorded parts is the non-AI way that sounds real.
- **Design:** Folded into R-94: the user then said "Ok extend voice to place names and news" (stitched place names, news slots, time words).
- **Done when:** As R-94.
- **Open questions:** none.
- **Owner:** ambient-talk.
- **Status:** merged into R-94 (the user, 2026-11-14).

### R-97 Seasons, weather and the day-night cycle
- **Asked:** 2026-10-11: "Our next move is to have a working seasons, weather and day night cycle" (found by the relay audit 2026-11-14; not registered before).
- **Goal:** Seasons change in the world, with weather and a day-night cycle.
- **Data from:** mem:atmosphere-weather-seasons, mem:seasons-runtime; season_path, the atmosphere director.
- **Design:** DAYNIGHT_SEASONS.md.
- **Done when:** Resting across a season change keeps grass and trees, and the season shows.
- **Open questions:** 2026-11-14 a82ab3ce sets season_path 2 -> 0 for 1.5.7 (the grass dropped after a season change because its engine patches ship off): seasons then don't change as you rest. **Decided by the user, 2026-11-14 ~23:00: "Seasons off"** -- 0.1.2 ships season_path=0 with a known-issues line; S5 fixes the grass and trees dropping out, then an on / off proof, and it goes back on in a weekly update.
- **Owner:** S5 / S2.
- **Status:** shipped in 0.1 (season_path=2); OFF in 0.1.2 by the user's word ("Seasons off", 2026-11-14); the fix is S5's, building.

### R-98 AI bumping into rocks and market stalls
- **Asked:** 2026-11-02: "NPCs... walking into stuff in the markets"; 2026-11-07: "AI often bumps into things like Rocks" (found by the relay audit 2026-11-14).
- **Goal:** People and soldiers walk round rocks, stalls and props.
- **Data from:** The navmesh obstacle fix on claude/hybrid-world-dev and claude/nav-obstacles-main (11-08, about 400-460 commits behind main).
- **Design:** see those branches; mem:navmesh-runtime-findings.
- **Done when:** An unforced run shows walkers and fighters going round rocks and stalls at Sargot.
- **Open questions:** Merging with the hybrid builder (mem:hybrid-main-test-first).
- **Owner:** hybrid lane.
- **Status:** building (built, unmerged).

### R-99 New jogging and sprinting animations, more natural and faster
- **Asked:** 2026-10-18: "Can we make new jogging, sprinting animations and make everything look more natural and faster?" (found by the relay audit 2026-11-14).
- **Goal:** The player and NPCs jog and sprint naturally.
- **Data from:** move_sprint (built, 0 since commit 7080c67c, 10-22); R-89's paces cover parties, not the player.
- **Design:** see move_sprint's comment; R-48 animations are parked.
- **Done when:** An on/off pair with move_sprint shows a natural sprint, and the user's eye approves.
- **Open questions:** Whether it waits for R-48 (our own jog and sprint clips: parked). The plan below does not wait: it ships the sprint on native's run clip.
- **Owner:** army-movement-build (2026-11-14), beside R-89's paces.
- **Fit with R-89's paces:** the paces are the party's (walk, quick march, all-out: `march_paces`); the sprint is the player's own body (`move_sprint`: Left Shift, 1.3 x his run, spends his wind) and his men's in a fight (`move_sprint_ai`: fleeing, charging, closing on shooters). They do not overlap: a marching man of the player's is held to the party's pace by a speed limit, which a sprint cannot pass; the player himself moves as he likes at any pace. No code change was needed to fit them.
- **Plan to ship on:** `move_sprint=1` and `move_sprint_ai=1` in the profile for the next release, gated as CLAUDE.md 2 says: the combined run `play:movement,marchgait` with both set loads and shows no crash or error, and the README gets the off line `move_sprint=0`. `move_anim_rate`, `move_anims`, `move_transitions` and `move_lean` stay as they are (they need R-48's clips).
- **Status:** building (built 10-22, off; the combined run is queued behind the release and water runs; not yet run on 1.5.7).

### R-100 Carry some boats over land, like Viking ships
- **Asked:** 2026-10-14: "a way to have certain boats carryable over land like viking ships" (found by the relay audit 2026-11-14).
- **Goal:** Portage of small ships over land.
- **Data from:** portage=1 (shipped in 0.1); 1.5.7: Ctrl+G at sea crashes (runs 20261114_201811, _195159); fix claude/fix-portage-hud (naval_player_ship_guard).
- **Design:** Gameplay/Naval/Portage.cs, ShoreLaunch.cs.
- **Done when:** The guard's unforced run on 1.5.7 passes; portage back on.
- **Open questions:** none.
- **Owner:** port-157.
- **Status:** shipped in 0.1; back on for 1.5.7 with naval_player_ship_guard (on main 976b150b; runs 20261114_211038, 20261114_222022). Haulers: 7 of 12 came ashore at level 1; `portage_haulers_ashore=2` brings 12 of 12 to the hull (run 20261115_085926), on `claude/portage-haulers-fan`, pushed, not merged.

### R-101 The quests screen as a medieval scroll
- **Asked:** 2026-10-14: "the quests screen should be much more like a medieval scroll" (found by the relay audit 2026-11-14).
- **Goal:** A scroll-styled quest screen.
- **Data from:** quest_style=scroll (shipped).
- **Design:** in code.
- **Done when:** Shipped.
- **Open questions:** none.
- **Owner:** n/a.
- **Status:** shipped.

### R-95 A medieval-looking compass
- **Asked:** 2026-11-14: "Can we also add a medieval looking compass".
- **Goal:** A compass in the HUD (or as an item) in a medieval style that fits Bannerlord's UI.
- **Data from:** WISHLIST_WORLD.md "3d (map and compass)" and D12 (getting lost at night); Scouts.cs / Signposts.cs 8-point bearings; R-8 traveller's map; R-92 line of sight.
- **Design:** `tools/design/COMPASS.md` (things-todo-wild, branch claude/r-95-compass): a slim parchment bearing strip at the top centre, sky-and-stars bearing for everyone, a rare needle item as the steady grade, D12 as a wander that never moves the player; switches `compass_hud`, `compass_unsure`, `compass_marks`, `compass_item`, all 0.
- **Done when:** In an unforced run the compass shows true bearings while riding, matches the style sheet the user approved, and a frame pair shows no cost.
- **Open questions:** The user's seven decisions in the doc's section 9 (form; who has it; what it shows; how far weather degrades it; the item and its price; art; the strip's place beside the status strip). The compass reached Europe c. 1190, dates still to be re-sourced.
- **Owner:** things-todo-wild.
- **Status:** proven in part (2026-11-15): play:compass PASS in run 20261115_092233 (O1 omnibus, integration 10487d01): the strip is drawn, follows the camera, marks the sun at the sky's bearing and wavers within its amplitude (capped on a road). compass_hud and compass_unsure ON in the profile and code; compass_marks (scout pips, signpost ticks) and compass_item (the needle) are built or not built, unproven, and stay 0. Still to look at by a human: the colours and position of the strip in a real play, and a frame pair.

### R-94 Ambient talk: NPCs talking out loud as you walk, like KCD2
- **Asked:** 2026-11-14: "Also start another session - I want there to be much more ambience / So NPCs actually talking out loud while you walk around, a bit like Kcd2".
- **Goal:** Overheard conversations, barks, hawkers, guards, tavern talk, workers and travellers, voiced, reacting to the simulation (famine, war, battles, the player's fame or crimes, weather, hour).
- **Data from:** The voice system (R-34: pre-generated VoxCPM2 voices with lip sync; voice-ingame lane); Alive systems (RoadsideTalk, Crier, Tales, BeggarTalk, TavernLife, TownLife, DistrictCrowd, Witnesses); ALIVE_WORLD.md, MEDIEVAL_ROADMAP.md.
- **Design:** `tools/design/AMBIENT_TALK.md` (2026-11-14; nine numbered decisions in its section 7).
- **Done when:** In an unforced run in Sargot, a market conversation set and passing barks play at the right distance and frequency with lip sync, a frame pair shows no cost, and the user's ears approve against a checklist.
- **Decisions:** 2026-11-14, the user (relayed): "Recommended for all - I want it ti be realistic and similar to KCD2": all nine of AMBIENT_TALK.md section 7 as recommended (subtitles within 12 m, only voiced lines, reuse the cast and add crowd voices later, 3D sound, facing and lip sync without gestures, no names spoken, hostile words for criminals, the section 5 frequency with a rate knob, culture order with the voice lane). Then: "I want us to build everything we can that doesn't need a test in game": all seven cultures' lines and the rules' tests now, voicing at night one culture per slot. 2026-11-14: "I want the voicelines to be audible and use the rhubarb capabilities" (Rhubarb lip sync on every clip and speaker; -14 LUFS; 3D full to 8 m). 2026-11-14: "Ok extend voice to place names and news" (frames with slots filled live from the knowledge layer, every settlement and kingdom name recorded, time words; no people's names; AMBIENT_TALK.md section 4b). 2026-11-14, decision 12: "I think lord names should be used where realistic. Like if it's the lord of the town you're in then they should know it's their lord that was killed right?" (a lord's name only where the town would know it: its own lord's clan, the realm's ruler, a fief within a day's ride, a famous clan of the realm; else "a lord of {kingdom}"; 7,210 name clips, about 4 h of GPU for all seven cultures).
- **Open questions:** AMBIENT_TALK.md decisions 10-11: how a frame's parts are joined (back to back now, or a live crossfade that needs a Vorbis decoder download or PCM parts); regions and rivers (the game names none). No LLM (R-26): lines written ahead and voiced offline.
- **Owner:** ambient-talk (local_0c0b8319-4a9d-477c-8ff4-7ccb537fe15e).
- **Status:** building (2026-11-14): the Sargot slice, all seven cultures' tables (343-405 lines each with their news frames) and the names table are written; one queue slot waits (tests, compile, the slice's 309 clips with four join auditions, then the proof run). Not compiled or run yet. 2026-12-01 (D107, 0.2 floor item 3): overheard talk plays with ambient_talk=1 (vc13 runs 20261130_223601, 230642: voiced lines with lip sync, unforced), but in a settlement only people standing still could speak, so Sargot's streets stayed quiet; ambient_talk_passing (0) lets a walker who faces you remark in passing (claude/r-94-d107-speaks; play:things_passing / things_passing_off; not yet run).
  2026-11-24, the relay's brief for the user's valley ("keep developing and testing until the mod is absolutely brilliant ... full medieval RPG and simulator"; VALLEY_RPG_PLAN.md, the "no silence" pillar): audited the valley's sound and talk offline (`tools/design/VALLEY_SOUND_TALK.md`) and built, at 0, on `claude/r-94-valley` (valley-combined-1125 + R-94): `place_sounds` / `place_sounds_flocks` (the land places' own native sounds: mills, inns, farms, bees, deserted holdings), valley talk (gangs talk while they work; `field vines pasture mill inn` and season tags; `anywhere` for neutral talk: 172 -> 305 of Vlandia's 460 lines can be said outside a town; 97 new `valley_` lines). The first valley voicing is 1,427 clips, about 105 min of GPU. Not compiled, not run.
- **Status:** asked.
- **Town idles (2026-11-29, the relay; Persistent Bannerlord's idles, with their permission):** idle townsfolk, guards,
  beggars and tavern-goers stand, talk, joke, sit on the ground, cheer and dance by place and hour. Native clips only; 32 of
  their 107 actions need their animations*.tpac and are parked with new clips. Switch `town_idles` (0). `tools/design/TOWN_IDLES.md`.
  On `claude/r-94-town-idles`. Run 20261130_071909 failed (6 of 7 cut: native's walking took them off). Fixed in 60ae9a1f
  (IdleHold, ground on paving, joining a talk); the next batch's `play:town_idles` decides.
- **Action sounds (D108, 2026-11-30, vc13 triage):** the ambush's shout, the brawl's crowd and keeper, a body's rustle, the
  notice board's page and chime. Native events only. Switch `action_sounds` (0). `tools/design/ACTION_SOUNDS.md`. Proof:
  `play:ambushes`, `play:brawl`, `play:looting` and `play:jobs` with `set:action_sounds=1`.

### R-93 Stream the world by region (future)
- **Asked:** 2026-11-14: "Is there any way to get round the memory limit? Like can we optimise our streaming strategy?", then on the relay's options: "I think let's keep the stream the world by region as a future thing to explore".
- **Goal:** Hold only the ground, navmesh, far forests and far shells near the player in memory instead of the whole map (today ~10 GB loaded once at start-up), so a bigger map (R-25, 2x) fits in 32 GB.
- **Data from:** S2's MEM_16GB_STUDY.md (11-14, shared notes s2_region1): the game ~5-6 GB fixed, the world scene at load ~10 GB (navmesh +1.5 GB), prewarm +1.7 GB, light +0.9 GB; the census tool on claude/s2-mem-census (not run).
- **Design:** none yet. Hard part: the baked navmesh is static in the engine (mem:navmesh-runtime-findings, mem:runtime-navmesh-prefabs).
- **Done when:** to be defined when picked up.
- **Open questions:** whether the census shows enlarged engine pools as a cheap part of the 10 GB; navmesh streaming RE.
- **Owner:** none (parked).
- **Status:** parked: "keep the stream the world by region as a future thing to explore" (the user, 2026-11-14).

### R-92 Realistic line of sight mode
- **Asked:** 2026-11-14: "I want a realistic line of sight mode" (after asking "How does line of sight work in our game?").
- **Goal:** A mode where what you and every party know comes from what could really be seen: hills, forests, walls, night and weather hide parties, camps and hideouts; scouts on high ground see further; what you saw earlier fades to last-known.
- **Data from:** Today's spotting model `Gameplay/Ambush/Detection.cs` (distance, light, ray-cast line of sight, posture, group size, Scouting; used by ambushes, siege infiltration, witnesses); native `MapVisibilityModel` / `MobileParty.SeeingRange` (a plain radius, no terrain); `Gameplay/Knowledge/KnowledgeBehavior.cs`; our scouts (a fixed 450 m with no line of sight, per WISHLIST_SOCIETY_WAR.md); the world builder's height cells and forest masks; WISHLIST_SOCIETY_WAR.md section on a heightfield line-of-sight detection model (about 3 days).
- **Design:** `tools/design/LINE_OF_SIGHT.md` (2026-11-14). The idea: one sight rule for everyone, run over a builder raster with 50 m cells (heights, tree density, walls; about 13 MB); native's spotting range is the cap, and hills, forest, walls, night and weather take away; height adds up to +50 %; dust, smoke and fires show over low cover; hearing works without sight; last-known marks fade. Switches `line_of_sight`, `line_of_sight_ai`, `line_of_sight_native`, `line_of_sight_crest`, all 0. Checked in code: our scouts see a fixed 450 m (`Scouts.SightRange`) with no line of sight, and native AI's threat search (`GetBestInitiativeBehavior`) uses a plain radius, not even the spotting range.
- **Done when:** In an unforced run with the mode on, a party behind a hill or in a forest is not shown until it comes into view, a scout on a crest sees it first, night shortens sight, and a frame pair shows no cost; xUnit tests for the sight rules.
- **Decisions:** 2026-11-14, the user: "Recommended for all" (put to them by the relay with D1 as (a)). D1 (a): only our own displays hide what is out of sight; native's "visible" flag is untouched. D2 (b): AI parties act only on parties they see or hear. D3 (a): no change in battles. D4 (a): the builder's sight map, shared with R-89's going raster (one world build). D5 (a): far parties as a map mark and a quiet line. D6 (a): native's spotting range is the cap. D7 (a): a battle_settings line, off until proven, then the user's yes. D8 (a): scouts ride to the best crest near their place. "The party list": no on-screen party list was found in our mission; the doc reads it as the map marks, warnings, scout reports and H answers.
- **Open questions:** build-time only: the world build for the sight map (with R-89 and the coordinator); the native hooks against 1.5.7.
- **Owner:** fieldcraft (design and build).
- **Status:** proven and shipped ON on the branch (2026-11-16, `claude/r-92-line-of-sight`): `line_of_sight` and `line_of_sight_crest` default 1 after `play:sight` PASS (run 20261116_035035) and the R1 frame pair (ON 20261116_061840, OFF 20261116_074021: mean 20.3 / 20.5 ms, p99 43.8 / 42.0). `line_of_sight_ai` stays 0 (no game run). For players it needs `sight_<world>.bin` in the world folder (builder stage `--sight-raster`). Terrain hiding and scouts-first not yet seen in a game. 2026-11-16: merged ON to main 44463fba: line_of_sight=1, line_of_sight_crest=1 (sight PASS in O4 20261116_035035; frame pair 20261116_061840 / _074021 within the ride's spread); line_of_sight_ai stays 0. Players need sight_<world>.bin in the world data (the release build writes it).

### R-91 Visible hardship: famine, drought, plague, unrest
- **Asked:** 2026-11-14: "If there is a plague or drought or famine I want to be able to see it / NPCs rioting, having to be restrained by guards, begging etc"
- **Goal:** Hardship in a settlement is visible in the world: beggars, bare stalls, grain queues, dry fields, the sick, burial carts, angry crowds, guards restraining and arresting rioters.
- **Data from:** Native Settlement.IsStarving, food stocks, loyalty, security and rebellion; ALIVE_WORLD.md 8.3 shortage signs; MEDIEVAL_ROADMAP.md harvest and sickness dynamics (drought and plague need new simulation); native animations (sp_npc_beggar_* and others).
- **Design:** tools/design/VISIBLE_HARDSHIP.md (to come, things-todo-town).
- **Done when:** In an unforced run, a starving town shows its signs, and a riot forms and is put down by guards, with pictures of real places.
- **Open questions:** Plague and drought state sources; how violent riots get; per-frame cost of crowds.
- **Owner:** things-todo-town (with npc-audit for crowds).
- **Status:** asked.

### R-89 Armies move realistically across the terrain
- **Asked:** 2026-11-14: "I also want to make sure that armies move realistically - can you make a session to research how armies and parties would move across the terrain". Extends R-30.
- **Goal:** Speed by ground, slope and season; roads first, bridges and passes as chokepoints; each kind of party moves as it did.
- **Data from:** History (sources in the doc); native 1.5.7 speed model; the world builder's heights, ground roles and campaign faces (a new going raster).
- **Design:** `tools/design/ARMY_MOVEMENT_TERRAIN.md` (switches `march_going`, `march_route_going`, `march_crossings`, `march_crossings_sim`, `march_lurk`, `march_day`, `march_forced`, `march_caravan_stages`, `march_order_threat`, `march_scouts_ai`, `march_broad_front`, all 0). 2026-11-14, the user added: "Also what formations they moved in, whether they put scouts ahead etc" (section 2.7, 4.8).
- **Done when:** The builder census and xUnit tests pass; one packed run `play:going` (going factors, road share, a bridge halt, a lurk point, frame pair); the ARMY_MOVEMENT soak.
- **Decisions:** 2026-11-14, the user: "Yes to all decisions, except d3 I want resting if realistic and d4 I do want fords". D1, D2, D5-D9 as recommended (terrain slows war; raiders move at night; desert caravans by night in summer; ships sail on at night on open sea; road slack 1.03; fighting march x0.8; AI scouts count off screen after the gate). D3: midday halts and rest days as the sources show (doc 4.10). D4: fords on the campaign, with floods and a save fix (doc 4.11).
- **Later steers:** 2026-11-14, the user: "I'm struggling with this - when I see parties on the map it does look like they're marching slowly" (doc 4.12: the visible gait set by kind, foot 1.3 m/s, horses 1.7, carts 1.0; size, camp, halts, rest, crossings and terrain take the time; switch `march_gait`). The user confirmed: "I mean watching parties walk in the world" (doc 4.12, the world part: men always walk at a real gait, and a slow host walks and halts like a real column; switch `march_gait_world`, can ship before the campaign part). Same day: "there should be different paces of March - walking, jogging, and really sprinting when you desperately need to catch someone, escape someone, or move urgently" (doc 4.13: walk, quick march, all-out; tiredness, stragglers, lame horses; AI choice; the player's key; switch `march_paces`).
- **Decisions, later:** 2026-11-14, the user on D10 and D11: "Yes to both". D10 (d): real walking speeds separated from the day's distance (world part first, then campaign part), war at about 45-50 % of native's pace. D11 (a): walk, quick march and all-out for everyone, AI included.
- **Open questions:** build-time only: the fords' engine RE (retyping navmesh faces in memory); a marsh mask from S5.
- **Owner:** r-89 research lane (design); the r-89 build lane (branch `claude/r-89-army-movement-build-dd2137`).
- **Status:** building (2026-11-14). The first stage, the world part first as the user asked: `march_gait_world` (the walk you see: men at a real gait, a slow host walks and halts, the 50 m leash, the accordion) and `march_paces` (walk, quick march, all-out for everyone, tiredness, stragglers, lame horses, exhaustion, the player's key N) are built behind their switches, both 0; rules in `MarchRules.cs` with xUnit `MarchRulesTests`; test word `play:marchgait`. What differs from the design is in the doc's 4.14. Not yet proven: the offline tests, the compile and the game runs are queued. Second stage, the same day, on the user's "I want us to build everything we can that doesn't need a test in game" (11-14): every rule of the design is code with xUnit tests (`MarchGoing`, `GoingRaster`, `MarchDay`, `MarchCrossings`, `MarchOrder`); the builder's going raster and gate are written and passed on `cwe_naval_hyw`; `march_going`, `march_day`, `march_midday`, `march_rest_days`, `march_forced` and `march_gait` are wired behind switches at 0 (`MarchCampaign.cs`). Rules only so far: road choice on the going, crossings, lurk points, fords, caravan stages, the march order by danger, scouts off screen, the broad front. The doc's 4.15 has the list and what each leaves out. None of it has run in a game. Offline, 2026-11-14 22:25 (the coordinator's shared slot, commit 9e570388): compile 0 errors, harmonycheck and harmonycheck --saves exit 0, xUnit 129 passed. R-30 is merged into this request. The first combined run also checks that a host sent to the next town keeps to the road, with a picture (the user's road question). Later the same night: `march_route_going`, `march_crossings` and `march_crossings_sim` wired at 0. **Applied overnight under the user's 11-14 instruction** (the doc's 4.15 has the table): rock in the going raster is the campaign's Mountain faces plus steep cells; the snow bits stay empty while seasons are parked; scouts off screen (D9) is not wired, because the gate came back "no" (native's AI never reads the spotting range); the pace key is N. **Roads (given to this lane by the relay, 11-14 night; the user: "Do we have a proper realistic road and path system and does the ai use them?"):** as shipped about 1 AI trip in 8 took the road (run 20261114_234110); the causes and the fix are in the doc's 4.16 (`march_route_going` as the realistic road choice at slack 1.5 / 2.0, revising D7; `roads_ai_detour`), both 0 until run 2 or 3 proves them, then on. 2026-11-16: merged to main a32afe01 (squash of 8687752e): march_route_going=1, roads_ai_detour=1 (frame pair 20261116_025843 / _044705, no cost; road routes 16 % -> 69 %); other R-89 keys at 0 until their proofs.

## Index

| ID | Title | Status | Owner |
|---|---|---|---|
| R-1 | Faithful native settlements stitched into one world | shipped | world builder lanes (S1, then S5 and hybrid). |
| R-2 | The whole War Sails map playable on 32 GB | shipped | world lanes, S2 (frames). |
| R-3 | Seamless big battles | shipped | G3. |
| R-4 | Full campaign gameplay, physical-first, real-time | building | coordinator; phase lanes. |
| R-5 | No loading screens, no visible teleports | building | hybrid / interiors lane, S5. |
| R-6 | Interiors closed, then stitched | building | S5, hybrid. |
| R-7 | The sun moves realistically | shipped | S2 / sky lane. |
| R-8 | A crude traveller's map, no player marker | building | things-todo-wild (with R-95). |
| R-9 | Hideouts as physical places | merged | things-todo-wild / G3. |
| R-10 | Siege layers and in-place sieges; wishlist research | building | sieges lane / G3. |
| R-11 | Naval: War Sails ships in the world | shipped | G3 (naval). |
| R-12 | Vanilla completeness: raids, tournaments, quests, character creation | merged | coordinator / phase lanes. |
| R-13 | Water working properly: rivers and seas in the right places | building | S5. |
| R-14 | "Keep building until the entire project is complete" (goal, 2026-10-17) | dropped | coordinator. |
| R-15 | Wishlist blocks (society, world, knowledge) | merged | things-todo lanes. |
| R-16 | New assets of our own | building | assets-hunt, G3 (editor import), S5. |
| R-17 | Executions shown; permanent injuries | shipped | E1 lane / combat lane. |
| R-18 | Analog 360-degree melee strikes | parked | combat lane (idle). |
| R-19 | Bigger map | parked | world lanes. |
| R-20 | Narrower, deeper rivers; bridges and fords matter | merged | S5. |
| R-21 | Priority now; villagers at work; World Architecture v2 | shipped | world + performance lanes. |
| R-22 | True fidelity: the visual quality of real Bannerlord | building | S2 (look), look-qa (photo tour). |
| R-23 | Vision agreed; 60 fps at max settings | merged | coordinator. |
| R-24 | KCD2-style countryside | building | S5 (countryside), things-todo lanes. |
| R-25 | Cities realistic to Europe in 1200; map 2x | designed | performance + world lanes. |
| R-26 | No LLM features | dropped | n/a. |
| R-27 | World first, then the wishlist, methodically | merged | coordinator. |
| R-28 | The open-world goal: fully open, vanilla visuals, things to do, realistic AI | building | coordinator. |
| R-29 | Realistic hunger and thirst deaths | building | fieldcraft. |
| R-30 | Army movement: strictly realistic march | merged | army-movement-build (into R-89). |
| R-31 | Vanilla parity audit and freeze lifted | merged | coordinator, G3. |
| R-32 | River rules: sailable, narrow where battle maps are, realistic bridges | shipped | S5. |
| R-33 | Grass and far trees at native density, frames first | shipped | S5, S1. |
| R-34 | Voices: pre-generated synthetic voices with lip sync | shipped | voice lane. |
| R-35 | Lowborn left out | dropped | n/a. |
| R-36 | Turn everything on for the playtest | merged | coordinator. |
| R-37 | Feature freeze; polish Sargot to native quality | merged | S1/S5; later hybrid (R-42). |
| R-38 | Lighting: our own baker, then "Turn it on now" | shipped | S2. |
| R-40 | Occlusion culling stays | shipped | S2, coordinator. |
| R-41 | Region one: finish Sargot's 3 km core | shipped | region-one-sargot lane. |
| R-42 | Native and hybrid world: native cores, our own outskirts | shipped | hybrid lane. |
| R-43 | Own sky: living, like KCD2 | shipped | hybrid / sky lane. |
| R-44 | Faster settlement loading and max thread work | proven | S2. |
| R-45 | Realism and fun: start circumstances, no faster time | building | things-todo-town. |
| R-46 | Fewer functions lost for fps; steady 30 fps; frames and looks focus | building | S2, G3. |
| R-47 | G-mode and machine power | shipped | user (switch), relay. |
| R-48 | Animations: yes to everything, then parked | parked | animations-explore (idle). |
| R-49 | Region-one behaviour pairs parked for frames and looks | parked | coordinator. |
| R-50 | One Water Field: water wherever we want, War Sails look on all water | building | S5 (water-rivers). |
| R-51 | Village sea floor stays out | proven | S5. |
| R-52 | No floating rocks at Sargot's gate | shipped | S5. |
| R-53 | Release prep 0.1: decisions of the night of 11-10 | merged | coordinator. |
| R-54 | The 0.1 alpha release | shipped | coordinator. |
| R-55 | Post-release mandate: six focus areas, Fable 5.2 freely | building | relay / coordinator. |
| R-56 | Audit for weird NPC behaviour | building | npc-audit. |
| R-58 | Things to do: fieldcraft (army supplies, tracking) | building | fieldcraft. |
| R-59 | Looting bodies and terrain ambushes | building | things-todo-wild. |
| R-61 | Exact native water look inside the engine's own pass | building | S5. |
| R-62 | Medieval research and the emergent-story idea | designed | medieval-research. |
| R-63 | CLAUDE.md: how we work | merged | relay / coordinator. |
| R-64 | Pause everything, then resume with the 1.5.7 port first | building | port-157. |
| R-65 | World density parked | parked | n/a. |
| R-66 | 16 GB RAM profile | dropped | S2. |
| R-67 | Hotfix 0.1.1 folded into 1.5.7 | merged | coordinator (main 976b150b, 11-15). |
| R-68 | Sargot first start fast (shader cache) | proven | S2. |
| R-69 | Things to do at places (wishlist by place) | building | things-todo-wild, things-todo-town. |
| R-70 | Taverns, festivals, hunting in every town | building | things-todo lanes. |
| R-71 | No stutters and freezes | building | S2. |
| R-72 | More in the wilderness (camps, forts, inns) | parked | unassigned. |
| R-73 | Roads on the roadmap | shipped | S5, things-todo. |
| R-74 | Mod compatibility deferred | parked | n/a. |
| R-75 | Short test runs and lean testing | shipped | coordinator. |
| R-76 | Build everything without testing (10-24), superseded | dropped | coordinator. |
| R-77 | Playtest snapshots from the phone | shipped | relay. |
| R-78 | Sessions reachable from the phone | shipped | relay. |
| R-79 | AI parties and life events (11-04 play) | merged | G3. |
| R-81 | Free-play shortcut: "Play Sargot (all on)" | shipped | coordinator. |
| R-82 | Boats in river pictures; naval water checks | merged | S5 / G3. |
| R-83 | Ground plates and flicker | merged | S1. |
| R-84 | Disk and cleanup approvals | merged | relay. |
| R-85 | Request register (this file) and models per session | building | relay. |
| R-87 | Port to Bannerlord 1.5.6 then 1.5.7 | shipped | port-157 (0.1.1 uploaded 11-14). |
| R-88 | Roadside inns and taverns | building | things-todo-wild. |
| R-89 | Armies move realistically across the terrain | building | army-movement-build. |
| R-90 | Offline unit tests (xUnit) | proven | unit-tests. |
| R-91 | Visible hardship: famine, drought, plague, unrest | building | things-todo-town. |
| R-92 | Realistic line of sight mode | proven | fieldcraft; shipped on in the branch 11-16, line_of_sight_ai 0. |
| R-93 | Stream the world by region (future) | parked | none. |
| R-94 | Ambient talk: NPCs talking out loud, like KCD2 | building | ambient-talk. |
| R-95 | A medieval-looking compass | merged | things-todo-wild (compass_hud=1, main 4709872e; run 20261115_092233). |
| R-96 | A non-AI in-game voice-line tool | merged | ambient-talk (into R-94). |
| R-97 | Seasons, weather and the day-night cycle | building | S5 / S2 (season change OFF in 0.1.2 by the user's word; fix, proof, back on in a weekly update). |
| R-98 | AI bumping into rocks and market stalls | building | hybrid lane (fix on main since 4cecc490; proof run queued). |
| R-99 | Jogging and sprinting animations | building | army-movement-build (built, off; ships on after the combined run). |
| R-100 | Carry some boats over land (portage) | merged | port-157 (1.5.7 crash fixed by naval_player_ship_guard, on main 976b150b with portage=1). |
| R-101 | The quests screen as a medieval scroll | shipped | n/a. |
| R-102 | Clan and kingdom colours on soldiers and parties | asked | G3. |
| R-103 | Roads that look like real old roads, by kind | asked | S5. |
| R-104 | Season- and climate-appropriate fruit and veg in the fields | asked | S5. |
| R-105 | Native Advanced Start options in sandbox, in the open world | asked | things-todo-town. |
| R-106 | The open world in both Campaign (story mode) and Sandbox | asked | things-todo-town. |
| R-107 | Realistic animals (wishlist) | parked | g3-wildlife-hunting (when started). |
| R-108 | First-person helm; captaining without the helm (player request) | (a) proven (play:helmfp 20261116_073028, 20261121_152347; ON on claude/r-108-helm-fp, frame pair owed; ballista unproven), (b) asked | faster-builds-2 (a), port-157 (b). |
| R-109 | Healing like KCD2 (wishlist) | parked | fieldcraft (when started). |
| R-110 | Player homes and estates (last on the list) | parked | things-todo-town (when started). |
| R-111 | The AI makes camps, temporary forts and its own homesteads | asked | army-movement-build, things-todo-town. |
| R-112 | Enlist in a lord's army and rise through the ranks | building | fieldcraft, army-movement-build. |
| R-113 | KCD2-level immersion, proven first in the Sargot region | asked | look-qa (checklist), pillar lanes. |
| R-114 | Sleep and fatigue, dirt, clothing | asked | things-todo-wild. |
| R-115 | Hand crafts: smithing, alchemy, cooking | asked | things-todo-town. |
| R-116 | Ambient sound by place and weather | asked | voice-ingame. |
| R-117 | The no-menu rule audit | asked | npc-audit. |
| R-118 | Replace 34 screens with physical actions | designed | per row (NO_MENU_AUDIT.md). |
| R-119 | Castles with a proper population | asked | npc-audit. |
| R-120 | Release 0.1.2: everything built since 0.1.1 | asked | coordinator-2. |
| R-121 | Vision: Calradia is lived in (Sargot slice, feature freeze) | designed | relay, coordinator-3, pillar lanes. |
| R-122 | The land grows organically (settlement-history simulation) | asked | S5. |
| R-129 | No visible pop-in: nothing appears or goes where the player can see it | building | look-qa lane; source owners in DEFECTS.md D069-D077. |
| R-135 | Interiors fit: the previewer judges the rooms, then opens the shut ones | building | R-132 integrator lane (local_9b0b4fe4) |
| R-136 | Soldiers you can see building the siege (animations, timber, barricades) | building | siege works lane (R-136 session). |
| R-137 | Tree felling and the chopping block | building | things-todo-wild. |
| R-138 | Far more variety, so the world never looks samey | building | asset lane (assets-hunt). |
| R-132 | The inspector checks the asset kits and the world before a build | building | R-132 integrator lane (r132-kits-finish). |
| R-140 | The inspector checks people: their places, paths and timetable | building | R-140 lane (r140-ai-preview). |
| R-146 | Living sieges: started in the world, no menus but dialogue (+ no battle summary, 12-02) | building | siege-works. |

Count: 107 rows in this table. asked 7, building 32, designed 3, dropped 5, merged 20, parked 11, proven 4, shipped 25 (table statuses, recounted 2026-11-16; some entries above are newer).

### R-123 People and garrisons scale with the vanilla population measures
- **Asked:** 2026-11-22: "Re: garrison and number of people in villages, towns and castles it should scale with the vanilla population measures and the actual size of the garrison".
- **Goal:** the men on a castle's or town's walls are a share of its real garrison and militia (a 300-man garrison looks like one, a drained one looks drained, and losses in a siege or a sortie show); the people in a village follow its hearths, in a town its prosperity. Two places of different size look different, and one place changes as the campaign changes it.
- **Data from:** native Village.Hearth, Town.Prosperity, Town.GarrisonParty and Militia, MemberRoster (healthy / wounded); our crowd code (Townsfolk, SettlementPeople, WorkLife, Districts, CastleWatch on claude/r-119-slice-people).
- **Design:** to write (tools/design/SARGOT_PEOPLE.md). Replaces "130 by day / 20 at night" (2026-11-22, the same day) as the target: that figure stays only as the frame-cost figure it was measured against. Today: CastleWatch fills 16 posts of Usanc's 99-man garrison whatever its size (run 20261122_141948), and WorkLife clamps hearth and prosperity to 0.5-1 of a fixed number.
- **Done when:** offline tests show the numbers for a small, a middling and a large settlement and a drained garrison; an on/off pair inside the frame budget; a picture of two castles with different garrisons; the user's playtest.
- **Open questions:** the share of a garrison shown outside (the rest in barracks or off watch); what happens when the frame budget cannot carry the real number (a stated cap, never silently less).
- **Owner:** things-todo-town (with R-119).
- **Status:** parked (plan only, SARGOT_PEOPLE.md section 13); castles by the user's words above, villages and towns wait for the people work to restart. The user, 2026-11-22: "lets move on from the children and castle stuff now - move on".

### R-124 Two player-seen bugs: adults called children, ships appearing in front of you
- **Asked:** 2026-11-22: "There are adults running round labelled as "children"" / "In the ocean sometimes boats/naval parties will randomly just spawn in in front of you".
- **Goal:** a child looks like a child everywhere; no ship or party appears or vanishes in the player's view.
- **Data from:** Gameplay/Alive/AliveSpots.cs Spawn (the child template and monster, no Age set on the AgentBuildData: the likely cause, not proven); Gameplay/Naval/NavalPartyMirror.cs (LiveRadius 1200 m, MaxLive 8, no out-of-view rule when a ship is first shown: read in the code, not reproduced).
- **Design:** each fix behind a switch with an offline rule test and a check that would have caught it.
- **Done when:** a run counts children by agent scale / age in a town and a village with none adult-sized; a sail of several minutes logs every ship's first-shown distance and whether it was in view (none in view inside the fog distance); pictures; the user's playtest.
- **Open questions:** the user's game version for both.
- **Owner:** things-todo-town (children), army-movement-build (ships).
- **Status:** children: parked by the user, NOT fixed. The user, 2026-11-22: "lets move on from the children and castle stuff now - move on". Lead: Mission.SpawnAgent builds a child as 27 in battle, duel, stealth and tournament modes, not proven. Ships: building (army-movement-build, claude/r-124-ships-in-view).

### R-125 The grown land is filled with things to do
- **Asked:** 2026-11-22: "lighting looks pretty good. i think lets focus on that organic world build i spoke about earlier to make the world actually filled with things to do and less empty".
- **Goal:** every place the land-growth run makes (farm, hamlet, deserted hamlet, mill, inn, shrine, gallows, boundary stone, ford, crossroads, holloway, pasture, wood) offers something to do within a minute of arriving, in the world and without a menu, and half of them point to another place. On the R1 ride something interesting every 60-90 s.
- **Data from:** R-122's run and its point table (S5); the activity systems we have (THINGS_TO_DO_STATUS.md), most of them rarely met on a ride; the user's research (countryside_research_1115) and KCD2 references.
- **Design:** tools/design/LIVING_LAND.md (things-todo-wild), LAND_GROWTH_SIM.md (S5).
- **Done when:** a ride counts something met every 60-90 s on the R1 line inside Sargot's 3 km with no two of a kind in a row; frames hold; the user's playtest.
- **Open questions:** frames and memory of the new places; which parked switches go on; when to scale past Sargot's window.
- **Owner:** things-todo-wild (what happens), S5 (the land and the places), faster-builds-2 (integration).
- **Status:** building (2026-11-23: valley events proven unforced in things_land 20261123_020632 PASS; ambushes spring from native encounters, ambush_lurks_patrol pair 20261123_022522/_023004/_023444, whole-map robberies not raised; land_meetings, land_finds_from_state, ambush_lurks, ambush_lurks_patrol go into the valley build's profile; road table things_to_do/ROAD_TABLE.md and S5's ride_table_window1.md: R1 summer longest gap ~124 s offline, bar 60-90 s not yet met; predicting planner left at 0). Scope: the whole world, not Sargot alone (the user, 2026-11-22, same words). ORDER, the user 2026-11-22, "your way" to the relay's advice: all from the simulation, nothing by hand, but (1) the roads move first (the campaign's own parties walk the built roads), (2) one playable valley around Sargot in about two weeks with traffic, farms, mills, events and woods, (3) nature cut to the valley's woods and brooks, (4) the whole world last.
- **Scope and order:** Scope: the whole world, not Sargot alone (the user, 2026-11-22, same words). ORDER, the user 2026-11-22, "your way" to the relay's advice: all from the simulation, nothing by hand, but (1) the roads move first (the campaign's own parties walk the built roads), (2) one playable valley around Sargot in about two weeks with traffic, farms, mills, events and woods, (3) nature cut to the valley's woods and brooks, (4) the whole world last. Design `tools/design/LIVING_LAND.md`, branch claude/r-125-living-land. Compiles clean at 558d62de (710 of 710 tests); no run yet. Now: the valley's first three states (lonely stretch, cross, wayside house with custom) from S5's run.

### R-126 Quests the world makes around you, no two playthroughs the same
- **Asked:** 2026-11-24 evening: "And our quest system? I want something revolutionary - a world that creates quests around you dynamically with no two playthroughs the same" / "How much would it take to make it work with Ai influence".
- **Goal:** every quest is born from something that really happened in this campaign's simulation (a robbery on the road, a starving town, a death, a claim, a deserted hamlet's cause), given by a real person who was touched by it, pointing at a real place, and ending when the world settles it whether or not the player helps. Variety comes from the campaign, not from a list.
- **Data from:** the world story's arising quests (WORLD_STORY.md section 5); the living land's leads, finds and events (LIVING_LAND.md, R-125); the knowledge layer (WISHLIST_SOCIETY_WAR.md, KnowledgeQuery); native issues and notables; R-62's ledgers.
- **Design:** `tools/design/QUESTS_FROM_THE_WORLD.md` (medieval-research, 2026-11-24): quests built from parts (cause, giver who knows, want, obstacle, two or three ways with native consequences, what the world does if nobody comes), a pure combiner with xUnit tests, a per-campaign salt (`Campaign.UniqueGameId`), the ArisingQuest shell with two doors (a notable's native issue; a person at a place through the tale engine). Census (`tools/design/world_quests/census.py`): within 8 km of Sargot about 20 campaign causes a week and 5.7 in two hours of play, two such windows sharing 3 %; six fresh campaigns offered the same jobs (muster 6 of 6, letter 5 of 6).
- **Done when:** in two fresh campaigns on the valley, the first two hours give different quests from different causes, each traceable in the log to a real event; something offered within 10 min of play; no frame over 100 ms; the user's playtest.
- **Decision:** 2026-11-24 evening, the user: "Let's leave ai out for now". The AI Influence layer is parked (no download, no test); the knowledge/writing split stays so a later layer remains possible.
- **Open questions:** the relay places the lanes (proposed: medieval-research the combiner and director, things-todo-town the givers in town, things-todo-wild the land's causes and place quests).
- **Owner:** medieval-research (design); building per the design's section 5.
- **Status:** building: phase 1 built at 0 (2026-11-24; the per-campaign salt, the parts, the director and four shells; slot 2ee1f85f: build 0, 742 tests passed). Its vc6 arms (20261125_005648 / _014037) proved the salt but failed the bar: nothing in L1's 25 minutes, four far offers in 36 s in L2's rest. Phase 2 built at 0 (2026-11-25, medieval-research alone on the relay's call; design QUESTS_FROM_THE_WORLD.md 5b): causes true now near the player (bands in sight of a village or town, looted villages, robbed caravans' merchants, a band at one of S5's lonely stretches pencilled), the word reaching the player, pacing (minutes of play and campaign hours, near before far, two slots kept for near), "report it" to a notable. Switches world_quests_near / _pacing / _report, all 0. Replay of the two vc6 arms: phase 1 replayed gives exactly the game's offers; phase 2 offers at 5.8 min (L1) and 1.9 / 7.7 / 20.8 min (L2), all within 3 km. For vc7's combined valley test as two fresh-campaign arms. 2026-12-01 (R-126 lane, coordinator-3 / relay brief): the first offer's stall. vc13 R1 20261130_230642 had a 109 ms frame, 70 ms of it the session's first offer (later offers no long frame: first-call cost). world_quests_warm (0) compiles the offer's code a little a frame (the load hold's budget under the loading screen, 2 ms after) and holds the hour's offer until done; branch claude/r-126-first-offer-stall, offline tests QuestWarmRulesTests (2,338 passed). vc14 run 20261201_161229 named the split: WorldQuests.offer 60 ms of a 99 ms frame (.scan 7, .choose 4). Not yet in a run; the bar is the first .offer well under 20 ms.

### R-127 One lane dedicated to new assets (buildings, water, plants, animals, anything)
- **Asked:** 2026-11-24 evening: "Do our animals look good? Could we have a single lane dedicated purely to creating new assets in blender? Like buildings, water, plants, animals, assets, anything you can thing of basically?" Permission for Artem's assets, the user, 2026-11-24: "take everything from Artemis / He said we could".
- **Goal:** the Sargot slice's assets reach a paid-game bar beside native and the KCD2 refs; animals first (deer, boar, wolf, then fox, hare, birds), then vines (D063), meadow flowers, reeds and riverbanks.
- **Data from:** ArtemsHunts' animal assets (credited, copied into our own companion module, no dependency on Artem's mods); native TaleWorlds assets; photoscans or professional source models for organic assets.
- **Design:** Blender for fitting, retopology, LODs, rigging onto native skeletons, kitbashing native pieces and simple hard-surface pieces; organic assets from photoscans or professional source models (our metaball animals of 10-25 are not shippable). Each download batch needs the user's yes.
- **Done when:** each piece has an unforced run with pictures beside native and the refs, an on/off frame pair inside budget, and the user's look.
- **Pieces:** (1) Artem's deer, boar and wolf from an opt-in companion module, `wildlife_artem_animals` = 1, code on main bb4830b6 (look pair 20261124_225652 / _230009 ALL PASS; the companion stays out of a package unless `--with-companion`; health fix due in vc7). (2) Birds, claude/r-127-birds 9d082672, `sky_birds` 0. (3) Vines, claude/r-127-vines feabe4a3, `vine_leaf_matte` 0.
- **Open questions:** Artem's own words of permission on file and the user's go before the companion is published; a BLSE launch with Artem's own mods beside ours is untested (wishlist).
- **Owner:** assets-hunt.
- **Status:** building. 2026-11-28: the dedicated asset lane (user: "beautiful assets - buildings, items, flora, trees, rocks"); plan roadmap/ASSET_PLAN.md (shared notes). Asset 1, the meadow mix (`--meadow-mix`, off; tools/design/VALLEY_MEADOW_MIX.md), and asset 2, the wood-edge kit (`--wood-edge`, `--wood-edge-bushes`, off; tools/design/VALLEY_WOOD_EDGE.md), and asset 3, rock groups (`--tile-rock-rule`, off; tools/design/VALLEY_ROCK_GROUPS.md), and asset 4, the road kit (`--road-kit`, off: a verge fringe and native puddle meshes in the roads' hollows, no decals; tools/design/VALLEY_ROAD_KIT.md), and asset 5, the bank kit (`--bank-kit`, off: reed beds at inland water's edge; tools/design/VALLEY_BANK_KIT.md), and asset 6, hedged lanes (`--lane-hedges`, off: native shrubs along the land-growth run's lanes; tools/design/VALLEY_FIELD_EDGES.md), and asset 7, the farm yard (`--land-growth-farm-yard`, off: rick, woodpile, dung heap, cart and barrow in native pieces; tools/design/VALLEY_FARM_YARD.md), are built and proven offline on claude/r-127-meadow-mix; not yet in a world build.
- **Status:** building: phase 1 built at 0 (2026-11-24; the per-campaign salt, the parts, the director and four shells; slot 2ee1f85f: build 0, 742 tests passed). Its vc6 arms (20261125_005648 / _014037) proved the salt but failed the bar: nothing in L1's 25 minutes, four far offers in 36 s in L2's rest. Phase 2 built at 0 (2026-11-25, medieval-research alone on the relay's call; design QUESTS_FROM_THE_WORLD.md 5b): causes true now near the player (bands in sight of a village or town, looted villages, robbed caravans' merchants, a band at one of S5's lonely stretches pencilled), the word reaching the player, pacing (minutes of play and campaign hours, near before far, two slots kept for near), "report it" to a notable. Switches world_quests_near / _pacing / _report, all 0. Replay of the two vc6 arms: phase 1 replayed gives exactly the game's offers; phase 2 offers at 5.8 min (L1) and 1.9 / 7.7 / 20.8 min (L2), all within 3 km. vc7 (b2a5f406) arms 20261125_091805 / _094441: PASS on the bar, no crash (first offer at 1.8 and 1.7 min, gaps 5.8 min or more, all within 3 km, the two campaigns' jobs differ). Still 0: no job was taken or finished and the report line was never spoken; next, the word play:things_worldquest (after things_road, one fresh-campaign arm) takes and finishes the first job and tells a notable, then 1 in the profile.
- **Status (asset 8, light-2, 2026-11-28):** wayside carpentry built at 0 and proven offline: an oak roofed cross, a plain cross, a fingerpost and a notice board as run-time assets (`tools/assets/models/carpentry.py`), behind `--wayside-carpentry`, `signpost_carpentry` and `notice_board_timber`; doc `tools/design/VALLEY_WAYSIDE_CARPENTRY.md`. Not compiled, no game run. The four forage plants are not in it.

### R-128 Release 0.2 "Sargot valley"
- **Asked:** 2026-11-26: the user said "Sure" to the relay's recommendation "ship 0.2 'Sargot valley' next, then make one perfect first evening".
- **Goal:** a 0.2 release with the valley world plus everything that passes batches 2-3. Anything not solid is cut, not waited for.
- **Data from:** the valley batch world that passes its big test (rm89vcN); the batch 2-3 results (faster-builds-2); the shipping profile; DEFECTS.md and HOTFIX_0_1_1.md for known issues.
- **Design:** tools/package/RELEASE_0_2.md (checklist, cut list, open questions); CLAUDE.md section 6; tools/package/README.md section 4.
- **Done when:** the tagged zip and its manifest are in cwe_release, the clean-install test passes, and the user has played it for 30 minutes and given the go to publish.
- **Open questions:** whether the valley-only world replaces the whole map for 0.1.x players or ships beside it; Artem's animals (his own words of permission on file and the user's go to publish, else shipped without the companion).
- **Owner:** coordinator-3.
- **Status:** designed (checklist written; the cut date and cut list follow batch 3's results).

### R-129 No visible pop-in
- **Asked:** 2026-11-27: the user said "I do want there to be no visible pop in for anything" (relayed by the relay session to the look-qa lane).
- **Goal:** nothing appears or goes where the player can see it: a thing appears or goes only out of view, past the distance where it stops being visible, or with a fade. Visible = in the camera's view, not occluded, and at least 4 px tall at 1080 lines (the relay's ruling, 11-27). The distance comes from the thing's height, not the 9 km sky fog.
- **Data from:** the live camera's vertical field and aspect (MissionScreen.CombatCamera, read once a second, logged once as "popgate fov V"); each spawner's own position and height; the run log lines "popgate POP" (pop_gate_log=1); tour screenshots for the screen diff.
- **Design:** look_qa/POPIN.md (33-source inventory, ranking, gate design); CalradiaWorldEngine/src/Gameplay/PopIn/PopInRules.cs (the pure rule, xUnit tests) and PopLog.cs (one helper behind pop_gate_log); tools/popin_screen_diff.py (tour screen diff, uncalibrated).
- **How we'll know it works:** batch 4 with pop_gate_log=1 on the R1 and the shots tour: no unfaded visible spawn or despawn, against a no-spawn control run that gives zero. The party men must fail on the current shipping setting (proof the gate sees what the counters cannot). The screen diff is calibrated on D010, the grass edge and a no-change pair.
- **Open questions:** the native Agent.FadeOut's length (until it is read, a despawn counts as unfaded); which sources to wire next (animals, flocks, ships, flora, pieces, ruts: DEFECTS D069-D077); whether settlement pieces at 900 m and 1,300 m must fade or may pop out of view.
- **Owner:** the look-qa lane (the gate); each source's owner in DEFECTS.md (wild, light-4, S5, army-movement-build).
- **Status:** building. The offline part is on claude/popin-gate: the rule, the helper and the party wiring. Other sources and the in-game proof are not started.
  2026-11-27 things-todo-wild, the load (the audit's popin 2 / gap4 3): `load_hold` (0) on claude/valley-load-hold keeps the world's loading screen up
  until every streamed unit within 1 km of the start is in, the far shells have settled and the grass round the camera is built (cap
  `load_hold_cap_s` 20 s; meanwhile the streamers get `load_hold_budget_ms` 50 a frame each). Proof word `play:load_hold` (FAIL when anything within
  1 km or the grass arrived after the screen lifted); a pair `set:load_hold=0/1` gives the seconds it adds.
  2026-11-27 things-todo-wild (the audit's popin 3 / tests 1), claude/popin-gate-all: PopLog now hears every spawner and despawner of rows 1-23 --
  party (riders at 2.6 m), townsfolk (AlivePeople.Spawn, SettlementPeople, TownLife, HolyDayLife), field gangs and shepherds (WorkLife), hideout men,
  animals (WildlifeLogic, Dogs), flocks (birds, sky birds, sheep), ships (NavalPartyMirror), camps (AiCamps), torches (hand and town), track marks,
  flora cells, settlement pieces, stand-ins and far shells -- and counts them per kind (PopTally: spawns, despawns, seen, faded, POP). Still behind
  pop_gate_log (0: one settings read at each event, nothing built). Word `play:popin_ride` (set:pop_gate_log=1): the R1 loop, the per-kind table and
  the gate's cost a frame. Not yet: the grass square (FloraStream records), near props, city cells, the terrain ring; native's slow fade still counts as none.
### R-131 AI Influence compatibility
- **Asked:** 2026-11-27: "I think we need to make sure ours is compatible with latest ai influence"; then "It's not the latest version of Ai influence so I'll download it later".
- **Goal:** our open world runs with the AIInfluence mod loaded: no crash, its conversations and daily ticks work in our mission-based world. Compatibility only; we build no LLM features of our own.
- **Data from:** installed AIInfluence v6.0.2 (obfuscated dll; only a v6.0.1 decompile is readable); shared notes AIINFLUENCE_COMPAT.md (patch list, ratings, the offline path).
- **Design:** AIINFLUENCE_COMPAT.md (shared notes). Test word `things_aiinfluence` (AutoTestThingsAiInfluence.cs) with tools/aiinfluence/ollama_stub.py (localhost, fixed JSON): dumps AIInfluence's Harmony patches and any shared with ours, talks to a hero and a townsman, rests one campaign day, reads both logs. Fixes only if the run shows a defect, each behind a 0 switch.
- **Done when:** the word runs on MiniHy with the latest AIInfluence: no exception in either log, the talks open and close, the day passes, no shared patch target unexplained; whether to show their map UI (Memory Book, overlays) inside our world, or say in the README that it is absent, is the user's decision.
- **Open questions:** the real v6.0.2+ patch list (the runtime dump answers it); AIInfluence's wire shape and whether its free-text option can be driven; the map UI decision.
- **Owner:** R-94 ambient-talk lane (conversations).
- **Status:** built (things_aiinfluence, claude/r-94-valley f8f6623e, compiled offline, not run); waiting for the user's download of the latest AIInfluence.

### R-134 Our own buildings in the countryside
- **Asked:** 2026-11-29, after the inn, church, post mill and watchtower renders: "I like those building assets you created - you can put them in the world".
- **Goal:** riding the valley, the player meets our own buildings where the land gives them a reason: a chapel at the edge of a grown hamlet, a church at the largest, a charcoal clamp smoking in a wood, a watchtower on the summit the road passes, a toll at a bridge. Settlements keep their native look: these stand only outside them.
- **Data from:** `RuntimeAssets/cwe_*.json` (78 assets, 49 of them buildings), `tools/assets/models/placement.tsv`, the land run's tables (`land_places`, `land_work`, `land_lookouts`, `native_bridges`); the audit `roadmap/OWN_BUILDINGS_AUDIT.md` (shared notes).
- **Design:** placement by cause in the builder beside `--land-growth-places` (a flag, default off); no hand placing; the land is brought to the building (seat, footing, levelled yard), native pieces never moved; the R-132 inspector judges every placement before any build.
- **Done when:** the inspector shows 0 failures for our buildings on the valley plan, the tests pass, and the build-line flags are written down for the next combined build. Offline only until then.
- **Open questions:** the brief counts 39 buildings, the assets hold 49; monastery, bath house, mosque, minaret, holy well, mine, salt pans and olive press have no cause in the valley (whole-map rules, later).
- **Owner:** light-2 lane.
- **Status:** building (step 1, the audit, done 2026-11-29; step 2 first cut: `--land-growth-own-buildings` at off with unit tests, 30 sites on the valley run, not yet planned or inspected; `tools/design/VALLEY_OWN_BUILDINGS.md`; branch claude/r-134-own-buildings).
### R-135 Interiors fit: the previewer judges the rooms, then opens the shut ones
- **Asked:** 2026-11-29 (the user): "We can now more easily design interiors with our previewer"; the player moment: "I push open the door of Sargot's tavern and step straight in from the street. Firelight, the keeper behind the bar ... The room is the house I saw from outside."
- **Goal:** the inspector judges each room the game places in a building (copied native rooms that fit their own shell); the shut tavern, hall and dungeon then open where they fit.
- **Data from:** StreamPacks/<world>_interiors/<scene>.pack (the rooms' pieces), interiors_in_buildings(_extra)_<world>.tsv (rows), native_interiors2_<world>.tsv (the cast and furniture), rooms_off.tsv (D021), look_qa DEFECTS D021.
- **Design:** tools/world/inspector/interiors.py (the room reader and rule I1, step 1); brief BRIEF_INTERIORS_PREVIEW.md (shared notes).
- **Done when:** the inspector fails the D021 released row for the crossing the game showed, passes the v3 candidate or names why not; the rest of step 1's rules named; a fit for the shut rooms (step 2) and the test words (step 3) follow.
- **Open questions:** the room's door and window markers in the pack (the rules need them); the copy-and-adapt amendment (2026-11-29) for buildings whose shell is too small.
- **Owner:** the R-132 integrator lane (local_9b0b4fe4), reporting to local_03663e14.
- **Status:** asked -> building (step 1: the reader and I1 in claude/r-135-interiors-fit; offline; vc11 judgement pending a no-game slot).

### R-136 Soldiers you can see building the siege
- **Asked:** 2026-11-29: "I want animations of our soldiers creating siege equipment machines and barricades and chopping down trees for them".
- **Goal:** at a besieged castle's camp, men are seen felling and cutting timber, carrying it, sawing and hammering the engines into shape, and raising the barricades, day by day, with native animations and sound.
- **Data from:** SiegeCampVisible.cs (siege_camp_visible, siege_camp_works); the native work spots' AnimationPoints (Native/SandBox/NavalDLC prefabs); native engine prefabs; Native sound_event_data foley.
- **Design:** tools/design/SIEGE_WORKS.md (what is true now, switches, test words, risks); brief BRIEF_SIEGE_WORKS.md (shared notes). Rules: Gameplay/Logic/SiegeCrew.cs and SiegeWorksPlan.cs, tests SiegeCrewTests.cs and SiegeWorksPlanTests.cs.
- **Done when:** the brief's six parts are built behind switches at 0, the rules are tested offline, the test words pass in the relay's batch, and the cap is set from the per-worker cost pair.
- **Open questions:** the cost per worker and the cap that keeps 30 fps (the pair in SIEGE_WORKS.md); felling real trees depends on BRIEF_TREE_FELLING.md (things-todo-wild); whether the bare engines show a bind pose; whether the scaffold's stage children add up.
- **Owner:** siege works lane (R-136 session; step 1 by army-movement-roads).
- **Status:** building: parts 1, 3, 5, 6 built at 0 on claude/r-136-siege-works (offline tests and a scratch compile pass; no game run); part 4's pair and the test words written for the batch; part 2 waits for the felling study. (Step 1 was filed as R-133, the water work's id; the relay fixed R-136 for this work, 2026-11-29 11:43.) Persistent Bannerlord's pieces (relay, 2026-11-29, the team's permission): earth baskets and sacks in the front's gaps, their watchtower frame for a rising tower, builder's kit and pavises in the yard, at 0 (`siege_works_pb_front`, `siege_works_pb_yard`; Prefabs/pb_siege_works.xml, native meshes, no .tpac); trench and ladders not taken (tools/design/SIEGE_WORKS.md).
### R-137 Tree felling and the chopping block
- **Asked:** 2026-11-29 (relayed): "Let's see if we can fell standing trees"; after the study, the relay relayed the user's "yes" to felling (cell trees only) and to a chopping block: split firewood at native's lumberjack work spot, the way fishing uses native's fishing point, by village wood piles and in camp, for firewood for the camp or a few coins.
- **Goal:** the player meets wood work in the world. At a village yard he splits wood at a chopping block with native's axe loop, sound and chips. At the wood's edge he fells one of our own trees: it falls, a stump is left, and the stump is still there when he comes back.
- **Data from:** native SandBox `sp_npc_villager_lumberjack` (its AnimationPoint loops `act_npc_villager_lumberjack` with `lumberjack_axe`), native props (`bd_log_and_axe`, `bd_wood_heap_a`, `forest_ruinous_tree_beech__cutted_a/b`), sounds (`metal_weapon/wood`, `siege/generic/wood_destroy`, `physics/boulder/wood`) and particles. The layout of native's 47 lumberjack points in SandBoxCore scenes: the log 0.9-1.5 m ahead, a heap about 2 m out. The FloraTrees cell trees ("t" blobs, 182,277 on vc11); flora_kinds.xml for each tree's mesh. Study: shared notes `roadmap/TREE_FELLING_STUDY.md` and `roadmap/tree_felling/A-D`.
- **Design:**
  - **Chopping block** (`alive_woodchop=0`, Gameplay/Alive/WoodChop.cs, rules WoodChopRules): a block is laid unseen within 300 m of a village (a level, bare, dry spot 22-49 m from its centre). "[F] Split firewood" takes native's point. Each pass of the clip over `alive_woodchop_hit_at` is a blow. Ten blows make a bundle. The village pays 2-5 denars a bundle, by its hearths, four bundles a day. Past that, the party carries up to six bundles, and the next camp made burns them: +1 morale a bundle, three at most, with a heap by the fire. Six bundles spend the arms for two hours.
  - **Camp block cut (11-29):** a pitched camp is a menu, and leaving the menu strikes the camp, so the player is never on foot beside a camp block. The carried wood replaces it.
  - **Felling** (`tree_felling=0`, Gameplay/Alive/Felling.cs, src/FloraTreesFelling.cs, rules FellingRules): see the study. Cell trees only. The prompt shows only when the player faces one within 2.6 m. The same native point and axe loop give 8-24 blows. A body-less copy of the tree's mesh falls by script. The record leaves its flora manager, and the felled set (immutable, swapped) keeps it out in ReadTrees and the adds loop. The save key is `cwe_felled`, 300 rows at most. A felled tree grows back after 84 days. A beech stump is left (native has no conifer stump).
- **Done when:** `play:things_woodchop` and `play:fell_tree` pass unforced on MiniHy, with no fell frame over 100 ms and the shots fit for a store page, and their `_off` arms fail.
- **Open questions:**
  - Does the villager loop play on the player's agent? The clip is defined only in `as_human_hideout_bandit` (based on `as_human_warrior`); fishing's clip is defined the same way and has not been checked for this either. Both words fail if not. **R-144 answer (built, not run):** `anim_player_axe` (0, branch `claude/r-144-player-axe`) maps native's clip into `as_human_warrior` under `act_cwe_player_lumberjack` and points the spot's loop at it while the player uses it (Gameplay/Animation/PlayerAxe.cs). `anim_fell_physics` (0) makes the fall a trunk hinged at its stump (FellingFall.cs, FellingFallTests).
  - Does a beech stump under a pine read right?
  - How many of the trees by the lanes are cell trees? The `fell_tree` word counts them.
  - Do cell trees collide? The `fell_tree` word's ray answers it.
- **Owner:** things-todo-wild lane.
- **Status:** building. Branch `claude/r-137-tree-felling`, both switches at 0, offline tests pass (WoodChopRulesTests 23, FellingRulesTests 27). The words are written; no game run yet.
- **Route A, all trees (the user, 2026-11-29: "I think let's make it so that we can chop all trees"):**
  - Branch `claude/r-137-route-a`. Builder flag `--painter-trees-cells` (off) writes the painter's 711k vc11 trees as cell records. Calibrated per kind to the engine's own count (all within 1.5 %).
  - Offline only, with 11 tests.
  - Blocked on runtime work, because cell trees load only within about 1 km and painter trees draw to 5 km:
    - the trees' reach;
    - managers by area;
    - packed items;
    - trunk bodies.
  - Relay, 11-29: game-side work funded, probe first.
    - Probe built: `flora_trees_probe` (0) with frameab groups `tree probe few` / `tree probe many` / `trees reach 5000`. Slot-compiled clean; waits for a batch run.
    - Packed store (R3) built with 5 tests.
    - Trunk bodies designed and priced for the player ring and the battle area.
  - See `tools/design/TREE_FELLING_ROUTE_A.md`.
### R-138 Far more variety, so the world never looks samey
- **Asked:** 2026-11-29: "Let's make far more assets of everything to ensure the world doesn't look samey".
- **Goal:** on an hour's ride no two farmsteads are alike, no hedge repeats, a Vlandian hamlet looks nothing like a Battanian one, and old farms look older than new ones. Pillar: land with a story.
- **Data from:** the inspector's tables of a built world or a plan (R-132); the game's own prefabs and packs (the catalogue); the land-growth run's facts (culture, cause, founding year, claim).
- **Design:** `tools/design/VALLEY_VARIETY.md`; brief `roadmap/BRIEF_VARIETY.md` (shared notes). Measure first (the sameness score, rules U1-U3), then variety cheapest and widest first: native pieces never placed, each copy varied, farms from parts, kits per culture, new meshes last.
- **Done when:** the sameness score of a plan with the flags is above the baseline (`wi.py sameness ... --base`), every pass mark of `sameness_marks.tsv` is met or its miss explained, and the first build's pictures agree.
- **Open questions:** the tint of a piece is not in the inspector's tables (colour does not count yet); hearth smoke knows only the Vlandian houses; fences and plants need new meshes or a second look.
- **Owner:** asset lane (assets-hunt).
- **Status:** building. 2026-11-29: step 0 (the score and vc11's baseline) and step 1's list (the catalogue) done; farm variety (`--land-growth-farm-variety`, off) built with offline tests, not yet in a plan or a build. Branch `claude/r-138-variety`. 2026-11-29 later (`claude/r-138-variety-fixes`): the relay's "no fall is accepted" met in a vc11 plan with the four R-127 kits and farm variety: every score holds or rises (trees 96.3, other props 94.8, hamlets 76.0, buildings 90.5, farmsteads 86.3, cottages 86.7, the ride 100); hedge and puddle variety; `wi pass` enforces the baseline on every plan. Not built, not in game. 47 fewer farms find ground; 33 new rule fails from the R-127 kits (VALLEY_VARIETY.md, plan 2). 2026-11-30: Persistent Bannerlord's farm pieces (`--land-growth-pb-pieces`, off; R-139's rows): 17 pieces copied clean into `cwe_pb_farm.xml`, in the catalogue; plan 4 places 197 and every score holds or rises (farmsteads 88.8, cottages 88.1, hamlets 78.9); no inspector fail on a PB piece; `wi pass` fails on settlement pieces from the merged R-132 rules (VALLEY_VARIETY.md, PB section).
### R-133 Water from physics (baked 2D simulation + our own river shader)
- **Asked:** 2026-11-29: "Could we have what water looks like coming from real water physics?", then "Go" to a one-day study, then "D" (the full option) from its decision table.
- **Goal:** rivers look as water physics says: slow and glassy in pools, quick and wrinkled in narrows, white where they break, falls only where the land drops, wet stones at the waterline. The player meets it on the bridge below Sargot.
- **Data from:** the builder's carved bed and river plan (`rivers.py`, `water_slopes.py`); catchment from the world heightmap; the water field (`water_field.py`); War Sails' `flowmap.dds` as a direction cross-check.
- **Design:** side notes `roadmap/WATER_SIM_STUDY.md` (the study) and `roadmap/BRIEF_WATER_D.md` (the steps). Step 1 fixes the tilted ribbon sections; step 2 records that native local water draws no foam (NATIVE_FINDINGS.md); step 3 adds 1D hydraulics in `water_slopes`; step 4 a 2D shallow-water bake; step 5 our own river water shader reading the baked flow and foam (own-sky route).
- **Done when:** the R-132 water rules W1-W12 and the new simulation rules pass on the valley world offline; `water_ribbons` is proven in a game; and an unforced R1 frame pair shows the shader inside the frame budget, with the bridge shot fit for a store page.
- **Open questions:** wet banks need a ground slot (none is free) or decals (the bake makes the mask); the discharge: the catchment gives the valley's reaches 0.01-0.07 m3/s (a trickle in a 40 m bed), so the bake defaults to the drawn width's bankfull discharge -- to be agreed; the shared shader hooks on main before the river shader can run.
- **Owner:** the R-133 water-physics lane (side session started by the relay).
- **Status:** building. Steps 1-3 on `claude/r-133-water-physics`; steps 4-5 on `claude/r-133-water-d` (from it): the 2D bake (`tools/world/water_bake.py`, rules W13-W18, `water_ribbons_flow` at 0) and the river shader generated from the game's water.rs (`tools/water/make_river_shader.py`, compiles offline). The shader's run-time hand-over waits for the shared shader hooks (S5's `claude/s5-v2-main`) on main. Nothing run in game (`tools/design/WATER_PHYSICS.md`, "The game runs this needs").
### R-139 Take everything from Persistent Bannerlord
- **Asked:** 2026-11-29: the PB team said "yes please take as much as you want"; the user: "Take everything", then "I want the guns and cannons and they have confirmed music is theirs".
- **Goal:** every PB 1.8.0 piece catalogued and copied into our own module at 0, credited, and routed to the lane that owns its area; nothing placed until its owner places it by rule.
- **Data from:** the PB 1.8.0 zip (Downloads\Bannerlord mods), extracted as data to C:\Users\tjgg2\cwe_fb2\ext_persistent\pb_1.8.0 (SHA-256 manifest, no DLLs); native's module data and package headers for clash checks.
- **Design:** tools/assets/pb/PB_CATALOGUE.md (summary), PB_CATALOGUE.tsv (3,748 rows), the companion module companion/CalradiaWorldEnginePB (stage_pb.ps1), switch pb_assets (0); guns and cannons: tools/design/PB_GUNS_DESIGN.md (options for the user).
- **Done when:** the catalogue and module are on a branch with check_pb_module.py clean, each owner has its rows, and the user has chosen where guns appear. Each piece's own "done" belongs to its owner (inspector, sameness score, run, picture).
- **Open questions:** where guns and cannons appear (PB_GUNS_DESIGN.md); music rights for the 8 tunes marked RIGHTS RISK and the soundfont licences before any release; a repack of the three packs that replace native assets.
- **Owner:** the relay (catalogue: the R-139 intake session); pieces: R-133, R-135, R-136, R-138, R-94 and the relay's gear, lasting-marks, aftermath and music rows.
- **Status:** building (2026-11-29: catalogued and copied at 0, offline only, no game run).
- **Status:** proven offline 2026-11-29 (steps 1, 2 and 4; step 3, the model quality pass, cut). `--land-growth-own-buildings --own-yards` (both off): valley plan 8 (012362fb) stands 47 of 51 sites by cause, O1 0 fail of 108, no new fail against the vc11 build. Waits for a valley build to ride; `tools/design/VALLEY_OWN_BUILDINGS.md`; branch claude/r-134-own-buildings.

### R-141 Persistent Bannerlord's guns, cannons and music in play
- **The user's words (2026-11-29):** "let's do it all now" (the guns and cannons, and the music: the PB team confirmed it is theirs).
- **Goal:** PB's guns, cannon and music met in the world, each behind its own switch at 0: a rare foreign gunpowder company, a rich realm's bombard in long sieges, a "late era" variant, PB's tunes in native travel music and with tavern musicians.
- **Data from:** R-139's companion module CalradiaWorldEnginePB (PB 1.8.0's items, clips, sounds, prefabs, MIDI tunes and soundfonts).
- **Design:** tools/design/PB_GUNS_DESIGN.md. Switches pb_music, pb_gun_company, pb_late_era, pb_bombard (all 0, each also needs pb_assets).
- **Done when:** a battle with the Sulphur Company fires, reloads, bangs and smokes; the AI uses the guns; PB tunes play on the road and from tavern musicians, native's still most of the time; no frame over budget.
- **Open questions:** the bombard's placing is R-136's (hook handed over); soundfont licences unstated by PB.
- **Owner:** the R-141 lane (relay local_03663e14).
- **Status:** building (2026-11-29: built offline, branch claude/r-141-guns-music; xUnit, profile, check_data, check_pb_module, check_pb_music, harmonycheck all clean; no game run).

### R-142 Lasting marks on the land
- **Asked:** 2026-11-29 (the user, relayed: "let's do it all now"; brief `roadmap/BRIEF_R142_LASTING_MARKS.md`): felled woods regrowing, harvested fields, worked mines, burning kilns and burned farms, shown by swapping Persistent Bannerlord's state prefabs, building on R-137's felling.
- **Goal:** riding back through the valley a season later, the land shows what was done to it: stumps with saplings, the field harvested when its reapers have been, the kiln smoking, the spoil heap grown, the raided village's corn still black.
- **Data from:** S5's land plan (`land_work_<scene>.tsv`: each furlong's sowing, reaping and ploughing days); the work sites (`native_worksites_<scene>.tsv`); R-137's felled rows; native `RaidCompletedEvent`; PB's state prefabs (`pb_charcoal_kiln`, `pb_*_mine`, `pb_*_crop`, `pb_apple_tree`) and `Serfing/pb_resources.xml` ratios; native `nord_rock_pile_*` spoil and `flora_tree_high_n_sprout_a-c` saplings.
- **Design:** `tools/design/LASTING_MARKS.md`. State by rule from the day and a seed (nothing saved), events in one saved ledger (`cwe_land_marks`: raids and the layer's first day). Switches, all 0: `land_marks`, `land_marks_fields`, `land_marks_burned`, `land_marks_kilns`, `land_marks_mines`, `felling_saplings`.
- **Done when:** `play:land_marks` passes on MiniHy with the PB companion staged (strips by the plan, every kiln and face on the ground in its rule state, the ledger over a reload), no frame over 100 ms, and its shots read at a glance.
- **Open questions:** strips are merged per tile, not per furlong (a builder split, cut list 1); does a colour factor char the strips; the PB faces need PB's pack0 (no tpac ships in 0.2).
- **Owner:** the R-142 lane.
- **Status:** building. Branch `claude/r-142-lasting-marks` (on `claude/valley-combined-1129`): rules and 21 offline tests pass, slot compile clean, the inspector port in `spawned.py` (`land_marks`); no game run.

### R-143 Battle aftermath and camp life
- **Asked:** 2026-11-29: "let's do it all now" (the relay's brief BRIEF_R143_AFTERMATH.md: corpses and carcasses, loot sacks, medic tent, prison wagon, hunting carcasses, from Persistent Bannerlord's pieces).
- **Goal:** "After the fight on the road the field is strewn with the fallen and dead horses, my men loot the bodies into sacks, the wounded lie by the surgeon's tent, and the captured are marched off in a prison wagon."
- **Data from:** the campaign's own battle sites (native BattleWreckage died rosters), villages' state, hit points and type, parties' wounded and prison rosters; PB 1.8.0's pieces from R-139's companion.
- **Design:** tools/design/AFTERMATH.md. The dead, dead horses and graves were already shipped (war_marks). New, all at 0: aftermath_loot_sacks, aftermath_livestock, camp_medic_tent, party_prison_wagon, aftermath_clear_ground; rules in Gameplay/Aftermath/AftermathRules.cs (the R-132 inspector's R2, W8, S5, S1/S2 rules at placement).
- **Done when:** play:aftermath_pb passes in a batch with the PB companion staged, the carcasses, tent and wagon read right from eye height (pictures), and the batch's R1 frame check shows no cost.
- **Open questions:** none for the user yet. Cut: hunting carcasses (PB has no deer/boar/wolf carcass; the native corpse already stays), prisoners seen inside the wagon.
- **Owner:** the R-143 lane (branch claude/r-143-aftermath, on claude/r-139-pb-intake).
- **Status:** building (2026-11-29: offline: 42 unit tests, scratch compile clean, profile and data checks clean; no game run).

### R-144 Animations un-parked: what the current features need, then the parked branch
- **Asked:** 2026-11-29: "You can also make new animations" (relayed; brief `roadmap/BRIEF_R144_ANIMATIONS.md`). The 11-09 decisions stand (memory animation-decisions-2026-11-09).
- **Goal:** people at work and at rest move like people: Persistent Bannerlord's idle clips in town, the player's own axe swing and a tree that falls like a tree, siege work and portage seen as work, then the parked shortlist.
- **Data from:** native's action sets (Native, SandBox, SandBoxCore, NavalDLC); PB's animations_2.tpac (R-139, their permission); 100STYLE, Bandai Namco and CMU mocap in Downloads\cwe_mocap (licences read 11-09).
- **Design:** shared notes `R144_ANIMATIONS_STATE.md`. (1) `town_idles_pb` (0): PB's guard idles 1-9, beggar sit and floor sits for men in town, native fallback per person (TOWN_IDLES.md section 4). (2) `anim_player_axe` and `anim_fell_physics` (0), branch `claude/r-144-player-axe` on R-137. (3, 4) siege works and portage: native clips found for every beat but rope hauling; built after a look check with their owners. (5) the parked branch rebased in a session of its own.
- **Done when:** `play:town_idles_pb`, and `play:woodchop` / `play:fell_tree` with the axe switches, pass unforced in a relay batch, each with its off arm; the shots read right beside native.
- **Open questions:** PB's four clips in animations.tpac (eating, drinking, looting, ramrod) need an editor repack under new names; rope hauling needs a new clip (mocap plus the editor import, which needs a no-game, user-idle gap).
- **Owner:** the animation lane.
- **Piece 3 (12-01, coordinator-3: the next animation the player sees in the Sargot slice):** `carry_loads` (0). Every carrier in town shouldered the same rolled bed; now street carriers draw native's own loads (apple basket, hides, cloth, two rolled beds, a basket on the back, a pumpkin) with native's walk for each, one carrier in three is a woman (pots, a basket, a pitcher on the head), a workshop's carrier carries his trade's goods, and the miller keeps his sack. CarryLoads.cs (pure, xUnit CarryLoadsTests); AlivePeople.Spawn's carrier branch; spawn time only. Test word `play:carry_loads` (off arm `play:carry_loads_off`), start in Sargot.
- **Status:** building (2026-11-29: pieces 1 and 2 built and tested offline; in claude/valley-combined-1201, on in vc13/vc14's overlay; town_idles_pb never run yet. 12-01: piece 3 carry_loads built and tested offline on claude/r-144-carry-loads).
### R-145 Livestock living on the land
- **Asked:** 2026-11-29 (through the relay): hens and cows at the farmsteads, sheep with a shepherd on the pastures, pigs at the wood's edge, native animals and the new farm pieces on a daily and seasonal routine; "Set it up as one piece of work".
- **Goal:** the player meets beasts on every farm they ride past, out at dawn and in at dusk, housed in winter, and hears them. Pillars: people with routines, land with a story, systems shown in the world.
- **Data from:** the land growth's farms and pieces (land_growth_build.pieces, R-138's PB sheds and hen runs), S5's land use (wood, pasture, meadow, water), the roads; native monsters (chicken, goose, cow, hog, sheep, cwe_dog) and native sound events.
- **Design:** `tools/design/LIVESTOCK.md`; brief `roadmap/BRIEF_R145_LIVESTOCK.md` (shared notes). Builder `--livestock` writes `native_livestock_<scene>.tsv`; the game's WildlifeLogic stocks it (`farm_livestock`); the flock keeps the seasons (`pasture_flocks_seasons`); calls and barks (`farm_livestock_sounds`).
- **Done when:** a valley build with `--livestock` passes its rows through R-140's P1/N3; an unforced run shows each kind out and home at its hours with no pop-in and no frame cost; the dawn farmstead shot is fit for a store page.
- **Open questions:** lowing (native has no cow call); the R-144 clips (a cow grazing, lying down, a dog's crouch); beasts inside the PB pens (navmesh holes: cut for now).
- **Owner:** r145 (side session of the relay).
- **Status:** building (2026-11-29: built offline on `claude/r-145-livestock`, all switches 0; xUnit and Python tests pass; census on run7_w2; no world build, no game run).
### R-130 Custom Spawns compatibility: more parties around
- **Asked:** 2026-11-27: the user said "I also want to have custom spawns mod in there to make it so there are more parties around" (relayed by the relay session to army-movement-roads).
- **Goal:** players who run the Custom Spawns API (Nexus 411) and its packs (Calradia at War) get more parties in our world, with no frame over 100 ms, no visible pop-in and no hang. Optional for players: we never bundle it, and the user's own Custom Spawns config (multiplier 6) is never touched.
- **Data from:** CustomSpawns.dll decompiled (C:\Users\tjgg2\cwe_fb2\customspawns_decomp); CalradiaAtWar's CustomDailySpawn.xml and CustomTroopTemplates.xml; SandBox settlements.xml at 50 m a map unit.
- **Design:** shared notes CUSTOMSPAWNS_COMPAT.md (the offline read, the load estimate, what breaks, the test word, and "Built"); Gameplay/Compat/CustomSpawnsCompat.cs and CustomSpawnsRules.cs. Switches compat_customspawns (0), compat_customspawns_near_max (6) and party_inside_built_land (0).
- **How we'll know it works:** play:things_customspawns on MiniHy with -ExtraModules "CustomSpawns*CalradiaAtWar" set:compat_customspawns=1 shows the nights stepped (no step over 50 ms), at most the cap + 4 of their parties within 3 km, and a hail that opens and closes. It is paired with the same word without the modules, with no frame cost beyond the walker cap.
- **Open questions:** whether their dialogue's encounter consequences (LeaveEncounter, PlayerSurrender) work in our in-world encounters; the far pop-in of every party past 200 m (D069, the wild lane's).
- **Owner:** army-movement-roads.
- **Status:** building (offline proved: CustomSpawnsRulesTests, prerun clean; slot compile pending; batch 5 unless batch 4 has not claimed).

### R-132 The inspector checks the asset kits and the world before a build
- **Asked:** 2026-11-28 (through the relay; the user's own words for this piece are not in the notes: it grew from "predict the world", memory world-preview-predict-1127, and the user's 11-29 wish that errors are caught "100 % reliably").
- **Goal:** every visible placement fault (floats, sinks, clips, trees through buildings, puddles, hedges, paint) is found from plan data before a world build, so a build and a game run are never spent finding them.
- **Data from:** the builder's plan stop (fine heights, the asset lane's kits, land-growth pieces, road-kit puddles, lane hedges), the installed pack or a plan's own overlay, `tools/world/inspector` (`wi plan`, `wi pass`, `wi kit`).
- **Design:** shared notes roadmap/BRIEF_R132_ASSET_KITS.md, R132_HANDOVER_3.md, R132_HANDOVER_M5.md; `tools/world/inspector/`.
- **How we'll know it works:** the gate agrees with the builder's own checks (road_kit_check on vc11: 167 puddles, 0 findings); seeded faults are caught; no false fails on a raised settlement (D147: S9f read a plan's ground in the installed frame, fixed in ca435370).
- **Open questions:** the paint stage's cost in the plan (full paint, masks only, or judge after the build).
- **Owner:** R-132 integrator lane (r132-kits-finish).
- **Status:** building. 12-01: `claude/r-132-kitfault-1201` ca435370 (plan frames, D147), 736d493b (each plan its own kit folder), a23a7211 (stale switch removed); D137 kit rows in the next batch's gate.

### R-140 The inspector checks people: their places, their paths and their timetable
- **Asked:** 2026-11-29, the user: "Yeah let's do 1 2 and 3" (places, paths, timetable, as the relay offered them).
- **Goal:** catch AI and placement faults before any build, the way R-132 catches props: computed checks on plan data, no pictures. "In Sargot at dusk the smith is at his anvil, the guard at the gate faces the road, drinkers fill the tavern benches and nobody stands in a wall or walks into a fence."
- **Data from:** the game's spots (AnimationPoints, use points, spawn sets, WorkSites, LandWorkPlan, seats, guard posts, stalls, camp and siege-crew spots), the built and runtime navmeshes and settlement joins, the routines' timetables.
- **Design:** shared notes roadmap/BRIEF_R140_AI_PREVIEW.md and R140_DESIGN.md: 1 places (walkable, clear, fits its user, faces its target), 2 paths (reachable from home and road; gates, doors, bridges and fords connect; islands and pinches), 3 timetable.
- **How we'll know it works:** known "AI stuck" defects replay as findings; seeded faults (a fence across a lane, a missing bridge face) are caught; the D137 work-site rows clear.
- **Open questions:** the drawn-minus-engine ground offset at work and landmark spots (D150's B1_2 heap; R-140's next item).
- **Owner:** R-140 lane (r140-ai-preview).
- **Status:** building. worksite_ground and worksite_slope (ac6d6df7) are in vc14; D150's rock rule `claude/r-140-d150-spoil-rocks` 6013661e (next batch); the ground-offset fix in progress.

### R-146 Living sieges: started in the world, with no menus but dialogue
- **Asked:** 2026-12-01 ~17:45, the user: "I don't want any menus except dialogue menus. Realistically if a town sees an enemy army coming they would close the gates and put their army on the walls right? I want it to be really realistic"
- **Goal:** extends R-10 (sieges start seamlessly in the world) and R-4 (physical first: no menus where a body could act). A town that sees a hostile army rings its bell, brings its people in, shuts its gates and mans its walls; the player starts, runs and ends a siege by dialogue only.
- **Data from:** native gate objects, wall spots and SiegeEvent calls (decompiled first), the existing routines (people heading home), R-89's army camps, siege_works_engines (already on), assault in place (built).
- **Design:** shared notes roadmap/BRIEF_R146_LIVING_SIEGES.md. Phase 1 the alarm (bell, people in, gates shut, walls manned near the player, numbers far away; reverses when the threat leaves), ~3-5 lane-days. Phase 2 start by word (the captain's "make camp, we besiege", or a herald's parley at the gate) through native SiegeEvent calls so native AI, economy and outcomes stay, ~3-4 days. Phase 3 siege life (food running out, sallies, a daily parley, assault by order or horn), each behind its own switch. Every replaced menu is listed with its dialogue line; native's siege menu stays only as a fallback behind a switch.
- **How we'll know it works:** an unforced run: a hostile party approaches, the gate closes, the bell rings, the walls are manned; the player starts and ends a siege by dialogue with no menu seen; frames under budget; a picture fit for the store page.
- **Open questions:** wall garrison agents' frame cost near the player (cap); closed gates must not cut paths the town's own people need (R-10's A* floods: keep path_search_cap in scope); native's menu-driven siege start (encounter menus, PlayerSiege) read before patching.
- **Owner:** siege-works (S5 for any world data; R-89 for army camps).
- **Status:** Phases 1-2 built (12-01, all switches 0); vc16: siege_by_dialogue passed (ON in Play vc16); the alarm fixes are
  in round 2 (005bc132).
- **Part: no battle summary** (the user, 2026-12-02 ~18:1x, via the relay: "I don't want the battle menu summary").
  - **Goal:** after an open-world fight (a field fight, an ambush, bandits, a siege assault), no native results screen
    shows (scoreboard, casualties, loot, prisoners, "battle won").
  - **Keep:** native's outcomes (casualties, XP, loot, prisoners, relations, renown), shown in the world or by
    dialogue: the dead on the field, the captain reporting losses and prisoners, men looting into sacks, prisoners led
    to the wagon.
  - **Fallback:** the native screen only, behind a switch.
  - **Switch:** `battle_summary_in_world` (0).
  - **Status:** asked (12-02); the native end-of-battle screens are being mapped, then design and cost.

### R-147 Roadside moments
- **Asked:** 2026-12-01 ~21:0x, the user: "Just build everything" (after "Do you think our game would be boring?" and "How does Red dead and KCD2 feel alive?"; the relay's five gaps plus a boredom count).
- **Goal:** "Halfway to the castle I find a carter cursing a broken wheel; I help lift it, he tells me bandits were seen at the ford." Small hand-made scenes on the roads, one every 60-120 s of riding.
- **Data from:** native people, animals and clips; R-126 jobs; the knowledge layer; the road graph.
- **Design:** shared notes roadmap/BRIEF_R147_ALIVE.md (R-147 section). Switch `roadside_moments` (0).
- **How we'll know it works:** play:boredom (R-152) shows no gap over 90 s on R1 with it on; no scene twice in an hour; no pop-in; frames unchanged.
- **Owner:** things-todo-wild. **Status:** asked (2026-12-01).

### R-148 People react as you pass
- **Asked:** 2026-12-01, as R-147.
- **Goal:** peasants step aside, nod or bow; guards watch the armed; children follow; the player can greet anyone by a key, with dialogue lines and no menu.
- **Design:** BRIEF_R147_ALIVE.md (R-148). Switches `pass_reactions`, `player_greet` (0).
- **Owner:** r144-animations (movement), ambient-talk (lines). **Status:** asked.

### R-149 Life you hear from far off
- **Asked:** 2026-12-01, as R-147.
- **Goal:** bells at the hours, forge hammers, dogs as you near a village, castle horns, mills and woodcutting heard from 300-800 m.
- **Design:** BRIEF_R147_ALIVE.md (R-149). Switch `far_sounds` (0).
- **Owner:** ambient-talk. **Status:** asked.

### R-150 Consequences people talk about
- **Asked:** 2026-12-01, as R-147.
- **Goal:** the player's witnessed deeds travel as news and change what people say, prices, guards' suspicion and greetings.
- **Design:** BRIEF_R147_ALIVE.md (R-150). Switch `deeds_spoken` (0).
- **Owner:** medieval-research. **Status:** asked.

### R-151 Your camp and your men as people
- **Asked:** 2026-12-01, as R-147.
- **Goal:** men at the fires at night, a nightly camp event from morale, food, pay and wounds, and companions who come to talk.
- **Design:** BRIEF_R147_ALIVE.md (R-151). Switches `camp_life_fire`, `companion_requests` (0).
- **Owner:** army-movement-build. **Status:** asked.

### R-152 The boredom count
- **Asked:** 2026-12-01, as R-147.
- **Goal:** measure the CLAUDE.md s0 bar ("something interesting every 60-90 s on the R1 ride"): gaps in seconds and where they start.
- **Design:** BRIEF_R147_ALIVE.md (R-152). Word `play:boredom` (read-only instrument).
- **Owner:** faster-builds-2. **Status:** asked.

### R-153 Call your horse with a button
- **Asked:** 2026-12-01 ~22:5x, the user in playtest: "You should be able to call your horse with a button and it return to you like KCD2".
- **Goal:** "I step out of the inn, whistle, and my horse trots round the corner and stops beside me." A whistle key; the player's own horse paths back to the player from wherever it was left (navmesh, roads first, within a range), slows and stands, with a whistle sound and the horse's answer.
- **Design:** to be written by the owner (no menu; native horse agent, no teleport in view; out of range or no path, it comes from out of sight). Switch `horse_call` (0).
- **Owner:** medieval-research. **Status:** asked.

### R-154 A road system you can read
- **Asked:** 2026-12-01 ~22:5x, the user in playtest: "It also feels like there isn't really a clear road system".
- **Goal:** roads you can follow by eye: a clear hierarchy (a worn main road between towns, lanes to villages, footpaths to farms and abbeys), continuous with no gaps or doubles (D067), road furniture at junctions (waymarks, wayside crosses, signposts with dialogue-free reading), and traffic on them.
- **Design:** S5 (builder roads) with things-todo-wild (D067 graph roads); brief by S5.
- **Owner:** s5-countryside. **Status:** asked.

### R-155 The world looks as good as native battle scenes
- **Asked:** 2026-12-01 ~23:0x, the user in playtest: "Our map doesn't look as good as the native battle scenes".
- **Goal:** any spot of our world, seen from eye height, stands beside a native battle scene of the same land type (Vlandian meadow, forest edge, hills, riverbank) and holds up: ground texture and blending, grass and flora density and variety, rocks and set dressing, terrain detail, light and atmosphere.
- **Data from:** native battle scenes (SandBox/Native scenes: their terrain layers, splat maps, flora placement density, atmosphere files), our builder's outputs, the user's KCD2 refs.
- **Design:** step 1 a gap study: six pairs (native scene shot vs ours, same land type, same time of day, same camera), each gap named and measured (flora instances per 100 m2, texture layers per m2, terrain grid, atmosphere values), cost to close; step 2 fix in builder/runtime behind switches, biggest visual gain per frame first.
- **How we'll know it works:** the six pairs side by side, judged by the user.
- **Owner:** s5-countryside (ground, flora, terrain) with light-2 (light and atmosphere). **Status:** asked.

### R-156 Grow the native villages; every building has a place in the economy
- **Asked:** 2026-12-01 ~23:3x, the user: "there are also already villages - maybe we just add more fields, churches and buildings to villages and then have abbeys, taverns and mills on rivers etc. i don't want villages you can't recruit from and that don't form part of the economy" (after "lots of random buildings in the middle of nowhere - the world just doesn't look right").
- **Goal:** new houses grow the existing native villages at their edges, with more fields and a church; standalone buildings only where they have a purpose and belong to a settlement (abbeys, inns and taverns on roads, mills on rivers); no fake hamlets; random farmsteads cut or moved.
- **Design:** placement audit roadmap/audit_1201/placement.md (in progress) then a builder change; memory grow-native-villages-1201.
- **How we'll know it works:** a plan census shows every lived building tied to a native settlement and a road; no building more than N m from its village unless it is an abbey, inn or mill with its reason; the R1 ride's shots read as villages with their fields.
- **Owner:** r138-variety (land growth, house choice) with S5 (fields, roads R-154) and r134 (abbeys, inns, mills). **Status:** asked.

### R-157 The virtual playtest: find what a player would notice, without the user
- **Asked:** 2026-12-01 ~23:4x, the user: "is there any way for you to spot all of this without playtesting?"
- **Goal:** tonight's playtest findings (empty world, stray buildings, unreadable roads, no door, idle people, wheat pop-in, looks worse than native, odd voices, popups as menus) are caught before the user plays.
- **Design:** three layers. (1) Design rules as offline gates on plan data: every lived building tied to a native settlement and a road (R-156), doors reachable, every resident has work at each hour (P7), road visible-share at 50/120/250 m from eye height (R-154), people/animals/events per km of the R1 ride, no native popup reachable (D153). (2) In-run metrics: the boredom count (R-152), pop-in events (pop_view), idle-agent share, menus/popups shown, voice pace and speaker/voice mismatch. (3) The player-eye review: an automated R1 ride takes a shot every ~20 s at eye height (dawn, noon, dusk), and a reviewer (Claude subagents with vision) judges each against native battle scene and KCD2 reference shots with a fixed rubric ("would I screenshot this? what's strange? empty? purpose of each building? road readable?"), adversarially checked; output a ranked defect list with pictures.
- **How we'll know it works:** replay tonight's vc14: the virtual playtest finds at least 8 of the user's 10 notes, with no more than a few false alarms.
- **Owner:** faster-builds-2 (rides, tours, R-152) with R-140 (rules) and the relay (review rubric). **Status:** asked.

### R-158 AI Influence bridge: the two mods talk to each other well
- **Asked:** 2026-12-01 ~23:1x, the user, audit item 5: "AI influence bridge - ensuring that the 2 mods talk to each other well".
- **Goal:** with AI Influence installed, its characters know where they are in our world and what has happened (our news, deeds, jobs, sieges, roadside moments, the place they stand), and its outcomes show in our world. We still build no LLM features of our own (memory no-llm-for-now, updated).
- **Data from:** AI Influence v7.1.3's AIInfluence.Modding.dll (official modding API), BellumCivileAIIBridge as a worked example; our knowledge layer, R-126 jobs, R-150 deeds.
- **Design:** tools/design/AII_BRIDGE.md on claude/r-158-aii-bridge (audit: roadmap/audit_1201/aiinfluence.md); phase 1: context feed + place names + voice owner + no invented buildings; then outcomes back. Switch compat_aiinfluence_bridge (0).
- **How we'll know it works:** a compat run (MiniHy + AI Influence) where an NPC names the real place and a real recent event, no duplicate names or voices, no freeze per AI line attributable to us.
- **Owner:** r137-route-a. **Status:** building (2026-12-01): claude/r-158-aii-bridge d9b173bf design, 1adadd7a facts layer + glue DLL + package gate, 679d9f13 play:things_aiinfluence; compat_aiinfluence_bridge=0 (sub-switches compat_aii_context=1, compat_aii_voice_owner=1, inert while it is off; test lever compat_aii_test_talk=0); offline: xUnit 2349/2349, profile 0 problems, scratch compile clean; no game run. The talk arm's backend (the user's Player2 credits) is the user's call.

### R-159 Road traffic: people travel the roads
- **Asked:** 2026-12-01, the user: "The world definitely feels empty" and "there isn't really a clear road system"; audit 1201 item 9 (ROA-1, ALI-2, ALI-8).
- **Goal:** native villager parties shown properly, a new-game warm start so the roads are busy from minute one, then carters, villagers and pilgrims from the land simulation's trip table (1,074 trips a day, read by no code today) walking the roads; AI parties use roads from the first minute (audit item 10, ROA-4).
- **Design:** roadmap/audit_1201/roads.md and alive.md. Switches road_traffic, ai_road_warmstart (0).
- **How we'll know it works:** R-152's boredom ride shows travellers on every R1 leg; parties on roads 75 %+ in the first 20 minutes; R1 frame pair within budget.
- **Owner:** army-movement-build. **Status:** asked.

### R-160 Living letters: letters carried by a companion courier
- **Asked:** 2026-12-02 ~15:1x, the user shared Nexus mod 13463 "Nuntius: Living Letters" (FrannCC) and said: "Shall we just incorporate this concept - we have permission".
- **Goal:** "I ask my companion to carry a letter to Lord Garios; she rides out of camp, I can see her on the road; two days later she reaches him, he reads it in his hall, and she rides back with his answer - unless bandits catch her on the way." Letters stop teleporting: diplomacy, quests and news messages go by a real courier rider who can be delayed, intercepted or captured, and returns.
- **Data from:** our messengers / knowledge layer (Couriers.cs, news), road graph and traffic (R-159), native diplomacy and conversation; Nuntius as the concept (credit FrannCC per the user's permission).
- **Design:** tools/design/LIVING_LETTERS.md (12-02): four gaps over the shipped Couriers.cs (bearer = a chosen companion, letters to any met lord that do something, the answer as her conversation, capture by native captivity); dialogue only; save-safe; cut order visible reading, lords' meet, escorts. Switch living_letters (0). Relay GO 12-02: retire the bearer-party risk first.
- **How we'll know it works:** an unforced run: a letter sent, the courier seen riding, delivered, answered and returned; one intercepted; save/load mid-journey.
- **Owner:** r137-route-a (with the R-158 AI Influence bridge, so letters can later carry AI-written text). **Status:** asked.
- **Addendum 2026-12-06, anyone as a nuntius:**
  - The user: "I want to be able to send anyone as a nuntius".
  - Goal: anyone can carry a letter.
    - Your companions and your soldiers. A soldier is named for the trip.
    - Hired locals: a runner, a village boy, a pilgrim or monk, or a caravan already going that way.
    - A lord's or notable's man, sent as a favour.
  - Each kind of bearer sets its own cost, speed, risk and way of being lost: native captivity, robbery, a bribed runner, or a raided caravan.
  - You choose the bearer by talk, never through a menu. Each one is seen leaving and arriving on the roads.
  - Diplomacy's envoys (WS8 D2) draw from the same pool.
  - Design: tools/design/LIVING_LETTERS.md, "Delta 2026-12-06". Switch `living_letters_any_bearer` (1).
  - Owner: the WS8 lane (living-letters). Status: **building** (built 12-06 on claude/ws8-diplomacy-bellum, ON, with
    living_letters itself turned ON; offline tests LetterBearerRulesTests; no game run, by the user's 12-05 rule). Cut: the
    caravan carry; talking to a soldier of the column directly (a companion picks the man).
- **Addendum 2026-12-06, AI Influence's letters carried:** the user, 12-06: "I've already had approval" (AI Influence's
  author). Our bearer hands the letter to AI Influence's own delivery and carries the recipient's AI-written reply home; AI
  Influence's letters to the player come in by a rider; never two copies, none lost. Design: LIVING_LETTERS.md, "AI Influence's
  letters carried". Switch `living_letters_aii` (1). Status: **building** (built 12-06, same branch; hooks found at run time,
  each with a fallback; untested in the game).

### R-158 addendum (2026-12-02 ~18:0x): talk to everyone
- The user: "Ai influence works fine I tested it" and "You should be able to talk to all characters with ai influence".
- Goal added: every person in our world (townsfolk, workers, farm families, travellers, guards, camp men, roadside people) can be talked to through AI Influence, with a stable identity (name, trade, home, voice) and facts from our world. Owner r137-route-a; design and cost first (whether AI Influence can converse with non-hero agents).

### R-158 addendum (2026-12-02 ~18:3x): wave 1, talk the player starts
- The user: "Yes go ahead with everything for ai influence and think of other things we can do".
- Goal added: with AI Influence, people speak of the real weather and the day's work; the innkeeper's news is real; a talk can point the way, mark a place, give a lead into a standing R-126 job and offer work; our local news and the player's deeds reach AI Influence's heroes. No LLM calls of ours, and none of the user's Player2 credits spent by our runs.
- Design: tools/design/AII_BRIDGE.md "Wave 1" (ranked ideas: roadmap/aii_ideas/AII_IDEAS_RANKED.md). Switches compat_aii_veto, _weather_work, _inn_news, _point_way, _mark_place, _give_lead, _offer_work, _local_news, _deeds (all 0).
- How we'll know it works: AiiWave1Tests offline; things_aiinfluence with the switches as set: words (no request); then the user's play against the doc's nine-line checklist.
- Split out: grudges and the valley that remembers you (medieval-research, R-150); bandit toll and hailed on the road (things-todo-wild, R-147); the prisoner at the fire (siege-works).
- **Owner:** aii-wave1 (branch claude/r-158-wave1). **Status:** building (offline proof only; no run yet).

### R-161 The captain's after-battle report, voiced
- **Asked:** 2026-12-02 ~18:3x, the user: "Can there be voice lines for when your captain reports" (after "I don't want the battle menu summary", R-146's battle_summary_in_world).
- **Goal:** after a fight the captain walks up and speaks the report in a fitting voice: losses, wounded, prisoners, and the question; your order is acknowledged aloud. Mood by outcome (clean, costly, near thing); "my lady" for a woman player; a man and a woman captain voice per culture.
- **Design:** tools/design/CAPTAIN_REPORT_VOICE.md on claude/r-146-captain-report-voice 1fc0fb6e (switch captain_voice=0); whole-sentence clips, exact counts to twelve then banded; hook BattleSummary.Report() (siege-works).
- **How we'll know it works:** the battlesummary word with captain_voice=1 plays the report and the ack with lips and no crash; the voices judged by ear in the user's play.
- **Owner:** ambient-talk (R-94). **Status:** building (designed; clips after the D162 re-finish and variety job).

### R-162 A minimap in the bottom-left
- **Asked:** 2026-12-04, the user: "I think we should build a mini map that lives in the bottom left so people know where they are".
- **Goal:** a small round parchment map in the bottom-left: the player's arrow, the land, roads, rivers and settlements about, turned with the player; hidden in talk, menus and fights; a key and an off line. With R-163 B2 it also carries what quests and other mods track.
- **Data:** the baked precise map sheet and atlas (GUI/MapTextures, render_map.py --bake); WorldPlaces; VisualTrackerManager, MapTrackerManager, mod_places.
- **Design:** tools/design/MOD_MAP_UI.md (with R-163 B2, the map-UI adapter). Switches minimap, minimap_rotate, minimap_radius_m, minimap_key, mod_map_ui (all on).
- **How we'll know it works:** MinimapRulesTests, TrackedWayRulesTests and KeyRulesTests offline; then a scratch compile, and a run's shot of the bottom-left facing east, with the doc's six-line checklist.
- **Open questions:** none for the user; KCD2 has no minimap (a map and a compass), but the user asked for one.
- **Owner:** the relay's map-UI agent (branch claude/r-163-map-ui). **Status:** building (offline proof only; not compiled, no run).

### R-163 Every mod in the modlist works well in the open world
- **Asked:** 2026-12-06, the user: "make sure that all of the mods in our modlist play well with our game", then "It's not about compatibility necessarily it's about making sure that they operate well in an open world", then (goal) "carry out v2".
- **Goal:** the player meets every mod as a person, a place, a sight or a sound in the world, never as a campaign-map leftover (a menu over the world, an invisible party, a timer racing in real time, a map marker with no map).
- **Data:** the mods' own code (ModScan over every installed DLL: members, base types, Harmony targets), compat_manifest.tsv, MOD_MENUS.md.
- **Design:** roadmap/MODS_IN_OPEN_WORLD_PLAN_1206.md (shared notes; nine map assumptions A1-A9, six steps); step 1 is tools/design/OPEN_WORLD_FIT.md + open_world_fit.tsv (tools/compat/open_world_fit.py): 299 mods scored 0 x5, 1 x149, 2 x145. Work briefs: roadmap/OW_BRIEFS_1206.md.
- **How we'll know it works:** every mod at score 2 or more, the big ones at 3; a score moves only on a run id or a picture (step 5's ~10 watching runs with the full set); then the user's play with "Play Whole World + mods" loading batch 5.
- **Decisions (relay under full autonomy, 12-06):** map-only mods are turned off with a reason; ~10 watching runs; mod clocks follow our real-time pace, and the player passes time by sleeping or camping.
- **Owner:** relay (coordinates); lanes per brief. **Status:** building (step 1 done 12-06, 91d98c7b).
