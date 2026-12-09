using System;
using System.IO;
using System.Runtime.InteropServices;
using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// The One Water Field's palette flags (CWWF v2 entry byte 4: swim 1, wade 2, ships 4, ribbon 8 = R-50's sloped rivers) as the
    /// reader returns them, and the V1 / V2 mask texel (WaterMaskCode, WaterDryDraw's encoder) against the shader's decode: the
    /// level code's round trip, DRY / sea / perched / ribbon texels, the wave byte. Fixture: Fixtures/make_water_fixture.py.
    /// </summary>
    public class WaterMaskTests
    {
        private static string Fixture(string name) => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", name);

        /// <summary>The fixture with flag 8 (ribbon) added to tile 3's L palette entry (tile 3 = G water with an L block).</summary>
        private static byte[] WithRibbonOnTile3L(byte[] field)
        {
            byte[] d = (byte[])field.Clone();
            int e = 64 + 16 * 3;
            Assert.Equal(1, d[e]);                                   // a full tile
            int off = BitConverter.ToInt32(d, e + 8);
            int npal = d[off], marked = 0;
            for (int k = 0; k < npal; k++)
            {
                int p = off + 4 + 8 * k;
                if (d[p] == WaterFieldReader.L) { d[p + 4] |= WaterFieldReader.FlagRibbon; marked++; }
            }
            Assert.Equal(1, marked);
            return d;
        }

        private static unsafe void ForEachVector(byte[] field, Action<float, float, float, int, int, int> check)
        {
            byte[] raw = File.ReadAllBytes(Fixture("water_field_fixture_vectors.bin"));
            int n = BitConverter.ToInt32(raw, 8);
            IntPtr block = Marshal.AllocHGlobal(field.Length);
            try
            {
                Marshal.Copy(field, 0, block, field.Length);
                for (int i = 0; i < n; i++)
                {
                    int o = 12 + 16 * i;
                    float x = BitConverter.ToSingle(raw, o), y = BitConverter.ToSingle(raw, o + 4);
                    float v = WaterFieldReader.Lookup((byte*)block, x, y, out int cls, out int s, out int flags);
                    check(x, y, v, cls, s, flags);
                }
            }
            finally { Marshal.FreeHGlobal(block); }
        }

        /// <summary>The builder's v1 palette: water (G, L, VISUAL) swims, wades and carries ships (7); SEA and DRY carry none.</summary>
        [Fact]
        public void Water_cells_carry_swim_wade_ships_and_sea_or_dry_none()
        {
            int water = 0;
            ForEachVector(File.ReadAllBytes(Fixture("water_field_fixture.bin")), (x, y, v, cls, s, flags) =>
            {
                if (cls == WaterFieldReader.Sea || cls == WaterFieldReader.Dry) Assert.True(flags == 0, $"({x}, {y}) class {cls}: flags {flags}");
                else { Assert.True(flags == 7, $"({x}, {y}) class {cls}: flags {flags}"); water++; }
            });
            Assert.True(water > 200, $"{water} water vectors");
        }

        /// <summary>Flag 8 on one palette entry reaches exactly that entry's cells; class, wave scale and level are untouched.</summary>
        [Fact]
        public unsafe void A_ribbon_flag_changes_only_its_own_cells_flags()
        {
            byte[] plain = File.ReadAllBytes(Fixture("water_field_fixture.bin"));
            byte[] ribbon = WithRibbonOnTile3L(plain);
            int ribbonCells = 0, others = 0;
            IntPtr rb = Marshal.AllocHGlobal(ribbon.Length);
            try
            {
                Marshal.Copy(ribbon, 0, rb, ribbon.Length);
                ForEachVector(plain, (x, y, v, cls, s, flags) =>
                {
                    float vb = WaterFieldReader.Lookup((byte*)rb, x, y, out int cb, out int sb, out int fb);
                    Assert.Equal(cls, cb);
                    Assert.Equal(s, sb);
                    Assert.Equal(BitConverter.ToInt32(BitConverter.GetBytes(v), 0), BitConverter.ToInt32(BitConverter.GetBytes(vb), 0));
                    bool inTile3 = Math.Floor((x + 100.5) / 8.0) >= 32 && Math.Floor((y - 37.25) / 8.0) >= 32;
                    if (inTile3 && cls == WaterFieldReader.L) { Assert.Equal(flags | WaterFieldReader.FlagRibbon, fb); ribbonCells++; }
                    else { Assert.Equal(flags, fb); others++; }
                });
            }
            finally { Marshal.FreeHGlobal(rb); }
            Assert.True(ribbonCells > 50 && others > 500, $"ribbon cells {ribbonCells}, others {others}");
        }

        /// <summary>The level code: 1/32 m steps from -512 m, read back by the shader's cwe_z within half a step; 0 is never
        /// written (0 = no water), and the ends clamp.</summary>
        [Fact]
        public void Level_code_round_trips_within_a_64th_of_a_metre_and_clamps()
        {
            for (double z = -511.0; z <= 1535.0; z += 0.37)
            {
                int c = WaterMaskCode.LevelCode((float)z);
                Assert.InRange(c, 1, 65535);
                Assert.True(Math.Abs(WaterMaskCode.LevelOf(c) - z) <= 1.0 / 64 + 1e-4, $"z {z}: code {c} -> {WaterMaskCode.LevelOf(c)}");
            }
            Assert.Equal(1, WaterMaskCode.LevelCode(-600f));
            Assert.Equal(1, WaterMaskCode.LevelCode(-512f));
            Assert.Equal(65535, WaterMaskCode.LevelCode(5000f));
            Assert.Equal(WaterMaskCode.LevelCode(26.9f), WaterDryDraw_LevelCode_mirror(26.9f));
        }

        // (WaterDryDraw.LevelCode is game code; it delegates to WaterMaskCode.LevelCode -- this pins the formula itself)
        private static int WaterDryDraw_LevelCode_mirror(float z) => Math.Max(1, Math.Min(65535, (int)Math.Round((z + 512.0) * 32.0)));

        private static (byte r, int code, byte a, bool perched) Texel(float level, int cls, int s, int flags, float sea = 26.9f)
        {
            var px = new byte[8];
            bool perched = WaterMaskCode.Write(px, 4, level, cls, s, flags, WaterMaskCode.LevelCode(sea));
            Assert.Equal(0, px[0] | px[1] | px[2] | px[3]);          // writes only its own texel
            return (px[4], px[5] * 256 + px[6], px[7], perched);
        }

        [Fact]
        public void Dry_is_all_zero_and_never_perched()
        {
            var t = Texel(WaterFieldReader.DryLevel, WaterFieldReader.Dry, 0, 0);
            Assert.Equal((byte)0, t.r);
            Assert.Equal(0, t.code);
            Assert.Equal((byte)0, t.a);
            Assert.False(t.perched);
            Assert.False(WaterMaskCode.Perched(t.a, t.code));
        }

        [Theory]
        [InlineData(WaterFieldReader.Sea, 0, 0)]                          // the sea: a miss
        [InlineData(WaterFieldReader.L, 0, WaterFieldReader.FlagRibbon | 7)]      // a ribbon cell: WaterRibbons draws it
        [InlineData(WaterFieldReader.G, 255, WaterFieldReader.FlagRibbon | 7)]
        public void Sea_and_ribbon_cells_are_written_as_the_sea(int cls, int s, int flags)
        {
            float level = cls == WaterFieldReader.Sea ? float.NaN : 40.25f;
            var t = Texel(level, cls, s, flags);
            Assert.Equal((byte)255, t.r);                             // V1: wet
            Assert.Equal(WaterMaskCode.LevelCode(26.9f), t.code);     // at the sea's level
            Assert.Equal((byte)0, t.a);
            Assert.False(t.perched);
            Assert.False(WaterMaskCode.Perched(t.a, t.code));
        }

        [Fact]
        public void Water_with_no_level_falls_back_to_the_sea()
        {
            var t = Texel(float.NaN, WaterFieldReader.L, 0, 7);       // (a builder error: a corner without a level)
            Assert.Equal(WaterMaskCode.LevelCode(26.9f), t.code);
            Assert.False(t.perched);
        }

        [Theory]
        [InlineData(WaterFieldReader.L, 0, (byte)1)]
        [InlineData(WaterFieldReader.Visual, 200, (byte)1)]              // VISUAL and L: no waves, whatever S says
        [InlineData(WaterFieldReader.G, 0, (byte)1)]
        [InlineData(WaterFieldReader.G, 128, (byte)128)]          // 1 + (128*254+127)/255 = 128: S 0.502 -> 0.500, the nearest step
        [InlineData(WaterFieldReader.G, 255, (byte)255)]
        public void Perched_water_carries_its_own_level_and_wave_byte(int cls, int s, byte wantA)
        {
            const float level = 43.6f;                                 // (Inveth's river water)
            var t = Texel(level, cls, s, 7);
            Assert.Equal((byte)255, t.r);
            Assert.Equal(WaterMaskCode.LevelCode(level), t.code);
            Assert.True(Math.Abs(WaterMaskCode.LevelOf(t.code) - level) <= 1.0f / 64);
            Assert.Equal(wantA, t.a);
            Assert.True(t.perched);
            Assert.True(WaterMaskCode.Perched(t.a, t.code));
        }

        /// <summary>The field and the mask together on every fixture vector: perched exactly where the reader gives G / L /
        /// VISUAL with a level and no ribbon flag; R wet everywhere but DRY.</summary>
        [Fact]
        public void Mask_over_the_fixture_follows_the_field()
        {
            byte[] ribbon = WithRibbonOnTile3L(File.ReadAllBytes(Fixture("water_field_fixture.bin")));
            int seaCode = WaterMaskCode.LevelCode(0f), perched = 0, asSea = 0;
            var px = new byte[4];
            ForEachVector(ribbon, (x, y, v, cls, s, flags) =>
            {
                bool p = WaterMaskCode.Write(px, 0, v, cls, s, flags, seaCode);
                bool want = cls != WaterFieldReader.Sea && cls != WaterFieldReader.Dry && !float.IsNaN(v) && (flags & WaterFieldReader.FlagRibbon) == 0;
                Assert.True(p == want, $"({x}, {y}) class {cls} flags {flags} level {v}: perched {p}");
                Assert.Equal(cls == WaterFieldReader.Dry ? (byte)0 : (byte)255, px[0]);
                if (p) { perched++; Assert.Equal(WaterMaskCode.LevelCode(v), px[1] * 256 + px[2]); }
                else if (cls != WaterFieldReader.Dry) { asSea++; Assert.Equal(seaCode, px[1] * 256 + px[2]); }
            });
            Assert.True(perched > 100 && asSea > 100, $"perched {perched}, as the sea {asSea}");
        }
    }
}
