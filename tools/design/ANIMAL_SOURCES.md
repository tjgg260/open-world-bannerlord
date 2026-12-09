# R-127: animal sources for the Sargot slice (2026-11-24)

The asset lane's first job: the hunting animals (deer, boar, wolf), then fox, hare and birds. Bar: shippable in a paid
game, judged side by side with native and the KCD2 refs at eye height in the valley. Lesson kept: our own
from-scratch animals (the October metaball deer, boar and wolf, `tools/assets/animals/previews/sheet.jpg`) are not
shippable, so organic sources start from photoscans or professional models; Blender fits, retopologises, bakes LODs and
skins them onto native skeletons, and plays them with native animations.

## 1. What the game shows today

From the two valley runs of 2026-11-24 (`%TEMP%\cwe_runs\20261124_163320_...` and `20261124_194505_..._hunting_...`):

```
species: deer -> cwe_deer_standin, boar -> cwe_boar_standin, wolf -> cwe_wolf_standin, hare -> none
wildlife: deer -> cwe_deer_standin (stand-in (no cwe_deer mesh yet))
```

The valley module (`CalradiaWorldEngineSim`) has no `AssetPackages`, so `AnimalAssets.ItemFor` finds no `cwe_deer`,
`cwe_boar` or `cwe_wolf` mesh and every species wears its native stand-in (`ModuleData/cwe_animals.xml`): a slim brown
horse for the deer, the native hog for the boar, the native dog in a grey coat for the wolf. Hares are off
(`wildlife_hares=0`). Our October meshes sit in `CalradiaWorldEngine/AssetPackages/pack0.tpac` and are not shown
anywhere in the valley; they are not shippable anyway.

**Pictures:** no run has ever photographed the animals. `huntshots` (branch `claude/r-127-assets`, commit `d2b5d6a8`,
registered for the shared compile slot) is the hunting word's pictures-only variant: one living deer, boar and wolf
(from the filled forest, else spawned 25 m ahead), a free camera 7 m and 3.5 m to its side at 1.6 m eye height,
`screens/hunt_<species>_far|near.png`, and the item each wears in the record. It ends the word after the shots, so it
can ride in any valley run: `play:hunting huntshots` on `CalradiaWorldEngineSim` (coordinator-3 batches it).

## 2. Sources

Searched 2026-11-24: Sketchfab (CC0 and CC-BY, downloadable; in English, German and Polish, plus museum archives),
Poly Haven and ambientCG (no animals), Smithsonian (specimens without skins). Sizes, triangles and textures are
Sketchfab's own figures for the glTF archive. Every candidate was looked at (preview sheet:
`C:\Users\tjgg2\cwe_fb2\r127\shortlist_sheet.jpg`).

Rejected on sight: `s8819296`'s "realistic" fox, duck, heron and wolves (an AI-generation account: 1.9 M-triangle
uploads of everything from gorillas to sorceresses); statues and carvings (noe-3d.at `Hirsch`, majme `Eber`); a boar
head mount (aellis43); skulls; VTScans' "Timber Wolf" (a landscape, not a wolf); stylised and low-poly packs
(Quaternius and Kenney, by the earlier catalogue).

### Licences, read on each model page

- **CC0**: anything, no credit.
- **CC-BY 4.0**: anything incl. commercial, credit the author (a credits file in the mod).
- **CC BY-NC 4.0**: non-commercial only, credit. A free mod qualifies; selling the mod, or a paid tier, would not.
  WildMesh_3D's realistic "DEMO FREE" animals are BY-NC on their pages although the search listing says CC-BY.
- Sketchfab "Free Standard": personal or commercial use in a product, no redistribution of the source; not CC.
  Listed only where nothing better exists.

### The shortlist

