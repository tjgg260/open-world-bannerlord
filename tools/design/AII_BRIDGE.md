# R-158: the AI Influence bridge (design and cost)

Status: building, 2026-12-01 (relay: GO on the offline part; second DLL yes; test backend is the user's call, so no
requests are sent until they decide). Owner: r137-route-a lane. Switch: `compat_aiinfluence_bridge` (0). Audit and evidence:
shared notes `roadmap/audit_1201/aiinfluence.md` (AII-1..12). This doc is the build plan. It is to be kept true as the
bridge is built.

## The player moment

"I rein in beside a reaper in Calioc's barley and ask what that tower on the hill is. He squints west and says it's the old
timber mound, a short walk past the chapel. He grumbles about the new bridge toll. When I ask the way to Jaculan, he points
down the road." The same man has one name and one voice in every window, and the talk never freezes the picture.
Pillars: people with routines; land with a story.

Today the same talk gets: "You live in this village" (said on the open road), "That is the granary" (an invented building),
"Godric" for two different men, two voices for one man, and two stalls of 250-450 ms per AI line (audit AII-1, -3, -2).

## Rules it keeps

- **No LLM calls of our own** (memory no-llm-for-now). The bridge sends facts to AI Influence (AII) and acts on what AII
  decides. It never calls a model and never touches AII's backend or settings.
- **Official API only:** `AIInfluence.Modding.dll`, API version 7 (AII v7.1.3). No reflection into `AIInfluence.dll`, since
  its names change from build to build (MODDING_API_EN.md line 22). This is the one thing BellumCivileAIIBridge does wrong.
- **Never ship `AIInfluence.Modding.dll`:** a second copy has empty storage and fails silently (MODDING_API_EN.md line 631).
  The reference is Private=false.
- **Default 0, and a no-op without AII:** players without AI Influence never load a byte of the bridge.

## Shape: a second DLL inside our own module, loaded only when AII is present

The audit proposed a separate module. That breaks on our module names (MiniHy, Play, scratch, the release id: a separate
module would have to depend on whichever one is loaded). It would also mean a second SubModule.xml for players to order. A
single DLL with AII types inside it is unsafe:

- `JitWarm.Loadable` and `BattleWarmup` walk our assembly's types and JIT their methods. A method that names an AII type
  throws FileNotFoundException on a machine without AII.
- TaleWorlds' save-definer scan does the same walk.

So the bridge is built as two layers:

