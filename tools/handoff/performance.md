# Handover: Performance and stability (2026-10-20, 05:00)

## 1. Lane and goal

- **Lane:** the open world "runs well".
  - Frame time toward 60 fps. Targets from the coordinator: countryside 12–14 ms, Epicrotea's gate under 16.7 ms.
  - Then hitches.
  - Then stability: freezes, crashes, out-of-memory.
- **User decisions that apply:**
  - "If the engine doesn't allow it, edit the engine." Engine edits follow the NativePatcher in-place pattern:
    image stamp `0x6ac88eb2` and exact original bytes checked, every patch behind a switch, no detours or new code
    (coordinator, 2026-10-19: no new code caves). If a safety check stops you, stop and report.
  - Measure before changing defaults. Fidelity rule (World Architecture v2): up close the world looks identical to
    native or better; the skyline stays.
  - Tests are fully unattended: close your own hung or crashed game; never send TaleWorlds crash reports.
  - No downloads without asking. Descriptive commit messages.
  - Process (coordinator): bundle measurement runs, keep at most one queued run at a time, front only short ones
    (< ~15 min) by renaming your ticket to `20261018000000NNN_<pid>.txt`, behind any run that already claimed the game.
- **World Architecture v2** (user, 2026-10-19; `tools/design/WORLD_ARCHITECTURE_V2.md`): this lane owns parts 1-4's
  runtime / engine side (stream everything, node promotion ring, physics near the player, off-thread loading).
- **Paused (wishlist):** battle-perf (Limitless features), movement-limp, combat-anims. Branches in section 2.

## 2. Branches

| Branch | Tip | State |
|---|---|---|
| claude/trusting-hawking-267be3 | 34f3864 (pushed through d7add26; later commits local + run worktree `perfrun2`) | Lane branch. 3695e8a merged to main (TickGate, sampler, frameab). After that: c937232 sampler GC guard, f358923 cut-world frameab groups, 38f7287/22bd9be/85122e6 flora split hooks, 1999ef2 `flora_radius` switch, 34f3864. Push and merge when the user decides on flora. |
| claude/movement-limp | a2f4500 (pushed) | PAUSED. `CombatMechanics.LimpFor`, check in play:lastingwounds. Not run yet. |
| claude/combat-anims | 87766b6 (pushed) | In integration. PAUSED. |
| claude/battle-perf | eb6caa1 (pushed) | PAUSED. BattlePerf (anim LOD, riderless-horse fade, corpse clamp 0x6F8576), battleab A/B. Not run yet. |
| claude/frame-budget | fc35e88 | Merged into the lane branch (and so into main). |

Run worktree: `.claude/worktrees/perfrun2` (detached at the lane branch tip). The runner builds at claim time, so move
it only when no queued run uses it.

## 3. Measurement setup (read this before trusting any number)

