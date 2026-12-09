# Handover: World appearance lane (ground / world-builder session), 2026-10-19
(Written in the worktree, which is the guarded path: copy it to the main checkout's tools/handoff/world.md together with
world_build_full_world.ps1, world_chain6.sh and world_nd.py from this folder.)

## 0. State at 2026-10-20 00:30 (session determined-khorana-ea853f; sections 1-7 below are the earlier handover)
- **Main d71df18 has all of this lane's work** (merged by the coordinator 2026-10-20). Branch claude/determined-khorana-ea853f
  continues from it. Builder cache: C:\Users\tjgg2\cwe_world_cache, joined into the worktree's tools/world/.cache by a
  junction -- delete the junction (rmdir, not recursive) before the worktree is archived.
- **Deployed: the cut world (2026-10-20 00:04)** on build 21: 20,116 baked entities (far stand-ins 19.6k; road decals,
  battle tiles and water streamed). The build wrapper's stream step now always cuts (e1a4901). A DLL without main
  d71df18 shows no streamed water and no tile rocks in it.
- **Build 21 content:** rivers 40-60 m navigable / 12-45 m upper (user decision), water_fill steps and seams (no plane
  edge over dry ground beyond 2.5 m), harbour levees up to 8 m (Epicrotea's boats afloat), river bank 30 deg against
  settlement ground (the pit), dry boat hulls left out (exact prefabs), tile lake planes out. 25 bridges: every one of
  the 34 old bridge sites keeps a bridge (the old wide channels split crossings into several short bridges).
- **Night flicker fixed** (40fa308): the director re-applies its environment multiplier after every curve evaluation
  (+0x35A8 pulsed 1 / 0.15 at night). snaps mode has flickertrace and snaprate:R for such hunts. pacing=1 template.
- **World Architecture v2** (tools/design/WORLD_ARCHITECTURE_V2.md, agreed with the performance lane): this lane owns
  the build side of part 1 (next: far stand-in trim, stand-ins without bodies, pack moves), part 2's fine heights and
  part 5 (incremental multi-core builder). Part 5 so far: navmesh reach and outer-mesh ground once per scene
  (ee3fa84, 2b9b03f): identical output, set_surroundings + apply_supports 17x faster (152.7 -> 9.0 s on 40 settlements).
- **Open:** the 15 harbours whose scene water stands 9-24 m over the valley (Nord villages placed inland): no water,
  boats left out; harbours inside walls; town_ES6 one boat 0.4 m aground; the gallop flora ride and the save/load red
  check never ran (queue limits, then withdrawn under the one-queued-run rule); faceted river banks on the 12.7 m grid
  (part 2).
- **Process (coordinator):** bundle runs, at most one queued run at a time; small fixes as incremental re-cuts
  (scratchpad recut_only.ps1 / recut_test.ps1 pattern: queue ticket, build lock, stream_settlements re-cut, release).
- **Traps:** the builder rewrites the deployed world in place -- never stop a build; the wrapper copies the world aside
  and restores it on failure (7f55913). Builds crawl under Defender / OneDrive load. sed -i on CRLF files turns them LF.
  Renamed queue tickets must keep `<stamp>_<owner pid>.txt` (the queue reads the pid).

## 1. Lane, goal, the user's decisions
- **Lane:** the world looks right at realistic horse speed. That covers terrain, water, flora, roads, town ground,
  floating or sunk props, the cwe_naval_full world builds, and the build-time entity cuts for performance.
- **Priority (GAMEPLAY_PLAN.md "Priority now", 17b213f):** only work that makes the open world fully work. No 1.5x map work:
  build_cwe_naval_full_x15.ps1 is ON HOLD until the user decides. Keep the offline tooling.
- **User decisions:**
  - plays at native horse speed, not 4x;
  - Europe / near-Asia inspiration;
  - physical-first, real-time;
  - vanilla plus War Sails;
  - Harmony is OK.
- **Rules:**
  - Never run the builder while Bannerlord.exe runs, and the builder honours world_test_waiting.txt (user playtest hold).
  - Merge origin/main before any -Project deploy (the user plays whatever is deployed in Modules\CalradiaWorldEngine).
  - Close crashed games of your own runs.
  - Close AWGameLibrary.UCSubAgent on low RAM without asking.
  - No heavy offline analysis (5M-face navmesh reads, SceneObj-wide greps) during builds.
  - Commit explicit paths.
  - Don't touch cwe_naval_world.

## 2. Branches
- **claude/assets-pipeline:** tip a6df351, pushed. Main = e2ef0e9 already contains everything up to 0422900.
  - Merged to main:
    - 38fcd9b flora gather fence and the roadride test;
    - 4fa8f8c far models: peaceful pieces only;
    - dafde53 town ground;
    - dd66b64 water planes at full size;
    - 3d0b332 / 40c1cc8 / 5f443d0 play:saveload shots and red check;
    - 04a4cd6 layer gate;
    - 0422900 per-module terrain shader caches.
  - NOT on main: **a6df351**, streamed water. It is opt-in (`--water-stream`), untested in game, and adds the module
    prefab CalradiaWorldEngine/Prefabs/cwe_water.xml plus a csproj copy rule.
- Worktree: C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\unruffled-wu-e19816. The build wrapper's $wd points at
  that worktree's tools/world.
- **The world on disk** (Modules\CalradiaWorldEngine\SceneObj\cwe_naval_full, built 14:22-14:29 today) does NOT yet have
  dd66b64, dafde53 or 4fa8f8c: they are builder changes that need a rebuild.

## 3. Work in flight (it dies with this session; re-queue it)
Live at handover:
- runner 36448 (leftovers snaps);
- runner 45484 (play:saveload);
- chain6 shell 43304. Chain6 waits for 36448, then runs build, after-snaps, ride.

Re-queue in this order. Runner = `C:\Users\tjgg2\Openworldbannerlord\tools\run_autotest.ps1`, always `-Naval`, Project = the
worktree's `CalradiaWorldEngine\CalradiaWorldEngine.csproj` (or main's once a6df351 is merged).
1. Playtest-2 leftovers on the current build (007 bridge, 008-010 floating bushes, 012 town ground, the pyramid):
   `-Mode "livingnew town_EN1 1 snaps:25462.9,25494.4,57;25425.7,25706.2,6;25491.6,25566.7,256;25478.1,25526.7,101;25534.8,25502.1,128;25437,25680,0" -TimeoutSeconds 900`
   Copy `Modules\CalradiaWorldEngine\screens\snap_[0-5].png` and `snapo_*.png` right after the run.
