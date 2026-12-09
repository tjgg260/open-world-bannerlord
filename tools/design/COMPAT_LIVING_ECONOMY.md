# Compat: Bannerlord Living Economy in the world (workstream 8)

Mod: Bannerlord Living Economy by ISKL (module `BetterEconomy`, v1.5.0, Nexus 10796). The user's rule, 12-06: mods work well in
our seamless world, through submods and Harmony patches. We read the mod's own numbers, never edit or ship its files, and
credit ISKL. Owner: r138-variety. Plan: roadmap/MOD_COMPAT_PLAN.md, workstream 8. Status: built 12-06 on claude/compat-living-economy, compiled, unit-tested, unproven in game (its word: things_livingeconomy).

## Player moment
I walk into a market town in a bad year. Half the grain stalls stand bare, and a line of thin-faced townsfolk waits at the
baker's all morning; the baker calls "No more today." A fortnight later, with a trade fair on, the stalls are heaped, carts
crowd the square, and the town is loud. On the road a caravan's mules ride heavy with sacks bound for the town that needs
them. A rich town looks busy. A poor village looks thin. Pillars: systems shown in the world; people with routines.

## What the mod does (read from BetterEconomy.dll, 12-06)
- Replaces 8 models, each wrapping the previously registered one (`_baseModel`) and adjusting its result: item price, food
  consumption, party size, party speed, wages, settlement economy (daily demand times a seasonal and class factor),
  settlement prosperity, village production.
- Keeps its own state: per town, **TopDeficits** (item, stock, target, deficit, severity), policy, treasury, war readiness;
  per settlement population (peasants, artisans, merchants, refugees, daily deltas); per village a supply link (flow,
  disruption days, route danger); per caravan a specialty (General, Grain, Livestock, Luxury, RawMaterials), its route
  and deliveries; active events (TradeFair, BadHarvest, Drought, CattlePlague, MiningBoom, CaravanSeason).
- Reachable by name: `TownEconomyCampaignBehavior.Instance.GetTopDeficits(settlement)`,
  `CaravanCampaignBehavior.Instance.TryGetData(party)`, `EconomicEventCampaignBehavior.Instance.ActiveEvents`,
  `EconomySaveBehavior.Instance.TryGetPopulation(settlement, out pop)`.

## What already works under it, and what does not
- **Stalls: mostly free.** MarketLook shows `Supply / Demand` of the native market data, and LE multiplies daily demand,
  so stalls already thin and heap with its seasons and events. Gap: native numbers know nothing of LE's deficits or
  severity, so the stall and the price bark disagree with LE's own ledger at the margins.
- **own_economy (R-156): stacks, no change.** Its six hooks are postfixes on the Default models. LE replaces two of them
  (prosperity, village production) but calls `_baseModel` and then adds to the hearth result or multiplies the production
  result, so our +8 % grain and +0.4 prosperity still run underneath and show as lines in the tooltip. LE does not touch the
  tax, loyalty or volunteer models, so those three are unaffected. Caveat: if another economy mod is registered as LE's
  base without calling the Default model, our hooks go silent. That is workstream 1's rule-winner list, not ours. Proof:
  `OwnEconomy.Applied` is above 0 with LE loaded (new test word).
- **Queue, carts: exist but ignore LE.** BreadQueue (dawn only, 5 long), MarketCarts (once a market day), PartyPacks
  (mules by cargo weight, one of three native `mule_load_a/b/c` meshes by slot).

## What we build (`Gameplay/Compat/LivingEconomy/`, switch `compat_living_economy`, ON)
1. **Bridge** `LivingEconomyBridge`: loaded when `AccessTools.TypeByName("BetterEconomy.Behaviors.TownEconomyCampaignBehavior")`
   exists. Compiled delegates built once at start (no reflection per call); reads only. `Reset()` on each campaign load.
2. **Rules** `LivingEconomyRules` (pure, unit-tested offline): deficit severity to bare-share, to queue length, to bark;
   population to crowd factor; specialty to cargo look.
