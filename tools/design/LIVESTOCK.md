# R-145 Livestock living on the land

**Player moment:** riding past a farmstead at dawn, the hens come out of the coop and scratch in the yard, and the cows walk out
of the byre door to the grazing by the shed. Up the hill the village shepherd and his dog drive the flock to the high pasture,
and pigs root at the wood's edge. At dusk the beasts walk home and the yard falls quiet. In winter the byre and sty are shut and
only the hens and geese are out, for a short day.

Pillars: people with routines, land with a story, systems shown in the world. The milestone is the Sargot valley slice (the
valley builds rm89vc*). It blocks nothing; R-140's timetable reads its rules.

## The pieces

| Piece | Where | Switch | State |
|---|---|---|---|
| Who lives where: each farm's beasts, night place, day spot and drove, judged | `tools/world/livestock.py`, builder `--livestock` | builder flag, off | built, tests, census on run7_w2 |
| Day and season rules (pure) | `Gameplay/Wildlife/LivestockRules.cs` | - | xUnit `LivestockRulesTests` |
| Port for R-140's timetable | `tools/world/livestock_timetable.py` (`predict(row, hour, season)`) | - | shares the C# cases |
| Shared cases | `tools/tests/CalradiaWorldEngine.Tests/Fixtures/livestock_timetable.tsv` | - | both suites read it |
| Farm beasts in the game | `Gameplay/Wildlife/WildlifeLogic.Farms.cs` (+ hooks in WildlifeLogic, .AI) | `farm_livestock` 0 | compiled, not run |
| Calls and barks | `WildlifeLogic.Farms.cs`, `Dogs.Bark` | `farm_livestock_sounds` 0 | compiled, not run |
| Cow idles: native's unmapped cattle-farm clips | `ModuleData/action_types.xml`, `action_sets.xml` (as_cow), `WildlifeLogic.Farms.CowIdle` | `livestock_cow_idles` 0 | compiled, not run |
| The flock's seasons | `Alive/WorkLife.Shepherd`, `PastureRules.Kept/PickRank` | `pasture_flocks_seasons` 0 (needs `pasture_flocks`) | xUnit, not run |

One system: farm beasts are WildlifeLogic herds (its out-of-view spawning, cap, think budget, senses, theft and butchery), and
the sheep stay WorkLife's flock with its shepherd and herd dog (`pasture_flocks`). With `farm_livestock` on and a table, the
random per-cell village hens, geese and herds stand down (`Plan`), so there is never a second flock.

## Who lives where (livestock.py)