2. Red-ground repro / regression: `-Mode "livingnew town_EN1 1 play:saveload" -TimeoutSeconds 1500`. Expect the
   "ground looks the same after the reload" check to pass. Shots are screens\saveload_before.png and saveload_after.png.
3. Rebuild with all fixes (world_build_full_world.ps1; edit $wd if you move trees; logs land next to the script):
   `powershell -File world_build_full_world.ps1 -Scene cwe_naval_full -Stream -Default -Hideouts -Water -Rivers -Roadside -RoadDecals -LetFinish 0 -Extra '--wilderness|--water-fill|--custom-assets|cwe_watchtower_a,25400,25440,20;cwe_inn_vlandia,25360,25470,200;cwe_watchtower_vlandia,25420,25400,35|--mem-profile|C:\Users\tjgg2\AppData\Local\Temp\cwe_runs\build_mem_naval_full6'`
   - `-Extra` splits on '|'.
   - Add `|--water-stream` to test streamed water (a6df351).
   - Expect "native ground: layer check ok", "266 gates, 0 broken", "build ok: True".
4. After-snaps, all 10 spots (4 water and 6 leftovers):
   `-Mode "livingnew town_EN1 1 snaps:25314.2,25684.4,217;25314.5,25659.9,101;25423.4,25378.7,187;25430.7,25352.5,132;25462.9,25494.4,57;25425.7,25706.2,6;25491.6,25566.7,256;25478.1,25526.7,101;25534.8,25502.1,128;25437,25680,0" -TimeoutSeconds 1200`
   - Check: water continuous (no gaps between squares), town ground not grass inside the walls, no siege camps around Epicrotea.
   - Check the "water streamer: plane k ... frame scale X ... world box X" lines (box = scale).
