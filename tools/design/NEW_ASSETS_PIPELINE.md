# New assets: the pipeline (spike, 2026-10-18)

User request: "design brand new assets for the game like buildings and animals". This is the pipeline spike: how a
model made by us gets into the world as a native-looking asset, without a person clicking through the editor. The art
and design brief is another session's.

## Answers

1. **Headless import into a native asset (tpac): no.** The official path is the Modding Kit editor's Resource
   Browser, and it has no command-line or batch switch. **A headless pipeline that ends in the game: yes.** It builds
   the meshes at runtime from our own files, with native materials and collision. The watchtower below is the proof.
2. **Watchtower end to end:** Blender, headless, writes our mesh file. The runtime builds it, textures it with native
   materials, gives it collision and a navmesh blocker, and places it. The screenshot is at the end of this file.
3. **Animals:** native skeletons and action sets cover horse, camel, cow, sheep, hog, goose, chicken, dog and cat. Wolf,
   boar or deer can reuse a skeleton (dog, hog, horse with bone scales) with a new skinned mesh. Skinned meshes need
   the editor's FBX import. Runtime meshes can only be rigid parts on bones.

## 1. How native assets are made, and what we can drive

**The editor's import (official).**
- The Modding Kit editor is `bin\Win64_Shipping_wEditor\Bannerlord.exe` with the editor flag. It is the same engine
  with Qt tools: libfbxsdk, nvtt and ispc_texcomp for texture compression, embree.
