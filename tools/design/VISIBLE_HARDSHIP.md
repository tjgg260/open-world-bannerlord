# Visible hardship: famine, drought, plague and unrest you can see (R-91)

Written 2026-11-14 by things-todo-town, offline, nothing built or run. The user's words (11-14): "If there is a plague or drought or
famine I want to be able to see it / NPCs rioting, having to be restrained by guards, begging etc." Native animations and assets,
every part behind a switch (off until its run passes), and what each costs per frame. **Costs below are estimates** from
ALIVE_WORLD 2.8's per-agent figures (a looping action ~0.01-0.02 ms an agent; about 0.35-0.42 MB an agent); none was measured for
this, and each needs the frame protocol before it ships on.

## 1. The short version

- **Famine** can be shown first and almost whole: native has the numbers (food stocks, starvation, market supply), and the stalls
  already thin (`market_look`, `economy_shortage`, both shipped on). What is missing is the people: more beggars, thinner crowds,
  a queue at the grain store, then the bread riot.
- **Unrest** (a crowd, guards in a line, restraining and arresting) has native numbers too (loyalty, security, the rebellious
  state), and our guard and crowd code to build on. It needs a trigger and a scene, no new simulation.
- **Drought** and **plague** do not exist natively. Each needs a new, saved, campaign-side simulation (the medieval roadmap's D1
  harvests and D4 sickness) before anything can be drawn. Until then there is nothing true to show.
- **Order:** famine signs, then the riot, then drought, then plague. The first two need no new simulation.

## 2. What exists, native and ours (read from the code; 1.5.6 assemblies)

| State | Native | Ours, built | Missing |
|---|---|---|---|
| Hunger | `Town.FoodStocks`, `FoodChange`, `Settlement.IsStarving`; `TownMarketData` supply and demand per item category; `Village.Hearth` | Stalls thin by supply / demand (`MarketLook`, `market_look=1`, `economy_shortage=1`: shortage and glut barks); `TownStarving` / `TownEased` and the grain quest (WORLD_STORY, "hungry towns" claim stress); the beggar's rumour talk (`BeggarTalk`, `beggar_rumours=1`); the mood line ("The granaries ... are nearly empty", `Household`, `Couriers`) | Beggars in numbers, thin crowds, the grain-store queue. **No retained run of the stalls thinning** among the retained run names, and no `economy` word in `AutoTestPlay` (the ALIVE_WORLD 8.10 test plan was not written), so `market_look` shipped on without a proof I can name |
| Unrest | `Town.Loyalty` and `Security` (with their change explanations), `Settlement.InRebelliousState`, `RebellionsCampaignBehavior`, the rebellion map notice and log entry | Guards: arrest by `Law` (`TurnGuards`), the curfew's walking guards, the staged execution's guards flanking a prisoner with a crowd; the crowd scenes of the crier, weddings, funerals and the triumph; `FistFights` for a brawl | A riot scene: a crowd made angry, a line of guards, restraint, arrest |
| Drought | Nothing. Map weather is rain and snow; nothing records a dry season or a failed harvest | Our weather and season director (its settable state is limited); native season flora | A harvest grade per district, from the weather (roadmap **D1**); the look of dryness |
| Plague | Nothing for the map. (`SiegeAttrition`'s fever in a siege camp is ours.) | Funerals (`TownEvents`), the gate-duty shift, foraging herbs, posed dead and smoke at war marks and raided villages, `CartRig` hand-carts (market carts, the triumph) | A contagion per settlement that travels with caravans, armies and pilgrims (roadmap **D4**); every visual |

So: **famine and unrest are native-backed; drought and plague are not.** For both of those the roadmap items are the supply, and
they are proposals, not code (D1 "Now", S-M; D4 "Next", M, its decision "yes: how deadly, and may it kill lords?").

## 3. What the player should see, state by state

Native assets and actions only. Native action names below were checked against `Native\ModuleData\action_sets.xml` (the beggar
sets, `act_argue*`, `act_cheering_*`, `act_conversation_threat_*`, `act_scared_idle_1`, `act_dungeon_prisoner_lay` and
`_sitting_ground`, `act_death_fall_*`, `act_drunk_*`, kneel).

### 3.1 Famine (state: native, `IsStarving`, `FoodStocks`, supply)
A scale from "lean" to "starving", read daily from food stocks and food change and from the food categories' supply:
- **Bare stalls**: built (`MarketLook`); it already hides food props by supply.
- **Beggars**: native beggar spots (`sp_npc_beggar_sitting` and `_standing`, `act_sit_beggar_idle` / `_beg`, `act_beggar_idle`) filled
  from the crowd budget; the more starved, the more spots filled, by day, near the market and the gates. A beggar is already a
  talk (`BeggarTalk`), so the player can give a coin and be told the town's rumour: a place to hang a hunger line ("There's no bread
  since the new moon").
- **Thin crowds**: fewer strollers on the streets (the budget already sends strollers home to make room for extras; hunger sends a
  few more home and keeps them in). This **lowers** cost.
- **The queue at the grain store**: the market's grain stall or the granary door, a line of agents in the walking-carry and
  waiting sets, a guard beside it. Needs the stall's position (the loader's prop rows) and a waiting animation.
