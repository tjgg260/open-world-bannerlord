# Handover: AI Influence phase 2 / Wave 1 (from r137-route-a, 2026-12-02 ~18:15)

The user, 12-02 ~19:0x, via the relay: "Yes go ahead with everything for ai influence and think of other things we can do".
Wave 1 of the ranked list (17.5 d) goes to the new session: `side-session-notes/local_9b0b4fe4-4c82-4b77-9f11-862587ed35b9/roadmap/aii_ideas/AII_IDEAS_RANKED.md`.
The idea study was written from the brief only, so check every
hook name against the real API (below) before building.

## Rules (hard)
- **SECURITY, the user's words:** "Use the user's existing AI Influence configuration as it stands: don't read, copy or log any key."
  Never open AII's settings or config JSON, MCM settings, or `world_info.json`/`economic_effects.json` contents.
- **No Player2 spend from us.** There are no runs that make AI Influence send requests. The user's own play is the live test, with a
  checklist each time. Runs that send no requests (`things_aiinfluence` with `compat_aii_test_talk=0`) are fine.
- **No LLM calls of our own** (memory no-llm-for-now).
- **Use only the official API** (`AIInfluence.Modding.dll`). No reflection into `AIInfluence.dll`: it is obfuscated and changes from
  build to build (BellumCivileAIIBridge does reflect, and that's what it does wrong).
- **Switches:** every feature behind a switch, default 0, offline-tested (`dotnet test tools/tests/CalradiaWorldEngine.Tests`,
  never beside a running game). Compile with `-p:ModuleName=scratch` only when no game is running.
- **Runner word order:** the mode word leads (`livingnew town_V1 1 set:... play:...`). The runner now refuses a `set:` first
  word (exit 9).

## Where things are
- **Bridge (R-158 phase 1).** Branch `claude/r-158-aii-bridge`, tip 760a8e26 (bridge ON in the profile). Doc:
  `tools/design/AII_BRIDGE.md`.
  - `CalradiaWorldEngine.AII/Bridge.cs` is the glue (the only code that references AIInfluence.Modding). It is loaded by
    `AiiFacts.TryStart` only when AII is loaded.
  - `src/Gameplay/Compat/AiiFacts.cs`: the facts layer, snapshot, events and voice owner.
  - `AiiRules.cs`: pure, tested in AiiRulesTests and AiiPersonTests.
  - Test word: `play:things_aiinfluence`.
- **Talk to everyone (1b).** Branch `claude/r-158-talk-all`, tip 45999c36 (bridge plus main merged at 9686d350). Switches
  `compat_aii_talk_all` and `compat_aii_person_memory` (0).
  - `AiiTalkHandler`: ApproachPlayer.
  - Stable person ids: `AiiRules.StablePersonId` / `StableKey`, given at OnAgentBuild.
  - Memory: `AiiRules.Remember` / `MemoryLine`, saved in `KnowledgeBehavior.People`.
  - Scratch build 0 errors; xUnit 2427/2427. No run.
  - Next for 1b: one no-request run, `livingnew town_V1 1 set:compat_aiinfluence_bridge=1 set:compat_aii_talk_all=1
    set:compat_aii_person_memory=1 play:things_aiinfluence`, with -ExtraModules
    "Bannerlord.ButterLib*Bannerlord.UIExtenderEx*Bannerlord.MBOptionScreen*AIInfluence". Talk arm off: no requests.
    Then the user's checklist (AII_BRIDGE.md).
- **Decompiles:**
  - The API, clean: `%TEMP%\claude\b77821817da8ed5a\d27e37c7-2989-4bb8-8e13-7ffd21f8c776\scratchpad\aii_dec\AIInfluence.Modding`.
    The scratchpad may be swept; re-decompile with `ilspycmd` from
    `Modules\AIInfluence\bin\Win64_Shipping_Client\AIInfluence.Modding.dll`.
  - Docs: `Modules\AIInfluence\MODDING_API_EN.md` and `TECHNICAL_GUIDE_EN.md`.

## The API surface, checked in the decompile (API 7, AIInfluenceApi.cs)
- **Prompt:**
  - `RegisterCharacterNotes(modId, Func<PromptSubject,string>)`, where PromptSubject has Id, Name, IsHero, CharacterId,
    CultureId, IsFemale, IsChild.
  - `RegisterTurnContext(modId, Func<PromptTurn,string>)`, where PromptTurn has Speaker, Kind (TalkKind incl. Remote,
    Letter), InScene, PlayerPresent, SettlementId, ParticipantHeroIds.
  - `SetWorldRules(modId, string)`.
- **Actions:** `Actions.Register(modId, ModAction)` and `Actions.QueueForNextReply(modId, speakerId, command)`. Read ModAction's
  shape in the decompile before designing point_the_way, mark_place, give_lead and offer_work.
- **Scene:** `ApproachPlayer(modId, personId, situation)` (situation 600 chars max), `StartNpcTalk(modId, personId, otherId,
  purpose)`, `SubmitPlayerLine(modId, text)`, `SubmitPlayerAct(modId, act)`.
- **Events:**
  - `NpcSpoke` / `NpcLineApplied` (NpcLine: SpeakerId, SpeakerName, SpeakerIsHero, Text, AddressedId, ListenerHeroIds, Place,
    PlayerPresent, SettlementId, Actions);
  - `PlayerSpoke` (PlayerLine: Text, AddressedId, ListenerHeroIds, Place, SettlementId);
  - `ReplyReceived` (off the main thread);
  - `BecameHero` (PromotionInfo OldId, HeroId, Name, SettlementId);
  - `RequestStarted` / `RequestFinished`.
- **Npcs:** `Get`, `Initialize`, `AddHistoryNote`, `AdjustTrust`, `SendLetter`… all take a hero id. `RegisterIdResolver` is for
  renamed heroes only.
- **Check before use (named in the relay's brief, not yet seen by me in the decompile):** `World.ReportLocalNews`, and the
  "veto" hook (AII's attack opening our fight).
- **Missing from the API:** setting a resident's name, per-person TTS, registering a custom person. A resident's memory in AII
  lasts one scene; ours is now kept by 1b.
- **Ids:** residents are `scene_agent_N`, and N is assumed to be Agent.Index (not proven; the literal is encrypted).

## Split out to other owners (relay 12-02)
- Grudges and gratitude, and a valley that remembers you: medieval-research (with R-150 deeds).
- Bandit toll at the ford, and hailed on the road: things-todo-wild (R-147).
- The prisoner at the fire: siege-works (the battle report and camp).
- Wave 2 waits on measuring AII's own 250-450 ms freezes from the user's play logs. Wave 3 waits on R-146 and R-160 shipping.

## Other open work of r137-route-a (stays with this session or the relay)
- **R-160 living letters:** branch `claude/r-160-living-letters`, tip bda93019. The bearer party step-1 run is queued (ticket
  20261202175200187_78592, builds frozen worktree `.claude/worktrees/r160-run`, output `%TEMP%\cwe_r160_step1_run.txt`).
- **R-137 fell_tree exit fix:** f215fc2a (`claude/r-137-fell-exit`), with coordinator-3 for the batch.
- **Runner guard:** merged on main (585b2ce7).
