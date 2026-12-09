# Mod-made happenings take place somewhere real (mod_places; workstream 4 of MOD_COMPAT_PLAN)

Owner: things-todo-wild (relay 12-06). Branch `claude/r-147-mod-places` (on the mod-audit branch `claude/mod-audit-c59279`).
Switches, all ON and all inert without the mods: `mod_places`, `mod_quest_scenes`, `diplomacy_news` (Diplomacy's rebel factions only). Offline-proven only
(ModPlaceRulesTests); nothing here has run in a game.

## The player moment
"A Weekly Quests rebellion breaks out in Calioc. That evening the innkeeper tells me, and the quest giver still stands in the
village square where the quest put him. A clan raising a faction against the king is told in the towns, not just printed in a
chat line I might have missed."

Pillars: land with a story; people with routines; systems shown in the world.

## How each named mod starts its things (read from the decompiles, 12-06)
Decompiles are in `C:\Users\tjgg2\cwe_wild\r147\moddec` (scratch, not shipped).

| Mod | What starts a thing | Names a place how | What we do |
|---|---|---|---|
| **Weekly Quests** 1.5.5 | 33 quest classes (some are bases and helpers), derived from `WeeklyQuestBase : QuestBase`. The player takes them from a guild game menu (`WQGuildMenuBehavior`). Its "emergency" quests start themselves with `StartQuest()` on a rebellion, an army, a siege, a rescue or a bandit event. | 9 `AddTrackedObject` calls (a party, a village, a town, a VIP hero); the others hold `Settlement`, `Hero` and `MobileParty` in fields. | **The bridge, in full** (below). The guild menu is workstream 2's. |
| **Meaningful Quests** (QuestRenownReward) | Starts nothing: on `OnQuestCompleted` and `OnIssueUpdated` it gives renown and gold for any non-story quest. | None. | Nothing to bridge. It needs no place, so it works unchanged. |
| **Random Events** 1.3.6 (module `1410`, `RandomEvents.dll`; the audit called it data-only, but it has a DLL) | One `RandomEventBehavior` on the hourly tick picks a `BaseEvent` (55 event classes). Each shows an `InquiryData` popup and changes the party at once. No `QuestBase`. | In 42 files, only as text variables ("{ratSettlement} lost 20% of its food"), for example `GranaryRats` and `DiseasedCity` over the player's own fiefs. | No object to read. `ModPlacesBehavior.NoteText(source, text)` takes a popup's text, finds a settlement named in it and holds it as news there. **Workstream 2** calls it where it turns popups into talk, so there is no second patch on `ShowInquiry`. |
| **Fourberie** 1.4.5.1 | Banditry, safe houses, the fight club, contracts and the bandit connection are **game menus** and settlement **location scenes**. Chat lines say a band is following you. No `QuestBase` subclass (the type names in the DLL are references only). | Menus at a hideout ("the cove"), and locations. | Its politics events are native (see section 3). The menus are workstream 2's. Location scenes are an open question (below). |
| **Diplomacy** 1.5.7 | Wars, peace and fiefs go through native actions. Non-aggression pacts and rebel factions it keeps in its own state, with a chat line. Its `DiplomacyEvents` carry messengers, peace proposals, banner changes and war exhaustion. | Kingdoms and clans. | Section 3. Its treaties are living-letters' (D1 `crier_treaties`); its rebel factions are told here. |
| **Bellum Civile** 1.1.8 | Civil wars through native actions (`DeclareWarAction` 19 calls, `ChangeOwnerOfSettlementAction` 20, `ChangeKingdomAction` 29, `MakePeaceAction` 11, `DestroyKingdomAction` 9). Its succession and policy screens are menus. | Kingdoms and settlements. | Native events already carry it. `WorldStory/BellumWorldEvents` also reads its faction list daily. |
| Others with `QuestBase` | A scan of the installed DLLs' metadata strings (`modscan.tsv`; names only, nothing run) found 60 mods that reference `QuestBase` or `IssueBase`, and 21 that reference both `QuestBase` and `StartQuest`. Among them are Guilds of Calradia, Brigand Bands, Homesteads Reloaded, Artems Hunts, Warlord, Call to Banners, Magnum Opus, Lowborn, Machination, Jomsborg Pirates and Dramalord. A name in the metadata is a reference, not proof that the mod makes quests. | A quest's giver, tracked objects and fields. | The same bridge, per game type, with no per-mod code. |

## 1. The bridge (quests): `Compat/ModPlaces.cs`, `Logic/ModPlaceRules.cs`
A quest is a mod's when its class lives in an assembly that is neither the game's (`TaleWorlds.*`, SandBox, StoryMode, NavalDLC) nor
ours. Nothing is per mod. For each such quest the bridge reads, as native knows it:
- the **giver** (`QuestBase.QuestGiver`);
- the **tracked objects** (`QuestManager.GetAllTrackedObjectsOfAQuest`): settlements, heroes and parties;
- the **fields** of the quest's class (and its bases) typed `Settlement`, `Hero` or `MobileParty`, read once per type by game
  type, never by the mod's own names.

Then three things follow.

**1. The hero stands there (`mod_quest_scenes`).** A quest puts its people into a settlement by listening to
`BeforeMissionOpened` (and `OnMissionStarted`, `AfterMissionStarted`, `OnMissionEnded`). In our world the settlement mission
opens once, at load, so those listeners never fire again.
- `Quests/VisitMissionEvents` already replays them per visit, but for an allow list of four native quests.
- A mod's quest that is still going is now on that list (`ModPlacesBehavior.AllowsListener`, called in
  `VisitMissionEvents.Listeners`), so the people it adds stand in the cast, are kept by the dusk redo (`QuestPlaced`) and follow
  the player if the quest says so.