- **Bread riot**: see 3.4. The cause is famine; the scene is the same as any riot.
- **Villages**: the produce heap shrinks with the village's stock (ALIVE_WORLD 8.3 names it); hearth low: fewer people out.
- **From the road**: refugees and beggars at the gate already exist as road scenes (`Happenings` refugees); more of them when the
  town they leave is starving.

### 3.2 Drought (state: needs D1)
Only after harvests exist as simulation (a grade per town district, rolled each autumn from the season's weather and from raids and
sickness). Then:
- **Dry fields**: crop props thinned or swapped (the same show / hide the stalls use); ground and flora tone by the season path
  (a dry summer reads like late summer); no new art.
- **Dust and haze**: a warm haze in the atmosphere director (colour and fog density are settable; cheap, no agents).
- **Low wells**: `Wells` already knows every well; a dry well offers no drink ("The well is dry"), and the villagers queue with
  buckets (the bucket carry set) at the one that still gives. The water level in a well prop cannot change; the dryness is told
  by the words and the queue.
- **Rivers low**: not proposed (water planes are the water lane's; too costly and risky for the look it gives).
- The same grade feeds famine a year on, so a drought's visible end is a famine.

### 3.3 Plague (state: needs D4)
Only after sickness exists as simulation: a level per settlement, spreading along the same carriers the knowledge layer uses
(caravans, armies, refugees, pilgrims), made worse by hunger, crowding and a siege, eased by shut gates. Then:
- **The sick**: agents sitting or lying in doorways and against walls (`act_dungeon_prisoner_lay`, `_sitting_ground`, the sit sets),
  on the beggars' spots; fewer people about; the hospital's door (the church or the hermitage in a village).
- **Closed houses**: the door's use is refused and its people stay in; a mark on the door if a decal can be drawn (the runtime-decal
  piece exists; whether it can show a painted cross needs a spike).
- **Burial carts**: a `CartRig` hand-cart (as the market carts' and the triumph's) pulled slowly through the street with covered
  bundles; the dead of war marks (posed bodies) are the kit. **Taste decision for the user** (section 6): bodies shown, or only cloth
  over a bundle.
- **Smoke**: pyres and fumigation fires outside the gate, from the smoke particle the war marks use for burned villages.
- **The gates**: gate duty (built) turns away travellers from an infected place; the crier names the town that is shut.
- **Words**: the rumour runs ahead of the sickness (roadmap D4): a beggar, a bard verse, the chronicle.

