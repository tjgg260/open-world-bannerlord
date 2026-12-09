using System;
using System.IO;

namespace CalradiaWorldEngine.Gameplay.Sight
{
    /// <summary>
    /// The sight map (tools/design/LINE_OF_SIGHT.md 3.1): the world builder's terrain heights and cover on a square grid in scene
    /// metres, written as <c>sight_&lt;scene&gt;.bin</c> by tools/world/sight_raster.py. No game types (the xUnit project compiles
    /// this file). Read-only once loaded, so any thread may read it.
    /// <para>Format (little-endian): "CWSI", int version (1), int width, int height, float cell (m), float originX, float originY
    /// (the grid's south-west corner, scene metres), float heightScale (m per unit), float heightBase (m); then width x height u16
    /// heights (row-major, row 0 at originY); then width x height u8 cover: 0-200 tree density 0-1, 201-255 built ground of
    /// (value - 200) metres.</para>
    /// </summary>
    public sealed class SightRaster
    {
        public const int Version = 1;
        public const int HeaderBytes = 36;
        public const byte MaxTree = 200;

        public readonly int Width, Height;
        public readonly float Cell, OriginX, OriginY, HeightScale, HeightBase;
        private readonly ushort[] _heights;
        private readonly byte[] _cover;
        private readonly float _inv;

        public SightRaster(int width, int height, float cell, float originX, float originY, float heightScale, float heightBase, ushort[] heights, byte[] cover)
        {
            if (width < 2 || height < 2) throw new ArgumentException("the sight map needs at least 2 x 2 cells");
            if (!(cell > 0f) || !(heightScale > 0f)) throw new ArgumentException("the sight map's cell and height scale must be positive");
            if (heights == null || heights.Length != width * height) throw new ArgumentException("the sight map's heights do not match its size");
            if (cover == null || cover.Length != width * height) throw new ArgumentException("the sight map's cover does not match its size");
            Width = width;
            Height = height;
            Cell = cell;
            OriginX = originX;
            OriginY = originY;
            HeightScale = heightScale;
            HeightBase = heightBase;
            _heights = heights;
            _cover = cover;
            _inv = 1f / cell;
        }

        public float MaxX => OriginX + Width * Cell;
        public float MaxY => OriginY + Height * Cell;

        /// <summary>The terrain height (m) at a point, bilinear between cell centres; outside the map the nearest edge's height
        /// (open and flat).</summary>
        public float HeightAt(float x, float y)
        {
            float fx = (x - OriginX) * _inv - 0.5f, fy = (y - OriginY) * _inv - 0.5f;
            if (fx < 0f) fx = 0f; else if (fx > Width - 1) fx = Width - 1;
            if (fy < 0f) fy = 0f; else if (fy > Height - 1) fy = Height - 1;
            int i = (int)fx, j = (int)fy;
            if (i > Width - 2) i = Width - 2;
            if (j > Height - 2) j = Height - 2;
            float u = fx - i, v = fy - j;
            int k = j * Width + i;
            float h00 = _heights[k], h10 = _heights[k + 1], h01 = _heights[k + Width], h11 = _heights[k + Width + 1];
            float h = (h00 + (h10 - h00) * u) * (1f - v) + (h01 + (h11 - h01) * u) * v;
            return HeightBase + h * HeightScale;
        }

        /// <summary>The cover byte of the cell holding the point (0 outside the map).</summary>
        public byte CoverAt(float x, float y)
        {
            int i = (int)Math.Floor((x - OriginX) * _inv), j = (int)Math.Floor((y - OriginY) * _inv);
            if (i < 0 || j < 0 || i >= Width || j >= Height) return 0;
            return _cover[j * Width + i];
        }

        /// <summary>Tree density 0-1 of a cover byte.</summary>
        public static float TreeDensity(byte cover) => cover <= MaxTree ? cover / (float)MaxTree : 0f;

        /// <summary>Metres of wall or house standing on a cell, from its cover byte (0 if none).</summary>
        public static float BuiltHeight(byte cover) => cover > MaxTree ? cover - MaxTree : 0f;

        /// <summary>The cover byte for a tree density 0-1.</summary>
        public static byte TreeCover(float density) => (byte)Math.Round(Math.Max(0f, Math.Min(1f, density)) * MaxTree);

        /// <summary>The cover byte for built ground of this many metres (1-55).</summary>
        public static byte BuiltCover(float metres) => (byte)(MaxTree + Math.Max(1, Math.Min(255 - MaxTree, (int)Math.Round(metres))));

        // ------------------------------------------------------------------ file

        public static SightRaster Read(byte[] data)
        {
            if (data == null || data.Length < HeaderBytes) throw new InvalidDataException("the sight map is too short");
            using (var r = new BinaryReader(new MemoryStream(data, false)))
            {
                if (r.ReadByte() != (byte)'C' || r.ReadByte() != (byte)'W' || r.ReadByte() != (byte)'S' || r.ReadByte() != (byte)'I')
                    throw new InvalidDataException("not a sight map (magic)");
                int version = r.ReadInt32();
                if (version != Version) throw new InvalidDataException($"sight map version {version}, expected {Version}");
                int w = r.ReadInt32(), h = r.ReadInt32();
                float cell = r.ReadSingle(), ox = r.ReadSingle(), oy = r.ReadSingle(), hs = r.ReadSingle(), hb = r.ReadSingle();
                if (w < 2 || h < 2 || w > 16384 || h > 16384) throw new InvalidDataException($"sight map size {w} x {h}");
                long n = (long)w * h;
                if (data.Length != HeaderBytes + n * 3) throw new InvalidDataException($"sight map length {data.Length}, expected {HeaderBytes + n * 3}");
                var heights = new ushort[n];
                Buffer.BlockCopy(data, HeaderBytes, heights, 0, (int)(n * 2));
                if (!BitConverter.IsLittleEndian)
                    for (long k = 0; k < n; k++) heights[k] = (ushort)((heights[k] >> 8) | (heights[k] << 8));
                var cover = new byte[n];
                Buffer.BlockCopy(data, HeaderBytes + (int)(n * 2), cover, 0, (int)n);
                return new SightRaster(w, h, cell, ox, oy, hs, hb, heights, cover);
            }
        }

        public byte[] Write()
        {
            int n = Width * Height;
            var data = new byte[HeaderBytes + n * 3];
            using (var w = new BinaryWriter(new MemoryStream(data, true)))
            {
                w.Write((byte)'C'); w.Write((byte)'W'); w.Write((byte)'S'); w.Write((byte)'I');
                w.Write(Version);
                w.Write(Width);
                w.Write(Height);
                w.Write(Cell);
                w.Write(OriginX);
                w.Write(OriginY);
                w.Write(HeightScale);
                w.Write(HeightBase);
                foreach (ushort h in _heights) w.Write(h);
                w.Write(_cover);
            }
            return data;
        }
    }
}
