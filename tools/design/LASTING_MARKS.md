# R-142 Lasting marks on the land

**Player moment:** "I ride back through the valley a season later. The wood by the mill is cut back to stumps with saplings
coming, the cabbage field I passed green is harvested, the charcoal mound is smoking, the mine's spoil heap has grown, and the
farm that burned in the raid is still black."

**Pillars:** land with a story; systems shown in the world. **Slice milestone:** the valley's lived-in land (R-121 / R-125),
after R-137 felling and R-140 people. **Blocks:** nothing; it builds on the land plan, the work sites and felling.

Status: built offline, behind switches at 0, not run in game (branch `claude/r-142-lasting-marks`, based on
`claude/valley-combined-1129`).

## The one idea: state by rule, events by ledger

Almost everything the player sees is a state worked out from the campaign day and a stable seed, so nothing has to be saved and
a cell that streams back shows what it showed when it left:

| Mark | Driven by | State rule (LandMarksRules) | Saved? |
|---|---|---|---|
| Corn furlongs | S5's land plan (`land_work_<scene>.tsv`: sowing and reaping days per furlong) | `FieldLookOn`: bare on the sowing days, young, growing, ripe, cut strip by strip over the reaping days (`StripReaped`, a stable draw), stubble until the next sowing | no |
| Burned corn | a raid (native `RaidCompletedEvent`, attacker won) | standing corn at the raid stays `Burned` until the furlong is next ploughed or sown, a year at most | yes: the raid (village, hour, day of year) |
| Charcoal kiln | the work site's seed and the day | `KilnOn`: a 12-day round, stacked 3, burning 6, opened 3; cold in winter and while the village is looted | no |
| Mine face | the days since the layer began | `MineOn`: full for the ore's face days (gold 40, silver 28, iron 18, coal 14; from PB's `pb_resources.xml` ratios), then depleted a week while a new face is driven | the layer's first day (epoch) |
| Spoil heaps | the same | `SpoilHeaps`: 1, then one more every 12 worked days (six days in seven), six at most; they never go | the epoch |
| Felled tree | R-137's felled rows (`cwe_felled`) | `SaplingScale`: the stump alone 21 days, then a native sprout beside it growing 0.35 to 1 until the tree is back at 84 days | R-137's rows |
| Fruit trees, garden beds | the day of the year | `FruitOn` (apples mid-summer to mid-autumn, olives autumn to mid-winter), `BedOn` (growing, grown, lifted) | no |

The **ledger** (`LandMarksBehavior`, save key `cwe_land_marks`) is the one store of events: rows of kind, key, x, y, hour and one
value, kept by a 256 m cell index (`LandMarkIndex`, swapped whole), newest per key, 400 at most, each kind expiring by its own
rule (a raid after a year). It is generic so R-136's siege ditches and later marks can write to it (`LandMarksBehavior.Note`).

**State prefabs.** PB's state prefabs are one prefab with a child per state (`pb_charcoal_kiln_unlit / _burning / _destroyed`,
`pb_<ore>_mine_full` and `pb_coal_mine_depleted`, `pb_<crop>_crop_growing / _grown`, `pb_apple_tree_empty / _fruits`). A swap is
`SetVisibilityExcludeParents` on the children (`LandMarks.Apply`); no entity is made or removed, so a swap costs nothing.
`LandMarksRules.States` is held to PB's own XML by a test.

## Pieces and switches (all 0)

| Switch | What the player meets | Code |
|---|---|---|
| `land_marks` | the layer: the ledger and the furlongs; nothing visible alone | `Gameplay/Alive/LandMarks.cs` |
| `land_marks_fields` (needs `crop_calendar`) | a furlong's strips follow its own year: the field you passed green is harvested when its reapers have been, not when the season turns | `World/CropCalendar.cs` |
| `land_marks_burned` | a raided village's standing corn shows bare and charred until ploughed | `CropCalendar` + `LandMarksBehavior` |
| `land_marks_kilns` | PB's kiln at each charcoal camp, smoking on its burn days | `LandMarksView` |
| `land_marks_mines` | PB's mine face at each mine; spoil heaps growing at mines and quarries | `LandMarksView` |
| `felling_saplings` (with `tree_felling`) | a sapling by a stump after three weeks | `Alive/Felling.cs` |

Placement keeps the no-pop rule (memory `no-visible-pop-in-1127`): a kiln, face, heap or sapling is laid only out of the player's
sight (`PartyPresence.Hidden`), within 450 m, and taken away beyond 700 m out of sight. A kiln may be lit in view (a fire
catching is an event); every other change waits until it is out of sight.

**Where pieces stand.** In the site's frame (+x the site's facing, as countryside.py's LAYOUTS): the kiln at (0, -12), the face
at (14, 4), the spoil on an arc behind the cart at (-13, 3) ... (-13, -10). Each is at least 3 m from every builder kit piece and
from WorkLife's rest spot (a test). The inspector port `spawned.py land_marks` places the same pieces offline (the draws match the
C# bit for bit, a test) so the R-132 rules judge them.

## Proof so far (offline)

