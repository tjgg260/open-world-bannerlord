# Engine patch: settlement piece loads off the main thread

The user, 2026-11-07, after "Why can't we use other threads??": **"Ok so let's patch the engine?"** Region one's box 3
(30 fps on R1-R4) is the furthest from done; the main thread sets the frame while the CPU sits two-thirds idle
(S2, R1: 7.4 of 32 cores busy).

## The target

On R1 (the 4.3 km ring round Sargot) NativeSettlementLoader costs **6.5 ms a frame on average and 8 of the ride's frames
over 100 ms** (s2_region1/R1_HITCHES.md, run 20261107_173024). Almost all of it is the engine's own
`Scene.Read(scene)` of a piece's `scene.xscene` into the scratch scene, then `CopyFrom` into the world: about 25 s of
main-thread time over the ride's 3,973 pieces, mostly parse and create, not file I/O (perf_piece_reads.md). File reads
are already moved to a worker by `stream_read_ahead` (being paired now). What is left is native work on the main thread.

## Steps

1. **See inside Scene.Read (queued 11-07 18:11):** R1 with `hangms:80 hangduring:piece_read`. HangSampler takes every
   thread's native stack when a piece read stalls the main thread over 80 ms. Aggregate the main thread's frames by
   native function (tools/re: disfn.py, callers.py, minidump_stack.py) and split the time into XML/binary parse, entity
   creation, mesh/material/texture lookups and first loads, physics body creation, script OnInit (managed callbacks),
   and locks waited on.
