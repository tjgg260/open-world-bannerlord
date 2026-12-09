using System;
using System.IO;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The going raster (R-89; tools/design/ARMY_MOVEMENT_TERRAIN.md 4.1): the world builder's ground class and height gradient
    /// on a square grid in scene metres, written as <c>going_&lt;scene&gt;.bin</c> by tools/world/going_raster.py on the same grid
    /// as R-92's sight map. No game types (the xUnit project compiles this file). Read-only once loaded, so the campaign's worker
    /// threads may read it.
    /// <para>Format (little-endian): "CWGO", int version (1), int width, int height, float cell (m), float originX, float originY
    /// (the grid's south-west corner, scene metres); then width x height u8 ground (row-major, row 0 at originY): bits 0-2 the
    /// class (<see cref="MarchGoing.Ground"/>), bit 6 lying snow in winter, bit 7 lying snow in autumn and spring; then
    /// width x height pairs of int8 grade: dh/dx and dh/dy x 100 (+x east, +y north), clamped to +-127.</para>
    /// </summary>
    public sealed class GoingRaster
    {
        public const int Version = 1, HeaderBytes = 28;
        public const byte ClassMask = 0x07, SnowWinter = 0x40, SnowShoulder = 0x80;

        public readonly int Width, Height;
        public readonly float Cell, OriginX, OriginY;
        private readonly byte[] _ground;
        private readonly sbyte[] _grade;
        private readonly float _inv;

        public GoingRaster(int width, int height, float cell, float originX, float originY, byte[] ground, sbyte[] grade)
        {
            if (width < 1 || height < 1) throw new ArgumentException("the going raster needs at least one cell");
            if (!(cell > 0f)) throw new ArgumentException("the going raster's cell must be positive");
            if (ground == null || ground.Length != width * height) throw new ArgumentException("the going raster's ground does not match its size");
            if (grade == null || grade.Length != width * height * 2) throw new ArgumentException("the going raster's grade does not match its size");
            Width = width;
            Height = height;
            Cell = cell;
            OriginX = originX;
            OriginY = originY;
            _ground = ground;
            _grade = grade;
            _inv = 1f / cell;
        }

        /// <summary>The index of the cell holding a point, -1 outside the map.</summary>
        private int IndexAt(float x, float y)
        {
            int i = (int)Math.Floor((x - OriginX) * _inv), j = (int)Math.Floor((y - OriginY) * _inv);
            return i < 0 || j < 0 || i >= Width || j >= Height ? -1 : j * Width + i;
        }

        /// <summary>The ground byte of the cell holding the point (0, open and no snow, outside the map).</summary>
        public byte ByteAt(float x, float y)
        {
            int k = IndexAt(x, y);
            return k < 0 ? (byte)0 : _ground[k];
        }

        /// <summary>The ground class at a point; a class the reader does not know reads as open.</summary>
        public MarchGoing.Ground GroundAt(float x, float y)
        {
            int c = ByteAt(x, y) & ClassMask;
            return c <= (int)MarchGoing.Ground.Settlement ? (MarchGoing.Ground)c : MarchGoing.Ground.Open;
        }

        /// <summary>Snow lies at a point in this season: winter above the snow line, autumn and spring above the higher one, never in summer.</summary>
        public bool LyingSnow(float x, float y, MarchGoing.Season season)
        {
            byte b = ByteAt(x, y);
            if (season == MarchGoing.Season.Winter) return (b & (SnowWinter | SnowShoulder)) != 0;
            if (season == MarchGoing.Season.Summer) return false;
            return (b & SnowShoulder) != 0;
        }

        /// <summary>The grade along a heading at a point: rise over run, positive uphill (0 outside the map, and for no heading).</summary>
        public float GradeAlong(float x, float y, float headingX, float headingY)
        {
            int k = IndexAt(x, y);
            if (k < 0) return 0f;
            float length = (float)Math.Sqrt(headingX * headingX + headingY * headingY);
            if (length < 1e-6f) return 0f;
            return (_grade[k * 2] * headingX + _grade[k * 2 + 1] * headingY) / (100f * length);
        }

        // ------------------------------------------------------------------ file

        public static GoingRaster Read(byte[] data)
        {
            if (data == null || data.Length < HeaderBytes) throw new InvalidDataException("the going raster is too short");
            using (var r = new BinaryReader(new MemoryStream(data, false)))
            {
                if (r.ReadByte() != (byte)'C' || r.ReadByte() != (byte)'W' || r.ReadByte() != (byte)'G' || r.ReadByte() != (byte)'O')
                    throw new InvalidDataException("not a going raster (magic)");
                int version = r.ReadInt32();
                if (version != Version) throw new InvalidDataException($"going raster version {version}, expected {Version}");
                int w = r.ReadInt32(), h = r.ReadInt32();
                float cell = r.ReadSingle(), ox = r.ReadSingle(), oy = r.ReadSingle();
                if (w < 1 || h < 1 || w > 16384 || h > 16384) throw new InvalidDataException($"going raster size {w} x {h}");
                long n = (long)w * h;
                if (data.Length != HeaderBytes + n * 3) throw new InvalidDataException($"going raster length {data.Length}, expected {HeaderBytes + n * 3}");
                var ground = new byte[n];
                Buffer.BlockCopy(data, HeaderBytes, ground, 0, (int)n);
                var grade = new sbyte[n * 2];
                Buffer.BlockCopy(data, HeaderBytes + (int)n, grade, 0, (int)(n * 2));
                return new GoingRaster(w, h, cell, ox, oy, ground, grade);
            }
        }

        public byte[] Write()
        {
            int n = Width * Height;
            var data = new byte[HeaderBytes + n * 3];
            using (var w = new BinaryWriter(new MemoryStream(data, true)))
            {
                w.Write((byte)'C'); w.Write((byte)'W'); w.Write((byte)'G'); w.Write((byte)'O');
                w.Write(Version);
                w.Write(Width);
                w.Write(Height);
                w.Write(Cell);
                w.Write(OriginX);
                w.Write(OriginY);
            }
            Buffer.BlockCopy(_ground, 0, data, HeaderBytes, n);
            Buffer.BlockCopy(_grade, 0, data, HeaderBytes + n, n * 2);
            return data;
        }
    }
}
