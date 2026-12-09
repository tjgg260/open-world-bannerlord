using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using TaleWorlds.Engine;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// atmo_photo_presets: the open world lit as native lights its missions (tools/re/NATIVE_MISSION_ATMOSPHERE.md).
    /// - **Native's rule.** In campaign mode the engine loads a TOD_photo preset for the integer hour (0x1969A0:
    ///   t = h &lt;= 12 ? h : 24 - h, the first preset in name order with the nearest time_of_day; rain_storm presets
    ///   only in a storm). Over it, only the campaign's season, time factors, sun angle and wind. The culture
    ///   interpolated files never reach a mission.
    /// - **Here.** An interpolated file in the format the director already evaluates (CultureAtmospheres), written at
    ///   mission start.
    ///   - Template: semicloudy_field_battle.
    ///   - Hours 5-19: each element native's presets carry gets keys at h x 10 with the value of the preset the
    ///     chooser picks for h (eased between hours by the file's flat tangents).
    ///   - String tracks (skybox, colour grade, sun texture) step at the hour; the sun and fog colour tracks too.
    ///   - Night (before 5:00 and after 19:00) stays the template's, so the director's night and moon are unchanged.
    ///   - The director keeps writing our clock's sun, and the weather files still take over in rain and snow.
    /// - **Where the engine finds it.** The loader 0x424680 tries the scene's own path (scene+0x2AB0) +
    ///   "Atmospheres/Interpolated/&lt;name&gt;.xml" before $BASE/Modules/Native/... The file is written there and in
    ///   our module's folder; when the engine finds neither, the load fails cleanly and the culture files stay.
    /// </summary>
    public static class PhotoAtmosphere
    {
        public const string Name = "photo_native";
        public const int FirstHour = 5, LastHour = 19;
        public static string Status { get; private set; } = "off";
        public static string WrittenTo { get; private set; }
        /// <summary>The preset each day hour shows (for the log and the tests).</summary>
        public static readonly Dictionary<int, string> Chosen = new Dictionary<int, string>();

        // Preset value name -> interpolation element (the template's "Category#name"). Names that differ between the two
        // formats are mapped explicitly; uncertain pairs (fog_falloff_offset, fog_scatter, brightpass_threshold,
        // global_envmap_multiplier) are left to the template.
        private static readonly Dictionary<string, string> Renamed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "middle_gray", "middle_grey" }, { "shadow_opacity", "sun_shadow_opacity" }, { "sunshafts_strength", "sun_shafts_intesity" },
            { "sky_noise_amount", "sky_noise" }, { "fog_falloff_minfog", "min_fog" }, { "skybox_height", "skybox_altitude" },
            { "anti_banding_noise_amount_", "banding_noise_amount" }, { "fog_scatter", "fog_scatter_blend" },
        };
        private static readonly HashSet<string> Skipped = new HashSet<string>(StringComparer.Ordinal)
        { "fog_falloff_offset", "brightpass_threshold", "global_envmap_multiplier" };

        /// <summary>
        /// The block fields a TOD_photo preset sets, by value-matching native's own blocks at 9:00 (09_00_Cloudy) and 18:00
        /// (06_00_Cloudy) in the Sargot v5 dumps (every field that differs between the two presets lands on one offset).
        /// Written over the curves' evaluation each curve tick (Apply). The sun's altitude, angle and rotation are left to
        /// our clock's sun.
        /// </summary>
        private static readonly (int Offset, string Key, int Index)[] Fields =
        {
            (0xA8, "minimum_ambient", 0), (0xB0, "sun_intesity", 0), (0xB4, "sky_brightness", 0), (0xBC, "sun_size", 0), (0xC0, "sky_noise_amount", 0),
            (0xC4, "sun_color", 0), (0xC8, "sun_color", 1), (0xCC, "sun_color", 2),
            (0xE4, "fog_ambient_color", 0), (0xE8, "fog_ambient_color", 1), (0xEC, "fog_ambient_color", 2),
            (0xF4, "fog_color", 0), (0xF8, "fog_color", 1), (0xFC, "fog_color", 2),
            (0x104, "cloud_shadow_color", 0), (0x108, "cloud_shadow_color", 1), (0x10C, "cloud_shadow_color", 2),
            (0x114, "fog_density", 0), (0x118, "fog_falloff", 0),
            (0x1C0, "global_envmap_color_factor", 0), (0x1C4, "global_envmap_color_factor", 1), (0x1C8, "global_envmap_color_factor", 2),
            (0x1D0, "rayleigh_constant", 0), (0x1D4, "mie_scatter_particle_size", 0), (0x1D8, "middle_gray", 0), (0x1DC, "sunshafts_strength", 0),
            (0x1E0, "fog_scatter", 0), (0x1E4, "scatter_strength", 0), (0x1E8, "brightpass_threshold", 0),
            (0x1EC, "min_exposure", 0), (0x1F0, "max_exposure", 0), (0x1F4, "target_exposure", 0), (0x1F8, "bloom_strength", 0), (0x1FC, "bloom_amount", 0),
            (0x204, "anti_banding_noise_amount_", 0), (0x2D0, "skybox_distance", 0), (0x2E0, "scene_scale", 0), (0x2E4, "fog_falloff_offset", 0),
            (0x2F0, "cloud_shadow_amount", 0), (0x2F4, "cloud_shadow_contrast", 0), (0x2F8, "cloud_shadow_begin_height", 0), (0x2FC, "cloud_shadow_end_height", 0),
            (0x300, "cloud_shadow_scale", 0), (0x304, "cloud_shadow_speed", 0),
        };
        private static readonly Dictionary<int, float[]> HourValues = new Dictionary<int, float[]>();
        public static int Writes;

        /// <summary>
        /// The hour's preset values written into the block after the curves (4 Hz, the director). Between two day hours the
        /// two presets are eased (smoothstep); from 4:00 to 5:00 and from 19:00 to 20:00 against the curves' own night values;
        /// nothing outside. This is native's block for that hour. The interpolated file's own floats are only the fallback;
        /// its string tracks still carry the skybox, grade and sun texture.
        /// </summary>
        public static void Apply(Scene scene, float hour)
        {
            if (!CultureAtmospheres.PhotoActive || HourValues.Count == 0 || scene == null) return;
            hour = ((hour % 24f) + 24f) % 24f;
            int h0 = (int)Math.Floor(hour);
            float f = hour - h0, w = f * f * (3f - 2f * f);
            HourValues.TryGetValue(h0, out float[] a);
            HourValues.TryGetValue(h0 + 1, out float[] b);
            if (a == null && b == null) return;
            IntPtr block = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            // The presets' fog numbers scaled for the world's long views (atmo_photo_fog_scale and kin), read here each call so a
            // change takes at once (until 11-13 they were multiplied in when the presets were read; same values when unchanged).
            float fogScale = BattleSettings.AtmoPhotoFogScale, scatterScale = BattleSettings.AtmoPhotoScatterScale;
            float fogScatterScale = BattleSettings.AtmoPhotoFogScatterScale, fogColourScale = BattleSettings.AtmoPhotoFogColorScale;
            for (int i = 0; i < Fields.Length; i++)
            {
                IntPtr at = block + Fields[i].Offset;
                int off = Fields[i].Offset;
                float k = off == 0x114 ? fogScale : off == 0x1E4 ? scatterScale : off == 0x1E0 ? fogScatterScale : off >= 0xF4 && off <= 0xFC ? fogColourScale : 1f;
                float va = a != null ? a[i] * k : float.NaN, vb = b != null ? b[i] * k : float.NaN;
                float cur = AtmosphereBlock.ReadFloat(at);
                if (float.IsNaN(va)) va = cur;   // 4:00 -> 5:00, and fields a preset lacks: the curves' value
                if (float.IsNaN(vb)) vb = cur;   // 19:00 -> 20:00
                AtmosphereBlock.WriteFloat(at, va + (vb - va) * w);
            }
            Writes++;
        }

        /// <summary>
        /// atmo_dusk_sun (R-121 light; 0..1, live): native's sunset presets give the sun one colour, (1, 0.45, 0.08) at 18:00, which takes the green
        /// and blue out of every field (our 18:00 land reads R:G 2.8 where KCD2's evening field reads 1.2). Here a low sun takes the colour the air
        /// gives it at its own height (the sky shader's own Rayleigh, ozone and haze: (1, 0.72, 0.37) at 12 degrees), from 25 degrees (none) to 12
        /// (full) and below; atmo_dusk_sun_gain scales its strength by the same weight (native's is 19 % of noon there, the beam's own about 70 %).
        /// Runs after Apply, which has just written the preset's values, so nothing accumulates.
        /// </summary>
        public static void DuskSun(Scene scene, float elevation)
        {
            float k = BattleSettings.AtmoDuskSun;
            if (k <= 0f || !CultureAtmospheres.PhotoActive || scene == null || elevation < -1f || elevation > 25f) return;
            float w = Math.Min(1f, (25f - elevation) / 13f);
            w = w * w * (3f - 2f * w) * k;
            double e = Math.Max(0.5, elevation), mass = 1.0 / (Math.Sin(e * Math.PI / 180.0) + 0.50572 * Math.Pow(e + 6.07995, -1.6364));   // (Kasten-Young)
            double r = Trans(5.8e-6 + 0.650e-6, mass), g = Trans(13.5e-6 + 1.881e-6, mass), b = Trans(33.1e-6 + 0.085e-6, mass), top = Math.Max(r, Math.Max(g, b));
            IntPtr block = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            for (int c = 0; c < 3; c++)
            {
                // (never redder than the preset: at 2 degrees the air's own colour, (1, 0.27, 0.02), is)
                float cur = AtmosphereBlock.ReadFloat(block + 0xC4 + 4 * c), want = Math.Max(cur, (float)((c == 0 ? r : c == 1 ? g : b) / top));
                AtmosphereBlock.WriteFloat(block + 0xC4 + 4 * c, cur + (want - cur) * w);
            }
            float s = AtmosphereBlock.ReadFloat(block + 0xB0);
            AtmosphereBlock.WriteFloat(block + 0xB0, s * (1f + (BattleSettings.AtmoDuskSunGain - 1f) * w));
        }

        private static double Trans(double beta, double mass) => Math.Exp(-beta * 7994.0 * mass);

        private static void FillHourValues(Dictionary<int, Preset> byHour)
        {
            HourValues.Clear();
            var inv = CultureInfo.InvariantCulture;
            foreach (var kv in byHour)
            {
                var v = new float[Fields.Length];
                for (int i = 0; i < Fields.Length; i++)
                {
                    v[i] = float.NaN;
                    if (kv.Value.Values.TryGetValue(Fields[i].Key, out string s))
                    {
                        string[] c = s.Split(',');
                        if (Fields[i].Index < c.Length && float.TryParse(c[Fields[i].Index].Trim(), NumberStyles.Float, inv, out float x))
                            v[i] = x;   // (the world's fog scales go on in Apply, live: a pair's same-load variants, light-2 11-13)
                    }
                    // The sky is fogged as if at skybox_distance (skybox.rsh, apply_advanced_fog_sky), and below the horizon it
                    // repeats the panorama's horizon row. Native's presets say 4500 m, enough for a settlement scene; our ground runs
                    // to the far plane (12.5 km), so it's fogged lighter than the sky behind it: the white line at the horizon.
                    if (Fields[i].Offset == 0x2D0 && BattleSettings.AtmoPhotoSkyboxDistance > 0) v[i] = BattleSettings.AtmoPhotoSkyboxDistance;
                }
                HourValues[kv.Key] = v;
            }
        }

        private sealed class Preset
        {
            public string Name;
            public float TimeOfDay;
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        /// <summary>
        /// Writes the file for this scene and returns the directories it went to (CultureAtmospheres looks there), or null
        /// when off or it could not be made.
        /// </summary>
        public static List<string> Prepare(Scene scene)
        {
            Chosen.Clear();
            WrittenTo = null;
            if (!BattleSettings.AtmoPhotoPresets) { Status = "off (atmo_photo_presets=0)"; return null; }
            try
            {
                string game = Path.GetFullPath(Path.Combine(ModulePaths.Own, "..", ".."));
                List<Preset> presets = ReadPresets(game);
                if (presets.Count == 0) { Status = "no TOD_photo presets found"; return null; }
                string template = Path.Combine(game, "Modules", "Native", "Atmospheres", "Interpolated", "semicloudy_field_battle.xml");
                if (!File.Exists(template)) { Status = "no semicloudy_field_battle.xml template"; return null; }
                var byHour = new Dictionary<int, Preset>();
                for (int h = FirstHour; h <= LastHour; h++)
                {
                    Preset p = Choose(presets, h);
                    if (p != null) { byHour[h] = p; Chosen[h] = p.Name; }
                }
                FillHourValues(byHour);
                string xml = Build(File.ReadAllText(template), byHour);
                var dirs = new List<string>();
                string scenePath = ScenePath(scene, game);
                foreach (string root in new[] { scenePath, ModulePaths.Own }.Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        string dir = Path.Combine(root, "Atmospheres", "Interpolated");
                        Directory.CreateDirectory(dir);
                        File.WriteAllText(Path.Combine(dir, Name + ".xml"), xml, new UTF8Encoding(false));
                        dirs.Add(dir);
                    }
                    catch (Exception e) { Log.Info($"photo atmosphere: could not write under {root}: {e.GetType().Name}: {e.Message}"); }
                }
                WrittenTo = string.Join("; ", dirs);
                Status = dirs.Count > 0 ? $"written ({presets.Count} presets; scene path '{scenePath ?? "?"}')" : "not written";
                Log.Info($"photo atmosphere: {Status} to {WrittenTo}; " + string.Join(", ", Chosen.Select(kv => $"{kv.Key}h {kv.Value}")));
                return dirs.Count > 0 ? dirs : null;
            }
            catch (Exception e)
            {
                Status = $"failed: {e.GetType().Name}: {e.Message}";
                Log.Info("photo atmosphere: " + Status);
                return null;
            }
        }

        /// <summary>The engine's 0x1969A0 for a day hour: t = h &lt;= 12 ? h : 24 - h, the first preset (name order) with the
        /// least |time_of_day - t|; no rain_storm presets (the weather files carry rain).</summary>
        private static Preset Choose(List<Preset> presets, int hour)
        {
            float t = hour <= 12 ? hour : 24 - hour;
            Preset best = null;
            float bestD = float.MaxValue;
            foreach (Preset p in presets)
            {
                float d = Math.Abs(p.TimeOfDay - t);
                if (d < bestD) { bestD = d; best = p; }
            }
            return best;
        }

        private static List<Preset> ReadPresets(string game)
        {
            var list = new List<Preset>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Native first, then the other modules (a later file of the same name overrides, as the engine warns).
            var modules = new List<string> { "Native" };
            try { modules.AddRange(Directory.GetDirectories(Path.Combine(game, "Modules")).Select(Path.GetFileName).Where(m => m != "Native")); } catch (Exception) { }
            var byName = new Dictionary<string, Preset>(StringComparer.OrdinalIgnoreCase);
            foreach (string m in modules)
            {
                string dir = Path.Combine(game, "Modules", m, "Atmospheres");
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "TOD_photo*.xml"))
                {
                    string n = Path.GetFileNameWithoutExtension(f);
                    if (n.IndexOf("rain_storm", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    Preset p = ReadPreset(f, n);
                    if (p != null) byName[n] = p;
                }
            }
            list.AddRange(byName.Values.OrderBy(p => p.Name, StringComparer.Ordinal));
            return list;
        }

        private static Preset ReadPreset(string file, string name)
        {
            try
            {
                var p = new Preset { Name = name, TimeOfDay = float.NaN };
                var settings = new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment, IgnoreWhitespace = true, IgnoreComments = true };
                using (XmlReader r = XmlReader.Create(file, settings))
                {
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element) continue;
                        if (r.Name != "value")
                        {
                            // Values kept as attributes (<global_ambient fog_ambient_color="1.000, 0.374, 0.013"/>: native's
                            // orange evening fill at 18:00).
                            for (int i = 0; i < r.AttributeCount; i++)
                            {
                                r.MoveToAttribute(i);
                                if (r.Name != "name" && r.Name != "value" && !p.Values.ContainsKey(r.Name)) p.Values[r.Name] = r.Value;
                            }
                            r.MoveToElement();
                            continue;
                        }
                        string k = r.GetAttribute("name"), v = r.GetAttribute("value");
                        if (k == null || v == null) continue;
                        if (!p.Values.ContainsKey(k)) p.Values[k] = v;
                    }
                }
                if (p.Values.TryGetValue("time_of_day", out string tod) && float.TryParse(tod, NumberStyles.Float, CultureInfo.InvariantCulture, out float t)) p.TimeOfDay = t;
                return float.IsNaN(p.TimeOfDay) ? null : p;
            }
            catch (Exception) { return null; }
        }

        /// <summary>The template with the day hours replaced. The files hold more than one root (an &lt;atmo&gt; block, then
        /// colour and string tracks): parsed under a wrapper and written back the same way.</summary>
        private static string Build(string templateText, Dictionary<int, Preset> byHour)
        {
            string body = templateText;
            int decl = body.IndexOf("?>", StringComparison.Ordinal);
            if (body.StartsWith("<?xml", StringComparison.Ordinal) && decl > 0) body = body.Substring(decl + 2);
            var doc = new XmlDocument { PreserveWhitespace = false };
            doc.LoadXml("<wrap>" + body + "</wrap>");
            var inv = CultureInfo.InvariantCulture;
            int lo = FirstHour * 10 - 5, hi = LastHour * 10 + 5;   // template keys strictly inside are replaced

            // Float curves.
            foreach (XmlElement el in doc.GetElementsByTagName("interpolation_element").Cast<XmlElement>().ToList())
            {
                string full = el.GetAttribute("name");
                int hash = full.IndexOf('#');
                string field = hash >= 0 ? full.Substring(hash + 1) : full;
                if (field == "skybox_texture" || field == "colorgrade_texture" || field == "sun_texture_name") continue;   // the string tracks carry these
                string presetKey = PresetKeyFor(field);
                if (presetKey == null) continue;
                var values = new Dictionary<int, float>();
                foreach (var kv in byHour)
                    if (kv.Value.Values.TryGetValue(presetKey, out string s) && float.TryParse(s.Split(',')[0], NumberStyles.Float, inv, out float f)) values[kv.Key] = f;
                if (values.Count == 0) continue;
                // The template's keys outside the day window, the preset's inside (a pair per hour, flat tangents as the
                // template's own), all re-appended in frame order (a stable sort keeps each pair's order).
                var kept = new List<XmlElement>();
                foreach (XmlElement k in el.GetElementsByTagName("key_frame").Cast<XmlElement>().ToList())
                {
                    el.RemoveChild(k);
                    if (!(float.TryParse(k.GetAttribute("frame"), NumberStyles.Float, inv, out float fr) && fr > lo && fr < hi)) kept.Add(k);
                }
                foreach (var kv in values)
                {
                    foreach (string tangent in new[] { "-2.000, 0.000", "2.000, 0.000" })
                    {
                        XmlElement k = doc.CreateElement("key_frame");
                        k.SetAttribute("frame", (kv.Key * 10).ToString(inv));
                        k.SetAttribute("value", kv.Value.ToString("0.000", inv));
                        k.SetAttribute("tangent", tangent);
                        kept.Add(k);
                    }
                }
                foreach (XmlElement k in kept.OrderBy(k => float.Parse(k.GetAttribute("frame"), NumberStyles.Float, inv)).ToList()) el.AppendChild(k);
            }
            // String tracks: time in frames (0..240).
            ReplaceKeys(doc, "skybox_texture", "skybox_background_texture_name", byHour, 10f, lo, hi, s => s);
            ReplaceKeys(doc, "colorgrade_texture", "color_grade_name", byHour, 10f, lo, hi, s => s);
            ReplaceKeys(doc, "sun_texture_name", "skybox_sun_texture_name", byHour, 10f, lo, hi, s => s);
            // Colour tracks: time as a fraction of the day (0..1).
            ReplaceKeys(doc, "sun_color", "sun_color", byHour, 1f / 24f, lo / 240f, hi / 240f, Vector);
            ReplaceKeys(doc, "fog_color", "fog_color", byHour, 1f / 24f, lo / 240f, hi / 240f, Vector);
            ReplaceKeys(doc, "fog_ambient_color", "fog_ambient_color", byHour, 1f / 24f, lo / 240f, hi / 240f, Vector);
            ReplaceKeys(doc, "global_ambient_color", "global_envmap_color_factor", byHour, 1f / 24f, lo / 240f, hi / 240f, Vector);

            var sb = new StringBuilder("<?xml version=\"1.0\"?>\n");
            var ws = new XmlWriterSettings { Indent = true, IndentChars = "\t", OmitXmlDeclaration = true, ConformanceLevel = ConformanceLevel.Fragment, NewLineChars = "\n" };
            using (var w = XmlWriter.Create(new StringWriter(sb, CultureInfo.InvariantCulture), ws))
                foreach (XmlNode n in doc.DocumentElement.ChildNodes) n.WriteTo(w);
            return sb.ToString();
        }

        private static string Vector(string v)
        {
            var inv = CultureInfo.InvariantCulture;
            string[] c = v.Split(',');
            if (c.Length < 3) return null;
            float[] f = c.Take(3).Select(x => float.TryParse(x.Trim(), NumberStyles.Float, inv, out float y) ? y : 0f).ToArray();
            return string.Format(inv, "{0:0.000}, {1:0.000}, {2:0.000}", f[0], f[1], f[2]);
        }

        /// <summary>Within the track element (e.g. &lt;skybox_texture&gt;&lt;string&gt;&lt;keys&gt;&lt;key time value/&gt;), keys inside the day
        /// window replaced by one per hour from the preset value.</summary>
        private static void ReplaceKeys(XmlDocument doc, string track, string presetKey, Dictionary<int, Preset> byHour, float timePerHour, float lo, float hi, Func<string, string> convert)
        {
            var inv = CultureInfo.InvariantCulture;
            XmlElement t = doc.DocumentElement.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.Name == track);
            XmlElement keys = t?.GetElementsByTagName("keys").OfType<XmlElement>().FirstOrDefault();
            if (keys == null) return;
            var add = new List<(float, string)>();
            foreach (var kv in byHour)
                if (kv.Value.Values.TryGetValue(presetKey, out string s) && !string.IsNullOrWhiteSpace(s) && convert(s.Trim()) is string v) add.Add((kv.Key * timePerHour, v));
            if (add.Count == 0) return;
            foreach (XmlElement k in keys.GetElementsByTagName("key").Cast<XmlElement>().ToList())
                if (float.TryParse(k.GetAttribute("time"), NumberStyles.Float, inv, out float tm) && tm > lo && tm < hi) keys.RemoveChild(k);
            var rest = keys.GetElementsByTagName("key").Cast<XmlElement>().ToList();
            foreach ((float time, string v) in add.OrderBy(a => a.Item1))
            {
                XmlElement after = rest.LastOrDefault(k => float.Parse(k.GetAttribute("time"), inv) < time);
                XmlElement k = doc.CreateElement("key");
                k.SetAttribute("time", time.ToString("0.000", inv));
                k.SetAttribute("value", v);
                if (after == null) keys.PrependChild(k); else keys.InsertAfter(k, after);
                rest.Add(k);
                rest = rest.OrderBy(x => float.Parse(x.GetAttribute("time"), inv)).ToList();
            }
        }

        private static string PresetKeyFor(string field)
        {
            foreach (var kv in Renamed) if (kv.Value == field) return kv.Key;
            return Skipped.Contains(field) ? null : field;
        }

        /// <summary>The scene's own path string (scene+0x2AB0, an rglString: buffer +8, length +0x10, as the enforced
        /// grade's at +0x750), "$BASE" resolved to the game folder; null when it does not read as a path.</summary>
        private static string ScenePath(Scene scene, string game)
        {
            try
            {
                IntPtr p = AtmosphereBlock.Ptr(scene);
                if (p == IntPtr.Zero) return null;
                IntPtr buf = Marshal.ReadIntPtr(p + 0x2AB0 + 8);
                int len = Marshal.ReadInt32(p + 0x2AB0 + 0x10);
                if (buf == IntPtr.Zero || len <= 0 || len > 1024) return null;
                var bytes = new byte[len];
                Marshal.Copy(buf, bytes, 0, len);
                string s = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
                if (s.Any(c => c < 32)) return null;
                s = s.Replace("$BASE", game).Replace('/', Path.DirectorySeparatorChar);
                return Path.IsPathRooted(s) ? s : Path.GetFullPath(Path.Combine(game, s));
            }
            catch (Exception) { return null; }
        }
    }
}
