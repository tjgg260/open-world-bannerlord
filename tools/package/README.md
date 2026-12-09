# Release packaging

How to turn the dev install on the laptop into a mod other people can install. This is a plan plus a draft script.
It was written on 2026-10-15 in a cloud session with no game, laptop or compiler. File sizes come from the build docs,
not from disk, and the script has only been run against a fake module tree. The first real run on the laptop is
`--dry-run` (see "First run on the laptop").

| File | What it is |
|---|---|
| `README.md` | This design: inventory, dev-only things to gate or strip, script design, release checklist |
| `package.py` | Draft packaging script (Python 3.8+, stdlib only) |
| `manifest.txt` | What ships and what never ships. The script is driven by it |
| `PLAYER_README.md` | Player-facing README draft (shipped as `Modules/CalradiaWorldEngine/README.md`) |
| `DISTRIBUTION.md` | Nexus Mods and Steam Workshop notes, including size limits |
| `VERSIONING.md` | Version scheme for the mod, the world data and saves |
| `WorkshopCreate.xml`, `WorkshopUpdate.xml.template`, `workshop_description.txt` | Steam Workshop upload inputs |

TaleWorlds allows releasing mods that use their assets, so the release ships the **prebuilt world** (see "Licensing"
below). Players never run the Python tools.

---

## 1. What a player needs

### 1.1 Module folder layout (`Modules/CalradiaWorldEngine/`)

```
SubModule.xml                          release-stamped copy (version, NavalDLC dependency, BUTR metadata)
cwe_version.txt                        written by package.py: mod/world/game versions, git sha (support info)
README.md                              PLAYER_README.md
native_agentpool.txt                   agent-pool patch table (needed: battle_size above 2040 depends on it)
bin/Win64_Shipping_Client/CalradiaWorldEngine.dll
GUI/Prefabs/CweWorldMap.xml, GUI/Brushes/CweWorldMap.xml
GUI/MapTextures/                       current traveller (+ precise) bake only
ModuleData/flora_kinds.xml             near-tier flora kinds
SceneObj/cwe_naval_full/               the world scene: scene.xscene, terrain.bin, navmesh.bin, flora.bin, ...
SceneObj/cwe_naval_full__prewarm/
StreamPacks/cwe_naval_full/            469 settlement packs
StreamPacks/cwe_naval_full_interiors2/ interior packs and .floor files
NavMeshPrefabs/cwe_in2_*.bin           interior navmeshes
NavMeshPrefabs/cwe_siege_*.bin         siege-layer navmeshes
SiegeLayers/cwe_naval_full/            siege layers (.pack + .tsv)
native_*_cwe_naval_full.tsv/.txt       settlements, props, settlement nav, baked, roads, scene map, flora stream,
                                       stream index, spots, interiors2
```

Written by the DLL on the player's machine, so **the folder must be writable** (Steam's folder is):

- `battle_settings.txt`, created with defaults on first start.
- `cwe_log.txt`.
- `SceneObj/cwe_naval_full__<piece>` folders, unpacked from the packs as settlements come near and deleted again. A
  crash leaves some behind; the next run cleans them up.

### 1.2 Size (estimated from the docs; measure with `package.py --dry-run`)

| Part | Size | Source |
|---|---|---|
| `terrain.bin` | ~0.5 GB | 483 MB for the same heights (`NATIVE_GROUND_DESIGN.md:432`) |
| `navmesh.bin` (4.7M faces) | ~0.5 GB | `GAMEPLAY_PLAN.md:1617` |
| Settlement packs | 363 MB | `tools/re/HIDEOUTS_RESEARCH.md:318` |
| Siege layers | 90 MB | `GAMEPLAY_PLAN.md:926` |
| Interiors | 18 MB | `GAMEPLAY_PLAN.md:180` |
| Map bake | ~11 MB + ~4 MB per detail tile | `MAP_UI_DESIGN.md:680,394` |
| Tables (766k prop rows, 105k spots, ...) | tens of MB (not recorded) | |
| `flora.bin`, rest of the scene folder | not recorded | |
| DLL, XML, GUI | a few MB | |
| **Total** | **~1.5-2 GB installed, probably ~1 GB zipped** | |

**Not shipped, and much bigger:**
- The old runtime-built ground used by `CellStreamer` (F10/tests only): `cells*/` with 165,649 height files,
  `world_meta*.txt` and the `cwe_<x>_<y>` navmesh tiles.
