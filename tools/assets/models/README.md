# New assets: production models

These are scripted, reproducible production models for the top items of `tools/design/NEW_ASSETS.md`, made in
Blender 4.4 headless. The import side (runtime JSON, the editor route) is the pipeline spike:
`tools/design/NEW_ASSETS_PIPELINE.md` on `claude/assets-pipeline`, by the world session. This folder is ours; the
pipeline's files sit next to it in `tools/assets/`.

| model | script | LOD0 / 1 / 2 / 3 triangles | collision | anchors |
|---|---|---|---|---|
| Vlandian watchtower | `watchtower_vlandia.py` | 2688 / 2148 / 540 / 172 | 120 tris (boxes) | ladder_bottom, ladder_top, sp_guard_1/2, beacon_fire, lookout_view |
| Vlandian coaching inn | `inn_vlandia.py` | 2588 / 1892 / 584 / 264 | 180 tris | passage_taproom, passage_rooms, sign, gate, sp_innkeeper, sp_stablehand, sp_guest_bench, sp_horse_1-5, use_trough, sp_cart |
| Red deer (horse_skeleton) | `animal.py deer` | 4442 / 1776 / 532 / 332 | the rig's | antlers on `horse_head` |
| Grey wolf (dog_skeleton) | `animal.py wolf` | 2818 / 1126 / 337 / 84 | | |
| Red fox (dog_skeleton) | `animal.py fox` | 3398 / 1358 / 407 / 101 | | |
| Wild boar (hog_skeleton) | `animal.py boar` | 2976 / 1190 / 356 / 234 | | tusks on `hog_head_joint` |

The animals are rigged and skinned base meshes: proportions, a clean skin and deterministic weights on the native rig.
They are not sculpted or textured. A sculpt pass (fur volume, faces, hooves and paws) and textures are still to do in
Blender, then the editor import. The sheet `out/new_assets_models_sheet.jpg` shows all six.

**The rest of the set** is in `catalogue.py` and `catalogue_b.py`. Each builds by name or by group: `inns`, `towers`,
`roadside`, `fences`, `trade`, `fort`, `camp`, or `all`.

| group | assets (`cwe_*`) |
|---|---|
| inns | `inn_empire` (a mansio round a court: colonnade, arched gate, domed bath), `inn_sturgia` (a log posting house with a gallery), `inn_battania` (a hall-inn in a round enclosure), `inn_khuzait` (a yam station: post house, two gers, horse lines, sulde) |
| towers | `watchtower_empire` (a stone burgus with a gallery), `watchtower_sturgia` (a log crib and a stage), `watchtower_battania` (a round broch-like tower), `watchtower_khuzait` (a pole lookout with a felt canopy) |
| roadside | `watermill_empire`, `watermill_vlandia`, `chapel_vlandia`, `chapel_sturgia` (onion cupola), `chapel_empire` (apse), `ferry_landing`, `milestone_empire`, `runestone_nord`, `ovoo_khuzait`, `qubba_aserai`, `wayside_cross_vlandia`, `standing_stone_battania`, `idol_sturgia` |
| fences | 4 m sections that chain (`chain_left` / `chain_right` at x = +-2): `fence_wattle`, `fence_plank`, `fence_rail`, `fence_drystone`, `fence_hitching`; and `signpost` (anchors `board_1-3` for the name decals) |
| trade | `trading_post` |
| fort | `fence_palisade`, `palisade_corner`, `gate_tower`, `timber_keep`, `motte` (a mesh stand-in for a terrain stamp) |
| camp | `tent_vlandia`, `tent_pavilion`, `tent_battania`, `tent_sturgia`, `tent_khuzait`, `tent_aserai` |

**The third part** (`catalogue_c.py`, 2026-10-25): the NEW_ASSETS pieces the first two left, by group:

| group | assets (`cwe_*`) |
|---|---|
| beacons | `beacon_pyre` (a crib pyre in a stone ring, the watchman's hut: Battania's hill fire and the default), `beacon_varda` (the Nord log cone on a cairn) |
| towers | `watchtower_nord` (the shore tower: tarred posts, crossed dragon-head bargeboards) |
| relay | `alehouse_vlandia` (the relay post: alestake, lean-to stable), `relay_empire` (the mutatio: portico, stable range), `well_station_aserai` (well and shaduf, palm shade) |
| tolls | `toll_booth` (timber), `toll_empire` (dressed stone); the pole stands raised (wilderness.py puts tolls beside the road, not across it); `barrier_pivot` anchors a moving barrier later |
| mills | `windmill_vlandia` (the post mill) and `windmill_sails` (its sails: a moving part), `animal_mill_aserai` (a donkey-walked mill in a mud-brick yard) |
| work | `charcoal_clamp`, `beehives`, `mine_mouth`, `salt_pans`, `olive_press` (wilderness.py's logging, mine, salt_works and olive_press sites; the hives stand by the hermitages) |
| special | `bath_house_empire`, `monastery_vlandia`, `monastery_empire` (20 m cloisters: no site kind of their own yet), `zawiya_aserai` (the Aserai hermitage) |
| huts | `clochan_battania` (the beehive cell: Battania's island_cell hermitage) |
| props | `prop_wine_press`, `prop_pottery` (wheel and kiln), `prop_tanning_vats`: for the Towns lane's workshop interiors |

**Wayside carpentry** (`carpentry.py`, 2026-11-28, R-127 asset 8; no Blender: `python -I tools/assets/models/carpentry.py
CalradiaWorldEngine/RuntimeAssets`): `wayside_cross_oak`, `wayside_cross_plain`, `signpost_oak`, `signpost_post`,
`signpost_arm`, `notice_board_timber`. Chamfered timbers with the grain along each piece, end grain, pegs, nails, pinned
sheets. They replace `wayside_cross_vlandia` and `signpost` behind `--wayside-carpentry` and two game switches:
`tools/design/VALLEY_WAYSIDE_CARPENTRY.md`. Tests: `test_carpentry.py`; pictures: `carpentry_scene.py`.

**Faith** (`catalogue_d.py`, CITIES_1200 decision 2, the user 2026-10-25: our own churches, mosques and minarets per
culture; native has only `empire_house_shrine_a`): `church_empire` (cross-in-square, lead dome on a drum, apses,
narthex; 13 x 19 m), `church_vlandia` (Romanesque: nave, chancel and apse, a 26 m west tower and spire, south porch;
36 m long), `church_sturgia` (log nave, onion cupola, altar box, refectory with a belfry, porch), `mosque_aserai` (prayer
hall with the mihrab dome, arcaded court with a fountain and palms, a 30 m square minaret; 30 x 29 m), `minaret_aserai`
(the mosque's minaret on its own, 6.6 m square, 31.7 m, for the skylines; 832 / 264 / 120 / 36 triangles), `church_nord`
(stave church: stacked roofs, dragon heads, roof turret, round apse), `holy_well_battania` (well-house, rag tree, cross
slab, ring wall), `shrine_khuzait` (great ovoo with cloth lines, deer stones, offering table, stone figures). Placed by
the cities lane in its towns (CITIES_1200 4); doors toward -y, anchors `passage_church` / `gate`, `bell`,
`sp_priest` / `sp_imam` / `sp_muezzin`.

**For the editor import** (`catalogue.py <out> <names> --editor=CalradiaWorldEngine/AssetSources`,
`assetlib.write_editor_fbx`): `AssetSources/<name>/<name>.fbx` in native's naming, read from Native's packages: the mesh
`<name>` with its LODs `<name>.lod1-3` (one object per LOD, every material on it), the physics body `bo_<name>` from the
hull, native material names (a white vertex colour layer for the shaders' weathering), engine space (import with unit
m, Z-up off, physics shapes on; `tools/assets/editor/README.md`). Once the pack has a building, the game places its
meta mesh and body (CustomAssets, `assets_editor_meshes`); until then the runtime JSON mesh stands in, as now.

Native first, so not made: the Sturgian and Battanian windmills (`sturgia_windmill_a` with `sturgia_windmill_fan_a_open`,
`battania_windmill`), huts (`hut_a..d`), the loom (`bd_weavery_loom_a`).

Two runtime extras, read by `CustomAssets.cs` (each behind its switch, on in the shipping profile):
- **moving parts** (`assets_moving_parts`): an asset's `moving` list names another runtime asset, the anchor it hangs
  on, an axis in that anchor's frame and a speed in turns a minute; the post mill's sails turn at 9 rpm within 800 m of
  the player.
- **effects** (`assets_effects`): an anchor `fx_<kind>` gets a native prefab: `fx_smoke` the flue smoke
  (`prt_smoke_flue_tall`), `fx_smoulder` a clamp's smoke (`prt_outdoor_smoke_medium`), `fx_bees` and `fx_well` the
  native ambient sounds (`detail_beehive_sound`, `detail_well_sound`).

Two of them turn to the builder's conventions:
- the ferry's origin is its landing, with the water at -y;
- the watermills' wheel hangs over the water at the +x edge.

**Placement:** `placement.py` writes `placement.tsv` for the world builder's wilderness wiring (`tools/world/wild_build.py`
on `claude/assets-pipeline`). Its columns are kind, culture, template, piece, asset, dx, dy, dyaw_deg, flags.
- kind and template are wilderness.py's; the ferry sites are roads.py's.
- There is one row per piece of a composite: an inn and its hitching rails; a fort's motte, keep (`dz=5` on the motte),
  palisade ring and gate; a camp's tents.
- Fence runs are emitted section by section.
- `nonav` marks collision-only pieces (fences, palisades, gates, signposts, small markers), so a site's navmesh
  obstacle (the union of its other pieces) leaves yards walkable.

Run (any model; `--no-render` skips the Cycles renders):

```
"C:\Program Files\Blender Foundation\Blender 4.4\blender.exe" --background --factory-startup --python tools/assets/models/watchtower_vlandia.py -- tools/assets/models/out
"C:\Program Files\Blender Foundation\Blender 4.4\blender.exe" --background --factory-startup --python tools/assets/models/animal.py -- deer tools/assets/models/skeletons_dump.json tools/assets/models/out
```

`CWE_SAMPLES=24` renders faster drafts.

## Buildings (`assetlib.py`, `render.py`)

- **Parts on native materials, by name.** The game textures them. Each part names a native material with fallbacks,
  all taken from native prefabs' material overrides:

  | part | native material | fallbacks |
  |---|---|---|
  | rubble stone | `stone_wall_2a_noparallax` | `stone_wall_2a`, `natural_stone_wall_noparallax`, `empire_wall_b` |
  | dressed stone | `stone_wall_new_b` | |
  | planks | `plank_b2` | |
  | dark beams | `interior_wood_a` | |
  | logs | `plank_c_trunk` | |
  | plaster | `stucco_9` | |
  | thatch | `thatched_roof_b` | |
  | tiles | `roman_roof` | |
  | iron | `crude_iron` | |

  UVs are box-projected at each material's repeat: 1.5 m for planks, 2 m for beams, logs and tiles, 3 m for stone,
  plaster and thatch. The world session's `native_materials.tsv` (the meshdump, coming) will confirm the names and
  give the textures' real sizes.
- **Authored LODs, not decimated.** Each piece carries the LOD range it is in. Small parts drop out level by level
  (braces, rungs, props, joist ends), and coarse stand-ins come in at LOD2-3 (a deck slab for the planks, plain walls
  for walls with openings).
- **Collision: boxes only.** The hull covers posts, platform, parapet, walls and roofs. Agents walk on the tower's
  deck; the ladder is decor.
- **Anchors** are named empties in the FBX and `anchors` in the JSON:
  - `passage_*`: the door to an interior pocket (the inn's taproom: the Vlandian tavern scene; its rooms: a new pocket);
  - `sp_*`: people's and horses' spots;
  - `use_*`: use points;
  - others for the beacon's fire and the sign.
- **Foundations sink 1 m** below z = 0, so a building sits on a slope (the runtime sets z to the lowest terrain under
  the footprint).
- **Outputs** (`out/`):
  - `<name>.fbx`: per LOD and material objects `<name>_lod<k>_<key>`, `<name>_collision`, the anchor empties; metres,
    Z up. For the editor's import into `AssetSources/<name>/`.
  - `<name>.json`: the runtime asset, schema v1 of NEW_ASSETS_PIPELINE plus `lods: [{dist, parts}]` (LOD1-3 from
    40 / 120 / 400 m) and `anchors: [{name, x, y, z, yaw}]`, as agreed with the pipeline session.
  - `<name>_beauty.jpg` and `<name>_lod0..3.jpg`.
- **Renders** use procedural stand-ins in the art direction's palette (stone blocks, plank seams, plaster with damp at
  the foot, thatch streaks, tile rows). Native textures sit in the game's tpac packages, which we don't unpack and may
  not download a reader for. The renders show the model, its material zones and its UV scale; in game the native
  materials replace them.

## Animals (`animal.py`, `render_animal.py`, `skeletons_dump.json`)

**Superseded (2026-10-24):** the game's deer, boar and wolf are now `tools/assets/animals/build_animals.py`'s
(`cwe_deer`, `cwe_boar`, `cwe_wolf` in `AssetSources`); these four base meshes left `AssetSources`. The dump below
is still the rig source.

1. **The native rig, bone for bone.**
   - `play:skeletons` (AutoTestPlay, branch `claude/new-assets-models`) dumps 10 native skeletons into
     `skeletons_dump.json`: horse, dog, hog, sheep, cow, hare, cat, camel, goose and chicken. For each bone it records
     the name, the parent, and the local and entity rest frames.
   - The armature is rebuilt from those frames with the native names and parents.
   - Native bones run along their frame's **s** axis (27 of 31 parent-to-child links vote for it on the horse).
     Blender's bone Y is put on s and Z on u, so each Blender rest matrix is the native frame with its axes permuted:
     Blender (X, Y, Z) = native (-f, s, u).
   - The JSON records this mapping (`bone_axes`). The FBX export uses Blender's default bone axes, so the editor import
     must keep the mapping. See "To check in the editor".
2. **The body** is a skin-modifier mesh grown along the bones:
   - per-species radii by native bone name;
   - extensions where the native rig stops short: the deer's skull and muzzle forward of `horse_head` (the head bone
     sits at the poll), its ears, and the wolf's and the fox's muzzle;
   - one subdivision;
   - rigid parts on the head bone: the deer's antlers, the boar's tusks.
3. **Weights are deterministic.** Each vertex goes to its two nearest skinned bone segments, by inverse distance to the
   fourth power; rigid parts are 100 % on the head. Bone heat failed silently on these meshes (966 vertices
   unweighted). Bones without skin (the dog's tongue and mouth corners) take no weight.
4. **LODs** are decimated copies with their weights. LOD3 leaves the antlers and tusks out.
5. **Proportions:** `<name>_scales.xml` is a `skeleton_scales` entry that turns the native animal into this one:
   - deer: 0.78 overall, neck 0.92, head 0.85, tail 0.5;
   - wolf: dog x 1.3;
   - fox: dog x 0.62;
   - boar: hog x 1.0, the hump 1.06.

   The beauty render poses the rig with those scales, next to a 1.8 m figure.
6. **Outputs:**
   - `<name>.fbx`: the armature and LOD0-3, native bone names; for the editor's skinned-mesh import;
   - `<name>.json`: bones, LOD triangles, weights, the bone-axis mapping;
   - `<name>_scales.xml`;
   - `<name>_beauty.jpg`.

## Verified (2026-10-18)

- **Materials:** the world session's meshdump (`tools/assets/native_materials.tsv` on `claude/assets-pipeline`:
  2,357 materials from 13,591 native meta meshes) has all eight materials the buildings use, with their mesh counts:

  | material | meshes |
  |---|---|
  | `stone_wall_2a_noparallax` | 435 |
  | `stone_wall_new_b` | 362 |
  | `plank_b2` | 364 |
  | `interior_wood_a` | 521 |
  | `plank_c_trunk` | 755 |
  | `stucco_9` | 118 |
  | `thatched_roof_b` | 127 |
  | `crude_iron` | 127 |

  `roman_roof` (texture `roof_d`) and `ground_soil_b` are there too. The rope and cloth keys (`rope_pile_baked_material`,
  `fabric`) are not; no model uses them yet, so pick listed materials before using them.
- **In game** (the world session's test, 14:29, both placed outside Epicrotea):
  - every material resolved;
  - the LODs and hulls loaded as written: the inn 8 meshes, 2588 / 1892 / 584 / 264, a 180-triangle hull; the tower
    5 meshes, 2688 / 2148 / 540 / 172, a 120-triangle hull;
  - the runtime reads `lods` and `footprint`; anchors are ignored for now;
  - the assets are copied into `CalradiaWorldEngine/RuntimeAssets` and `AssetSources` on `claude/assets-pipeline`
    (c1393e6).

## To check in the editor or in game

- **Buildings in game:** copy `out/<name>.json` to `CalradiaWorldEngine/RuntimeAssets/` and place it with the
  pipeline's `place_assets.py`. Check:
  - that the native material names resolve (the runtime falls back down the list);
  - the UV scale against the real textures;
  - that LODs swap at the given distances, once the runtime reads `lods`.
- **Animals in the editor:** import the FBX into `AssetSources/<name>/` and bind it to the native skeleton by name.
  Check:
  - that the bind pose matches, so the bone-axis mapping above holds;
  - the skin under the native walk and gallop cycles: knees, the neck at full stretch, the deer's antlers in a rear;
  - the `skeleton_scales` entry's syntax against the game's `skeleton_scales.xml`.

  Then create:
  - a monster entry per animal on the native action set (`as_horse` for the deer, `as_dog` for the wolf and fox,
    `as_hog` for the boar);
  - an item with the new mesh, as for a horse;
  - textures, which must come with the editor import: fur, antler, hoof.
- **Not done:** the sounds (NEW_ASSETS.md 2.2: a roar, a howl, barks) and the new behaviour states (wolf stalk and
  rush, boar charge) belong to WildlifeLogic, not the models.
