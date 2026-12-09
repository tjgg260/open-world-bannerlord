using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// R-156 own_economy (owner R-134; switch own_economy, 0 while built; rules OwnEconomyRules): our standalone buildings feed
    /// their root settlement's native economy, one named line each in the native tooltip, read from the settlement ledger's
    /// hooks.tsv (ModuleData/cwe/ledger_&lt;scene&gt;/, LAND_MODEL L3, written by tools/world/ledger_l3.py):
    /// <list type="bullet">
    /// <item>mill / windmill: DefaultVillageProductionCalculatorModel.CalculateDailyProductionAmount (grain +8 %) and
    /// DefaultSettlementProsperityModel.CalculateHearthChange (+0.1) of its village;</item>
    /// <item>inn: CalculateProsperityChange (+0.4), DefaultSettlementTaxModel.CalculateTownTax (+15) and
    /// DefaultVolunteerModel.GetDailyVolunteerProductionProbability (+10 %) of its town;</item>
    /// <item>abbey, bath house: DefaultSettlementLoyaltyModel.CalculateLoyaltyChange of its town; the grange: its village's
    /// wool or olives.</item>
    /// </list>
    /// Every postfix only calls ExplainedNumber.Add / AddFactor (or multiplies the volunteer chance), never replaces the result,
    /// so AI Influence's postfixes on the prosperity and hearth models stack with ours (AIINFLUENCE_COMPAT.md row 20).
    /// A hook that requires not_raided is off while its root is raided, looted or besieged. The player meets each first in the
    /// world (the wheel and the millers, the stable yard, the monks); the tooltip line is the second place.
    /// </summary>
    public static class OwnEconomy
    {
        private static Dictionary<string, List<OwnEconomyRules.Hook>> _by;
        private static string _scene;
        private static readonly Dictionary<string, TextObject> Labels = new Dictionary<string, TextObject>(StringComparer.Ordinal);

        /// <summary>Tests: hook lines added since the game began, and how many hooks the ledger gave.</summary>
        public static int Applied { get; private set; }
        public static int Loaded { get; private set; }
        public static string LastError { get; private set; } = "";

        public static void Apply(Harmony h)
        {
            Patch(h, typeof(DefaultVillageProductionCalculatorModel), nameof(DefaultVillageProductionCalculatorModel.CalculateDailyProductionAmount), nameof(ProductionPostfix));
            Patch(h, typeof(DefaultSettlementProsperityModel), nameof(DefaultSettlementProsperityModel.CalculateHearthChange), nameof(HearthPostfix));
            Patch(h, typeof(DefaultSettlementProsperityModel), nameof(DefaultSettlementProsperityModel.CalculateProsperityChange), nameof(ProsperityPostfix));
            Patch(h, typeof(DefaultSettlementTaxModel), nameof(DefaultSettlementTaxModel.CalculateTownTax), nameof(TaxPostfix));
            Patch(h, typeof(DefaultSettlementLoyaltyModel), nameof(DefaultSettlementLoyaltyModel.CalculateLoyaltyChange), nameof(LoyaltyPostfix));
            Patch(h, typeof(DefaultVolunteerModel), nameof(DefaultVolunteerModel.GetDailyVolunteerProductionProbability), nameof(VolunteerPostfix));
        }

        private static void Patch(Harmony h, Type model, string method, string postfix)
        {
            string what = $"{model.Name}.{method}";
            try
            {
                h.Patch(AccessTools.Method(model, method), postfix: new HarmonyMethod(typeof(OwnEconomy), postfix));
                GameplayHost.Patched.Add($"{what} (postfix, own_economy)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{what} (own_economy)");
                Log.Info($"own economy: FAILED to patch {what}: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The hooks of the current world, read once per world (the first model call after a load).</summary>
        private static Dictionary<string, List<OwnEconomyRules.Hook>> Hooks()
        {
            string scene = LivingWorld.Scene;
            if (_by != null && _scene == scene) return _by;
            _scene = scene;
            try
            {
                string dir = System.IO.Path.Combine(ModulePaths.Data, "ModuleData", "cwe", $"ledger_{scene}");
                string hp = System.IO.Path.Combine(dir, "hooks.tsv"), bp = System.IO.Path.Combine(dir, "buildings.tsv");
                ISet<string> stood = System.IO.File.Exists(bp) ? OwnEconomyRules.Stood(System.IO.File.ReadAllLines(bp)) : null;
                List<OwnEconomyRules.Hook> hooks = System.IO.File.Exists(hp) ? OwnEconomyRules.Parse(System.IO.File.ReadAllLines(hp), stood)
                                                                             : new List<OwnEconomyRules.Hook>();
                Loaded = hooks.Count;
                _by = OwnEconomyRules.Index(hooks);
                Log.Info($"own economy: {hooks.Count} hooks from {hp}{(System.IO.File.Exists(hp) ? "" : " (no file)")}");
            }
            catch (Exception e)
            {
                LastError = $"{e.GetType().Name}: {e.Message}";
                Log.Info("own economy: hooks unread: " + LastError);
                _by = new Dictionary<string, List<OwnEconomyRules.Hook>>();
            }
            return _by;
        }

        private static bool For(string model, Settlement root, out List<OwnEconomyRules.Hook> hooks)
        {
            hooks = null;
            if (!BattleSettings.OwnEconomy || root == null) return false;
            return Hooks().TryGetValue(OwnEconomyRules.Key(model, root.StringId), out hooks);
        }

        private static bool Raided(Settlement s) =>
            s.IsUnderSiege || (s.IsVillage && s.Village != null && s.Village.VillageState != Village.VillageStates.Normal);

        private static TextObject Label(OwnEconomyRules.Hook h)
        {
            if (!Labels.TryGetValue(h.Label ?? "", out TextObject t)) Labels[h.Label ?? ""] = t = new TextObject("{=!}" + (h.Label ?? "Our building"));
            return t;
        }

        private static void AddAll(string model, Settlement root, ref ExplainedNumber result, string item)
        {
            if (!For(model, root, out List<OwnEconomyRules.Hook> hooks)) return;
            bool raided = Raided(root);
            for (int i = 0; i < hooks.Count; i++)
            {
                OwnEconomyRules.Hook h = hooks[i];
                if (!OwnEconomyRules.Acts(h, raided)) continue;
                if (item != null && !OwnEconomyRules.ItemMatches(h.Item, item)) continue;
                if (h.Factor) result.AddFactor(h.Amount, Label(h));
                else result.Add(h.Amount, Label(h));
                Applied++;
            }
        }

        // ---- the postfixes: each only adds to __result (stacks with other mods' postfixes)

        private static void ProductionPostfix(Village village, ItemObject item, ref ExplainedNumber __result)
        {
            try { if (village?.Settlement != null && item != null) AddAll(OwnEconomyRules.VillageProduction, village.Settlement, ref __result, item.StringId); }
            catch (Exception e) { LastError = e.Message; }
        }

        private static void HearthPostfix(Village village, ref ExplainedNumber __result)
        {
            try { AddAll(OwnEconomyRules.Hearth, village?.Settlement, ref __result, null); }
            catch (Exception e) { LastError = e.Message; }
        }

        private static void ProsperityPostfix(Town fortification, ref ExplainedNumber __result)
        {
            try { AddAll(OwnEconomyRules.Prosperity, fortification?.Settlement, ref __result, null); }
            catch (Exception e) { LastError = e.Message; }
        }

        private static void TaxPostfix(Town town, ref ExplainedNumber __result)
        {
            try { AddAll(OwnEconomyRules.TownTax, town?.Settlement, ref __result, null); }
            catch (Exception e) { LastError = e.Message; }
        }

        private static void LoyaltyPostfix(Town town, ref ExplainedNumber __result)
        {
            try { AddAll(OwnEconomyRules.Loyalty, town?.Settlement, ref __result, null); }
            catch (Exception e) { LastError = e.Message; }
        }

        private static void VolunteerPostfix(Settlement settlement, ref float __result)
        {
            try
            {
                if (!For(OwnEconomyRules.Volunteer, settlement, out List<OwnEconomyRules.Hook> hooks)) return;
                bool raided = Raided(settlement);
                for (int i = 0; i < hooks.Count; i++)
                    if (OwnEconomyRules.Acts(hooks[i], raided) && hooks[i].Factor) { __result *= 1f + hooks[i].Amount; Applied++; }
            }
            catch (Exception e) { LastError = e.Message; }
        }
    }
}
