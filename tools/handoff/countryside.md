# Countryside lane (S5): the Kingdom Come 2 countryside, Battania first

Brief: tools/handoff/BRIEFS_2026-10-24.md section S5; design: tools/design/PLAN_LOOKS_FIDELITY_KCD2.md section 4; the
loop: STATE.md "Next" item 5 (Seonon - Mag Arba - Andurn - the stream crossing south-east of Seonon's gate).

## What the builder does now (branch claude/s5-countryside-a146af)

`build_native_scene.py --countryside all|<ids>` runs tools/world/countryside.py after the rivers and bridges, on the final
heights, in scene coordinates:

| rule | where it comes from | what is placed | streams as |
|---|---|---|---|
| work sites | each village's production (settlements.xml village_type -> countryside.PRODUCTION), 250-900 m out on the kind's ground (quarry 18-35 deg, mine 22-40 deg rock, clay pit flat by water, lumber and charcoal in map forest, fish huts on a shore, salt works flat near the coast, olive and vine rows on gentle slopes, folds and horse lines on open flats); a wilderness.py working_site row is kept where it passes | native prop layouts (countryside.LAYOUTS), fence rings round folds and horse lines; a footpath (tier-3 painter segment) from the village gate; native_worksites_<world>.tsv rows for WorkSites.cs (quarry, mine, clay, lumber, charcoal) | cwe_cs_<ix>_<iy> units (512 m cells) -> tile_c<ix>_<iy> packs |
| forest floor | the campaign map's tree cover > 0.5 per 60 m cell, hashed | fallen logs (log_pine_*, log_beech_* by species), stumps and broken trunks (forest_ruinous_*), mossy rocks in Battania, Sturgia and Nord (nord_mossy_*, rock_new_green_*), brushwood; off roads, water, settlements, slopes over 22 deg | units |
| river banks | river_data lines in scope, every 12 m, first dry point out from the water | flora_reed_a/b, stone_pile_d/e, a log now and then | units |
| fords | a T2/T3 crossing a river line within the band with no bridge within 60 m | a pebble bed (painter segment, surface pebbles, half the water width + 6 m each way), stepping stones across the water (nord_small_rock_* / terrain_rock_small_*2) seated at the water line, puddles at both banks | units + the terrain weights |
| roads | road_decals.py: the whole network (REACH None), 8 m pieces on T1/T2, two ruts (0.55 m, 14 m pieces, 0.75 m off centre) on T3 and footpaths; none on the fords' beds | cwe_road_decals | the nearest settlement's pack within 2 km, else tile_d<ix>_<iy> units |
| milestones | every 1,480 m along each T1 segment, alternating sides, 5.5 m off | cwe_milestone_empire (runtime asset, custom_assets_<world>.tsv) | CustomAssets.cs (2.5 km) |
| signposts | **the runtime's** (Gameplay/Roads/Signposts.cs: bd_pole_3m with shop_sign boards at every junction of 3+ roads and every gate, readable, lettered from the road graph; battle_settings `roads_signposts`, default 0). The builder's rule (cwe_signpost + native_signposts tsv) is written but off (countryside.SIGNPOSTS) so posts are not doubled | - | - |
| fences | T3 tracks within 400 m of a village, both sides, 45 % of 40 m runs by hash, 4.5 m off; pieces at their measured pitch (fence_old_a5 3.08 m Battania/Sturgia, fence_a 5.47 Vlandia, fence_old_a4 3.18 Nord, fence_empire_a 5.77 Empire; Aserai and Khuzait none) | native fence prefabs | units |
| viewpoints | a road's crest 12 m above both its segment ends, gentle ground | a log bench facing the drop and a cairn, 6 m off the road | units |
| scenery | wilderness_sites rows without a runtime asset: ruins (Battanian ruinous walls and stone heaps), shielings (Battanian tents with a fence ring; Sturgian and Nord huts), the Battanian hermitage (a stone circle) | native kitbashes (countryside.SCENERY) | units |
| mills | wilderness.py: a village's watermill only at a river within 1,200 m (14 m off the centre line); wild_build snaps the wheel onto the bank; Battania keeps native's battania_watermill (placement.tsv) | - | wild_build |
| forest calibration | native_ground.py: trees_conifer = biome_044's spruce_mix 25 + battle_terrain_z's spruce_forest and aspen at 0.3 (~40 per layer unit, an aspen share); forest edges (outer ~45 m and glade rims) thinned to a third; forest_floor as before (battle_terrain_L's understorey: ferns, flora_green, shrubs, dry plants) | ROLE_VERSION 7 | terrain layers |
| forest gate | ground_stats.py: the forest overlay compared with the mean of the native forest_density="High" battle scenes (battle_terrain_001, 004, k, h), rows "forest in <scene>" | - | - |
| relief | tile_relief.py (S1 handed the stage to S5, 2026-10-24): battle tiles' 1 m heights minus their 12.7 m box average, blended between tiles like the ground painter, scaled by the coarse slope class (flats 0.5, hills 1.0, 10-22 deg 1.3), faded at settlements (outer + blend + 30 m, 120 m ramp), inside road corridors, under water and on the beach, clamped to +-AMP; a build_cache stage per node; `--tile-relief 1.5` | terrain_fine_<world> (fine_heights.write relief=) | TerrainLod ring |

Streaming: stream_settlements.py cuts cwe_cs_* and far road decals into units of their own ("tile_c*", "tile_d*"); the
loader takes any "tile_" id as a unit. countryside.budget_report prints the total and the busiest 1 km square.

## Pitfalls met
- The whole-map world has its origin at 0, so world and scene coordinates coincide there and nowhere else. The pilot
  mixed them; the map-wide rules convert at the plan's edge (countryside._At). Smoke-test on the mini world
  (Modules\CWEShadowS5, cwe_mini5: 5x5 nodes round 26048, which covers the Seonon loop).
- Relief amplitude: until the near navmesh is rebuilt from the fine grid (Phase 0, S1), agents stand on the coarse
  ground; the clamp (1.5 m) keeps the fine relief within a step. Raise it with the navmesh.
- The water fill leaves most upper-reach bodies out ("rim more than 3 m below their level": 41 of 43 in the Seonon window), so
  the streams the roads cross are mostly dry beds with a pool here and there; the fords and reeds follow the fill's water,
  so a dry bed gets neither. The rivers lane owns the fill.
- ground_stats on the deployed world needs ~6 GB free RAM for terrain.bin (MemoryError while the game and a build ran).

## The three eye-height shots for the coordinator's pairs (world metres = scene metres in cwe_naval_full)

For the pair harness's world half (tools/pairs; frames.tsv row `world` with the identity frame, theta 0, tx 0, ty 0, dz 0,
scene battle_terrain_026 for the native half if wanted; pairs.tsv rows below: eye = ground + 1.7 m, yaw = compass bearing
clockwise from +Y, pitch -4, fov 60). Request `world:forest_road:15;world:forest_edge:15;world:ford:15` with -SkipNative.

| spot | eye x, y, z | yaw | what it shows |
|---|---|---|---|
| forest_road | 21379, 24853, 173.6 | 211 | the Mag Arba track 700 m from Seonon's gate inside the forest (map cover 0.81): ruts, the forest floor, the trees at native density |
| forest_edge | 21145, 24379, 154.9 | 103 | the Andurn track where the forest ends (cover 0.28 -> 0.12 over 150 m), looking back east into it: the thinned edge, logs and stumps |
| ford | 22480, 23650, 90.3 | 190 | the T2 road towards Rhemtoil 30 m before the ford at 22473,23618 (the stream's water body south of the dry bed at 22511,24138): the pebble bed, stepping stones, puddles |

Eye heights are build 37's fine ground + 1.7 m (the harness seats the player, not the camera). The rows are in tools/pairs/pairs.tsv
and frames.tsv (frame `town_B4`, identity, so the world half starts at Seonon).

## G5, the living countryside (BRIEFS_LIVING_WORLD.md; from 2026-10-24 21:25 built without game runs)
- **Built, on:** the countryside map-wide (build 40); workers at every production site (WorkSites.cs kinds quarry, mine,
  clay, lumber, charcoal, salt, fish, vines, olive, fold, horses, hunters); roads_ai=1 and roads_speed=1 (campaign
  parties path along the road graph and gain the road bonus); roads_signposts=1; the Empire highways' roadside tree
  line; the 15-mesh layer cap (the sheet fix) and the forest grass.
- **Build 41 (S1, deployed 21:58):** all of the above in the world; largest layer season 12 meshes; 234 work sites, every
  one with workers (36 fish huts, 46 folds, 27 horse lines, 20 olive groves, 19 mines, 17 clay pits, 16 each lumber,
  charcoal and vineyard, 12 salt works, 9 hunters' camps); censuses clean.
- **What the user should try:** ride from Seonon's gate west along the track to Mag Arba and Andurn (forest floor,
  ruts, fences, the lumber and charcoal camps with their workers by day), back and south-east on the Rhemtoil road past
  the hillfort to the fords; read the signpost at the first junction; watch the caravans and villagers keep to the road
  (roads_ai); then the Marathea-Epicrotea highway for the milestones and the tree line.
- **Switches to turn off if the playtest finds a fault:** roads_ai, roads_speed, roads_signposts (battle_settings.txt);
  the countryside props are world data (a build without --countryside removes them).

## State (2026-10-24 evening)
- Branch claude/s5-countryside-a146af at b7f4fb7 = S1's build-37 branch (main 8ef0b0f) + the countryside, relief, decals,
  gate and profile changes. Smoke-built four times on the Seonon mini world (Modules\CWEShadowS5, cwe_mini5): 7 fords from
  the fill's water, 26 work sites, 3,171 fence pieces, 764 logs, 367 stumps, 511 mossy rocks; 5,790 props in 212 units;
  relief in 14 of 15 land nodes at median 0.2 m; the gate's forest rows at tree 14-21 against native 16.5.
- Next: S1 runs the one full build with -RoadDecals -Extra "--countryside|town_B4|--tile-relief|1.5"; then the three
  world-half pair shots, float_scan and the ground gate on the built world; then --countryside town_B4,town_EN1 (Epicrotea's
  farmland on the same rules) and --countryside all with the gates (counts per km2, float probe, island census, three
  random pairs per culture).
- Map-wide check (mini world, 265 km2 window, --countryside all, 2026-10-24 20:40): 14,515 props in 659 units (55 per km2;
  busiest 1 km square 524), 64 work sites, 8 fords, 6,809 fence pieces, 92 scenery sites, 35k decal pieces; whole-map
  estimate about 77k props in 3,500 units and 300k decal pieces, all streamed. The build runs the same flags with
  `--countryside all`.
- **Build 40 (S1, 2026-10-24 20:11-20:39, deployed): the countryside map-wide.** 234 work sites from the villages'
  production (80 of them with workers: 16 charcoal, 17 clay, 16 lumber, 19 mine, 12 quarry), 18 fords, 113 milestones,
  18,048 fence pieces, 25 viewpoints, 90 scenery sites, 121,878 decal pieces along the whole network; 48,061 props in
  1,973 streamed units (busiest 1 km square 537); tile relief in 51 of 52 land nodes; the refreshed wilderness table
  (673 sites, 11 river mills). Censuses clean. Build time 25 min (incremental); lowest free RAM 3.7 GB.
- **Ride A on build 40 (2026-10-24 21:10, profile defaults, roads_ai off):** Seonon gate -> Mag Arba -> Andurn -> Seonon
  -> Swenryn in straight lines, 2,811 m at 12 m/s (3.9 min): 13 land parties within 300 m, 11 on a road (two lords of
  155 and 105, three caravans, Mag Arba's villagers, two patrols, three looter bands, one lord off the road); up to 304
  men walking within 300 m at once. Frames per 30 s window: 320 of 1,009 over 33 ms at the gate (worst 110 ms), 50-93
  of ~1,300 in the forest (worst 70-142), 221-272 of ~1,050 back near Seonon (worst 182-349); private 17.5 -> 18.2 GB.
  The log is clean: 80 work sites loaded, signposts found, countryside units unpack in 3-80 ms. Test: `livingnew
  town_B4 1 ridetour:5,12 rideroute:town_B4,village_B4_3,village_B4_2,town_B4,village_B4_4 ridemeet`.
- Open: the dry stream beds (the water fill, rivers lane); Seonon's 18 roots on its dropped outer mesh (S1); the near
  navmesh still on the coarse grid (relief clamp 1.5 m); forest GPU cost at a forest edge to be measured by pair (S3).
