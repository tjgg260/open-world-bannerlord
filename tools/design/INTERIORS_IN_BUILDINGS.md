# Interiors inside their real buildings: feasibility (S5, 2026-11-04)

The user's rules, 2026-11-03:

> rather than change anything about the native town and settlement buildings, you should just tweak the interiors so they all fit inside

> If you have to redesign any interior scene to make it fit so be it

So the tavern, lord's hall and dungeon go inside the building whose door leads to them, with no "tardis effect". Native exteriors are
never changed or swapped; the interiors are scaled, re-laid or redesigned to fit.

**Status:** final. Every queried building mesh is dumped (453 + 277 meshes), and so are the 376 collision shapes of the door
buildings (meshdump physics, claude/s5-physics-dump, S1's runs of 2026-11-04). Each figure is tagged [M] measured, [E] estimated or
[I] inferred.

## Method
All offline and read-only, on build 65's cwe_naval_g2 (scripts int_fit_a / _rooms / _c / _door.py in S5's scratchpad).
- **The cases:** 323 rows of native_interiors_cwe_naval_g2.tsv (L rows): 57 taverns, 133 lord's halls and 133 dungeons. They use 34
  distinct interior scenes (each culture has a few, reused).
- **The room:** each interior's own navmesh (NavMeshPrefabs/cwe_in_<scene>.bin), giving its floor's smallest rotated rectangle, floor
  area, levels and z span, plus its exit door (the _barrier_passage_center marker) on that rectangle. The navmesh is the floor people
  use, so outside dressing doesn't count. [M]
- **The building:** the door's own native settlement scene. The door entity (_barrier_passage_tavern / _castle / _prison) and the
  building-like pieces within 40 m whose dumped mesh box (the entity's scale and z rotation) holds the door within 2.5 m, as one box in
  the door's frame. [M] where dumped.
- **Classes:**
  - (a) the room as is, its door on the building's door (4 turns x mirror), inside the box, with its height (navmesh z span + 4 m)
    under the box's top;
  - (b) the same at a uniform scale >= 0.9;
  - (c) redesigned: rebuilt from its native pieces inside the building, keeping its cast's spots;
  - (d) the building is too small for the cast even redesigned.
- **What a redesign must hold** [E], from each interior's spots (T / M rows), with their furniture and 1.6 x for the ways between:

  | room | its cast | floor needed |
  |---|---|---|
  | tavern | keeper and wench at the bar, musicians, the board-game table and its two chairs, about 4 drinkers, the ransom broker, a mercenary and a notable | ~112 m² |
  | hall | throne dais, 2 notables, a board-game table, ~27 guard spots | ~150 m² |
  | dungeon | ~25 prisoner spots in cells, 11 guards | ~150 m² |

  The building's floor area counts per storey, at 3.6 m a storey.

## Rooms [M]
| kind | footprint | floor | z span | scenes |
|---|---|---|---|---|
| tavern | 11-31 x 16-23 m | 184-446 m² | 5-8 m | 8 |
| lord's hall | 22-45 m a side | 577-1,598 m² | 5-26 m | 18 (3 wall levels per culture) |
| dungeon (stealth) | 50-210 m long | 1,400-3,400 m² | 7-25 m | 6 |

## Counts
| kind | (a) as is | (b) scale >= 0.9 | (c) redesigned | (d) can't |
|---|---|---|---|---|
| tavern (57) | 33 | 4 | 20 | 0 |
| lord's hall (133) | 30 | 9 | 85 + 9 at the keep's door (below) | 0 |
| dungeon (133) | 24 underground as is | - | 57 re-laid under the building | 52 by the stair rule (below) |

- **Taverns:** every tavern fits in its own building [M]. The median scale is 0.98. The 20 redesigns are mostly Empire's
  empire_house_c_tavern_a, in houses of 104-581 m² inside (it would need scale 1.1-2.1).
- **Halls:** most (c) are keeps whose box is large, but whose door is not on the native room's door wall: the hall is re-laid round
  the real door, not shrunk. Example: Sargot's keep has 1,830 m² inside, and the native l3 hall's door sits on another wall. The
  worst scales are Aserai's l3 hall (3.1-4.1) in small Aserai keeps, all redesignable at the programme's 150 m².
- **The 9 halls whose door isn't on a building:** the coordinator approved, 2026-11-04, moving the entry trigger to the keep's own
  door, its guard and access rule (InteriorAccess) with it. Where the keep has no door piece, it goes on the facade facing the old door
  (the palisade gate). None of the nine keeps has a door piece on its box's edge [M], so all take a facade:

  | settlement | keep | keep box | from the old door | the new door | fits |
  |---|---|---|---|---|---|
  | castle_B2-B8 (battania_castle_b) | battania_castle_keep_a_l2 | 40.8 x 37.2 x 39.3 m | 72.8 m | the -y facade, its middle at (737.9, 670.1, 141.8) | (c), 1,426 m² inside |
  | town_A5 (aserai_town_g) | aserai_castle_keep_a_l3 | 32.3 x 32.7 x 48.3 m | 54.6 m | the -x facade, its middle at (1310.0, 742.1, 210.7) | (c), 979 m² inside |
  | town_B5 (battania_town_c) | battania_keep_a | 231.9 x 128.1 x 98.4 m (suspect) | 100.2 m | the +y facade, its middle at (837.7, 1383.9, 74.7) | (a/b) by its box |

  Positions are in the settlement's scene. battania_keep_a's box is too big for a keep: [I] its mesh carries the hill or base under
  it. Check at the pilot stage.
- **Second storey:** every shell is at least 7.8 m high, so a gallery or upper floor is possible in all of them [E]. Those heights
  include the roof, so the real number is lower.

## Dungeons
- **They can't fit any keep:** 50-210 m long [M] against keeps of 20-45 m. They go underground, under the castle or town, behind their
  own closed walls and ceilings.
- **The shaft:** only it has to come up, through a terrain cut under the door's building, which hides it. A cut isn't a building
  change.
- **Terrain holes** [M, Shaders/Sources]: the terrain shaders (pbr_terrain*, adaptive_terrain*, terrain_*) have no hole, discard or
  clip path. So there is no native terrain hole; a pit lowered under a building's footprint is the way, the building's walls and floor
  hiding it.
- **Depths:** the pit is the dungeon's z span + 6 m of cover, p50 17.5 m [E]. 24 dungeons stay under the ground as they are, in one
  of 4 directions from their door with 6 m of ground over them everywhere [M, coarse heights]. 57 need re-laying compact under the
  building.
- **The 52 (d):** no building over the door, as at Sargot, where the prison door is in the castle's wall and gate. The passage door is
  a trigger, not a building piece, so moving it is no building change.
- **Approved by the coordinator, 2026-11-04: the dungeon's stair.**
  - Where the dungeon's native door stands on a building of its own, the stair goes behind that door.
  - Otherwise the stair goes inside the keep, the dungeon's real-world place. That turns most of the 52 into (a) / (c) under the keep.
  - Native's access semantics stay: the dungeon keeps its own guard and bribe rule (InteriorAccess's prison rule), separate from the
    hall's. Its guard stands at the stair head.
  - The stair is reached without passing the hall's door: from the keep's ground floor or a side door, never through a refused hall.

