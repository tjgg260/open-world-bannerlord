# Alpha 1 -- the release plan (for the user's approval)

Coordinator, 2026-11-10 13:45. Nothing here goes public without the user's own yes on the exact package: the user uploads
by hand, and nobody signs in or uploads for them. The newest state is also in the shared notes folder,
`00_ALPHA_FOR_THE_USER.md`.

## 1. Where it stands (11-10, evening)

| | |
|---|---|
| Code candidate | main 6ab933e8 + the rout lever (on) + the cliff-camp hideout fix + the shown-name build option = `8741daf6` (goes to main when the final check passes) |
| World | cwe_naval_g2 **rebuilt 11-10 18:20-19:24** with the cliff backing (the floating rocks fixed), trees out of the sea and the shore cut. The rock paint for carried banks stalled the build and moves to the first update |
| Gate start (c3d, 19:42) | **Passed** on the rebuilt world: palettes 1,024 of 1,024, 381 flora kinds, 122 patches / 0 failed, no crash. The shot from Sargot's gate shows the rock on its hill, not floating (before / after sent 19:50) |
| Hideout fix (h1, 19:49) | **Proven:** the raid at hideout_seaside_11 is won ("winner Attacker, camp 16 -> 0 men"); it stays |
| Save / load (s2, 20:07) | **Passed:** the world opened again after the load, 0.0 m from where the player saved |
| Rout (r1, 20:18, 2 x 1000) | **Passed:** 0 frames over 100 ms at the break (worst 66 ms; 113 ms without the fix); the battle's 60 s: mean 29.3 ms, p95 39.0 |
| Package test (p4, 20:19) | **Passed** as shipped: "Open World Bannerlord" v0.1.0, no user name in the DLL, first start 15.4 min |
| Final check (20:38) | **Passed** on the test module (world up in 2.3 min, warm): the last game before your play |
| Earlier today | p1 found the missing world-builder files, and p2 passed after the fix. The first start was measured at 15.5 min (12.7 min shader compile). Boarding: not fixed (your choice: release with it broken; G3's fix after the alpha) |
| Your play | ~21:00 with "Play Sargot (all on)", recording the release video; the machine stays quiet until you say you are done |
| Zip | after your play, on your go (~15 min, no game running); then you upload it |

## 2. Your decisions (answered 11-10 ~16:15, relayed in your words)

1. **"Yes to both":** the rout fix (`battle_rout_by_frame`, on in the shipped profile) and the cliff-camp hideout fix
   (cf148485) go into tonight's build. Both are proven on the rebuilt world first. The hideout fix stays only if a raid at
   hideout_seaside_11 is won; if either fails, it comes back to you. Still parked: hunting and wildlife
   (`claude/r1-wildlife-onmain`) and road arrivals (`claude/r1-arrivals-roadsnap-onmain`).
   Also yours, earlier: **"Rebuild yes"** (the world rebuilt with the rock fix, the rock paint, trees out of the sea and the
   shore cut); the village sea floor stays **out** (the engine route instead, after the alpha); **"Release with boarding
   broken for now"**.
2. **TaleWorlds content, in your words: "Yes I can include taleworlds content, they have a modding competition and give
   permission".** This is your statement as the author. Their website's EULA page could not be read automatically (a bot
   check), so the package relies on it.
3. **"Yes remove":** the package's DLL is built with the build path replaced (`-p:PathMap=<tree>\=/_/`, no code change),
   so your user name is not in it. The final check runs that same DLL. The .pdb stays out.
4. **Name: "Open World Bannerlord", 0.1 alpha.** The launcher shows "Open World Bannerlord" and v0.1.0 (the game's version
   format). README, credits and the Nexus page say "Open World Bannerlord -- 0.1 alpha". The folder stays
   `CalradiaWorldEngineAlpha` tonight, because it is the name every test ran under. A new folder name means a new shader
   cache and new code paths to check, and the test queue only sees modules named CalradiaWorldEngine*. Renaming it is an
   easy first-update item if you want it.
5. **"Yes":** you play with the desktop shortcut "Play Sargot (all on)". The final check is the last game before you play,
   so its shaders are warm.
6. **"Yes":** the zip is made after your play, on your go (~15 min, no game running).

## 3. The package

**What goes in** (dry run 13:45, after three fixes: the scene's baked file was wrongly skipped; the two world-builder
files were missing; the scene pieces the game unpacks itself at run time are now left out):

