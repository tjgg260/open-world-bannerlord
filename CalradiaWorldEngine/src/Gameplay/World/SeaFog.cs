using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Sea fog (battle_settings sea_fog): fog banks over the sea and the coast, thicker inside and around War Sails'
    /// campaign storms, and a morning mist lying on open water, all through the atmosphere director's own fog controls
    /// (Scene.SetFog: density at block+0x114, colour at block+0xF4, falloff at block+0x118 -- the fields the interpolated
    /// curves write each quarter second; the director calls <see cref="Apply"/> right after the curves and the land fog
    /// events, so the sea's fog is a blend from what the curves just wrote toward the fog wanted here).
    ///
    /// Where: once a second the campaign's terrain types are sampled at the player and on a ring of eight points
    /// sea_fog_probe_m out (the War Sails sea navmesh first, the land one for lakes and rivers): the share that is water is
    /// the "seaness" (open water 1, a beach ~0.5, inland 0). What:
    /// - fog banks: over open sea and the coast, by 2 km region and half-day (a deterministic roll, likelier in spring and
    ///   autumn and at dawn and dusk), density sea_fog_density, low falloff (it stands tall), eased in and out over ~20 s;
    /// - storms: within 1.5 effect radii of a War Sails storm (NavalDLCManager.StormManager), fog grows with its intensity
    ///   and nearness -- the bank the storm drags with it;
    /// - morning mist: from an hour before sunrise to three after, over water (rivers and lakes included), density
    ///   sea_mist_density with a high falloff (it lies low and burns off).
    /// - valley mist (valley_mist; R-121, tools/design/R121_LIGHT.md): at dawn the valley round the player fills with white
    ///   mist and the high ground stands clear of it, until it burns off two to three hours after sunrise. The shader's
    ///   fog is a true height fog (atmosphere_functions.rsh compute_volumetric_fog_amount integrates
    ///   exp(-falloff (z - offset)) along each view ray), so the mist is that fog with its height offset moved down to the
    ///   valley floor plus valley_mist_top_m and a steep falloff: thick below, gone a few metres above. The floor is the
    ///   lowest surface (ground, or water where there is water) on three rings 200-1000 m round the player; the land
    ///   round must rise above it (a valley, not a plain); still air only; a roll per 3 km and day (likelier in spring and
    ///   autumn). The offset goes to SceneLook (<see cref="SceneLook.MistOffset"/>), which owns that field.
    /// The land fog events (Gameplay/Weather/WeatherEffects) keep their own; the thicker of the two wins.
    /// </summary>
    public static class SeaFog
    {
        private const float RegionMetres = 2000f;
        private static float _sample = -1f, _seaness, _amountBank, _amountMist, _targetBank, _targetMist;
        private static float _amountValley, _targetValley, _floorWanted = float.NaN, _floor = float.NaN, _relief;
        private static readonly float[] Rings = { 200f, 500f, 1000f };
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static double _last;
        public static string Report { get; private set; } = "";

        /// <summary>The director's 4 Hz tick, after the curves and the land fog events.</summary>
        public static void Apply(Scene scene)
        {
            if ((!BattleSettings.SeaFog && !BattleSettings.ValleyMist) || scene == null || Campaign.Current == null) return;
            double now = Clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(1.0, now - _last);
            _last = now;
            if ((_sample -= dt) <= 0f)
            {
                _sample = 1f;
                try { Sample(); }
                catch (Exception e) { Log.Info($"sea fog: sample failed: {e.GetType().Name}: {e.Message}"); _sample = 30f; }
            }
            // Ease toward the targets (about 20 s); the valley floor more slowly (riding along a valley moves it).
            float k = 1f - (float)Math.Exp(-dt / 20f);
            _amountBank += (_targetBank - _amountBank) * k;
            _amountMist += (_targetMist - _amountMist) * k;
            _amountValley += (_targetValley - _amountValley) * k;
            if (!float.IsNaN(_floorWanted))
                _floor = float.IsNaN(_floor) ? _floorWanted : _floor + (_floorWanted - _floor) * (1f - (float)Math.Exp(-dt / 30f));
            float bank = _amountBank, mist = _amountMist, valley = float.IsNaN(_floor) ? 0f : _amountValley;
            IntPtr sceneAt = AtmosphereBlock.Ptr(scene);
            IntPtr block = sceneAt + AtmosphereBlock.Block;
            // The valley's height offset, handed to SceneLook (it writes scene+0x2D9C each tick; the shader adds block+0x2E4). The
            // amount (dawn x still air x the day's roll) only says how far in the mist is: from 5 % to 35 % it goes over to the mist's
            // own full form (L1b, 20261122_105033: at an amount of 0.33 the amount was the blend as well as the density, so the fog
            // moved a tenth of the way and no picture changed).
            float form = MBMath.ClampFloat((valley - 0.05f) / 0.30f, 0f, 1f);
            form = form * form * (3f - 2f * form);
            if (valley >= 0.01f)
            {
                SceneLook.MistOffset = _floor + BattleSettings.ValleyMistTopM - AtmosphereBlock.ReadFloat(block + 0x2E4);
                SceneLook.MistBlend = form;
            }
            else
            {
                SceneLook.MistBlend = 0f;
            }
            if (bank < 0.01f && mist < 0.01f && valley < 0.01f) return;
            float curveDensity = AtmosphereBlock.ReadFloat(block + 0x114);
            float curveFalloff = AtmosphereBlock.ReadFloat(block + 0x118);
            var curveColour = new Vec3(AtmosphereBlock.ReadFloat(block + 0xF4), AtmosphereBlock.ReadFloat(block + 0xF8), AtmosphereBlock.ReadFloat(block + 0xFC));
            float light = 1f - 0.85f * Weather.Darkness.Depth;
            var grey = new Vec3(0.60f, 0.65f, 0.70f) * light;
            // The bank and the mists as one fog: the strongest sets the falloff (a bank stands tall, a mist lies low, a
            // valley mist lies lowest).
            float wantDensity = Math.Max(Math.Max(BattleSettings.SeaFogDensity * bank, BattleSettings.SeaMistDensity * mist), BattleSettings.ValleyMistDensity * form);
            float wantFalloff = valley >= bank && valley >= mist ? BattleSettings.ValleyMistFalloff
                : bank >= mist ? BattleSettings.SeaFogFalloff : BattleSettings.SeaMistFalloff;
            float t = Math.Max(Math.Max(bank, mist), form);
            if (valley >= bank && valley >= mist) grey = new Vec3(0.74f, 0.76f, 0.80f) * light;   // (a valley mist reads whiter than a sea bank)
            float density = Math.Max(curveDensity, MBMath.Lerp(curveDensity, wantDensity, t));
            float falloff = MBMath.Lerp(curveFalloff, wantFalloff, t);
            Vec3 colour = Vec3.Lerp(curveColour, grey, t);
            scene.SetFog(density, ref colour, falloff);
        }

        private static void Sample()
        {
            Vec2 at = Agent.Main?.Position.AsVec2 ?? Vec2.Invalid;
            if (!at.IsValid) { _targetBank = _targetMist = 0f; return; }
            float probe = Math.Max(100f, BattleSettings.SeaFogProbeMetres);
            int water = Water(at) ? 2 : 0, total = 2;
            for (int i = 0; i < 8; i++)
            {
                float a = i * MathF.PI / 4f;
                if (Water(at + new Vec2(MathF.Cos(a), MathF.Sin(a)) * probe)) water++;
                total++;
            }
            _seaness = water / (float)total;
            WorldClock.Sky sky = WorldClock.Now();
            float halfDay = WorldClock.HalfDayHours(WorldClock.Latitude, sky.Declination);
            float sunrise = 12f - halfDay, sunset = 12f + halfDay, h = sky.Hour;
            // Fog banks over the sea and the coast: a roll per 2 km region and half-day.
            float bank = 0f;
            if (_seaness > 0.2f)
            {
                int rx = (int)Math.Floor(at.x / RegionMetres), ry = (int)Math.Floor(at.y / RegionMetres);
                int halfDays = (int)Math.Floor(CampaignTime.Now.ToHours / 12.0);
                uint hash = (uint)(rx * 73856093) ^ (uint)(ry * 19349663) ^ (uint)(halfDays * 83492791);
                float roll = (hash % 1000u) / 1000f;
                CampaignTime.Seasons season = CampaignTime.Now.GetSeasonOfYear;
                float chance = BattleSettings.SeaFogChance * (season == CampaignTime.Seasons.Spring || season == CampaignTime.Seasons.Autumn ? 1.5f : 1f);
                bool twilight = Math.Abs(h - sunrise) < 2f || Math.Abs(h - sunset) < 2f;
                if (twilight) chance *= 1.5f;
                if (roll < chance)
                {
                    float strength = 0.6f + 0.4f * ((hash >> 10) % 100u) / 100f;
                    bank = strength * MBMath.ClampFloat((_seaness - 0.2f) / 0.5f, 0f, 1f);
                }
            }
            // A War Sails storm drags its fog with it.
            bank = Math.Max(bank, StormFog(at));
            // Morning mist on water.
            float mist = 0f;
            if (_seaness > 0.3f && h > sunrise - 1f && h < sunrise + 3f)
            {
                float m = h < sunrise + 0.5f ? (h - (sunrise - 1f)) / 1.5f : 1f - (h - (sunrise + 0.5f)) / 2.5f;
                mist = MBMath.ClampFloat(m, 0f, 1f) * MBMath.ClampFloat((_seaness - 0.3f) / 0.4f, 0f, 1f);
            }
            _targetBank = BattleSettings.SeaFog ? MBMath.ClampFloat(bank, 0f, 1f) : 0f;
            _targetMist = BattleSettings.SeaFog ? MBMath.ClampFloat(mist, 0f, 1f) : 0f;
            _targetValley = Valley(at, h, sunrise, out float floor, out _relief);
            if (!float.IsNaN(floor)) _floorWanted = floor;
            Report = $"sea fog: seaness {_seaness:F2}, bank {_amountBank:F2} (to {_targetBank:F2}), mist {_amountMist:F2} (to {_targetMist:F2})"
                     + (BattleSettings.ValleyMist ? $"; valley mist {_amountValley:F2} (to {_targetValley:F2}), floor {_floor:F1} (to {_floorWanted:F1}), relief {_relief:F0} m, offset {SceneLook.MistOffset:F1} written" : "");
        }

        /// <summary>The valley mist's target (0..1) at dawn, and the valley floor: the lowest surface (ground, or the water
        /// where there is water) on three rings round the player; the relief is how far the land round rises above it.</summary>
        private static float Valley(Vec2 at, float h, float sunrise, out float floor, out float relief)
        {
            floor = float.NaN;
            relief = 0f;
            if (!BattleSettings.ValleyMist || h < sunrise - 1.5f || h > sunrise + 3.5f) return 0f;
            Scene scene = Mission.Current?.Scene;
            if (scene == null) return 0f;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int r = 0; r <= Rings.Length; r++)
            {
                int n = r == Rings.Length ? 1 : 12;
                for (int i = 0; i < n; i++)
                {
                    Vec2 p = r == Rings.Length ? at : at + new Vec2(MathF.Cos(i * MathF.PI / 6f + r * 0.26f), MathF.Sin(i * MathF.PI / 6f + r * 0.26f)) * Rings[r];
                    float z = scene.GetTerrainHeight(p, true), w = Naval.WorldWater.LevelAt(scene, p);
                    if (w > -1000f && w > z) z = w;   // (water: its surface is the floor, not the bed under it)
                    if (float.IsNaN(z) || z < -1000f) continue;
                    if (z < lo) lo = z;
                    if (z > hi) hi = z;
                }
            }
            if (lo == float.MaxValue) return 0f;
            floor = lo;
            relief = hi - lo;
            // Builds from an hour and a half before sunrise, thickest half an hour after it, gone three hours after that.
            float dawn = h < sunrise + 0.5f ? (h - (sunrise - 1.5f)) / 2f : 1f - (h - (sunrise + 0.5f)) / 3f;
            float shape = MBMath.ClampFloat((relief - 8f) / 25f, 0f, 1f);
            float wind = 0f;
            try { wind = scene.GetGlobalWindVelocity().Length; } catch (Exception) { }
            float still = MBMath.ClampFloat(1f - (wind - BattleSettings.ValleyMistWind) / 4f, 0f, 1f);
            // Not every dawn: a roll per 3 km region and day, likelier in spring and autumn, less in winter.
            int rx = (int)Math.Floor(at.x / 3000f), ry = (int)Math.Floor(at.y / 3000f), day = (int)Math.Floor(CampaignTime.Now.ToDays);
            uint hash = (uint)(rx * 73856093) ^ (uint)(ry * 19349663) ^ (uint)(day * 83492791) ^ 0x5BD1E995u;
            CampaignTime.Seasons season = CampaignTime.Now.GetSeasonOfYear;
            float chance = BattleSettings.ValleyMistChance * (season == CampaignTime.Seasons.Spring || season == CampaignTime.Seasons.Autumn ? 1.3f
                : season == CampaignTime.Seasons.Winter ? 0.7f : 1f);
            if ((hash % 1000u) / 1000f >= chance) return 0f;
            float strength = 0.7f + 0.3f * ((hash >> 10) % 100u) / 100f;
            return MBMath.ClampFloat(dawn, 0f, 1f) * shape * still * strength;
        }

        /// <summary>Within 1.5 effect radii of a War Sails campaign storm: its intensity times nearness (0..1).</summary>
        private static float StormFog(Vec2 sceneAt)
        {
            if (!Naval.NavalWorld.Enabled) return 0f;
            try
            {
                var storms = NavalDLC.NavalDLCManager.Instance?.StormManager?.SpawnedStorms;
                if (storms == null) return 0f;
                Vec2 at = MobileParty.MainParty?.Position.ToVec2() ?? LivingWorld.SceneToMap(sceneAt);
                float best = 0f;
                foreach (NavalDLC.Map.Storm s in storms)
                {
                    if (s == null || !s.IsActive || s.EffectRadius <= 0f) continue;
                    float r = s.EffectRadius * 1.5f;
                    float d = (s.CurrentPosition - at).Length;
                    if (d >= r) continue;
                    best = Math.Max(best, s.Intensity * (1f - d / r) * 1.3f);
                }
                return best;
            }
            catch (Exception) { return 0f; }
        }

        /// <summary>Open water at a scene position: the War Sails sea navmesh's terrain there, else the land navmesh's
        /// lakes and rivers.</summary>
        private static bool Water(Vec2 scenePos)
        {
            Vec2 map = LivingWorld.SceneToMap(scenePos);
            try
            {
                TerrainType sea = Campaign.Current.MapSceneWrapper.GetTerrainTypeAtPosition(new CampaignVec2(map, false));
                if (sea == TerrainType.OpenSea || sea == TerrainType.CoastalSea || sea == TerrainType.Water || sea == TerrainType.Lake) return true;
            }
            catch (Exception) { }
            try
            {
                TerrainType land = Campaign.Current.MapSceneWrapper.GetTerrainTypeAtPosition(new CampaignVec2(map, true));
                return land == TerrainType.Water || land == TerrainType.Lake || land == TerrainType.River || land == TerrainType.OpenSea || land == TerrainType.CoastalSea;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Mission start: nothing carried over from another world.</summary>
        public static void Reset()
        {
            _sample = -1f; _seaness = _amountBank = _amountMist = _targetBank = _targetMist = 0f;
            _amountValley = _targetValley = _relief = 0f;
            _floor = _floorWanted = float.NaN;
            SceneLook.MistBlend = 0f;
            _last = Clock.Elapsed.TotalSeconds;
            Report = "";
        }
    }
}