| Layer | Where | References | What it holds |
|---|---|---|---|
| Facts and rules | `CalradiaWorldEngine.dll`, `Gameplay/Compat/AiiFacts*.cs` | TaleWorlds only | The main-thread snapshot (who, where, what's in sight, what they know), the text composer with size caps, the voice-owner table, the reply-veto table. Pure rules are xUnit-tested. |
| Glue | `CalradiaWorldEngine.AII.dll` (new csproj `CalradiaWorldEngine.AII/`), output beside our DLL in `bin/Win64_Shipping_Client` | ours + `AIInfluence.Modding` (Private=false) | Registers the providers and events, and turns AII's types into calls on the facts layer. About 200 lines, no rules. |

- **Loading:** `SubModule.OnSubModuleLoad` → when `compat_aiinfluence_bridge=1` and the `AIInfluence` module is among the
  loaded modules, call `Assembly.LoadFrom(<our bin>/CalradiaWorldEngine.AII.dll)` and `Activator.CreateInstance` an
  `IAiiBridge` (an interface in our DLL).
- **The version gate:** before registering anything, check the API's version and its `IsReady`. If either fails, write one
  log line and do nothing.
  - `Version` is a `const`, so `AIInfluenceApi.Version` in our code would be baked in at compile time as 7.
  - So the gate reads the loaded DLL's own value instead:
    `typeof(AIInfluenceApi).GetField("Version").GetRawConstantValue()` (a public member of the official API, read once).
- **Why it is safe:** TaleWorlds only loads the DLLs named in SubModule.xml, so it never sees the glue DLL.
- **Packaging** (one change to `stage_alpha.py`): MOD_DLL becomes a list of two. A new gate fails the package if any
  `AIInfluence*.dll` is in it.

## What is built (offline, not run)

- `Gameplay/Compat/AiiRules.cs`: the text, caps, snapshot, names and voice owner. 18 xUnit tests in `AiiRulesTests`.
- `Gameplay/Compat/AiiFacts.cs`, the facts layer:
  - the `IAiiBridge` interface;
  - the lazy loader (`TryStart`, at campaign start);
  - the snapshot builder (`AiiFactsLogic`, only when the bridge started);
  - the events in from the glue.
- `CalradiaWorldEngine.AII/`, the glue:
  - It references our DLL as a file, so there is no project loop, and `AIInfluence.Modding` with Private=false.
  - The main csproj's `BuildAiiBridge` target builds it after every build when AI Influence is installed, so every build
    script ships both DLLs.
- **Voice owner:** AmbientTalk's `PlaySegment` asks `AiiFacts.MayVoice`. Our conversation voice (VoiceLines) does not ask yet.
- **Packaging:** `stage_alpha.aii_glue_faults` refuses a package:
  - if the main DLL references AIInfluence.Modding (it must stay inert without AI Influence);
  - if the glue is missing or empty;
  - if any other DLL is in it (code_faults).
- **The run word, `play:things_aiinfluence`** (`AutoTestThingsAiInfluence.cs`). It replaces the stale R-131 word (AII-7).
  It works with any backend, and sends no request unless `compat_aii_test_talk=1`. It checks:
  - the bridge loads only with AI Influence, and stays off without it (the pair's off arm);
  - AII-8's patch dump: every method AI Influence patches, and the ones it shares with ours, with all owners;
  - a resident's turn and notes: the real place, places in sight, a name, no duplicate names, the rebuild's cost;
  - the voice owner (forced plumbing);
  - the talk arm, test switch only: the player hails him through the prompt and asks "What is that building over there?" and
    "What news?". The first reply must name a place from our turn text.
- **The freeze probe** (`compat_aii_freeze_probe`, a test lever). Each frame over 100 ms gets an `aii probe:` line with:
  - our timed work in that frame: world systems, the `AiiBridge` snapshot, and the `ConvNamePlate` conversation patch;
  - the AI Influence events that landed in it (RequestStarted, RequestFinished, NpcSpoke, each in ms before the frame's end);
  - a verdict: "not ours" when we did under 5 ms of it.

  The word fails if any such frame has 5 ms or more of ours.
- **The approved run** (the user, 12-02, "go"): one run on the user's Player2 account, about 20 requests. Its settings:
  `set:compat_aiinfluence_bridge=1`, `set:compat_aii_test_talk=1`, `set:compat_aii_freeze_probe=1`. AI Influence's own
  configuration is used as it stands: nothing reads, copies or logs its keys.
- **Not built yet:**
  - ambient talk holding its line while a request is out (`AiiFacts.RequestOut` exists; nothing reads it yet);
  - VoiceLines (our conversation voice) asking the voice owner.

## Phase 1: "they know where they are" (AII-1, -4, -10) + the voice owner (AII-3) + the freeze question (AII-2)

### Facts in

`RegisterTurnContext` and `RegisterCharacterNotes` both come after AII's cache boundary, so they don't break its prompt
cache. Each is capped, and the total stays under 1,200 characters a turn (prompts tonight were 32k).

| Text | Hook | From our systems | Cap |
|---|---|---|---|
| World rule, once: "There is no world map. People walk and ride real distances. Name only the places listed for this turn; never invent buildings." | `Prompt.SetWorldRules` | constant | 300 |
| Where: "You stand on the road 400 m east of Calioc, a village of <lord>'s, realm <kingdom>. Morning, summer, dry." This replaces AII's blank "settlement scene, , realm: .". | `RegisterTurnContext` | the speaker agent's position; `LogFacts.Nearest`; Roads; the campaign clock; Weather | 300 |
| In sight: "The chapel of ease, 110 m to your left. The old timber tower mound, 1 km west." | `RegisterTurnContext` | `Places` (discovered places in sight) and `WorldPlaces` (settlements), nearest 4, bearing as left / right / ahead / behind | 300 |
| Who you are: "Your name is Aldric, a reaper of Calioc, about 50, old and soft-spoken. You live in Calioc, not here." | `RegisterCharacterNotes` | the role (Speaker.RoleOf), the home settlement, a stable name (below), and the voice cast's persona (VoiceLines) so AII's TTS directions match our pack | 200 |
| What you know: 2-4 facts this person plausibly knows, each marked "true" or "rumour" | `RegisterCharacterNotes` | `Speaker.Knows()` built for that agent; KnowledgeRules; AmbientTalk.Facts (the same facts our own talk uses) | 400 |

- **The snapshot:** built on the main thread, at most once a second, only while a conversation or AII circle is live within
  30 m of the player. It keeps the record for each `scene_agent_<index>`, plus the turn text. The providers (they may run off
  the main thread) only read the snapshot, which is swapped in whole (immutable record, one reference write).
- **Cost targets:** under 0.1 ms per rebuild; no per-frame allocation when no talk is live.
- **AII-10 (index reuse):** a record is keyed by agent index plus the agent's spawn serial, and dropped when the agent is
  removed. A reused index gets the new person's notes on the next rebuild.
- **The name:** `NameGenerator.Current.GenerateFirstNameForPlayer(culture, isFemale)` with a seeded random from (character
  id + home + spawn serial). It is held in the record, so our own hub, our barks and AII all use the same name.
  Duplicates are prevented by re-seeding against the names live within 200 m.

### The voice owner (AII-3): one voice per person

- **What we watch:** `Events.NpcSpoke` (main thread) with a speaker of `scene_agent_N` marks that agent "voiced by AII"
  for the session (record key, not just the index).
- **What our systems then do:** AmbientTalk and VoiceLines treat a marked agent as text only: the bark text plays without
  our voice, or the agent is skipped as a bark speaker. Our hub's text keeps working.
- **The other direction:** for an agent our pack has already voiced this session, the bridge's character note carries our
  persona, so AII's TTS direction aims at the same voice. AII's TTS can't be made to use our voice files.
- **README:** with AI Influence, turn its ambient NPC conversations off (`EnableAmbientNpcConversations`). We don't change
  AII's settings ourselves.

### The freeze (AII-2): ours or theirs?

The audit's evidence points to AII:

- Its 32k-character prompt is built and sent in the frame of the 449 ms stall.
- Its OGG encode happens in the frame of the 428 ms stall.
- Our world systems logged 0 ms in both.

But our conversation-time Harmony patches (`MissionConversationVM.Refresh` in Tales, VoiceLines' conversation hooks,
OpenWorldConversations) are not counted in "world systems", so they are not cleared yet. The bridge settles it:

- It logs `RequestStarted` / `RequestFinished` with frame numbers.
- A timer around each of our conversation-time patches adds an "ours in this frame: X ms" line to every long frame during a
  live AII request.
- Pass ("not ours"): our patches stay under 5 ms in every long frame tied to an AII line. If they don't, we have found our
  own cost, and we fix it in our code.
- **While a request is out**, AmbientTalk within 8 m of the speaker holds its next line, so nothing talks over the wait and
  nothing of ours runs in AII's stall frames.

### Phase 1 switches

| Key | Default | What |
|---|---|---|
| `compat_aiinfluence_bridge` | 0 | Loads the glue DLL when AII is present. Off = nothing of R-158 runs. |
| `compat_aii_context` | 1 | World rule, turn context, character notes (inert unless the bridge is on) |
| `compat_aii_voice_owner` | 1 | The voice-owner rule (inert unless the bridge is on) |
| `compat_aii_freeze_probe` | 0 | The per-frame "ours in this frame" timing (test lever) |

## Phase 2: "their talk moves our world" (later, its own GO)

- **Actions** registered with `Actions.Register`. `Execute` runs on the main thread.
  - `point_the_way` (the speaker points; a map pin)
  - `mark_place`
  - `give_lead` (our ArisingQuest cause, R-126)
  - `offer_work` (our field jobs)
- **Local news and deeds:**
  - Our crier and news facts go out through `World.ReportLocalNews`.
  - Deeds (R-150) go to witness heroes through `Npcs.AddHistoryNote`.
- **The veto table** (`Events.ReplyReceived`, off-thread, edits commands only): `attack:` becomes our in-place fight, if AII-6
  shows native's encounter menu in our world.
- **Battle guard:** `Battle.SetTeamAiCommand(false)` in our scripted fights.

## Cost

| Item | Days | Game runs |
|---|---|---|
| Facts layer + composer + snapshot + stable names, with xUnit | 1.5 | 0 |
| Glue DLL, csproj, lazy loader, version gate, packaging gate | 0.5 | 0 |
| Voice owner (AmbientTalk / VoiceLines text-only path), with xUnit | 0.5 | 0 |
| Freeze probe + test word `play:things_aiinfluence` rewritten on the API (AII-7: patch dump with all owners, `Scene.SubmitPlayerLine`, events) | 0.5 | 0 |
| One packed compat run: (a) patch dump, (b) "what is that building?" names a snapshot place, (c) "what news?" carries our fact, (d) one voice per agent for 120 s, (e) despawn/respawn keeps the name, (f) frames per AI line, ours vs theirs, (g) save and reload | 0.5 | 1-2 |
| **Phase 1 total** | **3.5** | **1-2** |
| Phase 2 | 2-3 | 1 |

- **Memory:** under 1 MB (snapshot records for the agents near the player).
- **Frames:** with the bridge off, nothing. With it on and no talk live, one bool test per second. During a talk, one rebuild
  per second (under 0.1 ms).
- **Tokens:** about 1.2k characters per AII turn, paid by the player's AII backend. That is under 4 % of AII's own prompt.

## Decisions needed (relay / user)

1. **The test backend.** Phase 1's run needs AII to really answer (about 20 requests a run).
   - Recommended: the user's own Player2 account. Tonight's lines were about 8k tokens each on gemini-3.1-flash-lite, so a
     run costs about 160k tokens.
   - The alternative is a local Player2-shaped stub (0.5 d, shape unknown: 7.1.3 may force Player2).
2. **Shipping a second DLL** (`CalradiaWorldEngine.AII.dll`). This changes stage_alpha's "one DLL" rule. Recommended yes:
   it is the only safe way given JitWarm's type walk.
3. **The compat run's load order** carries AII's dependencies (ButterLib, UIExtenderEx, MCM) through `-ExtraModules`, in the
   working order from the audit (rgl_log_66532 line 389).

## Risks, and the check that retires each

- **The glue DLL fails to load on a machine with AII**, for example if `AIInfluence.Modding` isn't resolved yet.
  - The AII module loads before ours in the working order.
  - An AssemblyResolve handler as a fallback.
  - Retired by the compat run's first log line ("bridge: API 7 ready").
- **AII ignores our turn context** and still invents buildings. Retired by question (b). If it fails, try the stronger
  wording in WorldRules; that costs nothing to retry.
- **AII calls the providers from a worker thread while we rebuild.** The snapshot is immutable and swapped as one reference.
  xUnit covers the composer only; the threading is proven by the run.
- **AII-6, a lord's "attack", opens the encounter menu.** This is phase 2's veto. The compat run's word (e) from the audit
  plan proves the path.
- **AII updates break API 7.** The API is additive and versioned. The gate logs and switches off.

## Phase 1b: talk to everyone (relay GO 12-02; switches compat_aii_talk_all, compat_aii_person_memory, both 0)

The user, 12-02: "You should be able to talk to all characters with ai influence".

- **What AI Influence already does.** It talks to non-heroes ("residents", `scene_agent_N`): with its own key (ALT+T and
  voice, within 5 m), or when a mod calls `Scene.ApproachPlayer`. It has no way to set a resident's name or voice, and it keeps
  no memory of them past the scene ("Ordinary residents have no files"). Only a real Hero gets a memory file. Making
  lightweight heroes is not being done now.
- **Talk (AiiTalkHandler).** "Talk" on any friendly non-hero of ours that no other handler takes calls
  `ApproachPlayer(scene_agent_<index>, "The player walks up to you and wants a word.")`. It asks every other handler
  first. Heroes and the settlement cast keep native talk, which AI Influence already takes over.
- **One person across visits.**
  - A stable id comes from home, troop id, sex and spawn cell (16 m), with `#n` for a second person like them in the same
    cell (`AiiRules.StablePersonId`; key: FNV-1a 64).
  - It is given at OnAgentBuild, or at the first snapshot for an agent built before the bridge was on.
  - The name, the voice owner and the memory follow the id. A removed person keeps their name and voice for when their
    place streams in again.
- **Memory (ours, no LLM).**
  - The player's line (`Events.PlayerSpoke`, kept for 2 min) and the person's reply (`NpcSpoke`) are kept per id.
  - Up to 3 exchanges per person, first sentence only, 200 characters each, for at most 400 people, forgotten after 60
    days unseen.
  - Saved in the knowledge store (`People`). It is fed back as "You have spoken with the player before: ..." (under
    400 characters) after the person's who and knows lines.
- **Proof:**
  - Offline: AiiPersonTests.
  - A run that sends no requests: things_aiinfluence with set:compat_aii_talk_all=1 set:compat_aii_person_memory=1 checks a
    stable id, the Talk prompt on near people, and the memory in the notes (forced events).
  - The talk itself: the user's play.
- **Risks:**
  - AI Influence's own filter may refuse our spawned agents. The user's ALT+T try at a field worker retires it.
  - A spawner that places its people at random keeps them as new people on every visit. That loses nothing compared with
    now, but they won't remember the player.

## Wave 1: talk the player starts (2026-12-02; all switches 0; proven offline only)

The user, 12-02: "Yes go ahead with everything for ai influence and think of other things we can do". Wave 1 of
`roadmap/aii_ideas/AII_IDEAS_RANKED.md` is the shared groundwork plus every idea where the player starts the talk. Nothing in
it uses `ApproachPlayer` or `StartNpcTalk`, and nothing in it makes AI Influence send a request. Owner: the aii-wave1 lane
(branch `claude/r-158-wave1`).

**The player moment.** "I ask the innkeeper for news. She tells me a carter was robbed on the mill road and that the headman
of Calioc wants it seen to; a pencil mark appears on my map. Outside it has been raining for two hours and the reaper I stop
grumbles about it, then turns and points me north-east to the mill. He lets me lend a hand with the sheaves for a coin."
Pillars: people with routines; systems shown in the world.

**Milestone and what it blocks.** Slice week 5 (people). It blocks the split-out ideas (grudges, the bandit toll, hailed on
the road, the prisoner at the fire), which all reuse the board, the veto and the budget below.

### Checked in the API first (AIInfluence.Modding 7, decompile + MODDING_API_EN.md)

- `World.ReportLocalNews(modId, LocalNewsDraft{Description <= 400, SettlementId, HeroId})` exists (API 2). It needs a
  settlement id, spreads to heroes nearby as a recent event, and does not go to the journal. `RemoveLocalNews` takes it back.
- "The veto" is `Events.ReplyReceived` (API 2): once per reply, **off the main thread**, it may edit `NpcReply.Commands`.
  AI Influence's quests are a separate reply field (`quest_action`), not a command, so **a quest AI Influence invents cannot
  be vetoed through the API**. We only tell the model not to (the world rule below).
- `Actions.Register(modId, ModAction{Name, Usage, Description, IsAvailable(PromptTurn), Execute(ModActionCall)})`: the model
  writes `mod:<name>,key:value`; `IsAvailable` runs on any thread; `Execute` runs on the main thread when the line is
  delivered. Names are shared by all mods, so ours start with `cwe_`.
- `Npcs.AddHistoryNote` needs the hero's data; `Npcs.Initialize` (API 7) makes it without a request.

### The groundwork (`AiiWave1Rules.cs`, pure; `AiiFacts.Wave1.cs`, the game side)

| Part | What it does |
|---|---|
| The board | For each near speaker: the place ids, lead ids and "may offer work" they were given this turn. Built with the snapshot on the main thread, immutable, swapped as one reference. `IsAvailable` and the veto only read it. |
| The action validator | An action of ours counts only with an id from that speaker's own list this turn. Checked twice: in the veto, and again in `Execute` (another mod may edit the reply after us). |
| The veto table (`compat_aii_veto`) | From a **resident's** reply it removes AI Influence's party orders and its own `attack` (its settlement fight is unproven in our in-place world, audit AII-6). A hero's commands are never touched. With the switch off, only our own actions are validated: an invented id, a repeat, or a third action of ours in one reply is dropped. |
| The world rules | Phase 1's text plus one sentence per part that is on (never invent weather; tell only listed troubles and make no quests; use only listed ids). Under 700 characters, set once. |
| The budget | One helper for "not again so soon": a cooldown and a count per day, per key, in campaign hours. |

### What is built

| Switch (all 0) | The player sees | From our systems | Cap |
|---|---|---|---|
| `compat_aii_weather_work` | Everyone talks about this day: "it has rained these two hours", "the hay and the harvest". | `WorldWeather` now, sampled every 30 s into a six-hour log; `WorkCalendar.Share` (the same shares that put the visible workers out); a worker's own labour from `WorkLife`. | 150 + 150 a turn, 120 in a worker's notes |
| `compat_aii_inn_news` | The innkeeper's news is real: up to four leads, troubles first. | Standing R-126 jobs near the player (`ArisingIssue`, not yet taken) with their own rumour text and who to ask; the valley's places told of (`ValleyLeads`, the land table). | 520 |
| `compat_aii_point_way` (`mod:cwe_point_way,to:<id>`) | The speaker turns toward the place, and a line says which way and how far. | The places in the speaker's own sight line (`Places`, `WorldPlaces`), at most six, and an innkeeper's told places. | 360 for the list |
| `compat_aii_mark_place` (`mod:cwe_mark_place,place:<id>`) | "Pencilled on your map: the old mound, an hour's walk north-east." | `LandMeetings.PencilAt` (the same pencil mark our tavern uses; no second pin on a spot). | - |
| `compat_aii_give_lead` (`mod:cwe_give_lead,lead:<id>`) | "Word from Aldric: ... The one to ask is Headman X, in Calioc." The giver's place and the band's stretch are pencilled. | The standing job's own rumour (the player now knows it, source: the speaker), `TravelFamiliarityBehavior` pins. Any resident carries one; the innkeeper up to four. It creates nothing: the job already stands in our simulation. | - |
| `compat_aii_offer_work` (`mod:cwe_offer_work`) | The player sets to work beside the worker, paid when done. | `WorkSiteTasks.StartWork` (alive_work_tasks' "Lend a hand": on foot, once a site a day). | - |
| `compat_aii_local_news` | Lords and notables nearby have heard what happened. | `KnowledgeBehavior.FactAdded`: true facts with a settlement, of the kinds raid, battle, death, bandits, price, deed, crime, siege. 2 a settlement and 8 in all a day; none twice in 3 days. | 400 |
| `compat_aii_deeds` | A headman who saw the fight speaks of it later. | A `FactKind.Deed` about the player goes into the history of up to 3 heroes who were in a settlement that witnessed it (headman or owner first); a hero holds at most 3 in 30 days. The text is our fact's, so an unknown player stays "a stranger". | 300 |

A lead given to the player is not offered again by anyone for one campaign hour. The same action from the same person is
refused for 20 s.

### Ported from things-todo-wild's wave 1 (relay 12-02; `claude/r-158-wave1-wild` 9e5a0f29), behind the same switches

- **Veto rows for scene loads** (`compat_aii_veto`): `go_into` and `take_prisoner` are dropped for anyone; `friendly_duel`,
  `hostile_duel` and `accept_duel` are dropped while the player stands in a town (AI Influence fights those on the arena).
- **The innkeeper's real robbery** (`compat_aii_inn_news`): the last robbery within 3 km from our robbery log
  (`LandMeetings.RobberyNear`, 5 days) is one of her leads; giving it or marking it pencils the very spot.
- **Notice-board jobs as leads** (`compat_aii_give_lead`, `compat_aii_inn_news`): the open jobs of the speaker's town and its
  villages (`NoticeBoards.Notices`, so `board_valley_jobs` holds back jobs off the valley's land).
- **The pointing gesture** (`compat_aii_point_way`): the speaker turns and plays native's `act_conversation_point_somewhere`.
- **Ways from here** (`compat_aii_point_way`, `compat_aii_mark_place`): the three nearest settlements 3-15 km off, past sight,
  can be pointed to or marked.

### Stacking with R-156 own_economy (the brief's check)

own_economy postfixes the prosperity and hearth models that AI Influence also patches. `things_aiinfluence` now runs
`AiiStackCheck` on every load with AI Influence: for each method AI Influence and another mod both patch, it fails if either
side has a prefix that can skip the original, or a transpiler (`AiiWave1.StackFault`, tested). It lists every prosperity or
hearth method AI Influence patches, with each patch's owner and kind. own_economy is not on this branch, so the check has
not yet seen the two together.

### Proof

- **Offline:** `AiiWave1Tests`: the veto and validator, the board, the budget, 729 weather histories against what falls
  now, the day's work by season, leads (real ids only, none repeated inside the hour), news and deed gates, the stacking rule.
- **A run that sends no request:** `livingnew town_V1 1 set:compat_aiinfluence_bridge=1 set:compat_aii_veto=1
  set:compat_aii_weather_work=1 set:compat_aii_inn_news=1 set:compat_aii_point_way=1 set:compat_aii_mark_place=1
  set:compat_aii_give_lead=1 set:compat_aii_offer_work=1 set:compat_aii_local_news=1 set:compat_aii_deeds=1
  play:things_aiinfluence` with -ExtraModules "Bannerlord.ButterLib*Bannerlord.UIExtenderEx*Bannerlord.MBOptionScreen*AIInfluence".
  It checks the weather line against the sky, that every id in a person's notes is on his board, that an invented id is
  refused and a listed one acted on (forced calls), the veto on a forced command list, one local-news hand-over, and the
  stacking check. The switches go on the word list because the actions register once, at the campaign's start.
- **The talk itself is the user's play.** No run of ours makes AI Influence answer.

### Playtest checklist, wave 1 (one line per switch; set them in the module's battle_settings.txt)

1. `compat_aii_weather_work`: in rain, ask a villager "how's the weather been?". They say it is raining, not sunshine. In
   dry weather after rain they may say it stopped. Ask a field worker what they are doing: it matches what you see.
2. `compat_aii_inn_news`: ask Sargot's innkeeper "what news?". Each trouble or place she names is real: ride to one.
3. `compat_aii_point_way`: ask anyone "where is <a village you can see>?". They turn toward it and a yellow line gives the
   direction and distance. Ask for a place that doesn't exist: no line.
4. `compat_aii_mark_place`: say "mark it on my map". A "Pencilled on your map" line, and the mark is on the map.
5. `compat_aii_give_lead`: ask a villager "any work or trouble hereabouts?" while a job stands nearby. "Word from <name>"
   appears; the named notable really has that job.
6. `compat_aii_offer_work`: on foot, ask a worker at a quarry, mine or field "can I help?". You start working beside them.
   Mounted: they wave you down.
7. `compat_aii_veto`: provoke a villager into a fight by talk. No encounter menu, no load.
8. `compat_aii_local_news`: after a raid or a robbery near a town, ask its lord or a notable for news: they know of it.
9. `compat_aii_deeds`: win a fight in sight of a village, then talk to its headman: they speak of it, and call you a
   stranger unless you are renowned.

### Risks, and the check that retires each

- **The model ignores the lists and names its own places or ids.** The validator drops them, so nothing false is marked,
  but the spoken line may still be wrong. Retired by checklist lines 2 and 3.
- **AI Influence invents a quest of its own.** Not vetoable (above). Retired, or not, by checklist line 2; if it happens,
  the fallback is a README line turning AI Influence's quests off.
- **`ReplyReceived` runs off the main thread.** It reads one immutable board and edits only its own list. Proven only by
  the user's play (no error mentions CalradiaWorldEngine.AII in the log).
- **`Npcs.Initialize` for a witness hero** makes AI Influence write that hero's data file earlier than it would. Read as
  harmless from the docs; not seen in a run.
- **A resident's id is assumed to be `scene_agent_<Agent.Index>`** (phase 1's open point). If it is not, the board finds
  no one, every action is unavailable, and nothing happens: it fails closed.

### Not built (cut or split, relay 12-02)

- `rent_bed` and inn prices: our inn rest is a dialogue flow of its own (WildDialogue); not wired to an action.
- Grudges and a valley that remembers you: medieval-research (R-150). Bandit toll and hailed on the road: things-todo-wild
  (R-147). The prisoner at the fire: siege-works. The abbey chronicler and the battle guard (`SetTeamAiCommand`): not in
  this lane's brief.
- `give_lead` only tells of jobs that already stand; it does not make an opening into a job early.

## Status (12-02): on, proven offline, the user's play checks it

- The one approved compat run, 20261202_170227, was void: its -Mode began with set: words, so the game took the first
  as the mode and ran the default custom battle. The runner now refuses that (claude/runner-mode-word-first).
- The user, 12-02: "Ai influence works fine I tested it". The relay: no re-run on the user's Player2 credits. The stub
  backend is cut (0.5 d, and AII 7.1.3 may force Player2).
- `compat_aiinfluence_bridge=1` in the profile. It is inert without AI Influence. Off line for players:
  `compat_aiinfluence_bridge=0`.
- Proof so far: AiiRulesTests (offline). The "Play vc16 + mods" build's load is the first time the bridge DLL loads in
  a game.

### Playtest checklist (the user's next play with AI Influence)

1. The log has "bridge: API 7 ready" (or the reason it stayed off), and no error mentions CalradiaWorldEngine.AII.
2. Talk to a villager or townsman in Sargot or a village near it, and ask "what is that building?". The answer names a
   real building you can see, or says none is there; it doesn't invent a granary.
3. Ask "what news?". The answer names the real village or town, and a recent event (a raid, a battle, a lord passing).
4. Walk away and come back to the same person. They keep one name.
5. While AI Influence speaks for someone, our voice pack doesn't also voice them: one voice per person.
6. No freeze over about a second when a line arrives. If there is one, note the time.

## Not checked

- No run with the bridge on (see Status). The API was read from the decompile in the audit scratch (`scratch_aii/modding`).
- Whether `NameGenerator` gives believable resident names in every culture.
- Whether AII honours "name only these places". This is a model behaviour; only run (b) tells.
- Whether the stalls are entirely AII's. Ours are not yet timed (the freeze probe does it).
- That AII's `PromptSubject.Id` for a resident is always `scene_agent_<Agent.Index>`. The audit saw two; the run confirms it.
