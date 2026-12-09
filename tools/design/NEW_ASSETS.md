# New assets: design brief and catalogue

The user asked on 2026-10-18 to "design brand new assets for the game like buildings and animals".

This is the **design** half: what to make, why, and to what spec. The import pipeline (Blender to Bannerlord: meshes,
materials, skeletons, prefabs, LODs, the ModuleData entries) is the world session's spike in
`tools/design/NEW_ASSETS_PIPELINE.md` on `claude/assets-pipeline`.

Concept sheets (blockouts at real scale, rendered headless in Blender 4.4 by `new_assets/blockouts.py` and laid out by
`new_assets/sheets.py`) are in `tools/design/new_assets/`:
- buildings: `watchtower.png`, `chapel.png`, `inn.png`, `watermill.png`, `ferry.png`, `markers.png`;
- animals: `deer.png`, `wolf.png`, `boar.png`.

Rules this brief keeps:
- **Native first.** A new asset is made only where native has nothing a kitbash or a scene cut-out can stand in for
  (WILDERNESS_DESIGN 4 lists what native has). New assets reuse native textures and materials wherever they can, so
  they sit in the world without looking added.
- **Vanilla + War Sails only.** Assets from installed mods (ArtemsHunts' deer, wolves and bears; Norman Armory) are not
  used and not copied. Everything here is made new.
- **Nothing is downloaded** without asking the coordinator: no asset-store packs, no scanned textures.
- Sizes are metres, the ground at z = 0; the human for scale is 1.8 m.

**Status (2026-10-25).** Built as runtime assets (`CalradiaWorldEngine/RuntimeAssets`, the scripts in
`tools/assets/models`, their FBX in `AssetSources`): every building of 1.1 except the motte's terrain stamp (a mesh
stands in), and of 1.3 the bath house, the monastery, the zawiya, the yurt camp (tents), picket lines and signposts;
of 1.2 the workshop prop sets for the wine press, the potter and the tanner (the loom is native's). Placed by the world
builder from `tools/assets/models/placement.tsv` at the next world build. Not built: the workshop room shells and the
owned-house dressing (Towns lane), ruins (WILDERNESS), the Battanian and Sturgian windmills (native's). Animals: the
deer, boar and wolf are imported (the editor, `tools/assets/EDITOR_IMPORT_GUIDE.md`) and ship in
`CalradiaWorldEngine/AssetPackages`; roe deer, fox, bear, birds and the domestic set of 2.3 are not made. Faith (CITIES_1200
decision 2): an Empire domed church, a Vlandian stone church, a Sturgian wooden church, an Aserai mosque with its
minaret, a Nord stave church, a Battanian holy well and a Khuzait sacred site, as runtime assets (`catalogue_d.py`).

---

## 1. Buildings

### 1.1 What the features already need (native gaps, from WILDERNESS_DESIGN 4 and ROADS_DESIGN 6)

| asset | culture variants | gameplay feature | silhouette and size | interior | LOD0 / 1 / 2 / 3 (tris) |
|---|---|---|---|---|---|
| **Timber watchtower** (sheet) | Vlandia (on a mound, plank parapet), Sturgia (log-built, shingle), Nord (shore tower, carved ridge), Battania (lashed poles, thatch) | WILDERNESS watchtowers (100-130), signal chain (Phase D), fort corners, roads' pass towers, ambush scouting (SOCIETY 7) | 4 x 4 m base tapering to 3 m, platform at 8 m (5.2 x 5.2 m), hipped roof to 13 m; a ladder | platform walkable (a guard spot), ladder decor | 5k / 2k / 600 / 120 |
| **Beacon** (fire basket on the tower; free-standing pyre with a guard hut) | all; Nord varða as a log cone | signal fires (WILDERNESS 5.6): lit when a raid or army crosses the frontier | basket 1.2 m on a 5 m pole; pyre 3 m cone | no | 1.5k / 600 / 150 |
| **Wayside chapel and cross** (sheet) | Vlandia (stone, shingle, bell-cote), Sturgia (log chapel, onion cupola), Empire (small basilica, tiles) | ROADS 6 dressing (~120 shrines), hermitages, landmarks, routines (WORLD 1: prayer), messengers' meeting points | chapel 5 x 7 m, 4.2 m walls, ridge 6.8 m, bell-cote 8.8 m; cross 3.4 m on a plinth | yes: one room (altar, benches, candles) as a small interior pocket | 5k / 2k / 500 / 100; cross 300 / 100 |
| **Coaching inn / way station** (sheet) | Vlandia coaching inn (shown), Empire mansio (walled yard, bath house), Sturgia posting house, Battania hall-inn, Khuzait yam station (post house, horse lines). Aserai: native caravanserai kit | WILDERNESS inns (60-70, native's biggest gap), knowledge and rumours (SOCIETY 0-1), messenger relays (SOCIETY 2), night travel (WORLD 8) | hall 16 x 9 m, two storeys (stone ground floor, jettied timber-framed upper), ridge 10.6 m; stable wing 6 x 14 m; yard wall 2.2 m with a gate; a hanging sign | yes: the culture's native tavern interior pocket for the taproom, plus one new "upstairs rooms" pocket per culture | 22k / 8k / 2.5k / 400 |
| **Relay post / alehouse** | Empire mutatio, Vlandia alestake alehouse, Aserai well station, Khuzait minor yam | WILDERNESS relay posts (~40), messengers changing horses | one-storey 8 x 6 m with a lean-to stable; an alestake (a pole with a bush) | taproom only (reuses the tavern pocket at its smallest) | 8k / 3k / 900 / 150 |
| **Watermill** (sheet) | Empire (render and tiles, shown), Vlandia (timber frame, thatch); Battania keeps native's | WILDERNESS mills (80-100); rivers W0 (wheels on river faces); millers' routines | mill house 9 x 7 m, 5 m walls, ridge 8 m; undershot wheel 5 m across in a leat; the native rotating `WindMill` script turns it | optional later (millstones room) | 9k (wheel 1.5k) / 3.5k / 900 / 150 |
| **Vlandian post windmill** | Vlandia | mills on ridges | buck 5 x 4 m on a post, 4 sails 18 m across | no | 6k / 2k / 600 / 120 |
| **Ferry landing** (sheet) | shared; Nord and Sturgia log raft, Aserai reed-and-plank raft | rivers W0 crossings, roads at river gaps, toll points, portage and embark (naval) | jetty 3 x 12 m on piles, raft 5 x 9 m on a rope line, ferryman's hut 4 x 4 m | no | jetty 2k, raft 1.2k, hut 1.5k; half at LOD1, 300 each at LOD2 |
| **Toll booth and barrier** | shared; Empire customs post (stone), others timber | toll points (~25), customs on borders, crime and law (SOCIETY 4: smuggling) | hut 3 x 3 m, a counterweighted pole barrier 6 m | no (a counter at the window) | 3k / 1k / 300 |
| **Roadside markers** (sheet) | Roman milestone (Empire), rune stone (Nord), ovoo (Khuzait), domed tomb / qubba (Aserai), wayside cross (Vlandia), standing stone (Battania), wooden idol (Sturgia) | ROADS 6 dressing (~130 milestones, ~250 cairns), WILDERNESS hill landmarks (~100), the world map's recognition (landmarks you can name) | milestone 2.4 m, rune stone 2.3 m, ovoo 1.6 m cairn + 4.8 m pole with blue khadag cloths, qubba 4 x 4 m with a dome to 4.8 m, idol 2.5 m | qubba door shut | 400 to 3k; LOD1 a third |
| **Motte and palisade kit** | Vlandia motte-and-bailey, Battania hillfort, Sturgia log pogost, Nord ring fort | WILDERNESS forts (20-25, garrisoned) | palisade sections 4 m long, 3.5 m high, gate tower 6 x 5 m, timber keep 8 x 8 m on a terrain-stamped mound | gate tower walkable; keep later | per section 1.2k; gate 6k; keep 12k |
| **Charcoal clamp, beehives, mine mouth, salt pans** | by village produce | working sites (WILDERNESS 3.2, ~120) | clamp 5 m dome of turf with smoke; skeps on a bench; a timbered adit in a rock face; shallow pans 4 x 4 m | no | 1-3k each |

### 1.2 Your properties (SOCIETY 9: properties as real places)

| asset | variants | feature | notes | interior |
|---|---|---|---|---|
| **Town house** | per culture: native's `house_1..3` interiors exist; what is new is the *owned* look | properties (house, household, servant: `Gameplay/Properties`) | an exterior door marker that shows ownership (your banner by the door, a lamp lit when you are in); new **dressing sets** for the native house interiors: a bed with your colours, a strongbox (the stash), a table with letters (SOCIETY 2), a weapon rack (your spare kit) | the native house pockets, redressed |
| **Workshop interiors** (none native: towns show workshops as exterior stalls) | four shared room shells by culture family (Empire/Aserai stone and vault; Vlandia/Battania timber; Sturgia/Nord log; Khuzait felt and timber) x a **prop set per workshop type**: smithy, brewery, wine press, olive press, pottery, tannery, wool weaving, linen weaving, velvet, silversmith, wood workshop | properties: walk into the workshop you own; workers at work (routines, WORLD 1); its stock as goods on shelves | shell 10 x 8 m, 4.5 m to the beams, a street door and a yard door; props reuse native `blacksmith_props`, `bd_smithy_anvil`, barrels, looms where native has them, new ones where not (a wine and olive press, a pottery wheel and kiln, tanning vats, a loom) | yes: a new interior pocket per shell (4), dressed by type at load |
| **Your castle hall** | native lord's halls | properties: a hall you hold | dressing only: your banner hangings, your throne, a court table (`Gameplay/Properties/Court`) | native pockets |

### 1.3 Missing from native altogether

- **Bath house** (Empire): a domed brick building with a furnace, a mansio's or a town's. A healing and rumour spot.
  12 x 8 m. Interior yes.
- **Monastery guesthouse and cell** (Vlandia, Empire, Sturgia): the pilgrim hostels at the 12 passes (WILDERNESS
  hermitages). A cloister range 20 x 20 m. Interior: the refectory.
- **Zawiya** (Aserai): a roadside lodge with a dome and a courtyard; the Aserai hermitage. 14 x 14 m.
- **Steppe yurt camp set** (Khuzait): native's `khuzait_tent_a/b` may be yurts (check in game). If not: a ger 6 m
  across, its lattice and felt, a cart-yurt, horse lines. For camps, the yam station and herders' camps.
- **Picket lines and hitching rails**: every camp, inn and fort ties horses somewhere. Small, shared, 600 tris.
- **Signposts with readable boards** (ROADS 6): a post with arrowed boards whose text is a decal (the place names in
  the culture's script style). Shared; 400 tris + decal.

---

### 1.4 The editor-imported versions: where their materials differ

The buildings of `tools/assets/editor/buildings_import.txt` (the faith set, the chapels, catalogue_c) go through the
Modding Kit editor as well (`tools/assets/models/README.md`, "For the editor import"). The editor loads Native alone, so
a material that only War Sails (NavalDLC) has can't be bound there: the editor files take the key's first native
fallback instead (`tools/assets/models/native_editor_materials.txt`, from a scan of all 151 Native packages). The
runtime versions (RuntimeAssets JSON) keep the first choice, so where both can be seen the two differ only here. Once
the pack carries a building, the game shows the editor version (`assets_editor_meshes`); the eye check compares the
two by turning that off.

| surface | runtime (first choice) | editor version | buildings |
|---|---|---|---|
| lead sheet on the domes | `hull_plate_lead` | `roof_normal` | church_empire |
| log walls | `nord_log_wall_lvl2_mat_noparallax` | `plank_c_trunk` | church_sturgia, chapel_sturgia |
| Nord shingle / board roofs | `roof_wood_nord_a` | `plank_b2` | church_sturgia, church_nord, chapel_sturgia, watchtower_nord, toll_booth, windmill_vlandia |
| carved Nord trim, dragon heads | `wood_nord_detail_a` | `interior_wood_a` | church_sturgia, church_nord, chapel_sturgia, watchtower_nord |
| Sturgian boarding | `sturgia_wall_a` | `plank_b2` | chapel_sturgia |
| moss and palm fronds | `moss_b_mat` | `moss_wall_a` | mosque_aserai, holy_well_battania, beacon_varda, alehouse_vlandia, charcoal_clamp, zawiya_aserai, monastery_vlandia, monastery_empire |
| ropes, cloth lines | `ship_ropes_a` | `bd_fabric_a` | shrine_khuzait, beacon_varda, alehouse_vlandia, well_station_aserai, animal_mill_aserai, mine_mouth, olive_press |

(`moss_b_mat` and `sturgia_wall_a` are in no materials package of Native or War Sails either, so the runtime may already
fall back to `moss_wall_a` and `planks_nord_a`; every other material is the same in both versions.)

## 2. Animals

### 2.1 What native has

**Skeletons and action sets shipped with the game** (Native and SandBox ModuleData, monsters.xml / action_sets.xml):

| skeleton | action set | monster today |
|---|---|---|
| horse | `as_horse`, `as_horse_2` | horse, horse_2, mule |
| camel | `as_camel` | camel |
| cow | `as_cow` | cow, cover_cow |
| hog | `as_hog` | hog, with its sound class named "boar" |
| sheep | `as_sheep` (`sheep_skeleton_01`) | sheep |
| goose | `as_goose` | goose |
| chicken | `as_chicken` | chicken |
| dog | `as_dog` | none |
| cat | `as_cat` | none |
| hare | `hare` (commented out in 1.5.5; its clips ship in no package) | none |

Notes:
- Dog and cat have action sets but no monster entry. Native defines them, but nothing spawns them. The hare's set is
  commented out and its clips are missing: a hare on it crashed the 2026-10-24 playtest (`tools/assets/animals/hare`).
- Deer, wolf, bear and boar skeletons exist only in installed mods (ArtemsHunts). They are not ours to use.

Wildlife today (`Gameplay/Wildlife/WildlifeLogic`, battle_settings `wildlife=1`):
- village herds (sheep, cows, hogs, geese and hens), steppe horse herds, desert camels, bird flocks over forest;
- herd grazing, wandering and flight by species;
- hunting and butchering with Scouting and Bow XP;
- a village's beasts count as the herders' (theft).

It waits for: hares and dogs (a monster definition needs their bone names; `play:wildlife` writes
`hare_skeleton_bones.txt`), wolves, deer and boar (assets), and AI hunters.

### 2.2 New wildlife

| animal | where | behaviour (WildlifeLogic and hunting hooks) | native skeleton to share | size | sounds | LOD0 / 1 / 2 / 3 |
|---|---|---|---|---|---|---|
| **Red deer** (sheet) | forest edges, highlands (Vlandia, Battania, Sturgia) | herds of 3-8 at dawn and dusk; flight range 60 m, bolt together; stags bell in autumn (rut); hunted with bow and javelin; royal forests make it poaching (hunting lodges) | **horse**, scaled by skeleton_scales (body 0.75, longer neck, thinner legs); the horse's walk, trot, gallop and rear read as a deer's at distance; antlers a separate mesh on the head bone (seasonal: shed in spring) | 1.2 m at the shoulder, ~2 m long | horse snorts pitched up (native); new: the stag's roar, the alarm bark | 6k / 2.5k / 800 / 200 |
| **Roe deer** | woods of all temperate cultures | pairs and trios; flight range 40 m; the commonest game | horse, scaled 0.55 | 0.75 m | as red deer, higher | 4k / 1.5k / 500 / 150 |
| **Wild boar** (sheet) | oak and beech forest (Vlandia, Battania, Empire) | sounders of 2-6; root and wallow; flight first, then a **charge** when hit or cornered (a new WildlifeLogic state: a scripted run at the attacker with a gore blow); a dangerous noble's hunt | **hog** (and its native "boar" sound class) | 0.9 m at the shoulder, 1.5 m long | native boar grunts and squeals | 5k / 2k / 600 / 150 |
| **Grey wolf** (sheet) | forest and hills (Sturgia, Battania, Vlandia, Khuzait steppe edges) | packs of 3-7; **stalk** a lone or weak traveller at 40-80 m, attack the lone, the wounded and livestock, flee from groups and fire; at night more bold. New states: stalk, rush, retreat. A village bounty for pelts. A night-travel risk the camp's fire and watch keep off (WORLD 6, 8) | **dog** (native `as_dog`), scaled 1.3 | 0.8 m at the shoulder, 1.4 m | new: howl (at night, a pack calling), growl, yelp | 5k / 2k / 600 / 150 |
| **Red fox** | everywhere temperate | singly; flight range 50 m; takes hens from villages at night (a small loss); pelts | **dog**, scaled 0.6 | 0.4 m | new: bark, scream (at night) | 3k / 1k / 300 / 80 |
| **Hare** | fields and steppe | singly; zig-zag flight at 25 m; coursing with dogs | native **hare** mesh on `hare_skeleton`; native's hare set, item and clips are commented out or absent in 1.5.5, so our own `cwe_hare` set and ten clips (staged: `tools/assets/animals/hare`) | 0.3 m | native has none: a squeal | 1.5k / 600 / 200 |
| **Brown bear** | deep forest and mountains (Sturgia, Battania, Nord) | singly; avoids people, **stands and charges** when surprised close (within 15 m) or with cubs; rare; a famous hunt | **none fits.** It needs a new skeleton and a small action set (walk, run, stand, swipe, die): the costliest animal here. Do it last | 1.1 m at the shoulder, 2.4 m standing | new: roar, huff | 8k / 3k / 900 / 200 |
| **Birds of prey** (eagle, hawk) | hills and steppe (Khuzait: hunting eagles) | circling overhead (an entity on a path with a wing flap animation: no skeleton or agent); a falconer's hawk on the arm as a lord's prop | no agent: a rigid mesh with two wing bones, or a vertex-animated mesh | 2 m wingspan | screech | 1.5k / 500 |
| **Fish in rivers** | rivers W0, lakes | no agents: a jumping-fish particle and ripples at fishing spots; **fishing** at a spot with a rod or net gives fish goods (WORLD camp food) | none | — | splash | particles |
| **Waterfowl** (ducks, herons) | river banks and marshes | flocks that lift when approached (like the bird flocks); herons stand at the shallows | ducks: the native **goose** skeleton scaled 0.6; herons: a rigid mesh | 0.4 m; heron 1 m tall | quack; heron croak | 2k / 800 |

### 2.3 New domestic animals

| animal | where | use | skeleton | notes |
|---|---|---|---|---|
| **Goat** | Aserai, Empire uplands, Battania | village herds by produce; goatherds' camps (shielings) | **sheep**, scaled; horns as a mesh | 2.5k LOD0 |
| **Ox with a yoke** | all farming villages | plough and cart teams (routines: carts on the roads, WORLD 1 and 5) | **cow** | yoke prop; a team pulls a `bd_cart` |
| **Dog** | everywhere | village dogs (bark at strangers: recognition, SOCIETY 3), shepherds' dogs with the flocks, hunting hounds with a lord | native **dog** (needs a monster entry, as for the hare) | the native dog mesh if one ships with the skeleton; otherwise new, 3k |
| **Cat** | towns, taverns | dressing in the tavern and house pockets | native **cat** | 1.5k |
| **Yak** | Khuzait highlands | herds; pack animals for the yam | **cow**, scaled, long hair | 5k |
| **Donkey** | Aserai, Empire | carts, water carriers | native **mule** (an unmountable variant) | a smaller texture variant |
| **Pigeons** | town squares, castles (dovecotes) | dressing; a pigeon post for SOCIETY 2 (letters) | rigid flock entity | 300 each |
| **Bees** | villages with honey | beehives (working sites) | particle | — |

---

## 3. Art direction

Match native Bannerlord so a new asset can't be told from native at a glance.

**Poly budgets** (triangles; native buildings run 10-30k at LOD0, props 1-5k, horses about 10k):

| class | LOD0 | LOD1 | LOD2 | LOD3 / far |
|---|---|---|---|---|
| large building (inn, fort keep, monastery) | 15-25k | 6-9k | 2-3k | 300-500 or the far-model impostor (the world's far tier) |
| medium building (chapel, mill, tower) | 5-10k | 2-4k | 600-900 | 100-150 |
| small structure (marker, booth, raft) | 0.4-3k | a third | 100-300 | none |
| animal | 3-8k | 1-3k | 300-900 | 80-200 |

LOD distances follow native's prefab LOD settings. The open world's far tier replaces whole settlements beyond ~1.5 km,
so wilderness buildings need a LOD3 that holds its silhouette to about 1 km.

**Texel density:**
- buildings 512 px/m on tiling and trim-sheet materials (native's 2k tiling sets at 4 m);
- unique props and animals 1024 px/m;
- terrain-contact surfaces use native's vertex-colour blend to the ground (moss, mud, dust) so the foot of a wall
  matches the terrain layer under it.

**Materials:**
- Reuse native's tiling sets first, and new atlases only where native has none: wood planks, logs, shingle, thatch,
  plaster and timber-frame trim, culture stone walls, tiles, Aserai plaster, felt for yurts.
- Native's standard shader (pbr) with its detail normal map and vertex-colour weathering.
- No new shaders: the doorway work showed that the material flags native exposes (self-illumination, parallax) are
  what we can rely on.

**Palette** (desaturated, warm, sun-bleached; the concept sheets use it):
- timber `#5C402A`, dark timber `#38261A`;
- plaster `#CCBD9E`, Aserai white `#E0DBCC`;
- stone grey `#8C877D`, warm stone `#A8947A`;
- thatch `#A88C52`, tile `#9E5233`, shingle `#4D4238`;
- culture accents: Vlandia red, Battania green, Sturgia blue-grey, Khuzait blue (khadag), Aserai ochre, Empire purple.

**Weathering:**
- Everything is used. Damp and moss at the foot of walls and the north sides.
- Soot above doors and chimneys; worn paths at doorways (decals).
- Sun-bleached roofs in the south (Aserai, Empire).
- Snow-load sag on Sturgian roofs; salt and tar on Nord shore timber.

**Culture motifs** (carry them in trims and small props, not in big shapes):

| culture | motifs |
|---|---|
| Empire | red tile, arches, columns, mosaic and opus spicatum brick, purple hangings |
| Vlandia | timber frame, shingle and thatch, pointed arches, heraldic shields, the wayside cross |
| Sturgia | logs with notched corners, carved window frames, onion cupolas, shingle, birch |
| Battania | round forms, wattle, thatch to the ground, knotwork carving, standing stones |
| Khuzait | felt, lattice, horse-hair standards (sulde), ovoo cloths, painted doors |
| Aserai | white plaster, domes, courtyards, latticework (mashrabiya), palm timber, tiles in blue and green |
| Nord | dragon-headed ridge ends, turf roofs, longhouse curves, rune carving, tarred timber |

---

## 4. Priority order (gameplay value per effort)

Value comes from how many features use an asset and how visible it is; effort is modelling plus rigging plus scripting.

| # | asset | value | effort | why first |
|---|---|---|---|---|
| 1 | **Coaching inn / way station** (5 cultures) | very high: inns are the hub of rumours, messengers, rest and night travel; 60-70 placed | high (a large building x 5; interiors reuse native tavern pockets) | the biggest native gap that the most features use |
| 2 | **Roadside markers** (7 small pieces) | high: the roads and the traveller's map's landmarks; hundreds placed | low | small, cheap, everywhere |
| 3 | **Timber watchtower + beacon** (4 variants) | high: frontiers, signal chains, forts, scouting | low-medium | a kitbash stands in today but reads poorly |
| 4 | **Wolf** (dog skeleton) | high: a real threat on the road and at night, which night travel and camps need | medium (mesh + a scaled native skeleton + new behaviour states) | gives the wilderness danger |
| 5 | **Red deer / roe deer** (horse skeleton) | high: hunting's main game; life at forest edges | medium | hunting exists already; this fills it |
| 6 | **Wild boar** (hog skeleton) | medium-high: the dangerous hunt | low-medium (the hog rig and the boar sounds are native) | cheapest new animal |
| 7 | **Wayside chapel** (3 variants) | medium-high: roads, routines, pilgrims, meeting points | medium | |
| 8 | **Workshop interiors** (4 shells + 11 prop sets) | medium-high: owned workshops become places | high | after properties are in play |
| 9 | **Ferry landing + toll booth** | medium: rivers W0 and tolls | low | with rivers W0 |
| 10 | **Watermill + post windmill** | medium: village life and rivers | medium | with rivers W0 |
| 11 | **Hare, fox, dog, cat, goat, ox, yak, donkey** | medium: life and dressing | low each (native skeletons) | monster entries and meshes |
| 12 | **Motte and palisade kit** | medium: forts | medium | native palisades stand in |
| 13 | **Birds of prey, waterfowl, fish** | low-medium: atmosphere, fishing | low | |
| 14 | **Bath house, monastery, zawiya, yurt camp** | low-medium | high | later wilderness phases |
| 15 | **Brown bear** | medium (a famous hunt) | very high (a new skeleton and action set) | last |

---

## 5. Concept sheets: what they show

Blockouts only: proportions, silhouette and material zones at true scale, next to a 1.8 m figure. They are not the
final meshes.

| sheet | blockout |
|---|---|
| `watchtower.png` | the Vlandian variant: 4 braced posts, platform at 8 m, hipped roof, ladder, the beacon's fire basket |
| `chapel.png` | the Vlandian chapel with a bell-cote and the wayside cross |
| `inn.png` | the Vlandian coaching inn: stone ground floor, jettied timber-framed upper floor, thatch, stable wing, walled yard, gate, sign |
| `watermill.png` | the Empire watermill: tiled mill house, undershot wheel in a stone leat |
| `ferry.png` | jetty on piles, cable raft on its rope, ferryman's hut |
| `markers.png` | Roman milestone, rune stone, ovoo with khadag cloths, Aserai qubba |
| `deer.png` | red deer stag with antlers |
| `wolf.png` | grey wolf |
| `boar.png` | wild boar with hump and tusks |

To re-render them, in two steps:

```
"C:\Program Files\Blender Foundation\Blender 4.4\blender.exe" --background --factory-startup --python tools/design/new_assets/blockouts.py -- <renders dir>
python -I tools/design/new_assets/sheets.py <renders dir> tools/design/new_assets
```

## 6. Open questions for the user

1. Which cultures first for the inn? Recommended: Vlandia and Empire (the most road kilometres), then Sturgia and
   Battania; Aserai uses native's caravanserai kit.
2. Wolves attacking the player: on by default, or a setting? Recommended: on, packs only, never inside settlements.
3. Bears: in scope given the cost (a new skeleton)? Recommended: last, after everything else.
4. Who makes the meshes: by hand in Blender from these blockouts, or AI-assisted? Either way, nothing is downloaded
   without asking.