2. **Pick the patch by what dominates**, in this order of safety:
   - a. **Work the build can do once:** if physics bodies or mesh lookups dominate, pre-cook them offline per piece
     (the builder already writes per-piece folders), so the runtime read creates less.
   - b. **Split the native read:** if parsing dominates, find the parse step's entry and whether its output (an
     in-memory scene description) can be built on a worker and handed to the main thread's create step (engine RE: its
     allocator, string tables and resource-manager locks).
   - c. **Read into the scratch scene on a worker:** only if steps 1 and 2b show the scratch scene's read touches nothing
     shared without a lock. Script OnInit callbacks must still run on the main thread (WorkerMarshal's rule).
   - d. Fewer, lighter pieces: the hybrid world's cut cores (5,388 roots fewer in the 9.8 km window) and offline
     splitting of heavy pieces. These are not engine patches, and they are measured alongside.
3. **Every patch follows the engine-patch rule** (vision-agreed, 2026-10-22): caves only in memory we allocate, never the
   engine's code section; stamp- and byte-checked against the expected bytes before writing; behind a battle_settings
   switch (default 0 until its pair); logged at start-up; undone when the world closes.
4. **Proof:** R1 pairs, patch on against off, back to back (about 5 ms spread between runs), plus a crash-free
   R1 x3 and the region's interiors and sieges smoke words, since sieges and interiors load pieces too.

## Step 1, first data (run 20261107_191648: R1, hangms:60 hangduring:piece_read)

- The ride: mean 37.2 ms, p95 60.0, 30 frames over 100 ms. Only 3 piece reads stalled over 60 ms; the loader's biggest frames
  (344, 234 ms) are its per-settlement totals spread over steps, or several pieces in a frame.
- Slow pieces are small: Charas (town_V7) pieces of 14-19 entities read in 81-82 ms (copy 1-2 ms). Size doesn't explain it.
- Sample 3's main thread waits in Windows file I/O (ntdll+0x161E14 <- KERNELBASE+0x22B1D) under Native+0x78300 <-
  Native+0x27D314: **the engine's read loads resources (meshes, textures, materials from the packages) from disk,
  synchronously, the first time a piece uses them.** stream_read_ahead warms the xscene file only, not those resources.
- Samples 1-2 sit in Native+0x1C81AB <- 0x1C1F5A <- 0x4C5341 and Native+0x1562D0 <- 0x151678 <- 0x153D12 (to name with disfn).
- Leads: (a) a resource read-ahead -- warm, on a worker, the package regions the next pieces will use (from their xscene's
  prefab/mesh names) into the OS cache; (b) find the resource manager's load call under 0x78300 and whether it has an async
  path; (c) MetaMesh.PreloadForRendering ahead of time (main thread, but at load or spread).
- Next: hangms:30 hangmax:400 for more samples, each tagged with the piece being read.

## Step 1, 87 samples (run 20261107_193348: hangms:30, tagged)

Where the main thread was inside piece reads (return addresses resolved with scratchpad iat_at.py):
- **VirtualFree / VirtualAlloc: 19 of 87.** Native+0x7366B1 is right after VirtualFree(ptr, 0, MEM_RELEASE) in a wrapper
  (0x736680: free, stats via 0x734e30); Native+0x736AC6 after VirtualAlloc(MEM_COMMIT) in 0x736a50 (reserve in 4 MB units
  via 0x736910, then commit). Both serve 0x736b00, a 4 MB-aligned segment allocator with a retry loop (cmp ebp,0x64). Chains:
  free <- 0x738E71 <- 0x73C7C4 <- engine objects; alloc <- 0x736EAA <- 0x739B45 <- 0x73B1C6 <- 0x73BA5B <- 0x73BB80 <- 0x73BCB9.
- **_Cnd_timedwait: 13** (Native+0x2C8CB): the main thread waits on another thread.
- a virtual call at 0x521F21: 10; an engine loop at 0x15628C/0x1562DC: 11; CreateFileW: 3.

**The allocator is mimalloc 1.7** (its option table is in the DLL: segment_cache, reserve_os_memory, segment_decommit_delay,
eager_commit_delay, reset_delay, allow_decommit...; env "mimalloc_<option>"). So the segment churn is configurable with **no
code patch**: MIMALLOC_SEGMENT_CACHE (keep freed 4 MB segments) and MIMALLOC_RESERVE_OS_MEMORY (KiB; one arena reserved
up front). First try (run 20261107_195121, an older DLL, no samples): mean ~34.1 ms vs ~35.6, over 100 ms 27 vs 29, worst
369 vs 507 -- inside the spread. **The pair** (same DLL from main, back to back, profiled): A without, B with
MIMALLOC_SEGMENT_CACHE=64 MIMALLOC_RESERVE_OS_MEMORY=4194304; queued 19:52 at the front. If B drops the VirtualAlloc/Free
samples and the frames, the fix is a launch environment setting (the shortcut and the runner set it).

**The pair (same DLL, back to back):** A without (run 20261107_201356): mean 35.4 ms, p95 56.1, 37 over 100 ms, worst 442,
memory-call samples 26 of 94, private 22.3 GB. B with SEGMENT_CACHE=64 RESERVE_OS_MEMORY=4 GiB (run 20261107_202349):
34.4, 55.7, **22 over 100**, 480; memory samples 19 of 96 (alloc 2, **free 17**); private 23.1 GB (+0.8). The alloc side
mostly went to the arena; the frees still release to the OS. They come from mi_free (0x73c740) at 0x1AA701 (a temporary
buffer at the end of 0x1a9f30, by the read's script pass 0x1aa010 -- each Read walks the whole scratch scene) and at 0x1B5B82
(a container's storage in 0x1b50f0). Likely the 4 GiB arena filled (the game holds ~23 GB) and big segments fell back to the
OS. **Ride C** (queued 20:30): RESERVE_OS_MEMORY=24 GiB (address space only). If its frees still hit VirtualFree, the next step
is a code patch: reuse that buffer in 0x1a9f30 (or a size-classed cache in front of mimalloc's huge-segment free).

**Ride C** (12 GiB arena, run 20261107_204057): mean 34.7 ms, p95 55.5, 35 over 100 ms, worst 476; private at the ride's start
21.9 GB (A 21.0, B 21.6): the reserve does not commit up front (the commit-limit worry is answered). Memory samples free 16 /
alloc 2 of 87: the frees reach the OS whatever the arena's size, and B's 22 hitches did not repeat (noise). **Verdict on env
settings: at most ~1 ms; not shipped.** The frees need a code patch (reuse the temporary buffer in 0x1a9f30 / the container in
0x1b50f0). Worth ~1 ms: memory calls are ~1/5 of the piece reads' stall time, the reads ~6.5 ms of the frame. The world-size
cost (~13 ms, below) is the bigger target.

**A piece read costs the same whatever is in it (S2):** a fit over 50 settlement loads on R1 (10,424 pieces, 130k entities) gives
read+copy ~13.1 ms a piece with a per-entity term ~0 -- a fixed per-read overhead (the scratch-scene walk, the temp buffer's
alloc/free through mimalloc's OS path, the file open). So the lever is fewer reads: **stream_piece_merge=k** (S2) concatenates
k neighbouring pieces of a settlement at unpack, on the worker (same entities, same transforms): town_V1 386 -> 129 at k=3.
Expected ~25 of R1's 36 s of piece loading saved; the R1 pair with ride shots decides. Deferring props inside pieces saves ~0.

## Second target, revised (S2, 11-07 21:30): the per-frame walk over every entity

S2's pricing (s2_region1/AB_PRICING.md): streaming costs the same in both worlds; the whole map's extra ~7 ms is in the standing
frame and no hide-switch explains it, so it is per-entity engine work done whether drawn or not. Mini walks 114,072 entity
slots a frame at spot 1 (FrameBudgetAb.EntitySlots; the list cleared at Native+0x1CC4A0), plus 1024 terrain nodes. S2's removal
pairs give the cost per thousand slots. Patch idea: find the per-frame pass over the scene's entity list (from 0x1CC4A0's
callers) and what it does per entity (tick, bounds, flags); skip static far entities there (a flag we set on far pieces,
stand-ins and roads), with the same rules as above.

**What the walk does (RE 11-07):** Native+0x1CC4A0 is a parallel-for job body (no direct callers; the job system calls it by
pointer): for i in [begin, end) it calls **0x329960(entity)**. That one compares a version pair (word [e+0x2dc] against
[e+0x2d8]) and returns at once when equal; otherwise (flags [e+0x311]&4, [e+0x300]) it resets and rebuilds the entity's
bounding box. So for the static majority the per-entity work is a few loads -- the cost is touching 114k entities' memory
every frame (cache misses), spread over the workers while the main thread waits. Levers, in order: (1) fewer entities --
merge static far entities (stand-in chunks, road segments, flora units) into fewer at build time; S2's removal pairs price
each thousand; (2) an engine patch keeping a dirty list so clean entities are never touched -- a change to the engine's data
structures, last resort.

**Closed (S2's PROF, 11-07 23:50):** removing 27,946 entities (19 %) at R1 spot 1 moved the standing mean by < 0.03 ms per 1000
(19.8 ms baseline, 148,831 entities); 0x1CC4A0 is under the top inclusive list's 7.6 % cut. The standing main thread waits on
workers (job joins ~10 %, physics join 8-13 %, scene tick ~20 %). Standing ~20 ms is within the mean bar; **loading is the lever**
(stream_piece_merge=3: R1 30.4 ms). No builder merge of entities for frames.

## (Earlier) Second target: far terrain nodes (S2, 11-07)

The 9.8 km window rides R1 at ~22 ms against 35-36 on the whole map (hybrid session's pair, runs 20261107_190607 and
_181706): ~9.6 ms of it engine-side. What grows with the world: terrain 1024 nodes (NodeCapPatch 32x32) against 36; far
stand-ins 312 settlements / 3740 chunks against 38 / 496; roads 1500 segments against 186; terrain palettes 543 against 35.
S2's frameab on both worlds prices everything with a switch; what it leaves unexplained is most likely the terrain, which has no
per-node switch (only GetTerrainNodeData / SetTerrainDynamicParams). Patch idea: skip or coarsen far nodes in the engine's
terrain LOD and render pass (RE the node visit, with the same rules as above).

## State

- 11-07 18:11: the sampling ride is queued behind the thread-count rides and the hybrid R1 pair.

## Step 2 (S2, 2026-11-08 evening): what in the read is main-thread-only -- RE so far, and the plan

TaleWorlds.Native 1.5.6 (the running DLL), static RE.

**Entry points** (engregmap / regmap): Scene.read 0x4C4D90, read_in_module 0x4C4F30, read_and_calculate_initial_camera
0x4C5420, clear_all 0x4C3960, create_new_scene 0x4BEDF0, **Scene.set_owner_thread 0x4C9140**.

**Scenes have an owner thread, and nothing checks it.**
- set_owner_thread stores GetCurrentThreadId() at scene+0x798.
- The Scene constructor (0x19E130, at 0x19F656) stores the creating thread there too; 0x965EE6 writes -1.
- No shipping code compares a thread id against scene+0x798 (a sweep of every [reg+0x798] operand). So there is no runtime
  guard: whether a read may run off the main thread depends only on what the read touches.

**The engine's own precedent.** Native mission loading is asynchronous:
- MBMission.initialize_mission (0x6F5350) calls Mission::initialize 0x5BE9B0, which sets the load state
  mission+0x10448D8 = 1 and calls 0x5BC0A0.
- 0x5ADA60 sets the state to 2 (get_is_loading_finished 0x6F65E0 tests == 2).
- Managed MissionState then calls Scene.SetOwnerThread() on the main thread (FinishMissionLoading).

So the engine itself builds a scene with ownership handed back afterwards. Still to find: whether 0x5BC0A0 / 0x5ADA60 run the
scene read on a loading thread or spread over main-thread ticks, and where it puts the script components' init.

**Known main-thread-only work inside a piece read:**
- **The script pass 0x1AA010.** It creates and initialises script components, which reaches managed code (ScriptComponent
  OnInit, our Harmony prefixes such as InteriorLighting.LightCyclePrefix). Managed engine callbacks off the main thread
  break WorkerMarshal's rule.
- **First loads of meshes, materials and textures** under 0x78300 / 0x27D314. Synchronous file I/O; thread safety unknown.
- **The allocator:** mimalloc 1.7, thread-safe by design.
- **CopyFrom into the world:** world scene and physics, so main thread. Not part of this step.

### The plan (no patch until A and B are done)

- **A. Measure on today's build** (merge 3, the fixed sampler): one R1 ride with `hangms:30 hangduring:piece_read`, stacks
  tagged by piece. Split the read's main-thread time into:
  - xml parse;
  - entity create;
  - resource first-loads;
  - the script pass;
  - allocator;
  - waits.

  The 11-07 split was taken before merging and on the older DLL.
- **B. RE the read's call tree** from 0x4C4D90 (0x1A9E10, 0x149460, 0x1A9F30, 0x1AA010). For each stage, list the globals it
  touches and whether they're locked: the resource manager, string and name tables, the job system, managed callbacks. Also
  finish the mission-load precedent: which thread and when scripts init.
- **C. Candidates, ranked by safety. Each is behind a switch (default 0), with an R1 on/off pair, the interiors and siege
  smokes, and a crash-free R1 ×3. Scripts initialise in the same order on the main thread.**
  - **C1.** Read the scratch scene on a worker with its script pass held back. A thread-local flag skips the 0x1AA010 call
    inside the read, and the main thread runs it before CopyFrom. Only valid if B shows the parse and create stages touch
    nothing shared without a lock.
  - **C2.** If resource first-loads dominate: touch the next pieces' meshes and materials ahead, on a worker if the resource
    loader is safe there, else spread on the main thread.
  - **C3.** If neither is safe: say so, and keep the lever at fewer reads (merge k).

### Step 2A result: R1H_a (2026-11-08 19:00, merge 3, sr1 on, hangms:30 hangduring:piece, 91 samples)
The ride: mean 24.5 ms, p95 45.0, 28 frames over 100 ms (with the sampler on). Each sample is the main thread's stack inside
ReadAndCopy, phased by markers on the stack:

| phase | samples | what is innermost |
|---|---|---|
| Scene.Read's script pass (0x4C5339 / 0x1AA65F) | 25 (27 %) | 17 managed script OnInit callbacks (native→managed at 0x3BEE7B) calling back into native; 6 native |
| CopyFrom into the world (0x1A1E0E / 0x1BCDFB / 0x32E8DA) | 21 (23 %) | 12 script OnInit callbacks again (createScripts); 7 native: physics resources from disk (0x78300 ← 0x27D314 ← 0x364011), PhysX |
| our own managed code and the CLR in ReadAndCopy | 21 (23 %) | 12 in one mscorlib leaf chain (+0x550640 ← +0x559ED0 ← +0x559E51), JIT, GC |
| Scene.Read's parse+create (0x4C532A, 0x1B33A0) | 18 (20 %) | 11 mimalloc VirtualAlloc/Free |
| scratch create / finishing / ClearAll | 6 (7 %) | |

**The scripts' OnInit runs twice per piece:** once in the scratch read's script pass, again in CopyFrom's createScripts.
Their dominant native callee is PhysicsShape.process_preload_queue (0x153C80, reg id 0x345; the 0x15628C loop). That's
DestructableComponent.OnInit and SiegeLadder.OnInit preloading their destroyed-state bodies: every barrel, crate and fence,
twice.

**Our own code:** step timers are now in the settlement log line (71bc9b00): Scene.Read, CopyFrom, the dead-slot walk
(DeadScratchSlots: the scratch scene's whole slot table, one ReadProcessMemory per live slot, every piece), HasScripts, the
light scan, counts and purge. R1_steps is queued to price them without the sampler.

**What this means for C1:** a worker-side read is blocked by the script pass. That's managed code, so it must stay on the
main thread in today's order. Only parse+create (~20 %) could move. The bigger behaviour-identical levers this data shows are:
- **(a) Our managed per-piece overhead (~23 %).** Pure C#, same results.
- **(b) The duplicated script pass.** Running OnInit once instead of twice would be more native, not less, but it changes
  today's order, so it isn't behaviour-identical by the agreed rule. It's the coordinator's call.
