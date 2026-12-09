# Release 0.2 "Sargot valley": checklist (R-128)

The user, 2026-11-26, "Sure" to: "ship 0.2 'Sargot valley' next, then make one perfect first evening". 0.2 is the valley
world plus everything that passes batches 2-3. Anything not solid is cut, not waited for. Owner: coordinator-3. This
follows CLAUDE.md section 6 and tools/package/README.md section 4; where they differ for 0.2, this file says so.

## What the player gets

- **The valley world:** the batch world that passes its big test (rm89vcN, the Sargot window grown by the land-growth
  simulation: roads, farms, mills, woods, events). The world named here is the one the batch tested, never a rebuild.
- **The features:** every thing that passes batch 2 or 3 ON in the DLL's built-in profile (`battle_settings.shipping.txt`).
  A thing that fails stays at 0 and is listed in the cut list below with its owner.
- **Artem's deer, boar and wolf:** staged WITH the companion (`--with-companion`). Permission record: see Credits
  below. The user's go to publish still comes at the publish step (item 10), after their 30-minute playtest.

## Credits and permissions

- **Artem (ArtemsHunts):** the deer, boar and wolf in the companion module CalradiaWorldEngineAnimals are his,
  copied with his permission and credited by name. His words, relayed by the user on 2026-11-26: "sure bro yes you can
  use the mod for your open world". The user's own words, 2026-11-24: "take everything from Artemis / He said we
  could". (Memory `artem-assets-permission`.) Our module does not depend on his mods.
- **Persistent Bannerlord team (R-139):** if a release carries any piece from the companion module
  CalradiaWorldEnginePB (Persistent Bannerlord 1.8.0), credit "Persistent Bannerlord pieces by the Persistent
  Bannerlord team, used with permission". Their words, relayed by the user on 2026-11-29: "yes please take as much as
  you want". (Memory `persistent-bannerlord-permission-1129`.) Its music needs the rights check in
  tools/assets/pb/PB_CATALOGUE.md before it ships. 0.2 carries none of it: the companion is in no package.
- **TaleWorlds:** the game's own assets, used under their modding terms (tools/package/README.md section 1.5).

## Checklist

1. **Cut:** the cut date is set after batch 3's results (proposal to the relay). After it, only crash fixes go in.
2. **Gate:** the release's combined runs (batches 2-3, and one run of the final DLL on the final world) load
   everything ON with no crash and no `rgl_log_errors` fatal. Every on feature has its README off line (CLAUDE.md
   section 2). Each failure is cut or goes to the user as a decision, never silently set to 0.
3. **Offline checks on the release commit:** `tools/tests/prerun.ps1`, `check_settings_profile.py`, `check_data.py`,
   `harmonycheck` (the shared slot's full list, clean).
4. **World:** record the world (name, the commit that built it, builder flags). Bump `world_version` in
   `tools/package/manifest.txt`: the valley is a new world. Check the cache junction before any rebuild (section 9).
   The valley is a window, not the whole map: its edge, the map (M key) and the travel limits must read as intended
   on a new game (open question 1).
   **The start (window_guard, 0; claude/valley-window-start, the audit of 11-27 gap1/gap4 sev 1):** a native new game
   opened at the culture's starting point, and only Vlandia's and Battania's lie in the valley (Empire, the screen's
   default, starts 17.6 km beyond its edge). With `window_guard=1` the hero is never put beyond the land: a new game
   starting beyond it starts at `window_start`'s gate (Sargot); a load, a save from another world or Ctrl+O with the party
   beyond it says so in one line and moves there; a captor beyond it holds the prisoner in place; an army marching out
   lets the player go with no desertion. Proof: `play:chargen_window` (a real new game, no gate move) for
   `culture:empire` and `culture:vlandia`; then ON in the profile.
5. **Version:** `0.2.0-alpha` (VERSIONING.md: a new world is a MINOR bump). Stamp the staged SubModule.xml and
   `cwe_version.txt`, not the repo's.
