using System;
using System.Diagnostics;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Owns the open world's sky (tools/re/DAYNIGHT_SEASONS.md section 7). Replaces CampaignTicker's curve-only
    /// day/night when battle_settings atmo_director=1 (or a day/night test turns it on).
    /// - Tier A, every frame (target under 0.1 ms): the solar sun (WorldClock) written straight into the block's sun
    ///   fields, quantised to sun_step degrees so shadows stand still between steps; at night the same light follows
    ///   the moon, its intensity by phase. Then the version is put back (no environment refresh), the dirty bits we do
    ///   not want redone are set (skybox and weather unless due) and the render copy is forced (+0x3AA0 = -1).
    /// - Tier B, 4 Hz: Native's campaign_map curves sampled at the light-level hour, eased toward the clock's
    ///   (<see cref="EaseLightHour"/>: sky_ease_seconds, at most sky_max_rate curve hours a real second, so the sky
    ///   turns gradually even through a wait's fast-forward) (colours, exposure, sky, fog,
    ///   twilight scattermaps follow the real sun), night darkened past Native (exposure cap, middle grey, sky
    ///   brightness, ambient) by the sun's depth; 2 Hz: snow cover and dryness by the year, the shadow cascade radius
    ///   by the sun's height, the environment multiplier by light, the pole star.
    /// - Tier C, only at hidden moments (a door crossed, camp broken): an environment refresh with envmap_refresh=1, never
    ///   more than once per two game hours (EnvmapMoments), with the probe moved to the player first when envmap_follow=1.
    ///   Never in open play: a refresh is a 200-270 ms frame (dn:s2), and a screen closed over the world is no hidden
    ///   moment (vc14 15b, run 20261201_203652: it made the close's own 340 ms stall 550 ms). A weather type change
    ///   (rain, snow, clear) lets the weather bit through once; a season change
    ///   goes through SeasonSwitch behind a fade.
    /// Indoors (InteriorLighting.Active) only the forced copy is kept up; the interior owns the block until exit.
    /// </summary>
    public sealed class AtmosphereDirector : MissionLogic
    {
        public static AtmosphereDirector Current { get; private set; }

        /// <summary>Tests (the pair harness's "nativeatmo"): the world lit as native's battle half is, the field-battle file
        /// (CultureAtmospheres.TestOverride) at the clock hour, without the photo preset's values or our fog, sea fog, cloud
        /// shadows and sun shafts, so a grass pair's two halves differ by the ground alone.</summary>
        public static bool NativeAtmo;

        public WorldClock.Sky Sky { get; private set; }
        public bool OnMoon { get; private set; }

        /// <summary>The light-level hour the curves are sampled at: the clock's (Sky.LightHour), eased.</summary>
        public float LightHour => _lightHour;
        /// <summary>A skybox swap's brightness dip is under way (the pair harness waits it out).</summary>
        public bool SkyFading => _skyFade >= 0f || _skyboxDue || _skyboxQueued;
        /// <summary>The light hour the director eases toward: the culture file's sun-matched hour, or the clock's light-level hour.</summary>
        public float TargetLightHour { get; private set; } = -1f;
        /// <summary>Tests: the fastest the eased light hour has moved (curve hours a real second, over 1 s) since
        /// <see cref="ResetLightStats"/>, and the largest lag behind the clock's.</summary>
        public float MaxLightRate { get; private set; }
        public float MaxLightLag { get; private set; }
        public int LightSnaps { get; private set; }
        public void ResetLightStats() { MaxLightRate = 0f; MaxLightLag = 0f; LightSnaps = 0; }
        private float _lightHour = -1f, _rateFrom = -1f, _rateClock;

        // Stats for the tests and the per-second log.
        public int CurveEvaluations, SunWrites, SkyboxCrossings, WeatherRebuilds, EnvmapRefreshes, Commits;
        public double LastFrameMs, WorstFrameMs, TotalMs;
        public long Frames;

        private bool _failed, _curvesOk;
        private float _curveTimer, _slowTimer, _reportTimer = 10f;
        private float _lastCurveHour = -1f;
        private Vec3 _lastSun;
        private bool _sunWritten;
        private bool _weatherPending;         // bit 4 left clear until a render copy has happened since the request
        private int _prewarm = -1;            // the skybox keyframe being pre-warmed (one a frame), -1 = done
        /// <summary>The first frames' skybox pre-warm is running (its commits keep the weather bit: no rebuild can pass yet).</summary>
        public bool Prewarming => _prewarm >= 0;
        private bool _skyboxDue;
        private const int SkySwapHoldFrames = 60;
        private int _skySwapHold;
        public int SkyboxSwapsCopied;
        // The skybox crossfade (skybox_fade_s): a crossing starts a sky-brightness dip; the texture swaps at its bottom.
        private float _skyFade = -1f;          // seconds into the fade, -1 = none
        private bool _skySwapped, _skyboxQueued;
        private float _skyBase = float.NaN;    // the curves' (and the night's) sky brightness this fade scales
        public int SkyboxFades;
        private bool _refreshDue;
        private readonly Stopwatch _sw = new Stopwatch();

        /// <summary>Block-relative offset of the sky brightness (SetSkyBrightness 0x4C2520 writes scene+0x34A4; +0xBC is the sun size).</summary>
        public const int SkyBrightnessField = 0xB4;

        // campaign_map's Sky#skybox_texture keyframes: crossing one rebuilds the skybox (bit 3).
        private static readonly float[] SkyboxKeys = { 3f, 4f, 5f, 6f, 6.9f, 8f, 10f, 11f, 13f, 14f, 16f, 17.1f, 18f, 19f, 20f, 21f };

        // Night targets past Native's curves (campaign_map at night: max exposure -1, target -3, middle grey 0.2, sky 0.5).
        // Tunable; S1 decides with screenshots.
        public static float NightMaxExposure = -3.5f, NightTargetExposure = -4.2f, NightMiddleGray = 0.09f, NightSkyBrightness = 0.08f;
        public static Vec3 NightAmbient = new Vec3(0.012f, 0.014f, 0.02f);
        public static Vec3 MoonColor = new Vec3(0.55f, 0.62f, 0.78f);
        public static float MoonIntensity = 2.5f;   // at full moon, high; Native's night sun is 1-2

        public override void AfterStart()
        {
            Current = this;
            Scene scene = Mission.Scene;
            if (scene == null) return;
            try
            {
                if (!AtmosphereBlock.HasCurves(scene)) MBMapScene.LoadAtmosphereData(scene);
                _curvesOk = AtmosphereBlock.HasCurves(scene);
                // The culture and weather files (loaded through the engine, pre-warmed now) and each settlement's own
                // scene properties; both fall back to the campaign_map sky on their own when they cannot start.
                if (_curvesOk && BattleSettings.CultureAtmospheres) CultureAtmospheres.Start(scene);
                LightTest.Reset();
                PrtWindow.Reset();
                PrtVisPacing.Apply();   // prt_vis_per_frame: before any grid loads (its queue is empty now)
                BakedGi.Start(scene);   // baked_gi: a settlement's own probe grid loaded through the engine's reload (on); none loaded (off)
                SceneLook.Start(scene);
                SeaFog.Reset();
                CloudShadows.Reset();
                SunShafts.Reset();
                WeatherWind.Reset();
                OwnSky.Reset();
                if (BattleSettings.StaticShadowsOff && !AtmosphereBlock.TryDisableStaticShadows(scene, out string shadowWhy))
                    Log.Info("atmosphere director: static_shadows_off refused: " + shadowWhy);
                _prewarm = _curvesOk ? 0 : -1;
                AtmosphereBlock.WriteVersion(scene, AtmosphereBlock.ReadVersion(scene) + 1);   // one probe refresh, at load
                Sky = WorldClock.Now();
                Log.Info($"atmosphere director: on (curves {_curvesOk}, cultures {(CultureAtmospheres.Ready ? "on" : "off: " + CultureAtmospheres.PatchStatus)}, latitude {WorldClock.Latitude:F1}, sun step {BattleSettings.SunStepDegrees:F2} deg, " +
                         $"static shadows {(BattleSettings.StaticShadowsOff ? "off" : "on")}, envmap far {EnvmapPatch.Far:F0} m{(EnvmapPatch.Active ? "" : " (engine)")}); " +
                         $"sun {Sky.SunElevation:F1} deg at bearing {Sky.SunBearing:F0}, light hour {Sky.LightHour:F2}");
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Info($"atmosphere director failed to start: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The first frames (still behind the loading screen): one skybox keyframe a frame through the curves
        /// with the skybox bit let through, so every skybox texture pages in now rather than at its hour. The render copy
        /// runs once a frame, hence one keyframe per frame.</summary>
        private bool Prewarm(Scene scene)
        {
            if (_prewarm < 0) return false;
            if (_prewarm >= SkyboxKeys.Length)
            {
                _prewarm = -1;
                _lastCurveHour = -1f;
                Log.Info($"atmosphere director: {SkyboxKeys.Length} skybox keyframes pre-warmed, one a frame");
                return false;
            }
            int v = AtmosphereBlock.ReadVersion(scene);
            MBMapScene.SetFrameForAtmosphere(scene, (SkyboxKeys[_prewarm] + 0.05f) * 10f, 0f, false);
            AtmosphereBlock.Commit(scene, v, BattleSettings.AtmosphereKeepBits & ~AtmosphereBlock.BitSkybox);
            _prewarm++;
            return true;
        }

        /// <summary>A mission that really ends (leaving to the main menu): Mission.EndMissionInternal runs this, then
        /// FinalizeMission, whose scene clear destroys the object at +0x3748 (0x1A0C53) and frees the scene's state. Behaviours
        /// are only removed seconds later (OnMissionStateFinalize), so everything that touches the scene ends here.</summary>
        protected override void OnEndMission()
        {
            EndScene();
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            if (Current == this) Current = null;
            // Removed with no mission end (the state popped): the scene is alive and this is the first we hear of it. Past a
            // mission end that skipped OnEndMission the scene is gone: its objects stay unfreed, which beats a crash.
            if (!_sceneEnded)
            {
                if (Mission == null || Mission.CurrentState != Mission.State.Over) EndScene();
                else
                {
                    _sceneEnded = true;
                    CultureAtmospheres.Forget();
                }
            }
            base.OnRemoveBehavior();
        }

        private void EndScene()
        {
            if (_sceneEnded) return;
            _sceneEnded = true;
            try
            {
                Scene scene = Mission?.Scene;
                PrtWindow.End(scene);
                PrtVisPacing.Restore();   // native missions keep native's 64 probes a frame
                CultureAtmospheres.End(scene);
                SceneLook.End(scene);
                OwnSky.End();
            }
            catch (Exception e) { Log.Info($"atmosphere director: end: {e.GetType().Name}: {e.Message}"); }
        }

        private bool _sceneEnded;

        /// <summary>Before every system's tick: the real season back if it was held at winter for last frame's render copy.</summary>
        public override void OnPreMissionTick(float dt)
        {
            if (!_sceneEnded && WorldWeather.WinterHeld) WorldWeather.ReleaseWinter(Mission.Scene);
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed || _sceneEnded) return;
            Scene scene = Mission.Scene;
            if (scene == null) return;
            _sw.Restart();
            _marking = BattleSettings.AtmoSlowFrameMs > 0;
            _markN = 0;
            Mark("start");
            try
            {
                if (Interiors.InteriorLighting.Active)
                {
                    // The interior owns the block; keep its values reaching the renderer.
                    AtmosphereBlock.ForceCopy(scene, BattleSettings.AtmosphereKeepBits);
                    PrtWindow.IndoorFrame(scene);   // light_window_indoor: the room's one-probe grid
                    return;
                }
                if (!Prewarm(scene)) Tick(scene, dt);
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Info($"atmosphere director failed: {e.GetType().Name}: {e.Message}; the sky stays where it is");
            }
            finally
            {
                LastFrameMs = _sw.Elapsed.TotalMilliseconds;
                TotalMs += LastFrameMs;
                Frames++;
                WorstFrameMs = Math.Max(WorstFrameMs, LastFrameMs);
                if (_marking && LastFrameMs >= BattleSettings.AtmoSlowFrameMs) LogSlowFrame();
            }
        }

        // atmo_slow_frame_ms (diagnostic, 0 = off): a timestamp at each step of the tick (Stopwatch.GetTimestamp, ~20 ns),
        // and when the director's frame passes that many ms, one line naming each step's ms. Found by G3's fcfship
        // (2026-11-12 22:54:44): one 39 ms director frame with no crossing, weather rebuild or envmap refresh logged.
        private static readonly long[] MarkAt = new long[32];
        private static readonly string[] MarkName = new string[32];
        private static int _markN;
        private static bool _marking;
        private static int _slowLogged;

        private static void Mark(string name)
        {
            if (!_marking || _markN >= MarkAt.Length) return;
            MarkAt[_markN] = Stopwatch.GetTimestamp();
            MarkName[_markN++] = name;
        }

        private void LogSlowFrame()
        {
            if (++_slowLogged > 200) return;   // a run's worth
            Mark("end");
            var b = new System.Text.StringBuilder($"atmosphere director: slow frame {LastFrameMs:F1} ms (atmo_slow_frame_ms {BattleSettings.AtmoSlowFrameMs}):");
            double tick = 1000.0 / Stopwatch.Frequency;
            for (int i = 1; i < _markN; i++)
            {
                double ms = (MarkAt[i] - MarkAt[i - 1]) * tick;
                if (ms >= 0.5) b.Append($" {MarkName[i]} {ms:F1}");
            }
            if (_slowLogged == 200) b.Append(" (no more slow-frame lines this session)");
            Log.Info(b.ToString());
        }

        private void Tick(Scene scene, float dt)
        {
            int v0 = AtmosphereBlock.ReadVersion(scene);
            WorldClock.Sky sky = WorldClock.Now();
            Sky = sky;
            bool curves = false;
            // The culture file at the hour its own sun stands where ours does (atmo_hour_by_sun); else the campaign map's
            // light-level hour.
            float target = sky.LightHour;
            if ((CultureAtmospheres.PhotoActive || NativeAtmo) && CultureAtmospheres.Ready) target = ((sky.Hour % 24f) + 24f) % 24f;   // native's rule: the file at the clock hour
            else if (BattleSettings.AtmoHourBySun)
            {
                float h = CultureAtmospheres.HourForSun(sky.SunElevation, sky.Hour, sky.NoonElevation);
                if (!float.IsNaN(h)) target = h;
            }
            TargetLightHour = target;
            float light = TrackLightHour(target, dt);
            Mark("clock");
            CultureAtmospheres.Tick(scene, dt);   // culture weights at 1 Hz, the campaign weather at 0.5 Hz, the fades
            Mark("cultures");
            SceneLook.Tick(scene, dt);            // the nearest settlement's fog start, falloff, grade and wind at 4 Hz
            Mark("scene look");
            // Tier B (4 Hz): curves at the (eased) light-level hour, then our night on top.
            if ((_curveTimer -= dt) <= 0f || Math.Abs(light - _lastCurveHour) > 0.25f)
            {
                _curveTimer = 0.25f;
                if (_curvesOk)
                {
                    if (CultureAtmospheres.Ready)
                    {
                        // The culture (or weather) file's curves, two files blended at a border; its own skybox keyframes.
                        if (CultureAtmospheres.Evaluate(scene, light, _lastCurveHour)) { _skyboxDue = true; SkyboxCrossings++; }
                        if (!NativeAtmo)
                        {
                            PhotoAtmosphere.Apply(scene, sky.Hour);   // atmo_photo_presets: native's preset values for the clock hour
                            PhotoAtmosphere.DuskSun(scene, sky.SunElevation);   // atmo_dusk_sun: a low sun's own colour and strength
                        }
                        // atmo_min_ambient_scale: the shader floors the ambient's luminance at g_minimum_ambient (block+0xA8;
                        // ambient_functions.rsh get_ambient_term_with_skyaccess), 1.0 in the photo presets. The lever that tells
                        // whether that floor, rather than the envmap ambient, lifts our town shadows. Re-applied after each
                        // curve evaluation, which writes the field afresh.
                        float minScale = BattleSettings.AtmoMinAmbientScale;
                        if (Math.Abs(minScale - 1f) > 1e-4f)
                        {
                            IntPtr ma = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block + 0xA8;
                            AtmosphereBlock.WriteFloat(ma, AtmosphereBlock.ReadFloat(ma) * Math.Max(0f, minScale));
                        }
                    }
                    else
                    {
                        if (_lastCurveHour >= 0f && CrossesKey(_lastCurveHour, light)) { _skyboxDue = true; SkyboxCrossings++; }
                        MBMapScene.SetFrameForAtmosphere(scene, light * 10f, 0f, false);
                    }
                    // The curves reset the environment multiplier (+0x35A8) to 1: put ours back in the same frame. Set
                    // only in the 2 Hz tick, the night's reflections and IBL ambient pulsed 0.15 -> 1 -> 0.15 twice a
                    // second (the user's night flicker, 2026-10-19; flickertrace).
                    EnvironmentMultiplier(scene, sky);
                    CurveEvaluations++;
                    curves = true;
                    _lastCurveHour = light;
                    Mark("curves");
                }
                if (BattleSettings.NightDarkness && sky.Darkness > 0f) Darken(scene, sky);
                if (!NativeAtmo)
                {
                    Weather.WeatherEffects.ApplyFog(scene);   // a fog event thickens the fog near the player (weather_effects)
                    SeaFog.Apply(scene);                      // fog banks and storm fog over the sea, morning mist on water (sea_fog)
                    CloudShadows.Apply(scene);                // cloud shadows over a fair sky by region and half-day (cloud_shadows)
                    SunShafts.Apply(scene, sky);              // shafts lifted through forest at a low sun (sun_shaft_boost)
                }
                WeatherWind.Apply(scene, sky);            // the wind by the weather, the hour, gusts and the town's own (weather_wind)
                Mark("fog, clouds, wind");
            }
            // The light: the sun by day; the moon once the sun is well down (one directional light only).
            Vec3 body = sky.Sun;
            bool moon = BattleSettings.Moon && sky.SunElevation < -6f && sky.MoonElevation > 0f;
            if (moon)
            {
                body = sky.Moon;
                if (curves || !OnMoon)
                {
                    Vec3 c = MoonColor;
                    float up = MathF.Clamp(sky.MoonElevation / 20f, 0f, 1f);
                    scene.SetSun(ref c, 45f, 0f, MoonIntensity * sky.MoonIllumination * up);
                }
            }
            OnMoon = moon;
            CloudShadows.HoldScroll(scene);   // cloud_scroll_fixed: after any curve or preset write this frame
            WindRenderPatch.Tick(scene, Mission.Current?.CurrentTime ?? 0f);   // flora_wind_fixed: mirror the live wind until the hold
            CloudProbe.Frame(scene, dt);      // cloud_probe (tests)
            Vec3 q = WorldClock.Quantise(body, BattleSettings.SunStepDegrees);
            if (curves || !_sunWritten || (q - _lastSun).LengthSquared > 1e-10f)
            {
                AtmosphereBlock.WriteSun(scene, q);
                _lastSun = q;
                _sunWritten = true;
                SunWrites++;
            }
            Mark("moon, clouds held, wind render, sun");
            SkyMarkers.Tick(Mission, sky);   // the pole star follows the camera every frame
            Mark("sky markers");
            // Tier B (2 Hz): the slow things.
            if (LightTest.Active) LightTest.Frame(scene);
            if (PrtWindow.Active) PrtWindow.Frame(scene);
            Mark("prt window frame");
            if ((_slowTimer -= dt) <= 0f)
            {
                _slowTimer = 0.5f;
                Slow(scene, sky);
            }
            if ((_reportTimer -= dt) <= 0f)
            {
                _reportTimer = 10f;
                Log.Info("atmosphere director: " + Report());
                Mark("report");
            }
            // The skybox crossfade: the engine swaps one texture on the skybox entity (0x1C13C0: no blend), so a crossing
            // becomes a dip of the sky brightness (block+0xB4) with the swap at the bottom.
            bool swapNow = false;
            float fadeS = BattleSettings.SkyboxFadeSeconds;
            if (_skyboxDue && fadeS > 0f)
            {
                _skyboxDue = false;
                if (_skyFade >= 0f) _skyboxQueued = true;
                else { _skyFade = 0f; _skySwapped = false; SkyboxFades++; }
            }
            if (_skyFade >= 0f)
            {
                if (curves || float.IsNaN(_skyBase)) _skyBase = AtmosphereBlock.ReadFloat(AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block + SkyBrightnessField);
                _skyFade += Math.Min(dt, 0.1f);
                float half = fadeS * 0.5f, dip = BattleSettings.SkyboxFadeDip;
                float k = _skyFade < half ? MBMath.Lerp(1f, dip, _skyFade / half) : MBMath.Lerp(dip, 1f, Math.Min(1f, (_skyFade - half) / half));
                if (!_skySwapped && _skyFade >= half) { _skySwapped = true; swapNow = true; }
                if (_skyFade >= fadeS)
                {
                    _skyFade = -1f;
                    k = 1f;
                    if (_skyboxQueued) { _skyboxQueued = false; _skyboxDue = true; }
                }
                scene.SetSkyBrightness(_skyBase * k);
            }
            Mark("skybox fade");
            int keep = BattleSettings.AtmosphereKeepBits;
            if (swapNow || (_skyboxDue && fadeS <= 0f))
            {
                keep &= ~AtmosphereBlock.BitSkybox;
                _skyboxDue = false;
                // Leaving the bit out of keep isn't enough: last frame's commit set it in the live flags, and only a curve
                // evaluation clears it. So a swap on any other frame was lost, and the old sky stayed for the whole load
                // (2 of 5 lighting loads, 2026-11-01). skybox_swap_sure: clear it, and hold it clear until a copy has run.
                if (BattleSettings.SkyboxSwapSure)
                {
                    Log.Info($"atmosphere director: skybox swap; live bit was {(AtmosphereBlock.ReadFlags(scene) & AtmosphereBlock.BitSkybox) != 0}, curves this frame {curves}");
                    _skySwapHold = SkySwapHoldFrames;
                    AtmosphereBlock.Dirty(scene, AtmosphereBlock.BitSkybox);
                }
            }
            else if (_skySwapHold > 0)
            {
                // As the weather rebuild below: a copy version other than -1 means a copy has run with the bit clear.
                if (AtmosphereBlock.ReadCopyVersion(scene) != -1) { _skySwapHold = 0; SkyboxSwapsCopied++; }
                else
                {
                    if (--_skySwapHold == 0) Log.Info($"atmosphere director: skybox swap: no copy in {SkySwapHoldFrames} frames");
                    keep &= ~AtmosphereBlock.BitSkybox;
                    AtmosphereBlock.Dirty(scene, AtmosphereBlock.BitSkybox);
                }
            }
            if (_weatherPending && WorldWeather.NeedWinterForCopy && SeasonSwitch.Running == null) WorldWeather.HoldWinter(scene);
            if (!_weatherPending) { WorldWeather.NeedWinterForCopy = false; WorldWeather.HoldEnded(); }
            if (_weatherPending)
            {
                // Every write of +0x3AA0 since the request was -1; the renderer overwrites it when it copies. So a copy
                // version other than -1 here means a copy has run with bit 4 clear: the object was recreated.
                if (AtmosphereBlock.ReadCopyVersion(scene) != -1) { _weatherPending = false; WeatherRebuilds++; }
                else keep &= ~AtmosphereBlock.BitWeather;
            }
            int version = v0;
            if (_refreshDue)
            {
                _refreshDue = false;
                version = v0 + 1;   // the probe sees a new version once: one refresh
                EnvmapRefreshes++;
            }
            Mark("swap, weather hold");
            AtmosphereBlock.Commit(scene, version, keep);
            Commits++;
            Mark("commit");
            OwnSky.Frame(scene);   // sky_own: our panorama back on the skybox mesh after any rebuild (OWN_SKY.md)
            Mark("own sky");
        }

        /// <summary>The eased light hour this frame, and the stats the tests read.</summary>
        private float TrackLightHour(float target, float dt)
        {
            float before = _lightHour;
            _lightHour = EaseLightHour(_lightHour, target, dt, BattleSettings.SkyEaseSeconds, BattleSettings.SkyMaxRate, SnapHours, out bool snapped);
            if (snapped && before >= 0f)
            {
                LightSnaps++;
                Log.Info($"atmosphere director: light hour snapped {before:F2} -> {_lightHour:F2} (the clock jumped)");
            }
            MaxLightLag = Math.Max(MaxLightLag, Math.Abs(Signed(target - _lightHour)));
            if (_rateFrom < 0f || snapped) { _rateFrom = _lightHour; _rateClock = 0f; }
            else if ((_rateClock += dt) >= 1f)
            {
                MaxLightRate = Math.Max(MaxLightRate, Math.Abs(Signed(_lightHour - _rateFrom)) / _rateClock);
                _rateFrom = _lightHour;
                _rateClock = 0f;
            }
            return _lightHour;
        }

        /// <summary>A lag past this (a load, a forced test hour, days of waiting) is a jump: taken at once.</summary>
        public const float SnapHours = 8f;

        /// <summary>
        /// Moves the light hour (0..24, a circle) toward the clock's: exponentially with time constant tau seconds,
        /// never past the target, at most maxRate x (1 + lag / 2 h) curve hours a real second -- a jump of a few hours
        /// turns over seconds, and a wait's fast-forward (a day in 20 s = 1.2 curve h/s) is followed with a steady lag of
        /// about two hours, made up after the wait. Over a day the clock's light hour only goes forward (0 -> 2 dawn ->
        /// 12 noon -> 22 dusk -> 24); a lag over snapHours, or a step back, is a jump (a load, a forced test hour) and is
        /// taken at once. tau &lt;= 0 turns easing off.
        /// </summary>
        public static float EaseLightHour(float current, float target, float dt, float tau, float maxRate, float snapHours, out bool snapped)
        {
            snapped = false;
            if (current < 0f || tau <= 0f) { snapped = current >= 0f && Math.Abs(Signed(target - current)) > 1e-4f && tau > 0f; return target; }
            float d = Signed(target - current);
            if (Math.Abs(d) > snapHours || d < -0.5f) { snapped = true; return target; }
            float step = d * (1f - (float)Math.Exp(-dt / tau));
            float cap = maxRate * (1f + Math.Abs(d) / 2f) * dt;
            if (step > cap) step = cap;
            else if (step < -cap) step = -cap;
            return Mod24(current + step);
        }

        /// <summary>The signed difference on the 24 h circle, in [-12, 12).</summary>
        private static float Signed(float d) => Mod24(d + 12f) - 12f;

        private static float Mod24(float h) => ((h % 24f) + 24f) % 24f;

        /// <summary>Night past Native's curves: an exposure cap so eye adaptation cannot lift the night to dusk, a darker
        /// middle grey, sky and ambient, blended in by the sun's depth (WorldClock.Sky.Darkness).</summary>
        private static void Darken(Scene scene, WorldClock.Sky sky)
        {
            float n = sky.Darkness;
            float moonLift = BattleSettings.Moon ? sky.MoonIllumination * MathF.Clamp(sky.MoonElevation / 30f, 0f, 1f) : 0f;
            scene.SetMaxExposure(MBMath.Lerp(-1f, NightMaxExposure + moonLift * 0.8f, n));
            scene.SetTargetExposure(MBMath.Lerp(-3f, NightTargetExposure + moonLift * 0.8f, n));
            scene.SetMiddleGray(MBMath.Lerp(0.2f, NightMiddleGray, n));
            scene.SetSkyBrightness(MBMath.Lerp(0.5f, NightSkyBrightness * (1f + 2f * moonLift), n));
            Vec3 ambient = NightAmbient * (1f + 3f * moonLift);
            scene.SetFogAmbientColor(ref ambient);
        }

        /// <summary>Reflections and IBL ambient keep the last refresh's light; scale them so night reflections are not
        /// daylit. After every curve evaluation too: the curves set the multiplier back to 1.</summary>
        /// <summary>frameab "native day ambient": the day's environment multiplier held at this (null = the setting).</summary>
        public static float? ForceDayEnvironment;
        /// <summary>frameab "town ambient": the town's environment multiplier held at this (null = the setting).</summary>
        public static float? ForceTownEnvironment;

        private static void EnvironmentMultiplier(Scene scene, WorldClock.Sky sky)
        {
            // atmo_day_environment by day (1: native's own town block has 1 -- the campaign's AmbientInfo 0.5 never reaches
            // a mission, tools/re/NATIVE_MISSION_ATMOSPHERE.md), down to 0.15 at full night as before.
            float day = MathF.Clamp(ForceDayEnvironment ?? BattleSettings.AtmoDayEnvironment, 0.05f, 1f);
            // Inside a settlement's ring (atmo_town_environment, eased by SceneLook's ring blend): native's town shadows are
            // lit by its baked probe grid, which carries sky visibility, so alleys and arcades get only the sky they see. The
            // shader takes that colour in place of the envmap ambient (ambient_functions.rsh), and our world has no grid. The
            // environment multiplier scales the envmap's IBL ambient and reflections, so a value under 1 in towns stands in
            // for that occlusion, at no frame cost. The countryside keeps the day value: native's battle maps carry no
            // grid either. v6/v7: our town shadows 2.6x native's, lit areas 1.26x, the probe refreshed or not.
            float town = MathF.Clamp(ForceTownEnvironment ?? BattleSettings.AtmoTownEnvironment, 0.05f, 1f);
            if (town < day) day = MBMath.Lerp(day, town, MathF.Clamp(SceneLook.Blend, 0f, 1f));
            float k = MathF.Clamp(MBMath.Lerp(day, 0.15f, MathF.Clamp(sky.Darkness, 0f, 1f)), 0.05f, 1f);
            scene.SetEnvironmentMultiplier(k < 0.999f, k);
        }

        private void Slow(Scene scene, WorldClock.Sky sky)
        {
            LightTest.Poll(scene);
            Mark("slow: light test");
            PrtWindow.Poll(scene);
            Mark("slow: prt window poll");
            BakedGi.Tick(scene, 0.5f);   // the grid loaded (on) once the scene's load is past its own PRT step; resolves within 2 min
            Mark("slow: baked gi");
            scene.SetWinterTimeFactor(Math.Max(WorldClock.WinterFactor(sky.YearProgress), SnowCover(0.5f)));
            scene.SetDrynessFactor(WorldClock.Dryness(sky.YearProgress));
            Mark("slow: winter, dryness");
            // Longer shadows at a low sun: a slightly wider cascade -- up to 1.3x the radius, ~1.7x the shadowed area and its
            // casters, most of the day at this latitude. perf_native_shadow_cascades (1) keeps native's radius instead.
            float low = MathF.Clamp((40f - sky.SunElevation) / 30f, 0f, 1f);
            scene.SetDynamicShadowmapCascadesRadiusMultiplier(BattleSettings.PerfNativeShadowCascades ? 1f : 1f + 0.3f * low);
            Mark("slow: cascades");
            EnvironmentMultiplier(scene, sky);
            Mark("slow: environment multiplier");
        }

        private float _snowCover;

        /// <summary>Snow settling while it snows (any season): toward snow_cover_max x the fall's density over
        /// snow_cover_minutes, melting at half that pace once it stops. Raised through the winter factor, the engine's own
        /// snow on the ground and roofs.</summary>
        private float SnowCover(float dt)
        {
            float target = WorldWeather.Current == WorldWeather.Kind.Snow ? BattleSettings.SnowCoverMax * Math.Max(0.3f, WorldWeather.Density) : 0f;
            float rate = 1f / Math.Max(1f, BattleSettings.SnowCoverMinutes * 60f);
            if (target > _snowCover) _snowCover = Math.Min(target, _snowCover + rate * dt);
            else _snowCover = Math.Max(target, _snowCover - 0.5f * rate * dt);
            return _snowCover;
        }

        private readonly EnvmapMoments _moments = new EnvmapMoments();

        /// <summary>One environment refresh at the next frame at a hidden moment (a door, a rest), at most once per two game
        /// hours (EnvmapMoments). With envmap_follow=1 the probe goes to the player first.</summary>
        public void RequestEnvmapRefresh(string why)
        {
            if (!_moments.Hidden(TaleWorlds.CampaignSystem.CampaignTime.Now.ToHours)) return;
            if (BattleSettings.EnvmapFollow && Agent.Main != null) EnvmapPatch.MoveProbe(Mission.Scene, Agent.Main.Position + new Vec3(0f, 0f, 3f));
            _refreshDue = true;
            Log.Info($"atmosphere director: environment refresh ({why}; far {EnvmapPatch.Far:F0} m)");
        }

        /// <summary>A hidden moment (a door crossed, camp broken): with envmap_refresh=1 the reflections and IBL ambient are
        /// re-rendered now, where the cut hides the frame, rather than in the open. Rate-limited as above.</summary>
        public static void HiddenMoment(string why)
        {
            if (!BattleSettings.EnvmapRefresh) return;
            try { Current?.RequestEnvmapRefresh(why); } catch (Exception) { }
        }

        /// <summary>Tests: the next frame lets a refresh through regardless of the rate limit.</summary>
        public void ForceEnvmapRefresh() => _refreshDue = true;

        /// <summary>The weather object is recreated on the next render copy (rain, snow or clear start/stop: WorldWeather;
        /// a season change): bit 4 stays clear until a copy has run.</summary>
        public void LetWeatherThrough()
        {
            _weatherPending = true;
            Scene scene = Mission?.Scene;
            if (scene != null)
            {
                AtmosphereBlock.Dirty(scene, AtmosphereBlock.BitWeather);
                System.Runtime.InteropServices.Marshal.WriteInt32(AtmosphereBlock.Ptr(scene) + AtmosphereBlock.CopyVersion, -1);
            }
        }

        private static bool CrossesKey(float from, float to)
        {
            float a = Math.Min(from, to), b = Math.Max(from, to);
            if (b - a > 12f) return true;   // wrapped midnight: assume a crossing (rare)
            foreach (float k in SkyboxKeys) if (k > a && k <= b) return true;
            return false;
        }

        public string Report()
        {
            WorldClock.Sky s = Sky;
            return $"sky: hour {s.Hour:F2}{(BattleSettings.SunClockOffset ? $" (clock {CampaignTicker.Hour:F2})" : "")}, year {s.YearProgress:F2} (season {s.Season}), sun elev {s.SunElevation:F1} bearing {s.SunBearing:F0}, " +
                   $"moon elev {s.MoonElevation:F1} phase {s.MoonPhase:F2} ({s.MoonIllumination * 100f:F0}% lit){(OnMoon ? " [lighting]" : "")}, light hour {_lightHour:F2} (target {TargetLightHour:F2}{(Math.Abs(TargetLightHour - s.LightHour) > 0.01f ? ", the file's sun at ours" : "")}; clock {s.LightHour:F2}), " +
                   $"dark {s.Dark} ({s.Darkness:F2}); director {(Frames > 0 ? TotalMs / Frames : 0):F3} ms/frame avg, worst {WorstFrameMs:F2} ms; " +
                   $"curves {CurveEvaluations}, sun writes {SunWrites}, skybox crossings {SkyboxCrossings} (same texture, skipped {CultureAtmospheres.SkyboxSwapsSkipped}; copied {SkyboxSwapsCopied}; fades {SkyboxFades}{(_skyFade >= 0f ? $", fading {_skyFade:F1} s" : "")}), weather rebuilds {WeatherRebuilds}, envmap refreshes {EnvmapRefreshes}; " +
                   $"sky {(CultureAtmospheres.Ready ? CultureAtmospheres.Report : "campaign_map")}; baked GI {(BakedGi.GridLoaded ? "loaded" : "none")}; {SceneLook.Report}; {SeaFog.Report}; {CloudShadows.Report}; {SunShafts.Report}; {WeatherWind.Report}";
        }
    }
}
