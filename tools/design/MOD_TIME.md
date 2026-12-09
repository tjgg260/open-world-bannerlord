# Mod time in the open world (R-163 B1, the time adapter)

## The player moment

A mod says "come back in three days". I ride on with my life: that evening I ask the innkeeper in Sargot for a room for
three nights, my eyes close, the inn's noise fades, and I wake at dawn three days later. The thing is ready. Nothing in a
mod races past in a minute of real time, and nothing waits forever.

Pillar: **people with routines** and **systems shown in the world** (time passes where you sleep, not on a menu clock).

## How our world drives the clock today

`Gameplay/Pacing/RealTimePacing.cs` (switch `pacing`, on): only the campaign clock is slowed. A 100-man party walks at
1.4 m/s, so a campaign day lasts about **47 real minutes**. Party speed, wages, food, sieges, healing and every
`CampaignEvents` tick stay native *per campaign day*. Waiting is the only skip: any native wait menu that is active and
shown (town or village "Wait here", the camp from `CampRest` on [T], captivity, a siege camp, an army's wait, **and any
mod's own `AddWaitGameMenu`**) runs at `pacing_wait_scale` times the map's fast-forward: a day in **20 s**.
`OpenWorldCampaignContext.BeforeCampaignTick` sets the time mode every frame: held (Stop) while a menu, a conversation or
any pop-up (`InformationManager.IsAnyInquiryActive`, under `phase4_fixes`) is up; the wait's own fast-forward in a wait;
otherwise UnstoppablePlay.

## The rule

**A mod's clock is our clock.** A mod's "3 days" is 3 of our campaign days. Nothing is rescaled per mod, because every
mod timer that counts campaign time keeps its native ratio to travel, armies, wages and every *other* mod's timers (the
plan's risk 1: scaling one mod's clock breaks its balance against another's). The only problem left is the one a player
feels: waiting in real time. That is met by **a moment in the world**: sleeping at an inn or resting in camp for one,
three or seven nights, which runs the clock at the map's own fast-forward, exactly as the map player pressed fast-forward.

| Kind | APIs (scan names) | Ours | Why | Mods (A4 rows) |
|---|---|---|---|---|
| Hourly tick | `HourlyTickEvent`, `HourlyTickPartyEvent`, `HourlyTickSettlementEvent` | nothing | fires every campaign hour (~2 real min on foot), same ratio to travel as native | 45 |
| Daily tick | `DailyTickEvent` | nothing | every 47 real min on foot, 20 s resting | (not flagged A4: every mod) |
| Weekly tick | `WeeklyTickEvent` | nothing | ratio kept; seen more often by players who rest | 15 |
| Hour spans | `CampaignTime.Hours`, `HoursFromNow`, `Elapsed/RemainingHours` | nothing | short spans: minutes in play | 11 |
| Day spans | `CampaignTime.Days`, `DaysFromNow`, `ElapsedDaysUntilNow`, `RemainingDaysFromNow` | **moment** | "come back in N days", cooldowns, contracts: a rest of N nights | 28 |
| Years | `CampaignTime.Years`, `YearsFromNow` | **moment** | ages, growing up: long rests only (see the decision below) | 7 |
| Pregnancy | `PregnancyModel`, `DefaultPregnancyModel`, `PregnancyCampaignBehavior` hooks | **moment** | 36 campaign days (native; 18 in a "Fast" campaign): week-long rests | 9 |
| Wait menus | `AddWaitGameMenu` | nothing | already runs at the wait's speed in the world | 5 |
| Time mode | `set_TimeControlMode`, `SetTimeSpeed`, `CampaignTimeControlMode` | nothing | the world owns the clock: a mod's Stop holds only while its pop-up or menu is up (it is held then anyway); a mod's fast-forward outside a wait is undone next frame, so a mod never races the world | 17 |
| Fast-forward multiplier | `get/set_SpeedUpMultiplier` | **scale** | a mod raising it makes our rests faster; held to `mod_time_speedup_cap` (8; native 4) | 3 |

(The classifier is `Gameplay/Pacing/ModTimeRules.Classify`; `ModTimeRulesTests.Every_timer_in_the_scan_is_a_known_kind`
reads `open_world_fit.tsv` and fails on any timer API it does not know, so a new kind must be decided here first.)

### What a mod's days cost in play (ModTimeRulesTests)

| A mod asks for | Riding, never sleeping | Riding, sleeping each night (16 h awake) | Resting at an inn |
|---|---|---|---|
| 3 days | 140 min | 94 min | 47 s (three nights from 22:00) |
| a week | 5.4 h | 3.6 h | 2 min |
| a pregnancy (36 days) | 28 h | 18.7 h | ~5 week-long rests, ~10 min |

## What was built (switches; all ON, offline-proven only)

- **`pass_time`** (`Gameplay/Pacing/PassTime.cs`, `ModTimeRules.cs`):
  - **A room at a town's inn**, asked of the innkeeper in talk (`tavernkeeper_talk`; no menus, the user 12-01): "I'd like a
    room for the night", "A room for 3 nights", "A room for a week", priced 6 denars and 1 for every 4 men a night
    (`BedCost`, about a meal's price). Once the talk closes, `CampRest.TryRest` opens the native town wait and
    `PassTime` ends it at the dawn that closes the stay (native "Stop waiting", `wait_leave`).
  - **The camp** ([T]) offers "Rest three nights" and "Rest a week" beside native-style "Rest until dawn"; the camp
    still breaks when a hostile party comes near.
  - **The roadside inn's "bed for the night"** (`WildDialogue`) now wakes at dawn instead of leaving the camp menu open.
  - Every rest wakes at 06:00 (`HoursToDawn`), on [T] ("You rise early."), or ends when its menu goes another way (a
    threat, a town's interrupt, the player's own "Stop waiting"). Off: native's open-ended waits and the camp's dawn only.
- **`pass_time_fade`**: eyes closing and opening, a 2.1 s fade out and in (`ScreenFadeController.BeginFadeOutAndIn`, as
  a building's door does) when a rest starts and when it ends. Never a held black screen, so the wait menu stays usable.
- **`mod_time_speedup_cap`** (8): in a wait, `RealTimePacing` runs at `pacing_wait_scale x min(1, cap / SpeedUpMultiplier)`,
  so LipottyTroops', MalfoyCollection's or BannerlordPlus's raised fast-forward runs our rests no faster than 2x native.

README off lines: `pass_time=0`, `pass_time_fade=0`, `mod_time_speedup_cap=0`.

Cost: one null check a mission frame while nobody sleeps; nothing new per campaign tick. Memory: none.

## Decision for the user (recommendation in bold)

**Life clocks (ages, pregnancy, children growing) stay on our clock; the long rest is how a player moves them.** The
other way is a "life scale" (pregnancy and ageing N times faster per campaign day, as native's own "Fast" campaign halves
pregnancy to 18 days). It would make dynasties move in play time but breaks every family mod's balance against native
wars and the AI clans' growth. Cut list until the user asks: a life scale; a "rest until the mod's matter is ready" choice
(a mod's deadline is private to it, so we cannot read it generically).

## Risks

- The fade and the wait menu together are unproven: if the fade handler draws over the menu, the 2.1 s blink still ends
  by itself (BeginFadeOutAndIn), so the worst case is a blink, never a stuck screen. Retired by the relay's watching run.
- [T] while asleep: read through `CweMapKeys.Pressed` with a menu up; if the menu eats the key, the rest still ends at dawn.
- A week's rest is ~2 real minutes of fast-forward with the hourly ticks of every loaded mod; no frame budget applies now
  (features first, 12-02) but it is the first place to look if a modded rest stutters.

## The 76 mods (open_world_fit.tsv rows whose why has A4; the big ones first)

| Mod | Kind of mod | Timers it uses | Needs |
|---|---|---|---|
| CustomSpawns | Bandits & minor factions | hourly, days | moment |
| Bannerlord.Diplomacy | Diplomacy & kingdoms | hourly, days | moment |
| BellumCivile | Diplomacy & kingdoms | hourly, time mode | nothing |
| ChildrenGrowFasterRedux | Family & children | days, years, pregnancy | moment |
| FamilyControl | Family & children | hourly, weekly, pregnancy | moment |
| ServeAsSoldier | Player career | hourly, wait menu, time mode | nothing |
| BellumCivileAIIBridge | - | hourly, weekly, hours | nothing |
| ChampionsRelics | Armour & weapons content | days, years, pregnancy | moment |
| MalfoyCollection | Armour & weapons content | time mode, fast-forward x | scale |
| BetterBanditsPlus | Bandits & minor factions | hourly, time mode | nothing |
| Deserters | Bandits & minor factions | hourly | nothing |
| HideoutPlus | Bandits & minor factions | hourly | nothing |
| PeasantRevenge | Bandits & minor factions | hourly, days | moment |
| BrutalWar | Battle AI | hourly, days | moment |
| DynamicReinforcements | Battle reinforcements/size | hours | nothing |
| Education | Character development | hourly, weekly, wait menu | nothing |
| HealingOnKillBasedOnMedicineSkill | Character development | hourly | nothing |
| HeroesEvolve | Character development | weekly, hours | nothing |
| ProvenSteel | Character development | hourly, hours, years | moment |
| TakeBothPerks | Character development | hourly | nothing |
| TraitsOfCalradia | Character development | hourly, days, time mode | moment |
| ClanControl | Clans & lords | hourly, pregnancy | moment |
| ClanManager | Clans & lords | hourly, hours, days | moment |
| FeastMod | Clans & lords | days, time mode | moment |
| KeepOwnFief | Clans & lords | hours, time mode | nothing |
| More clans and mercs | Clans & lords | hourly, hours, days | moment |
| RBM | Combat model | hourly, time mode | nothing |
| BannerlordExpanded.CompanionExpanded | Companions | weekly, days | moment |
| Bodyguards | Companions | pregnancy | moment |
| CompanionRecruiter | Companions | years | moment |
| UniversalAutoEquipment | Companions | hourly, hours | nothing |
| BetterExceptionWindow | Core libraries | hourly, time mode | nothing |
| AllegianceOverhaul | Diplomacy & kingdoms | days | moment |
| DestroyKingdom | Diplomacy & kingdoms | weekly | nothing |
| DynastyAndIntrigue | Diplomacy & kingdoms | hourly | nothing |
| KingdomDestruction | Diplomacy & kingdoms | hourly, days | moment |
| Titles | Diplomacy & kingdoms | hourly, days | moment |
| AgricultureEstate | Economy | hourly | nothing |
| BetterEconomy | Economy | weekly | nothing |
| ImprovedEconomyForAILords | Economy | weekly | nothing |
| SimpleBank | Economy | hourly, hours | nothing |
| TrueCaravanMasters | Economy | hourly, hours | nothing |
| CustomFamily | Family & children | years, pregnancy | moment |
| HealthyRelationships | Family & children | days | moment |
| TheyMarried | Family & children | days, pregnancy | moment |
| Accompany | Map / world presentation | time mode | nothing |
| BannerlordPlus | Misc gameplay | pregnancy, fast-forward x | moment |
| MagnumOpus | Misc gameplay | hourly, days, time mode | moment |
| SimpleNaval | Naval (War Sails) | hourly | nothing |
| Bannerlord.PartyAI | Party & army AI | hourly, days | moment |
| DynamicPartySize | Party & army AI | hourly | nothing |
| LivingWanderers | Party & army AI | hourly, weekly, days | moment |
| FreeCompany | Player career | hourly, days | moment |
| ImmersiveRecruitCommoners | Player career | hourly, days | moment |
| LipottyTroops | Player career | time mode, fast-forward x | scale |
| LongerMercenaryContracts | Player career | days | moment |
| Retinues | Player career | hourly, wait menu, time mode | nothing |
| JGUM | Prisoners & executions | hourly, hours, days | moment |
| MorePrisonerInteractions | Prisoners & executions | hourly, days | moment |
| PerfectExecutioner | Prisoners & executions | time mode | nothing |
| SurrenderTweaks | Prisoners & executions | hourly | nothing |
| Bannerlord.GameMaster | QoL & UI | days, years | moment |
| CharacterReload | QoL & UI | years, time mode | moment |
| FindHero | QoL & UI | hourly | nothing |
| SmallTalk | QoL & UI | days, pregnancy | moment |
| FaithsOfCalradia | Religion | hourly, weekly, time mode | nothing |
| SettlementsChangeCulture | Settlement culture | weekly | nothing |
| BannerlordExpanded.SettlementInteractions | Settlement life | weekly, wait menu | nothing |
| ImprovedGarrisons | Settlement life | hourly, weekly | nothing |
| ForgeMaster | Smithing | hourly | nothing |
| MasterSmith | Smithing | weekly | nothing |
| SmithingEssentials | Smithing | hourly, wait menu, time mode | nothing |
| LordOfDuels | Tournaments & arena | hourly | nothing |
| MolochsDuels | Tournaments & arena | days | moment |
| AdonnaysTroopChanger | Troop trees | days | moment |
| Dynamic Troop Equipment Reupload | Troop trees | weekly | nothing |