- `harvest/` and `export*/`.
- `SceneObj/*/ShaderCache`, which the engine rebuilds on first load.

### 1.3 Dependencies and load order

| Requirement | Version | Why |
|---|---|---|
| Mount & Blade II: Bannerlord | **v1.5.5.124170** exactly (Steam build 25822820) | Every native byte patch checks the `TaleWorlds.Native.dll` stamp `6ac88eb2` |
| War Sails DLC (`NavalDLC`) | 1.5.5 | The scene is the War Sails map. `LivingWorld.ResolveScene` only picks `cwe_naval_full` when NavalDLC is loaded, and the scene points to DLC assets |
| StoryMode | (vanilla) | Not used by us, but NavalDLC depends on it |
| Bannerlord.Harmony | v2.4.2.248 | Gameplay hooks. Without it the gameplay and siege layers run without their patches (`GameplayHost.cs:46-50`), which is not a supported setup |

Load order: `Bannerlord.Harmony` → `Native` → `SandBoxCore` → `Sandbox` → `StoryMode` → `NavalDLC` → `CalradiaWorldEngine`.
CustomBattle is not needed (only `AutoTest.cs` uses it).

The dev `SubModule.xml` lists only Harmony, Native, SandBoxCore and Sandbox. `package.py` adds:
- `<DependedModule Id="NavalDLC"/>`;
- a `DependedModuleMetadatas` block with versions, read by the BUTR launcher (the vanilla launcher ignores it).

Better still, the gating change (section 2.3) puts the NavalDLC line in the repo's `SubModule.xml` itself, so dev and
release match.

### 1.4 `battle_settings.txt` defaults

The DLL writes this file on first start (`BattleSettings.cs`) and reads it once, so changes need a restart. **The
release does not ship the file**: shipping it would overwrite a player's settings on every update, and the generated
one already has the right defaults and comments.

Player-facing keys (written to the file):

| Key | Default | Meaning |
|---|---|---|
| `battle_size` | 2000 | Most soldiers on the field, both sides. 2000 suits a 32 GB PC; 10000 tested |
| `spawn_budget_ms` | 4 | ms per frame spent spawning men (whole numbers only) |
| `battle_engine_patches` | 1 | Faster big battles (crowd physics passes, physics substeps, no remounting) |
| `grass_far_distance` | 0 | 0 = engine grass bands; e.g. 160 thins far grass (the biggest GPU cost) |
| `day_night` | 1 | The sky follows the campaign clock |
| `path_search_cap` | 0 | Navmesh A* cap outside sieges (0 = none) |
| `pacing` | 0 | Real-time pacing (a day ≈ 47 min). **Experimental**, off until its test passes |
| `pacing_walk_speed` | 1.4 | m/s of a 100-man party on foot under pacing |
| `pacing_wait_scale` | 1 | Time speed while waiting/resting under pacing |
| `story_popups` | 0 | War Sails' "Call of the Oceans" pop-up hidden |
| `naval_battles` | 0 | Sea battles fought ship to ship in the world (VC1, `Gameplay/Naval/NavalFight`). **Experimental**, off until `play:navalbattle` passes; 0 = as before |
| `river_ships` | 0 | Ships on the carved rivers: lanes for AI fleets, current, river pilot (Ctrl+R), heads of navigation (`Gameplay/Naval/RiverShips`, lanes from `tools/world/ship_lanes.py`). **Experimental** |
| `embark_anywhere` | 0 | Ctrl+B launches your ships at any deep-water shore and goes ashore anywhere (`Gameplay/Naval/ShoreLaunch`). **Experimental**, off until `play:embark` passes |
| `embark_fleet_hours_max` | 48 | Most campaign hours to wait for the fleet to come round to a shore |
| `portage` | 0 | Ctrl+G hauls light ships overland (`Gameplay/Naval/Portage`). **Experimental**, off until `play:portage` passes |
| `portage_speed`, `portage_men_per_tonne` | 0.35, 3 | Walking speed while hauling; hauling crew per tonne |
| `quest_style` | scroll | The quests screen (J) written on a parchment scroll (`Gameplay/QuestScroll`); `native` = the game's own screen |
| `wilderness` | 0 | Inns, trading posts, forts, towers, tolls, camps and ruins along the roads are lived in (`Gameplay/Wilderness`, sites from `tools/world/wilderness.py`). **Experimental** |
| `news_physical` | 0 | World news reaches you only physically: seen, told in settlements or conversation, brought by riders (`Gameplay/Knowledge`). **Experimental** |
| `messengers` | 0 | Your realm's news and offers come by courier riders; companions can send letters. **Experimental** |
| `dialogue_ask` | 0 | "I have some questions...": ask, share and act in conversations. **Experimental** |
| `wildlife`, `wildlife_max` | 0, 30 | Herds and flocks in the country around you; hunt and butcher them (`Gameplay/Wildlife`, native animals only). **Experimental** |
| `baggage_train`, `baggage_wagons` | 0, 0 | Your pack animals, livestock, drivers and camp followers walk at the rear; wagons from cargo (a spike) (`Gameplay/Baggage`). **Experimental** |
| `battle_view_gate`, `battle_view_gate_period` | 0, 20 | Diagnostics. **Should not be in the player file** (2.3) |

