using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The drawn (fine) ground's height at a point, from the world lane's terrain_fine_&lt;scene&gt;/&lt;x&gt;_&lt;y&gt;.u16 node files: V x V
    /// little-endian u16 per scene node, x-major (h[xi * V + yi] from the node's south-west corner), over meta.txt's hmin..hmax --
    /// the heights TerrainRing promotes into the terrain as the player nears (R-140, D137/D150, spot_fine_ground). Scene.
    /// GetTerrainHeight answers from whatever the node holds at the time, the coarse heights while it is far, so a piece placed
    /// out of sight stood on the coarse ground and floated or sank once the fine ground was drawn (village_B1_2's spoil heap 0.3-0.7 m
    /// up). Bilinear over the grid, as tools/world/inspector/grounds.Grid.at reads the same files. Pure (the reader is given): blocks
    /// of Block x Block vertices are read once and kept.
    /// </summary>
    public sealed class FineGroundRules
    {
        public const int Block = 32;

        private readonly float _nodeSize, _hmin, _span;
        private readonly int _v, _nodesX, _nodesY;
        private readonly Func<int, int, long, int, byte[]> _read;   // (node x, node y, byte offset, byte count) -> bytes, or null
        private readonly Dictionary<long, ushort[]> _blocks = new Dictionary<long, ushort[]>();

        public int BlocksRead { get; private set; }

        public FineGroundRules(float nodeSize, int nodesX, int nodesY, int v, float hmin, float hmax, Func<int, int, long, int, byte[]> read)
        {
            _nodeSize = nodeSize; _nodesX = nodesX; _nodesY = nodesY; _v = v; _hmin = hmin; _span = (hmax - hmin) / 65535f; _read = read;
        }

        /// <summary>The fine ground at scene (x, y), or NaN where the node has no fine data (the sea nodes, node 0_0 of a window) or
        /// the point is off the scene.</summary>
        public float At(float x, float y)
        {
            if (_nodeSize <= 0f || _v < 2 || float.IsNaN(x) || float.IsNaN(y)) return float.NaN;
            int nx = (int)Math.Floor(x / _nodeSize), ny = (int)Math.Floor(y / _nodeSize);
            if (nx < 0 || ny < 0 || nx >= _nodesX || ny >= _nodesY) return float.NaN;
            float q = _nodeSize / (_v - 1);
            float u = (x - nx * _nodeSize) / q, w = (y - ny * _nodeSize) / q;
            int xi = Math.Min((int)Math.Floor(u), _v - 2), yi = Math.Min((int)Math.Floor(w), _v - 2);
            float fx = u - xi, fy = w - yi;
            float h00 = H(nx, ny, xi, yi), h10 = H(nx, ny, xi + 1, yi), h01 = H(nx, ny, xi, yi + 1), h11 = H(nx, ny, xi + 1, yi + 1);
            return (h00 * (1 - fx) + h10 * fx) * (1 - fy) + (h01 * (1 - fx) + h11 * fx) * fy;
        }

        private float H(int nx, int ny, int xi, int yi)
        {
            int bx = xi / Block, by = yi / Block;
            long key = (((long)nx * 4096 + ny) * 4096 + bx) * 4096 + by;
            if (!_blocks.TryGetValue(key, out ushort[] b))
            {
                b = ReadBlock(nx, ny, bx, by);
                _blocks[key] = b;
            }
            if (b == null) return float.NaN;
            return _hmin + b[(xi - bx * Block) * Block + (yi - by * Block)] * _span;
        }

        private ushort[] ReadBlock(int nx, int ny, int bx, int by)
        {
            BlocksRead++;
            var b = new ushort[Block * Block];
            int y0 = by * Block, ny_ = Math.Min(Block, _v - y0);
            for (int i = 0; i < Block && bx * Block + i < _v; i++)
            {
                int xi = bx * Block + i;
                byte[] raw = _read(nx, ny, ((long)xi * _v + y0) * 2, ny_ * 2);
                if (raw == null || raw.Length < ny_ * 2) return null;
                for (int j = 0; j < ny_; j++) b[i * Block + j] = (ushort)(raw[2 * j] | (raw[2 * j + 1] << 8));
            }
            return b;
        }

        /// <summary>meta.txt's V, hmin and hmax (the format TerrainRing.Init reads); v 0 when absent.</summary>
        public static (int V, float HMin, float HMax) Meta(IEnumerable<string> lines)
        {
            int v = 0; float hmin = 0f, hmax = 0f;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string line in lines)
            {
                string[] kv = line.Split(new[] { ' ', '=', '\t', ':' }, StringSplitOptions.RemoveEmptyEntries);
                if (kv.Length < 2) continue;
                if (kv[0] == "hmin") hmin = float.Parse(kv[1], inv);
                else if (kv[0] == "hmax") hmax = float.Parse(kv[1], inv);
                else if (kv[0] == "V") v = int.Parse(kv[1], inv);
            }
            return (v, hmin, hmax);
        }
    }
}
