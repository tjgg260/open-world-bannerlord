using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The world's water height at a point from its own water planes (tools/world/water_fill.py: every settlement's
    /// water and river reach as planes under cwe_water / cwe_rivers), else the sea (Scene.GetWaterLevel). Unlike
    /// Scene.GetWaterLevelAtPosition it does not depend on the plane being streamed in (WaterStreamer hides planes beyond
    /// its radius) or on the engine reading water bodies: a plane covers a point when the point is inside its frame's
    /// box (the native water_plane mesh is 1 m square, so the frame's axis lengths are its sizes).
    /// </summary>
    public static class WorldWater
    {
        private const float Cell = 200f;
        private struct Plane { public Vec2 O, S, F; public float Ls, Lf, Z; }

        private static Scene _scene;
        private static List<Plane> _planes;
        private static Dictionary<long, List<int>> _grid;

        public static int PlaneCount(Scene scene) { Ensure(scene); return _planes.Count; }

        /// <summary>The highest water plane covering <paramref name="p"/>, or NaN if none does.</summary>
        public static float PlaneAt(Scene scene, Vec2 p)
        {
            Ensure(scene);
            if (!_grid.TryGetValue(Key((int)Math.Floor(p.x / Cell), (int)Math.Floor(p.y / Cell)), out List<int> list)) return float.NaN;
            float best = float.NaN;
            foreach (int k in list)
            {
                Plane q = _planes[k];
                Vec2 d = p - q.O;
                if (Math.Abs(Vec2.DotProduct(d, q.S)) > 0.5f * q.Ls || Math.Abs(Vec2.DotProduct(d, q.F)) > 0.5f * q.Lf) continue;
                if (float.IsNaN(best) || q.Z > best) best = q.Z;
            }
            return best;
        }

        /// <summary>Water height at <paramref name="p"/>: a water plane there above the sea, else the sea level (the sea
        /// fills everything under it, so a plane lower than the sea -- a harbour built under it -- is under water).
        /// While a water field is published (water_field_query; World.WaterField): the field's level, as the engine's own
        /// queries see it -- DRY -10000, local water its level, the sea Scene.GetWaterLevel().</summary>
        public static float LevelAt(Scene scene, Vec2 p)
        {
            if (World.WaterField.Active) return World.WaterField.WorldLevelAt(scene, p);
            float z = BattleSettings.NavalLocalWater ? PlaneAt(scene, p) : float.NaN, sea = SeaLevelAt(scene, p);
            return float.IsNaN(z) || z < sea ? sea : z;
        }

        /// <summary>The global sea's level at <paramref name="p"/>: Scene.GetWaterLevel, or <see cref="World.DryLand.DryLevel"/>
        /// (-10000) where the dry-land table marks campaign land under the sea (dry_land_query; DRY_LAND_ENGINE_ROUTE.md). Use
        /// it instead of Scene.GetWaterLevel() wherever a "level - terrain" sea test would put ships, swimmers or wet ground
        /// in a dry hollow. With no table (the default) it is exactly Scene.GetWaterLevel(). While a water field is published
        /// (water_field_query): the field's level, as <see cref="LevelAt"/> (DRY -10000, local water its level, else the sea).</summary>
        public static float SeaLevelAt(Scene scene, Vec2 p) => World.WaterField.Active ? World.WaterField.WorldLevelAt(scene, p)
            : World.DryLand.DryAt(p.x, p.y) ? World.DryLand.DryLevel : scene.GetWaterLevel();

        /// <summary>The water surface to put a hull on: a water plane there (a river reach, a settlement's harbour), else
        /// the water renderer's surface (the sea, waves and all).</summary>
        public static float SurfaceAt(Scene scene, Vec2 p)
        {
            float z = BattleSettings.NavalLocalWater ? PlaneAt(scene, p) : float.NaN;
            return float.IsNaN(z) || z < scene.GetWaterLevel() ? scene.GetWaterLevelAtPosition(p, true, false) : z;
        }

        /// <summary>Water depth at <paramref name="p"/> (negative: dry ground that high above the water).</summary>
        public static float DepthAt(Scene scene, Vec2 p) => LevelAt(scene, p) - scene.GetTerrainHeight(p, true);

        /// <summary>The drawn water planes asked of the published field, as the game asks (their middles, in scene metres): how many over
        /// the sea are water in it. The field's own vectors cannot tell whether it lies where the drawn water does
        /// (2026-11-22: every rm89 window's did not). Once a field is armed, for the log.</summary>
        public static string FieldAgreement(Scene scene)
        {
            Ensure(scene);
            float sea = scene.GetWaterLevel();
            int n = 0, there = 0;
            foreach (Plane q in _planes)
            {
                if (q.Z <= sea + 0.3f) continue;
                n++;
                float v = World.WaterField.LevelAt(q.O.x, q.O.y, out int cls);
                if (!float.IsNaN(v) && cls != World.WaterField.Dry) there++;
            }
            return $"{there} of {n} drawn water planes are water in the field{(there * 10 < n * 9 ? ": the field and the drawn water do not lie together" : "")}";
        }

        private static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        private static void Add(Plane q)
        {
            int k = _planes.Count;
            _planes.Add(q);
            float r = 0.5f * (float)Math.Sqrt(q.Ls * q.Ls + q.Lf * q.Lf);
            for (int i = (int)Math.Floor((q.O.x - r) / Cell); i <= (int)Math.Floor((q.O.x + r) / Cell); i++)
                for (int j = (int)Math.Floor((q.O.y - r) / Cell); j <= (int)Math.Floor((q.O.y + r) / Cell); j++)
                {
                    long key = Key(i, j);
                    if (!_grid.TryGetValue(key, out List<int> l)) _grid[key] = l = new List<int>();
                    l.Add(k);
                }
        }

        private static void Ensure(Scene scene)
        {
            if (_planes != null && _scene == scene) return;
            _scene = scene;
            _planes = new List<Plane>();
            _grid = new Dictionary<long, List<int>>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (string name in new[] { "cwe_water", "cwe_rivers" })
            {
                GameEntity root = scene?.FindEntityWithName(name);
                if (root == null) continue;
                foreach (GameEntity c in root.GetChildren())
                {
                    MatrixFrame f = c.GetGlobalFrame();
                    Vec2 s = f.rotation.s.AsVec2, fw = f.rotation.f.AsVec2;
                    float ls = s.Length, lf = fw.Length;
                    if (ls < 0.01f || lf < 0.01f) continue;
                    Add(new Plane { O = f.origin.AsVec2, S = s * (1f / ls), F = fw * (1f / lf), Ls = ls, Lf = lf, Z = f.origin.z });
                }
            }
            int baked = _planes.Count;
            // Streamed water (WaterStreamer's streamed mode): the planes are not in the scene but listed in
            // water_planes_<scene>.tsv (x, y, z, size x, size y; axis-aligned), created only near the player.
            string file = System.IO.Path.Combine(WorldData.Root, $"water_planes_{Mission.Current?.SceneName}.tsv");
            if (System.IO.File.Exists(file))
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                foreach (string line in System.IO.File.ReadLines(file))
                {
                    string[] t = line.Split('\t');
                    if (t.Length < 5 || !float.TryParse(t[0], System.Globalization.NumberStyles.Float, inv, out float x)) continue;
                    float y = float.Parse(t[1], inv), z = float.Parse(t[2], inv), sx = float.Parse(t[3], inv), sy = float.Parse(t[4], inv);
                    if (sx < 0.01f || sy < 0.01f) continue;
                    Add(new Plane { O = new Vec2(x, y), S = new Vec2(1f, 0f), F = new Vec2(0f, 1f), Ls = sx, Lf = sy, Z = z });
                }
            }
            Log.Info($"world water: {_planes.Count} water planes indexed ({baked} in the scene, {_planes.Count - baked} streamed from the list; {clock.ElapsedMilliseconds} ms)");
        }
    }
}
