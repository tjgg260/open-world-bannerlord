# Sloped rivers (One Water Field, stage 3; R-50)

The user, 2026-11-14: "Rivers that slope to the sea I approve". Their standing river rules are in memory
(`river-rules`, `dry-land-below-sea`). The brief is S5's `OWF_STAGE3_BRIEF.md` in the shared notes. This file says what is
built and true now.

## What it does

A world built with `--river-slope-reaches` draws every upper river channel at least 16 m wide as one surface. The surface:

- falls smoothly from the source towards the sea;
- is level across the channel and slopes along it;
- has a fall line only where the valley really drops.

Swimming, wading and ships follow the same surface, because the water field carries it and gameplay reads the field
(`water_field_query`). Without the flag, a world builds exactly as before.

| Piece | Where | Switch |
|---|---|---|
| The sloped level, falls, the bank rule, ribbons | `tools/world/water_slopes.py`, hooks in `rivers.plan` and `build_native_scene.py` | builder `--river-slope-reaches` (`--river-slope-reaches-grade`, `--river-slope-reaches-step`) |
| The field from the ribbons (v2) | `tools/world/water_field.py` (when `water_ribbons_<scene>.tsv` is there; `--v1` ignores it) | - |
| Drawing near the player | `CalradiaWorldEngine/src/Gameplay/World/WaterRibbons.cs` | `water_ribbons` (default 0) |
| Offline tests | `tools/world/tests/test_water_slopes.py` (`python -I`) | - |

## The rules

- **Which water.** Upper points only, at least `MIN_WIDTH` (16 m) wide.
  - Navigable points stay the sea (class SEA, untouched).
  - Upland reaches (`--river-upland`) stay flat.
  - Narrower channels keep today's pools: an 8 m lattice can't hold their level. S5's V4 gives them a finer lattice.
- **The level.** From the band's bed + 1 m:
  1. a 60 m running median (noise out, real drops kept);
  2. split where it really drops (3 m within 40 m);
  3. each piece smoothed 200 m and made never-rising (pava);
  4. joined never rising downstream, capped at the tributaries' ends (plan's rule).
  Then the grade is capped at 2 %. Excess builds up and is released as a step. The step is a fall line when its drop is
  at least 1 m and steeper than 4 % (twice the cap); otherwise it is a ramp (a rapid). The surface stands at most 1.5 m
  over the bed plan. (A 1.15 m drop over 12.7 m was a ramp until 11-14. Its kink smeared 60 cm on the 8 m lattice.)
- **The bed.** The carve already cuts each point's channel to its own W - 3.5 m, so the bed slopes with the water.
- **The bank rule** (water never ends in mid-air). After the carve, each sloped point's two sides must find ground 0.3 m
  over the water. They look within the bank + 30 m, and under 0.9 of a bend's radius: the reach the ribbon sections
  use. If they don't find it:
  - a levee raises the low vertices, at most 3 m, never on a settlement's own ground, a road or under a bridge deck;
  - otherwise the level comes down to 0.3 m under that ground (so the ribbon then finds it a bank), and everything
    downstream comes down with it; the bed is recut.
  - A point that would have to come down more than 8 m gets no ribbon. The run splits there, and the point is listed.
  - **Ends too.** A run's end that neither falls into lower water nor finds ground 0.3 m over it within 60 m gets one
    of three treatments:
    - a levee across the channel, 16 m out;
    - for a downstream end only, its level comes down to the ground ahead (the drop above it becomes a fall);
    - otherwise the end point is held, and the next pass tries the new end.
  - The recut never cuts past a run's end line, so it can't dig away the ground that caps the end.
  - **River ports** (`--port-river-level`): a port levelled onto a sloped point pins that point (`ln['pins']`). The bank
    rule never lowers through a pin; it holds the point instead (listed as 'port'). The first whole-map build
    (cwe_naval_hww, 11-15) levelled Rhotae's port onto 33.2 m, then lowered its river to 29.7 m: no water at the port.
  - **The fill sees the ribbons' water.** The sloped channels' planned water is the fill's neighbour water
    (`water_fill.EXTRA_OTHERS`). A pool or port channel ending against a ribbon within 2.5 m (STEP_OK) of its water is a
    step onto it, not a spill into its carved bed.
  - **Upland reaches** (`--river-upland`, S5's; only when both flags are on) get the levee half only: at most 3 m, never on
    lock, road or deck, and their level never comes down (a reach is one level). A side no levee closes is listed
    (`upland_open`) for rivers.plan to start a new reach there (S5, 2026-11-15). On Sargot's window replay it closed
    nothing that mattered: 274 sides stay open, 25-35 m deep, because two reaches hold one level over a 28-37 m hollow.
    The fix is plan-side.
- **Ribbons.** One cross-section per sloped point. Its edges sit where the ground stands 1.5 m over the water (at most
  6 m past the bank).
  - A fall becomes a 2 m face between a top section and a foot section.
  - A run's upstream end falls from the water above it when that is 1 m or more higher (a pool today's fill draws).
    Otherwise it is capped where the ground rises behind it.
  - Its downstream end falls to the next water when that is 1 m or more lower (the sea channel, a pool, a trunk);
    otherwise it is capped.
  - Points standing inside another, deeper channel get no ribbon, at a run's tail (a tributary in its trunk) and at its
    head (a line starting in the sea channel). The run starts or ends where the line leaves that channel.
  - A point whose level is the sea's (within 0.3 m) is the sea's water, not a ribbon.
  - Where ribbons overlap, the lower water stands.
  - `water_ribbons_<scene>.tsv`, scene metres. water_field.py v2 appends each section's 5 vertex heights from the field.
