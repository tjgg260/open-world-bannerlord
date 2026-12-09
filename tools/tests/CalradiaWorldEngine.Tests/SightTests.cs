using System;
using System.IO;
using CalradiaWorldEngine.Gameplay.Sight;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-92 line of sight (tools/design/LINE_OF_SIGHT.md section 7): the sight rules on fixture maps built here.</summary>
    public class SightTests
    {
        // ------------------------------------------------------------------ fixtures

        private static SightRaster Make(int n, float cell, Func<float, float, float> height, Func<float, float, float> trees = null, Func<float, float, float> built = null)
        {
            var h = new ushort[n * n];
            var c = new byte[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float x = (i + 0.5f) * cell, y = (j + 0.5f) * cell;
                    h[j * n + i] = (ushort)Math.Round(Math.Max(0f, height(x, y)) / 0.1f);
                    float b = built?.Invoke(x, y) ?? 0f;
                    c[j * n + i] = b > 0f ? SightRaster.BuiltCover(b) : SightRaster.TreeCover(trees?.Invoke(x, y) ?? 0f);
                }
            return new SightRaster(n, n, cell, 0f, 0f, 0.1f, 0f, h, c);
        }

        private static bool Clear(SightRaster r, float ex, float ey, float eye, float tx, float ty, float top) =>
            SightRules.Ray(r, ex, ey, eye, tx, ty, top, 0f, out _, out _);

        // ------------------------------------------------------------------ 1-5: ground, crest, forest, walls

        [Fact]
        public void FlatOpenGround_SeenExactlyWithinRange()
        {
            SightRaster r = Make(200, 50f, (x, y) => 100f);
            Assert.True(SightRules.Sees(r, 1000f, 5000f, 1.7f, 1990f, 5000f, 1.8f, 1000f, false, out float s, out _));
            Assert.True(s >= 1f);
            Assert.False(SightRules.Sees(r, 1000f, 5000f, 1.7f, 2010f, 5000f, 1.8f, 1000f, false, out _, out _));
        }

        [Fact]
        public void Hill_BlocksUntilTheEyeIsHighEnough()
        {
            SightRaster r = Make(200, 50f, (x, y) => 40f * (float)Math.Exp(-((x - 2000f) * (x - 2000f)) / (2f * 100f * 100f)));
            Assert.False(Clear(r, 1500f, 5000f, 1.7f, 2500f, 5000f, 1.8f));
            Assert.False(Clear(r, 1500f, 5000f, 61.7f, 2500f, 5000f, 1.8f));   // (the line still meets the hill's shoulder)
            Assert.True(Clear(r, 1500f, 5000f, 100f, 2500f, 5000f, 1.8f));
        }

        [Fact]
        public void Crest_TargetOnTopIsSeen_BehindTheCrestIsNot()
        {
            // A ramp up to a 30 m crest at x = 2000, a steep reverse slope to the plain by x = 2100.
            SightRaster r = Make(200, 50f, (x, y) => x < 1000f ? 0f : x <= 2000f ? 30f * (x - 1000f) / 1000f : x <= 2100f ? 30f * (2100f - x) / 100f : 0f);
            Assert.True(Clear(r, 500f, 5000f, 1.7f, 2000f, 5000f, 1.8f));
            Assert.False(Clear(r, 500f, 5000f, 1.7f, 2175f, 5000f, 1.8f));
        }

        [Fact]
        public void Forest_ThinsTheLine_EdgeYesDeepNo_RoadLaneClear()
        {
            Func<float, float, float> band(float w) => (x, y) => x >= 2000f && x < 2000f + w ? 1f : 0f;
            SightRaster thin = Make(500, 10f, (x, y) => 0f, band(50f));
            SightRaster deep = Make(500, 10f, (x, y) => 0f, band(200f));
            Assert.True(SightRules.Ray(thin, 1500f, 2500f, 1.7f, 2400f, 2500f, 1.8f, 0f, out float t50, out _));
            Assert.InRange(t50, 0.30f, 0.45f);   // ~e^-1 for 50 m of dense wood
            Assert.True(SightRules.Sees(thin, 1500f, 2500f, 1.7f, 2400f, 2500f, 1.8f, 5000f, false, out _, out _));
            Assert.False(SightRules.Sees(deep, 1500f, 2500f, 1.7f, 2400f, 2500f, 1.8f, 5000f, false, out _, out _));

            // A line above the canopy (an eye on a high hill) is not thinned.
            Assert.True(SightRules.Ray(deep, 1500f, 2500f, 40f, 2400f, 2500f, 40f, 0f, out float high, out _));
            Assert.Equal(1f, high);

            // Wood everywhere but a road lane: along the lane the line is clear.
            SightRaster wood = Make(500, 10f, (x, y) => 0f, (x, y) => y >= 2500f && y < 2510f ? 0f : 1f);
            Assert.True(SightRules.Ray(wood, 1000f, 2505f, 1.7f, 3000f, 2505f, 1.8f, 0f, out float lane, out _));
            Assert.Equal(1f, lane);
            Assert.False(SightRules.Sees(wood, 1000f, 2405f, 1.7f, 3000f, 2405f, 1.8f, 5000f, false, out _, out _));

            // A target standing in the wood: native's -30 %.
            Assert.True(SightRules.InForest(wood, 1000f, 2405f));
            Assert.Equal(700f, SightRules.Range(1000f, 1f, 1f, 1f, 1000, true, false), 2);
        }

        [Fact]
        public void Walls_BlockTheLine_ButAnEyeOnTheWallSeesOut()
        {
            SightRaster r = Make(500, 10f, (x, y) => 0f, null, (x, y) => x >= 2000f && x < 2010f ? 12f : 0f);
            Assert.False(Clear(r, 1900f, 2500f, SightRules.EyeFoot, 2100f, 2500f, SightRules.TopFoot));
            Assert.True(Clear(r, 2005f, 2500f, SightRules.EyeTownWall, 2300f, 2500f, SightRules.TopFoot));
            Assert.False(Clear(r, 1800f, 2500f, SightRules.EyeFoot, 2300f, 2500f, SightRules.TopFoot));
        }

        // ------------------------------------------------------------------ 6-9: light, dust, hysteresis, hearing

        [Fact]
        public void Light_DayFullMoonMoonless_TwilightRamps()
        {
            Assert.Equal(1f, SightRules.Light(0f, 0f), 4);
            Assert.Equal(0.5f, SightRules.Light(1f, 1f), 4);
            Assert.Equal(0.3f, SightRules.Light(1f, 0f), 4);
            float last = 2f;
            for (int k = 0; k <= 10; k++)
            {
                float l = SightRules.Light(k / 10f, 0.5f);
                Assert.True(l < last);
                last = l;
            }
            Assert.Equal(0.8f, SightRules.Weather(1f, 0f), 4);
            Assert.Equal(0.7f, SightRules.Weather(0f, 1f), 4);
            Assert.Equal(1.4f, SightRules.Vantage(100f, 0f), 4);
            Assert.Equal(1.5f, SightRules.Vantage(500f, 0f), 4);
            Assert.Equal(1f, SightRules.Vantage(0f, 100f), 4);
        }

        [Fact]
        public void Dust_ShowsAHostOverALowRise_ByDayOnDryGroundOnly()
        {
            SightRaster r = Make(200, 50f, (x, y) => x >= 2000f && x < 2050f ? 6f : 0f);
            var host = new SightRules.Target { Men = 200, Riders = 200, Moving = true };
            float day = SightRules.TargetTop(host, true, true, false), night = SightRules.TargetTop(host, false, true, false);
            float rain = SightRules.TargetTop(host, true, false, false), wood = SightRules.TargetTop(host, true, true, true);
            Assert.Equal(SightRules.TopDust, day);
            Assert.Equal(SightRules.TopRider, night);
            Assert.Equal(SightRules.TopRider, rain);
            Assert.Equal(SightRules.TopRider, wood);
            Assert.True(Clear(r, 1500f, 5000f, 1.7f, 2500f, 5000f, day));
            Assert.False(Clear(r, 1500f, 5000f, 1.7f, 2500f, 5000f, night));
            Assert.Equal(SightRules.TopSmoke, SightRules.TargetTop(new SightRules.Target { Men = 20, Camp = true }, true, true, false));
            Assert.Equal(SightRules.TopMast, SightRules.TargetTop(new SightRules.Target { Men = 20, Ship = true }, false, false, false));
        }

        [Fact]
        public void Hysteresis_NoFlickerAtTheEdge()
        {
            var c = new SightRules.Contact();
            int gains = 0, losses = 0;
            bool was = false;
            foreach (float s in new[] { 1.02f, 0.98f, 1.01f, 0.9f, 0.84f, 0.86f, 0.80f, 0.79f, 1.0f })
            {
                bool now = SightRules.Update(ref c, true, s);
                if (now && !was) gains++;
                if (!now && was) losses++;
                was = now;
            }
            Assert.Equal(2, gains);
            Assert.Equal(1, losses);

            c = new SightRules.Contact();
            gains = losses = 0;
            was = false;
            for (int k = 0; k < 40; k++)
            {
                bool now = SightRules.Update(ref c, true, k % 2 == 0 ? 1.01f : 0.99f);
                if (now && !was) gains++;
                if (!now && was) losses++;
                was = now;
            }
            Assert.Equal(1, gains);
            Assert.Equal(0, losses);

            // A blocked line counts as a miss even with a high score.
            Assert.True(SightRules.Update(ref c, false, 5f));
            Assert.False(SightRules.Update(ref c, false, 5f));
        }

        [Fact]
        public void Hearing_RidersFightsHosts()
        {
            Assert.Equal(150f, SightRules.HearMetres(10, 10, false));
            Assert.True(140f <= SightRules.HearMetres(10, 10, false));
            Assert.False(160f <= SightRules.HearMetres(10, 10, false));
            Assert.Equal(300f, SightRules.HearMetres(250, 0, false));
            Assert.Equal(600f, SightRules.HearMetres(20, 0, true));
            Assert.Equal(60f, SightRules.HearMetres(5, 0, false));
            Assert.Equal(0f, SightRules.HearMetres(0, 0, false));
        }

        // ------------------------------------------------------------------ 10-12: symmetry, file, bounds

        [Fact]
        public void Symmetry_ASeesBExactlyWhenBSeesA()
        {
            SightRaster r = Make(200, 50f, (x, y) => 60f + 25f * (float)(Math.Sin(x / 310.0) * Math.Cos(y / 270.0)) + 12f * (float)Math.Sin((x + y) / 140.0),
                                 (x, y) => Math.Max(0f, (float)Math.Sin(x / 450.0 + y / 380.0)));
            var rng = new Random(92);
            int clearCount = 0;
            for (int k = 0; k < 500; k++)
            {
                float ax = 500f + (float)rng.NextDouble() * 9000f, ay = 500f + (float)rng.NextDouble() * 9000f;
                double a = rng.NextDouble() * Math.PI * 2, d = 100 + rng.NextDouble() * 2900;
                float bx = Math.Min(9900f, Math.Max(100f, ax + (float)(Math.Sin(a) * d))), by = Math.Min(9900f, Math.Max(100f, ay + (float)(Math.Cos(a) * d)));
                bool ab = SightRules.Ray(r, ax, ay, 2f, bx, by, 2f, 0f, out float tab, out _);
                bool ba = SightRules.Ray(r, bx, by, 2f, ax, ay, 2f, 0f, out float tba, out _);
                Assert.Equal(ab, ba);
                if (ab)
                {
                    clearCount++;
                    Assert.True(Math.Abs(tab - tba) <= 1e-4f * Math.Max(1f, tab), $"thinning {tab} vs {tba}");
                }
            }
            Assert.InRange(clearCount, 20, 480);   // (the fixture has both blocked and clear lines)
        }

        [Fact]
        public void File_RoundTrips_OutsideIsOpenAndFlat_CentresAreExact()
        {
            SightRaster r = Make(64, 50f, (x, y) => 10f + x / 100f + y / 50f, (x, y) => x > 1600f ? 0.5f : 0f, (x, y) => y > 3000f ? 9f : 0f);
            byte[] data = r.Write();
            Assert.Equal(SightRaster.HeaderBytes + 64 * 64 * 3, data.Length);
            SightRaster back = SightRaster.Read(data);
            Assert.Equal(r.Width, back.Width);
            Assert.Equal(r.Cell, back.Cell);
            for (int k = 0; k < 200; k++)
            {
                float x = k * 17.3f % 3200f, y = k * 29.1f % 3200f;
                Assert.Equal(r.HeightAt(x, y), back.HeightAt(x, y));
                Assert.Equal(r.CoverAt(x, y), back.CoverAt(x, y));
            }
            // Cell centres read exactly what was stored (to the 0.1 m step).
            Assert.Equal(10f + 125f / 100f + 375f / 50f, back.HeightAt(125f, 375f), 1);
            // Outside: the nearest edge's height, no cover, no crash.
            Assert.Equal(back.HeightAt(25f, 25f), back.HeightAt(-5000f, -5000f), 3);
            Assert.Equal(0, back.CoverAt(-10f, 100f));
            Assert.Equal(0, back.CoverAt(100f, 99999f));
            Assert.Equal(0.5f, SightRaster.TreeDensity(back.CoverAt(1700f, 100f)), 2);
            Assert.Equal(9f, SightRaster.BuiltHeight(back.CoverAt(100f, 3100f)));
            Assert.Equal(0f, SightRaster.TreeDensity(back.CoverAt(100f, 3100f)));
            // Damaged files are refused.
            byte[] bad = (byte[])data.Clone();
            bad[0] = (byte)'X';
            Assert.Throws<InvalidDataException>(() => SightRaster.Read(bad));
            byte[] shortFile = new byte[data.Length - 1];   // (net472: no ArraySegment.ToArray)
            Array.Copy(data, shortFile, shortFile.Length);
            Assert.Throws<InvalidDataException>(() => SightRaster.Read(shortFile));
        }

        [Fact]
        public void Bounds_ALongRayIsCapped_ABlockedRayStopsEarly()
        {
            SightRaster flat = Make(200, 50f, (x, y) => 0f);
            Assert.True(SightRules.Ray(flat, 1000f, 5000f, 1.7f, 7000f, 5000f, 1.8f, 0f, out _, out int steps));
            Assert.InRange(steps, 200, 240);
            SightRaster wall = Make(200, 50f, (x, y) => x >= 1100f && x < 1150f ? 50f : 0f);
            Assert.False(SightRules.Ray(wall, 1000f, 5000f, 1.7f, 7000f, 5000f, 1.8f, 0f, out _, out int blocked));
            Assert.True(blocked < 10, $"{blocked} steps");
            // Too far even in the open: no ray at all.
            Assert.False(SightRules.Sees(flat, 1000f, 5000f, 1.7f, 7000f, 5000f, 1.8f, 1000f, false, out _, out int none));
            Assert.Equal(0, none);
        }

        // ------------------------------------------------------------------ 13: last-known, words, caches, crests

        [Fact]
        public void LastKnown_ReplacedAgedTrimmed_CountsRounded()
        {
            var book = new LastKnownBook<string>(capacity: 3, keepHours: 24.0);
            book.Note("a", new LastKnown { X = 1, Men = 120, Hours = 10 });
            book.Note("a", new LastKnown { X = 2, Men = 130, Hours = 11 });
            Assert.True(book.TryGet("a", out LastKnown k));
            Assert.Equal(2f, k.X);
            book.Note("a", new LastKnown { X = 3, Hours = 11.01, Heard = true });   // a sound just after a sighting keeps the sighting
            Assert.True(book.TryGet("a", out k));
            Assert.Equal(2f, k.X);
            book.Note("b", new LastKnown { Hours = 12 });
            book.Note("c", new LastKnown { Hours = 13 });
            book.Note("d", new LastKnown { Hours = 14 });   // full: the oldest ("a") goes
            Assert.Equal(3, book.Count);
            Assert.False(book.TryGet("a", out _));
            book.Trim(37.5);   // more than a day after b (12) and c (13)
            Assert.Equal(1, book.Count);
            Assert.True(book.TryGet("d", out _));

            Assert.Equal("about 120 men", SightRules.RoughCount(123, 0.9f));
            Assert.Equal("about 125 men", SightRules.RoughCount(123, 0.5f));
            Assert.Equal("a hundred or more", SightRules.RoughCount(123, 0.1f));
            Assert.Equal("a handful", SightRules.RoughCount(4, 0f));
            Assert.Equal("7 men", SightRules.RoughCount(7, 1f));
            Assert.Equal("north", SightRules.Compass(0f, 1f));
            Assert.Equal("south-west", SightRules.Compass(-1f, -1f));
            Assert.Equal("east", SightRules.Compass(1f, 0.1f));
        }

        [Fact]
        public void PairCache_KeepsAnswersAWhile_RefusesOthers()
        {
            var cache = new SightPairCache(4096);
            Assert.Equal(4096, cache.Slots);
            Assert.False(cache.TryGet(5, 9, 100, 100, out _));
            cache.Put(5, 9, 100, true);
            Assert.True(cache.TryGet(5, 9, 150, 100, out bool seen));
            Assert.True(seen);
            Assert.False(cache.TryGet(5, 9, 201, 100, out _));   // too old
            Assert.False(cache.TryGet(9, 5, 150, 100, out _));   // the other way round is another question
            cache.Put(5, 9, 160, false);
            Assert.True(cache.TryGet(5, 9, 170, 100, out seen));
            Assert.False(seen);
            cache.Put(7, 8, 0x7FFFF0, true);   // the clock wraps
            Assert.True(cache.TryGet(7, 8, 0x10, 100, out seen));
            Assert.True(seen);
        }

        /// <summary>The real map the builder wrote (env CWE_SIGHT_MAP = its path; without it this test returns at once): the C#
        /// reader agrees with tools/world/sight_raster.py at a known place, and the cost of a ray over real ground.</summary>
        [Fact]
        public void RealMap_ReadsTheBuildersFile_AndRaysAreCheap()
        {
            string path = Environment.GetEnvironmentVariable("CWE_SIGHT_MAP");
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                _out?.WriteLine("CWE_SIGHT_MAP not set: the real map is not checked");
                return;
            }
            SightRaster r = SightRaster.Read(File.ReadAllBytes(path));
            _out?.WriteLine($"{path}: {r.Width} x {r.Height} cells of {r.Cell} m");
            Assert.Equal(1042, r.Width);
            // town_V1's centre (15779, 20706): the builder's census printed a cell height of 79.2 m and cover 208 (houses 8 m).
            float h = r.HeightAt(15779f + 0.5f * (r.Cell - 15779f % r.Cell), 20706f + 0.5f * (r.Cell - 20706f % r.Cell));
            Assert.InRange(r.HeightAt(15779f, 20706f), 70f, 90f);
            Assert.Equal(208, r.CoverAt(15779f, 20706f));
            var rng = new Random(7);
            int n = 20000, clear = 0, steps = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int k = 0; k < n; k++)
            {
                float ax = 2000f + (float)rng.NextDouble() * 48000f, ay = 2000f + (float)rng.NextDouble() * 48000f;
                double a = rng.NextDouble() * Math.PI * 2, d = 100 + rng.NextDouble() * 2900;
                if (SightRules.Ray(r, ax, ay, SightRules.EyeMounted, ax + (float)(Math.Sin(a) * d), ay + (float)(Math.Cos(a) * d), SightRules.TopRider, 0.05f, out _, out int s)) clear++;
                steps += s;
            }
            sw.Stop();
            double us = sw.Elapsed.TotalMilliseconds * 1000.0 / n;
            _out?.WriteLine($"{n} rays of 0.1-3 km: {us:F2} us a ray, {steps / (double)n:F1} steps a ray, {100.0 * clear / n:F1} % clear (cell centre height {h:F1} m)");
            Assert.True(us < 50.0, $"{us:F1} us a ray");
        }

        private readonly Xunit.Abstractions.ITestOutputHelper _out;
        public SightTests(Xunit.Abstractions.ITestOutputHelper output) { _out = output; }

        [Fact]
        public void Crest_ScoutsPickTheHighestOpenGround()
        {
            SightRaster hill = Make(100, 25f, (x, y) => 20f * (float)Math.Exp(-((x - 1250f) * (x - 1250f) + (y - 1400f) * (y - 1400f)) / (2f * 60f * 60f)));
            SightRules.BestCrest(hill, 1250f, 1250f, 150f, out float x, out float y);
            Assert.Equal(1250f, x, 1);
            Assert.Equal(1400f, y, 1);   // the point due north, on the hill
            SightRaster wooded = Make(100, 25f, (px, py) => 20f * (float)Math.Exp(-((px - 1250f) * (px - 1250f) + (py - 1400f) * (py - 1400f)) / (2f * 60f * 60f)),
                                      (px, py) => py > 1350f ? 1f : 0f);
            SightRules.BestCrest(wooded, 1250f, 1250f, 150f, out x, out y);
            Assert.True(y < 1350f, $"a scout in the wood sees nothing ({x}, {y})");
        }
    }
}
