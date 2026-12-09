# Natural assets: the Poly Haven pilot (2026-10-25)

The user wants the game to look as good as possible and run as smoothly as possible, with nicer natural assets
(grass, stones, trees, flora). This is the pilot: five scanned rocks and two ground textures, CC0, from polyhaven.com
("You can use our assets for any purpose... You do not need to give credit... You can redistribute them",
polyhaven.com/license). Nothing beyond this set without asking.

## The set (`polyhaven_pilot.tsv`, 28 files, 361.8 MB, 2k)

| Poly Haven asset | ours | for | size (Poly Haven, mm) | scan polygons | LODs (triangles) | flora class | texture | download |
|---|---|---|---|---|---|---|---|---|
| `boulder_01` (Rico Cilliers) | `cwe_rock_lichen_boulder` | Battania forest floor | 1273 x 1831 x 1004 | 123,976 | 4000 / 1500 / 500 / 150 | medium | 2048 | 63.7 MB |
| `rock_moss_set_02` (Kless Gyzen) | `cwe_rock_moss_1..n` (split into its rocks) | Battania forest floor | 8278 x 3410 x 1368 (the set) | 57,647 | by each rock's size | small / medium | 2048 (shared) | 36.7 MB |
| `rock_07` (Jenelle van Heerden) | `cwe_rock_stone` | Battania forest floor | 169 x 321 x 144 | 27,830 | 600 / 250 / 100 / 40 | small | 512 | 34.8 MB |
| `namaqualand_boulder_02` (Greg Zaal, Rico Cilliers) | `cwe_rock_dry_boulder_a` | Empire dry hills | 2533 x 1235 x 883 | 183,681 | 4000 / 1500 / 500 / 150 | medium | 2048 | 59.3 MB |
| `namaqualand_boulder_05` (Jenelle van Heerden, Dario Barresi) | `cwe_rock_dry_boulder_b` | Empire dry hills | 1364 x 749 x 538 | 117,622 | 4000 / 1500 / 500 / 150 | medium | 1024 | 52.5 MB |
| `forest_leaves_02` (texture) | `cwe_ground_forest_leaves` | Battania forest floor | tiling | | | | 2048 | 33.9 MB |
| `dry_ground_rocks` (texture) | `cwe_ground_dry_stony` | Empire dry hills | tiling | | | | 2048 | 81.0 MB |

Per rock: the 2k FBX and the 2k PNG diffuse, normal (OpenGL) and ARM maps; per ground: diffuse, normal, ARM and
displacement.

## The route

