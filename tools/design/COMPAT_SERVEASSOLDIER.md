# COMPAT: Serve as Soldier in our world (workstream 8, design for approval; 2026-12-06)

Owner: army-movement-build. Mod: Serve as Soldier (SaS) 1.5.7.6, module `ServeAsSoldier`, Nexus 3242. Code home: `Gameplay/Compat/ServeAsSoldier/`,
active only while SaS is loaded, behind `compat_sas_world` (one switch, ON; sub-switches below). We never edit, ship or load-order-change its files.
Already merged-pending: `compat_serveassoldier` (our Enlist stands down; its `party_wait` menu hides while the army moves; loot and plunder yield;
the army-fight adapter runs for any attached member). This page is what comes after.

## The player moment
"A horn at dawn. The sergeant walks the line of tents: 'You, Aldric: the picket, with Brand. The rest of you: foraging at Ostrig.' I take my
spear to the ditch at the camp's edge and watch the mist come off the fields until the relief comes. On pay day the paymaster sits at a table
by the baggage cart and counts coins into my hand, one denar at a time. A week later the lord's herald calls my name before the ranks, and the
quartermaster's cart has a better helm for me. When the term is up I walk to Sargot on leave, and asking the sergeant for my record gets me a
spoken account of the service I have done."

Pillars: people with routines; systems shown in the world; the body as the interface. Nothing here opens a menu over the world.

## What SaS does today (read from its decompiled source, never loaded; scratch only)
- **State** (`EnlistmentState`): lord, enlist and term dates, tier 1-7 (officer from 6) and xp (thresholds 0/600/1700/3400/6000/9400/14000/20000),
  daily wage (12 a tier by default, `Balance`), duty, kills and kill gold, desertions caught, probation, leave state.
- **Duties** (`Duty` enum, 16): GruntWork, GuardDuty, Cook, Surgeon, Engineer, Quartermaster, Scout, Sergeant, Strategist, Artisan,
  SpecialProvisioner, Diplomat, Suttler, FirstMate, Navigator. A duty is a **role in the lord's party** (skill xp and bonuses to the host),
  chosen in the menu "Ask for a different assignment". It is not a task in the world.
- **Pay:** a daily wage added to the clan's income by a patch on `DefaultClanFinanceModel`; arrears and the lord's purse are handled in
  `TryPay`/`LordCanPay` (a lord short of gold is told so by a quick message). Kill gold and event rewards go through `GiveGoldAction`.
- **Ranks:** xp from battle, duty and training; promotion is a **conversation** (`PromotionSpeaker`, `ApplyPromotion`) opened when the xp is reached.
- **Kit:** "Visit Weaponsmith" opens its own Gauntlet equipment screen (`EquipmentSelectorLayer`, slots Wep0-3, head, cape...) over the map.
- **Leave:** "Ask commander for leave" (plea, buy-out, retirement, `LeavePleaUsed`), "Abandon Party" (desertion, crime rating).
- **The `party_wait` menu** (14 options): pause time, ask assignment, talk to members, visit weaponsmith, visit a settlement, train, tournament,
  ride out as bait (`sas_bait_run`), attack villagers or a caravan, hand over prisoners, service record (`sas_service_record`), ask leave, abandon.
- **Events** (menus): bandit_ambush, illegal_poachers, gang_war, robbery_aftermath, abandoned_orphan(_2), sas_sortie, battle_wait.
- **A public API** (`ServeAsSoldier.Compat.SaSPublicApi`, `ApiVersion = 1`): `IsPlayerEnlisted`, `CurrentLord`, `HostParty`, event `StateChanged`,
  event `ServiceEvent(eventId, outcomeId, summary, heroes)`, `GetSnapshot()` (rank, max and officer rank, rank id and name, xp and xp to next,
  daily wage, duty id and text, reserve, event running, term served and days left, whether the player is inside the host party).
  Camp events published today: town_robbery, rival_gang, deserter_extortion, abandoned_orphan.

## What is missing in our world
| SaS part | In the world today |
|---|---|
| Duty | a menu choice, with no scene: nothing says "you are on the picket" |
| Pay | a number in the clan's finances, invisible |
| Promotion | a modal conversation with no ranks to stand before |
| Kit | a screen over the map |
| Leave, record | menu options (shown only when the army halts or camps) |
| The sergeant, paymaster, quartermaster | do not exist as people |

