using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// road_ruts (road phase 2, S5 2026-11-26; D067 reopened -- the user on rm89vc8: the roads "don't really show as roads, just
    /// areas where there's not wheat"): the ruts of road_ruts_&lt;world&gt;.tsv (road_decals.rut_rows) laid near the player as
    /// DEFERRED MESH DECALS, GroundPlates' route (decal_mesh_flipped + a copy of deferred_decal_material, terrain only): the
    /// packed road_part decal components draw nothing in a built world (no decal atlas holds their material; decalab A/B, run
    /// 20261126_224854). Roads get road_mud_02_decal_d's whole rutted strip (its own normal and specular), tracks two worn
    /// wheel lines from decal_dirt_d's dusty bands (the row's vector argument picks the band). The pieces within road_ruts_radius
    /// of the player are in the world, at most road_ruts_max, a few made a tick, faded out over the radius' last quarter; the
    /// ground height is the game's own at the piece (the fine ground, road bed and all). Off by default.
    /// </summary>
    public class RoadRuts : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static RoadRuts Current { get; private set; }
        public static string Report = "";

        private RoadRutRules.Grid _grid;
        private readonly Dictionary<int, GameEntity> _live = new Dictionary<int, GameEntity>();
        private readonly Dictionary<int, float> _alpha = new Dictionary<int, float>();
        private readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();
        private float _timer;
        private bool _failed, _hidden;
        public int Made, Removed, Pieces;

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            Current = this;
            try
            {
                string path = Path.Combine(WorldData.Root, $"road_ruts_{Mission.SceneName}.tsv");
                if (!File.Exists(path)) { Log.Info($"road ruts: no road_ruts_{Mission.SceneName}.tsv -- off"); _failed = true; return; }
                List<RoadRutRules.Piece> pieces = RoadRutRules.Parse(File.ReadLines(path), out int bad);
                _grid = new RoadRutRules.Grid(pieces);
                Pieces = pieces.Count;
                Log.Info($"road ruts: {pieces.Count} pieces ({pieces.Count(p => p.Kind == "road")} on roads, {pieces.Count(p => p.Kind == "track")} wheel lines){(bad > 0 ? $", {bad} rows unreadable" : "")}; " +
                         $"radius {BattleSettings.RoadRutsRadius:F0} m, at most {BattleSettings.RoadRutsMax}");
            }
            catch (Exception e) { _failed = true; Log.Info($"road ruts: the table failed: {e.GetType().Name}: {e.Message} -- off"); }
        }

        protected override void OnEndMission()
        {
            foreach (int k in _live.Keys.ToList()) Remove(k);
            if (Current == this) Current = null;
            base.OnEndMission();
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed || _grid == null) return;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Tick(); }
            catch (Exception e) { _failed = true; Log.Info($"road ruts: failed, off for this mission: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Every rut hidden or shown (the frame pair's and the tests' A/B).</summary>
        public void SetHidden(bool hidden)
        {
            _hidden = hidden;
            foreach (KeyValuePair<int, GameEntity> kv in _live) kv.Value?.SetVisibilityExcludeParents(!hidden && _alpha.TryGetValue(kv.Key, out float a) && a > 0.01f);
            Log.Info($"road ruts: {(hidden ? "HIDDEN" : "shown")} ({_live.Count} in the world)");
        }

        public bool Hidden => _hidden;
        public int InWorld => _live.Count;

        private void Tick()
        {
            Vec2 at = Agent.Main?.Position.AsVec2 ?? Mission.Scene.LastFinalRenderCameraPosition.AsVec2;
            float radius = Math.Max(30f, BattleSettings.RoadRutsRadius);
            List<int> want = _grid.Near(at.x, at.y, radius, Math.Max(1, BattleSettings.RoadRutsMax));
            var wanted = new HashSet<int>(want);
            foreach (int k in _live.Keys.Where(k => !wanted.Contains(k)).ToList()) Remove(k);
            int made = 0, budget = Math.Max(1, BattleSettings.RoadRutsPerTick);
            foreach (int k in want)
            {
                if (!_live.ContainsKey(k))
                {
                    if (made >= budget) continue;
                    if (!Create(k)) return;
                    made++;
                }
                RoadRutRules.Piece p = _grid.Pieces[k];
                float d = (new Vec2(p.X, p.Y) - at).Length;
                float a = RoadRutRules.Alpha(d, radius) * p.Alpha;
                if (!_alpha.TryGetValue(k, out float was) || Math.Abs(a - was) > 0.03f)
                {
                    _live[k].SetAlpha(a);
                    _live[k].SetVisibilityExcludeParents(a > 0.01f && !_hidden);
                    _alpha[k] = a;
                }
            }
            Report = $"{_live.Count} ruts in the world of {Pieces}, made {Made}, removed {Removed}";
        }

        private bool Create(int k)
        {
            RoadRutRules.Piece p = _grid.Pieces[k];
            Material m = MaterialFor(p.Texture);
            MetaMesh mesh = m == null ? null : MetaMesh.GetCopy(BattleSettings.GroundPlatesMesh, false, true);
            if (mesh == null)
            {
                _failed = true;
                Log.Info($"road ruts: no decal mesh {BattleSettings.GroundPlatesMesh} or no material for {p.Texture} -- off");
                return false;
            }
            Scene scene = Mission.Scene;
            GameEntity e = GameEntity.CreateEmpty(scene, false, false, false);
            e.Name = "cwe_road_rut";
            e.AddMultiMesh(mesh, true);
            for (int i = 0; i < mesh.MeshCount; i++)
            {
                Mesh mm = mesh.GetMeshAtIndex(i);
                if (mm == null) continue;
                mm.SetMaterial(m);
                mm.SetVectorArgument(p.Us, p.Vs, p.Uo, p.Vo);
                mm.SetVectorArgument2(0f, 0f, 0f, 0f);
                // the piece's tint as the mesh factor colour (a road rut darkened; whether the deferred decal shader takes the
                // factor's rgb as well as its alpha is for the decal look in game -- the decal's own normal map grooves it either way)
                uint g = (uint)Math.Round(Math.Max(0f, Math.Min(1f, p.Tint)) * 255f);
                mm.Color = 0xFF000000u | (g << 16) | (g << 8) | g;
            }
            // The box (GroundPlates): half extents on the frame's columns, s along the way (the texture's u), f across it;
            // the ground's own height at the piece, a depth that holds a crowned bed on a slope.
            float yaw = p.YawDeg * ((float)Math.PI / 180f);
            Vec2 c = new Vec2(p.X, p.Y);
            var f = MatrixFrame.Identity;
            f.rotation.s = new Vec3((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0f) * p.HalfLength;
            f.rotation.f = new Vec3(-(float)Math.Sin(yaw), (float)Math.Cos(yaw), 0f) * p.HalfWidth;
            f.rotation.u = new Vec3(0f, 0f, Math.Max(0.5f, BattleSettings.RoadRutsDepth));
            f.origin = new Vec3(c.x, c.y, scene.GetTerrainHeight(c, true));
            e.SetGlobalFrame(in f);
            e.EntityFlags |= EntityFlags.NoOcclusionCulling;
            _live[k] = e;
            _alpha.Remove(k);
            if (Made == 0) Log.Info($"road ruts: first {p.Kind} piece {p.Texture} at ({p.X:F0},{p.Y:F0}) z {f.origin.z:F1}, {2f * p.HalfLength:F1} x {2f * p.HalfWidth:F1} m, yaw {p.YawDeg:F0}");
            Made++;
            return true;
        }

        private void Remove(int k)
        {
            if (_live.TryGetValue(k, out GameEntity e)) { try { e?.Remove(0); } catch (Exception) { } }
            _live.Remove(k);
            _alpha.Remove(k);
            Removed++;
        }

        /// <summary>A copy of the deferred decal material with the native texture as its diffuse, its own _n / _s when the
        /// game has them, terrain only.</summary>
        private Material MaterialFor(string diffuse)
        {
            if (_materials.TryGetValue(diffuse, out Material have)) return have;
            Material m = null;
            try
            {
                Texture t = Texture.GetFromResource(diffuse);
                Material baseMat = Material.GetFromResource(BattleSettings.GroundPlatesMaterial);
                if (t != null && baseMat != null)
                {
                    m = baseMat.CreateCopy();
                    string was = BlendState(m);
                    // D079: a native texture nothing in the scene uses may never stream in (a decal does not ask for it): black
                    bool loaded = t.IsLoaded();
                    if (BattleSettings.RoadRutsPreload) t.PreloadTexture(false);
                    was += $"; {diffuse} loaded {(loaded ? "yes" : "no")} at the ask{(BattleSettings.RoadRutsPreload ? ", preload asked" : "")}";
                    m.SetTexture(Material.MBTextureType.DiffuseMap, t);
                    string stem = diffuse.EndsWith("_d", StringComparison.Ordinal) ? diffuse.Substring(0, diffuse.Length - 2) : diffuse;
                    Texture n = null, s = null;
                    if (BattleSettings.RoadRutsNativeMaps)
                    {
                        n = Texture.GetFromResource(stem + "_n");
                        s = Texture.GetFromResource(stem + "_s");
                    }
                    else
                    {
                        // D079: a flat normal and a low specular (GroundPlates' recipe; the base's own maps must not show through)
                        if (_flatNormal == null) _flatNormal = GroundPlates.Solid(128, 128, 255, 128);
                        if (_lowSpecular == null) _lowSpecular = GroundPlates.Solid(24, 24, 24, 255);
                        n = _flatNormal;
                        s = _lowSpecular;
                    }
                    if (n != null) m.SetTexture(Material.MBTextureType.BumpMap, n);
                    if (s != null) m.SetTexture(Material.MBTextureType.SpecularMap, s);
                    m.AddMaterialShaderFlag("render_on_terrain", false);
                    m.RemoveMaterialShaderFlag("render_on_objects");
                    m.RemoveMaterialShaderFlag("render_on_grass");
                    // D079: vc10 drew every piece opaque (black puddle squares). The blend mode the G-buffer decal needs, and an
                    // alpha test so a piece's clear texels are cut whatever the blend does.
                    int blend = BattleSettings.RoadRutsBlendMode;
                    if (blend >= 0 && blend < (int)Material.MBAlphaBlendMode.Total) m.SetAlphaBlendMode((Material.MBAlphaBlendMode)blend);
                    float test = BattleSettings.RoadRutsAlphaTest;
                    if (test > 0f)
                    {
                        m.AddMaterialShaderFlag("alpha_test", false);
                        m.SetAlphaTestValue(test);
                    }
                    string native = BattleSettings.RoadRutsNativeMaps ? $"normal {(n != null ? stem + "_n" : "the base's")}, specular {(s != null ? stem + "_s" : "the base's")}" : "flat normal, low specular";
                    Log.Info($"road ruts: material for {diffuse} ({native}); base {BattleSettings.GroundPlatesMaterial}: {was}; now: {BlendState(m)}");
                }
                else Log.Info($"road ruts: no texture {diffuse} or no {BattleSettings.GroundPlatesMaterial}");
            }
            catch (Exception e) { Log.Info($"road ruts: material for {diffuse} failed: {e.GetType().Name}: {e.Message}"); m = null; }
            _materials[diffuse] = m;
            return m;
        }

        private static Texture _flatNormal, _lowSpecular;

        /// <summary>D079: a material's blend mode, alpha test value and shader flags (with the alpha_test flag's mask), for the log.</summary>
        private static string BlendState(Material m)
        {
            try
            {
                Shader sh = m.GetShader();
                ulong mask = 0;
                try { mask = sh?.GetMaterialShaderFlagMask("alpha_test", false) ?? 0; } catch (Exception) { }
                ulong flags = m.GetShaderFlags();
                return $"blend {m.GetAlphaBlendMode()}, alpha test {m.GetAlphaTestValue():F2}, shader {sh?.Name ?? "?"} flags {flags:x}"
                       + (mask != 0 ? $" (alpha_test {((flags & mask) != 0 ? "on" : "off")})" : " (no alpha_test flag)");
            }
            catch (Exception e) { return $"? ({e.GetType().Name})"; }
        }
    }
}