## The door and the walls
- **The door's collision** [M]: int_fit_door.py casts 9 rays (3 heights x 3 offsets) along each door's axis into its building's
  collision triangles (meshdump physics).

  | kind | open | partly | solid | no collision found |
  |---|---|---|---|---|
  | tavern | 7 | 2 | 43 | 5 |
  | lord's hall | 28 | 1 | 96 | 0 |
  | dungeon | 82 | 2 | 44 | 5 |

  - "Solid": the wall's collision stands 0.15 m (p50, at most 0.78 m) behind the door. The passage door is a door mesh on a closed
    wall.
  - The open taverns: town_ES6, S4, S7, N1, N2, N3, K5.
  - Many dungeon doors read open because nothing stands behind them: doors in walls, not on buildings.
- **Decision (the coordinator, 2026-11-04):**
  - **Solid doors: step through on use.** Using the door plays native's door sound and a short fade (about 0.3 s), and puts the
    player just inside, facing in; the reverse on the way out. Townsfolk door traffic uses the same step. Nothing of the building or
    its physics changes.
  - **The room's inner walls line the shell** (below).
  - **Open doors are walked through:** the 7 taverns, the 28 halls, and Sargot's dungeon door.
  - **On file, not taken:** a collision copy with a gap. The door mesh would still look closed as one walks through it, so it isn't
    better until the door mesh itself can open.
- **Single-sided walls** [I]: native exterior shells are drawn from outside only. Their walls are single-sided with no inside, so
  from inside one would see through them. So every room lines the building's walls with its own native interior wall pieces, as the
  classes above assume. Windows: exterior window meshes rarely sit where an interior's windows are, so a room's walls get blank pieces
  there, or windows placed to match the exterior's. Checked in-game at the pilot (a shot from inside).

## Pilot: Sargot (town_V1)
- **Tavern:** vlandia_tavern_interior_a, 22.1 x 15.9 m, 3 levels, inside european_city_house_c (scaled 1.142): 26.5 x 22 x 21 m,
  703 m² inside. **(a): fits as is at 0.73 of the house** [M]. Its door is turned onto the house's door (turn and mirror from
  int_fit_c.json). The house is tall enough for its upper floor.
