using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Native's own town light: the culture's interpolated atmosphere (Modules/Native/Atmospheres/Interpolated/
    /// semicloudy_&lt;culture&gt;.xml) instead of the campaign map's, and the weather files (wet, semi_rainy, dense_rainy,
    /// semi_snowy, dense_snowy) by the campaign's WeatherEvent where the player stands -- what DefaultMapWeatherModel
    /// .GetSelectedAtmosphereId picks for a native town visit (S2 brief step 1; PLAN_LOOKS_FIDELITY_KCD2 section 2 (c)).
    ///
    /// Engine facts (TaleWorlds.Native.dll stamp 0x6ac88eb2, static RE 2026-10-24, tools/re/CULTURE_ATMOSPHERES.md):
    /// - MBMapScene.LoadAtmosphereData (0x62B830) allocates an rglInterpolated_atmosphere (0xEA0, ctor 0x41FB40), copies
    ///   the name "campaign_map" (lea r8,[rip+X] at 0x62B8D1, 4C 8D 05 B8 8E 4F 00 -> 0xB24790) into a 32-byte stack
    ///   string, calls the loader 0x424680(obj, scene path string, name string) -- path building and XML parsing only,
    ///   no per-scene work -- destroys the object at scene+0x3748 if any, and stores the new one there.
    ///   So: the name load is re-pointed at a 32-byte buffer of ours (one disp32, stamp- and byte-checked, restorable),
    ///   and each culture or weather file is loaded through the engine's own call with +0x3748 cleared first, so the
    ///   previous object survives; the objects are kept in a table and the pointer at +0x3748 is swapped before each
    ///   evaluation. Every object is destroyed at mission end through the same engine call (load "campaign_map" over
    ///   it), so nothing of ours outlives the open world.
    /// - MBMapScene.SetFrameForAtmosphere (0x62C510) reads only +0x3748: the evaluator 0x421330(interp, block) writes 40
    ///   float fields of the live block (<see cref="LerpOffsets"/>), one float4 and five strings (skybox texture, sun
    ///   texture, colour-grade texture through 0x424F10); 0x423F00 blends the scene's scattermaps for the frame.
    /// - Two files at once: the minor one is evaluated first and its float fields snapshotted, the dominant one is
    ///   evaluated last (strings, skybox, scattermaps are its), then each float field is moved toward the snapshot by the
    ///   minor weight. Rotations are not lerped (the director writes the sun anyway).
    ///
    /// Weights: every settlement of the world (NativeSettlementLoader's table) pulls its culture with
    /// exp(-(distance beyond its outer ring) / atmo_blend_m), so a border between two cultures' settlements blends over
    /// one to two kilometres and the dominant file only changes with hysteresis (no skybox flip-flop on the line). Far
    /// from every settlement (the sea) semicloudy_field_battle takes over. A weather event replaces the culture file the
    /// way native does (rain and snow files carry their own grey skies), faded in over atmo_weather_fade_s seconds with the
    /// rain and snow densities eased alongside (WorldWeather handles the weather object).
    /// Off (atmo_cultures=0) or when the engine patch cannot apply: the director keeps campaign_map as before.
    /// </summary>
    public static class CultureAtmospheres
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x62b8c9, 0x62b8d1 };
        private const int Site = 0x62B8D1;                                   // lea r8, [rip+0x4F8EB8] -> "campaign_map"
        private static readonly byte[] Original = { 0x4C, 0x8D, 0x05, 0xB8, 0x8E, 0x4F, 0x00 };   // canon; only the opcode (3 bytes) is compared
        private static readonly byte[] _siteBytes = new byte[7];
        // The stack string's length is an immediate: mov dword ptr [rsp+0x60], 0xC at 0x62B8C9 (strlen("campaign_map")).
        // A name of another length needs it set for the call and put back after (first run 2026-10-24: every file came
        // back empty and the evaluator's first curve lookup faulted at Native+0x35B82F).
        private const int LengthSite = 0x62B8C9;
        private static readonly byte[] LengthOriginal = { 0xC7, 0x44, 0x24, 0x60, 0x0C, 0x00, 0x00, 0x00 };
        private static IntPtr _image;
        private const int NameMax = 31;                                      // the engine copies into a 32-byte string
        public const string MapName = "campaign_map", FieldName = "semicloudy_field_battle";

        /// <summary>Block-relative float fields the evaluator writes (movss stores in 0x421330, in its order), without
        /// the three rotations (block+0xAC sun rotation and its copy +0x314, +0xB0 skybox rotation).</summary>
        private static readonly int[] LerpOffsets =
        {
            0x98, 0x9c, 0x1dc, 0xa0, 0xb4, 0xbc, 0xc0, 0xa4, 0xa8, 0x114, 0x118, 0x2e4, 0x2e8, 0x2ec, 0x2d4, 0x2d0, 0x2d8,
            0x1d4, 0x1d0, 0x1e0, 0x1e4, 0x2f0, 0x2f4, 0x2f8, 0x2fc, 0x300, 0x304, 0x1d8, 0x1ec, 0x1f0, 0x1f4, 0x1e8, 0x1f8,
            0x1fc, 0x200, 0x204, 0x1b8, 0x2e0, 0xc4, 0xc8, 0xcc, 0xd0,
        };

        /// <summary>interp+0xE20: the curve container (the evaluator reads it before every curve, 0x42137B); null when the
        /// file did not parse -- the object the first runs crashed on. Checked after every load.</summary>
        private const int CurvesPointer = 0xE20;
        private static readonly List<IntPtr> Orphans = new List<IntPtr>();   // objects that loaded empty: destroyed at the end
        private static IntPtr _nameBuffer;
        private static bool _tried;
        public static bool PatchActive => _nameBuffer != IntPtr.Zero;
        public static string PatchStatus { get; private set; } = "not tried";

        private sealed class Loaded
        {
            public string Name;
            public IntPtr Object;
            public float[] SkyboxKeys = Array.Empty<float>();   // hours where Sky#skybox_texture changes
            public (float Hour, float Alt)[] Morning, Afternoon;   // Sun#sun_altitude, sunrise -> noon and noon -> sunset
            public (float Hour, string Name)[] Skyboxes;          // the <skybox_texture> string keys: the texture by hour
        }

        private static readonly Dictionary<string, Loaded> Files = new Dictionary<string, Loaded>(StringComparer.Ordinal);
        private static Scene _scene;
        private static IntPtr _firstObject;   // the object the scene had before us (campaign_map): left in place at the end

        // The plan the director evaluates: dominant file, minor file and the minor's weight.
        public static string Dominant { get; private set; } = MapName;
        public static string Minor { get; private set; }
        public static float MinorWeight { get; private set; }
        public static string WeatherFile { get; private set; }
        public static float WeatherWeight { get; private set; }
        public static MapWeatherModel.WeatherEvent Event { get; private set; } = MapWeatherModel.WeatherEvent.Clear;
        public static string Report { get; private set; } = "";
        public static int Evaluations, Loads, DominantChanges;

        private static string _cultureDominant = FieldName, _cultureMinor;
        private static float _cultureMinorWeight;
        private static float _weightTimer, _weatherTimer;
        private static float _rain, _snow, _rainTarget, _snowTarget;
        private static WorldWeather.Kind _kind = WorldWeather.Kind.Clear, _kindTarget = WorldWeather.Kind.Clear;
        private static readonly byte[] Snapshot = new byte[AtmosphereBlock.BlockEnd - AtmosphereBlock.Block];
        private static (Vec2 At, float Outer, string Culture)[] _settlements;
        private static readonly string[] Cultures = { "empire", "sturgia", "aserai", "battania", "khuzait", "vlandia" };

        // ------------------------------------------------------------------ the engine patch

        /// <summary>SubModule load (or the first use): the name load re-pointed at our buffer, which starts as
        /// "campaign_map" so nothing changes until a file is asked for.</summary>
        public static void Apply()
        {
            if (_tried) return;
            _tried = true;
            if (!BattleSettings.CultureAtmospheres) { PatchStatus = "off (atmo_cultures=0)"; return; }
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) { PatchStatus = "engine not loaded"; return; }
                int pe = Marshal.ReadInt32(image + 0x3C);
                uint stamp = (uint)Marshal.ReadInt32(image + pe + 8);
                if (!EngineMap.All(out string engineWhy, CanonSites)) { PatchStatus = $"other engine build {stamp:x8}"; Log.Info("culture atmospheres: " + PatchStatus + "; campaign_map curves only"); return; }
                // lea r8, [rip+disp] -> "campaign_map": the opcode, and the string it points at (the displacement differs per build)
                IntPtr siteAt = EngineMap.Must(Site);
                for (int i = 0; i < Original.Length; i++)
                {
                    if (i < 3 ? Marshal.ReadByte(siteAt + i) != Original[i] : i == 3 && Marshal.PtrToStringAnsi(siteAt + 7 + Marshal.ReadInt32(siteAt + 3), 12) != "campaign_map") { PatchStatus = "unexpected bytes at 0x62B8D1"; Log.Info("culture atmospheres: " + PatchStatus + "; campaign_map curves only"); return; }
                }
                for (int i = 0; i < LengthOriginal.Length; i++)
                {
                    if (Marshal.ReadByte(EngineMap.Must(LengthSite) + i) != LengthOriginal[i]) { PatchStatus = "unexpected bytes at 0x62B8C9"; Log.Info("culture atmospheres: " + PatchStatus + "; campaign_map curves only"); return; }
                }
                _image = image;
                Marshal.Copy(siteAt, _siteBytes, 0, 7);   // this build's bytes, for Undo
                IntPtr buffer = OcclusionLeakPatch.AllocNear(image, 64);
                if (buffer == IntPtr.Zero) { PatchStatus = "no memory near the engine"; return; }
                WriteName(buffer, MapName);
                long next = EngineMap.Must(Site + 7).ToInt64();
                int disp = checked((int)(buffer.ToInt64() - next));
                IntPtr at = EngineMap.Must(Site + 3);
                VirtualProtect(at, (UIntPtr)4, 0x40, out uint old);
                Marshal.WriteInt32(at, disp);
                VirtualProtect(at, (UIntPtr)4, old, out _);
                FlushInstructionCache(GetCurrentProcess(), EngineMap.Must(Site), (UIntPtr)7);
                _nameBuffer = buffer;
                PatchStatus = "applied";
                Log.Info("code patch: interpolated atmosphere name from our buffer (0x62B8D1): culture and weather files loadable");
            }
            catch (Exception e)
            {
                PatchStatus = $"failed: {e.GetType().Name}: {e.Message}";
                Log.Info("culture atmospheres: " + PatchStatus);
            }
        }

        /// <summary>Puts the engine's bytes back (the switch's off position; the buffer stays allocated).</summary>
        public static void Undo()
        {
            if (!PatchActive) return;
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                IntPtr at = EngineMap.Must(Site);
                VirtualProtect(at, (UIntPtr)7, 0x40, out uint old);
                Marshal.Copy(_siteBytes, 0, at, _siteBytes.Length);
                VirtualProtect(at, (UIntPtr)7, old, out _);
                FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)7);
                WriteLength(12);
                _nameBuffer = IntPtr.Zero;
                PatchStatus = "undone";
                Log.Info("culture atmospheres: name patch undone");
            }
            catch (Exception e) { Log.Info($"culture atmospheres: undo failed: {e.Message}"); }
        }

        private static void WriteName(IntPtr buffer, string name)
        {
            if (name.Length > NameMax) throw new ArgumentException($"atmosphere name over {NameMax} chars: {name}");
            var bytes = new byte[32];
            System.Text.Encoding.ASCII.GetBytes(name, 0, name.Length, bytes, 0);
            Marshal.Copy(bytes, 0, buffer, 32);
            WriteLength(name.Length);
        }

        /// <summary>The length immediate at 0x62B8C9 (main thread; the engine's own value 12 is put back with the name).</summary>
        private static void WriteLength(int length)
        {
            if (_image == IntPtr.Zero) return;
            IntPtr at = EngineMap.Must(LengthSite + 4);
            if (Marshal.ReadInt32(at) == length) return;
            VirtualProtect(at, (UIntPtr)4, 0x40, out uint old);
            Marshal.WriteInt32(at, length);
            VirtualProtect(at, (UIntPtr)4, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)4);
        }

        // ------------------------------------------------------------------ loading

        private static IntPtr InterpSlot(Scene scene) => AtmosphereBlock.Ptr(scene) + AtmosphereBlock.InterpolatedAtmosphere;

        /// <summary>Loads a file through the engine (once); the current object at +0x3748 survives. Null when the patch
        /// is off or the load gives nothing.</summary>
        private static Loaded Load(Scene scene, string name)
        {
            if (Files.TryGetValue(name, out Loaded have)) return have;
            if (!PatchActive) return null;
            if (FindFile(name) == null) { Log.Info($"culture atmospheres: no Atmospheres/Interpolated/{name}.xml in Native, SandBoxCore or SandBox; not loaded"); return null; }
            IntPtr slot = InterpSlot(scene);
            IntPtr before = Marshal.ReadIntPtr(slot);
            var w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                WriteName(_nameBuffer, name);
                Marshal.WriteIntPtr(slot, IntPtr.Zero);
                MBMapScene.LoadAtmosphereData(scene);
            }
            finally
            {
                WriteName(_nameBuffer, MapName);   // the campaign map's own load must find its name again
            }
            IntPtr obj = Marshal.ReadIntPtr(slot);
            if (before != IntPtr.Zero) Marshal.WriteIntPtr(slot, before);
            if (obj == IntPtr.Zero) { Log.Info($"culture atmospheres: {name} did not load"); return null; }
            if (Marshal.ReadIntPtr(obj + CurvesPointer) == IntPtr.Zero)
            {
                // No curves: the file did not parse. Never evaluated (the evaluator would fault); destroyed at the end.
                Orphans.Add(obj);
                Log.Info($"culture atmospheres: {name} loaded EMPTY (no curve container at +0xE20); not used");
                return null;
            }
            var l = new Loaded { Name = name, Object = obj, SkyboxKeys = ReadSkyboxKeys(name) };
            ReadSunCurve(name, l);
            l.Skyboxes = ReadSkyboxNames(name);
            // The generated file's skybox changes are its string keys (its numeric Sky#skybox_texture is the template's).
            if (name == PhotoAtmosphere.Name && l.Skyboxes != null)
                l.SkyboxKeys = l.Skyboxes.Where((k, i) => i > 0 && !string.Equals(k.Name, l.Skyboxes[i - 1].Name, StringComparison.OrdinalIgnoreCase)).Select(k => k.Hour).ToArray();
            Files[name] = l;
            Loads++;
            Log.Info($"culture atmospheres: loaded {name} ({w.Elapsed.TotalMilliseconds:F1} ms, {l.SkyboxKeys.Length} skybox keyframes: {string.Join(" ", l.SkyboxKeys.Select(k => k.ToString("0.0", CultureInfo.InvariantCulture)))})");
            return l;
        }

        /// <summary>The hours at which the file's Sky#skybox_texture changes (a skybox rebuild, dirty bit 3, is due when
        /// one is crossed). From the XML, since the engine's object does not expose them.</summary>
        private static float[] ReadSkyboxKeys(string name)
        {
            try
            {
                string file = FindFile(name);
                if (file == null) return Array.Empty<float>();
                // The files hold more than one root element (an <atmo> block and more): read them as a fragment.
                var keys = new List<float>();
                var settings = new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment, IgnoreWhitespace = true, IgnoreComments = true };
                using (XmlReader r = XmlReader.Create(file, settings))
                {
                    bool inSkybox = false;
                    float lastValue = float.NaN;
                    while (r.Read())
                    {
                        if (r.NodeType == XmlNodeType.Element && r.Name == "interpolation_element")
                        {
                            inSkybox = r.GetAttribute("name") == "Sky#skybox_texture";
                            lastValue = float.NaN;
                        }
                        else if (inSkybox && r.NodeType == XmlNodeType.Element && r.Name == "key_frame")
                        {
                            float frame = float.Parse(r.GetAttribute("frame"), CultureInfo.InvariantCulture);
                            float value = float.Parse(r.GetAttribute("value"), CultureInfo.InvariantCulture);
                            if (!float.IsNaN(lastValue) && Math.Abs(value - lastValue) > 0.01f) keys.Add(frame / 10f);
                            lastValue = value;
                        }
                        else if (r.NodeType == XmlNodeType.EndElement && r.Name == "interpolation_element") inSkybox = false;
                    }
                }
                return keys.Distinct().OrderBy(k => k).ToArray();
            }
            catch (Exception e)
            {
                Log.Info($"culture atmospheres: skybox keys of {name}: {e.GetType().Name}: {e.Message}");
                return Array.Empty<float>();
            }
        }

        /// <summary>The file's own sun height over its day (Sun#sun_altitude: the culture files rise from 0.08 degrees at
        /// 2:18 to 82 at noon and set at 21:42), split at the day's peak into the rising and the setting side; the night
        /// keys (89-90 degrees at 0 and 24 h, the moon's) are left out.</summary>
        private static void ReadSunCurve(string name, Loaded l)
        {
            try
            {
                string file = FindFile(name);
                if (file == null) return;
                var keys = new SortedDictionary<float, float>();
                var settings = new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment, IgnoreWhitespace = true, IgnoreComments = true };
                using (XmlReader r = XmlReader.Create(file, settings))
                {
                    bool inSun = false;
                    while (r.Read())
                    {
                        if (r.NodeType == XmlNodeType.Element && r.Name == "interpolation_element") inSun = r.GetAttribute("name") == "Sun#sun_altitude";
                        else if (inSun && r.NodeType == XmlNodeType.Element && r.Name == "key_frame")
                            keys[float.Parse(r.GetAttribute("frame"), CultureInfo.InvariantCulture) / 10f] = float.Parse(r.GetAttribute("value"), CultureInfo.InvariantCulture);
                        else if (r.NodeType == XmlNodeType.EndElement && r.Name == "interpolation_element") inSun = false;
                    }
                }
                var day = keys.Select(k => (Hour: k.Key, Alt: k.Value)).ToList();
                int peak = -1;
                for (int i = 0; i < day.Count; i++)
                    if (day[i].Hour >= 6f && day[i].Hour <= 18f && (peak < 0 || day[i].Alt > day[peak].Alt)) peak = i;
                if (peak < 0) return;
                var m = new List<(float, float)> { day[peak] };
                for (int i = peak - 1; i >= 0 && day[i].Alt < day[i + 1].Alt; i--) m.Insert(0, day[i]);
                var a = new List<(float, float)> { day[peak] };
                for (int i = peak + 1; i < day.Count && day[i].Alt < day[i - 1].Alt; i++) a.Add(day[i]);
                if (m.Count >= 2 && a.Count >= 2) { l.Morning = m.ToArray(); l.Afternoon = a.ToArray(); }
            }
            catch (Exception e) { Log.Info($"culture atmospheres: sun curve of {name}: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>
        /// The hour at which the culture's file puts its own sun at our sun's height, on the same side of noon (NaN when
        /// no culture file is up or it has no sun curve). Native evaluates a town's file at the clock hour with the
        /// file's own sun; our sun is the solar one (WorldClock), so the hour that matches our sun's height gives the
        /// light, sky and exposure the file means for that sun. The campaign map's light-level hour (sunrise at 2,
        /// sunset at 22, linear in time) lit 09:00 in summer, sun 43 degrees, as the file's 31-degree sun: a quarter
        /// less sun, a dimmer sky and a lower exposure, the "flat and cool" against native's 09:00 (Sargot pairs,
        /// 2026-10-26). The culture file's curve is used under a weather file too, so a weather change never jumps the
        /// hour. Below the file's sunrise height the hour runs on into the night: -18 degrees is midnight.
        /// Our noon sun (61-67 degrees in a Calradian summer, 21 in winter) never reaches the file's 82, so our height is
        /// stretched toward the file's peak as it nears our noon height (by (e / noon)^4): a low sun is matched as it
        /// is, noon is noon (no jump from 10.6 to 13.4 h at 12:00), and 09:00 in summer reads 9.2. noonElevation NaN (a
        /// forced sun, the pair harness's native one) = no stretch.
        /// </summary>
        public static float HourForSun(float elevation, float hour, float noonElevation)
        {
            if (!Ready || !Files.TryGetValue(_cultureDominant, out Loaded l) || l.Morning == null) return float.NaN;
            bool morning = ((hour % 24f) + 24f) % 24f < 12f;
            var c = morning ? l.Morning : l.Afternoon;
            // Both sides as (hour, height) with the height rising from c[0] (the horizon end) toward the peak.
            int n = c.Length;
            (float Hour, float Alt) Pt(int i) => morning ? c[i] : c[n - 1 - i];
            (float H, float A) low = Pt(0), top = Pt(n - 1);
            if (elevation > 0f && noonElevation > 1f && !float.IsNaN(noonElevation))
            {
                float x = Math.Min(1f, elevation / noonElevation);
                elevation += (top.A - noonElevation) * x * x * x * x;
            }
            if (elevation >= top.A) return top.H;
            if (elevation <= low.A)
            {
                float t = Math.Max(0f, Math.Min(1f, (low.A - elevation) / (low.A + 18f)));
                return morning ? low.H * (1f - t) : low.H + (24f - low.H) * t;
            }
            for (int i = 0; i + 1 < n; i++)
            {
                var p = Pt(i); var q = Pt(i + 1);
                if (elevation <= q.Alt)
                {
                    float t = q.Alt > p.Alt ? (elevation - p.Alt) / (q.Alt - p.Alt) : 0f;
                    return p.Hour + (q.Hour - p.Hour) * t;
                }
            }
            return top.H;
        }

        /// <summary>The file's skybox texture names by hour (its &lt;skybox_texture&gt; string keys, time in tenths of an
        /// hour). The culture files share one sequence (semi_cloudy_22 at 7 h, cloudy_08_am at 8 h ...), so a border
        /// crossing between cultures almost never changes the texture.</summary>
        private static (float, string)[] ReadSkyboxNames(string name)
        {
            try
            {
                string file = FindFile(name);
                if (file == null) return null;
                var keys = new List<(float, string)>();
                var settings = new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment, IgnoreWhitespace = true, IgnoreComments = true };
                using (XmlReader r = XmlReader.Create(file, settings))
                {
                    bool inSky = false;
                    while (r.Read())
                    {
                        if (r.NodeType == XmlNodeType.Element && r.Name == "skybox_texture") inSky = true;
                        else if (r.NodeType == XmlNodeType.EndElement && r.Name == "skybox_texture") inSky = false;
                        else if (inSky && r.NodeType == XmlNodeType.Element && r.Name == "key")
                            keys.Add((float.Parse(r.GetAttribute("time"), CultureInfo.InvariantCulture) / 10f, r.GetAttribute("value") ?? ""));
                    }
                }
                return keys.Count > 0 ? keys.OrderBy(k => k.Item1).ToArray() : null;
            }
            catch (Exception e) { Log.Info($"culture atmospheres: skybox names of {name}: {e.GetType().Name}: {e.Message}"); return null; }
        }

        /// <summary>The skybox texture a file shows at an hour (the last key at or before it); null when unknown.</summary>
        private static string SkyboxAt(Loaded l, float hour)
        {
            if (l?.Skyboxes == null) return null;
            string name = l.Skyboxes[0].Name;
            foreach ((float h, string n) in l.Skyboxes) { if (h <= hour) name = n; else break; }
            return name;
        }

        public static int SkyboxSwapsSkipped;
        private static string _skyShown;

        private static List<string> _photoDirs;
        /// <summary>atmo_photo_presets: the generated photo_native file loaded and the sky's file by day (PhotoAtmosphere).</summary>
        public static bool PhotoActive { get; private set; }

        private static string FindFile(string name)
        {
            if (name == PhotoAtmosphere.Name && _photoDirs != null)
                foreach (string d in _photoDirs) { string p = Path.Combine(d, name + ".xml"); if (File.Exists(p)) return p; }
            string game = Path.GetFullPath(Path.Combine(ModulePaths.Own, "..", ".."));
            foreach (string module in new[] { "Native", "SandBoxCore", "SandBox" })
            {
                string f = Path.Combine(game, "Modules", module, "Atmospheres", "Interpolated", name + ".xml");
                if (File.Exists(f)) return f;
            }
            return null;
        }

        /// <summary>The director's start: the files for every culture and weather pre-loaded (one XML parse each, behind
        /// the loading screen), the settlement table for the weights.</summary>
        public static void Start(Scene scene)
        {
            _scene = scene;
            Files.Clear();
            _firstObject = Marshal.ReadIntPtr(InterpSlot(scene));
            if (_firstObject != IntPtr.Zero) Files[MapName] = new Loaded { Name = MapName, Object = _firstObject, SkyboxKeys = ReadSkyboxKeys(MapName) };
            Dominant = MapName; Minor = null; MinorWeight = 0f; WeatherFile = null; WeatherWeight = 0f;
            _skyShown = null;
            _cultureDominant = FieldName; _cultureMinor = null; _cultureMinorWeight = 0f;
            _rain = _snow = _rainTarget = _snowTarget = 0f; _kind = _kindTarget = WorldWeather.Kind.Clear;
            Event = MapWeatherModel.WeatherEvent.Clear;
            _weightTimer = 0f; _weatherTimer = 0f;
            if (!PatchActive) Apply();
            if (!PatchActive) return;
            try
            {
                _settlements = NativeSettlementLoader.AllSettlements()
                    .Where(s => s.Kind != "tile" && s.Kind != "hideout")
                    .Select(s => (s.Centre, s.Outer, CultureOf(s.Id)))
                    .Where(s => s.Item3 != null).ToArray();
                var names = new List<string> { FieldName, "wet", "semi_rainy", "dense_rainy", "semi_snowy", "dense_snowy" };
                names.AddRange(Cultures.Select(c => "semicloudy_" + c));
                _photoDirs = PhotoAtmosphere.Prepare(scene);
                if (_photoDirs != null) names.Insert(0, PhotoAtmosphere.Name);
                foreach (string n in names) Load(scene, n);
                PhotoActive = _photoDirs != null && Files.ContainsKey(PhotoAtmosphere.Name);
                if (_photoDirs != null) Log.Info($"culture atmospheres: photo presets {(PhotoActive ? "ON: the sky is native's TOD_photo preset for the hour (weather files on top)" : "requested but the engine did not load " + PhotoAtmosphere.Name + " (not found on the scene's path): the culture files stay")}");
                Log.Info($"culture atmospheres: {Files.Count} files loaded, {_settlements.Length} settlements weigh in ({string.Join(", ", _settlements.GroupBy(s => s.Culture).Select(g => $"{g.Key} {g.Count()}"))}), blend {BattleSettings.AtmosphereBlendMetres:F0} m");
                Weights(scene, force: true);
            }
            catch (Exception e)
            {
                Log.Info($"culture atmospheres: start failed: {e.GetType().Name}: {e.Message}; campaign_map curves only");
                _settlements = null;
            }
        }

        private static string CultureOf(string settlementId)
        {
            try
            {
                string c = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(settlementId)?.Culture?.StringId;
                return c != null && Cultures.Contains(c) ? c : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Mission end, while the scene is alive (AtmosphereDirector.EndScene): every object we loaded is destroyed
        /// through the engine's own path (loading campaign_map over it); the scene is left holding one campaign_map object, as
        /// the engine made it, which its clear then destroys. Run after that clear, the object it destroyed is still in our
        /// table: its freed memory faulted in the cast at 0x62B955 on the way to the main menu (2 of 2, 2026-10-31).</summary>
        public static void End(Scene scene)
        {
            if (scene == null || !PatchActive) { Files.Clear(); Orphans.Clear(); return; }
            try
            {
                IntPtr slot = InterpSlot(scene);
                IntPtr current = Marshal.ReadIntPtr(slot);
                int n = 0;
                foreach (IntPtr obj in Files.Values.Select(l => l.Object).Concat(Orphans).ToList())
                {
                    if (obj == IntPtr.Zero || obj == current) continue;
                    Marshal.WriteIntPtr(slot, obj);
                    MBMapScene.LoadAtmosphereData(scene);   // destroys obj, loads campaign_map (the buffer says so)
                    current = Marshal.ReadIntPtr(slot);
                    n++;
                }
                Orphans.Clear();
                Log.Info($"culture atmospheres: {n} atmosphere objects destroyed at mission end");
            }
            catch (Exception e) { Log.Info($"culture atmospheres: end failed: {e.GetType().Name}: {e.Message}"); }
            Files.Clear();
            _scene = null;
            _settlements = null;
            PhotoActive = false;
        }

        /// <summary>The scene already gone: its objects can't be destroyed through it, so only our table is cleared. The name
        /// buffer already says campaign_map (every load puts it back), so the campaign map's own load is unaffected.</summary>
        public static void Forget()
        {
            Log.Info($"culture atmospheres: the scene ended first, {Files.Count + Orphans.Count} atmosphere objects left unfreed");
            Files.Clear();
            Orphans.Clear();
            _scene = null;
            _settlements = null;
            PhotoActive = false;
        }

        public static bool Ready => PatchActive && _settlements != null && Files.Count > 1;

        /// <summary>
        /// The pair harness's battle half: a custom battle shows its scene's own editor atmosphere (atmosphere.xml) whatever
        /// the mission's AtmosphereInfo says (v3/v4 pairs: biome_034 always at its 6:00, 13.8-degree sun). Here the named
        /// interpolated file is loaded through the same engine path as the world's (the scene had none at +0x3748: ours
        /// stays there) and evaluated at the hour. False when the patch or the file is unavailable.
        /// </summary>
        public static bool LoadAndEvaluate(Scene scene, string name, float hour)
        {
            if (!PatchActive) Apply();
            if (!PatchActive || scene == null) return false;
            Loaded l = Load(scene, name);
            if (l == null || l.Object == IntPtr.Zero) return false;
            Marshal.WriteIntPtr(InterpSlot(scene), l.Object);
            MBMapScene.SetFrameForAtmosphere(scene, (((hour % 24f) + 24f) % 24f) * 10f, 0f, false);
            Evaluations++;
            return true;
        }

        // ------------------------------------------------------------------ weights

        /// <summary>Each frame (cheap: the work runs at 1 Hz): the culture weights where the player stands and the
        /// campaign weather there, into the plan (Dominant, Minor, MinorWeight) and the eased rain and snow.</summary>
        public static void Tick(Scene scene, float dt)
        {
            if (!Ready) return;
            if ((_weightTimer -= dt) <= 0f) { _weightTimer = 1f; Weights(scene, force: false); }
            if ((_weatherTimer -= dt) <= 0f) { _weatherTimer = 2f; Weather(scene); }
            // Weather fades: the file's weight and the densities move toward their targets.
            float fade = BattleSettings.AtmosphereWeatherFadeSeconds;
            float step = fade > 0f ? dt / fade : 1f;
            float targetW = WeatherFile != null ? 1f : 0f;
            WeatherWeight = MathF.Clamp(WeatherWeight + MathF.Clamp(targetW - WeatherWeight, -step, step), 0f, 1f);
            if (WeatherFile == null && WeatherWeight <= 0f) _lastWeatherFile = null;
            bool densityMoved = Ease(ref _rain, _rainTarget, step) | Ease(ref _snow, _snowTarget, step);
            if (densityMoved || _kind != _kindTarget)
            {
                _kind = _kindTarget;
                WorldWeather.Set(scene, _kind, _kind == WorldWeather.Kind.Snow ? _snow : _rain);
            }
            Plan();
        }

        private static bool Ease(ref float v, float target, float step)
        {
            if (Math.Abs(v - target) < 1e-4f) return false;
            v += MathF.Clamp(target - v, -step, step);
            return true;
        }

        private static string _lastWeatherFile;

        /// <summary>Dominant and minor from the culture pair and the weather: while a weather file is fading in it is
        /// the minor; past half it is the dominant (its skybox and strings) and the culture file fades out as the minor.</summary>
        /// <summary>Tests: this file alone, whatever the weights say (null = the plan).</summary>
        public static string TestOverride;

        private static void Plan()
        {
            string wx = WeatherFile ?? _lastWeatherFile;
            string before = Dominant;
            if (TestOverride != null && Files.ContainsKey(TestOverride))
            {
                Dominant = TestOverride; Minor = null; MinorWeight = 0f;
                if (Dominant != before) { DominantChanges++; DominantChanged = true; }
                return;
            }
            if (wx != null && WeatherWeight > 0.001f)
            {
                if (WeatherWeight >= 0.5f) { Dominant = wx; Minor = _cultureDominant; MinorWeight = 1f - WeatherWeight; }
                else { Dominant = _cultureDominant; Minor = wx; MinorWeight = WeatherWeight; }
            }
            else
            {
                Dominant = _cultureDominant; Minor = _cultureMinor; MinorWeight = _cultureMinorWeight;
            }
            if (Minor == Dominant) { Minor = null; MinorWeight = 0f; }
            if (Dominant != before) { DominantChanges++; DominantChanged = true; }
        }

        /// <summary>Set when the dominant file changed since the last evaluation (a skybox rebuild is due).</summary>
        public static bool DominantChanged { get; private set; }

        private static void Weights(Scene scene, bool force)
        {
            Vec2 at = Agent.Main?.Position.AsVec2 ?? scene.LastFinalRenderCameraPosition.AsVec2;
            if (!at.IsValid) return;
            if (PhotoActive)
            {
                // Native's missions show the hour's photo preset whatever the culture (NATIVE_MISSION_ATMOSPHERE.md).
                _cultureDominant = PhotoAtmosphere.Name; _cultureMinor = null; _cultureMinorWeight = 0f;
                Report = $"{PhotoAtmosphere.Name} (native's TOD_photo by hour), weather {Event}{(WeatherFile != null ? $" ({WeatherFile} {WeatherWeight * 100f:F0}%)" : "")}, rain {_rain:F2} snow {_snow:F2}";
                return;
            }
            if (BattleSettings.AtmoNativeRule) { NativeRuleWeights(at, force); return; }
            float L = Math.Max(100f, BattleSettings.AtmosphereBlendMetres);
            var sum = new Dictionary<string, float>(StringComparer.Ordinal);
            float total = 0f, deepest = 0f;
            string insideCulture = null;
            foreach ((Vec2 c, float outer, string culture) in _settlements)
            {
                float d = (c - at).Length - outer;
                if (d > 8f * L) continue;
                float w = d <= 0f ? 1f : (float)Math.Exp(-d / L);
                sum[culture] = (sum.TryGetValue(culture, out float have) ? have : 0f) + w;
                total += w;
                if (-d > deepest) { deepest = -d; insideCulture = culture; }
            }
            // Inside a settlement's own ring its culture is the sky, as a native town visit has it: the others' pull
            // fades to nothing over the first 300 m inside (the ring itself still blends the border).
            float pure = MathF.Clamp(deepest / 300f, 0f, 1f);
            if (insideCulture != null && pure > 0f) sum[insideCulture] = sum[insideCulture] + pure * 100f;
            string top = null, second = null;
            float wTop = 0f, wSecond = 0f;
            foreach (KeyValuePair<string, float> kv in sum)
            {
                if (kv.Value > wTop) { second = top; wSecond = wTop; top = kv.Key; wTop = kv.Value; }
                else if (kv.Value > wSecond) { second = kv.Key; wSecond = kv.Value; }
            }
            // Far from everything: the field atmosphere (native's choice outside settlements), eased in over the last 2 L.
            float field = total < 0.02f ? 1f : Math.Max(0f, 1f - total / 0.02f);
            string dominant;
            float minorWeight;
            string minor;
            if (top == null || field >= 0.5f)
            {
                dominant = FieldName; minor = top != null ? "semicloudy_" + top : null; minorWeight = top != null ? 1f - field : 0f;
            }
            else
            {
                dominant = "semicloudy_" + top;
                if (second != null && wSecond / (wTop + wSecond) > field) { minor = "semicloudy_" + second; minorWeight = wSecond / (wTop + wSecond); }
                else { minor = FieldName; minorWeight = field; }
            }
            // Hysteresis: the dominant culture stays until another leads by a clear margin (no flip-flop at 50/50).
            if (!force && dominant != _cultureDominant && minor == _cultureDominant && minorWeight > 0.35f)
            {
                (dominant, minor) = (minor, dominant);
                minorWeight = 1f - minorWeight;
            }
            _cultureDominant = dominant;
            _cultureMinor = minor;
            _cultureMinorWeight = MathF.Clamp(minorWeight, 0f, 0.5f) * (1f - pure);
            Report = $"{dominant}{(minor != null ? $" + {minor} {_cultureMinorWeight * 100f:F0}%" : "")}, weather {Event}{(WeatherFile != null ? $" ({WeatherFile} {WeatherWeight * 100f:F0}%)" : "")}, rain {_rain:F2} snow {_snow:F2}";
        }

        /// <summary>
        /// Native's rule (atmo_native_rule): DefaultMapWeatherModel.GetSelectedAtmosphereId gives a mission inside a
        /// town, castle or village semicloudy_&lt;its culture&gt; and every other one, a field battle anywhere on the map,
        /// semicloudy_field_battle. Here: the culture file inside the nearest settlement's outer ring, fading to the field
        /// file over atmo_native_fade_m outside it (the culture dominant down to half way), the weather files on top as
        /// before. The countryside then wears the battle maps' own light (coordinator, 2026-10-26); atmo_native_rule=0 is
        /// the regional blend.
        /// </summary>
        private static void NativeRuleWeights(Vec2 at, bool force)
        {
            float fade = Math.Max(20f, BattleSettings.AtmoNativeFadeMetres);
            float best = 0f;
            string bestCulture = null;
            foreach ((Vec2 c, float outer, string culture) in _settlements)
            {
                float d = (c - at).Length - outer;
                if (d >= fade) continue;
                float w = MathF.Clamp(1f - d / fade, 0f, 1f);
                if (w > best) { best = w; bestCulture = culture; }
            }
            string cult = bestCulture != null ? "semicloudy_" + bestCulture : null;
            string dominant, minor;
            float minorWeight;
            if (cult == null) { dominant = FieldName; minor = null; minorWeight = 0f; }
            else if (best >= 0.5f) { dominant = cult; minor = best < 1f ? FieldName : null; minorWeight = 1f - best; }
            else { dominant = FieldName; minor = cult; minorWeight = best; }
            if (!force && dominant != _cultureDominant && minor == _cultureDominant && minorWeight > 0.35f)
            {
                (dominant, minor) = (minor, dominant);
                minorWeight = 1f - minorWeight;
            }
            _cultureDominant = dominant;
            _cultureMinor = minor;
            _cultureMinorWeight = MathF.Clamp(minorWeight, 0f, 0.5f);
            Report = $"{dominant}{(minor != null && _cultureMinorWeight > 0f ? $" + {minor} {_cultureMinorWeight * 100f:F0}%" : "")} (native rule), weather {Event}{(WeatherFile != null ? $" ({WeatherFile} {WeatherWeight * 100f:F0}%)" : "")}, rain {_rain:F2} snow {_snow:F2}";
        }

        /// <summary>The campaign's weather event at the player, into the weather file and the density targets the way
        /// DefaultMapWeatherModel.GetSeasonRainAndSnowDataForOpeningMission / GetSelectedAtmosphereId do.</summary>
        private static void Weather(Scene scene)
        {
            if (!BattleSettings.AtmosphereWeather || Campaign.Current == null) { WeatherFile = null; _rainTarget = _snowTarget = 0f; _kindTarget = WorldWeather.Kind.Clear; return; }
            MapWeatherModel.WeatherEvent ev;
            try
            {
                Vec2 at = Agent.Main?.Position.AsVec2 ?? scene.LastFinalRenderCameraPosition.AsVec2;
                ev = Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(LivingWorld.SceneToMap(at));
            }
            catch (Exception) { return; }
            if (ev == Event && WeatherFile == Expected(ev)) return;
            Event = ev;
            bool winter = WorldWeather.RealSeason(scene) == 2;   // native season of the scene
            string file = Expected(ev);
            switch (ev)
            {
                case MapWeatherModel.WeatherEvent.Clear: _rainTarget = 0f; _snowTarget = 0f; _kindTarget = WorldWeather.Kind.Clear; break;
                case MapWeatherModel.WeatherEvent.LightRain: _rainTarget = 0.7f; _snowTarget = 0f; _kindTarget = WorldWeather.Kind.Rain; break;
                case MapWeatherModel.WeatherEvent.HeavyRain:
                case MapWeatherModel.WeatherEvent.Storm: _rainTarget = 0.92f; _snowTarget = 0f; _kindTarget = WorldWeather.Kind.Rain; break;
                case MapWeatherModel.WeatherEvent.Snowy:
                    // Native forces the mission's season to winter for a snowy event; our scene keeps its season, and
                    // snow particles only come in native winter (WorldWeather). Outside winter: the wet sky, no fall.
                    if (winter || BattleSettings.SnowAnySeason) { _rainTarget = 0.55f; _snowTarget = 0.7f; _kindTarget = WorldWeather.Kind.Snow; }
                    else { file = "wet"; _rainTarget = 0f; _snowTarget = 0f; _kindTarget = WorldWeather.Kind.Clear; }
                    break;
                case MapWeatherModel.WeatherEvent.Blizzard:
                    if (winter || BattleSettings.SnowAnySeason) { _rainTarget = 0.85f; _snowTarget = 0.85f; _kindTarget = WorldWeather.Kind.Snow; }
                    else { file = "semi_rainy"; _rainTarget = 0.5f; _snowTarget = 0f; _kindTarget = WorldWeather.Kind.Rain; }
                    break;
            }
            if (file != null && !Files.ContainsKey(file)) file = null;
            if (file != null) _lastWeatherFile = file;
            WeatherFile = file;
            Log.Info($"culture atmospheres: weather {ev} at the player -> {(file ?? "culture sky")}, rain {_rainTarget:F2}, snow {_snowTarget:F2}");
        }

        private static string Expected(MapWeatherModel.WeatherEvent ev)
        {
            switch (ev)
            {
                case MapWeatherModel.WeatherEvent.LightRain: return "wet";
                case MapWeatherModel.WeatherEvent.HeavyRain:
                case MapWeatherModel.WeatherEvent.Storm: return "dense_rainy";
                case MapWeatherModel.WeatherEvent.Snowy: return "semi_snowy";
                case MapWeatherModel.WeatherEvent.Blizzard: return "dense_snowy";
                default: return null;
            }
        }

        // ------------------------------------------------------------------ evaluation

        /// <summary>The curves at a light hour into the live block: the minor file first (snapshotted), the dominant
        /// last, then the float fields blended. True when a skybox keyframe of the dominant file was crossed since the
        /// last evaluation (or the dominant changed): the caller lets the skybox bit through once.</summary>
        public static bool Evaluate(Scene scene, float lightHour, float lastHour)
        {
            if (!Ready || !Files.TryGetValue(Dominant, out Loaded a) || a.Object == IntPtr.Zero)
            {
                MBMapScene.SetFrameForAtmosphere(scene, lightHour * 10f, 0f, false);
                return false;
            }
            IntPtr slot = InterpSlot(scene);
            IntPtr block = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            Loaded b = Minor != null && MinorWeight > 0.005f && Files.TryGetValue(Minor, out Loaded m) && m.Object != IntPtr.Zero ? m : null;
            if (b != null)
            {
                Marshal.WriteIntPtr(slot, b.Object);
                MBMapScene.SetFrameForAtmosphere(scene, lightHour * 10f, 0f, false);
                Marshal.Copy(block, Snapshot, 0, Snapshot.Length);
            }
            Marshal.WriteIntPtr(slot, a.Object);
            MBMapScene.SetFrameForAtmosphere(scene, lightHour * 10f, 0f, false);
            if (b != null)
            {
                float w = MinorWeight;
                foreach (int off in LerpOffsets)
                {
                    float av = AtmosphereBlock.ReadFloat(block + off);
                    float bv = BitConverter.ToSingle(Snapshot, off);
                    if (av != bv) AtmosphereBlock.WriteFloat(block + off, av + (bv - av) * w);
                }
            }
            Evaluations++;
            bool skybox = DominantChanged || (lastHour >= 0f && Crosses(a.SkyboxKeys, lastHour, lightHour));
            DominantChanged = false;
            // Only a change of texture needs the swap (and the director's sky-brightness dip that hides it): a culture
            // border crossing with the same skybox at this hour dimmed the sky to 35% for 20 s for nothing (hill_view,
            // Sargot pairs 2026-10-26: a near-black sky). Names unknown: swap as before.
            string now = SkyboxAt(a, lightHour);
            if (skybox && BattleSettings.SkyboxSwapByName && now != null && _skyShown != null && string.Equals(now, _skyShown, StringComparison.OrdinalIgnoreCase))
            {
                skybox = false;
                SkyboxSwapsSkipped++;
            }
            if (now != null && (skybox || _skyShown == null)) _skyShown = now;
            return skybox;
        }

        private static bool Crosses(float[] keys, float from, float to)
        {
            float lo = Math.Min(from, to), hi = Math.Max(from, to);
            if (hi - lo > 12f) return true;
            foreach (float k in keys) if (k > lo && k <= hi) return true;
            return false;
        }

        /// <summary>Tests: the block's float fields after evaluating one file alone at an hour (the plan untouched).</summary>
        public static float[] Probe(Scene scene, string name, float hour)
        {
            if (!Files.TryGetValue(name, out Loaded l) || l.Object == IntPtr.Zero) return null;
            IntPtr slot = InterpSlot(scene);
            IntPtr was = Marshal.ReadIntPtr(slot);
            int v = AtmosphereBlock.ReadVersion(scene);
            Marshal.WriteIntPtr(slot, l.Object);
            MBMapScene.SetFrameForAtmosphere(scene, hour * 10f, 0f, false);
            IntPtr block = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            var r = new float[LerpOffsets.Length];
            for (int i = 0; i < r.Length; i++) r[i] = AtmosphereBlock.ReadFloat(block + LerpOffsets[i]);
            Marshal.WriteIntPtr(slot, was);
            AtmosphereBlock.WriteVersion(scene, v);
            return r;
        }

        public static IEnumerable<string> LoadedNames => Files.Keys;
        public static int FieldCount => LerpOffsets.Length;
        public static int FieldOffset(int i) => LerpOffsets[i];
    }
}
