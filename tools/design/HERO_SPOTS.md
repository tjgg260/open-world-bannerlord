# Hero spots: ten hand-composed scenes on Sargot's roads (R-121, slice weeks 3-4)

Request R-121 (`VISION_SARGOT_SLICE.md`: "a hero spot every 300-500 m of road ... native assets, placed by eye"). Owner: things-todo-wild.
Status: placed, checked and previewed offline, and toured once in the game (run 20261122_013426, `cwe_naval_rm89c2`, build log "hero spots: 88 props"); fixes below.

## The player moment, and the pillar

You ride out of Sargot's gate and, within a minute of every turn, the road shows you a small piece of the world that has a story: a
gallows under the town's boundary stone, a cart that burned and was left, a haywain at a field gate, a well at a village's edge,
a shrine where a lane crosses, a plough standing in the furrow, a pilgrims' fire, a charcoal clamp smoking in the trees, a
shepherd's fold, a farm that burned this week. None of them says anything. Each one makes you ask *whose land, what happened here*
(the vision's north star), which is pillar 1 (land with a story) with a hook into pillars 3 and 4 (people, systems shown in the world).

How a spot is judged (CLAUDE.md section 0): **seen** from a rider's eye 60+ m out as a silhouette (a *far-read device*: a gallows,
a rick, smoke, a flag, a burned hull); **rewarding** at 12 m (the details); **fits** the ground (dry, level, off the carriageway,
nothing floating); **not repeated** (ten different scenes); **on the road** (every 300-520 m along its branch).

## The ten spots

Distances are road metres from Sargot's gate. The data is `tools/world/hero_spots_sargot.tsv` (map metres, as the tour lists).

| id | scene | at | the moment | far-read device | near reward | hook |
|---|---|---|---|---|---|---|
| W1 | gallows | 85 | You leave Sargot under the town's law: an empty gallows, the boundary stone, a dead tree, a carter's wain | the gallows (7 m) | stone, wain, barrels | crime and justice (R-109); S5's gallows + boundary stone, made by hand |
| W2 | broken cart | 427 | A cart that did not make it; it was fired and is still smoking; wheel in the ditch, spilled barrels | thin smoke (`burned_smoke_b`) | wheel, barrels, sacks | the ambush lure's kind of place (R-59); loot |
| W3 | haywain | 772 | A haywain at a field gate, the rick beside it, a bench and basket: the harvesters' bread | the rick (8 m) | wain, rick, bench | people with routines (harvest; seasons) |
| W4 | well | 1161 | The village's well and trough at its edge: buckets, a bench, the day's talk | the well (4 m) with the village behind | buckets, trough, bench | people stand here in week 5 (R-119 routines); drink at the well (R-117/118) |
| N1 | shrine | 409 | A wayside shrine where a lane crosses the road: the herm on its cairn, offerings, a pilgrims' bench | a pennant on a pole (`bd_flag_1`, 7.6 m) | herm, cairn, pots, bench | faith and dissent (R-62); S5's crossroads shrine, made by hand |
| N2 | plough | 746 | A plough standing in the furrow, a dropped sack, the wain: who left, and why? | low (a story you find, not see) | plough, sacks, straw | levy, raid, hunger (R-91); the first spot to cut |
| N3 | pilgrims' fire | 1133 | A fire at a crossroads: log seats, a tent; at dusk the one light on the hill | flame and smoke (`burning_campfire`) | hearth ring, logs, tent | light and air (night); people in week 5 |
| E1 | charcoal burner | 418 | A clamp smoking at the wood's edge: hut, wood heaps, stone ring | smoke (`burned_smoke_a`) | hut, heaps, axe, barrels | work sites (the towns lane's workers) |
| E2 | shepherd's fold | 924 | A fold on the open hill: hut, trough, hurdles; the first sheep and the first place to rest | the hut (6 m) and the hurdle line | trough, sacks, bucket | herding routine (week 5) |
| E3 | burned farm | 1264 | A farm the war passed over this week: the burned house still smoking, rubble, a cart no one came back for: the village you passed on Tuesday | the burned hull (11 m) and its smoke | rubble, charred timber, the cart | war moving through farmland (R-91, R-30 raids) |

