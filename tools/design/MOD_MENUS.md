# Mod menus in the open world: what each option becomes (workstream 2 of the mod compatibility plan, 2026-12-06)

Owner: aii-wave1 lane, the scan half; ambient-talk (R-94) builds the talk adapter from the visit table. Plan:
`roadmap/MOD_COMPAT_PLAN.md`. Rule (the user, 12-05): no menus over the world; the player meets a mod's feature as a
person, a place or a line of talk.

## How it was read

Cecil only (the mod's DLL is never loaded or run). For every installed module's DLLs, each call to `AddGameMenu`,
`AddWaitGameMenu` and `AddGameMenuOption` was read with the string constants pushed before it (menu id, option id, option
text) and the two delegates passed to the option (its condition and its consequence). From those:

- **Condition flags:** the condition delegate's body is searched for `IsTown`, `IsVillage`, `IsCastle`, `IsHideout`,
  `CurrentSettlement`. An option that tests a settlement kind is a visit option.
- **leads_to:** the consequence delegate's body is searched for `SwitchToMenu` / `ActivateGameMenu` / `ForceSwitchToMenu` and the
  menu id it passes. A menu reached from a visit menu is a visit submenu (followed to the end).
- **Menus in XML:** none. Game menus are code in Bannerlord; the `GameMenu` strings in mods' XML are translations of their text.
- **Coverage:** 88 modules with menus (of 473 modules with DLLs, 1,036 DLLs read, 39 unreadable). 1,676 options and 208 menus. Our own
  modules and scratch copies are left out.

Scanner source: `tools/mods/MenuScan.Program.cs.txt` (a .NET 8 console project with `Mono.Cecil` 0.11.5; copy it to a folder as `Program.cs`).

## What the scan cannot see (so the table is a lower bound)

- A menu id or text built at run time (a variable, a format) reads `?`: 10 options.
- A submenu whose link from a visit menu goes through a helper method is found by its **name** (words like bank, tournament,
  education, council, workshop, hire, guild, petition) and marked "submenu found by its name" in the note column.
- A menu entered by an event handler (an ambush, a quest) has no visit parent: it is an **event** if its id is native's encounter
  family, and **own place** if its id says hideout, island, cove, homestead, enlisted, camp, port and so on; otherwise **other**.
- **Map-only** mods (borders, banners, icons, camera) define no menus at all, so this scan lists none; the audit
  (`MOD_AUDIT.md`) names them.

## The four kinds, with the counts found

| Kind | What we do | Options found |
|---|---|---|
| **Visit option** (on a town, village or castle menu, or a submenu below one) | A line of talk with the right person (the adapter: option id, speaker type, line that calls the mod's own consequence code) | 867 |
| **Idle wait** (`AddWaitGameMenu`, and native's party and army waits) | Hidden while moving, shown at a halt or in camp (Serve as Soldier's way) | 122 wait menus in 24 mods; 36 options |
| **Event needing an answer** (encounter family, siege strategy, hideout, a raid) | Stays as it is. Hiding one stalls the event | 253 |
| **Own place or camp** (a mod's hideout, island, homestead, retinue camp, port) | The mod's place is entered from the map or by an event; it needs its own world spot (workstream 4's place bridge) | 338 |
| **Other** (not reached from a visit menu, not a wait, not an event) | Reviewed by hand, listed in the TSV's source rows | 182 |

Wait menus by mod: ServeAsSoldier: 24, Enlisted: 22, BannerKings-AD1259: 11, Fourberie: 11, BannerKings: 9, BannerKings.Redux: 9, Education: 9, Machination: 5, XorberaxLegacy: 4, Bannerlord.Economy_Overhaul: 2, and 14 more with one or two.

MBFastDialogue alone replaces the whole encounter menu with a talk (196 options): it is the one mod already doing for events what
this plan does for visits, and its options are all kept as events.

## The visit table for the adapter

File: `tools/design/mod_menu_visit_options.tsv` (867 rows; columns exactly as ambient-talk asked: `mod`, `menu`, `option`, `speaker`,
`text`, `leads_to`, `note`). `mod` is the module id from SubModule.xml. `speaker` is a word guess from the option and menu ids and
text (merchant, notable, innkeeper, lord, guard; village options default to notable); the adapter's owner checks each row.
`leads_to` is filled for 223 rows (the options that open another menu: those open the native menu briefly, by design). Counts by
guessed speaker: notable 388, lord 240, merchant 114, guard 68, innkeeper 57.

By mod (all kinds):

| Mod (folder) | Visit | Wait | Event | Own place / camp | Other | Total |
|---|---|---|---|---|---|---|
| MBFastDialogue | 0 | 0 | 196 | 0 | 0 | 196 |
| Fourberie | 28 | 10 | 8 | 50 | 37 | 133 |
| Enlisted | 5 | 0 | 0 | 83 | 5 | 93 |
| BannerKings-AD1259 | 59 | 8 | 0 | 10 | 4 | 81 |
| ServeAsSoldier | 54 | 3 | 6 | 0 | 18 | 81 |
| GuildsOfCalradia | 22 | 3 | 2 | 51 | 1 | 79 |
| Machination | 74 | 0 | 0 | 0 | 1 | 75 |
| Bannerlord.Economy_Overhaul | 11 | 0 | 1 | 29 | 20 | 61 |
| Education | 60 | 0 | 0 | 0 | 0 | 60 |
| FamilyControl | 53 | 0 | 0 | 0 | 1 | 54 |
| FourberieNaval | 0 | 0 | 0 | 48 | 1 | 49 |
| IronAndBlood | 43 | 0 | 0 | 0 | 4 | 47 |
| NightmareSailsUltimate | 16 | 3 | 16 | 8 | 2 | 45 |
| BannerKings.Redux | 35 | 0 | 2 | 1 | 4 | 42 |
| HomesteadsReloaded | 0 | 0 | 0 | 36 | 0 | 36 |
| BannerKings | 26 | 0 | 0 | 1 | 4 | 31 |
| FaithsOfCalradia | 30 | 0 | 0 | 0 | 1 | 31 |
| TournamentsXPanded | 14 | 0 | 0 | 0 | 14 | 28 |
| ArenaOverhaulRedux | 27 | 0 | 0 | 0 | 0 | 27 |
| BetterEconomy | 27 | 0 | 0 | 0 | 0 | 27 |
| Byzantium1071 | 22 | 0 | 0 | 0 | 1 | 23 |
| TakeHideouts | 0 | 1 | 7 | 9 | 5 | 22 |
| XorberaxLegacy | 18 | 2 | 0 | 0 | 0 | 20 |
| Bannerlord.Procedural.Troops | 17 | 0 | 0 | 0 | 0 | 17 |
| BannerlordExpanded.SettlementInteractions | 17 | 0 | 0 | 0 | 0 | 17 |
| I_Swear_Fealty | 16 | 0 | 0 | 0 | 1 | 17 |
| Raided Village Rebuild System | 16 | 0 | 0 | 0 | 1 | 17 |
| LipottyTroops | 14 | 0 | 0 | 0 | 1 | 15 |
| WeeklyQuests | 6 | 1 | 1 | 2 | 4 | 14 |
| LessMenusMoreImmersion | 6 | 0 | 0 | 0 | 6 | 12 |
| ArtemsHunts | 8 | 0 | 0 | 0 | 3 | 11 |
| RaiseRelationWithTownAndVillage | 10 | 0 | 0 | 0 | 0 | 10 |
| BannerLord.Banks | 9 | 0 | 0 | 0 | 0 | 9 |
| BannerlordPlus | 5 | 0 | 1 | 0 | 3 | 9 |
| DynamicTroopEquipmentReupload | 9 | 0 | 0 | 0 | 0 | 9 |
| ImprovedHireMercenaries | 5 | 0 | 0 | 0 | 4 | 9 |
| WorkshopsAdvanced | 6 | 0 | 0 | 0 | 3 | 9 |
| HotButter | 7 | 0 | 0 | 0 | 0 | 7 |
| MagnumOpus | 7 | 0 | 0 | 0 | 0 | 7 |
| ManYourBattleStations | 7 | 0 | 0 | 0 | 0 | 7 |
| MolochsDuels | 0 | 0 | 0 | 0 | 7 | 7 |
| JoinAnyBattle | 0 | 0 | 3 | 0 | 3 | 6 |
| LongerMercenaryContracts | 6 | 0 | 0 | 0 | 0 | 6 |
| TroopDesigner | 3 | 0 | 0 | 0 | 3 | 6 |
| WarSails_Patch_EOE | 3 | 0 | 1 | 2 | 0 | 6 |
| ChampionsRelics | 5 | 0 | 0 | 0 | 0 | 5 |
| HarvestAndProduction | 3 | 0 | 0 | 0 | 2 | 5 |
| MLWReforged | 5 | 0 | 0 | 0 | 0 | 5 |
| RulerArmyRequisition | 0 | 2 | 0 | 0 | 3 | 5 |
| WalkWithMe | 3 | 1 | 1 | 0 | 0 | 5 |
| WorkingInTheArmoury | 3 | 0 | 0 | 0 | 2 | 5 |
| AIHomesteads | 0 | 0 | 0 | 4 | 0 | 4 |
| AutoTrader | 3 | 0 | 0 | 1 | 0 | 4 |
| ChooseYourTroopsWS | 0 | 0 | 3 | 1 | 0 | 4 |
| ImprovedGarrisons | 4 | 0 | 0 | 0 | 0 | 4 |
| MoreArenaEvents | 4 | 0 | 0 | 0 | 0 | 4 |
| PlayerSettlement | 4 | 0 | 0 | 0 | 0 | 4 |
| RestartPlus | 4 | 0 | 0 | 0 | 0 | 4 |
| UsefulCompanions | 0 | 1 | 1 | 2 | 0 | 4 |
| DynamicWarBanks | 3 | 0 | 0 | 0 | 0 | 3 |
| EnhancedTournaments | 3 | 0 | 0 | 0 | 0 | 3 |
| WarSails_AD1259_Patch | 3 | 0 | 0 | 0 | 0 | 3 |
| BetterBanditsPlus | 1 | 0 | 0 | 0 | 1 | 2 |
| ConvertYourTroops | 2 | 0 | 0 | 0 | 0 | 2 |
| DonateFoodToSettlement | 2 | 0 | 0 | 0 | 0 | 2 |
| FeudalLevies | 2 | 0 | 0 | 0 | 0 | 2 |
| JGUM | 0 | 0 | 0 | 0 | 2 | 2 |
| MorePrisonerInteractions | 0 | 0 | 0 | 0 | 2 | 2 |
| RandomLettersDiplomatic | 2 | 0 | 0 | 0 | 0 | 2 |
| Retinues | 0 | 0 | 0 | 0 | 2 | 2 |
| RTSCamera | 0 | 0 | 2 | 0 | 0 | 2 |
| SimpleBank | 0 | 0 | 0 | 0 | 2 | 2 |
| SmithingEssentials | 0 | 1 | 0 | 0 | 1 | 2 |
| AgricultureEstate | 1 | 0 | 0 | 0 | 0 | 1 |
| ArrangeMarriageForFamily | 1 | 0 | 0 | 0 | 0 | 1 |
| BrigandBands | 1 | 0 | 0 | 0 | 0 | 1 |
| Carrier | 1 | 0 | 0 | 0 | 0 | 1 |
| CompanionRecruiter | 1 | 0 | 0 | 0 | 0 | 1 |
| CustomSeries | 1 | 0 | 0 | 0 | 0 | 1 |
| DefendVillages | 0 | 0 | 1 | 0 | 0 | 1 |
| DynamicLooksChange | 0 | 0 | 0 | 0 | 1 | 1 |
| HideoutPlus | 0 | 0 | 0 | 0 | 1 | 1 |
| LivingArmies | 1 | 0 | 0 | 0 | 0 | 1 |
| MalfoyCollection | 1 | 0 | 0 | 0 | 0 | 1 |
| PeasantRevenge | 0 | 0 | 1 | 0 | 0 | 1 |
| PowerWordKill | 1 | 0 | 0 | 0 | 0 | 1 |
| SettlementsChangeCulture | 0 | 0 | 0 | 0 | 1 | 1 |
| TroopTrainingExpanded | 1 | 0 | 0 | 0 | 0 | 1 |
| RBM | 0 | 0 | 0 | 0 | 0 | 0 |
| EnhancedBattleTest | 0 | 0 | 0 | 0 | 0 | 0 |
| ReinforcementSystem | 0 | 0 | 0 | 0 | 0 | 0 |
| SiegeAIFix | 0 | 0 | 0 | 0 | 0 | 0 |
| Bannerlord.Diplomacy | 0 | 0 | 0 | 0 | 0 | 0 |
| BellumCivile | 0 | 0 | 0 | 0 | 0 | 0 |
| CustomSpawns | 0 | 0 | 0 | 0 | 0 | 0 |
| KillBanditsRaiseRelations | 0 | 0 | 0 | 0 | 0 | 0 |
| ClanControl | 0 | 0 | 0 | 0 | 0 | 0 |
| ClanManager | 0 | 0 | 0 | 0 | 0 | 0 |
| More clans and mercs | 0 | 0 | 0 | 0 | 0 | 0 |
| DynastyAndIntrigue | 0 | 0 | 0 | 0 | 0 | 0 |
| BannerlordExpanded.ChildrenExpanded | 0 | 0 | 0 | 0 | 0 | 0 |
| HealthyRelationships | 0 | 0 | 0 | 0 | 0 | 0 |
| CaptureShipsOnVictory | 0 | 0 | 0 | 0 | 0 | 0 |
| ShipCargo | 0 | 0 | 0 | 0 | 0 | 0 |
| LivingWanderers | 0 | 0 | 0 | 0 | 0 | 0 |
| MoreRaiding | 0 | 0 | 0 | 0 | 0 | 0 |
| FreeCompany | 0 | 0 | 0 | 0 | 0 | 0 |
| ImmersiveRecruitCommoners | 0 | 0 | 0 | 0 | 0 | 0 |
| CultureDiversityMod | 0 | 0 | 0 | 0 | 0 | 0 |
| FeastMod | 6 | 0 | 0 | 0 | 15 | 21 |
| PlayerSwitcher | 0 | 0 | 0 | 0 | 0 | 0 |
| PerfectExecutioner | 0 | 0 | 0 | 0 | 0 | 0 |
| SurrenderTweaks | 0 | 0 | 0 | 0 | 0 | 0 |
| BetterPartyTooltip | 0 | 0 | 0 | 0 | 0 | 0 |
| CharacterReload | 0 | 0 | 0 | 0 | 0 | 0 |
| Hotkeys | 0 | 0 | 0 | 0 | 0 | 0 |
| Bannerlord.LeaveOnClick | 0 | 0 | 0 | 0 | 0 | 0 |
| AIInfluenceDPL | 0 | 0 | 0 | 0 | 0 | 0 |
| BellumCivileAIIBridge | 0 | 0 | 0 | 0 | 0 | 0 |
| AIValuesLife | 0 | 0 | 0 | 0 | 0 | 0 |
| SmallTalk | 0 | 0 | 0 | 0 | 0 | 0 |

The last 33 rows (the open-world fit's "menus not in the menu scan" list, keyed by module id) were added on 12-06 by R-163 brief B4;
see "The re-scan of 12-06" below. 32 define no menu of their own (zero rows); FeastMod's 21 are its own compat module's (F1).

## The re-scan of 12-06 (R-163 brief B4)

The scanner (`tools/mods/MenuScan.Program.cs.txt`, Cecil only: no mod code is loaded or run) was run again over the installed
`Modules` folder, read-only: 1,037 DLLs read, 39 unreadable, 1,805 option rows (our own modules and scratch copies left out).
- **Against the table above:** the only mod with menus that was not in it is **FeastMod** (21 options, 5 menus; it has its own
  compat module and table, `ModMenuTalk/feastmod.tsv`). The rest of the 88 are unchanged.
- **The 33 mods the open-world fit listed as "menus not in the menu scan"** (so their A2 score could not be worked out): the scan finds
  no `AddGameMenu` or `AddGameMenuOption` call in 32 of them. What their code touches is the encounter and the menu screens, not menus
  of their own:
  - **Use the encounter** (`PlayerEncounter` start, finish, battle, leave): RBM, Enhanced Battle Test, Reinforcement System, Siege AI Fix,
    Diplomacy, Bellum Civile, Custom Spawns, Kill Bandits Raise Relations, Clan Manager, More Clans and Mercs, Dynasty and Intrigue,
    Children Expanded, Healthy Relationships, Capture Ships on Victory, Living Wanderers, Free Company, Immersive Recruit Commoners,
    Culture Diversity, Perfect Executioner, Surrender Tweaks, AI Influence DPL, Bellum-AII bridge, Small Talk. Their A2 needs are the
    scene and battle bridges (A5), not menus.
  - **Patch the menu screens' view models** (tooltips, hotkeys, overlays): Clan Control, Better Party Tooltip, Character Reload, Hotkeys,
    Leave on Click, The Original Player Switcher. B2's map-UI adapter covers these.
  - **Use native option delegates without adding an option** (a patch of a native option's condition or consequence): Ship Cargo, More
    Raiding, AI Values Life. The native option is the one our world already shows or hides.
  - **FeastMod:** 21 options. 6 sit on the town and castle menus (view events, host, status, host a social event); 15 are in its own
    menus (location choice, status, hall, social events). Offered through its own table.
- **What the scan still cannot do:** read an id built at run time. Of the 18 mods with menus of their own, the ids the scan misread
  were read by hand from the IL (`Simple Bank`: its menu is "Bank", on the town and castle menus; `Hideout Plus`: option
  `str_order_attack` in `hideout_place`; `Tournaments XPanded`: two options, repeated in 7 installed copies, not 14).

## The mods' own menus (R-163 brief B4)

The 18 mods whose own menus the fit counts (`A2: N own menu options`): Serve as Soldier 27, Tournaments XPanded 14 (2 real), Molochs
Duels 7, Improved Hire Mercenaries 4, Bannerlord Plus 4, Faiths of Calradia, Family Control, Retinues, Simple Bank, Smithing
Essentials, JGUM, More Prisoner Interactions, Hideout Plus, Better Bandits Plus, Peasant Revenge, Auto Trader, Settlements Change
Culture, Realistic Military (Lipotty). What each option becomes, built in `MOD_MENUS_AS_TALK.md` ("The mods' own menus"):

| Mod | Becomes a line of talk with | Left as a menu, and why |
|---|---|---|
| Serve as Soldier | the commander (a lord), the quartermaster (a smith or armourer), a drill sergeant (a guard): 12 of the party menu's options | the event steps (orphan, bait run, sortie, "defect", "wait in reserve") need an answer; "Talk to..." is already talk; Back buttons |
| Faiths of Calradia | a priest: pray, offering, absolution, pilgrimage, sacrifice, dedicate, convert, relics, fervour, spreading the faith (19) | the relic theft's "Continue"; dynamic options ("Visit the {place}", pray-away); the praying wait menu is entered by "pray" |
| Smithing Essentials | the innkeeper, then **pass time** 8 h (the option only waits for smithing stamina) | its "Stop waiting" |
| Tournaments XPanded, Arena Overhaul Redux | the arena master: choose or re-roll the prize, join as a team | |
| Simple Bank | a banker (a merchant notable) in a town; the steward in a castle | the Bank menu's deposits and withdrawals are inquiries (mod_popups_as_talk) |
| Auto Trader | a merchant in port | its naval-campaign option (a virtual port) |
| Hideout Plus | a companion: "Send the troops in" | |
| Family Control | the family (a hero of the player's clan): 25 options of its Family menu (overview, letters, care, education, feasts, kin) | the dynamic ones (spouse letter, upkeep, memories) |
| More Prisoner Interactions | a lord or guard: start the hunt | |
| Realistic Military (Lipotty) | the arena master or guard: the training ground | the broker's confirm chain, dynamic hire sizes |
| Molochs Duels, JGUM, Peasant Revenge, Retinues, Improved Hire Mercenaries, Better Bandits Plus, Bannerlord Plus, Settlements Change Culture | not built | events that need an answer (a duel, a siege parley, a defence) or ids the scan could not read (dynamic); Bannerlord Plus's two options and Better Bandits' tavern sale are already visit rows |

## Map notifications (votes, offers, births, mod notices): in person

What exists: `NoticeView` raises `Arrived` for every item on the map's notice strip; `Couriers` (phase4_couriers) sends a messenger of the
sender's culture for the native offers and for a kingdom vote (realm_tidings): he walks up, "Hear the messenger" runs the notice as
clicking it would. R-160's letters (`Knowledge/Couriers.cs`, `LetterDialogue`) carry written word by a rider.

What the scan found: 10 mods define notice data types of their own (classes derived from `InformationData`):
Bellum Civile (BetrothalOfferNotice, InternalPeaceCourierNotice, TitleAcquiredMapNotification), Magnum Opus (six: intelligence,
army warning, street report, wardship, exile petition, leverage ultimatum), Banner Kings (three limit notices, in three installed copies), Dramalord (an
event and a quest notice, 23 `AddNotice` calls), Clan Migration Tweaks, Arena Overhaul (grand tournament), Artems Hunts, Education
(can read), World Events Announcer (season banners), Visible Smithing Stamina. **AI Influence defines none and posts none:** its letters
and meeting requests use its own pop-ups, so no notice can arrive twice (checked in `ModNoticeRules.IsAiInfluence` anyway, so a
future build of it that does post one is left to itself).

Built (`courier_mod_notices`, ON, needs phase4_couriers; offline-proven only, no run): `Gameplay/Compat/ModNoticeRules.cs` sorts a notice
type into **Offer** (asks something: betrothal, petition, ultimatum, invitation, quest), **Tiding** (tells something: title given, limit,
report, warning) or **Leave** (season banners, stamina readouts, anything unrecognised: stays on the strip). Offers and tidings both come
by the existing messenger; at most four wait at once; a notice AI Influence owns is never brought. Names not in the table are sorted by
their words. xUnit: `ModNoticeRulesTests`.

Not built: a person other than a messenger (the betrothed, the petitioner) saying it. That needs the notice's own data (who) and is
the same adapter as the visit lines; left to ambient-talk's adapter once it exists.

## AI Influence set: the full check

- **AI Influence 7.1.3** (official API, our bridge): see AII_BRIDGE.md. Its own Harmony patches are not readable (the assembly is obfuscated);
  `play:things_aiinfluence` lists them at run time and now runs `AiiStackCheck` on the shared ones.
- **Titles** patches `MissionConversationVM.Refresh` with a void prefix and a void postfix (they set and clear a static flag that stops
  its title being added to the conversation hero's name during that one refresh). Neither skips the original, so our postfix on the same
  method (Tales.cs) and the AI Influence conversation stack with it. Its 36 other patches are tooltips, encyclopedia, clan and kingdom
  screens and the hero name getter: none touches our code.
- **Bellum Civile's AI Influence bridge** (`BellumCivileAIIBridge`) is the fragile one. It **reflects into `AIInfluence.dll`'s internals**
  (`AIInfluence.AIInfluenceBehavior`, `AIResponseActionNormalizer`, `NonCombatantPartyProtector.OnDailyTickParty`), which AI Influence's
  own Modding document says changes from build to build. It registers its own actions (`grant_title`, `let_go`, ...): they do not clash with
  ours, which all start `cwe_`. It also reads Banner Kings, Fourberie, Bandit Militias and Homesteads by type name, so it needs those loaded.
  Nothing for us to fix; if AI Influence updates and its actions stop working, that bridge is the first suspect.
- **Hero dialogue and our lines (ambient-talk's question):** not proven either way from a static read. Evidence for "both": our audit saw our
  hub and AI Influence's free-text talk on the same native hub (`town_or_village_player`) in one session. Evidence against nothing. The
  plain answer is a run with no request: with AI Influence loaded, open a lord's conversation and read the player lines on
  `hero_main_options` through `ConversationManager` (no AI request is sent by looking at the option list). Until that run, build the lord
  and notable rows as lines under one entry (as ambient-talk plans) and keep the menu-free fallback: the same row as a dialogue-free
  prompt on the person (the Talk interaction hub).

## Not checked

- No game run. The scan is static: every claim above about what a mod does at run time is read from its code, not seen.
- Speaker words are guesses. Condition flags can miss a test made in a helper method.
- Whether each mod's consequence code works when called from a talk line (needs the mod loaded in a campaign).
- `courier_mod_notices` is untested in a game; a notice type's real messenger flow is the user's play.