6. **Words, plain:** the changelog (what's new for the player, in their words, from 0.1.3); known issues (from
   `look_qa\DEFECTS.md` open rows, HOTFIX rows not fixed, R-124 children); the experimental parts with their one-line
   off switches; the synthetic-voice disclosure (the valley's talk lines, R-94); the credits section above, word for
   word, in the README and on the release page.
7. **Stage:** build the release commit into the destination module (`dotnet build -p:ModuleName=<dest>
   -p:ModuleShownName="<shown name>"`), then `python -I tools/package/stage_alpha.py --stage --world <valley world>
   --own-module CalradiaWorldEngineSim --data-module <its data module> --map-bake <the valley's bake> --with-companion
   --dest-module <dest>`, then `--verify`, then `--zip` with no game running. The zip and its manifest go to
   `cwe_release` and are never rebuilt over. `<dest>` and `<shown name>` come from the packaging choice below.
8. **Clean-install test** (README section 4 step 6) from the zip, on a launch with only the required modules: a new
   sandbox campaign, Ctrl+O, the R1 ride, a town, a fight, save and reload. With `--with-companion`, the companion too
   (R-127 gate item 4). Read `cwe_log.txt` and `rgl_log_errors`.
9. **Tag** `v0.2.0-alpha` on the exact release commit (and `world-N`).
10. **The user's 30-minute playtest** of the zip with a written checklist, then the user's go to publish. Nothing is
    uploaded by us.

## Packaging: beside or replace (the user decides; the relay recommends beside)

Both are the same stage with a different destination. Only `<dest>`, `<shown name>` and the README's install words
change, so the choice can wait until the stage.

| | Beside (recommended) | Replace |
|---|---|---|
| `<dest>` (module folder and Id) | `CalradiaWorldEngineValley` | `CalradiaWorldEngineAlpha` (0.1.x's) |
| `<shown name>` in the launcher | "Open World Bannerlord: Sargot Valley (preview)" | "Open World Bannerlord" |
| 0.1.x whole map | stays installed | overwritten by the valley |
| Player enables | one of the two, never both (same DLL, same patches) | the one module |
| 0.1.x saves | keep working in 0.1.x | not supported in the valley (changelog) |

- **Beside needs one more check:** a load with both modules enabled must refuse cleanly (one line, no crash), the way
  the NavalDLC check does (README section 4 step 7). It's to write: the DLL sees another CalradiaWorldEngine* module
  with our DLL in the load order and turns the open world off.
- **Replace** needs the 0.1.x save warning in the changelog and on the page.

## Cut list

Filled 2026-12-03 from the launch plan and FOLD_02.md (final list after the combined gate run: TODO).

| Thing | Owner | Why it is cut (stays 0) |
|---|---|---|
| `town_idles`, `town_idles_pb` | r144-animations | failed its test twice |
| `carry_loads` | r144-animations | failed twice |
| `alive_woodchop` | things-todo-wild | failed twice |
| `fist_fights_ai_fight` | things-todo-wild | failed twice |
| `pb_assets`, `pb_bombard`, `pb_gun_company`, `pb_music`, `siege_works_pb_front`, `siege_works_pb_yard` | PB lane | Persistent Bannerlord companion is out of 0.2 (relay decision 3) |
| `compat_customspawns` | battle lane | D165 guard=1 pair not run; on only if it passes (TODO) |
| Living Letters | FrannCC concept / relay | 0 everywhere; cut from 0.2 (credit stays) |
| Lip movement on ambient talk | D162 | off in 0.2: lip sync for passing talk could crash |

## Known issues (for the README and release page)

- A siege assault may crash the game (seen once in testing). Save before you storm a town.
- The party screen right after winning a very large battle may crash the game (seen once in testing). Save before a big battle.
- At Sargot, the end house on the far east of the hill hangs partly over the hill edge with air under it (to be fixed in 0.2.x).
- Calling your horse is not in 0.2: its test did not pass in time (planned for 0.2.x).
- Hailing a party without a menu, and joining a hunt by talk, are not in 0.2: their tests did not pass (0.2.x).
- Trees stand in shallow river water in a few wild places (about 640 trees on the 0.2 map).
- Some river stretches are drawn flat instead of following the slope of the land, so the water surface can look stepped.
- At the fishing village raised in 0.2 (village V6_3), a few buildings stand partly in the air: one fishing hut has up to 34 m of unsupported footing.
- One building interior has a door that leads nowhere.
- Some walled farmsteads have no door in their wall (the fix exists but was not ready for 0.2).
- Town idles, woodchop and carried loads are off.
- Six watch towers and beacons (at castles B1, B2, EW1, EW4 and village V6_3) cannot see their neighbour, so a lit beacon there does not pass the warning on (fix in progress: r138).
- Water runs too fast below a few waterfalls, and the foot of some falls shows white foam patches (hotfix owner: r133). TODO(0.2 gate run): drop this line if vc18's own water bake passes.
- Lips do not move on ambient talk.
- Crash on quitting after a hunt (D092) can still happen.
- Possible Persistent Bannerlord-dependent features are not in 0.2.
- 0.1.x saves do not load in 0.2; replace the old module and start a new campaign.
- TODO(0.2 gate run): add the open DEFECTS rows, HOTFIX rows 21, 33 and 59, the 12 s main-thread stall at
  Native+0x763B8F (B7) if it persists, and any oddity gate failures on the vc18 world (B5/B11 buildings).
- Artem's animals need the separate companion pack; the main zip carries no .tpac (relay decision 4).

## Open questions (for the user, through the relay)

1. Beside or replace (the table above). Open with the user; the relay recommends beside.

## Risks

- The valley world's first load on a clean install (shader-cold, 45 min) is untested.
- Packaging decision (relay 12-03 recommendation): replace 0.1.x, with the warning that its saves won't load.
- A save from 0.1.x into the valley world is unsupported. Say so in the changelog, or block it. (With window_guard on,
  such a load says so in one line, and a party beyond the valley is moved to Sargot's gate.)
