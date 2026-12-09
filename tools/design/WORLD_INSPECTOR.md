# World inspector (R-132)

The world inspector reads a built world the way the engine loads it and draws it offline, with the project's own CPU
tracer. It then checks the result against written rules. No game run and no GPU. Plan: shared notes
`roadmap/WORLD_PREVIEW_PLAN.md`. Rules and thresholds: [RULES.md](RULES.md).

## Parts

| Part | File | What it does |
|---|---|---|
| Mesh library | `tools/world/inspector/kit.py` `Library` | Reads the game's own mesh packs (`native_geom` index, segments, streams) and keeps every lod of each meta mesh as triangles in `C:\Users\tjgg2\cwe_inspect\lib` (meshes.json, tris.f32). |
| Resolver | `kit.py` `World.resolve` | Walks the stream packs and `scene.xscene`: prefab templates (a Prefabs file's top-level entries only, as the engine registers them: a nested child of the same name never shadows one) and their `_index_` overrides, inline meta mesh components, wall levels and hidden flags. Writes the instances (shape, 3x4 frame, source, key, owner, kind, name), the markers (decals, lights, particles, spots) and a coverage ledger. |
| Grounds | `grounds.py` | The fine nodes (1.59 m) and the coarse terrain (12.72 m) as height grids in the window frame, and the sea level. |
| Changes | `tools/world/inspector/changes.py` | M4's computed part (the picture review is parked, 11-28): a view's content hash (camera, the instances drawn to 1 cm, the ground, water, roads and spots in its box), tiles.tsv, and `changed` (the views whose content differs between two plans or a world and a proposal). `vchecks.py`: V1-V4 read off traced buffers. Tests: `test_changes.py`. |
| Tracer | `tools/inspect_tracer` (C#, .NET 9, `ProbeTracer.cs`) and `tracer.py` | Two levels: one tree per mesh and one over the instances. The ground is marched as a height field, the sea is drawn where the ground is lower, and water is drawn as triangles. Writes raw hits (kind, id, distance, normal). |
| Views | `views.py`, `tracer.py` | Eye, orbit, plan and section rays. Colour by class: native, tile, ours, rock, far, with highlights in red. |
| Checks | `rules.py` | C2, C3, C6, C7, S1 (with its support chain and the native baseline), S2, S3, W1, W2, W8, W8t, W9 and the seeded smoke test; runs every part below. |
| Contract | `contract.py`, `claims.tsv` | C1: every file a build writes for the world is claimed (read by a named part, a run-time copy, later with its milestone, or invisible with why). |
| Siege layer | `siege.py` | The siege packs the game loads (`SiegeLayers/<world>`), as their own layer; C3s against `native_props` s rows. |
| Placed things | `geometry.py`, `habitat.tsv` | S4 clipping, S5 habitat, S6 scale, S7 doubles and bridge tangles, S8 lone props. |
| Water | `water.py` | W3-W7, W10-W12. |
| Roads | `road_rules.py` | R1, R2. |
| Native baseline | `baseline.py` | Each settlement's own TaleWorlds scene (and, with `--siege`, as besieged) measured on its own terrain; S1 and S1s explain what floats as authored. |
| Name lists | `kinds.py`, `kinds.tsv` | Every name list a rule uses, as data; exemptions are counted per row. |
| Findings | `findings.py`, `known_red.tsv` | Stable ids, the known-red list (owner and end date), run against run (`--base`). |
| Seeded faults | `faults.py` | M3: faults of known size per rule, judged by the rule's own code; the scoreboard. |
| False-alarm pictures | `fa_sheets.py` | A seeded sample of each rule's findings drawn as sections or orbits, for a reviewer. |
| Reader score | `score_reader.py` | The library's vertices against the game's own vertex dumps (`support_meshes`, the rock dumps), to 1 mm. |
| M1 pictures | `m1_views.py` | The D078 cameras beside the game's shots, the R1 hut from the ride's cameras, each tall cluster (an orbit and a section), and a plan of Sargot. |
| Inspect before the build (M5) | `prebuild.py`, `stages.tsv`, `part_rules.tsv`; `tools/world/preview_build.py --plan`, the builder's `--stop-after-plan` | The plan (the builder's dry run), the stage -> files -> parts -> rules table, plan against build, the changed-tile sheet, the PASS line and the build wrapper's check. Below. |
| Spawner contract | `spawners.py`, `spawners.tsv` | M7, T1: every call site of `GameEntity.Instantiate`/`CreateEmpty` and War Sails' `VisualShipFactory.CreateVisualShip` in the mod's source (101 in 70 files) with its contract row: fixed (run offline), state (outside, the state named), outside, world (the kit already reads it), engine (no mesh), test. |
| Props made by game code | `spawned.py` | M7: the fixed-place spawners ported (WildernessLife's sites, inn yards and night torches; Signposts), on the shipping profile with `--set` overrides, each prop on the engine's terrain (`engine_terrain`: `Scene.GetTerrainHeight`, the coarse heights, as every ported spawner asks; referee run 20261128_191715); a layer per variant (`spawned[@k=v].npz/tsv/json`) that `wi.Loaded(spawned=)` appends as src `spawn:<spawner>`, judged as ours. `wayside.py`: Wayside (the plan in the game's float32 arithmetic; with `land_finds_from_state` and a land_places table it puts nothing by the road, as vc11's game log says; the road plan itself is not yet checked against a game log) and ShoreDressing (the bank on the water field); with them T1 judges every fixed row it can (could not judge 0). |
| The game as referee | `referee.py` | WP7: a referee run's census and rays against the inspector at each stop. Counted apart, by cause: trees, flora cells not held, world-scene groups the census does not list (one it names as a holder, `cwe_roadside` with the road's wells, is compared), pieces the game holds hidden; on the game side an interior room's pieces (by their holders; inside one room's listed pieces where the holder has no mesh, only for a holder name the rooms alone use and the inspector neither carries nor places within 4 m; beside a room's piece within 0.75 m: a torch's flame; a dungeon's InteriorFloor tiles), a moored ship's (NavalPortStreamer: state), a foraging patch's (Gathering, on its seeded spot to 5 cm) and a fishing pitch's (Fishing.PlacePitch: laid ahead of the rider, state; a smoker and its net 2.5 m aside, neither with a holder, and what hangs on them). Seeded faults (every matched census piece made a miss) check that these hide no real miss (run 20261128_191715: 0 of 66,000). on the inspector side a spawned prop out of its spawner's reach (`REACH`: within show compared, past hide apart, between compared where the game holds it). Spinning pieces (`SPIN`: the torches' WindMill flame) match on their circle. Matching is one to one, the nearest unmatched instance first. `--clock season,day,hour` (the run's work calendar, from its log): a WorkLife spot or prop idle then (`spawned.work_share`, WorkCalendar.Share ported) is apart, one that may be drawn (the day's lottery, thrift: campaign state) compared where the game holds it. WorkLife's countryside work sites and field_work's furlongs are the spawned layer's `work_sites` (WorkSites.Of / Layout on the engine terrain, the C# bodies pinned by sha1 in test_m7): at a `--clock` a furlong the land plan (`land_work_<world>.tsv`, LandWorkPlan.Active) does not work then is apart, the rest compared where the game holds them (the nearest furlongs to the player are staffed). A custom asset's `auto` height is the engine's terrain query, the coarse ground (`own.engine_ground`; run 20261128_191715: 12 of 12 within 2.5 cm, against 6 of 12 within 5 cm on the fine ground). |
| Sameness | `sameness.py`, `sameness_kinds.tsv`, `sameness_marks.tsv` | R-138: how samey the world looks, from the tables: U1 copies of a mesh at a size within 50 m, 200 m and 1 km per kind, U2 the kits along the R1 ride, U3 land places like their neighbours; pass marks, and a baseline a plan must not fall under (`wi.py sameness ... --base`). Not in the default rule list. [VALLEY_VARIETY.md](VALLEY_VARIETY.md). |
| Rooms and pockets | `m7.py`, `replay_rooms/` | M7, T1 and T2: rooms in their buildings (the world's interiors pack pieces at the row's frame; every vertex above the ground must have a piece of its settlement over it) and sky pockets over settlements. |
| People (R-140) | `people.py`, `test_people.py` | The people spots of `native_spots_<w>.tsv` on the built navmesh (`SceneObj/<w>/navmesh.bin`, faces joined by shared edges). P1: the game's own test (SettlementPeople.UsableSpots: a face within 1.2 m of z + 0.5; role spots moved up to 3 m, the rest dropped), a finding until the native baseline is in. N3: spots on a navmesh island, and stacked copies (a component lying 0-5 cm over the land's faces with no shared edge: the raid scenes' two navmeshes). `--seed`: lifted spots (P1) and a settlement's faces copied in place (N3). vc11 (11-29): P1 1,147 off the mesh; N3 7 stacked copies, 1,525 spots on them, 6 on 1-face islands; seeds 40/40 and 1/1. Plan and rules: shared notes `roadmap/R140_DESIGN.md`. |

