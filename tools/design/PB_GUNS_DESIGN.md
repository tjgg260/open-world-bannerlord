# Persistent Bannerlord's guns, cannon and music in play (R-141, 2026-11-29)

The user, 2026-11-29: "let's do it all now" (guns, cannons and the music, which the PB team confirmed is theirs). R-139
copied the pieces into the companion module `CalradiaWorldEnginePB`; R-141 puts them in play, offline, every piece behind
its own switch at 0 and the master gate `pb_assets`. No game run yet.

## The player moments

- **Music (pb_music).** *I ride out of Sargot at dusk and the road music turns to a lone fiddle playing Kalenda Maya. In
  the tavern that night two musicians play a saltarello on hurdy-gurdy and drum while a girl dances.* Pillars: light and
  air, people with routines.
- **The Sulphur Company (pb_gun_company).** *In a big town's tavern sits a captain of strange sell-swords from over the
  sea. Hire them, and their first volley is a thunderclap and a bank of white smoke that breaks the charge; then they
  stand helpless for half a minute ramming the next ball home.* Pillars: people, systems shown in the world.
- **The bombard (pb_bombard).** *Five days into the siege a rich king's bombard arrives. A thunderclap from the camp, a
  plume of white smoke, and stone dust jumps from the wall.* Pillar: systems shown in the world.
- **Late era (pb_late_era).** *At a new game I choose the age of powder: the richest crossbowmen carry handgonnes and
  the market sells lead and powder.* A whole-game variant for players who want guns; off by design (1100-1300 setting).

## Music: what is built

- **Fourteen tunes**, chosen by period and culture from PB's 54 MIDI files: the 1100-1300 ones (Kalenda Maya, A l'entrada,
  La Quarte Estampie, Saltarello, Stella splendens, Palastinalied), then folk tunes that sound of the land (Greensleeves,
  John Barleycorn, Soldier's Joy, Herr Mannelig, Varvindar friska, two Ottoman longas and Katibim for the Aserai). Left
  out: every RIGHTS RISK row (Age of Empires, Warband, Piaf, Aznavour, System of a Down...) and the famous concert pieces
  (Can-Can, Mozart, Grieg): in a 13th-century tavern they read as a mistake. Khuzait get none: nothing in PB fits them.
- **Rendered once, offline** (`tools/assets/pb/midi_render.py`, numpy): a SoundFont 2 sample player (zones, loops, the
  volume envelope, tuning, pan, sustain pedal) and a small room reverb, with PB's own soundfonts (Ancient Instruments Of
  The World; ArabTurk for the Aserai), arranged per channel in `pb_music.py`. ffmpeg encodes .ogg (Vorbis q5): 27 MB
  for 23 minutes of music. Audio lives outside the repo (`cwe_fb2\ext_persistent\pb_r141_music`, SHA-256 in
  `companion/CalradiaWorldEnginePB/pb_music.tsv`), staged by `stage_pb.ps1 -Music`.
- **Checked offline** (`check_pb_music.py`): every preset used plays an A for A4 within 20 cents (it found the crwth 45
  cents sharp, the bone flute's root mis-tagged, the lyre 17 cents flat, and two drone instruments whose drone a fifth
  away drowns the melody: those were corrected or replaced); every file -20 dB RMS (+-3), no clipping, no dropped part.
- **Travel.** PSAI loads every module's `Music/soundtrack.xml` and merges them as whole themes. Ours are
  `91400000 + the native theme id` (Campaign Standard, each culture's Campaign A or B, War Sails' NordCampaign). A prefix on
  `PsaiProject.BuildPsaiDotNetSoundtrackFromProject` moves their groups into that native theme when `pb_music` is 1, and
  drops them when it is 0 (`Gameplay/Pb/PbMusic.cs`, rules in `PbRules.Step`). Native then picks among its own tracks and
  ours by its own weights; a tune never follows itself. Proven offline with the game's own PSAI DLL: 1 = native 404
  segments + 15 ours in 7 themes; 0 = native's 404 exactly.
- **Battles and sieges keep native's orchestra only** (a cut against the brief: a soft folk tune under a cavalry charge
  reads as a bug). The warhorns already belong to the siege works (R-136).
