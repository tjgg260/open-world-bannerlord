# R-137 Route A: every painter tree a cell tree

The user, 2026-11-29: "I think let's make it so that we can chop all trees". Today only our own cell trees can be felled (`claude/r-137-tree-felling`). The woods
the painter draws, the `ng_trees_*` layers, are engine-placed and cannot be felled. Route A has the builder write those trees as cell `t` records, at the
engine's own density and mix. The engine then places none of them.

**Player moment:** I ride into a beech wood south of Sargot, get down at any trunk, and fell it. The wood around it looks the same as before Route A, at
eye height and from the next hill.

**Pillar:** systems shown in the world (felling, regrowth, stumps), and land with a story (cleared patches stay cleared).

Branch `claude/r-137-route-a` (from `claude/r-137-tree-felling` 3b5d710f). Everything here is offline. No world build and no game run.

## What is built (offline, behind a builder flag, off by default)

- `tools/world/painter_trees.py`:
  - It reads what the engine reads: the written terrain.bin weights plus the side masks, and the tree layers' meshes from the scene xml.
  - It scatters each mesh entry on its own, as the engine does: PLACE_C × d² a km² on one jittered grid, kept where the bilinear weight passes the layer's threshold (0.5, a step).
  - Each tree gets the mesh entry's own `size_min` / `size_max`, a random yaw and variation, and its ground height from terrain.bin.
  - Colonies (`colony_radius` / `colony_threshold`) become a 30 m noise field in map metres, continuous over nodes and windows.
  - Seeded by the node's map position, the layer and the kind: a rebuild gives the same trees.
  - `report`: counts, stems a hectare by node, spacing, and the in-reach, memory and rewrite projection at spots.
  - `calibrate` / `check`: compare against the engine's own `Placed tree count` lines.
- `tools/world/painter_trees_keep.tsv`: the per-kind calibration (below).
- `build_native_scene.py --painter-trees-cells`:
  - Needs `--flora-cells-all --flora-trees-native`; it refuses otherwise.
  - After terrain.bin is staged, the scatter's records join `flora_cells.build`'s `extra`, so they get RoadClear and FootprintClear like every cell record.
  - The three tree layers lose their tree meshes. They keep their ground texture, and every other layer is byte-identical.
  - A world thinned for its far budget (`cwe_near_` clones) is refused.
- `tools/world/painter_trees_test.py`: 11 offline tests (count = PLACE_C d², step threshold, painted outline, determinism by map position, layer sizes, ground height, colonies over node borders, the strip, the clone refusal, keep, the record round trip).

## Measured on vc11 (CalradiaWorldEngineHybrid, built 11-27)

