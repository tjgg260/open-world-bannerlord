# Mods' numbers shown in the world (R-163 B3)

Owner: things-todo-wild. Request: R-163 (the user 12-06: every mod in the modlist works well in the open world), brief B3 of
the relay's `roadmap/OW_BRIEFS_1206.md`, assumption A8 of `roadmap/MODS_IN_OPEN_WORLD_PLAN_1206.md`. Code:
`Gameplay/Logic/ShownInWorldRules.cs` (pure, xUnit `ShownInWorldRulesTests`), `Gameplay/Alive/ShownInWorld.cs` (the game side),
hooks in `Townsfolk`, `PassReactions`, `InteriorAccess`, `WildlifeLogic.Farms` and `ModMenuTalk`'s table.

## 1. The player moment

"A mod made Ocs Hall's lord my enemy. I ride in and the woman at the well turns away; at the keep the guard puts out his hand:
'Lord Derthert has no love for you. The hall is closed to you, unless you make it worth my while.' The village below has had
three good years from another mod's estates: the pens are full and the lane is busy. Next door, raided last week, the pens
are empty and only a few people are about. At noon the crier reads that the council is summoned to vote on annexing a
castle, and that a clan I helped 'rises in the court'. In Pravend I ask a porter where to keep my coin; he points me to the
richest merchant on the square, who greets me by the weight of my purse and opens the bank."

Pillar: **systems shown in the world.** Nothing here adds a menu or a number on screen. Every read is native's own number,
so any mod that moves it (through native's setters and actions, as most A8 rows do: their evidence is native actions such as ChangeRelationAction, GiveGoldAction, ChangeKingdomAction and the Town and Village setters) shows without per-mod code.

## 2. Audit: what the world already shows, and whether it reads live

| Shown as | Where | Reads | Live? |
|---|---|---|---|
| Ambient talk tags `prosper`, `poor`, `unrest`, `famine`, `war`, `crime`, `noble` | `AmbientTalk.RefreshTags` | Town.Prosperity, Loyalty, Security, FoodStocks; IsAtWarWith; crime | yes, every 10 s |
| News spoken (war, peace, siege, battle, raid, deaths, marriages, deeds) | `AmbientTalk.Facts`, `Knowledge/LogFacts` | native log entries as they are written | yes, by event |
| The crier (wars, peace, decisions concluded, new rulers, joins, births, treaties) | `Crier` / `ProclamationsBehavior` | CampaignEvents | yes, by event |
| Market stalls thin and heap | `MarketLook` | TownMarketData supply/demand | yes, every 2 s and each new day |
| Pass reactions: greet, snub, flee | `PassReactions.Look` | lord relation, war, crime rating | yes, per decision; **lord only** (fixed: section 3.3) |
| Hall and dungeon guards | `InteriorAccess.Check` | native SettlementAccessModel and BribeCalculationModel | yes (a mod that replaces the model is obeyed); **no relation** (added: 3.4) |
| Field and yard workers | `WorkLife.Thrift` | Hearth, Prosperity | yes |
| Tavern crowd at night, contest purses, job pay, execution crowds, house prices, curfew bribe | `RoomLife`, `Contests`, `Jobs`, `Executions`, `HouseRules`, `CurfewGates` | Prosperity, Hearth | yes, when asked |
| Town crowd budget (tiers) | `Districts.Budget` | Prosperity >= 4000 | yes, when asked |
| Music by wealth | `WorldMusicDirector` | GetProsperityLevel | yes |
| **Strollers** in towns, castles and villages | `Townsfolk.Target` | a fixed base (30 / 15 / 10) | **no: fixed** (fixed: 3.1) |
| **Farm beasts** (R-145) | `WildlifeLogic.Farms` | the builder's row count | **no: baked** (fixed: 3.2) |
| Houses, fields and plots of the land model | the world builder (`ledger_schema.py` prosperity_ref, hearth_ref) | the campaign at build time | baked by design: geometry cannot change at run time. The run-time layers above carry the change. |

The visited town's native cast already scales with prosperity in native's own spawning (CommonTownsfolkCampaignBehavior).

## 3. The change

### 3.1 Strollers by wealth (`shown_crowd_wealth`)
`Townsfolk.Target` multiplies its scale by `ShownInWorld.CrowdFactor(id)`: rich (town prosperity > 6000, village hearth > 800)
1.2, poor (< 2000 / < 250) 0.8, looted or being raided 0.45, hungry (no food or under 7 days) 0.8, clamped 0.3..1.25. Bands
have 5 % hysteresis. Each place is read again every 30 s of mission time and kept in one dictionary entry (no allocation once
known; Target runs every 0.5 s).

### 3.2 Pens by wealth (`shown_herd_wealth`)
At stocking time a farm row's beasts follow the nearest village (within 1.5 km): poor 60 %, rich a quarter more (at most 2
more), looted or being raided none. The budget still counts the built number (an upper bound), so this never raises the
frame cost above what R-145 measured.

### 3.3 What a place thinks of you (`shown_place_relation`)
Pass reactions read `PlaceRelation`: the lord's relation and the mean of the place's notables', 6 to 4; notables alone with
no lord. Mods that raise relation with a town's or village's notables (Raise Relation With Town And Village, Kill Bandits
Raise Relations, Peasant Revenge...) now show in greetings and snubs (R-148's thresholds: snub at -20, warmer greetings above 0).

### 3.4 The hall door (`shown_hall_relation`)
`InteriorAccess.Check` for the lord's hall: a friend of the lord (30+) walks past native's clan-tier bar; an enemy (-40 or
worse) finds the door guarded where native would open it, and pays `ColdBribe` (100 + prosperity / 40, more the deeper the
hate, 100..2000 in tens) through the door guards' own bribe talk (`DoorGuardTalk`, `BribeGuardsAction`, counted in
`Settlement.BribePaid`). War and crime stay native's verdict. The guards' words name the lord (made once per lord).

