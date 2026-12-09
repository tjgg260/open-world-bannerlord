# Voice and lip sync for our dialogue

User's question: could we create audio and lip sync for all the lines the mod adds? Then: "Can we have new voices" (a new
synthetic cast, a town must not sound like one person). Then: the emergent story will template lines from world state, so
names of people and places must be handled.

Short answer: yes. Native's code already reaches our conversations (by reading, section 1; a test word proves it in the game,
section 8). Almost all our lines lack the id a voice is found by, and one hook fixes that without editing them (section 3). The
recommendation is a local model, **VoxCPM2** (Apache-2.0), plus Rhubarb Lip Sync (MIT): both are downloads the user must approve
first (section 6). Nothing has been downloaded.

Verified means read in the decompiled game or measured from its files on 2026-11-01 (game as installed). Inferred is marked.
Nothing here has been heard or seen in a running game yet.

## 1. How native does it (verified by decompiling)

**Registration.** At start-up `Module.LoadLocalizationXmls` hands every loaded module's folder to
`LocalizedTextManager.LoadLocalizationXmls`, which finds each `<module>/ModuleData/Languages/**/language_data.xml`. A
`<VoiceFile xml_path="VoicedLines/x.xml"/>` in it registers that file under the language. `BannerlordConfig.Initialize` then
calls `MBTextManager.TryChangeVoiceLanguage`, and `LocalizedVoiceManager.LoadLanguage` reads each file into one dictionary, id
to `VoiceObject`.
- **A third-party module's folder is searched exactly like native's.** `Modules/Lowborn` does this now (`VoicedLines/voiced_lines_en.xml`),
  and today's rgl logs show the three native files being opened the same way.
- The same id in a second module **adds** its paths to the first's (`AddVoicePaths`); it does not replace them.
- The file lives at `Languages/VoicedLines/sandbox_voiced_lines_en.xml`, not under `EN/` (correcting the brief). The clips are under `EN/PC/`.
- Each path is stored as `<module>/ModuleData/Languages/<path>`, with `$PLATFORM` left in.
- Only the voice language's files load. A player with another voice language hears nothing of ours until we register there too.

**Finding a line's voice.** `ConversationManager.ProcessSentence` runs for **every** sentence, the player's too: `UpdateSpeakerAndListenerAgents`,
then the sentence's consequence, then `MBTextManager.TryGetVoiceObject(text)`, then
`VoiceOverModel.GetSoundPathForCharacter((CharacterObject)SpeakerAgent.Character, vo)`, then `CampaignMission.Current.OnConversationPlay(..., soundPath)`.

`TryGetVoiceObject` reads the id from the text's `{=id}` prefix. Three cases matter to us:
- `{=abc}...`: id `abc`. Variables in the text don't matter: the clip plays whatever they hold.
- `{=!}...`: it walks the text's `{VAR}` tokens and returns the first variable whose own text has a voice. So **`{=!}{CWE_X}` is voiced
  if `CWE_X` was set to a text with an id**.
- No prefix: the id is the empty string, so no voice.

`DefaultVoiceOverModel.GetSoundPathForCharacter` picks among the id's paths:
1. A path containing `<character id>_<player gender>`, then `<character id>_` (named characters).
2. Regex on the file name, each tier used only if the one before found nothing: `accent_gender_persona_`, `accent_gender_generic_`; then
   `accent_persona_`, `accent_generic_`, `gender_persona_`, `gender_generic_`; then `persona_`, `generic_`, any path with `accent_` (the last
   tier checks gender in the name).
3. From what's left: a hero takes `hero.RandomInt(n)` (stable per hero), a party's man `party.RandomInt(n)`, anyone else `GetRandomElement` (a new roll each line).

Then it prints `[VOICEOVER]Sound path found: `, replaces `$PLATFORM` with `PC` and adds `.ogg`.

The conditions:
- **Accent:** culture, and for the Empire `imperial_high` when `ConversationTagHelper.UsesHighRegister` (noble clan or merchant class, non-tribal), else `imperial_low`. Also
  `vlandian`, `sturgian`, `khuzait`, `aserai`, `battanian`, and bandit classes (`forest_bandits`, `sea_raiders`, `mountain_bandits`, `desert_bandits`, `steppe_bandits`, `looters`). A culture not listed gets an empty accent, and then the last tier's regex is `.+_.+`: every clip of that gender for the id matches. **`nord` is not in the list**, although the Naval files use `nord_*`, so a Nord can speak any accent in a line's list at random. **Correction (11-12): War Sails adds `NavalDLCVoiceOverModel` over SandBox's, which maps `nord` and `southern_pirates`**; StoryMode adds its own too. So our model wraps the one before it (`AddModel<VoiceOverModel>`, its `BaseModel`) and needs no accent of its own.
- **Gender:** `character.IsFemale`.
- **Persona:** `curt`, `earnest`, `ironic`, `softspoken`, from the XML attribute `voice`. `lords.xml` spreads its 400 across the four. **None of the 549 characters in `spnpccharacters.xml` has one, so every townsperson of a culture and gender is `softspoken`** (`GetPersona`'s default): the "one person" problem, section 4.
- **Age: native has none.** No age test in the code, no age word in any of the 2,029 clip names.

**Playing it.** `SandBox.Missions.MissionLogics.CampaignMissionComponent.PlayConversationSoundEvent`:
`SoundEvent.CreateEventFromExternalFile("event:/Extra/voiceover", path, Mission.Current.Scene, false, false)`, `SetPosition(speaker)`, `Play`, then
`_currentAgent.AgentVisuals.StartRhubarbRecord(<path with .xml>, soundId)`. The engine does the rest. `OnPreDisplayMissionTick` lets it go when it stops: `StartRhubarbRecord("", -1)`.
There's no separate lip-sync view. On the campaign map, `SandBox.View.Map.MapConversationTableau` does the same for the table scene (we don't use it: our patch takes map conversations to our mission).

