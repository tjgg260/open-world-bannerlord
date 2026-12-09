# Sargot photo route: native vs world

The user's feature freeze (2026-10-26): "Let's polish Sargot." Sargot is town_V1 (Vlandia), native scene vlandia_town_e,
on Right Whale Bay. This route shoots Sargot and the land around it as native shows it and as our world shows it, at the
same eye and hour, so every difference can be ranked and fixed. It is the same harness and checklist as
FIDELITY_AUDIT.md.

All spots are in tools/pairs/pairs.tsv and their frames in tools/pairs/frames.tsv (added 2026-10-26).

## Sargot's frame

settlement_frames.py on cwe_naval_full recovered town_V1's placement from 2,246 matched props. The fit is within 0.10 m
horizontally and 0.83 m vertically: theta 100.52 degrees, dz -254.66 m. The world's fine heights at four Sargot spots
match the native scene's own heights plus dz exactly, which confirms the frame.

## The town (seven spots, native scene coordinates)

Placed from the harvest (entities and 1 m heights), each eye 1.7 m above the ground and clear of physics bodies. The
first native run (09:00) showed market, main_street and alley inside or against structures and walls_300m outside the
scene: those four were re-placed on native's own navmesh (rasterised at 1 m), at least 4 m from its edges, 6 m from
awnings and other overhead pieces, 4 m from any entity's origin, facing the longest clear view (the market toward its
stalls), and walls_out inside the 13-point soft border.

| Spot | Where | Eye (scene) | Yaw |
|---|---|---|---|
| gate_out | sp_outside_near_town_main_gate, the outer gate 22 m away | (1439.6, 1537.2) | 229 |
| gate_in | 22 m inside the outer gate, looking into the town | (1406.4, 1508.6) | 229 |
| main_street | a street 4 m clear of the navmesh's edges, an 80 m view along it | (1391.0, 1445.0) | 20 |
| market | open ground 6 m clear, 6 m from any awning, looking across to the stalls | (1220.0, 1377.0) | 120 |
| hall_door | 8 m in front of the lord's hall gate guard, looking at the hall door | (1293.4, 1413.6) | 243 |
| alley | a lane 5 m clear of the navmesh's edges, an 80 m view down it | (1299.0, 1496.0) | 60 |
| walls_out | 134 m out along the gate axis, inside native's soft border, looking back up at the walls | (1524.6, 1610.5) | 229 |

Sargot's native scene has no sea (its water level is -100) and no docks; port_ramp is a street ramp. So the bay edge
has no native counterpart in the town scene, and it is in the countryside set below.

## The countryside (six spots within 4 km, world coordinates)

Rules (2026-10-27):
- **Clear ground.** Every world spot except road_in stands at least 400 m from any settlement's own ground (its outer radius in
  native_settlements_cwe_naval_full.tsv, castles, villages and hideouts included). On a settlement's ground the world
  shows that settlement's own scene and flora, which the battle terrain cannot match (S1, S5).
- **The pairing.** Each spot is paired with the battle scene the campaign map names there (battle_index).
- **Its own native camera.** The native camera is placed inside that scene by the same view type: open flat ground with
  the longest clear view for field and village; just outside the painted forest layer, looking in, for forest_edge; 25-45
  m from the scene's water, looking out, for coast; the highest ground with a long view for hill_view. Search: the
  scene's harvest heights, flora.bin and its forest layer, within 380 m of the battle centre. The frame's theta turns that
  view onto the world spot's (theta = native yaw - world yaw).
- **Before 2026-10-27,** every spot of a scene used the battle centre with similar yaws. field and forest_edge (both
  biome_034) and coast and hill_view (both 003) were near-identical native shots.
- **Eyes** are 1.7 m above the ground ("g+1.7"), read in game.

