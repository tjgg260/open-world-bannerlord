# Distribution: Nexus Mods and Steam Workshop

Notes for publishing what `package.py` produces. **The size limits below were checked from a cloud session on
2026-10-15 and could not be confirmed as current.** Check both sites' upload pages before the first upload.

## Size

The estimate is **~1.5-2 GB installed and ~1 GB zipped** (README.md 1.2). Almost all of it is world data:
- `terrain.bin` and `navmesh.bin`, ~0.5 GB each;
- the settlement packs, 363 MB;
- the siege layers, 90 MB.

The DLL, XML and GUI are a few MB. `package.py --dry-run` prints the real figure.

How the release is split:
- **core zip:** a few MB, every release;
- **world zip:** ~1 GB, only when `world_version` changes. If it is ever bigger than `--split-gb` (default 3.9 GB),
  it is split into independent parts.

Bigger worlds later (rivers W0, roads W1, more siege layers) will grow the terrain and packs. A split by area (land
scene vs. settlement packs vs. sieges) already happens naturally, because the split keeps folders in path order.

## Nexus Mods

- **Per-file limit:** Nexus raised its upload limit to **5 GB per file** ("File upload limit raised to 5GB",
  https://www.nexusmods.com/news/701). The post is old, so the current limit may be higher. Our default split at
  3.9 GB keeps a margin, and at ~1 GB zipped a split is unlikely to be needed.
- **Files on the mod page:**
  - *Main files:* `CalradiaWorldEngine-<ver>-core.zip` ("Core, needs world N").
  - *Main files:* `CalradiaWorldEngine-world<N>-cwe_naval_full.zip` (and parts). Mark it with the world number in the
    file name and description.
  - *Old versions:* move superseded core zips there rather than deleting them. A world zip moves only when a new
    world replaces it.
- **Requirements tab:**
  - Harmony (BUTR's "Harmony" on the Bannerlord Nexus);
  - War Sails (DLC, as a note);
  - "Bannerlord v1.5.5 only".
- **Archive layout:** root `Modules/CalradiaWorldEngine/...`. Vortex's Bannerlord support (the BUTR extension) and
  Mod Organizer 2 both handle a `Modules/` root. Test one Vortex install before announcing.
- **Description:** use `PLAYER_README.md`: requirements, install, Ctrl+O, settings table, known issues. Put the RAM
  requirement (32 GB) in the first lines; it is the main reason installs will fail.
- **Update checking:** the BUTR launcher can check Nexus for updates when `SubModule.xml` has
  `<UpdateInfo value="NexusMods:<mod id>"/>`. Once the Nexus mod id exists, add it to the repo's `SubModule.xml`
  (verify the element name against the BUTR docs at that time).
- **Permissions section:** state that the world data is generated from TaleWorlds and War Sails content, used under
  TaleWorlds' modding terms (confirmed allowed, 2026-10-15), and needs both to play.

## Steam Workshop

- **Uploader:** TaleWorlds ships `TaleWorlds.MountAndBlade.SteamWorkshop.exe` in `bin\Win64_Shipping_Client`. Steam
  must be running and logged in as the publisher.
  1. Once only: run it with `tools\package\WorkshopCreate.xml`. It creates the item and prints its id; put the id in
     `WorkshopUpdate.xml.template` (`WORKSHOP_ITEM_ID`).
  2. Every release: `package.py` writes `dist\<ver>\workshop\WorkshopUpdate.xml` pointing at
     `dist\<ver>\workshop\CalradiaWorldEngine` (the full module). Run the uploader with it.
  3. The template uploads with `Visibility` **Private**. Check the item installs from a second account or a clean
     install, then switch it to Public on the item page.
  4. The XML element names were written from memory of TaleWorlds' Workshop docs. Check them against the current
     TaleWorlds modding documentation before the first upload.
- **Size:** found no documented per-item limit for Bannerlord. Large Bannerlord mods do exist on the Workshop, but
  none at this size were confirmed. Steam patches by content chunk, so an update that leaves the world untouched
  downloads roughly only the changed files. The Workshop item is therefore **one item with everything**; no
  core/world split is needed there. **Do a private test upload of the full ~2 GB folder first.**
- **Dependencies:** add Harmony's Workshop item as a *Required item* on the item page. Subscribers are prompted to
  subscribe to it too. War Sails is a DLC: say so in the description (Steam may also let you mark the DLC as required
  on the item page; check).
- **Install location:** Workshop items install to `steamapps\workshop\content\261550\<item id>\`, not
  `Modules\`.
  - The DLL finds its folder from its own path (`ModulePaths.Own`), so the world data is found.
  - **Check on the private test:**
    - **Scenes:** the engine finds `SceneObj/cwe_naval_full` and the runtime piece folders the DLL writes there,
      when the module is loaded from the Workshop path. The pieces are loaded by module name, so this should work,
      but it is unverified.
    - **Settings:** whether a Workshop update deletes files the mod wrote itself (`battle_settings.txt`,
      `cwe_log.txt`). If it does, settings reset on every update. The fix would be to move `battle_settings.txt` to
      `Documents\Mount and Blade II Bannerlord\Configs\CalradiaWorldEngine\` (a small code change; the piece folders
      must stay in the module's `SceneObj`).
- **Tags:** Singleplayer, Map, Gameplay, Scene, and the game version (`v1.5.5`).
- **Preview image:** `tools/package/workshop_preview.png`, to add (Steam's limit is 1 MB). A good candidate is a still
  of a town in the world.

## Modding competition

The user mentioned TaleWorlds runs a modding competition. Before entering, record its rules here:
- where the entry must be hosted (Workshop, Nexus or mod.io);
- the deadline and the game version required;
- any required tags, credits or licence text;
- whether pre-release (alpha) builds may be entered.

| Rule | Value |
|---|---|
| Hosting | _(fill in)_ |
| Deadline | _(fill in)_ |
| Game version | _(fill in)_ |
| Required tags or credits | _(fill in)_ |

## Release-day order

1. Upload the Workshop item (private), then the Nexus files (hidden or unpublished).
2. Do a clean install from each and run the README.md section 4 checks (Ctrl+O, a town, a fight, save and reload).
3. Publish both. Post the changelog entry. Tag `vX.Y.Z` (and `world-N`) and push the tags.
