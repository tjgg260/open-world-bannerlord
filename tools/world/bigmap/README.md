# Bigger map: step 0 and step 1 tools (tools/design/BIGGER_MAP_PLAN.md)

Assumed until the user decides otherwise:
- 1.5x scale (78 km, 16 x 16 nodes of 4,884 m);
- mountains only wider (heights unchanged);
- one scene, no loading screens.

Everything here is offline unless marked **(game slot)** or **(build lock)**. No new engine hooks: the in-game probe uses
public engine calls and two documented data reads (the PhysX height scale, the atmosphere season).

## What exists

| tool | what it does |
|---|---|
| `tools/world/terrain_budget.py` | offline: today's terrain, weights, navmesh and VRAM from a built scene's xscene, projected for a scale and per-category node levels, checked against the engine limits |
| `tools/memprofile.ps1` | outside the game: private, working set, GPU dedicated / shared per process every 2 s, tagged with the latest cwe_log milestone; CSV + peaks by milestone |
| `src/Gameplay/Playtest/MemProfile.cs` | inside the game (opt-in `memprofile.txt`): at 5 / 30 / 120 / 300 s, process memory, terrain nodes and vertices per node, navmesh faces, agents, PhysX height scale (H1), season (W2); `memprofile.txt=quit` ends an autotest run after the last report |
| `tools/world/bigmap/weight_experiments.py` | makes the W1 and W2 test scenes from a built world (offline, reads the source scene) |
| `tools/world/bigmap/profile_build.py` | runs a world build and records the RAM of its whole process tree by printed stage |
| `tools/navmesh/grid_mesh.py` + `build_native_scene.py --navmesh-arrays` | the scene navmesh grid in NumPy arrays: byte-identical navmesh.bin (`tools/navmesh/test_grid_mesh.py`), ~145 B a face held instead of ~850, ~40x faster |

## Step 0: measure (game slot)

One run per scene, one game at a time, through the runner. Start the sampler first, in the background:

```powershell
powershell -File tools\memprofile.ps1 -Out C:\Users\tjgg2\AppData\Local\Temp\cwe_runs\mem_naval_full.csv -Seconds 900
powershell -File tools\run_autotest.ps1 -Mode "explorenative cwe_naval_full" -Naval -RunFiles "memprofile.txt=quit" -TimeoutSeconds 600
```

`explorenative` loads the world scene alone: no campaign, so the numbers are the scene's own. For the whole game on
top, run `-Mode "livingnew town_EN1 1 play:harmony" -RunFiles "memprofile.txt=1"` the same way.

What to read:
- the cwe_log `memprofile` lines, or `memprofile_<scene>.txt` in the module folder: terrain vertices, navmesh faces,
  height scale, season;
- the CSV summary: peak private and GPU dedicated, and the climb at each milestone (scene load, first frame, settlements).

H1 is answered by the `physx height scale` line: "fits, N m spare" or "WRAPS".

## W1 and W2 (offline to make, game slot to measure)

```powershell
python -I tools\world\bigmap\weight_experiments.py "C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaWorldEngine"
```

This writes `SceneObj/cwe_w1_mixed` and `SceneObj/cwe_w2_seasons` (navmesh hard-linked; about 0.4 GB of disk in all)
and `cwe_w_experiments.txt` with each scene's expected effect. Measure each like step 0, with
`-Mode "explorenative cwe_w1_mixed"` / `"explorenative cwe_w2_seasons"`, and compare GPU dedicated memory against the
step-0 run of `cwe_naval_full`. Afterwards, `--remove` deletes both scenes.

- **W1:** 98 land nodes (a checkerboard) carry their weights at level 7 instead of 9 (918 slices). Vanilla already
  mixes weight levels across nodes (73 shipped scenes, e.g. battania_town_b 4..8; never within one node), so the scene is
  valid. About **-300 MB VRAM** means the engine keeps an array per slice size: sharp land nodes and coarse far or sea
  nodes then save real memory. No change means it upsamples everything to the largest size: mixing buys detail
  placement, not memory.
- **W2:** every node's summer mask keeps half its layers; the other seasons keep them all. Loaded in summer: about
  **-300 MB** (and the dropped layers vanish) means slices follow the loaded season; no change means they follow the union
  of seasons.

The opt-in texture-array trace (`texarray_trace.txt`) would show the slice sizes directly, but it is an engine hook.
Use it only if the coordinator clears it; the VRAM comparison needs none.

## Step 1: the builder in the laptop's RAM

1. **Find the peak (build lock):** wrap the next full `cwe_naval_full` build in the profiler:
   ```
   python -I tools\world\bigmap\profile_build.py --out naval_full_build.csv -- python -I tools\world\build_native_scene.py <module> cwe_naval_full <the usual flags>
   ```
   The summary lists the peak private memory of the builder and its painting workers by printed stage.
2. **Navmesh, ready:** `--navmesh-arrays` holds the scene grid in arrays and gives the settlement bake array lookups
   instead of whole-map vertex and edge dicts. The output is byte-identical by construction, and the unit test checks it
   on synthetic grids with lakes, cliffs, a border group, NMG8 and NMG9, and bake-style appended faces.
   - The A/B check on a real build: build once with and once without the flag into two scene names, then
     `fc /b` the two navmesh.bin.
   - The world session runs that, since it owns the builds. The bake deletes and rewrites the module's runtime
     `cwe_s_*` / `cwe_b_*` prefabs, so never run a test build next to the live world.
   - Measured offline: the old grid costs about 850 B a face held (1.1 KB at peak), about 60 s per million faces to build
     and 30 s to write. A 2.07 M-face grid as arrays takes 2.9 s and about 145 B a face.
3. **Next, by the profile:**
   - the settlement navmesh pieces (authored faces read as dicts by nmg.read: the same cost per face);
   - the whole-map rasters of the height and blend passes. At 1.5x with level-9 nodes the vertex grid is 8,193² (about
     270 MB per float32 array); the passes keep about a dozen of them.
   - flora and ground painting already run per node in worker processes.

## Numbers so far (offline)

`python -I tools\world\terrain_budget.py --scale 1.5 --levels sea=5,coast=9,hilly=9,rugged=9 --navmesh-coarse 0.6`:

| | today (52 km) | 1.5x (78 km) |
|---|---|---|
| nodes | 16 x 16 @ 3,256 m | 16 x 16 @ 4,884 m |
| height spacing | 12.7 m | 9.5 m (land), 153 m (open sea) |
| weight slices / material texel | 1,900 / 6.4 m | 1,900 / 9.5 m |
| private (projected) | 17.2-18.1 GB | 17.6-18.5 GB |
| GPU dedicated | ~5.1 GB (measured on a running test) | ~5.4 GB |

Weights at level 10 (6.4 m texels at 1.5x) would add about 2 GB of VRAM: about 7.4 GB of the RTX 4070 Laptop's 8 GB.
W1 decides whether only the land nodes can have it.