## Design: SaS owns the rules and numbers, we show them
Principle: **never re-implement a rule.** We read SaS's state through its public API and drive its own methods by name when the API has none; the
world only presents.

1. **Dawn call** (`sas_dawn_call`). On the first hour of a day in camp (AiCamps site of the host, or the army halted), a sergeant agent from the host
   party walks the line and speaks the player's **current duty** in his own voice (CaptainVoice / our cast, a fallback accent for any culture). Reads
   `Snapshot.DutyId`, rank, days left. One line, once a day; skipped on the march.
2. **Real duties** (`sas_duty_scenes`). A duty gets a place and a posture, never a new rule: GuardDuty = a post on the picket (Camp sentries, R-151),
   Cook = the cooking fire, Surgeon = the wounded tent (`AiCamps.Wounded`), Quartermaster = the baggage cart, Scout = riding ahead (our `Scouts`),
   Engineer = the palisade, Sergeant = walking the line. While SaS says a duty is active and the player is in camp, the matching men and props stand
   there; the player is told once where his post is. Duties with no scene (Strategist, Diplomat, Navigator...) stay a line of the dawn call.
3. **Assignment by asking the sergeant** (`sas_ask_sergeant`). "Ask for a different assignment", "service record" and "ask for leave" become
   dialogue with the sergeant agent (our InteractionHub talk handler). The line runs SaS's own routine (invoke the menu option's consequence by
   name, or read its menu text variables) and the result is spoken. The menu stays as SaS's unseen fallback.