| species | candidate (author) | licence | triangles | textures | glTF | what it is | route | native skeleton + animations |
|---|---|---|---|---|---|---|---|---|
| **red deer stag** | [Realistic Animated Elk](https://sketchfab.com/3d-models/787834f9caa2474d9f1814b807c072d7) (WildMesh_3D) | CC-BY | 7,886 | 7 x 1k | 5.2 MB | professional game model, rigged, 53 clips (its rig "has known problems": not used) | mesh only; scale the wapiti toward a red deer (body 0.85), re-skin to the horse rig; 1k maps may read soft up close: upscale or repaint | `horse_skeleton`, `as_horse` (walk, trot, canter, gallop, rear, falls) + a `skeleton_scales` entry |
| red deer hind | [Doe Animated Cel Shading](https://sketchfab.com/3d-models/60fc44be35c44736a0fdcb816a89d903) (WildMesh_3D) | CC-BY | 5,216 | 3 x 2k (cel) | 3.1 MB | the same family's hind, toon textures | mesh only, new realistic texture (projected from the elk's coat) | as the stag |
| roe deer | [Roe deer](https://sketchfab.com/3d-models/76d164a7136044d4854b3db2e198d70d) (faerbogdan99) | CC-BY | 568,884 | 3 x 2k | 28.2 MB | photoscan of a mounted roe buck | retopo to 4k, bake normals and colour | `horse_skeleton` scaled 0.55 |
| **wild boar** | [BOAR - Realistic](https://sketchfab.com/3d-models/a432fd38a899498e9a2abcc4d3027d87) (WildMesh_3D) | **BY-NC** | 14,800 | 2 x 2k | 8.9 MB | professional, rigged, 3 clips | decimate to 5k, re-skin to the hog rig | `hog_skeleton`, `as_hog`, native "boar" sounds |
| **wolf** | [Wolf Realistic](https://sketchfab.com/3d-models/c4378d4bb9774048ad862fceaed6aa43) (locvin) | CC-BY | 104,202 | 1 x 2k | 9.8 MB | sculpted realistic grey wolf, static | retopo to 5k, bake | `dog_skeleton` scaled 1.3, `as_dog` |
| red fox | [FOX - Realistic](https://sketchfab.com/3d-models/83b1b144712c43d282d90c2fb15ba450) (WildMesh_3D) | **BY-NC** | 14,532 | 2 x 1k | 1.9 MB | professional, rigged | decimate to 3k | `dog_skeleton` scaled 0.6 |
| red fox (alt.) | [test scan of taxidermy fox](https://sketchfab.com/3d-models/b961f8be18fd4765be1fccfe47ee2512) (Jakob.Normand) | CC-BY | 999,974 | 1 x 8k | 38.5 MB | photoscan of a mounted fox on a board | cut the board, retopo to 3k, bake | as above |
| hare | [RABBIT - Realistic](https://sketchfab.com/3d-models/d70284ea0d7644988bdcd327c3ffb59a) (WildMesh_3D) | **BY-NC** | 9,232 | 1 x 1k | 1.9 MB | a brown hare in all but name | decimate to 1.5k | native `hare_skeleton` + our staged `cwe_hare` clips (`tools/assets/animals/hare`); native's own `hare` mesh is the first thing to look at |
| pheasant | [PHEASANT - Realistic](https://sketchfab.com/3d-models/1718874ccea2434787a2d86dd5a7fab8) (WildMesh_3D) | **BY-NC** | 6,144 | 1 x 2k | 8.3 MB | professional, rigged | decimate to 1.5k | `chicken_skeleton`, `as_chicken` (walk, peck, flutter) |
| mallard | [Mallard Duck (Male)](https://sketchfab.com/3d-models/16c14682b3414f34b26bf4d558d40a0f) (ucdavisterc) | CC-BY | 5,336 | 2 x 4k | 19.6 MB | rigged, 1 clip; a university's model | re-skin, maps to 1k | `goose_skeleton` scaled 0.6, `as_goose` |
| raven / crow | [Common raven](https://sketchfab.com/3d-models/ec9c0ac738fd4495af334ea2092e8d89) (Malopolska museums) | **CC0** | 384,290 | 4 x 8k | 147 MB | photoscan of a museum raven on a branch | cut the branch, retopo to 1.5k, bake | flocks are rigid with a wing flap (no agent); on the ground `chicken_skeleton` |

Not found free at this bar: a European wolf scan (CC0 or CC-BY), a red deer stag scan, a wild boar under CC-BY (the
only good boar is WildMesh's BY-NC demo), a herd of hinds. WildMesh_3D's paid "Ultimate Animal Pack" (100+ animals,
wolves included) is the commercial fallback; not free, so not on the list.

### Budgets (each behind a switch at 0)

| species | LOD0 / 1 / 2 / 3 triangles | textures (BC1 colour + BC5 normal, mips) | memory |
|---|---|---|---|
| deer (stag, hind, roe) | 6,000 / 2,500 / 800 / 200 | 2k + 2k | ~8.4 MB each |
| boar, wolf | 5,000 / 2,000 / 600 / 150 | 2k + 2k | ~8.4 MB each |
| fox | 3,000 / 1,200 / 400 / 100 | 1k + 1k | ~2.1 MB |
| hare, pheasant, duck, raven | 1,500 / 600 / 200 | 1k + 1k | ~2.1 MB each |

The pipeline: Blender 4.4 headless (as `tools/assets/animals/build_animals.py`): import, clean, retopo (decimate or
quad remesh for scans), bake colour and normal from the source onto the low mesh, fit the rest pose to the native
skeleton (bone names carry the native indices), weight, LODs; then the editor import (isolated root, vanilla shader
pack guarded: memory editor-deletes-shader-pack) as for the October animals; `AnimalAssets.ItemFor` picks them up with
no code change.

## 2b. Own skeletons and clips (scope widened by the user, 2026-11-24)

"Can we not import new skeletons for things like birds, squirrels, badgers": yes. Ground animals become agents with
their own skeleton, action set and monster (the shape ArtemsHunts' xml shows; nothing of it copied or loaded). Birds in
flight and squirrels in trees are animated entities moved by our code on paths. Sources that bring their own skeleton
and clips come first, so that nothing is hand-animated.

Searched again for rigged, animated, realistic animals (Sketchfab CC0 and CC-BY, `animated=true`; previews in
`C:\Users\tjgg2\cwe_fb2\r127\animated_sheet.jpg`):

| species | source with its own rig and clips | licence | clips | verdict |
|---|---|---|---|---|
| red deer stag, hind | WildMesh "Realistic Animated Elk" / "Doe Animated" / "Deer Animated" | CC-BY | 53-55 each (idle, walk, trot, run, eat, turns, death...) | **the deer route**: import their skeleton and clips (the rig "has known problems": fix in Blender first), a `cwe_deer` action set mapping the horse action types to their clips, a monster |
| wild boar | none free: WildMesh's realistic demo has 3 clips | BY-NC | 3 | native `hog_skeleton` + `as_hog` stays the route, or WildMesh's paid pack |
| wolf | roo3d "Animated Wolf Scene" (2018) | CC-BY | 3 (run, idle, crawl) | too few clips: native `dog_skeleton` + `as_dog`, mesh from locvin's wolf |
| crow, swallow, buzzard | none clean | | | a scan or model with a two-bone wing rig and a flap cycle made by our code, no hand keys |

Rejected:
- emptypen2477's "Wild Boar" (84 clips), "Animated Wolf" (98) and "Animated Crow" (14): a new account (May 2026), no
  description, the clip counts of a paid asset-store pack, so probably re-uploaded without the rights.
- prizrakh's "Sparrow Raven": Epic's Paragon character, "free use only with unreal engine" by its own text.
- Low-poly or untextured deer (Luv_Kush, chemchamroeun1988, j_mali); a fantasy crow (shaow798).

**The honest gap:** no free source brings a realistic boar, wolf or bird with a full clip set. Three ways, for the user:
1. Native skeletons and clips for boar and wolf (`as_hog`, `as_dog`: real animation made by TaleWorlds) under new
   meshes, and the deer on its own imported rig.
2. WildMesh_3D's paid "Ultimate 3D Animal Pack" (100+ animals with 100+ clips each, on Patreon): a purchase, its
   licence to read first.
3. Our own clips on new skeletons: hand animation, what the lesson says not to do.

## 3. Download list (waiting for the user's yes; nothing downloaded)

Sketchfab downloads need a signed-in account (the standing yes for CC0 batches of 2026-11-24 doesn't get round that:
even the CC0 raven needs the user's sign-in). I create none: the user signs in (in the browser pane or their own
browser), then either downloads the glTF zips into `C:\Users\tjgg2\cwe_asset_sources\sketchfab\<model>\` or lets me
click Download there. Each archive goes into its own folder outside the repo; credits for CC-BY / BY-NC go into
`CREDITS.md` with the assets.

**Batch A, CC0 and CC-BY (7 models, about 252 MB):** elk 5.2, doe 3.1, roe deer scan 28.2, wolf 9.8, taxidermy fox
38.5, raven 147, mallard 19.6.

**Batch B, CC BY-NC (5 models, about 30 MB):** boar 8.9, fox 1.9, rabbit/hare 1.9, pheasant 8.3, and WildMesh's
realistic deer for a white-tailed-to-red-deer comparison 9.1
([DEER - Realistic](https://sketchfab.com/3d-models/3997d669818c4e0d8c8bcafb0a1ae2ee)). Needs the user's yes on
non-commercial terms: fine for a free mod, a problem if the mod is ever sold.

## Not checked

- No in-game picture yet: `huntshots` waits for the compile slot and a valley run.
- The candidates were judged from Sketchfab's previews and figures, not opened: topology, UV layout, texture quality
  at 1k (the elk) and the scans' holes are unknown until downloaded.
- Whether native's own `hare` mesh is good enough (it ships; only its clips were missing).
- Licence pages were read through Sketchfab's API fields and descriptions; the authors' external terms (WildMesh's
  Patreon) were not read.
