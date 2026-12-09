using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// While the player is inside an indoor pocket (tavern, hall, dungeon, house), the open world wears that interior
    /// scene's own atmosphere (its atmosphere.xml, packed as "A" rows): no sun, a dark sky, its fog and ambient, its fixed
    /// exposure, bloom and colour grade, its time of day, no rain, and the indoor flag the native LightCycle torches read.
    /// On the way out the world's live atmosphere block is put back as it was. Outdoor scenes (arena, port) keep the
    /// world's sky, as the campaign does for them.
    ///
    /// Everything goes through the plain live setters, which only write the scene's live atmosphere block
    /// (scene+0x33F0..0x3740) and bump its version (+0x3740). The renderer copies the block every frame, so the values
    /// show on the next frame; the version bump would also re-render the environment cubemaps from the whole open world
    /// (two ~270 ms frames), so the version is put back after the calls -- the day/night trick
    /// (tools/re/battle_deadlock_notes.md, "Day/night"). Reflections and ambient cubemaps therefore stay the world's;
    /// they are dimmed with the environment multiplier instead. Stream options (tests): "interiorlight=off",
    /// "interiorenvmap" (let the version bump through: re-render the cubemaps inside), "interiorenvmult=&lt;x&gt;".
    /// </summary>
    internal static class InteriorLighting
    {
        private const int Block = 0x33F0, BlockEnd = 0x3740, Version = 0x3740, IndoorFlag = 0x36F8;
        private const float DefaultEnvMultiplier = 0.25f;

        private static byte[] _world;          // the world's live atmosphere block, saved on entry
        private static int _worldGrade = -1;

        public static bool Active => _world != null;
        public static double LastApplyMs, LastRestoreMs;

        private static bool Off => NativeSettlementLoader.StreamOption("interiorlight=off");
        private static bool RefreshEnvmap => NativeSettlementLoader.StreamOption("interiorenvmap");

        private static IntPtr Ptr(Scene scene) => new IntPtr((long)scene.Pointer.ToUInt64());

        /// <summary>The interior's look, if it is an indoor scene. Called with the player already inside.</summary>
        public static void Apply(Scene scene, InteriorScene interior)
        {
            if (scene == null || !interior.IsIndoor || Off) return;
            var w = System.Diagnostics.Stopwatch.StartNew();
            IntPtr p = Ptr(scene);
            int version = Marshal.ReadInt32(p + Version);
            if (_world == null)
            {
                _world = new byte[BlockEnd - Block];
                Marshal.Copy(p + Block, _world, 0, _world.Length);
                _worldGrade = scene.GetSceneColorGradeIndex();
            }
            Dictionary<string, string> a = interior.Atmosphere;
            float F(string key, float def) => a.TryGetValue(key, out string s) && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
            Vec3 V(string key, Vec3 def)
            {
                if (!a.TryGetValue(key, out string s)) return def;
                string[] c = s.Split(',');
                return c.Length == 3 ? new Vec3(F2(c[0]), F2(c[1]), F2(c[2])) : def;
            }
            scene.TimeOfDay = F("time_of_day", 23f);
            Vec3 sun = V("sun_color", new Vec3(0.18f, 0.27f, 0.38f));
            scene.SetSun(ref sun, F("sun_altitude", 45f), F("sun_angle", 0f), F("sun_intesity", 0f));
            scene.SetSkyBrightness(F("sky_brightness", 0.001f));
            Vec3 fog = V("fog_color", Vec3.Zero);
            scene.SetFog(F("fog_density", 0f), ref fog, F("fog_falloff", 0f));
            scene.SetFogAdvanced(F("fog_falloff_offset", 0f), F("fog_falloff_minfog", 0f), F("fog_start_distance", 0f));
            Vec3 ambient = V("fog_ambient_color", new Vec3(0.03f, 0.03f, 0.05f));
            scene.SetFogAmbientColor(ref ambient);
            scene.SetMinExposure(F("min_exposure", -2f));
            scene.SetMaxExposure(F("max_exposure", -2f));
            scene.SetTargetExposure(F("target_exposure", -2f));
            scene.SetMiddleGray(F("middle_gray", 0.01f));
            scene.SetBloomStrength(F("bloom_strength", 0.9f));
            scene.SetBloomAmount(F("bloom_amount", 0.5f));
            scene.SetRainDensity(0f);
            scene.SetSnowDensity(0f);
            float mult = F2(NativeSettlementLoader.StreamOptionValue("interiorenvmult") ?? "", DefaultEnvMultiplier);
            if (!RefreshEnvmap) scene.SetEnvironmentMultiplier(true, mult * F("global_envmap_multiplier", 1f));
            if (a.TryGetValue("color_grade_name", out string grade) && grade.Length > 0) scene.SetSceneColorGrade(grade);
            Marshal.WriteByte(p + IndoorFlag, 1);
            if (!RefreshEnvmap) Marshal.WriteInt32(p + Version, version);
            ForceCopy(scene);
            // light_window_indoor: the outdoor probe grid out, the room's ambient in (Gameplay/World/PrtWindow).
            Gameplay.World.PrtWindow.EnterIndoor(scene, ambient.x, ambient.y, ambient.z);
            LastApplyMs = w.Elapsed.TotalMilliseconds;
            Log.Info($"interiors: {interior.Name} lighting on in {LastApplyMs:F2} ms (world colour grade {_worldGrade}{(RefreshEnvmap ? ", cubemaps re-rendered" : $", envmap x{mult:F2}")})");
        }

        /// <summary>The interior's look on a scene of its own (the live doorway's, PortalDoors view_scene=pocket): the same
        /// values as <see cref="Apply"/>, nothing saved or put back.</summary>
        public static void ApplyLook(Scene scene, InteriorScene interior)
        {
            if (scene == null || interior == null) return;
            Dictionary<string, string> a = interior.Atmosphere;
            float F(string key, float def) => a.TryGetValue(key, out string s) && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
            Vec3 V(string key, Vec3 def)
            {
                if (!a.TryGetValue(key, out string s)) return def;
                string[] c = s.Split(',');
                return c.Length == 3 ? new Vec3(F2(c[0]), F2(c[1]), F2(c[2])) : def;
            }
            scene.TimeOfDay = F("time_of_day", interior.IsIndoor ? 23f : 12f);
            Vec3 sun = V("sun_color", new Vec3(0.18f, 0.27f, 0.38f));
            scene.SetSun(ref sun, F("sun_altitude", 45f), F("sun_angle", 0f), F("sun_intesity", interior.IsIndoor ? 0f : 1f));
            scene.SetSkyBrightness(F("sky_brightness", interior.IsIndoor ? 0.001f : 1f));
            Vec3 fog = V("fog_color", Vec3.Zero);
            scene.SetFog(F("fog_density", 0f), ref fog, F("fog_falloff", 0f));
            Vec3 ambient = V("fog_ambient_color", new Vec3(0.03f, 0.03f, 0.05f));
            scene.SetFogAmbientColor(ref ambient);
            scene.SetMinExposure(F("min_exposure", -2f));
            scene.SetMaxExposure(F("max_exposure", -2f));
            scene.SetTargetExposure(F("target_exposure", -2f));
            scene.SetMiddleGray(F("middle_gray", 0.01f));
            scene.SetBloomStrength(F("bloom_strength", 0.9f));
            scene.SetBloomAmount(F("bloom_amount", 0.5f));
            scene.SetRainDensity(0f);
            scene.SetSnowDensity(0f);
            if (a.TryGetValue("color_grade_name", out string grade) && grade.Length > 0) scene.SetSceneColorGrade(grade);
            if (interior.IsIndoor) Marshal.WriteByte(Ptr(scene) + IndoorFlag, 1);
        }

        /// <summary>Puts the world's atmosphere back (no-op if no interior's is on).</summary>
        public static void Restore(Scene scene, bool refresh = true)
        {
            if (_world == null || scene == null) return;
            // The exit cut hides an environment refresh (envmap_refresh). Not for a room in its own building (InBuildings): the player
            // steps back where they stood, the probe has nothing new to see, and its two ~300 ms frames were look 2's tavern exit (perf).
            if (refresh) Gameplay.World.AtmosphereDirector.HiddenMoment("door");
            var w = System.Diagnostics.Stopwatch.StartNew();
            IntPtr p = Ptr(scene);
            int version = Marshal.ReadInt32(p + Version);
            Marshal.Copy(_world, 0, p + Block, _world.Length);
            scene.SetEnvironmentMultiplier(false, 1f);
            if (_worldGrade >= 0) scene.SetSceneColorGradeIndex(_worldGrade);
            if (!RefreshEnvmap) Marshal.WriteInt32(p + Version, version);
            else Marshal.WriteInt32(p + Version, version + 1);
            ForceCopy(scene);
            _world = null;
            Gameplay.World.PrtWindow.ExitIndoor(scene);
            LastRestoreMs = w.Elapsed.TotalMilliseconds;
            Log.Info($"interiors: world lighting back in {LastRestoreMs:F2} ms (colour grade {scene.GetSceneColorGradeIndex()})");
        }

        /// <summary>With the version put back the renderer would not copy the block (DAYNIGHT_SEASONS correction 1):
        /// force the copy (+0x3AA0 = -1) when atmo_forced_copy or the director is on.</summary>
        private static void ForceCopy(Scene scene)
        {
            if (BattleSettings.AtmosphereForcedCopy || BattleSettings.AtmosphereDirector)
                World.AtmosphereBlock.ForceCopy(scene, BattleSettings.AtmosphereKeepBits);
        }

        /// <summary>Mission end: forget the saved block (the scene is going).</summary>
        public static void Reset() => _world = null;

        private static bool _lightCyclePatched;

        /// <summary>LightCycle.OnInit: an interior's torches and candles always burn while its pieces are read and copied
        /// (NativeSettlementLoader.CopyingIndoorPiece) -- natively they burn because the interior scene is indoor.</summary>
        public static void PatchLightCycle()
        {
            if (_lightCyclePatched || GameplayHost.Harmony == null) return;
            _lightCyclePatched = true;
            try
            {
                var m = typeof(TaleWorlds.MountAndBlade.LightCycle).GetMethod("OnInit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                GameplayHost.Harmony.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(InteriorLighting).GetMethod(nameof(LightCyclePrefix), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)));
                GameplayHost.Patched.Add("LightCycle.OnInit (prefix, interiors)");
            }
            catch (System.Exception e)
            {
                GameplayHost.PatchFailures.Add("LightCycle.OnInit: " + e.Message);
                Log.Info("interiors: patching LightCycle.OnInit failed: " + e.Message);
            }
        }

        /// <summary>Also: not at all in a scene that is not the mission's own (the loaders' scratch scenes). By day it removes
        /// the torch's children (flame, light, sound emitter) from its scene; a scratch scene is never ticked, so they stay
        /// in its entity slots with a null scene, and the next piece read into it walks them in its script pass
        /// (0x1AA010 -> 0x3BE510: an ambient_sound_emitter's owner scene, null -> crash at 0x3BE6E9; towns run
        /// 20261020_125918, castle_N7). The copy in the world runs its own OnInit, natively, in a scene that frees them.</summary>
        private static bool LightCyclePrefix(TaleWorlds.MountAndBlade.LightCycle __instance)
        {
            if (NativeSettlementLoader.CopyingIndoorPiece) __instance.alwaysBurn = true;
            Scene own = TaleWorlds.MountAndBlade.Mission.Current?.Scene;
            Scene at = __instance.Scene;
            if (own != null && at != null && at.Pointer != own.Pointer) return false;   // a scratch scene: leave the torch whole
            if (Night.TownLights.Take(__instance)) return false;   // town_lights: the torch is kept and follows the sun (native would strip its fire by day)
            return true;
        }

        private static float F2(string s) => F2(s, 0f);

        private static float F2(string s, float def) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
    }
}
