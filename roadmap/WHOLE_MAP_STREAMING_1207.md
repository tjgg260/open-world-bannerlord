# The whole map on the streamed world: state on 2026-12-07

Owner: the mods-open-world session (branch `claude/mods-open-world`). The user's goal, 12-07: "Keep building the streaming
capabilities until we can open our whole world", then "I want our streaming to be seamless so it looks like the whole world
is always loaded".

## The player moment

I start a new game at Sargot. The loading screen lifts on a finished valley: every farm, village and castle out to the
horizon is already there, and as I ride nothing appears in front of me. Pillars: land with a story; light and air.

## What was wrong

The whole-map build `cwe_naval_w1` (CalradiaWorldEngineHybrid, 32 x 32 nodes, 52 km, 568 settlements; fb2's `w1_slot.ps1`,
12-06/07) ended with "placed-layer gate FAILED: the build does not install": the road verge fringe was 0.1402 % of the map
against a floor of 0.3 % (`placed_gate.py`, `--road-edges`). `world_build_inslot.ps1` then skips every after-build step.
The scene left behind still held all 568 settlement groups, 145,763 road decals, 3,465 countryside units and the water
planes: 459 MB of xml, 2.05 M entities.

Loaded as it was (runs 20261207_121335 and 20261207_123644) the game committed 51-52 GB, Windows logged "low virtual
memory" (System event 2004) and the game died 10-25 s after the world opened. The streaming system itself was never at
fault.

## What was done

| Step | Result |
|---|---|
| `stream_settlements.py --pack --road-stream --tile-stream --water-stream --shell-keeps --shell-mesh-cap=60` on the built scene (`cwe_master_tools\w1_stream_work.ps1`, a no-game slot, about 90 s) | scene.xscene 459 -> 12 MB; 26,055 entities; 125,217 pieces in 4,044 packs; 310 far shells |
| spots, alleys, workshops | 93,157 spots in 495 settlements; 570 alley areas; 174 workshop areas |
| ship lanes, port berths, interiors4, interiors, siege layer, gate scan (`-Steps rest`) | all exit 0; 27 of 29 sea ports with a berth; 54 interior scenes; 266 gates, 0 broken; no settlement cut off from its land |
| `c1426817` the big-scene buffers size with the scene from 10 MB up | the 12 MB scene had fallen back to the engine's 4 MB arena and crashed at Native+0xE0688 (run 20261207_134603) |
| `adae7e00` the test runner refuses a scene.xscene of 64 MB or more with no `native_stream_<scene>.tsv` | the escaped defect's rung-2 check |
| `d5943c5c` `load_hold_units_m` 2500, `load_hold_cap_s` 60, `far_shell_budget_xml` 6000 | the ride trio below |

The Whole module's top-level files are hard links or copies of Hybrid's: `cwe_master_tools\whole_sync.ps1` after any step
that writes them (never `SubModule.xml`: the DLL build writes that).

## Measurements

The world opens: run 20261207_141230, `PASS harmony`, `PASS saveload`, `AUTOTEST DONE`, no crash file. Peak private 37 GB
(52 GB before), VRAM 7.9 of 8.2 GB.

The ride trio (R1 loop, 4,263 m at 12 m/s, `rideshots:120`, `set:pop_gate_log=1`; things appearing in view after the
loading screen, by the pop gate):

| Run | Ring / shells | Screen lifts | In view | Pieces | Townsfolk | Parties | Signposts |
|---|---|---|---|---|---|---|---|
| 20261207_142437 | 1000 m / 1500 xml (4 shells stand) | 34 s | 37 | 23, nearest 306 m | 7 | 6 | 1 |
| 20261207_144528 | 2500 m / 1500 xml | 52 s | 28 | 16, all 2.4 km or more | 5 | 5 | 2 |
| 20261207_145729 | 2500 m / 6000 xml (20 shells stand) | 52 s | 21 | 15, all 2.4 km or more | 5 | 0 | 1 |

- With the 1000 m ring the 165 units out to 2.5 km filled in over the first six minutes of the ride: the loader works
  through them nearest first at the frame governor's floor.
- 12-13 of the remaining piece appearances are castle_B1 coming back within 2.5 km behind its own far shell (from run
  three on the shell stands the whole time). They are probably like for like and not a visible change; not checked by eye.
- The townsfolk appear 13-47 m away: the cast of a village spawns when the visit starts ("people: visit to Calioc"), not
  before. The shipped world does the same. For the people owner, not this branch.
- All three rides are VOID for frame timing: the machine guard saw free memory under 3,000 MB (least 228-332 MB). Their
  frame lines (p50 32-33 ms, p99 255-260 ms, worst 1.0-1.2 s) are a floor, not a verdict.
- Private memory climbs 35.4 -> 39.4 GB over the ride. A leak or a cache filling: not known.

Photos: `look_qa\whole_map_ride_1207`, `whole_map_ride_hold2500`, `whole_map_ride_shells6000` in the main checkout (not
committed).

## Where the 37 GB goes (run 20261207_141230, sampled every 2 s)

| Stage | Private |
|---|---|
| campaign up, before the scene | 7.2 GB |
| scene read (terrain.bin 661 MB, navmesh.bin 578 MB, the 512 MB xml pool) | +11 to 12 GB in 8 s |
| terrain flora masks read whole (10,417 masks) | +2.6 GB |
| mission start, before the prewarm | 28.3 GB |
| every piece resource prewarmed (12,275 distinct entities, 2,580 bodies) | +3.1 GB |
| pieces within 2.5 km, flora cells, people | 34-37 GB |

VRAM: 1.8 GB at the scene open, +3.7 GB at the terrain lists (3.4 GB of it the R8 weight slices: 8,417 of them; land
nodes at level 9, 67 town nodes at 10, 16 layers on most land nodes), +2 GB at the first frame.

## Open, in order

1. **Memory to what a player has** (a 16-32 GB machine). The terrain layers are still held whole-map at full detail.
   Cheapest first: a layer cap of 8 on the weight slices (builder; about -1.7 GB VRAM, needs the ~12 h rebuild); the flora
   masks on demand by node instead of whole (2.6 GB); the prewarm limited to the cultures within reach (up to 3 GB); the
   navmesh by region. Each needs its own design note and offline proof before a build.
2. **The climb over a ride** (4 GB in 4 km): one soak ride with the per-settlement private lines read
   (memory note streaming-leaks has the method).
3. **The placed gate on a whole map.** `road_verge` is reported as a share of all 1,024 nodes. 46 % of this map is sea and
   most land nodes paint at 3.2 m a weight texel, so the valley's floor of 0.3 % cannot be met by the same paint. The
   gate's owners (S5, faster-builds-2) decide: a floor by land with roads, or a whole-map floor. Until then a whole-map
   build stops at this gate and its after-build steps have to be run by `w1_stream_work.ps1`.
4. **The steps after the wrapper in `w1_window.ps1`** have not run on w1: the water field, the light steps
   (`window_light`, proxy, PRT), the oddity gate.
5. **The 18 s stall** in run 20261207_141230's play test (cwe_hang.txt, three samples): probably the save/load reload;
   not confirmed.
6. **Looks from the ride photos:** a flat grey hill face at frame 2040 (quarry or mistake?), the rider's head turned
   sideways, Sargot pale from afar.

## Not checked

Night; the ports and the sea; any place but the Sargot loop; battles and sieges on w1; the mods on w1; a long session.

## Memory work, 12-07 afternoon (the user: "don't shrink it - do your recommendation")

The map keeps its size; the layers held whole-map at full detail become near / far or on demand.

| Item | Result | Proof |
|---|---|---|
| Flora masks mapped from their files (`flora_masks_mapped`, on) | private at the loading screen's end 34.6 -> 31.8 GB, peak 35.3 -> 32.2 GB; the same 3,630,769 trees placed | pair 20261207_151156 -> 20261207_151650; `d2a7875a` |
| The pieces' prewarm off (test option `noprewarm`) | about -1 GB, no VRAM change: the ring's pieces load the same meshes anyway. **Cut: not worth building a regional prewarm** | 20261207_150518 against 20261207_141230 |

### What holds the rest (run 20261207_152233, `alloc_trace.txt`, the loading screen's end; run 20261207_153054 for the census)

Blocks of 1 MB and more: 9,060 MB in 1,734 blocks. PhysX by its own allocation listener: **5,515 MB in 763,511 blocks**.

| Holder | Size | How it is known |
|---|---|---|
| **PhysX: 2.35 M static actors in each of its two scenes, 4.47 M capsules** | 5.5 GB | census: 98 % are more than 4 km from the player, 1.9 M beyond 16 km. NpRigidStatic 818 MB of pool slabs, CmPreallocatingPool 1.06 GB, PxsDefaultMemoryManager 1.05 GB, the pruning pools 0.8 GB. The battle lane's census on the old world (630 k statics, 1.03 M capsules) named them: the map-wide flora trees. This world's far-flora budget is 4.4 M, four times the old one |
| Navmesh (5.5 M face records of 320 B at Native+0x405F9B, 40-byte records at 0x405F1D, tables from 0x3FFxxx) | 2.4 GB | the 1,692 MB and 434 MB blocks, called from the scene read 0x1B7D63 |
| Terrain weight images kept on the CPU (node+0x720: flora placement and `FloraStream.PrepareFor` want them) | about 2.8 GB | 1,063 blocks of 1 MB = the level-10 slices; levels 9 and 8 are under the trace's 1 MB floor |
| The xml pool | 512 MB | Native+0x415B25 |

### Next: tree trunks collide only near the player

The far trees keep their look; only the trunks within reach get a body, as `flora_bodies` already does for the cell trees
(80 m). Expected: about -5 GB on this world, about -1.4 GB on the shipped one, and the battle lane's per-frame merge of
every static box (16-20 ms, memory note battle-physx-static-churn) shrinks with it.

What is known about where the bodies are made (TaleWorlds.Native.dll 6af2ff4c, this build's RVAs, not canon):
- 97-99 % of the load's `addActor` / `attachShape` calls come from `rglPhysX_physics_engine_world`'s method at
  **0x3673C0** (vtable 0xB08780, slot +0xF8), on the load's workers (run 20261207_153737, PhysxChurn installed before the
  world opens: `attachShape` from 0x3674DA, `addActor` from 0x367505).
- The class's own wrappers call it: slots +0x60 (0x366770), +0x68 (0x366C00), +0xC0 (0x368450), +0xF0 (0x366F80),
  +0x118 (0x367C60), +0x120 (0x361AB0).
- Not found yet: which flora function calls a wrapper for each tree. `call [rax+0xF8]` at 0x3D2C4F / 0x3D4434 is another
  class (doubles to floats: not this). The next step is dynamic: a hook on slot +0xF8 that records the callers' stack for
  the first calls on a worker (AllocTrace's stack capture), then the flora function's flag or kind record that decides it.
- The far-tier trees' positions are already in C# at load (SeasonFlora's thinning reads all 3.63 M), so FloraBodies can
  give the near ones their trunks.

Tools left in `C:\Users\tjgg2\cwe_master_tools`: `w1_pair.ps1` (a whole-map load pair with the memory sampler),
`w1_alloc.ps1` (the dump run), `xref_calls.py`, `vtable_at.py`, `vcall_scan.py`.

### State at 16:00 on 12-07 (hand-over)

- Tip `80dd7ecd`. Test-only hooks added after the table above: with a run file `alloc_trace.txt=1`, `LivingWorld.Open` installs
  PhysxChurn before the world opens, drains it on a 20 ms timer and asks HangSampler for an all-thread snapshot a second; the load
  gate, when the screen lifts, writes `alloc_trace_screen_down.txt` and logs PhysxChurn's callers, PhysX's scene stats and the
  static actors' census. The snapshot run has NOT been run: the user stopped a launch at 15:40 and no game run is to start without
  their word.
- The run to do next (it needs a DLL rebuild first: `whole_dll_021.ps1` in a no-game slot):
  `cwe_master_tools\w1_alloc.ps1`. Then in its cwe_log: the "THREADS snapshot (world load N)" blocks whose worker stacks pass
  through Native+0x3673C0..0x3675D5; the frames above name the flora function that asks for each tree's body.
- Static search that did NOT find the caller (do not repeat): direct calls and vtable pointers to 0x3673C0 and to the six wrappers
  (all virtual, one vtable each); `call [reg+0xF8]` in 0x3D2640 / 0x3D3B00 (another class, doubles to floats) and in the loops at
  0x415820 / 0x415890 (another class, a bool argument).
- Paused, not lost: the mod batches (batch 1 passed in play with one crash on quit to recheck; batch 2 stopped twice, on
  InterestingClans and AutoBattleFormation, both now out of the lists; batches 2-5 to rerun with
  `cwe_master_tools\mod_batches_minihy.ps1 -From 2`).

### flora_free_weights (built 16:05, not run)