1. `fetch_polyhaven.ps1`: each asset into its own folder `C:\Users\tjgg2\cwe_asset_sources\polyhaven\<asset>\`, outside
   the repo (and git-ignored), only the listed `dl.polyhaven.org` URLs, each size checked, a SHA256 manifest. The
   files are data: our scripts read them by path; nothing runs from those folders. No raw scan is committed.
2. `process_pilot.py` into `C:\Users\tjgg2\cwe_asset_sources\processed\`:
   - `make_rock.py` (Blender 4.4 headless): scaled to Poly Haven's listed size (the FBX's unit isn't relied on), the
     origin at the bottom centre, four LODs by size (collapse decimation, UVs kept so the scan's maps still fit), the
     flora layers' size class (S5, `tools/world/NATIVE_GROUND_DESIGN.md` 9: small < 0.5 m and medium < 3 m are
     walk-through kinds without a body, big 3-10 m tree-flagged with a body `bo_<name>`, the convex hull of 26 extreme
     points, at most 48 triangles: none of the pilot's rocks is big), `bb_radius` as native's flora variations carry it,
     the editor FBX in native's naming (`<name>`, `<name>.lod1-3`) and a preview;
   - `make_textures.py`: native-sized PNG for the editor (the diffuse with half the AO baked in, the normal
     renormalized; `--flip-green` if the game wants DirectX's Y-), and DDS with the full mip chain (BC1 diffuse, BC3
     normal; for the grounds a BC3 diffuse with the height in alpha) for the looks lane, which tests terrain and plate
     materials outside the editor.
3. The editor import (the guarded session, `tools/assets/editor/README.md`): materials `<name>_mat` from the two
   textures (`makemat.ps1`), then the FBX with unit m, Z-up off, physics shapes on; publish.
4. Placement is S5's, through the terrain's flora layers (no entities): `process_pilot.py` writes `flora_rocks.tsv`, one
   flora kind per set (`cwe_rocks_forest_moss`, `_forest_boulder`, `_forest_stone`, `cwe_rocks_dry_boulders`) with each
   variation's class, `bb_radius`, body and material; the mesh names (the editor's sub-mesh suffix, `<name>.<k>`,
   `<name>.lod<n>.<k>`) are read off the pack after the import, and S5 writes `ModuleData/flora_kinds.xml` as native's
   rock kinds (`rocks_small`, `ground_rocks_group`, `rock_new_green`) are built; then a side-by-side against native's rocks at the same spots,
   the frame cost measured by the performance lane.

Tested offline on a synthetic scan (an 80k-triangle boulder and a pebble): sizes, budgets, the body rule and the names
come out as above; the texture step makes 2048 maps and DDS with 10 mips in 1.4 s.

## Processed (2026-10-25, the coordinator's download: 28 of 28 files, sizes as listed)

`C:\Users\tjgg2\cwe_asset_sources\processed\` (145 MB, outside the repo): 11 rocks, their textures and the two grounds.
Previews (`previews/`, textured) and `flora_rocks.tsv` (S5's manifest) are in the repo.

- The moss set split into its 7 rocks (0.5 to 2.2 m); every rock medium but the 0.3 m stone (small).
- Bodies only on the 1.8 m lichen boulder and the 2.5 m Karoo boulder (S5: they also go out as prefab entities,
  `cwe_rocks_prefabs.xml`, with the pack; as flora they take none).
- Three things the scans needed: some carry their own LOD chain (`boulder_01`, `rock_07`: `_LOD0-3` objects), so only
  the finest is kept, else the join stacks four shells; their custom split normals ride through the decimation broken
  (the moss set came out mottled), so they are dropped and the normals recomputed outward and smooth; and their FBX are
  in metres already (scale factors within 0.2 % of 1).
- Grounds for S2: `_ground\cwe_ground_forest_leaves_*` and `cwe_ground_dry_stony_*` (2048 PNG; DDS BC1 diffuse, BC3
  normal, BC3 diffuse with height in alpha, 10 mips each), flattened (`--flatten`, S2: the scans' brightness bands tiled
  into stripes; now under 5 levels across 8 bands, from 15 and 10, the detail kept). S2 found the 2.5-3 m scans repeat as
  a grid at the plates' 16 texels a metre, so they did not go into the plates; they are for terrain layers if any.

## Imported (2026-10-26 10:48-11:20, the guarded editor session)

All 11 rocks are in `CalradiaWorldEngine/AssetPackages/pack0.tpac` (44.0 MB with the buildings, animals and swing
clips it already carried): the five materials `cwe_rock_<set>_mat` with both maps each, the ten 2048 textures, the
11 meta meshes with their LODs, and the two bodies `bo_cwe_rock_lichen_boulder` and `bo_cwe_rock_dry_boulder_a`.
The materials took their names at the first try in an empty subfolder (`Assets/New folder`, `rocks_run.ps1`).
- `flora_rocks.tsv` has a `meshes` column read off the pack (`mesh_names.py <pack0.tpac>`): one material each, so the
  editor named them `<name>` and `<name>.lod1-3` (no `.<k>` part suffix).
- The two boulders' prefabs moved to `CalradiaWorldEngine/Prefabs/cwe_rocks_prefabs.xml` in the same commit as the pack.
- Not in the repo: the rocks' editor FBX (in `C:\Users\tjgg2\cwe_asset_sources\processed` and the import module's
  `AssetSources\cwe_rocks`); the module ships the package, not its sources.

## Set 2 (2026-11-04, user OK: 51 Poly Haven models, 262 files, 1,023.5 MB)

The user asked for new assets and chose CC0 photoscans. `polyhaven_set2.tsv` (the 2k FBX and the textures each one
includes; `fetch_polyhaven.ps1 -List polyhaven_set2.tsv`), the listed sizes and authors in `polyhaven_set2_info.json`.
`process_set2.py` runs `make_scan.py` (Blender 4.4 headless) per scan into
`C:\Users\tjgg2\cwe_asset_sources\processed_set2\` (1.0 GB, outside the repo): **99 assets** from 51 scans (sets and
plant variants split into `<name>_1..n`), listed in `set2_manifest.tsv` (copied here); sheets `previews/set2_<group>.jpg`.

| group | assets |
|---|---|
| forest_floor (50) | `cwe_log_dead_a/b`, `cwe_stump_a/b`, `cwe_roots_big`, `cwe_root_1-8`, `cwe_root_single`, `cwe_pine_roots_1-2`, `cwe_branches_dry_1-3`, `cwe_fern_1-4`, `cwe_nettle_1-6`, `cwe_shrub_a_1-9`, `cwe_shrub_b_1-4` (1-2 m bushes), `cwe_shrub_c_1-4`, `cwe_shrub_d_1-4` |
| rocks_quarry (14) | `cwe_rock_pebble`, `cwe_rock_stone_b`, `cwe_rock_moss_b_1-6`, `cwe_rock_dry_boulder_c/d/e`, `cwe_rock_face_a/b` (5-7 m), `cwe_cliff_mountainside` (10 m) |
| village_props (19) | `cwe_barrel_set_1` (broken staves) `_2/_3`, `cwe_barrel_wine`, `cwe_bucket_a/b`, `cwe_crate_a/b`, `cwe_basket_wicker`, `cwe_stool_a/b`, `cwe_table_plank`, `cwe_bowl_wood`, `cwe_pot_clay`, `cwe_lantern_wood`, `cwe_candlestick_wood`, `cwe_chest_iron_bound`, `cwe_fire_pit_stone`, `cwe_spinning_wheel` |
| tools (6) | `cwe_tool_hammer`, `_pickaxe`, `_spade`, `_axe`; held: `_hatchet`, `_broom` |
| food_animals (3) | `cwe_food_apple`, `cwe_rat` (static); held: `cwe_food_root_veg` |
| port (7) | `cwe_pier_wood_1-7` (the modular pier's poles, frames and deck) |

What `make_scan.py` does beyond `make_rock.py`: several materials per asset (`<name>_mat` or `<name>_<k>_mat`, shared
across a split set), textures made in Blender since the scans' normals and roughness are EXR (`_d.png` with the plant
alpha or glass opacity in its alpha, `_n.png` OpenGL; 2048 / 1024 / 512 by size), plant LOD budgets that keep more
(the collapse eats leaf cards first), bodies `hull` / `mesh` / none per asset, `--join-by-material` (the barrel set's
staves as one asset), and a LOD sheet `<name>_lods.png` beside each preview. Scale: Poly Haven's FBX are metres; the
listing is used only when it is more than 25 % off.

Things the scans needed: `moss_01` dropped (its LOD0 clumps are 2 cm); `nettle_plant`'s material has no diffuse wired
(the folder's own `<asset>_diff_2k` is taken, not the dry variant); the scans' own LOD rows were counted into the
listed size (scale is taken before they go); 8-bit diffuse PNGs that Blender loads as float came out black
(`pine_roots`): converted back to sRGB. Stumps and roots are scanned with their skirt of forest floor, so they sit
into the ground rather than on it.

Period check (the `review` column): held from the import, the rubber-gripped hatchet, the push broom and the potato;
to look at beside native, the spinning wheel (a flyer wheel), crate b's stencilled letters, the lantern's glass, the
D-handled spade, the domed chest.

Next: the editor import (when the user is away; materials first from the `_d`/`_n` pairs, then the FBX with unit m,
Z-up off, physics shapes on; publish), then placement (flora layers for the forest floor and rocks, entities for the
props), side by side with native and a frame check.
