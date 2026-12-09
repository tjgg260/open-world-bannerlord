using System;
using System.IO;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D160 (vc15 R1 20261202_093640: frames that read a settlement piece p95 44.4 ms, 4 of 12 windows under 30 fps):
    /// stream_far_gap_frames (Logic/StreamPaceRules) and load_hold_units_m (Logic/LoadHoldRules.RingFor). Both ship 0, the off paths as before.</summary>
    public class StreamPaceRulesTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(-5, 0)]
        [InlineData(10, 10)]
        [InlineData(500, 120)]
        public void The_gap_is_kept_in_bounds(int setting, int gap) => Assert.Equal(gap, StreamPaceRules.Gap(setting));

        [Fact]
        public void The_target_is_kept_in_bounds()
        {
            Assert.Equal(32.0, StreamPaceRules.Target(32));
            Assert.Equal(20.0, StreamPaceRules.Target(5));
            Assert.Equal(100.0, StreamPaceRules.Target(500));
            Assert.Equal(32.0, StreamPaceRules.Target(double.NaN));
        }

        [Theory]
        [InlineData(5, 0, 50.0, 20.0, true)]     // off: native cadence decides elsewhere, the rule never holds a read
        [InlineData(9, 10, 10.0, 5.0, false)]    // inside the gap: never, however short the frame
        [InlineData(10, 10, 22.0, 9.0, true)]    // gap reached, the frame has room (22 + 9 <= 32)
        [InlineData(10, 10, 26.0, 9.0, false)]   // gap reached, no room (26 + 9 > 32): wait
        [InlineData(29, 10, 40.0, 9.0, false)]   // still waiting for room
        [InlineData(30, 10, 40.0, 9.0, true)]    // 3 gaps: read whatever the frame
        public void A_far_piece_waits_for_its_gap_and_a_frame_with_room(int since, int gap, double last, double step, bool read)
        {
            Assert.Equal(read, StreamPaceRules.FarMayRead(since, gap, last, step, 32.0));
        }

        [Fact]
        public void A_far_unit_always_progresses()
        {
            // Every frame 60 ms (never room): a read every 3 gaps, so a 161-piece town fills in 161 x 30 frames.
            int since = 0, reads = 0;
            for (int f = 0; f < 3000; f++)
            {
                since++;
                if (StreamPaceRules.FarMayRead(since, 10, 60.0, 9.0, 32.0)) { reads++; since = 0; }
            }
            Assert.Equal(100, reads);
        }

        [Theory]
        [InlineData(0f, 1000f)]
        [InlineData(-1f, 1000f)]
        [InlineData(float.NaN, 1000f)]
        [InlineData(500f, 1000f)]
        [InlineData(2600f, 2600f)]
        [InlineData(9000f, 4000f)]
        public void The_hold_ring_is_1_km_unless_set_wider(float setting, float ring) => Assert.Equal(ring, LoadHoldRules.RingFor(setting));

        [Fact]
        public void The_hold_reports_the_ring_it_used()
        {
            var s = new LoadHoldState { HeldSeconds = 1, CapSeconds = 20, PlayerIn = true, LoaderUp = true, UnitsWithin = 40, UnitsLeft = 3, FirstLeft = "town_V6", ShellsSettled = true };
            Assert.Contains("within 1000 m", LoadHoldRules.Waiting(s));
            s.Ring = 2600f;
            Assert.Contains("3 of 40 units within 2600 m (first town_V6)", LoadHoldRules.Waiting(s));
        }

        [Fact]
        public void Both_ship_off_and_the_loader_asks_the_rule()
        {
            string src = FindSrc();
            string loader = File.ReadAllText(Path.Combine(src, "NativeSettlementLoader.cs"));
            Assert.Contains("int gap = Gameplay.Logic.StreamPaceRules.Gap(BattleSettings.StreamFarGapFrames);", loader);
            Assert.Contains("!Gameplay.World.WorldLoadGate.BoostingWide && (next.Centre - player).Length > farM", loader);
            Assert.Matches(@"else\s*\{\s*_farFrame = !_farFrame;\s*if \(!_farFrame\) return;\s*\}", loader);   // the off path, as before
            string gate = File.ReadAllText(Path.Combine(src, "Gameplay", "World", "WorldLoadGate.cs"));
            Assert.Contains("loader.NotYetIn(at, _ring, out int within, out string first)", gate);
            Assert.Contains("BoostMs > 0 && BattleSettings.LoadHoldUnitsM > LoadHoldRules.Radius", gate);
            string settings = File.ReadAllText(Path.Combine(src, "BattleSettings.cs"));
            Assert.Contains("Int(\"stream_far_gap_frames\", 0)", settings);
            Assert.Contains("Float(\"load_hold_units_m\", 2500f)", settings);
            string profile = File.ReadAllText(Path.Combine(src, "..", "battle_settings.shipping.txt"));
            Assert.Matches(new Regex(@"^stream_far_gap_frames=0\r?$", RegexOptions.Multiline), profile);
            Assert.Matches(new Regex(@"^load_hold_units_m=2500\r?$", RegexOptions.Multiline), profile);
        }

        private static string FindSrc()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string src = Path.Combine(d.FullName, "CalradiaWorldEngine", "src");
                if (File.Exists(Path.Combine(src, "BattleSettings.cs"))) return src;
            }
            throw new DirectoryNotFoundException("CalradiaWorldEngine/src");
        }
    }
}