## Commands

Run each from `tools/world/inspector`, in a no-game queue slot (the library build and the full rule run go over 1 GB).

```
python -I wi.py kit   <module> <world>        # resolve the world, extend the library
python -I wi.py rules <module> <world>        # every check -> findings.tsv
python -I wi.py seed  <module> <world>        # the seeded smoke test
python -I wi.py rules <module> <world> --base old_findings.tsv   # new, fixed, kept, known; a new finding exits 1
python -I baseline.py build <module> <world> [--siege]          # the native baseline (once per game version; about 3 min)
python -I faults.py run <module> <world> [--n 40]               # M3: seeded faults per rule and the scoreboard
python -I fa_sheets.py <module> <world> findings.tsv            # false-alarm sample pictures
python -I spawned.py <module> <world> [--set k=v] [--variant tag]   # M7: the props game code makes, as a layer (variant: the overrides)
python -I referee.py <module> <world> <screens> [--spawned tag] [--clock Summer,1,12] --out REFEREE.md   # WP7: the game as referee (a no-game slot)
python -I wi.py rules <module> <world> --only T1,T2,S5,S1,S2,W8 --judge-src spawn:   # M7 on the spawned props
python -I wi.py rules <module> <world> --only T2 --rooms replay_rooms/d021_released.tsv   # T2 on an older rooms table
python -I spawners.py [--new]                # T1's contract against the source; --new prints rows for new sites
python -I wi.py sameness <module> <world> [--overlay DIR] [--base sameness_baseline_<world>.tsv]   # R-138: the sameness score (about 4 min, 1.1 GB)
python -I people.py <module dir> <world> [--seed] [--out f.tsv]   # R-140: P1 and N3 on the built navmesh (about 2 min on vc11, 1 GB)
python -I wi.py view  ...                     # one view (see views.py)
python -I score_reader.py                     # the reader's score
python -I m1_views.py                         # the M1 pictures
python -I test_rules.py; python -I test_tracer.py; python -I test_sameness.py
```

