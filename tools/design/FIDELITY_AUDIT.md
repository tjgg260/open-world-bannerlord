# Fidelity audit: ten native-vs-world pairs

The user's question (2026-10-25): "How can we have it so that the game literally looks exactly like native but stitched
together". This audit measures the gap. The performance lane shoots ten pairs with the pair harness (tools/pairs), native's
own scene and our world at the same eye, camera and hour. The Looks lane (S2) then ranks every difference from the
images and maps each one to a lever in LOOKS_AT_60.md.

All spots are in tools/pairs/pairs.tsv and their frames in tools/pairs/frames.tsv (both added 2026-10-25). Settlement
spots are in native scene coordinates, so they survive a world rebuild. Only the frames need recomputing.

## The ten spots

| # | Request id : spot | Where | Native counterpart | Main questions |
|---|---|---|---|---|
| 1 | town_EN1 : gate | Epicrotea, on the approach road 30 m out, over the bridge at the gatehouse | empire_town_g (native town) | settlement-edge seam, ground, fog and grade at distance |
| 2 | town_EN1 : market | Epicrotea market square, looking south over the notables' square and stalls | empire_town_g | ground plates, light in the open, people and props |
| 3 | town_EN1 : alley | a narrow street 20 m north of the market, looking down it (new) | empire_town_g | baked light (row 19), dark corners, SSAO vs GI |
| 4 | town_EN1 : hall_door | 8 m in front of the lord's hall gate guard, looking at the hall door (new) | empire_town_g | baked light under arches, shadows, colour grade |
| 5 | town_EN1 : harbour | the quay under the north-west sea wall (the coast) | empire_town_g | water, shore blend, sea fog, reflections |
| 6 | town_B4@gate : gate | Seonon at sp_outside_near_town_main_gate, the outer gate 28 m away (new) | battania_town_b | a Battanian town edge: seam, forest backdrop, grade |
| 7 | castle_EN9 : gate | empire_castle_g, 30 m out along the gate axis, looking back (new) | empire_castle_g | castle on a hill: LOD, shadows, terrain seam |
| 8 | town_B4@bt046 : forest | S5's forest_road spot (21379, 24853) | battle_terrain_biome_046, at its battle centre | forest density, undergrowth, light through canopy |
| 9 | town_B4@bt033 : forest | S5's forest_edge spot (21145, 24379) | battle_terrain_033, at its battle centre | forest edge, ground layers, grass |
| 10 | town_EN1@bt031 : field | a field 800 m south of Epicrotea (25647, 24697) | battle_terrain_031, the map's own battle scene there | open country: ground, grass, far views, fog |

Notes on the choices:

- **The forest scenes:** the campaign map names battle_terrain_biome_028 at both forest spots, not 046 or 033. The plan
  keeps the coordinator's 046 and 033. If either pair is unclear, add biome_028 as the scene native would really load
  there.
- **The field:** around Epicrotea the map mostly names a steppe scene (battle_terrain_biome_048). The nearest plain field
  is battle_terrain_031, which the map names for at least 150 m all round the spot.
- **New eyes** were placed from the harvest (entities and heights), clear of physics bodies. The battle-terrain eyes are
  written "g+1.7": 1.7 m above the ground under them, read in game in each half. Their frames are hand frames that put
  the native battle centre on the world spot, turned so both look the same way.

## How to shoot them

Four runs, each short. Hours 09:00 and 18:00: a high sun shows ground and colour, a low sun shows light, shadows and
fog.

```
.\tools\pairs\run_pairs.ps1 -Requests "town_EN1:gate:9;town_EN1:market:9;town_EN1:alley:9;town_EN1:hall_door:9;town_EN1:harbour:9;town_EN1:gate:18;town_EN1:market:18;town_EN1:alley:18;town_EN1:hall_door:18;town_EN1:harbour:18"
```

```
.\tools\pairs\run_pairs.ps1 -Requests "town_B4@gate:gate:9;town_B4@gate:gate:18"
```

```
.\tools\pairs\run_pairs.ps1 -Requests "castle_EN9:gate:9;castle_EN9:gate:18"
```

```
.\tools\pairs\run_pairs.ps1 -BattleNative -Requests "town_B4@bt046:forest:9;town_B4@bt033:forest:9;town_EN1@bt031:field:9;town_B4@bt046:forest:18;town_B4@bt033:forest:18;town_EN1@bt031:field:18"
```

Harness changes this needs (S2, 2026-10-25, compiled, not run):

- **Tagged ids:** "town_B4@gate" is a second frame and spot set at town_B4. town_B4's plain id already holds S5's
  identity frame for the countryside spots. The runner starts the run and waits for streaming at the part before '@'.
- **Ground-relative eyes:** scene_z written "g+1.7" in pairs.tsv.

Open risks for the performance lane:

- **Battle half:** the custom-battle native half (-BattleNative) had never been launched; the "never rendered" note
  meant no run of it exists (the first pair run, 20261024_151552, was a hand-started world half). Fixed offline
  2026-10-25, not yet run: it now finishes the deployment phase itself, uses no upgrade levels on a battle terrain, and
  the runner launches it once per scene and hour. Run 4 is its first run: check its first launch before trusting the set.
- **Castle half:** the native half enters the settlement's town centre (NativeCeiling.EnterTownCentre). Whether that
  works for a castle is unverified. If it fails, use -BattleNative for the castle too.
- **The 2x map:** the frames are for cwe_naval_full. If the x2 world is deployed when you shoot, rerun
  settlement_frames.py for town_EN1, town_B4 and castle_EN9. Then recompute the three battle frames from the spots' x2
  world positions with the same rule: theta = native yaw - world yaw, and (tx, ty) = world spot - R(theta) . native
  centre.

## What to compare at each spot

Score each item 0 to 3 per pair: 0 identical, 1 visible only side by side, 2 visible at a glance, 3 breaks the scene. Note
the cause in a few words.

| Item | Look for | Spots where it matters most |
|---|---|---|
| Ground | the layer textures and their blend, paving, dirt, straw, mud; tiling; plates vs native terrain; decals | 1, 2, 6, 9, 10 |
| Light | ambient in shade and under arches; bounce light; how dark the corners are; exposure | 3, 4, 2, 7 |
| Fog and colour grade | fog start and density at distance; haze colour; the grade (warmth, contrast, saturation) | 1, 5, 6, 10 |
| Flora density | grass height and cover; undergrowth; tree count and kinds; bare patches | 8, 9, 10, 6 |
| LOD and pop | objects or trees at low LOD that native shows at high; anything appearing or missing at range | 1, 6, 7, 10 |
| Shadows | sun shadow reach and softness; contact shadows; static vs dynamic shadow mismatch | 4, 7, 1, 8 |
| Settlement-edge seams | the line where native ground meets ours; height steps; colour steps; floating or buried props | 1, 6, 7 |
| Water (spot 5) | shore blend, foam, reflections, sea fog | 5 |

## The deliverable

From the images, S2 writes a ranked list: each difference, its score at each spot, the system that causes it, and the
LOOKS_AT_60 row that fixes it (or a new row). Ranked by the score summed over spots, so the biggest "not identical" items
come first. That list decides the order of the looks work after the gameplay focus.
