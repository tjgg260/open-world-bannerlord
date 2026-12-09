# "What news?" (news_ask, R-94 lane)

The user, 2026-12-01: "Do we have a realistic information flow system?" (through the relay).

**The player moment:** I ride into Sargot two days after passing a burned village on the far road. I ask the innkeeper "What
news?" and she tells me, in her own voice: "A carter brought it in. Raiders burned Ryibelet, two days ago." Had I asked the
morning it happened, she would not have known.

**Pillar:** systems shown in the world. News already moves only physically (the knowledge layer). This switch lets the player
ask for it and hear it.

## What was already there

These are all on:
- `news_physical`: a fact is held where it happened and by witnesses. Parties carry it between places. Each day it diffuses at
  caravan pace (`KnowledgeBehavior`).
- `messengers`: the realm's news comes by herald or courier.
- `dialogue_ask`: "I have some questions..." then "What news is there?". This is a written answer only, 2-3 facts, ranked by
  importance and age, and the person may lie.
- Ambient talk's news frames, which townsfolk say in passing (`AmbientTalk.Facts.cs`).

## What this adds

- **One player line, "What news?"**, directly on these hubs: the tavern keeper (`tavernkeeper_talk`), townsfolk and villagers
  (`town_or_village_player`), a caravan (`caravan_talk`), and the road's travellers (`cwe_alive_wagon`, `cwe_alive_pilgrim`,
  `cwe_alive_refugee`). Lords and companions keep "I have some questions...".
- **Who knows what:** only what the person's own place or party holds, from the hour it got there. A sighting is not news, and
  nothing older than a month is (`NewsTellRules.Knows`).
- **Which first:** the score is importance × 48 h minus age minus distance ÷ 40 km × 24 h. A step of importance weighs two days
  of age, and a day's ride away weighs a day of age. Ties go to the newer fact, then the first recorded. The answer is the first
  fact the player has not heard. Asking again gives the next.
- **Nothing to tell:** "Nothing that I've heard." If the player has already heard everything the person knows: "Nothing you won't
  have heard already."
- **Spoken:** the answer is a tell frame from the culture's table. These are bark lines tagged `tell`, which ambient talk never
  sets, so they are never said in passing. The frame is played part by part in the person's own voice with lip sync
  (`AmbientTalk.Tell.cs`), the way ambient talk plays its frames. Native's conversation voice cannot play a frame, because no
  single clip holds the filled-in line. Without clips the line stays on screen, unspoken. If no frame fits the fact, the written
  form is used: "{fact text}, {age}."
- **Journal:** whatever is told goes into the journal with its source.
- **Honesty:** this line never lies. Lies stay in "I have some questions...".

**Switch:** `news_ask`, default 0.

## Fed: always something true and local (news_feed, 0)

**Audit 12-01, THI-6:** every "What news?" in the user's session answered "Nothing worth the telling" while the world had news. The cause is
in `AskDialogue.News`, the shipped `dialogue_ask` path the user played: the unpaid answer left out every local fact (deeds done here,
roadside moments, tales, bandits) except rumours, and a job's word the player had already heard counted as known.

With `news_feed`:
1. **The speaker's own news.** What their place or party holds is theirs to tell, local or not.
2. **When the store has nothing new, the place's life now.** It is read from the game when asked (`Knowledge/LocalNews.cs`; rules in
   `LocalNewsRules.cs`; xUnit `LocalNewsTests`). Each item is true. In this order:
   - **A notable who wants help:** native's open issue, at the place, its town or its villages. "Old Garet at Ryibelet is looking for
     someone to help: rats in the granary. Ask him yourself." It comes first because it leads somewhere (THI-6-M1: every talk should end in
     something).
   - **Bandits seen** within 12 map units, and the road they are on.
   - **Bread short:** the town's food is under a tenth of its store, or under a fifth and falling.
   - **The harvest:** what the village grows and where it goes.
3. **What is told becomes a fact of the place.** It travels from there as news does, and it is never told twice. When all of it has been
   told, the old "nothing" line is said.

The feed applies to both lines: "What news?" (`news_ask`) and "I have some questions...", then "What news is there?" (`dialogue_ask`).
These answers are written, not voiced, because no clip holds their words.

**Cut:**
- R-147 roadside moments and R-150 deeds already add local Deed facts (`RoadsideExtras`, `Tales`, `Companions.Deeds`). With the feed they
  are told. There is no separate hook.
- R-126's own world-job word (`ArisingTemplates.Rumour`) was already told. The native issues are the new part.

**Code:**
- `Knowledge/NewsTellRules.cs` (pure, xUnit `NewsTellRulesTests`)
- `Knowledge/NewsTell.cs` (the dialogue)
- `Alive/AmbientTalk.Tell.cs` (the voice)
- The `tell` lines in `ModuleData/AmbientTalk/vlandia.tsv` (`frame_tell_*`, `frame_lord_tell_*`, `bark_tell_none`,
  `bark_tell_known`)

## Proof

- **Offline:** xUnit `NewsTellRulesTests`, `check_ambient.py` 0 problems, profile and data checks.
- **In game, one load in Sargot:** `play:news_travels` and `play:news_travels_off`. A village about 20 km away is raided by
  native's own action. The checks:
  - Sargot does not hear of it at once.
  - A wait, as a player would wait, of up to 5 days until it does.
  - It arrives no sooner than distance ÷ 15 km/h.
  - It is carried by a party or by the day's diffusion.
  - The tavern keeper tells it within three "What news?" asks: in a real conversation if a keeper stands in the world, else
    through the same answer code.
- The off arm pins `news_ask=0` and must fail at "offered".

## Cost and cut list

- **Cost:** nothing per frame, only when the line is chosen. It is one walk over the store's facts (at most a few thousand) per
  ask. A spoken answer is one sound event per part.
- **Cut for now:**
  - Tell lines in the other six cultures. Their answers are written but silent.
  - The Vlandian tell clips need one voice-pack slot on the GPU (`tools/voice/ambient_pack.py`, then `voice_pack.py`, with the
    keeper, towns and merchant voices). Until then the answer is on screen only.
  - Lords and companions keep the written hub.

## Not checked

- No game run yet.
- Whether a Sargot keeper stands in the world, or only in an inside room, decides whether the word drives the real conversation.
- How the voiced parts join in a conversation (the gap between clips).
