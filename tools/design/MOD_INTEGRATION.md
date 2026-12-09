# Mod integration: Bellum Civile, Banner Kings Redux, Lowborn (2026-11-01)

The user asked whether to integrate these or build our own, for an emergent story of claimants, pretenders and new kingdoms.
No game was launched. Everything here is read from the DLLs and from `origin/main`, against the installed v1.5.5 assemblies.

**Do not load `AIInfluence` or `BellumCivileAIIBridge` in any test.** The module list on the command line keeps them out, as
long as nobody names them. (Banner Kings' `SubModule.xml` lists `AIInfluence` as optional, load-after; that doesn't pull it in.)

## The answer

**Build the politics ourselves; don't integrate Bellum or Banner Kings. Lowborn can run alongside us, with a one-line bridge,
if the user wants its recruitment rules.** Bellum Civile has the right design, but this build can't start a campaign on v1.5.5,
and we can't repair that from outside. This means `WORLD_STORY.md`'s step 3 is blocked and its step 4, the claim layer, is live.

| Mod | Verdict | Top three reasons |
|---|---|---|
| **Bellum Civile v1.1.8** | **Inspiration only for now.** Re-run the offline gate on any new build; if it passes, run with a small bridge (mostly written: `BellumWorldEvents`) | 1. `CivilWarDiplomacyModel` won't load on v1.5.5, so `OnGameStart` throws at every campaign start. 2. Every kingdom-creating path calls a removed `InitializeKingdom`, reached from daily ticks. 3. Harmony can't patch the broken methods, so a bridge can't repair them: only an author's rebuild can |
| **Banner Kings Redux v1.9.10.24** | **Leave out** | 1. Won't start on v1.5.5: 18 missing game members, the first in `OnGameStart`. 2. `BetterEconomy` is a hard requirement in code, and it also fails on v1.5.5. 3. Its core windows (population, estates, titles) hang off `MapScreen`, and it replaces 20 models and disables native behaviours. Scale risk: O(parties²) hourly |
| **Lowborn v0.4.4** | **Run alongside, small bridge, after its test** | 1. All 6 patches apply; the one missing member is only reached from a tooltip. 2. Its UI needs no map, and only Harmony is required. 3. It fits "you're a small part", though it's a recruitment-and-titles mod, not a commoner start, and it does nothing for the story |

**Don't combine Bellum and Banner Kings.** They share 10 patch targets, including election, succession and vote logic. All three
mods postfix `Hero.get_Name` to add titles, so any two together would double them.

## How this was checked

- **`HarmonyCheck.exe <copy of the DLL> --foreign out.tsv`** is a new mode in `tools/harmonycheck/Foreign.cs`. Run on copies in
  the scratchpad, it does four things. Every call, field and type reference into the game is resolved by Cecil against v1.5.5.
  Every class is loaded by the real CLR, and overrides with no base are found. Each `[HarmonyPatch]` class goes through the real
  `PatchClassProcessor` with the game's own 0Harmony, so `Prepare`, `TargetMethod` and transpilers all run. Constant by-name
  lookups are evaluated.
- **Run-time repair** was tested in a throwaway program, using real Harmony on a copy of Bellum's DLL.
- **The code** was decompiled with `ilspycmd` to the scratchpad (not in this repo; nothing copied). Two study agents read Bellum
  and Banner Kings; I read Lowborn and spot-checked what the verdicts rest on.
- **Our side:** the `harmonycheck` report of 2026-10-31 16:15 (1,137 targets), checked against the patches added since, up to `origin/main` today.
  I did not rebuild it: the compile lock asks for 5 GB free, and a game test held the machine at 1.7 GB.

Marks: **[V]** verified by a tool run or by reading the v1.5.5 decompile myself. **[R]** read from the mod's code by a study
agent, not re-checked line by line. **[I]** inferred, not run.

| Offline results [V] | Bellum Civile | Banner Kings | Lowborn |
|---|---|---|---|
| `[HarmonyPatch]` classes | 106 | 238 | 6 |
| Applied on v1.5.5 | 95 | 215 | 6 |
| Skipped: another mod absent, by its own check | 6 (Diplomacy) | 11 (Economy Overhaul and others) | 0 |
| **Broken on v1.5.5** | **3** | **11** | **0** |
| Also failed, only because an optional mod is absent | 2 (Diplomacy-only) | 1 (`BetterEconomy` attribute) | 0 |
| Applied, but a parameter doesn't fit | 0 | 1 | 0 |
| Game references checked / missing | 28,349 / **8** | 46,691 / **18** | 1,331 / **1** |
| Classes the CLR won't load | **1** | 0 | 0 |
| Overrides whose base is gone | 2 | 1 | 0 |
| By-name lookups finding nothing | 43 (8 name Diplomacy) | 15 (most name optional mods) | 0 |
| Shared Harmony targets with ours | **2** | **6** | **0** |
| Models replaced that we also replace | 0 | 0 | 0 |

We add no models: `AddModel` appears nowhere in our source [V]. We do patch `Default*` models, which matters when a mod swaps one out.

## 1. Bellum Civile v1.1.8

### What it really does [R]

A complete political simulation, and the AI runs all of it with no player. There are 42 behaviours and no `RemoveBehavior`:
native proposals are suppressed by patches instead.

- **Claims.** `FeudalTitleBehavior.RegisterClaim`, sourced from title transfer, usurpation, confiscation, partition, dowry,
  fabrication, royalist acclamation and feud outcomes.
- **Pressing them.** `FeudalPoliticalOptionsBehavior.OnDailyTick` runs at most 5 clans a day, which may start a feud (score at
  least 75, chance 20-65 %). Pressure rises to `PetitionReady`, the ruler judges, and defiance leads to `TryStartFeudWar`:
  temporary realms `bc_feud_*_claimant` and `_holder` fight, the title transfers, and the temporary realms are destroyed.
