# Versioning

Three things carry versions: the mod (DLL + XML), the world data (multi-GB, changes rarely) and the game it is locked
to. They move at different speeds, so each gets its own number.

## Mod version: `MAJOR.MINOR.PATCH[-alpha.N|-beta.N|-rc.N]`

Semantic versioning, adapted for a game mod:

| Bump | When | Example |
|---|---|---|
| PATCH | Fixes only; DLL-only; saves and world unchanged | `0.1.0` → `0.1.1` |
| MINOR | New features or settings, a new world version, a new Bannerlord version supported, or anything a player must read the changelog for | `0.1.1` → `0.2.0` |
| MAJOR | Saves from the previous major no longer load into the world, or the mod is "done" (1.0.0 = the whole vanilla sandbox plays in the world, the VC turns of GAMEPLAY_PLAN.md) | `0.9.3` → `1.0.0` |

- **Before 1.0**, MINOR may break things, as SemVer allows for 0.x. Say so in the changelog.
- **Pre-release labels.** `-alpha.N` covers the first public builds (features still landing, known issues).
  `-beta.N` means feature-complete for the release, fixing only. `-rc.N` means the release candidate. Suggested start:
  **`0.1.0-alpha.1`** for the first build outside the laptop (the user playtest can use the same scheme:
  `0.1.0-alpha.0`).
- **Where the version lives:**
  - `SubModule.xml` `<Version value="v0.1.0"/>`, numeric only. The launcher parses `v<int>.<int>.<int>[.<int>]`, so
    the label stays out; `package.py` strips it.
  - The assembly version: `AssemblyVersion` and `FileVersion` = `0.1.0.0`, `InformationalVersion` =
    `0.1.0-alpha.1+g<git sha>` (set by `package.py` at build time; the csproj has no AssemblyInfo).
  - `cwe_version.txt` in the module: mod, world, game, native stamp, Harmony, git sha, build time.
  - The git tag `v0.1.0-alpha.1` on the packaged commit (`package.py` refuses a version whose tag points elsewhere).
  - File names: `CalradiaWorldEngine-0.1.0-alpha.1-core.zip`.
- **The repo's `SubModule.xml` stays at its dev value** (`v0.0.1`) or the last release. Only the staged copy is
  stamped, so no commit is needed just to change the version.

## World data version: an integer `world_version` (`world1`, `world2`, ...)

- It lives in `tools/package/manifest.txt` (`world_version = N`) and in `cwe_version.txt` (`world=N`).
- **Bump it whenever any shipped world file changes:** a rebuild, new siege layers, a new map bake, roads, rivers.
  `package.py` keeps `dist/world_fingerprints.json` (names and sizes of all world files per world version). It
  refuses to package a changed world under an old number, so a silent change is caught.
- The world zip is named `CalradiaWorldEngine-world<N>-<scene>.zip`, with no mod version. Releases that don't touch
  the world reuse the same download, and players update by grabbing only the small core zip.
- Tag the commit whose tools built it: `world-N`.
- **Compatibility:**
  - Each mod release states the world it needs (changelog and Nexus description: "needs world 2").
  - The proposed `RequiredWorld` constant in the DLL (README.md 2.3, item 10) checks `cwe_version.txt` at start and
    shows a clear message instead of misbehaving on a stale world.
  - A newer world with an older DLL is not supported. Ship them together.

## Game version

- One supported Bannerlord build per mod release: today **v1.5.5.124170**, `TaleWorlds.Native.dll` stamp
  `6ac88eb2`. It is written into `cwe_version.txt` and the release notes.
- **When the game updates:**
  - the native patch offsets must be re-found;
  - the stamp constants change (`XmlPoolPatch.Stamp` and the other `Stamp` constants, `native_agentpool.txt`'s
    header);
  - the release is a MINOR bump ("supports v1.5.6").
- **Several game builds at once:** only if the patches gain per-build tables. Until then, say "one game version per
  release" plainly on the mod page. Players on Steam can't easily stay on an old build, so a game update means a
  quick mod update.

## Saves

- Today the mod stores only primitives through `SyncData`:
  - `cwe_in_world`, `cwe_x/y/z`, `cwe_dx/dy`, `cwe_scene`;
  - `cwe_travel_v1`, a JSON string for the map's travel familiarity.
- It has no `SaveableTypeDefiner`, so saves don't depend on mod types.
- **Rules from here on:**
  - **Keep it that way** where possible. If a saveable type is ever needed, reserve a `SaveableTypeDefiner` base id
    once and never change it.
  - **Version every blob key** (`_v1` → `_v2`) and keep reading the old key for at least one MINOR release.
  - **Also store `cwe_mod_version`** (proposed). A load can then log "saved with 0.2.0, running 0.1.3" and warn on a
    downgrade.
  - **A change that makes saves made inside the world unloadable is a MAJOR bump** (or a MINOR one before 1.0, with a
    loud changelog line).
  - **A save from a different world version** is already handled: if `cwe_scene` does not match, the save falls back
    to the party's map position (`OpenWorldSaveBehavior.cs:67-68`). A world rebuild that moves land can still put a
    player in the sea. The changelog should say "re-enter from the campaign map after updating to world N".

## Changelog

Keep `CHANGELOG.md` at the repo root (to create with the first release), newest first, in the Keep a Changelog style:

```
## 0.1.0-alpha.1 (2026-11-xx), world 1, Bannerlord v1.5.5.124170
### Added / Changed / Fixed / Known issues
```

Its top entry becomes the Nexus changelog, the Workshop change note and the git tag message.