From the farm itself (land_growth_build.pieces' sites and pieces, after `settle`) and S5's land use round it:

- **Hens:** every farm (5 at a farmstead, 3 at a cottage, 2 more with R-138's PB hen run). Day: the yard 9 m before the house.
- **Geese:** a farm with a bank (dry open ground next to land-use water) within 90 m (80 % of farmsteads, 55 % of cottages).
- **Cows:** 3 (4 with the long shed) at a farmstead with a PB cattle shed; else 2 at a farmstead with grazing (pasture or
  meadow) within 150 m, 1 at half the cottages with grazing; none in Khuzait farms, 1 at an Aserai farmstead. Day: inside a
  pasture block (2 cells from its edge where it can), else any grazing.
- **Pigs:** a farm with wood within 260 m, not Aserai (4 at a farmstead, 2 at 60 % of cottages). Day: open ground (rough,
  pasture, meadow, scrub, untouched) beside wood, or the managed wood's edge (pannage). Never a sown field or a garden.
- **Sheep:** not a farm's: the village flock (WorkLife).

Deterministic by the farm's id (sha1 roll, as farm_variety).

**Night: housed.** The farm pieces are each cut out of the navmesh whole (nav_obstacles), so the inside of a PB pen or hen
run cannot be walked. So the night place is the door: a step outside the PB piece's gate (`DOORS`, from Prefabs/cwe_pb_farm.xml:
the shed's `pb_barn_door`, the hen run's door), else beside the farm's hut, clear of every piece. The game shows the beasts only
while they walk out, are out and walk home.

**Rules every row passes (the R-132/R-140 rules for people):** a spot is not in water (land use, the river field), not on
own ground, not within 1 m of a piece's footprint, 3.5 m clear of a carriageway, above the sea; a drove joins night place and
day spot through walkable cells (no water, own ground or piece; a road may be crossed, counted), within 40 m of their box and
no longer than twice the straight way (a numpy flood fill, no scipy). A kind whose candidates (8 nearest) all fail is left out
with its reason counted in the build log.

Output: `native_livestock_<scene>.tsv`, scene (window) metres:
`kind night_x night_y night_z day_x day_y day_z count farm village`.

## The day and the season (LivestockRules.cs = livestock_timetable.py)

| Kind | Spring, autumn | Summer | Winter |
|---|---|---|---|
| hens | out 05.5, in by 20.5 | same | 07.5 - 17.5 |
| geese | 06.5 - 19.0 | same | 08.0 - 16.5 |
| cows | 06.0 - 19.0 | same | in the byre all day |
| pigs | 08.0 - 17.0; autumn 07.0 - 18.0 (pannage) | 08.0 - 17.0 | in the sty all day |
| sheep (flock) | 05.5 - 18.5 | 05.0 - 19.5, the farthest pasture of its rotation | 08.5 - 16.0, the nearest |

Each walk takes an hour (`Walk`); `Along` is how far along the drove they should be. A group behind its hour and out of view
is caught up out of sight (as the flock already is). States: In (housed, not shown), Going, Out, Coming.

## Cost

- At most 6 farms and 30 farm beasts round the player (`FarmsNear`, `BeastsCap`), and WildlifeLogic's own cap over all.
- Stocked within 200 m of where the beasts are due (`Near`), never closer than 60 m (`SpawnMin`; not the game's 200 m, which
  equals `Near` and would stock none: the wolves-never-come trap), and only when the camera test says out of view.
- They leave when out of view past 280 m (`Far`), or when housed and out of view.
- Asleep past 120 m out of view: no orders, a turn every 5 s. Calls within 45 m, one a group in 14 s or more.
- The once-a-second farm pass walks the table with no LINQ or allocation; a valley table is ~950 rows (run7_w2 census).
- Memory: native monsters only, no new assets.

## Sound (native events only, Fixtures/native_sound_events.txt)

hens `chicken/idle`; geese `goose/idle`, `goose/idle_02`; pigs the boar's `idle_graze`, `idle` (native has no hog call); sheep
`sheep/idle`; dogs `dog/idle`, `dog/idle_2` (the village dog meeting a stranger, the herd dog now and then by its flock).
**Cows have no native idle call** (only footsteps, pain and death): they are silent but for their steps. A lowing sound is a
new asset (the R-144/assets question).

## Animations (R-144)

Native action sets give each beast only one to three idle clips (cow one, hog two, sheep two, hens and geese three) and no
lying down; the dog has no herding crouch. R-144 (11-29) found three cattle-farm cow clips in Native/AssetPackages/animation_clips.tpac
that no native action set maps: `cattle_farm_cow_anim_02` and `_03` (about 3 KB each; `_01` is 540 B, likely a pose) are now
`act_cwe_cow_idle_2/_3` in our as_cow block, played now and then by a standing farm cow within 60 m (`livestock_cow_idles`, 0).
Unverified: that they sit on cow_skeleton, loop, or show grazing; the first run logs the action read back. Lying down (cows, sheep)
and a dog's crouch have no native clip: on R-144's new-clip list (hand-keyed, then the editor import in a no-game gap).

## Cuts (cut list)

- Beasts inside the PB pens: the pens are navmesh holes. Doing it needs nav_obstacles to cut only the hut and fence lines and an
  open gate (and R-140 N3 would then see each pen as an island). Cut; the door instead.
- Winter yard hours for cows and pigs (out in the pen 10-14): needs the pen interior. Cut with it.
- Geese at the river (the river field as water for geese): only land-use water today.
- The village flock's drove path is not checked offline: its fold is chosen in the game (WorkLife.Fold, the nearest home).

## Proof so far (offline)

- xUnit: `LivestockRulesTests` (42 + the cases), `PastureRulesTests` PickRank; whole suite 2,024 / 2,024.
- `python -I tools/world/tests/test_livestock.py`: 12 tests (the shared cases, stock rules, all four kinds placed and clear, PB
  doors, a road crossing counted, a river refusing the drove, a house the drove goes round, a walled-in spot refused).
- Census `C:\Users\tjgg2\cwe_fb2\r145\census_run7.py` on run7_w2's real land use and 400 farm features (kit pieces at each,
  flat ground, no roads): 942 rows at 399 farms (hens 397 rows, cows 244, pigs 295, geese 6); 0 re-judged failures; pigs on
  pasture 171, managed wood 59, rough 65 (none in fields); cows on pasture 242, meadow 2; droves median 31-61 m, longest 181 m.
- Mod compiled into a scratch module, `check_settings_profile` 0 problems, `check_data` 0 problems.

## Not proven / risks

- No world build with `--livestock` and no game run. The first risk is navmesh: night places beside a hut may fall in a
  settlement keep-out or on a 1-face island; R-140's P1 / N3 rules should read `native_livestock_*` (not wired yet).
- Native agents scripted on long droves may stall at hedges or fences that are not pieces (countryside props, hedges).
- The census used flat ground and no roads; a plan on vc11/vc12 with `--livestock` is the next offline proof.