- **Succession and gender.** `DynamicSuccessionModel` with `succession_config.xml` types 0-9 (1-3 male-first, 7 gender-blind).
  `KingSelectionAIPatch` replaces native candidates and support. `PartitionSuccessionBehavior` splits fiefs to cadet clans.
- **Civil war.** Four court parties (ideologies) with moods. Rebellion score reaches 100 in `IdeologyBehavior`, a faction forms,
  `FactionObject.DailyTick` raises `Discontent` to `RebellionThreshold`, then `TriggerUltimatum`. An AI ruler accepts by a roll,
  and always refuses weaker rebels. Other routes: grand coalition, expelled lords, treason.
- **Rebel kingdoms.** `RefuseDemandsAndRebel`: `Kingdom.CreateKingdom(parent + "_rebels_" + leader)`, `InitializeKingdom`, clans
  moved, `DeclareWarAction`, a 30-day lock. Sides come from `CivilWarSolidarityHelper.RallyAiSupporters`.
- **Ending.** `WarScoreBehavior` at +/-100 calls `ResolveTerminalConflict`: rebel victory (independence, abdication, install a
  ruler, fief), loyalist victory, white peace with merge-back, parent collapse, or a treaty.
- **Council.** Not a body: `HoldFactionMeeting` every 14 days plus up to 22, and delayed votes with bribes. Crown authority is
  inert (only a cheat sets it).
- **Only the player can:** answer tribunals and court inquiries, use the kingdom-tab actions, draft a peace parley. The AI needs none of them.

It fights through native party AI against real kingdoms, with no extra war AI [I]. **It's what the user asked for.**

### Which game version [V]

Assemblies carry no game version. It's a net472 build against 0Harmony 2.2.2, MCMv5 5.11.4, UIExtender 2.13.2. It references
members v1.5.5 no longer has, so it was built for an earlier API: v1.4.x [I], which the mod audit skill names as the previous
target. A study agent read the same gaps in the v1.5.6 code backup: moving forward won't help [R].

**Broken patches (3):** `BellumGeneratedKingdomAdjectivePatch` (`FactionHelper.GetAdjectiveForFaction` is gone),
`ClientLiberationDecisionAvailabilityPatch` (`DeclareWarDecision` has no `CanMakeDecision` of its own now: only the base has it,
as `CanMakeDecision(out TextObject, bool)`), `GrantFiefDeliberationPatch` (a compiler-generated closure it targets is gone).

**What actually stops it:**

| Missing on v1.5.5 | v1.5.5 has | Reached from | Effect |
|---|---|---|---|
| `DiplomacyModel.GetEffectiveRelationChange` unimplemented in `CivilWarDiplomacyModel` | abstract, must be implemented | `SubModule.OnGameStart`, no try/catch | **`TypeLoadException` at every campaign start.** The 42 behaviours are never added, later submodules are skipped [R] |
| `Kingdom.InitializeKingdom` (10 args) | adds `uint? primaryBannerColor, secondaryBannerColor` | 9 callers, including `TriggerUltimatum`'s path from `FactionManagerBehavior.OnDailyTick` and `ClaimFeudWarBehavior.TryStartFeudWar` | Every civil war and feud war throws, then again daily, as `Discontent` stays at the trigger [R] |
| `MobileParty.HasPerk(PerkObject, bool)`, `PerkHelper.AddPerkBonusForParty` | `HasPerk(perk, out Hero, bool)` | `ApplyVanillaPerkModifiers`, daily hero tick once a hero is retained under a treaty | Throws daily for each one [R] |
| `Kingdom.EncyclopediaTitle` | gone | Hierarchy tab, peace parley | Crash on opening [I] |
| `TooltipProperty` ctor | signature changed | 24 UI sites; eager on every encyclopedia hero page and `FactionsWindowVM` | Throws in those screens [R] |

Also: `SettlementClaimantDecision._settlement` and `.Capturer` and five `StanceLink` lookups find nothing, so fief votes and
ruler controversy lose those readings without an error.

**Can a bridge repair it? No [V].** On a copy, a transpiler, a prefix and a finalizer each failed on `SubModule.OnGameStart`
(`TypeLoadException`) and on `RefuseDemandsAndRebel`, `CreateTemporaryFeudKingdom` and `ApplyVanillaPerkModifiers`
(`MissingMethodException`). Harmony reads the method's IL first, and resolving the bad token throws. The only fix inside the
binary is a rewritten DLL, which the working assumption rules out. A rebuild has to come from its author.

### Conflicts with ours

**Shared targets: 2 [V].** Both can coexist.

| Target | Bellum | Ours | Result |
|---|---|---|---|
| `CampaignInformationManager.NewMapNoticeAdded` | prefix `SuppressTemporaryKingdomDestroyedMapNoticePatch` | prefix `PlayerNews.MapNoticePrefix` (holds informational notices for news) | Either can skip it; harmless. Its temporary-realm filter runs first or second, by load order |
| `EncyclopediaHeroPageVM.Refresh` | postfix `EncyclopediaHeroRelationThresholdPatch` (only with its conditional patch) | postfix `LastingWounds.EncyclopediaPostfix` | Independent |