Branches: **W** (west road, gate to the village V1_1's gate, four spots, 85-1161 m), **N** (north road, three, 409-1133), **E** (east road,
three, 418-1264). Neighbours along a branch are 300-520 m apart (the vision says 300-500; 506 is the longest).

The scenes use native pieces only (`tools/world/hero_spots.py` `KITS`, 87 pieces in all). Every prefab is checked against the game's own
list (`hero_spots_check.py --prefabs`: all exist). Three pieces are particle emitters (`burning_campfire` at N3, E1 and E3): the only things in
the scenes that cost the renderer anything. (The table's far-read column below is the first design; the second tour's changes are under it.)

## How it is built

- **Data:** `tools/world/hero_spots_sargot.tsv`: id, kind, anchor x y (map metres), facing, road edge (of `native_road_graph_<scene>.tsv`), side, branch,
  metres along the branch, mirror flag, the moment in a sentence. The anchor is 5-7 m off the road's centre line, the kit runs away from the road.
- **Kits:** `hero_spots.py` `KITS`: (prefab, dx, dy, yaw) in the spot's frame. `SIZES` carry each prefab's footprint and height (from the engine's own
  box table; the gallows from its prefab: a platform about 10.5 x 4 m, a beam at 5.4 m, plus an editor-only marker figure that the harvested box
  wrongly counted, which had made it 17 m wide).
- **Bake:** `build_native_scene.py --hero-spots FILE` (**off by default**; needs `--countryside`): `hero_spots.xml()` puts each piece on the final ground
  at its own height, in the countryside's 512 m cells (they stream as its units), leaves out unknown prefabs, wet pieces and anything outside the
  window. It prints the count. Rows outside the window are skipped, so the same file serves a full-world build (scene = map).
- **Checks** (`hero_spots.check_all`; `test_hero_spots.py` for the rules, `hero_spots_check.py <module> <scene> --landuse <run> --prefabs` for the data
  on a built world): the anchor 4-60 m from its road and facing it; no piece within 3.5 m of a carriageway; dry; under 9 degrees under a big piece
  (12 for a small one); no more than 2 m of relief across a piece 6 m or longer (it would float or sink); the footprints of one scene do not overlap;
  not on a settlement's own ground; spacing; no two spots within 150 m; every prefab in the game.
- **Look at it first:** `hero_spots_sheet.py` (plan sheet: land use, roads, S5's features, the spots with their footprints) and `hero_spots_view.py`
  (the **massing preview**: every piece as a block of its real footprint and height on the real ground and the road, from the rider's eye 60 m out, from
  12 m, and from above; it also writes the game tour list). It is not a render: no meshes, trees or light. It shows scale, silhouette and fit.

## Hand-offs

- **S5 (R-122, local_6871578b):** the land-growth sim's shrines, gallows and boundary stones should skip any feature within 70 m of a hero anchor (the hero
  spot *is* the shrine / gallows there). The hero spots sit on the **native road graph** (T1-T3), which land growth does not change, so a new sim round
  does not move them; rerun `hero_spots_check.py` after a round (it also tells you if a lane or field now crosses a spot).
- **faster-builds-2 (local_8a4dad36):** add `--hero-spots tools/world/hero_spots_sargot.tsv` to the next rm89 window build's command; the build prints
  `hero spots: N props` (expect 88 less any left out). Then one tour: `hero_tour_pairs.tsv` (generated by `hero_spots_view.py --tour`, rows `hero@w`, map
  metres), 10 `_ride` shots first, then the 10 `_near`.
- **Week 5 (people):** the anchors for people are in the data: W4 well, W3 haywain, N2 plough, N3 fire, E1 charcoal, E2 fold (standing points
  from the kits; not authored yet).
- **Week 6 (sound):** the hooks: gallows (wind, a creak), N3 and E1 (fire, crackle), W4 (well), E2 (sheep, bells).

## The first tour (run 20261122_013426, faster-builds-2; shots in the shared notes folder, `hero_spots/tour_20261122_013426/`)

What it proved: the build bakes all 88 pieces (no wet, unknown or outside drops); every piece stands upright on the ground and off the carriageway; no
errors; worst dwell frame 23 ms, none over 100 ms (four on the first spot's arrival, the load). The far-read devices work: the gallows and the pennant read from
the ride shots, the camp's smoke rises over the trees. Prop yaw looks right where it can be judged (the gallows faces the road, the wain, barrels and stone
beside it).

