# One-time editor import (for the user at the PC)

Some new assets can't be built by our code while the game runs: animals (skinned meshes on a skeleton), new
textures, and anything that should become a real packed asset (`.tpac`). For those, Bannerlord's own editor imports
the files Claude has prepared. It takes about 10 minutes, with Check all, then Import, then Save.

Claude puts the files in `Modules\CalradiaWorldEngine\AssetSources\` (one folder per asset, `.fbx` plus any `.png`
textures). You don't need to edit anything.

## Before you start

0. **The Modding Kit must be the game's version.** The game is v1.5.5; the installed kit is v1.4.8 (its
   `bin\Win64_Shipping_wEditor\Version.xml`), and its edit mode crashes on the newer modules ("NavalDLC version is not
   matched with base game!", 2026-10-24 23:29). In Steam: **Library → Tools → "Mount & Blade II: Bannerlord - Modding
   Kit" → Properties → Betas**, choose the branch that matches the game, let it update.
1. **Tell Claude** (any session) that you're about to open the editor. Claude stops the test queue: no automated test
   or world build starts while the editor is open. Wait for the "go ahead".
2. Close Bannerlord if it's running.

## Steps

1. In Steam, open **Library → Tools → "Mount & Blade II: Bannerlord - Modding Kit"** and press **Play**. If Steam asks,
   choose the editor.
2. The launcher shows the module list. Tick **CalradiaWorldEngine** next to the usual Native, SandBoxCore, Sandbox,
   StoryMode and CustomBattle (and NavalDLC if it's listed), then press **Play** or **Launch**.
3. When the menu appears, click **Editor**. The editor window opens; it can take a minute.
4. The editor scans the modules' `AssetSources` folders. A window titled **"Discovered Files for Import"** should
   appear ("Please select the files you want to import"). If it doesn't:
   - open the **Resource Browser** (Window menu, if it isn't already showing);
   - find the CalradiaWorldEngine module in its tree on the left;
   - right-click it and choose **"Scan all items for modifications and reimport"**, or **"Import new asset"**.
5. In "Discovered Files for Import": click **Check all**, then **Import**.
6. One **"FBX Import Settings"** window may open per file. Leave the defaults and press **OK**. For an animal, if the
   window has a *Skeleton* field, pick the skeleton Claude named for that animal (e.g. `dog_skeleton` for a wolf); the
   list is in the table below.
7. Wait until the import messages stop, then press **Ctrl+S** (or the Resource Browser's **Save**).
8. Close the editor and tell Claude **"editor import done"**. Claude checks the new `.tpac` files in
   `Modules\CalradiaWorldEngine\Assets\`, copies them into the project and restarts the queue.

## Skeletons for the planned animals

| Animal | Skeleton to choose |
|---|---|
| wolf, fox | `dog_skeleton` |
| boar | `hog_skeleton` |
| deer | `horse_skeleton` |

## If something goes wrong

- **"Unable to import ... Item with same name already exists":** an asset with that name was imported before. Skip
  it (untick it) and tell Claude the name.
- **The editor crashes or hangs:** close it (Task Manager if needed). Tell Claude what was on screen; nothing in the
  game data is harmed, since the editor only writes into CalradiaWorldEngine's `Assets` folder.
- Don't press **Publish module**. Claude handles packaging later.

*Notes for Claude:*
- These labels come from the editor's own strings (ResourceBrowser2 / ImportSettingWindows); nobody has checked them
  on screen yet. Update this guide after the first real run.
- While the user imports, hold the queue by writing the BuildLock (`Modules\CalradiaWorldEngineBuildLock\autotest.txt`).
  Delete it after "editor import done".

## Animations (new combat and movement moves)

Claude makes new moves for the fighters as `.fbx` files on the game's own human skeleton, in
`Modules\CalradiaWorldEngine\AssetSources\cwe_anims_combat\`:

- combat: a sidestep dodge each way, a shield punch;
- wounds: a limp on either leg (mild and severe) and a hobbling run on either leg;
- movement: a jog and a sprint, each also leaning into a turn either way (all of these also in four versions for
  what the man holds: one-handed weapon, shield, two-hander, bow), running strafes each way, a start, two stops, a
  turn on the spot each way, and the changes of pace (walk to jog, jog to walk, jog to sprint, sprint to jog).

That's 50 files, each holding one move named after the file. They come into the game through the same editor import
as everything above, in the same sitting.

What you see in the editor:

1. In **"Discovered Files for Import"** the moves are listed, all starting `cwe_` (`cwe_limp_walk_forward`,
   `cwe_jog_forward_shield`, `cwe_turn_in_place_left` and so on). Keep them ticked with the rest.
2. In each one's **"FBX Import Settings"** window:
   - if there's a *Skeleton* field, choose **`human_skeleton`** (the same skeleton for all of them);
   - if it asks what to import, keep the **animation** and leave out any mesh (there is none in these files);
   - keep the name it offers (the file's name); the game finds the move by that name;
   - leave everything else as it is, and press **OK**.
3. Save (**Ctrl+S**) as before and tell Claude **"editor import done"**.

Nothing else changes in the game until then: the moves are only switched on after Claude has checked the import.

**The 360-degree swings: done without you (2026-10-25).** The twelve swing animations of `AssetSources/cwe_anims_swings`
and their 24 clip entries are imported and published with the animals (`CalradiaWorldEngine/AssetPackages`); the
values are in `tools/anim/README.md`, "The 360-degree swings in the editor". The 50 moves above are not imported yet:
the same route (`tools/assets/editor/README.md`), animations only, "Convert to unit: cm", "Convert to Z-up" on, owner
skeleton `human_skeleton`, then a clip entry per move.

*Notes for Claude (animations):*
- The clips, how they are made and checked: `tools/anim/README.md` (`make_clips.py` in Blender 4.4 headless; previews
  in `tools/anim/previews/`). 30 fps, one take per file named after it, native's rest pose and bone names, root motion
  on `bip01_pelvis_0`.
- After "editor import done": check that the editor wrote the clips into the module's `Assets` (a `.tpac`), then merge
  `CalradiaWorldEngine/AnimData/ModuleData/action_types.xml` and `action_sets.xml` into the module's `ModuleData` with
  `python -I tools/anim/merge_action_xml.py CalradiaWorldEngine/AnimData/ModuleData` (not a copy: `ModuleData` already
  holds the swings' actions). They merge into native's by name, as `Modules/ArtemsCinematicCombat` does; they stay
  out until then, so no action names a clip the game hasn't got (`tools/anim/make_action_xml.py` writes them). Then run `play:anims` (`AutoTestAnims`):
  every clip in `as_human_warrior` at its length, each one plays, the dodge's root motion moves the man, the limp set
  goes on and off; and `play:movement` with `move_anims=1` (claude/movement: the jog and sprint sets on the run). The
  switches: `combat_anims=1` for the limp on hurt men (with `combat_injuries=1`); `move_anims=1` for the movement
  clips.
- If the dodge plays on the spot (`play:anims`: "the root motion moves him" fails), the clip's root-motion flag wasn't
  set at the import. Look for it in the clip's properties in the Resource Browser, or play it with
  `AnimFlags.anf_displace_position` added in `CombatAnims.Play`. Neither has been checked yet.
- If the import asks about bone axes or scale, the files match `modding_resources/skeletons/human_skeleton.fbx`
  exactly: it's the same file's skeleton, exported back with Blender's defaults.

## Animals: deer, boar, wolf (same sitting)

Three animals wait in `Modules\CalradiaWorldEngine\AssetSources\`: `cwe_deer`, `cwe_boar` and `cwe_wolf`, each one
`.fbx` and two `.png` (`_d` the coat, `_n` the fur's normal map). Until they are imported the game shows stand-ins
(a slim brown horse for the deer, the native hog for the boar, the native dog for the wolf); after it, the real ones,
with nothing else to change.

1. In **"Discovered Files for Import"** keep `cwe_deer.fbx`, `cwe_boar.fbx`, `cwe_wolf.fbx` and their six `.png`
   ticked with the rest.
2. In each animal's **"FBX Import Settings"** window:
   - if it asks for a **Skeleton**, pick: `cwe_deer` -> **`horse_skeleton`**, `cwe_boar` -> **`hog_skeleton`**,
     `cwe_wolf` -> **`dog_skeleton`** (the game's own; don't make a new skeleton if it offers to);
   - if it asks what to import, keep the **mesh** (skinned) and leave out animations;
   - keep the names it offers (`cwe_deer` and so on: the game looks for them), everything else as it is, **OK**.
3. If an animal's material came in without its pictures (it shows white or grey in the preview), open it in the
   Resource Browser (`cwe_deer_mat`, `cwe_boar_mat`, `cwe_wolf_mat`) and set **Diffuse** to `cwe_<animal>_d` and
   **Normal** to `cwe_<animal>_n`. Then **Ctrl+S**.
4. Tell Claude **"editor import done"** as before.

**Done without you (2026-10-25).** Claude imported the three animals by driving the editor (UI Automation, the
helpers and the exact sequence in `tools/assets/editor/README.md`) and published them: the game loads them from
`CalradiaWorldEngine/AssetPackages/pack0.tpac` (the build copies it into the module). Nothing to do here. What the
steps above guessed and the editor really does: there is no "Discovered Files" dialog (files come in by the Resource
Browser's "Import new asset", and the module shows there only with an `Assets` folder); the FBX settings are
"Convert to unit: m", "Convert to Z-up" off, meshes only, no skeleton (the bone names carry the native indices); the
materials were made in the browser with their two maps.

*Notes for Claude (animals):*
- The models, how they are made and checked: `tools/assets/animals/build_animals.py` (Blender 4.4 headless; previews
  and `animals.json` in `tools/assets/animals/previews/`). The deer is bound to TaleWorlds' own
  `modding_resources/skeletons/horse_skeleton.fbx`; the boar's and the wolf's armatures are rebuilt from the in-game
  rest frames (`tools/assets/models/skeletons_dump.json`), bones `<engine name>_<index>`, rest matrices = the engine
  frames. Since 2026-10-25 the FBX is written in engine space (Z up, metres, the armature's turn and scale applied): the
  shipped file's own convention (cm, Y up, root 0.01 turned +90 about X) came into the editor ten times too big and
  pitched 90 degrees under the default "mm", "Convert to Z-up" on. Checked in the editor's Model Viewer next to its
  1.8 m human: the wolf stands level, half a man high.
- After "editor import done": check the module's `Assets` for the three meshes, then run `play:hunting`: its first
  line lists each species' item; `deer -> cwe_deer` (not `cwe_deer_standin`) means the import took
  (`Gameplay/Wildlife/AnimalAssets.ItemFor`: a species uses our mesh as soon as `MetaMesh` finds it). Look at one of
  each in game (a screenshot through the playtest snap) for the skin under the native walk, gallop and death clips.
- If the skin tears or the animal stands inside out, the editor bound the mesh by its FBX bind pose rather than the
  native rest: the cause and the two rigs' 0-9 cm differences on the horse are in build_animals.py's docstring.
- The older animal base meshes (`cwe_red_deer`, `cwe_grey_wolf`, `cwe_wild_boar`, `cwe_red_fox` from
  `tools/assets/models/animal.py`) are no longer in `AssetSources`: these three replace them.
  The build copies `AssetSources` into the live module but never deletes: before the user opens the editor, delete
  those four folders from `Modules\CalradiaWorldEngine\AssetSources\`, or the editor imports them too.