**The clip and XML, measured over all 1,154 SandBox clips:**
- Vorbis, 48 kHz, mono, nominal 160 kbps (mean actual 129 kbps), 16.1 kB/s on disk; mean 5.9 s, longest 22 s, total 6,835 s. StoryMode and NavalDLC are also 48 kHz mono.
- Loudness (sample of 90, ebur128): **-14 LUFS** (median -13.9, sd 1.2), true peak about -0.6 dBFS, LRA 6.5.
- XML: plain Rhubarb, CRLF, `<rhubarbResult><metadata><soundFile /><duration>7.27</duration></metadata><mouthCues><mouthCue start="0.00" end="0.22">X</mouthCue>...`, times to two
  decimals. Shapes A-H and X, all nine used by native. So native was made with Rhubarb's default `--extendedShapes GHX`, and Rhubarb's `-f xml` needs almost nothing done to it.

## 2. Our path (verified by reading; proven only when the test runs)

**Yes, our conversations reach native's voice code. No hook is needed for the plumbing.**
- `GameplayHost.CampaignWorldBehaviors` adds native's `CampaignMissionComponent`, which sets `CampaignMission.Current`, and `MissionConversationLogic`.
- `OpenWorldConversations.StartTalk` goes `MissionConversationLogic.StartConversation`; `StartMapConversation` goes `SetupAndStartMapConversation`, then `StartNew`. Both end in `ProcessSentence`.
- Nothing in the mod patches `ProcessSentence`, `OnConversationPlay` or the sound. `KingdomLayer` hides `CampaignMission.Current` only inside two checks.
- `BattleViewGate` gates only `CampaignMissionComponent.OnMissionTick`; the sound's release is in `OnPreDisplayMissionTick`, not gated.
- `SetAgentLodZeroOrMax(true)` is called on the talkers by `OnConversationStart`, so face detail should be there (inferred: the engine side wasn't read).
- One of our lines plays a native clip today by sharing its id: `nYCXzAYH` in `HideoutBoss`.

**What is missing:**
1. Ids. 937 of 967 spoken lines have none usable (section 3).
2. **Barks do not go through a conversation** (companions' banter, the crier, last words, market calls: section 3): they need one small class calling the same three engine calls.
3. **A risk this makes live:** native's release reaches `val.AgentVisuals` of the speaker. In the open world a partner can be removed in mid-talk (`OpenWorldConversations.OnAgentRemoved` ends the talk). Native's missions hardly ever do that, so a clip playing then could throw in a tick (inferred). `play:voicetest` removes a partner in mid-clip to find out; if it throws, `OnAgentRemoved` should clear the sound first, behind the voice switch.

## 3. What we'd voice (`tools/voice/lines.tsv`, regenerate with `py -3 tools/voice/extract_lines.py [--residual]`)

| | Lines | Words |
|---|---|---|
| **NPC speech, whole lines** | **967** | **12,316** (65,698 characters) |
| in a conversation | 690 | 9,871 |
| barks: no conversation, a message with a portrait | 277 | 2,445 |
| Parts of a line (dropped into another) | 60 | 334 |
| Player lines | 209 | 1,278 |
| Narration: place lore (`cwe_lore_strings.xml`), not spoken today | 79 | 1,499 |
| Not speech: quest titles and logs, menus, messages | 480 | 5,194 |

**The brief's count of 440 ids and 2,600 words is far too low**, because most of our speech isn't in `{=id}` strings or in dialogue calls: it is bare C# strings reached through variables, and quest tables. Raw, there are 317 direct dialogue calls, 64 of them `{=!}{VAR}` shells, and 191 distinct ids (1,087 words). The extractor follows the variables through helpers, locals, fields, arrays, ternaries, switches and interpolation, and reads `LineDef` and `BanterLines`. Where the words are: quest lines 5,754, banter 2,043, then `AskDialogue` 714, `ChildTalk` 588, `Campfire` 331.

Of the 967:

| | Lines | Words | |
|---|---|---|---|
| Have a stable id | 30 | 259 | |
| `{=!}` | 82 | 886 | silent as they stand |
| No prefix | 855 | 11,171 | silent as they stand |
| **Fixed text** | **676** | **7,263** | 25 lines ready; **651 only lack an id** |
| Player's gender only (`my lord/lady`) | 6 | 111 | two takes |
| Variables | 276 | 4,933 | section 3b |
| Shells of other lines | 9 | 9 | nothing to do |

Limits of the count: static reading; `--residual` was read by eye, and 18 method-level entries list what the resolver can't walk to. Some `{$hole}` kinds are guessed. Some text the quest code logs (`LineDef.Done`) is counted as not speech although it reads like speech.

Safe findings from the script: no id is used by both an NPC and the player (0), one id holds two texts (`cwe_more`, a player line), one of our ids has a native voice (above).

**Player lines.** Vanilla doesn't voice the player, but nothing in the code stops it: `ProcessSentence` runs for them, and they're silent only because no XML holds their ids. So: don't add them. A clip mapped to a player line would play through the player's accent, gender and persona.

### 3a. The hook for ids: one Harmony postfix instead of 700 edits

**As built (11-12): the lookup is in our model, not a postfix.** `TryGetVoiceObject` is about 30 bytes of IL, small enough for the JIT to inline into `ProcessSentence`, where a Harmony patch would never run. `ProcessSentence` calls `VoiceOverModel.GetSoundPathForCharacter` through its virtual method right after, with `vo` null when native found nothing, so `CweVoiceOverModel` hashes `ConversationManager.CurrentSentenceText` there (section 10). Same key, same result, no patch.

Editing each literal is churn, and interpolated strings can't take a prefix. Instead: a postfix on `MBTextManager.TryGetVoiceObject`, behind a switch (`voice_lines`). When native found nothing and the speaker isn't the player, it hashes the **rendered** line (lower case, tags stripped) and looks up `cwe_v_<sha1 8>`, the id the TSV's `action` column already proposes.
- Gender lines then just work: each rendering has its own key, so two takes need no code.
- Fixed lines need no source change.
- Called once per sentence on the main thread: no per-tick cost.
- Shells need nothing either. If a shell should hold a real id, `SetTextVariable("CWE_X", "{=cwe_x}...")` works by native's own walk; the test proves that route.

### 3b. Lines with variables (276; per line in the TSV)

| Variable | Lines | Fallback |
|---|---|---|
| Money and counts: `{GOLD}`, `RewardGold`, `{COUNT}`, `{ITEM}`, days, prices | 88 | Reword: "I'll pay you well". The subtitle keeps the sum |
| Places: `{HOME}`, `{THERE}`, `{PLACE}`, `{TOWN}`, `{REGION}`, `{NEIGHBOUR}` | 112 | "here", "that town", "the frontier": section 5 |
| `{WAY}` (directions) | 38 | Cut from the speech, keep on screen |
| People: `{TARGET}`, `{G}`, `{WHO}`, a lord's name | 110 | "the headman", "my kin": section 5 |
| The player: `{PLAYER}` | 28 | "captain" in the speech |
| Other: world state, a template's `p`, reports, joined lists | 38 | Silent, or a stock opener ("Word is...") then silent |

(Counted by a regex over the variable names; a line can be in several rows.)

**Spoken and shown text can differ**, and native already allows it: a clip is found by id, whatever the variables hold. 70 of SandBox's 224 voiced lines contain `{STR_SALUTATION}` or similar, with one clip each (the take can't say every value; what they do say wasn't heard). So the table is: a `spoken` column for these 276, a `{=id}` on the shown text at the one place each family is built (`LineQuest`'s `F()` for the 92 quest lines).

**A line we can't voice stays as it is today: text, silence, idle face.** Nothing breaks.

## 4. New voices: the cast

Rules from the user: no cloning or imitating TaleWorlds' actors or any real person, no reference to native's clips, terms must allow game use. Each cast member starts from a written description, and that first generated clip is the only reference for that voice's lines (a synthetic seed, section 6).

**Native's slots give 64 voices (8 accents x 2 genders x 4 personas) with no code, but they don't serve a town:** all townsfolk fall in `softspoken`, and there's no age. So a small `VoiceOverModel` subclass, added by `AddModel` (verified: `GetGameModel` searches newest first, so ours wins) and behind the switch:
- It defers to the base for any path that isn't ours.
- Picks age band from `Hero.Age` or agent age, and the slot within it from a stable seed: hero id, or for townsfolk `agent index + character id`. So **one person keeps one voice through a talk**, unlike native's `GetRandomElement`.

Cast per accent:

| Accent | Male young / adult / elder | Female young / adult / elder | Character (a starting description, to audition) |
|---|---|---|---|
| imperial_low | 1 / 2 / 1 | 1 / 2 / 1 | Plain, street-wise, Mediterranean-tinged English |
| imperial_high | - / 1 / 1 | - / 1 / 1 | Formal, measured |
| vlandian | 1 / 2 / 1 | 1 / 2 / 1 | Romance-tinged, soldierly |
| sturgian | 1 / 2 / 1 | 1 / 2 / 1 | Low, northern, Slavic-tinged |
| battanian | 1 / 2 / 1 | 1 / 2 / 1 | Lilting Celtic-tinged |
| khuzait | 1 / 2 / 1 | 1 / 2 / 1 | Clipped, Central Asian-tinged |
| aserai | 1 / 2 / 1 | 1 / 2 / 1 | Warm, Arabic-tinged |
| nord | 1 / 2 / 1 | 1 / 2 / 1 | Norse-tinged, weathered |
| **Total** | **30** | **30** | **60** |

Plus 12 bandits (2 men for each of looters, forest, mountain, sea, desert, steppe) and 4 children (2 boys, 2 girls, for `ChildTalk`'s 588 words): **76 voices**.

**Tiers, by size.** Quest lines say only their culture's slots; other conversation lines and barks take all adult-world slots.

| Tier | Voices | Clips (about) | Words | Audio | Disk at native's rate | Characters |
|---|---|---|---|---|---|---|
| A: launch, one adult per accent and gender | 16 + 2 children | 10,800 | 108,000 | 14.7 h | 0.85 GB | 577,000 |
| B: young, adult, elder | 48 + 2 children | 32,100 | 322,000 | 44 h | 2.5 GB | 1.72 M |
| C: the table above, with bandits apart | 60 + 4 children | 40,400 | 407,000 | 55 h | 3.2 GB | 2.17 M |

(Native's 2.04 words a second, measured. Not every line suits every slot, a guard is rarely a girl: restricting by role would cut this a lot, not counted here. Banter could go adult-only: B would lose about 78,000 words.)

Cheap extra variety: a pitch and formant shift of one take, 2-3 semitones, makes a passable second voice at no generation cost (`ffmpeg rubberband`), at some loss. Use it for extras who speak one line.

### Re-voicing vanilla as an option (verified counts)

| | Ids | Clips | Audio | Words (distinct text) |
|---|---|---|---|---|
| SandBox: greetings, bandits, notables | 226 | 1,147 | 6,835 s | 2,862 |
| StoryMode: named story characters | 152 | 171 | 1,588 s | 3,641 |
| NavalDLC: story and raiders | 455 | 711 | 6,773 s | 12,084 |
| **All** | **787** (distinct) | **2,029** | **4.2 h** | **18,587** |

Vanilla is mostly silent: the campaign and SandBox code holds 769 NPC lines with literal text, **11,631 words, of which only 5 lines have clips by id in that code** (SandBox's clips are mostly XML-driven greetings); 232 of those lines (4,489 words) have variables. Voicing that as well is the same pipeline and a further 186,000 words at tier A.

**Will new voices sit beside vanilla's actors?** Not cleanly, and this can't be settled until heard. A synthetic voice next to a recorded actor differs in room tone and delivery, even at matched loudness. Matching -14 LUFS and adding a touch of room helps, but doesn't hide it. The worst case is a voice change inside one talk: a lord's voiced greeting (an actor), then our `AskDialogue` answer (synthetic).

**Recommendation: keep each character consistently one or the other, by class:**
- **People with only our lines** (roadside folk, quest givers in their quest talk, companions' banter, household): all new. No conflict.
- **Lords and notables** say both. Re-voice the 226 SandBox ids with the same cast, so sandbox talk is one voice per person: 2,862 words x 16 voices = 45,800 words at tier A, 0.36 GB. Files stay untouched: since ids only add paths, our model prefers ours, behind its own switch (`voice_replace_vanilla`), so the user can A/B by ear.
- **StoryMode and Naval named characters** stay vanilla's actors: they mostly say only story lines, and re-casting a named character for no gain is a loss.
- TaleWorlds' licence on re-voicing its text in a mod wasn't read. We'd use no native audio as input. Check before publishing that part.

## 5. Emergent story: names in lines

Coming lines are templated from world state ("{PRETENDER} claims {TOWN}"). A fixed clip can't hold those.

**The names (verified from ModuleData, War Sails world):** 453 named heroes in `lords.xml` + `naval_lords.xml`; 445 places (57 towns, 76 castles, 308 villages, rest generic); 823 first names on the cultures' lists for generated people (516 male, 307 female); 105 clans + 149 generated clan names; 9 kingdoms; 17 cultures. **About 2,000 names, 12,300 characters.** Open-ended, so never clips: the player's name, a new kingdom's name, anything another mod renames.

**(a) Word around the name.** "The old king's son", "that town", "a lord of the north". Free, no latency, sounds the best of the three. The subtitle keeps the real name, as above. It loses the thrill of hearing your own town's name, and a long story full of "that town" gets vague.

**(b) Stitch pre-made name clips into lines.**
- Size: all 2,000 names x 16 voices = 32,000 clips, about 300 MB (0.6 s each, inferred), 197,000 characters. x 60 voices: 120,000 clips, 1.2 GB. A short list (57 towns, 76 castles, 9 kingdoms, 105 clans = 247 names x 2 intonations x 16 voices) is 7,900 clips, about 76 MB.
- How it sounds: a name said alone has its own pitch and pace, so a join mid-sentence is audible: the announcer-at-a-railway-station effect. It is much better at the **end of a clause** ("...has taken Epicrotea.") where a pause and a pitch fall hide it. So: generate each name in a carrier phrase, in a mid and a final intonation, and cut it out by alignment. Templates may place names only at clause ends. 15 ms crossfades, same voice, same loudness.
- Engine: one sound event per file, so join PCM into one file at line time (fast, milliseconds; inferred), and merge the cue lists by offset into a small XML. Native adds `.ogg` to the path; our model can return `.wav`. Whether the engine's external-file call takes `.wav` is untested (FMOD normally does), and decoding Vorbis in managed code needs a small library unless names are stored as PCM.

**(c) A local model at run time.** Text is any text. The costs, on this machine (i9-13900HX, 32 threads, 32 GB, RTX 4070 Laptop 8 GB):
- **GPU: no.** The world already runs near the 8 GB limit (`flora-side-masks` in project memory). Kokoro needs about 2-3 GB of video memory (blog figures), VoxCPM2 about 8 GB. Any of that, while the game plays, evicts world textures or fails. VoxCPM2 is an offline tool only.
- **CPU: yes, for a light model.** Kokoro ONNX int8 (`model_quantized.onnx`, 92.4 MB) about 5-10x real time on 8 cores in the benchmarks found, which conflict widely (peak RAM from 0.6 to 2.5 GB). Piper medium (62 MB) is many times faster (32x in one test, far more in another) and plainer by repute; its newer code is GPL as I recall, and each voice has its own dataset's licence, so check both before choosing it. So on 4 cores (inferred): a 6 s line in about 1-2 s with Kokoro, under 0.5 s with Piper. First load about 2-3 s. **Measure before believing it.**
- **Off the main thread: yes, must be.** A sidecar process (below-normal priority, 2-4 cores) fed by a pipe, writing a `.wav` and `.xml` the game polls for: no Python or GPU in the game's process, and it survives a crash. Only the two final calls (`CreateEventFromExternalFile`, `StartRhubarbRecord`) need the main thread, and our model's return is the same as for a shipped clip. Talks hold campaign time, so the load comes when the simulation is quiet. Never during a battle.
- **Lip sync on a fresh clip.** Rhubarb with `-d` (the script) on all cores, about 1-3 s for 6 s of speech is my guess, not measured; it is multithreaded by design, `--threads` can cap it. That adds as much again as the synthesis. Better: Kokoro's phonemiser gives word and phoneme timings (from memory of the library, unverified), which map straight to shapes A-H, X with no Rhubarb at all and no added latency, at some accuracy cost.
- **Latency.** `ProcessSentence` plays at once, and a fresh line is not ready then. Either the subtitle shows and the voice starts 1-3 s late with lips from then on, which is playable; or pre-render when the story event fires, cached by text + voice, so the common case has no wait. Keep a time-out of about 3 s: past that the line stays silent.
- **The catch: voice mismatch.** VoxCPM2 and Kokoro sound different. A speaker with pre-made lines can't then speak fresh ones in Kokoro's voice. So run-time lines go to **speakers who only say them**: criers, heralds, messengers, rumour-mongers, a pretender's envoy. Or the whole cast is Kokoro, which section 6 rejects on range.

**Recommended mix:**
1. **Writing rule, default (a):** world-event lines are written to speak without names, subtitles carry them. Everyone can say these, every voice; almost all of the story load at no run-time cost.
2. **(b) for the short list, later:** towns, castles, kingdoms, clans, clause-end only, spoken by heralds and lords, 76 MB at tier A. Add heroes when the story needs them, only after the user has heard one join and accepts it.
3. **(c) as an opt-in experiment, last:** a Kokoro or Piper sidecar on CPU for crier and herald roles only, off by default, with its cache. It's the only way to the player's own name or a new kingdom's, and the only one with real risk (a second process, RAM, latency).

Build 1 first; each later step is additive and behind a switch.

## 6. The options (researched 2026-11-01; **nothing downloaded**)

Hugging Face sizes are from its API. Benchmarks are the makers' unless said. Not one of these has been heard on our text: the first step is a 20-line audition.

| Option | Files | Licence | Range and accents | Fit |
|---|---|---|---|---|
| **VoxCPM2** (recommended) | `huggingface.co/openbmb/VoxCPM2`: `model.safetensors` 4,580,080,592 bytes, `audiovae.pth` 376,951,122, tokenizer: **4.96 GB**. `pip install voxcpm` | **Apache-2.0**, weights and code; the page forbids impersonation and fraud | Voice design from a written description, no reference: gender, age, tone, emotion, pace. **48 kHz, native's rate.** English WER 0.42% (makers'); description scores high in English. **No English accent claims**: audition needed. Results vary by run, so seed + reuse (below) | About 8 GB of video memory on our 8,188 MiB: tight, game off. RTF 0.30 on a 4090; our 4070 Laptop maybe 0.6-1.0 (inferred). Q8 GGUF path and a community FP8 build exist if it overflows. **Python 3.10-3.12; we have 3.13.** Windows not mentioned |
| Kokoro-82M | `huggingface.co/hexgrad/Kokoro-82M`: `kokoro-v1_0.pth` 327,212,226 bytes, 54 voices at about 523 kB each. `pip install kokoro`, needs espeak-ng | **Apache-2.0**; trained on permissive data per its card | 28 English presets, American and British only; only 2 graded A or A-, most C and D. Voices can be blended. No accents, flat emotion. 24 kHz (resample) | Runs on CPU. Fine for runtime (section 5c) or a stopgap. **Too narrow for a cast of 60** |
| Chatterbox Turbo | `huggingface.co/ResembleAI/chatterbox-turbo`: `t3_turbo_v1.safetensors` 1,915,480,052, `s3gen_meanflow.safetensors` 1,064,875,036, `ve.safetensors` 5,695,784: about 4 GB. `pip install chatterbox-tts` | **MIT**, watermarks every output (Perth) | Good expressiveness (`exaggeration`), but **needs a reference clip per voice**: only synthetic seeds under our rule | A strong second place: pair with VoxCPM2 seeds if VoxCPM2's own takes are flat |
| Maya1 | `huggingface.co/maya-research/maya1`: 2 safetensors, 6.6 GB; needs SNAC | **Apache-2.0** | Description prompts, 20 emotion tags, 24 kHz | Asks for 16 GB; one review saw just over 8 GB, mixed impression. **Too large here** |
| Orpheus 3B | `canopylabs/orpheus-3b-0.1-ft`: 15.1 GB, gated | Listed Apache-2.0, Llama base disputed | 8 voices | No: size, licence doubt, few voices |
| Excluded by licence | Voxtral TTS, Breeze TTS 2 (verified non-commercial); XTTS v2, F5-TTS weights (from memory, not rechecked) | Non-commercial | | No |
| **ElevenLabs** (paid; the fallback if local fails the ear) | API, no local files | Paid plans may use output commercially and keep it; free plans non-commercial. Its policy bars imitating a person without consent. It may use your content to train unless you opt out. OEM terms cover bundling the service itself, not read in full | Voice Design from a text prompt; widest accents and emotion by repute, not heard | **$0.08 per 1,000 characters** (v3, Multilingual v2), $0.04 (Flash). Tier A about $46, B $138, C $174 by API; or Creator $22/month for 275k, Pro $99 for 1.238M. Only our text is uploaded |
| Azure Speech (paid) | API | Paid; its code of conduct requires disclosing synthetic voices and bars impersonation. Games aren't named | 400+ voices; English in 14 locales, but most depth is en-US, en-GB, en-AU, en-IN; some styles | **About $15-16 per 1M characters** (neural), $22 (HD): tier A about $9-13, C $33-48. Sounds like a narrator (by repute), less like a medieval peasant |
| OpenAI TTS (paid) | API | Must tell listeners the voice is AI | 13 voices | Too few |

**Lip sync: Rhubarb Lip Sync 1.14.0.** `Rhubarb-Lip-Sync-1.14.0-Windows.zip`, 87,374,842 bytes, https://github.com/DanielSWolf/rhubarb-lip-sync/releases/download/v1.14.0/Rhubarb-Lip-Sync-1.14.0-Windows.zip . **MIT**, with BSD, Boost, MIT and similar for its parts. Reads WAV or Ogg, writes the XML native reads with `-f xml`; `-d` gives it the script. PocketSphinx is English-only, which is our only voice language. Used offline, not shipped, so only its output goes in the mod. (`Modules/AIInfluence` bundles one; not used, by instruction.)

**Recommendation: VoxCPM2 + Rhubarb.** The only permissive, local one that designs new voices from a description, so the "no real person" rule is met by construction; 48 kHz matches native; one fixed cost (electricity) however many voices the user wants; no upload and no plan to keep paying when lines change. Its risks are real: unheard, video memory tight, Windows and accent range unproven. So the audition comes first, and **ElevenLabs Voice Design is the fallback** if it fails the ear: tier A costs about $46.

**Downloads to approve** (user's yes, via the coordinator):
1. `Rhubarb-Lip-Sync-1.14.0-Windows.zip`, 87 MB.
2. VoxCPM2 weights, 4.96 GB (`model.safetensors`, `audiovae.pth`, tokenizer files), https://huggingface.co/openbmb/VoxCPM2 .
3. Python 3.12 for Windows (about 25 MB; or `uv`) and in a venv outside the repo: `voxcpm` and PyTorch with CUDA (about 3 GB, inferred).

Total about 8-9 GB + generated clips. **C: has 47 GB free and builds want about 30 GB (memory: disk-space)**, so tiers A-B fit but the venv and models should live outside any worktree, and keep to one voice pass at a time. Kokoro and a run-time sidecar are not in this request.

**A note to whoever publishes:** Azure and OpenAI require disclosure, ElevenLabs where it would otherwise mislead, and the Nexus tag "AI-Generated" exists and voice is a sore point there. Say plainly in the mod's description that voices are synthetic, and that no one was imitated.

## 7. The pipeline (as planned; as built see section 10: `tools/voice/voice_pack.py`)

1. **Lines:** `extract_lines.py` makes `lines.tsv`. A hand-kept `spoken.tsv` holds rewordings for the variable lines. Input to everything is speaker class + spoken text + clip key.
2. **Voices:** `cast.json`: slot name, written description, seed. One seed clip per slot (a neutral 10-word line), generate 3 and let the user pick; that seed is the reference from then on, because a description alone gives a different voice each run (the page says results vary; reuse by reference is my inference from its cloning mode).
3. **Generate:** one process, resumable by hash (text + slot) so a text edit re-renders only that line, as the world build's `build_cache` does. Stops for the lid and for game tests (memory: lid-standby). WAV in a working folder outside the repo.
4. **Check:** drop clips over a sane words-per-second range or clipped; optional speech-to-text round trip (one more download; not requested). Anything flagged re-rolls once, then goes to a list for the ear.
5. **Loudness to native:** `ffmpeg -i in.wav -af "highpass=f=70,loudnorm=I=-14:TP=-1:LRA=7:print_format=summary" -ar 48000 -ac 1 out.wav`, in two passes for accuracy. Native's sample: -14 LUFS, peak about -0.6, LRA 6.5.
6. **Encode:** `ffmpeg -i out.wav -c:a libvorbis -q:a 8 x.ogg` (this machine's ffmpeg has `libvorbis`, `loudnorm` and `rubberband`, verified). Vorbis 48 kHz mono, aiming for native's mean of about 129 kbps; q8 is a starting guess, check with `ffprobe` on the pilot. A silence pad of about 0.1 s each end (native's X cues suggest a pad; length to compare).
7. **Rhubarb:** `rhubarb -f xml -d line.txt -o x.xml x.ogg`; rewrite to native's form (`<soundFile />` empty, CRLF). Native's times have two decimals, so does Rhubarb's.
8. **XML:** `cwe_voiced_lines_en.xml`: one `<VoiceOver id="cwe_v_xxxxxxxx">` per text, one `<Voice path="VoicedLines/EN/$PLATFORM/<slot>_<id>"/>` per slot. Names follow native's scheme so `DefaultVoiceOverModel` works even with our model off.
9. **In the game:** clips in `Modules/<mod>/ModuleData/Voice/`, registered at run time from `OpenWorldConversations.AfterStart` by the route `VoiceProbe` proves (`AddLocalizationXml`, then reload), behind `voice_lines`, default on when the pack exists. Run-time registration, not start-up, makes it switchable and keeps a game without the pack silent and clean.
10. **Hooks** (all small, all behind the switch): the postfix (3a); the model (4); `BarkVoice`, the three engine calls for barks, stopped on the next line or the agent's removal; a guard for removed speakers, if the test says so.

**Batch time, tier A (10,800 clips, 14.7 h of audio), inferred until the pilot measures:**
- VoxCPM2 at RTF 0.6-1.0 on the GPU: **9-15 h**, game off. Tier B 26-44 h, C 33-55 h: nights, not a sitting; and at this rate a line change costs seconds.
- Rhubarb: 3-9 h more on CPU (a guess of 1-3 s a clip), can run alongside.
- ffmpeg: under 1 h.
- Disk: 0.85 GB in the mod (native's whole SandBox pack is 110 MB), 2.5x that in working WAV.
- Short test runs (memory: `short-test-runs`) and generation can't share the GPU: run generation overnight.

## 8. The plumbing proof, with no new assets

`play:voicetest` (`Gameplay/Tests/AutoTestVoice.cs`, helper `Gameplay/Conversation/VoiceProbe.cs`) with switch `voice_test_mapping` (0 in the shipping profile; the test word turns it on for its run). With the switch on in a normal game, the arm-wrestler's "What's the wager?" plays native clips too, so it can be heard in play.

- **Mapping:** `ModuleData/VoiceTest/ModuleData/Languages/` (`language_data.xml`, `VoicedLines/voice_test_en.xml`), which native's start-up scan doesn't reach. It maps our id `cwe_arm_stake` to 16 native clips (one per accent and gender) by paths that climb out to `SandBox` and `NavalDLC`. **Nothing copied, nothing renamed.** The words won't match; that is only a test.
- **Route:** `LocalizedTextManager.AddLocalizationXml`, `MBTextManager.TryChangeVoiceLanguage("English")`: native's own reload; the log says native's lines came back.
- **Test:** a townsman, then a townswoman, say the line by id, then through a `{=!}{VAR}` shell. It checks the path native finds and logs it (native's `[VOICEOVER]` goes to the rgl log), clip and XML on disk, the `CampaignMissionComponent` sound playing, let go at the end. Screenshots during and after a clip. Then a partner removed in mid-clip.
- **Fixed by reading (11-12):** the mapping's paths climbed four folders from `ModuleData/VoiceTest/ModuleData/Languages`, which lands in our own module; five reach `Modules/`.
- **Unknown it may expose:** mid-path `..` in the path to the engine's file calls. If `IsPlaying` is false while disk checks pass, that is why, and not a failure of the voice route: then re-point the mapping's module root.

**Perf request.** Run: `livingnew town_EN1 1 play:voicetest` on a copy built from this branch (no assets, 2-3 minutes). Report:
1. The `PASS/FAIL` lines and the two `Record` path lines.
2. From the rgl log: `grep -E "VOICEOVER|Conversation sound playing|Voice object for text id" rgl_log_*.txt`.
3. Screenshots `voicetest_{male,female}_{during1,during2,after}.png` in the world's `screens` folder: is the mouth moving during a clip (the two differ, against `after`)? That is the one check only an eye can do. Ears aren't possible in an unattended run: `IsPlaying` true is the sound's proof until the user hears it.
4. Whether the mid-clip removal threw (the log's `conversations:` lines, or a crash; close the game on a dialog as usual).

## 9. Order of work

1. Perf runs `play:voicetest`. If it fails, fix that first.
2. User approves the downloads. Audition: 20 lines, 6 voices, VoxCPM2 only; the user listens beside native's clips, in the game by the real path. Keep or change the model here.
3. Tier A for one culture, one place the user walks (Sargot's region): hear it in a playtest, judge the join with vanilla's lords.
4. Rest of tier A, then B as the user wishes. Then section 5's writing rule for the story, and (b) if wanted.

## 10. The Sargot slice, as built (11-12, branch claude/voice-ingame-b5cab6)

**What the user hears** (`voice_lines=1`; restart after changing): 33 lines in Sargot (`tools/voice/sargot_lines.tsv`), in 7 voices
(`tools/voice/sargot_cast.json`):
- The questions talk anyone gives after "I have some questions...": its openings, "What else?", "Anything else?", "Fare you well.", the
  three no-news answers, Sargot's lore ("Vlandians came over the sea... Sargot has stood behind its walls..."), and two clear-weather
  answers. Spoken by townsfolk, merchants, the tavern keeper and guards.
- Door guards at the hall and prison: "Yes? What do you want?", their refusals, the bribe lines.
- Tavern patrons: their greetings, gossip with no news, the thanks for a drink.

Lines with variables (news, prices, the way) stay silent: section 3b's work.

**The voices.** These are the voices and who gets them:
- `guard1`: the guard role.
- `keeper1`: the tavern keeper.
- `merchant1`: shops, stalls and merchant notables.
- `towns1` and `towns2`: a man and a woman under 50.
- `townsold1` and `townsold2`: a man and a woman aged 50 or over.

Each voice's seed is designed from its description. Its lines are then generated with the seed as VoxCPM2's `reference_wav_path` plus
`prompt_wav_path`/`prompt_text` ("ref_continuation"; the audition's script never passed a reference because `generate` shows only
`*args, **kwargs`). One take per seed for now: the description's "make 3 and let the user pick" is still open.

**The pipeline** is `tools/voice/voice_pack.py`, in three modes:
- `gen` (cwe_voice venv, GPU, queue slot): resumable by a hash of the text, the spoken words, the voice's description and its seed. A clip
  with fewer than 0.9 or more than 4.2 words a second, or one that clips, is re-rolled twice, then flagged.
- `finish` (CPU): silence trimmed to a 0.1 s pad, gain to -14 LUFS, then a peak limiter at -1.6 dBFS, then Vorbis q6 48 kHz mono. This
  is not loudnorm's own second pass: on a 2 s line that pass dropped to its dynamic mode and left -21 LUFS, and a peaky short line can
  still end a little under -14. Then Rhubarb `-f xml -d <spoken words>` on the .ogg itself, rewritten to native's form. Then the
  pack's `language_data.xml` and `VoicedLines/cwe_voiced_lines_en.xml`.
- `keys`: prints each line's key.

The pack lives in `ModuleData/Voice/ModuleData/Languages/`, which native's start-up scan never reaches.

**In the game:**
- `VoiceLines.Register` (each world's `OpenWorldConversations.AfterStart`) reads the pack with native's own `AddLocalizationXml` and a
  voice-language reload.
- `CweVoiceOverModel` is added at game start over NavalDLC's model. It asks `VoiceLines.PathFor`:
  - a line native has a voice for goes to native;
  - ours is found by the key of `CurrentSentenceText`;
  - its voice is chosen by role, gender and age, with a stable seed per person, and remembered;
  - a voice with no take of the line stays silent rather than switch voices mid-talk;
  - lords and wanderers are left to native.
- It prints native's `[VOICEOVER]Sound path found:` line plus ` (cwe voice <name>)`, and `voice lines: ...` in cwe_log.
- `voice_removed_guard=1`: `OpenWorldConversations.OnAgentRemoved` stops a partner's clip and lets its lip sync go before
  `EndConversation`.

**Test word:** `livingnew town_V1 1 people:voices set:voice_lines=1 set:voice_removed_guard=1`. It talks to the following and checks
each of our lines (clip on disk, native's player playing it, one voice per person):
- a townsman, a townswoman, a merchant and a guard in the street;
- the keeper and a patron in the tavern.

It saves `voices_<who>_{during1,during2,after}.png` in the world's screens folder, then removes a speaker mid-clip.

**Results (11-12, Mini, cwe_naval_g2):**

| Run | What it showed |
|---|---|
| `play:voicetest`, 18:31 (20261112_183118) | **ALL PASS.** Native's own `[VOICEOVER]` and "Conversation sound playing" lines carry the mid-path `..` paths. `IsPlaying` true. A `{=!}{VAR}` shell finds its text's voice. A partner removed mid-clip: no exception, talk over, no sound left. Native lets the clip go in `EndConversation`, which `OnAgentRemoved` calls while the agent is still whole, so `voice_removed_guard` isn't needed on that path. Shots useless: a horse's head over the mouth. (The 18:18 run crashed in the load at Native+0x717874 with C: at 5.8 GB and the machine at its commit limit; void.) |
| GPU slot, 18:31-18:44 | 7 seeds, then 156 clips in 681 s (about 1.5 s of compute per second of audio), 0 flagged, peak VRAM 5.9 GB. Then loudness, Vorbis and Rhubarb in 60 s. 5.2 MB. Pace 1.8-3.0 words a second per voice (native 2.04). Loudness median **-15.4 LUFS** (-17.8 to -14.1), true peak at most -1.2. |
| `people:voices`, 18:45 | 38 of our clips played. One voice per person; the guard released a clip mid-line. The test's own checks were half-blind (they read `SpeakerAgent` after a tick): fixed. |
| `people:voices realpace`, 19:15 (20261112_192225) | **19 lines voiced, 0 silent.** Every clip and lip-sync file on disk, played by native's player and let go. Six people, six voices kept: a townswoman of 57 `townsold2`, a townsman of 55 `townsold1`, Galric the Brewer `merchant1`, the prison guard `guard1`, the tavern keeper `keeper1`, a caravan guard drinking in the tavern `towns1`. **Mouths move:** the close-up shots of the merchant, the elder and the guard show the lips apart during the clip and closed after. Test-pick misses only, fixed since: a gang leader's bodyguard as "townsman", a beggar for the removal step. |

Open:
- The tavern's close-ups are black: the face camera doesn't render inside the interior pocket. Its lines played and passed.
- The townswoman's face was backlit.
- Loudness sits about 1.5 dB under native. To fix: a softer limiter, or a compressor before it, then re-run `finish` (CPU only).
- One seed take per voice; "3 and let the user pick" not done.
- A minor culture's speaker (no accent of its own) now takes the town's voices, as native takes any accent.

Not yet heard by a person.

Sources: [VoxCPM2 card](https://huggingface.co/openbmb/VoxCPM2), [VoxCPM repo](https://github.com/OpenBMB/VoxCPM), [Kokoro card](https://huggingface.co/hexgrad/Kokoro-82M), [Kokoro voices](https://huggingface.co/hexgrad/Kokoro-82M/blob/main/VOICES.md), [Chatterbox](https://huggingface.co/ResembleAI/chatterbox), [Maya1](https://huggingface.co/maya-research/maya1), [Rhubarb](https://github.com/DanielSWolf/rhubarb-lip-sync), [ElevenLabs API pricing](https://elevenlabs.io/pricing/api), [ElevenLabs terms](https://elevenlabs.io/terms-of-use), [ElevenLabs use policy](https://elevenlabs.io/use-policy), [Microsoft AI code of conduct](https://learn.microsoft.com/en-us/legal/ai-code-of-conduct), [Azure voices](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/language-support?tabs=tts), [Azure pricing](https://azure.microsoft.com/pricing/details/cognitive-services/speech-services), [OpenAI TTS](https://developers.openai.com/api/docs/guides/text-to-speech), [Nexus Mods on AI content](https://www.nexusmods.com/rust/news/14850), [TTS speed benchmark](https://5uck1ess.github.io/tts-bench/mac-default/speed.html), [Voxtral licence](https://arxiv.org/html/2603.25551v2), [Maya1 review](https://sonusahani.com/blogs/maya1).
