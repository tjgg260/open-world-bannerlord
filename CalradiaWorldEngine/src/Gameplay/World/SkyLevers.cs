using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Cloud shadows over the countryside (tools/design/LOOKS_AT_60.md row 3; battle_settings cloud_shadows). The engine
    /// draws them from six block fields the interpolated curves write every quarter second -- read from the evaluator
    /// 0x421330, each store paired with the name global its curve lookup used (static initialisers 0x1D930..0x1DB60):
    /// block+0x2F0 amount, +0x2F4 contrast, +0x2F8 begin height, +0x2FC end height, +0x300 scale, +0x304 speed (no dirty
    /// bit: the director's forced render copy carries them). Native's rain and snow files run them (wet, semi_rainy,
    /// dense_rainy: amount 1, contrast 0.3-1.4, scale 0.2-0.71, speed 0.11-0.2); the fair-weather culture files hold them
    /// at 0. Here a fair sky gets them by a cloudiness roll per 4 km region and half-day (clear, scattered or broken),
    /// eased over a minute; a weather file's own stronger values always win. Applied by the director right after the curves.
    /// </summary>
    public static class CloudShadows
    {
        public const int Amount = 0x2F0, Contrast = 0x2F4, BeginHeight = 0x2F8, EndHeight = 0x2FC, Scale = 0x300, Speed = 0x304;
        private static float _cloudiness = -1f, _target;
        private static float _sample;
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static double _last;
        private static string _amountReport = "", _heightReport = "";
        public static string Report => _amountReport + _heightReport;
        /// <summary>frameab "cloud shadows full": true = a broken sky at once (cloudiness 1), false = off (the curves' own
        /// values come back on their next evaluation), null = the roll.</summary>
        public static bool? Force;

        public static void Reset() { _cloudiness = -1f; _target = 0f; _sample = 0f; _last = Clock.Elapsed.TotalSeconds; _amountReport = _heightReport = ""; _levels = null; _lastBegin = _lastEnd = float.NaN; _lastOffset = 0f; }

        public static void Apply(Scene scene)
        {
            Amounts(scene);
            TownHeights(scene);
        }

        /// <summary>cloud_scroll_fixed: every frame, after whatever wrote the block, the cloud shadows' scale and speed put back to
        /// the fixed pair (the director's forced render copy carries them; no dirty bit).</summary>
        public static void HoldScroll(Scene scene)
        {
            if (!BattleSettings.CloudScrollFixed || scene == null) return;
            IntPtr block = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            float s = BattleSettings.CloudScrollScale, v = BattleSettings.CloudScrollSpeed;
            if (AtmosphereBlock.ReadFloat(block + Scale) != s) AtmosphereBlock.WriteFloat(block + Scale, s);
            if (AtmosphereBlock.ReadFloat(block + Speed) != v) AtmosphereBlock.WriteFloat(block + Speed, v);
        }

        private static void Amounts(Scene scene)
        {
            // atmo_cloud_shadow_amount >= 0: that amount over whatever the sky wrote, a diagnostic for the missing direct
            // sun in Sargot's market (tools/re/SUN_SHADOW.md: the shader multiplies every pixel's sun by the cloud shadow).
            float forced = BattleSettings.AtmoCloudShadowAmount;
            if (forced >= 0f && scene != null)
            {
                AtmosphereBlock.WriteFloat(AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block + Amount, forced);
                _amountReport = $"cloud shadows: forced to {forced:F2} (atmo_cloud_shadow_amount)";
                return;
            }
            if (!BattleSettings.CloudShadows || scene == null) return;
            if (Force == false)
            {
                // Forced off (frameab hidden half): nothing written, so the curves' own values stand (their evaluation
                // just before this rewrote the block). The line says so: it used to keep the forced half's text (perf
                // run 20261026_114545 read every later hidden half as still on).
                IntPtr b0 = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
                _cloudiness = -1f;
                _amountReport = $"cloud shadows: forced off, the curve's own amount {AtmosphereBlock.ReadFloat(b0 + Amount):F2} stands";
                return;
            }
            double now = Clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(1.0, now - _last);
            _last = now;
            if ((_sample -= dt) <= 0f) { _sample = 5f; _target = Roll(); }
            // Native's photo preset carries its own cloud shadows (0.6 at 9:00, none at 18:00, contrast 3): left as written.
            if (CultureAtmospheres.PhotoActive && Force != true)
            {
                IntPtr pb = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
                _amountReport = $"cloud shadows: the photo preset's own ({AtmosphereBlock.ReadFloat(pb + Amount):F2}, scale {AtmosphereBlock.ReadFloat(pb + Scale):F3}, speed {AtmosphereBlock.ReadFloat(pb + Speed):F4})";
                return;
            }
            if (Force == true) _target = _cloudiness = 1f;
            if (_cloudiness < 0f) _cloudiness = _target;
            _cloudiness += (_target - _cloudiness) * (1f - (float)Math.Exp(-dt / 60f));
            IntPtr block = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            float curve = AtmosphereBlock.ReadFloat(block + Amount);
            float want = _cloudiness * BattleSettings.CloudShadowMax;
            _amountReport = $"cloud shadows: cloudiness {_cloudiness:F2} (to {_target:F2}), curve amount {curve:F2}, kept (the curve's is stronger)";
            if (want <= curve + 0.01f) return;   // the weather file's own (rain: 1) is stronger
            // From a fair sky's zeros to native's rain-file shape, softer: lighter contrast, wider, slow.
            float k = curve < 0.01f ? 1f : Math.Min(1f, (want - curve) / Math.Max(0.01f, want));
            AtmosphereBlock.WriteFloat(block + Amount, want);
            AtmosphereBlock.WriteFloat(block + Contrast, MBMath.Lerp(AtmosphereBlock.ReadFloat(block + Contrast), 0.8f, k));
            AtmosphereBlock.WriteFloat(block + Scale, MBMath.Lerp(AtmosphereBlock.ReadFloat(block + Scale), 0.55f, k));
            AtmosphereBlock.WriteFloat(block + Speed, MBMath.Lerp(AtmosphereBlock.ReadFloat(block + Speed), 0.12f, k));
            if (AtmosphereBlock.ReadFloat(block + EndHeight) < 100f) AtmosphereBlock.WriteFloat(block + EndHeight, 1000f);
            // What the block now holds (the director commits it to the render copy every frame): the curve's own amount
            // is 0 in a fair-weather file, so the written one is the check (perf run 2026-10-26 read only the first).
            _amountReport = $"cloud shadows: cloudiness {_cloudiness:F2} (to {_target:F2}), curve amount {curve:F2} -> written {AtmosphereBlock.ReadFloat(block + Amount):F2} " +
                     $"(contrast {AtmosphereBlock.ReadFloat(block + Contrast):F2}, scale {AtmosphereBlock.ReadFloat(block + Scale):F2}, speed {AtmosphereBlock.ReadFloat(block + Speed):F2}, " +
                     $"heights {AtmosphereBlock.ReadFloat(block + BeginHeight):F0}-{AtmosphereBlock.ReadFloat(block + EndHeight):F0})";
        }


        /// <summary>cloud_shadow_town_height: the shader fades the cloud shadow out with height, by (z - begin) / (end - begin)
        /// (shadow_functions.rsh compute_cloud_shadow_at). A native town's scene sits at its own height (Sargot's at z 312-392,
        /// 31-39 % faded under the photo preset's 0-1000 m) and ours at the world's (53-133 m, 5-13 %). Inside a settlement's
        /// ring both heights move by its dz (world z - native scene z), eased in over atmo_native_fade_m outside the ring, so
        /// the town fades as its native scene does. dz: the builder's column 16 of native_settlements_&lt;world&gt;.tsv, or the
        /// pair harness's pair_frames.tsv on a world built before it (tools/re/SUN_SHADOW.md).</summary>
        private static void TownHeights(Scene scene)
        {
            if (!BattleSettings.CloudShadowTownHeight || scene == null) { _heightReport = ""; return; }
            IntPtr block = AtmosphereBlock.Ptr(scene);
            if (block == IntPtr.Zero) return;
            block += AtmosphereBlock.Block;
            float begin = AtmosphereBlock.ReadFloat(block + BeginHeight), end = AtmosphereBlock.ReadFloat(block + EndHeight);
            // Heights nobody rewrote since our last write (the curves write all six fields at each evaluation) still carry
            // our offset: take it off before the new one goes on.
            if (begin == _lastBegin && end == _lastEnd) { begin -= _lastOffset; end -= _lastOffset; }
            if (_levels == null) _levels = Levels();
            Vec2 eye = scene.LastFinalRenderCameraPosition.AsVec2;
            float fade = Math.Max(20f, BattleSettings.AtmoNativeFadeMetres), best = 0f, offset = 0f;
            string id = null;
            foreach ((string Id, Vec2 At, float Outer, float Dz) l in _levels)
            {
                float d = (l.At - eye).Length - l.Outer;
                if (d >= fade) continue;
                float w = MathF.Clamp(1f - d / fade, 0f, 1f);
                if (w > best) { best = w; offset = w * l.Dz; id = l.Id; }
            }
            _lastOffset = offset; _lastBegin = begin + offset; _lastEnd = end + offset;
            AtmosphereBlock.WriteFloat(block + BeginHeight, _lastBegin);
            AtmosphereBlock.WriteFloat(block + EndHeight, _lastEnd);
            _heightReport = id != null ? $"; heights {begin:F0}-{end:F0} moved {offset:F0} m by {id}'s level (weight {best:F2})"
                                       : $"; heights {begin:F0}-{end:F0} (no settlement ring; {_levels.Length} levels known)";
        }

        private static float _lastOffset, _lastBegin = float.NaN, _lastEnd = float.NaN;
        private static (string Id, Vec2 At, float Outer, float Dz)[] _levels;

        private static (string Id, Vec2 At, float Outer, float Dz)[] Levels()
        {
            var list = new System.Collections.Generic.List<(string, Vec2, float, float)>();
            System.Collections.Generic.Dictionary<string, AutoTestPair.Frame> frames = null;
            foreach ((string Id, Vec2 Centre, float Outer, float Dz) s in NativeSettlementLoader.SettlementLevels())
            {
                float dz = s.Dz;
                if (float.IsNaN(dz))
                {
                    if (frames == null)
                    {
                        try { frames = AutoTestPair.Frames(); }
                        catch (Exception) { frames = new System.Collections.Generic.Dictionary<string, AutoTestPair.Frame>(); }
                    }
                    if (frames.TryGetValue(s.Id, out AutoTestPair.Frame f)) dz = f.Dz;
                }
                if (!float.IsNaN(dz)) list.Add((s.Id, s.Centre, s.Outer, dz));
            }
            return list.ToArray();
        }

        /// <summary>Clear (0), scattered (0.3-0.6) or broken (0.65-0.9) by 4 km region and half-day; overcast in rain and snow.</summary>
        private static float Roll()
        {
            if (WorldWeather.Current != WorldWeather.Kind.Clear) return 1f;
            Vec2 at = Agent.Main?.Position.AsVec2 ?? Vec2.Invalid;
            if (!at.IsValid || Campaign.Current == null) return 0f;
            int rx = (int)Math.Floor(at.x / 4000f), ry = (int)Math.Floor(at.y / 4000f);
            int halfDays = (int)Math.Floor(CampaignTime.Now.ToHours / 12.0);
            uint h = (uint)(rx * 92837111) ^ (uint)(ry * 689287499) ^ (uint)(halfDays * 283923481);
            float roll = (h % 1000u) / 1000f, frac = ((h >> 11) % 100u) / 100f;
            if (roll < 0.30f) return 0f;
            if (roll < 0.80f) return 0.3f + 0.3f * frac;
            return 0.65f + 0.25f * frac;
        }
    }

    /// <summary>
    /// Wind with the weather (LOOKS_AT_60.md row 6; battle_settings weather_wind). The scene's two winds, both captured once
    /// the world has settled: the velocity (what sails, cloth and physics read: SetGlobalWindVelocity) and the strength
    /// vector (the visible wind: native's conversations raise it together with the water strength, SandBox
    /// ConversationMissionLogic). Each quarter second both become the world's own, eased toward the nearest settlement's
    /// own wind over its ring (SceneLook), times the weather (clear 1, light rain 1.4, snow 1.3, heavy rain 2, storm and
    /// blizzard 2.4) times the hour (calm at dawn, freshest in the afternoon) times a slow gust. A War Sails storm's
    /// wind (the naval lane's SeaWeather) and the player aboard a ship leave the winds to the naval lane.
    /// </summary>
    public static class WeatherWind
    {
        private static Vec2 _baseVelocity = Vec2.Invalid, _baseStrength = Vec2.Invalid, _lastVelocity = Vec2.Invalid;
        private static float _factor = 1f, _settle, _turnSum, _turnMax, _reportAt = 10f;
        private static int _turnWrites;
        /// <summary>frameab "storm wind": true = storm strength at once (x2.4 before the hour and gusts), false = the
        /// world's own wind put back and left alone, null = the weather.</summary>
        public static bool? Force;
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static double _last;
        public static string Report { get; private set; } = "";

        public static void Reset() { _baseVelocity = _baseStrength = _lastVelocity = Vec2.Invalid; _factor = 1f; _settle = 6f; _last = Clock.Elapsed.TotalSeconds; Report = ""; }

        public static void Apply(Scene scene, WorldClock.Sky sky)
        {
            if (!BattleSettings.WeatherWind || scene == null) return;
            double now = Clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(1.0, now - _last);
            _last = now;
            if ((_settle -= dt) > 0f) return;   // NavalWorldLogic sets the scene's wind at its start: take ours after it
            if (!_baseVelocity.IsValid) { _baseVelocity = scene.GetGlobalWindVelocity(); _baseStrength = scene.GetGlobalWindStrengthVector(); }
            if (NavalOwnsWind()) return;
            if (Force == false)
            {
                if (_lastVelocity.IsValid)
                {
                    scene.SetGlobalWindVelocity(in _baseVelocity);
                    if (_baseStrength.IsValid) scene.SetGlobalWindStrengthVector(in _baseStrength);
                    _lastVelocity = Vec2.Invalid;
                }
                _factor = 1f;
                Report = $"wind: forced off, the world's own {scene.GetGlobalWindVelocity().Length:F1} m/s (base {_baseVelocity.Length:F1})";
                return;
            }
            float target = Force == true ? 2.4f : WeatherFactor() * HourFactor(sky.Hour);
            _factor = Force == true ? target : _factor + (target - _factor) * (1f - (float)Math.Exp(-dt / 20f));
            float t = (float)now;
            float gust = 1f + BattleSettings.WindGust * (0.6f * MathF.Sin(t * 2f * MathF.PI / 11f) + 0.4f * MathF.Sin(t * 2f * MathF.PI / 27f + 1.3f));
            float k = _factor * gust;
            Vec2 baseVel = _baseVelocity;
            if (!AboardShip() && SceneLook.TownWind.IsValid && SceneLook.TownBlend > 0f) baseVel = Vec2.Lerp(_baseVelocity, SceneLook.TownWind, SceneLook.TownBlend);
            if (BattleSettings.WindFixedDirection && _baseVelocity.LengthSquared > 1e-6f) baseVel = _baseVelocity * (baseVel.Length / _baseVelocity.Length);
            Vec2 vel = baseVel * k;
            if (!_lastVelocity.IsValid || (vel - _lastVelocity).LengthSquared > 1e-4f)
            {
                // How far the written wind turned (the cloud shadows' scroll swings with it): the report's turn figures.
                if (_lastVelocity.IsValid && _lastVelocity.LengthSquared > 1e-6f && vel.LengthSquared > 1e-6f)
                {
                    float turn = Math.Abs(MBMath.ToDegrees(MBMath.WrapAngle(MathF.Atan2(vel.y, vel.x) - MathF.Atan2(_lastVelocity.y, _lastVelocity.x))));
                    _turnMax = Math.Max(_turnMax, turn); _turnSum += turn; if (turn > 0.01f) _turnWrites++;
                }
                scene.SetGlobalWindVelocity(in vel);
                if (_baseStrength.IsValid && _baseStrength.LengthSquared > 1e-6f)
                {
                    Vec2 str = _baseStrength * Math.Min(BattleSettings.WindStrengthMax, k);
                    scene.SetGlobalWindStrengthVector(in str);
                }
                _lastVelocity = vel;
            }
            Report = $"wind: x{_factor:F2} (weather and hour), gust x{gust:F2}, {vel.Length:F1} m/s at {MBMath.ToDegrees(MathF.Atan2(vel.y, vel.x)):F1} deg; " +
                     $"turned {_turnSum:F2} deg in {_turnWrites} writes since the last report (largest {_turnMax:F3})";
            if ((_reportAt -= dt) <= 0f) { _reportAt = 10f; _turnSum = _turnMax = 0f; _turnWrites = 0; }
        }

        /// <summary>A War Sails storm owns the wind (Naval/SeaWeather). Aboard, the ship's wind used to be left at whatever was
        /// last written: a harbour's or a tile's light air (SceneLook) stayed in the sails for the whole voyage. Now the
        /// weather goes on writing it, from the world's own wind (<see cref="AboardShip"/>).</summary>
        private static bool NavalOwnsWind()
        {
            try
            {
                return (Mission.Current?.GetMissionBehavior<Naval.SeaWeather>()?.Storminess ?? 0f) > 0.05f;
            }
            catch (Exception) { return false; }
        }

        private static bool AboardShip()
        {
            try
            {
                Agent me = Agent.Main;
                return me != null && Naval.NavalWorld.Enabled && Naval.NavalWorldLogic.OnShipOrInSeaBattle(me);
            }
            catch (Exception) { return false; }
        }

        private static float WeatherFactor()
        {
            switch (CultureAtmospheres.Event)
            {
                case MapWeatherModel.WeatherEvent.LightRain: return 1.4f;
                case MapWeatherModel.WeatherEvent.HeavyRain: return 2.0f;
                case MapWeatherModel.WeatherEvent.Storm: return 2.4f;
                case MapWeatherModel.WeatherEvent.Snowy: return 1.3f;
                case MapWeatherModel.WeatherEvent.Blizzard: return 2.4f;
                default: return WorldWeather.Current == WorldWeather.Kind.Clear ? 1f : 1.5f;
            }
        }

        /// <summary>Calm at dawn (0.6), freshening to the afternoon (1.15), easing in the evening (0.85).</summary>
        private static float HourFactor(float h)
        {
            if (h < 6f) return MBMath.Lerp(0.7f, 0.6f, h / 6f);
            if (h < 15f) return MBMath.Lerp(0.6f, 1.15f, (h - 6f) / 9f);
            if (h < 21f) return MBMath.Lerp(1.15f, 0.85f, (h - 15f) / 6f);
            return MBMath.Lerp(0.85f, 0.7f, (h - 21f) / 3f);
        }
    }

    /// <summary>
    /// Sun shafts through forest at a low sun (LOOKS_AT_60.md row 8; battle_settings sun_shaft_boost). The curves write the
    /// shaft intensity to block+0x1DC (scene+0x35CC; the evaluator's store paired with the "Sun#sun_shafts_intesity"
    /// global; Scene.SetSunShaftStrength writes the same field through 0x4C27F0). With the sun 1-30 degrees up, a fair or
    /// scattered sky, and forest around the player (the campaign's terrain), the curve's value is lifted by up to
    /// sun_shaft_boost; it eases in and out over ~10 s. The shafts themselves are native's (postfx_sunshafts, on at Max).
    /// </summary>
    public static class SunShafts
    {
        public const int Field = 0x1DC;
        private static float _forest, _boost = 1f, _sample, _curve = -1f, _written = -1f;
        /// <summary>frameab "sun shafts boosted": true = the full boost at once (wherever and whenever), false = the
        /// curve's own, null = forest and a low sun.</summary>
        public static bool? Force;
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static double _last;
        public static string Report { get; private set; } = "";

        public static void Reset() { _forest = 0f; _boost = 1f; _sample = 0f; _curve = _written = -1f; _last = Clock.Elapsed.TotalSeconds; Report = ""; }

        public static void Apply(Scene scene, WorldClock.Sky sky)
        {
            if (!BattleSettings.SunShaftBoostOn || scene == null) return;
            double now = Clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(1.0, now - _last);
            _last = now;
            if ((_sample -= dt) <= 0f) { _sample = 2f; _forest = ForestAround(); }
            // A low sun: full from 5 to 15 degrees, easing to nothing at 1 and at 30 (a summer 07:00 sun is ~22 degrees up:
            // 2-20 left it out, perf run 2026-10-26).
            float el = sky.SunElevation;
            float low = el <= 1f || el >= 30f ? 0f : el < 5f ? (el - 1f) / 4f : el <= 15f ? 1f : (30f - el) / 15f;
            float clear = WorldWeather.Current == WorldWeather.Kind.Clear ? 1f : 0.2f;
            float max = Math.Max(1f, BattleSettings.SunShaftBoost);
            float target = Force == true ? max : Force == false ? 1f : 1f + (max - 1f) * low * _forest * clear;
            _boost = Force != null ? target : _boost + (target - _boost) * (1f - (float)Math.Exp(-dt / 10f));
            // The curve's own value: the field, unless it still holds what we wrote (no curve evaluation since).
            IntPtr block = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            float field = AtmosphereBlock.ReadFloat(block + Field);
            if (_written < 0f || Math.Abs(field - _written) > 1e-5f) _curve = field;
            Report = $"sun shafts: x{_boost:F2} (forest {_forest:F2}, low sun {low:F2}, curve {_curve:F2})";
            if (_boost <= 1.01f)
            {
                if (_written >= 0f) { scene.SetSunShaftStrength(_curve); _written = -1f; }
                return;
            }
            _written = _curve * _boost;
            scene.SetSunShaftStrength(_written);
        }

        /// <summary>Share of forest at the player and 60 m around (the campaign's terrain types, land navmesh).</summary>
        private static float ForestAround()
        {
            Vec2 at = Agent.Main?.Position.AsVec2 ?? Vec2.Invalid;
            if (!at.IsValid || Campaign.Current == null) return 0f;
            int forest = 0, n = 0;
            for (int i = -1; i < 8; i++)
            {
                Vec2 p = i < 0 ? at : at + new Vec2(MathF.Cos(i * MathF.PI / 4f), MathF.Sin(i * MathF.PI / 4f)) * 60f;
                try
                {
                    if (Campaign.Current.MapSceneWrapper.GetTerrainTypeAtPosition(new CampaignVec2(LivingWorld.SceneToMap(p), true)) == TerrainType.Forest) forest++;
                }
                catch (Exception) { }
                n++;
            }
            return forest / (float)n;
        }
    }
}