| Part | Files | Size |
|---|---:|---:|
| Root tables and settings (light probes 1.9 GB, props 127 MB, flora masks 393 MB, ...) | 61 | 2.7 GB |
| `terrain_fine_cwe_naval_g2` (fine ground heights) | 722 | 1.4 GB |
| `SceneObj` (the world scene and its baked file 0.44 GB, 3,740 far-view shells, prewarm scenes) | 3,756 | 1.5 GB |
| `StreamPacks` (town and interior pieces, flora; the game unpacks them as you go) | 4,898 | 945 MB |
| `SiegeLayers`, `NavMeshPrefabs` | 624 | 100 MB |
| `ModuleData` from the world builder (terrain materials, flora kinds) | 2 | 8 MB |
| Built from main: DLL, SubModule.xml, prefabs, UI, module data, door stills | ~142 | ~20 MB |
| Start files, README.txt, CREDITS.txt, naval_world.txt | 6 | small |
| **Total** | **~10,200** | **~6.6 GB unpacked** |

Zipped size: measured when the zip is made (estimate 4-5 GB). The longest path inside is 187 characters, so the usual
260-character Windows limit is not hit.

**What stays out:** every other world (~6,900 folders of test worlds), test logs and traces, backups, the compiled shader
caches (the game rebuilds them), run-time files, the .pdb, Mini's `world_data.txt` (the package holds its own world data),
everything of the live module (its `.tpac` assets, including the CC0 batches), and Harmony (a requirement, not ours).
No TaleWorlds model, texture, sound, animation or code file, and nothing from Bloc's ProceduralScenes.

**Install** (README.txt in the zip): extract into the Bannerlord folder so that
`Modules\CalradiaWorldEngineAlpha\README.txt` exists; install Harmony; start with "Play - Quick Start (Sargot).cmd"
(new sandbox campaign at Sargot's gate) or "Play - Main Menu.cmd". The start files load exactly the tested module list
(vanilla, War Sails, Harmony, the mod) and set the .NET memory threshold for that one game process. They do not touch
`engine_config.txt` or the launcher's mod list. Starting through the game's own launcher works too (new Sandbox campaign,
or Ctrl+O on the map), but that path was not tested on this candidate.

**Requirements:** Bannerlord **v1.5.6** (the start file warns on any other version), War Sails, Bannerlord.Harmony,
32 GB of memory, 15 GB free on the system drive while playing (page file growth), ~7 GB for the mod.

**Publishing:** Nexus Mods (your choice, relayed). You upload by hand. The page text is drafted in
`tools/package/NEXUS_PAGE_alpha1.txt`. Nexus's current file guidelines (updated 2026-11-04) state no per-file size limit
that we could find, and they allow several files per mod. If the uploader refuses one ~4-5 GB zip, I split it into two
parts that unpack into the same folder.

## 4. Licences, game data, engine patches

- **Built from the game's own data:** object placements (the game's own object names and positions), ground heights,
  navmeshes, flora placements and interior layouts, all taken from the native scenes and the War Sails map. Also light
  data we baked ourselves and stills of interiors. None of the game's art or code files is included: the player's game
  supplies them. Nexus prohibits game files without the rights holder's permission and requires the game's EULA to be
  followed, so this rests on TaleWorlds' terms (decision 2).
- **Third parties:** Harmony (MIT) is a requirement, not included. There is no third-party art in this package.
- **Engine patches:** applied in memory while the game runs; no game file is changed. They switch on only for the builds
  recognised by checksum (v1.5.6; v1.5.5.124170) and are off on any other. Each has a switch in `battle_settings.txt`
  (`battle_engine_patches=0` turns the battle set off).
- **No network:** the mod sends nothing. No crash reports, no telemetry. It writes `cwe_log.txt` / `cwe_crash.txt` in
  its own folder. Checked 13:31: the mod's source has no network class (no HttpClient, WebClient, WebRequest, sockets
  or System.Net) and no reference to Bloc's ProceduralScenes.

## 5. Your playtest checklist (about 2 hours; say "screenshot" any time, "finish" at the end)

Start: the desktop shortcut **"Play Sargot (all on)"**. You arrive mounted at Sargot's campaign gate, 112 m out, facing
away from the town: turn round.
1. **Sargot inside:** the market, the tavern (drink, a board game, hire), a brawl, the keep and the hall, the dungeon stair.
2. **The arena:** practice, then a tournament if one is on.
3. **Out of the gate:** a lord's camp outside it if one visits; the road to Charas, its travellers, roadside happenings.
4. **A village (Echarfurd):** a day job, a notice-board job, a notable's quest.
5. **The countryside:** hunt a deer or boar, butcher it; fish at the bay; gather herbs; camp for the night.
6. **Night:** torches, the curfew gate, the watch.
7. **A fight:** a bandit party near hideout_forest_6 or on the road. Your army breaks or theirs; their pursuit if you run.
8. **The hideout:** clear it (hideout_forest_6 works; cliff camps may not).
9. **Save, quit to the desktop, start again, load the save.** Expect ~15 s behind the loading screen and up to 30 s to quit.

Pass: no crash, no freeze over 10 s, nothing you call broken. After a crash: `cwe_crash.txt` in the test module's folder.
I read it.