Hidden keys (not written; documented for players in `PLAYER_README.md` where useful): `party_presence=1`,
`escort_size=-1`, `party_full_radius=350`, `party_thin_radius=700`, `world_walkers=1500`, `scouts=4`, `map_style=0`,
`map_pause=0`, `siege_preload=1`, `siege_path_search_cap=16384`, `sun_latitude=46`, `night_follows_sun=1`,
`night_dark=1`, `moon=1`.

Developer and draft keys, which players should leave alone: `atmo_*`, `envmap_*`, `static_shadows_off`,
`season_path`, `pole_star*`, `map_arrow_sign`, `phase4_fixes`, `night_bandit_rescale`, `fight_formation_limit`,
`party_spawn_ms`.

Code quirks noticed (not release blockers):
- `AStarCapPatch.cs` says `path_search_cap` defaults to 16384, but the code uses 0.
- The `atmo_forced_copy` comment says "on whenever the director runs", but it defaults to 0.

### 1.5 Licensing

The generated world contains TaleWorlds and War Sails data:
- the scene folder starts as a copy of `battle_terrain_001`;
- settlement entity XML is copied from native scenes;
- navmesh faces, flora kinds and interiors are derived from vanilla files.

No meshes or textures are copied; entities point to them by name. The user confirmed (2026-10-15) that TaleWorlds
allows releasing mods that use their assets, so the prebuilt world ships. It still only works for people who own the
game and War Sails, because the referenced assets come from their install. If the mod is entered in a TaleWorlds
modding competition, check its rules (hosting, deadlines, credits) before release; `DISTRIBUTION.md` has a
placeholder.

---

## 2. Things that only work on the dev laptop

### 2.1 Build machine only (never shipped, nothing to gate)

| Item | Where | Action |
|---|---|---|
| Steam install path | `CalradiaWorldEngine.csproj` `BannerlordDir` default; `tools/run_autotest.ps1:15`, `explore.ps1:10`, `run_agenttest.ps1:14`, `world/world_check.py:23`, `world/gate_seal_check.py:10`, `map_prototype/render_map.py:51` | Build time only. `package.py` passes `-p:BannerlordDir` from `--game` / `BANNERLORD_DIR`. Tools are not shipped |
| `Modules/CalradiaWorldEngineBuildLock/` | `GAMEPLAY_PLAN.md` "How to run this in Claude" | A sibling module folder holding `autotest.txt` to hold the test queue. The packager reads only the source module folder, so it never sees it. **Delete it before playtesting**: an empty-ish module folder with no `SubModule.xml` is harmless, but it is clutter |
| `Modules/CalradiaWorldEngineQueue.lock/` | `run_autotest.ps1:27` | A directory used as an atomic claim. Same as above; stale ones are removed after 2 min |
| `Modules/CalradiaWorldEngineAgents`, `...Gameplay` (second module copies) | csproj `ModuleName`; `ModulePaths.cs` | Test-only modules with their own Ids. They show up in the laptop's launcher, so **disable them when playing**. `package.py` refuses a `SubModule.xml` whose Id is not `CalradiaWorldEngine` |
| `world_data.txt` | `ModulePaths.cs:21` | Points a module copy at another folder's world. `package.py` follows it to find the world and never ships it (a shipped pointer would aim at a folder the player does not have) |
| `world_test_waiting.txt` | `run_autotest.ps1` | Excluded |
| `%PROGRAMDATA%` shader cache | `build_native_scene.py:873`, `DayNightTest.cs:390` (test) | Build/test only |
| `autotest_result_2026-10-10.txt`, `*.png` at the repo root, `tools/` | repo | Not part of the module |

### 2.2 Stripped by the packager (manifest `[exclude]`)

