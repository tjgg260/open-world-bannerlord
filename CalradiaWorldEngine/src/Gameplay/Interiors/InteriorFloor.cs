using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// The floor of an interior whose scene stands on terrain (the *_dungeon_stealth dungeons: ~80% of their navmesh
    /// lies on it). Terrain can't be copied into another scene, so stream_interiors.py samples it under the navmesh into
    /// a height grid (&lt;scene&gt;.floor) and this builds it as mesh tiles with a collision body each -- CellStreamer's
    /// streamed-ground method -- textured with the terrain's own first layer.
    /// File: 'CWEF', i32 nx, ny, f32 x0, y0, step, f32 heights[ny][nx] (NaN = no floor), i32 len + "type=texture;...;tile=s".
    /// </summary>
    internal sealed class InteriorFloor
    {
        private const int Tile = 32;   // quads per tile side

        private readonly int _nx, _ny;
        private readonly float _x0, _y0, _step, _uvTile;
        private readonly float[] _h;
        private readonly string _diffuse, _normal;
        private int _nextTile;
        public readonly List<GameEntity> Tiles = new List<GameEntity>();

        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();

        private InteriorFloor(byte[] data)
        {
            if (data.Length < 24 || data[0] != 'C' || data[1] != 'W' || data[2] != 'E' || data[3] != 'F') throw new InvalidDataException("not a .floor file");
            _nx = BitConverter.ToInt32(data, 4);
            _ny = BitConverter.ToInt32(data, 8);
            _x0 = BitConverter.ToSingle(data, 12);
            _y0 = BitConverter.ToSingle(data, 16);
            _step = BitConverter.ToSingle(data, 20);
            _h = new float[_nx * _ny];
            Buffer.BlockCopy(data, 24, _h, 0, _h.Length * 4);
            int o = 24 + _h.Length * 4;
            int len = BitConverter.ToInt32(data, o);
            _uvTile = 5f;
            foreach (string kv in System.Text.Encoding.UTF8.GetString(data, o + 4, len).Split(';'))
            {
                int eq = kv.IndexOf('=');
                if (eq < 0) continue;
                string k = kv.Substring(0, eq), v = kv.Substring(eq + 1);
                if (k == "diffusemap") _diffuse = v;
                else if (k == "normalmap") _normal = v;
                else if (k == "tile") float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _uvTile);
            }
        }

        public static InteriorFloor Read(string path) => File.Exists(path) ? new InteriorFloor(File.ReadAllBytes(path)) : null;

        private int TilesX => (_nx - 1 + Tile - 1) / Tile;
        private int TilesY => (_ny - 1 + Tile - 1) / Tile;
        public bool Done => _nextTile >= TilesX * TilesY;

        /// <summary>Builds the next tile (skipping empty ones) at the pocket frame, hidden. Returns false when done.</summary>
        public bool Step(Scene scene, MatrixFrame pocket)
        {
            while (!Done)
            {
                int t = _nextTile++;
                GameEntity e = BuildTile(scene, pocket, t % TilesX, t / TilesX);
                if (e != null)
                {
                    Tiles.Add(e);
                    return true;
                }
            }
            return false;
        }

        private float H(int i, int j) => _h[j * _nx + i];

        private GameEntity BuildTile(Scene scene, MatrixFrame pocket, int tx, int ty)
        {
            int i0 = tx * Tile, j0 = ty * Tile, i1 = Math.Min(_nx - 1, i0 + Tile), j1 = Math.Min(_ny - 1, j0 + Tile);
            var index = new Dictionary<int, int>();
            var verts = new List<Vec3>();
            var tris = new List<int>();
            int V(int i, int j)
            {
                int key = j * _nx + i;
                if (!index.TryGetValue(key, out int k))
                {
                    index[key] = k = verts.Count;
                    verts.Add(new Vec3(_x0 + i * _step, _y0 + j * _step, H(i, j)));
                }
                return k;
            }
            for (int j = j0; j < j1; j++)
            {
                for (int i = i0; i < i1; i++)
                {
                    if (float.IsNaN(H(i, j)) || float.IsNaN(H(i + 1, j)) || float.IsNaN(H(i, j + 1)) || float.IsNaN(H(i + 1, j + 1))) continue;
                    int a = V(i, j), b = V(i + 1, j), c = V(i, j + 1), d = V(i + 1, j + 1);
                    tris.Add(a); tris.Add(b); tris.Add(d);
                    tris.Add(a); tris.Add(d); tris.Add(c);
                }
            }
            if (tris.Count == 0) return null;
            Mesh mesh = Mesh.CreateMesh(true);
            UIntPtr lockHandle = mesh.LockEditDataWrite();
            var corners = new int[verts.Count];
            foreach (KeyValuePair<int, int> kv in index)
            {
                int i = kv.Key % _nx, j = kv.Key / _nx;
                float Hs(int x, int y) { x = Math.Max(0, Math.Min(_nx - 1, x)); y = Math.Max(0, Math.Min(_ny - 1, y)); float v = H(x, y); return float.IsNaN(v) ? H(i, j) : v; }
                Vec3 normal = new Vec3(Hs(i - 1, j) - Hs(i + 1, j), Hs(i, j - 1) - Hs(i, j + 1), 2f * _step).NormalizedCopy();
                Vec3 p = verts[kv.Value];
                corners[kv.Value] = mesh.AddFaceCorner(p, normal, new Vec2(p.x / _uvTile, p.y / _uvTile), 0xFFFFFFFFu, lockHandle);
            }
            for (int t = 0; t < tris.Count; t += 3) mesh.AddFace(corners[tris[t]], corners[tris[t + 1]], corners[tris[t + 2]], lockHandle);
            Material m = FloorMaterial();
            if (m != null) mesh.SetMaterial(m);
            mesh.ComputeTangents();
            mesh.RecomputeBoundingBox();
            mesh.UnlockEditDataWrite(lockHandle);
            GameEntity e = GameEntity.CreateEmpty(scene, false);
            e.SetGlobalFrame(pocket);
            e.AddMesh(mesh);
            Vec3[] pts = verts.ToArray();
            int[] idx = tris.ToArray();
            GCHandle vh = GCHandle.Alloc(pts, GCHandleType.Pinned), ih = GCHandle.Alloc(idx, GCHandleType.Pinned);
            try
            {
                e.ReplacePhysicsBodyWithQuadPhysicsBody((UIntPtr)(ulong)vh.AddrOfPinnedObject().ToInt64(), pts.Length, PhysicsMaterial.GetFromIndex(0),
                    BodyFlags.None, (UIntPtr)(ulong)ih.AddrOfPinnedObject().ToInt64(), idx.Length);
                if (e.HasPhysicsBody()) e.CreateVariableRatePhysics(true);
            }
            catch (Exception ex)
            {
                Log.Info($"interiors: floor collision failed: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                vh.Free();
                ih.Free();
            }
            e.SetVisibilityExcludeParents(false);
            return e;
        }

        private Material FloorMaterial()
        {
            string key = _diffuse + "|" + _normal;
            if (Materials.TryGetValue(key, out Material cached)) return cached;
            Material m = null;
            Texture d = _diffuse != null ? Texture.CheckAndGetFromResource(_diffuse) : null;
            if (d != null)
            {
                m = Material.GetDefaultMaterial().CreateCopy();
                m.SetTexture(Material.MBTextureType.DiffuseMap, d);
                Texture n = _normal != null ? Texture.CheckAndGetFromResource(_normal) : null;
                if (n != null) m.SetTexture(Material.MBTextureType.BumpMap, n);
            }
            Log.Info($"interiors: floor material {(m != null ? "default + " + _diffuse : "none (texture " + _diffuse + " not found)")}");
            Materials[key] = m;
            return m;
        }
    }
}