5. Gallop flora ride (low priority): `-Mode "livingnew town_EN1 1 roadride:13,1500" -TimeoutSeconds 2700`.
   - Every 30 s it logs "roadride: ... private MB ... flora: N buckets, records held (biggest vector), gather waits W, deferred D".
   - Flat memory at gallop means the bug is fast-travel only.

## 4. Open problems (ordered)
1. **Water looks wrong: disjoint flat squares over dry ground** (snaps 020/023, overviews).
   - CAUSE FOUND: the native water_plane mesh editor_plane_high is 1 m square. Measured in game: world box = frame scale.
     Every writer assumed 2 m (scale = size/2), so every plane was half size.
   - Fixed in dd66b64: water_fill.xml, rivers.py, settlements.PLANE_HALF = 0.5, WaterStreamer reach.
   - Needs the rebuild and the after-snaps.
   - Still to judge after that: the planes about 4 m over ground at (25368,25740), which may be a real 4 m-deep body;
     and the river port's boats on dry ground (022).
2. **Floating props around towns (snap_020).**
   - CAUSE: the far stand-ins (cwe_far_<id>, the campaign-map model at about 28x) carried every map level: the siege
     camp (map_icon_siege: tents, barrel, stakes) and all 3 wall tiers stacked.
   - Fixed in 4fa8f8c: far_models.peaceful, the top tier with state civilian. Needs the rebuild.
   - The float probe (snaps mode) also flags legit tower merlons and planks. Tighten it (skip children of
     wall/tower prefabs) before the whole-map sweep.
3. **Red / maroon countryside** (phase0 play:all, CalradiaWorldEngineGameplay copy).
   - CAUSE: stale per-module terrain shader cache (ProgramData\...\Shaders\TerrainShaders\<module>\<scene>, compiled
     10-14).
   - Fixed in 0422900, merged: the builder clears every module's cache, and TerrainShaderCache.DropIfStale runs at
     world load. All stale caches were deleted 16:47. Not the save/load itself.
   - play:saveload now fails on red. Verify it in run 2.
4. **Town ground plain grass inside the walls (012).**
   - Fixed in dafde53: native_ground.walled_interior maps countryside grass and soil textures to the settlement role
     inside town and castle walls; Battanian settlements and villages are untouched.
   - Per-culture roles can't fit: the 16 palette slots are full and the 1900-slice budget is spent.
   - The interiors session (local_dee060e6) has townground_share.py to re-measure after the rebuild.
5. **Town bridge buried in a mound (007), floating bushes (008-010).** Not investigated yet. The leftovers snaps (run 1)
   show whether they survive the 10-17/10-19 rebuilds. The pyramid NW of Epicrotea was eased by the despike (in today's
   build); confirm in run 1, shot 5.
6. **Flora out-of-memory** (2 GB stop at Native+0x7161F4, 4x horse).
   - CAUSE: our FloraStream rebuild raced the engine's lock-free grass gather. Full RE in
     side-session-notes/local_8c0c60d7-.../flora-oom-gather-race.md.
   - Fixed in 38fcd9b: fence manager+0x160 and wait on task+0x18.
   - Unproven at gallop: run 5.
7. **Build-time entity cuts** (agreed with the lift session local_4d6867d3; it does the runtime side, DontTickChildren
   and the slot-loop patch).
   - Baked counts: 182k entities under 1,119 roots; cwe_tile 69.5k (651 roots), cwe_far 40.4k (440 roots, about 27k
     after 4fa8f8c), cwe_water 40k under ONE root, cwe_road_decals 31k under one root.
   - Order:
     1. water stream (a6df351, test it);
     2. road decals into each settlement's stream pack;
     3. stream battle-tile props per tile;
     4. drop small far-model pieces (sacks, stalls, tents, small houses).
   - Must stay baked: bridges, wild buildings (navmesh baked around them), spawn and tactical entities.