- A listener that throws is caught and logged, as for the native four, and never stops the visit.

**2. Someone tells the player (`mod_places`).**
- A quest start is a Knowledge fact (`FactKind.Other`, Local) at the settlement it names:
  - the giver's settlement first;
  - else the first settlement named;
  - else the settlement a named hero stands in;
  - else the settlement a named party is in.
- The line is "Arwen of Calioc asks for help: <title>." It is held there and by those in sight, carried by couriers and travellers,
  and told by the inn keeper, by "What news?" and on the notice board, like any news.
- Its end is news too ("... has what was asked", "... has given up on").
- Limits:
  - Each quest once.
  - At most 6 a day (`ModPlaceRules.Told`).
  - An unrendered title ("{=...}") is no news.
  - A line already held is never added twice (a loaded game).

**3. R-162's minimap marker.** `ModPlacesBehavior.Markers` lists one marker per named place:
- its kind, its map position, its label (the quest title), its source mod, and whether it is the giver;
- `ModPlacesBehavior.Changed` fires after any change;
- a quest's log entries (`QuestLogAddedEvent`) re-read its places, since a quest's targets change as it goes.

The minimap is not built yet. R-162 reads these two members.

## 2. Mods' popups and messages that name a place
`ModPlacesBehavior.NoteText(source, text)` is the entry point. It finds the longest settlement name in the text and holds the line as
news there, once. It is not wired to any popup yet: workstream 2 owns the popup interception, and a second patch on
`InformationManager.ShowInquiry` would race it.

## 3. Do Diplomacy, Bellum and Fourberie events still reach the world?
The crier (`Alive/ProclamationsBehavior`), the news (`Knowledge/LogFacts`: native log entries) and the world story
(`WorldStory/NativeWorldEvents`) all listen to **native** events. A mod's event reaches the world when it goes through a native
action. Read from the decompiles:

| Event | Goes through | Reaches the world? |
|---|---|---|
| Diplomacy: war declared, peace made | `DeclareWarAction`, `MakePeaceAction` (native events `WarDeclared`, `MakePeace`, and the native log entries) | **Yes**: the crier, the news, the story |
| Diplomacy: fief granted, returned | `ChangeOwnerOfSettlementAction` (`OnSettlementOwnerChangedEvent`) | **Yes** |
| Diplomacy: rebel kingdom founded | `DeclareWarAction.ApplyByKingdomCreation`, a new `Kingdom` (`KingdomCreatedEvent`) | **Yes** |
| Diplomacy: **non-aggression pact**, alliances, trade pacts | `DiplomaticAgreementManager.RegisterAgreement` and a chat line (the pact); native events (alliances, trade) | **living-letters' D1 `crier_treaties`** (claude/ws8-diplomacy-bellum): the crier and a fact, once. Not here, so the player never hears a pact twice |
| Diplomacy: **a faction raised in a kingdom** | `RebelFactionManager.RegisterRebelFaction` and a chat line only | **No, until now**: `diplomacy_news` (below). Bellum's own factions are living-letters' B1 `compat_bellum_cries`, which does not cover Diplomacy's |
| Diplomacy: messengers, peace proposals | its own `DiplomacyEvents.MessengerSent`, `PeaceProposalSent` | No. Left: they are moves, not news |
| Diplomacy: kingdom banner changed | its own event | Not needed: castle guards read `OwnerClan.Banner` when they spawn. **Not checked in game.** |
| Bellum Civile: civil wars, defections, settlements changing hands, kingdoms destroyed | `DeclareWarAction`, `ChangeKingdomAction`, `ChangeOwnerOfSettlementAction`, `DestroyKingdomAction`, `MakePeaceAction` | **Yes**, plus `BellumWorldEvents` reads its faction list daily |
| Bellum: policies, succession, laws | its own screens, with map notifications (64 references), and perhaps native kingdom decisions | Not read in this pass. If it uses `KingdomDecision`, the crier hears it (`KingdomDecisionConcluded`) |
| Fourberie: wars, deaths, clans and kingdoms destroyed, raids | native events (`WarDeclared`, `HeroKilledEvent`, `OnClanDestroyedEvent`, `KingdomDestroyedEvent`, `RaidCompletedEvent`) | **Yes** (these are listened to, not made, by it) |
| Fourberie: banditry, safe house, fight club, contracts | game menus and location scenes | Workstream 2 (the menus); the location scenes: open question |

