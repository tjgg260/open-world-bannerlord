# Wishlist: information, people, war and immersion (research and plan)

Static research, 2026-10-15. Nothing here was run in game. It covers the GAMEPLAY_PLAN.md wishlist groups
"Information and people", "War" and "Immersion" (user, 2026-10-15: "I like them all"), plus two features the user
added during the research: a full **ambush system** that works both ways, and a much larger **dialogue** tree for
asking, sharing and acting. World and travel items (routines, war damage, weather, camps, baggage) are in
WISHLIST_WORLD.md, written alongside this one.

Sources: decompiled v1.5.5 TaleWorlds.CampaignSystem, SandBox, TaleWorlds.MountAndBlade and TaleWorlds.Engine
(`decomp155`), NavalDLC, SandBox.View and the View/GauntletUI assemblies through ilspycmd; our code on
`claude/phase0-foundations-4231eb` (Gameplay/Party/PartyPresence, PartyOrders, Scouts); GAMEPLAY_PLAN.md,
MAP_UI_DESIGN.md, ROADS_DESIGN.md, WILDERNESS_DESIGN.md and SIEGE_WISHLIST.md (sieges branch).

**Numbers used throughout:**
- One campaign day is about 48 real minutes (`RealTimePacing`, T = 0.029). A season is ~16 real hours.
- A day's march is about 3.9 km of world. A 100-man foot party walks 1.4 m/s, a lord's mounted party 2.1 m/s.
- The world is 52 km across. 50 m of world is one campaign map unit.
- Budget today: about 17-18 GB private memory on the 32 GB laptop, and about 2,000 soldiers at 30 fps (~12 ms of
  main-thread time per 1,000 fighters). `world_walkers` caps walking men at 1,500.