- **Module copies:** CalradiaWorldEngineRender (the user's battle_settings) is this lane's. Its SceneObj was a stale
  full copy of the 10-18 world until 2026-10-19 23:40; now a junction to `CalradiaWorldEngine\SceneObj` (as every
  other copy; Render2 and Movement fixed too). Check any copy before trusting it: `(Get-Item <copy>\SceneObj).LinkType`.
- **Machine noise:** with no game, OneDrive.Sync.Service, AWCC.UCSubAgent and explorer each burn ~1 core; during runs
  OneDrive used 1-6 cores. Absolute frame times swing 30-80% between runs (countryside 13 vs 24 ms on one world).
  **Compare within a run (frameab hidden/shown pairs), never across runs.** A machine logger
  (`machlog.ps1` in the session scratchpad: CPU performance %, utility, the game's GPU 3D %, top CPU users every
  3 s) explains outliers; re-create it if needed.
- **World changes under you:** the world lane re-cuts the deployed world; check `in the world (private` counts
  (settlements loaded) and the "tick gate: N baked roots" line. Run 20261020_004900 loaded 4 settlements instead of 14
  (packs missing 00:40-00:50) and was invalid.
- **Screenshots stall the whole map 1.0-1.4 s.** snaps runs and the living test's living_60s / living_120s shots
  (frameab runs no longer take them, 8efce95). Without captures, standing still, worst frames are 30-60 ms.

## 4. State (cut world deployed 00:04 2026-10-20, 20k baked entities)

Frame table (TickGate on, Render copy, 2026-10-20 00:18-00:23):

| Spot | Frame | Entity slots | GPU 3D | Bound by |
|---|---|---|---|---|
| Countryside (26923,25379) | 9.9-11.7 ms (target met) | 70k (was 177-240k) | 39-98% | main thread |
| Epicrotea gate (25435,25472) | 17.2-18.0 ms | 86k | 90-99% | GPU: streamed grass |
| Port (25423.4,25378.7) | 17.8-18.7 ms | 80-86k | ~90%+ | GPU: streamed grass |

- **TickGate** (`Gameplay/World/TickGate.cs`, `tick_gate_radius` 400 m, on main): far static roots and streamed
  pieces stop ticking their children. -3.4 ms countryside on the old world, -0.6 to -0.8 ms on the cut world.
- **Main-thread waits** (spotwalk, old world): physics join at 0x5B1036 (mission tick joins the async PhysX step,
  `rglPhysX_physics_engine_world` vtbl+0xD8 = 0x367C90) 15-24%; on build 20 / cut world only 6-9% (~1 ms). Far
  bodies off (fixed and variable-rate) changed nothing. Part 3 (physics near the player) is not worth doing now.
- **Gate / port GPU cost = the streamed grass** (frameab split, 2 pairs each): emptying the grass records -5 ms;
  near tree clones 0; whole-map trees (5000 m, 175 kinds) 0 even off; grass_far_distance=160 0. `flora_radius`
  (battle_settings, 0 = scene's 300 m; 1999ef2): 150 m -> gate -5 ms, port -2.5 ms, and a grass rebuild's worst
  frame 20 -> 9 ms; 200 m -> gate 0, port -1 ms. Visual pair 300 vs 200 identical (side-session-notes/flora_radius_200/).
  **Waiting on the user** (via the coordinator): (a) flora_radius 150 (visible grass edge at 150-210 m), (b) their
  foliage_quality 4 -> 3 or DLSS, (c) leave it.
- **Riding by wall clock** (the mission dt is clamped at 1/15 s; ridetour counts wall clock since bc05662): a
  100-200 ms frame every 30-60 s plus town dips. Sampled ride: the physics join is 29% of the main thread in slow
  windows (bodies of streamed pieces added frame after frame); with stream option `nophysics` it fell to 6.6% but the
  frames did not improve (other main-thread work filled in). Body batching alone won't fix riding.
- **Hitches, riding** (`ridetour:4,12`, 2026-10-20 05:37, 3.4 km at 12 m/s, 29 settlement loads): no frame over
  100 ms, worst 67 ms; typically 25-150 frames over 33 ms and 1-7 over 50 ms per 30 s (16-21 ms average). Passing a big
  town (town_B4) 396 of 998 frames over 33 ms in 30 s: a ~30 s dip to ~30 fps while it streams (piece reads 26-41 ms).
  Private bytes 16.5 -> 17.6 GB, flat in the second half. A grass rebuild every ~120 m costs 60-95 ms over 6-8 frames
  (one 17-25 ms record). Teleports (tests) give 150-190 ms frames; riding does not.

## 4b. Round 2 (2026-10-20 07:00-08:05): managed systems and idle costs

- Idle fixes (3ef8081 incl. main e0f202c; validated by ridetour 20261020_080128: 28 settlements, water 220 -> 127
  planes live, interiors load/unload): WaterStreamer full pass only after 50 m (-0.36 ms), RoadStreamer off loads
  and walks nothing (-0.2 ms, -115-185 ms first frame), TickGate full pass after 25 m (-0.2 ms), NativeSettlementLoader
  idle guard (-0.2 ms; full step every 2 s or 25 m), InteriorLoader door search every 10 m / 0.5 s (-0.15 ms).
- `campaign_tick_every` (default 1): 2 = countryside -1.2 to -1.7 ms (frameab). Integration lane runs its combined
  set with `set:campaign_tick_every=2` (branch claude/int-tick2); default 2 if the campaign behaves the same.
- `render_prep_grain` (ParallelGrainPatch, in place 0x1B8C13): 16 vs 64 no gain; keep off. The join spin's
  attribution needs a sampler, which is retired (no safe tool left for it).
- Curfew gate faces: 0.6 s per face toggle (whole-island re-flood); integration fixed far settlements (1680e73),
  a near toggle still costs ~1.2 s per settlement.
- Defender real-time scanning of freshly unpacked pieces (world lane, 07:40): MsMpEng 70-100% of a core; piece reads up
  to 372 ms in a ride. A/B with ridetour once the user adds folder exclusions.

## 5. Next steps (in order)

1. Flora: apply the user's choice (set `flora_radius` in the shipped battle_settings template if (a)); merge the
   lane branch through the coordinator.
2. Part 4, the big-town dip while riding (measure with `ridetour`): piece read is 5.8 ms median (p90 8.5) per piece; slow ones are first-visit resource loads,
   not size (keep the packer's piece size). Plan: managed work (pack reads, row parsing, read-ahead of the next
   pieces' bytes) on workers; strict budget (read only with frame headroom); warm first-visit resources ahead
   (UnpackAhead). Engine scene reads stay on the main thread (thread-local allocator).
3. Part 2, node promotion ring: TerrainLod.SetNode 31 ms for a level-10 node (prep 4, heights 6, normals 1, physics
   fill 4, heightfield 15): spread over 5 frames, heightfield one level coarser. Needs the world lane's fine data.
4. Countryside main thread on the cut world: parallel_for join spin ~22%, scene tick ~21%, kernel waits ~18%; the
   allocator lock in free (0x735000 <- 0x737670 <- 0x73B0C0, from render prep 0x1B5C62) 3-8% on the old world.

## 6. Tools

- **frameab** (`FrameBudgetAb.cs`, living test): `frameab:x,y,heading;...`, `frameab_only:<words>` (comma list, no
  spaces), `frameab_settle:N`, `frameab_reps:N`, `frameab_walk` (per-phase main-thread joins; uses the 4 ms sampler,
  see traps). Groups: road patches, flora, settlement pieces, custom assets, water (incl. streamed planes), agents,
  shadows, tick children, tick gate, far physics, far varphysics, streamed settlement pieces, streamed battle tiles
  (tile roots are not named cwe_piece_tile_: 0 found, fix the match), far stand-ins, far trees off / 1500, near trees
  off / grass off (view distance: no effect on streamed records), streamed grass / near trees emptied, flora radius
  150 / 200.
- **spot test** (`spot:x,y,lookx,looky`): `spotwalk` (main thread unwound every 4 ms for 40 s: inclusive/exclusive
  functions, kernel waits by caller, exact call sites), `spotwalkall` (all threads every 25 ms; threads in physics
  code in full), `spotsnaps` (HangSampler all-thread snapshots; ~50 s each on the whole map, so only 2 of 12 land).
- RE: `tools/re/` (disfn.py, callers.py, engregmap.py, ...); vtable + RTTI lookup: read the qword at vtable-8 (COL),
  type descriptor at COL+12, name at TD+16 (rglPhysX_physics_engine_world, rglPhysx_async_simulate_task found so).
  PhysX DLLs carry source paths in allocation calls (e.g. BpBroadPhaseABP.cpp).

## 7. Traps and gotchas

- **The 4 ms samplers froze the game in every run they were in for long** (17:54, 23:42 on 10-19; 06:45 on 10-20 with
  the guards in place). Retired from this lane's runs; use SamplingProfiler or HangSampler snapshots instead.
- **The 4 ms samplers can freeze the game** (SpawnProfiler / spotwalk / frameab_walk): a GC that starts while the main
  thread is paused in managed code waits for it and stops the sampler that would resume it. c937232 never keeps a
  thread paused in managed code (and never looks up JIT frames, a13a9e8), but a small window remains. Diagnostic runs
  only. Froze twice before the guards (17:54, 23:42 on 10-19); the runner closes the game after 3 min.
- **SamplingProfiler "stacks":** raw 4 KB scan with stale return addresses; trust only chains where each caller calls
  the next. Same pause-in-managed risk in principle.
- **The runner builds `-Project` at claim time.** Keep the run worktree stable while its run is queued.
- **`-RunFiles` deletes its files after the run.** Change a copy's battle_settings by editing it (CRLF file; Git
  Bash sed with plain `$` anchors works on it) and restore it afterwards.
- **frameab_only words are split on spaces** by the runner: use one comma list without spaces.
- **Ticket renames:** `ls -t` picks the newest ticket, which may be another session's; check the PID's command line
  before renaming (my 2026-10-19 rename once fronted the world lane's run).
- **Scene.GetFloraInstanceCount** doesn't count FloraStream's flora; use render objects.
- **Engine addresses (stamp 0x6ac88eb2):** render pools 0xD9E160; entity tick 0x1A00E0 / 0x370810 / 0x32EAF0
  (DontTickChildren 0x32EC02, override 0x27A640); list clear 0x1CC4A0 from 0x1B8750; parallel_for 0x1D6570 (r9d =
  max chunk); job push 0x447F0 (ReleaseSemaphore), worker idle 0x229190 (WaitForSingleObject 1 ms); mission tick
  0x5AF560: physics kick 0x5AFB8E, join 0x5B1036; physics tick 0x370900 (simulate vtbl+0x188, _Cnd_wait 0x370D99);
  PxSceneDesc rebuild hint qword 0x374E5C; PhysX submitTask 0xFFE20; entity slot table scene+0x99118 (count
  +0x99120).
