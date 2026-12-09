# World inspector rules (R-132, M1)

The checks the world inspector runs on a built world (`tools/world/inspector/rules.py`). Plan: shared notes
`roadmap/WORLD_PREVIEW_PLAN.md`, section 8. Each threshold here is a constant at the top of `rules.py`. Change it in both places.

Every rule returns its findings and its coverage: eligible, judged, exempt (a named class, with a note) and could not judge.
C6 fails any rule that could not judge something. A **finding** is listed; a **fail** blocks.

Run: `python -I wi.py rules <module> <world> [--only S1,W1] [--ground fine|coarse|both]`. It writes `findings.tsv` (id, rule,
severity, object, place, what). Tests: `python -I test_rules.py` (synthetic world, known answers) and `python -I test_tracer.py`.

## The inputs (C2, C3, C7)

| Rule | What it checks | Fail |
|---|---|---|
| C2 | Every entity name in the packs and `scene.xscene` resolves to a shape, a marker, a group, or a hidden or skipped entry in the ledger. Every meta mesh is in the game's packs. | Any unresolved name; any meta mesh the packs do not hold. |
| C7 | The world's inputs are there: scene.xscene, the stream packs, the fine terrain meta, the water field, the ribbons, the scene map and the wall levels. The fine terrain origin is the window corner. Every fine node with land under it has a file. | A missing input; a wrong origin. Missing fine nodes over land and instances past the window (more than 50 m outside) are findings. |
| C3 | Every prefab root a settlement pack places (mesh, marker or group) matches a peace-variant row (`c`, `cs`) of `native_props` with the same prefab and owner, within 5 cm (the plan asks 1 cm; M2), and the other way round. | Finding per settlement and direction. Decal roots (road_part) are exempt: `native_props` lists props, not decals. Tile packs and `scene.xscene` are not in the table. |

## Pieces on the ground (S1, S2, W8)

Judged: whole native buildings (names in `BUILDING` and not in `NOT_BUILDING`) and every piece the builder placed in
`scene.xscene` except far shells, inside the window. Each runs on both grounds (fine 1.59 m and coarse 12.72 m; `S1c`, `S2c`).

