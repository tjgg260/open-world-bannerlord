using System;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The CWWF v2 water field's lookup and file check (<see cref="WaterField"/>), with no game types: the engine cave WL mirrors
    /// <see cref="Lookup(byte*, float, float, out int, out int, out int)"/> bit for bit, and the offline tests (tools/tests) run both against water_field.py's reference reader.
    /// </summary>
    internal static class WaterFieldReader
    {
        public const int Sea = 0, G = 1, L = 2, Visual = 3, Dry = 4;
        public const float DryLevel = -10000f;
        /// <summary>Palette flags (CWWF v2 entry byte 4), as <see cref="WaterField"/>'s.</summary>
        public const int FlagSwim = 1, FlagWade = 2, FlagShips = 4, FlagRibbon = 8;
        private const int Tile = 32, Lattice33 = 33, HeaderSize = 64, DirEntry = 16;

        // <owf-reader> tools/world/water_field.py Reader.at, exactly: doubles in its order, rounded to f32 once (WL does the
        // same, bit for bit). Kept to C# 5 so the offline check can compile it standalone (csc v4).
        internal static unsafe float Lookup(byte* d, float x, float y, out int cls, out int s, out int flags)
        {
            cls = Sea;
            s = 0;
            flags = 0;
            double lat = *(float*)(d + 12);
            double fx = ((double)x - *(float*)(d + 28)) / lat;
            double fy = ((double)y - *(float*)(d + 32)) / lat;
            if (!(fx >= 0.0) || !(fy >= 0.0)) return float.NaN;              // west / south of the field (or NaN): SEA
            uint tx = *(uint*)(d + 20), ty = *(uint*)(d + 24);
            if (fx >= 32.0 * tx || fy >= 32.0 * ty) return float.NaN;         // east / north of it: SEA
            long cj = (long)fx, ci = (long)fy;
            byte* e = d + 64 + 16 * ((ci >> 5) * tx + (cj >> 5));
            if (e[0] == 0)
            {
                if (e[1] != Dry) return float.NaN;                            // a uniform SEA tile
                cls = Dry;
                return DryLevel;
            }
            double ftx = fx - cj, fty = fy - ci;
            double b = *(float*)(e + 4);
            byte* t = d + *(uint*)(e + 8);
            int li = (int)(ci & 31), lj = (int)(cj & 31);
            byte* lev = t + 4 + 8 * t[0];
            int bi = lev[2 * 33 * 33 + li * 32 + lj];
            byte* pal = t + 4 + 8 * (bi & 0x7F);
            int c = pal[0];
            if (c == Sea) return float.NaN;
            if (c == Dry) { cls = Dry; return DryLevel; }
            cls = c;
            s = pal[1];
            flags = pal[4];
            ushort* q = (ushort*)lev + li * 33 + lj;
            int q0 = q[0], q1 = q[1], q2 = q[33], q3 = q[34];
            if (q0 == 65535 || q1 == 65535 || q2 == 65535 || q3 == 65535) return float.NaN;   // no level (a builder error)
            if ((bi & 0x80) != 0)                                             // the step bit: the nearest corner
            {
                int v = fty >= 0.5 ? (ftx >= 0.5 ? q3 : q2) : (ftx >= 0.5 ? q1 : q0);
                return (float)(v / 100.0 + b);
            }
            double h0 = q0 / 100.0 + b, h1 = q1 / 100.0 + b, h2 = q2 / 100.0 + b, h3 = q3 / 100.0 + b;
            return (float)((h0 * (1 - ftx) + h1 * ftx) * (1 - fty) + (h2 * (1 - ftx) + h3 * ftx) * fty);
        }
        // </owf-reader>
        /// <summary><see cref="Lookup(byte*, float, float, out int, out int, out int)"/> without the palette flags.</summary>
        internal static unsafe float Lookup(byte* d, float x, float y, out int cls, out int s)
        {
            int f;
            return Lookup(d, x, y, out cls, out s, out f);
        }

        /// <summary>A window build's field carries its origin in map metres (its scene_map's cx0, cy0) while the engine and our code
        /// ask in scene metres, so every lookup misses (2026-11-22, all rm89 windows). When the header's origin is the scene's
        /// own, it becomes 0, 0 in the loaded block; true when it did. A full map's origin is 0 already.</summary>
        internal static unsafe bool ToScene(byte* d, float cx0, float cy0)
        {
            float ox = *(float*)(d + 28), oy = *(float*)(d + 32);
            if ((ox == 0f && oy == 0f) || ox != cx0 || oy != cy0) return false;
            *(float*)(d + 28) = 0f;
            *(float*)(d + 32) = 0f;
            return true;
        }

        /// <summary>Why a field is not in the frame the engine asks in (scene metres: origin 0, 0), or null. The test vectors cannot
        /// tell: they are in the file's own frame.</summary>
        internal static unsafe string FrameError(byte* d)
        {
            float ox = *(float*)(d + 28), oy = *(float*)(d + 32);
            return ox == 0f && oy == 0f ? null : $"origin ({ox:F0}, {oy:F0}), not the scene's 0, 0: every lookup the game makes would miss, so the world runs without a field (a window file of before 2026-11-22: run water_field.py on it again)";
        }

        /// <summary>The vectors of a field <see cref="ToScene"/> moved, moved with it (CWWV v1 bytes, in place).</summary>
        internal static void VectorsToScene(byte[] raw, float cx0, float cy0)
        {
            int n = BitConverter.ToInt32(raw, 8);
            for (int i = 0; i < n; i++)
            {
                int o = 12 + 16 * i;
                if (o + 8 > raw.Length) return;
                BitConverter.GetBytes(BitConverter.ToSingle(raw, o) - cx0).CopyTo(raw, o);
                BitConverter.GetBytes(BitConverter.ToSingle(raw, o + 4) - cy0).CopyTo(raw, o + 4);
            }
        }

        /// <summary>Why a CWWF v2 file cannot be read safely by WL (it trusts every offset inside the tile grid), or null.</summary>
        internal static unsafe string Validate(byte* d, long length)
        {
            if (length < HeaderSize) return "shorter than its header";
            if (d[0] != (byte)'C' || d[1] != (byte)'W' || d[2] != (byte)'W' || d[3] != (byte)'F' || *(uint*)(d + 4) != 2) return "not a CWWF v2 field";
            float lat = *(float*)(d + 12), ox = *(float*)(d + 28), oy = *(float*)(d + 32);
            uint tile = *(uint*)(d + 16), tx = *(uint*)(d + 20), ty = *(uint*)(d + 24);
            if (!(lat > 0f) || float.IsInfinity(lat) || float.IsNaN(ox) || float.IsInfinity(ox) || float.IsNaN(oy) || float.IsInfinity(oy)) return "bad lattice or origin";
            if (tile != Tile) return $"{tile} cells a tile (WL reads 32)";
            if (tx == 0 || ty == 0 || (long)tx * ty > 1 << 20) return $"bad tile grid {tx} x {ty}";
            long dirEnd = HeaderSize + (long)DirEntry * tx * ty;
            if (dirEnd > length) return "the directory runs past the end";
            const long levelsBytes = 2L * Lattice33 * Lattice33, indexBytes = (long)Tile * Tile;
            for (long k = 0; k < (long)tx * ty; k++)
            {
                byte* e = d + HeaderSize + DirEntry * k;
                if (e[0] == 0) continue;
                if (float.IsNaN(*(float*)(e + 4)) || float.IsInfinity(*(float*)(e + 4))) return $"tile {k}: bad base level";
                long off = *(uint*)(e + 8);
                if (off < dirEnd || off + 4 > length) return $"tile {k}: data offset {off} outside the file";
                int npal = d[off];
                if (npal < 1 || npal > 64) return $"tile {k}: palette of {npal}";
                if (off + 4 + 8L * npal + levelsBytes + indexBytes > length) return $"tile {k}: data runs past the end";
                for (int p = 0; p < npal; p++)
                    if (d[off + 4 + 8 * p] > Dry) return $"tile {k}: palette class {d[off + 4 + 8 * p]}";
                byte* idx = d + off + 4 + 8 * npal + levelsBytes;
                for (int c = 0; c < Tile * Tile; c++)
                    if ((idx[c] & 0x7F) >= npal) return $"tile {k}: cell {c} indexes past the palette";
            }
            return null;
        }
    }
}