**Models [R]:** wraps Diplomacy, SettlementLoyalty, ClanFinance and ClanPolitics, so our `DefaultDiplomacyModel.GetEffectiveRelationChange`
postfix keeps running through `base`. Subclasses `DefaultArmyManagementCalculationModel` (our `CanPlayerCreateArmy` prefix: it would
need checking that it isn't overridden), plus heir selection and marriage.

**Our own systems:** `Gameplay/Alive/ProclamationsBehavior`, `Knowledge/PlayerNews`, `KingdomClan/KingdomLayer`, `Couriers` and
`WorldStory/NativeWorldEvents` all read native events, which Bellum uses for wars and clan moves, so they'd keep working. Exception:
**`Kingdom.CreateKingdom` doesn't fire `KingdomCreatedEvent` [V]**: only `KingdomManager` does. `WORLD_STORY.md` section 2 says native
events hear Bellum's new realm. They hear the war and the clan moves, but `NativeWorldEvents.OnKingdomCreated` would not fire, so
no `KingdomRose` line. Worth knowing for our claim layer too.

### Does its UI reach the player? [R]

**Almost all of it: only 3 surfaces of about 44 are map-bound (conversation lines aside).**

| Class | Count | What |
|---|---|---|
| Screen or inquiry over a mission | 38 inquiries, parley, 2 kingdom tabs | Inquiries are a global layer. We've proved one over the world (`AutoTestPlay` "Test pop-up") and `BeforeCampaignTick` holds time for any active inquiry [V]. Kingdom tabs come through UIExtender on the native screen we push. 24 inquiries come from ticks and pass `pauseGameActiveState: true`; what that does to our mission is **unknown** |
| Needs the map | 3, plus 1 filter | `GauntletWarScoreMapWidget` (attaches only with `MapState` active; for us never, costing one check a frame); `KingdomVoteNotificationItemVM` patches (may work through our `NoticeView`, which hosts the map's notification view model [I]); heir-popup mixin (our `FamilyPopups` replaces that popup) |
| Game menu | 0 | |
| Conversation | 151 lines in 7 behaviours | Native `ConversationManager`, which our world uses [V] |

Wrinkle: `PeaceParleyInterface` calls `SetTimeSpeed(0)`; `BeforeCampaignTick` puts it back to play the next frame unless something
holds time [V]. `MCM` and `UIExtender` must also load on v1.5.5, alongside us; neither has been tried.

### Cost [R]

46 tick listeners: 29 daily, 2 daily-hero, 1 daily-clan, 5 hourly, 5 weekly, 4 per-frame (null checks, `TryAddMapView`). No
O(heroes²) sweep: `DynamicRelationBehavior` is lazy and cached. Worst: `RepairPartitionCadetParties`, hourly, `MobileParty.All.ToList()`;
O(K²) over kingdoms; O(clans) daily. Hot patches: `GetHeroRelation` prefix and postfix, and `Hero.get_Name` postfix (allocates, with an
unlocked static cache). Whether those run on our workers isn't traced.

**Fatal risk: 42 of 46 listeners have no try/catch.** See [What a throw does](#what-a-throw-in-a-tick-does-here).

**Save:** base id 8456123, 198 `SyncData` calls, plain ids in records. It changes native state: new kingdoms and clans, fief owners,
raw relations. Hero titles are runtime only. Removing it should leave rebel realms as ordinary kingdoms at war, with no reunification,
and lose baseline relations [I]; not tested.

## 2. Banner Kings Redux v1.9.10.24

### What it really does [R]

A total overhaul, about 118k lines: models, patches and UI 54.6k; populations and estates 10.6k; diplomacy and groups 9.5k; titles,
contracts, succession 8.7k; religion 7.2k; court 4.6k; shipping 4.2k; caravans 2.9k; education 2.8k; goals 2.3k; marriage 2.1k;
mercenary, gentry, innovations, feasts, crime the rest. Some is stubs: schemes (no behaviour), invasions (never registered), dynasties.

- **Populations:** per-settlement classes and estates. No off switch. **Religion:** off by default, moving to a separate mod.
- **AI rebels exist.** `KingdomDiplomacy.Update` forms radical groups (`Pretender`, `Secession`, `RepublicanMovement`,
  `ImperialRestoration`); radicalism rises 0.01 a day at 50 % group power; a refused demand calls `TriggerRevolt` and
  `RebellionActions.CreateRebelKingdom`; a conceded one applies `ChangeRulingClanAction` or a peaceful secession.
  `MakeRebelKingdom` in the clan tick is dead logic. **Founding a kingdom or empire is player-only.**
- **Living Economy is really required, despite `optional="true"` [V for the line, R for the rest].** `Main.OnSubModuleLoad` assigns
  `BetterEconomySettings.BannerKingsCompatibilityMode` directly, so a missing assembly throws at method entry and the inner `try` can't
  catch it: the game dies at launch. `BetterEconomyBridge` has 185 hard references, reached daily.
- **And `BetterEconomy` v1.4.5 fails too [V]:** `BEE_PartySpeedModel` won't load (`GetSkeletalCrewCount` unimplemented).

### Which game version [V]

net48 (file version 1.9.2.0), 0Harmony 2.2.2. **Broken patches (11):** `ClanPartyItemVM.UpdateProperties` (now abstract),
`KingdomTruceItemVM.RefreshValues` (gone), `TroopRoster.AddToCounts` (parameter renamed), `MbEvent<Clan>.Invoke`, four
`AiDecisionTracePatches` (parameter names), `KingdomDiplomacyVM.CalculateWarSupport` (return type), two
`VanillaModelTweakPatches` (`CalculateInfluenceGain`, `SimulateHit`). `SetSailAtPosition`'s postfix takes `Vec2` for a `CampaignVec2`.

**What stops it**, in the order the game hits it [R]:

| Missing | Path | Effect |
|---|---|---|
| `PerkObject.Initialize` | `Main.OnGameStart` → `BKPerks.Initialize`, unguarded | **Every campaign start fails** |
| `OnCharacterCreationIsOverEvent` (now `IMbEvent<int>`) | `RegisterEvents` of 8 behaviours | Game start fails; `CampaignBehaviorManager.RegisterEvents` has no try |
| `MobileParty.SetPartyObjective` | `BKDiplomacyBehavior.TickKingdoms`, on load and daily | All its diplomacy |
| `KingdomManager.CreateKingdom`, `Kingdom.InitializeKingdom` | `MakeRebelKingdom`, every clan's daily tick | Fails at entry on day 1, though its body would have returned early |
| `HasPerk`, `PerkHelper.*` | Wage, construction, loyalty models, hiring price | Native daily paths [I] |
| `HeroDeveloper.InitializeHeroDeveloper`, `ExecutionRelationModel`, `ChangeKingdomName`, `RemoveGlobalLayer`, `TooltipProperty` | Gentry spawn, sentencing, founding an empire, every game end, all tooltips | Crash on use |

### Conflicts with ours

**Shared targets: 6 [V].** Five are model postfixes that stack, but `CalculateFinalSpeed` matters: ours has three postfixes (our road
and walking speeds), so its education and terrain bonus would change what the world's parties do.

| Target | Banner Kings | Ours |
|---|---|---|
| `FoodConsumptionBehavior.MakeFoodConsumption` | prefix | prefix `BaggagePatches` (main party only) |
| `VassalAndMercenaryOfferCampaignBehavior.CreateMercenaryOffer` | prefix (can skip the offer) | postfix `KingdomLayer.MercenaryOfferPostfix` |
| `DefaultMapTrackModel.GetTrackLife` | postfix | postfix `PortagePatches` |
| `DefaultMapVisibilityModel.GetPartySpottingRange` | postfix | postfix `ModelPatches`, `Torches` |
| `DefaultPartyMoraleModel.GetEffectivePartyMorale` | postfix | postfix `ModelPatches` |
| `DefaultPartySpeedCalculatingModel.CalculateFinalSpeed` | postfix | postfix `ModelPatches`, `RoadSpeed`, `PortagePatches` |

**Models:** 24 `AddModel` calls, 20 active with `BetterEconomy`. Its food, prosperity, tax, wage, garrison and army models replace
what our economy and party systems sit on. Any of our `Default*` patches is bypassed if its model doesn't call `base` [I].

**Behaviours:** 60, 55 active. It disables native ones by Harmony prefix: `CaravansCampaignBehavior`, plus prefixes on food, villager,
item consumption, workshop and governor ticks [R]. Our `Alive` market and caravan work reads those native systems.

**Overlap:** titles and courts duplicate `KingdomClan/KingdomCourt`, `Society/Law` and much of `Alive`.

### Does its UI reach the player? [R]

**Partly, and not the part that matters.** No hotkeys.

| Class | Count | What |
|---|---|---|
| Over a mission | 165 inquiries, mixins on native screens | Kingdom (Court, Realm, Laws, Groups, Career), Clan estates, CharacterDeveloper (education, faith, decisions), TownManagement, Encyclopedia: reachable |
| Map only | 5 surfaces | **`BannerKingsMapView` and `BannerKingsScreen` call `MapScreen.Instance.AddLayer` for all its own windows** [V]: population, estates, titles, cultures, guilds, village projects, marriage. `MapScreen` sits under our mission, so they'd open invisibly [I]. Also map-info patches, 3 notices |
| Game menu | 11 menus, 42 options | Mostly `BKSettlementActions`. Our settlement-menu key shows the unseen visit menu, so these are reachable, but they open the map-hosted windows |
| Conversation | 157 lines | Fine |

The custom campaign start also needs `MapScreen`, and starts are seeded only there.

### Cost [R]

73 tick subscriptions; 49 with no catch. **`BKAIVisitSettlementBehavior.AiHourlyTickImpl` loops `MobileParty.All` per eligible party:
O(parties²) hourly.** `KingdomDiplomacy.Update` daily per kingdom is O(heroes × groups) plus O(radical groups × clans²). Always-on
diagnostics: `TraceVanillaDailyTickParty` (66 native methods, builds a string per call), and `BKDiagnostics` hooks `FirstChanceException`
for the whole process, reading a stack trace each time, which is bad for us, as exceptions are part of how we guard systems.
`UpdateAgentStats` and `GetEffectiveMaxHealth` run per agent in our mission.

**Save:** base id 82818189, 137 classes. It puts objects in native data (7 `PartyComponent`s, 8 `KingdomDecision` types, buildings,
perks, skills, troops, items). **Removing it isn't safe** [I]. A new game is strongly advised.

## 3. Lowborn v0.4.4

### What it really does [V, read in full]

**There's no commoner start.** No character creation code exists. It's three things:

- **Recruitment limits, for the player only.** `LeviesRulesVolunteerModel : DefaultVolunteerModel`; AI goes straight to the base.
  From a notable: own fief, all slots; valid mercenary contract, a little; otherwise `-1` unless clan tier is at least 2, relation
  at least 5, and same `MapFaction` (so an unaligned player gets none), scaled by title. So a new player gets no volunteers until
  they've risen. Alternatives: buy prisoners from ransom brokers (20 each, gold at least 100), or negotiate
  `MercenaryRecruitmentContractQuest` with a lord, if already a mercenary or noble.
- **Titles.** Eight ranks across 7 cultures (56 names), from clan facts: fiefs, tier, ruler, heir. `TitleService.DailyUpdate` runs for
  every hero: pending grants, then promotion or demotion with influence and renown. `Hero.get_Name` postfix shows the title.
- **Party size for all parties with a hero leader:** +10 to +100 by rank. This changes AI armies and so our agent counts and big battles.

**Does it fit "you're a small part"? Yes for the player's rise, no for the world.** It makes you nobody and makes rank visible, but
creates no politics or claims. Titles just follow what the clan holds. It's a fine companion to our claim layer, not a substitute.

### Which game version [V]

net472, 0Harmony 2.3.3; `Lowborn.dll` dated 2026-03-04, so an earlier API [I]. **All 6 patches apply.** One missing reference: the
`TooltipProperty` ctor, used only in `HeroRecruitmentService`, which runs from `RecruitVolunteerTipsPatch` when hovering a **locked**
slot. Under Lowborn, most slots are locked. An exception in that hover handler likely crashes [I].

### Conflicts with ours

**Shared targets: 0 [V].** Its six: `Hero.get_Name`, `Hero.SetHeroEncyclopediaTextAndLinks`, `EncyclopediaHeroPageVM.RefreshValues`,
`MissionConversationVM.set_CurrentCharacterNameLbl`, `PartyBase.get_PartySizeLimit`, `RecruitVolunteerTroopVM.ExecuteBeginHint`.

Lowborn subclasses `DefaultVolunteerModel`, which we don't patch. `RecruitmentCampaignBehavior` and `HeroHelper` read the model
natively, and `Gameplay/People/Recruitment.cs` hosts the native `RecruitmentVM`, so the limits should
apply over the world [I]. `Recruitment.CanRecruitFromSpeaker` doesn't check them: our line still offers recruiting and the popup shows it locked.

### Does its UI reach the player? [V]

**All of it, in normal play.** Two inquiries (title granted, mercenary contract), dialogue lines at `lord_talk_speak_diplomacy_2` and
`ransom_broker_talk`, a quest, an encyclopedia postfix, and the recruitment tooltip. Nothing map-bound: `CampaignMapConversation` is
only reached by the debug command `lowborn.title_pressure`; `TitlePressureDialogueStarter` never opens it. `TimeControlMode = Stop`
on a grant is overwritten by our context the next frame.

### Cost [V for the code, I for the numbers]

One daily-hero listener: `GetTitleForClan`, a LINQ over 56 titles with lambdas, about 12k condition checks a day at 1,500 heroes, spread
over the day by the native ticker. No per-frame hook. **The real cost is `Hero.get_Name`:** a dictionary lookup by string id, a LINQ `FirstOrDefault` and a
new `TextObject` on every read. Also, `HeroTitleRepository.Get` inserts into a plain `Dictionary` on first read; a read from a worker
thread could corrupt it. Check `Hero.Name` is never read on workers: some of our mission callbacks run there (`OnAgentRemoved`, for one).

**Throw holes in the daily tick (no try/catch):** `hero.Clan.Name` in `FinalizeGrant` and `HandlePressure` if a hero with a pending
or pressured title loses their clan; a null grantor when `kingdom.Leader` is null. Rare, and bounded: see the next section.

**Save:** base id 510001, classes 10031-10038. No clash with ours (3,141,000-3,143,000) or the others'. Plain data keyed by string id;
`clan.IsNoble = true` remains. Removing it should survive except with an active contract quest, a saved custom `QuestBase` [I]; test it.

## What a throw in a tick does here

Verified against v1.5.5. The brief asked about silent stops; here it's different and worse.

- **Daily events [V]:** `Campaign.DailyTick` is an `MBCampaignEvent`, and its `CheckUpdate` is `while (NextTriggerTime.IsPast) { RunHandlers(now); NextTriggerTime += period; }`.
  A handler that throws never advances the time. **So the whole daily tick retries every campaign tick**: every listener before the
  thrower runs again, every frame, and those after it never run. Our module loads last, so ours would likely be the ones starved [I].
- **Per-entity daily ticks (hero, clan, party, settlement) [V]:** `PeriodicTickSome` advances `Index` first, so the next frame moves on.
  One entity's later listeners are lost; bounded.
- **Our catch [V]:** `CampaignTicker.TickFailed` (`LivingWorld.cs`) logs `campaign tick failed (xN...)`, keeps counting, and backs off
  5 s per burst. **So it isn't silent here**, but the campaign stays broken. `SystemGuard` protects only our module.
- **Protecting a working foreign mod:** a finalizer on its listener works when that method itself has no bad reference. Worth doing
  for any mod that passes the gate.

## 4. Build or integrate: what to do

1. **Go to `WORLD_STORY.md` step 4 now.** The claim layer (its section 3, about 800 lines, one `IWorldPolitics`) doesn't depend on any
   of these, and would be off when Bellum is readable. Bellum's design is good inspiration, in ideas only: court parties feeding
   discontent, an ultimatum before war, a temporary realm per feud, a war score that ends conflicts, and resolution by outcome type.
   Use `Kingdom.CreateKingdom` plus v1.5.5's `InitializeKingdom`, and **emit `KingdomRose` ourselves**.
2. **Keep `BellumWorldEvents`.** It's correct against the v1.1.8 metadata [V: every name below exists] and off without the assembly.
3. **Watch for a v1.5 build of Bellum.** v1.5.5 is a beta branch here. Authors likely update when it goes stable [I]. The user could ask
   the author; that, and any licensing, is the user's call. The moment a build appears, run the gate.
4. **Lowborn is the user's call on feel:** try it after batch A, with the bridge. It adds a hard early game on top of ours.
5. **Don't spend on Banner Kings.** It overlaps our economy, parties and courts, and most of its value is on the screens we don't show.

## 5. Bridges

### Lowborn: one line

```csharp
// Behind a switch, after Lowborn has patched (GameplayHost.ApplyPatches runs later if our module loads last).
h.Unpatch(AccessTools.Method(typeof(RecruitVolunteerTroopVM), "ExecuteBeginHint"), HarmonyPatchType.Postfix, "lowborn.module");
```

Native's own hint comes back, naming the relation needed. Add a finalizer on `TitleService.DailyUpdate` (found by name, no reference) for
the rare throw. If Bellum ever joins it, also unpatch Lowborn's `Hero.get_Name` postfix, so titles aren't doubled.

### Bellum into the chronicle (if a working build appears)

`Gameplay/WorldStory/BellumWorldEvents.cs` (merged) already reads factions, by reflection with no reference: daily, diff, emit. It needs
two additions, and neither needs new event plumbing: claims and feuds, and a `KingdomRose` for its realms.

All names below verified present and public on v1.1.8's decompile [V]. Bellum has **no events of its own** [R]: poll daily, diff by id.

| What | Reach it through | Read |
|---|---|---|
| Factions | `BellumCivile.Behaviors.FactionManagerBehavior.Instance`; `GetFactionsInKingdom(Kingdom)`, `GetRebelFaction(Clan)`, `GetFactionByRebelKingdom(Kingdom)` | `BellumCivile.FactionObject`: `Name` (string), `ParentKingdom`, `Leader` (Clan), `Members`, `Type` (`FactionType`), `Discontent`, `IsCivilWarActive()`, `GetRebelKingdom()` |
| Wars | `WarScoreBehavior` (no `Instance`) `.GetActiveWars()`, `GetTrackedWars()` | `WarScoreRecord`: `WarKey`, `AttackerKingdomId`, `DefenderKingdomId`, `StartedDay`, `EndedDay`, `Score`, `IsActive`, `ConflictType` (`ForeignWar`, `CivilWar`, `ClaimFeud`), `ContextId`, `Events` |
| Feuds | `ClaimFeudBehavior` (no `Instance`) `.GetActiveFeuds()`, `GetVisibleFeuds(Kingdom)` | `ClaimFeudRecord`: `RecordId`, `ParentKingdomId`, `ClaimantClanId`, `HolderClanId`, `TargetTitleId`, `ClaimStrength`, `State` (`ClaimFeudState`), `Pressure`, `StartedDay`, `Judgment`, `DebugReason` |
| Feud wars | `ClaimFeudWarBehavior` (no `Instance`) `.GetActiveWars()`, `IsTemporaryFeudKingdom(Kingdom)` | `ClaimFeudWarRecord`: `WarId`, `FeudRecordId`, `ParentKingdomId`, `ClaimantKingdomId`, `HolderKingdomId`, `TargetTitleId`, `IsActive`, `PendingResolutionOutcome` |
| Claims | `FeudalTitleBehavior.Instance`; `GetAllClaims()`, `GetActiveClaimsByClan(Clan)`, `GetTitle(id)` | `FeudalClaimRecord`: `ClaimId`, `ClaimantClanId`, `TargetTitleId`, `Strength`, `Source`, `CreatedDay`, `ExpiresDay`, `IsActive` |
| Succession | `DynasticHeirBehavior.Instance`; `GetDynasticHeir(Kingdom)`, `GetDynasticSuccessionCandidate(Kingdom)`, `IsUsurper(Kingdom)` | `DynasticSuccessionStateRecord`: `KingdomId`, `RightfulDynastyClanId`, `HeirHeroId`, `ClaimCarrierClanId`, `Source` |

How a third party finds the ones with no `Instance`:

```csharp
// Sketch, added to BellumWorldEvents. Same rules as its Bind(): anything missing turns the source off with one log line.
Type feuds = _asm.GetType("BellumCivile.Behaviors.ClaimFeudBehavior");
object Behaviour(Type t) => Campaign.Current.CampaignBehaviorManager.GetBehaviors<CampaignBehaviorBase>().FirstOrDefault(b => t.IsInstanceOfType(b));

// In DailyPoll, a second diff next to the faction one (records are public; members are read by name):
foreach (object r in (IEnumerable)feuds.GetMethod("GetActiveFeuds").Invoke(Behaviour(feuds), null))
{
    string id = Read<string>(r, "RecordId"), state = Read<object>(r, "State")?.ToString();
    if (seen.TryGetValue("feud|" + id, out string was) && was == state) continue;
    seen["feud|" + id] = state;
    Clan claimant = Clan.FindFirst(c => c.StringId == Read<string>(r, "ClaimantClanId"));
    _emit(new WorldEvent(state == "WarActive" ? WorldEventKind.CivilWarBegan : WorldEventKind.FactionFormed, 2) { Source = "bellum", Detail = "claim:" + state }
        .WithHero(claimant?.Leader).WithClan(claimant));
}

// A realm it made, which KingdomCreatedEvent never reports: a daily diff of Kingdom.All.
foreach (Kingdom k in Kingdom.All.Where(k => (k.StringId.Contains("_rebels_") || k.StringId.Contains("_indep_")) && _realmsSeen.Add(k.StringId)))
    _emit(new WorldEvent(WorldEventKind.KingdomRose, 2) { Source = "bellum" }.WithKingdom(k).WithHero(k.Leader));
```

`bc_feud_*` realms are temporary; leave them out of `KingdomRose` and tell the feud instead. `Read<T>` is a small cached
`GetProperty`-then-`GetValue` helper. `FactionObject` ending has no public outcome: `RebellionSummaryOutcome` has no getter, so tell
the end from `WarDeclared`, `MakePeace`, `KingdomDestroyedEvent`, `OnClanChangedKingdomEvent`, `RulingClanChanged`, as the source does now.

## 6. The tests

### The gate, offline, before any launch

```
dotnet build tools/harmonycheck -c Release -o <scratch>\hc
copy the mod's bin\Win64_Shipping_Client\*.dll to <scratch>\copies\<mod>\
<scratch>\hc\HarmonyCheck.exe <scratch>\copies\<mod>\<Mod>.dll --foreign <scratch>\foreign_<mod>.tsv
```

**Pass: no `TYPELOAD` line, and no `MISSREF` reached from start-up or a tick.** Today Bellum and Banner Kings fail, Lowborn passes. **So
no launch is requested for Bellum or Banner Kings:** a real CLR already gave the same answer a load would, and a crash costs 0.7 GB of dumps.

### Rules for every batch

- Through the perf lane, with `tools/run_autotest.ps1` (from this branch once merged), one game at a time, under 15 minutes.
- **`-Module CalradiaWorldEnginePairs`:** the module copy, its own DLL and log, `battle_settings.txt` copied from live, as `run_pairs.ps1` does.
- **`-ExtraModules`** puts mods on the `_MODULES_` command line. The launcher's list isn't touched.
- **`-LeaveEngineConfig`:** without it, the runner writes `safely_exited` and the shader key to the user's `engine_config.txt`.
  With it, nothing is written. It refuses to start unless `keep_shader_cache_on_module_change = 1`, which it is today [V], since a new
  module set otherwise wipes the shader cache. A Safe Mode prompt is answered No, as usual.
- **Saves:** `livingnew` starts a new campaign; don't include `save` or `saveload`, except where stated. `story:save` makes and deletes its own.
- **Files a mod writes on its own:** Lowborn logs to `Modules\Lowborn\Logs\Lowborn.log`, a folder already there.
- Never name `AIInfluence` or `BellumCivileAIIBridge`.

### Batch A: Lowborn, does the campaign hold (about 10 min). **This is the request.**

```powershell
& .\tools\run_autotest.ps1 -Naval -LeaveEngineConfig -Module CalradiaWorldEnginePairs -Project <worktree>\CalradiaWorldEngine\CalradiaWorldEngine.csproj `
  -ExtraModules Lowborn -TimeoutSeconds 840 -Mode "livingnew town_EN1 1 story:soak story_days=56 story_wall=420"
```

`story:soak` is the existing fast-forward (`Gameplay/WorldStory/AutoTestWorldStory.cs`): many campaign steps a frame, and it stops on the
first throw. It says nothing about frames.

**Pass:**
- `gameplay: Harmony N patches applied, 0 failed`, N as without Lowborn.
- `no campaign step threw (0)`, `daily ticks kept coming`, `hourly ticks kept coming`, `the map has not collapsed`.
- No `campaign tick failed` in `cwe_log.txt`; no exception in `Lowborn.log`.
- `Lowborn.log` has `[TITLE INIT GRANTED]` lines, roughly one per clan hero; the chronicle's names carry titles.
- `the chronicle has lines`: titles in names didn't break the story's text.

### Batch B: Lowborn, frames (two launches, about 7 min each)

```powershell
& .\tools\run_autotest.ps1 -Naval -LeaveEngineConfig -Module CalradiaWorldEnginePairs -Project <worktree>\... -TimeoutSeconds 420 -Mode "livingnew town_EN1 1 play:talk,pacing realpace"
& .\tools\run_autotest.ps1 -Naval -LeaveEngineConfig -Module CalradiaWorldEnginePairs -Project <worktree>\... -TimeoutSeconds 420 -ExtraModules Lowborn -Mode "livingnew town_EN1 1 play:talk,pacing realpace"
```

The first is the baseline. `play:pacing`'s camp rest runs two days at a day in 20 s, which is where a daily tick shows. Its other
checks (party speeds, a day's length) should read the same in both; Lowborn's party-size bonus is the one thing that could move them.

**Read:** from `cwe_log.txt`, `worst frame`, `N over 50 ms`, `over 100 ms`, the `campaign.Tick` figure in the world-systems line, and `long
frame` lines during the rest.

**Pass:** within noise of the baseline, 20 % or 2 ms on `campaign.Tick`, whichever is larger (the perf lane's usual checks on machine
state apply); `cwe_crash.txt` absent; no `campaign tick failed`. If the figures move, count `Hero.get_Name` calls and how many are off
the main thread.

### Batch C: Lowborn, do the limits reach our world (one launch, about 5 min)

```powershell
& .\tools\run_autotest.ps1 -Naval -LeaveEngineConfig -Module CalradiaWorldEnginePairs -Project <worktree>\... -TimeoutSeconds 420 -ExtraModules Lowborn -Mode "livingnew town_EN1 1 people:recruit"
```

**Expected to fail, in one exact way:** `no volunteer the player can recruit`, after `the recruitment popup is open over the world`, with no
crash. At clan tier 0 nothing can be recruited, so that failure is the proof. Read the `volunteers:` line. Any other result means the
limits don't reach us. The hover on a locked slot isn't exercised here: the bridge goes in first, or it stays an eye check for the playtest.

### Batch D: Lowborn, save survival (optional, two launches)

Run `play:saveload` with Lowborn, which makes a `cwe_test_load_*` save. Then `-Mode "living <that save> 1"` without Lowborn (`living`
loads read-only), and delete that one file. **Pass:** it loads, and the world runs a day. Only worth running if the user keeps Lowborn.

### If a v1.5 build of Bellum passes the gate (blocked today, two batches)

Module list: `-ExtraModules "Bannerlord.ButterLib*Bannerlord.UIExtenderEx*Bannerlord.MBOptionScreen*BellumCivile"`. MCM may write to the
user's `Configs\ModSettings` [I]; ask first if that counts as touching settings.

**Batch E, forced (under 15 min):** `livingnew town_EN1 1 story:quests realpace`, plus a test word to be written that invokes, by reflection,
`BellumCivile.CheatCommands.StartRebellion(new List<string> { "Vlandia", "Independence" })` and `advance_claim_feud`.
`civilwars.start` can end in an accepted ultimatum, so retry on another realm.

**Batch F, natural:** `story:soak story_days=168 story_wall=780` (the default 24 weeks), as `WORLD_STORY.md` step 3.

**Read:** `Documents\Mount and Blade II Bannerlord\Configs\ModLogs\BellumCivile<yyyyMMdd>.log` (rolls at 5 MB) [R]:

| Expected | Line |
|---|---|
| Claim pressed | `[BellumCivile claim feud debug] Claim feud agitation started; claimant=` |
| Petition judged | `Claim feud petition judged;` |
| Feud war | `Claim feud war started; feud=`, `Claim feud war resolved; war=` |
| Civil war sides | `Civil-war solidarity supporter joined:` |
| Succession | `Queued deferred succession election;`, `Created deferred succession election;` |
| Claim registered | `Dynastic claim registered:` |

**A civil war's start logs no line** [R]: assert through `FactionObject.IsCivilWarActive()` and a `WarDeclared` on a `_rebels_` id,
which is the chronicle's `CivilWarBegan` and `FactionFormed`, and read `civil_wars_started=` in `bellumcivile_yearlyreports.txt`.

**Pass:** at least one `claim:` line and one `CivilWarBegan` in the chronicle; no `campaign tick failed`; `no campaign step threw (0)`;
daily and hourly ticks kept coming; `story.Failures` 0. Then a `realpace` run for frames, as batch B, on the same limit.

## Not checked

- Nothing here has run in the game. Batch A is the first real evidence for any of it.
- `[PrefabExtension]` XPaths against v1.5.5's prefabs: they can fail silently. Not relevant unless Bellum returns.
- `pauseGameActiveState: true` on an inquiry over our mission: Bellum's 24 autonomous inquiries use it; only `WorldReady` of ours does.
- Whether `MCM` and `ButterLib` themselves work on v1.5.5. Lowborn needs neither.
- Permissions: none of the three authors' terms are known. The assumption stands: separate modules, nothing copied or redistributed.
  A patched DLL would break it, which is why that route isn't proposed.
- Our patch list is a day old. The patches added since (`MobileParty.IsMoving`, `Campaign.RealTick`, `TeamAIComponent`, `FormationAI`, the
  pursuit model, `SavedGameVM`, the escape menu, `Mission.KillAgentCheat`) appear among none of the three mods' targets [V: searched
  their results for those names].

## 7. Vivid World - A Life of Their Own v1.3.0 (user, 2026-11-02)

User: "find this on steam, download it, and establish how it could work with our mod" (Nexus 13395). Read from its source on
the author's GitHub (`PH010546/VividWorld`, MIT, last push 2026-10-31). [R] read in the source; [I] inferred; nothing run.

**Where it is.** Not on the Steam Workshop: no result for "Vivid World", "VividWorld" or "A Life of Their Own" (2026-11-02).
Nexus (a login to download) and GitHub (the full source) only. Source downloaded with the user's yes (2026-11-02):
`C:\Users\tjgg2\cwe_mods\vividworld\VividWorld-b7d94bd4.zip` (commit b7d94bd4, 6,735,308 bytes, not unpacked or built). 12
source files were first read as text (`%TEMP%\vw_src`).

**What it is [R].** NPC gossip and personal drama for lords, ladies and wanderers. Two assemblies: `VividWorld.Core`
(netstandard2.0, no game types: events, rumour copies that lose detail as they're retold, six channels, forgetting,
grudges that can grow into clan feuds, feelings, false rumours, 20,000 words of event text) and `VividWorld.Module` (net472:
seven campaign behaviours, dialogue on `hero_main_options`, a chronicle window on Ctrl+L, a snapshot manager on F9, MCM page,
two Harmony patches). Its rumour data lives in `Documents\...\Configs\VividWorld\`, not in the save, with a snapshot per save.
Not an LLM mod; its optional link to the AI chat mod Calradia Remembers is out of scope (`no-llm-for-now`).

**Which game version [R, I].** Built against v1.4.8; we're on v1.5.5. Unlike Bellum Civile it's open source, so it can be
rebuilt against v1.5.5 and any API breaks fixed. How many there are is unknown until it's compiled.

**Its two patches [R].** A prefix on `DefaultDiplomacyModel.GetHeroesForEffectiveRelation` (relations person to person,
not via the clan leader) and a prefix and postfix on `ChangeClanLeaderAction.ApplyInternal(Clan, Hero)` (keeps the
player's relation). Ours patch `DefaultDiplomacyModel.GetEffectiveRelationChange` (LastingWounds), a different method;
our `ClaimActions` change clan leaders, which its patch would wrap harmlessly [I].

**What breaks or doubles up in our world:**
1. **Its keys never work.** `SubModule.OnApplicationTick` returns when `Mission.Current != null`; our world is always a
   mission, so Ctrl+L and F9 do nothing [R]. Its windows are Gauntlet layers on `ScreenManager.TopScreen`, which is the
   mission screen here, so they should show once the guard is lifted [I].
2. **Two "any news" systems.** Ours (`Gameplay/Knowledge`: news travels physically, `AskDialogue`'s "Any news?",
   `LogFacts` from native logs) and its rumours both read native log entries (captures, deaths, marriages) and both
   answer on `hero_main_options`. Side by side: two ask lines, two models of who knows what, the same death told twice.
3. **Scenes on entering a town** (`PlayerPresenceBehavior`, `SettlementEntered` + `MainParty.CurrentSettlement`): our
   walk-in visits set the settlement natively (`SettlementPresence`), so they'd fire, as a popup over the street [I].
4. **Frame cost unknown.** Its hourly propagation and file writes run on campaign ticks, which here tick during play. To
   measure before it ships (the user's rule: frames and smoothness count).

**Two ways in:**
- **A, as its own module, rebuilt for v1.5.5,** its keys' mission guard lifted, our "Any news?" or its asking switched off.
  Quick, but two knowledge models stay.
- **B, recommended: its Core folded into our Knowledge system.** Core has no game types, so it can sit under ours as a
  library (MIT: keep its licence and credit). Our facts (world story, claims, battles, `LogFacts`) go in as its events; its
  propagation, forgetting, grudges and feelings decide who knows what; one "Any news?"; its event text and situations come
  with it; the data goes in our save. It fits section 6 of the goal (you're a small part of the world, things around you
  lead to quests).

**When.** Stage 2 item 5, the emergent story (`GOAL_OPEN_WORLD.md`, order of work). Not before: no parallel new systems.