- Roadmap items referred to: **3c** real-size parties (PartyPresence, orders, scouts, banner bearers), **3d** world
  map on M (now a traveller's map with no player marker by default; you ask companions "where are we"), **W1**
  roads, **W0** rivers, **5b** hideouts as places, **turn 4** sieges in place.

---

## 0. The shared foundation: who knows what

**Status (2026-10-17, branch `claude/knowledge-dialogue`): sections 0, 1, 2 and D written and compiled, not yet run.**
- Code: `Gameplay/Knowledge/` (KnowledgeBehavior, LogFacts, KnowledgePatches, PlayerNews, Couriers, Speaker,
  AskDialogue).
- Switches in `battle_settings.txt`, all 0 until their tests pass: `news_physical`, `messengers`, `dialogue_ask`.
  The knowledge store runs while any of them is on.
- Tests: `play:knowledge`, `play:messengers`, `play:dialogue`.
- The user said "all defaults". Where a section lists decisions, the option taken is noted under it as **Taken:**.

News, messengers, dialogue, being recognised, crime, ambushes and the traveller's map all ask the same question:
*does this person know this thing, and how well?* Native has no such model. It writes everything to one global
log and shows it to the player at once, and its "last seen" for a lord is omniscient (`HeroHelper.GetLastSeenText`
calls `UpdateLastKnownClosestSettlement(GetClosestSettlement(hero))` every time it is read). So the first thing to
build is one small knowledge layer, `Gameplay/Knowledge/`, that every feature below reads and writes.

**Facts.** A fact is a compact record kept by a `KnowledgeBehavior : CampaignBehaviorBase`:
- `id`, `kind` (war, peace, siege started, settlement taken, battle, raid, death, marriage, army gathered,
  sighting of a party or hero, bandit camp, price, road or weather condition, player deed, player crime);
- `where` (world position and nearest settlement), `when` (CampaignTime), the actors (heroes, clans, parties);
- `importance` (local, regional, realm-wide);
- `truth` (true, distorted, false: rumours can be wrong, and the player can plant false ones);
- the source `LogEntry` id when there is one, so native text can be reused (`GetNotificationText`,
  `GetAsRumor`, `GetConversationScoreAndComment`).

**Holders.** Who knows a fact:
- **settlements** (the town or village "pool": the tavern, the market, the gate);
- **mobile parties** (what their men carry with them);
- **heroes** (through their party or settlement, plus their own memory of sightings);
- **the player** (the player's journal of known facts).

Holder sets are bitsets per fact: about 440 settlements and ~1,300 parties. With a few hundred live facts that is
tens of KB. Facts expire by kind: a price in days, a war for a season, a death never (it moves to the
encyclopedia, which keeps native history).

**Spread, physically.** News rides with real parties; nothing is broadcast:
- **Witnessing.** A party or settlement within sight of an event learns it as it happens. Sight is the shared
  detection model (section 7.5), coarse off-screen: the native `MapVisibilityModel` spotting range.
- **Carrying.** On `CampaignEvents.SettlementEntered`, a party gives the settlement what it knows and takes what
  the settlement knows (filtered by importance and age). Caravans, villagers, lords and bandits already walk the
  map natively, so news spreads at their real pace along their real routes, and along roads once W1 routes them.
- **Proclamations.** Realm-wide facts (war, peace, a new ruler, a kingdom decision) leave the ruler's location
  with the realm's lords. Optionally as real herald riders (section 2).
- **Background diffusion.** Between towns linked by the native neighbour network (258 pairs, ROADS_DESIGN.md), a
  slow leak at caravan pace (~1.9 m/s, about 5.5 km a campaign day), so a remote town still hears in time even
  without traffic. With `news_spread_chain` (12-03, `Knowledge/DiffusionRules`) each day's pass runs earliest first, so a
  place reached that day passes the news on that day. Without it a chain of short hops lost hours per hop and died after
  three or four places, about 6.5 km out (run 20261203_093208: Themys' raid never reached Sargot, 20 km off; with the
  chain, offline on the War Sails positions, it arrives at the true travel time of 4.3 days).

Historical grounding: mounted messengers usually made 30-40 miles (50-65 km) a day, up to 50-56 for professional
couriers on urgent errands, against 10-20 miles for armies ([Medievalists](https://www.medievalists.net/2025/01/struggles-travel-middle-ages/),
Boyer's study of 14th-century French records). At our pacing an army makes 3.9 km a day, so a rider at 3-4x
that is 12-16 km a day, **4-5.5 m/s: a horse's trot or easy canter**. A real rider in the world therefore keeps the
historical ratio without any cheating, and crossing the 52 km map takes about 4 campaign days.

**Cost.** Work happens only on events (a few hundred settlement entries per campaign hour across the map) and on
queries from conversations. Well under 0.1 ms a frame on average, a few MB of memory. Saved through `SyncData`
with plain strings and int arrays, as `OpenWorldSaveBehavior` does.

**Effort:** 3-4 days for the model, its spread rules and saving, plus a debug view (`knowledge` console dump).
It is part of the effort of the first feature that uses it (section 1).

---

## 1. News travels physically

**Verdict:** feasible and cheap. Native routes every chat-line event through one internal method, so news can be
held back at the display layer while the log, the encyclopedia and every native rumour line keep working.
**Effort: 5-7 days** (including the knowledge layer).

**Native systems** (verified):
- **Chat lines.** Every behaviour calls `LogEntry.AddLogEntry(LogEntry)`, then `LogEntryHistory.AddActionLog`
  (internal), then `CampaignInformationManager.NewLogEntryAdded(LogEntry)` (internal). That shows an
  `InformationMessage` for each entry that is an `IChatNotification` with `IsVisibleNotification`; the colour comes
  from `DiplomacyModel.GetNotificationColor(ChatNotificationType)`. About 30 entry types do this:
  `DeclareWarLogEntry`, `MakePeaceLogEntry`, `BesiegeSettlementLogEntry`, `CharacterKilledLogEntry`,
  `GatherArmyLogEntry`, `ArmyDispersionLogEntry`, `KingdomDecisionConcludedLogEntry`, `ClanChangeKingdomLogEntry`,
  `TakePrisonerLogEntry`, `CharacterMarriedLogEntry`, `RebellionStartedLogEntry`, `BattleStartedLogEntry` and more.
  A village raid is **not** one of them: `VillageStateChangedLogEntry` is a `LogEntry, IWarLog` only, so no raid ever
  reached `LogFacts.From` (vc16 run 20261202_143732). With `news_raids`, `KnowledgeBehavior.OnVillageStateChanged`
  makes the Raid fact from `CampaignEvents.VillageStateChanged` (being raided, then looted: one fact,
  `RaidNewsRules`); harmonycheck fails any `LogFacts.ByType` key that is no `IChatNotification`.
- **Map notices** (the bell icons). `CampaignInformationManager.NewMapNoticeAdded(InformationData)` stores the
  notice in a saved list and calls `MBInformationManager.AddNotice`. The only listener is `MapNotificationVM`, on
  the MapScreen, which is not in our world, so today these pile up unseen (Phase 4 audit). There are 33
  `*MapNotification` types: `WarMapNotification`, `PeaceMapNotification`, `SettlementOwnerChangedMapNotification`,
  `SettlementUnderSiegeMapNotification`, `DeathMapNotification`, `ArmyCreationMapNotification`,
  `KingdomDecisionMapNotification`, and the offers (peace, marriage, ransom, vassal, mercenary, alliance, call to
  war).
- **Quick information** (portrait pop-ups): `MBInformationManager.AddQuickInformation`, about 61 call sites in
  `DefaultNotificationsCampaignBehavior` (your settlement besieged, an army gathering in your kingdom, a fief
  captured, a clan member dead).
- **Inquiries:** `InformationManager.ShowInquiry` from `PeaceOfferCampaignBehavior`, `AllianceCampaignBehavior`,
  and after their notices `MarriageOfferCampaignBehavior`, `RansomOfferCampaignBehavior`,
  `VassalAndMercenaryOfferCampaignBehavior`.
- **Native rumours already exist, in conversation:** `CommonVillagersCampaignBehavior` (`town_or_village_start`,
  `{CONVERSATION_SCRAP}`) scans `LogEntryHistory.GameActionLogs` under 60 days old and calls
  `LogEntry.GetAsRumor(Settlement, out TextObject)`. Only six entries override it (war, peace, settlement owner
  changed, village state, party destroyed, wreckage), and only for the current settlement's faction. Lords and
  notables open with `{COMMENT_STRING}` from `LogEntry.GetConversationScoreAndComment`. Caravans have price
  rumours (`TradeRumorsCampaignBehavior`, `caravan_trade_rumors`). There is **no** tavernkeeper "any news?" line.

**Interception (Harmony):**
1. Prefix `CampaignInformationManager.NewLogEntryAdded`: return false and record the fact (section 0). The log is
   untouched, so the encyclopedia, lord comments, villager rumours, `GetReasonForEnmity`, `DiplomacyHelper` and
   incidents keep working.
2. Prefix `CampaignInformationManager.NewMapNoticeAdded`: informational notices become facts; **offers** go to the
   messenger system (section 2), because they can only be accepted through their notice and expire otherwise.
3. Prefix `MBInformationManager.AddQuickInformation`, filtered by the calling behaviour: player-clan news becomes a
   fact and a messenger.
4. Leave `InformationManager.DisplayMessage` alone otherwise: combat, loot and UI messages go through it too.
5. **Never** suppress `LogEntry.AddLogEntry` or `AddActionLog`.
6. Prefix `HeroHelper.GetLastSeenText` to read our sightings table instead of the live position (the encyclopedia's
   "last seen" becomes honest).

**What is new:**
- *Gameplay:* the knowledge layer; a `PlayerNewsBehavior` that delivers a fact to the player when it reaches them
  physically:
  - you witness it (a battle in sight, a column of a foreign army on the road);
  - someone tells you: a tavern line, a townsman's rumour (native lines now also fed by our facts, by overriding
    `GetAsRumor`-style selection), a lord's opening comment, a traveller you meet on the road, a companion who
    heard it in town (section D);
  - a messenger brings it (your clan's news: "Ortysia is besieged", your spouse's letter);
  - you read it: a notice board or town crier in towns (optional, see decisions).
- *UI:* none new at first. News arrives as the native chat line or quick information, but only when it physically
  reaches you, and with its source and age: "A carter at Epicrotea says: Vlandia declared war on the Empire, five
  days ago." Later, a "news" page in the quest scroll (GAMEPLAY_PLAN wishlist) listing what you know and from whom.
- *World:* nothing required. Optional town criers and notice boards (prop + `InteractionHub` prompt) in town
  squares.

**Consequences to handle:**
- The kingdom screen (K) and encyclopedia (N) still show live truth (wars, owners). Either accept that (a ruler's
  court knows), or filter the encyclopedia's diplomacy and owner fields by what the player knows (more work).
- AI is unaffected: lords still act on instant knowledge. Delaying AI knowledge is possible later (the AI reads
  `FactionManager` directly), but is a deep change; not proposed.
- War declared on *your* kingdom: you may be attacked before you hear. That is the point, but the encounter itself
  tells you ("We are at war, did you not hear?" line).

**Cost:** negligible (section 0).

**Dependencies:** none hard. Better with W1 (parties on roads carry news along them), with 3c (travellers you meet
are real parties), and with the dialogue tree (D).

**Risks:**
- Offers that expire unseen (marriage, mercenary): they must go to messengers in the same change.
- Tests and the `PopupCloser` assume pop-ups appear; the news switch defaults off in tests.
- The player may feel blind at first. Mitigation: companions and the tavern are reliable sources; a "realm courier"
  brings your own kingdom's major news within a day or two.

**Decisions for the user:**
1. Is the K screen and the encyclopedia live truth, or filtered by what you know?
2. Your own realm's major news: by herald riders (physical, visible), or "it arrives after the computed delay"?
3. Town criers and notice boards: yes or no?
4. How much is heard in passing (a bark when you walk by a group) versus only when you ask?

**Taken (defaults):**
1. The K screen and the encyclopedia stay live truth (a ruler's court knows). The one exception is a lord's "last
   seen", which becomes what you heard.
2. Your realm's news comes by real herald riders when `messengers=1`. Otherwise it arrives after the time a rider
   would take.
3. No town criers or notice boards yet.
4. News is heard on entering a settlement (up to 3 pieces, then one an hour while you stay) and when you ask. Nothing
   is barked in passing.

---

## 2. Messengers and letters

**Verdict:** feasible with native parts. Native has no messenger at all (only flavour text: "a courier arrives");
remote dealing is instant (offers, army calls) or happens in conversation. A messenger is a small real party that
rides to its target and opens a native conversation or inquiry there. **Effort: 5-7 days.**

**Native systems:**
- `CustomPartyComponent.CreateCustomPartyWithTroopRoster(CampaignVec2 position, float spawnRadius, Settlement
  homeSettlement, TextObject name, Clan clan, TroopRoster troops, TroopRoster prisoners, Hero owner, string
  partyMountStringId, string partyHarnessStringId, float customPartyBaseSpeed, bool avoidHostileActions)`: a real
  `MobileParty` of one or two riders with its own base speed. 3c's PartyPresence then shows it as riders in the
  world, at no extra work.
- Movement: `MobileParty.SetMoveGoToSettlement(settlement, NavigationType, false)`, `SetMoveGoToPoint`,
  `SetMoveEscortParty` (to reach a lord's moving party), `MobilePartyAi.SetDoNotMakeNewDecisions(true)` so it
  keeps its errand. `MobileParty.IgnoreByOtherPartiesTill` makes it ignored by AI if couriers are meant to pass
  (decision).
- Delivery as conversation: `ConversationManager.SetupAndStartMissionConversation(IAgent, IAgent, bool)` with the
  messenger agent (or the lord, when the letter reaches the player in person), or Phase 0's patched
  `OpenMapConversation` path. Lord dialogue lines are added with `CampaignGameStarter.AddDialogLine` /
  `AddPlayerLine`.
- Native timed hero moves (to reuse or to replace): `TeleportHeroAction.ApplyDelayedTeleportToParty`,
  `...ToSettlement`, `...AsGovernor` (enum `TeleportationDetail`), timed by
  `DefaultDelayedTeleportationModel.GetTeleportationDelayAsHours` (distance / average lord speed), tracked by
  `TeleportationCampaignBehavior` (`GetHeroArrivalTimeToDestination`). This is how native "sends" a companion
  today: an invisible timer. With messengers, companions sent to a fief or a party can ride as a real party
  instead (`MobilePartyHelper.CreateNewClanMobileParty`-style), which is a decision.
- Army calls: `Kingdom.CreateArmy(...)` then `Army.Gather`; the call is instant, only the march is physical.
  A letter can carry the call: the target party joins the army when the letter arrives.
- The Diplomacy community mod's messengers are a timer plus a conversation on arrival; BannerPigeon has letters
  with optional distance delays. Ours differs only in that the courier really rides.

**What is new:**
- **Sending** (player to NPC): talk to your steward, a companion, a notable or the post at an inn / relay post
  (WILDERNESS_DESIGN.md has relay posts every half-stage), or use a "Write a letter" page in the clan screen. Pick
  the recipient (only heroes whose whereabouts you know or can guess: section 0 sightings) and the letter:
  - "Come to me at ..." (a companion or vassal party), "Join my army" (the native army call, delivered late);
  - "Meet me at ..." (a lord travels to a place: `SetMoveGoToSettlement` and a timed hold);
  - to a ruler: propose peace, an alliance, a marriage, a ransom (opened on arrival as the native barter or
    decision through the recipient's own conversation logic; the answer comes back by rider);
  - to your spouse: news and family (flavour, plus "come to ..."); a letter home triggers a reply with home news;
  - orders to a governor (town projects later).
- **Receiving** (NPC to player): every native offer and your clan's news are re-routed into a rider who leaves from
  the sender's location toward the player's *last known position*: the place the sender last heard you were
  (section 0). If you have moved on, the rider follows by asking along the way (a short search at the last known
  place, then your real position with a delay). On arrival the rider dismounts, walks to you, and the native
  inquiry or conversation opens. Expiry timers on offers are extended by the travel time.
- **Interception:** couriers on the road can be met. Bandits can rob one (the letter is lost; you hear later). The
  player can intercept enemy couriers: the letter becomes a fact you know (a war plan, an army gathering). This is
  a strong hook for the dialogue and ambush features.
- *UI:* a letter-writing panel (Gauntlet, parchment style shared with the quest scroll and map): recipient, purpose,
  optional gold or gift, sealed with your banner. A received letter reads as parchment with a wax seal before the
  native choices.
- *World:* courier riders (one or two riders, a spare horse) on the roads, a pouch prop; relay posts from the
  wilderness design are their stations.

**Cost:** each courier is a `MobileParty` (cheap; there are ~1,300 already) and 1-3 agents only when near you.
Tens of couriers at once at most. No measurable frame cost.

**Dependencies:** section 0. Better with W1 (couriers on roads) and 3c (they show as riders). The letter UI shares
art with the quest scroll and the 3d map.

**Risks:**
- Custom parties in saves: `CustomPartyComponent` is saveable natively, but couriers must be cleaned up on load if
  their errand data is missing (watchdog).
- AI parties may attack couriers (they are of your clan). `avoidHostileActions` and `IgnoreByOtherPartiesTill`
  give control.
- Offers whose native logic checks timing or the map state (`MarriageOfferCampaignBehavior` auto-declines after 2
  days): extend or patch those timers.

**Decisions:**
1. Can enemies and bandits intercept couriers (yours and theirs)?
2. Does sending a companion move them as a real party, or keep the native invisible delay?
3. Which letters are in scope first: calls and meetings (recommended), then diplomacy and marriage?
4. Cost of a courier: gold per letter, by distance?

**Taken (defaults):**
1. Yes. Couriers are ordinary parties, so they can be caught, and a lost courier becomes news where it happened.
2. Sending a companion on native missions keeps the native timing for now.
3. Calls and meetings first: "come to me" and "ride with me", to the parties of your clan. Diplomacy letters come
   later.
4. Gold by distance: 20, plus 1 for every 5 map units.

---

## D. Dialogue: ask, share, act

(User, 2026-10-15, added during the research.) A much larger dialogue tree for gathering and sharing information
and for small actions, built on the knowledge layer (section 0). It shares the "who knows what" model with news,
messengers and recognition, so answers come from what that speaker plausibly knows, and can be wrong.

**Verdict:** feasible entirely with native dialogue machinery; the work is the knowledge queries and the writing.
**Effort: 10-14 days of code, plus 8-12 days of writing and review** (can be AI-drafted and edited).

### D.1 Topics by role

| Topic | Who answers well | Source in the knowledge layer / native data |
|---|---|---|
| Directions and distances ("which way to Ortysia?", "where are we?") | locals near home, carters, guards at the gate, guides, companions with Scouting | road graph (W1), the speaker's home settlement and travel; native `Settlement` positions |
| Where a lord or army was last seen | lords, soldiers, guards, innkeepers, travellers who came from there | sightings (section 0), not live positions |
| Local rumours and news | tavern folk, barmaids, merchants, villagers | facts held by the settlement pool and the speaker's party |
| Prices and goods | merchants, caravan masters | native `TradeRumorsCampaignBehavior`, `Town.MarketData`, facts about prices with their age |
| Bandit activity and hideouts | villagers, headmen, hunters, guards, patrol leaders | bandit sightings and raids; 5b hideout spots, given as an area, not a point |
| Recruits and mercenaries | tavernkeeper, notables | native volunteers (`Hero.VolunteerTypes`), `GetMercenaryData` |
| Local lore | elders, priests (where present), innkeepers, companions of that culture | written lore per region and culture; landmarks (WILDERNESS_DESIGN) |
| Weather and road conditions | carters, villagers, shepherds, guards | weather and season state (WISHLIST_WORLD), road tier and fords (W0/W1), floods, snowed passes |

### D.2 Sharing intel

- **Report an enemy army sighting to a lord:** a fact you hold (seen yourself, or from a scout) passed to a lord of
  a realm at war with it. Fresh and true gives relation (`ChangeRelationAction.ApplyPlayerRelation`) and, in your
  own realm, influence (`GainKingdomInfluenceAction.ApplyForDefault`). Old or false news costs relation. Later
  option: the lord's AI reacts (calls the army, moves to defend) through an AI-hourly behaviour score
  (`CampaignEvents.AiHourlyTickEvent`, `PartyThinkParams.AddBehaviorScore`).
- **Warn a village** of raiders: the headman's relation rises; villagers drive herds and carts into the bound castle
  (the village's villager party leaves early: native `VillagerCampaignBehavior` parties, sent home); raid losses
  shrink.
- **Spread rumours, propaganda, false information:** plant a fact in a settlement pool or a party. Effects by kind:
  a lord's dishonour (relations of notables and clans), a false army sighting (an enemy lord at low Calculating
  may divert), praise of yourself (renown-like familiarity in that region). Roguery and Charm decide whether it
  takes; being caught lowers relation and raises crime.

### D.3 Actions

- **Hire a guide or escort:** a guide (a townsman or villager character) walks or rides ahead of you along the road
  graph to a destination, as a temporary member (a one-man custom party following the player, as 3c's escort
  does) and leaves at arrival; an escort is mercenaries hired for a trip (native mercenary data).
- **Pay for information:** gold for a better answer (`GiveGoldAction.ApplyBetweenCharacters`), the native pattern
  of the tavernkeeper's paid clan information.
- **Threaten or bribe:** native persuasion (`ConversationManager.StartPersuasion(goal, success, fail, critSuccess,
  critFail, initialProgress, PersuasionDifficulty)`, `PersuasionTask` with `PersuasionOptionArgs(skill, trait,
  traitEffect, strength, ...)`), as native romance and lord recruitment do. Threats use Roguery and Valor, cost
  relation and can raise crime (`ChangeCrimeRatingAction.Apply`).
- **Ask to join a hunt or a patrol:** a patrol party (`PatrolPartiesCampaignBehavior`) or a hunting party
  (wildlife, WISHLIST_WORLD) lets you ride along; you share their sightings and kills.
- **Ask villagers to hide you** (when pursued, or as an outlaw): they hide you in a house pocket or a barn; the
  pursuing party loses you (its engage target is cleared, `MobileParty.SetMoveGoToPoint` to the village edge, then
  a timed search). Needs relation; betrayal is possible at low honour.

### D.4 How answers vary, and can be wrong

Each answer is `KnowledgeQuery(speaker, topic, subject)`, returning *known / partial / unknown*, a value, an error,
a source and an honesty flag:
- **Proximity and recency:** does the speaker's settlement or party hold the fact, and how old is it? A villager
  knows his valley well and the next realm barely; a caravan master knows prices along his route; a soldier knows
  where his lord's army was this morning.
- **Role:** occupations from native `Occupation` (Townsfolk, Villager, Merchant, Soldier, Guard, Lord, Wanderer,
  GangLeader, Headman, Artisan, RuralNotable, Preacher, TavernKeeper and so on).
- **Culture and region:** native `CultureObject`; a Battanian guide in Battania is accurate, in the Aserai desert
  he guesses.
- **Relation and honesty:** `Hero.GetRelationWithPlayer`, traits (`Hero.GetTraitLevel(DefaultTraits.Honor /
  Calculating / Mercy)`), and for non-heroes a seeded honesty per agent. Low relation and low honour can give
  deliberate lies (wrong direction, invented sightings), hostile realms more so.
- **Error:** distances and directions get noise scaled by knowledge (a compass octant wrong, a distance off by
  half); "where are we?" from companions (3d decision) uses the same query with the companion's Scouting skill,
  home culture, night and weather.
- **The answer is a fact for the player.** It goes into the player's journal with its source ("the miller at
  Rhemtoil said ..."). Directions and places annotate the traveller's map (3d: hand-written notes, not exact
  markers); bandit camps are drawn as an area until you find them (5b); sightings feed the ambush and messenger
  features (sections 2 and 7).

### D.5 Native implementation

- **Lines:** `CampaignGameStarter.AddPlayerLine` / `AddDialogLine(id, inputToken, outputToken, text, condition,
  consequence, priority)`, `AddRepeatablePlayerLine` with `ConversationSentence.SetObjectsToRepeatOver(list, max)`
  for lists (settlements, lords, goods), `AddDialogLineWithVariation` for persona variants, `DialogFlow` for
  chains, `MBTextManager.SetTextVariable` in conditions to fill templates.
- **Where the hub hangs:** one player line "I have some questions..." added to each native hub token: lords and
  notables `hero_main_options`, townsfolk and villagers after `town_or_village_start`, tavernkeeper
  `tavernkeeper_talk`, guards `guard_start`, caravan and villager parties in field meetings, companions in their
  talk menu. It leads to our token `cwe_ask`, whose options are filtered by role.
- **Persuasion and checks:** `ConversationManager.StartPersuasion` / `EndPersuasion`, `PersuasionTask`; clickable
  conditions (`OnClickableConditionDelegate`) show why an option is greyed out (no gold, relation too low).
- **Already running in the world:** conversations open through Phase 0 (`TalkHandler`, `PeopleTalkHandler`), so
  every new line is live wherever the speaker stands.
- **Voice:** native voiced lines play only for native text ids (`MBTextManager.TryGetVoiceObject`,
  `DefaultVoiceOverModel`); our lines are text only.

### D.6 How many lines, and keeping them manageable

Native registers about 1,400 dialogue lines in total (counted in the decompiled sources). This feature adds:
- ~25 topics x player phrasings: about 80-120 player lines;
- answers as **templates with variables**, not one line per case: "{PLACE} lies {DIRECTION}, {DISTANCE} along the
  {ROAD_NAME}." Each answer kind (knows / partly knows / doesn't know / lies / refuses / wants payment) in 2-3
  variants per persona register (native personas: Curt, Earnest, Ironic, Softspoken; native tags `PersonaCurtTag`,
  `HighRegisterTag` and so on) and a few culture flavours. About 300-450 answer templates;
- lore: a short paragraph per region and culture, about 60-100 texts.

So about 500-700 strings. All are `{=cwe_...}` TextObjects in a module strings XML, so they localise like native
text (other languages later; ~25-35k words to translate). Writing by hand is about 2 days per 100 good lines;
AI-drafted templates with a human pass halve it.

### D.7 Handing off to AI-driven dialogue later

Free LLM dialogue (the AI Influence mod) is deferred until mod compatibility. This design keeps the *knowledge*
(what a speaker knows, believes and is willing to say) apart from the *writing* (templates). A later bridge gives
an LLM, per conversation, the speaker's fact sheet from `KnowledgeQuery` (role, culture, relation, honesty, the
facts they hold with their age and truth) as grounding, and exposes the actions (pay, hire a guide, report a
sighting, plant a rumour, hide me) as callable tools with the same native consequences. The templates stay as the
fallback and for languages the LLM handles badly.

**Cost:** queries run only in conversation: microseconds.
**Dependencies:** section 0; W1 for directions by road; 3d for map notes; 5b for hideout areas; WISHLIST_WORLD
weather for road conditions.
**Risks:** the writing volume; wrong answers that feel like bugs (always state the source, and let companions
correct obviously wrong directions); persuasion balance.
**Decisions:**
1. Can NPCs lie deliberately, or only be mistaken?
2. Does "where are we?" put a mark on the traveller's map, or only a written note?
3. Hand-written lines, or AI-drafted and edited?
4. Planting false information: does it affect AI lords' movements (more work, bigger effect) or only relations?

**Taken (defaults):**
1. NPCs can lie on purpose, but only the dishonest and the hostile. A paid answer is never a lie.
2. "Where are we?" stays WhereAreWe's: a written answer, with no map mark beyond its pencil circle.
3. Template lines are written in code (about 120 strings), English for now.
4. Planted rumours move notables' relations and travel as news. They do not move AI lords.

**Not yet:**
- hiring a guide or an escort;
- threats and bribes through native persuasion;
- joining a patrol or a hunt;
- villagers hiding you;
- the "news" page in the quest scroll.

---

## 3. Being recognised: faces, banners, reputation, disguises

**Verdict:** native has a complete disguise system (menus, a detection model, a disguise mission with suspicion
and guards); it needs moving into the open world as logics added on entry. "Being recognised" itself is new: native
never models an NPC knowing the player. **Effort: 6-9 days.**

**Native systems:**
- `Campaign.Current.IsMainHeroDisguised` (saved). `DisguiseDetectionModel.CalculateDisguiseDetectionProbability(
  Settlement)`; `DefaultDisguiseDetectionModel` returns the chance of getting in: `0.3 + 0.003 x Roguery - 0.005 x
  average garrison troop level - max(0.15, 0.00015 x clan renown)`, times the Roguery `TwoFaced` perk. Renown is
  the native "how recognisable am I".
- `DefaultSettlementAccessModel`: `AccessLimitationReason.HostileFaction` / `CrimeRating` -> `LimitedAccessSolution.
  Disguise`; keeps need a bribe below clan tier 3 or with any crime; disguised you cannot trade (unless
  `Roguery.SmugglerConnections`), wait, fight in the arena or use the inventory.
- Menus (`EncounterGameMenuBehavior`): `town_disguise_yourself` (not at night), `quick_sneak` ("Sneak in (N%)"),
  `take_a_walk`; caught: `ChangeCrimeRatingAction.Apply(faction, 10)` and `menu_captivity_castle_taken_prisoner`.
- The disguise mission: `SandBoxMissions.OpenDisguiseMission` adds `MissionCrimeHandler`, `MissionFightHandler`,
  `CheckpointMissionLogic`, `StealthPatrolPointMissionLogic`, `MissionAlleyHandler` and **`DisguiseMissionLogic`**:
  `PlayerSuspiciousLevel` 0-1 from being seen and from officers' personal zones (`StealthOffenseTypes.IsVisible`,
  `IsInPersonalZone`), running and erratic movement; guards use `AlarmedBehaviorGroup`; an alarmed guard within 3 m
  starts a conversation (`CheckCaughtConversationActivation`), and a failed talk leads to prison. The outfit is the
  `npc_disguised_hero_equipment_template` roster (a pilgrim), regardless of what you wear.
- Who knows whom: `Hero.HasMet` / `SetHasMet()` / `LastMeetingTimeWithPlayer` (the player's side only),
  conversation tags `PlayerIsFamousTag` (renown >= 50), `PlayerIsKnownButNotFamousTag`, `FirstMeetingTag`,
  `MetBeforeTag`; the line `str_i_know_your_name`.
- Regional reputation: none natively. Building blocks: relations (`CharacterRelationManager`,
  `ChangeRelationAction`), `BeHostileAction` lowering notables' relations, `Settlement.Notables`.

**What is new:**
- **Recognition model** (on the knowledge layer): `RecognitionChance(observer, player)` from:
  - the face: heroes who have met you (`HasMet` taken as mutual), and their relatives and retainers through
    shared facts; distance and light (within ~8 m by day, ~3 m at night or indoors);
  - fame: renown, and **regional familiarity**, a per-settlement score raised by your visits, deeds, battles and
    rumours about you (section 0), decaying slowly. Your face is known where you have lived and fought;
  - your banner and colours: banner bearers (3c) and a banner on your shield or horse show your clan at 100+ m;
    anyone who knows your clan's banner knows who leads that column;
  - what you wear: your own armour with clan colours is recognisable; civilian or foreign gear is not (native
    disguise ignores gear; we read the real equipment, with the pilgrim template as one option).
- **Effects:** lords greet you by name or not; enemy patrols and guards challenge a known enemy; villagers report
  your passing (a sighting fact, which feeds AI and messengers); merchants of a region that likes you give better
  answers (D).
- **Disguise in the open world:** take off your colours and banner, send the party away (or leave it camped
  outside), walk in. At the gate, guards run the detection (native model plus our recognition terms) when you pass
  their spot; inside, the world adds `DisguiseMissionLogic`-equivalent suspicion and the alarmed-guard
  conversation, as SIEGE_WISHLIST.md's stealth sieges add their logics late. The native contact, the pilgrim
  outfit and the night rule become options.
- *UI:* a small suspicion indicator (native `MissionMainAgentDetectionView` / `MissionAgentAlarmStateView`) only
  while disguised.

**Cost:** detection runs only on guards near a disguised player: O(guards x agents), tens of guards, fine.
Recognition checks are event-driven (a conversation, a guard spot, a patrol in sight).

**Dependencies:** section 0; 3c (banner bearers, your party waiting outside); Phase 1 people (guards at their
spots); the stealth-siege work (shared detection set-up and line-of-sight postfix: SIEGE_WISHLIST.md section 1).

**Risks:**
- `AlarmedBehaviorGroup` needs agents with a `CampaignAgentComponent` navigator (`AgentNavigator`) and the behaviour
  group. Our town cast is built from `LocationCharacter`s, but `SettlementPeople` does not create the navigator
  (Phase 4 audit, tavern games), so guards need it added, as native town missions do; battle agents do not have it.
- The disguise logics assume a town mission (scene-wide tag lookups, `MissionAgentHandler`): scope them to the
  settlement (the `SiegeScope` pattern).
- No line of sight in native detection (walls do not block): add the ray-cast postfix planned for stealth sieges.

**Decisions:**
1. Disguise by what you really wear (recommended), or the native pilgrim outfit?
2. Do villagers and travellers report your passing (sightings that reach your enemies)?
3. Is the night ban on disguise kept (native: no disguise at night)?

---

## 4. Crime and law: outlaws, bounties, arrests, smuggling

**Verdict:** the native crime rating per faction, its fines and its judgement menu all work over the world already
(menus show over the world, Phase 0). New are: crime for violence in towns, bounty hunters as real parties, guards
who physically try to arrest you, and goods checks at gates and tolls. **Effort: 8-12 days.**

**Native systems:**
- `IFaction.MainHeroCrimeRating` (on `Clan` and `Kingdom`); `CrimeModel` / `DefaultCrimeModel`: Mild <= 30,
  Moderate <= 65, Severe >= 65, max 100, war at 60 for a ruler (`DeclareWarAction.ApplyByCrimeRatingChange`);
  fine `GetCost` = (rating - min)^1.2 x 100 gold; daily decay -0.25 (at war) to -5 (own realm) per day.
- `ChangeCrimeRatingAction.Apply(faction, delta, showNotification)`, `CampaignEvents.OnCrimeRatingChanged`,
  `CrimeCampaignBehavior` (decay, peace caps it at 30).
- What raises it today: `BeHostileAction` (coercing villagers or caravans +10/+20, attacking a party you are not at
  war with +60), sneaking failures +10, a few quests and incidents. **Not** native: crime for killing in a town,
  contraband, a bounty on the player, tolls, gate checks.
- Consequences: gate refused (`str_gate_down_criminal_text`), `town_guard` -> `guard_discuss_criminal_surrender`,
  `town_inside_criminal` (pay gold or influence, punishment, execution, ignore if same realm),
  `PayForCrimeAction.Apply(faction, PaymentMethod)`; `MissionCrimeHandler.OnEndMission` throws you out at Severe.
- Guards: `GuardsCampaignBehavior` lines (`castle_guard_start_criminal`, prison bribes, "Help! Prison break!");
  justice warriors by occupation (`MissionFightHandler.IsAgentJusticeWarrior`: Soldier, Guard, PrisonGuard);
  fights through `MissionFightHandler.StartCustomFight`.
- Smuggling hooks: the `Roguery.SmugglerConnections` perk, `SmugglersIssueBehavior`, the `Smuggler` trait; kingdom
  policies affect tariffs in the finance model.

**What is new:**
- **Crime in the world.** Hitting or killing townsfolk, guards or villagers in the open world calls
  `ChangeCrimeRatingAction.Apply` by severity, but only when witnessed (the shared detection: a guard or citizen
  in sight; a hue and cry raises everyone near). Stealing (looting a corpse in town, breaking into a house
  pocket) likewise.
- **Arrest attempts.** With Moderate+ crime and a recognised face (section 3), guards walk up and challenge you:
  the native `guard_discuss_criminal_surrender` choices as a conversation. Surrender: the native judgement menu.
  Resist: a fight with the town's justice warriors (a custom fight on the guard team; your men outside can come in
  if you are in a town), more crime. Flee: they chase on foot and horse (3c patrol walkers); the gate closes.
- **Outlaws and bounties.** At Severe in a realm you are an outlaw there. The realm posts a bounty (gold scaled by
  crime and renown). Bounty hunters are real custom parties (section 2's helper) that ask after you along the
  roads (they use the knowledge layer: sightings of you) and attack on sight; the realm's patrol parties
  (`PatrolPartiesCampaignBehavior`) challenge you. Lords' armies do not hunt outlaws by default (see risks).
  Paying the fine or a pardon (a lord's favour, a quest) clears it.
- **Checkpoints and smuggling.** Guards at town gates and at toll points (WILDERNESS_DESIGN.md part D: toll booths at
  bridges, passes and border crossings) stop parties with goods: a toll per pack-animal load, a tariff on trade goods
  (from the realm's policies), and **contraband** per realm (for example, weapons into a town under a war policy,
  foreign salt, the goods of an embargoed realm). Avoid them by night roads, fords, bribes (BarterManager), or
  the Roguery perk; caught carrying contraband: confiscation and crime.
- *UI:* a wanted notice (parchment, your face drawn badly), and the crime state in the clan screen as native.

**Cost:** event-driven; bounty hunters are a handful of parties; arrest and fight use the existing fight and
detection code. Negligible.

**Dependencies:** section 3 (recognition), section 0 (sightings), 3c (patrol walkers, your men outside), W1 and the
wilderness toll points for checkpoints.

**Risks:**
- Native AI never attacks someone it is not at war with; outlaw attacks by patrols need a `MobilePartyAIModel.
  ShouldConsiderAttacking` postfix and an encounter between non-warring factions, which native handles through
  `BeHostileAction` with side effects (relations, war for rulers). Restrict to patrols and bounty hunters, which
  are our own or bandit-like parties.
- Punishment and execution are permanent (`KillCharacterAction`): keep native rules, warn clearly.
- Town fights near streaming and interiors: guards must not follow you through portal doors unless AI crossing
  (turn 3b) exists.

**Decisions:**
1. Can a lord's army hunt an outlaw, or only patrols and bounty hunters?
2. Contraband: which goods, per realm, and is it a policy the player can set as a ruler?
3. Do tolls charge the AI's caravans too (an economy effect)?
4. Keep native execution as a possible sentence?

---

## 5. Companions banter on the march and at the campfire

**Verdict:** the conversation system can stage multi-speaker scenes natively; the comment system and the companion
grievance behaviour are templates for proactive lines. There is no bark or speech-bubble system for text, and
custom lines are not voiced. **Effort: 4-5 days of code, plus 5-8 days of writing.**

**Native systems:**
- Multi-speaker dialogue: `CampaignGameStarter.AddDialogLineMultiAgent(id, in, out, text, cond, cons, agentIndex,
  nextAgentIndex, ...)` with `ConversationManager.SetupAndStartMissionConversationWithMultipleAgents(agents,
  mainAgent)` / `AddConversationAgents` (used by the FamilyFeud and SpyParty issues).
- Proactive companion talk: `CompanionGrievanceBehavior` (`GrievanceType` DesertedBattle, NoWage, Starvation,
  VillageRaided), gated by traits, with 4-7 day cooldowns; it opens a conversation on its hourly tick (it returns
  unless the map is active; Phase 4 draft fix 6 runs it in the world).
- The comment system: `LogEntry.GetConversationScoreAndComment`, `LogEntryHistory.GetRelevantComment`,
  `ConversationManager.FindMatchingTextOrNull(tag, character)`; companion comments on your honour and generosity
  (`PlayerReputationChangesLogEntry`).
- Content: `comment_strings.xml`, `comment_on_action_strings.xml`, and **`companion_strings.xml` with Warband-style
  `str_npc_interrupt_*`, `str_npc_backstory_*`, `str_npc_signup_*` entries that no code uses**; wanderer
  backstories (`wanderer_strings.xml`, `naval_dialog_strings.xml`).
- Personality: `Hero.GetTraitLevel` (Mercy, Valor, Honor, Generosity, Calculating), personas (Curt, Earnest,
  Ironic, Softspoken), culture.
- Voice: about 1,150 voiced native lines (`VoicedLines`, picked by `DefaultVoiceOverModel`), played through
  `CampaignMissionComponent.PlayConversationSoundEvent` with lip-sync, only for native text ids. Combat voices:
  `Agent.MakeVoice(SkinVoiceManager.VoiceType...)` (grunts, yells, victory, orders). War Sails ships shout through
  `NavalAmbientShoutsView` and bark with `AgentNavalAIComponent.TryToTriggerBark`.

**What is new:**
- **Barks on the march:** short one-line remarks shown as a subtitle line ("Ymira: 'Rain again. The road will be
  mud by noon.'"), triggered by situations: weather turning, night, entering a companion's home region, passing a
  battlefield or a burnt village (WISHLIST_WORLD), seeing a famous castle, low food, after a victory or a defeat,
  a long silence. One speaker at a time, cooldowns per companion and globally (one every few minutes at most).
  A companion with the right trait or culture is chosen.
- **Exchanges:** two companions with opposed traits (Mercy vs Calculating, Honor vs Roguery) trade 2-4 lines as
  subtitles; the player can step in with a key to turn it into a real conversation (multi-agent, so both speak).
- **The campfire:** when you rest in camp (`cwe_camp`, and the camps in WISHLIST_WORLD), companions sit by the
  fire; walking up offers "Sit with them": a multi-agent conversation with backstories (the unused `str_npc_*`
  content and wanderer backstories), opinions of your recent deeds (the comment system), and relation gains.
- *UI:* a subtitle layer (a small Gauntlet layer at the bottom of the screen, names in the speaker's colours).
  Optional: the speaker's head turns to whom he speaks to (`Agent.SetLookAgent`), a gesture animation.
- *Voice:* none for our lines (decision); grunts and laughs from `MakeVoice` only where they fit.

**Cost:** negligible: a few checks a second and a text layer.

**Dependencies:** 3c (companions walking near you), the camp (pacing's `cwe_camp`; WISHLIST_WORLD camps), section 0
(events to comment on), Phase 4 draft fix 6 (grievances).

**Risks:** repetition (the main one: needs volume and cooldowns); lines that contradict the situation (check
conditions at display time).

**Decisions:**
1. Subtitles on screen, or speech bubbles over heads, or both?
2. Unvoiced text (recommended), or try TTS / AI voices later?
3. How chatty: a slider (off, rare, normal)?

---

## 6. Parley before battle

**Verdict:** the conversation side is mostly native (surrender demands, safe-passage barter, bandit surrender
chances); lords never surrender and native has no lord duel (the battle challenge is dead code). New: a stand-off
before the in-place battle starts, a ride to the middle, AI lords' surrender, and champions' single combat built
on the hideout boss duel. **Effort: 7-10 days.**

**Native systems:**
- Surrender: `PlayerEncounter.PlayerSurrender` / `EnemySurrender` (static setters calling `MapEvent.DoSurrender
  (side)`), the encounter menu option `encounter`/`surrender`, the line `player_is_leaving_surrender`.
- The lord's demand: `hero_pretalk`, `lord_ask_3`, `lord_ask_6` with `{SURRENDER_DEMAND_STRING}` when
  `HeroHelper.WillLordAttack()`; the player's threat `main_option_hostile_1_2` ("Surrender or die") leads only to a
  fight.
- Safe passage: `lord_barter_let_go`, `conversation_set_up_safe_passage_barter_on_consequence`,
  `SafePassageBarterable`, `BarterManager.StartBarterOffer`.
- Bandits, caravans and villagers: `DefaultEncounterModel.GetSurrenderChance(defender, attacker)` (a logistic curve
  on the strength ratio; asserts for lords), `GetBribeChance`, `GetMapEventSideRunAwayChance`;
  `conversation_bandits_surrender_on_condition`.
- Duels: `HideoutMissionController.StartBossFightDuelMode` / `OnDuelOver(winnerSide)` (bystanders moved to
  `Team.Invalid` and given scripted positions, then put back alarmed), then `PlayerEncounter.EnemySurrender = true`
  if the boss died; `SandBoxMissions.OpenArenaDuelMission` / `ArenaDuelMissionController`; War Sails
  `Quest5SetPieceBattleMissionController` (`BossFightInProgressAsDuel`). `TournamentMissionStarter.
  OpenBattleChallengeMission` returns null and `PlayerEncounter.BattleChallenge` is never set.
- Morale: `Agent.ChangeMorale`, `BattleMoraleModel`, `MapEventSide` morale (`GetSideMorale` feeds the run-away
  chance).

Historically, single combat between champions in no-man's-land, with both armies watching, is attested through the
Middle Ages; the Polish *harce* before battles (13th-16th centuries) sometimes stood in for the whole battle, and a
beaten knight was usually ransomed, not killed ([Single combat](https://en.wikipedia.org/wiki/Single_combat)).

**What is new:**
- **The stand-off.** Today a hostile encounter turns into an in-place fight at once. With 3c the armies are already
  standing in the world. A parley phase holds the fight (`OpenWorldBattles` waits) while both sides form lines a few
  hundred metres apart (formation orders: `MovementOrderStop`, facing each other). It ends when someone attacks,
  when the parley ends, or after a timeout. Campaign time holds only while a conversation is open (as now).
- **Ride out.** The player rides into the middle (an interaction prompt "Call for parley", a horn and a white or
  banner flag); the enemy leader rides out with one or two retainers (`SetScriptedPosition` to the midpoint) and
  the native encounter conversation opens there, with the armies watching. AI leaders can call a parley too
  (proud or Calculating lords facing a stronger force).
- **Demands and terms:**
  - surrender demands both ways, now also for lords: a new chance model for lord parties (strength ratio, the
    leader's Valor and Calculating, relation, how far from help); accepted gives the native `EnemySurrender` path
    (prisoners, loot);
  - safe passage for gold or goods (native barter) both ways;
  - "leave this land": the weaker party withdraws (its AI is sent away and told not to engage the player for a
    while: `MobilePartyAi.SetDoNotAttackMainParty(hours)`, `SetInitiative`).
- **Champions' single combat.** Offered by either side: the leaders or chosen champions (a companion or the best
  fighter) fight between the lines. Built like the hideout boss duel: the two armies' agents are held (orders stop,
  hold fire; not moved to `Team.Invalid`, which would break the MapEvent link), the champions fight, everyone else
  watches. Stakes agreed in the conversation: the loser's side withdraws, or surrenders, or simply loses morale and
  the battle begins (`ChangeMorale` on every agent of each side, and the winner's side gets a boost). A champion
  beaten but alive is captured for ransom, as was customary.
- *UI:* the native conversation and barter; a small stand-off banner ("Parley: both hosts hold").

**Cost:** nothing beyond the battle that would happen anyway; two armies standing still are cheaper than fighting.

**Dependencies:** 3c (armies standing at real size; enlisting the men already present), Phase 1 aftermath (native
results), `PartyOrders` (holding formations).

**Risks:**
- The MapEvent starts at the encounter; holding the fight must not let the campaign resolve it by simulation
  meanwhile (the encounter menu waits; check `MapEvent` ticking during the hold).
- AI surrender of lords is new balance: armies vanishing without a fight could feel cheap; keep it rare.
- The duel's bystanders must not interfere (AI-controlled formations retarget the champions): turn off formation AI
  for the duration (`Formation.SetControlledByAI(false)`).

**Decisions:**
1. Can AI lords surrender to a far stronger army, or only bandits and caravans (native)?
2. What can a duel decide: only morale, or a binding outcome (withdrawal or surrender)?
3. Does the player always get a stand-off, or only when they choose to call one (a key before contact)?

---

## 7. Ambushes using terrain: a two-way ambush system

(User, 2026-10-15: planned as a full system that works both ways.)

**Verdict:** nothing native is an ambush in the field (no `TacticAmbush`, no ambush flag on field `MapEvent`s, no
perk, no surprise term in the simulation; the only "ambush" types are the siege sally `MapEvent.IsSiegeAmbush` and
the stealth hideout). But every lever exists: crouching AI, hold-then-charge orders (the stealth hideout does
exactly this), morale shocks, a native "disorganized" party state that cuts starting morale, banner bearers that
can be withheld, and a campaign AI that can park a party and wait. With 3c the ambushed party is already walking in
a real march column, which is the decisive ingredient. **Effort: about 16-19 days.**

### 7.1 Native systems

| Need | Native piece |
|---|---|
| Hide crouched, hold fire, then spring | `Agent.SetCrouchMode(bool)` (AI crouch via `AIScriptedFrameFlags.Crouch`), `SetScriptedPosition(ref pos, addHumanLikeDelay, AIScriptedFrameFlags.NoAttack \| Crouch)`, `DisableScriptedMovement()`, `ClearTargetFrame()`. The stealth hideout (`HideoutAmbushMissionController`): allies wait crouched with `NoAttack`; at the trigger `ChangeHideoutMissionModeToBattle` sets `SetMissionMode(Battle)`, clears scripted movement, gives both teams `OrderType.Charge`, alarms every enemy, plays a horn. |
| Hold formations under our control | `Formation.SetControlledByAI(false)`, `SetMovementOrder(MovementOrder.MovementOrderStop)`, `SetFacingOrder(FacingOrder.FacingOrderLookAtDirection(v))`, `SetFiringOrder(FiringOrder.FiringOrderHoldYourFire)`; `TacticStop` for a whole team; `OrderController.SetOrder(OrderType.Charge / FireAtWill)`, `MovementOrderChargeToTarget(formation)`; `TeamAIComponent.ResetTactic`. Team AI re-picks tactics every 5 s, formation AI every 0.5 s. |
| No banners | `BannerBearerLogic.SetFormationBanner(formation, null)` (no bearer spawned), or `BattleBannerBearersModel.CanFormationDeployBannerBearers`; in 3c our own walkers simply carry none. |
| Surprise morale shock | `Agent.ChangeMorale` / `SetMorale` (`AgentComponentExtensions`) over `Formation.ApplyActionOnEachUnit`; below 0.01 an agent panics (`CommonAIComponent.Panic`, then `MissionAgentPanicHandler` retreats it). `BattleMoraleModel.CalculateMoraleChangeToCharacter` for troop resistance. `AgentMoraleInteractionLogic` adds the kill and flee shocks within 4 m. |
| Disorganized at the start | `MobileParty.SetDisorganized(true)`: `GetEffectiveInitialMoraleExplained` gives -20% starting morale unless the leader has `Tactics.Improviser`; `Tactics.SwiftRegroup`, `Scouting.Foragers` shorten it. Also slows the party on the map. |
| Slow reaction | Agents left `Patrolling` with weapons sheathed (`TryToSheathWeaponInHand`; spawn with `wieldInitialWeapons: false`), then `SetAlarmState(AIStateFlag.Alarmed)` staggered per agent; formations kept in `ArrangementOrder` Column with AI control off for a few seconds; AI timing properties (`AiCheckDecideSimpleBehaviorInterval`, `AiMovementDelayFactor`, `AiRaiseShieldDelayTimeBase`, `AiWaitBeforeShootFactor`, `AiShooterError`) raised for "ambushed until T" through a postfix on `SandboxAgentStatCalculateModel.UpdateAgentStats`. |
| Detection formulas to borrow | `AlarmedBehaviorGroup.GetVisualFactor` / `GetSoundFactor`: view cone, 1/(5 + 1.1 d^2) falloff, crouch x0.8-0.9 (sight) and x0 walking crouched (sound), mounted x15/x12, day/night light 1/0.15, `StealthBox` cover, Roguery and `GetEquipmentStealthBonus`. It only runs on agents with a `CampaignAgentComponent` navigator, so battle agents need our own evaluation using its constants. |
| Campaign spotting | `DefaultMapVisibilityModel`: seeing range 12 by day, 6 at night (map units; x50 m), Tracking skill and perks (`Scouting.KeenSight`, `VantagePoint`, `NightRunner`, `DayTraveler`, `WaterDiviner`, `MountedScouts`, `Bow.EagleEye`), forest makes a target 30% harder to spot, big parties easier (`1.1 - 0.5 e^(-n/200)`). **It only affects what the player sees; AI threat search uses a fixed radius** (`DefaultMobilePartyAIModel.GetBestInitiativeBehavior`, 9 map units, no night, forest or sight). |
| Campaign AI parking | `MobileParty.SetMoveGoToPoint(CampaignVec2, NavigationType)`, `SetMoveModeHold()` **plus** `MobilePartyAi.SetDoNotMakeNewDecisions(true)` (hold alone is re-decided every hour); `DisableAi` / `EnableAi`, `DisableForHours`; `SetMovePatrolAroundPoint`; behaviour scores through `CampaignEvents.AiHourlyTickEvent` (`PartyThinkParams.AddBehaviorScore`); `AiLandBanditPatrollingBehavior`. A held party never starts an encounter itself: call `EncounterManager.StartPartyEncounter(attacker, defender)` or `SetMoveEngageParty`. |
| Ambush as a battle | `EncounterModel.CreateMapEventComponentForEncounter` can attach a custom `MapEventComponent` (our "ambush" marker for the simulation and the aftermath text). |

Historically the classic case is a column caught strung out in a defile or at a crossing (Roncevaux, 778); our
column walkers make that literal.

### 7.2 Player ambushes

1. **Choose a spot.** Anywhere, but the game helps: a forest edge, a reverse slope behind a ridge, a gully, a river
   crossing, a road bend. Candidate sites come from:
   - the roads builder's ambush sites (ROADS_DESIGN.md 7.3: road within 30 m of forest or a bank over 3 m, 1.5 km
     from settlements);
   - a runtime score around you: forest density from the world's flora data (the near-tier flora layer), height
     cover along the road from the terrain heights (16 m cells, `cells_naval_full`), fords and bridges (W0/W1), road
     curvature. A companion with Tactics or Scouting can say "the trees by the ford would hide us" (a bark).
2. **Hide.** New orders in `PartyOrders`:
   - "Take cover": each formation moves to cover positions near its ordered spot (points in tree clusters or below
     a crest, checked with the line-of-sight test from the road), dismounts if ordered (horses led back with a
     horse-holder detachment), crouches (`SetCrouchMode(true)`, `NoAttack`), holds fire;
   - banners down (no bearers), no fires (WISHLIST_WORLD camps put out), silence (no barks);
   - a concealment readout per formation (good, fair, poor) from the detection model, so the player can see what
     the enemy will see.
3. **Set the trigger.**
   - on your signal (a horn key, `SoundManager` one-shot);
   - an enemy within X m of a marked point or line (placed by looking at the ground: the interaction framework);
   - at a crossing: when N% of the column has crossed a ford or bridge (split the column);
   - or at the first shot (if anyone is spotted, everyone springs).
4. **Spring it on a column.** The target is a 3c party walking in column. At the trigger:
   - start the encounter in place (`EncounterManager.StartPartyEncounter(MainParty, target)`; crime if not at war:
     native `BeHostileAction`), and `target.SetDisorganized(true)` first, for the native -20% starting morale;
   - `OpenWorldBattles` enlists the men exactly where they walk: the column stays strung out, which is the
     disarray;
   - the ambushers stand, charge or loose (`FireAtWill` first for archers: one or two free volleys before the
     targets react);
   - the effects below run for the ambushed side.

### 7.3 Effects on the ambushed

- **Surprise shock:** a morale hit on every agent within ~60 m of the first contact (`ChangeMorale(-15..-30)`
  scaled by troop tier and resistance), a small fraction of low-tier men panic outright (`Panic()`); less for a
  leader with high Tactics or Leadership, none if they spotted the ambush before the trigger.
- **Slow reaction:** agents start Patrolling with weapons sheathed; each turns Alarmed after 1-6 s (faster for high
  tier, mounted, or near the leader); formations stay in Column with AI control off for 4-10 s (shorter with the
  leader's Tactics), then team AI takes over; raised AI timing intervals for 10-20 s.
- **Formation disarray:** the column is enlisted where it walks; the order to form line only comes after the delay,
  and men run to their slots under fire.
- **First volleys:** the ambushers' archers loose at unaware targets; melee hits on unaware agents count as sneak
  attacks (`AttackCollisionData.IsSneakAttack` with `GetSneakAttackMultiplier`) where the native rule applies.
- **Ambushers' bonus:** small morale gain (Leadership `FerventAttacker` is native for attackers).

### 7.4 Being ambushed

The same system runs for AI ambushers:
- **Bandits** on roads: ROADS_DESIGN.md 7.3 moves bandit patrol centres to ambush sites (a postfix on
  `AiLandBanditPatrollingBehavior.AiHourlyTick`) and dresses the sites (broken carts, crates, a cold fire). Here they
  also *hide*: near the player, their walkers wait crouched at the cover edge (`SetCrouchMode`, `NoAttack`) and
  spring when the target column is within the trigger distance, or when spotted.
- **Enemy lords:** rarer. A weaker lord at war (Calculating trait, a good site on the enemy's road) parks his army in
  cover where your army or a caravan will pass. He becomes a threat you can actually miss.
- **Warning signs:** birds rising, a glint, a horse snorting, tracks in the mud (WISHLIST_WORLD weather) as small
  cues, and scouts and companions who notice ("Movement in the trees, to the left").

### 7.5 Detection both ways

One `DetectionModel.SpotChance(observer, target)` for scouts, sentries, columns and the player's companions:
- distance (falloff as `AlarmedBehaviorGroup`'s);
- **line of sight** over the terrain heights (a C# ray march over the 16 m height cells: microseconds, no engine
  ray casts) and through forest (attenuation by tree density along the ray), plus buildings near settlements via
  `Scene.RayCastForClosestEntityOrTerrain` only when close;
- light: time of day and moon (`Scene.IsDayTime`; night x0.15 as native), weather: fog, rain, snow (WISHLIST_WORLD);
- the target: crouched, moving, mounted, banners, fires, size (`1.1 - 0.5 e^(-n/200)` as native);
- the observer: Scouting skill and perks (`KeenSight`, `VantagePoint` when stationary, `NightRunner`), height
  advantage, alert state (scouts and sentries are alert, a marching column is not).

Uses:
- **Our Y scouts** (3c `Scouts`, today a fixed 450 m sight with no line of sight) use it, so scouts ahead of you are
  the main defence against ambushes, as they were historically;
- the ambushed column's chance to spot the ambush before the trigger (its own outriders if it has cavalry);
- the player's own view is physical: hidden men are really crouched in real cover. Only the warnings and the
  scouts' reports come from the model.

Cost: evaluated per formation or party, not per agent, a few times a second: under 0.1 ms.

### 7.6 Campaign AI: choosing sites and waiting

- An `AmbushAiBehavior` adds a behaviour score through `CampaignEvents.AiHourlyTickEvent` (`PartyThinkParams.
  AddBehaviorScore` with `AiBehavior.GoToPoint` to a site) for bandits near their hideout's sites and, rarely, for
  weak lords at war with a good site on a road their enemy uses (road traffic counted from W1 routing).
- At the site: `SetMoveModeHold()` + `SetDoNotMakeNewDecisions(true)`, with a timeout (12-24 campaign hours) and a
  release on any other need (food, a threat too strong, an army call). The waiting state is saved in our behaviour.
- **Springing off-screen:** when a target passes within the trigger radius and the player is far, start the
  encounter (`StartPartyEncounter`) with an ambush `MapEventComponent`; the simulation gets a modest first-rounds
  advantage for the ambusher (a postfix on the combat simulation's hit or power for the first rounds) and the
  victim is set disorganized. Near the player, it is fought in place as above.
- **Safety:** a watchdog releases any party held longer than its timeout or whose site became invalid (sieges,
  peace, the player's capture), and on load. Party AI is never left disabled.

### 7.7 Plan, cost, risks, decisions

| Part | Effort |
|---|---|
| Detection model with heightfield line of sight and forest attenuation; scouts on it | 3 days |
| Player orders: take cover, cover-point search, crouch, banners down, concealment readout, triggers | 4-5 days |
| Springing and effects: encounter start, disorganized, staggered alarm, held column, timing postfix, morale shock | 3 days |
| Being ambushed near the player: bandits hidden at road sites (on top of W1 R6c), lords' ambush in place | 2-3 days |
| Campaign AI ambush behaviour, off-screen resolution, watchdog, save | 3 days |
| `play:ambush` test both ways (spot, spring, morale and reaction measured; AI waits and releases) | 1-2 days |
| **Total** | **16-19 days** |

**Cost:** the hidden force is the same men who would stand anyway; crouched agents are not more expensive. The
model runs a few times a second per formation. Within the 2,000-man battle budget: an ambush is one battle.

**Dependencies:** 3c (columns of real men, `PartyOrders`, scouts) is essential; W1 roads (sites, traffic) and
ROADS_DESIGN 7.3 for bandit sites; 5b hideouts (bandit origins); the near-tier flora (forests must be dense near
the player: world trees are at 14% of native density far out); WISHLIST_WORLD night, fog and weather for
detection; stealth-siege detection (shared constants and the line-of-sight postfix).

**Risks:**
- Parked AI parties stuck for good if a release is missed (the watchdog, and an assert in `play:ambush`).
- Thin forests: if near-tier trees are sparse, "hiding in the forest" is visibly false. Check flora density at the
  candidate sites before building.
- The ambushed column must already be walking as real men; parties beyond the 3c full radius (350 m) are
  representatives only, so a trigger must wait until the target is inside the full tier.
- Being ambushed constantly on main roads would be tiresome: tune site counts and bandit strength.
- Crime: ambushing a party you are not at war with is native hostility (war for a ruler).

**Decisions:**
1. Do AI lords set ambushes, or only bandits?
2. Warnings when you are about to be ambushed: physical cues and scout reports only (proposed), or also a HUD hint?
3. A concealment readout for your own ambush: shown (proposed), or judged by eye?
4. Off-screen ambushes between AI parties: give the ambusher a simulation edge, or only show them near the player?
5. Can you ambush neutral parties (crime, and war if you are a ruler)?

---

## 8. Siege camp life

**Verdict:** the campaign already runs most of it: preparation progress, strategies, bombardment, food stocks,
starvation, low morale and desertion, AI sally-outs, and siege incidents (one is literally "bloody flux"). What is
missing is time and visibility: native sieges are short, a starving town never surrenders, and there is no disease
model. **Effort: 8-12 days**, after turn 4 (sieges in place).

**Native systems:**
- `SiegeEvent`, `BesiegerCamp` (`SiegeEngines`, `SiegeStrategy`, `IsPreparationComplete`, `BombardHitWalls`,
  `SetSiegeStrategy`), `SiegeEnginesContainer.SiegePreparations` and deployed engine slots,
  `SiegeEngineConstructionProgress` (`Progress`, `Hitpoints`, `IsConstructed`).
- `DefaultSiegeEventModel`: `GetConstructionProgressPerHour` (= sqrt(healthy men) / (man-days x 24), plus
  Engineering), `GetSiegeEngineDamage`, `GetCasualtyChance`, `GetColleteralDamageCasualties`. Preparations cost 48
  man-days: 400 men finish in about 58 campaign hours.
- Siege length: AI assaults when `BesiegerCamp.StartingAssaultOnBesiegedSettlementIsLogical` (strength ratio against
  a settlement advantage whose exponent falls after day 4). A strong army assaults after 1.5-3 days, i.e. **72-144
  real minutes** at our pacing.
- Food: `DefaultSettlementFoodModel.CalculateTownFoodStocksChange` (village income cut during a siege),
  `Settlement.IsStarving`; starvation **wounds** 10% of a garrison's regulars a day
  (`DefaultPartyHealingModel`), morale -30, loyalty and prosperity fall; never a surrender.
- Besiegers: normal food consumption, -5 morale a day when starving; `DefaultPartyDesertionModel` below morale 10.
- Sally-outs: `SallyOutsCampaignBehavior` every 4 hours (garrison plus allies over 2x the enemy nearby);
  `SandBoxSallyOutMissionController`. The defenders' `SiegeAmbushCampaignBehavior` (`menu_siege_strategies_ambush`).
- Incidents: `IncidentsCampaignBehaviour` fires 14% per hour while the player is in a siege (`DuringSiege`):
  `incident_bloody_flux`, `incident_besiegers_blues`, `incident_water_supplies`, `incident_mining`,
  `incident_at_the_breach`; effects like `CampaignIncidentEffects.WoundTroopsRandomlyWithChanceOfDeath`.

History: disease usually killed more besiegers than fighting. Henry V lost at least 15% of his army to dysentery at
Harfleur in 1415, and at Acre (1189-91) sickness killed most of the crusaders who died
([Weapons and Warfare: Harfleur](https://weaponsandwarfare.com/?p=13665),
[Acre](https://historyrise.com/the-role-of-disease-and-hygiene-during-the-siege-of-acre/)).

**What is new:**
- **The camp, physically** (on top of the siege design's camp and engines, GAMEPLAY_PLAN Phase 2 section 1):
  - siege works that grow with `SiegePreparations.Progress`: palisades, mantlets, earth banks and trenches toward
    the walls, as layer props shown in stages (25/50/75/100%);
  - men at work at the engine slots by day (agents at work points: digging, carpentry animations), sentries at
    night, camp fires, latrines, a hospital tent where the wounded and sick lie;
  - the camp grows dirtier with time (props), and a cemetery appears after the first deaths.
- **Disease:** a `SiegeDiseaseModel` per camp and per garrison: a daily chance and severity from camp size, days in
  place, season and heat, rain, water (a river or well within reach), the Medicine skill of the surgeon, and
  hygiene (a camp moved to fresh ground resets it). Effects: wounded men, some deaths, morale, and the native
  flux incident text. Visible as sick men at the hospital tent.
- **Starvation and surrender:** the town visibly starves (fewer stalls, thin crowds, food prices); after N days
  starving with low morale the garrison offers terms: a parley at the gate (section 6) for surrender with the
  garrison's lives, or the town's keys (`ChangeOwnerOfSettlementAction`, a peaceful handover variant).
- **Desertion:** besiegers below the morale threshold leave by night as real walkers slipping out of the camp
  (3c), which the player can stop or punish.
- **Sorties:** the native AI sally check, plus the defenders' night raids on engines (shared with the stealth
  sieges' sabotage: SIEGE_WISHLIST.md section 1). Fought in place (siege design section 4, sally-out role).
- **Longer sieges (decision):** with the new pressures, an assault becomes the attacker's choice rather than the AI's
  hurry. A siege of ten campaign days is about eight real hours, which fits "sit it out or storm it".

**Cost:** the siege layer is already planned (75-800 entities, +60-130 MB while loaded; the load-time problem is
listed in the siege spike). The camp's props and a few hundred idle men are within the walker cap. Disease and food
models are campaign-side, trivial.

**Dependencies:** turn 4 (sieges in place, siege layers, `SiegeEngineSync`), 3c (camp walkers), section 6 (gate
parley), WISHLIST_WORLD (season, weather, camps), stealth sieges for sabotage.

**Risks:** AI balance (longer sieges change the war's pace: wars of the campaign could stall); the siege layer's
18-20 s load (load at siege start, as planned); camp props near walls conflicting with engine paths.

**Decisions:**
1. Lengthen AI sieges (assault later, starve more), or keep native pace and add only the visible life?
2. Can starving towns surrender to terms?
3. Disease: on for both sides, and how deadly?

---

## 9. Your own properties as real places: workshop, house, castle hall

**Verdict:** workshops and fiefs are native and mostly work in the world already; **player houses do not exist in
1.5.5 or War Sails** (houses are only reserved by quests). The hall shows the realm's ruler and partyless nobles,
not "your court", and children never appear as agents. **Effort: 9-12 days.**

**Native systems:**
- Workshops: `Workshop` (`Owner`, `WorkshopType`, `Tag` "workshop_N", `ChangeWorkshopProduction`), `Town.Workshops`,
  `ChangeOwnerOfWorkshopAction.ApplyByPlayerBuying` / `ApplyByPlayerSelling`. `WorkshopMissionHandler(Settlement)`
  swaps `shop_prop` benches for `WorkshopType.PropMeshName1..6` and `shop_sign` for `SignMeshName`;
  `WorkshopsCharactersCampaignBehavior.AddShopWorkersToTownCenter` adds workers with `SpecialTargetTag =
  workshop.Tag`. The warehouse is `WorkshopsCampaignBehavior`'s roster per settlement, opened with
  `InventoryScreenHelper.OpenScreenAsWarehouse` (menu `manage_warehouse` or a worker's line). The Phase 4 audit
  found the bake strips `WorkshopAreaMarker`, so no worker spawns yet (small fix planned there).
- Houses: `house_1..3` locations (`CampaignData.LocationHouse1..3`), accessible only when reserved
  (`Location.ReserveLocation(name, doorName)`, used only by `ProdigalSonIssueBehavior`). The interiors already
  stream house pockets when you near their doors.
- The hall (`DefaultHeroAgentLocationModel.GetLocationForHero`): the **realm's ruler** and spouse on `sp_throne`
  (not the fief owner), partyless nobles, party leaders present, and the player's clan members when the player has
  full access; prisoners in the dungeon; `GuardsCampaignBehavior` fills guard spots. Refreshed on settlement
  entry, governor changes and prisoner changes.
- Family: `Hero.StayingInSettlement`, `Hero.HomeSettlement` (`UpdateHomeSettlement`), the spouse goes to the
  lordshall as a clan member; **children under 18 never spawn** (no settlement, and the location model requires
  `HeroComesOfAge`).
- Stash: `Settlement.Stash` (and War Sails' `Settlement.ShipStash`), `InventoryScreenHelper.OpenScreenAsStash`
  (menus `town_keep`, `castle`, `open_stash`), garrison via `manage_garrison`.

**What is new:**
- **Your workshop as a place:** the workshop area shows its type (signs and benches, Phase 4 fix), workers at work,
  your foreman as a talkable character ("How is business?": native income data), the warehouse chest as an
  interaction (the native warehouse screen), production changed by talking to him.
- **Your house:** buy or rent one of a town's `house_1..3` (a price by prosperity; a `PlayerHouseBehavior` reserves
  the location for you permanently). Inside (the existing house pocket): a chest (a private stash: a roster we
  keep), a bed (rest: the wait menu with a bonus, and the natural autosave point), a table (write letters:
  section 2), your spouse and children when they live there, a servant. Your house is the "home" where letters
  find you and where you hear the town's news first.
- **Your hall and court:** in a fief you own, the hall shows *your* court: you or your spouse on the throne seat
  when present (a prefix on the location model for the fief owner's family), your governor, clan members, your
  household (a steward who handles letters and garrison talk, a scribe, a chaplain or equivalent by culture, guard
  captain), petitioners (notables of the fief with issues, who come to the hall on court days), and **children**
  (spawned as agents in the hall or house, with a few lines, from age ~6; a decision, since native never shows them).
- The stash and garrison management become interactions on objects (the chest in the hall's treasury, the guard
  captain) instead of menus.
- *UI:* none new beyond prompts; the native screens open from objects and people.

**Cost:** per visit, a few more agents in pockets that already load (the hall cast is ~10-20 agents); houses are
already packed (house pockets load at their door). Negligible memory.

**Dependencies:** Phase 4 fixes (workshop areas, clan screen), interiors and turn 3b (seamless doors), section 2
(letters at home), WISHLIST_WORLD routines (court days, the household's daily round).

**Risks:** the location model prefix must not move heroes the campaign needs elsewhere (governors, prisoners);
children as agents need body properties and age-appropriate action sets (native has child agents in towns:
check that hero children render correctly at their age); house reservation conflicts with quests that reserve a
house (choose a free one).

**Decisions:**
1. Houses: buy, rent, or both? One per town?
2. Show your children as agents (new to Bannerlord)?
3. Who sits on the throne in your hall: you and your spouse (proposed), or native (the realm's ruler)?

---

## 10. Recognising factions by heraldry instead of floating name labels

**Verdict:** the world shows few floating labels already: the open-world mission has no name-marker view (the
SimpleMountedPlayer mission's view list is empty, and GameplayHost adds the HUD but not the markers). What remains
is the HUD's focus name and the battle overhead banners. The work is to show *who* by heraldry and colours, and to
give names only to people you know. **Effort: 3-5 days.**

**Native systems:**
- Name markers: `MissionGauntletNameMarkerView` (`MissionNameMarkerVM`, Alt, from
  `SandBoxViewCreator.CreateMissionNameMarkerUIHandler`), providers through `MissionNameMarkerFactory`
  (`DefaultMissionNameMarkerHandler`, `StealthNameMarkerProvider`; `PushContext(id, addDefaultProviders: false)` to
  replace them). Not in our world today.
- Focus name: `MissionMainAgentInteractionComponent` focus, `MissionGauntletAgentStatus` (`AgentInteractionInterfaceVM`),
  text from `Mission.FocusableObjectInformationProvider` (`GetHumanAgentTexts` uses `agent.NameTextObject`;
  `AddInfoCallback` runs our callbacks first). Our world adds this HUD (GameplayHost) for the interaction prompt.
- Overhead banners in battle: `MissionAgentLabelView` (Alt, or the always-show option); contours are dead code
  (`MissionAgentContourControllerView.IsEnabled` is a const false).
- Banners and colours: `AgentBuildData.Banner`, `BannerItem`, `ClothingColor1/2`; every `MissionWeapon` carries the
  agent's banner, so shields with `IsUsingTableau` show it (`GetTableauMaterial`); `Agent.SetClothingColor1/2`;
  `Clan.Color` / `Color2`, `Banner.GetPrimaryColor` etc.; settlement colours from
  `MissionAgentHandler.GetAgentSettlementColors`; 3c's banner bearers carry each party's banner.

**What is new:**
- **Names only when known.** An `AddInfoCallback` on the focus provider replaces a stranger's name with a
  description: "a Vlandian knight", "a guard in Ortysia's colours", "a lord under a red lion on white". The name
  appears once you have met (`HasMet`), been introduced, or a companion tells you.
- **Heraldry everywhere it was worn:** lords' parties (3c walkers) built with `ClothingColor1/2` from their clan and
  their clan banner on shields; lords and knights with the banner on a surcoat or caparison where the item supports
  a tableau; banner bearers per 100 men (3c); your own men in your colours.
- **Learning the arms:** the encyclopedia already shows every clan's banner; companions name banners they know
  ("Those are the colours of the dey Meroc", by their culture and Scouting), and the knowledge layer remembers
  which banners you have learned. Scouts report by banner ("a column under a black boar").
- **Battle labels:** a setting: native Alt overhead banners for allies, or none.

**Cost:** none measurable; tableau textures are already made for bearers and shields.

**Dependencies:** 3c (walkers' build data and bearers), section 0 (what you know), section 3 (recognition uses the
same banners).

**Risks:** lords' colours are often similar between clans of one realm; some armours do not take tableaus (native
look decides); the description needs culture and rank text for every troop type (templated).

**Decisions:**
1. Strangers unnamed until met (proposed), or names always on focus?
2. Battle overhead banners for allies: keep the native Alt option, or remove?

---

## 11. Music and ambient sound by region and situation

**Verdict:** the music system is fully reusable from a mission view; today the map's campaign music simply keeps
playing under our world (by the culture of the nearest settlement, and sea themes at sea), and **in-place battles
have no battle music**. Ambient parameters are set only by the map screen and town missions. **Effort: 4-6 days.**

**Native systems:**
- `MBMusicManager` (psai): `OnCampaignMusicHandlerInit`, `OnBattleMusicHandlerInit`, `OnSilencedMusicHandlerInit`
  (battle beats silenced beats campaign), `ActivateBattleMode` / `ActivateCampaignMode` / `DeactivateCurrentMode`,
  `StartTheme(theme, intensity, queueEndSegment)`, `StartThemeWithConstantIntensity`, `ForceStopThemeWithFadeOut`,
  `ChangeCurrentThemeIntensity`; theme pickers `GetCampaignMusicTheme(culture, isDark, isWarMode, isAtSea)`,
  `GetBattleTheme`, `GetSiegeTheme`, `GetBattleEndTheme`, `GetBattleTurnsOneSideTheme`. `MusicTheme` includes per
  culture campaign, dramatic and victory themes, battle themes, `StealthA`, and War Sails' sea themes.
- `SandBox.View.CampaignMusicHandler`, created by `MapScreen`, which still exists under our mission: it is what plays
  now.
- Mission music views: `MusicBattleMissionView`, `MusicSilencedMissionView` (taverns, indoors), `MusicStealthMissionView`,
  `MusicTournamentMissionView`, `MusicArenaPracticeMissionView`; War Sails `MusicNavalBattleMissionView`.
- Musicians: `SettlementMusiciansCampaignBehavior` (`MusicianGroup`, `SettlementMusicData`) needs
  `PlayerEncounter.LocationEncounter.Settlement` and `CampaignMission.Current.Location`, both of which our settlement
  visit sets.
- Ambient: `MissionSoundParametersView` (a default view) sets `SoundManager.SetGlobalParameter("MissionCulture" /
  "MissionProsperity" / "MissionCombatMode")` from `Settlement.CurrentSettlement`; the map's `MapAudioManager` sets
  "Season", "Daytime", "CampaignCameraHeight", and `MapWeatherVisualManager` the rain and snow beds ("Rainfall").
  APIs: `SoundManager.CreateEvent`, `StartOneShotEvent`, `SetGlobalParameter`, `SoundEvent.CreateEventFromString`,
  `SetParameter`, `SetPosition`; the `SoundPlayer` script. Scene-placed emitters are engine side.

**What is new:**
- **A `WorldMusicDirector` mission view** that owns the music in the world:
  - travel: the campaign theme by the *region* you are in (the culture of the realm or the nearest settlement, as
    native), dark when morale is low or you are a fugitive, sea themes on ships, quieter at night;
  - in-place battles: `OnBattleMusicHandlerInit` with `GetBattleTheme` and intensity by the fight's size and how it
    goes (`GetBattleTurnsOneSideTheme`, `GetBattleEndTheme`); sieges `GetSiegeTheme`; naval fights the War Sails
    themes;
  - indoors: silenced music with the tavern's own musicians (native `SettlementMusiciansCampaignBehavior` running
    for our pockets);
  - stealth, disguise and ambush waiting: `StealthA`;
  - silence as a choice: long stretches without music on the road (a setting).
- **Ambient by region and situation:** set the global parameters ourselves ("MissionCulture" by region, "Season",
  "Daytime", "Rainfall") each few seconds; stream positional ambient emitters like props: surf along coasts,
  rivers and fords (W0), forest birds by day and insects by night, wind on passes, sheep and bells near villages,
  the town bed near walls (`event:/map/ambient/node/settlements/2d/*` as a distance-faded bed until the town's own
  emitters take over); battle din heard from afar.
- *UI:* music and ambience volume use the native options.

**Cost:** music is already loaded; a few dozen positional emitters near the player (FMOD voices are cheap), a few
MB. No frame cost to speak of.

**Dependencies:** section 3 (disguise state), section 7 (ambush waiting), turn 4 (sieges), the naval path
(ships), W0 rivers and WISHLIST_WORLD weather and seasons for the beds.

**Risks:** whether the settlement packs kept their scene sound emitters (the bake cleans scripts: check a town for
ambient sound in game); the map's `CampaignMusicHandler` and ours fighting (take over by finalizing it while the
world runs, or by staying in battle/silenced modes which outrank it); psai themes ending abruptly on mode changes.

**Decisions:**
1. Music density on the road: native (rest 30-120 s between themes) or sparser with long silences?
2. Battle music in small skirmishes too, or only above a size?

**Status (branch `claude/sound-camera`, code only; `battle_settings.txt` `world_music=1`, off by default; test
`play:sound`):**
- **Decisions taken:**
  - 11.1: native density by default; `music_sparse=1` makes each rest three times as long.
  - 11.2: battle music only for fights of at least `music_battle_min` men near the player (default 15), so
    skirmishes stay quiet.
- **Built (`Gameplay/Audio/WorldMusicDirector.cs`):**
  - In-place battles: our own battle-music handler, which outranks the map's campaign handler. It plays
    `GetBattleTheme` by the fighters' majority culture and size (`GetSiegeTheme` in an assault), a start intensity
    by size, native intensity steps as men fall, the turns-one-side theme when the balance swings, then the end theme
    and back to the road.
  - Indoors: the silenced handler.
  - Ambient global parameters every 2 s:
    - culture and prosperity of the settlement you are in, else the region's;
    - combat mode;
    - season, daytime and rain. The world never had these: `MissionSoundParametersView` is not among its views, and
      `MapAudioManager` ticks only with the map screen.
  - `ambient_beds=1`: the native 2D settlement beds (city, keep, village / raided, tavern, arena) by where you are.
    Off by default until a town is checked for its own emitters.
- **Not yet:**
  - positional emitters (surf, rivers, birds, insects, wind, sheep): the FMOD strings bank stores names as fragments,
    so the event names need an in-game listing;
  - War Sails naval battle themes: naval fights use `GetBattleTheme`;
  - `StealthA` for stealth, disguise and ambush waiting (needs sections 3 and 7);
  - running the tavern musicians in the pockets.

---

## 12. First-person view and a cinematic photo mode

**Verdict:** first person is native and should already work (R toggles it); photo mode is native too but not in our
mission's views: adding one view gives it through the escape menu. A free or cinematic camera that moves away from
the player needs streaming to follow the camera. **Effort: 2-6 days** (1-2 for first person and photo mode, 3-4 for
the free camera).

**Native systems:**
- First person: `Mission.CameraIsFirstPerson`, toggled by `CombatHotKeyCategory.CameraToggle` (R) in `MissionScreen`,
  blocked by `SetCameraLockState` and `CanToggleCamera()`; options `FirstPersonFov` and
  `TurnCameraWithHorseInFirstPerson`.
- Camera control: `MissionScreen.CustomCamera`, `CameraBearing`, `CameraElevation`, `UpdateFreeCamera(MatrixFrame)`,
  `SetExtraCameraParameters`; `MissionView.UpdateOverridenCamera(dt)` (the hook RTS-camera mods use, their
  `FlyCameraMissionView`); the cinematic pattern of `MissionHideoutCinematicView` (`Camera.CreateCamera`,
  `CustomCamera = cam`, `Camera.LookAt`, `SetFovVertical`); fades through `ScreenFadeController`.
- Photo mode: `ViewCreator.CreatePhotoModeView()` (`MissionGauntletPhotoMode`, `PhotoModeVM`), entered from the escape
  menu (`MissionGauntletSingleplayerEscapeMenu`, which our world already adds), `MissionScreen.SetPhotoModeEnabled`
  (pauses the engine, `Scene.SetPhotoModeOn`), with roll, FOV, depth of field, exposure, vignette, colour grades,
  filters, hide agents and `Scene.TakePhotoModePicture`.

**What is new:**
- **First person:** verify in the world (mounted, in interiors, through portal doors, in battles); an option to start
  in first person; first person removes 3b's third-person camera risk at doors.
- **Photo mode:** add the view to GameplayHost's list; check the pause holds campaign time and streaming correctly.
- **Cinematic camera (not paused):** a free camera on a key, for watching battles and armies from above or riding
  along: `UpdateOverridenCamera` with smooth movement, keyframed paths (record points, play back with easing),
  look-at a target agent or formation, slow motion (`Mission.Scene.TimeSpeed`, which is native slow motion), and the
  photo-mode look settings. The world streaming centre (terrain cells, settlements, flora, party presence tiers)
  follows the camera instead of the player while it is free, with a range limit (for example 1.5 km) so memory
  stays inside the budget.
- RTS-style orders from the free camera (as the RTS Camera mod does) are a natural extension for big battles; out of
  scope here.

**Cost:** first person and photo mode none; the free camera moves the streaming centre, so a fast fly-over costs
the same streaming as a fast ride (keep its speed to a gallop's order, or accept pop-in).

**Dependencies:** none for first person and photo mode; the streaming centre for the free camera.

**Risks:** streaming that assumes the player is the centre (CellStreamer, settlement streaming, PartyPresence
tiers, interiors); the campaign party following the player while the camera flies (it should, the player stays
put); photo mode's engine pause and our campaign ticker.

**Decisions:**
1. Default view: third person (native) or first person?
2. Free camera range: tied to the player (about 1.5 km) or anywhere (with pop-in)?
3. Is the free camera allowed during your own battles (an RTS view), or only for watching?

**Status (branch `claude/sound-camera`, code only; `world_camera=1`, `photo_mode=1`, off by default; test
`play:camera`):**
- **Decisions taken:**
  - 12.1: third person by default; `first_person_start=1` starts the world in first person.
  - 12.2: the free camera is tied to the player, at most `free_camera_range` m away (1500). The world still streams
    round the player.
  - 12.3: for watching only. It is refused in your own fight and closes when one starts.
- **Built:**
  - Photo mode: native `ViewCreator.CreatePhotoModeView()` in the world's views, entered from the escape menu. It
    pauses the engine, so campaign time stops; the test checks it.
  - `Gameplay/Cameras/WorldCameraView.cs`:
    - Home toggles the free camera (`MissionScreen.CustomCamera`): W/A/S/D, Space / C for up and down, Shift for
      speed, the mouse to look. It stays above the ground.
    - The player stands, not controlled, and the campaign goes on.
    - End toggles slow motion (`Scene.TimeSpeed` 0.25).
  - First person is native (R).
- **Built later (G2, code only):** keyframed camera paths (`camera_paths`); `free_camera_streaming`: the frame governor's one stream
  anchor follows the camera, PartyPresence shows the parties near it with real men, so it flies up to `free_camera_far_range` (6000 m)
  from the player (near a settlement the player stands in, as far as keeps it inside its 1300 m unload radius); `free_camera_orders`
  (`Cameras/FreeCameraOrders.cs`): Enter makes the free camera a command view (cursor; the middle button looks), left click picks a
  formation, right click sends it or charges the enemy under the cursor, Z/X/V/N follow/hold/charge/retreat, Q picks all, all through the
  player's OrderController (native's own order flag looks from the player's eye and cannot aim from a flown camera);
  `free_camera_in_fights`: the camera may open in your own fight with orders on (the player's man fights on under his formation's AI).
- **Not yet:**
  - look-at targets.

---

## Recommended implementation order

The knowledge layer comes first because five features read it. Cheap, independent immersion items fit between
larger turns, since the game (one test at a time) is the bottleneck, not the code.

| Step | Feature | Effort (days) | Why here | Needs first |
|---|---|---|---|---|
| 1 | 12. First person and photo mode | 1-2 (free camera +3-4 later) | Nearly free, verifies the camera and pause in the world | none |
| 2 | 11. Music and ambient | 4-6 | Big immersion gain; in-place battles have no battle music today | none (beds richer after W0 and weather) |
| 3 | 0 + 1. Knowledge layer and physical news | 5-7 | Foundation for 2, D, 3, 4, 7 | none |
| 4 | 2. Messengers | 5-7 | Must ship with 1: offers rerouted from notices need couriers | 1; better with W1 |
| 5 | 10. Heraldry instead of labels | 3-5 | Small; feeds recognition and scouts | 3c |
| 6 | D. Dialogue: ask, share, act | 10-14 + writing 8-12 | Makes the knowledge layer playable | 0, W1, 3d; 5b for hideouts |
| 7 | 6. Parley | 7-10 | Uses 3c armies standing; strong moment | 3c, Phase 1 aftermath |
| 8 | 7. Ambushes both ways | 16-19 | The biggest; needs columns, roads, flora | 3c, W1, 5b, near-tier flora, weather |
| 9 | 3. Being recognised and disguises | 6-9 | Shares detection with stealth sieges and ambush | 0, 10; stealth-siege detection |
| 10 | 4. Crime and law | 8-12 | Builds on recognition | 3, W1 and toll points |
| 11 | 5. Companion banter | 4-5 + writing 5-8 | Content-heavy; best once camps and routines exist | 3c, camps (WISHLIST_WORLD) |
| 12 | 9. Properties as places | 9-12 | After Phase 4 fixes and seamless doors | Phase 4, 3b, 2 |
| 13 | 8. Siege camp life | 8-12 | After sieges in place | turn 4, 6 |

**Total:** about 100-145 days, of which about 20 are writing (dialogue, banter, lore), which can run in parallel
with code and be AI-drafted.

**Budget summary:** none of these features adds meaningfully to memory (the largest are the siege layer, already
planned, and ambient emitters: a few to tens of MB) or to frame time (event-driven campaign logic, a few model
evaluations a second, text layers). Ambushes and parleys stay inside one battle's 2,000-man budget; messengers,
bounty hunters and couriers are a handful of extra campaign parties. The free camera is the only item that can
raise streaming load, and it is range-limited.

## Key decisions for the user (all in one place)

**Information and people**
1. K screen and encyclopedia: live truth, or filtered by what you know? (1)
2. Your realm's news by real herald riders, or a computed delay? (1)
3. Can couriers be intercepted, yours and theirs? (2)
4. Sending a companion: a real riding party, or native's invisible delay? (2)
5. Can NPCs lie on purpose, or only be mistaken? Does false information move AI lords? (D)
6. Dialogue writing: by hand, or AI-drafted and edited? (D, 5)
7. Disguise by what you really wear, or the native pilgrim outfit? Do villagers report your passing? (3)
8. Can lords' armies hunt outlaws? Which goods are contraband? Keep native execution? (4)
9. Banter as subtitles or bubbles, unvoiced, how chatty? (5)

**War**
10. Can AI lords surrender? Can a duel bind the outcome? Stand-off always, or on request? (6)
11. Do AI lords set ambushes, or only bandits? Warnings physical only? Concealment readout shown? (7)
12. Lengthen AI sieges? Starving towns surrender to terms? Disease, and how deadly? (8)
13. Houses: buy or rent? Children as agents? Who sits on your throne? (9)

**Taken for the first build (branch claude/companions-properties, 2026-10-17; the doc's options, to revisit):**
- 5, banter: subtitles (the native quick-information line with the speaker's portrait), unvoiced (recommended),
  chattiness as a setting (`banter` 0 off, 1 rare, 2 normal; default normal). A starter set of lines (13 triggers,
  6 exchanges, campfire talk); the 5-8 days of writing are still to do. Stepping in on an exchange is walking up to
  one of them (the native talk). The campfire is an option of the camp menu: a fire is laid and the one or two
  nearest companions talk (a native multi-agent conversation), stories from the native wanderer backstories.
- 9, properties: houses are bought, one per town (no rent yet); children as agents only behind `property_children`
  (off); your hall's throne is yours and your spouse's (proposed). Petitioners: the town's notables with a request,
  on the first day of the week. The workshop foreman stands at a free town spot until the bake keeps the workshop
  areas. Not yet: letters at home (2), the household's daily round (routines), children's own lines, the hall's
  treasury chest as an object (the steward opens it).

**Immersion**
14. Strangers unnamed until met? Battle overhead banners? (10)
15. Music density on the road; battle music for small skirmishes? (11)
16. Default first or third person; free camera range and use in your own battles? (12)

## First cut in code: sections 3, 4, 6 and 10 (2026-10-17, `Gameplay/Society/`)

Code-only, compiled, not yet run in game. Each section has its own switch in battle_settings.txt, all off by
default: `society_heraldry`, `society_recognition`, `society_law` and `society_parley`. The play tests switch them
on for their own run: `play:heraldry`, `play:recognition`, `play:crime` and `play:parley`. The saved state is
`SocietyBehavior` (chunked JSON): known arms, introductions, regional repute, sightings and bounties.

**Decisions taken** (the doc's recommendation where it gives one):
- 3.1: disguise by what you really wear, recommended. No war gear, no shield, and none of your men within 150 m.
- 3.2: people who recognise you report it, as a sighting their realm keeps; bounty hunters ride to it. General
  news waits for section 0.
- 3.3: no night ban on disguise. Night cuts the face range to 3 m instead.
- 4.1: only bounty hunters and gate guards hunt outlaws, not lords' armies (the doc's default).
- 4.2: contraband is war gear in bulk (more than 10 weapons or armour pieces) into a town of a realm at war. It is
  not yet a ruler's policy.
- 4.3: tolls do not charge AI caravans; toll points are not built yet.
- 4.4: native judgement, including execution, is kept unchanged.
- 6.1: AI lords may surrender, rarely: only to a host three times stronger, less often if valorous, half as often
  with friends within 5 km.
- 6.2: a duel binds what was agreed in the talk: either the loser's host leaves, or it is for honour (±15 morale).
- 6.3: every lord-led battle gets a stand-off; attacking skips it.
- 10.1: strangers stay unnamed until met (proposed).
- 10.2: the native Alt overhead banners are kept.

**What is in:**
- **Heraldry (10):**
  - focus descriptions ("a lord in red and white", "an Imperial Legionary, the dey Meroc's man");
  - arms learned by meeting a hero of the clan, or from a companion of the clan's culture or with Scouting 75+;
  - lords' walkers in their clan's colours.
- **Recognition (3):**
  - a cue model combining face, fame and region, and colours;
  - a hostile gate passed in disguise (the native DisguiseDetectionModel, less for a known face), with the native
    disguise limits inside;
  - seen through: +10 crime and an arrest;
  - guards of a realm at war attack a player they recognise.
- **Law (4):**
  - crimes counted only when witnessed (30 m, line of sight);
  - the arrest talk: pay, yield (native judgement or prison) or resist (the guards attack until you are 120 m
    clear of them);
  - contraband searched at the gate;
  - outlaws (Severe crime) get bounty hunters, a bandit-clan party that rides to the last sighting and engages
    within 3 km;
  - the hunters disband when the crime is cleared.
- **Parley (6):**
  - the stand-off, held in OpenWorldBattles: 90 s, ended by a blow or by walking 300 m away;
  - the leader rides out, and the talk offers yield, binding duel, duel for honour, safe passage (when they are
    stronger) or the fight;
  - the bout: both champions immortal, it ends at a quarter of a champion's health, and the player's formations
    hold meanwhile.

**Not yet:**
- AI leaders calling a parley, other champions, and the on-screen stand-off banner;
- patrols challenging outlaws (needs the `ShouldConsiderAttacking` postfix);
- the line-of-sight postfix in native detection, and a suspicion indicator while disguised;
- greetings by name, scouts reporting by banner, and a wanted notice;
- toll points.