These live in the laptop's module folder but must not reach players:

- **Switch and test files:** `autotest.txt`, `native_patches.txt`, `crash_probe.txt`, `disable_behaviors.txt`,
  `no_world_patches.txt`, `stream_options.txt`, `node_cap.txt`, `world_scene.txt`, `load_near.txt`, `portal.txt`,
  `texarray_trace.txt`, `alloc_trace.txt`, `flora_kinds_dump.txt`, `debug_no_props.txt`, `profile.txt`.
- **Logs, results and dumps:** `cwe_log.txt`, `cwe_crash.txt`, `cwe_profile.txt`, `autotest_result*.txt`,
  `*_result.txt`, `alloc_trace_*`, `siege_*.txt`.
- **Test output:** `screens/`, `export*/`, `harvest/`, `native_boxes_*`, `height_probe_*`, `terraincheck_*`,
  `private_map_*`, `native_memory_*`, `check_*`, `native_ground_*`, `ground_*` previews.
- **Old ground and test data:** the old cell world (see 1.2), `*_rt` scenes, `NavMeshPrefabs/cwe_test_*.bin`
  (copied by every build), runtime piece folders, `ShaderCache`, `*.baked`, `*.pdb` (kept in `dist/symbols-<ver>/`).
- **`battle_settings.txt`:** see 1.4.
- **`naval_world.txt`:** ships are opt-in (`NavalWorld.cs:37`). `--naval-ships` ships it if ships should be on by
  default; see question Q2.

Because the manifest is an allowlist, an unknown new file in the module folder is left out by default. `[exclude]` is
checked again on the finished stage.

### 2.3 Gating in code (proposed change; not applied, since nothing can be compiled here)

Without these, a player can open the world on the wrong game version, press debug keys, or grow a log forever. They
belong in one small PR before the first public build. The plan is a compile symbol:

```xml
<!-- CalradiaWorldEngine.csproj: dev builds keep everything; package.py builds with -p:CweRelease=true -->
<DefineConstants Condition="'$(CweRelease)' != 'true'">$(DefineConstants);CWE_DEV</DefineConstants>
```

**P0: blockers for a public build**

1. **Version guard.**
   - **Problem:** every native patch checks the stamp and refuses on another build, but nothing checks the result.
     `LivingWorld.OpenWorldMission` opens the ~190 MB scene anyway, which crashes with an access violation according
     to `XmlPoolPatch`'s own notes, both from Ctrl+O and when a save reopens the world.
   - **Unguarded writes:** these write raw scene-struct offsets with no build check and run by default:
     `LivingWorld.cs:322-331` (`scene+0x3740`), `AtmosphereBlock.cs:21-74` and `InteriorLighting.cs:82-100`.
   - **Fix:**
     - Add `GameVersion.Supported`: the `TaleWorlds.Native.dll` stamp equals `6ac88eb2`, `XmlPoolPatch.Applied` is
       true, and NavalDLC is loaded.
     - In `OpenWorldMission` and the save-reopen path (`OpenWorldSaveBehavior.cs:97-111`), refuse with one on-screen
       line, e.g. "Calradia World Engine needs Bannerlord v1.5.5.124170 with War Sails (found …): the open world is
       off". The campaign then plays as vanilla.
     - Guard the raw-offset writers with the same flag.
2. **Debug keys.**
   - Wrap in `#if CWE_DEV`:
     - **F9** on the map: the terrain export (`SubModule.cs:55-65`).
     - **F10:** toggles the old cell streamer (`CellStreamer.cs:308-311`) and declares or lifts a siege at the nearest
       settlement, which works as a cheat (`SiegeTransition.cs:113-115`).
     - **F11:** the navmesh probe (`CellStreamer.cs:312`).
   - **Ctrl+E** (`InteriorLoader.DebugKeys`) enters interiors and shows a "Ctrl+E to go inside" hint: see Q3.
3. **NavalDLC as a declared dependency.** Add `<DependedModule Id="NavalDLC"/>` to `SubModule.xml` (package.py adds
   it if missing).
4. **Log rotation.** `cwe_log.txt` is append-only with no cap (`Log.cs:14`). At start, rename it to
   `cwe_log.prev.txt` and stop writing past ~50 MB. A player who sends both logs gives a full picture of a crash.

**P1: should do**

