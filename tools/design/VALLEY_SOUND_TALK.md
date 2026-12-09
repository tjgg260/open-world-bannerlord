# The valley's sound and talk: the "no silence" pillar (R-94, with R-116)

**Owner:** ambient-talk. **Asked:** the relay, 2026-11-24, for the user's valley (`CalradiaWorldEngineSim`, rm89vc*): "keep developing and testing until the
mod is absolutely brilliant with lots to do and it looks fantastic. Think full medieval RPG and simulator" (VALLEY_RPG_PLAN.md). The pillar: gangs and
villagers talking at work, greetings on the road, inn chatter; work sounds at the gangs, mills, flocks, birds by day, crickets at dusk, wolves; all
native sound events first. **Branch** `claude/r-94-valley` (valley-combined-1125 + R-94). **Status:** built offline at switch 0; not compiled (a game was
up); no game run of this lane's own.

## 1. The audit (offline, 2026-11-24): what exists, what is on in the valley, what was silent

The valley module (`CalradiaWorldEngineSim`) carries almost no settings of its own: the DLL's shipping profile decides. Its voice pack is the Sargot
slice only: 33 lines, 156 clips.

### Sound

| What | Where | Valley (profile) | Verdict |
|---|---|---|---|
| Birds by day, crickets at night, wind, rivers, surf, by the ground under the player | `AmbientEmitters` (`ambient_emitters`) | 1 | Plays. Out of doors only, not inside a settlement's bubble. |
| Settlement beds, the road's music with long rests | `WorldMusicDirector` (`ambient_beds`, `music_sparse`) | 1, 1 | Plays (beds only in settlements). |
| R-116 zone loops (a 64 m cell table) | `claude/r-116-soundscape` (voice-ingame) | 0, not on this branch, not compiled | Not in the valley; its table is for rm89d1, not the window. It leaves villages and places to "soundscape_places": the gap below. |
| Work sounds at the gangs (scythe, spade, hay, saw) | native: the work spots' animations carry `villager_scythe_using`, `villager_digging_01/02`, `villager_shoveling`, `villager_making_hay`, `villager_sawing` (Native `sound_event_data.gen.xml`) | on with `field_work` | **Probably plays when near** (the gangs use the native work spots), **unproven**: no run has listened. Not duplicated here. |
| Sheep | native sheep monsters; `animals/sheep/idle` exists | `pasture_flocks` 1 | Probably plays by animation, unproven. `place_sounds_flocks` (0) adds a bleat if the ear says it is silent. |
| Mills and windmills (3 + 7 in the valley) | none | | **Silent.** `building/windmill` exists. |
| Inns and alehouses (11 + 33) | none (their interiors are shut) | | **Silent.** `tavern_exterior` exists. |
| Farms, hamlets, cottages with people (112 + 51 + 265), deserted holdings (126) | none | | **Silent.** Native `chicken/idle`, `dog/idle`, `goose/idle`, `crow/idle`, `beehive`. |
| Wolves at dusk | wild lane `wildlife_wolves_dusk` (0) | 0 | **No native wolf howl exists** (only `wind_howl`, a wind). Nothing to play; a recording is a download for the user. |
| Camp fires | native `burning_campfire` prefab | | The prefab brings its own emitter (unverified). |

### Talk

| What | Valley | Verdict |
|---|---|---|
| Overheard voiced talk (R-94) | `ambient_talk` 0; the pack holds no ambient clips | **Silent.** Nothing is heard until the table is voiced (the voice slots). |
| Text-only talk: roadside banter, the crier, tales, beggars' rumours | on | Text in the log, not voice. |
| Of Vlandia's 460 ambient lines, those that can be said outside a town | 172 (open, close, tavern 32, road 20, frames 5, valley 97) | Any line without a place tag is **refused on a road or in a village** (`PlaceFits`): 75 % of the table (market, small talk, news, greetings) could never be heard in the valley. |
| Talk at work | `work_*` is town trades (mason, porter, smith, fish); none carries a place tag | **No talk for the gangs at all**: no ploughing, reaping, vines, shepherds, mills, inn yards. |
| Gang pairs | a pair had to stand within 5 m; a work ring's spots are about 5.4 m apart | Gang workers would rarely pair. |
| Sargot's tavern | shut in every rm89v build (the town lane's finding) | Tavern talk plays only inside a tavern: none in the valley. |

## 2. What is built (all at 0; not compiled)