## 6. Known issues (honest list; the lanes' own lists are merged at 15:00)

**Frames (the 32 GB test laptop, RTX 4070 Laptop GPU; target mean 25 ms = 40 fps, p95 33 ms):**
- Riding round Sargot: mean 23.6-24.5 ms (~41 fps), **p95 36.9-38.3 ms (~26 fps): over the 33 ms bar.**
- Field battles: 200 men 20.9 ms (~48 fps); 500 men 23.4 ms; 1,000 men 26.4 ms (~38 fps, p95 39); 2,000 men 32.3 ms (~31 fps,
  p95 47). Bigger armies come on as reinforcements.
- Siege at Sargot, 150 v 60 (990 people in the scene): 30.6 ms (~33 fps), p95 42.
- Sea: open water 23 ms (~43 fps); looking at a port town from the deck 35.6 ms (~28 fps), because the whole town is drawn.
- Hitches: an army of ~1,000 breaking (0.11 s twice, then shorter ones for ~2 s); a town piece loading mid-fight (0.5 s once);
  a sea raiders' ship launching (~0.1 s); memory clean-up pauses of 0.2-0.4 s when the machine's memory is nearly full
  (the start files' setting removes these on rides).
- Memory: the game holds ~22-24 GB; the page file grows ~10 GB while it runs.

**Look:**
- **Fixed by tonight's rebuild:** the floating / see-through rim cliffs (the backing carries native's hill behind them at
  293 settlements, Sargot's gate included), village trees standing in the sea, and most floating water squares
  (shore cut).
- Water: sea standing 3-4 m deep on Mareiven's fields and Echarfurd's "pond"; land showing under the sea round several
  coast villages (V8_1, V2_1, V7_1, V1_1). **Fix planned:** the engine route (land below sea level stays dry where the
  campaign has no water), after the alpha. In those low fields, people and horses are slowed as if wading, and the
  underwater sound can play. No waterfalls (stepped flat pools); straight stepped canal banks near Aeoria; a flat water
  "wall" behind Mabwaz lake; lake floors read as grass. The new water system ("One Water Field") comes in the updates.
- Rebuild side effects (S5's oddity gate, 15 pass / 6 fail against 16 / 5 before): river ship lanes are 5.9 km shorter
  (AI ships on rivers stop sooner), 3 more bridges stand over dry ground (13), and 2 water edges touch the ground by 0.5 m.
  S5 settles the cause offline after the alpha.
- Rocks: K9_2's arch-rock backs seen from the river, V7_1's coast where the water guard stopped the backing, a "mesa"
  edge left of the gate view, and a rock slab off the mountain at Mabwaz. The rock texture on newly carried banks (they
  read as grass and soil) moves to the first update.
- Light: the countryside is flat at noon and the shade too dark in the evening; overbright white stones round Sargot.
  Measured 11-10 (hybrid lane, same sun, sky and exposure in both halves): evening shade is 0.80x native's brightness
  inside Sargot's own core and 0.63x on our countryside round it. The cause is not found yet.

**Play:**
- Sieges: the attackers don't get up the walls (ladders go up, nobody reaches the top). An assault with no progress for
  7 minutes is called off. 100 attackers or fewer make one push and raise no ladders, as in the game itself.
- A field battle you lead starts with a deployment pause of up to ~46 s; Charge ends it (meant).
- Fixed tonight: a raid on a cliff hideout (hideout_seaside_11) is won now. The tribute quest line ("Bring 6 fish") can
  still stall, because a second battle starts after a won quest fight.
- A breaking army's hitch is spread out tonight (rout fix on).
- Switched off: weapon pick-up in battle (it crashed big battles), ship upgrade levels, the terrain ring (GPU driver
  crash), waterfalls, the scanned-rock pilot, ground plates, native river water, battle LOD, hares; the combat and movement
  wishlist (your call), the lighting swap (your call).
- **Boarding is broken for now (your choice, 16:1x: "Release with boarding broken for now").** After boarding at a port
  the hero can end up in the water beside the ship and be put back aboard again and again: 0 of 15 checks aboard in
  most navalplay runs. Something holds the hero at his boarding position; G3's fix branch (claude/g3-boarding-fix)
  is not proven and not merged. It is G3's first job after the alpha. Other parties at sea show as ships; sea battles
  and boarding fights are not proven.
- The test fights ran without a player's hand, so a battle's own ending (panel, loot, prisoners) is untested.
- Developer keys still live: F9 on the map, F10 / F11 and Ctrl+E in the world.
- Quit takes 14-36 s, and over a minute after a long session with a thousand people in the world. Loading a save
  takes ~15 s behind the loading screen.
- Engine patches are off on any game build except v1.5.6 / v1.5.5.124170, and the world is not expected to work then.
  There is no refusal screen.