| Rule | Measure | Finding | Fail |
|---|---|---|---|
| S1 floating | Each piece's base ring is probed: the vertices within 0.5 m of the mesh's own lowest level (a piece of ours lying on its side, its up axis over 45 degrees from the world's: its lowest points in the world; native pieces keep their model's, as their scenes' baselines measure; coordinator 11-30, a bd_barrel_heap_b), measured along its up axis. That covers wall bottoms, foundation skirts, stilt feet and tent hems, one point per 0.25 m cell, at most 300. Most buildings have no floor, so a probe from below inside the walls would hit the roof; that is why S1 does not use a footprint grid. Each point is measured against the highest of three surfaces under it: the ground, the sea drawn over lower ground, and any other piece's surface up to the point. That last one is a platform, floor or wall top, found by a probe from 60 m below that goes up through every piece. | More than 25 % of the base is over 0.3 m above what is under it. Native pieces and ours alike. | As for a finding, with the base's 75th-percentile gap over 1 m. In M2 a native piece is also judged against its own scene. |
| S1 a prop's own pieces | `rules.py` s1 / underside (coordinator 11-30: a WildernessLife bd_barrel_heap_b at ob_motte_village_V6_3, its top barrel in the groove of the two under it, '0% of the base on a piece'). A piece that is one child of a prefab (its key up to the last '/' shared with the others) rests on that prefab's other pieces where their surface is within 1 m under its base. | Held (explained, not a finding) when its base on the ground or a piece plus its base over its own prop's pieces is at least 75 %, and those pieces are seated and held themselves; a lifted heap still fails. vc12: no new rows, one native pict_houses_m (town_B1, 26 %) explained. | None. |
| S2 buried | The share of the mesh's vertices more than 5 cm under the ground; a piece of ours whose deepest quarter is under 0.1 m in is set into the ground, not buried (D137 E2). Land-growth rubble (stone_pile_*, the castle stone heaps) bedded as designed (its origin LIE_SINK x scale under its footprint's mean ground, within 0.05 m) passes the share line; deeper it is found (D137 C). By depth too (R-132, 11-29): S1's base ring, its median point and its deepest quarter (25th-percentile gap), against the piece's own scene where a native baseline matches (`gap_p25` in the baseline tables). Every point a person or a horse is put at or walks to (`USE_POINT`: doors, `sp_*`, `use_*`, `*_use_point`, sitting spots, animation points, archer and ram points): its height against the ground. | Ours: over 50 % of the mesh, or (not a building) its base median over 1 m under. Native: over 75 %. A door, spawn or use point more than 0.3 m under. | A whole building whose base median is over 0.5 m, or its deepest quarter over 1 m, deeper than as authored, whatever the share (EW4_2's house and tent, 11 m in on the uphill side, passed the share line). A door, spawn or use point more than 1 m under. |
| W8 in water | The lowest point against the water drawn there: the sea where the ground is under it, or the water field's level. With `water_dry_draw` and `shader_hooks_shared` on in the batch's settings (`wi --settings`), no sea over the field's DRY cells (D140: the dry draw shows none there); the plan's own field where it wrote one. | Over 0.2 m under. | Over 1 m under. Water kinds (`WATER_KIND`: boats, docks, piers, bridges, mills, fishing huts) are exempt. |

## Raised ground (S3)

For each spot in the raised-ground census (`float_native_ground_<world>.tsv`): a disc of radius 9 + lift / tan 32 deg + 8 m
around the piece. Cells steeper than 45 deg that have no rock, cliff, crag, boulder or stone piece within 3 m are a finding.
Any cell over 60 deg makes it a fail. A census row with no matching instance cannot be judged.

## Rivers (W1, W2)

Read from `water_ribbons_<world>.tsv` (the five heights per section).

| Rule | Finding | Fail |
|---|---|---|
| W1 creased or tilted section | The five heights spread over 5 cm. | Over 0.5 m. A fall's head and foot are exempt and go to W2, with a note when their spread is over 0.5 m. |
| W2 steps | A fall flag on a drop under 1 m. | The level rises over 2 cm downstream, or drops over 0.5 m with no fall flag. |

## The seeded smoke test

`python -I wi.py seed <module> <world> [--n 200] [--seed 7]`. It picks n clean judged pieces and moves each one by a
seeded 0.25 to 5 m up or down. S1 must catch every lift of 1 m or more; that is the gate. S2's catches of the sinks are
reported but do not gate in M1, because S2 counts a piece only once over half of it (75 % for a native one) is under.
Both are reported per size band.

# M2 (R-132, medieval-research from 28 Nov)

The name lists every rule uses are rows of `tools/world/inspector/kinds.tsv`: whole buildings, building parts, water kinds, skip
and marker names, S4's ground cover, R2's props, S6's map-edge pieces. A rule's exemptions print per row (C6). Other tables:
S5's habitats are `habitat.tsv`, C1's claims `claims.tsv`, the known-red list `known_red.tsv`. Tests: `test_m2.py` and
`test_contract.py` (synthetic, known answers).

## The contract (C1)

| Rule | What it checks | Fail |
|---|---|---|
| C1 | Every file a build writes for the world (root entries named for it, its scene folder, stream, flora, interior and siege packs, its fine ground, the chunk scenes in SceneObj) matches a row of `claims.tsv`: **read** (an inspector part reads and judges it; the named `module.function` must exist), **copy** (a piece the game unpacks at run time; a pack must hold that piece), **later** (the player sees what it places; judged from the milestone named), **invisible** (why). | A file no row claims; a read claim whose reader does not exist; a copy no pack holds. `later` rows are findings. |

## The siege layer (C3s, S1s, S2s, W8s)

- **Source:** what a besieged settlement adds is read from the packs the game loads (`SiegeLayers/<world>/<id>.pack`,
  `SiegeLayer.LayerDir`). It is its own layer: src `siege:<id>`, siege-mode levels. The peace world's rules do not judge it.
- **S1s, S2s, W8s:** S1, S2 and W8 on its pieces alone, on the fine ground. The support scene holds the peace pieces and the
  layer itself, so a plank wall on a wall walk is held.
- **Replaced roots:** the manifest's `replace` rows name peace roots hidden while the layer is in. They stay in the support
  scene, because they are the peace form of the same piece.
- **C3s:** the packs' prop roots against `native_props`' variant `s` rows, within 5 cm.

## S1's support chain and base band

- **Base band:** the base ring is the vertices within 0.5 m of the mesh's lowest level, or a fifth of its height when that is
  less. (With 0.5 m, a 0.6 m sack's upper vertices read as gaps: vc11's first S1s listed seated sacks.)
- **Support chain:** each base point records the piece it rests on. Every such support is measured too, three levels down. A
  piece is held when at least 75 % of its base rests on the ground, the water, or held pieces (an unmeasured support counts as
  held). Held is found from the ground up, so two pieces holding only each other are not held.
  - A seated piece that is not held is a finding: "seated on a piece that is not held". It is a fail when that support floats
    over 1 m (75th percentile).
  - A floating support under a judged piece is listed once: "a support that floats".
- **Sunk feet:** a support surface up to 0.5 m over a base point holds it (`S1_EMBED`): a house's skirt sunk into its platform or
  step. Without it, 6 of 8 sampled vc11 S1 findings were houses seated on native pieces.
- **Bridges** (kinds `water_kind` row `bridge`) are exempt from S1: a span hangs over its river or gorge by design. W12 judges them.

## The native baseline (S1)

- **Build:** `baseline.py build <module> <world>`, in a slot, once per game version. It measures every whole building of each
  settlement's own TaleWorlds scene (51 for vc11) on that scene's own terrain, at the settlement's wall level. Output:
  `cwe_inspect\baseline\<scene>__<level>.tsv`.
- **Matching:** in the world, a native building is matched to its row through its pack's root frame (by name, within 10 cm in
  plan).
