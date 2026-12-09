using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Compat;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Routines;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.People;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// things_livingeconomy (compat_living_economy; tools/design/COMPAT_LIVING_ECONOMY.md section "Cost, risk, proof"). Launch on MiniHy with
    /// -ExtraModules BetterEconomy: "livingnew town_V1 1 play:things_livingeconomy realpace". Its pair is the same word without the mod
    /// (the bridge off: no Living Economy checks, the market, queue and crowd as native). Nothing is forced: the player stands in
    /// Sargot and the word records what Living Economy says about the town and what the world shows, and checks the two agree.
    /// Where no dearth happens to be on, the queue is reported and not judged (a test word must not force the step it proves).
    /// </summary>
    public partial class AutoTestPlay
    {
        private IEnumerable<float> ThingsLivingEconomy()
        {
            bool loaded = LivingEconomyBridge.Loaded;
            Record($"LE loaded {(loaded ? "yes" : "no (the pair's off arm)")}, compat {(BattleSettings.CompatLivingEconomy ? "on" : "off")}, " +
                   $"bridge {(LivingEconomyBridge.Active ? "active" : "off: " + LivingEconomyBridge.Why)}");
            if (loaded && BattleSettings.CompatLivingEconomy) Check(LivingEconomyBridge.Active, $"the bridge found every Living Economy member it reads ({LivingEconomyBridge.Why})");
            SettlementPresence presence = SettlementPresence.Instance;
            Settlement home = Settlement.Find("town_V1");
            Check(presence != null && home != null, $"settlement presence {(presence != null ? "up" : "MISSING")}, Sargot {(home != null ? "found" : "MISSING")}");
            if (presence == null || home == null) yield break;
            RealTimePacing.Override = true;
            try
            {
                // 1. What Living Economy says, town by town (no visit needed).
                if (LivingEconomyBridge.Active)
                {
                    int towns = 0, withFood = 0, readable = 0;
                    float worst = 0f;
                    string worstTown = "";
                    foreach (Settlement s in Settlement.All.Where(x => x.IsTown))
                    {
                        towns++;
                        if (!LivingEconomyBridge.TryFoodSeverity(s, out float sev)) continue;
                        readable++;
                        if (sev > 0f) withFood++;
                        if (sev > worst) { worst = sev; worstTown = s.Name.ToString(); }
                    }
                    Record($"LE: {readable}/{towns} towns read, {withFood} short of some food, worst {worst:P0} at {(worstTown == "" ? "none" : worstTown)}");
                    Check(readable > 0, "Living Economy's deficits could be read for at least one town");
                    int caravans = 0, known = 0;
                    var bySpec = new SortedDictionary<int, int>();
                    foreach (MobileParty p in MobileParty.All.Where(x => x.IsCaravan && x.IsActive))
                    {
                        caravans++;
                        int spec = LivingEconomyBridge.SpecialtyOf(p);
                        if (spec < 0) continue;
                        known++;
                        bySpec[spec] = bySpec.TryGetValue(spec, out int n) ? n + 1 : 1;
                    }
                    Record($"LE: {known}/{caravans} caravans have a specialty ({string.Join(", ", bySpec.Select(kv => $"{kv.Key}x{kv.Value}"))})");
                    Check(caravans == 0 || known > 0, "Living Economy knows at least one caravan's specialty");
                }
                Record($"own_economy under Living Economy: {CalradiaWorldEngine.Gameplay.World.OwnEconomy.Applied} hook lines applied of {CalradiaWorldEngine.Gameplay.World.OwnEconomy.Loaded} hooks, error '{CalradiaWorldEngine.Gameplay.World.OwnEconomy.LastError}'");
                Check(string.IsNullOrEmpty(CalradiaWorldEngine.Gameplay.World.OwnEconomy.LastError), "own_economy reports no error beside Living Economy");

                // 2. In Sargot: what the stalls show against what Living Economy counts, the queue, the square.
                GoHome();
                yield return 3f;
                presence.GateOf(home, out Vec2 centre, out Vec2 gate);
                _world.MainAgent.TeleportToPosition(Ground(centre));
                for (int i = 0; i < 40 && presence.Inside != home; i++) yield return 0.5f;
                Check(presence.Inside == home, $"inside Sargot ({presence.LastRefusal})");
                if (presence.Inside != home) yield break;
                yield return 6f;   // (MarketLook builds its props and reads every two seconds)
                MarketLook market = MarketLook.Instance;
                Record($"market: {market?.Considered ?? 0} goods considered, {market?.Hidden ?? 0} hidden");
                if (LivingEconomyBridge.Active && market != null)
                {
                    int agree = 0, differ = 0;
                    foreach (ItemCategory c in new[] { DefaultItemCategories.Grain, DefaultItemCategories.Meat, DefaultItemCategories.Fish, DefaultItemCategories.Cheese,
                                                      DefaultItemCategories.Cloth, DefaultItemCategories.Salt, DefaultItemCategories.Wood, DefaultItemCategories.Tools })
                    {
                        if (!LivingEconomyBridge.TryRatio(home, c, out float le)) continue;
                        float shown = MarketLook.Ratio(home, c);
                        if (Math.Abs(shown - le) < 1e-4f) agree++; else differ++;
                        Record($"  {c.GetName()}: Living Economy stock/target {le:F2}, the stall uses {shown:F2}");
                    }
                    Check(differ == 0, $"every category Living Economy counts short shows its number on the stalls ({agree} agree, {differ} differ)");
                }
                if (LivingEconomyBridge.TryFoodSeverity(home, out float food))
                {
                    bool dearth = LivingEconomyRules.Dearth(food, false);
                    float hour = WorkCalendar.Hour;
                    Record($"bread: food short by {food:P0}, dearth {(dearth ? "ON" : "off")}, hour {hour:F1}, queue {(BreadQueue.Instance?.State ?? "none")} {BreadQueue.Instance?.Queued ?? 0} / {BreadQueue.Instance?.LineLength ?? 0}");
                    if (dearth && hour >= 5.5f && hour < LivingEconomyRules.DearthCloseHour)
                    {
                        for (int i = 0; i < 60 && (BreadQueue.Instance?.Queued ?? 0) == 0; i++) yield return 2f;
                        Check((BreadQueue.Instance?.Queued ?? 0) > 0, $"the dearth queue forms at the baker's ({BreadQueue.Instance?.Queued ?? 0} standing, {BreadQueue.Instance?.LineLength ?? 0} wanted)");
                    }
                    else Record("bread: no dearth to judge in Sargot at this hour; the queue is not judged");
                }
                SettlementPeople people = SettlementPeople.Instance;
                if (people != null)
                {
                    Record($"square: crowd scale {people.BudgetCrowd:F2}, native strollers {people.BudgetReference}, extras {people.BudgetExtras}, sent home {people.BudgetDisplaced}");
                    Check(people.BudgetCrowd >= LivingEconomyRules.CrowdMin - 1e-4f && people.BudgetCrowd <= LivingEconomyRules.CrowdEventMax + 1e-4f, "the crowd scale is inside 0.6..1.5");
                }
                Check(WorldRunning(), "living economy: world running");
            }
            finally
            {
                RealTimePacing.Override = false;
            }
        }
    }
}
