using System;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The 3D noise our sky shader's clouds are shaped from (tools/sky/shaders/cwe_sky.rs v5; OWN_SKY.md): a 64^3 volume that
    /// tiles in all three axes, packed as 8 x 8 slices of 66 x 66 texels (the slice's 64 x 64 plus a wrapped 1-texel border, so
    /// the shader's bilinear fetches never bleed into the next slice) into a 528 x 528 RGBA8 texture, made once a session.
    ///   R: the base shape, Perlin-Worley (a value-noise fbm sharpened by inverted Worley fbm: billowy cumulus lumps);
    ///   G: detail, inverted Worley fbm at higher frequencies (eats the edges into cauliflower);
    ///   B: plain value-noise fbm (spare); A: 255.
    /// It replaces the per-sample hashed 3D noise of v4, which cost ~24 hashes a sample (run 20261107_122329: +5-8 ms a frame
    /// with the sky in view) and, being only an erosion of an extruded 2D shape, drew the clouds as streaky columns.
    /// </summary>
    internal static class CloudNoise
    {
        public const int N = 64, Tiles = 8, Cell = N + 2, Size = Tiles * Cell;   // 528

        public static byte[] Atlas(out long ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var vol = new byte[N * N * N * 4];
            for (int z = 0; z < N; z++)
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float fx = x / (float)N, fy = y / (float)N, fz = z / (float)N;
                        float perlin = ValueFbm(fx, fy, fz, 4, 4);
                        float w1 = 1f - Worley(fx, fy, fz, 4, 11), w2 = 1f - Worley(fx, fy, fz, 8, 23), w3 = 1f - Worley(fx, fy, fz, 16, 37);
                        float wfbm = w1 * 0.625f + w2 * 0.25f + w3 * 0.125f;
                        // Perlin-Worley: the value noise remapped by the Worley fbm (Schneider's construction).
                        float pw = Remap(perlin, wfbm - 1f, 1f, 0f, 1f);
                        float d1 = 1f - Worley(fx, fy, fz, 8, 51), d2 = 1f - Worley(fx, fy, fz, 16, 67), d3 = 1f - Worley(fx, fy, fz, 32, 79);
                        float detail = d1 * 0.625f + d2 * 0.25f + d3 * 0.125f;
                        int o = ((z * N + y) * N + x) * 4;
                        vol[o] = ToByte(pw);
                        vol[o + 1] = ToByte(detail);
                        vol[o + 2] = ToByte(perlin);
                        vol[o + 3] = 255;
                    }
            var atlas = new byte[Size * Size * 4];
            for (int z = 0; z < N; z++)
            {
                int tx = (z % Tiles) * Cell, ty = (z / Tiles) * Cell;
                for (int j = 0; j < Cell; j++)
                    for (int i = 0; i < Cell; i++)
                    {
                        int x = (i - 1 + N) % N, y = (j - 1 + N) % N;
                        int src = ((z * N + y) * N + x) * 4, dst = ((ty + j) * Size + tx + i) * 4;
                        atlas[dst] = vol[src]; atlas[dst + 1] = vol[src + 1]; atlas[dst + 2] = vol[src + 2]; atlas[dst + 3] = vol[src + 3];
                    }
            }
            ms = sw.ElapsedMilliseconds;
            return atlas;
        }

        // ---- sky_own_noise_file (light-4, R-121, 2026-11-27): the atlas made offline and shipped ----
        // Atlas() costs 650-763 ms on the main thread at every load (runs 20261126_190948 / _224359, 20261127_002756). The same
        // bytes ship as RuntimeAssets/sky/cwe_cloud_noise.dds: an uncompressed RGBA8 DDS (a 128-byte header, then the atlas as
        // is), written by CloudNoiseFileTests and byte-compared with Atlas() there.
        public const string FileName = "cwe_cloud_noise.dds";
        public const int DdsHeader = 128;

        public static byte[] Dds(byte[] atlas)
        {
            var f = new byte[DdsHeader + atlas.Length];
            Buffer.BlockCopy(Header(), 0, f, 0, DdsHeader);
            Buffer.BlockCopy(atlas, 0, f, DdsHeader, atlas.Length);
            return f;
        }

        public static byte[] Header()
        {
            var f = new byte[DdsHeader];
            void U(int at, uint v) { f[at] = (byte)v; f[at + 1] = (byte)(v >> 8); f[at + 2] = (byte)(v >> 16); f[at + 3] = (byte)(v >> 24); }
            U(0, 0x20534444);                 // "DDS "
            U(4, 124);                        // header size
            U(8, 0x1 | 0x2 | 0x4 | 0x8 | 0x1000);   // caps, height, width, pitch, pixel format
            U(12, Size); U(16, Size); U(20, Size * 4);
            U(76, 32);                        // pixel format size
            U(80, 0x1 | 0x40);                // alpha pixels, RGB
            U(88, 32);                        // bits
            U(92, 0x000000FF); U(96, 0x0000FF00); U(100, 0x00FF0000); U(104, 0xFF000000);
            U(108, 0x1000);                   // caps: texture
            return f;
        }

        /// <summary>The atlas from a shipped file: only our exact layout (528 x 528 RGBA8, the header Dds() writes) is taken.</summary>
        public static bool FromDds(byte[] f, out byte[] atlas)
        {
            atlas = null;
            if (f == null || f.Length != DdsHeader + Size * Size * 4) return false;
            byte[] want = Header();
            for (int i = 0; i < DdsHeader; i++) if (f[i] != want[i]) return false;
            atlas = new byte[Size * Size * 4];
            Buffer.BlockCopy(f, DdsHeader, atlas, 0, atlas.Length);
            return true;
        }

        private static byte ToByte(float v) => (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v * 255f)));

        private static float Remap(float v, float lo, float hi, float newLo, float newHi)
            => newLo + (v - lo) / Math.Max(1e-5f, hi - lo) * (newHi - newLo);

        private static uint Hash(int x, int y, int z, int seed)
        {
            uint h = (uint)(x * 73856093 ^ y * 19349663 ^ z * 83492791 ^ seed * 2654435761u);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return h;
        }

        private static float Rand(int x, int y, int z, int seed) => (Hash(x, y, z, seed) & 0xFFFFFF) / 16777215f;

        /// <summary>Distance (0..~1 of a cell) to the nearest feature point of a cells^3 grid that tiles the unit cube.</summary>
        private static float Worley(float fx, float fy, float fz, int cells, int seed)
        {
            float px = fx * cells, py = fy * cells, pz = fz * cells;
            int cx = (int)Math.Floor(px), cy = (int)Math.Floor(py), cz = (int)Math.Floor(pz);
            float best = 9f;
            for (int k = -1; k <= 1; k++)
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        int gx = cx + i, gy = cy + j, gz = cz + k;
                        int wx = ((gx % cells) + cells) % cells, wy = ((gy % cells) + cells) % cells, wz = ((gz % cells) + cells) % cells;
                        float ox = gx + Rand(wx, wy, wz, seed), oy = gy + Rand(wx, wy, wz, seed + 1), oz = gz + Rand(wx, wy, wz, seed + 2);
                        float dx = ox - px, dy = oy - py, dz = oz - pz;
                        float d = dx * dx + dy * dy + dz * dz;
                        if (d < best) best = d;
                    }
            return Math.Min(1f, (float)Math.Sqrt(best));
        }

        /// <summary>Tiling value noise fbm (octaves from `cells` lattice cells per unit, doubling).</summary>
        private static float ValueFbm(float fx, float fy, float fz, int cells, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += amp * Value(fx, fy, fz, cells << o, 101 + o * 7);
                norm += amp;
                amp *= 0.5f;
            }
            return sum / norm;
        }

        private static float Value(float fx, float fy, float fz, int cells, int seed)
        {
            float px = fx * cells, py = fy * cells, pz = fz * cells;
            int x0 = (int)Math.Floor(px), y0 = (int)Math.Floor(py), z0 = (int)Math.Floor(pz);
            float tx = px - x0, ty = py - y0, tz = pz - z0;
            tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty); tz = tz * tz * (3 - 2 * tz);
            float c(int i, int j, int k) => Rand(((x0 + i) % cells + cells) % cells, ((y0 + j) % cells + cells) % cells, ((z0 + k) % cells + cells) % cells, seed);
            float x00 = Lerp(c(0, 0, 0), c(1, 0, 0), tx), x10 = Lerp(c(0, 1, 0), c(1, 1, 0), tx);
            float x01 = Lerp(c(0, 0, 1), c(1, 0, 1), tx), x11 = Lerp(c(0, 1, 1), c(1, 1, 1), tx);
            return Lerp(Lerp(x00, x10, ty), Lerp(x01, x11, ty), tz);
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    }
}