`flora_free_weights` (0): the post-load free (canon 0x426900) frees, per node, +0x888, +0x890, +0x820, the height image +0x828, then
the 16 layer weight images +0x720..+0x798. A grass-streaming world skipped the whole loop (`KeepAll`). With the switch on and the
world's terrain flora masks armed, a 7-byte jump at canon 0x42697E (this build 0x42710E) goes straight to the weights' loop: the
weight images are freed as the engine frees them for every other scene, the heights stay for the streaming's placement. Expected:
about -2.8 GB on the whole map. Offline: the site's bytes and the loop start (site + 0xAE, `mov edi, 0x720`) match in the installed
DLL and the canon map; scratch compile clean.

To prove (needs the user's word for game runs): `w1_pair.ps1 -Name weights -A set:flora_free_weights=0 -B set:flora_free_weights=1`
(private at the loading screen's end, the same trees placed), then the R1 ride with `=1` and the shots: grass and near trees must
keep coming as the rider moves (a crash or bare ground past the first square means something still reads a weight image), and one
save / load. Risk: if the masks file fails to load after the switch has taken effect, placement meets freed images.

### The failed placed gate, read again (16:15): it is a real look fault, not only a share-of-the-map artefact

Correction to open item 3 above. From the builds' own logs:

| World | Nodes | Sea | Road paint | Road verge | Verge / road | Verge, share of land |
|---|---|---|---|---|---|---|
| rm89vc18 (the valley, 0.2) | 36 | 17.0 % | 1.2 % | 0.5562 % | 0.46 | 0.67 % |
| cwe_naval_w1 (the whole map) | 1,024 | 46.2 % | 2.9 % | 0.1402 % | 0.048 | 0.26 % |

The sea explains a factor of about 1.5. The rest is the verge itself: against its roads it is ten times thinner on the whole map.
The likely cause is the weight texel: the valley's nodes paint at level 10 (1.6 m), most of the whole map's land at level 9
(3.2 m), and a band under two texels vanishes (memory note bands-need-two-texels; the same thing emptied p17f's verge). So the
whole map's roads outside the town nodes have almost no fringe, and roads that read are the user's open complaint (12-02).
For S5 / faster-builds-2: the fix is in the paint (a verge of two texels at the node's own level, or the fringe as flora / decals
on level-9 nodes), not in the floor. The gate was right to fail; what was wrong is that a failed gate left a loadable,
unstreamed world behind (now refused by the runner, `adae7e00`).

### flora_free_weights: FAILED its ride (16:30), stays 0

- Load pair 20261207_161459 (0) -> 20261207_161933 (1): private at the loading screen's end 32.2 -> 29.3 GB, peak 32.8 -> 29.8 GB,
  the same 3,630,769 trees, both PASS, no crash.
- Ride 20261207_163012 with it on: the whole 4,263 m, no crash, 20 things appearing in view, private 33.9 GB at the end (39.1-39.4 GB
  without it). **But the rider draws as an exploded mesh from the first shot to the last** (`look_qa\whole_map_ride_weights`); ground,
  grass and trees look right. Memory corruption with no crash and no failed check: only the shots showed it.
- Reading: the free releases something that is still owned or shared elsewhere. Not known which; the first suspect is the node
  images our own code put at node+0x720 (TerrainPalettes, the list padding's fillers), which the engine's free would hand back to
  its allocator. Before another try: for each node, who made each +0x720 image and what its +0x10 / +0x11 flags say.
- A milder case without the switch: `whole_map_ride_hold2500` frame 4200 shows a black torn shape where the rider's cloak is
  (run 20261207_144528). So a rare corruption of the rider's mesh exists already; not explained.

### Where the far trees' bodies are made: found (run 20261207_163453, thread snapshots through the load)

One worker stack: `Native+0x3674DA < Native+0x3E9EB5 < Native+0x1C1DFB < Native+0x5AEA03 < Native+0x64BD4A` (this build's RVAs).

- The function is **0x3E9780..0x3EA344** (canon call site 0x3E9725). Its per-instance loop starts at 0x3E9AE0:
  `r14 = [r10+0x80]` is the instance array, `r13` the offset of one record: position x, y, z as floats at +0, +4, +8, the
  variation index as a byte at +0x20. `rsi` is the kind: its variations at [rsi+8..+0x10] (or [rsi+0x28..+0x30] when
  `[[rdi+0x2168]+0x409A0]` is set); the variation's body shape is at variation+0x38.
- Two tests decide a body, at 0x3E9B4F and 0x3E9B63:
  1. `test rbx, rbx / je` : the variation has no body (no `body_name`) -> none.
  2. `call 0x1C4150(scene = [rbp+0x1D8], &position) / test al, al / je` : **the engine's own gate**. 0x1C4150 takes the
     scene's boundary polygon (0x1C2FF0, three points or more, with the flag at scene+0x2A0C9; else a second polygon from
     0x1C2D80) and tail-calls the point-in-polygon test 0x72C400. A tree outside the scene's boundary gets no body. Our
     whole map's boundary holds the whole map, so every tree gets one.
- So the cut has a natural seat: the call at 0x3E9B63. Two designs, both with the same second half:
  - A. a cave there answers "no" for our world's trees (or beyond a radius of the start), so the load makes no map-wide
    bodies;
  - B. the same by data (bodiless copies of the far tier's kinds; the scene names them in four `<mesh name=...>` entries a kind).
  - Second half, needed by both: trunks near the player. FloraBodies gives them to the cell trees within 80 m today; it has
    to take the far tier's trees too, from the same instance arrays SeasonFlora already walks at load. Without it a rider
    passes through about a third of the trees near him.
- Proof wanted: the census (2.35 M static actors a scene now), private at the loading screen's end (about -5 GB expected),
  the fell_tree and collision words near the player, and a battle's PhysX phase (the static merge should shrink).

### flora_masks_mapped: turned OFF again (17:35) -- it crashes a second world open

- Batch 2 of the mods (run 20261207_171907) saved, went to the menu, loaded, and crashed as the world opened again
  (EXCEPTION 0xC0000005 in mscorlib on a load worker, a pointer made of float bits).
- The same test with no mods on MiniHy and the current build: run 20261207_172655, `PASS harmony`, then EXCEPTION 0xC0000005 at
  Native+0x6FC23 (read 0x4426898F257) on a load worker. With `set:flora_masks_mapped=0`: run 20261207_173421, `PASS harmony`,
  `PASS saveload`. So the mapping is the cause; `load_hold_units_m` 2500 and `far_shell_budget_xml` 6000 were on in the passing run.
- Default back to 0 (`d97fc31c`). The 2.8 GB it saved on the whole map is given back: **measured memory there is about 35 GB again**
  (the 32.2 GB figure above was with the mapping on).
- Why a second open breaks it is not known. Not it: WorldStatics (the field is not registered), a free in TerrainFloraMasks (there
  is none), a writer among our callers (none found). Untested ideas: something reads into or frees through the records' data
  pointers at the first world's end; the sampler reading past an image's end (harmless in a heap block, a fault in a mapping).
- **What went wrong in the proof:** its pair was two loads with `play:harmony` only, and the rides never reload. From now on a
  change to what a loaded world holds is not proven without `saveload` (a second world open in the same process).
- Still to check on the whole map itself: its own save / load with the mapping off after these changes (run 20261207_141230
  passed it before them).

**Addendum, 17:40.** The second bisect arm, mapping ON with the old `load_hold_units_m=0`, `load_hold_cap_s=20`,
`far_shell_budget_xml=1500` (run 20261207_174022, MiniHy, no mods), also passed `saveload`. So far:

| Mapping | Hold ring / shells | Result |
|---|---|---|
| on | 2500 / 6000 | crash on the second open, twice (20261207_171907 with batch 2's mods, 20261207_172655 with none) |
| off | 2500 / 6000 | PASS (20261207_173421) |
| on | 0 / 1500 | PASS (20261207_174022) |

Either the two interact (the wide hold loads the near flora cells on workers before the screen lifts; a mapping's first touch of a
page is a disk read, which changes those workers' timing), or the crash is intermittent. One run an arm does not tell. The default
stays the combination that passed (mapping off, 2500 / 6000). To settle it: each arm three times, and mapping on with only one of
the hold ring and the shells changed.

### State at 17:55 on 12-07 (hand-over, replaces the 16:00 one)

**Safe state.** Tip of `claude/mods-open-world`; `flora_masks_mapped=0`, `flora_free_weights=0`, `load_hold_units_m=2500`,
`load_hold_cap_s=60`, `far_shell_budget_xml=6000`. The Whole module's DLL was rebuilt from it at 17:52 (it carried the mapping on
from 16:10 to 17:52). Whole-map memory: about 35 GB at the loading screen's end.

**The mod batches (MiniHy, `mod_batches_minihy.ps1 -From 2`).** Batch 1 passed in play. Batch 2 has stopped six times; each cause was
read from the run's rgl log ("Better exception window unhandled exception: ..." and the frames under it):

| Run | Cause | Done |
|---|---|---|
| 20261207_132204 | InterestingClans: clan data breaks new-game hero creation | out of the lists |
| 20261207_133044 | AutoBattleFormation: `Mission.get_Agents` missing in 1.5.7 | out |
| 20261207_164357 | RMS: `Formation.GetUnderAttackTypeOfUnits` missing (also named by gfrontsMoreBattleShouts, WarCryWarHornOrderHorns) | all three out |
| 20261207_165644 | ArtemsLivelyAnimations needs ArtemCore.dll | ArtemCore added before it |
| 20261207_170849 | RandomEvents: its ini lacks a section its DLL reads | out |
| 20261207_171907, 20261207_175024 | **open**: after save, menu and load, the world's second open crashes in mscorlib (+0x5B7DCF / +0x5B7DD7) on a load worker, right after "terrain ring: settlement nodes on". The read is `[p+0x160]` with `p` garbage (float bits once, the text ".000000," once). In our source +0x160 is a flora manager's drawn flag (FloraStream, FloraTrees, SeasonFlora: `ManagerDrawn`), so a stale or overwritten flora manager pointer at the second open is the first suspect. Both with batch 2's 82 mods, with the mapping on and off. Not seen with no mods in two runs (20261207_173421, 20261207_174022); a third no-mod run crashed elsewhere (Native+0x6FC23, 20261207_172655). |

Next for the mods: bisect batch 2 on `play:harmony,saveload` (`bisect_b1.ps1` is the pattern; halves of the list), and three no-mod
repeats to learn whether the second-open crash needs a mod at all. `tools/mods/OUTDATED_157.md` lists the 21 listed mods that name
game members 1.5.7 lacks.

**Next for memory, in order:** (1) the far trees' bodies (the seat is found, see above; build the cave and the near-player half
together); (2) the second-open crash, since it may be ours; (3) flora_masks_mapped again only after (2) is understood, with
`saveload` in its proof; (4) flora_free_weights only after each node image's owner is known.

## Far-tree bodies only near the player: the design (12-07 evening; switch `far_tree_bodies_near`, 0)

**The player moment.** Nothing changes that I can see or feel: I ride into a wood and my horse stops at every trunk, an arrow
sticks in the tree I hid behind. What changes is that the game holds about 5 GB less, so the whole map fits a machine a player owns.
Pillar: land with a story (the whole land, on a player's machine). Milestone: the whole world opens (the user's standing goal);
it blocks the 16-32 GB target and shortens the battle lane's static merge.

**What the engine does today** (Native 6af2ff4c, this build's RVAs; `cwe_master_tools\fn_tree_bodies.txt`). 0x3E9780..0x3EA344 runs
once per flora manager at the scene's load, in three loops over the manager's instance array (`manager+0x80`, records of 0x28
bytes: position floats at +0, +4, +8; rotation as four half-floats at +0x10; scale float at +0x18; variation byte at +0x20):

| Loop | Start | What it does per instance | Gate |
|---|---|---|---|
| 1 | 0x3E9990 | asks the variation's body shape to cook (0x150AE0, a task), counts them, then waits for all | `call 0x1C4150` at **0x3E99FE** |
| 2 | 0x3E9AE0 | builds the frame (rotation x scale, origin) and adds a static actor with the shape (world vtable +0xF8 = 0x3673C0) | `call 0x1C4150` at **0x3E9B63** |
| 3 | 0x3EA220 | frees each shape's cooked data (shape+0xC0), with no gate; a null is fine (every second tree of a kind meets one) | none |

0x1C4150(scene, &position) is "inside the scene's boundary polygon". Both loops skip an instance the same way when it says no, and
when the variation has no body at all, so "no body for this tree" is a state the engine already lives with at load and at teardown.

**Half one: the cave.** Both call sites are plain `E8 rel32` calls. At start-up, when the switch is on and both sites read
`E8` with a target of 0x1C4150 (else: log, stay off), the two rel32 are pointed at a stub in our own page:

```
cmp byte ptr [armed], 0      ; our flag
jne  no
jmp  0x1C4150                ; not our world: the engine's own answer
no:  xor eax, eax
ret                          ; "outside": no cook task, no actor
```

`armed` is 1 only from the moment our streamed world is about to open until its mission's first tick (the bodies are made by the
load's workers, stack `0x3674DA < 0x3E9EB5 < 0x1C1DFB`), and 0 again at the world's end as a second line of defence. Every other
scene (a native battle, a town scene, an interior loaded later) gets the engine's answer. One byte written from the main thread and
read by workers: no lock needed, the load has not started when it is set and has ended when it is cleared.

**Half two: trunks near the player.** `FloraBodies` already gives the cells' own trees a trunk within `flora_bodies_radius_m`
(80 m), nearest first, a few a frame. It gets a third source, the far tier:

- On the loading screen, after the load's thinning (the managers' +0x80 arrays are final): walk the season's list as `SeasonFlora`
  does, skip our own cell-tree managers, and for each manager whose kind (`manager+0x50` -> the kinds table -> name) has a variation
  with a `body_name`, file each such instance in a flat grid of 64 m squares over the map as (manager number, instance number):
  two ints a tree. 3.63 M trees = 29 MB, plus 2.6 MB of square starts. Counted and filled on the main thread from the engine's
  arrays (two passes of plain reads; measured in the load pair).
- `BodyRefresh` reads the squares within reach of the player; a tree in reach becomes a `FloraBodySpot` (kept in a small table by
  its two ints while in reach, dropped when out and bodiless), built from its record exactly as loop 2 builds it: rotation from the
  half-float quaternion, the same trunk scale steps as the cells' trunks (`TreeBodyRules.Scale`), the shape by the variation's mesh
  and season (`KindMeshes.Mesh`, as `TreeBodyRead` does). From there the existing budget, order, agent-on-top wait and removal
  apply unchanged.
- The index is dropped at the world's end with the loader. A season switch rebuilds the managers: the index is rebuilt after it
  (seasons are parked; the rebuild hook is written but only the load path is proven).

**What it costs.** Build 1-2 days with its runs. Memory: about -5 GB on the whole map (2.35 M static actors a scene to a few
hundred), +32 MB for the index. Frames: the refresh reads at most about 30 squares four times a second; body adds are already
budgeted.

**What changes for the player beyond the saving** (the risks, said out loud):
- Beyond 80 m of the player a far-tier trunk no longer stops an arrow, a line-of-sight ray or another rider. The cells' own trees
  already behave so since `flora_bodies`. Battles fought far from the player are the case to watch.
- A fast rider outruns the adds: bounded as today by `flora_bodies_urgent_m` (a close trunk is added on a heavy frame too).
- If the cave is on and half two fails to index, a third of the trees near the player are ghosts: the switch turns both on
  together, and the index logs its count beside the census so a run shows it.

**The ring is 300 m, not 80 (the user, 12-07 evening).** "You could visibly see other parties walking through trees - surely there's
a good middle ground." With the switch on, every trunk (the cells' own trees too) is solid within `far_tree_bodies_radius_m` (300)
of the player, at most `far_tree_bodies_budget` (6000) at once, in place of `flora_bodies_radius_m` 80 and `flora_bodies_budget`
400. About 8 MB of PhysX against 5.5 GB. Owed with it: the refresh's cost with thousands of spots in reach (it sorts them four
times a second) and how long the ring takes to fill after the loading screen (6 bodies a frame, nearest first).

**Proof, all four required:** (a) the whole-map load pair with the PhysX census (static actors a scene, private at the loading
screen's end); (b) `play:saveload`; (c) the R1 ride with contact sheets looked at; (d) `trunkhit:` at a far-tier wood (the horse
stops at the trunk) with the switch on.

**Cut list:** felling far-tier trees (they cannot be felled today either); bodies for far riders' own surroundings; the navmesh
and weight-image cuts (separate items).

### The second-open crash: found and fixed (12-07, 18:15-18:55) -- it was ours, `TerrainLod.Pending`

**Cause.** `TerrainLod.Pending` is a static list of terrain nodes whose new height texture is waiting for its upload (or its second
commit, `terrain_ring_recommit_ms`). Nothing emptied it when a world ended. After save, menu and load, the next world's first
`TerrainLod.Pump` (the first tick of `TerrainRing`, the line after "terrain ring: settlement nodes on") read the first world's freed
nodes: whatever lay at node+0x1c0 was taken for the texture and `texture+0x160` read.

**Evidence.**
- mscorlib+0x5B7DCF / +0x5B7DD7 is `Marshal.ReadInt32(IntPtr, int)` (disassembled from the native image): `TextureReady`'s read of
  `tex + 0x160`, not a flora manager's drawn flag as the hand-over above guessed. The garbage "texture" was float bits once and the
  text ".000000," once: freed memory reused.
- Run 20261207_172655 (no mods): three "its new height texture is still not resident after 5 s" lines for node addresses of the
  first world, with +0x388 / +0x160 read as -1 and as -364290280, one ms before Native+0x6FC23 (the keep-resident call on that
  "texture"). The same bug by its other exit.
- It needs no mod: run 20261207_182041 (MiniHy, no mods, the tip before the fix) crashed at mscorlib+0x5B7DCF (read 0x36300000160).
- It is intermittent because it needs a node waiting at the moment the world ends and its freed memory to read as a non-null,
  unmapped or wrong "texture". `flora_masks_mapped` and the hold ring only moved the timing: the table of arms above measured chance.

**Fix** (`fd6f4b8b`). `TerrainLod.Pending` and its three side tables register with WorldStatics (`world_statics_clear`, shipped on).
New unit test: a static collection of native pointers registers a clear or is listed with the reason (3911 / 3911).

| Run | Build | Mods | Result |
|---|---|---|---|
| 20261207_182041 | before the fix | none | PASS harmony, then the crash on the second open |
| 20261207_182706 | fix | none | PASS harmony, PASS saveload; "TerrainLod.Pending 2" let go at the first world's end |
| 20261207_183328 | fix | none | PASS, PASS; "TerrainLod.Pending 2", then 3 |
| 20261207_184106 | fix | none | PASS, PASS; "TerrainLod.Pending 3", 3 |
| 20261207_185101 | fix | batch 2 (82 mods) | PASS harmony, PASS saveload, AUTOTEST DONE; "TerrainLod.Pending 2", 4 |

**Still open from these runs.** Batch 2's run ended with EXCEPTION 0xC0000005 at Native+0x25F8A6 (read 0x8) on the render thread
(thread 2), 14 s after QuitGame, with no application tick since: a render task on a quad-tree atlas while the process closes. The
test had finished and the game was already quitting; batch 1 showed a crash on quit too. Not looked into. `TerrainLod.Kept`
(texture address -> wrapper, static) also outlives a world: only compared, never read through, but a reused address would skip a
keep-resident call. Not changed.

**For the mod batches:** batch 2 now passes; batches 3-5 can go on (`mod_batches_minihy.ps1 -From 3`).

### Item 2: the whole map's own save, menu and load on the safe tip -- PASS (12-07, 19:17)

Run 20261207_191710 (`CalradiaWorldEngineWhole`, `cwe_naval_w1`, DLL at e785372f with every new switch at 0): PASS harmony, PASS
saveload, AUTOTEST DONE, no crash file; "TerrainLod.Pending 3" let go at each world's end.

The first try, 20261207_185829, died on the second open with "engine fatal: rglGPU_device_d3d11::create_texture_from_image" at
35.4 GB private, and the pair arm 20261207_190217 with EXCEPTION 0xC0000005 at Native+0x7178A4 (write 0x0). Both were the machine:
OneDrive.Sync.Service held 31.5 GB private (system commit 76 of 94 GB with a 21 GB game up, free RAM 2.4 GB). The relay stopped
that process at 19:10 under the user's standing rule; commit fell to 52 GB with the game running. Both runs are void, not ours.
Before any whole-map run: `Get-Process OneDrive*` private bytes.

### far_tree_bodies_near: what the runs showed (12-07, 19:00-21:15)

**As built** (commits 963ad4f7, 82c0b220, e785372f, e9d42add, 24c9dc9a, 4a60691b, 1adbffad and the tip): the switch (0), with
`far_tree_bodies_radius_m` 300 and `far_tree_bodies_budget` 6000.

- **Half one works.** The stub answers no 4,554,130 times a load (two a tree with a body: 2,277,065 trees). PhysX census with it on,
  run 20261207_190933: 71,955 and 71,619 static actors in the two scenes (2.35 M each before, 20261207_153054).
- **The saving, same DLL, back to back:** private at the loading screen's end 34.5 -> 28.35 GB, peak 35.33 -> 28.5 GB
  (20261207_193653 -> 20261207_194051; an earlier pair on the first build, 20261207_192203 -> 20261207_192604: 34.66 -> 28.02 GB).
  About -6.2 GB with the capture's 96 MB in.
- **Half two, how it had to change.** By the mission's start a native manager's +0x80 and +0xA8 are both empty (the load's
  compaction leaves the instances only in the chunks: "120 entries, 120 empty", 20261207_192604). So `SeasonFlora.LoadGroups` (the
  load's tree-groups call, now hooked for this switch too; it thins only with `season_thin_fast=2`) copies every instance right
  after the engine's call: 3,196,610 trees in 26 managers, 96 MB, 41-72 ms. 2,302,299 of them resolve a body by kind, season and
  variation (the diagnostic line "far tree bodies: at ..."), against the engine's own 2,277,065.
- **The far tier does not stand in the Sargot valley.** 4 far trees within 345 m of the start, 4 at the R1 wood (14313,20394):
  the valley's trees are the cells' own. The hand-over's "a third of the trees near him" was a guess and is wrong there. What the
  switch changes in the valley is the ring: 1,426 trunks solid within 300 m of the start instead of 61 within 80 m.
- **Where the far tier stands it gets its bodies:** at the map's thickest far wood (36449,44512; 240 trees with a body within
  96 m) 583 far-tier trunks had their body 30 s after the teleport (run 20261207_205415).
- **A rider cannot pass through a far trunk near him (proof d): run 20261207_210458.** At the thickest far wood within 6 km of
  Sargot (15137,25888; the load's season holds there) 962 far-tier trunks had their body, and the mounted player charged three of
  them (bo_tree_spruce, bo_tree_spruce_3, ...; "a far-tier tree"): each time "stopped on contact" 1.5-1.7 m short of the trunk's
  centre, then slid round it. Earlier tries were inconclusive: no far trunk at the R1 wood (20261207_200922, 20261207_203800),
  and the season change below (20261207_205415).
- **Save, menu, load with it on: PASS**, three times (20261207_194518, 20261207_201404 and the capture runs again on each open).
- **The R1 ride with it on**, twice (20261207_195450, 20261207_202406; 36 shots each, `look_qa\whole_map_ride_ftb`, `_ftb2`): the
  sheets were looked at. Land, trees, grass and the rider as in the afternoon's rides. Not from this switch: the shot at 3360 m is
  inside a village house in the afternoon's ride too (`whole_map_ride_shells6000`); the grey hill face at 2040 m. New to log: the
  rider is bald in `_ftb2`'s shot at 3480 m (hair there in `_ftb`). Both rides are VOID for frame timing (free memory 249 MB).
- **Body churn on the ride with the 300 m ring:** 6,897 added (mean 0.045 ms, worst 3.31 ms), 6,600 removed (mean 0.29 ms, worst
  2.17 ms) over 4.2 km; up to 1,480 live.

**What blocks turning it on.**
1. **A change of the flora's season drops every far trunk's body.** The whole map changes its native season by place: 30 km north
   of Sargot the season went 0 -> 2 six seconds after the bodies were made ("flora trees: season 0 -> 2"), and the index, which
   is the load season's, let them all go (the FAULT line in 20261207_205415). The engine makes its bodies at the load only, so
   with the switch off the load season's bodies simply stay. To do: learn whether the far trees stand in the same places after a
   season change (if so the index stays valid and only the guard goes; if not, capture again after the season's own tree-groups
   call, `SeasonFlora.Build`'s `_groups`, and after the native switch that printed the line above).
2. Not measured: the refresh's own cost with thousands of spots in reach, a battle among far trees, a long session's memory.

**Smaller things.** The kind-to-mesh choice takes variation 0 when the record's variation is past the list (the engine takes it
modulo the count). The own-module kinds read (24c9dc9a) turned out not to be needed (the far kinds are stock) and is harmless.
`FarTreeIndex.BodyFrame` follows the engine's body loop (rows f, -s, u of the quaternion's matrix); a trunk is round, so a yaw
error would not show and was not checked.

### Item 4: flora_masks_mapped is ON again (12-07, 21:45)

The mapping was never the cause of the second-open crash (that was `TerrainLod.Pending`, above); the 17:35 table of arms measured
chance. With the fix in, `set:flora_masks_mapped=1` and `play:harmony,saveload`:

| Run | World | Result |
|---|---|---|
| 20261207_211150 | MiniHy | PASS harmony, PASS saveload; 4866 masks, 389 MB mapped |
| 20261207_211746 | MiniHy | PASS, PASS |
| 20261207_212349 | MiniHy | PASS, PASS |
| 20261207_212921 | the whole map | PASS, PASS; 10417 masks, 2617 MB mapped |

The R1 ride on the whole map with it on, 20261207_214040 (36 shots, `look_qa\whole_map_ride_masks`, looked at): grass, trees and the
rider as in the other rides; no crash file; void for frame timing (free memory 319 MB). Default 1 in the code and the profile.
Its saving was measured in the afternoon (34.6 -> 31.8 GB at the loading screen's end, pair 20261207_151156 -> 20261207_151650); not
measured again tonight, and not measured together with `far_tree_bodies_near`.

### State at 21:50 on 12-07 (hand-over, replaces the 17:55 one)

- **Defaults:** `flora_masks_mapped=1`, `flora_free_weights=0`, `far_tree_bodies_near=0` (300 m / 6000), `load_hold_units_m=2500`,
  `load_hold_cap_s=60`, `far_shell_budget_xml=6000`. The Whole module's DLL is at abfc0e30 (before the masks default): rebuild it
  with `whole_dll_021.ps1` in a slot before the next whole-map run that should have the mapping by default.
- **Done tonight:** the second-open crash (fixed, fd6f4b8b); the whole map's own save/load (20261207_191710); the far-tree bodies
  (built and measured, off); the mapping back on.
- **Next, in order:** (1) `far_tree_bodies_near` and a season change by place (the one blocker; see "What blocks turning it on");
  (2) with (1) done, one pair with both cuts on: about 25-26 GB at the loading screen's end is expected, not measured; (3) the
  quit-time crash Native+0x25F8A6 on the render thread with mod batch 2 (20261207_185101); (4) mod batches 3-5
  (`mod_batches_minihy.ps1 -From 3`); (5) `flora_free_weights` only after each node image's owner is known; (6) the climb over a
  ride (about 4 GB in 4 km) and the navmesh's 2.4 GB.
- **Machine:** OneDrive.Sync.Service leaked to 31.5 GB tonight and voided two whole-map runs; check it before a whole-map run.
- **Helper scripts left in `cwe_master_tools`:** `slot_check_021.ps1` (scratch compile + unit tests for a slot), `w1_stage1..7.ps1`
  and `item4_chain.ps1` (tonight's chains, as patterns), `fixproof_chain.ps1`. Never `python -I -`: it hangs here.

## The "season change by place" is our own snow hold, not a change of the trees (12-07, 22:30)

**Finding** (read from the code and from run 20261207_205415's log; no new run needed for it).
- Nothing switched the season. No `SetSeason`, no `SeasonSwitch` stage and no tree-groups call is in that log. The line "flora
  trees: season 0 -> 2" is `FloraTreesTick` reading the scene's season field (+0x342C) raw.
- The field was written by `WorldWeather.HoldWinter` (`snow_any_season=1`, shipped): 10 ms earlier the log has "culture
  atmospheres: weather Snowy at the player -> semi_snowy, rain 0.55, snow 0.70". The engine only makes its snow object when the
  field reads winter at the render copy (RecreateWeather 0x1C3440 reads it at 0x1C34D8), so the director writes 2 at its commit
  and `OnPreMissionTick` puts the real season back, every frame while the weather rebuild is pending. The loader ticks after the
  director's commit, so it sees 2 for as long as the rebuild is pending: 21 s in that run (20:46:05 -> 20:46:26, "season 2 -> 0").
- So the far-tier trees do not move and no manager is rebuilt: with `flora_all_seasons=0` season 2's list holds only our palette
  entries and the 15 own managers `FloraTrees` made on the spot; the load season's managers and their chunks are untouched. The
  captured index stays valid through the hold.
- A real switch (`SeasonSwitch`, parked) is a different thing and still invalidates the index.

**Design.** `FarBodyNear`'s guard asks the real season (`WorldWeather.WinterHeld ? HeldSeason : field`), as `SeasonSwitch` and the
weather code already do (`WorldWeather.RealSeason`). A held field logs once ("the season field reads 2 for a snow rebuild ...: the
far trunks keep their bodies"); a real change still lets the bodies go and says FAULT with both seasons. No second capture is
needed. `WorldWeather` now logs each hold's start and its length in frames and seconds.

**Seen on the way, not from this switch (shipped behaviour, open):**
1. `FloraTreesTick` reads the field raw too: on every snow hold outside winter it takes all the cells' trees out, puts them into
   winter managers (15 of 47 kinds have a winter mesh there) and 21 s later back again (22,439 instances out and in, 130 manager
   rewrites in that run), and the cells' trunks lose their bodies meanwhile. What the player sees in those seconds is not known:
   the proof run takes four shots of the wood during the hold (test word `trunkshots`).
2. Why the weather rebuild stays pending 21 s after a teleport is not known (the hold was built for one render copy).

### far_tree_bodies_near is ON (12-07, 22:45): the proof runs

DLL of `CalradiaWorldEngineWhole` at 9c607ce8, `set:far_tree_bodies_near=1`, OneDrive not running, 17-21 GB of RAM free before each.

| Proof | Run | Result |
|---|---|---|
| Trunk charge at the far wood with the snow hold (36449,44512; `trunkfar bodylog trunkshots`) | 20261207_221256 | The hold came 8 s after the screen lifted and lasted 23.5 s (784 frames). "the season field reads 2 for a snow rebuild (real season 0): the far trunks keep their bodies"; no FAULT. 561 far trunks had a body 2 s into the hold, 1,336 eight seconds after it, 1,475-1,486 later. Three charges at far-tier trunks, each "stopped on contact" 1.4-1.7 m short of the centre (verdicts: stopped then slid round; passed beside after the stop; stopped at the trunk). |
| Save, menu, load | 20261207_221737 | PASS harmony, PASS saveload, AUTOTEST DONE; the capture ran on both opens (3,196,610 trees, 51-61 ms). |
| R1 ride, 36 shots (`look_qa\whole_map_ride_ftb3`, sheets looked at) | 20261207_222742 | Land, trees, grass and the rider (hair there) as in the earlier rides. Known and not from this switch: inside a house at 3360 m, the grey hill face at 2040-2160 m. Private 26.1 GB at the start of the ride, 29.7 GB at its peak. VOID for frame timing (free memory 265 MB at the least). |
| Load pair, both cuts off -> both on (`flora_masks_mapped`, `far_tree_bodies_near`) | 20261207_223232 -> 20261207_223639 | Private when the loading screen lifts 34.55 -> 25.55 GB; 20 s later and peak 35.43 -> 26.09 GB. VRAM the same (7.8 GB). Both PASS harmony. |

Default 1 in the code and the profile (off line `far_tree_bodies_near=0`). Not run on its own on the shipped smaller world: the
mod batches below run on it with save/load and are its first runs there.

**The snow hold is seen (a look defect of `snow_any_season`, shipped; not from this switch).** The four shots of the wood
(`look_qa\whole_map_trunk_hold\sheet_hold.jpg`): 4 s after the teleport green trees; at 10 s, in the hold, every tree in view wears
its winter look (white-blue crowns, pale trunks) under a summer sky; at 16 s and 24 s green again. So when snow starts outside
winter the wood flashes to winter for the length of the hold (23.5 s here) and back. Owner: the weather lane. The fix is theirs to
design (a hold of one render copy as intended, or the flora reading the real season); `FloraTreesTick`'s raw read adds 22,439
tree moves to it.

**Still open on this switch:** the refresh's cost with thousands of spots in reach (worst single add 306 ms once, in the load's
first seconds of 20261207_221256; mean 0.12 ms); a battle among far trees; a real season switch (parked) still needs a second
capture.

### The quit-time crash with mods, Native+0x25F8A6: the cause (12-07, 22:45)

**What happens.** At a quit to the desktop we leave the world's scene up (`quit_skip_scene_clear=1`, shipped since 11-11: it
saves about 8 s). The engine's final clean-up then runs with that scene still being drawn. The render thread, drawing a light of
the scene (its stack holds an rglScene_view, an rglLight and two rglEntity), makes a render task for an rglQuad_tree_atlas and
asks "am I the render thread": `mov rcx, [Native+0xD9C130]; mov rcx, [rcx+8]` at 0x25F89F / 0x25F8A6. The global is null by
then (rcx = 0, read of 0x8): the clean-up has deleted it.

**Evidence.**
- Both crashes are the same instruction and the same timing: 20261207_131522 (batch 1) and 20261207_185101 (batch 2). The
  engine's log ends "Deleting resources... Managed Interface deleted. Error: Non-Zero Device Reference Count! Closing log file"
  and the exception comes 1.3 s after that last line (13:14:44.34 -> 45.68; 18:50:26.22 -> 27.52), 10-14 s after QuitGame.
- Without mods the engine's log ends at "Managed Interface deleted" or the Non-Zero line with no "Closing log file" and no
  exception in ten runs tonight: the process is gone before the render thread gets there. With the batches the process lives at
  least 1.3 s longer after the clean-up. What keeps it alive is not known (a mod's exit handler is the guess).
- Ruled out: our far-tree and mask work (both crashes are before it or with it off); the second-open crash (`TerrainLod.Pending`,
  fixed: different address, different thread); a mod's own code on the stack (every frame is the engine's).

**The fix to try** (built, 0): `quit_scene_view_off=1` switches the left scene's view off in the same prefix that leaves the
scene, so the render thread stops drawing it. On/off pair with batch 2 next.

## Memory must be flat over a session (the user, 12-07 late): what the climb over a ride is

The user: "I don't want there to be a limit on how long a world session can last due to memory constraint - that defeats the
point. Memory shouldn't just constantly go up" and "Let's solve this memory problem as the priority". The bar (our reading): a
second lap of the same loop adds nothing, and a long one-way ride holds a steady amount.

**Instrument** (0cf1d1f3). Test word `ridedump:M`: every M metres of a ride one result line (private MB, managed heap, scene
entities, agents, PhysX MB / blocks / triangle meshes) and, with the run file `alloc_trace.txt=1`, the live large blocks and
the PhysX allocations by source (`alloc_trace_ride_<m>m.txt` in the module). `tools/alloc_diff.py <before> <after> [MB]`
compares two. Chain: `cwe_master_tools\w1_stage10.ps1 -Tag <name> [-Extra 'set:...'] [-NoBuild]` rides the R1 loop three times
and prints the lap-to-lap diffs; dumps kept in `cwe_master_tools\ride_dumps_<Tag>`.

**Run 20261207_232509** (three laps, 12.3 km, the tip's defaults; DLL 350ac6bd; VOID for frame timing, free memory 193 MB):

| At | Private | PhysX | Triangle meshes |
|---|---|---|---|
| 0 m | 27.30 GB | 349 MB | 33,477 |
| 1400 m | 28.33 | 1010 | 40,371 |
| 2800 m | 30.28 | 1626 | 41,566 |
| 4200 m (lap 1 ends) | 30.53 | 1769 | 47,036 |
| 5600 m | 30.69 | 1769 | 47,477 |
| 7000 m | 30.63 | 1769 | 47,856 |
| 8400 m (lap 2 ends) | 30.68 | 1801 | 53,236 |
| 9800 m | 30.78 | 1802 | 53,890 |
| 11200 m | 30.69 | 1802 | 54,100 |
| 12310 m (end) | 30.82 | | |

Two different things:

1. **A one-off fill of about 3.2 GB in the first lap: the terrain ring.** `terrain_ring_settlement_nodes=1` promotes every
   settlement node of the map to the fine heights, nearest first, wherever the player is, and never demotes
   (`terrain_ring_demote_at=0` since the 10-24 playtest crash). On the whole map: 367 nodes. Run 20261207_222742's log: 368
   "fine" swaps, 0 "coarse"; 78 nodes fine at 22:21:03, 242 at 22:23:14, all 368 at 22:25:27, and private flat from then on.
   The dump diff 0 m -> 4200 m: PhysX height fields 152 -> 1517 MB (`GuHeightField.cpp:308`, 1024 of them), their cooking
   blocks +1.4 GB (stack `PhysXCooking+0x346D <- Native+0x371B3D`), and about 640 MB of engine blocks under Native+0x923AF.
   On the shipped smaller world the same switch cost 141 MB, which is why it was not seen.
2. **A real leak of about 130-150 MB a lap: PhysX triangle meshes of the town's copies.** Laps 2 and 3 add 150 and 135 MB of
   private memory; the large blocks +114 MB. The triangle-mesh count jumps by about 5,400 in the last third of every lap
   (41,566 -> 47,036; 47,856 -> 53,236), which is the ride back into town_V1: each time the town's pieces are copied in again
   their meshes are made again and the old ones are never freed. This is the leak STILL OPEN since 10-12 (memory note
   `streaming-leaks`: "PhysX triangle meshes from copies are never released"). On a whole-map session every settlement visit
   pays it: about 110-150 MB a town.

**Fix for 1, built (350ac6bd, default 0): `terrain_ring_settlement_reach_m`.** A settlement node goes fine only within the reach
of the player and, with `terrain_ring_demote_at` on, back to coarse a node past it (`TerrainRingSettlementRules.Promote` /
`Demote`, unit tested). Run queued: three laps with `set:terrain_ring_demote_at=3 set:terrain_ring_settlement_reach_m=4000`
(`w1_stage10.ps1 -Tag reach4k`). It also answers whether demotions still crash (playtest 2026-10-24: a call through a null
pointer about 1 s after the first three) and whether a demotion gives its height field and cooking blocks back.
Without working demotion a one-way ride keeps every node it sharpened, and the plain ring stops at `terrain_ring_max_fine=30`.

**Fix for 2, not started.** To find: who holds a removed copy's triangle meshes. Where to look: the settlement unload
(`settlement <id>: removed (out of sight), released in 0 ms`), whether the copies' bodies are cooked per entity (the cooking
stack above ends in Native+0x419ED7 <- 0x209A55) or shared from the scratch scene's shapes, and the PhysX mesh's reference
count after `Remove` (AllocTrace's PhysX listener gives the allocation; the release path is `GuMeshFactory`). A dump before and
after one town unload (ride out 3 km and stop) isolates it.

### Mod batches 2-5 and the quit crash (12-07, 22:45-23:25; MiniHy, built from the tree at the claim)

| Batch | Mods | Run | Result |
|---|---|---|---|
| 2, `quit_scene_view_off=0` | 82 | 20261207_225044 | PASS harmony, PASS saveload, AUTOTEST DONE; then the quit crash Native+0x25F8A6 (third time, same instruction). Also the first run of `far_tree_bodies_near=1` on the shipped world: armed, 829,739 trees captured on both opens, no FAULT. |
| 2, `quit_scene_view_off=1` | 82 | 20261207_225947 | PASS, PASS, DONE; "the left scene's view is off" logged twice; **the quit crash still comes** (22:59:12, 11 s after QuitGame). The fix does not work: a view that is off is still on the render thread's list at shutdown, or the crash is another view's. Switch stays 0. |
| 3 | 184 | 20261207_230327 | Stops at start-up, before any world: "ENGINE ERROR: Cannot load: ...\Modules\BellumCivile\bin\Win64_Shipping_Client\BellumCivile.dll" (the file is there; the module says v1.5.5, so a missing dependency or a build for another game version; not looked into). |
| 4 | 281 | 20261207_230431 | Ends 0 s after its start with no engine log: it holds batch 3's mods, the same stop is assumed, not shown. |
| 5 | 289 | 20261207_232530 | As batch 4. |

The quit crash, next step: it needs the engine side, not ours. Either put the scene clear back for a quit with mods (8 s
slower), or end the process ourselves once the options are saved. Not built.

### State at 23:27 on 12-07 (hand-over, replaces the 21:50 one)

- **Defaults now:** `flora_masks_mapped=1`, `far_tree_bodies_near=1` (300 m / 6000), `terrain_ring_settlement_reach_m=0`,
  `quit_scene_view_off=0`, `terrain_ring_demote_at=0`. The Whole DLL is at 350ac6bd. Whole map at the loading screen's end: 25.55 GB.
- **Shortcut:** `Play Whole World.lnk` in the main project folder (no mods; not launched yet).
- **Priority (the user): memory flat over a session.** In order: (1) read `w1_stage10_reach4k.log`: do demotions crash, does
  lap 1 stay near the start's level; (2) if they crash, that crash is the job (`RingHop` test, `ringhop` word with
  `set:terrain_ring_demote_at=2`); (3) the triangle-mesh leak per town visit; (4) a long one-way ride north with `ridedump`;
  (5) then turn the reach and the demotion on by default.
- **Also open:** the snow hold's winter flash (weather lane); the quit crash with mods; batches 3-5 stop at BellumCivile.dll;
  `flora_free_weights`; the navmesh's 2.4 GB.
- **Traps met tonight:** never end a shell command with `python -I -` (it hangs; it happened twice by habit); `AllocTrace.cs` has
  CRLF line endings (edit scripts must keep them); the mod batches build the working tree at the claim, so keep it compiling.

### The triangle-mesh leak, narrowed (23:28; run 20261207_232509's log, the "in the world" / "removed" lines carry the PhysX count)

- **No unload ever lowers the count.** Every "settlement X: removed" line has the same or a higher triangle-mesh count than the
  line before it; PhysX actors and shapes do go (NpRigidStatic 6,533 -> 7,520, NpShape 2,578 -> 3,579 -> 4,105 over two laps
  while the meshes went 33,477 -> 53,236).
- **Every reload cooks the settlement's meshes again, the same number each time:** castle_B1 +1,894 on each of its three
  reloads (43,379 -> 45,273; 49,558 -> 51,451; 55,736 -> 57,631), castle_EW5 +1,165, castle_village_B1_1 about +720,
  village_B5_3 +442. So the meshes are neither found in a cache on the second load nor freed on the unload.
- **Not ours by reference:** no code of ours keeps a `PhysicsShape` of a streamed piece (`GetBodyShape` is called in two
  places, neither on the stream path). The prewarm queues every body at scale 1 once (`PhysicsShape.AddPreloadQueueWithName`,
  "cooked once, then cached"); what is cooked again at each load is therefore most likely the bodies of pieces placed at
  another scale, made per (shape, scale) by the engine, and owned by something that outlives the entity: the scratch scene the
  piece was read into (is a dropped scratch scene really destroyed?), the world scene, or a global table.
- **Next step (engine reading, a fresh session):** the cooking stack is `PhysXCooking+0x346D <- Native+0x371B3D <- 0x36934B <-
  0x366D6F <- 0x419ED7` on a task thread. Read 0x419ED7's function: what it stores the cooked shape into, and where that
  container is emptied (scene end?). Then either release it at the settlement's unload, or make the second load find the
  first's shape. Check with the three-lap chain: the mesh count at 4200 m, 8400 m and 12600 m must be equal.
- **Size of it:** about 22 KB of private memory a mesh all told (130-150 MB for about 6,200 meshes a lap); a castle reload
  about 40 MB, a town more.

**Engine reading so far (Native of this build, 23:30):**
- 0x419E70 (the frame under the cooking stack) is "give this body its actors in the scene's two physics worlds": rdx = the
  scene (worlds at +0x588 and +0x590), r8 = the body object; it calls the world's vtable +0x68 (0x366C00) for each world and
  stores the two results in body+0x58 and body+0x60 (each a counted object, released through its vtable +0x38).
- 0x366C00 first destroys and frees what the body holds at +0x68 (or +0x70 when world+0xBA is set), then calls 0x368D70, which
  cooks the body's triangle meshes with no look-up of an earlier cook (the call through rbx at 0x369349 is the cooking,
  0x371B10), and stores the new set in body+0x68 / +0x70.
- So the cooked meshes belong to the **body object**, one set a world, and die with it or when it is given actors again. A count
  that never falls means the body objects of unloaded pieces are never destroyed. The first suspect is the scratch scene: a
  piece is read into a scratch scene and copied into the world, so the copy may share its body object with the scratch
  original, and a scratch scene that is dropped (`ClearAll` + `ManualInvalidate`) but not really destroyed keeps every such
  body, and its cooked set, alive. Each reload reads a new scratch scene, hence a new cook of the same number of meshes.
- To check next: does a body's destructor run for an unloaded piece (breakpoint-free way: hook 0x73C770's callers is too
  wide; read the body class's destructor through its vtable and count its calls with a cave, or count live scenes), and the
  reference count of a dropped scratch scene.

### The terrain fix's first ride (23:33) and the machine's real limit

- **Run 20261207_233318** (three laps asked, `set:terrain_ring_demote_at=3 set:terrain_ring_settlement_reach_m=4000`): VOID.
  It died at about 3 km with "engine fatal: d3d_device_context_->Map at rglGPU_device::lock_texture Failed! The GPU device
  instance has been suspended" while free memory was 259 MB. No demotion had run (21 nodes fine, 0 coarse: on a 4 km loop
  nothing is ever a node past a 4 km reach), so this is not the 10-24 demotion crash.
- **What it did show before that:** only 21 nodes went fine (368 without the reach), and memory stayed level: 26.49 GB at
  0 m, 26.45 at 1400 m, 26.74 at 2800 m (27.30 / 28.33 / 30.28 without); PhysX 331 -> 380 MB (349 -> 1626 without).
- **This machine has 31.7 GB of RAM.** Every whole-map ride tonight was "VOID: free memory under 3000 MB" because a game of
  26-31 GB private does not fit: it pages, and a starved machine is the likely cause of the GPU device loss above (not
  shown). For the whole world to play here the game must hold about 22 GB or less. From 25.55 GB at the loading screen's end
  the next cuts by size: the CPU weight images 2.9 GB (`flora_free_weights`, failed its ride: each image's owner first), the
  navmesh 2.4 GB, PhysX still 1.3 GB of height fields at the start.
- **Running at 23:36:** a one-way tour of 14 settlements at 20 m/s with the same two switches and a dump every 3 km
  (`w1_stage10.ps1 -Tag oneway -NoBuild -Ride 'ridetour:14,20 ridedump:3000' -Every 2`; log `cwe_master_tools\w1_stage10_oneway.log`):
  the first run in which demotions happen. Read it for: a crash after the first "coarse" swaps; private memory level over the
  tour; the triangle-mesh count (it will still climb: the leak is not fixed).

### The one-way tour with the reach and demotion on: run 20261207_234738 (23:34-23:47)

`ridetour:14,20 ridedump:3000 set:terrain_ring_demote_at=3 set:terrain_ring_settlement_reach_m=4000`: 14 settlements, 11.4 km of
new ground at 20 m/s. AUTOTEST DONE, no crash file. VOID for frame timing (free memory 246 MB at the least).

- **Demotions ran and nothing crashed:** 35 "fine" swaps and 9 "coarse" ones, 26 nodes fine at the end ("old heightfields
  freed 84"). One run; the 10-24 crash came about 1 s after the first three demotions of a ride, and here the game went on
  for minutes after nine. PhysX height fields stayed level (132 -> 156 MB), so a demotion gives its height field back.
- **Memory still rises over new ground, about 135 MB a km:** 26.00 GB at 0 m, 26.64 at 3 km, 26.82 at 6 km, 27.23 at 9 km,
  27.53 at 11.4 km. The triangle meshes went 32,897 -> 58,886 (+26,000: every settlement met adds its own and none is freed
  behind the rider), which at about 22 KB a mesh is about 570 MB of the 1.5 GB. The rest is spread over many stacks (0 m ->
  6 km: large blocks +507 MB, the largest +64 MB under Native+0x31D257 and +40 / +29 MB under Native+0x524D31); it is to be
  read again once the mesh leak is fixed, since much of it may be the leaked bodies' other blocks.
- **Verdict:** `terrain_ring_settlement_reach_m=4000` with `terrain_ring_demote_at=3` removes the 3.2 GB fill and keeps the ring
  bounded. Left at 0 for now: one clean run each, both void for timing, and no shots looked at with them on (a settlement
  seen from beyond 4 km on a coarse node is the look risk). To turn on: a second tour with shots, then the profile.
- **The session limit that remains is the mesh leak** (and whatever else new ground leaves behind): next, as in "The
  triangle-mesh leak, narrowed" above.

## The triangle-mesh leak: the owner (12-08, a fresh session; engine reading, no game run)

**The 12-07 engine reading followed the wrong path.** `0x419E70` / `0x366C00` / `0x368D70` are the terrain node's height
field (`0x368D70` fills n x n 4-byte samples and calls the cooking's `createHeightField`, vtable +0x60); `0x371B10` is the
sample buffer's allocation. That stack belongs to the terrain fill, not to the triangle meshes. PhysX here is 4.1.2.

**Where triangle meshes are made** (every use of the cooking object `[0xDA4260]+0x30`): `0xFEAD0` and `0xFF6B0` (a mesh
set on an existing shape; both release their reference), `0x36B8C0` (a one-triangle placeholder), and `0x363510`, which
cooks one mesh part of a body into a stream, makes the mesh and its shape, and releases the mesh (the shape owns it).
`0x363510` is called only from `0x363BA0`.

**`0x363BA0` (world vtable +0x50 through the thunk `0x366760`, rcx = the world's cache `[world+0x210]`) makes a body's
"shape set"** (0x30 bytes, vtable `0xB089A8`, a vector of `PxShape*` at +8):
- It first looks the set up (`0x363A20`: a hash by body pointer, then records of 0x38 bytes compared by scale within an
  epsilon, material, flags). **The hit is used only when the body has cooked data (`body+0xB1` != 0).**
- A body with cooked data: the cooked stream is read once a body (kept at `body+0xC8[8]` by mirror, or `+0xC0`), shapes
  are made from it, and the new set is entered in the look-up (`0x371760`).
- **A body without cooked data (`body+0xB1` == 0): every mesh part is cooked anew (`0x363510`), and the set is never
  entered in the look-up.** Such bodies are the per-entity copies `0x151C80` makes: the mesh bender (`0x3B5B00`, the
  "(copy)" bodies of bent walls, fences, bridges) and barriers (`0x3DADB0`, "bo_barrier").
- **Either way the set is handed to the cache's own tree (`0x364690`, a tree of set pointers at cache+0x48), which is
  emptied only when the world ends.** The engine's actor object (0x98 bytes, vtable `0xB08348`) keeps a plain pointer to
  its set at +0x38 and its destructor (`0x374E00`) does not free it.

So: in a mission a body copy's shapes live until the mission ends, which nobody notices. In the streamed world every
settlement reload makes its bent pieces' and barriers' shape sets again, cooks their meshes again, and the old sets stay
in the cache with one reference a shape: the mesh count that never falls, the same number at every reload (castle_B1
1,894). The shapes leak with the meshes (`NpShape` pool blocks 3,579 -> 4,105 a lap against 6,200 meshes), which fits.
PhysX's own share is small (about 2.9 KB a mesh; 32 MB of a lap's 150); what else a leaked set holds is to be measured
once they are freed.

**Not explained by this:** growth over new ground from cached sets. A body with cooked data gets a new set (and new
meshes) for every new scale it is placed at, kept until the world ends. That is bounded by the kinds x scales of the map,
not by time, but it is part of "what new ground leaves behind" (step 4).

**The fix, built behind `physx_uncached_sets` (0; `PhysxShapeSets.cs`, rules in `PhysxShapeSetRules.cs`, 10 unit tests):**
- Two stubs note what the engine does: the call that hands an un-cached set to the cache (`0x364669`, canon `0x363EF9`;
  the caller's `[rsp+0x30]` is the cooked-data byte) and the set's destructor (`0x376130`, canon `0x3759C0`).
- Every tick of the streamed world, 48 tracked sets are looked at (read-only): still in its cache's tree, still a set,
  and each shape's reference count (`PxShape::getReferenceCount`, vtable +0x28). A set whose every shape has only the
  set's own reference is used by no actor.
- Mode 1: a set older than 20 s that two looks 10 s apart found unused has its shapes released (`PxShape::release`: PhysX
  frees the shape and its mesh) and its list emptied. The emptied set object (about 150 bytes with its tree node) stays
  in the cache until the world ends, where the engine destroys it as it would have. Taking it out of the tree too
  (`0x763810` is the tree's erase) is possible but touches a structure other threads may write: not done.
- Mode 2 (diagnostic): counts only. Its "back in use" number says whether any set is used again after being unused,
  which is the one thing that would make releasing wrong.
- A `set:` word reaches it late (the stubs go in at the menu, before any world): registered in `SettingsLoadTime`.

### physx_uncached_sets: the first two rides (12-08, 08:17-08:58; three laps each, DLL d44dcd7a; both VOID for timing)

| At | Mode 2, run 20261208_083729: private / meshes / un-cached made / would release | Mode 1, run 20261208_085813: private / meshes / released |
|---|---|---|
| 0 m | 26.14 GB / 33,431 / 1,648 / 0 | 26.49 GB / 33,729 / 0 |
| 4200 m | 30.25 / 46,992 / 3,072 / 1,954 | 30.37 / 45,239 / 2,014 |
| 8400 m | 30.39 / 53,190 / 4,210 / 3,172 | 30.50 / 50,307 / 3,153 |
| 11200 m | 30.45 / 54,050 / 4,228 / 3,803 | 30.49 / 50,543 / 3,783 |

- **The release is safe on this ride:** 3,783 sets released (one shape each), AUTOTEST DONE, no crash file; in both modes
  "0 back in use": no set was used again after 30 s unused. "0 freed by the engine": the engine never destroys one itself.
- **It is a fifth of the leak, not the leak.** The un-cached kind is about 1,120 sets a lap. The caches' set count
  (cache+0x68) rises 6,230 a lap, one for one with the meshes (47,568 -> 53,798 sets; 46,992 -> 53,190 meshes). With mode 1
  the meshes rise 5,070 a lap instead of 6,200, and private memory a lap is unchanged within noise (+137 / +129 MB).
- **So about 5,100 sets a lap are the cached kind, made again at every reload** although their look-up exists. Either the
  body object is a new one after each reload (the look-up's key is the body pointer), or the same body misses on another
  field. The tracker now records every set handed to a cache with its body and cooked byte, counts look-up hits, and in
  mode 2 counts the records a new cached set's body already has (run queued 09:05).
- **Private memory a lap is mostly not PhysX's own:** PhysX +31 MB a lap in both; the large blocks +77 MB with mode 1
  (+114 without). What the rest is waits for the cached kind's answer.

### The cached kind is per entity too (run 20261208_092303, mode 2 with the wider tracker, DLL 05fb215c; VOID for timing)

- **The look-up does not miss by fault: its key holds a per-entity word.** A record is (body, scale, material, the shape's
  four filter words, `desc+0x54`), and the third filter word is `desc+0x54`, a value of the entity. `bo_bd_barrel_a` had 87
  records at one scale that differ only there (CDC8A2D7, 5DE861D6, 544499D4 ...); bo_hut_a 9, bo_bd_sack_a 13. A cached
  set's body already had records 35,248 times of 35,950, so the body objects are stable.
- **Per lap:** about 5,100 cached sets made and 26,000 look-up hits; at the end 16,341 cached sets had been unused for
  30 s and **202 of them (1.2 %) were used again** by a later hit. The un-cached kind as before (3,783 would go, 0 used again).
- **So a cached set may be released only with its record retired**, or a later hit would hand an emptied set to an actor.
  Built: `Release` finds the set's record through its body and writes 1 over the record's material pointer (one 8-byte
  write; the compare at `0x363AE1` can then never match), then releases the shapes as for the un-cached kind. A set whose
  record is not found is left alone. The retired record (0x38 bytes) and the emptied set stay until the world ends:
  about 1.2 MB a lap of residue, and a body's record list grows by its reloads (the look-up walks it).
- **What this will not do:** PhysX's own memory for these is about 30 MB of a lap's 130. The rest is to be read from the
  dumps once the mesh count is level.

### The mesh count is level: run 20261208_094540 (`set:physx_uncached_sets=1`, both kinds released; DLL 0fc596a1; VOID for timing)

Three laps, AUTOTEST DONE, no crash file. Same place lap to lap:

| At | Triangle meshes | PhysX | PhysX blocks | Private |
|---|---|---|---|---|
| 2800 m / 7000 m / 11200 m | 34,533 / 34,623 / 34,676 | 1606 / 1727 / 1738 MB | 296,321 / 297,590 / 298,224 | 30.04 / 30.32 / 30.43 GB |
| 4200 m / 8400 m | 39,000 / 38,971 | 1742 / 1753 MB | 335,759 / 335,353 | 30.34 / 30.39 GB |

Without the switch the same points read 41,566 / 47,856 / 54,100 and 47,036 / 53,236 (run 20261207_232509).
- Released over the ride: 3,783 un-cached sets and 16,353 cached ones (20,231 shapes in the dump line at 11200 m counts
  both kinds' shapes); "0 without a record"; "0 back in use". The caches' own set count still rises (47,888 -> 54,222):
  those are the emptied sets and retired records, the residue described above.
- **Memory a lap fell from about +135 MB to about +55 MB at the lap's end** (30.34 -> 30.39 GB; 30.25 -> 30.39 without).
  One pair of points, on a machine that pages: a direction, not a number.
- **What a lap still leaves (dump 4200 m -> 8400 m, large blocks +100 MB):** PhysX's own arena `PhysX+0x16F9E8` in several
  stacks, about +50 MB, while PhysX's tracked allocations rose only 11 MB (`PxsDefaultMemoryManager.h:67` +8,
  `Bp::VolumeData` +2: arrays that grow to a high-water mark); and the occlusion rasteriser's path
  `Native+0x54D40D <- 0x524D31 <- 0x5249C3 <- 0x3F966A`, +16 MB a lap (the 10-12 occlusion leak's neighbour; not read).
  Whether these level off needs more laps than three: next.

### State at 09:50 on 12-08 (hand-over, replaces the 23:27 one)

- **Tip `0fc596a1`** (claude/mods-open-world, pushed); the Whole DLL is at it. `physx_uncached_sets` is **0** in the
  profile; every run so far used `set:physx_uncached_sets=N`, which applies at the menu, not at module load.
- **Proven:** the mesh count is level over three laps (20261208_094540); whole-map `play:saveload` with the switch on
  PASSES (run 20261208_095035: harmony PASS, saveload PASS; 420 sets released before the save; the world's end came
  through the hooked destructor, "33,695 freed by the engine", and the second world opened and tracked its own).
  **Not yet:** a ride with
  contact sheets looked at; one run with the switch on **from the profile** (memory note `set-vs-profile-switch`); a walk
  into a wall and a barrier after a reload (collision still there). Only then 1 in the profile.
- **Then:** (1) six or more laps with the switch on, to see whether PhysX's arena and the occlusion path level off;
  (2) the one-way tour with `terrain_ring_settlement_reach_m=4000`, `terrain_ring_demote_at=3` and this switch, with
  shots; (3) those three on in the profile and a Whole DLL.
- **Tools:** `cwe_master_tools\w1_meshleak.ps1 -Arms '2,1'` (Whole DLL from a clean tree, then a three-lap ride per arm,
  full ridedump lines in `w1_meshleak.log`). Run ids are the run's end time. `tools/re` has no map for the GameEntity
  interface functions of this build (engregmap finds 785 of 1563); scratch scripts of this session are not kept.
- **Traps met:** the 12-07 engine reading was the height-field path; `set:` reaches a load-time patch only if AutoTest
  applies it late (`SettingsLoadTime`); the Whole DLL build refuses a tree with an uncommitted doc; another session's
  chain compiled this shared tree mid-edit (07:32).

### Six laps with the leak fix and the terrain reach on (the relay, 12-08, 09:54-10:45)

- **Run 20261208_100805** (`set:physx_uncached_sets=1` alone, six laps asked): VOID. GPU device lost at 7.5 km with 330 MB free
  (private 30.6 GB: the 3.2 GB terrain fill). Until then the meshes were level (33,796 at 2.8 km, 33,889 at 7.0 km).
- **Run 20261208_104542** (`set:physx_uncached_sets=1 set:terrain_ring_demote_at=3 set:terrain_ring_settlement_reach_m=4000`, six
  laps, 25 km): AUTOTEST DONE, no crash; void for timing (366 MB free at the least). Private at the lap ends (4200 m steps):
  26,682 / 26,756 / 26,902 / 27,282 / 27,357 MB (0 m: 26,173; 23.8 km: 27,340). Meshes at the lap ends 38,789 / 38,297 / 38,233 /
  38,241 / 38,246: the mesh leak is gone. PhysX by its listener level at 371-386 MB.
- **Not flat yet:** about +0.7 GB over five laps (a 0.4 GB step between 14.0 and 15.4 km, else 50-80 MB a lap). Dump diffs
  (`cwe_master_tools\ride_dumps_laps6_fix_reach`, log `w1_stage10_laps6_fix_reach.log`): large blocks +164 / +159 / +116 MB a lap;
  the one stack that grows every lap is `PhysX+0x16F9E8` (57 -> 78 -> 108 -> 124 blocks, 70 -> 156 MB: PhysX's own arena, while the
  listener's total stays level, so freed PhysX memory is not given back or is fragmenting); once +64 MB under `Native+0x31D257`;
  the rest is in stacks under the 16 MB print floor. Not looked at: shots, the cause of the 0.4 GB step.
- **Next:** the arena under `PhysX+0x16F9E8` (who commits, is it scratch / broad-phase growth per reload); the diffs again with a
  4 MB floor; then a load dump that counts blocks under 1 MB (about 12 GB of the loaded world is not attributed).
## Memory flat, step 1: the terrain switches ON, physx_uncached_sets FAILS on looks (12-08, 10:55-12:33, a fresh session)

- **The rider breaks with physx_uncached_sets in every release mode.** Shots show the rider's own mesh as large dark shards,
  sometimes with another agent's armour pieces on him (use after free: the freed blocks go back to the engine heap and
  the rider's skinning data lands there, while the engine still writes through a shape pointer it kept).
  - 20261208_111922: all three on, two laps, DLL 85b7e94d (`look_qa\memflat1`): shards from about 1 km, most of lap 2.
  - 20261208_112734: physx_uncached_sets=1 alone (`look_qa\memflat_bis_sets`): shards at 1.68 and 2.16 km. Then GPU device
    lost at 30 GB (the terrain fill without the reach): void.
  - 20261208_113749: the terrain switches alone, alloc trace on (`look_qa\memflat_bis_reach`): all 36 shots clean.
  - Mode 3 (589added: release only the un-cached kind, leave the cached kind from 0fc596a1 alone) with the terrain switches,
    one lap (`look_qa\memflat_mode3`): shards at 480 / 600 / 720 m and 3.0 km; meshes 33.1k -> 44.7k (the cached kind's leak back).
  - So the rule "every shape's PhysX refcount is 1, so nothing uses the set" is unsafe for both kinds. **The mesh-count level
    of 20261208_094540 / 104542 was bought with use after free.** physx_uncached_sets stays 0.
  - **Redesign (not started):** release a set only on the engine's own removal of the entity that owns the body (at
    settlement unload, after its bodies are gone), never on a refcount sweep. Engine reading first: who keeps the shape
    pointers beside PhysX's count (the body, the entity, the scene's query structure) and the engine's own path that drops
    a set from its cache.
- **terrain_ring_settlement_reach_m=4000 and terrain_ring_demote_at=3 are ON (1603a14e).** Proof:
  - one-way tour 20261208_120810 (`ridetour:14,20`, 11.4 km, `look_qa\memflat_tour`): 9 demotions, no crash, 48 shots with
    the rider and far settlements clean; private 26,128 -> 27,703 MB, about +138 MB a km of new ground (the mesh leak:
    meshes 33.6k -> 59.6k);
  - `play:harmony,saveload` 20261208_121251: PASS, PASS;
  - from the profile (no `set:`), one lap 20261208_123254 (DLL 1603a14e, `look_qa\memflat_profile`): 21 fine nodes (the
    reach is active), private 26,277 -> 26,579 MB, 18 shots clean; xUnit 3925/3925; check_settings_profile 0 problems.
  - Not seen in any of these: a settlement wall stopping a rider. `wallhit:town_V1` (85b7e94d) puts the rider 60 m in from
    the gate, where no wall face is within 12-35 m: inconclusive three times in 111922 and 123254. The spot search needs
    to walk toward the wall.
  - Two odd frames in the tour, not traced: 9.6-10.3 km the camera is under water (where the route crosses water), 11.3 km
    the snow patches of the snow hold.
- **Tools:** `MemoryCensus` (85b7e94d; with alloc_trace.txt every ridedump writes `memory_census_<tag>.txt`: the engine's
  native and application statistics, its memory by category, committed private memory by reservation) and
  `tools/census_diff.py`. First reading (20261208_111922 at 4.2 km): 26.36 GB committed private in 5,062 reservations,
  of which **2,554 reservations of 4-16 MB hold 11.5 GB**, 184 of 16-64 MB hold 5.0 GB, 26 of 64-256 MB 2.6 GB, 13 of 256 MB+
  6.8 GB. `Utilities.GetMemoryUsageOfCategory` is 0 for every category 0..255 (no use). `alloc_trace.txt=<KB>` sets the
  trace floor (default 1 MB).
- **The 0.4 GB step in lap 4 of 104542** (14.0 -> 15.4 km): blocks of 1 MB+ explain +92 MB (one new 64 MB block under
  Native+0x31D257); the managed heap fell 1,293 -> 976 MB over the same stretch, after its peak of the ride. Reading, not
  proven: the CLR's committed segments at a new high (the census's reservation map will show it).
- **PhysX+0x16F9E8 is the engine heap** (the stood-down session's reading): Native+0x2EAA0 is the engine's PhysX allocate
  callback -> the engine allocator 0x717430 (tag 6); the ~1.25 MB blocks are the engine heap's chunk commits.

## The shape-set release, redesigned: free on the owner's death, not on a refcount (12-08 afternoon; engine reading, no run)

Static reading of the installed TaleWorlds.Native.dll (stamp 0x6af2ff4c; this build's RVAs; canon is 0x770 lower in this
region, so the actor destructor's canon RVA should be about 0x374690: to be confirmed by its bytes). Nothing run yet.

**Facts read:**
- The engine's actor object (0x98 bytes, vtable 0xB08348, ctor 0x374EE0): +8 refcount, +0x38 the set (written by vt+0x200 =
  0xFE880, `mov [rcx+0x38],rdx; ret`, and directly at 0x367D57), +0x40 its PxActor, +0x48 a vector of **copied** shapes,
  +0x68 an outside PxActor (a bone's). The PxActor's userData {0xEBCDEBCD, 0, actor} holds a reference to the actor object.
- Methods that use the set through +0x38, under the world lock: +0x210 (0xFE890) pushes and attaches a shape; +0x218
  (0xFEA00) takes `shapes[count-1]` with **no bounds check**, detaches and releases it; +0x208 (0xFEAD0) re-cooks a mesh and
  sets it on `shapes[0]`, unchecked (caller 0x332E80, a mesh-built body); +0x278 / +0x270 (0xFC3B0 / 0xFBF80) find the Nth
  capsule (caller 0x6C11E0, an AI scan); +0x280 (0xFC4D0) returns `set+0x28`, a material record read by the contact
  callbacks 0x3648AD / 0x364C20.
- **The bone-attached kind (world vt+0x118, 0x367C60; chosen by world vt+0x120 0x361AB0 for entities under a skeleton,
  desc+0x5A):** no own PxActor; +0x38 = the set, +0x68 = the bone's actor; it attaches **copies** of the set's shapes
  (kept in +0x48), never the set's own. **So a skeleton item's set sits at refcount 1 for its owner's whole life**: riders'
  and horses' gear.
- Removal of an entity's physics: 0x3615B0(slot, entity) (slots entity+0x278 / +0x288) takes the actor out of
  scene+0x90, calls world vt+0x90 (0x36C3D0: removeActor, PxActor::release, detach and release the +0x48 copies; it does
  not touch +0x38) and drops a reference. The actor object dies at refcount 0 in its destructor **0x374E00**, which frees
  only the +0x48 storage: **that moment is the engine's own "the last user of this set is gone".**
- World end (world vt+0x20, 0x365F20): fetchResults, destroy the objects at world+0x48 (the cache among them, inferred),
  null world+0x210, then release the actors and the scene. The engine relies on PhysX's counting, never on "count == 1".

**Inference (likely the shards):** the sweep emptied skeleton items' template sets (count 1 while the rider lives); the
next +0x218 on such an actor indexes `[begin-8]` and calls detach and release on a garbage pointer (a write anywhere),
and +0x208 / +0x270 read missing entries. The sweep also ran with no engine lock while AI jobs read sets via 0x6C11E0.

**Design (physx_uncached_sets mode 4, behind the same switch, 0 until proven):**
1. Stub C at the actor destructor 0x374E00 (entry `48 89 4C 24 08`, the same as the set destructor: stub B's pattern):
   ring event (actor, [actor+0x38], [actor+0x68]) tagged "actor died".
2. Stub D at 0xFE880 (11 bytes of int3 follow it) and the write at 0x367D57: ring event (actor, set) "set given".
   The rules count actors per set.
3. A set is a candidate only if: un-cached (stub A's byte 0), given to exactly one actor, not the bone kind (+0x68 == 0
   at the actor's death), and that actor's death seen.
4. Two or more ticks later, on the main thread: still in its cache's tree, the cache still the scene's world+0x210, the
   set vtable, every shape at count 1 (a sanity check now, not the reason). Then empty the vector and release, as Release()
   does. **Cached sets are never released** (their look-up can hand them out again; 1.2 % were, run 20261208_092303).
5. Stub B (set destructor) or a world change drops anything queued. Nothing is ever released inside a hook.
- Safe if: an un-cached set has one owner; nothing reaches it except through that actor; the destructor runs after
  0x36C3D0 is done. Risks: an outside reference keeps an actor alive (later, not unsafe); the destructor may run on the
  loader or fetchResults threads (the ring is lock-free; release only from the main tick); releasing unattached shapes
  beside the simulation relies on PhysX 4.1's factory locks (read, not verified in this DLL).
- What it will not do: the cached kind (about 5,100 sets a lap of the ~6,200) keeps leaking. Its fix needs the same
  owner-death rule plus retiring the look-up record, and only for bodies that are not under a skeleton; second step.

**Probe first (mode 2 with stubs C and D, counts only):** per ride, (a) sets at count 1 whose owning actor is alive, split
by the bone kind: above 0 confirms the inference; (b) the most actors any un-cached set was given to (expect 1); (c)
candidates under the new rule against the old one. Then mode 4 with shots, the rider looked at every frame.

## Who holds the 27 GB now, and who adds to it (12-08, tour 20261208_120810, census + alloc trace at 0 / 3 / 6 / 9 km)

The whole map with the terrain defaults on (reach 4000, demote 3) and far tree bodies near-only. Census files and traces:
`cwe_master_tools\ride_dumps_memflat_tour`.

| Holder at 9 km | Size | How it is known |
|---|---|---|
| Private committed, all | 27.3 GB | census (5,255 reservations); plus 7.0 GB mapped files and 0.7 GB images, outside it |
| The engine's own count (`GetApplicationMemoryStatistics`) | 19.3 GB | census; **flat over the ride** (19.31 -> 19.25 GB) |
| ... of which blocks of 1 MB and more | 6.7 GB | alloc trace: navmesh 2.1 GB (0x405F9B 1,692 MB + 0x405F1D 434 MB), terrain weight images about 1.1 GB (the 0x490446 / 0x491875 family), xml pool 512 MB, 0x1CD19A 228 MB, 0x31D257 192 MB |
| ... of which blocks under 1 MB | about 12.6 GB | the rest of the engine's count: **not split yet** (the trace's floor is 1 MB) |
| PhysX, its own listener | 0.45 GB | down from 5.5 GB at 12-07 (far tree bodies near-only) |
| Managed heap | about 1.2 GB | `gc heap` in the streaming lines |
| Outside the engine's count | about 6.8 GB | 27.3 - 19.3 - 1.2: driver, CRT, other DLLs; not split |

**The climb over 9 km: +1.30 GB private** (25.97 -> 27.27 GB).
- It arrives as new 4-16 MB reservations: +205 of them, +0.94 GB (2,484 -> 2,689). The larger classes barely move.
- Blocks of 1 MB and more: +0.73 GB, spread over many callers. The largest: PhysX's own +85 MB; the 0x54D40D / 0x524D31
  family about +145 MB; 0x54C2C9 +60 MB; 0x330B02 +64 MB; 0x60A0E +32 MB. No single owner.
- The other +0.57 GB is in blocks under 1 MB.
- The engine's own count does not grow, so the climb is in memory it does not count, or counts as freed.

**Cheapest next cut.** None of the big standing holders is cheap: the navmesh needs streaming; freeing the weight images
corrupted memory (12-07); the far tree bodies are done. For the climb, the cheapest next step is a measurement, not a cut:
one whole-map run of six laps with `alloc_trace.txt=64` (`AllocTrace.FloorFor` already reads a floor in KB) and a census
each lap. It names the callers under 1 MB, and it answers "six laps level" in the same load.

### Laps level off after the first (12-08, run 20261208_133835, 64 KB trace floor, VOID on free memory)

Three laps of town_V1 -> V6_2 -> V1_1 (4.2 km each) before the GPU device was removed at 12.6 km (free memory 288 MB;
`lock_texture` Map failed. The relay had started Chrome on this PC at 13:38 while the ride had under 300 MB free: not a finding). Dumps: `cwe_master_tools\ride_dumps_memflat_laps6_64k`;
shots looked at, clean (`look_qa\memflat_laps6_64k`).

| Lap end | Private | 4-16 MB class | PhysX (listener) |
|---|---|---|---|
| start | 26.03 GB | 2,493 | 328 MB |
| lap 1 (4.2 km) | 26.67 GB | 2,595 | 400 MB |
| lap 2 (8.4 km) | 26.73 GB | | 431 MB |
| lap 3 (12.6 km) | 26.78 GB | 2,633 | 453 MB |

- **The first lap adds about 0.65 GB; each lap after it about 55 MB** (about 13 MB a km). The one-way climb is mostly first
  sight of ground; the repeat climb is small.
- In laps 2-3 the biggest named repeat grower is PhysX: its own listener +53 MB (mesh data and R-trees of new shapes:
  `GuMeshData.h`, `GuRTree.cpp`, `NpShape`), and the 64 KB trace's PhysX+0x16F9E8 blocks +84 MB. These are the shape sets
  that are never released: the target of the owner-death design above.
- The 64 KB trace shows +330 MB of live blocks in laps 2-3, against +104 MB in the census. The trace overstates: it misses
  frees made through modules it does not hook. Read its callers, not its total.
- The engine's own count fell 19.99 -> 18.03 GB over the same laps, so it is no guide to the climb.

Next: the shape-set probe (mode 2, counts only), then the release in mode 4 with shots, aiming at the ~50 MB a lap.

### The owner probe refutes the owner theory; laps 4-6 still climb (12-08, run 20261208_142415, mode 2, six laps, VOID on free memory)

Six laps (25 km), no crash, rgl errors empty, 41 shots looked at: rider whole (mode 2 releases nothing).
`owners:` line at the ride's end:
- 8,782 un-cached sets made, **0 destroyed by the engine** (the leak is real); 71,066 cached made, 292,448 look-up hits.
- 373,791 hand-overs through vt+0x200; **the most actors any un-cached set was given to: 1** (cached kind: 4,932).
- 200,024 actor deaths, 1,409 with a bone's actor; all 1,409 are sets whose hand-over stub D never saw (the bone kind is
  given at 0x367D57, as read).
- **The old rule's 7,261 "would release" un-cached sets: owner dead 7,261, alive 0, never seen 0.** The new rule finds
  7,811 candidates: nearly the same sets.

**So the inference above is wrong for the un-cached kind:** the old rule never picked a set whose owner was alive, yet
mode 3 (un-cached only) still broke the rider. Mode 4 as designed would pick the same sets and very likely break it the
same way. Mode 4 is not to be built. What the release breaks is still unknown. Candidates: something outside the actor
still points at the shapes or their meshes (a mesh cache, the material record at set+0x28, a contact pair); or the release
runs while PhysX simulates (the main tick, no world lock). Mode 3's shard run is one run, and its id was not kept.

**Memory over six laps (private at the lap ends, 4.2 km each):** 25.87 (start), 26.48, 26.48, 26.87, 27.34, 27.46 GB
(lap 6's end was not sampled; 23.8 km: 27.49). Laps 2-5 add about 0.25 GB a lap, more than the 55 MB a lap that laps 2-3
of run 20261208_133835 showed. The samples swing by about 0.5 GB with what is near the rider, so three laps were too few to
call it level. PhysX's own listener: +24 MB a lap; not the main part.

Next: (1) re-run mode 3 once with the owner probe on and a log line per released set (body, shapes, its owner's death
time), to bring back the shard and name the last sets released before it; (2) the 64 KB trace over six laps for the
0.25 GB a lap, read by caller.

### Half the climb is the .NET heap waiting; the step is a heap growth (12-08, run 20261208_162649, `ridegc`, not VOID)

The step at 14.0-15.4 km came back in three runs (+441, +637, +339, +438 MB). Its census diff (run 20261208_150550): one
reservation on the 256 MB grid swapped for a larger one (128 -> 227 MB) and one new 64 MB; the engine's trace saw neither.
That is the CLR growing a GC segment. The launcher and the runner start the game with `COMPlus_GCHighMemPercent` 99, so
.NET waits until memory is nearly full before it compacts (memory note gc-memory-pressure: managed heap 2.1 GB against 1.2).

`ridegc`: one full blocking compacting GC after each dump (six laps, 25 km, 21 shots looked at, clean):
- Each GC gives back 0.13-0.67 GB of private memory and takes 316-463 ms.
- **Private after the GC, at the lap ends: 25.70 (start), 26.06, 26.15, 26.31, 26.41, 26.55 GB.** No step at 14-15.4 km
  (26.22 -> 26.35). After lap 1, about **+0.12 GB a lap**, against about 0.25 GB a lap without the GC.
- The live managed heap after each GC: 868 -> 915 MB over six laps (about +8 MB a lap: small, but it climbs).

So about half of what looked like a leak is the .NET heap holding memory it gives back under pressure. What remains: about
0.11 GB a lap of native memory (PhysX's own share about 24 MB of it) and about 8 MB a lap of live managed objects.

Options for the .NET half (a decision, not built):
- (a) a compacting GC at moments the player already waits (a loading screen, entering a settlement, the wait or camp key);
  about 0.35 s, hidden in those;
- (b) a lower `GCHighMemPercent` in the launcher, which brings back the gen2 hitches it was set to avoid (11-10);
- (c) leave it: the CLR compacts on its own when memory is really short.
Recommended: (a), behind a switch.

### Ten laps: the climb flattens after lap 5; PhysX is what is left (12-08, run 20261208_173006, `ridegc`, 64 KB trace)

Ten laps of 4.2 km set (39.2 km ridden), no crash, rgl errors empty, 17 shots looked at (one at 36 km has a passing rider's
blue cloth at the camera, not the shards). VOID on free memory (395 MB), INVALID frames (GPU at 45 W): neither touches the counts.

Private memory after the compacting GC at the lap ends (GB): 25.58 (start), 25.92, 26.05, 26.31, 26.40, 26.60, 26.65, 26.60,
26.66, 26.75 (lap 9).
- **Laps 2-5: about +170 MB a lap. Laps 6-9: about +35 MB a lap.** It flattens; it does not stop.
- The trace for laps 6-9: PhysX+0x16F9E8 +105 MB (130 blocks) and +42 MB; PhysX's own listener 511 -> 595 MB (+28 MB a lap).
  Native callers outside PhysX are level or fall (0x31D257 -64 MB, 0x909D70 -22, 0x32EC13 -16; 0x54D40D family +25).
- **So what still grows after lap 5 is almost all PhysX:** the shape sets that are never released (8,782 un-cached made and
  none freed in run 20261208_142415, plus the cached kind). About 7 MB a km of riding.

Order from here: quiet_gc (built, being compiled and proven) takes the .NET half; the shape-set release is the last cut, and
needs the mode 3 shard to be reproduced and explained first (no owner rule: see above).

## quiet_gc proven on the whole map (12-08 evening; runs 20261208_181254 and 20261208_182446)

- **Six laps, `set:quiet_gc=1`, `ridepause:3` after each 4.2 km dump** (run 20261208_181254, commit 258640b2): quiet gc fired
  6 times by itself: once on the loading screen (146 ms) and five times in a village game menu, still (336-500 ms each),
  each 200-510 MB private back and the managed heap to ~0.9 GB. It never fired while riding. It did not pick the test
  pauses: there the 5-minute gap or the 150 MB growth was not yet met (rules as designed; the pause path is not seen firing).
- **Private at the dumps:** 26.94, 26.59, 26.30, 26.58, 26.58, 26.81 GB over 21 km: flat. The remainder is PhysX shape sets
  (~7 MB a km), the next fix.
- **Long frames while riding:** 19 windows with a frame over 1 s, as many as the rides without quiet_gc (17 in 162649, 18 in
  173006): not quiet_gc's, but the "no frame over 100 ms" bar cannot be met on the whole map yet. All three runs show GPU
  limit 45 W (INVALID for frames) and the machine guard's free-memory VOID flag (least 312-395 MB): the whole map's own
  footprint, every run.
- **play:harmony,saveload with quiet_gc=1** (run 20261208_182446): ALL PASS; quiet gc 1 on the loading screen, 145 ms.
- **Shots:** 21 ride shots (look_qa\memflat_quietgc6, not committed) looked at: rider, horse, trees and fields whole.

## quiet_gc ON; its quiet moments are the player's own (12-08 night; run 20261208_185740, commit 6d4786b0)

- **Why a village menu fired five times in 181254:** the lap walks into villages; walking in, the settlement's visit menu
  ("village") is opened unseen (no menus but dialogue) while the player stands in the world among the villagers. Not a quiet
  moment: one of those GCs was a 557 ms frame in the village. Now a visit menu never counts (QuietGcRules.IsRestMenu); new
  quiet moments: a fade's black (a door's or a rest's, 150-400 ms after it begins, checked every frame) and a rest the player
  makes with T (cwe_camp, the town and village wait menus, any other wait not hidden) with the player still.
- **Proof, three laps, `ridewait:20` (a T camp after each 4.2 km dump), quiet_gc on by the profile:** quiet gc 1 on the
  loading screen; gc 2 and 3 in the camp (534 and 746 ms, 634 and 725 MB private back); none in a village walk-in or riding.
  The first camp came 1.5 minutes after the loading-screen GC, inside the 5-minute gap, so it did not fire (as designed).
- **The ~1 s ride frames (D173) are the test's own shots:** each frame over 1 s in 181254 falls on the second a ride_<m>.png
  was written (21 of 21). In 185740: 11 on the shots; the other 4 are the load's first seconds and the ridedump's census at
  the camp (111 gen0 GCs in the frame, a test word).
- **Shots:** 11 ride shots (look_qa\memflat_quietgc_rest, not committed) looked at: whole.

## The shard comes back under mode 3, with every released set "clean" by the owner rule (12-08 night; run 20261208_200048)

One lap (4.2 km), `set:physx_uncached_sets=3` (un-cached sets only), owner probe on, a log line per released set, a shot
every 120 m (36 shots, `look_qa\shard_hunt3`, not committed). VOID on free memory (717 MB); GPU 110-135 W.
- **Shard at 2,880 m** (ride_2880m.png, 19:58:17): the horse's head and neck drawn as a flat, stretched brown sheet. The
  shot 120 m later (19:58:28) is whole again: a frame-level corruption of a skinned mesh, not a lasting one. The other 35
  shots are whole (3,360 m is the camera inside a village house wall, the route's own clipping).
- **2,014 sets released, every one alike:** un-cached, given to exactly one actor, its owner's destructor seen 13-20 s
  before, no bone actor, one shape, PhysX reference count 1, geometry 5 (triangle mesh), shape userData 0. The last
  releases before the shard: 19:57:05-06 (60 sets), 19:57:12, :20, :25, :26 (one each): 51 s before it.
- So the release picks sets no actor owns, by every count we can read, and the shard still comes. What the release frees
  is the shape and, at its count 0, its triangle mesh, and both go back to the engine's heap (PhysX allocates through the
  engine allocator, Native+0x2EAA0 -> 0x717430). A freed block that something still writes through, then reused for
  skinning data, would draw as this shard. The writer is not PhysX's counting.
- Candidates, in order of cost to test (each a one-lap mode-3 variant with a shot every 120 m):
  1. **Keep the mesh, free the shape:** before PxShape::release, take a reference on its triangle mesh
     (PxShape::getTriangleMeshGeometry is vtable +0x78 by PhysX 4.1's order: index 15 after PxBase's five; the mesh
     pointer is at +0x28 of PxTriangleMeshGeometry; PxTriangleMesh's acquireReference slot to be read from the DLL, not
     guessed). Shards gone = the mesh is still used by the engine (a cooked-mesh or render-side copy); still there = the shape.
  2. **Free nothing, empty the set's vector only:** tells whether the engine still reads the set (a dead actor's +0x218 /
     +0x208 / +0x270 path).
  3. Engine reading of who else holds the PxTriangleMesh of an un-cached body: 0x363510 cooks it and releases its own
     reference; read the body copy (0x151C80, the mesh bender 0x3B5B00, barriers 0x3DADB0) for a kept pointer.
- physx_uncached_sets stays 0. The ~7 MB a km stays until one of these names the writer.

**Same evening, the shipped tip 442efd58:** play:harmony,saveload PASS (run 20261208_200827); full xUnit 3935/3935
(slot_check_021, 19:37); the door-fade test refused at Sargot's hall by its guards, so `play:hallstep` now tries the arena
and the prison (0fc630c2), not yet run.

### Hand-over (this session's context is past its size; the next session starts here)

- Branch `claude/mods-open-world` in `C:\Users\tjgg2\cwe_merge021`; run helpers in `C:\Users\tjgg2\cwe_master_tools`
  (`memflat_run.ps1` -Tag -Ride -Extra -NoBuild -AllocKB; `shard_hunt_chain.ps1` stops its second load if the build fails).
- quiet_gc is ON (6d4786b0, relay 12-08), proven: 181254 (six laps flat), 185740 (fires in a T camp, never a village walk-in),
  saveload 182446 and 200827. Not seen: a door fade firing it (play:hallstep, next load).
- Test words added today: ridegc, ridepause:S, ridewait:S (a T camp mid-ride), play:hallstep.
- D173 (the ~1 s ride frames) is the test's own shots: accepted.
- Next: candidate 1 above, packed with play:hallstep in one chain. The mod chain stays held by the user.

## Parked (the user, 12-08: "Park the leak hunt and move on")

- The PhysX shape-set leak (~35 MB a lap, ~7 MB a km) waits on the optimise list. `physx_uncached_sets` stays 0. If reopened: the shape-vs-mesh test in the hand-over above.
- Open, not run: the door-fade trigger of `quiet_gc` (`play:hallstep`, 0fc630c2); why Sargot's tavern is "Unavailable" on the whole map (run 20261208_192106).
