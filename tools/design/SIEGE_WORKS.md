# Siege works you can see (R-136)

The user, 2026-11-29: "I want animations of our soldiers creating siege equipment machines and barricades and chopping down
trees for them". Brief: `BRIEF_SIEGE_WORKS.md` (shared notes, roadmap). Native animations and props only; new clips are parked.

**Player moment:** I ride up to the camp before the walls. In the yard a ram is two low frames on the ground, a tower one tall
frame, and men hammer at their sides and overhead while another saws at a trestle and one lifts timber off the pile. Along the
front men drive stakes before the barricades; later the palisade closes the flanks. Over the days the frames become the real
engines. I hear saws and hammers as I come near, and a foreman shouts.

Pillars: systems shown in the world; people with routines.

## What is true now (branch `claude/r-136-siege-works`, all switches at 0)

| Part | Switch | What it does | Where |
|---|---|---|---|
| 1 men at the engines | `siege_works_engines` | Each engine is raised in its own shape (`SiegeWorksPlan.EnginePieces`): stage 0 timber laid out; 1-2 native's scaffold (1.1 m high, measured: a ram's pair, one for the others; a tower's tall frame only with `siege_works_pb_yard`); 3 the engine itself; 4 built. Engines stand side by side by their widths. Men on native work spots: hammering at the side (shipyard carpenter), overhead (`sp_npc_repair_upside_set`), sawing (`sp_villager_sawing`), lifting off the pile (`sp_npc_pick_up_from_ground_set`); the rest dig the works or cut timber. Men and props change only out of view (`AlivePeople.Hidden`). | `SiegeCampVisible.ShapedYard`, `Crews` |
| 1 finished engines | `siege_works_finished_engines` | From stage 3, the native engine prefab placed bare (no script callbacks, as `NativeSettlementLoader.SetSiege` places spawners): editor markers hidden, broken parts' bodies off. | `SiegeCampVisible.Inert` |
| 3 barricades | `siege_works_barricades` | A row of stakes before each barricade as its quarter is raised (`sturgia_arena_stakes_a`), the flank palisade from 75 % (Battania's keep stakes), men driving stakes at the quarter being raised (`sp_npc_repair_set`, mallet). | `Front`, `SiegeWorksPlan.FrontPieces` |
| 5 sound | `siege_works_sound` | Each man's native foley loop at him (20 m events; started within 35 m of the player, stopped past 45 m, restarted when a finite one ends); a foreman's shout (`VoiceType.Yell`) every 25-60 s within 90 m. `workshop_wood` was rejected: it is a non-positional area ambience (max distance 100 km). | `Sounds` |
| 6 ground | `siege_camp_ground_guard` | No camp prop on a road (RoadNetwork tier) or in water over 0.2 m. | `Queue`, `OffGround` |
| 4 cap | `siege_works_max_workers` (8) | The crew cap (one man per 40 besiegers). | `SiegeCrew.WorkersWanted` |
| 2 timber | (later) | Felling at the wood edge waits for `BRIEF_TREE_FELLING.md`. | |
| PB front | `siege_works_pb_front` (with barricades) | Persistent Bannerlord's earth baskets and sacks close the 6 m holes between native's 3 m barricades (9 m spacing), each gap as the barricade closing it is raised, turned along the line. | `SiegeWorksPlan.FrontPieces(.., pb)` |
| PB yard | `siege_works_pb_yard` (with engines) | A tower rises in PB's watchtower frame (posts, a 5 m platform, a ladder; 8.5 m) at stages 1-2 instead of native's 1.1 m scaffold; PB's builder's kit (timber, rope, cloth, a stake) by every engine being raised; two PB pavises before each engine that shoots from stage 3. | `EnginePieces(.., pb)` |

### Persistent Bannerlord's pieces (the team's permission, 2026-11-29; `PERSISTENT_BANNERLORD_PIECES.md`)

`CalradiaWorldEngine/Prefabs/pb_siege_works.xml` holds five of their prefabs, copied as they are with their names kept:
`pb_buildable_earth_baskets`, `pb_buildable_earth_sack`, `pb_buildable_constructor`, `pb_deployed_pavise`,
`pb_wood_watch_tower_destroyable`. **They add no .tpac and no memory:** every mesh is native (bd_basket_a, flour_pile,
bd_sack_a-c, arabian_building_detail_a, bd_wood_c, bd_cloth_hanging_g, bd_rope_b, battania_castle_keep_wood_stake_a,
kite_shield_e, bd_cloth_stick_5m, wooden_platform_*, civilian_ladder_6m, vlandia_arena_grandstand_roof_cloth_a4), and their
scripts are native (DestructableComponent, SynchedMissionObject). All are placed bare (`SiegeWorksPlan.PlaceBare`: no script
callbacks, so they take no hits and sync nothing); the broken states (`destroyed`, the tower's `state2`) have their bodies off.
Credit: Persistent Bannerlord team, in the release credits.

Not taken, with the reason:
- `pb_buildable_trench`: the native dirt mounds already stand behind each barricade as the dug bank; theirs is a rock mesh
  (`rock_cliff_far_grass_a`) painted `ground_earth` whose size lives in its root scale (0.2, 0.2, 0.4: 28 m long without it),
  a look risk for no gain.
- `pb_siege_ladders`: their 13 prefabs reuse native's own names (`siege_ladder_6m` ...), so copying them would replace
  native's ladders in every siege; native places ladders at the assault already. Cut list: a ladder stack in the yard
  (needs the laid-down ladder's mesh axis, from `ladder_down_state`).

### Measured offline (2026-11-29, `tools/baker/native_geom.py`'s tpac reader; visible meshes, markers left out)
| prefab | x | y | z |
|---|---|---|---|
| batteringram_a | -3.00..3.27 | -4.07..4.03 | -0.02..3.97 |
| siege_tower_9m / 12m | -3.09..3.08 / -3.44..3.40 | -2.67..3.17 / -2.67..4.08 | to 11.8 / 13.4 |
| ballista_a | -0.60..0.61 | -1.24..1.28 | to 2.18 |
| castle_scaffold_a | -2.24..1.23 | -2.79..2.83 | -2.98..1.07 (child 00 is 3 m down; 01-03 are separate sides) |
| siege_barricade_a/c/d/e | about 3 m wide | | |
| pb tower frame / kit / pavise / baskets / sacks | -1.47..1.57 / -1.12..1.26 / -0.39..0.46 / -1.70..1.72 / -1.82..1.93 | -2.66..3.29 / -0.52..1.05 / -0.87..0.38 / ±0.44 / -0.63..1.17 | to 8.5 / 1.5 / 1.5 / 1.2 / 1.4 |

What this changed: the ram's footprint is now (4.1, 3.3) and the tower's (4.1, 3.5) (the ram's hammer man had stood inside
it at the old 2.0 m half width); `ScaffoldCumulative` is settled (the stages are separate sides). The trebuchet and mangonel
are skinned (their bodies are not meta meshes), so theirs stay estimates.

The rules are game-free in `Gameplay/Logic/SiegeWorksPlan.cs` (tests: `SiegeWorksPlanTests`, 187 cases; the layout checks stand
in for the R-132 inspector: pieces clear of the footprint and of each other, men clear of what they work at and facing it).
Every native id the plan names is checked by `tools/check_data.py`'s id-table section.

## Found on the way (DEFECTS.md)
- **D126:** the shipped camp names `camp_torch`, `lumberjack_sawbench`, `lumberjack_wood_pile`, `lumberjack_wood_heap_1`, which
  are HomesteadsReloaded's (an outside mod). Players never see them. The shaped yard uses native pieces.
- **D127:** `castle_scaffold_a_00..03` are children of the native prefab `castle_scaffold_a`, not prefabs. The shaped yard places
  `castle_scaffold_a` and hides the stage children above the stage. ConstructionSites and Repairs name the children too.

## Test words (one load, the relay's next batch)

On `-Naval -Module CalradiaWorldEngineMiniHy`, the town with a siege layer the batch uses (Sargot `town_V1` if its siege runs,
else `town_EN1`):

    livingnew <town> 1 siegecampaign works hours72 look30 att1200 garrison250 set:siege_works_engines=1 set:siege_works_finished_engines=1 set:siege_works_barricades=1 set:siege_works_sound=1 set:siege_camp_ground_guard=1 set:siege_works_pb_front=1 set:siege_works_pb_yard=1

`works` orders a tower, a ram, an onager and a trebuchet as native's siege screen does (`SiegeEvent.DoSiegeAction`, progress 0),
then runs the clock at x4 fast-forward (a player waiting in the siege menu) until an engine has moved a stage, at most 72 game
hours, then stands the player 35 m from the yard for 30 s. Nothing is forced until the works phase ends (after it the old test
goes on to the assault as before).

Why these words (vc12 run `20261130_072411` failed `hours12 att600`): native raises the camp's preparations first and only then
the engines, one at a time (`SiegeEvent.ConstructionTick`); at 600 men the preparations alone take ~40 game hours (13 % at h+0,
26 % at h+6), so no engine could move in 12. And over those hours Derthert's party reinforced Sargot and the garrison sallied
out (`SallyOutsCampaignBehavior`: out when the town's side is over twice the besiegers'), so the menu was the battle's and had no
"Lead an assault". `att1200` doubles the men (preparations ~twice as fast) and `garrison250` cuts the garrison, keeping the
odds far under 2x; the log prints `sally odds:` at the start, and a battle during the clock ends the test as
`WORKS void: a battle at the siege` (the siege's state, not R-136).

vc13 run 4 (`20261130_224641`) ran the old words again and sallied at once: King Derthert's 237 men, resting at Sargot's gate,
went in when war was declared (2.27x). So the test no longer depends on the words: before the siege starts it tops up the
player's army until the town's side is at most 1x (`sallymax<tenths>`, default 10; at most 3000 men added) and gives it grain
for the clock. Its line: `sally guard (test setup): ... -> ...x with N men added`. It is setup, not the step under test (the
construction and the assault).

Questions it answers (read `siege_campaign.txt`, `cwe_log.txt`, `rgl_log_errors`):
1. `WORKS an engine moved through a stage by the camp's own construction`: PASS.
2. `siege camp: ... (Ram) at stage a -> b` lines: each engine re-dressed by its stage, and only out of view.
3. The look line: men by task (`e0.0:Hammer ...`), work sounds on > 0, frames p95/p99/worst with no frame over 100 ms.
4. `siegeworks_yard.png`: is there a frame, a bind pose, a floating or sunk piece, an engine facing the wrong way
   (`EngineYaw`), a scaffold stage that looks wrong (`ScaffoldCumulative`)?
5. No "not placed" line for any R-136 prefab (the five `pb_*` included: they load from our module's Prefabs); no "the engine has no event:" line; no "would not play".
6. Do the work animations already sound without `siege_works_sound`? (Listen in the shot's audio is not possible: compare the
   `work sounds` count with the switch on and the R-94 lane's note on native work foley.)
7. `siege camp: nothing placed at (...): a road / water` lines with the ground guard on.

**D091 and D099, the second assault on the valley's ground (vc13):** add `proof fallback90` to the line above. The first
assault is held to 90 s, so it falls back and a second must follow: the case that crashed before
`siege_assault_walls_guard` (re-landed on this branch from G3's 2b73b4dd, proven by the forcing pair in run
20261117_031230). Read: `siege: an assault-walls behaviour on side ... aimed at the gate lane` (the guard acted), no
`Behavior weight could not be set` in `cwe_crash.txt`, and the second assault running. The same load is D099's first
siege on Sargot's ground.

**Part 4, the cost per worker (an on/off pair, same DLL, back to back):** the same line with `att1600` and
`set:siege_works_max_workers=8` against `set:siege_works_max_workers=40`. The look line's p95/p99/worst per arm, divided by the
difference in men (32), is the cost per worker; the cap is the largest that keeps p99 under 33 ms and no frame over 100 ms.

## Risks (what could still sink it) and the check that retires each
- Nobody has seen a siege on the valley's ground (D099): the run may fail before the camp is seen. Retired by the run itself.
- A bare native engine might show a bind pose or its markers (`icon_man`). Shot 4; fallback: `siege_works_finished_engines=0`.
- PB's pieces placed bare: does the watchtower frame read as a tower being raised, do the gabions close the line, do the pavises face the walls (`PaviseYaw`)? Shot 4; fallback: their two switches at 0.
- The trebuchet's and mangonel's footprints are estimates (skinned, not measured). Shot 4.
- The foley may double the animations' own sound. Question 6.
