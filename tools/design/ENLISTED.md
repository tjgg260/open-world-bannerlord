# Enlisting in a lord's army and rising through the ranks (R-112)

**Asked:** 2026-11-16, the user: "I want to create a capability like the serve as soldier mod - You enlist in someone's army and
rise the ranks". Ideas only; nothing from that mod's files.
**Owner:** fieldcraft (design and build), with army-movement-build. **Status:** step 0 and slice A built and proven in a game 2026-11-17 (section 8b); decided 2026-11-16 (section 7: "recommended for
all"); slice A is ON in the profile (enlist, enlist_discharge: 1, README off lines); the later slices' switches are default 0 while they are built.
**Neighbours:** R-89 army movement (`ARMY_MOVEMENT_TERRAIN.md`: columns, paces, stragglers), R-111 camps, R-58 supplies
(`FIELDCRAFT.md`), R-29 hunger and thirst (`HUNGER_THIRST.md`), R-105 / R-45 starts, `KINGDOM_DRAFT_NOTES.md` (mercenary and vassal).

## 1. What it is

You walk up to a lord or his sergeant and take the oath. Your own men are put in safe hands. You get a levy's kit and a place in
the column. From then on the army is your life, at its own pace:
- **You march** in your place, at the column's pace, and fall out if you can't keep up.
- **You camp**: a tent shared with messmates, a ration at the fire, water, the morning muster, drill, details, a night on watch.
- **You fight in the line** with the men beside you. At first nobody asks your opinion: the sergeant calls the orders and you hold
  your place. A fight you run from counts against you.
- **You are paid** weekly at the paymaster's table, fed from the army's stores, and share in the loot.
- **You are promoted** by deeds and time: recruit, soldier, veteran, sergeant (a squad of your own), officer (a horse, a company).
- **You can leave**: on a pass, by discharge when the term or the army ends, or by desertion, which has a price.
- **At the top** the road opens to a mercenary company of your own or to vassalage.

## 2. What native gives, and what we already have

| Piece | Native | Ours |
|---|---|---|
| An army and its members | `Army`, `MobileParty.AttachedTo`, `Kingdom.CreateArmy(leader, settlement, type, parties)`, cohesion, "Leave Army" | `Gameplay/KingdomClan/ArmyMembership.cs`: the main party attached to a leader's, the campaign moves it, the leash is the native "Leave Army". **A draft, never tested in game.** `ArmyColumn.cs`: each attached party gets a slot in one column behind the leader. `ArmyVisits.cs`: walking into a town while the army halts there |
| Food for a member | `FoodConsumptionBehavior`: an attached party with no food eats from its leader's | R-58 supplies (the army's ammunition), R-29 (thirst and hunger for every party) |
| The player held in another party | Only as a **captive** (`PlayerCaptivity`) | `Captivity/CaptivityPresence.cs`: the player's agent is led behind the captor's position; the pattern for "the player walks in someone else's column" |
| Wages | `DefaultPartyWageModel.GetCharacterWage`: tier 0: 1, 1: 2, 2: 3, 3: 5, 4: 8, 5: 12, 6: 17, 7+: 23 a day; mercenaries x1.5. `GiveGoldAction.ApplyBetweenCharacters` | none |
| Troops and kit | Culture troop trees (`UpgradeTargets`, `Tier`), each troop's battle equipment | none; the ladder below is the trees' |
| The player's role in a battle | `Team.SetPlayerRole(general, sergeant)`, `Formation.PlayerOwner`, `AssignPlayerRoleInTeamMissionController` | `Party/PartyOrders.cs` (you are the general), `Sieges/SideCommand.cs` (general of your side, else sergeant: every formation gets you as owner and stays under the AI until you order it) |
| Mercenary and vassal | `ChangeKingdomAction.ApplyByJoinFactionAsMercenary(clan, kingdom, until, awardMultiplier)`, `ApplyByJoinToKingdom`, `Clan.IsUnderMercenaryService`; offers by `VassalAndMercenaryOfferCampaignBehavior` | The native lines work (`KINGDOM_DRAFT_NOTES.md`); offers reach the player by courier (`Knowledge/Couriers`) |
| Crime and the law | `ChangeCrimeRatingAction`, `ChangeRelationAction`, `PayForCrimeAction` | `Society/OutlawPatrols` (a realm's patrols and bounty hunters ride after a wanted player) |
| Camps, baggage, rest | none in the world | `Camp/AiCamps` (hosts camp at night: tents, fires, sentries), `Camp/PlayerCamp`, `Pacing/CampRest`, `Baggage/BaggageTrain`, `Party/PartyPacks` |
| Marching | none of the below | R-89: paces (walk, quick march, all-out), tiredness, stragglers, forced marches, midday halts |

## 3. The two hard parts

### 3.1 Holding the player's party while enlisted

Native has no "player inside another party" state except captivity, and nearly all of its code assumes `MobileParty.MainParty` is the
player's, with the hero in it. So the party is not hidden: it is **attached**.
- **Recommended: the main party stays, as a party of one (and any companion who enlists with you), attached to the army's leader**
  (`AttachedTo`, the army's own mechanism). The campaign moves it; native feeds it from the leader's stores; a fight the army joins
  puts it in the MapEvent on the army's side; a lost fight can capture the hero by the native path. `ArmyMembership` and
  `ArmyColumn` already do the holding and the place in the column; **R-112's first job is to test them in a game and fix what
  they miss** (OpenWorldPlayer must stop writing the player's position into the party, the leash, the unseen `army_wait` menu).
- **Which lords:** one who leads an army or is a member of one. A lord on his own has no army to attach to. Options: (a) only
  armies (recommended: a lord with his own party takes you on when he next calls an army; the sergeant says so); (b) the lord
  raises a native army of one party plus yours (`Kingdom.CreateArmy`), which costs him influence and the army's cohesion drains
  and disbands it, so it needs care; (c) you merely follow his party (`SetMoveEscortParty`) and a fight joins you by the
  witnesses rule, which is a different, weaker thing.
- **Your own men** are handed over before the oath: to a companion who leads a clan party, or to a settlement's garrison, by the
  native party screens. Gold and personal goods stay with you. A soldier with 80 men of his own is a captain, which is the
  mercenary road (section 4.7), not this one. Companions may enlist with you as messmates.
- **The end of the army** (a lord captured or killed, cohesion gone, the target reached, peace) detaches you: that is a discharge
  event with its own outcome (section 4.6), not a crash. Hook `CampaignEvents.ArmyDispersed` and the party's detach.

### 3.2 Placing the player in the line

OpenWorldBattles starts a fight where the men stand, so the player begins it in his column slot among the army's men. Then:
- **Recruit to veteran: no command.** `SetPlayerRole(false, false)`: every formation stays under the AI (FieldTeamAI). The
  player's agent is made a member of the nearest formation of his class (infantry, archers) among the lord's men
  (`Agent.Formation`), so the line has a place for him. He is not driven: he moves as he chooses.
- **Orders are given in person.** The squad's sergeant (an NPC in the formation) calls them with barks ("Shields up!", "Advance!",
  "Hold!", "Fall back!") and the formation AI carries them out. The player follows by hand.
- **Discipline is watched, not enforced.** More than 15 m from his formation's line for more than 10 s while not engaged is
  "broke ranks"; leaving the field before the fight ends is "ran". Both are offences (4.6). Being knocked down is not (the
  world's rule is that the player cannot die in a fight: he is carried off and treated, a day or two of the camp's surgeon).
- **Sergeant and above:** `SetPlayerRole(false, true)` and `PlayerOwner` set on his squad's formation only (the `SideCommand`
  pattern); the rest stays with the AI. An officer's company is several formations.
- **The cost** is nil per tick: the role and the formation are set once at the fight's start; the discipline check is a distance
  test twice a second for the one man.

## 4. The parts

### 4.1 Enlisting in person
- Walk up to a lord at his army, or to his sergeant (a notable NPC at the muster). Talk: "I want to serve." The sergeant asks
  who you are, your skills and your weapons; you choose a track (foot with spear and shield, archer, and later horse). The oath
  is a conversation; the lord's culture gives the kit.
- Refused if: his kingdom is at war with your clan, you are wanted there, the army is full (the army's size cap), or you lead men
  (hand them over first, 3.1). The lord's own relation with you shades the welcome.
- Saved: a **service record** (lord, army, kingdom, rank, day enlisted, days served, fights, kills, deeds, offences, pay owed, kit
  issued), one JSON chunk like the other behaviours; nothing is saved while the switch is 0.

### 4.2 Daily soldier life
A day is a rhythm of duties given at the **morning muster** by the sergeant (a short talk, then the day's detail). Pacing is the
army's: R-89's column, paces and halts, R-111's night camps.

| Part | In the world | Counts toward |
|---|---|---|
| March | your slot in the column at its pace; tired men fall behind and are marked as stragglers (R-89); an officer may ride | days served; offence if you straggle without cause |
| Camp | the host halts (camp_ai); a tent of 6-8 messmates, a fire and a cooking pot; you carry water or wood when told | days served |
| Drill | at dawn in camp: formation drill, weapons practice, archery at the butts (skill XP in the weapon you were issued) | drill attended; skills |
| Watch | a post on the picket for a night; you stand within 15 m of it through the watch (the time skip works as resting does); things happen to a sentry (a stranger, raiders: the alarm) | watch stood; a good alarm is a deed |
| Details | forage, escort the baggage, scout the road (the scouts' own rules), dig or build (R-111's palisades), guard prisoners | days served; sometimes a deed |
| Leave | a pass of a day, in a settlement near the camp, asked of the sergeant, granted by rank and conduct | none |

### 4.3 In the line
As 3.2, plus: the army's own loot after a fight (4.4) and a **tally**: kills, rank-and-file deeds the sergeant sees (held the
line when the man beside you fell, carried a wounded man, first over a wall, took a banner), and offences.

### 4.4 Pay, rations, kit
- **Pay** by rank, from the lord's purse (`GiveGoldAction`), weekly at the **paymaster's table** (walk up and collect): recruit
  2 a day, soldier 3, veteran 5-8, sergeant 12, officer 17 (native's wage table by tier). A lord short of gold pays late: **arrears**
  build, and past two pay days the camp mutters and desertion rises (a mutiny barks).
- **Loot share:** after a won fight the army sells what it took and each man has a share by rank (one for a recruit, up to
  four for an officer) of the lord's takings.
- **Rations** come from the army's stores. Native already feeds an attached party from its leader's goods; the world makes it
  physical: a bread-and-meat ration at the fire each evening (and at the midday halt on a long march), with a queue (R-91's grain
  queue is the model). Missing it: R-29's hunger clock runs for you as for anyone, from native's own starving day. **Water** is
  drawn at the halt's well or river; thirst is R-29's (the army waters at its halts; a detail can fetch it). A starving army is
  also a desertion risk.
- **Kit:** issued by rank from the troop trees' equipment (recruit: the culture's levy kit; soldier: a proper helm and mail
  shirt; veteran: the tier's armour; sergeant: a horse is offered; officer: his own horse and a lord's sword). Arms are the
  army's: returned on discharge, kept on a decorated discharge. Your own gear stays in your bag and may be worn if the sergeant
  allows. **Ammunition** is issued by the army's quartermaster from the lord's stock under R-58's rules (a quiver a fight, refilled
  at the baggage, the rest returned), counted against the lord's stock.

### 4.5 Ranks and promotion
Rank is the troop tree's tier, so pay, kit and the sergeant's attitude follow native's own ladder.

| Rank | Tier | Needs (proposed; tunable in one game-free table) | Gets |
|---|---|---|---|
| Recruit | 1 | the oath | levy kit, a place in the line |
| Soldier | 2-3 | 5 days, 1 fight in the line, drill twice, no offence in 5 days | better kit, a share of loot |
| Veteran | 4 | 25 days, 4 fights, 15 kills (or 5 and a deed), a watch stood | the tier's kit, a bigger share |
| Sergeant | 5 | 60 days, 8 fights, a named deed, Leadership 25 | a squad of 8-12 of the lord's men (3.2), a horse offered |
| Officer | 6 | 120 days, 12 fights, a command deed (led a squad to a win), Leadership 50 | a company, his own horse, a seat at the lord's table |

Promotion is told at muster by the lord or sergeant, in person; a demotion or a flogging is too. Time in days is campaign days, so
the ladder's speed depends on the pacing (decision D4). The first promotions come in a few sittings; officer after about a season.

### 4.6 Leave, desertion, discharge
| How you go | Cost or reward |
|---|---|
| **Leave** (a pass) | a day away; back by the next muster or it is absence |
| **Offences** (absence, broke ranks, ran, drunk on watch, straggling without cause) | a ladder: a warning, a stoppage of pay, a flogging (a day of hurt: lasting wound chance low), the guardhouse (a day on bread and water); three in a week bars promotion |
| **Discharge, honourable** (term served, the army disbanded with you in good standing, wounds) | discharge pay by rank, your kit if decorated, a letter that opens a lord's door |
| **Discharge, dismissal** (a bad record) | no pay owed, kit taken, a word to other lords |
| **Desertion** (leaving the leash without leave; "Leave Army" while the lord is in the field) | crime rating with his kingdom up (`ChangeCrimeRatingAction`), relation with the lord down, pay and kit forfeit, and the realm's patrols and bounty hunters ride after you (`OutlawPatrols`) |
| **Your lord falls** | the army breaks: you may join another lord's army (a short window) or are discharged without blame |
| **Captured** | native captivity; your lord may ransom a man of rank |

### 4.7 After the ranks
- **Mercenary service** (veteran and up, or a discharged officer): raise a company from the levy, a captain's contract through
  native's mercenary action; the contract's award follows native's. This is where "men to lead" becomes your own party.
- **Vassalage** (officer, with renown from your deeds): the king's offer (native's own, courier-borne) or a lord's recommendation;
  `ApplyByJoinToKingdom`.