- **Falls dressing.** Native pieces only, through the fill's props file and baked group: a river sound at every fall,
  shore foam along the foot at 4 m and more, `waterfall_a` scaled by the drop at 8 m and more.

## The field (v2)

The format is unchanged (CWWF v2).

- Ribbon water cells are class L. A cell any ribbon triangle overlaps counts, tested at 4 x 4 points a cell.
- Corner levels come from the ribbon triangles; corners beyond the water are carried under the bank as in v1.
- Every ribbon cell gets its own palette entry with flag 8 ("drawn by ribbons"; S5's V2 leaves those cells alone), wave scale 0, swim/wade/ships as v1.
- The step bit is set on a full-width band of cells 6 m up and down each fall face, so a lookup never blends across a
  fall. The lattice places a fall line to within half a cell (4 m) of its drawn face.
- **Lateral falls.** The step bit also marks a cell whose ribbon corners are 1 m or more apart without a fall face
  across it. Examples: a bend folding its upper water beside its own lower reach past a fall, or two ribbons side by
  side at different levels.
- **Drawn heights.** Each ribbon vertex is drawn at the field's own lookup, so drawn water = played water. Exception
  (R-133, `water_field.py --ribbon-buried-level`, off by default): a vertex under its bank (ground at or over W - 5 cm,
  where no water shows) is drawn at its section's W. Without it the lookup there can be another water's level (a fall's
  top, a tributary beside its trunk, a steep reach's upstream corners), and the sheet climbed the bank. On vc11 that
  was 146 vertices up to 5.5 m, with W1 at 115 findings and 17 fails. With the flag W1 is at 31 findings and 6 fails,
  and every gate line is unchanged. The 6 fails left are planning defects, not drawing: r1 perched 5 m beside r3 with
  no bank at (2950, 6940) (4 sections), r1's open head over a lower pool at (3454, 7098), and r3 k55 on a 6 % grade
  (0.63 m, the 8 m lattice).
- **Gates** (`water_field_<scene>_gates.txt`):
  - drawn ribbons = field;
  - drawn surface vs the plan (at most 0.1 % of vertices more than 10 cm off);
  - W never rises downstream;
  - the bank rule on the ribbons, by 1 km place;
  - step bits only round falls, none on SEA;
  - no ribbon cell with a corner lacking a level (S5);
  - a ribbon that ends at the sea ends within 2 cm of it, no lip (S5);
  - v1's own gates.

## Fords

The army-movement design (`ARMY_MOVEMENT_TERRAIN.md` 4.11) places fords on non-navigable reaches: gravel bars 0.6-0.9 m
deep. The sloped surface leaves room for them:

- the field's level is the water surface, set by the ribbons and not by the bed;
- so a ford raises the bed under a ribbon to W - 0.75 m without changing the water or the field.

## Known limits, said plainly

- **Heads of navigation.** Where a sloped run meets the sea-level navigable channel, the budget-28 cut leaves a ~24 m
  fall: 9 places on the whole map (dry run). Ships at river height (`--river-upland`) would remove them.
- **Narrow channels.** The join between a narrow channel's flat pool and a ribbon gets no fall sheet: the fill's falls
  only see planes.
- **Lighting.** Ribbons use the local water look (wat_canal_clear_2 with a flow map), which is lit as level. The War Sails
  look on these reaches is S5's V2. Its hand-over hook is `WaterRibbons.DrawnElsewhere`.

## Status (2026-11-14)

Built offline; 25 tests pass (`python -I tools/world/tests/test_water_slopes.py`).

**Real-terrain replay** (Sargot's window, from the off twin's plan dump: plan-time heights; no roads, bridges, fill
planes or fine heights). Every field gate passes:
- no floating water: 21 of 12,000 (gate 24); the dense count is 78 of 48,735 (0.16 %);
- drawn surface vs the plan: 0 of 1,001 vertices over 10 cm, p99 2.0 cm;
- never rises, step bits, levels on every ribbon corner, sea joins, lookup 7,500 of 7,500.

On the window, 5.5 km slopes, with 17 falls (one 12.7 m waterfall at (14372, 23085)). Flag off is identical to today's
plan: 24 lines, 53 reaches.

Floating water passes with little room to spare (21 against a gate of 24). What is left: open sides where no levee or
lowering was allowed (locks, the 8 m cap), and banks narrower than one 8 m cell, with lower land behind them. Not yet
built into a world, compiled or run.