- `dotnet test tools/tests/CalradiaWorldEngine.Tests --filter LandMarksRulesTests`: 21 tests (furlong table, the field year,
  reaping order and share, burned until the ploughing, the kiln round, mines and spoil, the slots clear of the kit, fruit, beds,
  saplings, the ledger's round trip, trim and index, the port's draws, PB's state children).
- `python -I tools/check_settings_profile.py`: 0 problems. `python -I tools/world/inspector/spawners.py`: 0 rows breaking the
  contract (two new call sites). `python -I tools/world/inspector/test_m7.py`: all pass.
- Slot compile (`-p:ModuleName=scratch_r142`): clean.
- `python -I tools/world/inspector/spawned.py <CalradiaWorldEngineHybrid> cwe_naval_rm89vc11 --set land_marks=1 --set
  land_marks_kilns=1 --set land_marks_mines=1 --variant r142_marks`, then `wi.py rules ... --spawned r142_marks --judge-src
  spawn:LandMarks --only S1,S2,W8,R1,R2,R4` (2026-11-29):
  - The port placed 85 pieces: 3 kilns, 4 faces and 78 spoil heaps at 9 quarries and 4 mines, six each.
  - The spoil resolved to 1,274 rock parts. On those parts: S1 floating 0 fail, S2 buried 0 fail, W8 in water 0, R2 on roads 0.
    - The finding-level rows are 222 S1 and 525 S2. They are the native piles' own small rocks: sunk into the ground, or seated
      on each other.
  - The 3 kilns and 4 faces did not resolve. The game's Modules folder has no PB companion, so the kit has no `pb_*` prefab
    (risk 5).
- The real vc11 plan (`land_work_cwe_naval_rm89vc11.tsv`), by furlong:
  - 363 corn furlongs have one sowing run and one reaping run. The field rules apply to them.
  - 30 only reap. They keep the season's look.
  - 9 have two reaping runs. The longest one is used.
  - 278 are fallow.

## Test word

`play:land_marks` (AutoTestLandMarks.cs) on `-Naval -Module CalradiaWorldEngineMiniHy`, with the PB companion staged:
1. fields: strips found in the plan's furlongs; the nearest corn furlong's look today; shot `land_marks_field`;
2. every charcoal camp, mine and quarry: approached facing away, then faced from 25 m: kiln or face on the ground in its rule
   state, spoil as many as the rules give; shots `land_marks_kiln`, `land_marks_mine`;
3. burned (**forced**: the raid is noted by the word, the look is what is proved); shot `land_marks_burned`;
4. save and reload: the ledger and its epoch come back.

## Risks, and the check that retires each

1. **Strips are merged per piece, not per furlong.** CropCalendar's stage entities are a tile's strips merged; a piece is
   matched to the furlong under its box centre, so one furlong's reaping can flip a whole piece. Retired by the builder writing
   one stage entity per furlong with a `cwe_furlong_<id>` tag (the code already reads it): a builder change for the next world
   build (cut list 1). The word's shot shows how it reads meanwhile.
2. **The stage flip happens in view** (as the season flip does today). The daily flip of a piece the player is looking at pops.
   Check: the word's field shot; fix with the per-furlong split (risk 1) plus a Hidden gate per piece.
3. **Charring by colour factor** (`SetFactorColor`, as VillageScars) is untested on decal strips: it may not show. The burned shot
   answers; the fallback is ash props (`ashes_a/b`, `burned_wood_*`) laid on the furlong.
4. **The PB companion must be loaded.** Without `CalradiaWorldEnginePB`, `PrefabExists` is false: no kiln and no face (the spoil
   and saplings are native). The iron, coal, gold and silver faces also need PB's `pack0.tpac` (memory `no-tpac-in-releases`:
   0.2 ships no tpac). Salt and stone faces are native meshes but have no depleted state.
5. **Where the kiln and face stand was not judged by the inspector** (the kit does not load the companion's prefabs: 7 of the
   85 placements unresolved). Spoil was judged. Check: the word's shots, or an inspector overlay with the companion's Prefabs.
6. **Raid day of year** is stored when the raid happens from `CampaignTime` (season, day of season), the same way LandWorkPlan
   reads the plan; not checked against a real raid in game.

## Cut list

1. One stage entity per furlong in the builder (`cwe_furlong_<id>` tags): next world build, the builder owner's call.
2. Garden beds of PB crops (`pb_cabbage_crop` etc. in the plan's gardens): the state rule (`BedOn`) and swap are built; nothing
   places them yet. A builder placement pass, judged by the inspector, is the way (not run-time placement in gardens by houses).
3. Fruit trees: `FruitOn` and the swap are built; nothing places `pb_apple_tree` yet (R-138 variety may).
4. Burned farmsteads beyond the village core: VillageScars already burns and rebuilds the houses by the village's hit points; a
   lasting ruin outside the core needs the builder's farmsteads first.
5. The smelter with anvil and bellows operators: a town craft (R-115), not a land mark.
6. Siege camp ditches (R-136) as ledger rows: the ledger is ready (`Note`); R-136 owns the writing.