- **Hall:** european_castle_keep_a_l3_interior, 41 x 45 m, 22 m span, inside european_castle_keep_b, 43.5 x 44.5 m and 65 m to the
  top, 1,830 m² inside. **(c): the native hall at 1.77 against its door wall**, so re-laid in the keep round the real door: the
  throne at the far wall, the guards along it, the board-game table and notables to the side, about 3 storeys of height.
- **Dungeon:** vlandia_dungeon_stealth, 117 x 62 m. Its native door is open in the collision [M] and stands in the castle wall with no
  building over it. It is entered by its own open door and a stair down behind it, the dungeon under the castle (the stair rule), a
  pit about 26 m deep [E]. Its own guard and bribe rule stay at the stair head.
- **Steps:**
  1. done: the collision shows the house's and the keep's doors solid (step through on use) and the dungeon's open;
  2. place the tavern as is in the house: the interior's pieces at the house's door frame, ground floor at the door's level;
  3. a game look: from the street, through the door, and from inside out (single-sided walls, windows, seams);
  4. the hall re-laid in the keep (its native pieces), the same look;
  5. the dungeon stair in the keep and the pit, once (1)-(4) pass.
  Each step behind a switch (interiors_in_buildings), off by default; the pocket interiors stay as the fallback.

## Arenas (WORLD_FINISH_LIST 10; S5, 2026-11-04)

