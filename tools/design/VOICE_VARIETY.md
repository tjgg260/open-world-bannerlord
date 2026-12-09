# Voice variety (R-94, ambient-talk lane)

The user, playtest 2026-12-01 (through the relay): "I like the ambient speaking but the voices are kinda odd - maybe we create more
there". The relay asked to put this ahead of R-149.

**The player moment:** I walk through Sargot's market. The two women at the well sound like two women, not one woman twice. The young
carter talks at a carter's pace, not an auctioneer's.

**Pillar:** people with routines. A crowd of one voice reads as fake at once.

## What was wrong (offline audit of the pack played, CalradiaWorldEnginePlay, 1,583 clips)

Script: `voice_audit.py`, run on the pack. Result: `cwe_inspect\m4\voice_audit.tsv`.

1. **The same speaker everywhere.** The whole Vlandian pack has 7 voices, one per role:
   - every young townsman is `towns1`;
   - every townswoman is `towns2`;
   - every elder is one of two voices.

   A market of twenty people speaks with four voices, and neighbours share one. This is the main cause.
2. **Pace.** `towns1` (the young man, 342 lines) runs at a median of 3.37 words a second, and 103 of his lines are over 3.6. The worst are
   about 5 words a second ("Pray they don't take my boy for the levy.", "Do you march for the king, then?").
   - The others sit between 2.4 and 3.2.
   - `merchant1` has 19 rushed lines, `townsold2` has 25 and `keeper1` has 7.
3. **Not measured offline:** pitch, accent, and how synthetic the voices sound. These need the user's ear. See the checklist below.

## The change

1. **A wider Vlandian cast** (`tools/voice/sargot_cast.json`), 7 voices becoming 13. Every new voice speaks every line its role may say,
   in passing and in a talk. Each has a different age, build, regional English accent and pace:

   | Voice | Who they are |
   |---|---|
   | `towns3` | a ploughman, deep, West Country |
   | `towns5` | a thatcher, dry, northern |
   | `towns4` | a dairymaid, bright, soft rural |
   | `towns6` | a brewer's wife, husky, Midlands |
   | `townsold3` | an old shepherd, breathy, broad rural |
   | `townsold4` | a midwife, warm, northern |

   - The pools become: young men 3, young women 3, elder men 2, elder women 2.
   - `towns1`'s description now asks for a relaxed pace, so his 342 lines are made again.
   - No code change is needed for the pools: voices are pooled by name and role, and `towns3` is a `towns` voice.
2. **Neighbours differ** (`voice_neighbours`, 0): a person first heard within 25 m of others gets the first voice of their pool that none of
   those people has (`Conversation/VoicePick.cs`, xUnit `VoicePickTests`). One person keeps one voice, in passing and in a talk.
3. **A pace cap at finish** (`voice_pack.py finish --max-wps 3.2`, the default): a line spoken faster than 3.2 words a second is slowed
   (ffmpeg atempo, which keeps the pitch), by at most 15 %. This costs CPU only and fixes the mildly rushed lines in every voice. The worst
   lines, at around 5 words a second, are beyond 15 %, which is why `towns1` is made again.

## Casting rules (the user, 12-01 ~22:4x: "I just think every line should sound like the character they're supposed to be")

This is the bar. Switch: `voice_casting`, default 0. Code: `Conversation/VoiceCasting.cs`. Tests: xUnit `VoiceCastingTests`.

1. **Every voice is cast for someone.** Each voice in the cast carries its sex, an age band (child, young, middle, old) and the classes it
   is right for: peasant, townsfolk, merchant, keeper, guard (`sargot_cast.json`, `age` and `classes`). The pack ships them as
   `VoicedLines/cwe_cast.tsv` (`voice_pack.py finish`, and `merge_packs.py` joins them). An older pack without the table is cast by its
   voices' names.
