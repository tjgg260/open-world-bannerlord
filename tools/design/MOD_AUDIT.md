# Mod audit: the user's downloaded Bannerlord mods against our world (2026-12-05)

Owner: mod-audit lane (branch `claude/mod-audit-c59279`). Decision behind it, the user, 12-05: our mod is the world only, and
"we can let other mods make the world complete". Game: Bannerlord **v1.5.7** + War Sails (the installed `Version.xml` says
v1.5.7).

**How much was read.** 354 archives in `D:\BannerlordMods`. The D: drive disconnected at about 23:14, partway through
extraction. Then the relay said to finish from what was on C:. So:

| Source | Mods | What it gives |
|---|---|---|
| Full archive file listings (saved before D: dropped) | 328 | every file name: SubModule, DLL names, scenes, map, atmosphere, settlements, shaders, music |
| Vortex-installed copies in the game's `Modules` folder | 152 | SubModule.xml, ModuleData and the DLLs, read with Cecil against the installed 1.5.7 game |
| Core mods already installed (AI Influence + 2 add-ons, Fourberie, Calradia at War, Custom Spawns, Bellum Civile + 2) | 9 | the same DLL read |
| **Not read (D: offline): no listing, not installed** | **26** | name, ID and version from the file name only |

**Caution: the installed copies are often older than the downloads.** Installed RBM is 4.3.0, but the archive is 4.8.5 "for
BL 1.5.7". The installed BE mods are 1.3.13, and the archives are v1.5.7. Every "1.5.7 check" below is of the **installed**
copy, where one exists, and the table shows both versions. Where the archive is a newer 1.5.7 build, the fix is to install the
archive build. It is not to skip the mod.

**How the 1.5.7 check works.** `ModScan` is a Cecil-only reader, kept in scratch. It never loads a mod's DLL and never runs
its code. It resolves every call, field and type reference a mod makes into `TaleWorlds.*`, `SandBox*`, `StoryMode*` and
`NavalDLC*` against the installed v1.5.7 game. It also lists the mod's `[HarmonyPatch]` and `AccessTools.Method`
targets, the game models it subclasses, and the game members it uses. Those members give the "Touches" column. Our own
`tools/harmonycheck --foreign` goes further: it loads the DLL in the CLR and runs `Prepare`/`TargetMethod`. That runs mod
code, which this audit's rules forbid, so it was not used. Marks: a missing reference in a start-up or tick method means the
mod fails at load or every day. Elsewhere it fails only when that feature is used.

---

## 1. The full set, in load order and launch batches

**Rule (relay, 12-05, after the user asked "Why are we only going to use 34 out of 350 mods??"):** every mod is **IN** unless
there is a concrete reason it can't be. There are four kinds of reason:
- **skip**: it replaces the map, settlements, sky or weather; it replaces a whole system (Banner Kings); it redoes something
  our world does physically; or the user has decided against it.
- **alternative**: two mods truly fight. Either both replace the same campaign model, or both have a skip-capable (`bool`)
  prefix on the same game method, or one is a duplicate or older copy of the other, or it is a second whole combat model.
  Each such row names the fight.
- **alternative (map-only)** (R-163 B2, relay 12-06): the mod's whole point is the campaign map, which our world does not have
  (tools/design/MOD_MAP_UI.md section 2). Each such row names what it does on the map.
- **needs-port**: it stays in the set and is marked with the number of missing references.
- **IN (not read)**: the archive was on D: and never read. It is in by the default rule.

| Verdict | Mods |
|---|---|
| **IN** | **261** (FeastMod added 12-06; Kingdom Politics Expanded, Living Wanderers and Promoted load through our CalradiaWorldEngine.Compat rewriter, §9; Clan Control and Custom Family were false breakers) |
| **IN (not read, D: offline)** | **19** |
| **needs-port (held)** | **4** held out of the batches until updated: Flibusterie (needs Fourberie v1.5.7.2), Jack of All Trades, Workshops Advanced, Take Hideouts; and the installed Fourberie core 1.4.5.1 (no archive: download v1.5.7.2) (§6). **Bellum Civile** is off this list: 1.5.5 has 0 missing refs (§6) |
| **alternative** (a named fight, or map-only: R-163 B2) | **42** |
| **skip** | **29** |
| total archives | 355 |

**How the set was checked for fights.** The scanner reads every patch method's return type. When two mods both have a `bool`
prefix on the same game method, each can stop the other's code and native's, so one of them goes. In the 152 readable mods
plus the core mods, 27 methods have such a pair. Every pair that touches an IN mod is settled in the tables: RBM vs POC
Color, Shadow Tweaks, Death for All, Organized Frontline, Troop Editor and Cheats Reload; Bellum vs Clan Migration Tweaks,
Separatism and Better Prisoners; Realistic Combat Sounds vs Realistic Blood; Nemesis vs True Noble Opinion. For replaced
models, the IN set leaves four shared ones. All four are left in on purpose:

| Model | Mods | What happens |
|---|---|---|
| Party size limit | Living Economy, Improved Garrisons | Improved Garrisons loads later (batch 3, after Economy), so its garrison sizes win; Living Economy's party-size rule is lost |
| Party wage | Living Economy, Better Attributes | Better Attributes (batch 4) wins wages; Living Economy's wage rule is lost. If wages matter more, move Better Attributes to alternative |
| Settlement loyalty, diplomacy | Bellum Civile, Fourberie (core) | already played together (Bellum 1.1.8); the later one, Fourberie, wins. Re-check with Bellum 1.5.5 in batch 3 |

**Launch batches.** About 300 modules can't be tried all at once. Switch them on **batch by batch, in this order, each batch
added to the ones before**. After each batch, start a new campaign, play to the first day's end, then save and load.
Better Exception Window (batch 1) names the mod in any crash. If a batch fails, halve it until one mod is left, and mark that
mod alternative or needs-port here.

| Batch | Modules | What it adds | What it proves |
|---|---|---|---|
| 1 | #1-45 | libraries, the game, Better Exception Window, data-only content packs (armour, weapons, horses, banners, hair, music data) | XML and items load; no missing item ids |
| 2 | #46-93 | RBM and its submods, combat, battle AI, sieges, horses, animations, battle sounds | a field battle and an in-place siege in the world |
| 3 | #94-199 | Diplomacy, Bellum 1.5.5 (without the old standalone naval patch), Fourberie, Custom Spawns + Calradia at War, economy, bandits, clans, family, companions, naval, career | a new campaign runs 3 days; wars, a civil war roll, bandit spawns |
| 4 | #200-305 | perks and traits, prisoners, tournaments, smithing, quests, troop trees and looks that have code, QoL | the screens open; a tournament; a quest |
| 5 | #306-314 | AI Influence and its add-ons, AI behaviour, talk, Universal Patch, **our world last** | talk with AII over the world; the world loads with everything |

### The full load order

Everything marked IN, IN (not read) or needs-port, top to bottom. "(module id not read)" is an archive whose SubModule.xml
was on D:. Its place comes from its kind. Read its id once D: is back.


**Batch 1: Libraries, native and content packs (data only)**

| # | Module id | Mod | Note |
|---|---|---|---|
| 1 | `Bannerlord.Harmony` | Harmony |  |
| 2 | `Bannerlord.UIExtenderEx` | UIExtenderEx |  |
| 3 | `Bannerlord.ButterLib` | ButterLib |  |
| 4 | `Bannerlord.MBOptionScreen` | Mod Configuration Menu (MCM) |  |
| 5 | `BetterCore` | Better Core |  |
| 6 | `BetterExceptionWindow` | Better Exception Window |  |
| 7 | `TrueController` | True Controller (installed; the True* mods need it) |  |
| 8 | `Native` | game |  |
| 9 | `SandBoxCore` | game |  |
| 10 | `BirthAndDeath` | game |  |
| 11 | `CustomBattle` | game |  |
| 12 | `Sandbox` | game |  |
| 13 | `StoryMode` | game |  |
| 14 | `NavalDLC` | War Sails |  |
| 15 | `Ben's Armory` | Ben's Ultimate Armory |  |
| 16 | `ExpandedArmouryBL` | Expanded Bannerlord Armoury |  |
| 17 | `Hyarti_weapons` | Hyarti weapon pack |  |
| 18 | `Norman_Armory_Reworked` | Norman Armory - Reworked |  |
| 19 | `(module id not read)` | OSA Integration for De Re Militari |  |
| 20 | `OpenSourceSaddlery` | Open Source Armory (OSA/OSW/OSS) |  |
| 21 | `OpenSourceArmory` | Open Source Armory (OSA/OSW/OSS) |  |
| 22 | `OpenSourceWeaponry` | Open Source Armory (OSA/OSW/OSS) |  |
| 23 | `Overhead Shieldwall` | Overhead Shieldwall (Testudo) |  |
| 24 | `RoyalCrown` | Royal Crown |  |
| 25 | `HistoricalBannerIcons` | Historical Banner Icons |  |
| 26 | `BeardsFix, BeardsFixMP` | Beards Fix |  |
| 27 | `Hairstyles_dlx_Extra` | Hairstyles DLX Extra |  |
| 28 | `HelmetHairCoverEx` | Helmet Hair Cover Tweaks Expanded |  |
| 29 | `ExtraClans` | Extra Clans |  |
| 30 | `InterestingClans` | Interesting Clans |  |
| 31 | `BloodMod` | BloodMod |  |
| 32 | `SpBetterBows` | Better Bows |  |
| 33 | `SpearRework Reforged` | Spear Rework Reforged |  |
| 34 | `MordhauVoices` | Mordhau Voices in battle |  |
| 35 | `CulturalKingdoms_Naval` | Cultural Kingdoms |  |
| 36 | `PracticalHolsters` | Realistic Practical Holsters |  |
| 37 | `(module id not read)` | Epic MusicLord |  |
| 38 | `True Armies of Calradia` | True Armies of Calradia |  |
| 39 | `MercWarWS` | Mercenary Warfare (Warsails) |  |
| 40 | `SmartItemCultureAssigner` | Smart Item Culture Assigner |  |
| 41 | `RandomEvents` | Random Events |  |
| 42 | `SiegeEngines_Extended_Vanilla+` | Siege Engines Extended |  |
| 43 | `BanditVariety WS v1.0.7.2` | Bandit Variety |  |
| 44 | `(module id not read)` | Enhanced Troops Reforged |  |
| 45 | `Special Troops Plus` | Special Troops Plus |  |

**Batch 2: Combat and battle**

| # | Module id | Mod | Note |
|---|---|---|---|
| 46 | `RBM` | Realistic Battle Mod (RBM) |  |
| 47 | `OpenSourceArmoryRBM, OpenSourceSaddleryRBM, OpenSourceWeaponryRBM` | Open Source Armory (OSA/OSW/OSS) |  |
| 48 | `RBM_WS` | Realistic Battle Mod (RBM) |  |
| 49 | `SmartRBMpatch` | Smart RBM Patch |  |
| 50 | `ArtemsLivelyAnimations` | Artems Lively Animations |  |
| 51 | `ArtOfWar` | Art of War |  |
| 52 | `AutoBattleFormation` | Auto Battle Formation |  |
| 53 | `BattleOrderTweaks` | Battle Order Tweaks |  |
| 54 | `BrutalWar` | Brutal War AI Military Overhaul |  |
| 55 | `CavalryChargeAI` | Cavalry Charge AI |  |
| 56 | `FormationFilter` | Formation Filter |  |
| 57 | `KnockedDownHeroesInfluencesTroops` | Knocked Down Heroes Influences Troops |  |
| 58 | `RMS` | Realistic Morale System |  |
| 59 | `SaveBattleFormation` | Save Battle Formation |  |
| 60 | `FlankingHorseArchers` | Smarter AI Horse Archers |  |
| 61 | `UnitSpawnPrioritizationForAI` | Unit Spawn Prioritization For AI |  |
| 62 | `AllHeroesAreVisibleInBattle` | All Heroes Are Visible In Battle |  |
| 63 | `AutoResolveRebalanced` | Auto Resolve Rebalanced |  |
| 64 | `BattleMiniMap` | BattleMiniMap |  |
| 65 | `EnhancedBattleTest` | Enhanced Battle Test |  |
| 66 | `PerfectFireArrows` | Perfect Fire Arrows |  |
| 67 | `HorseCounter` | The Easy Horse Counter |  |
| 68 | `DynamicReinforcements` | Dynamic Reinforcements |  |
| 69 | `ReinforcementSystem` | Reinforcement System |  |
| 70 | `DeliriumBL` | Delirium Body Physics |  |
| 71 | `DismembermentPlus` | DismembermentPlus |  |
| 72 | `AIKickNBash` | AI Kick N Bash |  |
| 73 | `SpearPreference` | Troops Prefer Spears |  |
| 74 | `BetterPikes` | Better Pikes (RBM sub-mod) |  |
| 75 | `BluntArenaWeapons` | Blunt Arena Weapons (RBM sub-mod) |  |
| 76 | `NoMoreStuckProjectilesRedux` | No More Stuck Projectiles Redux |  |
| 77 | `RealisticCombatAdjustments` | Realistic Combat Adjustments |  |
| 78 | `Shields_TheyBlockThings` | Shields - They Block Things |  |
| 79 | `UnblockableThrust` | Unblockable Thrust |  |
| 80 | `Bannerlord.UsefulAlternativeAttacks` | Useful Alternative Attacks |  |
| 81 | `VanillaAISiegesforRBM` | Vanilla AI Sieges for RBM | IN (not read) |
| 82 | `BanditVoiceFix` | Bandit Voice Fix |  |
| 83 | ~~`ChivalryCombatSounds`~~ | Chivalric Combat Sounds | **alternative, leave it off**: one combat-sound mod: it and Realistic Combat Sounds both have `bool` prefixes on `Agent.HandleBlow` and `BlowWeaponRecord.GetHitSound` (§9); Realistic Combat Sounds stays |
| 84 | `RealisticBattleSounds` | Realistic Battle Sounds |  |
| 85 | `RealisticCombatSounds` | Realistic Combat Sounds |  |
| 86 | `BetterHorses` | Better Horses |  |
| 87 | `Horses` | Horses |  |
| 88 | `EpicSieges` | Epic Sieges |  |
| 89 | `ShutTheFrontDoor` | Shut the front door |  |
| 90 | `SiegeAIFix` | Siege AI Fix |  |
| 91 | `SiegeLoadout` | Siege Loadout |  |
| 92 | `SiegeRangefinder` | Siege Range Finder |  |
| 93 | `EnhancedSiegeMorale` | Smarter Siege AI Mod |  |

**Batch 3: Campaign systems: politics, economy, bandits, clans, family, naval**

| # | Module id | Mod | Note |
|---|---|---|---|
| 94 | `Bannerlord.Diplomacy` | Diplomacy |  |
| 95 | `Bannerlord.DiplomacyNavalDLCPatch` | Diplomacy War Sails patch (installed) | after Diplomacy |
| 96 | `BellumCivile` | Bellum Civile 1.5.5 (core; the user installed it 12-06) | 0 missing refs. Optional dependency HarvestAndProduction: not needed (§6) |
| 97 | ~~`BellumCivile.NavalDLCPatch`~~ | Bellum War Sails patch 1.0.45 (old standalone module) | **leave it off**: Bellum 1.5.5 ships its own `BellumCivile.NavalDLCPatch.dll` beside `BellumCivile.dll` and loads it itself. Two assemblies of one name would load (§6) |
| 98 | `Fourberie` | Fourberie 1.4.5.1 (core) | **held out of the batches**: breaks at load or start-up on 1.5.7 (§6) Waits on the user's v1.5.7.2 download (relay 12-06). |
| 99 | `CustomSpawns` | Custom Spawns (core) |  |
| 100 | `CalradiaAtWar` | Calradia at War (core) |  |
| 101 | `MercWar` | Mercenary Warfare base (installed; Mercenary Warfare WS needs it) |  |
| 102 | `UnlimitedMC` | Unlimited MC (installed; Mercenary Warfare WS needs it) |  |
| 103 | `BetterBanditsPlus` | Better Bandits Plus |  |
| 104 | `Deserters` | Deserters |  |
| 105 | `HideoutPlus` | Hideout Plus |  |
| 106 | `BrigandBands, BrigandBands.WarSails` | ISKL Bandits Expanded |  |
| 107 | `KillBanditsRaiseRelations` | Kill Bandits Raise Relations |  |
| 108 | `PeasantRevenge` | PeasantRevenge |  |
| 109 | `TakeHideouts` | TakeHideouts | **held out of the batches**: patch targets gone in 1.5.7 (§6, §9) **Stays off until its author updates it** (relay 12-06). |
| 110 | `VanillaMinorFactions` | Vanilla Minor Factions | IN (not read) |
| 111 | `ClanControl` | Clan Control | IN: its loader picks the clean v1.5 build (false breaker, §6) |
| 112 | `ClanManager` | Clan Manager |  |
| 113 | `FightingTogetherRelationship` | Fighting Together Relationship |  |
| 114 | `Bannerlord.HousesCalradia` | Houses of Calradia - Updated |  |
| 115 | `KeepOwnFief` | Keep Own Fief |  |
| 116 | `MercenaryWithFief` | Mercenary With Fief |  |
| 117 | `More clans and mercs` | More clans and mercs (Warsails) |  |
| 118 | `LT_Nemesis` | Nemesis |  |
| 119 | `TrueRelations` | True Relations |  |
| 120 | `VassalBarons` | Vassal Barons | IN (not read) |
| 121 | `WordsHaveConsequences` | Words Have Consequences | IN (not read) |
| 122 | `AutoEquipCompanions` | Auto Equip Companions |  |
| 123 | `BannerlordExpanded.CompanionExpanded` | BE - Companion Expanded |  |
| 124 | `Bodyguards` | Bodyguards - Companion Escort Overhaul |  |
| 125 | `CompanionRecruiter` | Companion Recruiter |  |
| 126 | `Culture Locked Wanderers` | Culture Locked Wanderers |  |
| 127 | `DressTheWanderer` | Dress The Wanderer |  |
| 128 | `Bannerlord.EquipBestItem` | Equip Best Item |  |
| 129 | `WanderersInParties` | Nobles and Wanderers In AI Parties | IN (not read) |
| 130 | `TMCompanions` | Transfer Companions |  |
| 131 | `UniversalAutoEquipment` | Universal Auto Equipment |  |
| 132 | `UsefullCompanions` | Useful Companions | IN (not read) |
| 133 | `AllegianceOverhaul` | Allegiance Overhaul |  |
| 134 | `DestroyKingdom` | Destroy Kingdom (Annexation) |  |
| 135 | `DynastyAndIntrigue` | Dynasty and Intrigue |  |
| 136 | `HoldCourt` | Hold Court |  |
| 137 | `KingdomDestruction` | Kingdom Destruction |  |
| 138 | `KingdomPoliticsExpanded` | Kingdom Politics Expanded | IN: loads through CalradiaWorldEngine.Compat (§9) |
| 139 | `Machination` | Machination |  |
| 140 | `Titles` | Titles |  |
| 141 | `AgricultureEstate` | Agriculture Estate Updated |  |
| 142 | `HighSellPrice` | Alert on High Selling Price |  |
| 143 | `BannerLord.Banks` | BannerLord Banks |  |
| 144 | `AutoTrader` | Bannerlord AutoTrader |  |
| 145 | `BetterEconomy` | Bannerlord Living Economy |  |
| 146 | `GuildsOfCalradia` | Guilds of Calradia |  |
| 147 | `ImprovedEconomyForAILords` | Improved Economy For AI Lords |  |
| 148 | `SimpleBank` | Simple Bank |  |
| 149 | `TrueArmyCosts` | True Army Costs |  |
| 150 | `TrueCaravanMasters` | True Caravan Masters |  |
| 151 | `Workshop_Giveaway` | Workshop Giveaway | IN (not read) |
| 152 | `WorkshopsAdvanced` | Workshops Advanced | **held out of the batches**: breaks at start-up on 1.5.7 (§6) **Stays off until its author updates it** (relay 12-06). |
| 153 | `ArrangeMarriageForFamily` | Arrange Marriage Rework |  |
| 154 | `BannerlordExpanded.ChildrenExpanded` | BE - Children Expanded |  |
| 155 | `BetterMarriage` | Better Marriage |  |
| 156 | `ChildrenGrowFasterRedux` | Children Grow Faster Redux |  |
| 157 | `CustomFamily` | Custom Family | IN: its loader picks the clean v1.5 build (false breaker, §6) |
| 158 | `FamilyControl` | Family Control (Pregnancy) |  |
| 159 | `Bannerlord.FamilyTree` | Family Tree Reforged |  |
| 160 | `HealthyRelationships` | Healthy Relationships |  |
| 161 | `IllegitimateChildrenAIAware` | Illegitimate Children AI Aware |  |
| 162 | `Romance` | Romance |  |
| 163 | `TheyMarried` | They Married (Your Companions) |  |
| 164 | `TrueBloodlines` | TrueBloodlines |  |
| 165 | `WomeninCalradia` | Women in Calradia | IN (not read) |
| 166 | `CaptureShipsOnVictory` | Capture Enemy Ships on Victory |  |
| 167 | `FourberieNaval` | Flibusterie | **held out of the batches**: breaks at load or start-up on 1.5.7 (§6) **Stays off until its author updates it** (relay 12-06); it also needs Fourberie v1.5.7.2. |
| 168 | `NavalDLCBalanceFix` | Naval DLC Balance Fix |  |
| 169 | `Overfleet` | Overfleet |  |
| 170 | `ShipCargo` | Ship Cargo |  |
| 171 | `Bannerlord.ShipmasterReworked` | Shipmaster Skill Reworked |  |
| 172 | `SimpleNaval` | Simple Naval Improvements |  |
| 173 | `unlock_ship_upgrade` | Unlock Ship Upgrade |  |
| 174 | `DynamicPartySize` | Dynamic Party Size |  |
| 175 | `LivingArmies` | Living Armies |  |
| 176 | `LivingWanderers` | Living Wanderers - AI Overhaul | IN: loads through CalradiaWorldEngine.Compat (§9) |
| 177 | `MoreRaiding` | More Raiding |  |
| 178 | ~~`MLWReforged`~~ | My Little Warband Reforged | **alternative, leave it off**: its save id 1436500013 (`MLWCustomUnitSaveBehavior`) is also Serve as Soldier's (`ServeAsSoldier.Core.Duty`); native adds save ids with `Dictionary.Add`, so the game throws at start with both. Serve as Soldier stays (it replaces our Enlist). roadmap/MOD_SAVES_1206.md |
| 179 | `Bannerlord.PartyAI` | Party AI Controls Reforged |  |
| 180 | `PartySizeReunited` | Party Size Reunited |  |
| 181 | `SupplyLines` | Supply Lines |  |
| 182 | `FreeCompany` | Free Company - Mercenary Overhaul |  |
| 183 | `LongerMercenaryContracts` | Happy's Improved Mercenaries |  |
| 184 | `ImmersiveRecruitCommoners` | Immersive Recruit Commoners |  |
| 185 | `ImprovedHireMercenaries` | Improved Hire Mercenaries |  |
| 186 | `Promoted` | Promoted | IN: loads through CalradiaWorldEngine.Compat (§9) |
| 187 | `ReDistinguishedService` | Re-Distinguished Service |  |
| 188 | `Retinues` | Retinues |  |
| 189 | `ServeAsSoldier` | Serve as Soldier 1.5.7.6 | replaces our Enlist: set `enlist=0` and `enlist_discharge=0` while it is on (§8, Player career) |
| 190 | `FaithsOfCalradia` | Faiths of Calradia |  |
| 191 | `CultureDiversityMod` | Culture Diversity Mod |  |
| 192 | `DynaCulture` | DynaCulture |  |
| 193 | `SettlementCultureDrift` | Settlement Culture Drift |  |
| 194 | `SettlementsChangeCulture` | Settlements Change Culture |  |
| 195 | `BannerlordExpanded.SettlementInteractions` | BE - Settlement Interactions |  |
| 196 | `GarrisonDoSomething` | Garrison Do Something |  |
| 197 | `Governors Handle Issues` | Governors Handle Issues (Reloaded) |  |
| 198 | `ImprovedGarrisons` | Improved Garrisons |  |
| 199 | `RaiseRelationWithTownAndVillage` | Raise Relation With Town And Village |  |
| 200 | `FeastMod` | FeastMod (feasts) | added 12-06 |

