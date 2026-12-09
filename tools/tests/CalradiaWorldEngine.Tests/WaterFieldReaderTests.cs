using System;
using System.IO;
using System.Runtime.InteropServices;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The water field reader (WaterFieldReader: CWWF v2 lookups; the engine cave WL is its twin) against the builder's reference
    /// reader (tools/world/water_field.py Reader.at), on a small fixture made by the builder's own encoder
    /// (Fixtures/make_water_fixture.py): every class, both blends (bilinear and the step bit), a missing level, outside points.
    /// </summary>
    public class WaterFieldReaderTests
    {
        private static string Fixture(string name) => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", name);

        private static unsafe string ValidateBytes(byte[] d)
        {
            fixed (byte* p = d) return WaterFieldReader.Validate(p, d.Length);
        }

        [Fact]
        public void Fixture_passes_the_file_check()
        {
            Assert.Null(ValidateBytes(File.ReadAllBytes(Fixture("water_field_fixture.bin"))));
        }

        /// <summary>A window's field (origin 11396, 16280 in map metres) moved to scene metres answers each moved vector as before; the
        /// unmoved one answers none of them at scene metres (what every rm89 window did); another origin is left alone.</summary>
        [Fact]
        public unsafe void A_window_field_moved_to_scene_metres_answers_as_before()
        {
            byte[] field = File.ReadAllBytes(Fixture("water_field_fixture.bin")), raw = File.ReadAllBytes(Fixture("water_field_fixture_vectors.bin"));
            const float Cx = 11396f, Cy = 16280f;
            float ox = BitConverter.ToSingle(field, 28), oy = BitConverter.ToSingle(field, 32);
            byte[] map = (byte[])field.Clone();
            BitConverter.GetBytes(Cx).CopyTo(map, 28);
            BitConverter.GetBytes(Cy).CopyTo(map, 32);
            int n = BitConverter.ToInt32(raw, 8), hits = 0;
            byte[] mapRaw = (byte[])raw.Clone();
            WaterFieldReader.VectorsToScene(mapRaw, ox - Cx, oy - Cy);     // the window's own vectors, in map metres
            byte[] sceneRaw = (byte[])mapRaw.Clone();
            WaterFieldReader.VectorsToScene(sceneRaw, Cx, Cy);
            fixed (byte* p = map)
            {
                Assert.NotNull(WaterFieldReader.FrameError(p));             // a spot inside the window misses, and the game says so
                Assert.False(WaterFieldReader.ToScene(p, 0f, 0f));
                Assert.False(WaterFieldReader.ToScene(p, 1f, 2f));
                var want = new float[n];
                var cls = new int[n];
                for (int i = 0; i < n; i++)
                {
                    int o = 12 + 16 * i, s;
                    want[i] = WaterFieldReader.Lookup(p, BitConverter.ToSingle(mapRaw, o), BitConverter.ToSingle(mapRaw, o + 4), out cls[i], out s);
                    float miss = WaterFieldReader.Lookup(p, BitConverter.ToSingle(sceneRaw, o), BitConverter.ToSingle(sceneRaw, o + 4), out int mc, out s);
                    Assert.True(mc == WaterFieldReader.Sea && float.IsNaN(miss));
                    if (cls[i] != WaterFieldReader.Sea) hits++;
                }
                Assert.True(hits > 0);
                Assert.True(WaterFieldReader.ToScene(p, Cx, Cy));
                Assert.Null(WaterFieldReader.FrameError(p));
                Assert.False(WaterFieldReader.ToScene(p, Cx, Cy));          // once
                for (int i = 0; i < n; i++)
                {
                    int o = 12 + 16 * i, s;
                    float got = WaterFieldReader.Lookup(p, BitConverter.ToSingle(sceneRaw, o), BitConverter.ToSingle(sceneRaw, o + 4), out int c, out s);
                    Assert.True(c == cls[i] && (got.Equals(want[i]) || (float.IsNaN(got) && float.IsNaN(want[i]))), $"vector {i}: {c} {got:R}, in map metres {cls[i]} {want[i]:R}");
                }
            }
        }

        /// <summary>Every vector: the same class, and the same level to the bit (both compute in doubles in the same order and
        /// round to f32 once), NaN where the reference has none.</summary>
        [Fact]
        public unsafe void Every_vector_matches_the_reference_reader_bit_for_bit()
        {
            byte[] field = File.ReadAllBytes(Fixture("water_field_fixture.bin"));
            byte[] raw = File.ReadAllBytes(Fixture("water_field_fixture_vectors.bin"));
            Assert.Equal((byte)'C', raw[0]);
            Assert.Equal(1, BitConverter.ToInt32(raw, 4));
            int n = BitConverter.ToInt32(raw, 8);
            Assert.Equal(12 + 16L * n, raw.Length);
            int[] perClass = new int[5];
            int stepCells = 0;
            IntPtr block = Marshal.AllocHGlobal(field.Length);   // native memory, as in the game (no pinned managed array)
            try
            {
                Marshal.Copy(field, 0, block, field.Length);
                byte* d = (byte*)block;
                for (int i = 0; i < n; i++)
                {
                    int o = 12 + 16 * i;
                    float x = BitConverter.ToSingle(raw, o), y = BitConverter.ToSingle(raw, o + 4), want = BitConverter.ToSingle(raw, o + 8);
                    int wantCls = raw[o + 12];
                    float got = WaterFieldReader.Lookup(d, x, y, out int cls, out int s);
                    string at = $"vector {i} ({x:R}, {y:R})";
                    Assert.True(wantCls == cls, $"{at}: class {cls}, the reference {wantCls}");
                    if (float.IsNaN(want)) Assert.True(float.IsNaN(got), $"{at}: level {got:R}, the reference none");
                    else Assert.True(BitConverter.ToInt32(BitConverter.GetBytes(got), 0) == BitConverter.ToInt32(BitConverter.GetBytes(want), 0),
                        $"{at}: level {got:R}, the reference {want:R}");
                    if (cls == WaterFieldReader.G) Assert.Equal(255, s);   // G carries its wave scale
                    perClass[cls]++;
                    if (cls == WaterFieldReader.L && IsStepCell(x, y)) stepCells++;
                }
            }
            finally { Marshal.FreeHGlobal(block); }
            // the fixture really covers every class it claims to, and the step bit
            Assert.True(perClass[WaterFieldReader.Sea] > 100 && perClass[WaterFieldReader.G] > 100 && perClass[WaterFieldReader.L] > 100 && perClass[WaterFieldReader.Dry] > 100,
                $"classes SEA {perClass[0]}, G {perClass[1]}, L {perClass[2]}, DRY {perClass[4]}");
            Assert.True(stepCells > 20, $"{stepCells} vectors in step-bit cells");
        }

        // make_water_fixture.py: origin (-100.5, 37.25), 8 m cells; tile 3 cells li 12-19, lj 18-25 carry the step bit
        private static bool IsStepCell(float x, float y)
        {
            int cj = (int)Math.Floor((x + 100.5) / 8.0) - 32, ci = (int)Math.Floor((y - 37.25) / 8.0) - 32;
            return ci >= 12 && ci < 20 && cj >= 18 && cj < 26;
        }

        [Fact]
        public unsafe void NaN_and_outside_points_are_sea()
        {
            byte[] field = File.ReadAllBytes(Fixture("water_field_fixture.bin"));
            fixed (byte* d = field)
            {
                foreach (var (x, y) in new[] { (float.NaN, 50f), (0f, float.NaN), (-1e9f, 50f), (1e9f, 50f), (0f, 1e9f), (-101f, 40f) })
                {
                    float v = WaterFieldReader.Lookup(d, x, y, out int cls, out int _);
                    Assert.True(float.IsNaN(v), $"({x}, {y}): {v}");
                    Assert.Equal(WaterFieldReader.Sea, cls);
                }
            }
        }

        /// <summary>The file check stops each kind of damage the engine cave would read past (WL trusts every offset).</summary>
        [Theory]
        [InlineData("magic")]
        [InlineData("version")]
        [InlineData("tile size")]
        [InlineData("lattice NaN")]
        [InlineData("grid zero")]
        [InlineData("truncated header")]
        [InlineData("truncated directory")]
        [InlineData("offset past end")]
        [InlineData("offset into directory")]
        [InlineData("palette 0")]
        [InlineData("palette 65")]
        [InlineData("palette class 5")]
        [InlineData("index past palette")]
        [InlineData("base level NaN")]
        [InlineData("truncated tile data")]
        public void Damaged_files_are_refused(string damage)
        {
            byte[] d = File.ReadAllBytes(Fixture("water_field_fixture.bin"));
            uint off = BitConverter.ToUInt32(d, 64 + 16 * 2 + 8);   // tile 2's data (a full tile)
            int npal = d[off];
            void PutU32(long at, uint v) => Array.Copy(BitConverter.GetBytes(v), 0, d, at, 4);
            void PutF32(long at, float v) => Array.Copy(BitConverter.GetBytes(v), 0, d, at, 4);
            switch (damage)
            {
                case "magic": d[3] = (byte)'X'; break;
                case "version": PutU32(4, 3); break;
                case "tile size": PutU32(16, 16); break;
                case "lattice NaN": PutF32(12, float.NaN); break;
                case "grid zero": PutU32(20, 0); break;
                case "truncated header": Array.Resize(ref d, 40); break;
                case "truncated directory": Array.Resize(ref d, 64 + 16 * 3); break;
                case "offset past end": PutU32(64 + 16 * 2 + 8, (uint)d.Length); break;
                case "offset into directory": PutU32(64 + 16 * 2 + 8, 64); break;
                case "palette 0": d[off] = 0; break;
                case "palette 65": d[off] = 65; break;
                case "palette class 5": d[off + 4] = 5; break;
                case "index past palette": d[off + 4 + 8 * npal + 2 * 33 * 33 + 17] = (byte)npal; break;
                case "base level NaN": PutF32(64 + 16 * 2 + 4, float.NaN); break;
                case "truncated tile data": Array.Resize(ref d, d.Length - 16); break;   // (past the last tile's 16-byte padding)
                default: throw new ArgumentException(damage);
            }
            Assert.NotNull(ValidateBytes(d));
        }
    }
}
