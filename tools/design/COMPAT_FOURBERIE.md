# Fourberie in the world (compat workstream 8; design, 2026-12-06)

Owner: things-todo-wild. Mod: **Fourberie** 1.4.5.1 (core mod of the user's set). Code goes in `Gameplay/Compat/Fourberie/`.
It runs only when Fourberie is loaded (`AccessTools.TypeByName("Fourberie.FourberieBehavior") != null`, as CustomSpawnsCompat does).
We never edit or ship its files, and patch by type name only. Nothing here has been built or run.

## The player moment
"I come into Calioc after dark with a name in mind. The gang leader is already at the back table of the yard, a cup in front of him,
and I sit. He tells me what he can arrange. I choose a swindle, and it goes through. I ride out, and two days later in the market
a woman is telling her neighbour that someone fooled the tithe-reeve. At the next ford the lads I paid for stand at the roadside
and fall in behind me as I pass. When I have robbed a house, the neighbour who saw it is not hard to find."

Pillars: people with routines, systems shown in the world, land with a story.

## What Fourberie does (read from its DLL, 62 decompiled files, 34,000 lines)
It is a **criminal enterprise**: menus, a stealth mission and a UI screen. It has no quests, and it plants no rumours of its own.
- **Schemes** (`FourberieBehavior`, 18,000 lines). A "Scheme Room" game menu in a town (`town_fourberie`):
  - ten schemes: scam, larceny, rivalry, forced tribute, extortion, insurance, robbery, the grand heist (a caravan ambush), the gang
    trial, and incite a rebellion;
  - a partnership with the town's strongest **gang leader** (needs relation 40; `GangLeaderPowerInSettlement(Settlement)` is a public
    static method returning a Hero);
  - territories you hold, and a companion you promote to gang leader to run each (`_partnershipList`, `_territoryList`, `_assignedGl`,
    public static);
  - each scheme ends in a result menu (17 ids: `town_scamsuccess`, `town_scamfailed`, `town_plotsuccess`, `castle_robsuccess`,
    `village_exto_fail` and so on).
- **Hired lads** (`FourbBanditBehavior`, 5,000 lines). At a hideout: "Get some lads", "Request nearby bandits follow you", "War dog".
  Hired parties escort the player (`SetMoveEscortParty(MainParty)`), and `FourberieBehavior._banditsFollowers` (public static
  `List<MobileParty>`) holds them. They have dialogue ("So, what's the plan?").
- **Disguised entry** (`fb_town_disguised`: contact, sneak, bribe the guards, call lads) and a **stealth mission** (`FMissions.OpenStealthInsideMission`
  opens a new `FStealthMission` scene, with a detection marker UI and an `_alarmingWitness` list).
- **A safe house** (`FourbSafeHouseBehavior`), **a fight club** (`FourbFightClubBehavior`, adds characters through
  `LocationCharactersAreReadyToSpawn`), **a prison break** and **contracts**.
- **Crime:** a `CrimeModel` wrapper adds Fourberie's daily crime-rating change.
- **Politics:** it only listens to native events (war, deaths, clans, kingdoms, raids). Those already reach the world (MOD_PLACES.md).

## What is wrong in our world
1. Every scheme, every hideout option and every disguised-entry option is a **game menu** over the world (workstream 2 turns menus into
   talk; the generic adapter is theirs).
2. Its stealth mission opens a **new scene**: a loading screen out of the seamless world.
3. Sargot's tavern is shut on every world from vc12 on (D166), so the "Scheme Room" has no room to sit in.
4. The lads wait wherever the hideout put them; the player never sees them gather.
5. A crime done in a town has no witnesses in the world, and a successful scheme leaves no word behind.

