using System;
using CalradiaWorldEngine.Gameplay.Survival;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Weather
{
    /// <summary>
    /// The campaign models weather and fatigue feed into (v1.5.5; War Sails' visibility and morale models wrap these
    /// Default ones through BaseModel, its sea speed model is separate):
    ///   DefaultPartySpeedCalculatingModel.CalculateFinalSpeed  mud (weather_effects), fatigue and hunger (fatigue);
    ///   DefaultPartyMoraleModel.GetEffectivePartyMorale        fatigue (fatigue);
    ///   DefaultMapVisibilityModel.GetPartySpottingRange        fog (weather_effects).
    /// Each a postfix adding a named line to the native ExplainedNumber (it shows in the party tooltips); each does
    /// nothing with its switch off.
    /// </summary>
    internal static class ModelPatches
    {
        public static void Apply(Harmony h)
        {
            Patch(h, AccessTools.Method(typeof(DefaultPartySpeedCalculatingModel), nameof(DefaultPartySpeedCalculatingModel.CalculateFinalSpeed)), nameof(SpeedPostfix));
            Patch(h, AccessTools.Method(typeof(DefaultPartyMoraleModel), nameof(DefaultPartyMoraleModel.GetEffectivePartyMorale)), nameof(MoralePostfix));
            Patch(h, AccessTools.Method(typeof(DefaultMapVisibilityModel), nameof(DefaultMapVisibilityModel.GetPartySpottingRange)), nameof(SpottingPostfix));
        }

        private static void Patch(Harmony h, System.Reflection.MethodBase target, string postfix)
        {
            string name = target == null ? postfix : $"{target.DeclaringType?.Name}.{target.Name}";
            try
            {
                if (target == null) throw new MissingMethodException(postfix);
                h.Patch(target, postfix: new HarmonyMethod(typeof(ModelPatches), postfix));
                GameplayHost.Patched.Add($"{name} (postfix)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
            }
        }

        private static readonly TextObject FloodText = new TextObject("{=cwe_flood_road}Road under flood water");
        private static readonly TextObject FatigueText = new TextObject("{=!}Fatigue");
        private static readonly TextObject HungerText = new TextObject("{=!}Horses short of fodder");

        private static void SpeedPostfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            try
            {
                if (mobileParty == null || mobileParty.IsCurrentlyAtSea) return;
                if (WeatherEffects.Enabled)
                {
                    float mud = WeatherEffects.MudPenalty(mobileParty);
                    if (mud > 0f) __result.AddFactor(-mud, WeatherEffects.MudText);
                    float pass = WeatherEffects.PassPenalty(mobileParty.Position.ToVec2());
                    if (pass > 0f) __result.AddFactor(-pass, WeatherEffects.PassText);
                    float flood = RiverFloods.PartyLoss(mobileParty.Position.ToVec2());
                    if (flood > 0f) __result.AddFactor(-flood, FloodText);
                }
                if (mobileParty == MobileParty.MainParty && SurvivalBehavior.Enabled)
                {
                    SurvivalBehavior s = SurvivalBehavior.Instance;
                    if (s != null && s.Fatigue > 0.5f) __result.AddFactor(-0.25f * s.Fatigue / 100f, FatigueText);
                    if (s != null && s.FodderDays > 0) __result.AddFactor(-0.05f * s.FodderDays, HungerText);
                }
            }
            catch (Exception)
            {
            }
        }

        private static void MoralePostfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            try
            {
                if (mobileParty != MobileParty.MainParty || !SurvivalBehavior.Enabled) return;
                SurvivalBehavior s = SurvivalBehavior.Instance;
                if (s != null && s.MoralePenalty > 0.05f) __result.Add(-s.MoralePenalty, FatigueText);
            }
            catch (Exception)
            {
            }
        }

        private static void SpottingPostfix(MobileParty party, ref ExplainedNumber __result)
        {
            try
            {
                if (!WeatherEffects.Enabled || party == null) return;
                float fog = WeatherEffects.FogAt(party.Position.ToVec2());
                if (fog > 0.01f) __result.AddFactor(-0.5f * fog, WeatherEffects.FogText);
            }
            catch (Exception)
            {
            }
        }
    }
}
