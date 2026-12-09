# R-127: Artem's animals (ArtemsHunts v1.2.0), used with permission

The user, 2026-11-24 ~20:40 (relayed): "Oh no let's just take everything from Artemis / He said we could". The author
of ArtemsHunts gave the user permission, so the rule against using installed mods' assets is lifted for Artem's work.
The author's own words are to be put on record (the relay asks the user). Credits line: "Animals by Artem
(ArtemsHunts), used with permission". We take his assets and data, never his DLL code. Players must not need his mod.

## 1. Inventory (read 2026-11-24 from `Modules/ArtemsHunts`, his own `ModuleData` and `AssetPackages/pack0.tpac`)

| animal | his monster / item | skeleton (in his pack) | action set: actions, clips | meshes, textures | sound class | for the valley |
|---|---|---|---|---|---|---|
| **red deer** | `deer` / `deer` | `deer_skeleton` | `as_deer`: 85 actions, 11 clips (idle 1-2, walk, gallop with strafes and turns, hit, death) | `deer_mesh`, fur `deer_fur_mat` (`deer_d`, `deer_fur_d`), doe parts `m_deerdoe` | bovine | yes: the hunt's main game |
| **wild boar** | `boar` / `boar` | `boar_skeleton` | `as_boar`: 115 actions, 41 clips (idles, walk, gallop and strafes, attacks 1-4, hits, deaths) | `boar_mesh1`, fur `boar_fur_matu` | boar | yes: the dangerous hunt |
| **wolf** | `wolf` / `wolf` | `arm_wolf` | `as_wolf`: 99 actions, 30 clips (idles 1-6, walk, gallop, attacks, howl, deaths) | `wolf`; three coats: `Wolf_Albedo`, `Wolf_Black_*`, `Wolf_photo_*` | dog | yes: packs at dusk, the night threat |
| **bear** (brown, black, polar) | `bear` / `bear`, `black_bear`, `polar_bear` | `bear_skeleton` | `as_bear`: 69 actions, 17 clips (idles, walk, attacks 1-5, roar, deaths) | `bear_mesh`, `black_bear_mesh`, `polar_bear_mesh` with fur shells | bovine | brown bear yes (deep woods, rare); black and polar no |
| hyena, lion | `hyena`, `lion` | `hyena`, `lion_skeleton` | 90 actions each | | dog | no: outside the slice |
| **falconry** | human actions `act_hawk_fly`, `act_eagle_holding` | `human_skeleton` | 2 clips | `hawk_mesh_test` | | later: a lord's hawk (birds of prey on the arm) |
| hunting kit | items `hunting_horn`, `hunting_glove`, `hunting_trap`, trophies `boar_head`, `bear_head` | | `act_horn_blow`, `act_set_up_hunting_trap` | `pb_warhorn`, `hunting_glove`, `hunting_trap_item`, `bear_brown_trophy` | | yes: the hunt's gear and trophies |

Sounds: 61 entries in his `module_sounds.xml`, 66 files in `ModuleSounds` (61 MB): wolf growl, howl and attack, bear
growl, attack and injured, boar attack, death and injured, eagle screams, wing flaps, the trap, whistles and barks.

The fox, hare, birds in flight, squirrel and badger are not in his pack: the Sketchfab plan (`ANIMAL_SOURCES.md`)
stays the fallback for them only, on hold.

## 2. Offline checks

- **Format:** his `pack0.tpac` has the same header as Native 1.5.7's, War Sails' and our own pack (`TPAC`, version 2,
  the same 16-byte header id), on game v1.5.7: built by a matching editor.
- **References:** every skeleton his action sets name is in his pack. The clips not in his pack are Native's horse
  and tavern clips (`horse_canter_1`, `anim_hangout_*` ...), which his sets borrow. The item meshes not in his pack are
  Native's (`torch_g`, `boar_head`; `hyena_mesh` only for the hyena). He also adds lines to two native action sets
  (`as_horse`: throw off the rider; `as_human_warrior`: falconry, the horn, tavern drinking): we would not copy those.
- **Not in use here:** ArtemsHunts is not selected in the user's launcher (`LauncherData.xml`: `IsSelected false`).

## 3. Bringing it into our module: the constraints