## Hooks, switches and cost (build order F3, F4, F1, F2)
| | Hook | Our side | Switch | Days |
|---|---|---|---|---|
| **F3 Rumours** | `GameMenuOpened` (native event) with the result menu ids; the player stays in the menu | A scam, larceny, rivalry, insurance or incite that succeeds plants a Knowledge **rumour** (Truth: False) at the settlement; couriers and travellers carry it to the market, and anyone asked "What news?" tells it the next day. A failure is a Crime fact about "a stranger". | `compat_fourberie_rumours` | 1 |
| **F4 Witnesses** | the same result menus; the native crime rating (`IFaction.MainHeroCrimeRating`) | A crime in a town or a castle becomes an R-150 Deed (kind Crime) held by the people of the cast in sight (R-92 line of sight), who tell it. With a crime rating, guards in the cast turn to watch the player. Stealth missions are not touched. | `compat_fourberie_witnesses` | 1.5 |
| **F1 The back table** | `GangLeaderPowerInSettlement` (public static), the `town_fourberie` menu options | In the evening the gang leader sits at the yard's second table (where our tavern yard puts its drinkers; D166), or the room's back corner when the room loads. Sitting with him opens the Scheme Room as **talk**: each scheme is one of his lines, through workstream 2's menu-to-talk adapter (`NativeMenuOption` mapping), which runs Fourberie's own consequence. | `compat_fourberie_table` | 1.5 |
| **F2 Hired blades** | `FourberieBehavior._banditsFollowers` (public static); the parties' `SetMoveEscortParty` | A new follower party is shown standing at a roadside spot about 200 m outside the settlement or hideout; it falls in behind as the player rides past. It is talkable with Fourberie's own `bandit_followers` lines. | `compat_fourberie_lads` | 2 |

Total about 6 days. Everything reads Fourberie's public statics and menu ids by name, and changes none of its state. Each switch is ON and
inert without Fourberie.