Build the tracer with `dotnet build -c Release` in `tools/inspect_tracer`, also in a slot. Its `--serve` mode loads a scene once
and traces many ray files (`tracer.Session`): S1's passes no longer reload the scene each pass (S1 on vc11: 1,918 s to 434 s).

## Inspect before the build (M5)

A seating or water change, from code change to findings, with no build (plan section 5 M5, 8.5):

```
cd tools/world
python -I -u preview_build.py <out> --plan --stream "--shell-keeps|--shell-mesh-cap=60" --field "--dry-grow|48|--dry-fill|1.5|--dry-plan-half|--mouth-floor|--sea-end-flat" <the wrapper's builder args> --stop-after-plan
cd inspector
python -I wi.py plan <module> <world> --overlay <out>/<module folder>     # files changed, by stage, part and rules -> <out>/plan_report.tsv
python -I wi.py kit  <module> <world> --overlay <out>/<module folder>     # the plan's tables
python -I wi.py pass <module> <world> --overlay <out>/<module folder> --base <last build's findings.tsv>
python -I wi.py ab   <module> <world> --overlay <out>/<module folder>     # plan against build: ab.tsv, changed_tiles.png
python -I wi.py stages <module> <world>                                    # the stage table
```

- **A plan's own files.** With `--overlay`, every module file a rule reads goes through `grounds.mpath` / `grounds._over`: the
  plan's copy where it wrote one, else the installed module's. That holds for the ground, and since D147 (12-01) for the settlement
  list, the wall levels and the packs' root frames too (S9 / S9f, the S1 baselines, the road, paint, water and sameness rules). Before
  that, a settlement the plan lifted (village_V6_3) was judged through the installed frame: its wall read 15.1 m buried. Each plan's
  kit tables have their own folder (`<world>_<overlay name>-<8 hex of its path>`, R-132 12-01).

