using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Roads;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// D059 (R-125): a road party's column stays inside the grass S5's builder leaves along every way (land_growth_build.ROAD_VERGE,
    /// 17751423: no crop within a way's half-width + 1.5 m of its centre line). The game's side (RoadKnots, the column's line from
    /// RoadNetwork.BehindAlongRoad) checked against the field's side, with no game.
    /// </summary>
    public class RoadVergeTests
    {
        private const float BodyHalf = 0.3f;   // a man's half-width across the road (EdgeMargin 0.5 holds it and a hand's breadth)

        private static string Repo()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "tools", "world", "roads.py"))) return d.FullName;
            throw new DirectoryNotFoundException("tools/world/roads.py not found above " + AppContext.BaseDirectory);
        }

        [Fact]
        public void The_half_widths_are_the_builders()
        {
            // roads.py TIERS (the ways the builder lays and the verge measures from) and native_ground.py ROAD_STRIPS (the paint)
            string roads = File.ReadAllText(Path.Combine(Repo(), "tools", "world", "roads.py"));
            string ground = File.ReadAllText(Path.Combine(Repo(), "tools", "world", "native_ground.py"));
            Match strips = Regex.Match(ground, @"ROAD_STRIPS = \{1: \(\('road', ([\d.]+).*?2: \(\('road', ([\d.]+).*?3: \(\('road_track', ([\d.]+)");
            Assert.True(strips.Success, "native_ground.py ROAD_STRIPS not found");
            for (int t = 1; t <= 3; t++)
            {
                Match tier = Regex.Match(roads, t + @": dict\(name='\w+', half=([\d.]+)");
                Assert.True(tier.Success, "roads.py TIERS " + t + " not found");
                Assert.Equal(float.Parse(tier.Groups[1].Value, CultureInfo.InvariantCulture), RoadKnots.HalfWidth(t), 3);
                Assert.Equal(float.Parse(strips.Groups[t].Value, CultureInfo.InvariantCulture), RoadKnots.HalfWidth(t), 3);
            }
        }

        [Theory]
        [InlineData(1, 5.0f)]
        [InlineData(2, 3.5f)]
        [InlineData(3, 2.9f)]
        public void The_verge_reaches_S5s_measure(int tier, float reach) => Assert.Equal(reach, RoadKnots.VergeReach(tier), 3);

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void No_man_of_any_file_reaches_the_crop(int tier)
        {
            // Every file a column can lay (up to 6 abreast at 1.1 m, villagers keeping right), on a 60 degree bend's chord, against a
            // crop texel just outside the verge on a 1.5 m weight map.
            float bend = 0.5f * (float)Math.Sin(30.0 * Math.PI / 180.0);
            foreach (bool keepRight in new[] { false, true })
                for (int width = 1; width <= 6; width++)
                {
                    int files = RoadKnots.Files(tier, 1.1f, width);
                    for (int f = 0; f < files; f++)
                    {
                        float side = RoadKnots.Side(tier, (f - (files - 1) * 0.5f) * 1.1f, keepRight);
                        float edge = Math.Abs(side) + BodyHalf + bend;
                        Assert.True(edge <= RoadKnots.HalfWidth(tier) + bend, $"tier {tier} file {f}/{files}: {edge:F2} m off the road");
                        Assert.True(edge < RoadKnots.CropNearest(tier, 1.5f), $"tier {tier} file {f}/{files}: {edge:F2} m reaches the crop");
                    }
                }
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(1, 3)]
        [InlineData(2, 3)]
        [InlineData(3, 2)]
        [InlineData(0, 2)]
        [InlineData(3, 0)]
        public void A_column_over_two_ways_fits_the_narrower(int a, int b)
        {
            int t = RoadKnots.Narrowest(a, b);
            Assert.Equal(Math.Max(a, b), t);
            Assert.Equal(t, RoadKnots.Narrowest(b, a));
        }

        [Fact]
        public void A_highway_host_turning_onto_a_track_keeps_to_the_track()
        {
            // The head's way is tier 1 (Room 3.0 m); the tail's a tier 3 track, whose verge reaches only 2.9 m: laid for tier 1, the
            // outer files stood in the crop. Laid for the narrower way, two files, both inside the track.
            int t = RoadKnots.Narrowest(1, 3);
            int files = RoadKnots.Files(t, 1.1f, 4);
            Assert.Equal(2, files);
            Assert.True(RoadKnots.Side(1, 1.65f, true) + BodyHalf > RoadKnots.CropNearest(3, 1.5f));   // (the outer of 4 files, laid for tier 1)
            for (int f = 0; f < files; f++)
                Assert.True(Math.Abs(RoadKnots.Side(t, (f - 0.5f) * 1.1f, true)) + BodyHalf <= RoadKnots.HalfWidth(3));
        }

        [Fact]
        public void A_straight_way_gives_a_point_a_metre()
        {
            List<float> p = RoadKnots.Resample(new[] { 0f, 0f, 0f, -30f }, 20f);
            Assert.Equal(21, p.Count / 2);
            for (int k = 0; k < p.Count / 2; k++)
            {
                Assert.Equal(0f, p[2 * k], 4);
                Assert.Equal(-k, p[2 * k + 1], 3);
            }
        }

        [Fact]
        public void Every_point_is_on_the_centre_line_round_the_bends()
        {
            // A track with a 2.4 m piece and bends of 45, 90 and 30 degrees: the old walk dropped the leftover at each vertex and cut
            // the corner; every point now on the line, a metre of the line apart.
            float[] xy = { 0f, 0f, 10.3f, 0f, 12.0f, 1.7f, 12.0f, 9.5f, 15.2f, 15.04f };
            List<float> p = RoadKnots.Resample(xy, 25f);
            Assert.Equal(26, p.Count / 2);
            float prevArc = 0f;
            for (int k = 0; k < p.Count / 2; k++)
            {
                Assert.True(OnLine(xy, p[2 * k], p[2 * k + 1], out float arc) < 1e-3f, $"point {k} off the line");
                if (k > 0) Assert.Equal(1f, arc - prevArc, 2);
                prevArc = arc;
            }
        }

        [Fact]
        public void A_short_way_stops_at_its_end()
        {
            List<float> p = RoadKnots.Resample(new[] { 0f, 0f, 4.5f, 0f }, 20f);
            Assert.Equal(5, p.Count / 2);   // 0..4 m; the caller carries on straight past the end
            Assert.Equal(4f, p[8], 4);
        }

        [Fact]
        public void A_chord_between_two_points_strays_at_most_half_a_metre_times_the_half_turn()
        {
            // The men between two points stand on their chord: across a right angle 0.35 m inside the bend, inside any verge.
            float[] xy = { 0f, 0f, 10.5f, 0f, 10.5f, 10f };
            List<float> p = RoadKnots.Resample(xy, 15f);
            float worst = 0f;
            for (int k = 1; k < p.Count / 2; k++)
            {
                float mx = 0.5f * (p[2 * k - 2] + p[2 * k]), my = 0.5f * (p[2 * k - 1] + p[2 * k + 1]);
                worst = Math.Max(worst, OnLine(xy, mx, my, out _));
            }
            Assert.True(worst <= 0.5f * (float)Math.Sin(Math.PI / 4) + 1e-3f, $"{worst:F3} m");
            Assert.True(RoadKnots.HalfWidth(3) + worst < RoadKnots.VergeReach(3));
        }

        /// <summary>Distance from (x, y) to the polyline, and the arc length at the nearest point.</summary>
        private static float OnLine(float[] xy, float x, float y, out float arc)
        {
            float best = float.MaxValue, run = 0f;
            arc = 0f;
            for (int k = 2; k + 1 < xy.Length; k += 2)
            {
                float ax = xy[k - 2], ay = xy[k - 1], dx = xy[k] - ax, dy = xy[k + 1] - ay, len = (float)Math.Sqrt(dx * dx + dy * dy);
                float u = Math.Max(0f, Math.Min(1f, ((x - ax) * dx + (y - ay) * dy) / (len * len)));
                float ex = ax + dx * u - x, ey = ay + dy * u - y, d = (float)Math.Sqrt(ex * ex + ey * ey);
                if (d < best - 1e-5f) { best = d; arc = run + u * len; }
                run += len;
            }
            return best;
        }
    }
}
