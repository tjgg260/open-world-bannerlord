using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The day/night and season spikes (tools/re/DAYNIGHT_SEASONS.md section 8), unattended, one per "dn:" argument of
    /// a living-world test. Results in &lt;module&gt;\daynight_result.txt, screenshots in &lt;module&gt;\screens\dn_*.png. Frame
    /// statistics leave out the frames a screenshot stalls (1-2.5 s). AutoTestLiving waits while <see cref="Running"/>.
    ///   dn:s0   render copy: as today, forced copy without masking, forced copy with masking (director off)
    ///   dn:s1   solar sun: solstices and equinox x 05/09/12/15/19/23, model against the engine, shots toward the sun and
    ///           north at noon; sun-step shimmer at dawn (0.02/0.05/0.2 deg); night: pole star, new and full moon
    ///   dn:s2   environment refresh cost: engine far plane, 3000/2000/1000 m, probe at the player, envmap off
    ///   dn:s3   static shadows: frame cost with the moving sun and shots at 08:00 and 17:00, before and after turning off
    ///   dn:s4   season switch: split path summer-winter-summer, native path summer-winter-summer, each step timed,
    ///           frames over 50 ms after, memory, shader cache size, shots
    ///   dn:s5   weather: clear, rain, heavy rain, clear, snow (winter), clear: weather object and switch frames
    ///   dn:s6   lights at a lit town (start at 22:00): as streamed, all off, budget 48 lit / 8 shadowed, all lit and shadowed
    ///   dn:soak 24 h time-lapse at the test's time scale (e.g. 4), then one more day at x1; the weather cycles; logs every
    ///           10 s, a shot every game hour; gameplay night by the sun with bandit rescaling, and the nightly bandit spawn
    ///           counts per day ("nightnative": Native's night, the baseline counts)
    ///   dn:dusk the 20:29 crash: the hour swept 20.30 to 20.70 slowly (hang sampler and crash probe as usual)
    /// Suggested runs (run_autotest.ps1 -Naval -Module ... -TimeoutSeconds ...):
    ///   "livingnew town_EN1 60 dn:s0"          "livingnew town_EN1 1 12 dn:s1"     "livingnew town_EN1 1 12 dn:s2"
    ///   "livingnew town_EN1 60 12 dn:s3"       "livingnew town_EN1 1 12 dn:s4"     "livingnew town_EN1 1 12 dn:s5"
    ///   "livingnew town_EN1 1 22 dn:s6"        "livingnew town_EN1 4 dn:soak soak75" (-TimeoutSeconds 5400)
    ///   "livingnew town_EN1 1 dn:dusk"
    /// </summary>
    public sealed class DayNightTest : MissionLogic
    {
        public static bool Running { get; private set; }

        private readonly string _mode;
        private readonly List<string> _results = new List<string>();
        private IEnumerator<float> _script;
        private float _wait, _t;
        private readonly Stopwatch _frame = new Stopwatch();
        private int _skipFrames;
        private Window _window;
        private int _shotIndex;

        public DayNightTest(string mode)
        {
            _mode = mode;
            Running = true;
        }

        /// <summary>Switches for this mode, before the mission's behaviours are added (WorldAtmosphere).</summary>
        public static void Configure(string mode)
        {
            void Set(string k, string v) => BattleSettings.Override(k, v);
            if (mode != "dn:s0") Set("atmo_director", "1");
            else Set("atmo_director", "0");   // S0 measures the old curve path
            Set("sky_ease_seconds", "0");   // the spikes measure the clock's light hour as it is (forced hours jump)
            switch (mode)
            {
                case "dn:s1": Set("pole_star", "1"); Set("night_follows_sun", "1"); break;
                case "dn:s2": Set("envmap_refresh", "0"); Set("envmap_follow", "0"); break;
                case "dn:s3": Set("static_shadows_off", "0"); Set("atmo_weather", "0"); break;   // a clear sky: the terrain shadow question needs sun, not the weather grid's overcast
                case "dn:cult": Set("atmo_cultures", "1"); Set("scene_look", "1"); break;
                case "dn:flick": break;   // fades and steps are switched per pass inside the script
                case "dn:flickocc": break;   // the occlusion states are switched per pass inside the script
                case "dn:ringground": Set("terrain_ring", "1"); break;   // the ring on: its fine nodes' ground is the question
                case "dn:soak":
                    // Daily bandit spawn counts: night by the sun with the rescale (default), or "nightnative" for
                    // Native's 22-02 night as the baseline to compare against.
                    NightBandits.Counting = true;
                    Set("night_follows_sun", AutoTest.Arguments.Contains("nightnative") ? "0" : "1");
                    Set("envmap_refresh", "1"); Set("envmap_follow", "1"); Set("pole_star", "1"); Set("static_shadows_off", "1"); break;
            }
        }

        public override void AfterStart()
        {
            File.Delete(Path.Combine(ModulePaths.Own, "daynight_result.txt"));
            // No passing party may stop the clock with an encounter (a conversation holds campaign time).
            try { TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.IgnoreByOtherPartiesTill(CampaignTime.HoursFromNow(10000f)); } catch (Exception) { }
            Record($"day/night test {_mode}: scene {Mission.SceneName}, time scale {CampaignTicker.TimeScale}, forced hour {CampaignTicker.ForcedHour}, " +
                   $"director {(BattleSettings.AtmosphereDirector ? "on" : "off")}, envmap patch {(EnvmapPatch.Active ? "on" : "off")}");
        }

        public override void OnMissionTick(float dt)
        {
            if (_frame.IsRunning)
            {
                float ms = (float)_frame.Elapsed.TotalMilliseconds;
                if (_skipFrames > 0) _skipFrames--;
                else _window?.Add(ms);
                SampleFrame(ms);
            }
            _frame.Restart();
            _t += dt;
            if (!Running) return;
            try
            {
                if (_script == null)
                {
                    if (_t < 8f || Agent.Main == null) return;   // the world settles first
                    _script = Script();
                    _wait = 0f;
                }
                if ((_wait -= dt) > 0f) return;
                if (!_script.MoveNext())
                {
                    Record("DAY/NIGHT TEST DONE");
                    Running = false;
                    return;
                }
                _wait = _script.Current;
            }
            catch (Exception e)
            {
                Record($"t={_t:F0} FAILED: {e}");
                Running = false;
            }
        }

        private IEnumerator<float> Script()
        {
            switch (_mode)
            {
                case "dn:s0": return S0();
                case "dn:s1": return S1();
                case "dn:s2": return S2();
                case "dn:envprof": return EnvProf();
                case "dn:s3": return S3();
                case "dn:s4": return S4();
                case "dn:s5": return S5();
                case "dn:s6": return S6();
                case "dn:soak": return Soak();
                case "dn:dusk": return Dusk();
                case "dn:cult": return Cult();
                case "dn:flick": return Flick();
                case "dn:flickocc": return FlickOcc();
                case "dn:ringground": return RingGround();
            }
            Record("unknown day/night mode " + _mode);
            return Enumerable.Empty<float>().GetEnumerator();
        }

        // ---------------------------------------------------------------- S0: does the renderer see the block?

        private bool _s0Sampling;
        private Vec3 _lastRender, _lastManaged;
        private int _lastCopyVersion, _renderMoves, _managedMoves, _copies, _weatherChanges, _s0Frames;
        private IntPtr _lastWeather;

        private IEnumerator<float> S0()
        {
            Scene scene = Mission.Scene;
            Record($"  live version {AtmosphereBlock.ReadVersion(scene)}, copy version {AtmosphereBlock.ReadCopyVersion(scene)}, flags 0x{AtmosphereBlock.ReadFlags(scene):X}, " +
                   $"render-envmap byte {Marshal.ReadByte(AtmosphereBlock.Ptr(scene) + AtmosphereBlock.RenderEnvmap)}, weather object 0x{WorldWeather.ObjectPointer(scene).ToInt64():X}");
            foreach ((string name, string forced, int keep) in new[] { ("A as today (version restored, no forced copy)", "0", 0x18),
                         ("B forced copy, no masking", "1", 0), ("C forced copy, skybox+weather bits kept", "1", 0x18) })
            {
                BattleSettings.Override("atmo_forced_copy", forced);
                BattleSettings.Override("atmo_keep_bits", keep.ToString());
                yield return 2f;
                BeginS0();
                Begin(name);
                yield return 40f;
                Window w = End();
                _s0Sampling = false;
                Record($"  {name}: render sun (+0x425C) moved on {_renderMoves} of {_s0Frames} frames, GetSunDirection moved on {_managedMoves}, " +
                       $"render copies {_copies}, weather object recreated {_weatherChanges} times; {w}");
                Shot("dn_s0_" + name.Substring(0, 1));
            }
            Record($"  ANSWER: the sky {(_s0A ? "MOVES" : "does NOT move")} on screen with the version restored alone; the forced copy " +
                   $"{(_s0B ? "moves it" : "does not move it")}; masking the weather bit {(_s0C ? "stops" : "does not stop")} the weather rebuilds");
            BattleSettings.Override("atmo_forced_copy", "0");
        }

        private bool _s0A, _s0B, _s0C;
        private int _s0Phase;
        private int _s0WeatherB;

        private void BeginS0()
        {
            Scene scene = Mission.Scene;
            _s0Sampling = true;
            _renderMoves = _managedMoves = _copies = _weatherChanges = _s0Frames = 0;
            _lastRender = RenderSun(scene);
            _lastManaged = scene.GetSunDirection();
            _lastCopyVersion = AtmosphereBlock.ReadCopyVersion(scene);
            _lastWeather = WorldWeather.ObjectPointer(scene);
            _s0Phase++;
        }

        private void SampleFrame(float ms)
        {
            if (!_s0Sampling) return;
            Scene scene = Mission.Scene;
            _s0Frames++;
            Vec3 r = RenderSun(scene), m = scene.GetSunDirection();
            if ((r - _lastRender).LengthSquared > 1e-12f) _renderMoves++;
            if ((m - _lastManaged).LengthSquared > 1e-12f) _managedMoves++;
            int cv = AtmosphereBlock.ReadCopyVersion(scene);
            if (cv != _lastCopyVersion) _copies++;
            IntPtr wo = WorldWeather.ObjectPointer(scene);
            if (wo != _lastWeather) _weatherChanges++;
            _lastRender = r; _lastManaged = m; _lastCopyVersion = cv; _lastWeather = wo;
            if (_s0Phase == 1) _s0A = _renderMoves > _s0Frames / 4;
            if (_s0Phase == 2) { _s0B = _renderMoves > _s0Frames / 4; _s0WeatherB = _weatherChanges; }
            if (_s0Phase == 3) _s0C = _weatherChanges < Math.Max(1, _s0WeatherB / 4);
        }

        private static Vec3 RenderSun(Scene scene)
        {
            IntPtr p = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.SunDirection;
            return new Vec3(AtmosphereBlock.ReadFloat(p), AtmosphereBlock.ReadFloat(p + 4), AtmosphereBlock.ReadFloat(p + 8));
        }

        // ---------------------------------------------------------------- S1: the solar sun

        private IEnumerator<float> S1()
        {
            Scene scene = Mission.Scene;
            Record($"  north angle {scene.GetNorthAngle():F4}, latitude {WorldClock.Latitude:F1}");
            foreach ((string label, float year) in new[] { ("summer solstice", 1.5f), ("equinox", 0.5f), ("winter solstice", 3.5f) })
            {
                WorldClock.ForcedYearProgress = year;
                foreach (float hour in new[] { 5f, 9f, 12f, 15f, 19f, 23f })
                {
                    CampaignTicker.ForcedHour = hour;
                    yield return 3f;
                    AtmosphereDirector d = AtmosphereDirector.Current;
                    WorldClock.Sky s = d?.Sky ?? WorldClock.Now();
                    Vec3 written = WorldClock.Quantise(d != null && d.OnMoon ? s.Moon : s.Sun, BattleSettings.SunStepDegrees);
                    Vec3 g = scene.GetSunDirection(), r = RenderSun(scene);
                    float dotG = Vec3.DotProduct(g, written), dotR = Vec3.DotProduct(r, written);
                    Record($"  {label} {hour:00}:00: sun elev {s.SunElevation:F1} bearing {s.SunBearing:F0} (shadow bearing {(s.SunBearing + 180f) % 360f:F0}), " +
                           $"light hour {s.LightHour:F2}, moon elev {s.MoonElevation:F1}{(d != null && d.OnMoon ? " [moon lights]" : "")}; " +
                           $"GetSunDirection.written {dotG:F4}, render(+0x425C).written {dotR:F4} -> {(Math.Abs(Math.Abs(dotG) - 1f) < 1e-3f ? "AGREE" : "DIFFER")}; " +
                           $"gameplay night {CampaignTime.SunSet:00}:00-{CampaignTime.SunRise:00}:00 (civil dusk {CampaignNight.DuskHour:F2}, dawn {CampaignNight.DawnHour:F2}), scene day {scene.IsDayTime}");
                    Face(s.SunElevation > 0f ? s.SunBearing : 180f);
                    yield return 1f;
                    Shot($"dn_s1_{label.Replace(' ', '_')}_{hour:00}");
                    if (hour == 12f)
                    {
                        Face(0f);
                        yield return 1f;
                        Shot($"dn_s1_{label.Replace(' ', '_')}_12_north_shadows");
                    }
                    yield return 0.5f;
                }
            }
            // Shimmer at dawn: the sun moving at its natural rate (0.125 deg a real second), three step sizes.
            WorldClock.ForcedYearProgress = 0.5f;
            foreach (float step in new[] { 0.02f, 0.05f, 0.2f })
            {
                BattleSettings.Override("sun_step", step.ToString(System.Globalization.CultureInfo.InvariantCulture));
                CampaignTicker.ForcedHour = 7f;
                Face(90f);
                Begin($"shimmer step {step:F2}");
                for (int i = 0; i < 4; i++)
                {
                    for (float s = 0f; s < 2f; s += 0.1f)
                    {
                        CampaignTicker.ForcedHour += 0.1f / 120f;   // a game hour per two real minutes
                        yield return 0.1f;
                    }
                    Shot($"dn_s1_shimmer_{step:F2}_{i}");
                }
                Record($"  shimmer step {step:F2} deg: sun writes {AtmosphereDirector.Current?.SunWrites}; {End()} (compare the shots' shadow edges)");
            }
            BattleSettings.Override("sun_step", "0.05");
            // Night: the pole star (north, elevation = latitude), the starless or starry skybox, new and full moon.
            CampaignTicker.ForcedHour = 23f;
            foreach ((string label, float shift) in new[] { ("new moon", 0f), ("full moon", 0.5f) })
            {
                WorldClock.ForcedMoonPhaseShift = shift - (float)((CampaignTime.Now.ToHours / 24.0) % WorldClock.PhaseDays / WorldClock.PhaseDays);
                yield return 3f;
                WorldClock.Sky s = AtmosphereDirector.Current?.Sky ?? WorldClock.Now();
                Record($"  23:00 {label}: phase {s.MoonPhase:F2} ({s.MoonIllumination * 100f:F0}% lit), moon elev {s.MoonElevation:F1} bearing " +
                       $"{(MathF.Atan2(s.Moon.x, s.Moon.y) / WorldClock.Deg + 360f) % 360f:F0}, stealth light {NightLight.Light(s)}");
                Face(0f, WorldClock.Latitude * WorldClock.Deg * 0.8f);
                yield return 1f;
                Shot($"dn_s1_night_{label.Replace(' ', '_')}_north_pole_star");
                Face(180f, 0.35f);
                yield return 1f;
                Shot($"dn_s1_night_{label.Replace(' ', '_')}_south");
            }
            WorldClock.ForcedYearProgress = -1f;
            WorldClock.ForcedMoonPhaseShift = 0f;
        }

        // ---------------------------------------------------------------- S2: the environment refresh

        private IEnumerator<float> S2()
        {
            Scene scene = Mission.Scene;
            AtmosphereDirector d = AtmosphereDirector.Current;
            if (d == null) { Record("  no director"); yield break; }
            IntPtr p = AtmosphereBlock.Ptr(scene);
            GameEntity probe = EnvmapPatch.Probe(scene);
            Record($"  probe {(probe != null ? probe.GlobalPosition.ToString() : "NOT FOUND")}, render-envmap byte {Marshal.ReadByte(p + AtmosphereBlock.RenderEnvmap)}, " +
                   $"far plane patch {(EnvmapPatch.Active ? "on" : "OFF")}");
            yield return 5f;
            Begin("quiet");
            yield return 6f;
            Record($"  quiet: {End()}");
            foreach ((string label, float far, bool follow) in new[] { ("engine 50 km", EnvmapPatch.EngineFar, false), ("3000 m", 3000f, false),
                         ("2000 m", 2000f, false), ("1000 m", 1000f, false), ("2000 m, probe at the player", 2000f, true) })
            {
                EnvmapPatch.SetFar(far);
                if (follow && Agent.Main != null)
                    Record($"  probe moved: {EnvmapPatch.MoveProbe(scene, Agent.Main.Position + new Vec3(0f, 0f, 3f))}");
                Begin("refresh " + label);
                d.ForceEnvmapRefresh();
                yield return 6f;
                Record($"  refresh, far {label}: {End()}");
                Face(follow ? 270f : 180f);
                yield return 1f;
                Shot($"dn_s2_{label.Replace(' ', '_').Replace(",", "")}");
                yield return 2f;
            }
            byte flag = Marshal.ReadByte(p + AtmosphereBlock.RenderEnvmap);
            Marshal.WriteByte(p + AtmosphereBlock.RenderEnvmap, (byte)(flag == 0 ? 1 : 0));
            Begin("refresh with the render-envmap byte flipped");
            d.ForceEnvmapRefresh();
            yield return 6f;
            Record($"  refresh with +0x36F9 = {(flag == 0 ? 1 : 0)} (was {flag}): {End()}");
            Shot("dn_s2_envmap_byte_flipped");
            Marshal.WriteByte(p + AtmosphereBlock.RenderEnvmap, flag);
            EnvmapPatch.SetFar(BattleSettings.EnvmapFar > 0f ? BattleSettings.EnvmapFar : EnvmapPatch.EngineFar);
            Record("  ANSWER: pick the cheapest setting with acceptable reflections (shots); under 30 ms means refreshes may run in play, else hidden only");
        }

        /// <summary>
        /// dn:envprof: where a probe refresh's ~200 ms goes (S2 measured one frame of 206-225 ms at any far plane under 3 km).
        /// Three refreshes, each with the main thread sampled every ~4 ms and the other threads every ~25 ms
        /// (SpawnProfiler, allThreads), at the player and at envmap_far. The step function 0x382540 submits each phase as
        /// parallel jobs (0x81030) and waits on them (0x6b880): sky-scatter faces 0x37FDA0, scene faces 0x380560 (twice),
        /// then prefilter and spherical harmonics 0x385A40 (calculate_sh_of_cubemap). The report names the native functions
        /// on the stack; map the RVAs with tools/re/disann.py. That picks the cheaper refresh: lower probe resolution
        /// (prefilter- or GPU-bound), the faces spread over frames (scene-face-bound), or the SH from a cheaper capture.
        /// </summary>
        private IEnumerator<float> EnvProf()
        {
            Scene scene = Mission.Scene;
            AtmosphereDirector d = AtmosphereDirector.Current;
            if (d == null) { Record("  no director"); yield break; }
            Record($"  probe {(EnvmapPatch.Probe(scene) != null ? "found" : "NOT FOUND")}, far plane {EnvmapPatch.Far:F0} m");
            yield return 8f;
            for (int i = 1; i <= 3; i++)
            {
                if (Agent.Main != null) EnvmapPatch.MoveProbe(scene, Agent.Main.Position + new Vec3(0f, 0f, 2f));
                Begin($"refresh {i}");
                Gameplay.Naval.SpawnProfiler.Begin(true);
                d.ForceEnvmapRefresh();
                yield return 3f;
                foreach (string line in Gameplay.Naval.SpawnProfiler.End($"probe refresh {i}")) Record("  " + line);
                Record($"  refresh {i} frames: {End()}");
                yield return 4f;
            }
            Record("  ANSWER: the functions holding the refresh frame (inclusive) and on top (exclusive): scene faces, prefilter, SH or a wait");
        }

        // ---------------------------------------------------------------- culture atmospheres and the scene look

        /// <summary>The culture files loaded and distinct (a field-by-field diff against campaign_map at 10:00 and 22:00),
        /// the weights where the player stands, the scene look's fog start and grade at the start spot; then shots at
        /// the pair hours with the fog start swept 0 / 30 / 50 at 15:00 (does scene+0x770 reach the renderer live?), and
        /// a forced weather pass (rain in, rain out) with the frame window. Run at a town: livingnew town_EN1 1 dn:cult.</summary>
        private IEnumerator<float> Cult()
        {
            Scene scene = Mission.Scene;
            AtmosphereDirector d = AtmosphereDirector.Current;
            if (d == null) { Record("  no director"); yield break; }
            Record($"  name patch {CultureAtmospheres.PatchStatus}, ready {CultureAtmospheres.Ready}, files: {string.Join(" ", CultureAtmospheres.LoadedNames)}");
            // The camera every shot is taken from: the pair harness's named camera (pairs.tsv + frames.tsv; "pair:id:spot",
            // default town_EN1:market), the same eye, yaw, pitch and fov as the native half of the pair; else a spot on
            // the ground ("spot:x,y,bearing"; the coordinator's market spot by default) seen from the player.
            string pairId = "town_EN1", pairSpot = "market";
            foreach (string a in AutoTest.Arguments.Where(x => x.StartsWith("pair:")))
            {
                string[] c = a.Substring(5).Split(':');
                if (c.Length >= 2) { pairId = c[0]; pairSpot = c[1]; }
            }
            _pairId = pairId; _pairSpot = pairSpot;
            string camNote = "not asked for (paircam)";
            if (AutoTest.Arguments.Contains("paircam")) _pairCam = AutoTestPair.PlacePairCamera(Mission, pairId, pairSpot, _pairCam, out camNote);
            Record($"  camera: {(_pairCam != null ? "pair " + camNote : "no pair camera (" + camNote + "): the player's eye at the spot")}");
            float spotX = 25479.2f, spotY = 25501.3f, spotBearing = 129f;   // Epicrotea's gate square (snaps run 160953, shot 0)
            float plateX = 25560f, plateY = 25526f, plateBearing = 95f;    // the market's west edge, looking east over the debug plate
            foreach (string a in AutoTest.Arguments.Where(x => x.StartsWith("platespot:")))
            {
                string[] c = a.Substring(10).Split(',');
                if (c.Length >= 3) { float.TryParse(c[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out plateX); float.TryParse(c[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out plateY); float.TryParse(c[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out plateBearing); }
            }
            foreach (string a in AutoTest.Arguments.Where(x => x.StartsWith("spot:")))
            {
                string[] c = a.Substring(5).Split(',');
                if (c.Length >= 2) { float.TryParse(c[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out spotX); float.TryParse(c[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out spotY); }
                if (c.Length >= 3) float.TryParse(c[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out spotBearing);
            }
            if (_pairCam == null && Agent.Main != null)
            {
                var spot = new Vec2(spotX, spotY);
                Agent.Main.TeleportToPosition(new Vec3(spotX, spotY, scene.GetTerrainHeight(spot, true) + 1f));
                Record($"  spot ({spotX:F1},{spotY:F1}) facing {spotBearing:F0}");
            }
            yield return 3f;
            float bearing = spotBearing;
            GroundPlates plates = GroundPlates.Current;
            if (plates != null && plates.PlateCount > 0) { plates.SetHidden(true); Record($"  ground plates: {plates.PlateCount} known, hidden for the light shots; their own segment comes last"); }
            Record($"  weights: {CultureAtmospheres.Report}");
            Record($"  {SceneLook.Report}");
            // Distinctness: each file against campaign_map, counting fields that differ by over 1% at two hours.
            float[] map10 = CultureAtmospheres.Probe(scene, CultureAtmospheres.MapName, 10f), map22 = CultureAtmospheres.Probe(scene, CultureAtmospheres.MapName, 22f);
            foreach (string name in CultureAtmospheres.LoadedNames.ToList())
            {
                if (name == CultureAtmospheres.MapName) continue;
                float[] a = CultureAtmospheres.Probe(scene, name, 10f), b = CultureAtmospheres.Probe(scene, name, 22f);
                if (a == null || map10 == null) { Record($"  {name}: no probe"); continue; }
                int diff10 = 0, diff22 = 0;
                for (int i = 0; i < a.Length; i++)
                {
                    if (Math.Abs(a[i] - map10[i]) > 0.01f * Math.Max(1f, Math.Abs(map10[i]))) diff10++;
                    if (Math.Abs(b[i] - map22[i]) > 0.01f * Math.Max(1f, Math.Abs(map22[i]))) diff22++;
                }
                Record($"  {name}: {diff10} of {a.Length} fields differ from campaign_map at 10:00, {diff22} at 22:00; fog density (+0x114) {a[9]:F3} / {map10[9]:F3}, sky brightness-ish (+0x1dc) {a[2]:F1} / {map10[2]:F1}");
            }
            // Before and after at 15:00 from the same spot and bearing: the world as it was (campaign_map curves, the
            // enforced harsh grade, fog from the camera) against the culture file, the curves' grade and the town's fog start.
            IntPtr sp0 = AtmosphereBlock.Ptr(scene);
            CampaignTicker.ForcedHour = 15f;
            Face(bearing);
            yield return 3f;
            CultureAtmospheres.TestOverride = CultureAtmospheres.MapName;
            int gradeLen = SceneLook.WorldGradeLength;   // the world's own enforced grade back for the "before" (none in build 37+)
            if (gradeLen > 0) Marshal.WriteInt32(sp0 + SceneLook.EnforcedGradeLength, gradeLen);
            float fogWas = AtmosphereBlock.ReadFloat(sp0 + SceneLook.FogStart);
            AtmosphereBlock.WriteFloat(sp0 + SceneLook.FogStart, 0f);
            yield return 3f;
            Face(bearing);
            yield return 0.5f;
            Shot("dn_cult_15_before");
            Record($"  15:00 before: campaign_map, enforced grade '{SceneLook.WorldGrade}' ({(gradeLen > 0 ? "on" : "none in this build")}), fog start 0 ({d.Report()})");
            yield return 1f;
            CultureAtmospheres.TestOverride = null;
            if (gradeLen > 0) Marshal.WriteInt32(sp0 + SceneLook.EnforcedGradeLength, 0);
            AtmosphereBlock.WriteFloat(sp0 + SceneLook.FogStart, fogWas);
            yield return 3f;
            Face(bearing);
            yield return 0.5f;
            Shot("dn_cult_15_after");
            Record($"  15:00 after: {CultureAtmospheres.Report}; {SceneLook.Report}");
            yield return 1f;
            // The pair hours, facing the market from the start spot.
            foreach (float h in new[] { 10f, 15f, 19f, 22f })
            {
                CampaignTicker.ForcedHour = h;
                yield return 4f;
                Record($"  {h:00}:00: {CultureAtmospheres.Report}; {SceneLook.Report}");
                Face(bearing);
                yield return 1f;
                Shot($"dn_cult_{h:00}");
                yield return 1f;
            }
            // Does the scene's fog_start_distance reach the renderer live? Three values at 15:00, same view.
            CampaignTicker.ForcedHour = 15f;
            yield return 3f;
            IntPtr sp = AtmosphereBlock.Ptr(scene);
            float was = AtmosphereBlock.ReadFloat(sp + SceneLook.FogStart);
            foreach (float fs in new[] { 0f, 30f, 50f, 150f })
            {
                AtmosphereBlock.WriteFloat(sp + SceneLook.FogStart, fs);
                yield return 2f;
                Shot($"dn_cult_fogstart_{fs:0}");
                yield return 1f;
            }
            AtmosphereBlock.WriteFloat(sp + SceneLook.FogStart, was);
            // The world's enforced grade back on for one shot (what the user saw before), then off again.
            if (gradeLen > 0)
            {
                Marshal.WriteInt32(sp + SceneLook.EnforcedGradeLength, gradeLen);
                yield return 2f;
                Shot("dn_cult_grade_enforced_harsh");
                Marshal.WriteInt32(sp + SceneLook.EnforcedGradeLength, 0);
                yield return 2f;
                Shot("dn_cult_grade_curves");
            }
            else Record("  grade pair skipped: this build's world scene enforces no grade");
            // Weather: rain forced in and out through WorldWeather (the campaign grid decides in play).
            Begin("rain in");
            WorldWeather.Set(scene, WorldWeather.Kind.Rain, 0.9f);
            yield return 8f;
            Record($"  rain forced: {End()}; weather object {WorldWeather.ObjectPointer(scene).ToInt64():x}");
            Shot("dn_cult_rain");
            Begin("rain out");
            WorldWeather.Set(scene, WorldWeather.Kind.Clear, 0f);
            yield return 8f;
            Record($"  clear again: {End()}; director {d.Report()}");
            // Ground plates (S1's composites at Epicrotea): hidden against shown at 15:00, the frame window either way,
            // a shot looking down at the ground from the market and one from eye height.
            if (plates != null && plates.PlateCount > 0)
            {
                CampaignTicker.ForcedHour = 15f;
                // The plates are judged from the player's eye pitched down (the pair camera is fixed at -4 degrees).
                _usePairCam = false;
                AutoTestPair.ReleasePairCamera(Mission, _pairCam);
                if (Agent.Main != null) Agent.Main.TeleportToPosition(new Vec3(plateX, plateY, scene.GetTerrainHeight(new Vec2(plateX, plateY), true) + 1f));
                Record($"  plates spot ({plateX:F0},{plateY:F0}) facing {plateBearing:F0}");
                bearing = plateBearing;
                yield return 3f;
                Face(bearing, -0.6f);
                yield return 1f;
                Begin("plates hidden");
                yield return 6f;
                Record($"  plates hidden ({plates.InWorld} in the world): {End()}");
                Shot("dn_cult_plates_hidden_down");
                plates.SetHidden(false);
                yield return 2f;
                Begin("plates shown");
                yield return 6f;
                Record($"  plates shown ({plates.InWorld} in the world, {GroundPlates.Shown} within the fade): {End()}; {GroundPlates.Report}");
                Shot("dn_cult_plates_shown_down");
                Face(bearing, -0.05f);
                yield return 1f;
                Shot("dn_cult_plates_shown_eye");
                Face((bearing + 90f) % 360f, -0.05f);
                yield return 1f;
                Shot("dn_cult_plates_shown_east");
                Record("  PLATES: the hidden/shown frame difference is the GPU cost at the market; the shots say whether the plates sit on the ground, their orientation, and whether deep boxes paint walls");
                _usePairCam = true;
            }
            CampaignTicker.ForcedHour = -1f;
            AutoTestPair.ReleasePairCamera(Mission, _pairCam);
            Record("  ANSWER: files distinct (fields differ), weights name the culture at the town, fog start shots differ if +0x770 is live, the grade pair shows the harsh grade gone");
        }

        // ---------------------------------------------------------------- the town flicker (playtest 2026-10-21/24)

        /// <summary>The user: buildings flicker a few times when first seen, then settle; maybe Ctrl+Shift+F (fades dropped)
        /// helps. Reproduction: the player teleported 3.5 km from the town until it unloads, back to the start spot facing
        /// the town, then 36 s of shots at a fixed interval while the pieces stream in -- once per pass: fades as shipped
        /// (1 s, 4 steps), no fades (pop), continuous fades (a step every frame). Offline, tools/flicker_diff.py compares
        /// consecutive shots: a wall that vanishes for a frame is a diff spike. Each shot logs the pieces in, the fades
        /// running and the alpha calls since the last. Run with stream_options prewarmcheck,flagcheck for the other two
        /// suspects in the same log. Start at the town: livingnew town_EN1 1 15 dn:flick.</summary>
        private IEnumerator<float> Flick()
        {
            Agent me = Agent.Main;
            if (me == null) { Record("  no player"); yield break; }
            Scene scene = Mission.Scene;
            Vec3 home = me.Position;
            // The town's centre and the bearing from the spot to it (the camera looks at the walls).
            var loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            string town = "town_EN1";
            Vec2 centre = Vec2.Zero;
            foreach ((string id, string _, Vec2 c, float _, float _) in NativeSettlementLoader.AllSettlements()) if (id == town) centre = c;
            if (!centre.IsNonZero()) { Record($"  no {town} in the table"); yield break; }
            Vec2 toTown = centre - home.AsVec2;
            float bearing = (MathF.Atan2(toTown.x, toTown.y) / WorldClock.Deg + 360f) % 360f;
            // The far spot: 3.5 km out on the bearing farthest from any settlement (the town unloads beyond 1.3 km).
            Vec2 far = home.AsVec2;
            float bestMin = -1f;
            var centres = NativeSettlementLoader.AllSettlements().Where(s => s.Kind != "tile").Select(s => s.Centre).ToList();
            for (int b = 0; b < 360; b += 45)
            {
                Vec2 cand = home.AsVec2 + new Vec2(MathF.Sin(b * WorldClock.Deg), MathF.Cos(b * WorldClock.Deg)) * 3500f;
                if (cand.x < 500f || cand.y < 500f || cand.x > 51500f || cand.y > 51500f) continue;
                float minD = centres.Min(c => (c - cand).Length);
                if (minD > bestMin) { bestMin = minD; far = cand; }
            }
            Record($"  flicker: home ({home.x:F0},{home.y:F0}), town centre ({centre.x:F0},{centre.y:F0}) bearing {bearing:F0}, far spot ({far.x:F0},{far.y:F0}) {bestMin:F0} m from the nearest settlement; " +
                   $"fades {BattleSettings.FadeSeconds:F2} s x {BattleSettings.FadeSteps} steps ({BattleSettings.FadeWhat}); {StreamFade.Report()}");
            CampaignTicker.ForcedHour = 15f;
            string[] passes = { "fade", "nofade", "fadesmooth" };
            foreach (string pass in passes)
            {
                switch (pass)
                {
                    case "fade": BattleSettings.Override("fade_what", "pieces,standins,water,roads"); BattleSettings.Override("fade_seconds", "1"); BattleSettings.Override("fade_steps", "4"); break;
                    case "nofade": BattleSettings.Override("fade_what", "standins,water,roads"); BattleSettings.Override("fade_seconds", "1"); break;
                    case "fadesmooth": BattleSettings.Override("fade_what", "pieces,standins,water,roads"); BattleSettings.Override("fade_seconds", "1"); BattleSettings.Override("fade_steps", "0"); break;
                }
                // Away until the town is out.
                me = Agent.Main;
                if (me == null) { Record("  player gone"); yield break; }
                me.TeleportToPosition(new Vec3(far.x, far.y, scene.GetTerrainHeight(far, true) + 1f));
                float waited = 0f;
                while (waited < 120f && NativeSettlementLoader.LiveSettlementIds().Contains(town)) { yield return 1f; waited += 1f; }
                bool gone = !NativeSettlementLoader.LiveSettlementIds().Contains(town);
                Record($"  [{pass}] away {waited:F0} s: {town} {(gone ? "unloaded" : "STILL LIVE")}; live: {string.Join(" ", NativeSettlementLoader.LiveSettlementIds())}");
                yield return 2f;
                // Back, facing the town, shots at a fixed interval while it streams in.
                me = Agent.Main;
                me.TeleportToPosition(home);
                yield return 0.2f;
                Face(bearing, -0.02f);
                int calls0 = StreamFade.Calls, started0 = StreamFade.Started;
                var sw = Stopwatch.StartNew();
                int i = 0;
                while (sw.Elapsed.TotalSeconds < 36.0)
                {
                    Face(bearing, -0.02f);
                    Shot($"flick_{pass}_{i:00}");
                    int pieces = loader != null ? loader.StreamedEntities(town).Count : -1;
                    bool complete = loader != null && loader.StreamComplete(town);
                    Record($"    [{pass}] shot {i:00} at {sw.Elapsed.TotalSeconds:F1} s: pieces {pieces}{(complete ? " (complete)" : "")}, fades running {StreamFade.Running}, started {StreamFade.Started - started0}, alpha calls {StreamFade.Calls - calls0}");
                    i++;
                    yield return 0.6f;
                }
                Record($"  [{pass}] {i} shots; {StreamFade.Report()}; {FlickerAb.StandInReport}");
            }
            BattleSettings.Override("fade_what", BattleSettings.FadeWhat); BattleSettings.Override("fade_seconds", "1"); BattleSettings.Override("fade_steps", "4");
            CampaignTicker.ForcedHour = -1f;
            Record("  ANSWER: python tools/flicker_diff.py <screens dir> flick_ -- spikes per pass; a pass with spikes only under 'fade' names the fade; spikes in all passes point at first-time loads (prewarmcheck lines) or culling");
        }

        // ---------------------------------------------------------------- the terrain ring's sunk ground (perf bisect 2026-10-26)

        /// <summary>The see-through ground: with terrain_ring=1 the fine nodes drew the ground sunk under the water-fill planes
        /// (physics right) because their new height textures never became resident, so their heights were never uploaded
        /// (TerrainLod.KeepResident, terrain_ring_texture_valid). At the bisect's spot 1 (24466, 26103; "ringspot:x,y,bearing"
        /// for another), the player waits until the ring has promoted the nodes around (or 120 s), then 30 s more for the
        /// uploads; PASS when no promoted node is still waiting for its upload (TerrainLod.PendingCount 0, none warned as
        /// never resident), with three shots (ringground_0..2: the spot's bearing, +120, +240). Run it with
        /// terrain_ring_texture_valid=0 as well for the broken half. livingnew town_EN1 1 12 dn:ringground.</summary>
        private IEnumerator<float> RingGround()
        {
            Scene scene = Mission.Scene;
            float x = 24466f, y = 26103f, bearing = 315f;
            foreach (string a in AutoTest.Arguments.Where(s => s.StartsWith("ringspot:")))
            {
                string[] c = a.Substring(9).Split(',');
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (c.Length >= 2) { float.TryParse(c[0], System.Globalization.NumberStyles.Float, inv, out x); float.TryParse(c[1], System.Globalization.NumberStyles.Float, inv, out y); }
                if (c.Length >= 3) float.TryParse(c[2], System.Globalization.NumberStyles.Float, inv, out bearing);
            }
            CampaignTicker.ForcedHour = 12f;
            Gameplay.Party.PartyPresence.HiddenForTests = true;
            Agent me = Agent.Main;
            if (me == null) { Record("  no player"); yield break; }
            var at = new Vec2(x, y);
            me.TeleportToPosition(new Vec3(x, y, scene.GetTerrainHeight(at, true) + 0.5f));
            Record($"  ring ground: spot ({x:F0},{y:F0}) facing {bearing:F0}; terrain_ring {BattleSettings.TerrainRing}, terrain_ring_texture_valid {(BattleSettings.TerrainRingTextureValid ? 1 : 0)}");
            float waited = 0f;
            int swaps0 = TerrainRing.Swaps, lastSwaps = -1;
            float still = 0f;
            while (waited < 120f)
            {
                me = Agent.Main;
                if (me != null && (me.Position.AsVec2 - at).Length > 3f) me.TeleportToPosition(new Vec3(x, y, scene.GetTerrainHeight(at, true) + 0.5f));
                Face(bearing, -0.08f);
                if (TerrainRing.Swaps == lastSwaps) still += 1f; else { still = 0f; lastSwaps = TerrainRing.Swaps; }
                if (TerrainRing.FineNodes >= 9 && still >= 5f) break;
                yield return 1f;
                waited += 1f;
            }
            Record($"  promotions: {TerrainRing.FineNodes} nodes fine ({TerrainRing.Swaps - swaps0} swaps) after {waited:F0} s");
            float up = 0f;
            while (up < 30f && TerrainLod.PendingCount > 0) { Face(bearing, -0.08f); yield return 1f; up += 1f; }
            int pending = TerrainLod.PendingCount, never = TerrainLod.NeverResident;
            Record($"  uploads: {TerrainLod.Uploaded} nodes uploaded by the pump, {pending} still waiting after {up:F0} s more, {never} warned as never resident");
            for (int i = 0; i < 3; i++)
            {
                Face((bearing + 120f * i) % 360f, -0.08f);
                yield return 1.5f;
                Shot($"ringground_{i}");
                yield return 1f;
            }
            // The truth: real uploads only (a height commit over 0.5 ms that passed both texture gates; the pending count
            // alone false-passed on 46b). The texel readback is opt-in ("ringreadback"): GetPixelData on these runtime
            // height textures crashed the game (Native+0x510153, run 20261026_144447).
            int promoted = TerrainRing.Swaps - swaps0, real = TerrainLod.Uploaded + TerrainLod.StageUploads;
            int good = 0, bad = 0;
            bool readback = AutoTest.Arguments.Contains("ringreadback");
            foreach ((int nx, int ny) in readback ? TerrainRing.FineNodeList() : new List<(int, int)>())
            {
                var info = TerrainRing.FineNode(nx, ny);
                float given = float.NaN;
                if (info.HasValue && System.IO.File.Exists(info.Value.File))
                {
                    byte[] raw = System.IO.File.ReadAllBytes(info.Value.File);
                    double s = 0; int cnt = raw.Length / 2;
                    float span = (info.Value.HMax - info.Value.HMin) / 65535f;
                    for (int i = 0; i < cnt; i++) s += info.Value.HMin + (raw[2 * i] | (raw[2 * i + 1] << 8)) * span;
                    given = (float)(s / Math.Max(1, cnt));
                }
                string note = "its fine data file was not found (a town node?)";
                bool ok = !float.IsNaN(given) && TerrainLod.VerifyDrawn(scene, nx, ny, given, out note);
                if (ok) good++; else bad++;
                Record($"    node {nx},{ny}: {(ok ? "drawn right" : "WRONG")} -- {note}");
            }
            bool uploadsOk = promoted > 0 && real >= promoted && pending == 0;
            bool pass = uploadsOk && (!readback || (bad == 0 && good > 0));
            Record($"  [{(pass ? "PASS" : "FAIL")}] ring ground: {(promoted == 0 ? "no node was promoted (is terrain_ring on and the fine data deployed?)" : uploadsOk ? $"{real} real height uploads for {promoted} promotions ({TerrainLod.StageUploads} at the swap, {TerrainLod.Uploaded} by the pump)" : $"{real} real height uploads for {promoted} promotions, {pending} still pending (unfilled textures draw the ground sunk)")}" +
                   (readback ? $"; readback {good} right, {bad} wrong" : "") + "; check the shots ringground_0..2 (solid ground, no water sheet over the meadow)");
            CampaignTicker.ForcedHour = -1f;
            Gameplay.Party.PartyPresence.HiddenForTests = false;
        }

        // ---------------------------------------------------------------- the occlusion flicker probe (playtest 2026-10-26)

        /// <summary>The user's "a lot of flickering of buildings" (build 46): the top suspect is the engine's occlusion culling
        /// on our streamed pieces (fades are off for pieces since d318e299; the stand-in double-draw check never fired). At
        /// Epicrotea's market and gate (the pair harness's cameras, pairs.tsv + frames.tsv), in three states -- occlusion as
        /// shipped, the pieces exempt (EntityFlags.NoOcclusionCulling: battle_settings occlusion_culling=0, the fix), and
        /// the scene's occlusion mode off -- each spot gets: 10 s of a fixed camera and 10 s of a slow 90-degree pan, every
        /// frame's render-object counts sampled (RenderAllocPatch.FrameObjects: one-frame drops are objects culled for a
        /// frame), then 20 shots at 1 s intervals (flickocc_&lt;state&gt;_&lt;spot&gt;_&lt;i&gt;.png; tools/flicker_diff.py
        /// compares consecutive shots), and FlickerAb's double-draw report. Unattended, ~5 min:
        /// livingnew town_EN1 1 15 dn:flickocc.</summary>
        private IEnumerator<float> FlickOcc()
        {
            Scene scene = Mission.Scene;
            var spots = AutoTestPair.Spots();
            var frames = AutoTestPair.Frames();
            if (!frames.TryGetValue("town_EN1", out AutoTestPair.Frame frame)) { Record("  no town_EN1 frame in pair_frames.tsv"); yield break; }
            CampaignTicker.ForcedHour = 11f;
            Gameplay.Party.PartyPresence.HiddenForTests = true;
            yield return 2f;
            string[] states = { "shipped", "tickgate_off", "gated_exempt", "pieces_exempt", "scene_off" };
            // The boxes of our loaded pieces as they are (run with set:piece_bounds_refresh=0 for the old load path).
            Record($"  bounds audit, our pieces as loaded (piece_bounds_refresh {(BattleSettings.PieceBoundsRefresh ? 1 : 0)}; {FlickerAb.BoundsPieces} refreshed on load, " +
                   $"{FlickerAb.BoundsStale} boxes moved then): {BoundsAudit.Audit(NativeSettlementLoader.LoadedRoots().Select(x => x.Item2), false)}");
            string[] names = { "market", "gate" };
            foreach (string state in states)
            {
                int flagged = 0;
                if (state == "tickgate_off")
                {
                    // The tick gate's 1,179 dont-tick-children entities (native has none): every root ticked again.
                    Record($"  {TickGate.Report}; gate off for this state");
                    TickGate.Active = false;
                }
                if (state == "gated_exempt")
                {
                    // The gate back on, its gated roots' trees exempt from occlusion culling (tick_gate_no_occlusion).
                    TickGate.ExemptGatedNow = true;
                    TickGate.Active = true;
                    yield return 3f;   // the gate re-settles every root (a full pass), flagging as it gates
                    int ex = 0;
                    foreach (GameEntity g in TickGate.GatedRoots()) ex += FlickerAb.FlagTree(g, true);
                    flagged = ex;
                    Record($"  {TickGate.Report}; {TickGate.GatedRoots().Count} gated roots exempt");
                }
                if (state == "pieces_exempt")
                {
                    TickGate.ExemptGatedNow = false;
                    flagged = FlickerAb.PiecesNoOcclusion(true);
                }
                if (state == "scene_off") { FlickerAb.PiecesNoOcclusion(false); scene.SetOcclusionMode(false); }
                Record($"  [{state}]{(flagged > 0 ? $" {flagged:N0} entities exempt" : "")}");
                foreach (string name in names)
                {
                    AutoTestPair.Spot spot = spots.FirstOrDefault(s => s.Id == "town_EN1" && s.Name == name);
                    if (spot.Name == null) { Record($"    no spot {name}"); continue; }
                    _pairCam = AutoTestPair.PlacePairCamera(Mission, "town_EN1", name, _pairCam, out string note);
                    _pairId = "town_EN1"; _pairSpot = name;
                    if (_pairCam == null) { Record($"    {name}: no camera ({note})"); continue; }
                    Vec3 eye = spot.OnGround(scene, frame.ToWorld(spot.Scene));
                    float yaw = frame.YawToWorld(spot.Yaw), pitch = spot.Pitch * WorldClock.Deg;
                    // Streaming settles at the spot (the town is in from the start; the first visit may still load pieces).
                    var loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
                    float settle = 0f;
                    while (settle < 40f && loader != null && !loader.StreamComplete("town_EN1")) { yield return 1f; settle += 1f; }
                    yield return 3f;
                    foreach (string phase in new[] { "fixed", "pan" })
                    {
                        var samples = new List<int>();
                        var sw = Stopwatch.StartNew();
                        while (sw.Elapsed.TotalSeconds < 10.0)
                        {
                            float y = phase == "pan" ? yaw - 45f + 90f * (float)(sw.Elapsed.TotalSeconds / 10.0) : yaw;
                            _pairCam.Frame = Camera.ConstructCameraFromPositionElevationBearing(eye, pitch, -y * WorldClock.Deg);
                            (int a, int b) = RenderAllocPatch.FrameObjects();
                            if (a >= 0) samples.Add(Math.Max(a, b));
                            yield return 0f;
                        }
                        Record($"    {name} {phase}: {Drops(samples)}");
                    }
                    _pairCam.Frame = Camera.ConstructCameraFromPositionElevationBearing(eye, pitch, -yaw * WorldClock.Deg);
                    yield return 1f;
                    for (int i = 0; i < 20; i++)
                    {
                        Shot($"flickocc_{state}_{name}_{i:00}");
                        yield return 1f;
                    }
                    Record($"    {name} shots: flickocc_{state}_{name}_00..19; {FlickerAb.StandInReport}");
                }
            }
            scene.SetOcclusionMode(true);
            FlickerAb.PiecesNoOcclusion(!BattleSettings.OcclusionCulling);
            AutoTestPair.ReleasePairCamera(Mission, _pairCam);
            CampaignTicker.ForcedHour = -1f;
            Gameplay.Party.PartyPresence.HiddenForTests = false;
            Record("  ANSWER: drops (frames whose render objects fall >8% below both neighbours' median) and diff spikes " +
                   "(python tools/flicker_diff.py <screens> flickocc_) in 'shipped' but not in 'pieces_exempt' name occlusion culling " +
                   "of our pieces. 'tickgate_off' clean: the tick gate's untickled children are culled on stale state -- if " +
                   "'gated_exempt' is clean too, ship tick_gate_no_occlusion=1 (far roots only, keeps the gate's CPU saving and most " +
                   "of the culling). Only 'pieces_exempt' clean: occlusion_culling=0, priced first. (bounds_refreshed of 58fd8467 " +
                   "was not: 0 stale boxes.) Drops in all states: not occlusion.");
        }

        /// <summary>A render-object series: frames, mean, and one-frame drops -- a sample more than 8% (and 15%) under the
        /// median of its neighbours within 3 frames either side, back up after (an object set culled for a frame).</summary>
        private static string Drops(List<int> s)
        {
            if (s.Count < 8) return $"{s.Count} samples (too few)";
            int d8 = 0, d15 = 0, worst = 0;
            for (int i = 3; i < s.Count - 3; i++)
            {
                var around = new List<int>();
                for (int k = i - 3; k <= i + 3; k++) if (k != i) around.Add(s[k]);
                around.Sort();
                int med = around[around.Count / 2];
                if (med <= 0) continue;
                float f = (med - s[i]) / (float)med;
                if (f > 0.08f) d8++;
                if (f > 0.15f) d15++;
                worst = Math.Max(worst, med - s[i]);
            }
            return $"{s.Count} frames, render objects mean {s.Average():F0} (min {s.Min()}, max {s.Max()}); one-frame drops >8% {d8}, >15% {d15}, worst {worst} objects";
        }

        // ---------------------------------------------------------------- S3: static shadows

        private IEnumerator<float> S3()
        {
            Scene scene = Mission.Scene;
            // No walking parties: at the test's fast clock their spawns crashed the mission tick (Native+0x5FF6EB, run 163952).
            Gameplay.Party.PartyPresence.HiddenForTests = true;
            try { TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.IgnoreByOtherPartiesTill(TaleWorlds.CampaignSystem.CampaignTime.HoursFromNow(10000f)); } catch (Exception) { }
            foreach (bool off in new[] { false, true })
            {
                if (off && !AtmosphereBlock.TryDisableStaticShadows(scene, out string why)) { Record("  static shadows cannot be switched off here: " + why); yield break; }
                string label = off ? "static shadows OFF" : "static shadows as loaded";
                CampaignTicker.ForcedHour = -1f;   // the moving sun (the test's time scale)
                yield return 3f;
                Begin(label + ", moving sun");
                yield return 20f;
                Record($"  {label}, moving sun: {End()}");
                foreach (float h in new[] { 8f, 17f })
                {
                    CampaignTicker.ForcedHour = h;
                    yield return 3f;
                    WorldClock.Sky s = AtmosphereDirector.Current?.Sky ?? WorldClock.Now();
                    Face((s.SunBearing + 90f) % 360f);
                    yield return 1f;
                    Shot($"dn_s3_{(off ? "off" : "on")}_{h:00}");
                    Begin($"{label} at {h:00}:00");
                    yield return 6f;
                    Record($"  {label} at {h:00}:00: {End()}");
                }
            }
            Record("  ANSWER: the GPU cost of turning static shadows off = frame ms difference; stale bakes show as terrain shadows that disagree with object shadows in the 'on' shots");
        }

        // ---------------------------------------------------------------- S4: the season switch

        private IEnumerator<float> S4()
        {
            foreach ((string label, int target, int path) in new[] { ("split to winter", 2, 1), ("split back to summer", 0, 1),
                         ("native to winter", 2, 2), ("native back to summer", 0, 2) })
            {
                long cache0 = ShaderCacheBytes();
                Begin(label + " (switch frames)");
                SeasonSwitch sw = SeasonSwitch.Start(Mission, target, path);
                if (sw == null) { Record("  no switch"); yield break; }
                while (!sw.Step()) yield return 0f;
                Window w = End();
                Record($"  {label}: {sw.Report()}; switch frames: {w}; shader cache {(ShaderCacheBytes() - cache0) / 1048576.0:+0.0;-0.0} MB");
                Begin(label + ", 30 s after");
                yield return 30f;
                Record($"  {label}, 30 s after: {End()}; private {Private() / 1048576} MB");
                Face(0f);
                yield return 1f;
                Shot($"dn_s4_{label.Replace(' ', '_')}");
                Face(180f);
                yield return 1f;
                Shot($"dn_s4_{label.Replace(' ', '_')}_south");
                yield return 30f;
                Record($"  {label}, 60 s after: private {Private() / 1048576} MB");
            }
            Record("  ANSWER: per-step costs decide split against native; the 'after' windows show streaming hitches; shots show leafless trees and snow cover");
        }

        private static long ShaderCacheBytes()
        {
            long total = 0;
            foreach (string dir in new[] { @"C:\ProgramData\Mount and Blade II Bannerlord\Shaders", Path.Combine(WorldData.Root, "SceneObj", "cwe_naval_full", "ShaderCache") })
            {
                try
                {
                    if (Directory.Exists(dir)) total += new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
                }
                catch (Exception)
                {
                }
            }
            return total;
        }

        // ---------------------------------------------------------------- S5: weather

        private IEnumerator<float> S5()
        {
            Scene scene = Mission.Scene;
            var steps = new List<(string, WorldWeather.Kind, float)>
            {
                ("clear", WorldWeather.Kind.Clear, 0f), ("rain", WorldWeather.Kind.Rain, 0.5f), ("heavy rain (density only)", WorldWeather.Kind.Rain, 1f),
                ("clear", WorldWeather.Kind.Clear, 0f)
            };
            foreach (var step in steps) foreach (float f in WeatherStep(scene, step)) yield return f;
            SeasonSwitch sw = SeasonSwitch.Start(Mission, 2, 1);
            while (sw != null && !sw.Step()) yield return 0f;
            Record("  " + sw?.Report());
            foreach (var step in new[] { ("snow", WorldWeather.Kind.Snow, 0.6f), ("clear", WorldWeather.Kind.Clear, 0f) })
                foreach (float f in WeatherStep(scene, step)) yield return f;
            sw = SeasonSwitch.Start(Mission, 0, 1);
            while (sw != null && !sw.Step()) yield return 0f;
            Record("  ANSWER: rain starts and stops live if each type change recreated the object once and its switch frames stay under 20 ms");
        }

        private IEnumerable<float> WeatherStep(Scene scene, (string Label, WorldWeather.Kind Kind, float Density) step)
        {
            IntPtr before = WorldWeather.ObjectPointer(scene);
            Begin(step.Label + " (switch)");
            bool rebuild = WorldWeather.Set(scene, step.Kind, step.Density);
            yield return 0.3f;
            Window w = End();
            IntPtr after = WorldWeather.ObjectPointer(scene);
            Record($"  weather {step.Label}: rebuild asked {rebuild}, object 0x{before.ToInt64():X} -> 0x{after.ToInt64():X} ({(before != after ? "recreated" : "same")}); switch frames {w}");
            yield return 4f;
            Shot($"dn_s5_{step.Label.Split(' ')[0]}_{_shotIndex}");
            Begin(step.Label + " (steady)");
            yield return 6f;
            Record($"  weather {step.Label}, steady: {End()}");
        }

        // ---------------------------------------------------------------- S6: lights at a lit town

        private IEnumerator<float> S6()
        {
            Scene scene = Mission.Scene;
            yield return 10f;   // streaming at night: the torches came in lit
            var cycles = new List<GameEntity>();
            scene.GetAllEntitiesWithScriptComponent<LightCycle>(ref cycles);
            Vec3 me = Agent.Main?.Position ?? Vec3.Zero;
            var lights = new List<(GameEntity Entity, Light Light, float Distance)>();
            foreach (GameEntity e in cycles)
            {
                float dist = (e.GlobalPosition - me).Length;
                if (dist > 120f) continue;
                foreach (GameEntity c in Self(e))
                {
                    Light l = c.GetLight();
                    if (l != null) lights.Add((c, l, dist));
                }
            }
            lights.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            Record($"  {cycles.Count} LightCycle entities in the scene, {lights.Count} lights within 120 m ({lights.Count(l => l.Light.ShadowEnabled)} shadowed)");
            var shadowWas = lights.Select(l => l.Light.ShadowEnabled).ToList();
            Face(0f);
            foreach ((string label, Action apply) in new (string, Action)[]
            {
                ("as streamed", () => { }),
                ("all lights off", () => { foreach (var l in lights) l.Light.SetVisibility(false); }),
                ("budget 48 lit, 8 shadowed", () => { for (int i = 0; i < lights.Count; i++) { lights[i].Light.SetVisibility(i < 48); lights[i].Light.ShadowEnabled = i < 8 && shadowWas[i]; } }),
                ("all lit, all shadowed", () => { foreach (var l in lights) { l.Light.SetVisibility(true); l.Light.ShadowEnabled = true; } }),
            })
            {
                apply();
                yield return 2f;
                Begin(label);
                yield return 20f;
                Record($"  lights {label}: {End()}; director {AtmosphereDirector.Current?.LastFrameMs:F3} ms");
                Shot($"dn_s6_{label.Split(' ')[0]}_{label.Split(' ').Last()}");
            }
            for (int i = 0; i < lights.Count; i++) { lights[i].Light.SetVisibility(true); lights[i].Light.ShadowEnabled = shadowWas[i]; }
            Record("  ANSWER: the budget row against 'all off' is the light cost to keep under 1.5 ms");
        }

        private static IEnumerable<GameEntity> Self(GameEntity e)
        {
            yield return e;
            foreach (GameEntity c in e.GetChildren())
                foreach (GameEntity g in Self(c)) yield return g;
        }

        // ---------------------------------------------------------------- Soak: a day fast, a day at x1

        private IEnumerator<float> Soak()
        {
            Scene scene = Mission.Scene;
            float fastScale = CampaignTicker.TimeScale;
            double start = CampaignTime.Now.ToHours;
            int lastHour = -1, weatherStep = 0;
            AtmosphereDirector d = AtmosphereDirector.Current;
            int refresh0 = d?.EnvmapRefreshes ?? 0, skybox0 = d?.SkyboxCrossings ?? 0, weather0 = d?.WeatherRebuilds ?? 0;
            bool slowDay = false;
            int banditDays = 0;
            Record($"  gameplay night {(BattleSettings.NightFollowsSun ? "follows the sun" : "Native 22-02")}, bandit rescale {(NightBandits.On ? "on" : "off")} (counting nightly spawns)");
            Begin("soak");
            float logTimer = 0f;
            while (true)
            {
                double hours = CampaignTime.Now.ToHours - start;
                if (!slowDay && hours >= 24.0)
                {
                    slowDay = true;
                    CampaignTicker.TimeScale = 1f;
                    Record($"  first day done at x{fastScale}; one more day at x1");
                }
                if (hours >= 48.0 || (!slowDay && fastScale <= 1f && hours >= 24.0)) break;
                int hour = (int)(CampaignTime.Now.ToHours % 24.0);
                if (hour != lastHour)
                {
                    lastHour = hour;
                    Shot($"dn_soak_{(int)(hours / 24.0)}_{hour:00}");
                    if (hour % 3 == 0)
                    {
                        // Weather cycles: clear, rain, heavy, clear (snow when the season is winter).
                        weatherStep++;
                        WorldWeather.Kind k = (weatherStep % 4) switch { 1 => WorldWeather.Kind.Rain, 2 => WorldWeather.Kind.Rain, _ => WorldWeather.Kind.Clear };
                        WorldWeather.Set(scene, k, weatherStep % 4 == 2 ? 1f : 0.5f);
                    }
                }
                while (banditDays < NightBandits.Days.Count) Record("  bandits: " + NightBandits.Days[banditDays++]);
                if ((logTimer -= 0.5f) <= 0f)
                {
                    logTimer = 10f;
                    Window w = End();
                    Record($"  t+{hours:F1} h: {w}; private {Private() / 1048576} MB; envmap refreshes {d?.EnvmapRefreshes - refresh0}, skybox switches {d?.SkyboxCrossings - skybox0}, " +
                           $"weather rebuilds {d?.WeatherRebuilds - weather0}; {d?.Report()}");
                    Begin("soak");
                }
                yield return 0.5f;
            }
            End();
            CampaignTicker.TimeScale = fastScale;
        }

        // ---------------------------------------------------------------- Dusk: the 20:29 crash

        private IEnumerator<float> Dusk()
        {
            Begin("dusk sweep");
            for (float h = 20.30f; h <= 20.70f; h += 0.002f)
            {
                CampaignTicker.ForcedHour = h;
                yield return 0.5f;
            }
            Record($"  hours 20.30-20.70 swept in 100 s: {End()} -- no crash");
            CampaignTicker.ForcedHour = -1f;
        }

        // ---------------------------------------------------------------- helpers

        private sealed class Window
        {
            public string Name;
            public readonly List<float> Frames = new List<float>();
            public void Add(float ms) => Frames.Add(ms);

            public override string ToString()
            {
                if (Frames.Count == 0) return $"[{Name}] no frames";
                var s = Frames.OrderBy(v => v).ToList();
                return $"[{Name}] {Frames.Count} frames, median {s[s.Count / 2]:F1} ms, mean {Frames.Average():F1}, p95 {s[(int)(s.Count * 0.95f)]:F1}, worst {s.Last():F0}, over 50 ms {Frames.Count(v => v > 50f)}";
            }
        }

        private void Begin(string name) => _window = new Window { Name = name };

        private Window End()
        {
            Window w = _window ?? new Window { Name = "none" };
            _window = null;
            return w;
        }

        /// <summary>The player and the camera toward a compass bearing (as AutoTestLiving's spot view: the agent's look
        /// direction and MissionScreen.CameraBearing / CameraElevation), pitched by elevation radians.</summary>
        private static void Face(float bearing, float elevation = -0.05f)
        {
            Agent me = Agent.Main;
            if (me == null) return;
            try
            {
                float b = bearing * WorldClock.Deg;
                Vec3 d = new Vec3(MathF.Sin(b), MathF.Cos(b), 0f);
                me.LookDirection = new Vec3(d.x, d.y, elevation).NormalizedCopy();
                object top = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem")?.GetProperty("TopScreen")?.GetValue(null);
                if (top != null && top.GetType().Name == "MissionScreen")
                {
                    top.GetType().GetProperty("CameraBearing")?.SetValue(top, d.RotationZ);
                    top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { elevation });
                }
            }
            catch (Exception)
            {
            }
        }

        private Camera _pairCam;
        private bool _usePairCam = true;
        private string _pairId = "town_EN1", _pairSpot = "market";

        private void Shot(string tag)
        {
            try
            {
                // The pair camera again (a state change may have put the screen's own camera back); the plain Face() of
                // the player under it is harmless.
                if (_pairCam != null && _usePairCam) AutoTestPair.PlacePairCamera(Mission, _pairId, _pairSpot, _pairCam, out _);
                string dir = Path.Combine(ModulePaths.Own, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, tag + ".png"));
                _skipFrames = 3;
                _shotIndex++;
            }
            catch (Exception)
            {
            }
        }

        private static long Private()
        {
            Process p = Process.GetCurrentProcess();
            p.Refresh();
            return p.PrivateMemorySize64;
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("day/night test: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "daynight_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }

        protected override void OnEndMission()
        {
            Running = false;
            base.OnEndMission();
        }
    }
}
