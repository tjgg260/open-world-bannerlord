using System;
using System.Collections.Generic;
using System.IO;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The ground the player sees once near (FineGroundRules over terrain_fine_&lt;scene&gt;), for pieces placed out of sight
    /// (spot_fine_ground, R-140). Falls back to Scene.GetTerrainHeight where there are no fine heights. Blocks are read once per
    /// scene and kept (a block is 2 KB; a load's work spots read a few hundred); placing is at load or when a piece is added out of
    /// sight, never per frame.
    /// </summary>
    public static class FineGround
    {
        private static string _scene;
        private static FineGroundRules _rules;
        private static readonly Dictionary<string, FileStream> _files = new Dictionary<string, FileStream>();

        public static int BlocksRead => _rules?.BlocksRead ?? 0;

        /// <summary>The fine ground at p, or the terrain's own height where there is none (no files, a sea node).</summary>
        public static float Height(Scene scene, Vec2 p)
        {
            FineGroundRules r = Rules(scene);
            float h = r != null ? r.At(p.x, p.y) : float.NaN;
            return float.IsNaN(h) ? scene.GetTerrainHeight(p, true) : h;
        }

        /// <summary>BattleSettings.SpotFineGround ? Height : the terrain's own height (as before).</summary>
        public static float Spot(Scene scene, Vec2 p) => BattleSettings.SpotFineGround ? Height(scene, p) : scene.GetTerrainHeight(p, true);

        private static FineGroundRules Rules(Scene scene)
        {
            string name = Mission.Current?.SceneName ?? "";
            if (_scene == name) return _rules;
            _scene = name;
            _rules = null;
            foreach (FileStream f in _files.Values) f?.Dispose();
            _files.Clear();
            try
            {
                string dir = Path.Combine(WorldData.Root, "terrain_fine_" + name), meta = Path.Combine(dir, "meta.txt");
                if (!File.Exists(meta)) { Log.Info($"fine ground: no fine heights ({meta}): the terrain's own"); return null; }
                (int v, float hmin, float hmax) = FineGroundRules.Meta(File.ReadAllLines(meta));
                scene.GetTerrainData(out Vec2i nodes, out float nodeSize, out _, out _);
                _rules = new FineGroundRules(nodeSize, nodes.X, nodes.Y, v, hmin, hmax, (x, y, off, n) => Read(Path.Combine(dir, $"{x}_{y}.u16"), off, n));
                Log.Info($"fine ground: {nodes.X}x{nodes.Y} nodes of {nodeSize:F0} m, V {v}, heights {hmin:F1}..{hmax:F1}");
            }
            catch (Exception e) { Log.Info($"fine ground: {e.Message}: the terrain's own"); _rules = null; }
            return _rules;
        }

        private static byte[] Read(string file, long offset, int count)
        {
            if (!_files.TryGetValue(file, out FileStream f))
            {
                f = File.Exists(file) ? new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
                _files[file] = f;     // (kept for the scene; closed when the scene changes)
            }
            if (f == null || offset + count > f.Length) return null;
            f.Seek(offset, SeekOrigin.Begin);
            var b = new byte[count];
            int got = 0;
            while (got < count) { int n = f.Read(b, got, count - got); if (n <= 0) return null; got += n; }
            return b;
        }
    }
}
