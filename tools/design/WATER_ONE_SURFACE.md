# Water and ground as one surface (R-50 / R-121)

The user, 11-21, "Yes" to resetting the water work: no more incremental rounds. Design and deliver ONE change.
Before that, on hw3's river mouth (11-16): "the half of the river in the top is good but the bottom half is way too
angular and square and weird - that's not how water looks". The look to reach: KCD2 refs 05 (river under a castle),
12 (forest stream), 14 and 15 (village ponds), in the shared notes `kcd2_refs\`.

Owners: **water-rivers-2** (R-50; this doc, the hydrology, the water levels, the watertight pass, the water mesh, mouths),
**S5** (bank and shore kinds, lakes and ponds, the field and its shore gate), **faster-builds-2** (windows, previews,
hw5 and its tour). Coordinator-3 books the builds.

## 1. What is wrong today, in one line each

The river is drawn as a **line from the campaign map** with a **channel stamped round it**, and the water is fitted to
that channel afterwards. Every defect follows from that order:

- **Straight canals.** The campaign line is a polyline of straight segments; the carve stamps the same circle profile
  round every point, so both banks are ruler lines (rm89, the user's mouth: both edges 33 m out for 300 m).
- **A flat shelf beside the water.** `--river-floodplain` / `--river-shelf-past-band` cut a terrace 1-3 m over the water,
  ~75 m wide. The water then ends over flat ground: the "square" look.
- **Water fitted afterwards.** The level comes from the plan; the bank rule then raises levees or lowers the water where
  the ground disagrees, the fill draws rectangles for pools, and ribbon edges search for a bank. Patches on patches:
  `bank_fix`, `close_ends`, `cut_too_deep`, the sea exemptions, `smooth_edges`, the sliver and junction rules.
- **Falls where the ground steps.** The 2 % grade cap turns any steeper valley into a staircase of 3-9 m faces.
- **Mouths that miss the sea.** A held stretch hangs over a dry sill in front of the sea (rm89g).

## 2. The method: ground first, water from the ground, one level grid

One new builder pass, `tools/world/water_surface.py`, behind ONE switch **`--water-one-surface`** (off by default; on,
it replaces the river carve, the bank rule and the river fill described in section 4). It runs on the plan-time heights
(the same point in the build as `rivers.plan` + `rivers.carve`), in five steps.

### 2.1 Where the water flows (hydrology)

- **Condition the terrain:** a priority-flood fill of the 12.7 m heights (Barnes et al.), so every cell drains to the
  map edge or the sea, plus a tiny epsilon slope across flats so flow has a direction.
- **Flow directions and accumulation:** D8 on the conditioned grid; accumulation in cells.
- **Channel centrelines:** for each campaign river line, the **least-cost path inside its campaign band** (the
  river_bt width, as today), cost = flow resistance (low where accumulation is high and the ground falls downstream),
  plus a curvature term. The river keeps the campaign map's course (towns, bridges, the naval map agree), but inside its
  band it bends where the ground says water would go, not along straight segments.
  - Navigable reaches keep the campaign's navigable faces (`river_rules`: sailable to the sea).
  - A smoothing spline through the path (chord ~3 cells), so the centreline curves smoothly between grid cells.
- **Lakes and ponds:** the depressions the priority flood filled, above a size threshold, with their spill level.
  Settlement water stays as today.

### 2.2 The water level along each channel

- **A profile that never rises,** from the conditioned bed + depth (as `water_slopes.surface` does now), but with a
  **grade cap per reach kind**: slow lowland 0.2-2 %, upland 2-6 % drawn as **rapids** (a sloped surface with foam);
  a **fall** only where the conditioned ground itself drops more than the reach's cap allows over a short length (a real
  cliff, from the terrain, not from a cap).
- **Junctions:** a tributary meets its trunk at the trunk's level at the junction (it ramps down to it; no cap on the
  trunk from a tributary below it).
- **Mouths:** every river reaching the sea comes down to the sea's level before its last point on land, at its own grade
  (rapids if it must); its bed continues below the sea at ship depth where the reach is navigable. No held stretch.
  - **The ground under it is cut too.** rm89g2 (11-21) showed why this needs saying: the old path brought line 5's
    approach down to the sea, but those points then counted as the sea's water, not river, and only river points were
    recut. A dry 28 m sill stayed between the river's last fall and the sea. Here the bed is shaped (2.3) for every point
    of the channel whatever its level: the sea's level is just the lowest level a channel can have.

### 2.3 The ground round each channel (with S5: bank kinds)

The ground is shaped FROM the water, so the water always sits inside it:

- **Bed:** a smooth cross-section, deepest at the centreline (cos² or parabola), depth by reach kind (navigable: ship
  depth, 5 m under the sea or the reach's level; upper: 1.5-3.5 m).
- **Bank:** from the waterline the ground rises into the natural ground, its **kind set by stream power** (speed x slope)
  and bend: **shoal** (gentle, 5-10 deg, gravel) on the inside of bends and slow reaches; **cut bank** (steeper, up to
  35 deg) on the outside of bends and fast reaches; **rock** only where the natural ground is already rock and steep.
  **Never over 45 deg within 10 m of water.** S5 owns the kinds and their palettes (wet sand, gravel, reeds).
- **Width wanders:** the half width varies with the bend (wider on the inside of a bend, the channel shifted towards the
  outside) and with a slow noise along the reach, so the waterline is never a ruler line.
- **No shelf, no terrace.** The bank meets the natural ground on a smooth curve (the graded profile of 15a933a3 is the
  start; it becomes per-kind).
- **Only lowers, except banks:** where the natural ground beside the water stands lower than the water, the bank is
  **raised** (a natural levee) up to 3 m; past that the level comes down (2.2's profile is re-run) rather than water
  standing over lower ground.

### 2.4 Watertight: one level grid, and the water inside the ground

- **One water level grid** over the field's 8 m lattice: W per sample = the channel's level where its cross-section is
  wet, the lake's spill level in a lake, the sea's level in the sea, none elsewhere. This is the field (`water_field.py`)
  AND what is drawn: one source.
- **The wet mask** is a flood of each water's level over the shaped ground from its own seeds (priority flood at that
  level). A flood that reaches lower ground than its level outside its own body is a **leak**: the bank is raised
  (2.3) or the level comes down; iterate until no leak. Result: every wet region is a closed depression at its level, so
  **floating water is 0 by construction**.
- **The drawn water extends under the ground:** the water mesh covers the wet mask dilated by 1-2 lattice cells
  into ground that stands ABOVE the water (never into lower ground). Its edge is always under the ground, so the
  **ground draws every waterline** at the fine-height resolution, and no mesh edge ever shows.
- **Drawing:** rivers keep `WaterRibbons.cs` (one ribbon per reach; its sections and edges now come from the shaped
  channel, the edges at the dilated wet edge); lakes and ponds keep the fill's planes, but each plane is clipped to its
  dilated wet mask (no rectangle reaching over lower ground). The sea is native. (The War Sails look on rivers and lakes
  stays a separate item, after this.)

### 2.5 The shoreline at fine resolution (with S5)

- The **stepped shoreline** (S5's shore gate: 7.4 % on rm89g) comes from the 12.7 m height grid meeting a level plane.
  Because the ground now draws the waterline, it is fixed in the ground: the fine heights (`terrain_fine`) near every
  waterline are smoothed along the shore contour (a 1-2 m band each side of W), so the contour is a curve, not a stair.
  S5 owns this pass; it reads the level grid from 2.4.

## 3. The finish line, checked offline on the rm89 window in the preview BEFORE any build is called done

| # | Check | Today (rm89g) | Done when | Tool |
|---|---|---|---|---|
| 1 | Stepped shoreline | 7.42 % | **under 2 %** | S5's `water_field.shore_gate` |
| 2 | Exposed water edge | 0.69 km ribbons; 92 rim samples at the user's camera | **~0 km; 0 hanging rim samples at the user's mouth camera** | field gate "ribbon edges" + preview `--spots` rim counts |
| 3 | Floating water | 7 of 12,000 | **0** | field gate "no floating water" (its threshold lowered to 0) |
| 4 | Cliffs beside water | not measured | **no slope over 45 deg within 10 m of any waterline** | new gate `bank_slope` in the field gates |
| 5 | Navigable rivers to the sea | B9 / ship lanes | **every navigable reach reaches the open sea at ship depth (5 m)** | oddity B9 + a new `nav_depth` gate on the level grid |
| 6 | The look | the user's mouth: square canal | **the user's river mouth looks like KCD2 refs 05, 12, 14 and 15** | preview shots at the user's cameras, side by side with the refs, to the user |

Also unchanged: every existing field gate passes; the census of settlements is unchanged (they are locked ground);
roads and bridges keep their decks over the water (bridge spot check); frames are unaffected (terrain and water only).

## 4. What it replaces (when `--water-one-surface` is on)

- `rivers.carve`'s per-point profile, `--river-floodplain`, `--river-shelf-past-band`, `--river-graded-banks`,
  `--river-bank-wander` (all subsumed by 2.3).
- `water_slopes.bank_fix`, `close_ends`, `recut`, `cut_too_deep`, the sea exemptions, `smooth_edges` (subsumed by 2.4:
  the shape is made watertight instead of patched).
- `water_slopes.sections`' edge search (sections come from the shaped channel, 2.4).
- `water_fill`'s river bodies (rivers are channels; the fill keeps lakes, ponds and settlement water, clipped per 2.4).
- `rivers.plan`'s levels for upper reaches (2.2); its navigable plan (heads of navigation, budget) stays.
- Kept: the campaign bands and navigable faces, bridges and their decks, settlements' lock, the field's file format
  (CWWF v2), `WaterRibbons.cs` (it draws what it is given), the sea.

## 5. Plan, size and order

| Step | What | Owner | Size | Proof |
|---|---|---|---|---|
| A | `water_surface.py`: conditioning, D8, accumulation, the band-constrained least-cost centreline, the spline; lakes | water-rivers-2 | 1.5 days | offline tests (synthetic valleys, a meander, a lake); the rm89 centrelines drawn over the heights |
| B | 2.2 levels: per-kind grade caps, rapids, junctions, mouths | water-rivers-2 | 1 day | tests; rm89 profiles; every navigable reach at ship depth |
| C | 2.3 ground: bed and bank shaping with bank kinds; levees | water-rivers-2 (shape), S5 (kinds, palettes) | 2 days | tests; rm89 cross-sections; gate 4 |

**The check that would have caught it (11-22, `river_data.same_network`).** Every window build now prints how far its river network
differs from the full map's inside the window (200 m off its edge): sea link, kind, direction, missing, extra, matched at the same
cells; `--river-network-check PCT` stops the build over PCT (0 = print only, the default). rm89's own: 8.1 of 13.1 km (62.2 %),
nearly all the sea link (0.9 km also reversed); `--river-network-full`: 0.4 %. It costs about 21 s a window build (the full network).

**What the published rm89 water numbers measured (11-22):**
- **rm89c3** (stepped 7.39 %, floating 15, ribbon edge 0.69 km, over-45 2.95 %, rim box 66): 3.95 of its 5.58 km of stepped edge was the
  dry rule's width bug; with that fixed (2.63 %), 0.94 of 2.30 km is phantom rivers, 0.12 km real ones, the rest lakes and dry hollows.
  93 % of its floating points and 95 % of its level steps are phantom; over-45 is 9 % phantom, the rim box real.
- **rm89w1** (stepped 8.84 %, floating 13, hanging 558, over-45 3.93 %): 5.09 of 6.72 km of stepped edge (my count of it) and all 227 of
  its red rim edges are the width bug on a ship channel my routing opened by shortening line 5's ridge stretch under the rule's limit;
  that line is real, the inlet was my change. Its phantom share was not measured.
- **rm89d1** (stepped 2.40 %, floating 22, ribbon edge 0.28 km, over-45 3.34 %, level steps 1.70 km): 69 % of floating points and 66 % of
  level steps phantom; real rivers hold 0.15 km of its 2.16 km of stepped edge and 54 of 224 floating points (46 of them at line 5's
  mouth, river cells under the sea). Over-45 is 2 % phantom; its rise over c3 was real: routed ship channels, fixed in 0ecc50d8.

**The rm89 window is not the full map (11-22).** Its river network is cut at the edges: 57 % of its river length differs in sea link, kind or
flow from the full map (line 17 beside Pravend, 33-36 m over water at 26.9 m, exists only in the window: full-map line 343 -> 45, sea
level). Window gates on rivers near its edges, and Pravend's B9, are not evidence about the full world.
**Drawing rivers as the sea: S5's V2 (`water_global_height`) FAILED in game (S5's report, rm89d3, pair of 11-22, 17:04 off / 17:34 on) and
ends there.** Flat reaches draw well and the line at the mouth goes, but every slope is bare bed: about 45 m at line 5's last drop
(28.98 -> 26.90), nearly all of line 23's 6 % rapid (shot cmp_line23.jpg). Frames, S5's numbers: calm +8.1 ms mean. Flicker not checked.
So the slopes stay the ribbons' and the seam at the mouth (D036) is open with no approved path.

**The rapids crease on tight bends (11-22, D047; S5's off shots at (13840,23335)).** It isn't sections crossing. `section_reach` lets an
edge out to 0.9 of the bend radius, so the inner edges bunch while the drop per section stays: line 23, k 48 to 49: 6 % at
the centre and 27 % at the inner edge, in a 2.3 m strip; the same place as the known 14.1 cm vertex at (13818,23307). An inner edge
under half the section spacing, leaning over 12 % and over twice the centre: 7 of 341 section pairs in rm89d3, all on line 23; hw4 has 5 of
8,313. So step B's 6 % rapids bring it in; no gate sees it. Not fixed: 3.3 km from Sargot, outside the slice.

**The lip at the sea (11-22, `--sea-end-flat`, water_field.py, off by default).** The plan ends a ribbon at 26.9, but the drawn vertices take the
field's 8 m lattice, which rounds the kink: rm89d3 drew 6 visible end vertices 5-12 cm over the sea (two ends). Gate (f) read the plan's W and
passed. Off: a new info line shows it; on: those vertices are drawn at the sea and the line is PASS / FAIL: 6 -> 0 in rm89d3 (up to 0.12 m off
the field there); no other gate moved. Not seen in game. A 0.39 m vertex first quoted is tucked under the bank, not visible.
The join itself (D036): the ribbon tail over the sea was tried once and failed (run 20261122_192032: made, not visible, the line unchanged; code out). Study and numbers: side notes, `water/MOUTH_JOIN.md`.

**R-121 wishlist, next full world build (relay, 11-22; outside the slice, parked):** one low bridge a place (deck at sea + 9.3 m, pieces at
their own size) together with the 8 % graded cuttings, 14 places (side notes `water\BRIDGES.md`); the rapids' crease on tight bends (D047).
Kept now: `bridge_places.py`: every build prints how many bridges share a place, `--bridge-one-per-place` (off) stops on it.

**The shore pass (11-22, `--water-shore-raise`, `water_shore.py`; off by default) misses its finish line and is stopped there.** One pass
after the last fill raises ground up to 3 m where water ends over lower ground (lakes, rivers, the sea), never on settlements or
roads, never under water, never within 25 m of a fall. In memory on rm89d1's heights (settlement discs as the lock): stepped shoreline
2.85 -> 2.01 % (limit 1.8), floating 0.097 -> 0.090 % of 2 m points (limit 0.05; 91 of the 207 are under the native sea's own drawn
level), exposed ribbon edge 0.28 -> 0.25 km (limit 0.1); 316 vertices raised, no slope newly over 35 deg. It converged: of the 0.75 km
of stepped edges it left (the dry hollows' 0.76 km is not its job) 0.28 km is by falls, 0.29 km on settlement ground, 0.07 km needs over
3 m and 0.10 km has its low cell over drawn water. `nav_keep` points are no longer routed (design 2.1 said so; rm89d1 routed them):
532 of rm89d1's 630 new over-45-degree samples lay on ship-channel banks, the ground there lowered 7.8 m (median).
**Design 2.4 would not remove the seam at a river mouth** (D036): 2.4 keeps rivers on the ribbons and the sea native (see "Drawing"); it is for
floating water, exposed edges and level steps.
**Design 2.4, the one level grid, is not built.** What 11-22 called "step D" was routing, banks, levees and a taper.

**Step D, rest of the first cut (11-22):** routed courses stay off settlements' own ground (COST_LOCK, and a routed course never has
more locked points than the campaign one) and keep the campaign course within 400 m of a port: rm89w1's line 10 had moved 140 m east
into Pravend's harbour ground, where nothing may be cut, and the port lost the sea (faster-builds-2's B9). Banks hold the highest
water within two cells, not only their nearest channel's (falls and junctions). The channel below a head of navigation eases from
45 m to its battle map's width over 300 m. rm89g2 replay, river waters only (no dry rule, no fill planes), old path -> new: exposed
ribbon edge 0.59 -> 0.28 km, floating 24 -> 18 of 12,000, stepped shoreline 1.00 -> 0.75 %, gates PASS. Level steps between waters
went 0.88 -> 1.70 km (info, not a gate; not looked into). Still 0.28 km of exposed edge and 0.43 + 0.16 km of stepped river edge.
**The dry rule's width bug (11-22):** `dry_land` halved ship_lanes_plan's half width again (`--dry-plan-half` fixes it, off by
default): rm89c3 stepped shoreline 8.10 -> 3.10 %, rm89w1 10.09 -> 3.00 %, the field gates unchanged. In every release tag since
0.1.0, and the shipped Alpha world's field has it (S5). With it, about 0.75-1 km of the remaining 2.3 km is lakes' planes, not rivers.

**No ponded valleys (11-22, step D part 1):** `breach` in `levels`. The never-rising fit split the difference between a valley
floor and the ridge below it: rm89 line 5 stood at 42-47 m over 29-38 m of village ground (castle_village_B2_1). The floor now
never rises downstream, ridges cut up to BREACH_MAX 28 m (the carve's budget); a navigable stretch enters at the sea's level,
and a coast end comes down to the sea. rm89 replay: line 5 at 29.9-32 m, gates PASS, floating 14. Of the 235 lip vertices under
water after step C, none was plain riverbank: 74 were open sea, 105 a river end standing about 1 m over the sea beside it, 56
locked road or settlement ground (the count then 165-179 includes the sea ones: not a leak measure).

**Navigation is decided on the campaign courses (11-22):** `water_surface.keep_navigation` runs the plan's rule on the unrouted
lines and the routed ones keep its answer (`nav_keep`). Without it smoothing flipped the ridge pass: rm89 line 5's closed
stretch is 530 m on the campaign course and 464 m smoothed, the limit 500 m, the crest 33.83 m both ways, so the river at
the user's mouth became a 252 m ship channel (cwe_naval_rm89w1). Kept, line 5 is a 45 m river that comes down by rapids to
sea level at its head of navigation; the width step from 45 m to the 252 m channel there is open.

**Step C, first cut (11-22):** `water_surface.shape_ground`, run after the bank rule in place of the old recut. Each height
vertex takes its nearest channel segment. Inside the half width the bed is a parabola (NAV_DEPTH or UP_DEPTH under the
water) for every point whatever its level. Past it the bank is a shoal (8.5 deg for 25 m, then 22 deg) or, outside
bends tighter than 250 m and on rapids, a cut bank (18 deg for 6 m, then 35 deg), never over 45 deg. At the waterline,
ground lower than the water is raised by up to 3 m (levee); deeper gaps are counted as leaks for step D. The roads and
settlements stay locked. rm89 replay (rm89g2 plan, steps A+B+C): gates PASS, floating 10 of 12,000; exposed ribbon
edge 0.25 km (rm89c3: 0.69 km); the mouth along x 18952 has its bed at 21.9 m (the sea 26.9 less ship depth) from
y 21130 to 21390, so no sill; slopes over 45 deg within 10 m of a ribbon edge 0.15 %; 149 leak vertices left for step D.
| D | 2.4 watertight + one level grid + ribbons and clipped planes from it | water-rivers-2 | 1.5 days | gates 2, 3 on the rm89 replay |
| E | 2.5 fine-height shore smoothing | S5 | 1.5 days | gate 1 |
| F | rm89 window builds and previews until the whole finish line passes | faster-builds-2 | 0.5 day per round | the table in 3, the preview sheet |
| G | Preview pictures to the user (their cameras, beside the refs) | relay | - | the user's yes |
| H | ONE full build, hw5, and ONE tour | faster-builds-2, coordinator-3 | ~2.5 h build + 1 tour | the same gates on hw5; the tour sheet |

About 6-8 working days offline before G. No game run before F passes. Steps A-D are one branch,
`claude/r-121-water-one-surface`; E lands on S5's branch and is merged into it before F.

## 6. Risks, said plainly

- **Bands too narrow for a natural course.** Where the campaign band is narrow the least-cost path can't bend much.
  The river is still smooth (the spline) and its banks still wander (2.3); it just stays nearly straight.
- **Census and settlements.** Settlements' own ground is locked as today; the ground near rivers changes everywhere,
  so the census of terrain pieces near rivers will move by design. Settlement pieces must not.
- **Bridges.** Bridge decks keep their height; a channel shifted inside its band must still pass under its bridge
  (the bridge's span is checked against the new channel; a bridge whose span no longer covers it is widened or the
  channel is pinned there).
- **Run time.** Priority flood and D8 on 4096 x 4096 are seconds to a minute in numpy; the least-cost paths are per line
  within a band (small). The watertight iteration is the slow part; it is bounded (8 passes) and logged.
- **The 12.7 m grid.** The ground grid is coarse; the waterline's smoothness at eye level depends on 2.5 (fine heights).
  Without it, gate 1 does not pass.

## Where this stopped (2026-11-22, the relay's pause)
- Merge: `claude/r-121-water-one-surface` is with coordinator-3 (one merge, after the first daily build and a clean slot); every switch 0. `WATER_MERGE_1122.md` is the page. Nothing is merged to main yet.
- Open, each needs a decision before work: design 2.4 (6-7 days; it does not remove the mouth seam); the mouth seam D036 (accept, with the user); the dark blot D036b; the rapid's crease D047 (3.3 km from Sargot); D045 / D046 (bank cover, streaks).
- Parked: the bridges (low deck and cuttings together), `--water-shore-raise` (missed its line).
- Tried and dropped: S5's V2 for rivers (failed 11-22), the ribbon tail (20261122_192032, code out).
- Not done: `water_ribbons=1` frame pair; a whole build of this branch; hw4 with `--sea-end-flat`.
- Finding for whoever takes it up: read the "Not checked" lines of `water/MOUTH_JOIN.md` and `water/BRIDGES.md` first.