### 3.4 Unrest (state: native loyalty, security, food; our trigger)
A **riot** in a visited **town** (not a village: section 8) when it is restless and has a cause:
- **Trigger**: `Loyalty` low (the mod's mood line already uses under 30 as "restless") **and** a cause: starving, a recent sack, new
  taxes (a fief held by the player: your own governor's rule). A cooldown per town (days) and a cap of one at a time. Never while a
  siege or the player's own fight is on, never at night (the curfew owns the night).
- **The crowd**: 12-24 agents from the crowd budget, taken from the strollers (extras replace strollers; no net rise), gathered at the
  market square or the gate: `act_argue_group_*`, `act_cheering_high_*`, `act_conversation_threat_*`, a few with torches or tools
  from the villagers' kit; subtitled shouts ("Bread!", "Open the granary!"), the voice lines' machinery if the voice lane wants them.
- **The watch**: 6-10 of the town's **native guards** (armed; not spawned through `AlivePeople.Spawn`, section 8) walk out and form a **line** across the street (scripted positions abreast, a shield
  line if native shields are carried), then step forward. Rioters give ground; the front ones are **restrained** (the guard stands
  beside, the rioter kneels or is taken by the arm: the staged execution's kneel and flank is the pattern, `anim_kneel_from` is
  the fixed start) and the ringleaders **arrested**: led away to the dungeon (the prison cast and the player's own prison talk exist).
  A line that fails (loyalty very low) lets the crowd through to the granary: the scene ends with the stalls looted, which is
  `MarketLook` run backwards.
- **No real fight by default**: no deaths, no team swap; scripted positions and animations only, so nothing here needs
  `FistFights` or hostile teams. A **real** fight (rioters on the arena teams, as the tavern brawl) is an option behind its own
  switch, only if the player strikes someone.
- **The player's part (decision)**: watch and walk away; **calm the crowd** by a talk (the roadmap's "calm the crowd: talk or gold"),
  open a granary he owns, or turn the line. Any of these is a deed that travels (`alive_deeds`) and moves loyalty a little through
  native actions (`ChangeRelationAction`). `Town.Loyalty`, `Security` and `FoodStocks` have public setters (checked on 1.5.6), but
  the scene should not write them: native's daily models own those numbers, and a write would be undone or double-counted.
- **The consequence is native**: loyalty and security stay native numbers; the scene does not rewrite them, except through deeds.
  A town that stays at the bottom is the native rebellion's job (`RebellionsCampaignBehavior`); a riot is the warning before it.

## 4. Systems, switches and costs

| Piece | Where | Switch (off) | Estimated cost while on |
|---|---|---|---|
| Hardship level per town (read daily, shown by a settings table): hunger from `FoodStocks` / `IsStarving` / supply; unrest from `Loyalty`, `Security`, `InRebelliousState` | new `Hardship` (a mission logic, daily read) | `hardship_levels` | one read per settlement a day; no agents; negligible |
| Beggars by hunger; thin crowds | `SettlementPeople` crowd budget (extras / strollers) | `hardship_beggars` | beggar spots replace strollers: about equal agents; a few ms of placing at a visit's start |
| Grain-store queue | the loader's stall rows + `TownLife` waiting | `hardship_queue` | 6-10 agents, 0.1-0.2 ms |
| Bread riot (crowd, line, restraint, arrest) | new `Riots`, with `TownLife`, `Law`'s guards | `hardship_riot` | 20-35 agents for 1-3 minutes, 0.3-0.7 ms; none otherwise |
| Harvests (campaign side) | new, saved in our knowledge JSON, not native definers (the lesson of HOTFIX row 18) | `harvest_grades` | daily; negligible; **a change to the world's food, so a soak first** |
| Drought look (dry crops, haze, dry wells, bucket queue) | `MarketLook`-style show / hide, atmosphere director, `Wells` | `hardship_drought_look` | show / hide at visit start; a queue of 6-10 agents; haze free |
| Sickness (campaign side) | new, saved the same way, carried by the knowledge layer's carriers | `sickness_sim` | daily; the carriers' loop is the knowledge layer's; **a soak first, and a lethality cap** |
| Plague look (the sick, closed doors, burial cart, smoke) | `TownLife`, `Happenings` funeral scenes, `CartRig`, the smoke particle | `hardship_plague_look` | 8-15 agents, a cart, 1-2 particles; 0.2-0.4 ms |

Every scene: spawned out of sight (`AlivePeople.Hidden`), faded out of sight, inside the crowd budget (`SettlementPeople.BudgetFull`
makes an optional scene wait), on the town's own civilians' side so no enemy targets them (the npc-audit's row 25 shows why). The
total is capped by the existing budgets (ALIVE_WORLD 2.8: 40 a town, 80 in all, entities 300); nothing here raises them.

## 5. Proof (each state's word, unforced)

- **Famine signs**: a starving town reached by the campaign's own days or by a real shortage (a siege-cut town, a raided village
  chain), the player walking in: the stalls bare, N beggars, the queue; `things_hunger`. Forcing the stock to prove the **display**
  is allowed as a first run and is **marked as forced**; the unforced proof is a campaign that starves a town by itself.
- **Riot**: `things_riot`: a restless, starving town; the crowd gathers, the line forms, a rioter is restrained, one arrested and
  led to the prison; no agent faded in view; the budget never exceeded.
- **Drought**, **plague**: the simulation's own soak first (a 168-day `story:soak`-style run counting grades and levels, the
  lethality cap), then the look.

## 6. Decisions for the user

