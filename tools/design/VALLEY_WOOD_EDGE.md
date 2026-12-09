# Wood-edge kit (R-127 asset 2): darker mixed woods with an edge that steps down

Builder flags `--wood-edge` and `--wood-edge-bushes`, both off by default. Code: `native_ground.WOOD_EDGE_OPT`,
`WOOD_MARGIN`, `WOOD_MARGIN_BUSHES`; `nature_woods.margin`. Tests: `tools/world/tests/test_wood_edge.py`. Status: built
and proven offline (2026-11-28); not yet in any world build.

## The player moment

"From the meadow the wood ahead is a dark mass in several greens, with pale birches in it. Its edge is not a row of
trunks: bracken and tall herbs rise out of the grass, then bushes, then the trees." Pillar: land with a story (a wood's
rim is where grazing stops).

## What was wrong (vc11)

- **One bright tone.** Every broadleaf entry is at albedo 1, and the leaf textures are bright and yellow
  (birch 101, 107, 60; beech 106, 104, 73 sRGB). A vc11 wood wall reads 95, 106, 76 in a game shot; the trees in KCD2
  reference 10 read 62, 69, 56. This is the audit's "walls of lime-green trees".
- **No edge.** `nature_woods` thins a wood over its outer 8-50 m by standing fewer of the same tall trees. Nothing low
  grows there, so the rim is bare trunks you see through.

## What the kit does

All native kinds. Three parts under `--wood-edge`, and a fourth under its own flag.

1. **Tone.** Beech, the high mix and poplar each stand in three tones: half deep (0.62, 0.72, 0.70), three tenths mid
   (0.80, 0.86, 0.80), two tenths native's own for sunlit crowns. The split is by count, so stems a hectare do not
   change. Birch and aspen stay light, as accents. Conifers are dark already. Native tints its own trees the same way
   (112 of its 1,030 tree and shrub layer entries; Battania's towns hold their pines at 0.45-0.75).
2. **Bushes and saplings among the trees.** `shrub__mix` at 5 and poplar sprouts from 2 to 4 in the broadleaf role.
3. **The margin.** An extra role `wood_margin` (built as the wheat and the flower drifts are, on the flat `rock` slot):
   bracken and ferns to about 0.9 m, tall herbs, dry stalks, brushwood and cow parsley. `nature_woods.paint` lays it in
   4 m clumps over a wood's thin rim and the strip beside it, fuller towards the open side, never under a closing canopy.
   Needs `--nature-woods` and `--flora-side-masks`.
4. **`--wood-edge-bushes`: the storey that closes the wall.** Native shrubs (3.2-5.3 m at these sizes) and poplar
   sprouts in the margin's clumps. The offline picture shows that parts 1-3 alone leave the trunks in view, and that
   this part hides them.

## Why part 4 has its own flag

Shrubs are tree-flagged kinds: the engine places them over the whole map at load, not in the streamed square round the
player. An extra role's side mask is proven in game for streamed kinds only (the wheat). If the load-time pass ignores
the mask, bushes would stand wherever the `rock` slot has weight. One look at a wood rim and at a rock face in the first
build with the flag answers it. Then part 4 goes into `--wood-edge`, or comes out.

`test_wood_edge.py` holds every extra role's default kinds to streamed kinds. That test found a fault in asset 1: the
flower drifts used native's `artemis_yellow`, which has a 5,000 m view distance and no fade. It was swapped for
`valley_plant_b_only`.

## Cost

- Tree-flagged instances in broadleaf stands: + 20 % (sum of density² 187 to 224). Stems a hectare unchanged.
- The margin: streamed kinds, sum of density² 1,542 on the rim's clumps only. One more flora side-mask plane on nodes
  with a wood rim; its size was not measured.
- Part 4: 0.10 bushes and saplings a m² of margin clump (a shrub is 1,550 triangles at top detail). The total over the
  valley's rims was not counted.
- No new mesh or texture. Layer entries: broadleaf 6 to 13 (the cap is 15).
- **Not measured in game:** frames, load time (the tree pass at load grows with the count).

## Proof so far (offline only)

- `python -I tools/world/tests/test_wood_edge.py`: 9 tests. Three tones a kind at the old count, with three seeds;
  birch and aspen untouched; the stated + 20 %; no far kind in any extra by default; bushes only by their flag; the
  margin lies on the rim, fuller to the open side, not on worked land, not in the closed stand, not on steep ground,
  and gives way to the forest floor.
- `nature_woods_test.py`, `land_growth_build_test.py`, `test_meadow_mix.py`: pass.
- **The preview** (`patch_data.py --wood-edge-scene off|on|bushes`): a 90 m square, a meadow running up to a broadleaf
  wood, painted by `nature_woods`' own rules. Sheet: `roadmap/assets/wood_edge_sheet.jpg` in the coordinator's notes.
- Read beside reference 10: with part 4 the rim closes and the wood reads darker and layered. Without it, the change is
  small. Either way the preview's crowns are flatter and paler than the reference's: it has no self-shadowing.

## Risks, and what retires each

- **Part 4's mask question:** the first build with `--wood-edge-bushes`, as above.
- **Tints on tree layer entries drawing as intended:** native does it, but ours has not been looked at in game. The
  first build's wood shot.
- **Near-tier tree clones:** `add_near_trees` doubles tree entries when the far factor is under 1. vc11 does not use it;
  with it, 13 entries would pass the 15-mesh cap and the lowest would drop.
- **Tile trees** (round settlements) are placed records, not layer entries: they keep their bright tone.
- **Load time and frames** from 20 % more tree-flagged instances: the combined build's load figure and R1 read.

## Not checked

- Anything in game.
- The world inspector: it judges a built world, and none was built.
- Conifer stands, and mixed stands (the picture is of a broadleaf wood).
- The count of margin and bush instances over the real valley run.
- Fall, winter and spring.
