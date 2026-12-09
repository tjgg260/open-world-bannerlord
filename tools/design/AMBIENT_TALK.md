# Ambient talk (R-94): people talking out loud as you walk

The user, 2026-11-14: "I want there to be much more ambience / So NPCs actually talking out loud while you walk around, a bit
like Kcd2". Request R-94 in `REQUESTS.md`. Owner: the ambient-talk lane. Switch `ambient_talk` (0).

What KCD2 does, and what we take from it: people in a street talk *to each other*, not to you. You walk past two of them and catch
three or four lines about the price of bread or last week's hanging; a guard grumbles as you pass; a hawker shouts his wares; a
drunk sings. Most of it is about the world, and the world changes what they say. Nobody says the same thing twice in an
afternoon. That last rule matters more than the line count.

Rules that bind this design: no LLM (R-26: every line written ahead and voiced offline); voices from the existing synthetic cast
(R-34, `VOICE_LIPSYNC.md`); generation on the GPU only in a queue slot; everything behind switches, default 0.

Verified means read in the decompiled 1.5.7 game or our code on 2026-11-14. Inferred is marked. Nothing here has been heard yet.

## 1. What the voice lane already gives us (verified)

- **A cast and a pipeline.** Sargot's 7 voices (`tools/voice/sargot_cast.json`: guard1, keeper1, merchant1, towns1, towns2,
  townsold1, townsold2), each designed from a written description with one seed clip as its reference. `tools/voice/voice_pack.py`
  makes Vorbis 48 kHz mono clips at -14 LUFS with Rhubarb lip sync in native's XML form, resumable by a hash of text + voice.
  About 4.4 s of GPU per clip, 33 KB per clip, peak 5.9 GB of video memory.
- **One voice per person.** `VoiceLines.ChooseVoice` picks a voice by accent, gender, role and age band from a stable seed and
  remembers it. Ambient talk uses the same choice, so the townsman you overhear has the same voice when you then talk to him.
- **The key.** A line's clip is found by `cwe_v_<sha1 8>` of its words (`VoiceLines.Key`, `voice_pack.voice_key`). Ambient lines use
  the same key and the same clip names, so they live in the same pack.
- **What is missing: a voice outside a conversation.** Native plays a talk's clip in
  `CampaignMissionComponent.PlayConversationSoundEvent`: `SoundEvent.CreateEventFromExternalFile("event:/Extra/voiceover", path,
  scene, is3d: false, ...)`, `SetPosition`, `Play`, then `speaker.AgentVisuals.StartRhubarbRecord(<path>.xml, soundId)`. Barks
  today are a chat-log line plus a grunt (`TownLife.Say`: `MakeVoice(Yell)`). So ambient talk needs its own small player: the
  same three engine calls, but with `is3d: true` and `SoundEvent.SetEventMinMaxDistance`, on our own sound events, never
  native's `_soundEvent` (which a conversation owns).
- **The unknown.** Whether FMOD's `event:/Extra/voiceover` attenuates with distance when made 3D. Native only ever plays it 2D
  (a talk is face to face). If it does not fade, the fallback is our own distance gate (play only within the hearing radius) and,
  if the user's ear asks, a second programmer event. Only an ear can tell: it is item 1 of the checklist (section 9).

## 2. The kinds of talk

| Kind | Who | Where | Shape |
|---|---|---|---|
| **Overheard conversation** | two townsfolk, a merchant and a customer, two guards, two workers | squares, markets, wells, gates | 3-6 lines, two speakers taking turns |
| **Passing bark** | anyone you walk close past | streets | one line, aimed at or about you |
| **Hawker's call** | a stall keeper, a merchant | the market, by day | one line, called out, repeats with variety |
| **Guard's remark** | a guard on a gate or in the street | gates, the hall's door | one line; your crimes and fame change it |
| **Tavern talk** | patrons, a drunk, the keeper | taverns, closing time outside | conversations and songs, more slurred |
| **Work talk** | workers at a job (`WorkLife`, `WorkSites`) | the site | a grunt-line to a mate |
| **Road talk** | travellers, carters, pilgrims (`RoadsideTalk`) | roads | a greeting as you pass, a line of news |

The crier (`Crier.cs`) and beggars already have their own systems; they can take voiced lines the same way later.

## 3. How a scene is staged

