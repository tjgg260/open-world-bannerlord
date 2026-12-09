using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Each settlement's own scene properties, blended in over its outer ring (S2 brief step 2). A native town visit
    /// gets, besides the culture's interpolated atmosphere, the scene.xscene environment properties of that town:
    /// fog_start_distance (30 m at Epicrotea, 50 m in most scenes, 0 in our world: the "one global haze"),
    /// scene_fog_falloff_offset, enforced_color_grade (18 settlements; our world enforces color_grade_empire_harsh
    /// everywhere, which hides the culture curves' own colour grade) and the wind. The vignette in the brief is the
    /// out_of_bounds_effects vignette (an edge-of-map effect, alpha 0 in every scene): nothing to blend. north_angle
    /// (341.9 at Epicrotea) cannot be honoured: the world is one scene with north up; the sun is the director's.
    ///
    /// Engine fields (TaleWorlds.Native.dll 0x6ac88eb2; the xscene reader 0x1BEB60 stores them): fog_start_distance at
    /// scene+0x770 (float), scene_fog_falloff_offset at scene+0x2D9C (float), enforced_color_grade an rglString at
    /// scene+0x750 (buffer +0x758, length +0x760) which render setup (0x1BA35A) swaps into the scene's colour-grade slot
    /// every frame while its length is over 0 -- so it overrides the atmosphere's grade and SetColorGradeBlend alike.
    /// Here the world's enforced grade is switched off for the open world (length 0, put back at mission end) and the
    /// settlements that enforce one get it through Scene.SetColorGradeBlend("", grade, t) (the empty first name leaves
    /// the curves' texture in place; 0x4C4FB0), crossfaded over scene_look_fade_m.
    ///
    /// Sources, in order: columns 9-14 of native_settlements_&lt;world&gt;.tsv when the builder wrote them (scene name,
    /// fog start, fog falloff offset, enforced grade, wind x, wind y; agreed with the World appearance session), else the
    /// native scene.xscene head read at run time from the game's SceneObj folders (the scene name from the campaign's
    /// LocationComplex). Budget: one nearest-settlement search at 4 Hz, a few field writes.
    /// </summary>
    public static class SceneLook
    {
        public const int FogStart = 0x770, FogFalloffOffset = 0x2D9C, EnforcedGrade = 0x750, EnforcedGradeBuffer = 0x758, EnforcedGradeLength = 0x760;

        public sealed class Look
        {
            public string SceneName;
            public float FogStartDistance = float.NaN, FogFalloff = float.NaN;
            public string Grade = "";
            public Vec2 Wind = new Vec2(float.NaN, float.NaN);
            public float NorthAngle = float.NaN;
            public bool WindChecked;
            public override string ToString() => $"{SceneName ?? "?"}: fog start {FogStartDistance:F0}, falloff {FogFalloff:F2}, grade '{Grade}', wind {Wind.x:F2},{Wind.y:F2}";
        }

        private static readonly Dictionary<string, Look> Looks = new Dictionary<string, Look>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Look> BySettlement = new Dictionary<string, Look>(StringComparer.Ordinal);
        private static (string Id, Vec2 At, float Outer)[] _settlements;
        private static Scene _scene;
        private static string _worldGrade = "";
        private static int _worldGradeLength;
        private static bool _gradeCleared;
        private static float _timer;
        private static Vec2 _baseWind, _windWritten = new Vec2(float.NaN, float.NaN);
        private static string _blendGrade;
        private static float _blendAlpha = -1f;
        private static float _fogStartWritten = float.NaN, _falloffWritten = float.NaN;

        /// <summary>The world scene's own enforced grade and its string length (0 when it has none), for the tests' "before".</summary>
        public static string WorldGrade => _worldGrade;
        public static int WorldGradeLength => _worldGradeLength;

        /// <summary>The nearest settlement's own wind and how far into its ring the player is (WeatherWind blends it in).</summary>
        public static Vec2 TownWind { get; private set; } = Vec2.Invalid;
        public static float TownBlend { get; private set; }

        public static string Nearest { get; private set; } = "";
        public static float Blend { get; private set; }
        public static Look NearestLook { get; private set; }
        public static string Report => $"scene look: {(Nearest.Length > 0 ? $"{Nearest} {Blend * 100f:F0}% ({NearestLook})" : "no settlement near")}; tile {TileScene} (wind {_tileWind.x:F1},{_tileWind.y:F1}); fog start {_fogStartWritten:F0}, falloff {_falloffWritten:F2}, grade blend {(_blendGrade ?? "-")} {Math.Max(0f, _blendAlpha):F2}, world grade '{_worldGrade}' {(_gradeCleared ? "off" : "on")}";

        /// <summary>The director's start: the world's enforced grade off, the settlement table, the base wind.</summary>
        public static void Start(Scene scene)
        {
            _scene = scene;
            Looks.Clear();
            BySettlement.Clear();
            _blendGrade = null; _blendAlpha = -1f; _fogStartWritten = _falloffWritten = float.NaN; _windWritten = new Vec2(float.NaN, float.NaN);
            Nearest = ""; Blend = 0f; NearestLook = null;
            if (!BattleSettings.SceneLook) return;
            try
            {
                IntPtr p = AtmosphereBlock.Ptr(scene);
                _worldGradeLength = Marshal.ReadInt32(p + EnforcedGradeLength);
                IntPtr buf = Marshal.ReadIntPtr(p + EnforcedGradeBuffer);
                _worldGrade = _worldGradeLength > 0 && buf != IntPtr.Zero ? Marshal.PtrToStringAnsi(buf, _worldGradeLength) : "";
                if (_worldGradeLength > 0 && BattleSettings.SceneLookClearGrade)
                {
                    Marshal.WriteInt32(p + EnforcedGradeLength, 0);
                    _gradeCleared = true;
                }
                _baseWind = new Vec2(float.NaN, float.NaN);   // read on the first tick: NavalWorldLogic rotates the scene's wind at its start
                _settlements = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(
                    System.Linq.Enumerable.Where(NativeSettlementLoader.AllSettlements(), s => s.Kind != "tile" && s.Kind != "hideout"),
                    s => (s.Id, s.Centre, s.Outer)));
                int fromTsv = 0;
                foreach ((string id, Look l) in NativeSettlementLoader.SceneLooks()) { BySettlement[id] = l; fromTsv++; }
                float worldFogStart = AtmosphereBlock.ReadFloat(p + FogStart), worldFalloff = AtmosphereBlock.ReadFloat(p + FogFalloffOffset);
                Log.Info($"scene look: on; world fog start {worldFogStart:F0} -> base {BattleSettings.FogStartBase:F0} m, falloff offset {worldFalloff:F2}, enforced grade '{_worldGrade}' {(_gradeCleared ? "switched off" : "kept")}; " +
                         $"{_settlements.Length} settlements, {fromTsv} looks from the tsv (the rest read from scene.xscene on demand)");
                Write(p, BattleSettings.FogStartBase, 0f);
            }
            catch (Exception e)
            {
                Log.Info($"scene look: start failed: {e.GetType().Name}: {e.Message}");
                _settlements = null;
            }
        }

        /// <summary>Mission end: the world's own values back.</summary>
        public static void End(Scene scene)
        {
            if (scene == null) return;
            try
            {
                IntPtr p = AtmosphereBlock.Ptr(scene);
                if (_gradeCleared) { Marshal.WriteInt32(p + EnforcedGradeLength, _worldGradeLength); _gradeCleared = false; }
                if (_blendGrade != null) { scene.SetColorGradeBlend("", _blendGrade, 0f); _blendGrade = null; }
            }
            catch (Exception) { }
            _scene = null;
            _settlements = null;
        }

        /// <summary>4 Hz from the director: the nearest settlement's properties, weighted by how far inside its outer ring
        /// (plus scene_look_fade_m) the player is.</summary>
        public static void Tick(Scene scene, float dt)
        {
            if (_settlements == null || !BattleSettings.SceneLook) return;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.25f;
            Vec2 at = Agent.Main?.Position.AsVec2 ?? scene.LastFinalRenderCameraPosition.AsVec2;
            if (!at.IsValid) return;
            float fade = Math.Max(1f, BattleSettings.SceneLookFadeMetres);
            string best = null;
            float bestT = 0f;
            foreach ((string id, Vec2 c, float outer) in _settlements)
            {
                float d = (c - at).Length - outer;
                float t = d <= 0f ? 1f : 1f - d / fade;
                if (t > bestT) { bestT = t; best = id; }
            }
            Look look = best != null ? LookOf(best) : null;
            Nearest = best ?? "";
            Blend = look != null ? MathF.Clamp(bestT, 0f, 1f) : 0f;
            NearestLook = look;
            IntPtr p = AtmosphereBlock.Ptr(scene);
            float t2 = Blend;
            // Outside the settlement's ring: the battle tile's own properties (scene_look_battle_tiles), eased.
            TickTile(at, 0.25f);
            float baseFog = !float.IsNaN(_tileFog) ? _tileFog : BattleSettings.FogStartBase;
            float baseFalloff = !float.IsNaN(_tileFalloff) ? _tileFalloff : 0f;
            float fogStart = look != null && !float.IsNaN(look.FogStartDistance) ? MBMath.Lerp(baseFog, look.FogStartDistance, t2) : baseFog;
            float falloff = look != null && !float.IsNaN(look.FogFalloff) ? MBMath.Lerp(baseFalloff, look.FogFalloff, t2) : baseFalloff;
            if (CultureAtmospheres.PhotoActive) falloff -= BattleSettings.AtmoFogHeightM;   // (the shader's offset is this + block+0x2E4: 0xB631D)
            if (MistBlend > 0f && !float.IsNaN(MistOffset)) falloff = MBMath.Lerp(falloff, MistOffset, MBMath.ClampFloat(MistBlend, 0f, 1f));
            if (ForceFalloff.HasValue) falloff = ForceFalloff.Value;
            Write(p, fogStart, falloff);
            // Wind: the settlement's own over its ring, the battle tile's outside it, handed to WeatherWind (which owns
            // the scene's wind: the weather, the hour and gusts on top; a War Sails storm's wind and ships stay the naval
            // lane's).
            bool townWind = look != null && !float.IsNaN(look.Wind.x);
            if (_tileWind.IsValid)
            {
                TownWind = townWind ? Vec2.Lerp(_tileWind, look.Wind, t2) : _tileWind;
                TownBlend = 1f;
            }
            else if (townWind) { TownWind = look.Wind; TownBlend = t2; }
            else { TownWind = Vec2.Invalid; TownBlend = 0f; }
            if (!BattleSettings.WeatherWind)
            {
                // Without WeatherWind: the town's wind written here as before (a storm at sea still wins).
                if (float.IsNaN(_baseWind.x)) _baseWind = scene.GetGlobalWindVelocity();
                bool storm = (Mission.Current?.GetMissionBehavior<Naval.SeaWeather>()?.Storminess ?? 0f) > 0.05f;
                if (storm) { }
                else if (look != null && !float.IsNaN(look.Wind.x))
                {
                    Vec2 wind = Vec2.Lerp(_baseWind, look.Wind, t2);
                    if ((wind - _windWritten).LengthSquared > 1e-4f) { scene.SetGlobalWindVelocity(in wind); _windWritten = wind; }
                }
                else if (!float.IsNaN(_windWritten.x) && (_windWritten - _baseWind).LengthSquared > 1e-4f) { scene.SetGlobalWindVelocity(in _baseWind); _windWritten = _baseWind; }
            }
            // Colour grade: an enforced one crossfades in through the blend slot (the curves' texture stays first).
            string grade = look != null && !string.IsNullOrEmpty(look.Grade) ? look.Grade : null;
            float alpha = grade != null ? t2 : 0f;
            if (grade != null && grade != _blendGrade) { _blendGrade = grade; _blendAlpha = -1f; }
            if (_blendGrade != null && Math.Abs(alpha - _blendAlpha) > 0.002f)
            {
                scene.SetColorGradeBlend("", _blendGrade, alpha);
                _blendAlpha = alpha;
                if (alpha <= 0f && grade == null) _blendGrade = null;
            }
        }

        /// <summary>frameab "fog falloff -100/-200": scene_fog_falloff_offset held at this value (null = the places' own).
        /// The test of the countryside's missing aerial haze: the engine thins fog with height and our ground stands at
        /// other heights than the battle scenes'.</summary>
        public static float? ForceFalloff;

        /// <summary>The valley mist's height offset (SeaFog, valley_mist): the value to write at scene+0x2D9C so the shader's
        /// fog offset (this + block+0x2E4) stands at the valley floor plus the mist's top, blended in by MistBlend (0 = the
        /// places' own offset).</summary>
        public static float MistOffset = float.NaN, MistBlend;

        private static string _tileScene;
        private static Look _tileLook;
        private static float _tileTimer, _tileFog = float.NaN, _tileFalloff = float.NaN;
        private static Vec2 _tileWind = Vec2.Invalid;
        public static string TileScene => _tileScene ?? "";

        /// <summary>
        /// The battle scene the campaign map names for the player's place (IMapScene.GetMapPatchAtPosition, then
        /// SceneModel.GetBattleSceneForMapPatch: the scene a native battle here loads), looked up once a second, and its
        /// scene properties eased toward over about 8 s (no step at a patch border). A native battle keeps its scene's
        /// own wind, fog start and falloff (the campaign's AtmosphereInfo carries none of them on land).
        /// </summary>
        private static void TickTile(Vec2 at, float dt)
        {
            if (!BattleSettings.SceneLookBattleTiles || TaleWorlds.CampaignSystem.Campaign.Current == null) { _tileWind = Vec2.Invalid; _tileFog = _tileFalloff = float.NaN; return; }
            if ((_tileTimer -= dt) <= 0f)
            {
                _tileTimer = 1f;
                try
                {
                    var cv = new TaleWorlds.CampaignSystem.CampaignVec2(LivingWorld.SceneToMap(at), true);
                    var patch = TaleWorlds.CampaignSystem.Campaign.Current.MapSceneWrapper.GetMapPatchAtPosition(in cv);
                    string sc = TaleWorlds.CampaignSystem.Campaign.Current.Models.SceneModel.GetBattleSceneForMapPatch(patch, false);
                    if (!string.IsNullOrEmpty(sc) && sc != _tileScene)
                    {
                        _tileScene = sc;
                        _tileLook = ReadScene(sc);
                        Log.Info($"scene look: battle tile {sc} -> {(_tileLook != null ? _tileLook.ToString() : "no xscene")}");
                    }
                }
                catch (Exception e) { if (_tileScene != "?") Log.Info($"scene look: battle tile lookup failed: {e.GetType().Name}: {e.Message}"); _tileScene = "?"; _tileLook = null; }
            }
            float k = 1f - (float)Math.Exp(-dt / 8f);
            Look l = _tileLook;
            if (l != null && !float.IsNaN(l.Wind.x)) _tileWind = _tileWind.IsValid ? Vec2.Lerp(_tileWind, l.Wind, k) : l.Wind;
            if (l != null && !float.IsNaN(l.FogStartDistance)) _tileFog = float.IsNaN(_tileFog) ? l.FogStartDistance : MBMath.Lerp(_tileFog, l.FogStartDistance, k);
            if (l != null && !float.IsNaN(l.FogFalloff)) _tileFalloff = float.IsNaN(_tileFalloff) ? l.FogFalloff : MBMath.Lerp(_tileFalloff, l.FogFalloff, k);
        }

        private static void Write(IntPtr p, float fogStart, float falloff)
        {
            if (Math.Abs(fogStart - _fogStartWritten) > 0.01f || float.IsNaN(_fogStartWritten)) { AtmosphereBlock.WriteFloat(p + FogStart, fogStart); _fogStartWritten = fogStart; }
            if (Math.Abs(falloff - _falloffWritten) > 0.001f || float.IsNaN(_falloffWritten)) { AtmosphereBlock.WriteFloat(p + FogFalloffOffset, falloff); _falloffWritten = falloff; }
        }

        /// <summary>The settlement's look: from the tsv, else the native xscene (found once; null when neither has it).</summary>
        public static Look LookOf(string settlementId)
        {
            if (BySettlement.TryGetValue(settlementId, out Look l))
            {
                // The builder's tsv reads "wind" only: most scenes write "wind_meters" (vlandia_town_e's wind came back NaN).
                if (l != null && float.IsNaN(l.Wind.x) && !l.WindChecked && l.SceneName != null)
                {
                    l.WindChecked = true;
                    try { Look x = ReadScene(l.SceneName); if (x != null) l.Wind = x.Wind; } catch (Exception) { }
                }
                return l;
            }
            l = null;
            try
            {
                string scene = SceneNameOf(settlementId);
                if (scene != null) l = ReadScene(scene);
            }
            catch (Exception e) { Log.Info($"scene look: {settlementId}: {e.GetType().Name}: {e.Message}"); }
            BySettlement[settlementId] = l;
            if (l != null) Log.Info($"scene look: {settlementId} -> {l}");
            return l;
        }

        private static string SceneNameOf(string settlementId)
        {
            var s = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(settlementId);
            var complex = s?.LocationComplex;
            if (complex == null) return null;
            var loc = complex.GetLocationWithId(s.IsVillage ? "village_center" : "center");
            if (loc == null) return null;
            int level = 0;
            try { level = s.Town != null ? s.Town.GetWallLevel() : 0; } catch (Exception) { }
            string name = loc.GetSceneName(level);
            if (string.IsNullOrEmpty(name)) name = loc.GetSceneName(0);
            return string.IsNullOrEmpty(name) ? null : name;
        }

        /// <summary>The environment properties from the head of a native scene.xscene (8 KB is plenty: the entities
        /// follow), from any module's SceneObj folder.</summary>
        public static Look ReadScene(string sceneName)
        {
            if (Looks.TryGetValue(sceneName, out Look have)) return have;
            Look l = null;
            string game = Path.GetFullPath(Path.Combine(ModulePaths.Own, "..", ".."));
            foreach (string module in new[] { "SandBoxCore", "SandBox", "Native", "NavalDLC", "CustomBattle" })
            {
                string f = Path.Combine(game, "Modules", module, "SceneObj", sceneName, "scene.xscene");
                if (!File.Exists(f)) continue;
                var head = new byte[8192];
                int n;
                using (FileStream fs = File.OpenRead(f)) n = fs.Read(head, 0, head.Length);
                l = Parse(System.Text.Encoding.UTF8.GetString(head, 0, n));
                l.SceneName = sceneName;
                break;
            }
            Looks[sceneName] = l;
            return l;
        }

        private static readonly Regex Property = new Regex("<property name=\"([a-z_]+)\" value=\"([^\"]*)\"", RegexOptions.Compiled);

        public static Look Parse(string xsceneHead)
        {
            var l = new Look();
            var inv = CultureInfo.InvariantCulture;
            foreach (Match m in Property.Matches(xsceneHead))
            {
                string k = m.Groups[1].Value, v = m.Groups[2].Value;
                switch (k)
                {
                    case "fog_start_distance": float.TryParse(v, NumberStyles.Float, inv, out l.FogStartDistance); break;
                    case "scene_fog_falloff_offset": float.TryParse(v, NumberStyles.Float, inv, out l.FogFalloff); break;
                    case "enforced_color_grade": l.Grade = v.Trim(); break;
                    case "north_angle": float.TryParse(v, NumberStyles.Float, inv, out l.NorthAngle); break;
                    case "wind_meters":
                    case "wind":
                        if (k == "wind" && !float.IsNaN(l.Wind.x)) break;   // wind_meters (m/s) wins over the older "wind"
                        string[] c = v.Split(',');
                        if (c.Length == 2 && float.TryParse(c[0], NumberStyles.Float, inv, out float wx) && float.TryParse(c[1], NumberStyles.Float, inv, out float wy)) l.Wind = new Vec2(wx, wy);
                        break;
                }
            }
            return l;
        }

        /// <summary>A tsv row's columns 9-14 (scene name, fog start, fog falloff offset, enforced grade, wind x, wind y),
        /// or null when the row has none.</summary>
        public static Look FromRow(string[] f)
        {
            if (f.Length < 10 || string.IsNullOrEmpty(f[8])) return null;
            var inv = CultureInfo.InvariantCulture;
            var l = new Look { SceneName = f[8] };
            if (f.Length > 9) float.TryParse(f[9], NumberStyles.Float, inv, out l.FogStartDistance);
            if (f.Length > 10) float.TryParse(f[10], NumberStyles.Float, inv, out l.FogFalloff);
            if (f.Length > 11) l.Grade = f[11].Trim();
            if (f.Length > 13 && float.TryParse(f[12], NumberStyles.Float, inv, out float wx) && float.TryParse(f[13], NumberStyles.Float, inv, out float wy)) l.Wind = new Vec2(wx, wy);
            if (f.Length > 14) float.TryParse(f[14], NumberStyles.Float, inv, out l.NorthAngle);
            return l;
        }
    }
}