| What | Number |
|---|---|
| Painter trees, engine's own count (rgl_log_77728, run 20261128_191715) | **711,488** in 13 kinds |
| This scatter, uncalibrated | 771,339: spruce_mix within 2.4 %, the sparse kinds 30-100 % over |
| This scatter, calibrated | 711,330 (-0.02 %); every kind within 1.5 % of the engine's |
| Same check on vc10 (rgl_log_81804, run 20261127_173042) | -0.02 %, every kind within 1.5 % (but vc10's woods are nearly vc11's: not a true hold-out) |
| Stems a hectare of wood, by node | 276-585 (the brief guessed 20-80) |
| Nearest-neighbour spacing, median | 2.57 m over all trees (today's cell trees: 2.57 m); spruce 2.81, beech 7.98, poplar 9.41 |
| Cell trees today | 182,277 in 1,176 cells |
| Route A records | 711,330 in 1,106 far cells; 25.6 MB of records before deflate, 16.3 MB of packs |
| Build time added | about 10 s (scatter 4.0, instances 0.8, encode and spool 1.1, regions 3.7), so `--tree-cap` is not needed |
| Records read back | all 711,330; yaw turns (sd 1.77 rad a cell, uniform 1.81); size z 0.60-1.75 |
| Tree layers' undergrowth | none: every mesh of the three layers is tree-flagged (52 entries over 4 seasons), so emptying them takes no undergrowth |

**The calibration.** The engine places a layer's sparser kinds less often than PLACE_C × d². The dominant spruce keeps 98 %; spruce_forest 65 %, aspen_field 59 %,
sprout 49 %. The cause is a load-time cull, not traced:
- the address NATIVE_GROUND_DESIGN gives for the proximity pass (0x3EF1E8) is inside the mesh attribute parser 0x3EEE00;
- colonies explain only part of it.

`keep` scales each kind's candidate density by sqrt(engine / scatter). It is uniform in space, whereas the engine's cull is probably denser where trees crowd.
`painter_trees.py calibrate <module> <scene> <rgl_log>` regenerates the table from any run of a world built without the flag.

**The inspector gate the brief asked for cannot be run as written.** The R-132 inspector reads cell files, not engine-placed layer trees, so "with and
without the flag" would compare 711k trees against none. What stands in:
- the engine's per-kind count (above);
- the painted outline: trees only where the engine's weight passes 0.5, by construction;
- spacing.

The inspector does read `t` records with their rotation and scale (`inspector/flora.py`: `frames(p, r, (sc, sc, sz))`), so it will see the Route A woods as
the game should. The flag writes only files `claims.tsv` already claims (`StreamPacks/{w}_flora/r_*.fpk`, `scene.xscene`), so no new rows are needed.

## Finding: the runtime cannot show these woods yet (the flag must stay off)

Painter trees are drawn out to 5,000 m, their kinds' view distance, all over the window. Cell trees come in only within `TreesOut()`: `flora_trees_out_m`, or
`flora_cells_far_out_m` (950 m) when 0. **Built with today's runtime, every wood more than about 1 km away would be empty**: the "never" list's empty
fields, and pop-in as you ride. Route A needs three runtime changes before its first build.

| # | Change | Why | Est. |
|---|---|---|---|
| R1 | The trees' reach out to the view (`flora_trees_out_m` ≈ 5,000 on a Route A world) | The far woods stay | settings plus a load test |
| R2 | **Managers by area:** FloraTrees `_ownManager` keyed (season, kind, block), a kind's block side picked so no manager holds more than about 3k trees | Today's (season, kind) keying puts all 378k spruce in one manager: about 102 ms a rewrite at 0.27 µs a tree. Even at today's 958 m, a deep wood's spruce manager costs 13.7 ms a cell change (woods spot 9000,9000) | 1 day |
| R3 | One byte[] a cell row instead of one per tree (`_treeItems`) | 893k trees × (40 + 24 header + 8 slot) = 64 MB managed. Packed: 36 MB | 0.5 day |
| R4 | FloraBodies for `t` records near the player (R4a) and round a battle (R4b), below | Painter trees carry about 630k static PhysX actors today; cell trees have none (risk 6). Without R4, riders and troops pass through every trunk | 2.5 days |

**Managers by block, vc11, Route A plus today's cell trees, in one season:**

| Block | Managers | Trees a manager, median / p99 / max | Worst rewrite |
|---|---|---|---|
| 256 m | 11,502 | 18 / 1,217 / 3,065 | 0.83 ms |
| 512 m | 4,332 | 39 / 3,207 / 8,114 | 2.19 ms |
| 1,024 m | 1,684 | 70 / 8,405 / 22,359 | 6.04 ms |
| today's (per kind) | about 113 | up to 378,293 | 102 ms |

**Memory:**
- Within 5 km of Sargot: 450k Route A trees plus 166k cell trees, about 69 MB with today's per-item arrays (`report`).
- All of vc11 held: about 100 MB today, about 68 MB with R3.
- Against that, the engine no longer places the 711k layer trees nor their static bodies. Those savings are not measured.

**R4 in numbers:**
- Deep spruce: about 500 stems a hectare, about 1,000 trunks within 80 m.
- `flora_bodies_budget` (400) then reaches about 50 m.
- Battle agents further out pass through trunks. That is a real loss in wood battles; native's painter trunks stop them today.

**Managers resident within reach (vc11, 512 m blocks, Route A plus today's cell trees):**

| Spot | 958 m | 2,000 m | 5,000 m (trees) |
|---|---|---|---|
| Sargot (4383, 4426) | 161 | 543 | 3,275 (617k) |
| centre (4884, 4884) | 154 | 612 | 3,573 (721k) |
| deep wood (9000, 9000) | 224 | 491 | 1,699 (469k) |

## The frame probe (before any of R1-R4) — relay 2026-11-29: "Probe first"

`flora_trees_probe=N` (0, a test; `FloraTreesProbe.cs`) with three frameab groups (`FrameBudgetAb.cs`). The probe makes N of our own
placed managers of native spruce (`flora_trees_probe_kind`) and lays `flora_trees_probe_trees` (720,000, vc11's worst 5 km disc) on a
jittered grid inside `flora_trees_probe_radius` (5,000 m) round the frameab spot, in `flora_trees_probe_block` (512 m) blocks
(`TreeProbeLayout`, offline tests). Each group sets every lever, so none carries over:

| Group | "hidden" | "shown" | Answers |
|---|---|---|---|
| `tree probe few` | no probe trees (managers empty, fenced +0x160 = 0: the gather skips them) | all 720k in one manager | what 720k more trees cost to draw |
| `tree probe many` | no probe trees | the same 720k over 4,332 managers by block | many minus few = the cost of 4,331 more drawn managers (R2's risk) |
| `trees reach 5000` | the run's reach (950 m) | `flora_trees_out_m=5000`, regions rescanned though the player stands still | R1: today's cell trees out to 5 km, load and frames |

**Test words (one load, ~3 min of frameab, any batch run on a valley build):**
```
set:flora_trees_probe=4332 frameab:4383,4426,90;9000,9000,45 frameab_only:tree_probe,trees_reach
```
- The spots are vc11's scene metres (Sargot, a deep wood): check them against the batch's world.
- Read: each group's hidden / shown mean, p95 and worst; the `flora trees probe: arm ...` lines (write ms, packed MB); the `flora trees:` 30 s
  lines while the reach group is shown (cells in, worst rewrite); rgl_log_errors.
- **Go / no-go:**
  - many minus few under 0.5 ms a frame at both spots: R2 at 512 m blocks goes ahead.
  - Under 2 ms: R2 at 1,024 m blocks (636-1,443 managers at 5 km, worst rewrite 6 ms).
  - More: re-plan (chunk-level writes instead of more managers).
- **Cost:** about 60 MB more while the probe trees are in (29 MB packed managed plus the engine's copy). The probe managers stay on the
  season's list for the rest of the mission, empty and fenced.
- Each arm switch rewrites 720k trees once (~190 ms), inside frameab's 3 s settle; a ~1 s frame laying the trees on the first arm.
- Slot-compiled clean (scratch, no game up, 11-29 14:50).

**Result: run 20261130_073009 (vc12, voided on CPU by the machine watch; its frame numbers kept, read as noisy).** Mean frame,
shown minus hidden (p50 in brackets):

| Spot | few (1 manager) | many (4,332) | many minus few | reach 5,000 m |
|---|---|---|---|---|
| Sargot (4383,4426) | +2.1 ms (+2.8) | +6.1 ms (+5.4) | **+4.0 ms (+2.6)** | +0.8 ms |
| deep wood (9000,9000) | +4.4 ms (+4.7) | +4.6 ms (+4.6) | **+0.2 ms (0)** | +0.1 ms |

- The managers' own cost is over the 2 ms line at Sargot and nothing in the deep wood. Sargot draws about 15,000 other render objects,
  the deep wood about 2,100, so the cost probably comes from the extra managers on a busy view, not from the trees. One CPU-starved run
  can't separate those.
- "few" is 720k trees *added* on top of the world: 2-4.4 ms. Route A *replaces* the painter trees native already draws, so it should
  not add that. Not measured.
- Cell trees out to 5 km: under 1 ms. The reach is not the risk.
- **Verdict:** 512 m blocks are out. At 1,024 m blocks (1,443 managers at Sargot's 5 km, a third of the probe's), the cost scales to
  about 1.3 ms if it grows with the manager count: inside the 2 ms line, but by an estimate. **Next:** one clean probe arm at Sargot
  at that size (`set:flora_trees_probe=1443 set:flora_trees_probe_block=1024`, the same words) before R2 is built. If it reads over 2 ms, re-plan
  with chunk-level writes.

## R3, the packed tree data: the store is built

`TreeItemStore` (`FloraTreesRules.cs`, 5 offline tests): one byte[] a (manager, cell row), 40 B a tree, segments copied to the engine
one Marshal.Copy a segment. The probe uses it, so the probe run is its first game use. FloraTrees itself is not switched over yet: that
goes with R2, which rewrites the same lines. Today each tree also carries `TreeEntries` (24 B) and, with tree_felling on, `TreeRecs` (56 B).
With R2 those become one (manager, count) per row, and the felled tree is found from its 40 bytes (position, quaternion, scale). So
Route A's 893k trees go from about 136 MB (72 + 24 + 56 B) to about 36 MB.

## R4, trunk bodies: round the player and round a battle

Today the painter trunks carry native static bodies map-wide (~630k), so troops in a wood battle meet them. Cell trees carry none.
Route A must give trunks bodies wherever agents fight or ride, or wood battles lose their trees (relay 11-29: "a real defect").

**Measured:**
- A body add or remove costs about 0.21 ms on the main thread (FLORA_ENTITY_STREAMING: 3,344 adds and 3,336 removes, 1.4 s).
- Standing static bodies cost little; the churn is what costs.
- Trunks inside a battle disc, vc11, centres on a 100 m grid wherever trees stand within 50 m:

| Battle radius | p50 | p90 | p99 | max | adds at p90 / max |
|---|---|---|---|---|---|
| 100 m | 187 | 1,020 | 1,652 | 3,132 | 0.2 / 0.7 s |
| 150 m | 467 | 2,226 | 3,497 | 5,838 | 0.5 / 1.2 s |
| 250 m | 1,437 | 5,710 | 8,772 | 12,880 | 1.2 / 2.7 s |
| 400 m | 3,889 | 12,621 | 19,888 | 23,966 | 2.7 / 5.0 s |

**Design:**
- **R4a, player ring.** FloraBodies takes spots from the rows' `t` items as well as the cell XML: the kind's `body_name` from
  flora_kinds, position and scale from the item. Same radius (80 m), budget, agent check and 15 % hysteresis. One spot list a row,
  read again on a worker once the row is within reach (no per-tree memory kept for rows far off). A felled tree's body goes the
  moment it falls, and the trunk lying at rest takes its kind's body (built 11-30: the standing ones behind flora_bodies_trees, 0; the lying one with tree_felling).
- **R4b, battle area.** When a field battle starts in or near a wood (OpenWorldBattles' battle event, FieldDeployment's deployment
  disc), every trunk within the battle's disc gets a body and keeps it until the battle ends. The disc is the deployment extent plus
  100 m, capped at 400 m.
  - The adds run while the deployment screen is up, at a raised budget (`flora_bodies_battle_ms`, 4 ms a frame: ~19 adds). p90 at
    250 m is about 10 s of deployment; the cap case about 40 s.
  - Past the deployment, a battle that is still adding keeps adding at the normal 1 ms.
  - Never on top of an agent (the existing 3 m check). Agents that walk into a trunk's spot before its body is up are skipped and
    retried.
  - No churn during the battle: no removes until it is over. Then they go at 1 ms a frame, out of view first.
  - The player ring's own bodies inside the disc count once.
- **Not built:** bodies for agents outside both (a far battle the player only watches: those agents are simulated, not physical, past
  `ShowBattleRadius` 450 m).
- **Memory:** one static entity a trunk, as today. 12,880 entities (the 250 m max) are not measured; to check in the R4 run
  (private MB before and after).

**Cost:** R4a 1 day, R4b 1.5 days, one wood-battle run (a field battle in vc11's deep wood with `fell_tree` and an agent-in-trunk
count: agents whose capsule overlaps a trunk spot, per second).

## Risks, and what retires each

1. **Frames: manager count.** The render gather walks every manager of the season list each frame. 4,332 managers is 38 × today's, and the cost of one
   manager is not measured. Retired by one run: `flora_cost_test` extended to N managers of M trees (before any Route A build).
2. **Frames: the load.** 893k trees put in over 3 ms ticks (16.7k in 2.5 ms measured): about 130 ms of work in about 45 ticks. `load_hold` (0) must hold the
   screen until they are in, or the woods appear over the first seconds of play.
3. **The look.** These are the engine's own kinds, through the same flora renderer (LOD and dithered fades), so the look should hold.
   - Not checked: whether the engine tilts painter trees on slopes (`align_with_ground` on spruce_mix). This scatter stands them upright.
   - Not checked: whether its random size matches `size_min`..`size_max` uniformly.
   - One pair of eye-height shots, flag on and off, at a wood edge and in a deep wood.
4. **Shrubs.** The engine's load-time cull may thin the other layers' tree-flagged shrubs (`shrub__mix`, `shrub_d`) against the trees. With the trees gone
   from the layers, more shrubs may stand inside the woods. The off arm's `Placed tree count` shows it.
5. **Collision.** Answered by the `fell_tree` word's ray (risk 6). R4 is the fix, and wood battles beyond 50 m stay a known loss.
6. **Calibration hold-out.** Fit and checked only on the valley's land. The next batch run on any other world built without the flag gives the check.
7. **Seasons.** A season change takes every cell tree out and back in, which would now be 893k trees. Seasons are parked (0.1.2), so this is not a ship risk today.

## Cost

| Piece | Days | State |
|---|---|---|
| Flag, scatter, spool, layer emptying | 1.5 | **done** (offline, tests) |
| Counts, memory, build time, frame projection, calibration | 0.5 | **done** |
| Same-woods gate | 1 | replaced: the engine count gate (`check`), done |
| R1 + R2 + R3 runtime (FloraTrees) | 1.5-2 | new: found here |
| R3 packed store | (in R1-R3) | store built and tested; switched over with R2 |
| R4a player ring bodies for `t` trees | 1 | built 11-30 behind flora_bodies_trees (0); proof rides the next combined build's fell_tree word |
| R4b battle-area bodies | 1.5 | designed and priced, not started (relay 11-29) |
| Manager-count frame probe (risk 1) | 0.5 + one run | **built**, slot-compiled; waits for a batch run |
| **Left** | **about 4-4.5 lane-days** after the probe, then one world build, one run and one wood-battle run | |

After R1-R4 and the probe: one world build (booked with the coordinator, at least 18 GB), then one run. The run covers:
- the R1 frame check;
- `fell_tree` on a painter-wood spot;
- the shot pair;
- the off arm's `Placed tree count`, through `check`.