**Picking the pair.** Every second (not every frame), from the people in a 30 m ring round the player:
- adults (`Agent.Age` 16 or more), human, active, not the player's, not in a conversation, not fighting, not on a job a system
  owns (scripted by `ChildPlay`, `ClosingDrunks`, `Executions`...), not a lord or a wanderer (they speak with native's actors);
- two standing within 5 m of each other (the pair that was already there; no one is called across a square), 8-22 m from the
  player, in front of the player rather than behind (a scene you walk into, not one you leave);
- their role (towns, merchant, guard, keeper) and culture decide which sets can play; their voices must have every line of
  the set (section 4: a set with one silent line is not played).

**Staging (as built).** Nobody is moved: only people already standing still are picked, and they turn to each other with
`SetLookAgent` (native's own talk does the same) and are let go with `ResetLookAgent`. Scripting their position was rejected
on reading: native's townsfolk walk by their own navigator, and taking and releasing scripted movement could leave one stuck.
If one walks off (the pair more than 7 m apart), the scene ends before its next line. No talk gestures for now: animations are
parked (`animations-parked`); facing plus lip sync is the slice.

**Playing.** Lines one after another, each a clip at the speaker's head. The next line starts 0.25-0.7 s after the last clip
stops playing (`IsPlaying`, polled every 0.25 s). A subtitle in the chat log ("Townswoman: ...") for each line the player is
within 12 m of (switch `ambient_talk_subtitles`).

**Lip sync and loudness** (the user, 11-14, relayed: "I want the voicelines to be audible and use the rhubarb capabilities"):
- Every ambient clip has its Rhubarb 1.14 lip-sync XML (extended shapes GHX, Rhubarb's default, rewritten to native's form by
  `voice_pack.py finish`, as the shipped Sargot lines). It plays through native's `AgentVisuals.StartRhubarbRecord(xml, soundId)` on
  the speaker, for both people of a conversation and for every bark and call, and is let go when the clip ends.
- **Let go before the sound can go (D162, `lip_sync_guard`, 0).** Native's lip sync looks its sound up by id on every update and
  calls through a null pointer when the sound is gone: run 20261202_113053 crashed at `Native+0x6CF67E` ("Null sound event for lip
  sync") when a 5 s line ended inside a 1.5 s frame, before the quarter-second check let the lips go. So:
  - `voice_pack.py finish` gives every clip 3 s of silence after its words (`TAIL`) and writes the words' length in the table
    (`<Voice path="..." talk="2.41" />`; native ignores the attribute, `merge_packs.py` keeps it, `voice_audit.py` reads pace from it).
  - With the switch on, a line ends at its words' length while its sound still plays; the lips are let go that frame
    (`GuardLips`, every frame) and always before the sound is stopped (`LineDone`, `StopTell`). Any frame up to 3 s long is safe.
  - A clip made before D162 has no tail and no length: its lips go the frame its sound is seen stopped. That narrows the window but
    cannot close it across one long frame, so the packs are finished again with the tail before `ambient_talk` ships.
  - Native's own conversation player plays the same clips and drives their lips itself; the tail only makes their sound outlive
    the words there.
  - Lips never start on a sound that did not start (`Play` false, no id, invalid): the line is said without them and the log says so.
  - Not a missing clip: the crashed line logged "playing, lip sync" 5.6 s before the crash, and `check_voice_pack.py` finds all 1,583
    clips of the Hybrid and Play packs on disk with their lip sync. That script (reads only) checks every take in a pack's table has
    its .ogg and .xml, cues that end inside the clip, a silent tail after `talk`, and the cast table against the clips. Run it on
    every finished pack before it is staged.
- Loudness: the voice lane's re-levelled finish (claude/voice-next: gain to -14 LUFS, a 2:1 compressor on the loud syllables, a
  limiter, the gain corrected from the encoded clip). -14 is native's actors' median (-13.9), so ambient lines sit at the
  level of native's voices. (The relay's note said about -16; the finish it named targets -14, and that is kept.)
- At a distance: in 3D (`ambient_talk_3d` 1), full volume within `ambient_talk_near` (8 m), fading to nothing at
  `ambient_talk_far` (30 m), so a conversation 10-15 m off is still near full. If native's voice event will not carry at that
  distance (it is made for face-to-face talk), the fallback is flat (`ambient_talk_3d` 0): full volume, cut off at the 25 m hearing
  radius. Every line logs the level it was set to; the walk-through run checks that a conversation line began 10-15 m away, and
  the user's ear judges it (section 9).

**Hearing radius.** The scene starts only with the player within 22 m and plays its lines while the player is within 25 m.
A player who walks off past 25 m ends it after the current line: nobody talks to an empty street, and nothing is wasted.

**Ducking, i.e. what stops it at once** (the clip stopped, lip sync let go, the pair released):
- a conversation starts (any, including with one of the pair: they turn to the player as native's talk does);
- combat: the player draws a weapon at someone, anyone within 30 m is hit, the mission's mode leaves the plain stroll, or a
  fight system says `InPlayerFight`;
- a screen opens (inventory, trade) or the game pauses;
- the player enters an interior pocket, or leaves the settlement;
- a speaker is removed, falls, or is scripted by another system.

A bark never starts while a conversation line plays within 15 m: you can follow one voice at a time. A conversation waits while
a bark plays.

## 4. Lines: how many, and how they follow the world

**The tables.** One per culture, `CalradiaWorldEngine/ModuleData/AmbientTalk/<culture id>.tsv` (vlandia, empire, sturgia,
battania, khuzait, aserai, nord; the speaker's place picks it: the settlement's culture, on the road the nearest
settlement's), one row per line:
`set  kind  part  speaker  roles  when  text`. A set is a conversation (parts A, B, A, B...) or a pool of barks. `roles` says who
may speak it (towns, merchant, guard, keeper, any). `when` is a condition over the world's tags (below). Lines are written to
speak without names (the voice lane's writing rule, `VOICE_LIPSYNC.md` 5a): "the town", "the lord", "up north"; the subtitle can
carry a name later.

**Stitched for variety.** A conversation is *opener + body + closer*: a pool of about 10 openers ("Morning." / "You look
tired."), the body of 2-4 lines, a pool of about 8 closers ("Well. Mind how you go."). 12 bodies give over 900 different
conversations from about 80 lines. The parts are separate clips in the same voice, played with a turn's pause, so no audio
joining is needed. A clip is always one whole sentence: nothing is cut mid-clause.

**World tags** (computed every 10 s off the hot path, from native state and our knowledge layer):

| Tag | From |
|---|---|
| `war`, `peace` | the town's realm at war with anyone (`FactionManager`) |
| `siege` | the town besieged, or a siege fact under 3 days old held by the town |
| `battle` | a `Battle` fact held by the town, under 3 days old (`KnowledgeBehavior.HeldBy`: the town talks only of what it has *heard*) |
| `raid` | a `Raid` fact nearby, under 5 days |
| `famine` | the town's food stock under 2 days of need, or falling with under 7 days |
| `unrest`, `riot` | loyalty and security low; R-91's riot state when merged |
| `prosper`, `poor` | prosperity high or low for the town's tier |
| `rain`, `snow`, `clear`, `hot`, `cold` | native weather at the town (`TownLife.Raining`) and the season |
| `morning`, `day`, `evening`, `night` | the hour (`WorkCalendar.Hour`) |
| `market` | a market day (`WorkCalendar`), stalls open |
| `fame0..3` | the player's clan renown tier |
| `crime` | the player's crime rating with the town's realm over 30 |
| `noble` | the player holds a fief or is a ruler |
| `armed`, `mounted` | the player's weapon in hand; on a horse |
| `stranger`, `local` | the player's culture differs from the town's, or matches |

**Families** (by set-id prefix; `tools/voice/check_ambient.py` and the xUnit tests hold every table to them): `open`, `close`,
`small_*` (small talk), `news_*` (the world: names a news or town-state tag), `bark_*`, `guard_*`, `hawk_*`, `tavern_*`,
`road_*`, `work_*`. Place tags: `street`, `tavern`, `road`, `village`, `castle`, `port`. **A place with talk of its own**
(tavern, road, village) takes only bodies and barks written for it (their condition names it), so a street line is never said
in a tavern nor a market call on the road; openers and closers go anywhere.

**Choosing a set.** Of the sets whose roles fit the pair and whose `when` holds, weight 1 for small talk, and for a set whose
condition names true news the news's own weight, by how grave it is: siege, famine, riot 6; battle, raid 5; war, unrest,
festival 4; the player's crime and great fame 3; some fame 2 (`AmbientTalkRules.NewsWeights`). Measured over the seven tables
for two townsfolk in a market (11-14): with that news true, a war is talked of in 46-62 % of conversations, a battle 50-66 %,
a famine 46-65 %, a siege 29-58 %, a raid 25-53 %, unrest 21-44 %, a festival 21-47 %. Sets not played for 60 minutes of play,
lines not heard for 30 (a ring of the last 200 lines heard). With nothing fresh to say, they say nothing: silence beats a repeat.

**The line budget per culture** (one culture's town, the full design; the Sargot slice is section 8):

| Family | Sets or lines | Words | Voices each | Clips |
|---|---|---|---|---|
| Openers and closers | 18 lines | 60 | 4 town voices | 72 |
| Small-talk bodies (market, weather, family, prices) | 12 sets, 36 lines | 450 | 4 | 144 |
| World bodies (war, siege, battle, raid, famine, unrest, prosperity, festival) | 16 sets, 48 lines | 650 | 4 | 192 |
| Barks at the player (fame, crime, armed, mounted, stranger, weather, hour) | 40 lines | 300 | 4 | 160 |
| Guards (remarks, challenges for crime) | 25 lines | 200 | guard voice + 1 | 50 |
| Hawkers | 20 lines | 150 | merchant voice + 1 | 40 |
| Tavern and drunks | 30 lines | 280 | keeper + 3 | 90 |
| Workers and road talk | 40 lines | 300 | 4 (village voices later) | 160 |
| **Total** | **~255 lines** | **~2,400** | | **~910 clips** |

That is about **67 minutes of GPU** (4.4 s a clip) and **30 MB** of disk per culture; all seven cultures about **8 hours of GPU**
in night slots booked with the coordinator, about **210 MB**. Lines with a place or person's name: none (rule above), except the
frames of section 4b.

## 4b. Places and news by name: frames (built 2026-11-14, offline)

The user, 2026-11-14 (relayed, verbatim): **"Ok extend voice to place names and news"**. The relay's brief: lines built live from
recorded parts that always fit what is happening; every settlement name; slots for who, what, where and how long ago from the
knowledge layer; natural joins (matched loudness, short crossfades, the name in the same voice and tone); no people's names
(decision 6) except kingdoms and places.

**A frame** is a line with slots, `They've closed the road to {town}.`, in the `frame_*` family of each culture's table. Its
condition names exactly one fact tag (`fact_war`, `fact_peace`, `fact_siege`, `fact_battle`, `fact_raid`, `fact_taken`,
`fact_death`, `fact_marriage`, `fact_deed`, `fact_famine`), true only while the scene is bound to such a fact. The tag `ours` says the
fact concerns this town's own realm ("we" are at war), `!ours` that it is far-off news.

| Fact | From (the knowledge layer's facts the town holds, under a month old) | Slots it fills |
|---|---|---|
| war, peace | the two realms of a war or peace (clans mapped to their kingdom) | `{kingdom}` (our enemy when ours), `{kingdom2}`, `{when}` |
| siege | the besieged place; the besiegers: a side that is not its owner | `{place}` `{town}` `{castle}` `{kingdom}` `{when}` |
| battle | the nearest settlement; the sides | `{place}` `{kingdom}` `{kingdom2}` `{when}` |
| raid | the village; the raiders' realm if named | `{place}` `{village}` `{kingdom}` `{when}` |
| taken | the place; its owner now; the old owner | `{place}` `{town}` `{castle}` `{kingdom}` `{kingdom2}` `{when}` |
| death, marriage | a lord's or notable's realm (never the person's name) | `{kingdom}` `{when}` |
| deed | the player's own deed and where | `{place}` `{when}` |
| famine | a town within a day's ride with its stores nearly gone (not a log fact: the towns' food, every 10 s) | `{place}` `{town}` |

`{when}` is a time word by the fact's age: today, yesterday, two to five days ago, a week ago, last week, a fortnight ago, a
month ago, a while back. Facts are ranked by weight (siege, taken, famine 6 ... marriage 3), doubled when ours; the first twelve
are offered, newest first among equals. A frame set is said only when some fact fills every slot of every line in both
voices; its news weight is its fact's. Replies in a framed conversation may have no slot ("Gods help them.").

**The joining rule: a slot ends its clause.** After a `}` may come only `. , ! ? ;` or the end. A name is recorded alone, said as
a clause's end ("Sargot."), so it falls in a natural pause with a falling pitch, where the join hides best (`VOICE_LIPSYNC.md` 5b).
`{town} has fallen.` is refused; `They've lost {town}.` is the form. The words before a slot are their own clip ("They've closed
the road to"). The parser, the writers' checker and the xUnit tests all hold every table to this.

**The names** (`ModuleData/AmbientTalk/names.tsv`, made by `tools/voice/ambient_names.py` from the game's own data): 57 towns, 76
castles, 307 villages, 9 kingdoms (said "Vlandia", "the Northern Empire", "the Aserai"...), 11 time words; 460. Bannerlord names
no regions or rivers, so there are none (decision 11). Each culture voices every town, castle and kingdom, the time words, and the
villages within 120 map units of its own settlements, nearest first, so a pack cut short still holds the likeliest names.

**Written:** each culture's table has 56-97 frame lines covering all ten facts (vlandia 58, empire 97, sturgia 56, battania 77,
khuzait 79, aserai 95, nord 82). Sample (Sturgia): "They've lost {place}, {when}." / "Now it flies the banner of {kingdom}." /
"New masters, new tolls. It's always the same."

**Clips and GPU per culture** (`ambient_pack.py count --names ... --culture`; names about 2 s of GPU each, short; frame words at 4.4):

| Culture | Frame words | Names | Extra clips | Extra GPU | Extra disk (inferred) |
|---|---|---|---|---|---|
| vlandia | 61 (251 clips) | 227 (1,589) | 1,840 | about 71 min | about 30 MB |
| empire | 59 (242) | 374 (2,618) | 2,860 | about 105 min | about 45 MB |
| sturgia | 51 (226) | 257 (1,799) | 2,025 | about 77 min | about 32 MB |
| battania | 58 (256) | 264 (1,848) | 2,104 | about 80 min | about 33 MB |
| khuzait | 70 (312) | 234 (1,638) | 1,950 | about 78 min | about 31 MB |
| aserai | 64 (267) | 224 (1,568) | 1,835 | about 72 min | about 29 MB |
| nord | 57 (252) | 207 (1,449) | 1,701 | about 67 min | about 27 MB |

So the names and frames roughly double each culture's voicing: about 2.5 h of GPU a culture all told (two night slots), about
9 h for the seven on top of section 4's 8 h. Memory in the game: the names table about 60 KB; audio unchanged (one clip at a time).

**Lords by name** (the user, 2026-11-14, decision 12: "I think lord names should be used where realistic. Like if it's the lord
of the town you're in then they should know it's their lord that was killed right?"). A death or a marriage frame may hold
`{lord}`. It is filled only when this town would know the lord (`KnownLords.WouldKnow`, tested), else the slot cannot fill, that
frame is not said, and the plain "a lord of {kingdom}" frames are:
- the clan that owns this town (its own lord, their spouse and heirs);
- the ruler of this town's realm;
- any lord whose clan holds a town or castle within a day's ride (100 map units) of this town;
- a lord of a famous clan (tier 5 or more) of this town's own realm.
Tags while bound to a lord's news: `ourlord` (the lord is of this town's owning clan: "our lord", "our jarl", grief and the
succession) and `lady` (a woman: "Lady {lord}"; "Lord {lord}" lines carry `!lady`, and no he/she is written without its tag).

**Which names are recorded, and the campaign changing.** The names table holds every living lord of the start (443). Each
culture records its own culture's lords and those whose clan's first fief lies within 120 map units of its lands, since its towns
could come to know them (a neighbour's fief, a conquest, a marriage into a near clan). A lord the campaign makes later (a child
grown up, a new clan) or one recorded by another culture only has no clip in that voice: the slot cannot fill and the "a lord
of {kingdom}" frame is said. Nobody is ever named wrongly; at worst, unnamed. Two lords with one name share one clip.

| Culture | Own lords | Neighbours' | Clips (x7 voices) | GPU (2 s a name) |
|---|---|---|---|---|
| vlandia | 53 | 50 | 721 | about 24 min |
| empire | 146 | 180 | 2,282 | about 76 min |
| sturgia | 53 | 106 | 1,113 | about 37 min |
| battania | 41 | 120 | 1,127 | about 38 min |
| khuzait | 44 | 69 | 791 | about 26 min |
| aserai | 52 | 33 | 595 | about 20 min |
| nord | 54 | 29 | 581 | about 19 min |
| **all** | | | **7,210** | **about 4 h** |

(The Empire's three realms share one culture, so its towns' neighbours are many.) Against all 453 heroes in every culture
(about 105 min each, 12 h), this is a third. Each culture's table has 22-35 `frame_lord_*` lines.

**How a frame plays (as built):** each part is its own clip in the speaker's voice, with its own Rhubarb lip sync; the next part
starts in the frame after the last one stops (checked every frame while a frame plays, not at the 0.25 s check), so the gap is the
engine's start-up time plus the clips' 0.1 s pads. Each line logs its longest join in ms. Loudness is matched by construction:
every clip goes through the same finish to -14 LUFS. A true crossfade needs the parts' samples joined into one clip at run time
(decision 10). The Sargot slice voices four frames and six names in two voices so the user can hear both ways before that choice:
`C:\Users\tjgg2\Downloads\ambient_joins_2026-11-14\` (made in the slot by `tools/voice/join_audition.py`: back to back with
60 ms, and crossfaded 15 ms).

## 5. Frequency: lively, not spammy

Targets for a busy market by day, one player walking (all tunable, and halved at night, in rain, and in a town under 2,000
prosperity):
- **Conversations:** at most one playing. After one ends, the next may start 25-50 s later. Walking a market you should catch
  one every minute or so.
- **Barks:** at most one at a time; one person barks at you at most once in 10 minutes; at most one bark every 15-30 s overall.
  A bark needs you to come within 5 m (walking) or 8 m (riding), with the speaker facing you (within 110 degrees): people speak
  to who they see.
- **Remarks in passing (D107, `ambient_talk_passing`, 0 until proven):** the player moment is "I walk in at Sargot's gate and a
  woman coming the other way says 'We don't see many of your sort this far west' as she passes, turning her head to me". Before,
  in a settlement only someone standing still could speak at all, and native townsfolk mostly walk, so a street could stay
  silent for minutes (vc13: in two unforced runs from Sargot the first line came at 109 s and 154 s, both outside the town).
  Now a walker who faces you within bark reach may bark, under every bark rule above (gap, once in 10 minutes each, never over a
  conversation). They keep walking, look at you while they say it (`SetLookAgent`, let go at the end), and the voice follows
  their head (one `SetPosition` a frame while it plays). A walker never starts or joins a conversation, and a walking trader
  does not hawk. The log says "in passing at N m/s". Rules: `AmbientTalkRules.PlanBark` (`TalkPerson.Walking`,
  `PassingBarks`); tests `Passing_*`. Test word: `play:things_passing` (two minutes on foot in Sargot's streets, must hear a
  remark in passing), off arm `play:things_passing_off`.
- **Hawkers:** at most one calling; each hawker every 30-60 s while you are within 15 m; never during their own trade screen.
- **No repeats:** sets 60 min, lines 30 min, per session. A person never in two scenes within 3 minutes.
- **Priority** when two could start in the same second: a world set beats small talk; a guard's crime challenge beats a hawker;
  the nearer beats the farther.

One knob for players: `ambient_talk_rate` (percent, 100 default): 50 halves every chance, 200 doubles it, 0 is off.

## 6. Frame and memory cost

**Per frame (as built):** with something playing, one mission-mode check (a conversation stops it in the same frame); every
0.25 s, the playing clip's state (`IsPlaying`) and the duck checks. No allocation, no LINQ, no strings. The lip sync, the
turning and the sound are the engine's.

**Every second:** a scan of the people within 30 m (a list we fill without allocating: the mission's agents filtered by distance
squared). In a 2,000-agent battle the system is off (combat ducks it), so the scan is over a town's 100-250 people: inferred at
under 50 microseconds. **Every 10 s:** the world tags (a few native reads and one pass over the town's held facts).

**Memory:**
- the line table: ~255 lines a culture, about **200 KB** for all seven in managed memory, read once;
- audio: only the playing clips are opened (FMOD reads the file when the event is made); at most two at once, 48 kHz mono, a
  4 s clip decoded is about 0.4 MB, so **under 2 MB** at any time (inferred: whether FMOD streams or decodes whole was not read);
- disk: 30 MB a culture (above).

A frame pair (ride R1 through Sargot's market, per 360 m window, p95/p99/worst, `ambient_talk` 0 vs 1, same DLL and world) is
required before merge (CLAUDE.md section 4).

## 7. Decisions (my recommendation first, with costs)

**Decided 2026-11-14 by the user (through the relay), verbatim: "Recommended for all - I want it ti be realistic and similar to
KCD2".** So all nine are (a) as recommended below. The relay's statement of the bar: period-plausible talk (work, prices,
weather, lords, rumours, worries), people who sound as if they belong to the place, nothing modern or jokey, no repeats. And,
the same day: "I want us to build everything we can that doesn't need a test in game": all seven cultures' line sets and the
rules with their tests are written now; voicing runs in night queue slots, one culture per slot.

1. **Subtitles for overheard lines.** (a) **Recommended:** on, in the chat log, only within 12 m, under their own switch: you
   catch the words even over a crowd, as in KCD2. (b) Off: cleaner screen, but our synthetic voices are easier to follow with
   text. Cost: none.
2. **Only voiced lines play.** (a) **Recommended:** a line with no clip for that voice is never shown or played: an unvoiced
   ambient line is just chat spam. (b) Text-only lines for cultures not voiced yet. Cost of (a): a culture with no voices is
   quiet until its pack is made.
3. **The cast.** (a) **Recommended:** reuse each culture's 7 conversation voices, so a person sounds the same overheard and
   spoken to, and add 3 more townsfolk voices a culture later for crowd variety (7 voices in a crowd of 150 will repeat).
   Cost per extra voice: one seed and about 230 clips, about 17 min of GPU. (b) A separate ambient cast: more variety at once,
   but the overheard man changes voice when you talk to him.
4. **3D sound.** (a) **Recommended:** `is3d: true` with min 4 m, max 25 m on native's voice event; if it does not fade with
   distance (the user's ear tells), (b) our own distance gate at full volume within 15 m. Cost: (b) sounds abrupt at the edge.
5. **Gestures.** (a) **Recommended:** facing plus lip sync only now; talk gestures when animations unpark. (b) Unpark a few
   native conversation idles for ambient pairs now: about a day's work and a run, with the clip traps of `anim-clip-traps`.
6. **Names in lines.** (a) **Recommended:** none spoken now (the voice lane's writing rule); "the lord", "up north". (b) Stitched
   name clips at clause ends (`VOICE_LIPSYNC.md` 5b), later, after the user hears one join.
7. **Hostile lines.** (a) **Recommended:** people may insult a criminal player and mock a poor one, and guards challenge in words;
   no gameplay change. (b) Polite only. Cost: none.
8. **Frequency.** (a) **Recommended:** the targets of section 5, with `ambient_talk_rate` for players. (b) Busier (a
   conversation every 30 s): livelier, more repeats sooner, more GPU per culture to keep it fresh.
9. **The order after Vlandia:** by where the user plays next (the voice lane's decision 3, shared).

Decisions from section 4b (asked 2026-11-14). **10 and 11: option (a) applied overnight under the user's 11-14 instruction**
("I'm going to sleep, so I want you to keep building everything and don't wait for me to make decisions, just do what you
recommend / If things are weird when I play I'll say", relayed). For 10 the NVorbis download still waits for the user; the A/B
listening files are made in the Sargot slice's voice slot. Listed for the morning.

10. **How a frame's parts are joined.** (a) **Recommended now:** back to back, as built: no new code paths in the engine, no
    download, no extra memory; the seam is a short pause at a clause's end, where speech pauses anyway. (b) A live crossfade: the
    parts' samples decoded and joined into one clip on a worker thread, written to a cache, played as one sound with one merged lip
    sync. It needs a Vorbis decoder in the mod: NVorbis (MIT, one small DLL, a download to approve), or the parts kept as PCM WAV
    instead (about 80 MB a culture, 560 MB for all, against about 30 MB). Whether the engine's external-file sound takes a .wav is
    untested. Choose after hearing the joins audition (a vs b files).
11. **Regions and rivers.** Bannerlord's data names none. (a) **Recommended:** none for now; places and kingdoms carry the news.
    (b) We name them (the world builder knows its rivers; a writer names them per culture): a lore decision, and about 30 more names
    a culture.
12. **Lords' names in news. Decided 2026-11-14 by the user (relayed, verbatim): "I think lord names should be used where
    realistic. Like if it's the lord of the town you're in then they should know it's their lord that was killed right?"** So
    names where people would really know them (section 4b, "Lords by name"); everyone else stays "a lord of {kingdom}". This
    amends decision 6 for lords only.

## 8. The first slice: Sargot

- **Lines** (`ambient_talk.tsv`, Vlandian town voices): one **market conversation set** (6 bodies, 10 openers, 8 closers; three
  of the bodies follow the world: war, a battle heard of, a dear harvest), and **passing barks** (about 24: plain, at an armed
  or mounted player, at a famous one, at a criminal, in rain, at night). About 70 lines, about 230 clips in the 7 Sargot voices:
  about **17 minutes of GPU** in one queue slot, about 8 MB.
- **Code:** `AmbientTalkRules.cs` (no game types: the table's parser, conditions, set and line choice, cooldowns, no-repeats,
  distance and priority, ducking) with xUnit tests; `AmbientTalk.cs` (the mission logic: people, tags, staging, the 3D player);
  `VoiceLines.AmbientClip` (the voice choice shared with conversations).
- **Pack:** made by `tools/voice/ambient_pack.py`, which joins `sargot_lines.tsv` and the ambient lines into one table for
  `voice_pack.py` (the 156 Sargot clips are reused by hash, not regenerated), into a test pack outside Mini
  (`Modules/CalradiaWorldEngineVoicePackR94`, named to the run by `voice_pack.txt`).
- **Proof:** an unforced run in Sargot (`-Naval -Module CalradiaWorldEngineMiniHy`): the player walks a route through the market
  at a walk with `ambient_talk=1`; nothing is told to speak. The test records what started on its own: each scene's pair, lines,
  voices, distances and gaps; each bark; that no line repeats; that every clip is on disk and its sound plays and is let go; that
  a conversation started mid-scene stops it. Then the frame pair.

## 9. Checklist for the user's ears (after the run)

1. Stand 10-15 m from two people talking in Sargot's market (set as shipped for the test: clips at -14 LUFS, 3D full volume to
   8 m, silent at 30 m). Is every word clear over the crowd and the music? Walk away: does it fade, or cut off? If it is too
   quiet at that distance, the fallback is `ambient_talk_3d=0` (full volume to 25 m): say which you prefer.
2. Do the two voices sound like two different people, and does each mouth move with its own line (Rhubarb lip sync, both
   speakers, and on a bark too)?
3. Is it lively enough, or too much, in a few minutes of walking about? (Decision 8.)
4. Does anyone say the same line twice in ten minutes?
5. Start talking to someone while a pair is mid-sentence: does it stop at once?
6. Ride in armed and at night: do the barks change?

## 10. Status

- 2026-11-14 21:00: design (this file), sent to the relay.
- 2026-11-14 21:40: Sargot slice built on `claude/r-94-ambient-talk` (e4e5c5f5), **not compiled or run yet**:
  - switches, all off: `ambient_talk` 0, `ambient_talk_rate` 100, `ambient_talk_subtitles` 0, `ambient_talk_3d` 0. Decisions 1
    and 4 recommend subtitles and 3D on; they stay 0 until the run and the user's ear;
  - lines: 67 in `ModuleData/ambient_talk.tsv`, 243 clips in the 7 Sargot voices (`tools/voice/ambient_pack.py count`), about 18 min
    of GPU;
  - tests: `AmbientTalkRulesTests` (15 tests: the shipped table, the key against `voice_pack.py`, conditions, pairs and
    distance, unvoiced sets, gaps, no repeats over an hour's walk, person cooldowns, news weighting, barks, hawkers, rate 0,
    ducking);
  - test word `people:ambient`: an unforced walk.
  - One queue slot holds the offline tests, the scratch compile and the voices; it queues the proof run when the pack is made.
- 2026-11-14 22:30: **all seven cultures' tables written** (the user: "I want us to build everything we can that doesn't need a
  test in game"), 272-310 lines each, about 2,000 lines in all, each family's budget met, clean by `check_ambient.py` and the
  xUnit tests. Vlandia's keeps the 67 slice lines word for word (its clips are being made). Written by one writer per culture
  against one brief (the realism bar, the format, the families), then read through: the tone is plain and period, the
  concerns each culture's own (rye and thaw in Sturgia, dates and water rights among the Aserai, cattle and feuds in Battania,
  the purple and watered wine in the Empire, herds and the khan's census among the Khuzaits, the sailing season among the
  Nords). The code reads every table, picks by culture and place, and takes tavern and road talk (not run yet). Voicing: one
  culture per night slot, about 70 min of GPU each, after the cast for that culture is designed (VOICE_LIPSYNC.md 11c step 2).
- The slice's limit: 6 conversation bodies with 60 minutes of freshness, so a market falls quiet after about six conversations
  until they are fresh again. The full table (section 4, about 28 bodies a culture) is what makes an afternoon's walk.
- 2026-11-14 night, **under the user's instruction** ("I'm going to sleep, so I want you to keep building everything and don't wait
  for me to make decisions, just do what you recommend / If things are weird when I play I'll say", relayed). Applied overnight
  (my recommended options), listed for the morning:
  - decisions 10 and 11: (a) back-to-back joins and no region or river names; the NVorbis download still waits for the user;
  - **casts for the other six cultures** (`tools/voice/make_casts.py` -> `tools/voice/casts/`): seven voices each in Sargot's roles
    and names, described anew in the culture's accent (imperial_low, sturgian, battanian, khuzait, aserai, nord), plus the imperial
    high register's merchant (native gives imperial merchants and nobles `imperial_high`). The voice lane's gate 0, the user's
    ear, still judges every cast;
  - a **multi-culture pack**: `tools/voice/merge_packs.py` joins each culture's pack into the one the game reads. The voice lookup
    now matches a take by accent and gender as well as the voice's name (`VoiceLines.PathFor`; ambient clips keyed
    `accent/voice`): voice names repeat across cultures (each has a towns1), so with a second culture's pack a Sturgian could
    have been given a Vlandian's take. A latent fault until a second accent ships; told to the voice lane;
  - **night voicing, a step per slot** (`cwe_voice\job\r94\voice_culture.ps1`, `slot_<culture>.ps1`): generation for at most 22
    minutes a slot, resumed by hash in the next; then the finish (CPU) in a slot of its own; then the merge. Each step refuses
    unless the shared slot's compile and tests of the snapshot are clean. Order by where the user plays: vlandia (whole), battania,
    empire, empire_high, sturgia, aserai, khuzait, nord. A whole culture is about 3,600-6,600 clips (lines, frames, names,
    lords): about 3-5 h of GPU, so 8-14 slots a culture and more than one night for all seven; disk about 1.4 GB of working WAVs a
    culture (in this session's scratchpad, removed when its pack is built) and about 60-110 MB of pack;
  - **the default stays 0** for now (`ambient_talk=0`), though the relay's note says new work ships ON with a README off line:
    nothing here has compiled or run yet, and CLAUDE.md section 2 asks for a proof run before a default changes. Recommended
    (and applied as soon as it is true): `ambient_talk=1`, `ambient_talk_subtitles=1`, `ambient_talk_3d=1` once the walk-through run
    passes and the frame pair shows no cost, with the README's off line `ambient_talk=0`.