What it showed, and what we do:
1. **The crops swallow the small scenes** (the main defect). R-122's wheat is waist high at a rider's eye: the plough (N2) is a cart in wheat, the well (W4) and the
   cairn and bench of the shrine (N1) stand in it, and trees hide E2 and E3 from the road. A hero spot needs a yard. **Fix:** `hero_spots.yards()` gives two discs a
   spot (the kit, and the strip between it and the road; `hero_spots_check.py --yards FILE` writes them, shared notes `hero_spots/hero_spots_yards.tsv`) for S5's
   painter to clear to short grass (no strips, no trees): the same classes it already paints without trees. Until then the spots read at half strength.
2. **E3 does not read as burned**: `pict_houses_m_burned` shows a stone house with its thatch whole; only the embers (`burned_wood`) and the smoke say fire, and
   the smoke is hidden by trees from the ride shot. The rubble heap (`european_castle_wall_a_damaged_heap_a`) reads as a boulder. Next: judge it from a clear yard; if it
   still does not read, swap the house for the `burned_*` set and rubble, or make the scene the old stone shell (what the sheet shows: a farm that fell long ago).
3. **N1's herm is a brick arch** (`empire_statue_bust_place_a`): with the pennant it reads as a shrine niche. Keep.
4. **W1_near** put the camera against the carved stone (`battania_stone_a`, a Celtic-carved stone, 3.4 m): the stone is good (a boundary stone that looks
   carved); the near camera is now 16 m out instead of 12.