- Source files go in `Modules\<module>\AssetSources\`: `.fbx` for meshes, physics bodies, skeletons and animations,
  plus `.png` / `.tga` textures.
- The Resource Browser finds new or changed files. It has a modification checker
  (`rglResource_modification_checker`, "Scan all items for modifications and reimport") and a **"Discovered Files for
  Import"** dialog with Check all and Import buttons.
- An import writes one `.tpac` per resource into `Modules\<module>\Assets\`, for example `<name>_geo.tpac`,
  `<name>_mtl.tpac` and `<name>_tex.tpac`. The installed mods show this layout (e.g. `Rus Helmets OSP`).
- `Publish module` then packs these into `AssetPackages` / `EmAssetPackages` for distribution. Native ships only the
  published packages: 151 `.tpac` files, 19 GB.
- The FBX importers inside the editor (from its strings) are `rglFBX_mesh_importer`, `rglFBX_body_importer` (physics
  shapes, "Import Body as Navigation Mesh"), `rglFBX_skeleton_importer`, morph and skeletal animations,
  `rglFBX_sdf_importer` and `rglTRF_importer`.

**What can be scripted.**
- The editor's command line has `/suppress_message_boxes`, `/open_scene`, `/editor_only`, `/scene` and a few more. It
  has no import switch.
- Managed code can call `Utilities.CheckResourceModifications()` and `Utilities.CheckIfAssetsAndSourcesAreSame()` from
  TaleWorlds.Engine. Our module's C# also loads in the editor, so a hook could open the check. The selection and
  import still happen in the Qt dialog.
- Smallest set of clicks, by the strings (not run in the editor yet):
  1. Open the editor with the module.
  2. Resource Browser → the "Discovered Files for Import" prompt → **Check all → Import**. Each FBX may show its import
     settings dialog → OK.
  3. Save (Ctrl+S).
  4. To ship it: Publish module.
- Qt widgets are exposed to Windows UI Automation, so a PowerShell UIA script could press those buttons. That is
  unproven and fragile. Kept as an option for skinned meshes, which have no runtime route.
- **Writing `.tpac` ourselves:** the format is TaleWorlds' own and has no documentation in the game. Community readers
  exist (TpacTool), but we can't download them without asking. Not attempted; we already write scenes, prefabs and
  navmesh, but not tpac.

**What we can do headless today (the route the spike proves).**
- `Mesh.CreateMesh` with `LockEditDataWrite`, `AddFaceCorner` and `AddFace` builds any static mesh at runtime.
  `Material.GetFromResource(name)` textures it with any native material. We already do this for interior floors,
  sky markers, portal doors and prisoner chains.
- `GameEntity.ReplacePhysicsBodyWithQuadPhysicsBody` cooks a triangle-mesh collision body from our vertices.
  `CreateVariableRatePhysics` then makes agents collide with it, since agents only collide with variable-rate physics.
- `ImportNavigationMeshPrefab` plus `AttachNavigationMeshFaces(id + 8, isBlocker: true, finalize: true)` cut the
  navmesh under the asset at runtime. This is native `MissionObject`'s dynamic blocker pattern, and we write navmesh
  prefabs already.
- Limits:
  - no LOD chain (one LOD; fine for small and medium props, poor for big buildings seen from far away);
  - no baked occlusion, so the mesh can't be referenced from the baked world scene xml (it is spawned at mission
    start);
  - no new textures without a tpac (native materials only, or the default material with a native texture);
  - no skinning.

## 2. The spike: a wilderness watchtower

| Step | File | What it does |
|---|---|---|
| Model | `tools/assets/blender_watchtower.py` | Blender 4.4 headless (`blender --background --factory-startup --python ... -- out.json out.fbx`). bmesh boxes and a pyramid: tapered stone body, plinth, door and shutters, plank platform, posts, railing, beams and a thatched roof. Flat-shaded triangles with box-projected UVs, one part per native material (`stone_wall_2a_noparallax`, `plank_b2`, `thatched_roof_b`, with fallbacks). Writes `RuntimeAssets/cwe_watchtower_a.json` (270 triangles, 24-triangle collision hull, footprint) and `AssetSources/cwe_watchtower_a/cwe_watchtower_a.fbx` for the editor route. |
| Place | `tools/assets/place_assets.py` | Writes `custom_assets_<scene>.tsv` (asset, x, y, z auto, yaw) and the blocker prefab `NavMeshPrefabs/cwe_asset_<name>.bin` (the footprint plus 0.6 m, face group 8, in the asset's own frame). No world rebuild. |
| Runtime | `CalradiaWorldEngine/src/Gameplay/World/CustomAssets.cs` | At mission start: builds each asset's meshes once, places each entry at the lowest terrain under its footprint, adds triangle collision (variable-rate) and attaches the navmesh blocker. Logs a ray cast onto the platform and the path across the tower against the straight line. |
| Deploy | `CalradiaWorldEngine.csproj` | Copies `RuntimeAssets/*.json` to the module (the blocker prefab ships through the existing `NavMeshPrefabs` copy). |

**Result in game** (2026-10-18, cwe_naval_full, three assets placed outside Epicrotea):
- The spike watchtower and the models session's Vlandia inn and watchtower (`claude/new-assets-models`, schema v1 with
  `lods`) all resolve every native material by name. The inn has 8 materials, LODs 2588/1892/584/264 triangles.
- Build and placement of all three take 1.2-1.5 s at mission start.
- Screenshots: `tools/design/new_assets/watchtower_ingame.jpg` (the spike tower against Epicrotea's walls),
  `watchtower_dusk.jpg`, `inn_vlandia_ingame.jpg`, `watchtower_vlandia_night.jpg`.
- **Collision: works.** A ray down onto the spike tower hits its platform at 8.8 m above the base, and the inn's roof
  ridge at 9.5 m. The cooked body is variable-rate, so agents collide with it.
- **Navmesh blocker: does not cut the world's navmesh.** It is attached as native MissionObjects do
  (`isBlocker: true`, finalize), at 50-90 ms each. Yet the path across the tower is still 18.0 m for 18.0 m straight,
  right after the attach and 10 s later. So agents path straight at the building and then slide round its collision.
  That is the same as the world's baked props, which also stand on the uncut grid navmesh. A real cut belongs in the
  world bake: a hole under the footprint plus a stitched ring, the way settlements are baked in
  (`build_native_scene.bake_settlement_navmesh`). That is the follow-up for buildings people should walk round or
  into.
- `tools/assets/native_materials.tsv` (from `meshdump materials`) lists the 2,357 native materials in use, with shader,
  diffuse texture and an example mesh. It is the palette new assets choose from.

## 2b. In the world bake: navmesh round buildings, wilderness sites (2026-10-18)

**Navmesh (`tools/world/wild_build.py`, builder `--wilderness` / `--custom-assets name,x,y,yaw;...`).**
- Each building is an obstacle in the world navmesh. The 32 m grid quads round its footprint (the block, footprint +
  6 m) are taken out of the grid and refilled with 4 m cells, minus the footprint (+0.6 m).
- The grid quads beside the block become triangle fans. Their outer sides are the grid's own edges; their inner
  sides follow the block's subdivision. Every edge is shared exactly: no T-junctions, and no nearest-vertex bridging.
- Offline test on a synthetic grid: one connected mesh, no edge with three faces, no cracks, nothing inside a
  footprint, and identical bytes on the array and list grid paths.
- About 300 faces per building, within the design's ≤300 per medium site.

**Wilderness wiring.**
- `wilderness_sites_<scene>.tsv` (claude/wilderness) and the models session's `tools/assets/models/placement.tsv`
  (kind, culture, template → pieces with offsets in the site frame) decide what stands where.
- A site with no placement row falls back to a native piece where the game has one (Nord tavern hall:
  `nord_tavern_set_a`), else to `cwe_inn_vlandia` / `cwe_watchtower_vlandia`.
- **Buildings face the road:** wilderness headings point road → site, and our models face −y.
- **Solid pieces only cut the navmesh:** fences, palisades, gate towers, signposts, markers and tents are `nonav`, so
  they get collision only. A site's solid pieces become one obstacle.
- **Ferries:** placed at roads.py's ferry landings (water side −y), replacing the native dock + fishing boat.
- **Watermills:** snapped to the nearest river bank within 150 m, wheel (+x) over the water. Sites with no river
  nearby are skipped.
- **Campgrounds stay empty:** camps are pitched dynamically (WILDERNESS_DESIGN 5).

**Runtime streaming (`CustomAssets.cs`).**
- Placements spawn within 2.5 km of the player and are removed beyond 3.2 km, round-robin within 4 ms a frame.
- An asset's meshes are built the first time one of its placements spawns.

## 3. Animals

Native animals are mounts in the engine's sense: an agent with a monster (`monsters.xml`), an action set
(`action_sets.xml`) bound to a skeleton, and skinned meshes from the asset packages.

| Monster | Action set | Skeleton | Actions |
|---|---|---|---|
| horse, mule, horse_2 | as_horse / as_horse_2 | horse_skeleton | 143 |
| camel | as_camel | camel_skeleton | 83 |
| cow (also SandBox cover_cow) | as_cow | cow_skeleton | 44 |
| sheep | as_sheep | sheep_skeleton_01 | 43 |
| hog | as_hog | hog_skeleton | 47 |
| goose | as_goose | goose_skeleton | 41 |
| chicken | as_chicken | chicken_skeleton | 41 |
| (dog: no monster entry, `EmAssetPackages/Dog`) | as_dog | dog_skeleton | 54 |
| (cat) | as_cat | cat_skeleton | 59 |

- Every animal action set maps the horse locomotion action types (`act_horse_forward_walk`, trot, canter, gallop,
  `fall_*` and so on) to its own clips. So any of them walks, runs and dies under the same AI as a riderless horse.
- `skeleton_scales.xml` scales individual bones of a skeleton per variant (`sturgia_horse`, `battania_horse`: pelvis,
  legs, neck, head, tail). It is the cheap way to make a new animal's proportions from an existing skeleton.

**A new animal on an existing skeleton (recommended first step).**
- Wolf on dog_skeleton, boar on hog_skeleton, deer or elk on horse_skeleton with a bone-scale entry (longer legs,
  thinner neck, no tail), bear on dog_skeleton scaled up (gait imperfect).
- The work is a new mesh skinned to the existing bone names: Blender can author it, by importing a native skeleton's
  bone layout or rebuilding it from a native FBX if TaleWorlds' source FBX is available (not in the install).
- Then the editor's FBX import (skinned mesh plus materials and textures, so tpac), a monster entry pointing at the
  existing action set, and a "horse" item with the new mesh.
- The skinned mesh needs the editor import. The runtime builder above can only add rigid parts to bones
  (`AddMeshToBone`), which is fine for a crude stand-in and wrong for fur and flesh.

**A new skeleton (deer with antlers on a deer rig, birds of prey, ...).**
- Its own skeleton FBX and its own clip set. The editor imports skeletons and skeletal animations ("Import skeletons",
  "Import skeletal animations").
- Then an action set mapping the horse action types to the new clips, a monster entry (bone indices for head, neck,
  spine, legs), and possibly `prebaked_animations` entries.
- Authoring: Blender rig and animation export (FBX, Z up, metres). This is a full animation job: walk, trot, canter,
  gallop, idles, turns, falls and deaths, a dozen or more clips. Doing it with the GUI editor is unavoidable today.

## Next steps

- Prove the editor route once by hand or by UI automation: import `AssetSources/cwe_watchtower_a/cwe_watchtower_a.fbx`
  and compare the result (LODs, textures, collision as a real body). If UI automation drives it reliably, one editor
  session per batch of new art turns our Blender output into real tpac assets.
- Runtime assets at scale: build the meshes once per mission (done); spawn and despawn them with the settlement
  streaming radius instead of all at start; generate 2-3 LODs in Blender (decimate) and swap by distance.
- Animals: wolf on dog_skeleton is the first candidate (dog actions exist, no monster entry yet). It needs the
  editor's skinned import.