- **Verdict:** a building that floats as authored (its own scene's share over 25 %) and is not worse by 0.3 m (75th
  percentile) is explained ("as authored"), not a finding. Worse by over 1 m is a fail.
- **Off switch:** `rules --no-baseline`.
- **The siege baseline:** `baseline.py build <module> <world> --siege` measures each siege layer's native scene in siege mode,
  every piece (`<scene>__<level>__siege.tsv`). S1s explains a siege piece the same way.
- **Ground check:** each build compares the native terrain, carried into the world by the pack's root frame, with the world's fine
  ground inside the settlement. On vc11, 49 of 51 scenes agree within 0.2 m (90th percentile). The exceptions are
  castle_village_EW5_1 and castle_village_B2_1 (raid-variant scenes), at 1.4 m median.

## Placed things (S4-S8)

| Rule | Measure | Finding | Fail |
|---|---|---|---|
| S4 clipping | A whole building and a piece of a different owner: the other piece's vertices inside the building's box (its own frame, shrunk 0.1 m). In a plan whose flora is the last build's, the trees inside the plan's lg_flora_footprints (+1 m) are taken off first, as the build clears them (D137 A; also for R2 and W8t). Ground cover (kinds `s4_skip`), natural pieces against each other and the far stand-ins are not judged. Placed trees whose trunk (2-6 m up) is inside a whole building's box. | Over 10 % of the smaller one inside, or over 0.5 m deep; a tree through a building. | None (boxes are a coarse stand-in: false alarms are counted). |
| S5 habitat | Per `habitat.tsv` row: slope_min / slope_max (the ground's mean slope over a 6 m disc), water_max (water within that many metres), dry (its foot over water). Pieces in a settlement's disc are its own (not judged) unless the row says `all`. | One per (habitat, owner) with the count. | None. |
| S6 scale | Natural pieces (kinds `natural`) are not judged. Ours scaled outside 0.5-2 times the same mesh's median scale among native pieces (1 where none); stretched over 1.5 on one axis; any piece over 300 m; any `mountain_border` piece. | Scale, stretch. | Over 300 m; mountain_border. |
| S7 doubles | The same mesh within 5 cm and 1 degree (not the same entity's meshes). Two native pieces of one settlement are as authored (explained). | Each pair with one of ours. | None. |
| S7b bridges | `native_bridges`: more than 2 bridges whose spans come within 150 m of each other; two decks within 5 m in plan at heights within 3 m that run along or through each other over 5 m (two meeting end to end do not). | | A tangle (one per cluster); deck through deck. |
| S8 lone props | Ours (not natural pieces) over 80 m from every place, wayside site, road or path, bridge end, settlement edge and field, vine plot or garden (`land_work`, its radius). In a plan pass, each of these tables is the plan's where the plan wrote one (D139: a plan's new beacon sites were read from the last build, so the pyres on them read lone). | Each entity. | None. |
| S9 wall foot on the drawn ground | `walls.py` (R-132, D129 11-30: town_V7's lower wall, vc11 run 20261128_191715 and vc12 run 20261130_065020, hill humps across an exposed foundation). Each native wall, tower, gatehouse or palisade piece (not a far-shell copy, not décor `bd_*`, not garden, arena or bazaar walls): points on its outer face (the outer quarter of its mesh from the settlement's centre) 1 m out, the coarse ground the engine draws there (the shot's rays matched it to 0.1 m) against the settlement's own scene terrain carried through the pack's root frame. S2 never judged walls (kinds.tsv: not whole buildings), and the fine heights carry the native ground exactly. | The worst fifth of the face over 1.5 m under its own ground: the foundation shows (finding; over 3 m fail); over 1.5 m above: buried (finding; over 3 m fail). | None. |
| S9f wall foot on the fine ground | `walls.py`, `wi rules --only S9f` (S5 11-30, D130 route A: the shipping profile has terrain_ring=1, which draws the nodes near the player at the fine heights; test runs on the Hybrid module drew the coarse, terrain_ring=0 since 10-31). S9 with the fine heights in place of the coarse: for shots and builds that draw the settlement nodes fine. Not in the default run. vc12: 250 findings (184 fail) against S9's 1,137 (435); town_V7 none, town_B1 10, castle_B1 10. | As S9. | None. |

## Water (W3-W7, W10-W12)

| Rule | Measure | Finding | Fail |
|---|---|---|---|
| W3 | Neighbouring sections of a reach: the inner bank edge against the centre spacing; the banks crossing; the water slope. | Inner edge under 30 % (pinched); slope over 15 % with no fall (a streaked rapid). | The banks cross (a bow tie). |
| W4 | Both bank points of every section: the ground against the water's edge height. | The ground over 2 m above it at over 60 deg (a bare wall). | The ground over 0.3 m under it (the sheet hangs over the bank). |
| W5 | The sea's shoreline on the fine ground, per 1 km tile: straight lattice-aligned runs. | A tile with any run over 25 m (the longest named); the share in such runs is noted. | None until the native bar. |
| W6 | Each flat water plane: its cells and its rim every 2 m. | Over 10 % of its rim over ground lower than its level by 0.3 m (its straight edge shows). | Over half of its rim; or wholly under its banks (the ground over its level on 99 %). |
| W7 | Ground under the sea not joined to the open sea (the window's edge or over 25 km2): the game draws the sea there. A settlement's own disc under the sea (ports not judged). | An inland sea over 200 m2; a settlement over 5 % under. | None. |
| W10 | Each section's 5 drawn heights against the water field across from bank to bank; each plane's level at its centre. | Off by over 2 cm; drawn where the field has no water. | None. |
| W11 | Each sea port (the oddity gate's B9 code on the coarse ground): its berths join the open sea at the sea's level and through water 2 m deep. Each reach ends at the sea, in a lake (a plane at its level within 60 m) or at the window's edge (window-only), or joins another reach (a section within 40 m at its level, 1 m). | A reach that ends nowhere. | A port cut off, or with no way out at a ship's depth. |
| W12 | `native_bridges`: water under the middle third, the deck's clearance, the span, the deck against the ground at each end. | Over dry ground; clearance under 1 m; a ramp over 20 deg over 10 m. | A span over 200 m. |

## Roads (R1, R2)

The road graph's edges (map metres, taken to scene metres by the window's corner) and the land growth's paths are judged inside
the window and outside settlements (a road in a settlement's disc is a street).

| Rule | Measure | Finding | Fail |
|---|---|---|---|
| R1 | Each edge every 5 m: its ends against its nodes; water under it (the sea, or the field over the ground by 0.3 m) more than 15 m from a bridge's span; the slope over 10 m. In a plan pass, R1 and R2 read the plan's road graph, nodes, land paths, settlements and water field where the plan wrote them (D149: they read the last build's, so vc14's g156 'new' water fail was vc13's own, re-keyed, and its 73 % slope the old route over V6_3's raised land). | An end over 10 m from its node (a gap); a slope over the kind's bar: road 25 %, track and lane 30 %, path and footpath 45 %. | A stretch through water with no bridge. |
| R2 | Whole buildings, placed trees and our props (kinds `r2_kind`) within the road's half width (road_paved 3 m, road 2.5, track 1.75, path 1). | Trees and props, per road and kind with the count. | A building on a road. |

## Paint, cover and materials (M6: R3, W9r, P1-P5; paint.py)

They read what the engine reads: the world's `terrain.bin` weights (the texture coverage of a slot is its WGHT weight under every
textured slot above it; the flora side masks are flora, not paint), the palettes (`terrain_palettes_<scene>.txt`: per node, a scene
layer or an extra in each slot), the module's `terrain_materials.xml` (or `--materials`, an as-built copy), the road ruts table and
the kit's markers. Colours follow the shader (`get_terrain_material_col`): the diffuse's mean linearised, the big-detail map lerped in
by its mode and weight, the albedo factor added (mode 1) or multiplied (mode 2); a class proven bad in `material_classes.tsv`
(the splatting branch) is drawn black. Means are the 32 px mip's (cached in `cwe_inspect\m6`). Summer only. All values are starting
values.

| Rule | Measure | Finding | Fail |
|---|---|---|---|
| R3 | Each road graph edge and land path every 2 m on its centre, outside a settlement's reach + 20 m (its own ground; exempt). | Under 90 % of the samples at road coverage 0.6 or more, or grass-bearing layers over 0.5 on over 10 % of them. | Under 50 % reading. |
| R4 | Bushes and tall clumps on a way (the relay 11-29: referee run 3's track stop). A land-growth graph connector (its graph row's fifth column `land_growth`) with a laid lg_ way within 15 m of an end is judged as that way, not on its straight line (D067, vc14). Each road graph edge and land path every 1 m along and across its carriageway (its half width by kind; a track's middle 80 %, a path's 60 %), outside a settlement's reach + 20 m: the density of bushes and tall clumps the layers draw there (each layer's big and far flora, shrubs, times its visible weight), and the placed undergrowth of those sorts (shrubs, brushwood, saplings, reeds, the big grass clump) on it. | Density over 1 on over 5 % of the samples, or a placed bush on it. | Density over 1 on over 25 %. vc11: 342 of 905 ways, short grass's shrubs where the road paint is thin (D067). |
| W9r | The tree layers' visible weight across each carriageway (its half width + half a 6.36 m texel + a 3 m crown) and within 8 m of each gate. | Tree weight over 0.5 at any sample: per edge or gate. | Over 200 tree texels in lanes over the world. |
| P1 | Every slot drawn (scene layers and extras, by the texels it covers), the ruts table, the packs' decal markers: textures in the packages; the (shader, flags) class against `material_classes.tsv`. | A class no row names ("look unverified"), or a class proven to draw nothing (`absent`). | A texture in no package; a class proven bad. |
| P2 | Lawns: 51 m cells (32 a node) of judged land (dry, off roads at coverage 0.3, out of settlement cores, under 35 degrees, not in a slot whose layer or diffuse names bare ground) with small flora under 5 on 80 % of the cell, joined. Banks: texels of 20-50 degrees within 12 m of water drawn (the coarse ground under the sea, or a river section) with no small flora and tree weight under 0.3. | A lawn over 0.5 ha (named by the settlement within its reach + 60 m); a bare bank over 0.2 ha. | - |
| P3 | The ground's colour at 0.8 of a settlement's radius against 40 m past its reach, at 32 angles. | An sRGB distance over 0.10 at 60 % of the angles: a disc. | - |
| P4 | Each 51 m cell's luminance against the median of a ring of cells 4-8 cells (200-400 m) round it. | Under 0.45 or over 2.2 times, 4 cells or more joined; named by the slot that covers most of it. | - |
| P5 | The kit's particle markers per kind (`emitters.tsv`: torch, fire, smoke, mist, dust, water) per square km of the world. | Over the kind's bar; a kind no row names with over 20 emitters. | - |
| P6 | `decals.py` (R-132, D079 11-30): the decal materials the mod makes at run time (`decal_recipes.tsv`: road ruts, ground plates, party tracks; each a copy of `ground_plates_material` behind a switch), judged with the profile and the run's `--set` words. Its texture table's textures in a package; a texture over 5 % clear (alpha under 0.1) under a blend that ignores alpha (the base's Modulate); an alpha test asked of `deferred_decal.rsh`, which has no alpha_test flag; the recipe's class status. test_walls_decals.py fails a C# deferred-decal maker with no recipe row. | A missing texture; a clear area under Modulate (D079's black squares; fail when on); a `bad` class switched on (fail), or off with its switch=1 not on `tools/never_set.tsv` (finding); a dead alpha test or an unverified class (finding). | - |
| P8 | `roadkits.py` (R-154, R-132 lane, user 12-02: "You can create new road assets as well as use existing ones from the game - just keep it region appropriate"). The pieces the builder places from `tools/world/road_kits.tsv` (S5's per-region list): instances whose key or name carries `road_kit`, or our runtime pieces the table names. Each piece's road is the nearest road-graph segment (25 m; 120 m for a landmark, shrine or well); rank from the graph's `rank=` flag (R-154 --road-ranks); with none, rank and spacing are not judged (the tier is no rank: vc14 T2 is 56 km main road). | A piece of a rank its culture's rows do not list; a role placing under half its spacing (metres of road, junctions; alternates counted once); a new piece outside 0.6-1.6x the footprint or height of its native analogue; a kit piece no row names. | A piece on a road of another culture (no row of that culture or `all`); a (culture, role) asked on that culture's roads that places nothing (spot and `each` rows excepted). Not judged where no kit piece is in the world. `python -I road_kits.py check`: the table's own rules and every name against the game's prefabs and RuntimeAssets. |

**The class table** (`material_classes.tsv`, P1): `proven` (a game crop shows it right), `bad` (a proven fault: the splatting branch,
D033; the ruts' deferred mesh decals, D079), `absent` (proven to draw nothing: the packs' atlas decals). Any other class in use is
"look unverified". On vc11 that is every class with `use_transparency_of_ground_slope` or `use_transparency_of_diffuse_alpha` and the
mode-1 detail classes; a crop of each (one shot, near-ground, noon) moves it to `proven`.

## Findings: stable ids, the known-red list, run against run (findings.py)

- **Stable id:** a finding's rule, its object text with the world's name taken out, and its place snapped to 5 m, for example
  `S1:house_a (town_V1)@4385,4425`. The same fault in the next build has the same id; two at one place get `#1`.
- **Known red:** `known_red.tsv` rows (rule, regex on the id, owner, since, until, what it needs) mark findings known until their
  date. An expired row fails the run again.
- **Run against run:** `wi rules ... --base <earlier findings.tsv>` prints new, fixed, kept and known, and any new finding exits
  1. Without `--base`, any fail not known exits 1.

## Rules filed by the defect-log replay (R-132 M3; replay.tsv rows marked gap)

| Id | The fault | The rule to write | Rows |
|---|---|---|---|
| S1n | A native rock or prop floating (S1 judges whole buildings and our pieces only) | S1 on every native piece, against the native baseline (its own scene), so only what floats worse than authored is listed | D006, D014 |
| G1 | Ground seams | Height steps across fine-node edges and the edge of a settlement's own ground over 0.3 m, per 10 m of edge | D007, D023-D026, D030 |
| R2t | Trunks and props on a settlement's streets (R2 stops at the settlement's disc) | R2 on street faces (navmesh street faces or the alley table) inside settlements | D051 |

# M7 (R-132, things-todo-town from 28 Nov)

## Props made by game code (T1; spawners.py, spawned.py)

- **The contract:** every call site of `GameEntity.Instantiate` / `CreateEmpty` in `CalradiaWorldEngine/src` has a row in
  `spawners.tsv`, keyed by file, method and ordinal. There are 98 sites in 67 files. A site with no row fails, and so does a
  row with no site.
- **Classes:**
  - fixed: the place comes from the world's tables and constants. These run offline.
  - state: run-time state decides the place. The row names that state.
  - outside: not a ground piece (the pole star, a doorway's view plane).
  - world: data the kit already reads (terrain cells, packs, water, custom assets).
  - engine: no mesh of its own (navmesh holders, bodies, use points).
  - test: test code only.
- **Unported fixed rows:** a fixed row with no port is "could not judge", so C6 fails until it is ported. That makes the
  gap loud, never silent.
- **Ported spawners:**
  - WildernessLife.Props: a site's props, the inn yard, and the night torches on the golden-angle ring, at the drawn ground.
  - Signposts.Make: the road graph's junctions and gates; the branches come from Signposts.Walk's Dijkstra.
- **Run-time settings:** the shipping profile with `--set` overrides. A variant is a layer of its own, so a switch's off
  path can be replayed (D061: `wild_hitch_fence=0`).
- **Rules that judge them:** the props are src `spawn:<spawner>` and judged as ours by S1, S2, W8 and S5. A prop's child,
  such as a signpost's board, is kind `spawned_part` and is not judged on the ground, as with own models' moving parts.
- **S5 `town_max` (D061):** a town's street-end stone block (`horse_barrier`) must stand within 0 m of a settlement's disc.
  Tolls are exempt: they keep the barrier by design.

## Rooms and sky pockets (T2; m7.py)

- **Rooms:** a room in its building (interiors_in_buildings, then the extra file under interiors_extra_rows, as
  InBuildings.Load) is the world's interiors-pack pieces at the row's frame. Every vertex above the drawn ground (an even
  sample of up to 4,000) must have a piece of its own settlement straight over it, with a 0.05 m tolerance.
  - **Finding:** 3 vertices open to the sky.
  - **Fail:** over 5 % of them.
  - **Exempt:** an arena in its ring.
  - **Not judged:** a wall showing through a house wall under its eaves.
- **Pockets:** each catalog location with no room in its building and not shut (interiors_closed) is a pocket. It hangs
  400 + 200 k m over the settlement's centre, where k is its place in InteriorLoader.Order.
  - It is a finding when portal doors can show it, that is, when it has a door.
  - A doorless pocket is listed as explained.