8. Pending from before: the frame-budget check at Epicrotea's gate and port (about 30 ms); the whole-map float sweep at
   many spots after the probe is tightened.

## 5. Traps and gotchas
- **Terrain shader cache is per MODULE and scene.** Every test copy symlinks SceneObj, and a stale copy draws the ground
  red.
- **Bash heredocs turn \t, \n and \1 inside Python or C# into real characters.** That broke water_fill.py once today.
  Use the Edit tool, or chr(), for escapes.
- **CRLF:** check a file's endings before rewriting it (memory world-build-pitfalls).
- **Engine flora, TaleWorlds.Native stamp 0x6ac88eb2:**
  - flora system = scene+0x710; render task = flora+0x2328 (vtable 0xB18690, slot 13 0x523590, done byte +0x18:
    submit 0x2C830 sets 0, complete 0x2C7A0 sets 1);
  - prepare 0x522F40 / clear 0x522630 (parity flora+0x2160);
  - gather 0x3E52C0 (skips a manager while byte +0x160 == 0);
  - record build 0x3E6950, chunk drop 0x3E2280.
  - Disassembler: world_nd.py `<rva hex> <size hex> [pattern]` (capstone + pefile, run with `python -I`).
- **water_plane prefab:** editor_plane_high is 1x1 m. Planes carry a water_body script ("Clear Puddle").
- **The float probe** reports "above terrain", so towers and walls show up. Read it critically.
- **The runner queue is FCFS tickets.** Killing a bash wrapper leaves its powershell runner holding a ticket: kill both.
  Never pipe runs into Select -First.
- **Builder RAM:** about 9-10 GB peak. Run builds through the wrapper (ticket, Busy and RAM guard).
- **Palette:** 16 slots, all used; the slice budget is 1900 of D3D11's 2048. A new ground role means replacing one.
- **Season blocks:** empty fall/winter/spring blocks, and missing texture types, inherit summer (the gate allows that).
- **Writing into the main checkout from this worktree session is blocked by a hook.** Write in the worktree and hand
  the files over.

## 6. Key files and tools
- Builder:
  - tools/world/build_native_scene.py (--water-fill, --water-stream, --wilderness, --custom-assets, despike, shader caches);
  - water_fill.py;
  - native_ground.py (palette, convert/walled_interior, check_layers, allocate);
  - far_models.py; settlements.py; rivers.py; wild_build.py; bridges.py; bake_entities.py; gate_scan.py; ground_stats.py.
- Runtime (CalradiaWorldEngine/src):
  - FloraStream.cs (fence, BucketReport); Gameplay/World/WaterStreamer.cs (hide/stream modes); TerrainShaderCache.cs;
    LivingWorld.cs;
  - AutoTestLiving.cs (snaps / overview / float probe, roadride, riverab, spot); Gameplay/Tests/AutoTestPlay.cs (saveload);
  - Gameplay/World/CustomAssets.cs.
- Docs: GAMEPLAY_PLAN.md (known issues by playtest), tools/world/NATIVE_GROUND_DESIGN.md, RIVERS_DESIGN,
  tools/design/NEW_ASSETS_PIPELINE.md.
- Memory: world-build-pitfalls, native-ground, flora-near-tier, terrain-scale-limits.
- Playtest captures: Modules\CalradiaWorldEngine\playtest\snap_NNN.png/.txt.
- Today's reference shots: the session scratchpad's day_before/, water_after2/ (they may vanish with it; the before
  overview shows the half-size water squares).

## 7. First three things for the new session
1. Re-queue runs 1 and 2 from section 3 (leftovers, then saveload) on the current build. Look at the shots, and confirm
   the red check passes.
2. Merge origin/main into the branch, then run the rebuild (run 3) and the 10-spot after-snaps (run 4). Confirm the
   continuous water, the town ground and no siege camps. Then send the before/after pairs to the coordinator.
3. If the after-snaps are good, add `--water-stream` to the next build, test it (a live plane count around 1.5k, water
   still visible), and continue the entity cuts (decals, then tiles), reporting counts to the lift session.