5. **`AutoTest.Enabled`** returns `false` under `!CWE_DEV`.
   - None of the test classes is JIT-compiled then, so `TaleWorlds.MountAndBlade.CustomBattle.dll` is never touched.
     That also covers `PopupCloser`, the "playnew" launcher and the result and screenshot writers.
   - Removing the test files from the release build (`<Compile Remove>` on `**/AutoTest*.cs`, `Gameplay/Tests/**`,
     `*Spike.cs`, `*Test.cs`) can come later. It means untangling the `AutoTest.Enabled` references in gameplay code,
     which is not worth it for the first release.
6. **Dev switch files ignored in release.** Add a helper, `ModulePaths.DevFile(name)`, that returns `null` under
   `!CWE_DEV`, and use it for every file in 2.2's switch list except two support tools:
   - `crash_probe.txt` and `profile.txt` stay, documented in the player README under "Reporting a bug".
   - `world_data.txt` and `world_scene.txt` are dev-only.
   - Note the `no_world_patches.txt` quirk: a file holding only "occlusion" also skips all of `XmlPoolPatch`.
7. **Diagnostic keys out of the generated `battle_settings.txt`.** Drop `battle_view_gate` and
   `battle_view_gate_period` (the code defaults stay). Add the useful hidden ones (`party_presence`, `world_walkers`,
   `map_style`, `map_pause`) with comments.
8. **`naval_world.txt` → `battle_settings.txt` `naval_ships=0/1`**, so every player switch lives in one file.
9. **The DLL logs its version.** The first log line should be `cwe <InformationalVersion> on <game version>, native
   stamp <x>, modules …`. package.py already stamps the assembly (`-p:InformationalVersion=<ver>+g<sha>`).
10. **World-version check.** The DLL carries `const int RequiredWorld`. If `cwe_version.txt` says an older world, show
    "this version needs world data N; download CalradiaWorldEngine-worldN" instead of failing strangely
    (VERSIONING.md).

**P2: later**

11. Key clash: **H** is both rest (`CampRest.cs:28`) and the map's ask-scout key (`CweMapKeys.cs:23`).
12. An in-game entry point besides Ctrl+O, such as a campaign menu option ("Step into the world"), so players don't
    need to read the README to find it.
13. The integer-only parse of `spawn_budget_ms`, `party_*` and `atmo_keep_bits` (a value like "4.5" silently becomes
    the default).

---

## 3. The packaging script

### 3.1 Flow (`package.py`)

1. **Pre-flight.**
   - The version must be `MAJOR.MINOR.PATCH[-alpha.N|-beta.N|-rc.N]`.
   - The git tree must be clean (`--allow-dirty` overrides), and the tag `v<version>` must not already exist on
     another commit.
   - The source module must have `SceneObj/<scene>`.
   - `world_data.txt` is followed if present.
2. **Build.** Runs:

   ```
   dotnet build CalradiaWorldEngine.csproj -c Release -p:BannerlordDir=<game> -p:ModuleName=CalradiaWorldEngine
     -p:ModuleDir=dist/<ver>/build/CalradiaWorldEngine -p:CweRelease=true
     -p:GenerateAssemblyInfo=true -p:Version=<x.y.z> -p:InformationalVersion=<ver>+g<sha>
   ```

   - `ModuleDir` is a global property, so it overrides the csproj's value. `OutputPath` and the `CopyModuleFiles`
     target follow it, so the build never touches the installed module.
   - `GenerateAssemblyInfo=true` is safe: the project has no `[assembly:]` attributes.
   - `--no-build --core-from <folder>` uses an already built module instead.
3. **Plan.**
   - `[core]` patterns are taken from the build folder and `[world]` patterns from the source module.
   - For `[mapbake]`, only the current bake per style is taken: the `cwe_map_current_<style>.txt` pointer, its JSON,
     the texture and atlas the JSON names, and files carrying the stamp.
   - `[exclude]` is applied.
   - Sizes are printed per folder group.
   - `--dry-run` stops here and lists any missing `[required]` files.
4. **Stage** into `dist/<ver>/stage/Modules/CalradiaWorldEngine/`.
   - `SubModule.xml` gets the version, the NavalDLC dependency and BUTR metadata. It is then parsed back and checked:
     Id, version, dependencies, and that the DLL exists.
   - `cwe_version.txt` is written, and `PLAYER_README.md` is copied in as `README.md`.
5. **World fingerprint.** A hash of every world file's name and size goes into `dist/world_fingerprints.json`. The
   script refuses to package a changed world under a `world_version` it has already released.