- **The plan.** `build_native_scene.py --stop-after-plan` stops after the fine heights, the water tables and the props bake, before
  the navmesh, the ground paint and the flora: about 250 s of vc11's 1,200 s builder, measured stage by stage (rm89vc11_window_slot.log).
  The props bake is `bake_pieces`, one function the build and the plan both call, so the two seat the pieces the same way on the
  same ground and water. The plan's scene holds only the template's kept entities and the settlements' and battle tiles' pieces.
  `preview_build.py --plan` runs it with every write under Modules sent to `<out>/<module folder>` (the overlay), then cuts the
  stream packs (`stream_settlements.stream_out`; `PLAN` leaves the module's own pieces alone) and makes the water field, both in
  the same process. `plan_manifest.tsv` lists each write (stage, sha1), each delete, and each input read outside Modules.
- **The asset kits in a plan** (R-127 on R-132, 2026-11-29):
  - The farm pieces (`cwe_lg_farms`, the farm yard's included) are settled on the fine heights by `settle_lg_fine`, the one function
    the build calls before its navmesh cut. The plan writes them with `pieces_xml` on the bake's ground, as the build does.
  - The road kit's puddles (`cwe_road_puddles`) are laid in `bake_pieces`, so the plan and the build lay the same ones.
  - Both groups are in `PLAN_GROUPS`. A pass judges their pieces under their group (`prebuild.PLANNED_SCENE`, `owner_of`): before,
    the world scene's pieces had no owner and a pass never judged them.
  - The lane hedges are made alone by `lane_hedge_rows`, with the flora cells' own road and footprint clears
    (`flora_cells.extra_records`). They are written as regions of their own in `StreamPacks/<w>_flora_plan` (empty without
    `--lane-hedges`).
  - A build keeps its hedges' positions in `StreamPacks/<w>_flora_hedges/positions.npy`. With a plan's hedge folder,
    `flora.resolve` takes the build's hedges out of its regions (pieces within 1-2 cm of those positions) and reads the plan's in,
    as regions named `plan_hedges/<region>`. W9 and S5 then judge them.
  - The ground paint's kits (bank reeds, the road verge fringe) are not in a plan. They are judged after the build (M6's P2 and R3
    read the built masks and weights). Why: on vc11 the paint is 703 s of the builder's 1,200 s (native ground 608, woods 80,
    islands 15), and the build peaks at 8.5 GB private against the plan's 1.9 GB. Both kits' masks are made inside the painter, from
    its per-texel state (the road coverage and clear, a settlement's own ground, the water and slope), so "masks only" would be a
    second painter. The rule functions have their own offline tests (`tests/test_bank_kit.py`, `test_road_kit.py`).
- **Not in a plan** (the overlay falls back to the last build's): the roads' and countryside pieces other than the puddles and farm
  pieces, the far stand-ins, terrain.bin and the paint, the flora other than the lane hedges, the navmesh, interiors, the siege layer,
  the ship lanes. `wi plan` and `wi ab` say so, and `ab` compares only
  the source groups the plan made.
- **The stage table** is `stages.tsv` (stage -> files, `in_plan`) joined with `claims.tsv` (file -> part) and `part_rules.tsv` (part
  -> rules). `wi plan` reads the manifest, compares each written file's sha1 with the module's, and lists the rules the changed
  files call for. `wi pass` runs only those rules, and S1, S2 and W8 judge only the settlements and tiles whose packs changed (`rules --owners`).
- **Old fails block too** (relay 11-30: the D050 stilt hut floated in vc12 through a pass, an old S1 fail). The gate fails on a new
  finding, and also on an old one (`findings.old_blocking`) that is either:
  - a visible float or burial: S1, S1c, S2 or S2c over 0.5 m past what its own scene has, on a whole building or a piece over 2 m
    tall. Each S1 / S2 finding carries a `size` column (`m=` metres, `h=` height, `b=` building);
  - let through by a known-red row with no defect id (`D` and three digits). Such a row accepts nothing.

  The plan judges only what it changed, so `wi pass` also runs S1 and S2 once on the whole built world (`whole_<code>.tsv`, cached
  per code) and counts the visible ones of the owners it did not judge (`--no-old` skips it). Both print old fails by kind beside
  the new ones.

  Every new finding blocks, whatever its severity: each one gets an accept row with a D-number, or a fix. The summary counts them
  first: `gate: new findings N (blocking), new fails M; old blocks K; expired rows E`. It ends on one line, `GATE: PASS` or
  `GATE: RED -- <every cause>`. This came from vc13's noown gate (11-30), which printed "new fails 0, old blocks 0" while 120 new
  findings held it red. `wi pass` writes `plan_gate.tsv` beside the plan. `wi plan` reads it again with today's accept rows and
  prints the same lines (or says the gate is not judged yet, or STALE when the plan is newer than its pass), so accept rows
  are filed before a build slot claims.
  "New" is decided two ways (D137 F, coordinator-3 11-30). A finding a player sees (`findings.visible`) is new when its stable id
  is not in the base. Any other is counted in its bucket, (rule, kind, owner): a bucket whose count rises blocks, and its findings
  with new ids are new; in a bucket that holds or falls they are churn (a cm-scale ground move, a re-laid site) and pass. The gate
  prints every bucket with a new id in it, `BUCKET RISE|held <rule> <kind> (<owner>): base N, now M`. On vc13's noown findings
  this turned 119 new into 90 (29 churn).

  **A batch's settings** (`--settings <file>`, for any `wi` command). The spawners, rooms and decals read the shipping profile,
  then this file over it, then any `--set`. D137 (11-30) is why: vc13 ran with 145 keys at 1, but its gate judged the profile
  only (worksite_ground=0), so the work-site roots were judged 0.35 m up. The spawned layer is named by the file's tag
  (`spawned@settings=<stem>-<sha8>`). `wi pass` makes the plan's and the build's layers for it when they are missing, and keys
  its cached base and whole runs on it. The file counts as one of the PASS inputs, and the PASS file and both gate lines name
  it. Without it, `wi pass` and `wi plan` print a WARNING. `wi passcheck` turns an OK into `OK (WARNING ...)`, and with
  `--need-settings` (a batch build) into `NO SETTINGS`.
- **Plan against build** (`wi ab`): pieces paired by source, key and order within a repeated key. A difference is a move over 1 cm,
  a turn over 0.01 degree, or a scale change. Also: fine nodes over 1 cm, the water and settlement tables field by field (numbers within
  1 cm), and the water field byte by byte. Every difference goes to `ab.tsv`. `changed_tiles.png` draws one tile per changed fine node:
  its height change (blue lower, red higher, full colour at 0.5 m) and the pieces that moved in it.
- **The PASS line** (`wi_pass_<world>.txt` in the module): `PASS <sha1>` or `FAIL <sha1>`. The hash covers the code (git tree of
  tools/world, `+dirty`), the builder's args (the plan flag taken out) and each input the plan read (path, bytes, mtime). The
  wrapper, `tools/handoff/world_build_inslot.ps1`, runs `wi.py passcheck` before the builder and logs OK, NO PASS, FAIL or STALE (and why)
  to `wipass_<world>.log`. It is report-only for the next two real builds, then `--enforce` (8.5).
- **The plan's scene** is the last build's own before its stream cut (`scene.xscene.baked`), with its settlement, tile and water
  groups (`PLAN_GROUPS`) taken out and made again. So the header, the spawn sets, the far stand-ins and the roads' and countryside
  pieces are the build's, and an unchanged pack is byte for byte the build's.
- **Inputs a build rewrites.** The manifest's `mread` rows are the module files the plan read without writing them first. `wi plan`
  warns of those the last build wrote: the build read them as they were before it. One fed the builder on vc11:
  `wilderness_sites_<world>.tsv` is read and then written again by the builder. A build now keeps it as read (`.as_read`), and a
  plan reads that copy (`recorded_input`).
- **Fresh files are slow to read the first time** (about 60 ms each on this machine). The kit and the siege reader read the module's
  own file wherever the overlay holds only a copy (manifest `copy` rows) or a file the plan wrote byte for byte as the build had it
  (`wi plan`'s `same` rows). The plan's kit went from 104 s to 20 s.
- **Measured on vc11** (2026-11-28, dry run 16, code unchanged from the build's but for M5; no-game slot; logs in
  `C:\Users\tjgg2\cwe_fb2\amr_scripts\m5_dryrun.txt` and `m5_*.out`):
  - **Code change to findings: 545 s.** The plan 360 s (the builder to the plan stop, the stream cut, the water field, the
    completion), `wi plan` 2 s, `wi kit` 20 s, `wi pass` 163 s (S1 about 100 s of it).
  - Outside the loop, once: the build's kit 20 s per build, and the base (`--base build`) 312 s per code version.
  - Peak private memory 1.9 GB. Disk: the plan folder 0.97 GB, its kit tables 0.06 GB.
  - **Plan against build:** 228,813 pieces paired, none moved by over 1 cm or 0.01 degree, none on one side only. The five tables
    and the water field are identical.
  - **Four fine nodes differ** by up to 0.502 m (0_2, 1_5, 2_5, 3_2): the wild sites above. vc11 was built before `.as_read`, so
    its plan reads vc11's own sites and warns. The next build's plan will read what its build read.
  - `wi pass` gave PASS: 26 rules on the 11 settlements and tiles standing on those nodes. `wi passcheck` gave OK.
- Tests: `python -I test_prebuild.py` (37 checks: the tables, frames, ground, tables, plan, the PASS line and its staleness, the
  builder's shared look-ups) and `python -I ../test_preview_plan.py` (15: preview_build --plan with stand-ins: the overlay, nothing
  under Modules, the manifest's stages, sha1s and inputs).

## What the scene draws (M1)

These are the draw rules M1 uses. The full list with source lines is M2's `DRAW_RULES.md`.

- The inventory is `scene.xscene` plus the stream packs. Pack positions are window-local scene metres.
- The fine grid is in map metres; the window corner is its origin.
- Rotations: R = Rz Rx Ry. `non_orthogonal_rotation_mat` rows (s, f, u) are used transposed.
- The peace variant is drawn (`cwe_c` and `cwe_cs` tags).
- The sea (the world's `water_level`, 26.9 m) is drawn wherever the ground is lower, over dry cells too.
- Past every grid, the ground is the sea level minus 8 m.
- Cameras use a vertical field of view at 16:10. The same fix is in `tools/world/preview/preview.py`.
- Instances more than 300 m from the camera are drawn with their coarsest lod.
- Within 2,500 m of the player (`NativeSettlementLoader.cs` StreamIn), a settlement's own pieces are drawn and its stand-in
  (`cwe_far_<id>`, the map model or its far shell) is hidden (`FarShells.cs`, SwapStandIn). The player is the camera, or the
  middle of the box for a plan or section view (`views.select`). M1's views reach 900 m, so pieces beyond StreamIn are not
  hidden yet.

## Measured (vc11, M1)

See the M1 report in the shared log for the table of seconds and MB per step.

## Paint, cover and materials (M6)

`paint.py`: R3, W9r, P1-P5 (thresholds in RULES.md), run through `wi.py rules ... --only R3,W9r,P1,P2,P3,P4,P5`; one `Paint` (the
world's weights, flora, palettes and material colours, node by node, 8 nodes cached) is shared by the M6 rules of a run. `--materials
<terrain_materials.xml>` reads an as-built copy: the module's file is shared by every world of the module and rewritten by each build
(`--palette-splat-mean` rewrote D033's material on 11-22). Extras the copy lacks come from the module's file, and P1 says which.
`paint.picture(P, path, results)` draws the ground top-down in its mean material colours with the findings marked (R3 red, W9r
orange, lawns yellow, banks cyan, discs magenta, outliers white). Tests: `python -I test_paint.py` (28, synthetic worlds).

**Replayed** (offline, the worlds as built in CalradiaWorldEngineHybrid; outputs in `cwe_inspect\m6`):

| Defect | World | Rule | Caught |
|---|---|---|---|
| D033 black ground | rm89c3, with MiniHy's `terrain_materials.xml` (the material as built: before `--palette-splat-mean`) | P1 fail; P4 | `terrain:splat:albedo0`: cwe_t98aa2f19b7 (ground_forest_b), 35 ha at nodes 0_2 and 1_2, slot 1; P4: two bands of it at (280,4095) and (3078,4553), 0.12-0.13 of their neighbours' luminance |
| D033 in the shipped world | hyw (MiniHy, 0.1.x) | P1 fail | the same material on 59 ha (the memory note's 6 nodes, 59 ha), and three more splat-branch materials (22, 11 and 6 ha) |
| D067 roads unreadable | rm89vc6 | R3 fail | 8 % of 92,347 centre samples read as road, grass on 65 %; every one of 893 judged edges a finding, 856 fail. vc11 (after the fix): 68 % read |
| D079 ruts as planks | rm89vc10 (vc11's table too) | P1 fail | `mesh_decal:deferred_decal:stretched` (57,453 ruts at 13-21 times longer than wide) and `mesh_decal:deferred_decal` (4,675 puddles) |
| D028 Mot's ochre disc | hyw | P3 | outside: the shipped package carries no settlement table |

**vc11** (cwe_naval_rm89vc11, 36 s for all seven rules): R3 541 findings (319 fail; tracks 89 of 89 and lanes 38 of 38 do not read,
footpaths 260 of 455); W9r 474 edges with tree layers in the lane (about 3,210 texels: fail); P1 the two ruts classes (fail; road_ruts=0
in the profile, so not drawn) and 10 "look unverified" classes (the slope- and alpha-transparency flags, mode-1 detail); P2 170 lawns
(243 ha, 17 by a settlement) and 6 bare banks (1.9 ha); P3 18 discs; P4 13 outliers; P5 mist 2.5 a km2 over its bar of 1 (our
`--window-mist`) and dust 12.1 over 12.