- **Renown:** each promotion and each named deed adds clan renown, so native's own mercenary and vassal offers arrive on their
  own as the clan grows.
- **Start as a recruit** is a start option (R-105, with R-45's starts): the player begins at an army's camp, at the oath.

## 5. Switches, cost, tests

**Switches (all 0):** `enlist` (the whole system: enlisting, the held party, the line), `enlist_duties` (muster, details, watch,
drill), `enlist_pay` (pay, rations, loot share, kit), `enlist_ranks` (promotion), `enlist_discharge` (leave, offences, discharge,
desertion), `enlist_start` (the recruit start). Every key is read when used; a patch put in at load only when on or in a test run.

**Cost:** the duties and discipline are 1-2 Hz for one man and one record; the only per-fight work is setting the role and the
formation once; ArmyColumn's cost is the existing column's (a frame pair with a 200-man army in column before it ships).

**xUnit (game-free `ServiceRules`):** the ladder's thresholds both ways; promotion barred by offences; the pay table equals
native's wage table by tier; arrears; loot share by rank; the offence ladder; desertion against discharge; the term and the
army-ended outcomes; leave rules.

**Game words (unforced where a player could):** `play:enlist` (talk to a lord at an army, hand the men over, take the oath; walk
in the column for two minutes; camp; a fight in the line as a recruit with the sergeant's calls; pay day; leave the army by
discharge); later `play:enlist_ranks`, `play:enlist_desert`. The held party gets its own test of the draft code first.

## 6. Size and order (days, rough; one builder)

| # | Part | Days |
|---|---|---|
| 0 | **Prove and fix the foundation:** `ArmyMembership`, `ArmyColumn`, `ArmyVisits` in a game; the party held, the leash, a fight with the party in the army | 3 |
| 1 | Service record, rank table, pay table, the offence ladder (`ServiceRules` + xUnit) | 2 |
| 2 | Enlisting: dialogue, the oath, handing over men and goods, the record | 3 |
| 3 | In the line: role, formation, the sergeant's barks, discipline watch, being carried off, the tally | 5 |
| 4 | Daily life: muster, details, watch, drill, the tent, the ration queue, water | 7 |
| 5 | Pay, rations and kit: paymaster, loot share, issue by rank, R-58 and R-29 tie-in | 4 |
| 6 | Ranks and promotion: ceremonies, the squad, the horse, an officer's company | 4 |
| 7 | Leave, offences, desertion, discharge, the lord falling | 3 |
| 8 | The roads on: mercenary, vassalage, renown, the start option (with R-105) | 3 |
| 9 | Test words, the frame pair, the soak | 4 |
| | **Total** | **about 38** |

**Order:** 0, then 1 and 2 together, then 3: that is **slice A** (enlist, march in the column, fight in the line as a recruit,
leave by discharge: about 14 days), the first thing the user can play. Then 4 and 5 (**slice B**, a soldier's week, about 11
days), 6 and 7 (**slice C**, rank and consequence, about 7 days), then 8 and the rest.

## 7. Decisions for the user (my recommendation first)

**Taken 2026-11-16.** The user, through the relay, on the eight decisions: "Enlisting - recommended for all". So: **D1 (a)** lords
with an army only; **D2 (a)** your men handed over first; **D3 (a)** no orders as a recruit; **D4 (a)** rank mostly by deeds, with
minimum days; **D5 (a)** native wages plus a loot share; **D6 (a)** desertion = crime rating, lost kit, patrols; **D7 (a)** serve
only a kingdom you are not at war with and not wanted by; **D8** slice A first. Building starts with step 0 (prove `ArmyMembership` /
`ArmyColumn` in a game), then slice A, behind `enlist*` switches at 0 until proven, then ON (CLAUDE.md section 2).

1. **Which lords:** (a) those with an army, or in one (recommended; the sergeant tells you when the next army is called); (b) any
   lord, with a native army of one made for you (influence cost, cohesion trouble); (c) any lord, following him (a weaker thing).
2. **Your men:** (a) handed over before the oath to a companion's party or a garrison (recommended); (b) they come with you,
   which is the mercenary captain's road instead; (c) they are discharged.
3. **Orders:** (a) no orders as a recruit, the sergeant's calls by voice, the order bar once you are a sergeant (recommended);
   (b) the order bar at once.
4. **How fast rank comes:** (a) mostly by deeds, with minimum days: soldier in days, sergeant in a season (recommended);
   (b) mostly by time; (c) a fast climb.
5. **Pay and loot:** (a) native's wage table by rank plus a loot share (recommended); (b) pay only.
6. **Desertion:** (a) crime rating, lost kit, patrols and bounty hunters (recommended); (b) only a flogging if caught; (c) none.
7. **Whom you may serve:** (a) a kingdom you are not at war with and not wanted by (recommended); (b) any.
8. **A first slice:** build slice A first and let the user play it before B and C (recommended), or the whole of A to C.

## 8. What not to do
- No files, names or text from the Serve as a Soldier mod.
- No hidden or disbanded main party: the party is attached, native's own state.
- No change to G3's `OpenWorldBattles` or `FieldTeamAI`: the role, the formation and the barks are set from the new behaviours,
  as R-58's quivers are.
- No menus for what can be walked to: the muster, the paymaster, the quartermaster and the sergeant are people in the camp.
- No new save type: one JSON chunk, nothing saved while the switch is 0.

## 8b. Built and proven (2026-11-17): step 0 and slice A

Code: `Gameplay/Enlisted/` (`ServiceRules.cs` game-free, with `tools/tests` `ServiceRulesTests`; `EnlistBehavior.cs`; `EnlistInLine.cs`), a hook in
`Party/PartyOrders.cs`, a line in `KingdomClan/ArmyMembership.cs`, the word `play:enlist` (`Tests/AutoTestEnlist.cs`). Switches `enlist` and
`enlist_discharge`, both 1 in the profile (README rows with the off lines). Cost while enlisted: run 20261117_053402, 0.0085 ms a frame (hook 0.0060 + campaign-tick listener 0.0025, 8,733 frames). Save and load while enlisted: run 20261117_054451 PASS; the first attempt (20261117_053402) found that SaveService.Blocker refused any army member's save ("a menu is open": the unseen army_wait menu), now fixed behind `save_in_army` (default 1, off line `save_in_army=0`).

What the game runs showed (`play:enlist`, run 20261117_045859 PASS and 20261117_051128 PASS; `enlist_off` is the control and fails as it must):
- **A free player can be attached to a lord's army.** Native's own "join army" line is offered only inside one's kingdom (it compares `MapFaction`), so
  `EnlistBehavior.TryEnlist` sets `MobileParty.Army` and calls `Army.AddPartyToMergedParties`, as that line does. The campaign then moves the party:
  leader and party 28.3 m together in 30 s with the player standing still; `ArmyMembership` stopped OpenWorldPlayer writing his position.
- **Leaving.** A discharge asked in the field is refused; after the term it is honourable and pays the owed pay and the discharge pay from the lord's
  purse (60 of 60); the army ending closes the record by itself (native tells it before the parties leave: `ArmyDispersed`); straying past the leash is
  desertion (crime rating with the kingdom 0 -> 20, the lord's liking -10, nothing paid). Native's `army_wait` menu has to be exited before code sets
  `Army = null` (its tick reads `MainParty.Army.LeaderParty`).
- **The army's fight.** Native puts an attached member into the army's `MapEvent` but starts no encounter for him. `EnlistBehavior.FightTick` (from the
  campaign tick and, surely, from the mission tick) calls native's own `PlayerEncounter.Init()` and OpenWorldBattles takes the fight in place. A
  soldier is given no role (`EnlistInLine`, called from `PartyOrders`, which otherwise makes the player general of every formation of his side) and is put
  in the formation of his kind among the army's men (Infantry, 210-215 men) at the fight's start.
- Lookups by `MBObjectManager.GetObject<Hero>` / `<Kingdom>` returned nothing in the world; `Hero.FindFirst` and `Kingdom.All` are used.

Test-word traps met on the way (so the next word need not): BringHost takes minor-faction lords (use a lord of a kingdom); a player-only encounter with the
band leaves the army out of the MapEvent (start the fight between the lord and the band); the aftermath driver clicks "Leave Army" in `army_wait`
(a desertion); a navmesh-line teleport can land inside the leash (place by terrain).

## 9. Not checked
- Pay days, loot share, ranks, kit, daily life, watch, discipline, the sergeant's barks (slices B and C); none is built.
- A real ride R1 frame pair (the cost above is the two paths timed from inside; a pair is the coordinator's call before
  `enlist` goes ON); `ArmyColumn` and `ArmyVisits` with an enlisted player.
- The army's size cap and cohesion with a one-man party; `Kingdom.CreateArmy`
  for an army of one (option 1b of section 3.1).
- Rejoining the column after the fight when the army has marched on; a lost fight and capture (native captivity); a siege or a raid with the player in the army
  (only `FieldBattle` is taken by the adapter).
- The numbers in 4.4 and 4.5 (native's wage table is read from the 1.5.6 decompile; the rest are proposals).

## Under Serve as Soldier (compat_serveassoldier, 12-06)

Serve as Soldier (SaS 1.5.7.6, module `ServeAsSoldier`) does what this feature does with far more service (ranks, pay, kit, leave), and
since 12-05 game systems come from other mods while ours is the world. So when SaS's assembly is loaded at the start of a campaign
(`Gameplay/Compat/ServeAsSoldierCompat.Detect`, by type name; its DLL is never loaded or edited by us), `enlist` and `enlist_discharge`
act as 0 (`BattleSettings.Enlist`). Off line: `compat_serveassoldier=0` runs both. A save made with our own service record keeps it dormant.

What stays ours, because SaS attaches the player the native way (`MobileParty.Army`, `AddPartyToMergedParties`):
- **ArmyMembership and ArmyColumn:** the player walks in the lord's column.
- **The army-fight adapter** (`EnlistBehavior.FightTick`, fed each mission tick from `EnlistInLine.Holds`): native puts an attached member in
  the army's MapEvent but starts no encounter for him, so it runs for any attached member while SaS stands us down (not only our own record).
  SaS's `PlayerEncounter.DoMeetingInternal` prefix (skips an unled party's meeting) and `DoEnd` prefix (ends a raid or forced-supplies event) touch
  no field battle, so the encounter we start is not stalled by them.
- **SaS's idle wait menu `party_wait`** is kept unseen while he marches attached and the army moves (`ArmyMembership.HidesMenu`,
  `ServeAsSoldierRules`), as native's `army_wait` is. When the army halts (its leader still for 10 s) or camps (AiCamps), it shows, so SaS's
  service record, kit and leave stay reachable: "SaS's service menu opens when the army halts or camps". The menus he must answer stay shown: `sas_bait_run`, `sas_sortie`, `battle_wait` (reserve, with its join option), the events
  (`bandit_ambush`, `illegal_poachers`, `gang_war`, `robbery_aftermath`, `abandoned_orphan`, `abandoned_orphan_2`) and the two he opens himself from
  `party_wait` (`sas_service_record`, `party_wait_talk_to_other_members`). Hiding an event menu would stall the event.

The shared Harmony targets, read from SaS's source (decompiled to scratch, never loaded):
- `PlayerEncounter.DoLootMembersAndPrisonersOfParty`: SaS's prefix skips the step for an enlisted player (state set past the loot). Our
  BattleSummary prefix (loot_screens_take_all) is a void prefix that would also run, so it yields while SaS has him enlisted.
- `MapEventParty.CommitGoldChanges`: SaS gives an enlisted player's plundered gold to his lord. Our LootField hold would take it first or after,
  by load order; it yields while SaS has him enlisted.
- `MenuContext.OpenTroopSelection`: both skip the lord's-hall selection and answer with the native preselection (SaS next tick, we at once; SaS
  only for non-officers). No clash.
- `GameMenu.ActivateGameMenu` / `SwitchToMenu`: SaS's prefixes only log and time. No clash.
Not read: SaS's mission patches (`AssignPlayerRoleInTeamMissionController`, `BattleInitializationModel`) against our in-place battles, and its
`DoCaptureHeroes` use.