### 3.5 Council and standing cried (`shown_council_news`)
- A matter put to a kingdom's council (`KingdomDecisionAdded`: native's or any mod's decision, e.g. Kingdom Politics
  Expanded, Keep Own Fief, Dynasty and Intrigue) is cried in the realm's towns: "The council of Vlandia is summoned...".
  Decisions concluded were already cried.
- Influence has no native event, so once a day each kingdom clan's `Clan.Influence` is compared with yesterday's: a rise of
  150 or half again (whichever is more) is "rises in the court"; a fall below -50 is "has fallen from favour". One cry per
  clan a week; not saved, so a load never invents news. Influence mods (Free Company, Faiths of Calradia, Jack of All
  Trades, Lipotty Troops, Dynamic Party Size, Bellum Civile...) show through this.
- Each cry is also a Knowledge fact (`FactKind.Kingdom`, realm importance) at the realm's first town, so couriers, AII
  context and "What news?" carry it.

### 3.6 The money-changer (`shown_money_changer`)
With a money mod loaded (BannerLord Banks, Simple Bank, Agriculture Estate, Dynamic War Banks, XorberaxLegacy's banks,
Banner Kings), each town's money-changer is its richest merchant notable (live gold, so a mod that pays a merchant moves the
office); with no merchant, its richest notable who is not a gang leader.
- The town bank rows of `ModMenuTalk/mod_menu_talk.tsv` (4 rows) now name kind `mod_moneychanger`; the importer
  (`tools/menus/import_visit_options.py`, BY_ROW) keeps that on a re-import. With the switch off the kind accepts any
  merchant, as before.
- "I hear you keep the town's coin." on the money-changer's talk: a greeting by the player's purse, then back to their talk,
  where "I have other business with you." holds the bank.
- "Where would I find a money-changer?" on any townsman's talk: they name the money-changer.
- Agriculture Estate's village option stays with the village notable (the reeve). Simple Bank's options are in its own
  menus, not a visit menu, so they are B4's (menus as talk), not reached here.

**The place (a design note, not placed):** a counting table at the money-changer's market spot: native props only (a trestle
table, a merchant's balance (prop name to be picked from native's scene objects), a coin chest, a ledger from the scribe sets), a stool, and the money-changer using
it from 8 to 17 h. Placement needs a spot per town (the market's merchant notable spot, `sp_notable_merchant` where the scene
has one); it goes to the asset lane with the town list. Until then the person stands where native puts the notable.

## 4. Switches

All in `BattleSettings.cs` and the shipping profile, ON, inert without the mods where noted. Players' off lines:
`shown_crowd_wealth=0`, `shown_herd_wealth=0`, `shown_place_relation=0`, `shown_hall_relation=0`, `shown_council_news=0`,
`shown_money_changer=0`.

## 5. Mods covered (A8 rows of `open_world_fit.tsv`)

- **By the live reads, no per-mod code** (relation, gold, prosperity, hearth, loyalty, kingdom changes through native actions):
  every A8 row. Relation: BrutalWar, DynamicReinforcements, BetterBanditsPlus, HideoutPlus, KillBanditsRaiseRelations,
  PeasantRevenge, ClanManager, TrueRelations, Titles, TrueCaravanMasters, ArrangeMarriageForFamily, HealthyRelationships,
  ServeAsSoldier, FaithsOfCalradia, Education, HeroesEvolve, JackOfAllTrades, ProvenSteel, LipottyTroops, AIExecutioner,
  MorePrisonerInteractions, PerfectExecutioner, QuestRenownReward, SmithingEssentials, BetterTournamentRewards,
  EnhancedTournaments, BellumCivileAIIBridge, SmallTalk, Bannerlord.Diplomacy, BellumCivile, Fourberie. Prosperity and hearth:
  RaiseRelationWithTownAndVillage, FeastMod, BrutalWar, HideoutPlus (loyalty), SettlementCultureDrift, BetterEconomy.
- **Council and influence news:** KeepOwnFief, KingdomPoliticsExpanded, DynastyAndIntrigue, JackOfAllTrades, FreeCompany,
  FaithsOfCalradia, LipottyTroops, DynamicPartySize, BellumCivileAIIBridge, AllegianceOverhaul, KingdomDestruction, NoMoreClones.
- **A place and a person:** BannerLord.Banks, DynamicWarBanks, XorberaxLegacy, BannerKings-AD1259 (the money-changer);
  AgricultureEstate (the village notable, already); SimpleBank (named, but its options wait for B4).
- **Still only menus, by nature:** gold-only gifts (GiveGoldAction between characters) and model swaps for character,
  party size, smithing and tournaments (RBM, BannerCraft, BetterAttributes, ChampionsRelics...): the party and character
  screens stay, as in native.

## 6. Proof and risks

- Offline: `ShownInWorldRulesTests` (bands and hysteresis, crowd and herd sizes, place relation, hall calls and bribes,
  influence news, council cry, money mods and the money-changer pick, lines). `check_settings_profile.py` passes.
- Not yet compiled into the mod or run. The watching runs (relay step 5) should: enter a hall at relation -50 and +40 (the
  `set:` relation lever), loot a village and ride past its farms, add 300 influence to a clan and sleep a day, and load
  BannerLord Banks and talk to the money-changer.
- Risks: the money-changer may stand outside the visited scene (notables are not always in the centre): the townsman's
  answer still names them. A town with no notables has no money-changer, and with the switch on its bank rows are then
  unreachable there.
