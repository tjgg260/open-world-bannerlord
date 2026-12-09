# World preview: see a built world without the game

The user, 2026-11-16: "Is there no way for you to "see" a world as you're building it?" This draws a PNG of a built world (full or
window) from any camera, in seconds, from the builder's own outputs. No game, no queue slot, no full build. Use it before a game
run or a full build: by the user's rule (11-16), no full water build until every water item passes offline with its gates on
**and** its preview looks right.

## Run

```
python -I tools/world/preview/preview.py <module dir> <scene> --at X,Y --eye 40 --yaw 182.8 --pitch -25 --fov 65 --out shot.png
python -I tools/world/preview/preview.py <module dir> <scene> --spots pairs_tour3.tsv --out <folder>     # one PNG per spot
```

- `--at X,Y`: the camera in scene metres (origin 0,0, as the builder's tables and the tour lists).
- `--eye N`: metres over the ground (or water) under the camera, the tour lists' `g+N`; `--z Z` for an absolute height.
- `--yaw`: compass degrees the camera looks to (0 north = +y, 90 east = +x), the tour lists' column 6. `--pitch` negative
  looks down; `--fov` vertical degrees, as the game's camera and the tour lists' fov column (R-132: it was horizontal before).
- `--size WxH` (1280x800, the game's 16:10), `--reach M` how far it draws (2000 m), `--step M` the ground sample (2 m).
- `--spots`: a tour list (`pairs_*.tsv`: prefix, name, x, y, height, yaw, pitch, fov), the same rows the game's `pair:` words read.
  The height can be `g+N`, `z=Z` or a bare number (absolute). It skips `#` lines, and names any row it can't read. A repeated name
  gets `_2`. Into the `--out` folder it writes:
  - one PNG per spot;
  - `index.tsv`: per spot, the camera and the sample counts (wet, rim, exposed, holes), and **exposed_pct**: exposed rim samples
    as a share of all rim samples, the hanging-water figure to compare before and after a fix. The counts are for the whole
    square box round the camera (2 × `--reach`), not only what is in view;
  - `sheet.jpg`: all shots, labelled with the name and the exposed figure (`contact.py`, also usable on its own).

  A spot that fails keeps its row in the index with the error, and the others still draw; the exit code is then 1.
  `--only a,b` draws only the named spots; `--no-sheet` skips the sheet. hw4's 9 tour spots take about 65 s.
- `--drape bounds.tsv`: paints the dry ground from top-down images (land use, fields, paths) instead of the plain grass and rock
  shade. The TSV has a header with `map_x0 map_y0 map_x1 map_y1 file` (map metres; files beside the TSV), and each image is north
  up (row 0 = `map_y1`). The largest tile is drawn first, so smaller tiles land on top; a transparent pixel leaves what lies under it. Light and slope still shade it; water,
  rims and holes still win. R-122's land-growth tiles (`lg_drape_*.png` + `drape_bounds.tsv`) use this.

## What it reads

| file | what |
|---|---|
| `terrain_fine_<scene>/` | the fine heights (node files, `fine_heights.FineGrid`'s format) |
| `water_field_<scene>.bin` | the water field (CWWF v2, `water_field.py`): local water levels, DRY cells, the sea level |
| `water_ribbons_<scene>.tsv` | the sloped rivers as drawn (sections; falls are faces, not water) |

Cameras are always map coordinates, as in the tour lists. A window build (`--nodes N --center-x/--center-y`) keeps its fine
heights in map coordinates (`meta.txt`'s origin is the window's corner), and so does its field (the header carries the origin),
but it writes its ribbons, and its planes, window-local. The preview shifts the ribbons by that origin, so a window scene is drawn
from the same camera as the full world. For the full map the origin is 0, so nothing moves.

**Trap (2026-11-21):** `water_field.py` takes a window's planes and ribbons as map coordinates (it subtracts the origin), so on a
window it misplaces every lake and river: the field comes out all SEA and its gates fail. On the full map the origin is 0, so this
never showed. Fixed by S5 in `water_field.py` and `dry_land.py` (claude/s5-hw4-water 7d14b21f): planes, ribbons and settlements
are scene metres. Run the field on a window only from a tree that has that fix.

Where there is no fine node, the ground is taken as 8 m under the sea. Where the field misses (SEA), the sea level is the water.

## What it shows

- **White rim:** where water meets dry ground. Square, stepped or jagged edges read at once.
- **Red:** drawn water standing more than 0.3 m over the dry ground next to it (water hanging over a bank or a drop).
- **Grey / dark ground:** steep slopes, so carve walls, cliffs and steps at falls stand out.
- **Magenta:** a hole (no fine node inside the box).
- Water is darker with depth. A buried pond (water under the ground) is not drawn, because only water over ground is wet.

It does not draw flora, buildings, real lighting or the game's shaders.

## How it works

`Scene` samples a square box round the camera on a `--step` lattice: the fine heights, the field, and the ribbons rasterised into
it, then the wet, rim and exposed masks. `render` is a height-field ray march: one ray per screen column, front to back, keeping
the highest row drawn, with pitch as a horizon shift. A 1500 m reach at 2 m takes about 6 s.

## Tests

`python -I tools/world/preview/test_preview.py` (a synthetic module, seconds). It checks:
- the fine heights read back;
- the field's classes and levels;
- the ribbon strip drawn at its level;
- a pool whose edge meets lower dry ground is marked exposed there, and not where it meets higher ground;
- a hanging ribbon edge is marked;
- a missing node is a hole;
- the yaw convention;
- sky and ground in the right halves;
- `--spots`: the tour list's height forms, the comments, short and broken rows and a repeated name; one PNG per spot; the index's
  exposed figures equal to the Scene's; a failing spot listed with its error while the others draw; the sheet.
- `--drape`: a tile north up (its top half on the north), a smaller tile drawn over a larger one, flat sunlit ground keeping the
  image's colour, water over the drape, nothing outside every tile.

## First result

hw3, the user's river mouth (tour 20261116_145051's `river_mouth` spot: 18951.72, 21330.12, g+40, yaw 182.8, pitch -25,
fov 65). It shows the ribbon's straight, square-cut channel ending in a square block at the mouth, and 326 samples of hanging
water along both banks.