**What `diplomacy_news` adds** (`Compat/DiplomacyCompat.cs`; by type name, with no reference to its DLL; a read-only postfix):
- `RegisterRebelFaction` (a faction raised) becomes a Knowledge fact ("Clan Ismund has raised a faction against the rule of
  Vlandia: ..."), held where the sponsor clan's leader stands.
- It is only called when a clan raises a faction, never when a game loads (checked in the decompile).
- A type or member not found turns it off with one log line.
- **The pact patch was dropped (relay 12-06).** I had patched `RegisterAgreement` too, to tell a pact as a fact and a proclamation.
  living-letters' D1 `crier_treaties` does that for pacts, alliances and trade pacts, and a pact would have been told twice.
  Their patch is on `FormNonAggressionPactAction.Apply`. `RegisterAgreement` is the narrower choke point (a public static method on an
  internal class, called only when a pact is formed), which they may prefer.

## Cost
Built in this session: the rules and their tests (0.5 day), the quest bridge (0.5), Diplomacy's faction patch (0.1), this document. Left:
the minimap marker belongs to R-162; the popups to workstream 2.

## The user's checklist (with the mods loaded)
1. **Weekly Quests:** take a quest from the guild. The log has `mod places: WeeklyQuests's quest "..." names N places`. The inn keeper of
   the settlement it names tells it ("What news?"); when the quest ends, he tells that too.
2. **A person placed by a quest** (a quest that adds characters to a village or town, such as Weekly Quests' hideout or rescue
   quests, or Dramalord's): visit the settlement; the person stands in the cast. The log has `quests: replayed before mission
   opened: ... quest listeners`.
3. **Diplomacy:** have a clan raise a faction (its civil war). The log has `diplomacy news:`, and the inn keeper tells it. Pacts are
   living-letters' to check.
4. **No double news:** a quest the game or we made (native issues, our own R-126 quests) is never told by this bridge. The log
   has no `mod places` line for it.
5. **No popups from us:** none of this opens a menu or a popup.

## Risks, and the check that retires each
- **A mod listener misbehaves when replayed per visit.** Each is caught and logged, as for the native four. Retired by the
  user's first visit with Weekly Quests going. The switch is `mod_quest_scenes=0` for a fault.
- **A quest names far too many places** (a quest that holds every settlement in a field). The news is held at one place, and one
  fact per quest; the markers are one per named place. A cap on markers is a decision for R-162.
- **Facts at the wrong settlement.** The giver's first, which is where a player would hear of it. Not checked in game.
- **Diplomacy's types change** in a later version. By type name, with a log line if not found. Checked against 1.5.7 only.

## Not checked
- None of this has run in a game: no compile of the new files yet, no xUnit run, and no mod loaded with it.
- Which of the ~30 Weekly Quests actually put people into locations (the replay only helps those that do). The decompile shows
  the tracked and field objects; the location calls were not traced quest by quest.
- The 21 mods that reference both `QuestBase` and `StartQuest` were found by a string scan of their DLLs (`modscan.tsv`) and
  not read, so which of them really make quests is not known.
- Fourberie's safe house and fight club use settlement locations: whether they open in the open world at all.
- Bellum's policies and laws, and its map notifications.