1. **Size:** his pack is 184 MB, over GitHub's 100 MB per-file limit: it cannot live in the repo. It lives at
   `C:\Users\tjgg2\cwe_asset_sources\artemshunts_1.2.0\` (with a SHA256 manifest) and a stage script copies it into a
   module's `AssetPackages` at deploy and into the release zip.
2. **Names inside the pack:** resource names (`deer_skeleton`, `wolf`, `arm_wolf`, the clips) are fixed in the tpac. A
   player who also runs his mod would load every one of them twice, which has killed the engine at the main menu
   before (memory editor-import-learnings: the same resources twice). Options: (a) ship his pack as is and declare his
   mod incompatible (the BLSE metadata plus a start-up warning; the vanilla launcher enforces nothing); (b) rename the
   resources in a copy of the pack, at the same length so no offsets move, references included (unproven RE; the
   resource GUIDs may clash anyway); (c) the editor route (import his resources and republish under new names: no
   source files, and the editor's rename never worked for us). Recommended: (a) now, proven by one run with both mods
   loaded, then (b) only if that crashes and players ask.
3. **XML:** our own copies of his monsters, items and action sets under `cwe_artem_` ids (`cwe_artem_deer`,
   `cwe_artem_as_deer` ...) pointing at his skeletons, meshes and clips, so no XML id clashes with his or native's. The
   action sets are engine-side XML: they load only if listed in `project.mbproj` (memory module-mbproj).
4. **Wildlife:** `AnimalAssets` maps deer, boar and wolf (and later the bear) to the `cwe_artem_` items behind one
   switch at 0 (`wildlife_artem_animals`); the mapping agreed with things-todo-wild (`wildlife_native_bodies`).

## 4. What the runs showed (2026-11-24, coordinator-3's runs)

- **The companion alone loads and is picked** (run `20261124_211900`, `wildlife_artem_animals=1`): our log
  `species: deer -> cwe_artem_deer, boar -> cwe_artem_boar, wolf -> cwe_artem_wolf`, the hunting test PASS.
- **Both mods ticked** (run `20261124_215223`, VOID: no world within 15 min): the engine log (`rgl_log_34736.txt`)
  loads both packs without an assert ("Loading packages ...ArtemsHunts... / ...CalradiaWorldEngineAnimals... Loading
  done"); then, 2 s later, `ArtemsHunts could not be loaded correctly.`, which is his DLL failing in that module set,
  followed by a dialog nobody answered. The double resources are not what stopped it. The start-up warning stays.
- **The pack overrides five native resources** (every load, ours or his: run 211900's `rgl_log_13820.txt` lines
  550-554, "Overriding item"): `anim_command_bow`, `fur_skin`, `hog_trot`, `hog_walk_forward`, `stand_non_combat`.
  With the companion ticked, every native hog walks and trots on his clips, a human idle (`stand_non_combat`) and the
  bow-command gesture are his versions, and the native `fur_skin` is his. Not yet looked at. Options: accept after one
  look at Sargot's civilians and pigs; or strip the five from our copy of the pack (tpac surgery or an editor
  re-publish, unproven).
- **The relay's ruling (11-24):** accept them after a look pair. The relay judges the shots. If his idle or hog clips
  look worse or wrong, those entries are stripped (editor re-publish). The companion is not left off as a policy: once
  the look pair and the huntshots and hunt runs pass, `wildlife_artem_animals` goes to 1 in the profile, with a README
  off line. The look pair is the `huntshots` word run twice, the same DLL and world and `set:wildlife_artem_animals=1`
  in both arms, without and then with `-ExtraModules CalradiaWorldEngineAnimals`. The animal shots are taken in the
  fields outside Sargot's gate: a field 40-200 m out, then 22-38 m beyond. Run `20261124_220537` found no open ground in
  the hunter's woods and took no pictures. After the animal shots its step `LookShots` takes:
  - `look_hog_walk` / `look_hog_trot`: the native village hog passing 6 m off, shot when its clip is `hog_walk_forward`
    or `hog_trot`;
  - `look_idle_player`: the player standing unarmed at Sargot's gate at noon (`stand_non_combat`);
  - `look_command_bow`: the bow-command gesture;
  - `look_idle_town_1/2`: townsfolk whose clip is `stand_non_combat`, at 4.5-6 m.

  Each shot logs its clip, and the clips of the people near the gate are counted: townsfolk on villager sets don't
  use `stand_non_combat` (in Native it is the unarmed idle of `as_human_warrior` and `as_human_lord`).
- **The first look pair** (tip `251ab180`, Sim rm89vc5; OFF `20261124_223214`, ON `20261124_223643`; side-by-side sheets
  in `C:\Users\tjgg2\cwe_fb2\r127\lookpair_251ab180`):
  - The animals in the field outside Sargot's gate: Artem's boar and wolf read as wild beside the hog and dog stand-ins.
    His deer is small, about doe size. His three faced away from the camera (about 45 degrees) while the stand-ins held
    broadside: the next run logs each animal's angle off broadside.
  - `stand_non_combat` (the player standing unarmed) and `anim_command_bow`: OFF and ON show the same pose.
  - The hog shots were empty. Movement clips read back only as prebaked blends ("1002467048434979358_5"), so the shot
    waited for a clip name that never came and fired after the hog had left the frame. It now shoots when the hog is
    in the middle.
  - No townsfolk shot: all 52 people near the gate gave the same blend name. They are now chosen by their set's idle
    clip.
  - OFF crashed about a second after the bow-command gesture: `Native+0x73FA24` (read 0x18), a frame-move worker with
    FMOD on the stack, a new address. Native never plays that gesture on an unarmed agent, so the test no longer plays it.
  - Memory: the ON arm started +284 MB private and +337 MB machine commit above OFF. Machine commit was near the limit
    (about 44 of 48 GB), so the pack's cost is about 0.3 GB, not measured cleanly.
- **The look pair, take two:** a short word of its own, the hunting word with `lookpair`, run with the companion
  off, then on. It skips the forest and the wild animals. At noon it shoots the village pig walking and trotting on
  open ground by Sargot's nearest village, then three townsmen on the default (warrior) set, whose unarmed idle is
  `stand_non_combat`. They stand side by side at the first open navmesh spot out from Sargot's middle and are shot
  from eye height at 6 m and 4 m. The spots are found the same way in both arms, so the cameras match. Memory is
  logged at the start. `huntshots` is back to the animals only.
- **The look pair, take two: no visible change.** Tip `bfa2542e`, Sim rm89vc5: OFF `20261124_225652`, ON
  `20261124_230009`, both ALL PASS with no crash. Sheets are in `C:\Users\tjgg2\cwe_fb2\r127\lookpair_bfa2542e`. The
  spots and cameras are the same in both arms: Echarfurd's pig ground, and in Sargot the spot (4394.6,4425.8), 12 m from
  the middle, on grass between the rock and the houses (not the market itself).
  - The village pig walking (0.8 m/s) and trotting (2.1 m/s): the same gait and size in both, nothing odd. These are
    single frames; the motion over time was not compared.
  - Three townsmen on `as_human_warrior` (act_walk_idle_unarmed -> stand_non_combat), standing: the same pose.
  - Memory at the start of the word: ON +78 MB private over OFF. The first pair gave +284 MB; machine commit is noise
    at about 44 GB. So the pack costs about 0.1-0.3 GB.
- **ArtemsHunts needs ArtemCore:** his `SubModule.xml` doesn't list it, but his DLL refers to it. Both READMEs say so.

## 5. Shipped ON (the relay, 2026-11-24: "Go ahead with (1) and (2)")

- **(1) The switch:** `wildlife_artem_animals=1` in the code default and the shipping profile, with the run ids in
  its comment. Off line in `PLAYER_README.md` and the release README (`tools/package/alpha/README.txt`, "New in 0.1.2"):
  `wildlife_artem_animals=0` brings back the stand-ins, and unticking the companion does the same. Without the companion
  the switch changes nothing.
- **(2) The release, opt-in** (coordinator-3's review, 11-24): `tools/package/stage_alpha.py --with-companion` zips the
  companion beside the mod as `Modules/CalradiaWorldEngineAnimals/` (76 files, 235.7 MB). Without the flag (the
  default), no zip carries Artem's pack. The sources are the repo's generated XML and, from the durable copy, the
  pack (renamed `cwe_artem_animals.tpac`) and the sounds, each checked against the SHA-256 manifest at `--dry`,
  `--verify` and `--zip`; `--zip` refuses a companion that is not whole. The companion's own `README.md` tells players
  how to tick it and turn it off. `CREDITS.txt` is worded to be true with or without the companion folder; the
  release README is unchanged. Offline proof: `--dry` on the HyMap world says the companion is not in the package, and
  with the flag lists it; a broken copy (wrong bytes, a missing sound) is caught; the zip layout was checked.
- **The gate before any release carries the companion** (coordinator-3, all four):
  1. Artem's own words of permission on file for the release record. The user must supply them; they aren't on file yet.
  2. The user's explicit go to publish his pack on Nexus (publishing is the user's).
  3. The double load (ArtemCore + ArtemsHunts + ours ticked) proven. 20261124_215223 was void: it ran without
     ArtemCore, and his DLL failed at start-up. `tools/run_autotest.ps1` now keeps the desktop and the game's window
     text when no module log appears within 240 s, on a stall and on a timeout (`hang_*.png` / `.txt`).
  4. A clean-install load from a real `--with-companion` zip.
- **(3) Wishlist:** remove our October `cwe_deer`/`cwe_boar`/`cwe_wolf` from `pack0.tpac` and `cwe_animals.xml`
  (an editor re-publish).
- **Later:** turn his animals side-on for the pictures (they faced about 45 degrees away while held). Check his deer's
  size (it reads as a doe), and add the brown bear to the deep woods.

## Not checked

- The five native overrides: what his versions change, by eye (the pigs, civilians standing).
- Action types: my parse of Native's `action_types.xml` did not confirm the `act_horse_*` names his sets use; they are
  native in practice (the horse uses them), but not proven by the check.
- His sound XML's variation paths were not parsed (the tag differs); the 66 files are there.
- How his animals look in the valley's light, beside native: the next huntshots run.