1. **Order.** Famine signs and the riot first (no new simulation), then drought, then plague? (The recommendation.)
2. **Plague lethality.** May it kill lords and heirs (roadmap D4's own question)? Recommended: notables and companions rarely,
   never the player outside the campaign's own death option; towns lose prosperity and people, not heroes, by default.
3. **How dark.** Plague victims on the burial cart: bodies shown (posed dead, as at a battlefield), or only covered bundles?
   And rioters: restrained and arrested only (recommended), or may blood be drawn?
4. **The player's part in a riot.** Only a witness, or may he calm the crowd (a talk, gold), open a granary he owns, or turn the line?
5. **Where.** Visible in the town or village the player stands in only (recommended), or also on the road (more refugees, a burial
   cart on the way) now?
6. **How often.** Drought and plague are rare, regional and long (a year, a season), so the player meets one on a campaign, not
   every day. Is that right, or should the first slice be forced more often for a short test of the look?

## 7. Order of work and dependencies

1. `hardship_levels` (the daily read) and **famine signs**: beggars, thin crowds, the queue. Proof: a run with the stock forced
   (marked), then an unforced one. Needs the stall rows from the loader.
2. **Riot**: `Riots`, with the guards' line and arrests. Agree with npc-audit first (section 8).
3. **Harvests (D1)**, a campaign-side simulation with its soak, then the **drought look**.
4. **Sickness (D4)** with its soak and cap, then the **plague look**.
Each step ships off, is proven alone, and is switched on in the profile only on its run's result. 3 and 4 are the roadmap's
items; they are not mine to simulate without that decision.

## 8. Agreed with npc-audit (11-14; read from main and its branch, none of it proven by a run)

- **The crowd budget (`SettlementPeople.CrowdBudget`, `town_crowd_budget=1`).** "Extras replace strollers" is the right seam. Every
  extra spawned through `AlivePeople.Spawn` is counted by its source name; while extras plus visible strollers exceed the native
  headcount, up to 3 strollers per 2 s are sent home. A riot of 20-35 takes 20-35 strollers' places.
  - **Villages: no riot.** Strollers are dismissed only within 80 m of a house door, and most villages have none, so the budget
    displaces nobody and a riot there would add to the crowd (the audit's static #39). **The riot is for towns with doors only.**
    Famine signs in a village are limited to fewer people out and the shrinking produce heap.
  - Do not add a hardship source to `BudgetExempt` (the exempt ones are `RoomLife.`, `DistrictCrowd.`, `Triumph.`, `WildlifeLogic.`):
    that bypasses the budget.
  - An optional scene checks `TownLife.CrowdFull` before it starts, but that says nothing about 20-35 at once, so the riot **ramps in a
    few agents at a time**.
- **The visit line (the audit's #15 and #37).** The cast and strollers vanish at the visit line. A riot must stand **well inside** the
  visit area, or it is wiped in one frame when the player steps out. The audit's `people_leave_unseen` (default 0, unproven) would turn
  that into a walk-off.
- **Spawn rule.** `people_spawn_unseen` covers the native cast only. Every riot, queue and burial agent is spawned out of sight
  (`AlivePeople.Hidden(pos)` or at a door), as the other scenes here do.
- **The civilians' team (HOTFIX row 25).** One mission-wide team on side None, at peace with every team: `.Team(Gameplay.Battle.
  CiviliansTeam.Or(Mission.PlayerTeam))`, switch `world_civilians_team` (default 0), G3's branch `claude/g3-civilians-team`
  (f08977bd), the spawner side on `claude/npc-audit-civilians` (60b66cb0), merged in that order. `AlivePeople.Spawn` already calls it,
  so the crowd and the beggars get it for free. Native cancels melee damage between a human and a "neither friend nor enemy" team
  (G3 checked), so a scripted riot hurts no one. "No team swap" stands.
- **The guards are the exception.** `AlivePeople.Spawn` strips weapons and puts everyone on the civilians' team. A line of armed guards
  must not come through it: use the native cast's own guards (the town's guards are native-built agents on `Team.Invalid`) or ask
  npc-audit for a spawn path.
- **Where.** The shut-room cast stands before the tavern, hall and dungeon doors, 2.5-11 m out (up to 18 m with `people_yard_fit`,
  default 0, unproven), and the tavern's board game sets up 6 m out and 5 m aside. npc-audit will not move them (a user decision);
  **the gathering spots (the market square, a granary door) must be well away from those three doors** and must not be a room door.
  Sargot is the exception: its rooms stand in their buildings, so nobody stands outside the doors there.

## 9. What this note does not do

It builds nothing, adds no switch, and makes no claim about frames. It does not invent the harvests or the sickness: those are the
roadmap's D1 and D4, which need their own decisions and soaks. It does not touch native loyalty or food directly: those stay
native, and our code reads them.