2. **Every speaker is read the same way:**
   - **Accent:** from the culture (native's `VoiceOverModel`).
   - **Sex.**
   - **Age band:** under 16 a child, under 35 young, under 50 middle, then old.
   - **Class:**
     - a tavern keeper is a keeper;
     - traders and craftsmen are merchants;
     - guards and soldiers are guards;
     - lords, ladies and wanderers are nobles, voiced by native's own actors;
     - a headman is a peasant and a gang leader is townsfolk;
     - anyone else is a peasant in a village or on the road, and townsfolk in a town.
3. **A voice fits only if all four agree:**
   - the same accent;
   - the same sex;
   - the same age band or the next one (a young voice may serve a man of 40, never a man of 60; a child only a child's voice);
   - the speaker's class among the voice's classes.
4. **The speaker's own age band first.** Among the fitting voices, those of the speaker's band are taken if any. Within them, the person's
   stable seed picks, and a voice neighbours already have is skipped (`voice_neighbours`). One person keeps one voice, in passing and in
   a talk.
5. **No fitting voice: on screen only.** Nothing plays rather than the wrong voice.
   - In a conversation the line shows unspoken.
   - In passing the person stays quiet (ambient talk only plays voiced people).
   - The log names each one ("no vlandian voice fits ... on screen only").
   - Today that covers children, women guards and nobles, and any culture without a cast.
6. **The moment's delivery** (`voice_pack.py`, `mood_of`). A line's mood comes from where it is said:

   | Lines | Mood |
   |---|---|
   | Greetings, partings, the keeper, fame, weddings, peace | warm |
   | Deaths, raids, famine, sieges, battles, war, a taking | grave |
   | Guards, crime, the armed | stern |
   | Market hawkers | calling |
   | The tavern drunk | merry |
   | Rights, tolls, bread prices, complaints | aggrieved |
   | Lines said only at dusk or night | weary |

   - Anything else is plain.
   - A line with a mood is made with the voice's own seed as the reference and the mood in VoxCPM2's parentheses, so it is the same person
     in that mood.
   - Of the valley's 3,635 clips, 1,253 get a mood: grave 451, warm 439, weary 179, aggrieved 112, stern 72.
7. **A natural pace:** gen re-rolls a take over 3.6 words a second (was 4.2), and finish slows anything over 3.2.

**Cut list for casting:**
- **The same line in two moods** (a greeting warm by day and tired at dusk). This would double those clips; for now a line has one mood.
- **Child voices.** Children speak on screen only until a child's voice is cast and judged.
- **Women guards.** None are cast yet.

## Lines fit the speaker (line_fit, 0; audit 12-01 ALI-5)

**The defect:** a musician said "The mill's stopped. The wheel's cracked.", and a game host made market small talk. The table's roles
(towns, merchant, guard, keeper) say who may speak a set. Every other occupation was "towns", so anyone could say any towns line.

**The fix:** what the person does (`AmbientTalkRules.SpeakerTrades`; xUnit `SpeakerTradesTests`) decides which families of sets they may
say:

| Trade | Who | What they may say |
|---|---|---|
| Entertainer | musician, game host | nothing in passing: they are at work |
| Peasant | villager, headman, anyone in the country | the land's talk (the valley's field, mill, pasture and vines; the harvest; the tithe; a villein on the road), plus everything below |
| Townsman | anyone in a town | a town's work (`work_*`) and household small talk (`small_*`), plus everything below |
| Clergy | preacher | the church, the sick, weddings and children; no hawking |
| Caravan | a caravan's men (by party) | the road, the inn, the news and the barks |
| Soldier | soldier, guard | the road, the inn, the news and the barks; no hawking |

- **Everyone:** the news, frames, greetings, partings, the tavern, the inn and the road.
- **A test:** every set and line of all seven tables is checked to have someone who may say it.
- **Cost:** the trade is read once per person, when first seen.

## Cost (the GPU, after the user's play)

- **Measured:** `ambient_pack.py prepare` on the valley's lines with the new cast: 3,635 clips, against 1,583 now. Gen is resumable, so
  only new or changed clips are made.
  - About 2,050 new clips for the 6 new voices.
  - Plus 342 for `towns1`.
  - Plus the new "What news?" tell lines.
  - In all, about 2.6 h of GPU in 30-minute no-game slots, one ticket at a time, then one finish (CPU, about 20 min) and the deploy to the
    test module.
- **Cut if short:** first `towns3`, `towns4` and `townsold3`, which give each pool a second voice (about 1.2 h). The rest the next night.
- **Pack size:** about 75 MB more on disk (the current 7 voices take 50 MB). Clips stream; they are not held in memory.

## Proof

- **Offline:**
  - `VoicePickTests`.
  - The audit script run again on the new pack: no voice with a median over 3.0 words a second, and no line over 3.6.
- **In game:** one market walk in Sargot with `voice_neighbours=1` (the `ambient_talk` words). The log names each person's voice. The
  check: no two people within 25 m share one while their pool has another free.
- **The user's ear:** a 2-minute walk through the market and the valley road. Questions: does any voice still sound odd (pitch, accent,
  "robotic")? Do neighbours sound like different people?

The synthetic-voice disclosure stays in the README and the pack's header.

## Not checked

- Nothing has been heard. The new voices are descriptions only until the GPU slot runs.
- VoxCPM2's take on "West Country" or "Midlands" may drift. The seed clips are judged first: listen to the 6 seeds before rendering all
  their lines.
- Other cultures' casts are still 7 voices each. They get the same widening after Vlandia is judged.
