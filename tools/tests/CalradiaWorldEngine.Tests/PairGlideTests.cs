using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The pair run's camera ride: it starts after the last shot, rides once a value, reports its 360 m windows and ends.</summary>
    public class PairGlideTests
    {
        // the words of a pair run with a ride over one setting's two values
        private static readonly string[] Words = "livingnew town_V1 1 12 pairdwell:20 pairframes pairglide:7555,5440,7539,4360,12,12 pairglideset:water_ribbons=1|0".Split(' ');

        [Fact]
        public void The_words_make_a_ride()
        {
            PairGlide g = PairGlide.Parse(Words);
            Assert.NotNull(g);
            Assert.Equal("water_ribbons", g.Key);
            Assert.Equal(new[] { "1", "0" }, g.Values);
            Assert.InRange(g.Length, 1080f, 1080.3f);
            Assert.Equal(12f, g.Up);
            Assert.Equal(12f, g.Speed);
        }

        [Theory]
        [InlineData("pairframes")]
        [InlineData("pairglide:1,2,3")]
        [InlineData("pairglide:1,2,x,4,5,6")]
        [InlineData("pairglide:1,2,1,2,12,12")]
        [InlineData("pairglide:1,2,900,2,12,0")]
        public void Other_words_make_none(string word)
        {
            Assert.Null(PairGlide.Parse(new[] { "livingnew", word }));
        }

        /// <summary>AutoTestPair's order of things: a shot a request, then Next(); the run must still be there when the last shot is
        /// done, or the ride never starts (what happened on 2026-11-22).</summary>
        [Fact]
        public void The_ride_starts_after_the_last_shot_and_the_run_then_ends()
        {
            const int Requests = 12;
            PairGlide g = PairGlide.Parse(Words);
            int k = -1, rideFrames = 0, shots = 0;
            bool finished = false;
            for (int frame = 0; frame < 100000 && !finished; frame++)
            {
                if (k >= Requests)
                {
                    rideFrames++;
                    if (g.Tick(1f / 60f, 16.7).Over) finished = true;
                    continue;
                }
                if (k >= 0) shots++;
                k++;                                                             // Next()
                if (PairGlide.Ends(k, Requests, true)) finished = true;
            }
            Assert.True(finished);
            Assert.Equal(Requests, shots);
            Assert.InRange(rideFrames, 2 * 60 * (25 + 89), 2 * 60 * (25 + 92));   // two passes: 25 s still, 1080 m at 12 m/s
        }

        [Theory]
        [InlineData(0, 12, true, false)]
        [InlineData(11, 12, true, false)]
        [InlineData(12, 12, true, false)]
        [InlineData(13, 12, true, true)]
        [InlineData(11, 12, false, false)]
        [InlineData(12, 12, false, true)]
        public void Ends_only_after_the_ride(int k, int count, bool ride, bool ends)
        {
            Assert.Equal(ends, PairGlide.Ends(k, count, ride));
        }

        [Fact]
        public void Each_pass_has_its_value_and_three_windows_of_360_metres()
        {
            PairGlide g = PairGlide.Parse(Words);
            var started = new List<string>();
            var windows = new List<PairGlide.Step>();
            int settle = 0;
            for (int frame = 0; frame < 100000; frame++)
            {
                PairGlide.Step s = g.Tick(1f / 60f, 10.0 + frame % 3);
                if (s.Over) break;
                if (s.PassStarted && started.Count == 0) started.Add(s.Value);
                else if (s.PassStarted) started.Add("next");
                if (s.WindowClosed) windows.Add(s);
                if (s.X == g.X0 && s.Y == g.Y0) settle++;
            }
            Assert.Equal(new[] { "1", "next" }, started);
            Assert.Equal(6, windows.Count);
            for (int w = 0; w < 6; w++)
            {
                Assert.Equal(w / 3, windows[w].Pass);
                Assert.Equal(w < 3 ? "1" : "0", windows[w].Value);
                Assert.InRange(windows[w].To - windows[w].From, 358f, 362f);
                Assert.InRange(windows[w].Ms.Length, 1700, 1900);                 // 30 s at 60 frames a second
                Assert.True(windows[w].Ms.SequenceEqual(windows[w].Ms.OrderBy(v => v)));
            }
            Assert.InRange(settle, 2 * 60 * 25 - 4, 2 * 60 * 25 + 4);             // no frame of the standstill is counted
        }

        [Fact]
        public void A_slow_frame_moves_the_camera_no_further_than_a_tenth_of_a_second()
        {
            PairGlide g = PairGlide.Parse(Words);
            for (int i = 0; i < 260; i++) g.Tick(0.1f, double.NaN);
            PairGlide.Step a = g.Tick(0.1f, 16.0), b = g.Tick(5f, 5000.0);
            Assert.InRange(Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)), 0.0, 1.21);
        }
    }
}