The arena isn't an interior: in vanilla it is an open-air part of the town. The pocket arena (arena_vlandia_a loaded as a
sky pocket) shows a flat green floor (the pocket floor takes the scene's first terrain layer only, grass_a_d) and 586 white
figures in the stands: the scene's crowd_man_c / crowd_woman_c stand-ins, tagged "audience", which native's
SandBox.View MissionAudienceHandler replaces with dressed agents [I: from its names, IL not read]; the pocket runs no
such handler.

**Route (the coordinator, 2026-11-04): the town's own ring is the arena.** No pocket, nothing stitched, the native town unchanged.
- **Sargot [M]:** vlandia_town_e already has the arena, and the world already has it (native_props_cwe_naval_g2: town_V1's
  12 vlandia_arena_grandstand_b, 3 grandstand roofs, 2 main buildings, the tower, walls).
  - The 12 grandstands make a ring 25-31 m from its centre, each facing in. The centre is scene (1169.4, 1380.8), world
    (15868.7, 20580.3).
  - The arena door (_barrier_passage_arena, floor 89.43 m in the world) is in the ring's one wide gap (56°), 30 m out.
  - Within 22 m of the centre stand only the ring's own tower and one grandstand roof. The coarse world ground there
    is 85.5-90.3 m (p50 87.9), so it needs levelling.
- **arena_vlandia_a doesn't fit there [M]:** its oval is 28-44 m out (about 60 x 77 m inside), 1.2-1.5 x the ring. Stitching
  it in would mean taking out the town's own arena.
- **Work:**
  - (1) Builder: level the floor inside the ring to the door's floor and paint it from arena_vlandia_a's layers (sand,
    soil), as settlement ground.
  - (2) The practice and tournament spots (sp_player, the practice set, the spawns) re-laid from the arena scene onto the
    ring's floor, scaled to its size.
  - (3) A crowd of dressed agents, a subset, on the grandstands' seats. The seat height needs a meshdump of the
    grandstand pieces: vlandia_arena_grandstand_b has no dumped box yet.
  - (4) ArenaPractice and PocketTournament run in the ring instead of the pocket.

**Census [M]** (arena_census.py: per town's scene, the *arena* pieces within 90 m of its arena door; a ring means 6 or
more grandstand / stadium pieces round a centre with no gap over 180°). Towns with an arena door: 57 (ports have none).

| culture | own ring | not | notes |
|---|---|---|---|
| Sturgia | 7 | 0 | grandstand_b/c/d; ring r50 14.6-46.7 m |
| Aserai | 5 | 3 (A1, A2, A3) | arena_arabian_stadium_*, tower; A2/A3 have only arena walls |
| Vlandia | 5 (V1, V2, V5, V6, V9) | 3 (V3, V7, V8) | V3 5 grandstands with a 139° gap; V7 walls only |
| Khuzait | 3 (K2, K3, K4) | 3 (K1, K5, K6) | khuzait_arena_stadium_a with fences; K6 3 stands |
| Nord | 2 (N1, N2) | 2 (N3, N4) | sturgia / nord / khuzait pieces mixed |
| Empire | 0 | 19 | 13 have one empire_arena_a: a whole arena building, so the in-building case (the arena scene inside its shell), not a ring |
| Battania | 0 | 5 | battania_arena_outside / wall patches only: no stands |

22 of 57 towns have a ring like Sargot's; the ring's radius (p50 per town) runs 12.5-46.7 m, so the spots and crowd
are laid per ring, not copied. In 7 of the 22 (A6, A7, A8, N1, N2, S3, V2) the door isn't in the ring's widest gap (it leads through the main building
or another gap): the walk-in path is per town. The other 35 need their own answer (the Empire's building, Battania's
open ground, the few towns with walls only); the ring towns go first.

## Sargot's tavern in the valley builds (2026-11-24, things-todo-town; switch interiors_extra_rows, 0)

D021 (16 Nov) took Sargot's tavern row out of built worlds (tools/world/rooms_off.tsv): the shipped row ("look 2") crosses the house's collision
(hybrid's v3 fit, claude/r-6-tavern-rows: 21 floor points up to 0.61 m outside, 145 m2 of the house's walls inside the room; seen in R-98 run A
20261116_030718). With `interiors_closed=1` a room with no row has no pocket and a shut door, so the valley's Sargot has no tavern unless
`alive_tavern_yard=1` stands a table before the door.

The same v3 fit had computed a row that passes every offline check (door on door, 1.5 m inward: nearest wall 0.78 m, roof 2.81 m over, enclosed 16/16, nothing
in the room, step -0.06 m): hyw `15737.824 20650.604 87.837 1.43406 1.00`. The valley is the same Sargot translated by the window frame (11396, 16280): vc3 row
`4341.824 4370.604 87.837 1.43406 1.00` (RoomRowsTests: the room's exit marker, local 0.089 -1.243 0.076, lands 1.50 m inside the door on its axis at the door's z).
It is **not** in the world's own table: `interiors_extra_rows` makes InBuildings also read `interiors_in_buildings_extra_<scene>.tsv` (same columns, rows only
for rooms the world's table lacks; the world's own row wins). Since D166 (2026-12-02) the builder writes it: `tools/world/rooms_extra/rooms_extra_map.tsv` holds the
rows in map metres, and `window_tables.finish()` writes each window's extra table from it (scene metres, the window's settlements only, rooms the own table
lacks). `window_tables.check()` fails a build whose world misses one, and `tools/world/checks/rooms_carry_check.py --scene <new> --ref-scene <old>` fails a
world that lost any room the previous world had. Before D166 the file was hand-placed per world (vc2, vc3, vc8-vc11 only), so vc12-vc16 shut Sargot's tavern.
Never seen in game. Proof: one run with `set:interiors_extra_rows=1`, `play:things_tavern` (it now takes the D021 stills: street left and right, terrace back and
upper floor, T01's roof camera, in screens/things_town) and the player's way through the door; the interiors owner reads the stills. Plank or stone shell through a
roof or into the street = the row stays off.

Also seen: the valley's table keeps the as-released heights of the other Sargot rooms (lordshall 95.111, prison 56.100, arena 89.428 against the corrected hyw
92.326, 53.315, 86.643; K3, HOTFIX row 2), and the r-5 gate (interiors_table_check.py) compared props at equal x,y, so on a window build it matched none and passed
("4 unchecked -> PASS"). The gate is now frame-aware (each world's rooms-table header "# frame scene X Y", else 0 0, or --ref-frame / --built-frame) and
strict (--gate exits 1 on a room it could not check: BLIND; --allow-unchecked to waive); interiors_table_check_test.py (fixture worlds, a window build 2.785 m
high must FAIL). On the valley's vc3 table it now reads: lordshall OFF BY +2.785, prison +2.785, arena +2.785 -> FAIL; --write gives the corrected table.


**What run 20261124_201538 (vc3) showed about the yard** (the fallback when the row stays off): the drinkers' table found no ground at all before Sargot's door
(`navmesh: 1 of 43 places had ground ... terrain: 0 of 43`). Outward from the door lies vlandia_town_e's own built-in tavern forecourt (S5, 24 Nov): floor z 87.5-88, wooden
platforms, a stove, tables, chairs, barrels and the native `Boardgame Vlandia` prop (`native_props`), covered by ~94 navmesh faces over x 4345-4354, y 4359-4372 with holes at the
furniture and the wall line (vc3 and vc5 alike: not a builder gap), so only 5 standing places before the door ("people: 5 places before the shut tavern door", 20 of the
tavern's 25 people with no spot, the Game Host one of them). The terrain test could never pass there (the floor is mesh, not terrain). The table is now found in four tries:
the two navmesh ones, then a 0.5 m ray down from 2.0 m over the door's height that must meet a floor within 1.3 m under it and 0.3 m over it on all four points of the table
(`YardTableRules.IsFloor`), seated drinkers only, then the same with a thin ray (the table may touch furniture; the log names the try). The first failure per door logs six
places' ray, terrain and navmesh readings. `things_tavern` used to end at the drinkers' check, so a yard without a table left the drink, rumour, dice and brawl steps unrun.