## Built: F3 and F4 (relay 12-06: start with these; bind by name and stand down; re-read 1.5.7.2 before F1 and F2)
`Gameplay/Compat/Fourberie/FourberieWorld.cs` (the game side), `Logic/FourberieRules.cs` (the rules; `FourberieRulesTests`). Switches
`compat_fourberie_rumours` and `compat_fourberie_witnesses`, both ON. No patch and no reference to Fourberie's DLL: it listens to the
**native** `CampaignEvents.GameMenuOpened` and reads the menu's id, so a menu that no longer exists in a newer Fourberie never fires and
the hook stands down by itself. The 16 ids are those of 1.4.5.1 (the spy scan's `town_scansuccess` is left out on purpose). The behaviour is
added only when `Fourberie.FourberieBehavior` is loaded, and it logs the mod's assembly version at session start.
- **F3, the rumour.** A scam, an incited rebellion, a forced tribute, extortion or a gang trial plants hearsay ("They say someone has been
  cheating the stalls of Calioc. Count your change."): no doer, no player. It is a Knowledge rumour (`Truth.Distorted`) at the place, due
  10-22 hours later, at most 3 a day, never the same line twice while it is on its way. Hourly, due ones are added; the market tells them
  as it tells any news. Rumours still on their way are not saved.
- **F4, the witness.** A murder, a heist, a robbery, sabotage or a prison break is a crime.
  - Seen (`LawLogic.Witness`: someone within 30 m with a clear line) or failed (caught): the player's R-150 Crime deed ("broke into the
    strongroom at Sargot Castle"). It is held by those in sight, told by the keeper, shifts prices, and companions remark on it. The town
    notes the sighting for its guards (`SocietyBehavior.NoteSighting`, +1 repute), and the witness is named in the log.
  - Unseen: news of an unnamed crime ("... No one saw who did it.").
  - Fourberie's own crime-rating changes are not repeated.
- **Guards turning to watch** (the design's "guards watch") is not built: forcing guards into the player's menu moment is risky. The sighting
  is what the guards' later behaviour reads.
- **The same menu opening twice** (back from an inventory) is one scheme (2 hours).

### The user's checklist (Fourberie loaded)
1. Pull off a scam, or incite a rebellion, in a town. The log has `fourberie: a Scam worked in ...; the market has it in ~N h`. Next
   day, ask an innkeeper or anyone "What news?": they say "They say ..." with no name in it.
2. Rob a castle's strongroom with someone about. The log has `seen by <name>`, and the keeper of that town later speaks of a stranger's
   crime (or your name, if you are renowned).
3. Do it with no one near. The log says it was not seen, and the news has no doer.
4. Nothing opens a menu or a popup that Fourberie did not already open.

## F1's shape, from ambient-talk's adapter (claude/mod-menus-as-talk 8059634e; their note of 12-06; to build after the 1.5.7.2 re-read)
Read their `tools/design/MOD_MENUS_AS_TALK.md`, and the header of `ModuleData/ModMenuTalk/mod_menu_talk.tsv`.
- **A row** is keyed mod / menu / option (`Fourberie / town_fourberie / town_visitscam`) and carries: `speaker`, `line` (what the player says; blank uses
  the option's own text), `answer` (optional), `how` (`run`: the option's own code runs when the talk ends; `menu`: its menu opens over the world) and `note`.
  There is no condition column: the option's own condition is asked against the hidden visit menu, so a row works only during a visit, and an option whose
  condition reads its own menu's context needs `how=menu`. The 1.5.7.2 re-read says which.
- **What I ship:** `CalradiaWorldEngine/ModuleData/ModMenuTalk/fourberie.tsv` (same header; the adapter reads every .tsv in that folder; I am its only
  writer), and at session start `ModMenuTalk.RegisterKind("mod_fourberie_gang", (hero, character) => hero != null && hero == GangLeaderPowerInSettlement(Settlement.CurrentSettlement))`
  (ModMenuTalk.cs:49), read by type name, not referenced. Rows then name `mod_fourberie_gang` as their speaker, and only the gang leader offers them.
- **Reaching it:** the player talks to him ("I have other business with you." on his main options). My part is to open a talk with him when the player
  sits at the yard's second table: `OpenWorldConversations.Instance.StartTalk(agent)`.
- **Their table already has 10 Fourberie rows** from aii-wave1's scan (the pit, the back streets, the keep's scheme room), as notable, lord or guard.
  `town_fourberie`'s own options (scam, larceny, ... "Incite a rebellion") were not in that scan: probably built at run time. Once the re-read settles
  which are the gang leader's, tell ambient-talk, and they take those rows out of theirs so every notable does not offer them.

## Left for later (a decision, not built here)
- **The disguised entry and the stealth mission.** The sneak and bribe options become talk with the gate guard (workstream 2). The
  mission itself, a new scene, stays off in our world until someone decides how to run its detection in the open world.
- **The safe house and the fight club** use settlement locations. Whether they open in our world at all is not known.

## Coordination
- **There is no port** (mod-audit, 12-06). The fix is the author's own v1.5.7.2, which FourberieNaval already requires; it is not on disk yet
  and the relay is asking the user to download it. The installed 1.4.5.1 (07-17) does not load on 1.5.7, and Fourberie and FourberieNaval are
  held out of the launch batches until then. **F1 and F2 wait for it**: I re-read the 1.5.7.2 DLL first. The `.bak_147` beside the installed
  file (05-23) is not ours, and its origin is unknown. F3 and F4 read only native menu ids and need nothing of Fourberie's code, but they
  only run once it loads.
- **If a load-time rewriter ever covers Fourberie** (mod-audit): it only redirects calls to removed game members and adds missing abstract
  members. It never renames Fourberie's own fields, methods or menu ids, so these by-name hooks stay valid.
- **Workstream 2** (ambient-talk + aii-wave1) owns the menu-to-talk adapter that F1 uses.
- **living-letters** owns Diplomacy and Bellum news, so pacts and factions are not here (they have D1 and B1).
- The incident, wave 2 and mod-places work are not touched.

## Risks, and the check that retires each
- **The scheme's consequence needs the menu context.** F1 runs Fourberie's own delegates through the menu option machinery, so
  its logic is untouched; if one needs a state the world lacks, the option stays a menu and one log line says so.
- **Holding the lads at the roadside fights Fourberie's AI,** which re-asserts the escort every tick (`SetMoveEscortParty` at five sites). F2
  may instead show them as arriving and leave their AI alone; the first slice is read-only (show and talk).
- **Rumour spam.** One rumour per scheme, 3 a day, 6-day life.
- **A shut tavern** (D166): the table is the yard's until the world deploy carries the tavern row.

## Not checked
- All of it: nothing is built; the page is read from the decompile only.
- I read the installed 1.4.5.1 (07-17), which does not load on 1.5.7. 1.5.7.2 may differ in members and menu ids.
- Whether Fourberie's talk lines (`bandit_followers`) start for a hired party shown by PartyPresence.
- How the result menus carry the scheme's kind and town (read from menu ids, not from state).
