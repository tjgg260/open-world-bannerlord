# Driving the Modding Kit editor (UI Automation)

How the deer, boar and wolf and the 360-degree swing clips were imported on 2026-10-25, without the user, and the
small PowerShell helpers that did it. They replace the dialog flow `../editor_import.ps1` guessed (a "Discovered Files"
dialog that never appears); that script still does the staging, the isolated root and the launch.

## The sequence

**Start and stop the editor only through `editor_session.ps1 -Start` / `-Stop`** (or `../editor_import.ps1`, which
stages the module and calls it). It refuses under 25 GB free on C: (the watcher caps the dumps at two folders, about 1.4 GB); snapshots the game folders the root junctions to,
the user's shader cache and Configs; starts the editor with `/no_watchdog /suppress_message_boxes /DisableErrorReporting`
(`/no_watchdog`: the engine then starts no Watchdog.exe, so no dumps and no csrss-drawn questions, which makes
`/suppress_message_boxes` safe: no box reaches the screen); and its watcher (`editor_watch.ps1`) answers an assert's "always ignore?" with Yes, the
safe-mode question with No, closes the editor at the second new crash folder, then diffs the install (anything changed
but the editor's own `steam_appid.txt` / `imgui.ini` is listed first in `%LOCALAPPDATA%\CWEEditorSession\report.txt`),
quarantines shader-cache files the editor added and restores a rewritten `shader_mapping.bin`, lists config changes,
resets `safely_exited` and releases the queue lock. Why: on 2026-10-25 one session wrote 37 watchdog dumps (23 GB, one
per assert, `/suppress_message_boxes` answering "no" to each "always ignore?") on entering edit mode, and the first
session added six v1.4.8-compiled core shaders to the user's `ProgramData\...\Shaders\CoreShaders\D3D11` and rewrote its
`shader_mapping.bin`.

1. **Stage and launch** (`../editor_import.ps1` does it): the isolated root `%LOCALAPPDATA%\CWEEditorRoot` (junctions
   to the game's bin, Shaders and folders; `Modules` holds only a junction to Native and the real module
   `CWEAnimalImport`), the module with `SubModule.xml`, `AssetSources\...` **and an empty `Assets` folder** (without it
   the Resource Browser does not list the module). Start
   `bin\Win64_Shipping_wEditor\Bannerlord.exe /singleplayer /suppress_message_boxes _MODULES_*Native*CWEAnimalImport*_MODULES_`.
2. **Edit mode**: `ctrle.ps1` (left Ctrl held across frames, E pressed and released: the engine reads "LeftControl
   down while E is released"). The Gauntlet menu ignores synthetic clicks.
3. **Resource Browser**: the main window's Window menu > `Show Resource Browser` (`uia.ps1 -Action invoke`), then
   `Modules/` > `CWEAnimalImport` > `Assets` (double-clicks).
4. **Import** each file: `import_one.ps1 -File <full path> ...` (right-click the folder's blank area > Import new asset
   > the Windows Open dialog > the FBX Import Settings by `fbxsettings.ps1`).
   - engine-space FBX (Z up, metres, the root without a turn: `tools/assets/animals/build_animals.py`):
     `-UnitIndex 4` (m) `-ZUp off` `-Meshes on`, skeletons off;
   - TaleWorlds' shipped convention (cm, Y up, root 0.01 turned +90 about X: the animations of `tools/anim`):
     `-UnitIndex 3` (cm) `-ZUp on` `-Meshes off -SkelAnims on`.
   - PNGs need no settings. A changed source FBX: `reimport.ps1 -Item <name>.fbx` with the same settings (answer the
     "modified externally" box with Ignore first).
5. **Materials** for skinned meshes: `makemat.ps1 -Name cwe_<x>_mat -Diffuse cwe_<x>_d -Normal cwe_<x>_n` (setting
   the diffuse fills the normal). Create them **before** the mesh's last (re)import, or the mesh keeps "Unable to find
   material".
6. **Animations**: each skeleton animation's Owner Skeleton = `human_skeleton` (`pickres.ps1 -Current None -Pick
   human_skeleton`, then `clipset.ps1 -Save`); then the clip entries (Create > Animation clip, Rename, source,
   Duration, Source 1/2, params, flags, Save; values from native's clips, read with `clipdump.ps1`):
   - the swings: `makeclip.ps1 -Class 1h|2h|staff` (the 2h and staff rows are checked against native's
     `<stage>_<anchor>_<class>` clips first, then `-Confirmed`);
   - the 50 moves: their FBX imported from copies named `<move>_anim.fbx` (so no clip shares its animation's name),
     then `makemove.ps1`, which takes each move's values from `move_clip_refs.tsv` (one row per native reference clip
     it names: `run_forward_unarmed`, `walk_forward_unarmed`, `hand_shield_bash`, `stagger_right`...).
   The action XML goes in with the pack: `python -I tools/anim/merge_action_xml.py <xml dir>` into `ModuleData`.
7. **Publish**: File > Publish Module, Module CWEAnimalImport, tick **Client**, Publish, OK on the backup note, then
   the "Select Destination Folder" dialog (outside the editor's UIA tree: click its Folder box, type the path).
   `<dir>\CWEAnimalImport\AssetPackages\pack0.tpac` is the package; it goes to `CalradiaWorldEngine/AssetPackages/`
   (the build copies it into the module). **`<dir>` must be outside the import module** (e.g.
   `%LOCALAPPDATA%\CWEEditorPublish`): a package in the module's own `AssetPackages` is loaded beside its `Assets` at the
   next start, every resource twice, and the editor dies as the menu opens (below). `editor_session.ps1 -Start` moves
   one it finds to `%LOCALAPPDATA%\CWEEditorSession\packages_moved_out`.
8. **Close** with Alt+F4 and "No" to saving the scene. Leaving from edit mode does not write a clean exit
   (`safely_exited` stays 0, see below): set it back to 1 afterwards. Release the test queue's lock
   (`Modules\CalradiaWorldEngineEditorImport\autotest.txt`).

## Buildings and objects (the next run, prepared 2026-10-25)

The 35 of `buildings_import.txt`: the faith set (churches per culture, the mosque, a free-standing minaret, the stave
church, the holy well, the ovoo shrine), the three chapels and catalogue_c. Their FBX are in native's naming
(`tools/assets/models/README.md`, "For the editor import"): `<name>`, `<name>.lod1-3`, `bo_<name>`.

1. `stage_assets.ps1` (copies the 35 FBX to the module's `AssetSources\cwe_buildings`).
2. `editor_session.ps1 -Start`, `ctrle.ps1`, the Resource Browser on `Modules/CWEAnimalImport/Assets`.
3. `import_batch.ps1 -Dir <module>\AssetSources\cwe_buildings -UnitIndex 4 -ZUp off -SkelAnims off -Meshes on -Physics on`
   (engine space, as the animals; "Import physics shapes" takes the `bo_` objects).
4. Check: each `cwe_<name>` and its `bo_cwe_<name>` listed; no "Unable to find material" (the materials are native
   ones the editor's Native has, the NavalDLC-only ones swapped for their native fallbacks); one of them in the Model
   Viewer (`viewmesh.ps1`): upright, metres, door toward -y.
5. Publish to `%LOCALAPPDATA%\CWEEditorPublish`, `editor_session.ps1 -Stop`, the report; `pack0.tpac` to
   `CalradiaWorldEngine/AssetPackages/`. **The editor writes the package into the module's own
   `AssetPackages\pack0.tpac` whatever folder is chosen** (2026-10-25 17:27: "All packages created: pack0 (12.389 Mb)",
   the chosen folder untouched); take it from there. `editor_session.ps1 -Start` moves it out before the next start.

Done 2026-10-25 16:48-17:37: all 35 in `pack0.tpac` (12.99 MB, with the animals and the one-handed swing clips). Two
LOD sub-meshes came in with no material ("Unable to find material plank_c_" / "interior", the names cut short: beehives
LOD1, tanning vats LOD2); set by hand in the metamesh inspector (its Lod tab, the sub-mesh's `None` with `pickres.ps1`,
Save). The Model Viewer check: Window > Show Model Viewer, Add Entity, the combo box to Mesh (Down, Enter), OK; the
entity's Visual section, then `viewmesh.ps1 -Current None -Mesh <name>`. Closing from edit mode took longer than two
minutes and the session ended it; its report was clean. The game then places those meta meshes and bodies
   (CustomAssets, `assets_editor_meshes`); any building the pack lacks keeps its runtime JSON mesh.

## The natural pilot's rocks (run 2026-10-25 22:02-23:09: unfinished)

The ten rock textures imported (about 2 min each at 2048; the editor gave the `_n` ones the Normal type itself), but no
material took its name: Create > Material made `new_material`, `_1`, `_2`, `_3`, and neither the context menu's Rename
nor F2 renamed them. The likely cause: Enter in the search box opens the editor of a search's only match (the batch's
"already imported?" check did, a Texture Editor of `cwe_rock_lichen_boulder_d`), and keys then go to that window; the
later tries never typed blind with no such window open. Second try, 23:5x: the same, two tries, stopped. **The cause** (the overnight
screenshot `rb2.png`: the new material at the end of a 13-item list with its inline name box open): Create opens that
box only when the new item is in view; with ~150 items it is not, so the typed name goes to the list's type-ahead (which
jumps to `cwe_rock_lichen_boulder_d`; Enter opens its Texture Editor). UIA reports the list as focused even while the
box is open. Next run: `rocks_run.ps1`, which makes the materials in an empty subfolder and types blind. The strays went to `%LOCALAPPDATA%\CWEEditorSession\moved_out_20261025_2310`.
The run also showed the shader trap below: the editor rewrote the game's eight core shaders in place.

## The rocks, done (2026-10-26 10:48-11:20)

`rocks_run.ps1` in one go: five materials named at the first try in `Assets/New folder`, both maps each, then the 11
FBX; the menu came up with `editor_root_native.ps1` applied (no video death). Publish by hand: File > Publish Module
(UIA's Invoke times out on the modal: the click fallback opens it once); the dialog's controls are not in UIA, so
by screen pixels from a capture: Client at (1303,832), Publish (1350,953), the backup note's OK (1389,832); in
"Select Destination Folder" the Folder box (750,728), the path typed, **Tab** to close its autocomplete list (it covers
the button), Select Folder (1009,776). `pack0.tpac` (44.0 MB) appeared in the module's own `AssetPackages` at 11:15.
`-Stop`: install unchanged, no dumps; six added core shaders quarantined, the mapping and four removed ones restored
(CoreShaders byte-identical to the backup afterwards), configs restored.

## Traps

- **The main-menu video** (2026-10-26 00:02, the log naming it): the v1.4.8 editor dies on `create_data_texture` when
  its menu plays a culture's `Videos/initial_menu/<culture>/1440p_pc.ivf` it can't take (aserai); the starts that worked
  played western_empire's (332 MB, encoded unlike the other seven, 35-78 MB). The menu's culture varies, so it is
  intermittent. `editor_root_native.ps1 -Apply` (done) makes the root's `Modules/Native` a folder of links to the game's
  with every culture's `1440p_pc.ivf` a hard link to western_empire's (each keeps its own audio); `-Revert` undoes it.
  Nothing in the install changes. It may also have been the afternoon's menu deaths, read then as the duplicate package.
- **Dead at the main menu: `desc.width > 0 && desc.height > 0` (rglResourceManager.cpp:809), then
  `rglGPU_device_d3d11::create_data_texture: The parameter is incorrect`, or an allocation of a negative size.** Seen
  2026-10-25 14:18-14:28 on every start after the night's publish had written `pack0.tpac` into the import module's
  own `AssetPackages`, the one change since the last good start. See Publish.
- **Boxes UIA cannot press.** The engine's `RGL WARNING`, `ERROR` and `Always Ignore?` boxes have panes, not buttons,
  that ignore synthetic clicks; the Watchdog's `*_*` "collect necessary files... proceed?" question is drawn by csrss
  and takes no input from us at all (14 of them queued on one warning, the editor hung waiting). All take a posted
  `WM_COMMAND`: warning and error OK = 2, always-ignore OK = 1, the Watchdog's No = 7. The watcher answers them
  within a poll (1.5 s); on start-up the v1.4.8 editor raises dozens (combat parameters and animations 1.5.5's Native
  names that it doesn't know).
- **Core shaders rewritten in place.** The v1.4.8 editor overwrites the game's `CoreShaders\D3D11\*.sacx` (22:03: eight
  files). `editor_session.ps1 -Start` now backs up the whole CoreShaders folder and the watcher restores changed and
  removed files from it. Before that fix the run's eight were quarantined by hand, so the game recompiles them.
- **Configs.** The editor rewrites the user's `BannerlordConfig.txt` and `engine_config.txt` in its own format and
  drops the newer game's keys; the watcher puts both back from `configs_before`.

- **The safe-mode loop.** If the editor dies, `safely_exited = 0` stays in the user's shared
  `OneDrive\Documents\Mount and Blade II Bannerlord\Configs\engine_config.txt`. Every later start answers the
  safe-mode prompt by itself (`/suppress_message_boxes`) and dies on the menu video (`create_data_texture`). Back the
  file up and set the flag back to 1 (one byte), which also spares the user the prompt in the game.
- Coordinates: UIA gives physical pixels (the laptop runs 2560x1600 at 150 %); every helper calls SetProcessDPIAware.
  The fixed points (the list's blank area 922,640; the inspector at x > 975, wheel point 1200,520) assume the Resource
  Browser at its default place (102,127, 1316x731). Bring it forward before clicking: the Model Viewer opens on top of
  it.
- Qt lists only about a dozen items of a search to UIA: search narrowly (or tick the browser's "Animation clip"
  filter) so the item is among them.
- Look at the foreground window before sending keys: a stray click once opened Explorer ("Show In Explorer") and
  Ctrl+A went there.
- Checking an import by eye: Window > Show Model Viewer > Add Entity (Human, or Mesh then pick it). `testbox.py` writes
  a 1 x 2 x 3 m box to test a convention.

| helper | what |
|---|---|
| `editor_session.ps1`, `editor_watch.ps1` | start / stop with the guards; the watcher |
| `uia.ps1` | windows / dump / invoke / click / dblclick / rightclick / toggle / on / off / type / select / expand on elements by name and type |
| `clickat.ps1`, `capscreen.ps1`, `capwin.ps1` | a DPI-aware click at screen pixels; a screen region or a window to PNG |
| `ctrle.ps1` | edit mode |
| `import_one.ps1`, `fbxsettings.ps1`, `reimport.ps1` | import a file; fill the FBX settings; reimport with settings |
| `pickres.ps1` | a resource field: click it, type the name in the picker, take the first match |
| `makemat.ps1` | a material with its maps |
| `clipset2.ps1` | set the Animation clip inspector's fields (by ValuePattern: no click, no scrolling, about 2 s a field) and flags by label |
| `clipset.ps1`, `clipdump.ps1` | the same by typing (slow: it walks the whole browser's tree); read the inspector |
| `makeclip.ps1` | the 24 swing clip entries of a weapon class |
| `makemove.ps1` | the 50 move clip entries |
| `import_batch.ps1` | import a folder's FBX one by one (`import_one.ps1`), skipping what is listed |
| `setskel.ps1` | the Owner Skeleton of skeleton animations, saved |
| `stage_assets.ps1`, `buildings_import.txt` | copy assets' editor FBX into the module for `import_batch.ps1` |
| `viewmesh.ps1`, `testbox.py` | the Model Viewer check; the test box |

## Set 2 (Poly Haven, 96 assets; prepared 2026-11-05)

`set2_run.ps1` drives it in phases from `tools/assets/natural/set2_manifest.tsv` (held assets left out): `-Phase stage`
(done 2026-11-05: 96 FBX and 108 textures in `AssetSources\cwe_set2`), then with the editor open `textures` (~47 at
2048, ~2 min each), `materials` (54, via `rocks_run.ps1 -Bases ... -Folder cwe_set2 -MaterialsOnly`), `probe` (dumps a
plant material's controls to `set2_probe.txt`, clicks nothing: the six plant materials need alpha test and two-sided,
which no helper sets yet), `meshes`. `rocks_run.ps1` now takes `-Bases`, `-Folder` and `-GeoPattern` (defaults: the
pilot rocks). Publish and the pack copy as above.

**Moved to D: (2026-12-05, relay GO):** the editor root's `Modules\Native` (hard links to the game's Native, 4,929 files) is at `D:\cwe_cold\CWEEditorRoot_Native` (a real copy). To restore: hard-link the game's `Modules\Native` back into `%LOCALAPPDATA%\CWEEditorRoot\Modules\Native` (editor_root_native.ps1), or copy the D: folder back. The old window worlds vc9 and vc12-vc16 are in `D:\cwe_old_worlds\<scene>` in Hybrid's layout (SceneObj, StreamPacks ...): copy a scene's folders back into CalradiaWorldEngineHybrid to load it.