| Spot | World spot, yaw | From Sargot | Native scene and camera | What it shows |
|---|---|---|---|---|
| road_in | (15194, 21305), 136 | 840 m | battle_terrain_biome_012 (911.8, 894.0), 136 | the approach on the gate axis, looking back at the gate. An exception (coordinator, 2026-10-27): it stands on castle_village_V7_2's ground (60 m from its centre), and it is the gate approach the user rides every time. On village ground: judge ground and flora loosely against the battle scene |
| village | (15835, 21483), 345 | 780 m | battle_terrain_003 (335.6, 700.6), 100 | castle_village_B1_2 across open ground from 470 m beyond its own ground, 447 m clear. Sargot's own village_V1_2 cannot be seen from 400 m clear: a 30 m ridge stands in the way |
| coast | (16877, 18349), 190 | 2.6 km | battle_terrain_020 (829.2, 248.0), 130 | the bay edge, 40 m inland, looking out over 600 m of open water; 418 m clear of hideout_seaside_11 |
| hill_view | (17648, 22449), 228 | 2.55 km | battle_terrain_003 (930.8, 642.8), 270 | the highest ground 1.2-4 km out (177 m) with a clear line back to Sargot; 401 m clear of castle_B2 |
| forest_edge | (12679, 19206), 90 | 3.4 km | battle_terrain_020 (739.2, 468.0), 60 | outside a stand of the campaign map's own trees (52 round it), looking in; 427 m clear of village_V7_2. OUTSIDE the stamp pilot: old rules, for comparison (3.44 km out, past the pilot's 3 km radius and its 3.3 km fade: campaign forests, the Mountain rule and slope rock, no tile flora) |
| field | (17173, 20584), 90 | 1.4 km | battle_terrain_biome_034 (1289.4, 1118.0), 10 | low farmland, level and open for 600 m, no map trees within 250 m; 569 m clear of castle_EW5 |

Replaced:
- coast (15284, 20116) and village (14957, 19892) stood on village_V1_2's ground.
- hill_view (17829, 22756) stood 51 m inside castle_B2's ground.
- forest_edge (17879, 21806) stood 129 m from hideout_forest_6's ground.
- field (14460, 19202) stood on castle_village_V1_1's ground.

Notes:
- **Road:** there is no road file in the module, so road_in assumes the road leaves along the gate axis. That is how the
  builder turns a settlement: it matches the map's gate direction. Check the road is in the shot.
- **Forest:** the battle scenes' trees are mostly painted forest-layer flora (biome_034 has no flora.bin trees at all), so
  the native forest edge is found from the scene's forest layer. The world's forest edge comes from the campaign map's
  own trees (Main_map flora.bin).

## How to shoot them

Hours 09:00 and 18:00. The rock pilot, far shells and terrain ring are held off until their fixes land: run_pairs now
takes `-Set key=value` for both halves.

The town (native town half and world half):

```
.\tools\pairs\run_pairs.ps1 -Set rock_pilot=0,far_shells=0,terrain_ring=0 -Requests "town_V1:gate_out:9;town_V1:gate_in:9;town_V1:main_street:9;town_V1:market:9;town_V1:hall_door:9;town_V1:alley:9;town_V1:walls_out:9;town_V1:gate_out:18;town_V1:gate_in:18;town_V1:main_street:18;town_V1:market:18;town_V1:hall_door:18;town_V1:alley:18;town_V1:walls_out:18"
```

The countryside (native battle half, one launch per scene and hour; world half):

```
.\tools\pairs\run_pairs.ps1 -BattleNative -Set rock_pilot=0,far_shells=0,terrain_ring=0 -Requests "town_V1@road_in:road_in:9;town_V1@village:village:9;town_V1@coast:coast:9;town_V1@hill_view:hill_view:9;town_V1@forest_edge:forest_edge:9;town_V1@field:field:9;town_V1@road_in:road_in:18;town_V1@village:village:18;town_V1@coast:coast:18;town_V1@hill_view:hill_view:18;town_V1@forest_edge:forest_edge:18;town_V1@field:field:18"
```

Like for like (2026-10-26, after the first run):
- **Wall level.** The town half sets Sargot's fortifications to level 3 before its town centre opens, matching the
  builder's VARIANT level_3 (the first run shot native at level 1). "pairwall:N" picks another level; "pairwall:-"
  keeps the campaign's.
- **The sun.** The native half writes its sun direction per shot (`pair_<...>_native.sun`). The world half then forces
  that sun, turned by Sargot's frame (theta 100.5 degrees), so the same walls are lit from the same side. Native's
  09:00 sun comes from the town's east; our clock's 09:00 sun falls about 120 degrees round in the town's frame. The
  world's "time of day 7.94" is the director's light-curve hour, not a wrong clock. "pairsun:-" uses the clock's sun.
  The native half must run first, as run_pairs does.

Risks for the run:
- **Battle half:** the custom-battle native half was fixed offline on 2026-10-25 and has not run yet. Check its first
  launch.
- **Town half:** the native half enters Sargot's own town centre (NativeCeiling.EnterTownCentre). The world half starts
  the campaign at town_V1.

## What to compare

FIDELITY_AUDIT.md's checklist and 0-3 scores: ground, light, fog and colour grade, flora density, LOD and pop-in,
shadows, settlement-edge seams, and water at the coast. The output is a ranked list of differences, each with the
system that causes it and its fix.