3. **Stalls and price bark:** MarketLook asks the bridge first for each prop's category deficit. Share shown =
   `Stock / Target` clamped 0.15..1 where LE has a number, else native `Supply / Demand` as today. The stallkeeper's bark
   names LE's top deficit item and uses its price ("Salt's dear this week").
4. **Dearth queue:** BreadQueue runs outside its dawn window while the town's food deficit severity stays above a
   threshold (a cause, not a quota), with the line growing with severity (5 up to 10), slower service, and a closing bark
   when the stock is out. Off the deficit it is today's dawn queue.
5. **Caravan cargo:** PartyPacks chooses the load mesh by LE specialty (grain, livestock, luxury, raw) and adds animals for
   a caravan carrying a town's deficit goods; a caravan with a road-danger flag keeps its escort close. Needs a shot of the
   three native loads before the mapping is fixed.
6. **Busy and thin:** the visited town's ambient crowd target and a village's field workers scale with LE's population
   against that settlement's own baseline, clamped 0.6..1.4. Events show: TradeFair adds carts and crowd, Drought and
   BadHarvest thin the fields.

## Cost, risk, proof
- About 4 lane-days: bridge 0.5, rules and tests 0.5, stalls and bark 0.5, queue 1, caravans 0.5 plus shot review, crowd
  and events 0.5, test word 0.5. Hot paths read cached values every 2 s per town, no allocation in steady state.
- **Risks:** (a) LE's types change in a later version: the bridge checks every member at start and turns itself off with a
  log line naming it. (b) The three native mule loads may all look alike: then the specialty shows in count and weight only.
  (c) The queue adds up to 10 agents beside TownLife.CrowdFull: it must respect that cap.
- **Proof:** offline `LivingEconomyRulesTests`; one run with `-ExtraModules BetterEconomy`: `compat:living_economy` logs the
  bridge, per-town deficits against shown share, queue length against severity, `OwnEconomy.Applied`; paired with the same
  word without the mod (bridge off, native behaviour identical). Shots: bare stalls with a queue, heaped stalls at a fair,
  a loaded caravan.

## Not in this change
LE's ledger screen and menus (their UI stays theirs); player investment and estates as talk (workstream 2); BannerKings.

## Built, and cut (12-06)
Relay decisions: (1) the dearth queue counts in TownLife's crowd budget: it already does, because BreadQueue's people are
`AlivePeople.Extras` and each extra sends one native stroller home (SettlementPeople.CrowdBudget), so a ten-long line takes
ten places and adds none; (2) no shot run for the mule loads: the native game has exactly three distinct mule harnesses (Pack,
Baskets, Bags) and two camel saddles, picked offline by name.
- **Built:** `LivingEconomyBridge` (reads by name, no Harmony, off with a log line naming any missing member) and
  `LivingEconomyRules` (12 xUnit tests); `MarketLook.Ratio` takes Living Economy's stock over target where the town counts
  the good short (so the stall and the bark agree with its ledger); `BreadQueue` all day in a food dearth (starts at a third
  of the target missing, holds to a quarter), 5 to 10 long, slower service, the baker's "No more bread today" at the last
  loaf; `PartyPacks` animals carry the load the caravan's specialty names (grain: bags, raw materials: pack, luxuries:
  baskets, camels: heavy load or saddle b); `SettlementPeople` crowd budget scales with the town's people against the median
  town (square root, 0.6 to 1.4) and its event (trade fair 1.25, caravan season and mining boom 1.1).
- **Cut (cut list, in order of loss):** led animals for livestock caravans (a livestock or general caravan keeps the old mix
  by slot); extra animals for a caravan carrying a town's deficit goods (its cargo weight already sizes its train); village
  field workers by events (Drought, BadHarvest thin the fields): towns only for now; stalls from Living Economy's surplus
  (it lists only what a town is short of, so a heaped stall still comes from native supply over demand).
- **Playtest checklist line:** with Living Economy on, look at a grain, a luxury and a raw-materials caravan: the loads should
  read as bags, baskets and a pack. If the three look alike, the specialty shows only in animal count and weight.
- **Off line for the README:** `compat_living_economy=0` (Living Economy then runs as it is, the world shows native numbers).