5. **W4's black band** behind the fence and well: not a hero-spot piece; it is the village's croft ring ground or ground not yet streamed (every shot says "not ready after
   120 s"). To recheck after the yard.
6. **E1 reads dark**: cloud shadow; the hut and the wood heaps read; the clamp's smoke is not seen from the ride camera.

## The second tour (run 20261122_025708, rm89c3 with S5's yards and verges; shots `hero_spots/tour_20261122_025708/`)

What it proved: the 88 props bake and stand; the yards worked (grass round the plough, the well, the cairn, the haywain; the pine through E3's roof is gone); no errors.
What it showed, and what changed (kit data only, 87 pieces now; the yard discs moved under 1 m, so S5 needs no new round):
1. **Smoke:** `burned_smoke_a` (E1) and `burned_smoke_b` (W2, E3) never showed in any shot (`burned_smoke_b` is a level-3-only prefab; `_a` is too faint against the sky),
   while the camp's `burning_campfire` smoke read from 70 m. E1's clamp and E3's hull now use `burning_campfire` (the E1 one at the hearth ring); W2's smoke is cut (the cart
   reads without it). Three emitters in all (N3, E1, E3). To judge next: E3's smoke over the bank, and all three at 21:00 (the flame's light).
2. **E3 burned look:** the house is a stone shell with a hole in its thatch (it does read ruined near); the glowing `burned_wood` bits read as stray embers and the
   `european_castle_wall_a_damaged_heap_a` as a pink gravel pile: both removed; a dead beech, spilled sacks, a basket and the barrels say "raided". **From the ride the
   house is hidden by the road bank** (ground 2 m high 20-40 m ahead on the kit's side; the massing preview shows the same): the first thing the rider sees is the smoke
   over the rise, then the roof, then the ruin at 30 m. An offline search along the road (terrain line of sight, ride + near cameras) found placements that show the whole
   house from 60 m (`at` 1314 on the right; `at` 1424 on the left, in the hollow) but none passes the slope rules for the house without kit changes: **E3 stays**; if the smoke
   does not carry in the next tour, the move is `at` 1424 left (a hollow below the road: the farm seen from above).
3. **N1:** the Empire herm read as a brick arch; the carved Battanian slab (`battania_stone_a`, from W1: a knotwork stone 3.4 m) reads as a high cross, so it is the focal
   piece now (a native piece; no decision needed). The wayside cross (`cwe_wayside_cross_vlandia`) stays the user's call.
4. **W1_near** framed the carved stone half out of the picture: the camera margin round a piece 1.5 m or higher is 10 m now (was 6), so the near camera steps further out.
5. **Not hero-spot defects, logged in `look_qa/DEFECTS.md`:** D033 (a flat black ground band on the far hills at W2, W3, W4, with a stilt hut standing on it) and D034 (Sargot's own
   ground at W1 is a bare dark lawn: nothing grows round the gallows).
6. **Read as shipped-quality:** E2 (the fold: hut, hurdles, trough, firewood, the wheat behind), W4 (the thatched well with its bench and barrel), W3 (the wain and the rick-shed
   across the grass), N2 (the plough and wain in a clear yard). W1 reads at once (the gallows with its barrels). E1 is dark in the morning (the hill's shadow, the baked light grid
   is loaded): look at it in the afternoon.

## The third tour (run 20261122_113804, rm89d1 = this kit; 12:00 only, a 15-shot list; shots in the relay's notes `rm89/rm89d1/shots/`)

Proved: no embers or pink heap at E3; N1's carved slab shows its knotwork face to the road, with the pennant and basket: it reads as a wayside shrine at once; W1_near is clear of
the stone and the whole gallows, barrels and slab are in the picture; N3's fire and smoke read from the ride through the trees. Prop facing is right wherever it can be judged
(gallows, wain, slab). Still unjudged: E1's smoke, the 21:00 fires, E3 from the ride, E3's smoke (E3_near looked 9 m in and had the house and its smoke off the right edge).
**Change:** the tour cameras look at the kit's main piece (its first: house, gallows, hearth) instead of a fixed 9 m behind the anchor (`hero_spots_view.cameras`; only yaws
move, the tour list is regenerated). Known and not ours: D033 (black band, the stilt hut at W3_near), D034 (W1's bare lawn).

## Cost, risk, cut

- **Time:** design, data, checks, tests and previews took one session; the remaining cost is one window build (the rm89 window, the build lane's slot)
  and one tour of 20 shots (about the 7-shot round-4 tour's cost, three times), then fixes to the data: no new code.
- **Frames:** nothing runs per tick. 87 static entities, three particle emitters (N3, E1, E3: flame, smoke and a light each); the tour reads frames at the spots (the
  three fires are what to watch). Memory: a few hundred KB of entities; the emitters' textures are native.
- **Risks, said out loud:**
  1. **Prop yaw:** a prefab's "front" is unknown without the game (the gallows' long side, a hut's door, a wain's head). The first tour shows which
     point the wrong way; it is a one-number fix in `KITS` per piece.
  2. **Sizes** come from the engine's box table (measured on placed instances, so +-20 %) and one prefab file; large pieces get a 2 m relief rule, not a
     mesh check.
  3. **Small scenes read as clutter** from a rider at a gallop (W4 well, N2 plough, W2 cart without its smoke). They are the first to cut or to merge.
  4. **The look is unproven:** the massing preview cannot show whether the burned house, the herm or the gallows look right (colour, culture: the burned
     house is a Battanian one by name, the herm an Empire one). Judged in the tour, by eye, against the KCD2 references.
  5. **Native only:** a real wooden cross would make N1 read as a shrine at once; native has none. Our shipped `cwe_wayside_cross_vlandia` (a runtime asset,
     custom_assets rows) can replace the herm: the user's call (the relay's brief said native only).
- **Cut list** (in this order, if the tour or the frames say so): N2 plough, W4 well, E2 fold, W2's smoke, the four emitters (flame and smoke are one
  line of data each).
- **Left out on purpose:** a ford (no river on these roads in the slice), people at the spots (week 5), sound (week 6), more than ten.

## Done when

The build prints 88 (or fewer, with the reasons); the tour's shots show every scene upright, on the ground, on its road, with no piece in the carriageway;
the user's KCD2 side-by-side (week 6) does not flag one; no frame over 100 ms at a spot; then the file goes into the release's build command (the shipping
default for a world feature is the builder flag in the release recipe; there is no runtime switch to forget).

## Not checked

The scenes with a cleared yard; a frame pair (no off arm: the tour's dwell frames only); the smoke at dusk; the navmesh at the spots (the pieces are not navmesh obstacles, as the countryside's; the kits stay 4 m or more off the carriageway), a night view of N3.
