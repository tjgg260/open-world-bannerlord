using System;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>load_hold (Logic/LoadHoldRules): the world's loading screen stays up until the world round the start is in. The audit of 2026-11-27 (popin 2,
    /// gap4 3): in 18 vc9-vc11 loads the screen lifted with Sargot whole only 2.7-10.5 s later and the first grass 4.6-12.0 s later.</summary>
    public class LoadHoldRulesTests
    {
        private static LoadHoldState AllIn() => new LoadHoldState
        {
            HeldSeconds = 1.0, CapSeconds = 20.0, PlayerIn = true, LoaderUp = true, UnitsWithin = 20, UnitsLeft = 0,
            ShellsSettled = true, GrassWanted = true, GrassBuilt = true,
        };

        [Fact]
        public void The_cap_and_budget_are_kept_in_bounds()
        {
            Assert.Equal(20.0, LoadHoldRules.Cap(20));
            Assert.Equal(5.0, LoadHoldRules.Cap(1));
            Assert.Equal(60.0, LoadHoldRules.Cap(600));
            Assert.Equal(20.0, LoadHoldRules.Cap(double.NaN));
            Assert.Equal(20.0, LoadHoldRules.Cap(double.PositiveInfinity));
            Assert.Equal(50.0, LoadHoldRules.Budget(50));
            Assert.Equal(0.0, LoadHoldRules.Budget(0));
            Assert.Equal(0.0, LoadHoldRules.Budget(-5));
            Assert.Equal(0.0, LoadHoldRules.Budget(double.NaN));
            Assert.Equal(200.0, LoadHoldRules.Budget(5000));
        }

        [Fact]
        public void The_screen_goes_when_everything_is_in_and_says_so()
        {
            LoadHoldState s = AllIn();
            Assert.True(LoadHoldRules.AllIn(s));
            Assert.True(LoadHoldRules.Ready(s, out string why));
            Assert.Equal("all in: 20 units within 1000 m, the far shells settled, the grass round the camera built", why);
            Assert.Equal("nothing", LoadHoldRules.Waiting(s));
            // A world that streams no grass waits for no grass.
            s.GrassWanted = false; s.GrassBuilt = false;
            Assert.True(LoadHoldRules.Ready(s, out why));
            Assert.Contains("no streamed grass", why);
        }

        [Fact]
        public void Each_missing_thing_holds_the_screen()
        {
            LoadHoldState s = AllIn();
            s.UnitsLeft = 3; s.FirstLeft = "town_V1 60/130 pieces, 248 m";
            Assert.False(LoadHoldRules.Ready(s, out string why));
            Assert.Null(why);
            Assert.Equal("3 of 20 units within 1000 m (first town_V1 60/130 pieces, 248 m)", LoadHoldRules.Waiting(s));
            s = AllIn(); s.ShellsSettled = false; s.ShellsWaiting = "loading castle_V7";
            Assert.False(LoadHoldRules.Ready(s, out why));
            Assert.Equal("the far shells (loading castle_V7)", LoadHoldRules.Waiting(s));
            s = AllIn(); s.GrassBuilt = false;
            Assert.False(LoadHoldRules.Ready(s, out why));
            Assert.Equal("the grass round the camera", LoadHoldRules.Waiting(s));
            s = AllIn(); s.PlayerIn = false;
            Assert.False(LoadHoldRules.Ready(s, out why));
            Assert.StartsWith("the player", LoadHoldRules.Waiting(s));
            s = AllIn(); s.LoaderUp = false;
            Assert.False(LoadHoldRules.Ready(s, out why));
            Assert.Equal("the settlement loader", LoadHoldRules.Waiting(s));
        }

        [Fact]
        public void A_stuck_streamer_never_holds_past_the_cap_and_the_line_says_what_was_missing()
        {
            LoadHoldState s = AllIn();
            s.UnitsLeft = 1; s.FirstLeft = "tile_c7_9 not started, 557 m"; s.GrassBuilt = false;
            s.HeldSeconds = 19.9;
            Assert.False(LoadHoldRules.Ready(s, out _));
            s.HeldSeconds = 20.0;
            Assert.True(LoadHoldRules.Ready(s, out string why));
            Assert.Equal("timed out at 20 s, still waiting for 1 of 20 units within 1000 m (first tile_c7_9 not started, 557 m), the grass round the camera", why);
        }

        [Fact]
        public void Without_the_boost_the_governor_grants_exactly_as_before()
        {
            // The governor's own rule: min(cap, want, left), never below 0 (bit for bit over a grid of values).
            double[] caps = { 4.0, 6.0, 12.0, 1.5, 1.0, 4.0 };
            double[] values = { 0.0, 0.25, 1.0, 3.9, 4.0, 6.0, 12.0, 30.0, -1.0 };
            foreach (double cap in caps)
                foreach (double want in values)
                    foreach (double left in values)
                        Assert.Equal(Math.Max(0, Math.Min(Math.Min(cap, want), left)), LoadHoldRules.Grant(0, cap, want, left));
            Assert.Equal(7.5, LoadHoldRules.Headroom(0, 7.5));
        }

        [Fact]
        public void Under_a_held_screen_every_slice_with_work_may_take_the_boost_on_its_own()
        {
            // The governor's fixed order: settlements, flora, terrain, water, roads, interiors. Settlements ask 4 ms, flora 6, the rest nothing.
            double[] caps = { 4.0, 6.0, 12.0, 1.5, 1.0, 4.0 };
            double[] wants = { 4.0, 6.0, 0, 0, 0, 0 };
            double boost = 50.0, left = LoadHoldRules.Headroom(boost, 1.0);
            Assert.Equal(50.0, left);
            var grants = new double[6];
            for (int i = 0; i < 6; i++) { grants[i] = LoadHoldRules.Grant(boost, caps[i], wants[i], left); left -= grants[i]; }
            Assert.Equal(50.0, grants[0]);   // the pieces
            Assert.Equal(50.0, grants[1]);   // the grass does not wait behind them
            for (int i = 2; i < 6; i++) Assert.Equal(0.0, grants[i]);   // nothing asked, nothing given
            // A cap above the boost stays the cap.
            Assert.Equal(60.0, LoadHoldRules.Grant(50.0, 60.0, 1.0, 0.0));
        }

        [Fact]
        public void The_switch_is_off_and_the_gate_is_wired()
        {
            string settings = StubShapeTests.Source("BattleSettings.cs");
            Assert.Contains("Int(\"load_hold\", 1)", settings);
            Assert.Contains("Float(\"load_hold_cap_s\", 60f)", settings);
            Assert.Contains("Float(\"load_hold_budget_ms\", 50f)", settings);
            string host = StubShapeTests.Source("Gameplay/GameplayHost.cs");
            Assert.Contains("new World.WorldLoadGate()", host);
            string gov = StubShapeTests.Source("Gameplay/World/FrameGovernor.cs");
            Assert.Contains("LoadHoldRules.Grant(boost", gov);
            string gate = StubShapeTests.Source("Gameplay/World/WorldLoadGate.cs");
            Assert.Contains("if (_done || !BattleSettings.LoadHold) return true;", gate);
            Assert.Contains("BoostMs = 0;", gate);
        }
    }
}
