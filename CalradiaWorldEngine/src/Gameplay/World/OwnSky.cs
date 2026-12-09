using System;
using System.IO;
using Path = System.IO.Path;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// A sky panorama of our own on the world's skybox (tools/design/OWN_SKY.md; battle_settings sky_own, default 0).
    /// The engine's skybox rebuild (bit 3, running build 0x1C12E0) copies the `skybox` material, sets texture slot 0 to the
    /// atmosphere's sky texture BY POINTER, adds `use_360_panaroma` for a type-1 panorama, and puts the copy on the
    /// `__skybox__` entity's mesh. Here the same is done from managed code: Scene.GetSkyboxMesh, a copy of whatever material
    /// the engine put there, our texture in slot 0, the panorama flag, Mesh.SetMaterial. A later rebuild (a curve keyframe
    /// changing the sky, the weather) puts native's material back; every frame the mesh's material is compared with ours and
    /// ours goes back on. The sun disc stays the engine's (slot 4, drawn at the live sun direction), so a panorama of ours
    /// must carry no sun of its own.
    ///   sky_own=1  a procedural sky made here (RGBA8, Texture.CreateFromByteArray), its glow at the live sun.
    ///   sky_own=2  a DDS of ours: sky_own_file in RuntimeAssets/sky (Texture.LoadTextureFromPath).
    ///   sky_own=4  a texture of the game's by name (sky_own_name), e.g. native's photo sky or its shipped Poly Haven HDRIs.
    ///   sky_own=5  our own sky shader (Shaders/cwe_sky.rs, SkyShaderHook): scattering at the live sun, clouds from the ground's
    ///              cloud-shadow field; parameters in a 1x1 texture in slot 1 (sky_own_sky_gain, _cloud_gain, _cloud_km).
    ///   sky_own_layout=360 (equirectangular, the default) or dome (native's type 0: the upper hemisphere fills the texture).
    ///   sky_own_probe=1 logs the skybox mesh, material and textures.
    /// </summary>
    public static class OwnSky
    {
        private static Material _ours, _native;
        private static Texture _texture, _noise;
        private static string _key = "";
        private static int _applied, _reapplied;
        private static bool _probed, _failed;
        /// <summary>The panorama's own sun (math angle atan2(y, x), x east, y north, degrees) at skybox rotation 0; NaN = unknown
        /// (no turning).</summary>
        private static float _sunAngle = float.NaN;
        public static string Report { get; private set; } = "";

        /// <summary>The world closes: the shader hook comes off (OWN_SKY.md: every engine change is undone with the world).</summary>
        public static void End()
        {
            try { SkyCreateHook.Disarm("world close"); }
            catch (Exception e) { Log.Info($"own sky end (create hook): {e.GetType().Name}: {e.Message}"); }
            try { SkyShaderHook.Remove(); if (_gaveUp) SkyShaderHook.ForgetCachedAtClose(); }
            catch (Exception e) { Log.Info($"own sky end: {e.GetType().Name}: {e.Message}"); }
            while (SkyShaderHook.Messages.TryDequeue(out string line)) Log.Info(line);
            if (SkyCreateHook.Arms > 0) Log.Info($"sky create hook: this world {SkyCreateHook.Arms} arms, {SkyCreateHook.Hits} hits, {SkyCreateHook.Restores} restores");
        }

        private static bool _loadingSeen, _loadingDownLogged;
        private static int _redirects0;   // SkyShaderHook.Redirects at this world's start
        // The fail-safe of sky_own=5 (FailSafe): when our material first went on in this world (Stopwatch ticks, 0 = not yet),
        // the frames since, whether the create hook armed, the compile failures at this world's start -- and, kept for the
        // whole session (never reset), why our sky cannot work here: native's sky from then on, in every later world too.
        private static long _onAt;
        private static int _onFrames, _failures0;
        private static bool _armOk, _gaveUp;   // (_gaveUp: the fail-safe ran in this world)
        private static string _sessionOff;

        /// <summary>For OwnSkyLoadGate: our material is on the skybox mesh; own sky gave up; our compiles this world and this
        /// session; how long our material has been on in this world.</summary>
        public static bool On => _ours != null;
        public static bool Failed => _failed || _sessionOff != null;
        public static int CompiledThisWorld => SkyShaderHook.Redirects - _redirects0;
        public static int CompiledThisSession => SkyShaderHook.Redirects;
        public static double OnForSeconds => _onAt == 0 ? 0.0 : (System.Diagnostics.Stopwatch.GetTimestamp() - _onAt) / (double)System.Diagnostics.Stopwatch.Frequency;

        public static void Reset()
        {
            _ours = _native = null;
            _texture = null;
            _key = "";
            _applied = _reapplied = 0;
            _probed = _failed = false;
            _sunAngle = float.NaN;
            _noise = null;
            _speed = 0f;
            _presetAmount = 0f; _presetContrast = 1f; _wroteAmount = _wroteContrast = float.NaN; _drawAmount = _drawContrast = 1f; _duskGain = _duskLogged = 1f; _loggedMode = _loggedAmount = float.NaN;
            _loadingSeen = _loadingDownLogged = false;
            SkyCreateHook.ResetCounts();
            _redirects0 = SkyShaderHook.Redirects;
            _failures0 = SkyShaderHook.Failures;
            _onAt = 0;
            _onFrames = 0;
            _armOk = _gaveUp = false;
            _paramRa = _paramDec = -1;
            _paramKey = "";
            Report = "";
        }

        /// <summary>Every frame, after the director's commit.</summary>
        public static void Frame(Scene scene)
        {
            if (scene == null || _failed) return;
            while (SkyShaderHook.Messages.TryDequeue(out string line)) Log.Info(line);
            SkyCreateHook.Tick();
            int mode = BattleSettings.SkyOwn;
            if (mode == 5 && _sessionOff != null)
            {
                // An earlier world of this session found our sky cannot work here: native's sky, nothing installed or armed.
                _failed = true;
                Report = "own sky: off for this session, native's sky (" + _sessionOff + ")";
                Log.Info(Report);
                return;
            }
            if (mode == 5 && !_loadingDownLogged)
            {
                // Where the one-off compile falls (the coordinator: in the load, never mid-play): the frame the loading
                // screen goes down, against the hook's arm / hit lines.
                bool up = false;
                try { up = TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive; } catch { }
                if (up) _loadingSeen = true;
                else { _loadingDownLogged = true; Log.Info($"own sky: loading screen down (seen up before: {_loadingSeen}); our sky handed over so far {SkyShaderHook.Redirects} ({SkyShaderHook.CacheHits} from our module's cache), create hook hits {SkyCreateHook.Hits}"); }
            }
            try
            {
                if (mode == 0)
                {
                    if (_ours != null) Restore(scene);
                    if (BattleSettings.SkyOwnProbe && !_probed) Probe(scene, "native");
                    return;
                }
                if (mode == 5 && FailSafe(scene)) return;
                string key = $"{mode}|{BattleSettings.SkyOwnFile}|{BattleSettings.SkyOwnName}|{BattleSettings.SkyOwnLayout}|{BattleSettings.SkyOwnGain:R}|{BattleSettings.SkyOwnSrgb}|{BattleSettings.SkyOwnCover:R}|{BattleSettings.SkyOwnFlags}|{BattleSettings.SkyOwnSkyGain:R}|{BattleSettings.SkyOwnCloudGain:R}|{BattleSettings.SkyOwnCloudKm:R}";   // (cloud scale and speed are written live, no rebuild)
                Mesh mesh = scene.GetSkyboxMesh();
                if (mesh == null) { Report = "own sky: no skybox mesh yet"; return; }
                Material current = mesh.GetMaterial();
                if (key != _key)
                {
                    if (BattleSettings.SkyOwnProbe && !_probed) Probe(scene, "native, before ours");
                    _key = key;
                    _texture = MakeTexture(scene, mode, mesh, out string what);
                    Report = "own sky: " + what;
                    Log.Info("own sky: " + what);
                    if (_texture == null)
                    {
                        // sky_own=5 that cannot start (no source, no import to hook): native's sky for the session, and the
                        // load gate lets the loading screen go at once instead of waiting out sky_own_gate_s in every world.
                        // (_ours still names an earlier material of ours, if one is on the mesh: GiveUp takes it off.)
                        if (mode == 5) GiveUp(scene, what, session: true);
                        else _ours = null;
                        return;
                    }
                    _ours = null;
                }
                if (_texture == null) return;
                if (_ours != null && current != null && current.Pointer == _ours.Pointer) { Follow(scene, mesh); if (mode == 5) { CloudField(scene); SunParam(); Stars(scene, mesh); } return; }
                // Native's material is on (first time, or a rebuild since): ours is a copy of it with our texture.
                if (current != null && (_ours == null || current.Pointer != _ours.Pointer)) _native = current;
                Material basis = _native ?? Material.GetFromResource("skybox");
                if (basis == null) { Report = "own sky: no skybox material"; return; }
                Material m = basis.CreateCopy();
                if (mode == 5)
                {
                    // Our shader: native's own sky texture stays in slot 0 (the night's stars), our parameters go in slot 1,
                    // and the marker pair makes the engine compile our source for this material (SkyShaderHook).
                    m.SetTexture(Material.MBTextureType.DiffuseMap2, _texture);
                    if (_noise == null)
                    {
                        byte[] atlas = null;
                        long noiseMs = 0;
                        string from = "made";
                        if (BattleSettings.SkyOwnNoiseFile)
                        {
                            // sky_own_noise_file: the same bytes, made offline (CloudNoiseFileTests), read instead of made.
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            string path = Path.Combine(ModulePaths.Own, "RuntimeAssets", "sky", CloudNoise.FileName);
                            try { if (File.Exists(path) && CloudNoise.FromDds(File.ReadAllBytes(path), out byte[] shipped)) { atlas = shipped; from = "read from " + CloudNoise.FileName; } }
                            catch (Exception e) { Log.Info($"own sky: cloud noise file {path}: {e.GetType().Name}: {e.Message}"); }
                            if (atlas == null) Log.Info($"own sky: cloud noise file {path} missing or not our layout: made instead");
                            noiseMs = sw.ElapsedMilliseconds;
                        }
                        if (atlas == null) atlas = CloudNoise.Atlas(out noiseMs);
                        _noise = Texture.CreateFromByteArray(atlas, CloudNoise.Size, CloudNoise.Size);
                        _noise?.SetTextureAsAlwaysValid();
                        Log.Info($"own sky: cloud noise {CloudNoise.Size}x{CloudNoise.Size} (64^3 Perlin-Worley / Worley) {from} in {noiseMs} ms");
                    }
                    if (_noise != null) m.SetTexture(Material.MBTextureType.BumpMap, _noise);
                    m.AddMaterialShaderFlag("use_cubemap", true);
                    m.AddMaterialShaderFlag("use_360_panaroma", true);
                }
                else
                {
                    m.SetTexture(Material.MBTextureType.DiffuseMap, _texture);
                    bool want360 = BattleSettings.SkyOwnLayout != "dome";
                    m.RemoveMaterialShaderFlag("use_cubemap");
                    if (want360) m.AddMaterialShaderFlag("use_360_panaroma", true);
                    else m.RemoveMaterialShaderFlag("use_360_panaroma");
                }
                // sky_own_flags: more of the skybox shader's flags. A combination native never uses is missing from the
                // shader cache (.sack), and the engine then compiles skybox.rs at run time ("Missing shader from sack",
                // 0x2C3CE0 -> 0x1DD920 -> D3DCompileFromFile): the door for a sky shader of ours (OWN_SKY.md route A).
                // Quiet (showErrors false), as the other material flags we add: a name the skybox shader does not declare
                // must not raise the engine's error box in an unattended run; the read-back below shows what took.
                // 2026-11-12: with the vanilla pack back (restored 11-10) the marker pair alone is IN the pack -- no compile,
                // native's skybox shader draws our dummy texture -- so a third flag is needed to reach the compile again.
                foreach (string f in BattleSettings.SkyOwnFlags.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) m.AddMaterialShaderFlag(f.Trim(), false);
                if (mode == 5 && SkyShaderHook.Redirects == _redirects0 && SkyCreateHook.Hits == 0 && !SkyCreateHook.Armed)
                {
                    // The pack holds this permutation: its pixel shader's creation is failed once so the engine compiles
                    // ours (SkyCreateHook); armed just before the material goes on, put back at the hit or a timeout.
                    if (SkyCreateHook.Arm(out string whyNot)) _armOk = true;
                    else Log.Info("sky create hook: not armed -- " + whyNot);
                }
                mesh.SetMaterial(m);
                if (_onAt == 0) _onAt = System.Diagnostics.Stopwatch.GetTimestamp();
                bool again = _ours != null;
                _ours = m;
                if (again) _reapplied++; else _applied++;
                Report = $"own sky: on ({_key}), applied {_applied}, put back after {_reapplied} rebuilds; texture {_texture.Name} {_texture.Width}x{_texture.Height}, {_texture.MemorySize} bytes";
                Log.Info(Report + $"; material flags 0x{m.GetShaderFlags():x} (native's 0x{basis.GetShaderFlags():x})");
                if (BattleSettings.SkyOwnProbe) Probe(scene, again ? "ours, after a rebuild" : "ours");
                if (!again && BattleSettings.SkyOwnEnvmap) AtmosphereDirector.Current?.ForceEnvmapRefresh();
                Follow(scene, mesh);
                if (mode == 5) { CloudField(scene); Stars(scene, mesh); }
            }
            catch (Exception e)
            {
                // (this world only: the next world tries again)
                GiveUp(scene, $"{e.GetType().Name}: {e.Message}", session: false);
            }
        }

        /// <summary>sky_own=5's fail-safe, every frame while our sky is wanted (always on; the user 2026-11-12: finished means
        /// safe on other GPUs and drivers). Our material draws our sky only once the engine has compiled our source for it;
        /// until then it is drawn by native's skybox shader with our parameter textures -- not a sky anyone should see. So:
        ///   - a compile of ours that failed (native's source was compiled in its place, SkyShaderHook): give up;
        ///   - our material on, no compile of ours in this whole session, and the wait over (sky_own_arm_ms + 5 s with the
        ///     create hook armed: its own timeout has passed; sky_own_no_compile_ms when it could not arm -- a wrapped device,
        ///     a moved engine site -- since a compile that needs no failed create lands within ~2 s): give up.
        /// Frames are counted too (60): a game that stood still (alt-tabbed in the load) has not had its chance yet.
        /// A session that has compiled our sky before is left alone: a later world may draw with the shaders the engine holds.
        /// Giving up = native's material back on the skybox, both hooks off, own sky off for the session (logged).</summary>
        private static bool FailSafe(Scene scene)
        {
            if (SkyShaderHook.Failures > _failures0)
                return GiveUp(scene, "our sky's compile failed (native's shader compiled in its place)", session: true);
            if (_ours == null || _onAt == 0) return false;
            _onFrames++;
            if (_onFrames == 120 && BattleSettings.SkyOwnFailsafeTest == 4) throw new InvalidOperationException("test: sky_own_failsafe_test=4");
            if (SkyShaderHook.Redirects > 0) return false;
            long ms = (System.Diagnostics.Stopwatch.GetTimestamp() - _onAt) * 1000 / System.Diagnostics.Stopwatch.Frequency;
            long limit = _armOk ? BattleSettings.SkyOwnArmMs + 5000 : BattleSettings.SkyOwnNoCompileMs;
            if (ms <= limit || _onFrames < 60) return false;
            return GiveUp(scene, $"no compile of ours within {ms} ms ({_onFrames} frames) of our material going on; create hook " +
                                 (_armOk ? $"armed, {SkyCreateHook.Hits} hits" : "not armed"), session: true);
        }

        /// <summary>Native's material back on the skybox (when ours is on it), the create hook disarmed, the compile hook off;
        /// own sky off for this world, or for the session. Always true (the caller returns).</summary>
        private static bool GiveUp(Scene scene, string why, bool session)
        {
            _failed = _gaveUp = true;
            if (session) _sessionOff = why;
            bool back = false;
            try { SkyCreateHook.Disarm("own sky gave up"); } catch (Exception e) { Log.Info($"own sky fail-safe (create hook): {e.GetType().Name}: {e.Message}"); }
            try
            {
                Mesh mesh = scene?.GetSkyboxMesh();
                Material current = mesh?.GetMaterial();
                if (mesh != null && current != null && _ours != null && current.Pointer == _ours.Pointer && _native != null)
                {
                    mesh.SetMaterial(_native);
                    back = true;
                }
            }
            catch (Exception e) { Log.Info($"own sky fail-safe (material): {e.GetType().Name}: {e.Message}"); }
            bool wasOn = _ours != null;
            _ours = null;
            _texture = null;
            try { SkyShaderHook.Remove(); } catch (Exception e) { Log.Info($"own sky fail-safe (compile hook): {e.GetType().Name}: {e.Message}"); }
            while (SkyShaderHook.Messages.TryDequeue(out string line)) Log.Info(line);
            Report = $"own sky: FAIL-SAFE -- {why}; " +
                     (back ? "native's material back on the skybox" : wasOn ? "our material was no longer on the skybox (native's is)" : "our material never went on (native's sky)") +
                     (session ? "; own sky off for this session (sky_own=0 turns it off for good)" : "; this world only");
            Log.Info(Report);
            try { if (back && BattleSettings.SkyOwnEnvmap) AtmosphereDirector.Current?.ForceEnvmapRefresh(); } catch { }
            return true;
        }

        private static void Restore(Scene scene)
        {
            Mesh mesh = scene.GetSkyboxMesh();
            Material current = mesh?.GetMaterial();
            if (mesh != null && current != null && current.Pointer == _ours.Pointer && _native != null) mesh.SetMaterial(_native);
            _ours = null;
            _texture = null;
            _key = "";
            _sunAngle = float.NaN;
            Report = "own sky: off, native's material back";
            Log.Info(Report);
            if (BattleSettings.SkyOwnEnvmap) AtmosphereDirector.Current?.ForceEnvmapRefresh();
        }

        private static Texture MakeTexture(Scene scene, int mode, Mesh mesh, out string what)
        {
            what = "";
            Texture t = null;
            if (mode == 2)
            {
                string dir = Path.Combine(ModulePaths.Own, "RuntimeAssets", "sky");
                string file = BattleSettings.SkyOwnFile;
                if (!File.Exists(Path.Combine(dir, file))) { what = $"no {file} in {dir}"; return null; }
                t = Texture.LoadTextureFromPath(file, dir);
                what = $"file {file}";
                _sunAngle = SidecarSunAngle(Path.Combine(dir, Path.ChangeExtension(file, ".json")));
                if (!float.IsNaN(_sunAngle)) what += $" (its sun at {_sunAngle:F1} deg)";
            }
            else if (mode == 5)
            {
                if (!SkyShaderHook.Install(out string why)) { what = "shader sky: " + why; return null; }
                Celestial c0 = CelestialNow();
                t = ParamTexture(TrueSun(), c0, out _paramSun);
                _paramRa = c0.RaMoon16; _paramDec = c0.DecMoon16; _paramKey = NightKey();
                what = $"shader sky (sky gain {BattleSettings.SkyOwnSkyGain:F2}, cloud gain {BattleSettings.SkyOwnCloudGain:F2}, clouds at {BattleSettings.SkyOwnCloudKm:F1} km; compiles so far {SkyShaderHook.Compiles}, ours {SkyShaderHook.Redirects})";
            }
            else if (mode == 4)
            {
                string name = BattleSettings.SkyOwnName;
                t = Texture.CheckAndGetFromResource(name);
                what = $"the game's texture {name}";
                if (t == null) { what += ": not found"; return null; }
                t.PreloadTexture(true);
            }
            else
            {
                Vec3 sun = -scene.GetSunDirection();
                if (sun.LengthSquared < 0.5f) sun = AtmosphereDirector.Current?.Sky.Sun ?? new Vec3(0f, -0.7f, 0.7f);
                sun.Normalize();
                // Following the sun: made at rotation 0 and turned each frame; else made for the rotation in force now.
                float theta = BattleSettings.SkyOwnFollowSun ? 0f : mesh.GetVectorArgument2().x;
                _sunAngle = BattleSettings.SkyOwnFollowSun ? (float)(Math.Atan2(sun.y, sun.x) * 180.0 / Math.PI) : float.NaN;
                int w = BattleSettings.SkyOwnWidth, h = w / 2;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                byte[] px = Procedural(w, h, sun, theta, BattleSettings.SkyOwnGain, BattleSettings.SkyOwnSrgb, BattleSettings.SkyOwnCover, BattleSettings.SkyOwnLayout == "dome");
                long makeMs = sw.ElapsedMilliseconds;
                t = Texture.CreateFromByteArray(px, w, h);
                what = $"procedural {w}x{h} (sun toward ({sun.x:F3},{sun.y:F3},{sun.z:F3}), skybox rotation {theta:F1} deg, gain {BattleSettings.SkyOwnGain:F2}, srgb {BattleSettings.SkyOwnSrgb}, cover {BattleSettings.SkyOwnCover:F2}) in {makeMs} ms";
            }
            if (t == null) { what += ": the engine gave no texture"; return null; }
            t.SetTextureAsAlwaysValid();
            what += $" -> {t.Name} {t.Width}x{t.Height}, {t.MemorySize} bytes ({(t.Width * t.Height > 0 ? t.MemorySize / (double)(t.Width * t.Height) : 0):F2} B/px)";
            return t;
        }

        /// <summary>sky_own_follow_sun: the panorama turned about the vertical so its own sun stands under the engine's disc.
        /// The skybox shader samples the look direction turned by mesh vector argument 2 .x degrees (skybox.rsh), which the
        /// engine's 0x1C1050 sets from block+0x98 plus the north angle (scene+0x43C8) whenever it runs: both are written here,
        /// every frame after the director's commit, so a curve evaluation's own rotation never reaches a frame.</summary>
        private static void Follow(Scene scene, Mesh mesh)
        {
            if (!BattleSettings.SkyOwnFollowSun || float.IsNaN(_sunAngle)) return;
            Vec3 s = -scene.GetSunDirection();
            if (s.x * s.x + s.y * s.y < 1e-6f) return;
            float live = (float)(Math.Atan2(s.y, s.x) * 180.0 / Math.PI);
            float theta = _sunAngle - live;
            theta -= 360f * (float)Math.Floor((theta + 180f) / 360f);
            IntPtr p = AtmosphereBlock.Ptr(scene);
            float north = AtmosphereBlock.ReadFloat(p + AtmosphereBlock.NorthAngle);
            AtmosphereBlock.WriteFloat(p + AtmosphereBlock.Block + SkyboxRotation, theta - north);
            Vec3 a2 = mesh.GetVectorArgument2();
            if (Math.Abs(a2.x - theta) > 0.01f)
            {
                float w = System.Runtime.InteropServices.Marshal.ReadByte(p + AtmosphereBlock.RenderEnvmap) != 0 ? 1f : 0f;
                mesh.SetVectorArgument2(theta, a2.y, a2.z, w);
            }
        }

        /// <summary>sky_own=5: the cloud field the shader sky draws is the ground's cloud-shadow field, so its size and drift are
        /// the shadows' scale and speed (block+0x300, +0x304; CloudShadows): written every frame after the curves, bigger
        /// and faster than the photo presets' (0.27, 0.15: 617 m tiles, 1.75 m/s, which read as a mackerel sky in run
        /// 20261107_005219). Drift in m/s = 11.7 x speed; tile in m = 1 / (0.006 x scale).</summary>
        private static Vec3 _paramSun;

        /// <summary>sky_own=5's parameters, a 7 x 1 RGBA8 texture (6 x 1 before v16, 5 x 1 before v11) in slot 1:
        ///   (0, 0) sky gain / 16, cloud gain / 16, cloud height / 8 km, 255;
        ///   (1, 0) the real sun's direction x 0.5 + 0.5, a = 255 when known (cwe_sky.rs v9: twilight scatters from the real sun
        ///          though the engine's light is the moon after sunset);
        ///   (2, 0) v10's night: the moon's right ascension (turns, 16-bit hi, lo) and declination ((dec / 90) x 0.5 + 0.5, 16-bit);
        ///   (3, 0) latitude ((lat / 90) x 0.5 + 0.5), star gain / 8, moon gain / 64, moon radius in degrees / 2;
        ///   (4, 0) night base gain / 8, Milky Way gain / 8, moonlit-air gain / 8, a = 255 for our own night (sky_own_night);
        ///   (5, 0) v11: the moon's fill of its texture / 2, the stars' width in pixels / 4, 0, 255;
        ///   (6, 0) v16: the clouds' drawn amount, contrast / 8 (a = 255 when the shader takes them from here, sky_own_shadow_preset),
        ///          b = the sky's strength at dusk (v17: 255 = full, sky_own_dusk_match).
        /// (0, 0).a holds v11's flags: 1 the true look direction (sky_own_true_dir), 2 the clouds' jitter turning each frame
        /// (sky_own_cloud_jitter_anim), 4 the moon from native's moon texture (sky_own_moon_texture), 8 (v12) the stars, Milky Way and moon after native's fog (sky_own_points_after_fog). (v10 and before wrote 255
        /// there and read nothing.) Star gain is / 32 since v11 (/ 8 before).
        /// The stars' turn (the local sidereal angle) goes every frame through mesh vector argument 2 .x instead (Stars).</summary>
        private static Texture ParamTexture(Vec3 sun, Celestial c, out Vec3 used)
        {
            byte P(float v, float range) => (byte)Math.Max(0, Math.Min(255, Math.Round(v / range * 255f)));
            byte D(float v) => (byte)Math.Max(0, Math.Min(255, Math.Round((v * 0.5f + 0.5f) * 255f)));
            bool ok = sun.LengthSquared > 0.5f;
            used = sun;
            int ra = c.RaMoon16, dec = c.DecMoon16;
            bool night = BattleSettings.SkyOwnNight && c.Ok;
            int flags = (BattleSettings.SkyOwnTrueDir ? 1 : 0) | (BattleSettings.SkyOwnCloudJitterAnim ? 2 : 0) | (BattleSettings.SkyOwnMoonTexture ? 4 : 0) | (BattleSettings.SkyOwnPointsAfterFog ? 8 : 0)
                      | (BattleSettings.SkyOwnMoonTexDeg > 0f ? 16 : 0);
            return Texture.CreateFromByteArray(new byte[]
            {
                P(BattleSettings.SkyOwnSkyGain, 16f), P(BattleSettings.SkyOwnCloudGain, 16f), P(BattleSettings.SkyOwnCloudKm, 8f), (byte)flags,
                D(sun.x), D(sun.y), D(sun.z), (byte)(ok ? 255 : 0),
                (byte)(ra >> 8), (byte)(ra & 255), (byte)(dec >> 8), (byte)(dec & 255),
                D(WorldClock.Latitude / 90f), P(BattleSettings.SkyOwnStarGain, 32f), P(BattleSettings.SkyOwnMoonGain, 64f), P(BattleSettings.SkyOwnMoonDeg, 2f),
                P(BattleSettings.SkyOwnNightBase, 8f), P(BattleSettings.SkyOwnMilkyWay, 8f), P(BattleSettings.SkyOwnMoonSky, 8f), (byte)(night ? 255 : 0),
                P(BattleSettings.SkyOwnMoonFill, 2f), P(BattleSettings.SkyOwnStarSize, 4f), P(BattleSettings.SkyOwnMoonTexDeg, 4f), (byte)255,
                DrawAmountByte, DrawContrastByte, P(_duskGain, 1f), (byte)(ShadowMode != 0 ? 255 : 0),
            }, 7, 1);
        }

        /// <summary>The stars' frame for the shader, from the director's sky (WorldClock.At's own model): the local sidereal angle
        /// (the sun's hour angle plus its right ascension on the ecliptic), and the moon's right ascension (the sun's plus its
        /// phase) and declination, so the shader's moon stands exactly where WorldClock's does.</summary>
        private struct Celestial
        {
            public bool Ok;
            public double LstDegrees;
            public int RaMoon16, DecMoon16;
        }

        private static Celestial CelestialNow()
        {
            var c = new Celestial();
            AtmosphereDirector dir = AtmosphereDirector.Current;
            if (dir == null) return c;
            WorldClock.Sky s = dir.Sky;
            double deg = Math.PI / 180.0, eps = WorldClock.Obliquity * deg;
            double lambda = 2.0 * Math.PI * (s.YearProgress - 0.5) / 4.0;
            double raSun = Math.Atan2(Math.Cos(eps) * Math.Sin(lambda), Math.Cos(lambda));
            double h = 15.0 * (s.Hour - 12.0) * deg;
            double lst = h + raSun;
            double raMoon = raSun + 2.0 * Math.PI * s.MoonPhase;
            double decMoon = WorldClock.Obliquity * Math.Sin(lambda + 2.0 * Math.PI * s.MoonPhase) * deg;
            double turns(double a) { double t = a / (2.0 * Math.PI); return t - Math.Floor(t); }
            c.LstDegrees = turns(lst) * 360.0;
            c.RaMoon16 = (int)Math.Round(turns(raMoon) * 65536.0) & 0xFFFF;
            c.DecMoon16 = (int)Math.Max(0, Math.Min(65535, Math.Round((decMoon / (0.5 * Math.PI) * 0.5 + 0.5) * 65535.0)));
            c.Ok = !float.IsNaN(s.Hour);
            return c;
        }

        private static int _paramRa = -1, _paramDec = -1;
        private static string _paramKey = "";

        private static string NightKey() =>
            $"{BattleSettings.SkyOwnNight}|{BattleSettings.SkyOwnStarGain:R}|{BattleSettings.SkyOwnMoonGain:R}|{BattleSettings.SkyOwnMoonDeg:R}|" +
            $"{BattleSettings.SkyOwnNightBase:R}|{BattleSettings.SkyOwnMilkyWay:R}|{BattleSettings.SkyOwnMoonSky:R}|{WorldClock.Latitude:R}|" +
            $"{BattleSettings.SkyOwnTrueDir}|{BattleSettings.SkyOwnCloudJitterAnim}|{BattleSettings.SkyOwnMoonTexture}|{BattleSettings.SkyOwnMoonFill:R}|{BattleSettings.SkyOwnStarSize:R}|{BattleSettings.SkyOwnPointsAfterFog}|{BattleSettings.SkyOwnMoonTexDeg:R}|{_duskGain:R}|{ShadowMode}|{(ShadowMode != 0 ? DrawAmountByte * 256 + DrawContrastByte : 0)}";

        /// <summary>v10: every frame our material is on, the stars' turn -- the local sidereal angle in degrees -- in the skybox
        /// mesh's vector argument 2 .x (cwe_sky.rs ignores the panorama turn it carries for native's sky) and in the atmosphere
        /// block's skybox rotation less the north angle, which the engine's 0x1C1050 adds to make that argument whenever it runs
        /// (as Follow does for a panorama), so a curve evaluation never puts its own turn on a frame. Float precision every
        /// frame: the stars turn smoothly (15 degrees a game hour), never in steps.</summary>
        private static void Stars(Scene scene, Mesh mesh)
        {
            if (!BattleSettings.SkyOwnNight) return;
            Celestial c = CelestialNow();
            if (!c.Ok) return;
            float lst = (float)c.LstDegrees;
            IntPtr p = AtmosphereBlock.Ptr(scene);
            float north = AtmosphereBlock.ReadFloat(p + AtmosphereBlock.NorthAngle);
            AtmosphereBlock.WriteFloat(p + AtmosphereBlock.Block + SkyboxRotation, lst - north);
            Vec3 a2 = mesh.GetVectorArgument2();
            if (Math.Abs(a2.x - lst) > 1e-4f)
            {
                float w = System.Runtime.InteropServices.Marshal.ReadByte(p + AtmosphereBlock.RenderEnvmap) != 0 ? 1f : 0f;
                mesh.SetVectorArgument2(lst, a2.y, a2.z, w);
            }
        }

        /// <summary>The real sun (toward it, x east, y north, z up): the director's solar sun, which the engine's own light leaves
        /// for the moon after sunset; (0, 0, 0) when unknown.</summary>
        private static Vec3 TrueSun()
        {
            AtmosphereDirector dir = AtmosphereDirector.Current;
            if (dir == null) return Vec3.Zero;
            Vec3 s = dir.Sky.Sun;
            return s.LengthSquared > 0.5f ? s.NormalizedCopy() : Vec3.Zero;
        }

        /// <summary>A new parameter texture when the real sun has moved more than 0.3 degrees (8-bit directions hold ~0.45), the
        /// moon more than ~0.02 degrees (4 steps of its 16-bit right ascension or declination: ~4 real seconds at realpace), or a
        /// night setting changed.</summary>
        private static void SunParam()
        {
            if (_ours == null) return;
            Dusk(Mission.Current?.Scene);
            Vec3 sun = TrueSun();
            Celestial c = CelestialNow();
            string nk = NightKey();
            bool sunMoved = sun.LengthSquared > 0.5f && Vec3.DotProduct(sun, _paramSun) <= 0.999986f;
            int dra = Math.Abs(c.RaMoon16 - _paramRa);
            dra = Math.Min(dra, 65536 - dra);
            bool moonMoved = BattleSettings.SkyOwnNight && c.Ok && (dra >= 4 || Math.Abs(c.DecMoon16 - _paramDec) >= 4);
            if (!sunMoved && !moonMoved && nk == _paramKey) return;
            if (sun.LengthSquared < 0.5f) sun = _paramSun;
            Texture t = ParamTexture(sun, c, out _paramSun);
            if (t == null) return;
            _paramRa = c.RaMoon16; _paramDec = c.DecMoon16; _paramKey = nk;
            t.SetTextureAsAlwaysValid();
            _ours.SetTexture(Material.MBTextureType.DiffuseMap2, t);
            _texture = t;
        }

        private static float _speed, _presetAmount, _presetContrast = 1f, _wroteAmount = float.NaN, _wroteContrast = float.NaN;
        private static float _duskGain = 1f;

        /// <summary>sky_own_dusk_match: the scattered sky dimmed as the preset opens the exposure (2^-(target exposure + 8): 0.35 at 18:00,
        /// 1 at noon), as native's own sky is (its sky brightness 120 at noon, 45 at 18:00), so dusk isn't white by the sun. Never
        /// under 0.35 (night has its own terms). The shader dims the sky and the glow it casts on the clouds together (v17).</summary>
        private static void Dusk(Scene scene)
        {
            float k = BattleSettings.SkyOwnDuskMatch;
            float want = 1f;
            if (k > 0f && scene != null)
            {
                float exposure = AtmosphereBlock.ReadFloat(AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block + 0x1F4);
                float f = Math.Max(0.35f, Math.Min(1f, (float)Math.Pow(2.0, -(exposure + 8f))));
                want = 1f + (f - 1f) * k;
            }
            if (Math.Abs(want - _duskGain) < 0.02f) return;
            if (Math.Abs(want - _duskLogged) > 0.2f) { _duskLogged = want; Log.Info($"own sky: dusk match {want:F2} of the sky gain"); }
            _duskGain = want;
        }

        private static float _duskLogged = 1f;
        private static float _drawAmount = 1f, _drawContrast = 1f, _loggedMode = float.NaN, _loggedAmount = float.NaN;

        /// <summary>sky_own_shadow_preset: the drawn cover goes to the shader in texel (6, 0), so the block's amount and contrast
        /// (the ground's sun) are free to stay the preset's. A fixed cover (sky_own_cloud_amount / _contrast) keeps the old path.</summary>
        private static int ShadowMode => BattleSettings.SkyOwnCloudAmount > 0f || BattleSettings.SkyOwnCloudContrast > 0f ? 0 : BattleSettings.SkyOwnShadowPreset;
        private static byte DrawAmountByte => (byte)Math.Max(0, Math.Min(255, Math.Round(_drawAmount * 255f)));
        private static byte DrawContrastByte => (byte)Math.Max(0, Math.Min(255, Math.Round(_drawContrast / 8f * 255f)));

        private static void CloudField(Scene scene)
        {
            IntPtr b = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            if (BattleSettings.SkyOwnCloudScale > 0f) AtmosphereBlock.WriteFloat(b + CloudShadows.Scale, BattleSettings.SkyOwnCloudScale);
            // Cover: the field's amount and contrast (the shader's coverage and the ground's shadows both follow), 0 = the
            // preset's own (native's "Cloudy" noon is 0.75 / 5, which our clouds draw as ~15 % cover: run 20261107_125128).
            // By default the hour's own (the photo preset or weather file: 0 at a clear dawn, 0.75 / 5 at a "Cloudy" noon, 1 in
            // rain) mapped to our clouds' scale: amount x 1.33, contrast x 0.4 (0.75 / 5 -> 1 / 2, the match for native's
            // Cloudy noon in run 20261107_130038). A value in the block that isn't our last write is the curves' fresh one.
            float amount = AtmosphereBlock.ReadFloat(b + CloudShadows.Amount), contrast = AtmosphereBlock.ReadFloat(b + CloudShadows.Contrast);
            if (amount != _wroteAmount) _presetAmount = amount;
            if (contrast != _wroteContrast) _presetContrast = contrast;
            // (v9: never under sky_own_cover_min: native's 18:30 preset carries no cloud shadow, though its photo is a cloud deck)
            _drawAmount = BattleSettings.SkyOwnCloudAmount > 0f ? BattleSettings.SkyOwnCloudAmount
                : Math.Min(1f, Math.Max(BattleSettings.SkyOwnCoverMin, _presetAmount * BattleSettings.SkyOwnCoverGain));
            _drawContrast = BattleSettings.SkyOwnCloudContrast > 0f ? BattleSettings.SkyOwnCloudContrast : Math.Max(1f, _presetContrast * BattleSettings.SkyOwnContrastGain);
            // sky_own_shadow_preset (R-121 light): the gains above make the DRAWN clouds match native's photo, but the ground's sun
            // reads the same two fields: at a "Cloudy" noon (0.75 / 5 -> 1 / 2) its mean over the cloud texture fell from 0.87 to
            // 0.38 and nowhere reached 1 (the dark noon ground, run 20261122_113804). 1 = the ground keeps the preset's own numbers
            // and the shader gets the drawn cover in its parameter texture. 2 (test) = the same sky, no cloud shadow at all.
            int mode = ShadowMode;
            _wroteAmount = mode == 0 ? _drawAmount : mode == 2 ? 0f : _presetAmount;
            _wroteContrast = mode == 0 ? _drawContrast : _presetContrast;
            AtmosphereBlock.WriteFloat(b + CloudShadows.Amount, _wroteAmount);
            AtmosphereBlock.WriteFloat(b + CloudShadows.Contrast, _wroteContrast);
            // sky_own_shadow_floor: the shade never takes more than 1 - floor of the sun. The shader's own fade with height does it
            // ((z - begin) / (end - begin) back toward full sun): over a span this long it is the same at every height.
            // (native's Sargot, at z 340 under the presets' 0-1000 m, keeps 0.34; our land stands at 50 and keeps 0.05, and our
            // clouds are kilometres wide where native's are 100 m, so a black minute instead of a passing dimming.)
            float floor = mode == 1 ? BattleSettings.SkyOwnShadowFloor : 0f;
            if (floor > 0f)
            {
                AtmosphereBlock.WriteFloat(b + CloudShadows.BeginHeight, -100000f * floor);
                AtmosphereBlock.WriteFloat(b + CloudShadows.EndHeight, 100000f * (1f - floor));
            }
            if (mode + floor != _loggedMode || Math.Abs(_presetAmount - _loggedAmount) > 0.1f)
            {
                // The proof line for the ground's cloud shadow: the director's status line reads the block before this write.
                _loggedMode = mode + floor; _loggedAmount = _presetAmount;
                Log.Info($"own sky: ground cloud shadow written amount {_wroteAmount:F3} contrast {_wroteContrast:F2} (preset {_presetAmount:F3} / {_presetContrast:F2}), clouds drawn at {_drawAmount:F3} / {_drawContrast:F2}; sky_own_shadow_preset {mode}, floor {floor:F2}");
            }
            // The drift: sky_own_cloud_speed if set, else the wind when our sky went on (velocity length, m/s) x
            // sky_own_cloud_wind (clouds at 1.5-3 km run faster than the ground wind), as the field's speed (drift m/s =
            // 11.67 x speed). HELD for the session: the shader places the field at speed x g_time_var, so any change of
            // the speed is a jump of the whole sky by the change x the time so far (an eased per-frame speed slid the clouds
            // with every gust). A real change of drift needs the offset integrated here instead (OWN_SKY.md, next).
            if (_speed <= 0f)
            {
                _speed = BattleSettings.SkyOwnCloudSpeed > 0f ? BattleSettings.SkyOwnCloudSpeed
                    : Math.Max(0.15f, scene.GetGlobalWindVelocity().Length * BattleSettings.SkyOwnCloudWind / 11.67f);
                Log.Info($"own sky: clouds drift at {_speed * 11.67f:F1} m/s (field speed {_speed:F3}; wind {scene.GetGlobalWindVelocity().Length:F1} m/s), held this session");
            }
            AtmosphereBlock.WriteFloat(b + CloudShadows.Speed, _speed);
        }

        /// <summary>The skybox rotation field (block+0x98, read by 0x1C1050 into the mesh's vector argument 2 .x).</summary>
        public const int SkyboxRotation = 0x98;

        private static float SidecarSunAngle(string json)
        {
            try
            {
                if (!File.Exists(json)) return float.NaN;
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(json), @"""sun_angle_deg""\s*:\s*(-?[0-9.eE+-]+)");
                return m.Success ? float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : float.NaN;
            }
            catch (Exception) { return float.NaN; }
        }

        /// <summary>The skybox mesh, its material, flags and texture slots, and its vector arguments (OWN_SKY.md section 1).</summary>
        private static void Probe(Scene scene, string when)
        {
            _probed = true;
            Mesh mesh = scene.GetSkyboxMesh();
            if (mesh == null) { Log.Info($"own sky probe ({when}): no skybox mesh"); return; }
            Material m = mesh.GetMaterial();
            var sb = new System.Text.StringBuilder($"own sky probe ({when}): mesh {mesh.Name}, arg {mesh.GetVectorArgument()}, arg2 {mesh.GetVectorArgument2()}");
            if (m != null)
            {
                sb.Append($"; material {m.Name} flags 0x{m.GetShaderFlags():x} shader {m.GetShader()?.Name}");
                for (int slot = 0; slot < 10; slot++)
                {
                    Texture t = m.GetTextureWithSlot(slot);
                    if (t != null) sb.Append($"; slot {slot} {t.Name} {t.Width}x{t.Height} {t.MemorySize} B ({(t.Width * t.Height > 0 ? t.MemorySize / (double)(t.Width * t.Height) : 0):F2} B/px)");
                }
            }
            sb.Append($"; sun toward {-scene.GetSunDirection()}");
            Log.Info(sb.ToString());
        }

        // ---- the procedural sky (a spike: gradient, glow at the sun, fbm cumulus) ----

        /// <summary>RGBA8 rows top (zenith) first, laid out as the skybox shader samples it (OWN_SKY.md section 1): 360 with
        /// u = (atan2(ry, rx) + pi) / 2pi and v = acos(z) / pi, where (rx, ry) is the world direction turned by the skybox
        /// rotation theta; dome with the upper hemisphere over the whole height.</summary>
        public static byte[] Procedural(int w, int h, Vec3 sun, float thetaDeg, float gain, bool srgb, float cover, bool dome)
        {
            var px = new byte[w * h * 4];
            float th = thetaDeg * (float)Math.PI / 180f, ct = (float)Math.Cos(th), st = (float)Math.Sin(th);
            var zenith = new Vec3(0.10f, 0.22f, 0.52f);
            var horizon = new Vec3(0.52f, 0.62f, 0.76f);
            var sunTint = new Vec3(1.0f, 0.93f, 0.80f);
            float sunUp = Math.Max(0f, sun.z);
            for (int j = 0; j < h; j++)
            {
                float v = (j + 0.5f) / h;
                float polar = dome ? v * (float)Math.PI * 0.5f : v * (float)Math.PI;
                float dz = (float)Math.Cos(polar), ring = (float)Math.Sin(polar);
                for (int i = 0; i < w; i++)
                {
                    float phi = ((i + 0.5f) / w) * 2f * (float)Math.PI - (float)Math.PI;
                    float rx = (float)Math.Cos(phi) * ring, ry = (float)Math.Sin(phi) * ring;
                    float dx = ct * rx + st * ry, dy = -st * rx + ct * ry;
                    float cosA = dx * sun.x + dy * sun.y + dz * sun.z;
                    float up = Math.Max(dz, 0f);
                    float t = (float)Math.Pow(1f - up, 3.0);
                    Vec3 c = zenith * (1f - t) + horizon * t;
                    // A warm glow round the sun (two lobes), stronger low down where the air is thick.
                    float a = Math.Max(cosA, 0f);
                    float glow = 0.18f * (float)Math.Pow(a, 6.0) + 0.55f * (float)Math.Pow(a, 48.0) + 0.04f * t;
                    c += sunTint * glow;
                    if (dz < 0f) c *= 1f - 0.35f * Math.Min(1f, -dz * 4f);
                    if (dz > 0.015f && cover > 0f)
                    {
                        // Cumulus on a plane 1 unit up, scaled so a cell is ~ a tenth of the sky; fading toward the horizon.
                        float k = 1f / Math.Max(dz, 0.06f);
                        float px0 = dx * k * 2.2f + 11.3f, py0 = dy * k * 2.2f + 7.1f;
                        float n = Fbm(px0, py0, 5);
                        float thr = 1f - cover;
                        float d = Smooth(thr, thr + 0.22f, n) * Smooth(0.015f, 0.18f, dz);
                        if (d > 0f)
                        {
                            float shade = 0.62f + 0.38f * Fbm(px0 * 2.3f + 3.7f, py0 * 2.3f + 1.9f, 3);
                            float lit = 0.70f + 0.30f * a + 0.25f * sunUp;
                            Vec3 cloud = new Vec3(0.92f, 0.92f, 0.93f) * (shade * lit) + sunTint * (0.35f * (float)Math.Pow(a, 12.0) * (1f - d));
                            c = c * (1f - d) + cloud * d;
                        }
                    }
                    int o = (j * w + i) * 4;
                    px[o] = Encode(c.x * gain, srgb);
                    px[o + 1] = Encode(c.y * gain, srgb);
                    px[o + 2] = Encode(c.z * gain, srgb);
                    px[o + 3] = 255;
                }
            }
            return px;
        }

        private static byte Encode(float lin, bool srgb)
        {
            lin = Math.Max(0f, Math.Min(1f, lin));
            float e = srgb ? (lin <= 0.0031308f ? lin * 12.92f : 1.055f * (float)Math.Pow(lin, 1.0 / 2.4) - 0.055f) : lin;
            return (byte)Math.Round(e * 255f);
        }

        private static float Smooth(float e0, float e1, float x)
        {
            float t = Math.Max(0f, Math.Min(1f, (x - e0) / (e1 - e0)));
            return t * t * (3f - 2f * t);
        }

        private static float Fbm(float x, float y, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += amp * Noise(x, y);
                norm += amp;
                x = x * 2.03f + 17.1f; y = y * 2.03f + 9.7f;
                amp *= 0.5f;
            }
            return sum / norm;
        }

        private static float Noise(float x, float y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        private static float Hash(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777215f;
        }
    }
}