4. **Pay in your hand** (`sas_paymaster`). Recommended: a weekly pay day. A Harmony postfix on the finance model removes SaS's daily wage line
   (it stays in SaS's own record) and our paymaster, at a table by the baggage cart, pays the week's total by `GiveGoldAction` from the lord;
   a player not in camp is paid at the next muster; a lord short of gold pays what he has and arrears are kept (saved). Fallback if the finance
   hook is missing: leave SaS's daily pay and only show the paymaster counting what has already arrived.
5. **Promotion before the ranks** (`sas_parade`). When SaS opens its promotion conversation, the camp falls in first (our formation adapter lines
   the men up, `EnlistInLine`), the promotion speaker walks out in front, and then SaS's own conversation runs. After it, the new rank's kit is waiting.
6. **Kit from the quartermaster's cart** (`sas_quartermaster`). "Visit Weaponsmith" opens its Gauntlet screen. In the world the quartermaster's cart
   (the baggage cart, `PartyPacks` mule loaded with kit) is the place: walking up and asking opens SaS's equipment screen **inside the loading
   fade of a dialogue** (a screen over the world is the one remaining modal, and the plan allows it only when the player asked for it).
7. **Leave in town** (`sas_leave_town`). Granted leave is a pass: the player is told to walk to the nearest settlement; arriving there ends the
   leave on time or returns him to the column; desertion stays SaS's (we only show the sergeant's reaction and the patrols' hunt).
8. **Reuse:** R-151 camp life and companion requests, the formation adapter, kits and voices (`ModPartyRules`), Recognition and Deeds spoken
   (`DEEDS_SPOKEN.md`: a promotion and a held post are deeds others mention).

## Hooks (all by type name, none by reference)
- **Public API** (preferred): `SaSPublicApi.StateChanged` (subscribe by `Delegate.CreateDelegate` on the event's `Action`), `GetSnapshot()`,
  `ServiceEvent`. Checked at campaign start with `ApiVersion == 1`, else the integration stays off with a log line.
- **Campaign events:** `OnSettlementEntered/Left`, the daily and hourly ticks, `OnPartyJoinedArmy/LeftArmy` (already used by our ArmyMembership).
- **Harmony by name** only where there is no API: the finance model's wage line (pay), `GameMenu` option consequences (assignment, record, leave),
  its promotion speaker start, its equipment screen open. Each target is checked at start (`harmonycheck` rule; a missing one turns just that part off).
- **Our parts:** `PartyPresence` (the sergeant, paymaster and quartermaster are shown men of the host party), `InteractionHub`, `CampEvening`,
  `AiCamps`, `EnlistInLine` and `OpenWorldMenus` (hidden menus).

## Switches (all ON, 0 = SaS plain)
`compat_sas_world` (the umbrella) with `sas_dawn_call`, `sas_duty_scenes`, `sas_ask_sergeant`, `sas_paymaster`, `sas_parade`, `sas_quartermaster`,
`sas_leave_town`. Each stands down when SaS is not loaded or `ApiVersion` differs.

## Cost (days, one builder, no game runs; the user's playtest proves it)
| Part | Days | Risk |
|---|---|---|
| Bridge (API by type name, snapshot, events, version check, tests) | 0.5 | low |
| Dawn call + sergeant person | 0.5 | low (voices exist) |
| Ask the sergeant (assignment, record, leave) | 1.0 | medium: invoking menu options by name |
| Duty scenes (guard, cook, surgeon, quartermaster, scout) | 1.5 | medium: scenes beside R-151 |
| Pay day (finance hook, arrears, save) | 1.0 | **highest**: a double payment if the hook is wrong |
| Promotion parade | 0.5 | low |
| Quartermaster's cart (equipment screen) | 0.5 | medium: a screen over the world |
| Leave in town | 0.5 | low |
| **Total** | **6** | |
Order: bridge, sergeant (dawn call, ask), pay, parade, duty scenes, quartermaster, leave.

## Decisions for the relay
1. **Pay:** take the daily wage out of SaS's finance line and pay weekly at the paymaster (recommended), or only show the counting (safe, no pay change).
2. **Equipment screen:** keep SaS's own Gauntlet screen, opened from the quartermaster by dialogue (recommended), or build our own kit choice (3 more days).
3. **Order:** whether the pay change goes first (its risk is highest) or last.

## Slice B (built 2026-12-06, branch claude/sas-slice-a; what changed from the plan above, and why)
Reading SaS's code showed three plan items to be different from what the page assumed:
- **Leave is not a pass.** SaS has no on-leave state: "ask leave" is a plea that ends the service (`LeaveService(KitReturned, "released")`). So
  *leave in town* has nothing to attach to. Built instead, as `sas_farewell`: the sergeant's farewell word when SaS's `ServiceEvent` says the service ended
  (retired, released, vassalage, lord left the kingdom; silent for desertion, capture and death). Cut: a leave pass (would need a rule SaS lacks).
- **The quartermaster's cart is SaS's own weaponsmith talk.** `sas_quartermaster`: the third-ranking man of the host party (`SaSPeople.Quartermaster`)
  gets "Visit the quartermaster". It sets SaS's conversation state to "weaponsmith" and opens a map conversation with him as the speaker (SaS's lines do
  not check who speaks), so its choices and equipment screen run unchanged. If no talk begins the state is cleared again (a stale state would make the
  next talk to anyone open as the weaponsmith's). Whether SaS's equipment screen opens over the open world is **not seen**.
- **Duty scenes, as places and words only (`sas_duty_scenes`).** Guard = the picket, cook = the nearest cooking fire, surgeon = the wounded tent,
  quartermaster = the stores (the quartermaster's own position). The dawn call adds "Your post is ..., N paces <wind> of you" and, once a day, a word
  is said when he stands within 8 m of it. No new men or props: the camp's own sentries, fires and medic tent are the scene. Cut: sending men to the
  post, a scout ride, an engineer palisade (they need a hold on PartyPresence's shown men that does not exist yet).
- **Promotion word (`sas_promotion_word`)**: the sergeant's line when SaS says "promoted". **Cut: the parade.** The plan said the formation adapter
  (`EnlistInLine`) lines the men up; it is only a battle-formation join and has no walking line. A parade needs a general "hold these shown men for N seconds"
  in PartyPresence. Our map-conversation patch already finds the promotion speaker among the shown men if he stands near, else spawns him in front.
Switches: `sas_duty_scenes`, `sas_quartermaster`, `sas_farewell`, `sas_promotion_word` (all 1; `sas_parade` and `sas_leave_town` are not built).

## Not checked
No game run. Method names read from decompiled source of 1.5.7.6; a later SaS may rename them, which the start-up check then turns off. How the
finance patch and its lines are read by a mod that lists clan income is not read.