1. **`place_sounds` (0), `place_sounds_flocks` (0)**: `Gameplay/Audio/PlaceSounds.cs` + `PlaceSoundRules.cs` (pure, tested) + `ValleyPlaces.cs`. Reads the land
   places table the valley already has (`land_places_<world>.tsv`, 731 places: 11 inns, 33 alehouses, 3 mills, 7 windmills, 112 farmsteads, 51 hamlets,
   265 cottages, 126 deserted, 15 crosses, 108 lurks) and plays native events at them: a windmill's sails (5-20 h), a watermill's stream, an inn's yard
   (11-1 h) and an alehouse's (15-23 h), bees at one farm in three in the warm months (8-18 h, dry, light), chickens by day and a dog at any hour at
   farms and hamlets with people, a goose at some hamlets, a crow over a deserted holding by day. Rain keeps the animals in; none indoors, in a fight or at
   sea. At most 3 loops and 2 accents alive, one accent every 6 s at most, each place its own gap; first heard after a random part of a gap, never at once.
   Per 2 s: a scan of the places that can sound (about 600 of 731), no allocation once loaded. **Every event named is one the game itself names**
   (`tools/audio/native_events.py` makes the fixture of 876 `event:/mission/` and `event:/map/` names; a test checks each).
2. **Talk in the valley** (`ambient_talk` stays the switch; 0):
   - tags `field`, `vines`, `pasture`, `mill`, `inn` (the gang, the flock, the mill or inn yard within 45-60 m of the player: WorkLife's sites and the land places),
     the four seasons, and `anywhere`; a line that names none of the place tags is refused on a road or in a village, so the neutral talk (weather, children, the news,
     greetings) is tagged `anywhere` by `tools/voice/tag_anywhere.py` (conservative: no street or shop or tavern or gate or harbour word; 133 of Vlandia's lines tagged).
     Outside a town 172 lines can now be said become **305** of 460;
   - **talk at work**: two people using work spots count as a pair up to 10 m apart (a ring's width), keep working (nobody turns round) and talk; the scene
     ends past 13 m;
   - **97 `valley_` lines for Vlandia** (31 field, 19 vines, 16 pasture, 15 mill, 16 inn; seasons and hours), written to `AMBIENT_TALK_WRITERS.md`'s bar.
3. Offline checks: `tools/tests` (PlaceSoundRulesTests, AmbientTalkValleyTests, the culture tests with the new tags), `check_ambient.py` (new tags and the
   `valley_` family: Vlandia needs 60, 8 for each tag), the settings profile (0 problems).

## 3. Cost

- **Frame**: `PlaceSounds` is a 2 s tick (no per-frame work); `AmbientTalk`'s valley scan is the once-a-second pass over WorkLife's workers (about 100) and the
  places (731), no allocation. Both need the frame pair before they ship on (CLAUDE.md section 4): R1, `set:place_sounds=1` and `set:ambient_talk=1`, per 360 m
  window. Not run.
- **Memory**: the places list about 60 KB; the live sound events at most 5 (3 loops, 2 accents), each a native event (the native bank is already resident).
  Unmeasured; the R1 pair's `ProcessMem` before and after will say.

## 4. Voicing the valley (what to ask the voice slots for)

Today the valley is silent in speech because nothing of the ambient table is voiced. The first voicing of the valley is the lines that can be said outside a town
plus the names round Sargot (`ambient_pack.py ... --outside-town --names ... --around town_V1 --near 45`): **331 lines, 1,427 clips, about 105 minutes of GPU**
(four 30-minute slots; the 22-minute-step job resumes by hash), against 276+ minutes for the whole of Vlandia. After it, an overheard conversation on the road,
at a field gang, at a mill or an inn's door is heard in Vlandian voices with lip sync; the valley's news frames name its own villages. Decision for the relay: the
slots, one at a time, as the coordinator allows.

## 5. For the daily run (faster-builds-2)

- Switches: `place_sounds=1 place_sounds_flocks=1`, and for talk `ambient_talk=1 ambient_talk_3d=1 ambient_talk_subtitles=1` once a pack with the valley's lines exists.
  All 0 until proven.
- No new test word: **the R1 ride with those switches is the word, and `python -I tools/voice/check_valley_log.py <run's cwe_log.txt>` is its reader** (relay,
  2026-11-24: "have the daily activity run check that the gang talk and place sounds are heard (log lines), and say what word does it"). It reports the places
  read, the loops and accents that started by kind, the flock bleats, the valley_ scenes begun and lines played, and FAILs on: no land places read, no place
  sound in the whole ride, an event the engine refused ("the engine has no ..."), no valley_ talk begun or played, a planned line whose sound did not play, a
  line with no lip sync file, a talk exception. `--sounds` or `--talk` for one half (the talk half needs the voiced valley pack in the Sim module). A log is
  not an ear: a listening pass by the user is what proves it.
- The synthetic-voice disclosure stays in the README as for 0.1 (the relay, 2026-11-24).

Not checked: compile, the unit tests, harmonycheck, any game run; whether native work and flock sounds already play; the 3D falloff of `tavern_exterior` and
`windmill` at the reaches chosen (80 and 50 m); that the land places' coordinates are in the player's frame in this world (LandMeetings compares them the same way).