- **Taverns and halls.** `pb_r141_music_tracks.xml` (native `SettlementMusicData`: culture, tavern or lords_hall, the
  instruments the musicians hold, tempo for their hands) is loaded by code only when `pb_music` is 1, after SandBox
  registers the type. At most two per culture and place, so native's two stay at least half. Each plays a module sound
  (`pb_r141_music_sounds.xml`, 3D at the musicians) by name, as native's `MusicianGroup` does; `TavernLife.PlayListFor`
  sees them too.

## Guns: what is built

- **Data** (companion, loaded always and inert, so a save holding them loads with the switches at 0):
  `Items/pb_r141_guns.xml` (handgonne, early arquebus, arquebus, lead balls, a foreign cuirass and sallet: PB's meshes
  under new `pb141_` ids), `pb_r141_troops.xml` (the Sulphur Company: handgonner 16, arquebusier 21, master gunner 26),
  `pb_r141_gun_action_types.xml` + `pb_r141_gun_action_sets.xml` (PB's four clips: release, ready, two reloads, added to
  `as_human_warrior` under new action names only), `pb_r141_gun_usage_sets.xml` (a crossbow's stance with PB's clips).
- **Numbers** are set against native's crossbows: slower to reload (speed rating 20-30 against 60-80), less accurate
  (45-65 against 85), harder hitting (110-140 Pierce against 57-100). At game start the guns' missile speed and damage are
  scaled by the loaded crossbows' means over native's (`PbRules.GunScale`), so with RBM they keep the same place against
  RBM's crossbows.
- **Each shot** (`PbArms.PbShots`, any mission): one of PB's four handgonne shots, PB's `pb_musket_effect` smoke for 7 s,
  and fright: enemies within 18 m lose up to 6 morale, once per 8 s each.
- **The company** (`pb_gun_company`): a postfix on `RecruitmentCampaignBehavior.UpdateCurrentMercenaryTroopAndCount`.
  When native re-rolls a town's tavern mercenaries and the town's prosperity is at least 5,000, 8 % of the time they are
  3-7 Sulphur Company men instead (arquebusiers in towns of 8,000+, a third of the time).
- **Late era** (`pb_late_era`): crossbowmen of tier 3 and up carry guns (tier 3 handgonne, 4 early arquebus, 5+ arquebus)
  and balls instead of bolts; towns keep 1-2 of each gun and 4-8 lots of balls by prosperity.
- **The bombard** (`pb_bombard`): the rule (`PbRules.Bombard`: the onager of a realm whose ruling clan holds 400,000+
  gold, in a siege 5+ days old) and the shot (`PbArms.FireBombard`: PB's cannon bang and a 3.5x plume). The placing is the
  siege works' (R-136, `SiegeWorksPlan.FinishedPrefab`): a five-line hook, handed to that lane
  (shared notes `R141_HANDOVER.md`). PB's cannon prefab has no firing code (PBCannon was multiplayer C#, stripped), so the
  bombard is a camp engine with a bang, not a crewed weapon in the assault: that is a later, bigger piece.

## Risks and what retires them

- **Does native single player fire a Musket-class item, and does the AI use it?** The engine supports the class (it is
  in the enums, MP used it); unproven here. Retired by the first test word below (a battle with the company).
- **The clips:** PB's four gun clips need `pb_handgonner_animation_client.tpac` (staged). A missing clip shows as a
  T-pose; the same run shows it.
- **Module sounds that last minutes** (tavern tunes 35 s-8.7 min): loaded as module sounds, memory unmeasured (27 MB of
  .ogg at most).
- **Rights:** the tunes kept are all public domain or PB's own transcriptions credited in their SONGS.md; the soundfonts'
  licences are not stated by PB (TimGM6mb, unused, is GPL-2). Ask the PB team before a release carries them.

## Not checked

- No game run: nothing here has loaded in the game.
- The tunes have not been heard by a person: checks are pitch, loudness and gaps only.
- Memory and frame cost (one MissionLogic, per shot only; the tavern sounds) unmeasured.
