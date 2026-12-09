using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;

namespace CalradiaWorldEngine.Gameplay.Baggage
{
    /// <summary>
    /// A cut-off train (BaggageTrain.CutOff): the main party can't eat the food it carries. Native FoodConsumptionBehavior
    /// eats through MakeFoodConsumption (private), called from PartyConsumeFood; skipped for the main party while cut
    /// off, so its food percentage runs down and the native starving rules follow. Slaughtering livestock (which walks
    /// with the party) still happens natively.
    /// </summary>
    internal static class BaggagePatches
    {
        private static bool _applied;
        public static int MealsMissed { get; private set; }

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            var target = AccessTools.Method(typeof(FoodConsumptionBehavior), "MakeFoodConsumption");
            if (target == null) { Log.Info("baggage: FoodConsumptionBehavior.MakeFoodConsumption not found; not patched"); return; }
            try { h.Patch(target, prefix: new HarmonyMethod(typeof(BaggagePatches), nameof(MakeFoodConsumptionPrefix))); }
            catch (Exception e) { Log.Info("baggage: patching food consumption failed: " + e.Message); }
            var tick = AccessTools.Method(typeof(FoodConsumptionBehavior), "OnTick");
            if (tick != null)
            {
                try { h.Patch(tick, prefix: new HarmonyMethod(typeof(BaggagePatches), nameof(OnTickPrefix))); }
                catch (Exception e) { Log.Info("baggage: patching FoodConsumptionBehavior.OnTick failed: " + e.Message); }
            }
        }

        /// <summary>Native re-runs the meal on every roster change while starving (eat what just arrived). Cut off, nothing can be
        /// eaten: the re-run would only repeat the day's starvation penalty (-5 morale) and slaughter the next animal, change after change.</summary>
        private static bool OnTickPrefix() => !(BattleSettings.BaggageTrain && BaggageTrain.CutOff);

        private static bool MakeFoodConsumptionPrefix(MobileParty party)
        {
            if (!BattleSettings.BaggageTrain || !BaggageTrain.CutOff || party != MobileParty.MainParty) return true;
            MealsMissed++;
            return false;
        }
    }
}
