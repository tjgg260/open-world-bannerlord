# What merging claude/r-121-water-one-surface brings (R-121, 2026-11-22)

Every switch is off by default. "Off = main" was tested, not assumed: see the last section. Places are map metres.

| Switch (builder unless said) | Default | What it does for the player | Proven by | Not proven |
|---|---|---|---|---|
| `--river-ridge-except mouth:18951,21277,150` | empty | Lets the one named mouth (line 5, the user's "d") past the 11-04 ridge rule. Line 5 stays shut without it; built but idle in builds today | rivers_ridge_except_test; hw4 network replay (same result everywhere else) | in game at hw4 scale |
| channel course (inside `--water-one-surface`, `keep_navigation`) | off | Navigable points stay on the campaign course; only other points bend | test_water_surface (23); rm89d2 / d3 builds, gates; the over-45-degree rise (532 of 630 new samples on ship-channel banks) traced and fixed (0ecc50d8) | hw4 build |
| `--water-one-surface` | off | Rivers on one shaped surface: routed runs, 6 % rapids, banks, levees, head taper | rm89d2 against hw4: stepped shore 2.26 to 1.81 %, exposed 813 to 342, floating 27 to 14 | UNFINISHED: design 2.4 and the rest of D; line 23's 14.1 cm vertex FAILs its gate; crease D047 |
| `--dry-plan-half` | off | A channel is dried to its real half width (main halves it twice) | rivers_ridge_except_test; rm89c3 stepped 7.39 to 2.63 % | in game |
| `--river-network-full`, `--river-network-check PCT` | empty / 0 | A window build takes the full map's rivers; the check prints (or stops on) how a window's differ | test_river_crop (12); rm89: 62.2 to 0.4 % differ | no effect on a full build |
| `--mouth-floor` (field tool, S5) | off | A river's last cells are not drawn to the sea bed | water_field_frame_test; rm89d3 gates | |
| `--sea-end-flat` (field tool) | off | A ribbon that meets the sea is drawn at it (no 5-12 cm step) | test_water_sea_end (6); rm89d3: 6 vertices to 0 (re-run by faster-builds-2) | never judged by eye |
| `--bridge-one-per-place` | off (it always prints the count) | Stops a build with several bridges at a place | test_bridge_places (5) | in a build |
| `--water-shore-raise` | off | Raises low shore | test_water_shore (7) | MISSED its finish line: keep 0 |
| DLL `water_ribbons` (and `_uv_m`, `_budget_ms`) | 0 | Draws the sloped rivers; needs a world built with `--river-slope-reaches` | test_water_slopes (44); lane runs on rm89d1 / d3 | frame pair, R1; it ships only with a `--river-slope-reaches` world |
| `--river-slope-reaches`, `--river-graded-banks`, `--river-bank-wander`, `--river-local-budget` | off / 0 | R-50 sloped rivers; per-place budget | test_water_slopes, rivers_local_budget_test | |
| `--port-mouths*`, `--port-river-join`, `--coast-grade`, `--coast-keep-port-ways`, `--settlement-sea-floor-*`, `--settlement-reach-ids` | off / empty | S5 and hybrid builder work that reached this branch through hw4's line | their own tests; hw4 was built with some of them | owners: S5 / hybrid. Mine only to carry |
| `--tail`: gone | - | the ribbon tail at the mouth | FAILED run 20261122_192032; code is out | D036 is open; design 2.4 would NOT remove that seam |

Always on, no switch, and visible only where noted: the window frame fixes in `dry_land.py` (a full map has origin 0, so no change there), `written_check.py` skipping memory rows, gate B9's extra ways (`oddity_gate.py`), the field's new header words (a full map's bytes are unchanged: water_field_frame_test), the `--help` fix.

## Off = main, what was tested
- Bit for bit, main 75fba21c against this branch, same inputs (rm89's plan dump; three flag sets: none, the hw4 set, and one that changes the plan; sha256 per stage): `rivers.plan`, `rivers.carve` (heights, levels, stats), `water_fill.river_bodies` + `fill`, `coast_fix`, `water_field.build` and its bytes, the dry rule on hw4 (200,000 points). All same.
- Profile 1,003 keys, 0 problems; check_data 0; every builder test passes on this tree.
- Second check, same method: `settlements.py` (8 settlements loaded, surroundings, `apply_terrain` on the 5 inside the window: heights, lock and every settlement's values), `coast_fix` called as each builder calls it (`keep=None, sp=sp`), `relevel_river_ports` (two synthetic ports and a river, `join` off; hunks 3, 4, 22) and the gate's `port_outlets`: all same.
- **Not tested:** a whole build; the added-only hunks beyond reading; `water_field.gates`; the oddity gate's new B9 and B10 code (different by design); settlements outside the 5; the sea-floor flags.

## build_native_scene.py: its 31 hunks against main (by `git diff -U0`)
"Same text" = main's lines are still there and the new lines sit behind a flag. "Rewritten" = main's lines were replaced; only those need a run.

| # | What | Flag | Off branch |
|---|---|---|---|
| 1 | new helpers (`river_net`, `water_slopes_*`, `_port_channel`); `relevel_river_ports` gets `join=False` | each flag | helpers return main's behaviour when off; signature grew |
| 2 | a port on a sloped line pins its point | `--river-slope-reaches` | same text (needs a 'slope' key) |
| 3, 4 | "already there" message and the port's channel line, moved to `_port_channel` | `--port-river-join` | REWRITTEN: same by hash |
| 5 | `coast_keep_port_ways` (new function) | `--coast-keep-port-ways` | added only |
| 6-11 | arguments | all | defaults as in the page; `--sea-floor` lines only print |
| 12, 13 | settlement sea bank window; the sea-floor print | `--settlement-sea-floor-bank` / none | 12 added; 13 REWRITTEN print only (text changes: `, p25` in the line) |
| 14 | `sq_lines` from `river_net` | `--river-network-full` / `-check` | REWRITTEN: `river_data.network` with the same arguments. **On a window (n < 4096) it also traces the full map once to print the difference: extra time and log line, no output change** |
| 15 | `--water-one-surface` before the roads | `--water-one-surface` | added only |
| 16 | `coast_fix` with `keep=` and `sp=`; sea bank after the coast; `rlines` from `river_net` | `--coast-*`, `--settlement-sea-floor-bank`, as 14 | REWRITTEN: `coast_fix` in the same order with `keep=None, sp=sp`: same by hash |
| 17-20 | `RIDGE_EXCEPT`, `LOCAL_BUDGET`, `water_slopes_flags`, one-surface routing | their flags | added; `water_slopes_flags` sets every switch to its default when off |
| 21 | the plan dump's extra keys | none | REWRITTEN: two more keys in `*_plan.pkl` (a debug dump) |
| 22 | `relevel_river_ports(join=)`, port mouths | `--port-river-join`, `--port-mouths` | REWRITTEN call: `join=False`: same by hash |
| 23-25 | unlock, sloped banks, port mouth verify, local-budget print | their flags | added |
| 26 | `bridge_places.check` | none | ALWAYS prints one line; stops only with `--bridge-one-per-place` |
| 27 | the fill's bodies through `water_slopes_unsloped` | `--river-slope-reaches` | REWRITTEN: returns `Wl` itself when off |
| 28-31 | `EXTRA_OTHERS`, provisional water, `water_slopes_end`, `--water-shore-raise` | `--river-slope-reaches` / `-raise` | added; `EXTRA_OTHERS` is None when off |

## The oddity gate is NOT off-neutral
B9 gained a ship test (2 m deep all the way out) and can fail a build main's B9 passed; B10 runs only when a `water_ribbons_` file exists. There is no switch. It is the one behaviour change on main's own builds besides hunk 14's line and 26's line; say if you want it behind one.