6. **Verify again.** On the finished stage: no excluded file, every required file present.
7. **Archives**, each a complete zip with root `Modules/CalradiaWorldEngine/`. The two archives extract into the game
   folder and merge.
   - `CalradiaWorldEngine-<ver>-core.zip`: DLL, XML, GUI, `cwe_version.txt`, README. A few MB; ships every release.
   - `CalradiaWorldEngine-world<N>-cwe_naval_full.zip`: all world data. Its name carries no mod version, so it is
     reused until the world changes.
   - Above `--split-gb` (default 3.9), the world zip becomes `-part1of2`, `-part2of2`, and so on, split in path order.
     Each part is independent, not a spanned archive.
   - Also written: `FILES.txt` (sha256 and size of every staged file), `SHA256SUMS.txt` (the zips) and
     `symbols-<ver>/` (the PDB, for reading crash stacks).
8. **Steam Workshop:** `dist/<ver>/workshop/CalradiaWorldEngine/` (the full stage) plus a filled
   `WorkshopUpdate.xml`.

### 3.2 Tested so far

Run in the cloud against a fake module tree containing every manifest file plus decoys (`cells/`, `screens/`,
`autotest.txt`, `battle_settings.txt`, `cwe_log.txt`, `world_scene.txt`, `export_naval/`, a runtime piece folder,
`ShaderCache`, `.baked`, a test navmesh tile, an old map bake, a vanilla scene folder). Results:

- **Excluded files:** every decoy was left out.
- **Map bake:** only the current bake was taken.
- **SubModule.xml:** stamped `v0.1.0` for `0.1.0-alpha.1`, with NavalDLC and the metadata block added, and it parsed
  back correctly.
- **Splitting:** with a tiny `--split-gb` the world zip split into three parts.
- **Refusals:** the script refused a world changed under the same `world_version`, a missing required file, a bad
  version string, and a `world_data.txt` pointing nowhere.

**Not tested:** the dotnet build step, real sizes, real file names inside `SceneObj/cwe_naval_full/` (the manifest
assumes `terrain.bin` and `navmesh.bin`), and the Workshop uploader.

### 3.3 First run on the laptop

```
python tools/package/package.py --version 0.1.0-alpha.1 --dry-run
```

- Check the size table against 1.2.
- Fix any `[required]` names that differ on disk.
- Look for anything big that should not be there. Every folder group is listed, so a stray folder shows up.

Then run without `--dry-run`.

---

## 4. Release checklist

1. `main` is green at a milestone, meaning the full regression has run (`play:all`, `interiors`, `encounter big2000`).
2. The P0 gating change (2.3) is merged.
3. If the world was rebuilt since the last release:
   - bump `world_version` in `manifest.txt`;
   - make sure the siege layers are rebuilt for all 133 settlements, not only `town_EN1`;
   - make sure the floating `castle_B8` ruins fix is in.
4. Set the version (VERSIONING.md) and update `CHANGELOG.md` (to create; its first entry is the release notes).
5. `python tools/package/package.py --version X.Y.Z[-alpha.N]`
6. **Clean-install test** on the laptop:
   - Rename `Modules/CalradiaWorldEngine` aside (and disable the dev copies).
   - Extract the zips into the game folder.
   - Launch through the launcher with only the required modules.
   - Start a new **sandbox** campaign, press Ctrl+O, walk into a town, start a fight, save, reload.
   - Then check `cwe_log.txt`: it shows the version, no "patch: not applied" lines, and no exceptions.
7. Check the same build still refuses cleanly on a mismatch: temporarily disable NavalDLC and expect the one-line
   refusal, not a crash.
8. Tag `vX.Y.Z` (and `world-N` when the world changed), then upload (DISTRIBUTION.md).

---

## 5. Open questions for the user

- **Q1. Release name and stage.** First public build `0.1.0-alpha.1`? (VERSIONING.md)
- **Q2. War Sails ships.** Ships are opt-in today (`naval_world.txt`), and the known issues list sailing problems.
  Release with ships off and documented as experimental (recommended for alpha), or on (`--naval-ships`)?
- **Q3. Ctrl+E interiors.** It sits in `InteriorLoader.DebugKeys`, but it's also a working way into interiors while
  seamless doors have issues. Keep it for alpha without the hint spam, or dev-only?
- **Q4. Hosting.** Nexus only, Workshop only, or both (DISTRIBUTION.md)? Is there a competition and what are its
  rules?
- **Q5. Real-time pacing.** It stays off (`pacing=0`) in the first release unless its test passes first?