**Batch 4: Character, prisoners, tournaments, smithing, quests, looks with code, QoL**

| # | Module id | Mod | Note |
|---|---|---|---|
| 201 | `AdonnaysTroopChanger` | Adonnay's Troop Changer (ATC) |  |
| 202 | `DeReMilitari` | De Re Militari |  |
| 203 | `BetterNativeArmors` | Better Native Armors |  |
| 204 | `ChampionsRelics` | Champion's Relics |  |
| 205 | `Jarl's Grafted Armory` | Jarl's Grafted Armory |  |
| 206 | `MalfoyCollection` | Malfoy Collection |  |
| 207 | `Warlord` | Warlord Pack | IN (not read) |
| 208 | `(module id not read)` | Windwhistle's Collection | IN (not read) |
| 209 | `BannerColorPersistence, BannerColorPersistence` | Banner Color Persistence + BannerPaste |  |
| 210 | `BannerFix` | Banner Fix |  |
| 211 | `Bannerlord.BannerCraft` | BannerCraft (Updated) |  |
| 212 | `Carrier` | Carrier - Banners and Torches |  |
| 213 | `Bannerlord.HeraldryStudio.CompleteCollection` | Heraldry Studio |  |
| 214 | `RaiseYourBanner` | Raise your Banner |  |
| 215 | `RaiseYourTorch` | Raise your Torch |  |
| 216 | `WarSailsBannerSails` | WarsailsBannerSails | IN (not read) |
| 217 | `WarCryWarHornOrderHorns` | War Cry, War Horn and Order Horn | IN (not read) |
| 218 | `BetterAttributes` | Better Attributes |  |
| 219 | `BetterSkills` | Better Skills |  |
| 220 | `CharacterDevelopmentEditor` | Character Development Editor |  |
| 221 | `Cultured Start Reloaded` | Cultured Start Reloaded |  |
| 222 | `zzCharacterCreation, zzCharacterCreation_AdditionalSliders` | Detailed Character Creation |  |
| 223 | `Education` | Education |  |
| 224 | `HealingOnKillBasedOnMedicineSkill` | Healing On Kill Based On Medicine |  |
| 225 | `HeroesEvolve` | Heroes Evolve |  |
| 226 | `JackOfAllTrades` | Jack of All Trades | **held out of the batches**: breaks at load or start-up on 1.5.7 (§6) **Stays off until its author updates it** (relay 12-06). |
| 227 | `Leveling_Rebalance` | Leveling Rebalance |  |
| 228 | `Limitless` | Limitless |  |
| 229 | `ProvenSteel` | Proven Steel |  |
| 230 | `ShowSkillLimit` | Show Skill Limit |  |
| 231 | `TakeBothPerks` | Take Both Perks (RELOADED) |  |
| 232 | `PlayerSwitcher` | The Original Player Switcher |  |
| 233 | `TraitsHaveEffects` | Traits and Wanderer Cultures Have Effects |  |
| 234 | `TraitsOfCalradia` | Traits of Calradia |  |
| 235 | `TrueLimits` | True Limits |  |
| 236 | `HairAddons, New_Hair` | DLX Hair Layers |  |
| 237 | `ScarsExtra` | Extra Complexion |  |
| 238 | `xxFemaleHead` | Female Head Overhaul | IN (not read) |
| 239 | `RandomBodies` | Random Bodies |  |
| 240 | ~~`Accompany`~~ | Accompany (Follow) Party | **alternative, leave it off**: its whole point is the campaign map (R-163 B2, relay 12-06; tools/design/MOD_MAP_UI.md): acts only while the map screen is on top (hover a party's map icon, press its key, your party escorts it); in our world you ride yourself |
| 241 | `Cutscenes_Extended` | Cutscenes Extended |  |
| 242 | ~~`RestartPlus`~~ | Restart (Plus) | **alternative, leave it off**: `bool` prefix on `HeroCreator.DeliverOffSpring` against the AII add-on Illegitimate Children, which stays (§9) |
| 243 | `ScatterAroundExpanded` | Scatter Around Expanded |  |
| 244 | `BannerlordPlus` | Bannerlord Plus |  |
| 245 | `MagnumOpus` | Magnum Opus |  |
| 246 | `IWantMoreMusic` | IWantMoreMusic + Medieval Music Pack |  |
| 247 | `LipottyTroops` | Realistic Military - Coin and Contract |  |
| 248 | `AIExecutioner` | AI Executioner |  |
| 249 | `HorsesDie` | Horses Die |  |
| 250 | `AstralJarl_ImprisonEveryone` | Imprison Everyone |  |
| 251 | `JGUM` | Just Give Up Man (Surrender) |  |
| 252 | `MorePrisonerInteractions` | More Prisoner Interactions - Reloaded |  |
| 253 | `PerfectExecutioner` | Perfect Executioner |  |
| 254 | `PlayerExecuteEdit` | Player Execution |  |
| 255 | `RealisticPrisoner` | Realistic Prisoner |  |
| 256 | `SurrenderTweaks` | Surrender Tweaks |  |
| 257 | `AchievementUnblocker` | Achievement Un(bloc)ker |  |
| 258 | `BetterSaveLoad` | Better Save and Load |  |
| 259 | ~~`BetterPartyTooltip`~~ | BetterPartyTooltip | **alternative, leave it off**: its whole point is the campaign map (R-163 B2, relay 12-06; tools/design/MOD_MAP_UI.md): patches the map bar's party tooltips (`MapInfoVM.UpdatePlayerInfo`) and the army overlay; our world has no map bar |
| 260 | `ButterEquipped` | Butter Equipped |  |
| 261 | `CharacterReload` | Character Reload |  |
| 262 | `Bannerlord.EncyclopediaExtender` | Encyclopedia Extender Reforged |  |
| 263 | `EquipmentUIHelper` | Equipment UI Helper |  |
| 264 | ~~`MBFastDialogue`~~ | Fast Dialogue (UPDATED) | **alternative, leave it off**: its postfix on `DefaultEncounterGameMenuModel.GetEncounterMenu` swaps the "encounter" menu for its own "fast_combat_menu". About 16 of our hooks key on "encounter" (BattleSummary.HidesMenu, RaidPresence, HideoutOrders, OpenWorldCampaignContext, SettlementPresence, and the result steps of BattleChoices, NavalFight, SiegeAftermath and Parley), and it puts a menu over the world at each hostile meeting (relay 12-06, option A) |
| 265 | `FindHero` | Find Hero |  |
| 266 | `Bannerlord.GameMaster` | GameMaster (BLGM) |  |
| 267 | `Hotkeys` | Hotkeys |  |
| 268 | `IDontCare` | I Dont Care - Campaign Log Filter |  |
| 269 | `InventoryFilter` | InventoryFilter |  |
| 270 | ~~`Bannerlord.LeaveOnClick`~~ | Leave on Click | **alternative, leave it off**: its whole point is the campaign map (R-163 B2, relay 12-06; tools/design/MOD_MAP_UI.md): a postfix on `MapScreen.HandleLeftMouseButtonClick` that leaves a settlement on a map click; in our world you walk out of the gate |
| 271 | `NoMoreClones` | NPC Fixes Collection |  |
| 272 | ~~`LevelUpNotifications`~~ | Notifications for Level Up | **alternative, leave it off**: its whole point is the campaign map (R-163 B2, relay 12-06; tools/design/MOD_MAP_UI.md): its only code is a `MapView` tick that lights the map bar's party and character dots; the map screen never ticks in our world |
| 273 | `Performance` | Performance Optimizer |  |
| 274 | `PerformanceTweaks` | Performance Tweaks |  |
| 275 | `SendCompanionToAnotherClan` | Send Companion To Another Clan |  |
| 276 | `ShowCompanionRequirements` | Show Companion Requirements for Issues |  |
| 277 | `TroopSort` | Troop Sorting |  |
| 278 | `TroopsDropAllWeapons` | Troops Drop All Weapons |  |
| 279 | ~~`UsefulSkips`~~ | Useful Skips | **alternative, leave it off**: `bool` prefix on `TutorialPhaseCampaignBehavior.FinalizeTutorialPhase` against Cultured Start Reloaded, which stays (§9) |
| 280 | `XorberaxLegacy` | Xorberax's Legacy Revived | IN (not read) |
| 281 | `CompleteQuestsToGainSkills` | Complete Quests To Gain Skills |  |
| 282 | `QuestRenownReward` | Meaningful Quests |  |
| 283 | `WeeklyQuests` | Weekly Quests | IN (not read) |
| 284 | `WorldEventsAnnouncer` | World Events Announcer | IN (not read) |
| 285 | `BetterSmithingContinued` | Better Smithing Continued |  |
| 286 | `CraftingPieceSorter` | Crafting Piece Sorter |  |
| 287 | `ForgeMaster` | ForgeMaster - Smithing Expanded |  |
| 288 | `MasterSmith` | Master Smith |  |
| 289 | `SmithingEssentials` | Smithing Essentials |  |
| 290 | `VisibleSmithingStaminaWhileWaiting` | Visible Smithing Stamina | IN (not read) |
| 291 | `WorkingInTheArmoury` | Working In The Armoury | IN (not read) |
| 292 | ~~`ArenaOverhaulRedux`~~ | Arena Overhaul Redux | **alternative, leave it off**: `bool` prefixes against RBM on `FightTournamentGame.GetParticipantCharacters`, `GetTournamentPrize` and `TournamentManager.GivePrizeToWinner`, and against Troop Training Expanded and More Arena Events on the practice arena (§9); RBM is the one combat model |
| 293 | `BalancedTournamentArmor` | Balanced Tournament Armor |  |
| 294 | `BetterTournamentRewards` | Better Tournament Rewards |  |
| 295 | `EnhancedTournaments` | Enhanced Tournaments |  |
| 296 | `LordOfDuels` | Lord Of Duels |  |
| 297 | `MolochsDuels` | Molochs Duels Updated |  |
| 298 | `MoreArenaEvents` | More Arena Events |  |
| 299 | `TournamentOfChampions` | Tournament of Champions |  |
| 300 | `TournamentsXPanded` | Tournaments XPanded |  |
| 301 | ~~`ChooseYourTroopsWS`~~ | Choose Your Troops | **alternative, leave it off**: `bool` prefixes against RBM on the field and siege spawn handlers (`SandBoxBattleMissionSpawnHandler.AfterStart`, `SandBoxSiegeMissionSpawnHandler.AfterStart`), which our in-place battles also depend on (§9) |
| 302 | `ConvertYourTroops` | Convert Your Troops |  |
| 303 | `Dynamic Troop Equipment Reupload` | Dynamic Troop Equipment System |  |
| 304 | `RecruitableMinorFactionTroops` | Recruitable Minor Faction Troops |  |
| 305 | `TroopTrainingExpanded` | Troop Training Expanded |  |
| 306 | `(module id not read)` | TroopTree Forge | IN (not read) |

**Batch 5: AI and talk, then our world**

| # | Module id | Mod | Note |
|---|---|---|---|
| 307 | `AIInfluence` | AI Influence 7.1.3 (core) | obfuscated, refs unread |
| 308 | `AIInfluenceDPL` | Dynamic Party Leaders (core) |  |
| 309 | `AIInfluenceBattleShout` | Battle Shout (core) |  |
| 310 | `BellumCivileAIIBridge` | Bellum to AII bridge 2.0.0 (core) | still matches Bellum 1.5.5: every Bellum name it looks up exists (§6) |
| 311 | `AIPersonalities` | AI Personalities |  |
| 312 | `AIValuesLife` | AI Values Life |  |
| 313 | `SmallTalk` | Small Talk |  |
| 314 | `zzzzzUniversal-Patch` | Universal Patch | its id sorts it last on purpose: a compatibility patch for other mods |
| 315 | `CalradiaWorldEngine` | **our world, always last** | sees every final model; our AII bridge needs AI Influence loaded |

**Turn off in the game's Modules folder** (Vortex-installed, outside the downloaded list, and clashing with the world):
`RealisticWeather` (its own rain and fog in missions; our sky and weather own them), `WeatherIndicators` and
`ArtemsBetterMapVisuals` (campaign map), `Ferries` (our ferries are physical), the old `CalradiaTransitions` experiment,
and every `CWEScratch*`, `CWEShadow*` and `scratch*` folder (ours, test-only). Also turn off the older installed copies a
newer archive replaces. Those are ButterLib 2.10.4 and MCM 5.11.4, which break on 1.5.7, and RBM 4.3.0, which fails on 1.5.7.

## 2. The top decisions

1. **Nearly everything is in:** 291 of 354 (270 read plus 21 not read). Armour, looks, music, perks, companions, family,
   smithing, tournaments, quests, prisoners, troop trees and QoL all go in, unless a named fight says otherwise.
2. **Our world loads last,** after AI Influence and Universal Patch. Only then do our model wrappers and the AII bridge see
   the final game.
3. **Install the newer archive builds** over the old Vortex copies. ButterLib 2.10.4 breaks at start-up on 1.5.7 and MCM
   5.11.4 has 10 missing refs. Installed RBM 4.3.0 has 23 missing refs (the archive is 4.8.5 "for BL 1.5.7"). 18 more mods
   have a newer archive than the copy that was read: re-check those once installed.
4. **RBM is the one combat model.** Realistic Combat Mod, Better Combat and CCC are alternatives: each is a second whole combat
   model. Six more mods have `bool` prefixes on RBM's methods and are alternatives: POC Color, Shadow Tweaks, Death for All,
   Organized Frontline, Troop Editor, Cheats Reload.
5. **Bellum Civile owns rebellions and clan defection.** Separatism and Clan Migration Tweaks have `bool` prefixes on the same
   `DiplomaticBartersBehavior` methods. Better Prisoners has one on Bellum's prisoner tick.
6. **Living Economy owns the economy.** Economy Overhaul (broken on 1.5.7), Harvest And Production and True Town Gold replace
   its models. Two leftover overlaps are accepted: Improved Garrisons' party size and Better Attributes' wages (§1).
7. **Calradia at War + Custom Spawns own bandits.** Bandit Militias Redux would double the hordes and patches our ambush hook.
   Bandit Black Hole removes bandits.
8. **The skip list is unchanged** (29): map, settlement and sky replacers, Banner Kings, total conversions, campaign-map
   tools, battle-scene pickers, things our world does physically (ferries, couriers, camping, hunting, time), and stamina (the
   user's call).
9. **Fourberie needs a port for 1.5.7** (10 missing refs, some in model overrides). Batch 3 of the launch test answers whether
   that's a broken feature or a failed campaign start. **Bellum Civile is fixed:** the user installed 1.5.5 on 12-06 (0 missing
   refs). Leave the old standalone `BellumCivile.NavalDLCPatch` module off, because 1.5.5 has that patch built in (§6).
10. **Launch in 5 batches** in load order (§1), with Better Exception Window on from batch 1. Each failure found that way
    becomes an alternative or needs-port row here.

## 3. Compatibility (question 1)

### With our world

Our module turns the campaign map into one mission. Campaign behaviours, models and events still tick, so **most system mods
work unchanged.** They break only where they need something we replaced:

| What a mod needs | What our world gives | Effect |
|---|---|---|
| Campaign models and behaviours (economy, politics, AI, family, skills) | the native campaign, unchanged | **works** |
| A **game menu** (town, village or castle option) | `OpenWorldMenus` shows native menus over the world; `NativeMenuOption` maps a physical action to a menu option | **works** for options in menus the player opens. An option in a visit menu the world skips (we walk in instead) appears only once a prompt is mapped to it |
| A **map notification** (votes, offers, births) | `NoticeView` hosts the map's notification view model over the world | works; behind `KingdomBuild`, not smoke-tested |
| Screens (kingdom, clan, party, encyclopedia) through UIExtender | pushed natively | **works** |
| **MapScreen or the map scene** (borders, icons, map widgets, map camera) | not on screen | silently does nothing, or costs a check a frame |
| Its own **battle or siege scene** | battles and sieges are fought in place, in the world | **ignored or conflicts** |
| A **mission behaviour on every mission** (RTS camera, battle AI, morale) | the open world IS a mission | it also runs in the world: test before use |
| The **map scene, terrain, sky, atmosphere or settlements.xml** | ours | **conflicts** |

Harmony targets a mod shares with ours. These were found statically, so whether each is a prefix that skips is not known:

| Mod | Shared targets | Read |
|---|---|---|
| Banner Kings Redux | `DefaultPartySpeedCalculatingModel.CalculateFinalSpeed`, `DefaultMapTrackModel.GetTrackLife`, `DefaultMapVisibilityModel.GetPartySpottingRange`, `DefaultPartyMoraleModel.GetEffectivePartyMorale`, `FoodConsumptionBehavior.MakeFoodConsumption`, `MobileParty.SetMoveEngageParty`, `VassalAndMercenaryOfferCampaignBehavior.CreateMercenaryOffer` | skip |
| Bannerlord Cheats Reload | party speed, spotting, morale, `DefaultTradeItemPriceFactorModel.GetPrice`, `HeroDeveloper.GetFocusFactor` | cheat tool; off in play |
| Bandit Militias Redux | `AiLandBanditPatrollingBehavior.AiHourlyTick` (our ambush hook), `EnterSettlementAction.ApplyForParty`, `MapEvent.FinishBattle` (ours is a trace) | alternative (decision 7) |
| Harvest And Production | `DefaultPartySpeedCalculatingModel.CalculateFinalSpeed`, `EncounterManager.StartSettlementEncounter` | alternative; the encounter patch matters, because our settlement visits start there |
| Retinues, Living Armies, More Raiding, Dynamic Troop Equipment, Banner Color Persistence | `Mission.SpawnAgent` | ours on it is a perf probe (`PerfAll`), not a feature: no fight. Theirs are prefixes, so test with our world's people |
| RBM, Calradia 1403 | `Mission.MissileHitCallback` | RBM is the pick: test arrows in the world |
| BattleSize Resized / Troops Drop All Weapons | `Agent.Die` / `Mission.OnAgentRemoved` | alternatives |
| Better Attributes, Retinues | `DefaultPartyMoraleModel.GetEffectivePartyMorale` | both add lines; fine |
| More Arena Events | `ArenaPracticeFightMissionController.StartPlayerPractice` | we patch it for the arena pocket |
| Titles | `MissionConversationVM.Refresh` | names in talk; check with AII |
| I Dont Care | `CampaignInformationManager.NewLogEntryAdded` | our news reads the log |
| Better Exception Window | `Mission.Tick`, `ScreenManager.Tick` | try/catch wrappers; fine |

### With each other

Two mods that replace the same campaign model: the **last one loaded wins**, and the other's rules vanish without an error.

| Model | Mods replacing it |
|---|---|
| Settlement loyalty | Separatism, Separatism Revived, Economy Overhaul, Harvest And Production, Banner Kings |
| Mobile party food consumption | Living Economy, Troop Editor, Economy Overhaul, Harvest And Production |
| Party wage / party size limit | Living Economy, Troop Editor, Economy Overhaul (+ Better Attributes, Banner Kings: wage) |
| Strike magnitude, agent damage | RBM, Kingdom Strategies Command, Economy Overhaul, Calradia 1403 |
| Settlement food, prosperity, militia, tax, economy | Harvest And Production, Banner Kings, Economy Overhaul, Improved Garrisons, True Town Gold, Campaign++ |
| Marriage | Arrange Marriage Rework, Banner Kings |
| Tournament | Balanced Tournament Armor, Economy Overhaul |
| Battle spawn | Formation Filter, Kingdom Strategies Command |

In the IN set, each of these models has one owner. Four overlaps are left on purpose, and §1 says who wins each: party size
(Improved Garrisons over Living Economy), wages (Better Attributes over Living Economy), and loyalty and diplomacy (Bellum
and Fourberie).

Most-shared Harmony targets among the mods: `DefaultCombatXpModel.GetXpFromHit` (6 mods), `DefaultTournamentModel.GetRenownReward`
(5), `Mission.SpawnAgent` (5), `Agent.HandleBlow` and `Mission.MeleeHitCallback` (4 each: RBM, Calradia 1403, Realistic
Combat Sounds, Realistic Blood, More Raiding). Shared targets matter only where both mods have a skip-capable (`bool`) prefix. §1 lists the 27 such methods and how each
pair was settled.

## 4. Which mod owns a system where mods fight (question 2)

The first pass picked one mod per system. Under the IN rule, "alternative" now means only a named fight (§1). This table
says who owns each system where there is one, and lists the alternatives with their reasons. Everything else in a system
row is IN alongside the owner.

| System | Owner | Fights with the owner (alternative), or notes |
|---|---|---|
| Libraries | Harmony, ButterLib, UIExtenderEx, MCM, Better Core, Better Exception Window | BLSE is a launcher, not a module; Unblock DLLs and Crash Doctor skipped (BLSE and our crash trail do it) |
| Combat | RBM (+WS, OSA patches, Smart RBM Patch, Better Pikes, Blunt Arena Weapons) | second whole combat models: Realistic Combat Mod, Better Combat, CCC. `bool` prefixes on RBM's methods: Shadow Tweaks, Death for All, Troop Editor, Cheats Reload, POC Color |
| Battle AI and command | RBM's AI, with Art of War, Brutal War, Cavalry Charge AI, Smarter Horse Archers, Formation Filter, Morale System and the rest IN | Organized Frontline (`bool` prefixes on RBM's formation methods); RTS Camera (adds itself to the world mission); BattleSize Resized (our world lifts the agent cap) |
| Sieges | **ours** (start in place), with Smarter Siege AI, Siege AI Fix, Epic Sieges, Siege Engines Extended, Siege Loadout, Range Finder, Shut the Front Door IN | test in the world in batch 2 |
| Content (armour, weapons, horses, banners, looks, music) | all IN | Medieval Music addon skipped (another game's music) |
| Politics | Diplomacy + Bellum Civile, with Kingdom Politics Expanded, Magnum Opus, Allegiance Overhaul, Titles, Destroy Kingdom and the rest IN | Separatism (both copies) and Clan Migration Tweaks fight Bellum (`bool` prefixes on clan-leaving) |
| Intrigue and crime | Fourberie, with Machination and Dynasty and Intrigue IN | |
| Economy | Living Economy, with Improved Economy for AI Lords, Banks, Guilds, Workshops, AutoTrader IN | Economy Overhaul, Harvest And Production, True Town Gold (same models) |
| Family, children, companions | BE Children + BE Companion, and all others IN | duplicates only (old Family Tree, the second Bodyguards) |
| Bandits and minor factions | Calradia at War + Custom Spawns, with Better Bandits Plus, ISKL Bandits, Deserters, Hideout Plus IN (Take Hideouts held: §6) | Bandit Militias Redux (same job, doubles hordes), Bandit Black Hole (removes them) |
| Lord AI and parties | AI Influence + Dynamic Party Leaders, with Party AI Controls Reforged, Living Armies, Living Wanderers, Supply Lines IN | old Party AI Controls (duplicate) |
| Player career | all IN (Serve as Soldier, Free Company, Realistic Military, Retinues, Re-Distinguished Service) | **Serve as Soldier replaces our Enlist** (`enlist=0`, `enlist_discharge=0` while it is on). Our ArmyMembership and ArmyColumn stay: they are the world side of any army membership (§8) |
| Naval | War Sails + Naval DLC Balance Fix, with Overfleet, Capture Ships, Ship Cargo, Simple Naval, Unlock Upgrades IN | Ship Ferries and Faster Ships skipped (our ferries and sea travel are physical); Nightmare Sails skipped (its own map) |
| Prisoners | all IN | Better Prisoners (`bool` prefix on Bellum's prisoner tick) |
| Tournaments, smithing, perks, quests, QoL | all IN | Stamina System skipped (the user's call) |
| Talk | AI Influence, with Small Talk IN | Voice Acting skipped (one person, one voice) |

## 5. Connecting other mods to ours (question 4)

1. **Talk to their public API, never their internals.** The pattern is `tools/design/AII_BRIDGE.md`: a second DLL inside our
   module, loaded only when the other mod is present, referencing its modding DLL with `Private=false`, never shipping it.
   AI Influence has one (`AIInfluence.Modding`, API 7).
2. **When there's no API, patch by type name and never reference their DLL.** That is `Gameplay/Compat/CustomSpawnsCompat.cs`
   (`compat_customspawns`): `AccessTools.TypeByName("CustomSpawns.Spawn.SpawnBehaviour")`, a prefix that spreads their hourly
   spawns over ticks, and their Win32 message box sent to our log.
3. **Campaign events are the shared bus.** Diplomacy's wars, Bellum's civil wars and Fourberie's schemes all end in native
   `CampaignEvents` (`WarDeclared`, `MakePeace`, `KingdomDestroyedEvent`, `OnClanChangedKingdomEvent`, `HeroKilledEvent`).
   Our `WorldStory/NativeWorldEvents` and `BellumWorldEvents` turn those into things seen in the world: banners, criers,
   news, scars. Any politics mod that uses native events shows up in the world for free.
4. **Models: wrap, don't replace.** Our model work is postfixes on `Default*` methods (weather mud, fatigue, fog, tracks). A
   mod that `AddModel`s a subclass calling `base` keeps our lines. One that replaces the model outright drops them. Living
   Economy's speed and food models must be checked for `base` calls (decision 6).
5. **Menus stay the native contract.** A mod's `AddGameMenuOption` reaches the player through `OpenWorldMenus` (the native
   `MenuViewContext` over the world). It also reaches them physically, once a world prompt maps to its option id through
   `NativeMenuOption`. A mod that adds options to a visit menu the world skips needs one mapping line per option.
6. **Scenes stay ours.** A mod that adds a settlement, battle scene or map has to be rebuilt into the world by our builder.
   It's a world job (the land model ledger), not a load-order job.

## 6. What needs updating to 1.5.7 (question 5)

**Install the archive build:** it is a 1.5.7 build, and the installed copy is older or broken. ButterLib 2.12.0, MCM 5.13.1,
RBM 4.8.5 (+WS), OSA 2.1.0, Diplomacy (archive "1.5.7"), Living Economy 1.5.0, BE Children / Companion / Settlement Interactions
v1.5.7, Harvest And Production 1.7.3 ("for BL 1.5.7"), Separatism Revived ("V1.5.7"), Perfect Executioner ("1.5.7"; the
installed copy breaks at start-up on `HeroExecutionSceneNotificationData.CreateForInformingPlayer`), Character Reload
("For v1.5.7"), Troop Sorting ("1.5.7"), BetterPartyTooltip ("for 1.5.7"), Kingdom Borders ("1.5.7", skipped anyway).

**Needs an author update or our port (no 1.5.7 build in the folder):**

| Mod | Evidence (installed copy) | What it would take |
|---|---|---|
| ~~Bellum Civile 1.1.8 (core)~~ | was 7 missing: `Kingdom.InitializeKingdom` (10 args), `DiplomacyModel.GetRelationIncreaseFactor`, `SettlementLoyaltyModel` governor culture effects, `PerkHelper.AddPerkBonusForParty`, `TooltipProperty` ctor, `Kingdom.EncyclopediaTitle` | **done:** the author's 1.5.5 (installed by the user 12-06) has 0 missing refs. See below |
| Fourberie 1.4.5.1 (core) | 10 missing: `ExecutionRelationModel`, `PartyHealingModel.GetHeroesEffectedHealingAmount`, `DiplomacyModel.GetRelationIncreaseFactor`, governor loyalty effects, `Hideout.IsSpotted`, `Mission.SpawnAgent(AgentBuildData,bool)`, `UsableMachine.GetDescriptionText` | author rebuild; its stealth missions call the old `SpawnAgent` |
| Economy Overhaul 1.1.6 | 107 missing, 3 at start-up (`HotKeyManager.RegisterContext`, `PerkHelper.AddPerkBonusForTown`) | rebuild; skip |
| Kingdom Strategies Command | 65 missing, start-up (`HotKeyManager.LoadAsync`) | skip |
| CCC 6.0 | 91 missing, start-up (`TaleWorlds.Diamond` client types) | skip |
| Family Control 1.7.8 | `MissionCameraFadeView` (removed) at start-up | skip |
| Banner Kings Redux | 17 missing, `OnCharacterCreationIsOverEvent` at start-up | skip |
| Encyclopedia Extender Reforged | 8 missing (feature paths) | alternative only |
| Shadow Tweaks, DismembermentPlus, RTS Camera, Troop Editor, Improved Garrisons, Better Smithing Continued | 2-6 missing each (feature paths) | each feature fails when used |

**Bellum Civile 1.5.5 (installed by the user 12-06, scanned the same day, metadata only).**
- **1.5.7:** `BellumCivile.dll` resolves all 60,030 references to game types and members (1.1.8 had 7 missing). It
  references MCM 5.13.1, so it needs the newer MCM archive installed, not the old 5.11.4 copy.
- **War Sails patch:** 1.5.5 ships `BellumCivile.NavalDLCPatch.dll` beside `BellumCivile.dll` and loads it itself
  (`NavalDlcPatchBootstrap`, `EnableStandalone`). It logs a warning if that DLL is missing. The old standalone module
  `BellumCivile.NavalDLCPatch` 1.0.45 (built against UIExtenderEx 2.13.2) still resolves, but it is a second copy of an
  assembly with the same name and the same mixins. **Leave it off** in the launcher.
- **AII bridge 2.0.0:** it reaches Bellum only by name (reflection), never by a compiled reference. Every name it looks up
  exists in 1.5.5: `BellumCivile.FactionManagerBehavior`, `BellumCivile.Behaviors.CivilWarResolutionBehavior`,
  `GetFactionsInKingdom`, `GetRebelFaction`, `CalculateFactionPower`, `CalculateLoyalistPower` and `RemoveMember`. Its
  notification hook finds Bellum's methods by pattern. If the pattern misses, it logs "no BellumCivile notification methods
  patched": look for that line in batch 3.
- **HarvestAndProduction:** an optional dependency. Bellum reaches it only by reflection (council harvest incidents, lordship
  income, `ClanFinanceModelPatch`) and runs without it. It stays an alternative here (it replaces Living Economy's models).
  Bellum doesn't need it.
- **Fights unchanged:** 1.5.5 still has `bool` prefixes on `DiplomaticBartersBehavior.ConsiderClanLeaveKingdom` and
  `ConsiderClanJoin` (against Separatism and Clan Migration Tweaks) and on `PrisonerReleaseCampaignBehavior.DailyHeroTick`
  (against Better Prisoners). Those three stay alternatives.
- **Shared with our world** (222 patched methods): `CampaignInformationManager.NewMapNoticeAdded`, where Bellum and our
  `PlayerNews` both have `bool` prefixes. Bellum loads first, so its prefix can drop a notice before our notice routing sees
  it. In batch 3, check that civil-war notices reach the world. `MarriageOfferCampaignBehavior.CreateMarriageOffer`: Bellum
  has a `bool` prefix, and ours (KingdomLayer) is a postfix that still runs. `MissionConversationVM.Refresh`: both are
  postfixes.
**Ports and start-up breakers in the final order (workstream 1, 12-06, metadata scan of the installed set).** Harmony can't
fix these at run time: a method whose body names a removed member can't be read for a prefix or transpiler (MonoMod fails
the same way, tried on a copy of KPE), and a class missing a 1.5.7 abstract member fails to load. So they are **held out of
the launch batches** (`tools/mods/final_order.tsv`, column `held`; `order3.py` `HELD`) and keep their place in the order for
when a fix lands:

| Module | Breaks on 1.5.7 | Fix |
|---|---|---|
| Fourberie 1.4.5.1 | TypeLoad: `FModelCrime`, `FModelDiplo`, `FModelMapSpeed` lack 1.5.7 abstract members (`GetEffectiveCrimeChange`, `GetEffectiveRelationChange`, `GetSkeletalCrewCount`); 10 missing refs | **download Fourberie v1.5.7.2**: the installed FourberieNaval already asks for it |
| FourberieNaval | depends on Fourberie v1.5.7.2 | comes back with that download |
| Living Wanderers 2.1.15 | TypeLoad: `LWCombatSimulationModel` lacks `SimulateHit`, `GetShipCombatScore`, `GetShipCombatImportance`; `LWPartySpeedModel` lacks `GetSkeletalCrewCount`; `LWRaidModel` lacks the float `GetRaidLootMultiplier` | **IN through CalradiaWorldEngine.Compat** (§9): the 5 members are added, each forwarding to the model under |
| Clan Control 1.5.0, Custom Family 1.5.2 | **false breakers**: each ships per-version DLLs and its loader picks the clean v1.5 build; the flagged ref sat in an older copy | IN |
| Jack of All Trades 1.2.1 | start-up: `CampaignEvents.OnCharacterCreationIsOverEvent` changed type (now `IMbEvent<int>`); 6 Harmony patch targets gone | author update (held) |
| Workshops Advanced 1.0.1 | start-up: a workshop event on `CampaignEvents` whose signature changed | author update (held) |
| Promoted 1.1.7 | `HeroDeveloper.InitializeHeroDeveloper()` (removed; 1.5.7 takes `bool developCharacterStats`), in `DoPromotion`, not at start-up | **IN through CalradiaWorldEngine.Compat** (§9): the call goes to a shim passing `false` |
| Take Hideouts 1.11.6 | its Harmony patches name types 1.5.7 moved or removed (`BanditsCampaignBehavior`, `HideoutMissionController`, `MapMobilePartyTrackerVM`, `PartyScreenManager`); 55 missing refs | author update |
| Kingdom Politics Expanded 1.3.0.0 | 1 missing call, not at start-up: `PerkHelper.AddPerkBonusForTown(perk, town, ref)` in `Utilities.GetTownTaffifs`; 1.5.7 has `bool AddPerkBonusForTown(perk, town, bool isPrimaryBonus, ref ExplainedNumber)` | **IN through CalradiaWorldEngine.Compat** (§9): its 4 call sites go to a shim passing `true` |
| Artems Lively Animations 1.3.7 | false positive: the "missing" ref is the scanner tripping on a bundled BUTR crash-report DLL | stays IN |

The general fix is now built: **CalradiaWorldEngine.Compat** (§9) rewrites an allowlisted mod's DLL as the game loads it; the
mods' files never change. `Fourberie.dll.bak_147` and `UIExtenderEx` `.dll.bak_147` files sit beside the installed copies,
of unknown origin: harmless (the game loads `.dll` only), not ours.


**Can't tell from metadata (obfuscated):** AI Influence, AI Values Life, Art of War, Hold Court, Ship Cargo, Ship Ferries,
Supply Lines, Player Execution, Realistic Prisoner, Achievement Unblocker, Garrison Do Something, Tournament of Champions.
Only a load answers these.

## 7. What an open world still lacks (question 6)

The systems a player of an open-world RPG expects, matched against the IN set and our world:

| System | Who covers it today | Gap |
|---|---|---|
| Crime that is witnessed: guards react, fines, jail, bounties | Fourberie (schemes, criminal pacts), our Law/OutlawPatrols | **no witness model**: a crime seen by someone nearby versus one done unseen. KCD2's core loop |
| Jobs and day work: reaping, hauling, guarding a caravan, for coin | our HuntingJobs, GateDuty, Bandits/Courier/Escort issues | **no general day-labour system** tied to the village economy |
| Needs: food, sleep, rest, wounds that heal slowly | our Survival (food), CampRest, LastingWounds | sleep and healing by rest are thin; no mod in the folder adds them |
| Medicine and herbs | none | **missing**: gathering, poultices, sickness |
| Reading, learning and literacy | none (Education is children only) | missing: skill books, a scribe |
| Trade on foot: haggling, a market stall, a caravan you ride with | native trade screen; Living Economy (prices) | **no physical trade**: buying happens in a screen |
| Property and household | our Properties (houses, workshops) | rents and upkeep tied to Living Economy prices |
| Reputation per place, not per lord | our Recognition, Deeds | no mod; ours covers it |
| Horse care: feed, shoe, stable, injury | Horses Die (old), Better Horses | **missing as a system** |
| Gambling and tavern games | native board games | dice in taverns; no mod |
| Law and justice: courts, trials, executions | Perfect Executioner, Player Execution, Bellum | trials as a scene in the hall: none |
| Faith: churches, priests, holy days | Faiths of Calradia (unscanned), Banner Kings (out) | Faiths of Calradia is the candidate once read |
| A fast-travel rule (carts, ferries, inns) | our ferries, RoadSpeed | coach/cart travel between towns: none |
| The map the player carries | R-162 minimap (planned) | ours |
| Mod-made quests in the world | Random Events, Weekly Quests, Meaningful Quests (all map/menu-based) | none places its quest in a physical spot; that needs a bridge like §5.5 |

The cheapest big wins are **crime that is witnessed** and **day work.** Both live where the world and the systems meet: the
world supplies who saw it and where the work is, and a system supplies the rules.

---

## 8. Every mod (one table per system)

Columns: Nexus ID (link), mod, archive version and the installed version where one exists, the 1.5.7 check, dependencies
outside the core libraries, what its code and data touch, the verdict, and the reason. Duplicates of one Nexus page (OSA's
four files, RBM's two, Mercenary Warfare and Workshop Giveaway's identical copies) are separate rows.

### AI behaviour

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [6725](https://www.nexusmods.com/mountandblade2bannerlord/mods/6725) | AI Personalities | archive 1.0.6; installed v1.0.6 | installed copy: all refs resolve | - | - | **IN** | 5 |  |
| [481](https://www.nexusmods.com/mountandblade2bannerlord/mods/481) | AI Values Life | archive 1.20.1; installed v1.19.0 | installed copy: obfuscated, refs unread | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 5 |  |

### Animations

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [5059](https://www.nexusmods.com/mountandblade2bannerlord/mods/5059) | Artems Lively Animations | archive 1.3.4; installed v1.3.7 | installed copy: all refs resolve (the 1 "missing" was the scanner tripping on a bundled BUTR crash-report DLL) | - | scenes; battles | **IN** | 2 | |

### Armour & weapons content

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [12219](https://www.nexusmods.com/mountandblade2bannerlord/mods/12219) | Ben's Ultimate Armory | archive 1.5.7 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [9191](https://www.nexusmods.com/mountandblade2bannerlord/mods/9191) | Better Native Armors | archive v1.2.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [8777](https://www.nexusmods.com/mountandblade2bannerlord/mods/8777) | Champion's Relics | archive v1.1.6 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [2505](https://www.nexusmods.com/mountandblade2bannerlord/mods/2505) | De Re Militari | archive 6.2.0; installed v5.0.8 | installed copy: data only (no code) | AdonnaysTroopChanger, RBM | - | **IN** | 4 |  |
| [11487](https://www.nexusmods.com/mountandblade2bannerlord/mods/11487) | Expanded Bannerlord Armoury | archive 2; installed e1.5.2 | installed copy: data only (no code) | - | data settlements | **IN** | 1 |  |
| [9663](https://www.nexusmods.com/mountandblade2bannerlord/mods/9663) | Hyarti weapon pack | archive 3.4 | data only (no code): nothing to break | - | data shaders | **IN** | 1 |  |
| [11018](https://www.nexusmods.com/mountandblade2bannerlord/mods/11018) | Jarl's Grafted Armory | archive 1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [5356](https://www.nexusmods.com/mountandblade2bannerlord/mods/5356) | Malfoy Collection | archive V1.3.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [7133](https://www.nexusmods.com/mountandblade2bannerlord/mods/7133) | Norman Armory - Reworked | archive 2.0 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [2593](https://www.nexusmods.com/mountandblade2bannerlord/mods/2593) | OSA Integration for De Re Militari | archive 6.2.2 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [2829](https://www.nexusmods.com/mountandblade2bannerlord/mods/2829) | Open Source Armory (OSA/OSW/OSS) | archive 2.1.0; installed v1.8.0 | installed copy: data only (no code) | OpenSourceSaddlery, RBM | - | **IN** | 2 | OSA + RBM patch |
| [2829](https://www.nexusmods.com/mountandblade2bannerlord/mods/2829) | Open Source Armory (OSA/OSW/OSS) | archive 2.1.0; installed v1.18.0 | installed copy: data only (no code) | - | data shaders | **IN** | 1 | Open Source Armory: native-style armour, data only, loads clean |
| [2829](https://www.nexusmods.com/mountandblade2bannerlord/mods/2829) | Open Source Armory (OSA/OSW/OSS) | archive 2.1.0; installed v1.8.0 | installed copy: data only (no code) | - | data shaders | **IN** | 1 | Open Source Saddlery |
| [2829](https://www.nexusmods.com/mountandblade2bannerlord/mods/2829) | Open Source Armory (OSA/OSW/OSS) | archive 2.1.0; installed v1.8.0 | installed copy: data only (no code) | - | data shaders | **IN** | 1 | Open Source Weaponry |
| [1394](https://www.nexusmods.com/mountandblade2bannerlord/mods/1394) | Overhead Shieldwall (Testudo) | archive v1.3.0 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [5961](https://www.nexusmods.com/mountandblade2bannerlord/mods/5961) | Royal Crown | archive 1.0.5 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [5655](https://www.nexusmods.com/mountandblade2bannerlord/mods/5655) | Warlord Pack | archive 1.1.6.1 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |
| [6389](https://www.nexusmods.com/mountandblade2bannerlord/mods/6389) | Windwhistle's Collection | archive 25.12.07.1 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |

### Bandits & minor factions

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [11441](https://www.nexusmods.com/mountandblade2bannerlord/mods/11441) | Better Bandits Plus | archive v10.8.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [5156](https://www.nexusmods.com/mountandblade2bannerlord/mods/5156) | Deserters | archive 0.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [3668](https://www.nexusmods.com/mountandblade2bannerlord/mods/3668) | Hideout Plus | archive 1.2.4 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [10376](https://www.nexusmods.com/mountandblade2bannerlord/mods/10376) | ISKL Bandits Expanded | archive 1.6.0; installed v1.4.1.0 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | settlements; menus; parties; dialogue | **IN** | 3 |  |
| [500](https://www.nexusmods.com/mountandblade2bannerlord/mods/500) | Kill Bandits Raise Relations | archive 4.0.1; installed v2.1.4 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements; parties | **IN** | 3 |  |
| [5676](https://www.nexusmods.com/mountandblade2bannerlord/mods/5676) | PeasantRevenge | archive 28.0.0.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [2178](https://www.nexusmods.com/mountandblade2bannerlord/mods/2178) | TakeHideouts | archive 1.11.6 | installed: patch targets gone | - | bandits; hideouts | **needs-port (held)** | - | its patches name game types 1.5.7 moved or removed (`BanditsCampaignBehavior`, `HideoutMissionController`, `MapMobilePartyTrackerVM`, `PartyScreenManager`) and it has 55 missing refs (harmonycheck 12-06). Held out of the batches (§6) |
| [8342](https://www.nexusmods.com/mountandblade2bannerlord/mods/8342) | Vanilla Minor Factions | archive 1.0.2 | not read (D: offline) | - | - | **IN (not read)** | 3 | archive not read (D: offline); in by the default rule |
| [7433](https://www.nexusmods.com/mountandblade2bannerlord/mods/7433) | Bandit Black Hole | archive V1.1.2; installed v1.0.9 | installed copy: all refs resolve | - | settlements; parties; dialogue | **alternative** | - | removes bandits: undoes Calradia at War |
| [9064](https://www.nexusmods.com/mountandblade2bannerlord/mods/9064) | Bandit Militias Redux | archive 1.5.7.3; installed v4.7.0 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements; menus; parties | **alternative** | - | does the same job as Calradia at War + Custom Spawns (bandit hordes; both together double them) and patches AiLandBanditPatrollingBehavior.AiHourlyTick, our ambush hook |
| [10304](https://www.nexusmods.com/mountandblade2bannerlord/mods/10304) | Jomsborg Pirates | archive 1.1.3.3 | not checked (DLLs on D:, offline) | - | data settlements | **skip** | - | adds a settlement (settlements.xml): our world has no building for it |

### Banners & heraldry

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [2637](https://www.nexusmods.com/mountandblade2bannerlord/mods/2637) | Banner Color Persistence + BannerPaste | archive 1.5.1.1; installed v1.5.0 | installed copy: 2 missing refs (fail when used) | - | settlements; parties | **IN** | 4 | installed copy (v1.5.0) has 2 missing refs; install the newer archive (1.5.1.1) and re-check |
| [4600](https://www.nexusmods.com/mountandblade2bannerlord/mods/4600) | Banner Fix | archive V4.0.0 | not checked (DLLs on D:, offline) | - | data scenes | **IN** | 4 |  |
| [5932](https://www.nexusmods.com/mountandblade2bannerlord/mods/5932) | BannerCraft (Updated) | archive 1.4.7 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [3354](https://www.nexusmods.com/mountandblade2bannerlord/mods/3354) | Carrier - Banners and Torches | archive 1.6.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [12485](https://www.nexusmods.com/mountandblade2bannerlord/mods/12485) | Heraldry Studio | archive V1.9.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9340](https://www.nexusmods.com/mountandblade2bannerlord/mods/9340) | Historical Banner Icons | archive 1.3.X; installed v1.2.8 | installed copy: data only (no code) | - | - | **IN** | 1 |  |
| [3253](https://www.nexusmods.com/mountandblade2bannerlord/mods/3253) | Raise your Banner | archive V17.0.9; installed v16.1.4 | installed copy: 1 missing refs (fail when used) | BannerFix | data scenes; sky/weather/light; scenes; battles | **IN** | 4 | installed copy (v16.1.4) has 1 missing refs; install the newer archive (V17.0.9) and re-check |
| [3289](https://www.nexusmods.com/mountandblade2bannerlord/mods/3289) | Raise your Torch | archive V7.3.7; installed v7.2.7 | installed copy: 1 missing refs (fail when used) | - | data scenes; sky/weather/light; scenes; battles | **IN** | 4 | installed copy (v7.2.7) has 1 missing refs; install the newer archive (V7.3.7) and re-check |
| [10696](https://www.nexusmods.com/mountandblade2bannerlord/mods/10696) | WarsailsBannerSails | archive 1.0.5 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |

### Battle AI

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [3970](https://www.nexusmods.com/mountandblade2bannerlord/mods/3970) | Art of War | archive 2.0.1; installed v1.4.2 | installed copy: obfuscated, refs unread | Bannerlord.MBOptionScreen | - | **IN** | 2 |  |
| [4581](https://www.nexusmods.com/mountandblade2bannerlord/mods/4581) | Auto Battle Formation | archive v1.2.12.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [6980](https://www.nexusmods.com/mountandblade2bannerlord/mods/6980) | Battle Order Tweaks | archive 1.0.6 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [7295](https://www.nexusmods.com/mountandblade2bannerlord/mods/7295) | Brutal War AI Military Overhaul | archive 1.1.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 | army AI overhaul; overlaps RBM AI |
| [13837](https://www.nexusmods.com/mountandblade2bannerlord/mods/13837) | Cavalry Charge AI | archive v1.1.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [11812](https://www.nexusmods.com/mountandblade2bannerlord/mods/11812) | Formation Filter | archive v1.3.0; installed v1.0.3 | installed copy: 2 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | terrain; scenes; parties; battles; models: BattleSpawn | **IN** | 2 | installed copy (v1.0.3) has 2 missing refs; install the newer archive (v1.3.0) and re-check |
| [7955](https://www.nexusmods.com/mountandblade2bannerlord/mods/7955) | Knocked Down Heroes Influences Troops | archive 1.5.7.0; installed v1.1.6 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | battles | **IN** | 2 |  |
| [10059](https://www.nexusmods.com/mountandblade2bannerlord/mods/10059) | Realistic Morale System | archive 1.1.6.2; installed v0.0.1 | installed copy: 1 missing refs (fail when used) | Bannerlord.MBOptionScreen | battles | **IN** | 2 | installed copy (v0.0.1) has 1 missing refs; install the newer archive (1.1.6.2) and re-check |
| [1786](https://www.nexusmods.com/mountandblade2bannerlord/mods/1786) | Save Battle Formation | archive 1.8.5 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [10421](https://www.nexusmods.com/mountandblade2bannerlord/mods/10421) | Smarter AI Horse Archers | archive 1.6; installed v1.0.0 | installed copy: all refs resolve | - | battles | **IN** | 2 |  |
| [9153](https://www.nexusmods.com/mountandblade2bannerlord/mods/9153) | Unit Spawn Prioritization For AI | archive 1.5.7.0; installed v1.0.3 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | - | **IN** | 2 |  |
| [9058](https://www.nexusmods.com/mountandblade2bannerlord/mods/9058) | Organized Frontline Mod | archive 1.3.1; installed v1.1.5 | installed copy: all refs resolve | - | battles | **alternative** | - | bool prefixes on Formation.GetOrderPositionOfUnit and HumanAIComponent.GetFormationFrame, as RBM |

### Battle QoL

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [9587](https://www.nexusmods.com/mountandblade2bannerlord/mods/9587) | All Heroes Are Visible In Battle | archive 1.5.7.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [3453](https://www.nexusmods.com/mountandblade2bannerlord/mods/3453) | Auto Resolve Rebalanced | archive 1.57.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 | auto-resolve only; harmless |
| [2672](https://www.nexusmods.com/mountandblade2bannerlord/mods/2672) | BattleMiniMap | archive v3.2.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 | battle minimap; our R-162 minimap is planned |
| [2](https://www.nexusmods.com/mountandblade2bannerlord/mods/2) | Enhanced Battle Test | archive v4.3.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [3303](https://www.nexusmods.com/mountandblade2bannerlord/mods/3303) | Perfect Fire Arrows | archive V6.8.4; installed v6.8.0 | installed copy: all refs resolve | - | data scenes; sky/weather/light; scenes; battles | **IN** | 2 |  |
| [9215](https://www.nexusmods.com/mountandblade2bannerlord/mods/9215) | The Easy Horse Counter | archive 2.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [4477](https://www.nexusmods.com/mountandblade2bannerlord/mods/4477) | War Cry, War Horn and Order Horn | archive v1.5.7 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |

### Battle camera/command

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [355](https://www.nexusmods.com/mountandblade2bannerlord/mods/355) | RTS Camera and Command | archive v5.5.5; installed v5.3.20 | installed copy: 5 missing refs (fail when used) | - | terrain; scenes; settlements; menus; sieges; parties; battles | **alternative** | - | adds itself to every mission, and our open world is a mission: it takes over the world camera (battles-only after a test) |

### Battle reinforcements/size

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [12534](https://www.nexusmods.com/mountandblade2bannerlord/mods/12534) | Dynamic Reinforcements | archive 2.2.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [6501](https://www.nexusmods.com/mountandblade2bannerlord/mods/6501) | Reinforcement System | archive V3.0.8; installed v2.4.8 | installed copy: 1 missing refs (fail when used) | - | map; scenes; settlements; parties; battles | **IN** | 2 | installed copy (v2.4.8) has 1 missing refs; install the newer archive (V3.0.8) and re-check |
| [8177](https://www.nexusmods.com/mountandblade2bannerlord/mods/8177) | BattleSize Resized | archive 2.0.4; installed v2.0.3 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | scenes; battles | **alternative** | - | battle size: our world already lifts the agent cap; it patches Agent.Die and reads scenes |

### Character development

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [3434](https://www.nexusmods.com/mountandblade2bannerlord/mods/3434) | Better Attributes | archive 25.12.18.1; installed v25.12.18.1 | installed copy: all refs resolve | Bannerlord.MBOptionScreen, BetterCore | parties; battles; models: PartyWage | **IN** | 4 |  |
| [3433](https://www.nexusmods.com/mountandblade2bannerlord/mods/3433) | Better Skills | archive 25.12.06.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9953](https://www.nexusmods.com/mountandblade2bannerlord/mods/9953) | Character Development Editor | archive 1.0.13 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [10050](https://www.nexusmods.com/mountandblade2bannerlord/mods/10050) | Cultured Start Reloaded | archive 4.2.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [118](https://www.nexusmods.com/mountandblade2bannerlord/mods/118) | Detailed Character Creation | archive 1.8.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [5157](https://www.nexusmods.com/mountandblade2bannerlord/mods/5157) | Education | archive 1.5.7.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [7574](https://www.nexusmods.com/mountandblade2bannerlord/mods/7574) | Healing On Kill Based On Medicine | archive 1.5.7.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [13265](https://www.nexusmods.com/mountandblade2bannerlord/mods/13265) | Heroes Evolve | archive 1.7.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [8722](https://www.nexusmods.com/mountandblade2bannerlord/mods/8722) | Jack of All Trades | archive 1.2.1.0 | installed 1.2.1: start-up breaker | - | - | **needs-port (held)** | - | start-up: `CampaignEvents.OnCharacterCreationIsOverEvent` (removed in 1.5.7). Held out of the batches (§6) |
| [2228](https://www.nexusmods.com/mountandblade2bannerlord/mods/2228) | Leveling Rebalance | archive 2.0.5 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [14025](https://www.nexusmods.com/mountandblade2bannerlord/mods/14025) | Limitless | archive 1.0.2.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [10493](https://www.nexusmods.com/mountandblade2bannerlord/mods/10493) | Proven Steel | archive 1.5.3.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9209](https://www.nexusmods.com/mountandblade2bannerlord/mods/9209) | Show Skill Limit | archive 1.0.5; installed v1.0.4 | installed copy: 1 missing refs (fail when used) | Bannerlord.UIExtenderEx | - | **IN** | 4 | installed copy (v1.0.4) has 1 missing refs; install the newer archive (1.0.5) and re-check |
| [10885](https://www.nexusmods.com/mountandblade2bannerlord/mods/10885) | Take Both Perks (RELOADED) | archive 1.4.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [2304](https://www.nexusmods.com/mountandblade2bannerlord/mods/2304) | The Original Player Switcher | archive 1.18.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [10828](https://www.nexusmods.com/mountandblade2bannerlord/mods/10828) | Traits and Wanderer Cultures Have Effects | archive 4 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [14350](https://www.nexusmods.com/mountandblade2bannerlord/mods/14350) | Traits of Calradia | archive 1.0.39 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [2091](https://www.nexusmods.com/mountandblade2bannerlord/mods/2091) | True Limits | archive 2.0.4 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |

### Character looks

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [5144](https://www.nexusmods.com/mountandblade2bannerlord/mods/5144) | Beards Fix | archive 1.1.0; installed v1.1.0 | installed copy: data only (no code) | - | - | **IN** | 1 |  |
| [14053](https://www.nexusmods.com/mountandblade2bannerlord/mods/14053) | DLX Hair Layers | archive 2.1.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [13624](https://www.nexusmods.com/mountandblade2bannerlord/mods/13624) | Extra Complexion | archive 3.2.0 | not checked (DLLs on D:, offline) | - | data sky/weather | **IN** | 4 |  |
| [12895](https://www.nexusmods.com/mountandblade2bannerlord/mods/12895) | Hairstyles DLX Extra | archive 1 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [6175](https://www.nexusmods.com/mountandblade2bannerlord/mods/6175) | Helmet Hair Cover Tweaks Expanded | archive 2.4.1 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [5168](https://www.nexusmods.com/mountandblade2bannerlord/mods/5168) | Random Bodies | archive 2.1.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [12331](https://www.nexusmods.com/mountandblade2bannerlord/mods/12331) | Female Head Overhaul | archive 1.0.3 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |
| [9778](https://www.nexusmods.com/mountandblade2bannerlord/mods/9778) | POC Color Randomizer Revival | archive 1.4.7; installed v1.3.4 | installed copy: all refs resolve | - | map; settlements; menus; parties; battles | **alternative** | - | bool prefixes on Agent.EquipItemsFromSpawnEquipment (RBM) and Clan.UpdateBannerColorsAccordingToKingdom (Banner Color Persistence) |

### Clans & lords

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [11531](https://www.nexusmods.com/mountandblade2bannerlord/mods/11531) | Clan Control | archive 1.5.0 | installed 1.5.0: start-up breaker | - | - | **IN** | - | false breaker: its loader picks the clean v1.5 build; the flagged ref is in an older copy (§6) |
| [6653](https://www.nexusmods.com/mountandblade2bannerlord/mods/6653) | Clan Manager | archive 1.0.5.2; installed v1.0.5.1 | installed copy: 2 missing refs (fail when used) | Bannerlord.UIExtenderEx | settlements; parties; dialogue | **IN** | 3 | installed copy (v1.0.5.1) has 2 missing refs; install the newer archive (1.0.5.2) and re-check |
| [7833](https://www.nexusmods.com/mountandblade2bannerlord/mods/7833) | Extra Clans | archive 1.0.2 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [463](https://www.nexusmods.com/mountandblade2bannerlord/mods/463) | Fighting Together Relationship | archive 2.4.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [4635](https://www.nexusmods.com/mountandblade2bannerlord/mods/4635) | Houses of Calradia - Updated | archive 1.3.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [2017](https://www.nexusmods.com/mountandblade2bannerlord/mods/2017) | Interesting Clans | archive 1.0.9 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [1132](https://www.nexusmods.com/mountandblade2bannerlord/mods/1132) | Keep Own Fief | archive 0.3.0; installed v0.3.0 | installed copy: all refs resolve | - | settlements; parties | **IN** | 3 |  |
| [7398](https://www.nexusmods.com/mountandblade2bannerlord/mods/7398) | Mercenary With Fief | archive 2 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [11090](https://www.nexusmods.com/mountandblade2bannerlord/mods/11090) | More clans and mercs (Warsails) | archive 1.27 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [5729](https://www.nexusmods.com/mountandblade2bannerlord/mods/5729) | Nemesis | archive 1.6.1; installed v1.6.0 | installed copy: all refs resolve | - | scenes; settlements; parties; battles | **IN** | 3 |  |
| [2000](https://www.nexusmods.com/mountandblade2bannerlord/mods/2000) | True Relations | archive 2.1.0; installed v2.1.0 | installed copy: all refs resolve | TrueController | settlements; parties | **IN** | 3 |  |
| [8579](https://www.nexusmods.com/mountandblade2bannerlord/mods/8579) | Vassal Barons | archive 1.1.9.2 | not read (D: offline) | - | - | **IN (not read)** | 3 | archive not read (D: offline); in by the default rule |
| [12075](https://www.nexusmods.com/mountandblade2bannerlord/mods/12075) | Words Have Consequences | archive 0.1.5 | not read (D: offline) | - | - | **IN (not read)** | 3 | archive not read (D: offline); in by the default rule |
| [9342](https://www.nexusmods.com/mountandblade2bannerlord/mods/9342) | Clan Migration Tweaks | archive 1.2.3; installed v1.1.3 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | map; settlements; parties | **alternative** | - | bool prefixes on four DiplomaticBartersBehavior clan-leaving methods, as Bellum Civile (core) and Separatism |
| [2174](https://www.nexusmods.com/mountandblade2bannerlord/mods/2174) | Houses of Calradia | archive 1.2.10.2 | not checked (DLLs on D:, offline) | - | - | **alternative** | - | older Houses of Calradia; the Updated one (4635) is the same mod |
| [2071](https://www.nexusmods.com/mountandblade2bannerlord/mods/2071) | True Noble Opinion | archive 2.0.2; installed v2.0.2 | installed copy: all refs resolve | TrueController | - | **alternative** | - | bool prefix on DefaultDiplomacyModel.GetHeroesForEffectiveRelation, as Nemesis (kept) |
| [12192](https://www.nexusmods.com/mountandblade2bannerlord/mods/12192) | FeastMod | archive FeastMod_for_1.5.x; installed v2.5.0 (12-06) | installed copy: all 1,332 refs resolve; no Harmony; no models | - | clans; settlements; campaign behaviours (feasts, keep presence, event notices) | **IN** | 3 | the user downloaded it 12-06; lords hold feasts in their keeps. living-letters designs its world integration |

### Combat gore/physics

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [1591](https://www.nexusmods.com/mountandblade2bannerlord/mods/1591) | BloodMod | archive 2.8 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [14802](https://www.nexusmods.com/mountandblade2bannerlord/mods/14802) | Delirium Body Physics | archive 1.2.89 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [2190](https://www.nexusmods.com/mountandblade2bannerlord/mods/2190) | DismembermentPlus | archive 2.0.8.8; installed v2.0.8.7 | installed copy: 5 missing refs (fail when used) | - | terrain; sky/weather/light; scenes; sieges; battles | **IN** | 2 | installed copy (v2.0.8.7) has 5 missing refs; install the newer archive (2.0.8.8) and re-check |
| [8328](https://www.nexusmods.com/mountandblade2bannerlord/mods/8328) | Realistic Blood | archive 1.1.8; installed v1.0.5 | installed copy: all refs resolve | - | battles | **alternative** | - | bool prefix on Agent.HandleBlow, as Realistic Combat Sounds (kept: sound for every blow); BloodMod gives blood |

### Combat model

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [11019](https://www.nexusmods.com/mountandblade2bannerlord/mods/11019) | AI Kick N Bash | archive 1.1.0; installed v1.0.5 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | battles | **IN** | 2 |  |
| [2889](https://www.nexusmods.com/mountandblade2bannerlord/mods/2889) | Better Bows | archive 2.2.2; installed v2.2.1 | installed copy: data only (no code) | - | - | **IN** | 1 |  |
| [5150](https://www.nexusmods.com/mountandblade2bannerlord/mods/5150) | Better Pikes (RBM sub-mod) | archive 1.4.23; installed v1.1.3 | installed copy: all refs resolve | Bannerlord.MBOptionScreen, RBM, SpearPreference | battles | **IN** | 2 | RBM submod; needs SpearPreference |
| [4062](https://www.nexusmods.com/mountandblade2bannerlord/mods/4062) | Blunt Arena Weapons (RBM sub-mod) | archive 1.0.6 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [10760](https://www.nexusmods.com/mountandblade2bannerlord/mods/10760) | No More Stuck Projectiles Redux | archive 1.5.7.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [791](https://www.nexusmods.com/mountandblade2bannerlord/mods/791) | Realistic Battle Mod (RBM) | archive 4.8.5; installed v4.3.0 | installed copy: breaks: 23 missing refs, some at start-up | - | scenes; settlements; sieges; parties; battles; models: StrikeMagnitudeCalculation | **IN** | 2 | the combat model the rest of the list is built around (archive 4.8.5 is "for BL 1.5.7"). Installed 4.3.0 has 23 missing refs: replace it; installed copy (v4.3.0) has 23 missing refs; install the newer archive (4.8.5) and re-check |
| [791](https://www.nexusmods.com/mountandblade2bannerlord/mods/791) | Realistic Battle Mod (RBM) | archive 4.8.5; installed v4.3.0 | installed copy: data only (no code) | NavalDLC, RBM | - | **IN** | 2 | RBM's War Sails submod |
| [7116](https://www.nexusmods.com/mountandblade2bannerlord/mods/7116) | Realistic Combat Adjustments | archive 1.2.5; installed v1.2.5 | installed copy: all refs resolve | - | battles | **IN** | 2 |  |
| [3729](https://www.nexusmods.com/mountandblade2bannerlord/mods/3729) | Shields - They Block Things | archive 1.0.2.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [7520](https://www.nexusmods.com/mountandblade2bannerlord/mods/7520) | Smart RBM Patch | archive 1.7.9; installed v1.7.6 | installed copy: data only (no code) | RBM | - | **IN** | 2 | only for OSA+RBM item stats; keep if OSA and RBM are both on |
| [9881](https://www.nexusmods.com/mountandblade2bannerlord/mods/9881) | Spear Rework Reforged | archive 1.0 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [7201](https://www.nexusmods.com/mountandblade2bannerlord/mods/7201) | Troops Prefer Spears | archive 1.6.2; installed v1.4.4 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | battles | **IN** | 2 |  |
| [7719](https://www.nexusmods.com/mountandblade2bannerlord/mods/7719) | Unblockable Thrust | archive 1.1.3; installed v1.1.3 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | battles | **IN** | 2 |  |
| [3837](https://www.nexusmods.com/mountandblade2bannerlord/mods/3837) | Useful Alternative Attacks | archive 1.5.1; installed v1.4.0 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | battles | **IN** | 2 |  |
| [7216](https://www.nexusmods.com/mountandblade2bannerlord/mods/7216) | Vanilla AI Sieges for RBM | archive 1.1.0 | not read (D: offline) | - | - | **IN (not read)** | 2 | archive not read (D: offline); in by the default rule |
| [3188](https://www.nexusmods.com/mountandblade2bannerlord/mods/3188) | Better Combat | archive 25.12.06.1; installed v25.12.06.1 | installed copy: all refs resolve | Bannerlord.MBOptionScreen, BetterCore | battles | **alternative** | - | second whole combat model (BetterCore): same blow/damage code as RBM |
| [10002](https://www.nexusmods.com/mountandblade2bannerlord/mods/10002) | CCC - Chaotic and Cinematic Combat | archive 6.0; installed v1.3.14 | installed copy: breaks: 91 missing refs, some at start-up | - | map; terrain; sky/weather/light; scenes; settlements; menus; sieges; parties; dialogue; battles | **alternative** | - | second whole combat model, and breaks on 1.5.7 (91 missing refs at start-up) |
| [11507](https://www.nexusmods.com/mountandblade2bannerlord/mods/11507) | Realistic Combat Mod | archive 1.10.2 | not checked (DLLs on D:, offline) | - | - | **alternative** | - | second whole combat model: rewrites the same blow/damage code as RBM |
| [3127](https://www.nexusmods.com/mountandblade2bannerlord/mods/3127) | Spear Rework | archive v1.3.0 | not checked (DLLs on D:, offline) | - | - | **alternative** | - | older Spear Rework; Spear Rework Reforged (9881) is the same mod updated |
| [7933](https://www.nexusmods.com/mountandblade2bannerlord/mods/7933) | Stamina System | archive 1.6.0 | data only (no code): nothing to break | - | - | **skip** | - | the user turned stamina off (12-01) |

### Combat sounds/voices

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [10374](https://www.nexusmods.com/mountandblade2bannerlord/mods/10374) | Bandit Voice Fix | archive 1.1.1; installed v1.0.1 | installed copy: all refs resolve | - | settlements; parties; dialogue | **IN** | 2 |  |
| [7817](https://www.nexusmods.com/mountandblade2bannerlord/mods/7817) | Chivalric Combat Sounds | archive 1.5.3; installed v1.5.0 | installed: patches apply | - | battle sounds | **alternative** | - | one combat-sound mod: it and Realistic Combat Sounds both have `bool` prefixes on `Agent.HandleBlow` and `BlowWeaponRecord.GetHitSound` (§9); Realistic Combat Sounds stays |
| [5925](https://www.nexusmods.com/mountandblade2bannerlord/mods/5925) | Mordhau Voices in battle | archive 1.1.4 | data only (no code): nothing to break | - | - | **IN** | 1 | battle voices; check it doesn't double our battle shouts |
| [4456](https://www.nexusmods.com/mountandblade2bannerlord/mods/4456) | Realistic Battle Sounds | archive 3.2.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [3765](https://www.nexusmods.com/mountandblade2bannerlord/mods/3765) | Realistic Combat Sounds | archive 3.9.11; installed v3.9.4 | installed copy: all refs resolve | - | battles | **IN** | 2 |  |
| [6712](https://www.nexusmods.com/mountandblade2bannerlord/mods/6712) | Voice Acting - AI Voice Acting | archive 1.0.3 | not read (D: offline) | - | - | **skip** | - | second voice system: one person, one voice (our voice lines + the AII voice owner) |

### Companions

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [4489](https://www.nexusmods.com/mountandblade2bannerlord/mods/4489) | Auto Equip Companions | archive 1.4.8.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [6736](https://www.nexusmods.com/mountandblade2bannerlord/mods/6736) | BE - Companion Expanded | archive v1.5.7; installed v1.3.13 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements; parties; dialogue | **IN** | 3 | companions (archive v1.5.7); installed 1.3.13 is older |
| [9492](https://www.nexusmods.com/mountandblade2bannerlord/mods/9492) | Bodyguards - Companion Escort Overhaul | archive 1.2.13; installed v1.1.0.0 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | settlements; parties; dialogue; battles | **IN** | 3 |  |
| [9068](https://www.nexusmods.com/mountandblade2bannerlord/mods/9068) | Companion Recruiter | archive v1.1.7 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [9269](https://www.nexusmods.com/mountandblade2bannerlord/mods/9269) | Culture Locked Wanderers | archive 1.6.4 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [8644](https://www.nexusmods.com/mountandblade2bannerlord/mods/8644) | Dress The Wanderer | archive 9 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [369](https://www.nexusmods.com/mountandblade2bannerlord/mods/369) | Equip Best Item | archive 3.4.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [2140](https://www.nexusmods.com/mountandblade2bannerlord/mods/2140) | Transfer Companions | archive 1.1.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [8393](https://www.nexusmods.com/mountandblade2bannerlord/mods/8393) | Universal Auto Equipment | archive 1.3.8; installed v1.3.4 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen | settlements; parties | **IN** | 3 |  |
| [8600](https://www.nexusmods.com/mountandblade2bannerlord/mods/8600) | Nobles and Wanderers In AI Parties | archive 1.5.7.1 | not read (D: offline) | - | - | **IN (not read)** | 3 | archive not read (D: offline); in by the default rule |
| [1033](https://www.nexusmods.com/mountandblade2bannerlord/mods/1033) | Useful Companions | archive 0.5.5a | not read (D: offline) | - | - | **IN (not read)** | 3 | archive not read (D: offline); in by the default rule |
| [4590](https://www.nexusmods.com/mountandblade2bannerlord/mods/4590) | Bodyguards | archive 1.1.0.1; installed v1.1.0.0 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | settlements; parties; dialogue; battles | **alternative** | - | same module and version as Bodyguards - Companion Escort Overhaul (9492): one copy |

### Core libraries

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [1](https://www.nexusmods.com/mountandblade2bannerlord/mods/1) | Bannerlord Software Extender (BLSE) | archive 1.7.5 | data only (no code): nothing to break | - | - | **IN** | - | launcher that loads mods without the native launcher's DLL blocks; optional, but makes crash logs readable |
| [6367](https://www.nexusmods.com/mountandblade2bannerlord/mods/6367) | Better Core | archive 25.12.06.1; installed v25.12.06.1 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | parties; battles | **IN** | 1 |  |
| [404](https://www.nexusmods.com/mountandblade2bannerlord/mods/404) | Better Exception Window | archive v10.0.1; installed v8.0.0 | installed copy: all refs resolve | - | - | **IN** | 1 | shows the failing mod on a crash: the first tool for the launch-and-fix step |
| [2018](https://www.nexusmods.com/mountandblade2bannerlord/mods/2018) | ButterLib | archive 2.12.0; installed v2.10.4 | installed copy: breaks: 13 missing refs, some at start-up | - | settlements; parties | **IN** | 1 | needed by MCM and most UI mods. Installed 2.10.4 has 13 missing refs on 1.5.7: install the archive build; installed copy (v2.10.4) has 13 missing refs; install the newer archive (2.12.0) and re-check |
| [612](https://www.nexusmods.com/mountandblade2bannerlord/mods/612) | Mod Configuration Menu (MCM) | archive 5.13.1; installed v5.11.4 | installed copy: 10 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.UIExtenderEx | - | **IN** | 1 | settings for nearly every mod. Installed 5.11.4 has 10 missing refs on 1.5.7: install the archive build; installed copy (v5.11.4) has 10 missing refs; install the newer archive (5.13.1) and re-check |
| [2102](https://www.nexusmods.com/mountandblade2bannerlord/mods/2102) | UIExtenderEx | archive 3.0.3; installed v2.13.2 | installed copy: data only (no code) | - | - | **IN** | 1 | library for UI mods |
| [9638](https://www.nexusmods.com/mountandblade2bannerlord/mods/9638) | Universal Patch | archive 2.7.4; installed v1.3.13.7 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 1 |  |
| [11132](https://www.nexusmods.com/mountandblade2bannerlord/mods/11132) | Crash Doctor | archive v2.3.0.1 | not checked (DLLs on D:, offline) | - | data shaders | **skip** | - | a crash-advice tool with its own shader-cache advice; we have our own crash trail |
| [397](https://www.nexusmods.com/mountandblade2bannerlord/mods/397) | Unblock DLLs - Mod Fixer | archive 1.56 | data only (no code): nothing to break | - | - | **skip** | - | BLSE already unblocks DLLs |

### Diplomacy & kingdoms

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [1750](https://www.nexusmods.com/mountandblade2bannerlord/mods/1750) | Allegiance Overhaul | archive v2.4.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [8957](https://www.nexusmods.com/mountandblade2bannerlord/mods/8957) | Cultural Kingdoms | archive 1.4.0 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [6590](https://www.nexusmods.com/mountandblade2bannerlord/mods/6590) | Destroy Kingdom (Annexation) | archive 1.0.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [832](https://www.nexusmods.com/mountandblade2bannerlord/mods/832) | Diplomacy | archive 1.5.7; installed v1.3.3 | installed copy: 4 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | map; settlements; sieges; parties; dialogue; battles; models: KingdomDecisionPermission | **IN** | 3 | alliances, pacts, messengers on top of native; has a War Sails patch installed. 4 missing refs on 1.5.7 (installed 1.3.3): check the archive build; installed copy (v1.3.3) has 4 missing refs; install the newer archive (1.5.7) and re-check |
| [10764](https://www.nexusmods.com/mountandblade2bannerlord/mods/10764) | Dynasty and Intrigue | archive v.2.0.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [5522](https://www.nexusmods.com/mountandblade2bannerlord/mods/5522) | Hold Court | archive 1.5.2; installed v1.4.1 | installed copy: obfuscated, refs unread | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 3 |  |
| [4109](https://www.nexusmods.com/mountandblade2bannerlord/mods/4109) | Kingdom Destruction | archive V1.7.4 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [9347](https://www.nexusmods.com/mountandblade2bannerlord/mods/9347) | Machination | archive v6.0.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [9794](https://www.nexusmods.com/mountandblade2bannerlord/mods/9794) | Titles | archive 1.0.7; installed v1.0.2 | installed copy: all refs resolve | Bannerlord.UIExtenderEx | settlements; parties; dialogue | **IN** | 3 |  |
| [4970](https://www.nexusmods.com/mountandblade2bannerlord/mods/4970) | Kingdom Politics Expanded | archive 1.2.3.2; installed v1.3.0.0 | installed copy: 1 missing refs (fail when used) | - | settlements; parties | **IN** | 3 | 1 missing call (`PerkHelper.AddPerkBonusForTown`), redirected at load by CalradiaWorldEngine.Compat (§9) |
| [4368](https://www.nexusmods.com/mountandblade2bannerlord/mods/4368) | Kingdom Strategies Command | archive 2.3.1; installed v2.0.1 | installed copy: breaks: 65 missing refs, some at start-up | - | map; terrain; sky/weather/light; scenes; settlements; menus; sieges; parties; dialogue; battles; models: AgentApplyDamage, AgentDecideKilledOrUnconscious, ApplyWeatherEffects, AutoBlock… | **alternative** | - | replaces strike magnitude, agent damage and battle morale (RBM owns them); breaks on 1.5.7 (65 refs at start-up) |
| [968](https://www.nexusmods.com/mountandblade2bannerlord/mods/968) | Separatism | archive 1.3.8; installed v1.3.8 | installed copy: 2 missing refs (fail when used) | Bannerlord.MBOptionScreen | settlements; parties; dialogue; models: SettlementLoyalty | **alternative** | - | older Separatism; Separatism Revived ("V1.5.7") is the same mod updated, same module |
| [14964](https://www.nexusmods.com/mountandblade2bannerlord/mods/14964) | Separatism Revived | archive 1; installed v1.3.8 | installed copy: 2 missing refs (fail when used) | Bannerlord.MBOptionScreen | settlements; parties; dialogue; models: SettlementLoyalty | **alternative** | - | Bellum Civile (core) owns rebellions: bool prefix on DiplomaticBartersBehavior.ConsiderClanLeaveKingdom as Bellum, and replaces the loyalty model Bellum replaces |

### Economy

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [4535](https://www.nexusmods.com/mountandblade2bannerlord/mods/4535) | Agriculture Estate Updated | archive 1.3.4.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [2645](https://www.nexusmods.com/mountandblade2bannerlord/mods/2645) | Alert on High Selling Price | archive 1.0.1; installed v1.0.0 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements; parties | **IN** | 3 |  |
| [4412](https://www.nexusmods.com/mountandblade2bannerlord/mods/4412) | BannerLord Banks | archive 1.5.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [135](https://www.nexusmods.com/mountandblade2bannerlord/mods/135) | Bannerlord AutoTrader | archive 1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [10796](https://www.nexusmods.com/mountandblade2bannerlord/mods/10796) | Bannerlord Living Economy | archive 1.5.0; installed v1.4.5 | installed copy: 1 missing refs (fail when used) | - | settlements; menus; parties; dialogue; models: MobilePartyFoodConsumption, PartySizeLimit, PartySpeed, PartyWage… | **IN** | 3 | living economy: regional prices, class consumption. 1 missing ref (feature path). Replaces 6 models; never with Economy Overhaul or Harvest And Production; installed copy (v1.4.5) has 1 missing refs; install the newer archive (1.5.0) and re-check |
| [11628](https://www.nexusmods.com/mountandblade2bannerlord/mods/11628) | Guilds of Calradia | archive 1.0.279 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [8698](https://www.nexusmods.com/mountandblade2bannerlord/mods/8698) | Improved Economy For AI Lords | archive 1.5.7.0; installed v1.5.11 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements; parties | **IN** | 3 | AI lords' finances; loads clean; small |
| [419](https://www.nexusmods.com/mountandblade2bannerlord/mods/419) | Simple Bank | archive 1.5.7 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [3384](https://www.nexusmods.com/mountandblade2bannerlord/mods/3384) | True Army Costs | archive 2.0.6 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [11937](https://www.nexusmods.com/mountandblade2bannerlord/mods/11937) | True Caravan Masters | archive 1.0.8.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [200](https://www.nexusmods.com/mountandblade2bannerlord/mods/200) | Workshop Giveaway | archive 1830.2.0.0 | not read (D: offline) | - | - | **IN (not read)** | 3 | archive not read (D: offline); in by the default rule |
| [4256](https://www.nexusmods.com/mountandblade2bannerlord/mods/4256) | Workshops Advanced | archive v1.0.1 | installed 1.0.1: start-up breaker | - | - | **needs-port (held)** | - | start-up: a workshop event on `CampaignEvents` whose signature changed in 1.5.7. Held out of the batches (§6) |
| [9558](https://www.nexusmods.com/mountandblade2bannerlord/mods/9558) | Bannerlord Economy Overhaul | archive 1.1.63; installed v1.1.6 | installed copy: breaks: 107 missing refs, some at start-up | - | map; terrain; sky/weather/light; scenes; settlements; menus; sieges; parties; dialogue; battles; models: AgentApplyDamage, ArmyManagementCalculation, BanditDensity, BattleInitialization… | **alternative** | - | replaces 20+ models that Living Economy, RBM and Bellum own (food, wage, size, prosperity, strike magnitude, loyalty); breaks on 1.5.7 (107 refs) |
| [9671](https://www.nexusmods.com/mountandblade2bannerlord/mods/9671) | Harvest And Production | archive 1.7.3; installed v1.6.1 | installed copy: 4 missing refs (fail when used) | Bannerlord.UIExtenderEx | data settlements; map; terrain; sky/weather/light; settlements; menus; sieges; parties; dialogue; models: Building, SettlementEconomy, SettlementFood, SettlementLoyalty… | **alternative** | - | replaces 4 of Living Economy's models (food consumption, prosperity, village production, settlement economy): the economy pick wins, H&P's rules would vanish |
| [3544](https://www.nexusmods.com/mountandblade2bannerlord/mods/3544) | True Town Gold | archive 2.0.2; installed v2.0.2 | installed copy: all refs resolve | TrueController | settlements; models: SettlementEconomy | **alternative** | - | replaces the settlement economy model Living Economy owns |
| [200](https://www.nexusmods.com/mountandblade2bannerlord/mods/200) | Workshop Giveaway (extra copy) | archive 1830.2.0.0 | not read (D: offline) | - | - | **alternative** | - | byte-identical second copy of the same file |

### Family & children

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [6593](https://www.nexusmods.com/mountandblade2bannerlord/mods/6593) | Arrange Marriage Rework | archive 2.0.1; installed v1.3.10 | installed copy: 1 missing refs (fail when used) | - | settlements; menus; parties; models: Marriage | **IN** | 3 | installed copy (v1.3.10) has 1 missing refs; install the newer archive (2.0.1) and re-check |
| [6735](https://www.nexusmods.com/mountandblade2bannerlord/mods/6735) | BE - Children Expanded | archive v1.5.7.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 | children and education (archive v1.5.7.1); installed 1.3.13 is older |
| [3202](https://www.nexusmods.com/mountandblade2bannerlord/mods/3202) | Better Marriage | archive 25.12.06.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [8200](https://www.nexusmods.com/mountandblade2bannerlord/mods/8200) | Children Grow Faster Redux | archive 1.5.7.0; installed v1.3.5 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | - | **IN** | 3 |  |
| [10502](https://www.nexusmods.com/mountandblade2bannerlord/mods/10502) | Custom Family | archive 1.5.2 | installed 1.5.2: start-up breaker | - | - | **IN** | - | false breaker: its loader picks the clean v1.5 build; the flagged ref is in an older copy (§6) |
| [2813](https://www.nexusmods.com/mountandblade2bannerlord/mods/2813) | Family Control (Pregnancy) | archive 1.7.8; installed v1.1.3 | installed copy: breaks: 2 missing refs, some at start-up | - | scenes; settlements; parties; dialogue; battles; models: Pregnancy | **IN** | 3 | installed copy (v1.1.3) has 2 missing refs; install the newer archive (1.7.8) and re-check |
| [13927](https://www.nexusmods.com/mountandblade2bannerlord/mods/13927) | Family Tree Reforged | archive 1.3.3.10; installed v1.4.7.0 | installed copy: all refs resolve | Bannerlord.UIExtenderEx | - | **IN** | 3 | family tree screen; loads clean |
| [8160](https://www.nexusmods.com/mountandblade2bannerlord/mods/8160) | Healthy Relationships | archive 1.2.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [10910](https://www.nexusmods.com/mountandblade2bannerlord/mods/10910) | Illegitimate Children AI Aware | archive V3.1.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [9032](https://www.nexusmods.com/mountandblade2bannerlord/mods/9032) | Romance | archive 1.0.2; installed v1.0.1 | installed copy: all refs resolve | - | - | **IN** | 3 |  |
| [8358](https://www.nexusmods.com/mountandblade2bannerlord/mods/8358) | They Married (Your Companions) | archive v1.1.6 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [13305](https://www.nexusmods.com/mountandblade2bannerlord/mods/13305) | TrueBloodlines | archive 1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [1578](https://www.nexusmods.com/mountandblade2bannerlord/mods/1578) | Women in Calradia | archive V10.7.7.2 | not read (D: offline) | - | - | **IN (not read)** | 3 | archive not read (D: offline); in by the default rule |
| [3971](https://www.nexusmods.com/mountandblade2bannerlord/mods/3971) | Family Tree | archive 1.2.2 | not checked (DLLs on D:, offline) | - | - | **alternative** | - | older Family Tree; Family Tree Reforged (13927) is the same mod updated |

### Feudal overhaul

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [3826](https://www.nexusmods.com/mountandblade2bannerlord/mods/3826) | Banner Kings | archive 1.4.0.2 | not checked (DLLs on D:, offline) | - | - | **skip** | - | old Banner Kings 1.4: superseded by Redux |
| - | Banner Kings Redux | archive 1.9.37.1; installed v1.9.10.24 | installed copy: breaks: 17 missing refs, some at start-up | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | map; terrain; sky/weather/light; scenes; settlements; menus; sieges; parties; dialogue; battles; models: ArmyManagementCalculation, BuildingConstruction, CharacterDevelopment, ClanFinance… | **skip** | - | replaces ~20 campaign models and hits 4 of our patch targets (party speed, tracks, spotting, morale); installed 1.9.10.24 has 17 missing refs incl. start-up. Never with Bellum Civile |

### Holsters/gear visuals

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [5935](https://www.nexusmods.com/mountandblade2bannerlord/mods/5935) | Realistic Practical Holsters | archive 1.4.0; installed v1.3.1.2 | installed copy: data only (no code) | - | - | **IN** | 1 |  |

### Horses

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [3205](https://www.nexusmods.com/mountandblade2bannerlord/mods/3205) | Better Horses | archive 25.12.07.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [6230](https://www.nexusmods.com/mountandblade2bannerlord/mods/6230) | Horses | archive 1.0.7; installed v1.0.7 | installed copy: all refs resolve | - | data sky/weather; data scenes | **IN** | 2 |  |

### Map / world presentation

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [1390](https://www.nexusmods.com/mountandblade2bannerlord/mods/1390) | Accompany (Follow) Party | archive v2.0.0 | not checked (DLLs on D:, offline) | - | - | **alternative** | - | map only: acts only while the map screen is on top (R-163 B2, MOD_MAP_UI.md) |
| [10354](https://www.nexusmods.com/mountandblade2bannerlord/mods/10354) | Cutscenes Extended | archive 1.3 | not checked (DLLs on D:, offline) | - | data sky/weather; data scenes | **IN** | 4 | cutscenes in their own scenes, not the world |
| [7249](https://www.nexusmods.com/mountandblade2bannerlord/mods/7249) | Restart (Plus) | archive 1.1.1 | installed: patches apply | - | heroes | **alternative** | - | `bool` prefix on `HeroCreator.DeliverOffSpring` against the AII add-on Illegitimate Children, which stays (§9) |
| [4134](https://www.nexusmods.com/mountandblade2bannerlord/mods/4134) | Scatter Around Expanded | archive 3.0.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 | unknown purpose from its files; unread |
| [7550](https://www.nexusmods.com/mountandblade2bannerlord/mods/7550) | Artems Hunts | archive 1.1.7; installed v1.2.0 | installed copy: 2 missing refs (fail when used) | - | data terrain; data sky/weather; data shaders; data scenes; map; terrain; scenes; settlements; menus; parties; dialogue; battles; models: EncounterGameMenu | **skip** | - | hunting in its own scenes; our Wildlife hunts in the world |
| [2849](https://www.nexusmods.com/mountandblade2bannerlord/mods/2849) | Better Time | archive 1.1.3; installed v1.1.1 | installed copy: all refs resolve | Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | map; menus | **skip** | - | campaign-map time speed; our RealTimePacing owns time |
| [9048](https://www.nexusmods.com/mountandblade2bannerlord/mods/9048) | Courier (Messenger) | archive 1.2.3; installed v1.1.5 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | map; settlements; parties; dialogue; battles | **skip** | - | couriers; our Knowledge couriers do this in the world |
| [9445](https://www.nexusmods.com/mountandblade2bannerlord/mods/9445) | Faster Ships on the Campaign Map | archive 1.1 | data only (no code): nothing to break | - | - | **skip** | - | ship speed on the campaign map; our sea travel is in the world |
| [365](https://www.nexusmods.com/mountandblade2bannerlord/mods/365) | I'm Tired - Resting and Camping | archive 4.10.0 | not checked (DLLs on D:, offline) | - | - | **skip** | - | camping from the map menu; our PlayerCamp does camp in the world |
| [4633](https://www.nexusmods.com/mountandblade2bannerlord/mods/4633) | Immersive Battlefields | archive V3.7.0; installed v3.6.2 | installed copy: 1 missing refs (fail when used) | - | parties; battles | **skip** | - | picks battle scenes; our battles are fought where they happen |
| [10699](https://www.nexusmods.com/mountandblade2bannerlord/mods/10699) | Kingdom Borders | archive 1.5.7.0; installed v1.2.1 | installed copy: 3 missing refs (fail when used) | Bannerlord.MBOptionScreen | map; terrain; scenes; settlements | **skip** | - | draws borders on the campaign map |
| [6717](https://www.nexusmods.com/mountandblade2bannerlord/mods/6717) | Less menus - More immersion | archive 1.7.3 | not checked (DLLs on D:, offline) | - | - | **skip** | - | replaces native menus with its own: our world does menus physically or by dialogue |
| [2717](https://www.nexusmods.com/mountandblade2bannerlord/mods/2717) | Settlement Icons - Redesign | archive 1.1.5; installed v1.1.3 | installed copy: all refs resolve | - | map; scenes; settlements; parties | **skip** | - | campaign-map settlement icons |
| [6918](https://www.nexusmods.com/mountandblade2bannerlord/mods/6918) | Settlement Map | archive 1.0.3 | not checked (DLLs on D:, offline) | - | - | **skip** | - | a settlement map screen: the campaign map isn't shown in our world |
| [5233](https://www.nexusmods.com/mountandblade2bannerlord/mods/5233) | TMRT - True Menu Refinement Tool | archive 4.5.1 | data only (no code): nothing to break | - | - | **skip** | - | menu layout tool; menus are replaced by the world |
| [1203](https://www.nexusmods.com/mountandblade2bannerlord/mods/1203) | Telepathy | archive 1.3.8; installed v1.3.8 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | map; settlements; parties; dialogue | **skip** | - | talk to anyone from the map: breaks "go there to talk" |
| [4277](https://www.nexusmods.com/mountandblade2bannerlord/mods/4277) | Warlords Battlefield | archive 1.5.0 | not read (D: offline) | - | - | **skip** | - | battle scenes; as Immersive Battlefields |
| [6561](https://www.nexusmods.com/mountandblade2bannerlord/mods/6561) | Weather Indicator | archive 2.0.0 | not read (D: offline) | - | - | **skip** | - | campaign-map weather icon; our weather is in the world |

### Misc gameplay

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [12768](https://www.nexusmods.com/mountandblade2bannerlord/mods/12768) | Bannerlord Plus | archive 0.0.8.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [12035](https://www.nexusmods.com/mountandblade2bannerlord/mods/12035) | Magnum Opus | archive 1.8.8 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 | kingdom management UI; overlaps Diplomacy |

### Music

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [9463](https://www.nexusmods.com/mountandblade2bannerlord/mods/9463) | Epic MusicLord | archive 1.0.5 | data only (no code): nothing to break | - | - | **IN** | 1 | music: keep one music mod; our WorldMusicDirector picks tracks by place |
| [9969](https://www.nexusmods.com/mountandblade2bannerlord/mods/9969) | IWantMoreMusic + Medieval Music Pack | archive 1.1.4 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [8287](https://www.nexusmods.com/mountandblade2bannerlord/mods/8287) | Medieval Music addon | archive 3 | data only (no code): nothing to break | - | data sky/weather | **skip** | - | its music files are ripped from another game (folder "kcd"): personal use at most, never in anything we ship |

### Naval (War Sails)

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [9281](https://www.nexusmods.com/mountandblade2bannerlord/mods/9281) | Capture Enemy Ships on Victory | archive 1.1.8 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [14670](https://www.nexusmods.com/mountandblade2bannerlord/mods/14670) | Flibusterie | archive v1.5.7.4 | installed: needs Fourberie v1.5.7.2 | - | data terrain; data sky/weather; data scenes | **needs-port (held)** | - | module `FourberieNaval`; it depends on Fourberie v1.5.7.2 and the installed Fourberie is 1.4.5.1. Comes back with that download (§6) |
| [9632](https://www.nexusmods.com/mountandblade2bannerlord/mods/9632) | Naval DLC Balance Fix | archive 1.0.0; installed v1.0.0 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, NavalDLC | parties | **IN** | 3 | War Sails balance fixes; loads clean, no world data |
| [9382](https://www.nexusmods.com/mountandblade2bannerlord/mods/9382) | Overfleet | archive 1.0.0; installed v1.0.0 | installed copy: all refs resolve | NavalDLC | - | **IN** | 3 |  |
| [9303](https://www.nexusmods.com/mountandblade2bannerlord/mods/9303) | Ship Cargo | archive 1.1.0; installed v1.0.8 | installed copy: obfuscated, refs unread | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 3 |  |
| [9570](https://www.nexusmods.com/mountandblade2bannerlord/mods/9570) | Shipmaster Skill Reworked | archive 1.3.5; installed v1.2.0 | installed copy: all refs resolve | Bannerlord.MBOptionScreen, NavalDLC | parties; battles | **IN** | 3 |  |
| [9657](https://www.nexusmods.com/mountandblade2bannerlord/mods/9657) | Simple Naval Improvements | archive 2.0; installed v1.3.6 | installed copy: all refs resolve | - | parties | **IN** | 3 |  |
| [9502](https://www.nexusmods.com/mountandblade2bannerlord/mods/9502) | Unlock Ship Upgrade | archive 1.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [9715](https://www.nexusmods.com/mountandblade2bannerlord/mods/9715) | Nightmare Sails - Ultimate Edition | archive 4 | not checked (DLLs on D:, offline) | - | data map; data terrain; data sky/weather; data scenes; data settlements | **skip** | - | replaces the campaign map (Main_map scene, heightmap, flora) and settlements: direct conflict |
| [9395](https://www.nexusmods.com/mountandblade2bannerlord/mods/9395) | Ship Ferries | archive 1.2.1; installed v1.0.12 | installed copy: obfuscated, refs unread | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx, NavalDLC | - | **skip** | - | ferries: our world runs ferries physically (Naval/Ferry) |

### Party & army AI

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [10372](https://www.nexusmods.com/mountandblade2bannerlord/mods/10372) | Dynamic Party Size | archive 1.8.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [10423](https://www.nexusmods.com/mountandblade2bannerlord/mods/10423) | Living Armies | archive 1.4.0; installed v1.1.0 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | parties | **IN** | 3 |  |
| [9339](https://www.nexusmods.com/mountandblade2bannerlord/mods/9339) | Living Wanderers - AI Overhaul | archive 2.1.15; installed v2.1.15 (12-05) | installed 2.1.15: TypeLoad | - | settlements; parties; dialogue; models: CompanionHiringPriceCalculation | **IN** | - | 5 missing 1.5.7 abstract members (`SimulateHit`, `GetShipCombatScore`, `GetShipCombatImportance`, `GetSkeletalCrewCount`, `GetRaidLootMultiplier`), added at load by CalradiaWorldEngine.Compat (§9) |
| [389](https://www.nexusmods.com/mountandblade2bannerlord/mods/389) | More Raiding | archive 2.0.7; installed v2.0.5 | installed copy: all refs resolve | - | - | **IN** | 3 | more raiding; raids start in place in our world: test |
| [9679](https://www.nexusmods.com/mountandblade2bannerlord/mods/9679) | My Little Warband Reforged | archive 4.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [13516](https://www.nexusmods.com/mountandblade2bannerlord/mods/13516) | Party AI Controls Reforged | archive 1.6.2.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [7501](https://www.nexusmods.com/mountandblade2bannerlord/mods/7501) | Party Size Reunited | archive 2.4.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [2266](https://www.nexusmods.com/mountandblade2bannerlord/mods/2266) | Supply Lines | archive 1.11.1; installed v1.10.8 | installed copy: obfuscated, refs unread | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 3 | supply lines; obfuscated, unread |
| [3846](https://www.nexusmods.com/mountandblade2bannerlord/mods/3846) | True Armies of Calradia | archive 0.7.6 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [6218](https://www.nexusmods.com/mountandblade2bannerlord/mods/6218) | Party AI Controls | archive 1.2.12.10 | not checked (DLLs on D:, offline) | - | - | **alternative** | - | older Party AI Controls; Party AI Controls Reforged (13516) is the same mod updated |

### Player career

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [11586](https://www.nexusmods.com/mountandblade2bannerlord/mods/11586) | Free Company - Mercenary Overhaul | archive 1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [9763](https://www.nexusmods.com/mountandblade2bannerlord/mods/9763) | Happy's Improved Mercenaries | archive 2.1.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [12032](https://www.nexusmods.com/mountandblade2bannerlord/mods/12032) | Immersive Recruit Commoners | archive 2.2.1 | not checked (DLLs on D:, offline) | - | data settlements | **IN** | 3 |  |
| [8944](https://www.nexusmods.com/mountandblade2bannerlord/mods/8944) | Improved Hire Mercenaries | archive 9.4 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [9489](https://www.nexusmods.com/mountandblade2bannerlord/mods/9489) | Mercenary Warfare (Warsails) | archive 2.0.1; installed v1.0.0 | installed copy: data only (no code) | MercWar, UnlimitedMC | - | **IN** | 1 |  |
| [8261](https://www.nexusmods.com/mountandblade2bannerlord/mods/8261) | Promoted | archive v1.1.7 | installed 1.1.7: start-up breaker | - | - | **IN** | - | `HeroDeveloper.InitializeHeroDeveloper()` (removed in 1.5.7), redirected at load by CalradiaWorldEngine.Compat (§9) |
| [12076](https://www.nexusmods.com/mountandblade2bannerlord/mods/12076) | Re-Distinguished Service | archive 2.3.1; installed v2.2.0 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | parties; dialogue; battles | **IN** | 3 |  |
| [7595](https://www.nexusmods.com/mountandblade2bannerlord/mods/7595) | Realistic Military - Coin and Contract | archive v4.3.5; installed v3.4.0 | installed copy: all refs resolve | AdonnaysTroopChanger, Bannerlord.MBOptionScreen | settlements; menus; parties; dialogue | **IN** | 4 |  |
| [8847](https://www.nexusmods.com/mountandblade2bannerlord/mods/8847) | Retinues | archive 1.4.14.35; installed v1.3.14.22 | installed copy: 1 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | settlements; menus; parties; dialogue; battles | **IN** | 3 | retinue troops; patches Mission.SpawnAgent and morale, as we do; installed copy (v1.3.14.22) has 1 missing refs; install the newer archive (1.4.14.35) and re-check |
| [3242](https://www.nexusmods.com/mountandblade2bannerlord/mods/3242) | Serve as Soldier | 1.5.7.6 (installed 12-06) | `ServeAsSoldier.v1.5.7.dll` (picked by its loader) resolves all 9,496 refs; the 1.4.7/1.4.8 DLLs beside it have 4 missing but are not loaded on 1.5.7 | Bannerlord.Harmony | parties; menus; battles; dialogue | **IN** | 3 | **replaces our Enlist (R-112): set `enlist=0` and `enlist_discharge=0` while SaS is on.** See the note below this table |
| [8095](https://www.nexusmods.com/mountandblade2bannerlord/mods/8095) | Distinguished Service - Redux | archive 1.7.3 | not checked (DLLs on D:, offline) | - | data settlements | **alternative** | - | Distinguished Service: Re-Distinguished Service (12076) is the same mod updated |
| [9489](https://www.nexusmods.com/mountandblade2bannerlord/mods/9489) | Mercenary Warfare (Warsails) | archive 2.0.1; installed v1.0.0 | installed copy: data only (no code) | MercWar, UnlimitedMC | - | **alternative** | - | byte-identical second copy of the same file |

**Serve as Soldier vs our Enlist (R-112), scanned 12-06 (metadata only).**
- **How it attaches:** the same way we do. It sets `MobileParty.Army` and calls `Army.AddPartyToMergedParties` (and
  `AttachedTo`), so the main party joins the lord's army natively. It does not remove or destroy the main party. It does hide
  it on the map with a `bool` prefix on `MobileParty.IsVisible`, and it changes the enlisted party's morale, seeing range,
  food and role skills (prefixes and postfixes on `MobileParty`). Our ArmyMembership works from the same native state: while
  the party is attached, the campaign moves it and the world stops writing the player's position into it. ArmyColumn walks
  the player in the column. Both keep working under SaS.
- **Shared Harmony targets (7):**
  - `GameMenu.ActivateGameMenu` and `SwitchToMenu`: ours are the siege menu guards and `SwitchWithNoMenuPrefix`.
  - `MenuContext.OpenTroopSelection`: both have a `bool` prefix. Ours is the siege troop selection.
  - `PlayerEncounter.DoLootMembersAndPrisonersOfParty`: both have a `bool` prefix. Ours is BattleSummary.
  - `PlayerEncounter.DoCaptureHeroes`: ours is a siege guard.
  - `MapEventParty.CommitGoldChanges`: ours is LootField.
  - `PlayerTownVisitCampaignBehavior.game_menu_set_sail_leave_on_condition`: ours is NavalGateOff.
  - It shares none of the Enlist adapter's own hooks. The two `bool`-prefix pairs are in looting and the siege troop
    screen, so check those in batch 3.
- **Campaign-map menus:** yes, heavily. It adds its own game menus and wait menus, opens and switches them, and patches
  `PlayerEncounter.DoMeetingInternal`/`DoEnd`, the encounter menus, `town_outside` init, the army overlay on `MapScreen`
  and `PlayerArmyWaitBehavior.OnArmyDispersed`. In our world those menus open over the world through OpenWorldMenus. Two
  things to check in batch 3:
  - Does its wait menu sit over the player while he marches in the column? ArmyMembership hides only native's `army_wait`.
  - Its `bool` prefixes on the encounter `DoMeetingInternal`/`DoEnd` must not stall the Enlist-free battle start: our
    world starts the player's encounter itself when the lord fights.
- **Verdict: SaS replaces our Enlist.** It does the same native attach with far more service (ranks, pay, kit, tiers, leave),
  and since 12-05 game systems come from other mods while our mod is the world. Running both would give two enlistment
  records and two discharges on one army membership. Turn `enlist=0` and `enlist_discharge=0` when SaS is on. Better: have
  the DLL do it itself, as `CustomSpawnsCompat` does (find the `ServeAsSoldier` module and stand Enlist down). That is a
  follow-up with its own switch. Keep ArmyMembership and ArmyColumn on: they are the world side of being in any army.

### Prisoners & executions

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [3917](https://www.nexusmods.com/mountandblade2bannerlord/mods/3917) | AI Executioner | archive 1.7.8; installed v2.0.0 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | settlements; parties | **IN** | 4 |  |
| [568](https://www.nexusmods.com/mountandblade2bannerlord/mods/568) | Horses Die | archive 1.10.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9331](https://www.nexusmods.com/mountandblade2bannerlord/mods/9331) | Imprison Everyone | archive v1.1.4; installed v1.0.0 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements; parties | **IN** | 4 |  |
| [10709](https://www.nexusmods.com/mountandblade2bannerlord/mods/10709) | Just Give Up Man (Surrender) | archive v2.5.2.53 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9396](https://www.nexusmods.com/mountandblade2bannerlord/mods/9396) | More Prisoner Interactions - Reloaded | archive 1.1.9 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [3260](https://www.nexusmods.com/mountandblade2bannerlord/mods/3260) | Perfect Executioner | archive 1.5.7; installed v1.4.5.115025 | installed copy: breaks: 1 missing refs, some at start-up | - | settlements; parties; battles | **IN** | 4 | installed copy (v1.4.5.115025) has 1 missing refs; install the newer archive (1.5.7) and re-check |
| [1210](https://www.nexusmods.com/mountandblade2bannerlord/mods/1210) | Player Execution | archive 1.10.0; installed v1.9.2 | installed copy: obfuscated, refs unread | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 4 |  |
| [2413](https://www.nexusmods.com/mountandblade2bannerlord/mods/2413) | Realistic Prisoner | archive 1.9.3; installed v1.9.3 | installed copy: obfuscated, refs unread | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 4 |  |
| [2797](https://www.nexusmods.com/mountandblade2bannerlord/mods/2797) | Surrender Tweaks | archive 1.8.0; installed v1.8.0 | installed copy: all refs resolve | Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | map; settlements; sieges; parties; dialogue | **IN** | 4 |  |
| [3192](https://www.nexusmods.com/mountandblade2bannerlord/mods/3192) | Better Prisoners | archive 25.12.07.1; installed v25.12.07.1 | installed copy: all refs resolve | Bannerlord.MBOptionScreen, BetterCore | settlements; parties | **alternative** | - | bool prefixes on PrisonerReleaseCampaignBehavior.DailyHeroTick (Bellum Civile) and RansomOfferCampaignBehavior.ConsiderRansomPrisoner |
| [5015](https://www.nexusmods.com/mountandblade2bannerlord/mods/5015) | Death for All | archive 7; installed v5.2.0 | installed copy: 1 missing refs (fail when used) | - | parties | **alternative** | - | bool prefix on DefaultPartyHealingModel.GetSurvivalChance, as RBM |

### QoL & UI

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [4587](https://www.nexusmods.com/mountandblade2bannerlord/mods/4587) | Achievement Un(bloc)ker | archive 1.1.1; installed v1.1.1 | installed copy: obfuscated, refs unread | - | - | **IN** | 4 |  |
| [3128](https://www.nexusmods.com/mountandblade2bannerlord/mods/3128) | Better Save and Load | archive 1.0.4; installed v1.0.3 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | map; parties; battles | **IN** | 4 |  |
| [7643](https://www.nexusmods.com/mountandblade2bannerlord/mods/7643) | BetterPartyTooltip | archive 1.4.6; installed v1.4.4.5 | installed copy: 1 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | menus; parties | **alternative** | - | map only: the map bar's party tooltips (R-163 B2, MOD_MAP_UI.md) |
| [4713](https://www.nexusmods.com/mountandblade2bannerlord/mods/4713) | Butter Equipped | archive 3.2.0; installed v3.1.1 | installed copy: 1 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | parties | **IN** | 4 | installed copy (v3.1.1) has 1 missing refs; install the newer archive (3.2.0) and re-check |
| [3700](https://www.nexusmods.com/mountandblade2bannerlord/mods/3700) | Character Reload | archive b1.5.7.0; installed e1.4.5.0 | installed copy: 2 missing refs (fail when used) | - | map; settlements; menus; parties | **IN** | 4 | character reload; installed copy (e1.4.5.0) has 2 missing refs; install the newer archive (b1.5.7.0) and re-check |
| [13792](https://www.nexusmods.com/mountandblade2bannerlord/mods/13792) | Encyclopedia Extender Reforged | archive 1.2.2.0; installed v1.1.5.25 | installed copy: 8 missing refs (fail when used) | Bannerlord.UIExtenderEx | settlements; parties | **IN** | 4 | installed copy (v1.1.5.25) has 8 missing refs; install the newer archive (1.2.2.0) and re-check |
| [9968](https://www.nexusmods.com/mountandblade2bannerlord/mods/9968) | Equipment UI Helper | archive 1.0.1; installed v1.0.0 | installed copy: 1 missing refs (fail when used) | - | battles | **IN** | 4 | installed copy (v1.0.0) has 1 missing refs; install the newer archive (1.0.1) and re-check |
| [4607](https://www.nexusmods.com/mountandblade2bannerlord/mods/4607) | Fast Dialogue (UPDATED) | archive 4.2.0; installed 12-05 | not checked (DLLs on D:, offline) | - | encounter menu | **alternative** | - | its postfix on `DefaultEncounterGameMenuModel.GetEncounterMenu` swaps the "encounter" menu for its own "fast_combat_menu". About 16 of our hooks key on "encounter" (BattleSummary.HidesMenu, RaidPresence, HideoutOrders, OpenWorldCampaignContext, SettlementPresence, and the result steps of BattleChoices, NavalFight, SiegeAftermath and Parley), and it puts a menu over the world at each hostile meeting (relay 12-06, option A) |
| [9683](https://www.nexusmods.com/mountandblade2bannerlord/mods/9683) | Find Hero | archive 0.1.8 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9448](https://www.nexusmods.com/mountandblade2bannerlord/mods/9448) | GameMaster (BLGM) | archive 1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [1007](https://www.nexusmods.com/mountandblade2bannerlord/mods/1007) | Hotkeys | archive 2.6.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [2175](https://www.nexusmods.com/mountandblade2bannerlord/mods/2175) | I Dont Care - Campaign Log Filter | archive 2.10.0; installed v2.9.0 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements | **IN** | 4 |  |
| [9725](https://www.nexusmods.com/mountandblade2bannerlord/mods/9725) | InventoryFilter | archive 1.2.4; installed v1.2.4 | installed copy: all refs resolve | Bannerlord.UIExtenderEx | - | **IN** | 4 |  |
| [2752](https://www.nexusmods.com/mountandblade2bannerlord/mods/2752) | Leave on Click | archive 1.1.0; installed v1.1.0 | installed copy: all refs resolve | - | map; settlements; menus; parties | **alternative** | - | map only: leaves a settlement on a map click (R-163 B2, MOD_MAP_UI.md) |
| [6204](https://www.nexusmods.com/mountandblade2bannerlord/mods/6204) | NPC Fixes Collection | archive 5.5.7 | not checked (DLLs on D:, offline) | - | data shaders | **IN** | 4 |  |
| [2550](https://www.nexusmods.com/mountandblade2bannerlord/mods/2550) | Notifications for Level Up | archive 1.0.3; installed v1.0.1 | installed copy: all refs resolve | - | map; parties | **alternative** | - | map only: a map-bar MapView tick that never runs in our world (R-163 B2, MOD_MAP_UI.md) |
| [11792](https://www.nexusmods.com/mountandblade2bannerlord/mods/11792) | Performance Optimizer | archive v1.4.5 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9567](https://www.nexusmods.com/mountandblade2bannerlord/mods/9567) | Performance Tweaks | archive 1.1.0; installed v1.0.0 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 4 |  |
| [8396](https://www.nexusmods.com/mountandblade2bannerlord/mods/8396) | Send Companion To Another Clan | archive v1.1.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [2937](https://www.nexusmods.com/mountandblade2bannerlord/mods/2937) | Show Companion Requirements for Issues | archive 1.0.3; installed v1.0.0 | installed copy: all refs resolve | - | parties | **IN** | 4 |  |
| [5249](https://www.nexusmods.com/mountandblade2bannerlord/mods/5249) | Small Talk | archive 4.1.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 5 | ambient talk; our AmbientTalk + AII cover it |
| [8389](https://www.nexusmods.com/mountandblade2bannerlord/mods/8389) | Smart Item Culture Assigner | archive 1.1.6; installed v1.1.4 | installed copy: data only (no code) | - | - | **IN** | 1 |  |
| [3596](https://www.nexusmods.com/mountandblade2bannerlord/mods/3596) | Troop Sorting | archive 1.5.7; installed v1.4.5.0 | installed copy: 5 missing refs (fail when used) | - | settlements; parties | **IN** | 4 | installed copy (v1.4.5.0) has 5 missing refs; install the newer archive (1.5.7) and re-check |
| [10639](https://www.nexusmods.com/mountandblade2bannerlord/mods/10639) | Troops Drop All Weapons | archive 1.5.7.2; installed v1.2.1 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | battles | **IN** | 4 |  |
| [4896](https://www.nexusmods.com/mountandblade2bannerlord/mods/4896) | Useful Skips | archive 1.1.1; installed v1.1.1 | installed: scanned | - | start | **alternative** | - | `bool` prefix on `TutorialPhaseCampaignBehavior.FinalizeTutorialPhase` against Cultured Start Reloaded, which stays (§9) |
| [14992](https://www.nexusmods.com/mountandblade2bannerlord/mods/14992) | Xorberax's Legacy Revived | archive 1 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |
| [6446](https://www.nexusmods.com/mountandblade2bannerlord/mods/6446) | Bannerlord Cheats Reload | archive v1.5.7.0; installed v1.3.10.0 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements; sieges; parties; battles | **alternative** | - | cheat tool; bool prefixes on TacticCoordinatedRetreat.GetTacticWeight (RBM) and UpdateMomentumRemaining (Better Attributes) |
| [7259](https://www.nexusmods.com/mountandblade2bannerlord/mods/7259) | Shadow Tweaks | archive 0.14.3; installed v0.14.3 | installed copy: 6 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | map; sky/weather/light; settlements; sieges; parties; battles | **alternative** | - | bool prefixes on DefaultCombatXpModel.GetXpFromHit and DefaultTournamentModel.GetRenownReward, as RBM |
| [3462](https://www.nexusmods.com/mountandblade2bannerlord/mods/3462) | Xorberax's Legacy | archive 1.0.8.8 | not read (D: offline) | - | - | **alternative** | - | older Xorberax's Legacy; the Revived one (14992, "V1.5.7") is the same mod |

### Quests & events

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [8024](https://www.nexusmods.com/mountandblade2bannerlord/mods/8024) | Complete Quests To Gain Skills | archive 1.4.0; installed v1.2.7 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | parties | **IN** | 4 |  |
| [10553](https://www.nexusmods.com/mountandblade2bannerlord/mods/10553) | Meaningful Quests | archive 1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [1410](https://www.nexusmods.com/mountandblade2bannerlord/mods/1410) | Random Events | archive 1.3.6 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [9854](https://www.nexusmods.com/mountandblade2bannerlord/mods/9854) | Weekly Quests | archive 1.5.5 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |
| [12730](https://www.nexusmods.com/mountandblade2bannerlord/mods/12730) | World Events Announcer | archive 1.5.7.0 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |

### Religion

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [14418](https://www.nexusmods.com/mountandblade2bannerlord/mods/14418) | Faiths of Calradia | archive 1.0.61 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |

### Settlement culture

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [5980](https://www.nexusmods.com/mountandblade2bannerlord/mods/5980) | Culture Diversity Mod | archive 2.8.4; installed v2.6.7 | installed copy: all refs resolve | - | - | **IN** | 3 |  |
| [4221](https://www.nexusmods.com/mountandblade2bannerlord/mods/4221) | DynaCulture | archive 1.7.4; installed v1.7.2 | installed copy: 1 missing refs (fail when used) | - | settlements | **IN** | 3 | as Settlement Culture Drift; installed copy (v1.7.2) has 1 missing refs; install the newer archive (1.7.4) and re-check |
| [12516](https://www.nexusmods.com/mountandblade2bannerlord/mods/12516) | Settlement Culture Drift | archive v1.2.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 | culture drift changes a settlement's culture mid-game; our world dresses settlements by culture, so drift would need a look refresh |
| [10762](https://www.nexusmods.com/mountandblade2bannerlord/mods/10762) | Settlements Change Culture | archive 4 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 | as Settlement Culture Drift |

### Settlement life

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [6887](https://www.nexusmods.com/mountandblade2bannerlord/mods/6887) | BE - Settlement Interactions | archive v1.5.7; installed v1.3.13 | installed copy: 1 missing refs (fail when used) | Bannerlord.MBOptionScreen | map; terrain; sky/weather/light; scenes; settlements; menus; parties; dialogue; battles | **IN** | 3 | installed copy (v1.3.13) has 1 missing refs; install the newer archive (v1.5.7) and re-check |
| [3338](https://www.nexusmods.com/mountandblade2bannerlord/mods/3338) | Garrison Do Something | archive 1.6.6; installed v1.6.4 | installed copy: obfuscated, refs unread | Bannerlord.MBOptionScreen | - | **IN** | 3 |  |
| [4526](https://www.nexusmods.com/mountandblade2bannerlord/mods/4526) | Governors Handle Issues (Reloaded) | archive 1.1.0.4 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |
| [688](https://www.nexusmods.com/mountandblade2bannerlord/mods/688) | Improved Garrisons | archive 4.3.1.0; installed v4.2.0.5 | installed copy: 4 missing refs (fail when used) | - | map; settlements; menus; sieges; parties; dialogue; models: ClanFinance, PartySizeLimit, PartySpeedCalculating, SettlementFood | **IN** | 3 | garrisons; replaces food and clan finance models; installed copy (v4.2.0.5) has 4 missing refs; install the newer archive (4.3.1.0) and re-check |
| [2337](https://www.nexusmods.com/mountandblade2bannerlord/mods/2337) | Raise Relation With Town And Village | archive 1.6.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 3 |  |

### Siege AI

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [7294](https://www.nexusmods.com/mountandblade2bannerlord/mods/7294) | Epic Sieges | archive 1.1.6; installed v1.1.4 | installed copy: all refs resolve | - | battles | **IN** | 2 | patches SiegeLadder, as RBM and we do |
| [11650](https://www.nexusmods.com/mountandblade2bannerlord/mods/11650) | Shut the front door | archive 1.2.3 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 | gates closing in a siege: our R-146 (gates close, walls manned) covers this in the world |
| [11728](https://www.nexusmods.com/mountandblade2bannerlord/mods/11728) | Siege AI Fix | archive 1.10.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 | as Smarter Siege AI |
| [8958](https://www.nexusmods.com/mountandblade2bannerlord/mods/8958) | Siege Engines Extended | archive 1.1; installed v1.2.12 | installed copy: data only (no code) | - | - | **IN** | 1 | more siege engines; data + code |
| [4729](https://www.nexusmods.com/mountandblade2bannerlord/mods/4729) | Siege Loadout | archive 3.3.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [12944](https://www.nexusmods.com/mountandblade2bannerlord/mods/12944) | Siege Range Finder | archive 2 | not checked (DLLs on D:, offline) | - | - | **IN** | 2 |  |
| [10587](https://www.nexusmods.com/mountandblade2bannerlord/mods/10587) | Smarter Siege AI Mod | archive 1; installed v1.0.0 | installed copy: all refs resolve | - | battles; models: SandboxBattleMorale | **IN** | 2 | siege mission AI; sieges start in place in our world and use our own siege logic: test inside the world first |

### Smithing

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [4318](https://www.nexusmods.com/mountandblade2bannerlord/mods/4318) | Better Smithing Continued | archive 1.4.5.0; installed v1.3.13.0 | installed copy: 2 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen | parties | **IN** | 4 | installed copy (v1.3.13.0) has 2 missing refs; install the newer archive (1.4.5.0) and re-check |
| [6961](https://www.nexusmods.com/mountandblade2bannerlord/mods/6961) | Crafting Piece Sorter | archive 1.0.4 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [12928](https://www.nexusmods.com/mountandblade2bannerlord/mods/12928) | ForgeMaster - Smithing Expanded | archive 1.8.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [11682](https://www.nexusmods.com/mountandblade2bannerlord/mods/11682) | Master Smith | archive 1.3.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [14782](https://www.nexusmods.com/mountandblade2bannerlord/mods/14782) | Smithing Essentials | archive 4.2.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [7561](https://www.nexusmods.com/mountandblade2bannerlord/mods/7561) | Visible Smithing Stamina | archive 1.5.7.1 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |
| [9364](https://www.nexusmods.com/mountandblade2bannerlord/mods/9364) | Working In The Armoury | archive 1.5.7 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |

### Total conversions

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [7727](https://www.nexusmods.com/mountandblade2bannerlord/mods/7727) | Calradia 1403 | archive 2.2 | not checked (DLLs on D:, offline) | - | data sky/weather; data shaders; data settlements; map; scenes; settlements; menus; sieges; parties; battles; models: StrikeMagnitudeCalculation | **skip** | - | total conversion (own settlements, RBM 3.8.9 copy, shaders): replaces what our world builds |
| [10110](https://www.nexusmods.com/mountandblade2bannerlord/mods/10110) | Campaign++ (Byzantium1071) | archive 1.0.5.0; installed v0.2.7.2 | installed copy: all refs resolve | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | settlements; menus; sieges; parties; models: SettlementMilitia | **skip** | - | gameplay layer of the Byzantium 1071 total conversion |
| [12513](https://www.nexusmods.com/mountandblade2bannerlord/mods/12513) | Empires at War | archive 20 | not checked (DLLs on D:, offline) | - | - | **skip** | - | total conversion |
| [4938](https://www.nexusmods.com/mountandblade2bannerlord/mods/4938) | High Middle Ages - Calradia | archive 1.54 | data only (no code): nothing to break | - | - | **skip** | - | total conversion of cultures/settlements |
| [11769](https://www.nexusmods.com/mountandblade2bannerlord/mods/11769) | Rise of the Rhodoks | archive 6 | not checked (DLLs on D:, offline) | - | data settlements | **skip** | - | ships its own settlements.xml: changes the settlement ledger our world is built from |

### Tournaments & arena

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [11459](https://www.nexusmods.com/mountandblade2bannerlord/mods/11459) | Arena Overhaul Redux | archive 1.5.7.1 | installed: patches apply | - | tournaments; arena | **alternative** | - | `bool` prefixes against RBM on `FightTournamentGame.GetParticipantCharacters`, `GetTournamentPrize` and `TournamentManager.GivePrizeToWinner`, and against Troop Training Expanded and More Arena Events on the practice arena (§9); RBM is the one combat model |
| [3471](https://www.nexusmods.com/mountandblade2bannerlord/mods/3471) | Balanced Tournament Armor | archive 1.2.1; installed v1.1.1 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | settlements; battles; models: Tournament | **IN** | 4 |  |
| [11070](https://www.nexusmods.com/mountandblade2bannerlord/mods/11070) | Better Tournament Rewards | archive 1.5 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9704](https://www.nexusmods.com/mountandblade2bannerlord/mods/9704) | Enhanced Tournaments | archive 1.5.7 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [7021](https://www.nexusmods.com/mountandblade2bannerlord/mods/7021) | Lord Of Duels | archive 0.3.3; installed v0.2.1 | installed copy: all refs resolve | Bannerlord.MBOptionScreen | battles | **IN** | 4 |  |
| [4578](https://www.nexusmods.com/mountandblade2bannerlord/mods/4578) | Molochs Duels Updated | archive 1.2.12.1 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9536](https://www.nexusmods.com/mountandblade2bannerlord/mods/9536) | More Arena Events | archive 2.5.4; installed v1.0.0 | installed copy: 1 missing refs (fail when used) | - | settlements; menus; parties; battles | **IN** | 4 | installed copy (v1.0.0) has 1 missing refs; install the newer archive (2.5.4) and re-check |
| [5541](https://www.nexusmods.com/mountandblade2bannerlord/mods/5541) | Tournament of Champions | archive 1.1.5; installed v1.1.5 | installed copy: obfuscated, refs unread | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | - | **IN** | 4 |  |
| [27](https://www.nexusmods.com/mountandblade2bannerlord/mods/27) | Tournaments XPanded | archive 5.13.15.2 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |

### Troop trees

| ID | Mod | Version | 1.5.7 check | Depends on | Touches | Verdict | Batch | Reason |
|---|---|---|---|---|---|---|---|---|
| [286](https://www.nexusmods.com/mountandblade2bannerlord/mods/286) | Adonnay's Troop Changer (ATC) | archive 1.12.0; installed v1.10.0 | installed copy: all refs resolve | - | settlements; parties; models: Volunteer | **IN** | 4 |  |
| [3041](https://www.nexusmods.com/mountandblade2bannerlord/mods/3041) | Bandit Variety | archive 1.0.7.2 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [5343](https://www.nexusmods.com/mountandblade2bannerlord/mods/5343) | Choose Your Troops | archive 1.1.0 | installed: patches apply | - | battles | **alternative** | - | `bool` prefixes against RBM on the field and siege spawn handlers (`SandBoxBattleMissionSpawnHandler.AfterStart`, `SandBoxSiegeMissionSpawnHandler.AfterStart`), which our in-place battles also depend on (§9) |
| [8391](https://www.nexusmods.com/mountandblade2bannerlord/mods/8391) | Convert Your Troops | archive 3.7.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [9537](https://www.nexusmods.com/mountandblade2bannerlord/mods/9537) | Dynamic Troop Equipment System | archive 1.4.7.5; installed v1.4.7.2 | installed copy: 1 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | map; settlements; menus; parties; dialogue; battles | **IN** | 4 | installed copy (v1.4.7.2) has 1 missing refs; install the newer archive (1.4.7.5) and re-check |
| [10278](https://www.nexusmods.com/mountandblade2bannerlord/mods/10278) | Enhanced Troops Reforged | archive 2.0.3 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [2290](https://www.nexusmods.com/mountandblade2bannerlord/mods/2290) | Recruitable Minor Faction Troops | archive 2.0.0 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [4475](https://www.nexusmods.com/mountandblade2bannerlord/mods/4475) | Special Troops Plus | archive v1.5.7 | data only (no code): nothing to break | - | - | **IN** | 1 |  |
| [9148](https://www.nexusmods.com/mountandblade2bannerlord/mods/9148) | Troop Training Expanded | archive 1.1.7 | not checked (DLLs on D:, offline) | - | - | **IN** | 4 |  |
| [8704](https://www.nexusmods.com/mountandblade2bannerlord/mods/8704) | TroopTree Forge | archive 0.9 | not read (D: offline) | - | - | **IN (not read)** | 4 | archive not read (D: offline); in by the default rule |
| [9245](https://www.nexusmods.com/mountandblade2bannerlord/mods/9245) | Troop Editor | archive 1.4.8; installed v1.3.4 | installed copy: 2 missing refs (fail when used) | Bannerlord.ButterLib, Bannerlord.MBOptionScreen, Bannerlord.UIExtenderEx | settlements; menus; parties; battles; models: AgentApplyDamage, CharacterStats, MobilePartyFoodConsumption, PartyMorale… | **alternative** | - | replaces Living Economy's food, wage and size models; bool prefix on DefaultVolunteerModel.GetBasicVolunteer, as RBM |

---

## 9. The installed set on 1.5.7: final order, rule winners and Harmony (workstream 1, 12-06)

The set the user installed on 12-05 ("Install the newest copies of all mods"), checked without the game: a metadata scan of
every DLL (`tools/modcompat/modscan`), then `harmonycheck --foreign` over every IN module with Harmony code. That one loads
each mod's DLL into a checker process and applies its patches to the installed 1.5.7 game DLLs; the game itself never runs.

**Final load order and launch batches: `tools/mods/`** (README there). It is 310 modules. The batch files are what the runner
takes (`-ExtraModules`), and they replace the "#1-45 ..." ranges in §1, which count the audit order. The final order keeps
§1's order except where a rule needs another: a mod whose model does not call down (§9 rules below) loads before the mods
whose models do. That moved 70 pairs. One rule was given up inside a cycle (Custom Spawns before Bellum Civile).
Our module loads last. Batches 1-5 hold 35, 84, 182, 284 and 292 modules (each holds the ones before it).

**Out of the batches:** the 9 held breakers (§6); the 5 fight losers below; MBFastDialogue (§8 QoL); the old Bellum naval patch.

**Rule winners: `tools/design/MOD_RULES.md`.** In 1.5.7 each campaign rule is a stack of models in load order (the intro of that
file explains the walk).
- **70 rules** have a mod model in the final order.
- **Our rule lines** (weather, fatigue, fog, tracks, own_economy and the rest; 17 postfixes on native Default* methods):
  16 still run. The one lost is `VolunteerModel.GetDailyVolunteerProductionProbability` (own_economy's inn line): Adonnay's
  Troop Changer's volunteer model never calls down. **New switch `compat_model_reattach=1`** (`Gameplay/Compat/ModelReattach.cs`)
  fixes this class of loss for any mod. At session launch it walks each live stack and puts our postfix on the override where
  the call ends. Without such a mod it does nothing. It has xUnit tests for the walk and a scratch compile; it hasn't run in
  the game.
- **own_economy stacks on Living Economy** (module `BetterEconomy`): its prosperity, hearth and village-production models call
  down, so native's method runs and our lines with it.
- **Mod lines lost:** in the audit order 120 rule methods lost some mod's line; in the final order 18 do. What's left is
  83 true clashes (`tools/mods/clashes.tsv`): two mods' models both end the call, so only the later one counts.
- **Scanner trap:** War Cry / War Horn / Order Horns ships copies of the game's own `TaleWorlds.*` DLLs in its `bin`. The game
  loads only the DLLs its SubModule.xml names, so this is harmless in play, but a scan that reads every DLL takes native's
  models for that mod's (`rules.py` skips them).

**Harmony on 1.5.7** (186 IN modules with Harmony code; the newest build where a mod ships one per game version):
2,447 patches apply. 52 fail in 25 modules. Most failures are the checker's, not the game's: a patch's `Prepare` that
reads MCM settings, a conditional patch that chose not to apply, or an engine static that is not set up outside the game.
The real ones (the target is gone or changed in 1.5.7):

| Module | Patch target gone or changed | What happens in the game |
|---|---|---|
| Take Hideouts | `BanditsCampaignBehavior`, `HideoutMissionController`, `MapMobilePartyTrackerVM`, `PartyScreenManager` (types moved) and `SettlementHelper.FindNearestHideout` | **held** (§6) |
| Leveling Rebalance | `DefaultCharacterDevelopmentModel.CalculateLearningRate` and `CalculateLearningLimit` (signatures changed), `HeroDeveloper.SetInitialLevelFromSkills` lambda, `DefaultSmithingModel.GetModifierTierForSmithedWeapon` | each is its own patch class. If the mod does not catch Harmony's error, the game stops at launch in batch 4 |
| Character Reload | three patches on Better Barter / finalize targets (`GetClan`, `GetCharacter`, `OnFinalize`) | the same |
| Better Attributes | `DefaultBattleRewardModel` (parameter `party` renamed), `DefaultCombatSimulationModel` | the same |
| Hideout Plus | `DefaultBanditDensityModel.GetPlayerMaximumTroopCountForHideoutMission` | the same |
| Vassal Barons | `Clan.Destroy` | the same |
| True Caravan Masters | one caravan patch (a `TargetMethod` that finds nothing) | the same |
| Bellum Civile 1.5.5 | one diplomacy patch (a `TargetMethod` that finds nothing) | Bellum patches class by class and logs a warning. Its other 294 patches apply |

If a batch stops at launch, Better Exception Window names the mod. Hold it the way §6 does (`HELD` in `order3.py`).

**Skip-capable (`bool`) prefix fights:** with the final IN set, 15 methods had two mods each with a `bool` prefix. 11
were settled by making one mod an alternative:
- **RBM is the one combat model** (§2), so its fights go its way. **Arena Overhaul Redux** is out: it fought RBM on
  `FightTournamentGame.GetParticipantCharacters`, `GetTournamentPrize` and `TournamentManager.GivePrizeToWinner`, and
  Troop Training Expanded and More Arena Events on the practice arena. **Choose Your Troops** is out: it fought RBM on the
  field and siege spawn handlers' `AfterStart`, which our in-place battles also need.
- **One combat-sound mod:** **Chivalric Combat Sounds** is out (`Agent.HandleBlow`, `BlowWeaponRecord.GetHitSound` against
  Realistic Combat Sounds).
- **Core mods win:** **Useful Skips** is out (`FinalizeTutorialPhase` against Cultured Start Reloaded), and so is
  **Restart (Plus)** (`HeroCreator.DeliverOffSpring` against the AII add-on Illegitimate Children).

Left in on purpose, because each is a UI prefix that acts only on its own screen element: Dynasty and Intrigue with Retinues
(`ClanManagementVM.SelectNextCategory` and `SelectPreviousCategory`); Dynasty and Intrigue with Magnum Opus
(`ClanManagementVM.SetSelectedCategory`); I Don't Care with Magnum Opus (`InformationManager.DisplayMessage`). Watch the clan
screen's tabs in batch 4. The earlier pairs (§1: RBM, Bellum, Realistic Combat Sounds, Nemesis) stay as settled there.

**The checker could not read 13 DLLs** (obfuscated or packed: it crashes loading them): AI Values Life, Art of War, Garrison Do
Something, Hold Court, Horses Die, More Raiding, Player Execute Edit, Player Switcher, Save Battle Formation, Ship Cargo,
Supply Lines, Tournament of Champions, Warlord. Only a game load answers these.

**Duplicate module folders (12-06):** two older Norman Armory copies sat in Modules beside Norman Armory - Reworked 2.0.0
(Nexus 7133, folder `Norman_Armory_Reworked`): "Norman Armory Reworked for Vanilla" (v1.5.3.2) and "Norman Armory" (e1.5.2).
The relay deleted both on the user's word ("You can delete the old copies of Norman armory"), freeing 4.55 GB. 7133 stays
IN. SmartRBMpatch and Realistic Combat Mod named the old id only as an optional dependency. `MercenaryWarfare` (an old copy
beside `MercWar` / `MercWarWS`) moves to `D:\BannerlordMods\_replaced_1205` in a no-game slot after fb2's world build.

**Not installed or needing hands:** Enhanced Troops Reforged's archive is damaged (7-Zip). Download it again.
OSA Integration, Epic MusicLord and the Medieval Music add-on are data-only archives with no SubModule.xml. They need
placing by hand into the module they extend.

### CalradiaWorldEngine.Compat: the load-time 1.5.7 rewriter (relay GO 12-06)

Three mods fail on 1.5.7 only through a removed call or a missing abstract member. A separate small module,
`CalradiaWorldEngine.Compat` (`CalradiaWorldEngine.Compat/`), loads right after the `Bannerlord.*` libraries in every batch.
A Harmony prefix on `AssemblyLoader.LoadFrom` hands the game a rewritten copy of each allowlisted DLL:
- **Listed mods only:** `Allowlist.Targets` in `src/RewriteRules.cs` pins each DLL by file name and SHA-256. Any other DLL
  is not even hashed. A listed name with another hash (a new version from the author) stands down: the original loads and
  the old rewrite is deleted.
- **Originals untouched:** the rewrite is a generated sibling `<name>.cwe157.dll` beside the original, plus a `.stamp` of
  the rules it was made with. A changed rule or engine version rewrites it; a matching stamp reuses it.
- **Fail safe:** any failure (a rule that matches nothing, a Cecil error, a file lock) loads the original and logs one
  `[CWE compat]` line. Start-up never stops on it.
- **Rules:** a removed call is redirected to a static shim with the same stack shape (`src/Shims.cs`). A missing abstract
  member is added as an override that forwards to the model under it (`BaseModel`), or returns the default value if there
  is none.

| Mod (DLL) | SHA-256 (first 16) | Rule | Dry run on the real DLL |
|---|---|---|---|
| Living Wanderers 2.1.15 (`LivingWanderers.dll`) | `607f0c32da23230394` | forward the missing members of `CombatSimulationModel`, `PartySpeedModel`, `RaidModel` | 5 members added; harmonycheck: no TypeLoad; 4 missing refs left, all inside old-signature overrides nothing calls |
| Kingdom Politics Expanded 1.3.0.0 (`KingdomPoliticsExpanded.dll`) | `889b7cfe802df38e0e` | `PerkHelper.AddPerkBonusForTown(perk, town, ref)` → shim passing `isPrimaryBonus: true` | 4 calls redirected; harmonycheck: 9 patches OK, 0 missing refs |
| Promoted 1.1.7 (`Promoted.dll`) | `6d0ea27d89e836714574` | `HeroDeveloper.InitializeHeroDeveloper()` → shim passing `false` | 1 call redirected; harmonycheck clean |

**Evidence:** offline only. `CompatRewriterTests` (9 xUnit tests on a Cecil-built fixture): the unrewritten fixture breaks;
a removed call is redirected; a missing abstract member is added and forwards; an unchanged hash reuses the rewrite; a
changed hash stands down and deletes the sibling; an unlisted DLL is not hashed; a failed rewrite loads the original; a
rule change rewrites; the allowlist is pinned. No game load yet: its start-up check goes in coordinator-3's batch start-up
checks.

**Licences (per mod, from the files themselves):**

| Mod | Author in the files | Licence in the files | Nexus permissions |
|---|---|---|---|
| Living Wanderers | company field "Living Wanderers Mod", ©2026; Nexus 9339 | none | not read |
| Kingdom Politics Expanded | no author named, ©2022; Nexus 4970 | none | not read |
| Promoted | no author named, ©2025; Nexus 8261 (a `config.txt` only) | none | not read |

**Release gate:** this is personal-use interop on the user's own machine. `CalradiaWorldEngine.Compat` goes into **no
release package** until the relay has checked each listed mod's licence or permission. (`package.py` stages only
`CalradiaWorldEngine`, so it can't slip in by accident.) **Off switch:** `compat_rewriter=0` in
`Modules/CalradiaWorldEngine/battle_settings.txt`, or leave the module out of the launch list.

## Not checked:

- **26 archives not read at all** (D: went offline before their listing; none is installed): verdict "not read (D: offline)" in
  the tables. Twenty-one are IN by the default rule; the other five (skip or alternative) were judged from their names. Among them are Women in Calradia, Weekly Quests, Words Have Consequences, Useful Companions, World Events
  Announcer, Xorberax's Legacy (both), Female Head Overhaul, War Cry/Horns, Warlords Battlefield, Weather Indicator,
  Workshop Giveaway, Workshops Advanced, Voice Acting, Vanilla AI Sieges for RBM, Vanilla Minor Factions, Vassal Barons,
  Nobles and Wanderers in AI Parties, TroopTree Forge, Warlord Pack, WarsailsBannerSails, Useful Skips, Visible Smithing
  Stamina, Working In The Armoury and Windwhistle's Collection.
- **176 more were listed but not installed**, so their DLLs were extracted to D: and never read. For them the table has
  file-level facts only (scenes, map, sky, settlements, shaders, music by file name; the version from the file name), and
  the 1.5.7 column says "DLLs not read". That includes picks that matter: **BE Children Expanded (v1.5.7.1)**, Enhanced
  Troops Reforged, Faiths of Calradia, Free Company, Magnum Opus.
- **The 1.5.7 check is of the installed copy,** which is often older than the archive. A clean installed copy doesn't prove the
  archive build is clean, and a broken installed copy doesn't prove the archive is broken.
- **Universal Patch (9638):** 7-Zip hung on it twice (extract and list) at 18:15-23:10; it was installed, so its installed copy
  was read.
- **Obfuscated DLLs, references unread:** AI Influence (core), AI Values Life, Art of War, Hold Court, Ship Cargo, Ship
  Ferries, Supply Lines, Player Execution, Realistic Prisoner, Achievement Unblocker, Garrison Do Something, Tournament of
  Champions.
- **The game was never run with these mods.** §9's `harmonycheck --foreign` (12-06) loaded each IN mod's DLL in a checker
  process and applied its patches to the installed game DLLs. That was allowed once the user had them installed. It doesn't
  run a mod's `OnSubModuleLoad` or a campaign, so start-up order, settings-dependent patches and anything the engine sets up
  are unproven until the batches run. `compat_model_reattach` is unproven in game (one risk: Harmony binding our postfix's
  parameter names on another mod's override).
- **`bool`-prefix fights (§9) are from attribute patches** (ModScan reads each patch method's return type). Patches made in code
  (`harmony.Patch(...)`) were applied by harmonycheck, but their prefix return types were not paired. A fight among those, or
  against our own code-made patches (e.g. Bellum's and our PlayerNews `bool` prefixes on `NewMapNoticeAdded`, §6), shows
  only in play.
- **Load order** is from SubModule dependency metadata plus the rules above. It has not been tried in the launcher.
- **The "Touches" column** is from game members a DLL references and file names in its archive. A reference is not proof the
  code path runs.
- **"Lacks" (§7)** is a design judgement against the mod names and the scans, not a search of Nexus beyond this folder.
- **Our own patch list** is a static grep of `CalradiaWorldEngine/src` (227 `Type.Method` targets), not a harmonycheck run.
- **Second pass (IN rule):** "fights" are only what was readable. That means models replaced and `bool` prefixes on shared
  methods, both in the 152 installed copies and the core mods. For the 155 IN mods that have code which was not read, a fight is
  possible and unproven. The launch batches are the check.
- **Batch sizes:** batches 3 and 4 hold about 106 modules each, which is a lot for halving a crash. Better Exception Window
  should name the mod directly.
