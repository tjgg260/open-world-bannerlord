using System;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One darkness for sight and for the sky (WISHLIST_WORLD D1, DAYNIGHT_SEASONS 2.5): stealth reads the director's
    /// sun and moon instead of Native's 02:00-22:00 switch.
    /// - Native: AlarmedBehaviorGroup.GetVisualFactor takes Scene.IsDayTime (floor(TimeOfDay) in 2..21) and passes
    ///   ambient 0.7 / sun-moon 1 by day, 0.2 / 0.15 by night to MBAgentVisuals.GetVisualStrengthOfAgentVisual, unless
    ///   the target stands in a StealthIndoorLightingArea, whose own pair is passed instead.
    /// - Here, a prefix on GetVisualStrengthOfAgentVisual replaces exactly Native's two day/night pairs (indoor areas pass
    ///   other values and are left alone) with the model's: ambient lerp(0.7, 0.2, darkness); sun-moon
    ///   lerp(1, night, darkness) where night = 0.08 for a moonless night up to 0.25 under a high full moon. Twilight
    ///   ramps instead of switching. The engine routine itself is unchanged.
    /// - Scene.IsDayTime in the open world answers "not dark" (sun above -6 degrees) from the same clock, for the other
    ///   readers (some may have the getter inlined; the stealth hook does not depend on it).
    /// battle_settings night_stealth=1, only while the director runs.
    /// </summary>
    internal static class NightLight
    {
        private static bool _applied;

        public static void Apply()
        {
            if (_applied || GameplayHost.Harmony == null) return;
            _applied = true;
            try
            {
                var m = AccessTools.Method(typeof(MBAgentVisuals), nameof(MBAgentVisuals.GetVisualStrengthOfAgentVisual));
                GameplayHost.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(NightLight), nameof(VisualPrefix)));
                var g = AccessTools.PropertyGetter(typeof(Scene), nameof(Scene.IsDayTime));
                GameplayHost.Harmony.Patch(g, prefix: new HarmonyMethod(typeof(NightLight), nameof(DayPrefix)));
                GameplayHost.Patched.Add("MBAgentVisuals.GetVisualStrengthOfAgentVisual, Scene.IsDayTime (prefixes, night light)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("night light: " + e.Message);
                Log.Info("night light: patching failed: " + e.Message);
            }
        }

        private static bool Active => BattleSettings.NightStealth && AtmosphereDirector.Current != null;

        /// <summary>The model's light for sight now: (ambient, sun-moon).</summary>
        public static (float Ambient, float SunMoon) Light(WorldClock.Sky s)
        {
            float n = s.Darkness;
            float moon = BattleSettings.Moon ? s.MoonIllumination * TaleWorlds.Library.MathF.Clamp(s.MoonElevation / 30f, 0f, 1f) : 0f;
            float night = 0.08f + 0.17f * moon;
            return (Lerp(0.7f, 0.2f, n), Lerp(1f, night, n));
        }

        private static void VisualPrefix(ref float ambientLightStrength, ref float sunMoonLightStrength)
        {
            if (!Active) return;
            bool nativeDay = ambientLightStrength == 0.7f && sunMoonLightStrength == 1f;
            bool nativeNight = ambientLightStrength == 0.2f && sunMoonLightStrength == 0.15f;
            if (!nativeDay && !nativeNight) return;   // a StealthIndoorLightingArea's own light
            (ambientLightStrength, sunMoonLightStrength) = Light(AtmosphereDirector.Current.Sky);
        }

        private static bool DayPrefix(Scene __instance, ref bool __result, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            if (!Active || Mission.Current?.Scene != __instance) return true;
            __result = !AtmosphereDirector.Current.Sky.Dark;
            return false;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    }
}
