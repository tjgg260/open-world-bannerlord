using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// field_work_vine_rows (S5 11-26): a vine furlong's gang works between its plot's rows, not on WorkSites' ring. The plot is
    /// rm89vc8's furlong 20_19, land growth's plot 50: lg_flora_footprints' lg_vine_50_* pieces (world metres, yaw from +x), the
    /// window's origin 11396, 16280; the furlong's middle 4508.8, 4788.6, radius 42 (land_work_cwe_naval_rm89vc8.tsv).
    /// </summary>
    public class VineRowSpotsTests
    {
        private const float Ox = 11396f, Oy = 16280f, SiteX = 4508.8f, SiteY = 4788.6f;

        private static readonly string[] Plot50 =
        {
            "# settlement\tx\ty\thalf_length\thalf_width\tyaw_deg\tz0\tz1\tprefab (build_footprints.py ...)",
            "lg_vine_50_0\t15892.30\t21076.44\t1.50\t0.44\t2.9",
            "lg_vine_50_1\t15895.39\t21076.54\t1.58\t0.40\t2.9",
            "lg_vine_50_2\t15898.36\t21076.65\t1.60\t0.39\t2.9",
            "lg_vine_50_3\t15899.94\t21076.77\t0.09\t0.09\t2.9",
            "lg_vine_50_4\t15892.50\t21074.19\t1.58\t0.40\t2.9",
            "lg_vine_50_5\t15895.50\t21074.34\t1.58\t0.40\t2.9",
            "lg_vine_50_6\t15898.50\t21074.49\t1.58\t0.40\t2.9",
            "lg_vine_50_7\t15892.62\t21071.94\t1.58\t0.40\t2.9",
            "lg_vine_50_8\t15895.62\t21072.09\t1.58\t0.40\t2.9",
            "lg_vine_50_9\t15898.62\t21072.24\t1.58\t0.40\t2.9",
            "lg_farmstead_3\t15950.0\t21100.0\t6.0\t4.0\t10.0",
            "lg_vine_bad\tx\t21000\t1.5\t0.4\t2.9",
        };

        private static List<VineRowSpots.Piece> Pieces() => VineRowSpots.Parse(Plot50, Ox, Oy);

        [Fact]
        public void Parse_TakesTheVinePieces_InSceneMetres_SkipsStubsOtherRowsAndBadLines()
        {
            List<VineRowSpots.Piece> p = Pieces();
            Assert.Equal(9, p.Count);   // 10 vine pieces, the 0.09 m stub out; the farmstead and the unreadable row out
            Assert.Equal(15892.30f - Ox, p[0].X, 2);
            Assert.Equal(21076.44f - Oy, p[0].Y, 2);
            Assert.Equal((float)Math.Cos(2.9f * (float)Math.PI / 180f), p[0].AlongX, 4);   // the row runs along +x, as the pieces step along x
            Assert.Equal((float)Math.Sin(2.9f * (float)Math.PI / 180f), p[0].AlongY, 4);
        }

        [Fact]
        public void Near_KeepsThePiecesWithinTheRadius()
        {
            Assert.Equal(9, VineRowSpots.Near(Pieces(), SiteX, SiteY, 52f).Count);
            Assert.Empty(VineRowSpots.Near(Pieces(), SiteX + 200f, SiteY, 52f));
            Assert.Empty(VineRowSpots.Near(null, SiteX, SiteY, 52f));
        }

        [Fact]
        public void Lay_PutsEveryWorkerBetweenTheRows_FacingItsPiece_NotOnTheRing()
        {
            List<VineRowSpots.Piece> p = Pieces();
            List<VineRowSpots.Place> places = VineRowSpots.Lay(p, 4, SiteX, SiteY, out VineRowSpots.Place rest);
            Assert.Equal(4, places.Count);
            foreach (VineRowSpots.Place pl in places)
            {
                // its piece: Between away, across that piece's row, and the worker faces it (another row's piece may stand a little
                // nearer: a worker on the outer side of an inner row is 1.1 m from it and ~1.06 m from the next row's)
                bool found = false;
                float near = float.MaxValue;
                foreach (VineRowSpots.Piece q in p)
                {
                    float fx = q.X - pl.X, fy = q.Y - pl.Y, d = (float)Math.Sqrt(fx * fx + fy * fy);
                    near = Math.Min(near, d);
                    if (Math.Abs(d - VineRowSpots.Between) < 0.01f && (fx * pl.FaceX + fy * pl.FaceY) / d > 0.99f
                        && Math.Abs(pl.FaceX * q.AlongX + pl.FaceY * q.AlongY) < 0.01f) found = true;
                }
                Assert.True(found, "beside its piece, across the row, facing it");
                Assert.True(near > 0.9f, "not standing in a row");
                // the old ring put them 25-42 m out; these stand within the plot (~10 m across) at the furlong's middle
                Assert.True((float)Math.Sqrt((pl.X - SiteX) * (pl.X - SiteX) + (pl.Y - SiteY) * (pl.Y - SiteY)) < 15f);
            }
            // the rest spot stands past the plot, not among the rows
            Assert.True((float)Math.Sqrt((rest.X - SiteX) * (rest.X - SiteX) + (rest.Y - SiteY) * (rest.Y - SiteY)) > 8f);
        }

        [Fact]
        public void Lay_SpreadsTheWorkersOverDifferentPieces()
        {
            List<VineRowSpots.Place> places = VineRowSpots.Lay(Pieces(), 4, SiteX, SiteY, out _);
            for (int i = 0; i < places.Count; i++)
                for (int j = i + 1; j < places.Count; j++)
                    Assert.True((float)Math.Sqrt((places[i].X - places[j].X) * (places[i].X - places[j].X) + (places[i].Y - places[j].Y) * (places[i].Y - places[j].Y)) > 1.5f);
        }

        // rm89vc9's furlong 20_19: its row 13 m round (4520, 4744), the plot's middle (~4501, 4792) about 52 m north (shots 20261127_072142)
        private const float Vc9X = 4520f, Vc9Y = 4744f, Vc9R = 13f;

        [Fact]
        public void Parse_ReadsThePlotNumber()
        {
            foreach (VineRowSpots.Piece p in Pieces()) Assert.Equal(50, p.Plot);
        }

        [Fact]
        public void PlotOf_FindsTheFurlongsPlot_50mOff_WhereNearFoundNone()
        {
            Assert.Empty(VineRowSpots.Near(Pieces(), Vc9X, Vc9Y, Vc9R + 10f));   // vc9: the old reach, the ring
            List<VineRowSpots.Piece> plot = VineRowSpots.PlotOf(Pieces(), Vc9X, Vc9Y, Vc9R + VineRowSpots.PlotReach);
            Assert.Equal(9, plot.Count);
            List<VineRowSpots.Place> places = VineRowSpots.Lay(plot, 4, Vc9X, Vc9Y, out VineRowSpots.Place rest);
            foreach (VineRowSpots.Place pl in places)
                Assert.True((float)Math.Sqrt((pl.X - 4501f) * (pl.X - 4501f) + (pl.Y - 4792f) * (pl.Y - 4792f)) < 8f, "among the vines, not on the ring");
            Assert.True(rest.Y > 4792f, "the rest spot past the plot, away from the furlong's row");
        }

        [Fact]
        public void PlotOf_LeavesAPlotNearerAnotherVineFurlong_AndOneOutOfReach()
        {
            // another vine furlong stands right by plot 50: it is that furlong's
            Assert.Empty(VineRowSpots.PlotOf(Pieces(), Vc9X, Vc9Y, Vc9R + VineRowSpots.PlotReach, new List<float> { 4502f, 4790f }));
            // a vine furlong farther off does not take it
            Assert.Equal(9, VineRowSpots.PlotOf(Pieces(), Vc9X, Vc9Y, Vc9R + VineRowSpots.PlotReach, new List<float> { 4600f, 4900f }).Count);
            Assert.Empty(VineRowSpots.PlotOf(Pieces(), Vc9X + 200f, Vc9Y, Vc9R + VineRowSpots.PlotReach));
            Assert.Empty(VineRowSpots.PlotOf(null, Vc9X, Vc9Y, 80f));
        }

        [Fact]
        public void PlotOf_TakesOnlyTheNearestPlot_NotTwoPlotsMixed()
        {
            var lines = new List<string>(Plot50);
            lines.Add("lg_vine_51_0\t15920.0\t21030.0\t1.5\t0.4\t2.9");   // plot 51, 10 m east of the vc9 row
            lines.Add("lg_vine_51_1\t15920.0\t21032.2\t1.5\t0.4\t2.9");
            List<VineRowSpots.Piece> all = VineRowSpots.Parse(lines, Ox, Oy);
            List<VineRowSpots.Piece> plot = VineRowSpots.PlotOf(all, Vc9X, Vc9Y, Vc9R + VineRowSpots.PlotReach);
            Assert.Equal(2, plot.Count);
            Assert.All(plot, p => Assert.Equal(51, p.Plot));
        }

        [Fact]
        public void Lay_WithFewerThanTwoPieces_LeavesTheRing()
        {
            Assert.Null(VineRowSpots.Lay(new List<VineRowSpots.Piece>(), 4, SiteX, SiteY, out _));
            Assert.Null(VineRowSpots.Lay(new List<VineRowSpots.Piece> { Pieces()[0] }, 4, SiteX, SiteY, out _));
            Assert.Null(VineRowSpots.Lay(null, 4, SiteX, SiteY, out _));
        }
    }
}
